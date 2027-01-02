#if !UNITY_STANDALONE_WIN || UNITY_EDITOR
using System;
using System.Diagnostics;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.Rendering;

namespace Nijirank.Features.Tracking
{
    // Unity-facing half of the local browser output. No Unity objects enter the encoder thread.
    internal sealed class BrowserCapture : IDisposable
    {
        const string Preference = "Nijirank.BrowserOutput.Path";
        readonly BrowserOutput _server;
        Surface _surface;
        long _next;
        int _inFlight;

        public string Url => _server.Url;
        public string Error => _server.Error;

        public BrowserCapture()
        {
            var page = Resources.Load<TextAsset>("NijirankBrowser.html");
            if (!page) throw new InvalidOperationException("Missing Nijirank browser source page");
            string saved = CliPreferences.GetString(Preference, "");
            if (!Guid.TryParseExact(saved, "N", out Guid token))
            {
                token = Guid.NewGuid();
                CliPreferences.SetString(Preference, token.ToString("N"));
                CliPreferences.Save();
            }
            _server = new BrowserOutput(token, page.bytes);
        }

        public void Present(RenderTexture source, Material convert)
        {
            if (!_server.Active)
            {
                _surface?.Retire();
                _surface = null;
                return;
            }
            long now = Stopwatch.GetTimestamp();
            if (_inFlight >= 2 || now < _next) return;
            long interval = Stopwatch.Frequency / 30;
            _next = Math.Max(_next + interval, now + interval/2);
            float scale = Mathf.Min(1, Mathf.Sqrt(1920f * 1080 / (source.width * source.height)));
            int w = Mathf.Max(1, Mathf.FloorToInt(source.width * scale));
            int h = Mathf.Max(1, Mathf.FloorToInt(source.height * scale));
            if (_surface == null || _surface.Target.width != w || _surface.Target.height != h)
            {
                _surface?.Retire();
                _surface = new Surface(this, w, h);
            }
            Graphics.Blit(source, _surface.Target, convert);
            _surface.Read();
        }

        // Resizing must not free a texture that still has an outstanding GPU readback.
        sealed class Surface
        {
            public readonly RenderTexture Target;
            readonly BrowserCapture _owner;
            readonly Action<AsyncGPUReadbackRequest> _complete;
            int _pending;
            bool _retired;

            public Surface(BrowserCapture owner, int width, int height)
            {
                _owner = owner;
                _complete = Complete;
                Target = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
                    { name = "Nijirank VP9 input" };
            }

            public void Read()
            {
                ++_owner._inFlight;
                ++_pending;
                AsyncGPUReadback.Request(Target, 0, TextureFormat.RGBA32, _complete);
            }

            unsafe void Complete(AsyncGPUReadbackRequest request)
            {
                --_owner._inFlight;
                --_pending;
                if (_retired) { Retire(); return; }
                if (request.hasError || !_owner._server.Active) return;
                var data = request.GetData<byte>();
                var span = new ReadOnlySpan<byte>(NativeArrayUnsafeUtility.GetUnsafeReadOnlyPtr(data), data.Length);
                _owner._server.Submit(span, request.width, request.height);
            }

            public void Retire()
            {
                _retired = true;
                if (_pending == 0) UnityEngine.Object.Destroy(Target);
            }
        }

        public void Dispose()
        {
            _surface?.Retire();
            _surface = null;
            _server.Dispose();
        }
    }
}
#endif
