using System;
using Nijirank.Rendering;
using UnityEngine;
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
using UnityEngine.UI;
using Object = UnityEngine.Object;
#endif

namespace Nijirank.Features.Tracking
{
    // OBS Game Capture reads the player swap chain. Only the foreground goes there.
    // The existing interactive canvas keeps rendering the complete local composition.
    internal sealed class StreamOutput : IDisposable
    {
        public StageRenderer Foreground { get; private set; }
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        readonly Canvas _controls;
        readonly WindowPreview _preview;
        readonly Camera _camera;
        readonly RawImage _output;
        readonly Material _material;
        readonly Canvas _broadcast;
        RenderTexture _local;
        readonly float _plane;
        public string Url => null;
#else
        readonly BrowserOutput _browser;
        readonly Material _material;
        RenderTexture _straight;
        public string Url => _browser.Url;
#endif

        public StreamOutput(Canvas controls, StageWindow window)
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            _preview = new WindowPreview(window.Handle);
            _controls = controls;
            _plane = controls.planeDistance;
            var host = controls.transform.parent;
            _camera = new GameObject("Local preview", typeof(Camera)).GetComponent<Camera>();
            _camera.transform.SetParent(host, false);
            _camera.transform.localPosition = new Vector3(0, 0, -5);
            _camera.clearFlags = CameraClearFlags.SolidColor;
            _camera.backgroundColor = Color.black;
            _camera.cullingMask = 1 << controls.gameObject.layer;
            _camera.orthographic = true;
            _camera.allowHDR = _camera.allowMSAA = false;
            _camera.depth = -10;
            Resize();
            controls.worldCamera = _camera;
            controls.renderMode = RenderMode.ScreenSpaceCamera;
            controls.planeDistance = 1;

            // No input module or raycaster here. Pointer events stay on the original canvas.
            _broadcast = new GameObject("OBS", typeof(RectTransform), typeof(Canvas)).GetComponent<Canvas>();
            _broadcast.transform.SetParent(host, false);
            _broadcast.renderMode = RenderMode.ScreenSpaceOverlay;
            _broadcast.sortingOrder = short.MaxValue;
            _output = new GameObject("Models", typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
            _output.rectTransform.SetParent(_broadcast.transform, false);
            _output.rectTransform.anchorMin = Vector2.zero;
            _output.rectTransform.anchorMax = Vector2.one;
            _output.rectTransform.sizeDelta = Vector2.zero;
            _output.raycastTarget = false;
            _material = new Material(Resources.Load<Shader>("NijirankOutput"));
            _output.material = _material;
            Camera.onPostRender += AfterCamera;
            UnityEngine.Rendering.RenderPipelineManager.endCameraRendering += AfterPipelineCamera;
#else
            _browser = new BrowserOutput();
            _material = new Material(Resources.Load<Shader>("NijirankOutput"));
#endif
            Foreground = new StageRenderer();
        }

        public void Begin(int width, int height, Color background, Texture media)
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            Resize();
#endif
            Foreground.Begin(width, height, background, media);
        }

        public void End()
        {
            Foreground.End();
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            if (_output.texture != Foreground.Output) _output.texture = Foreground.Output;
#else
            if (!_browser.Active) return;
            var source = Foreground.Output;
            float scale = Mathf.Min(1, Mathf.Sqrt(1920f * 1080 / (source.width * source.height)));
            int w = Mathf.Max(1, Mathf.FloorToInt(source.width * scale));
            int h = Mathf.Max(1, Mathf.FloorToInt(source.height * scale));
            if (!_straight || _straight.width != w || _straight.height != h)
            {
                if (_straight) UnityEngine.Object.Destroy(_straight);
                _straight = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
                    { name = "Nijirank browser RGBA" };
            }
            Graphics.Blit(source, _straight, _material);
            _browser.Present(_straight);
#endif
        }

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        void Resize()
        {
            // A borderless fullscreen swap chain can be scaled independently of the physical HWND.
            // The layered preview must cover the client in native pixels, even on a DPI change.
            var client = _preview.ClientSize;
            int width = client.x, height = client.y;
            if (width < 1 || height < 1 || (_local && width == _local.width && height == _local.height)) return;
            var previous = _local;
            _local = new RenderTexture(width, height, 24, RenderTextureFormat.BGRA32, RenderTextureReadWrite.sRGB)
                { name = "Nijirank local preview" };
            _local.Create();
            _camera.targetTexture = _local;
            if (previous) _preview.Retire(previous);
        }

        void AfterPipelineCamera(UnityEngine.Rendering.ScriptableRenderContext context, Camera camera) =>
            AfterCamera(camera);

        void AfterCamera(Camera camera)
        {
            if (camera == _camera && _local) _preview.Present(_local);
        }
#endif

        public void Dispose()
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            Camera.onPostRender -= AfterCamera;
            UnityEngine.Rendering.RenderPipelineManager.endCameraRendering -= AfterPipelineCamera;
            if (_controls)
            {
                _controls.renderMode = RenderMode.ScreenSpaceOverlay;
                _controls.worldCamera = null;
                _controls.planeDistance = _plane;
            }
            if (_broadcast)
            {
                _broadcast.gameObject.SetActive(false);
                Object.Destroy(_broadcast.gameObject);
            }
            if (_camera)
            {
                _camera.enabled = false;
                _camera.targetTexture = null;
                Object.Destroy(_camera.gameObject);
            }
            if (_local) _preview.Retire(_local);
            if (_material) Object.Destroy(_material);
            _preview.Dispose();
#else
            _browser.Dispose();
            if (_straight) UnityEngine.Object.Destroy(_straight);
            UnityEngine.Object.Destroy(_material);
#endif
            Foreground.Dispose();
        }
    }
}
