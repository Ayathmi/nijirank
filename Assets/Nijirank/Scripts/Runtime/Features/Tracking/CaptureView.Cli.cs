using System;
using System.IO;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Nijirank.Rendering;
using UnityEngine;
using static Nijirank.Features.Tracking.CliArgs;

namespace Nijirank.Features.Tracking
{
    public sealed partial class CaptureView
    {
        CliServer _cli;

        async UniTask<JToken> CliCommand(string command, JObject args)
        {
            if (command == "app.stop")
            {
                Only(args);
                return new JObject { ["stopping"] = true };
            }
            if (_restoring || _loading)
                await UniTask.WaitUntil(() => !_restoring && !_loading, cancellationToken: Lifetime);
            switch (command)
            {
                case "app.registration":
                case "app.register":
                case "app.unregister":
                    Only(args);
                    if (command != "app.registration") DesktopLauncher.Set(command == "app.register");
                    string target = DesktopLauncher.Target();
                    if (_page == Page.Display && _launcherPath != target) Redraw();
                    return new JObject { ["path"] = target };
                case "app.status":
                    Only(args);
                    return new JObject
                    {
                        ["version"] = Application.version, ["platform"] = Application.platform.ToString(),
                        ["isolated"] = CliPreferences.Isolated, ["frame"] = Time.frameCount,
                        ["models"] = Layers.Count, ["selected"] = _layout.selected,
                        ["tracking"] = _session.State.ToString(), ["room"] = _connected,
                        ["stage"] = CliStage(false)
                    };
                case "app.wait":
                    Only(args, "frames");
                    await UniTask.DelayFrame(Int(args, "frames", 1, 1, 3600), cancellationToken: Lifetime);
                    return new JObject { ["frame"] = Time.frameCount };
                case "stage.get":
                    Only(args, "includeUrl");
                    return CliStage(Bool(args, "includeUrl", false));
                case "stage.set":
                    await CliSetStage(args);
                    return CliStage(false);
                case "stage.snapshot":
                    return await CliSnapshot(args);
                case "batch":
                    Only(args, "steps");
                    if (args["steps"] is not JArray steps || steps.Count == 0 || steps.Count > 512)
                        throw new ArgumentException("Expected 1 to 512 steps");
                    var results = new JArray();
                    foreach (var step in steps)
                    {
                        try
                        {
                            if (step is not JObject input) throw new ArgumentException("Expected an object");
                            Only(input, "command", "args");
                            string op = Str(input, "command");
                            if (op == "batch" || op == "app.stop") throw new ArgumentException("Not allowed inside a batch");
                            if (Has(input, "args") && input["args"] is not JObject) throw new ArgumentException("args must be an object");
                            results.Add(await CliCommand(op, (JObject)input["args"] ?? new JObject()));
                        }
                        catch (Exception e) { throw new InvalidOperationException($"Step {results.Count + 1}: {e.Message}", e); }
                    }
                    return results;
            }
            switch (command.Split('.')[0])
            {
                case "tracking": case "room": return await CliTrackingCommand(command, args);
                case "model": case "param": case "physics": case "animation": return await CliModelCommand(command, args);
                default: throw new ArgumentException("Unknown command " + command);
            }
        }

        JObject CliStage(bool includeUrl)
        {
            var state = new JObject
            {
                ["color"] = "#" + _layout.color, ["alpha"] = OutputAlpha, ["media"] = _layout.backdrop,
                ["output"] = _stream == null ? "off" : _stream.Url == null ? "gameCapture" : "browser",
                ["width"] = Screen.width, ["height"] = Screen.height, ["fullscreen"] = Screen.fullScreen,
                ["fps"] = _layout.fps, ["vsync"] = _layout.vSync, ["ui"] = !_hidden, ["language"] = LanguageCode
            };
            if (includeUrl) state["url"] = _stream?.Url;
            return state;
        }

