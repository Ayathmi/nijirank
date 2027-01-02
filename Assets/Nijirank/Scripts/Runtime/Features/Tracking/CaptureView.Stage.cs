using System;
using System.IO;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using Nijirank.Rendering;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Nijirank.Features.Tracking
{
    public sealed partial class CaptureView : IPointerClickHandler, IBeginDragHandler,
        IDragHandler, IEndDragHandler, IScrollHandler
    {
        StageLayout _layout;
        StageRenderer _renderer;
        StageWindow _window;
        RawImage _surface;
        StreamOutput _stream;
        string _lastDirectory;
        bool _loading, _restoring, _pendingSave;
        float _saveBy;
        int _drag = -1;
        StageLayer _moving;
        Vector2 _dragGoal, _dragVelocity, _grabOffset;
        int _oldSync, _oldRate;
        Color _clear;
        List<StageLayer> Layers => _layout.layers;
        StageLayer Selection => _layout.selected >= 0 && _layout.selected < Layers.Count ? Layers[_layout.selected] : null;
        PuppetModel SelectedModel => Selection?.Model;

        void StartStage()
        {
            _surface = Area(Rect, "Stage", 0, 0, 0, 0).gameObject.AddComponent<RawImage>();
            Stretch(_surface.rectTransform);
            _renderer = new StageRenderer();
            _window = new StageWindow();
            _window.FileDropped += OpenFile;
            _oldRate = Application.targetFrameRate;
            _oldSync = QualitySettings.vSyncCount;
            _layout = StageLayout.Read();
            _lastDirectory = _layout.directory;
            _clear = C(_layout.color);
            UpdateFrameRate();
            if (!Application.isEditor)
            {
                var args = Environment.GetCommandLineArgs();
                int at = Array.IndexOf(args, "-nijirank-background-alpha");
                if (at > 0 && at + 1 < args.Length && float.TryParse(args[at + 1],
                    System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float value)
                    && float.IsFinite(value)) _alphaOverride = Mathf.Clamp01(value);
            }
        }

        void UpdateFrameRate()
        {
            QualitySettings.vSyncCount = _layout.vSync ? 1 : 0;
            Application.targetFrameRate = _layout.fps;
        }

        async UniTaskVoid RestoreStage()
        {
            _restoring = true;
            try
            {
                foreach (var layer in Layers.ToArray())
                    await LoadFile(layer.path, layer);
                if (Layers.Count > 0) SaveStage();
                if (!Application.isEditor)
                {
                    var args = Environment.GetCommandLineArgs();
                    for (int i=1; i<args.Length; i++)
                    {
                        string arg = args[i];
                        if (!FileAllowed(arg) || !File.Exists(arg)) continue;
                        var path = Path.GetFullPath(arg);
                        if (!Layers.Exists(layer => layer.path == path)) await LoadFile(path);
                    }
                }
            }
            finally
            {
                _restoring = false;
                if (!Lifetime.IsCancellationRequested) Redraw();
            }
        }

        void OpenFile(string path)
        {
            if (_loading || _restoring) return;
            Switch(Page.None);
            LoadFile(path).Forget();
        }

        async UniTask LoadFile(string path, StageLayer existing = null)
        {
            Lifetime.ThrowIfCancellationRequested();
            Toast(L("stage.LoadingFile") + Path.GetFileName(path), 90);
            try
            {
                await LoadLayer(path, existing);
                _messageUntil = 0;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception e)
            {
                Toast(Path.GetFileName(path) + "  ·  " + LocalizedError(e.Message), 6);
            }
        }

        async UniTask<StageLayer> LoadLayer(string path, StageLayer existing = null)
        {
            Lifetime.ThrowIfCancellationRequested();
            if (_loading) throw new InvalidOperationException("A model is already loading.");
            _loading = true;
            PuppetModel model = null;
            try
            {
                model = new PuppetModel();
                await model.LoadAsync(path, Lifetime);
                Lifetime.ThrowIfCancellationRequested();
                // The old layer stays live until the replacement has finished loading.
                if (existing != null && (!Layers.Contains(existing) || existing.Remote || _shares.ContainsKey(existing)))
                    throw new InvalidOperationException("Cannot replace a removed, remote or shared model.");
                var layer = existing ?? new StageLayer { path = model.FilePath, zoom = model.IsImage ? .35f : 1f };
                var previous = layer.Model;
                if (previous != null) layer.Record();
                layer.Restore(model);
                if (!model.IsImage && !layer.Remote && existing == null) RememberModel(layer.path);
                model = null;
                previous?.Dispose();
                if (existing == null)
                {
                    Layers.Add(layer);
                    _layout.selected = Layers.Count-1;
                    _lastDirectory = Path.GetDirectoryName(path);
                }
                if (!_restoring || existing == null) SaveStage();
                return layer;
            }
            finally
            {
                model?.Dispose();
                _loading = false;
                if (!_restoring && !Lifetime.IsCancellationRequested) Redraw();
            }
        }

        void SaveStage()
        {
            _pendingSave = true;
            _saveBy = Time.unscaledTime + .4f;
        }

        void WriteLayout()
        {
            _layout.directory = _lastDirectory;
            CliPreferences.SetString(StageLayout.Key, _layout.Serialize());
            CliPreferences.Save();
            _pendingSave = false;
        }

        float? _alphaOverride;
        float OutputAlpha => _alphaOverride ?? _layout.backgroundAlpha;
        void UpdateOutput()
        {
            bool needsOutput = OutputAlpha < 1;
            if (needsOutput == (_stream != null)) return;
            if (!needsOutput)
            {
                _stream.Dispose();
                _stream = null;
                return;
            }
            if (!_window.CanStream) { Toast(L("stage.CaptureUnavailable"), 5); return; }
            try
            {
                _stream = new StreamOutput(_surface.canvas.rootCanvas, _window);
            }
            catch (Exception error) when (error is InvalidOperationException or System.Net.Sockets.SocketException)
            {
                Toast(L("stage.CannotStartTransparentOutput") + LocalizedError(error.Message), 6);
            }
        }

        void DisposeStage()
        {
            if (_layout == null) return;
            LeaveRoom(false);
            ReleaseBackground();
            StopAudio();
            if (_pendingSave) WriteLayout();
            _stream?.Dispose();
            _stream = null;
            _window.Dispose();
            _renderer.Dispose();
            foreach (var layer in Layers) layer.Model?.Dispose();
            QualitySettings.vSyncCount = _oldSync;
            Application.targetFrameRate = _oldRate;
            _layout = null;
        }

        Vector2 Pixels => _surface.rectTransform.rect.size * _surface.canvas.scaleFactor;
        // Keep the same framing in capture mode. Only the composition viewport is inset,
        // the backdrop and alpha output always cover the complete window.
        UnityEngine.Rect Composition
        {
            get
            {
                Vector2 size = _surface.rectTransform.rect.size;
                float top = Compact(size) ? Margin(size) + BarHeight(size) : 0;
                float dpi = _surface.canvas.scaleFactor;
                return new UnityEngine.Rect(0, top*dpi, size.x*dpi, Mathf.Max(1, size.y-top)*dpi);
            }
        }

        static float Fit(StageLayer layer, Vector2 size)
        {
            var bounds = layer.Model.Bounds;
            return layer.zoom * .94f * Mathf.Min(size.x / bounds.width, size.y / bounds.height);
        }

        void LateUpdate()
        {
            if (_layout == null) return;
            _window.Tick();
            TickRoom();
            AdvanceDrag();
            TickAudio();
            if (_pendingSave && !_restoring && Time.unscaledTime >= _saveBy) WriteLayout();
            var size = Pixels;
            if (size.x < 1 || size.y < 1) return;
            var viewport = Composition;
            int width = Mathf.RoundToInt(size.x), height = Mathf.RoundToInt(size.y);
            var media = BackdropTexture;
            _renderer.Begin(width, height, _clear, media);
            var broadcast = _clear;
            broadcast.a = OutputAlpha;
            _stream?.Begin(width, height, broadcast, media);
            foreach (var item in Layers)
            {
                if (item.Model == null) continue;
                int share = -1;
                bool sharing = _connected && _shares.TryGetValue(item, out share);
                if (!item.Remote && (!item.hidden || sharing))
                {
                    item.Model.Apply(_session.Frame, Time.unscaledDeltaTime);
                    if (sharing) _room.Publish(share, item.Model.Pose);
                }
                if (item.hidden || item.opacity <= 0) continue;
                var scale = Fit(item, viewport.size);
                var center = viewport.position + Vector2.Scale(item.center, viewport.size);
                var xy = new Vector2(item.mirror ? -scale : scale, scale);
                _renderer.Draw(item.Model, center, xy, item.light, item.opacity);
                if (!item.Model.IsImage) _stream?.Foreground.Draw(item.Model, center, xy, item.light, item.opacity);
            }
            _renderer.End();
            _stream?.End();
            if (_stream?.Error is string error)
            {
                _stream.Dispose();
                _stream = null;
                if (_copyOutput) _copyOutput.interactable = false;
                Toast(L("stage.CannotStartTransparentOutput") + LocalizedError(error), 6);
            }
            if (_surface.texture != _renderer.Output) _surface.texture = _renderer.Output;
        }

        Vector2 Pointer(PointerEventData e)
        {
            var rect = _surface.rectTransform;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, e.position, e.pressEventCamera, out var p);
            var viewport = Composition;
            var pixel = new Vector2(p.x, -p.y) * _surface.canvas.scaleFactor - viewport.position;
            return new Vector2(pixel.x / viewport.width, pixel.y / viewport.height);
        }

        int Hit(Vector2 point, int ignore = -1)
        {
            var size = Composition.size;
            for (int i = Layers.Count-1; i >= 0; i--)
            {
                var layer = Layers[i];
                if (layer.Model == null || layer.hidden || i == ignore || (ignore >= 0 && Follows(i, ignore))) continue;
                var d = Vector2.Scale(point - layer.center, size);
                var half = layer.Model.Bounds.size * (.5f * Fit(layer, size));
                if (Mathf.Abs(d.x) <= half.x && Mathf.Abs(d.y) <= half.y) return i;
            }
            return -1;
        }

        bool Follows(int layer, int parent)
        {
            for (int i=0; layer>=0 && i<Layers.Count; i++)
            {
                layer = Layers[layer].parent;
                if (layer == parent) return true;
            }
            return false;
        }

        void TransformGroup(int index, Vector2 center, float zoom)
        {
            var target = Layers[index];
            var ratio = Mathf.Clamp(zoom, .05f, 6f) / target.zoom;
            for (int i=0; i<Layers.Count; i++)
            {
                if (!Follows(i, index)) continue;
                Layers[i].center = center + (Layers[i].center - target.center) * ratio;
                Layers[i].zoom = Mathf.Clamp(Layers[i].zoom * ratio, .05f, 6f);
            }
            target.center = center;
            target.zoom *= ratio;
            SaveStage();
        }

        void SelectLayer(int index)
        {
            if (_layout.selected == index) return;
            _layout.selected = index;
            SaveStage();
            Redraw();
        }

        void RemoveLayer()
        {
            if (Selection == null || _restoring) return;
            if (Selection.Remote)
            {
                Toast(L("stage.RemoveSharedActor"));
                return;
            }
            SetShare(Selection, false);
            RemoveAt(_layout.selected);
            SaveStage();
            Redraw();
        }

        void RemoveAt(int i)
        {
            var selected = Selection;
            _drag = -1;
            if (_moving == Layers[i]) _moving = null;
            if (_expandedLayer == Layers[i]) _expandedLayer = null;
            Layers[i].Model?.Dispose();
            Layers.RemoveAt(i);
            foreach (var layer in Layers)
                if (layer.parent == i) layer.parent = -1;
                else if (layer.parent > i) layer.parent--;
            _layout.selected = Layers.IndexOf(selected);
            if (_layout.selected < 0) _layout.selected = Mathf.Min(i, Layers.Count-1);
        }

        void MoveLayer(int direction)
        {
            int a = _layout.selected, b = a + direction;
            if (_restoring || Selection == null || b < 0 || b >= Layers.Count) return;
            _moving = null;
            _drag = -1;
            var moved = Layers[a];
            Layers.RemoveAt(a);
            Layers.Insert(b, moved);
            foreach (var layer in Layers)
                if (layer.parent == a) layer.parent = b;
                else if (layer.parent > a && layer.parent <= b) layer.parent--;
                else if (layer.parent >= b && layer.parent < a) layer.parent++;
            SelectLayer(b);
        }

        public void OnPointerClick(PointerEventData e)
        {
            if (e.pointerPressRaycast.gameObject != _surface.gameObject || e.dragging) return;
            if (e.button == PointerEventData.InputButton.Right) { Switch(Page.Layers); return; }
            if (e.clickCount == 2) { HideUI(!_hidden); return; }
            int index = Hit(Pointer(e));
            if (index >= 0) SelectLayer(index);
        }

        public void OnBeginDrag(PointerEventData e)
        {
            _drag = -1;
            if (e.pointerPressRaycast.gameObject != _surface.gameObject || e.button != PointerEventData.InputButton.Left) return;
            _drag = Hit(Pointer(e));
            if (_drag < 0) return;
            SelectLayer(_drag);
            _moving = Layers[_drag];
            _dragGoal = _moving.center;
            _grabOffset = _dragGoal - Pointer(e);
            _dragVelocity = default;
        }

        public void OnDrag(PointerEventData e)
        {
            if (_drag < 0 || _drag >= Layers.Count) return;
            _dragGoal = Pointer(e) + _grabOffset;
        }

        void AdvanceDrag()
        {
            if (_moving == null) return;
            int index = Layers.IndexOf(_moving);
            if (index < 0) { _moving = null; _drag = -1; return; }
            // Integrate a damped spring in viewport coordinates. Substeps keep it stable on slow frames.
            var center = _moving.center;
            float dt = Mathf.Min(.08f, Time.unscaledDeltaTime);
            while (dt > 0)
            {
                float step = Mathf.Min(dt, 1f/180);
                float frequency = _drag >= 0 ? 39 : 26;
                float damping = _drag >= 0 ? .89f : .72f;
                _dragVelocity += ((_dragGoal-center) * (frequency*frequency) - _dragVelocity * (2*damping*frequency)) * step;
                center += _dragVelocity * step;
                dt -= step;
            }
            if ((_dragGoal-center).sqrMagnitude < 1e-9f && _dragVelocity.sqrMagnitude < 1e-6f)
            {
                center = _dragGoal;
                _dragVelocity = default;
                if (_drag < 0) _moving = null;
            }
            if (Layers[index].center != center) TransformGroup(index, center, Layers[index].zoom);
        }

        public void OnEndDrag(PointerEventData e)
        {
            if (_drag >= 0 && _drag < Layers.Count && _window.Focused && Keyboard.current?.ctrlKey.isPressed == true)
            {
                int target = Hit(Pointer(e), _drag);
                Layers[_drag].parent = target;
                Toast(target < 0 ? L("stage.Detached") : L("common.Following") + Layers[target].Model.Name);
                SaveStage();
            }
            _drag = -1;
        }

        public void OnScroll(PointerEventData e)
        {
            if (e.pointerCurrentRaycast.gameObject != _surface.gameObject) return;
            var point = Pointer(e);
            int i = Hit(point);
            if (i < 0) i = _layout.selected;
            if (i < 0 || Layers[i].hidden) return;
            var layer = Layers[i];
            if (_moving != null && (_moving == layer || Follows(Layers.IndexOf(_moving), i)))
            {
                _moving = null;
                _drag = -1;
            }
            float zoom = Mathf.Clamp(layer.zoom * Mathf.Pow(1.1f, Mathf.Clamp(e.scrollDelta.y, -3f, 3f)), .05f, 6);
            TransformGroup(i, point + (layer.center - point) * (zoom / layer.zoom), zoom);
        }
    }
}
