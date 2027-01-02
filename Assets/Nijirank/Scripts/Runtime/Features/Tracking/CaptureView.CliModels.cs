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
        async UniTask<JToken> CliModelCommand(string command, JObject args)
        {
            if (_restoring || _loading) throw new InvalidOperationException("The stage is still loading.");
            switch (command)
            {
                case "model.list":
                    Only(args);
                    return CliLayers();
                case "model.library":
                    Only(args);
                    var library = new JArray();
                    foreach (string path in _layout.library)
                        library.Add(new JObject { ["path"] = path, ["exists"] = File.Exists(path) });
                    return new JObject { ["models"] = library };
                case "model.load":
                    Only(args, "path");
                    string file = Path.GetFullPath(Str(args, "path"));
                    if (!FileAllowed(file)) throw new ArgumentException("Expected INP, INX, PNG or JPEG.");
                    if (!File.Exists(file)) throw new FileNotFoundException("Model not found: " + file);
                    return CliLayerInfo(await LoadLayer(file));
                case "model.clear":
                    Only(args);
                    for (int i = Layers.Count - 1; i >= 0; --i)
                    {
                        if (Layers[i].Remote) continue;
                        SetShare(Layers[i], false);
                        RemoveAt(i);
                    }
                    SaveStage();
                    Redraw();
                    return CliLayers();
                case "param.sources":
                    Only(args);
                    return new JObject { ["sources"] = new JArray(AxisSources), ["default"] = "default" };
            }

            int index = Int(args, "layer", _layout.selected, 0, Layers.Count - 1);
            if (index < 0 || index >= Layers.Count) throw new InvalidOperationException("Select or load a model first.");
            var layer = Layers[index];
            switch (command)
            {
                case "model.get":
                    Only(args, "layer");
                    return CliLayerInfo(layer);
                case "model.reload":
                    Only(args, "layer");
                    if (layer.Remote || _shares.ContainsKey(layer))
                        throw new InvalidOperationException("Reload requires a local, unshared layer.");
                    return CliLayerInfo(await LoadLayer(layer.path, layer));
                case "model.remove":
                    Only(args, "layer");
                    if (layer.Remote) throw new InvalidOperationException("Cannot remove a remote model.");
                    SetShare(layer, false);
                    RemoveAt(index);
                    SaveStage();
                    Redraw();
                    return CliLayers();
                case "model.select":
                    Only(args, "layer");
                    SelectLayer(index);
                    return CliLayerInfo(layer);
                case "model.move":
                    Only(args, "layer", "to");
                    int target = Int(args, "to", min: 0, max: Layers.Count - 1);
                    if (index == target) SelectLayer(index);
                    else
                    {
                        _layout.selected = index;
                        MoveLayer(target - index);
                    }
                    return CliLayers();
                case "model.fit":
                    Only(args, "layer");
                    _layout.selected = index;
                    FitSelection();
                    return CliLayerInfo(layer);
                case "model.set":
                    CliSetLayer(index, layer, args);
                    return CliLayerInfo(layer);
            }

            var model = layer.Model;
            if (model == null || model.IsImage) throw new InvalidOperationException("Expected a loaded INP or INX model.");
            if (layer.Remote && command is not ("param.list" or "param.get"))
                throw new InvalidOperationException("This actor is controlled by another room member.");
            if (command.StartsWith("param.", StringComparison.Ordinal))
                return CliParameters(command, args, index, model);
            if (command.StartsWith("physics.", StringComparison.Ordinal))
                return CliPhysics(command, args, index, model);
            if (command.StartsWith("animation.", StringComparison.Ordinal))
                return CliAnimation(command, args, index, model);
            throw new ArgumentException("Unknown model command: " + command);
        }

        JObject CliLayers()
        {
            var items = new JArray();
            foreach (var layer in Layers) items.Add(CliLayerInfo(layer));
            return new JObject { ["selected"] = _layout.selected, ["layers"] = items };
        }

        JObject CliLayerInfo(StageLayer layer)
        {
            var m = layer.Model;
            return new JObject
            {
                ["layer"] = Layers.IndexOf(layer), ["selected"] = layer == Selection,
                ["name"] = m?.Name ?? Path.GetFileName(layer.path), ["path"] = layer.Remote ? null : layer.path,
                ["remote"] = layer.Remote, ["shared"] = _shares.ContainsKey(layer), ["loaded"] = m != null,
                ["image"] = m?.IsImage ?? false, ["parts"] = m?.PartCount ?? 0,
                ["axes"] = m?.Axes.Count ?? 0, ["clips"] = m?.Clips.Count ?? 0,
                ["visible"] = !layer.hidden, ["mirror"] = layer.mirror, ["parent"] = layer.parent,
                ["x"] = layer.center.x, ["y"] = layer.center.y, ["zoom"] = layer.zoom,
                ["brightness"] = layer.light, ["opacity"] = layer.opacity
            };
        }

        void CliSetLayer(int index, StageLayer layer, JObject args)
        {
            Only(args, "layer", "parent", "x", "y", "zoom", "brightness", "opacity", "visible", "mirror");
            int parent = Int(args, "parent", layer.parent, -1, Layers.Count - 1);
            if (parent == index || (parent >= 0 && Follows(parent, index)))
                throw new ArgumentException("A layer cannot follow itself or one of its children.");
            var center = new Vector2(Num(args, "x", layer.center.x, -100, 100), Num(args, "y", layer.center.y, -100, 100));
            float zoom = Num(args, "zoom", layer.zoom, .05f, 6);
            float light = Num(args, "brightness", layer.light, 0, 2);
            float opacity = Num(args, "opacity", layer.opacity, 0, 1);
            bool visible = Bool(args, "visible", !layer.hidden), mirror = Bool(args, "mirror", layer.mirror);

            if (Has(args, "x") || Has(args, "y") || Has(args, "zoom"))
            {
                _moving = null;
                _drag = -1;
                TransformGroup(index, center, zoom);
            }
            layer.parent = parent;
            layer.light = light;
            layer.opacity = opacity;
            layer.hidden = !visible;
            layer.mirror = mirror;
            SaveStage();
            if (_page is Page.Layers or Page.Display) Redraw();
        }

        JObject CliPhysics(string command, JObject args, int index, PuppetModel model)
        {
            switch (command)
            {
                case "physics.get":
                    Only(args, "layer");
                    break;
                case "physics.set":
                    Only(args, "layer", "enabled", "paused");
                    bool enabled = Bool(args, "enabled", model.Physics);
                    bool paused = Bool(args, "paused", model.PhysicsPaused);
                    model.Physics = enabled;
                    model.PhysicsPaused = paused;
                    model.Apply(_session.Frame, 0);
                    if (Has(args, "enabled")) SaveStage();
                    if (_page == Page.Animation) Redraw();
                    break;
                case "physics.reset":
                    Only(args, "layer");
                    model.ResetPhysics(_session.Frame);
                    break;
                case "physics.step":
                    Only(args, "layer", "seconds");
                    model.StepPhysics(_session.Frame, Num(args, "seconds", 1f / 60, 0, .25f));
                    break;
                default:
                    throw new ArgumentException("Unknown physics command: " + command);
            }

            var outputs = new JArray();
            for (int i = 0; i < model.Axes.Count; ++i)
            {
                var axis = model.Axes[i];
                if (axis.Physical)
                    outputs.Add(new JObject { ["index"] = i, ["slot"] = axis.Slot, ["name"] = axis.Name, ["current"] = axis.Current });
            }
            return new JObject { ["layer"] = index, ["enabled"] = model.Physics, ["paused"] = model.PhysicsPaused,
                ["outputs"] = outputs };
        }

        JObject CliAnimation(string command, JObject args, int index, PuppetModel model)
        {
            if (command == "animation.list") Only(args, "layer");
            else if (command == "animation.set")
            {
                Only(args, "layer", "playing", "time", "speed", "clip", "clipPlaying", "clipTime", "loop");
                int clip = Int(args, "clip", model.ClipIndex, -1, model.Clips.Count - 1);
                if (clip < 0 && (Has(args, "clipTime") || Has(args, "clipPlaying")))
                    throw new ArgumentException("Select a clip first.");
                float time = Num(args, "time", model.TimeSeconds, 0);
                float speed = Num(args, "speed", model.Speed, .1f, 3);
                bool playing = Bool(args, "playing", model.Playing);
                bool loop = Bool(args, "loop", model.Loop);
                bool startClip = Has(args, "clip");
                float clipTime = Num(args, "clipTime", startClip ? 0 : model.ClipTime, 0,
                    clip < 0 ? 0 : model.Clips[clip].Duration);
                bool clipPlaying = clip >= 0 && Bool(args, "clipPlaying", startClip || model.ClipPlaying);

                model.Playing = playing;
                model.TimeSeconds = time;
                model.Speed = speed;
                model.ClipIndex = clip;
                model.ClipTime = clipTime;
                model.ClipPlaying = clipPlaying;
                model.Loop = loop;
                model.Apply(_session.Frame, 0);
                SaveStage();
                if (_page == Page.Animation) Redraw();
            }
            else throw new ArgumentException("Unknown animation command: " + command);

            var clips = new JArray();
            for (int i = 0; i < model.Clips.Count; ++i)
            {
                var clip = model.Clips[i];
                clips.Add(new JObject { ["index"] = i, ["name"] = clip.Name, ["duration"] = clip.Duration });
            }
            return new JObject
            {
                ["layer"] = index, ["playing"] = model.Playing, ["time"] = model.TimeSeconds, ["speed"] = model.Speed,
                ["clip"] = model.ClipIndex, ["clipTime"] = model.ClipTime, ["clipPlaying"] = model.ClipPlaying,
                ["loop"] = model.Loop, ["clips"] = clips
            };
        }
    }
}