        async UniTask CliSetStage(JObject a)
        {
            Only(a, "color", "media", "alpha", "width", "height", "fullscreen", "fps", "vsync", "ui", "language");
            if (a.Count == 0) throw new ArgumentException("Specify a stage option");
            bool resize = Has(a, "width") || Has(a, "height");
            bool fullscreen = Bool(a, "fullscreen", resize ? false : Screen.fullScreen);
            if (resize && (!Has(a, "width") || !Has(a, "height") || fullscreen))
                throw new ArgumentException("Set width and height together in windowed mode");
            int w = Int(a, "width", Screen.width, 320, SystemInfo.maxTextureSize);
            int h = Int(a, "height", Screen.height, 240, SystemInfo.maxTextureSize);
            int fps = Int(a, "fps", _layout.fps, 1, 240);
            bool vsync = Bool(a, "vsync", !Has(a, "fps") && _layout.vSync);
            bool show = Bool(a, "ui", !_hidden);
            float alpha = Num(a, "alpha", OutputAlpha, 0, 1);
            if (Has(a, "alpha") && alpha < 1 && !_window.CanStream)
                throw new InvalidOperationException("Independent output is unavailable");
            if (Has(a, "color") && Has(a, "media")) throw new ArgumentException("Choose either color or media");
            string hex = Str(a, "color", _layout.color).TrimStart('#');
            if (hex.Length != 6 || !ColorUtility.TryParseHtmlString("#" + hex, out var color))
                throw new ArgumentException("Expected a six-digit RGB color");
            string path = null;
            if (Has(a, "media"))
            {
                path = Path.GetFullPath(Str(a, "media"));
                if (!File.Exists(path)) throw new FileNotFoundException("Background file not found", path);
                if (!IsPhoto(path) && Array.IndexOf(Movies, Path.GetExtension(path).ToLowerInvariant()) < 0)
                    throw new ArgumentException("Unsupported background media");
            }

            if (Has(a, "language")) SetLanguage(Str(a, "language"));
            if (Has(a, "color")) SetBackgroundColor(color);
            if (path != null)
            {
                ActivateMedia(path);
                float deadline = Time.realtimeSinceStartup + 15;
                while (path == _layout.backdrop && !BackdropTexture && Time.realtimeSinceStartup < deadline)
                    await UniTask.NextFrame(Lifetime);
                if (path != _layout.backdrop || !BackdropTexture) throw new InvalidOperationException("Background failed to load");
            }
            if (Has(a, "alpha"))
            {
                float before = OutputAlpha;
                SetBackgroundAlpha(alpha);
                if (alpha < 1 && _stream == null)
                {
                    SetBackgroundAlpha(before);
                    throw new InvalidOperationException("Could not start independent output");
                }
            }
            if (resize) SetWindow(w, h);
            else if (fullscreen != Screen.fullScreen) ToggleFullscreen();
            _layout.fps = fps;
            _layout.vSync = vsync;
            UpdateFrameRate();
            if (show == _hidden) HideUI(!show);
            else Redraw();
            SaveStage();
            await UniTask.DelayFrame(2, cancellationToken: Lifetime);
        }

        // Capture the rendered stage, never the editor chrome or another desktop window.
        async UniTask<JToken> CliSnapshot(JObject a)
        {
            Only(a, "path", "transparent", "overwrite", "frames");
            string path = Path.GetFullPath(Str(a, "path"));
            bool transparent = Bool(a, "transparent", false);
            bool overwrite = Bool(a, "overwrite", false);
            if (!path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Expected a .png path");
            if (File.Exists(path) && !overwrite) throw new IOException("File already exists. Set overwrite to replace it.");
            await UniTask.DelayFrame(Int(a, "frames", 1, 1, 3600), cancellationToken: Lifetime);
            await UniTask.Yield(PlayerLoopTiming.LastPostLateUpdate, Lifetime);
            var output = _renderer.Output;
            if (!output || !output.IsCreated()) throw new InvalidOperationException("Stage has no rendered frame");
            int w = output.width, h = output.height;
            var previous = RenderTexture.active;
            var texture = new Texture2D(w, h, TextureFormat.RGBA32, false);
            byte[] bytes;
            try
            {
                if (transparent)
                {
                    using var pass = new StageRenderer();
                    pass.Begin(w, h, Color.clear);
                    var view = Composition;
                    foreach (var item in Layers)
                    {
                        if (item.Model == null || item.hidden || item.Model.IsImage || item.opacity <= 0) continue;
                        var scale = Fit(item, view.size);
                        pass.Draw(item.Model, view.position + Vector2.Scale(item.center, view.size),
                            new Vector2(item.mirror ? -scale : scale, scale), item.light, item.opacity);
                    }
                    pass.End();
                    var material = new Material(Resources.Load<Shader>("NijirankOutput"));
                    var straight = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                    try
                    {
                        Graphics.Blit(pass.Output, straight, material);
                        RenderTexture.active = straight;
                        texture.ReadPixels(new UnityEngine.Rect(0, 0, w, h), 0, 0, false);
                    }
                    finally
                    {
                        RenderTexture.active = previous;
                        RenderTexture.ReleaseTemporary(straight);
                        Destroy(material);
                    }
                }
                else
                {
                    RenderTexture.active = output;
                    texture.ReadPixels(new UnityEngine.Rect(0, 0, w, h), 0, 0, false);
                }
                bytes = texture.EncodeToPNG();
            }
            finally
            {
                RenderTexture.active = previous;
                Destroy(texture);
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using (var file = new FileStream(path, overwrite ? FileMode.Create : FileMode.CreateNew, FileAccess.Write))
                file.Write(bytes, 0, bytes.Length);
            return new JObject { ["path"] = path, ["width"] = w, ["height"] = h, ["frame"] = Time.frameCount,
                ["transparent"] = transparent, ["bytes"] = bytes.Length };
        }
    }
}
