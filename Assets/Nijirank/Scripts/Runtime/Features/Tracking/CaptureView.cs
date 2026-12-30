using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Nijirank.UI;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Nijirank.Features.Tracking
{
    public sealed partial class CaptureView : UIView
    {
        enum Page { None, Layers, Files, Parameters, Tracking, Display, Animation, Channels, Background, Language, Menu, Audio, Room, Media }
        Page _page;
        CaptureSession _session;
        RectTransform _chrome, _popup, _tip;
        CanvasGroup _rail;
        Image _led;
        Text _message, _tipLabel;
        float _messageUntil, _lastMotion, _nextTick;
        Vector2 _size, _pointer, _resizing;
        float _resizeAt;
        bool _hidden, _compact, _expanded;
        float _edge, _navSize;
        string L(string cn, string en) => _layout.english ? en : cn;

        static void Stretch(RectTransform target, float left=0, float top=0, float right=0, float bottom=0)
        {
            target.anchorMin = Vector2.zero;
            target.anchorMax = Vector2.one;
            target.offsetMin = new Vector2(left, bottom);
            target.offsetMax = new Vector2(-right, -top);
        }

        protected override UniTask OnPrepareAsync(CancellationToken token)
        {
            _font = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei UI", "PingFang SC", "Noto Sans CJK SC", "Microsoft YaHei", "Arial" }, 18);
            return UniTask.CompletedTask;
        }

        public void Initialize(CaptureSession model)
        {
            _session = model;
            StartStage();
            _message = Label(Rect, "", 0, 0, 0, 0, 15, White, false, Center);
            _message.gameObject.AddComponent<Shadow>().effectDistance = new Vector2(1,-1);
            _message.rectTransform.anchorMin = Vector2.zero;
            _message.rectTransform.anchorMax = Vector2.right;
            _message.rectTransform.offsetMin = new Vector2(16, 12);
            _message.rectTransform.offsetMax = new Vector2(-16, 72);
            StartAudio();
            RestoreBackground();
            UpdateOutput();
            Redraw();
            RestoreStage().Forget();
        }

        public void RefreshReadout(CaptureSession model)
        {
            if (_led) _led.color = C(model.State switch {
                CaptureState.Tracking => "65DBAF", CaptureState.Error or CaptureState.Timeout => "F77E76",
                CaptureState.Idle => "737373", _ => "F5B35B" });
            if (_page == Page.Tracking) TickTracking();
        }

        void Toast(string message, float duration = 2)
        {
            _message.text = message;
            _messageUntil = Time.unscaledTime + duration;
        }

        void Switch(Page page)
        {
            if (_hidden) HideUI(false);
            if (page != Page.Media) _mediaChosen = null;
            _page = page;
            Redraw();
        }

        void HideUI(bool hide)
        {
            _hidden = hide;
            _message.enabled = false;
            _expanded = false;
            _page = Page.None;
            Redraw();
        }

        void Update()
        {
            if (_session == null || !CanInteract) return;
            float time = Time.unscaledTime;
            if (!_hidden && _size != Rect.rect.size)
            {
                // The stage and stretched containers resize every frame. Rebuild the controls
                // once the window settles, so a resize drag does not recreate every axis row.
                if (_resizing != Rect.rect.size)
                {
                    _resizing = Rect.rect.size;
                    _resizeAt = time + .085f;
                }
                if (time >= _resizeAt || Compact(_resizing) != _compact) Redraw();
            }
            _message.enabled = time < _messageUntil && !_hidden;
            var keys = Keyboard.current;
            var focus = EventSystem.current?.currentSelectedGameObject;
            bool editing = focus && focus.TryGetComponent<InputField>(out var field) && field.isFocused;
            if (_window.Focused && keys != null && !editing)
            {
                if (keys.escapeKey.wasPressedThisFrame) HideUI(false);
                else if (keys.f10Key.wasPressedThisFrame) HideUI(!_hidden);
                else if (keys.f11Key.wasPressedThisFrame && !Application.isEditor) Screen.fullScreen = !Screen.fullScreen;
                else if (keys.ctrlKey.isPressed && keys.oKey.wasPressedThisFrame) Switch(Page.Files);
                else if (!_hidden && keys.deleteKey.wasPressedThisFrame && (_page == Page.None || _page == Page.Layers)) RemoveLayer();
                else if (keys.homeKey.wasPressedThisFrame && Selection != null) FitSelection();
            }
            if (_hidden) return;
            if (Mouse.current != null && _pointer != Mouse.current.position.ReadValue())
            {
                _pointer = Mouse.current.position.ReadValue();
                _lastMotion = time;
            }
            bool idle = _page == Page.None && !_expanded && time - _lastMotion > 2.6f && Layers.Count > 0 && !_tip.gameObject.activeSelf;
            _rail.alpha = Mathf.MoveTowards(_rail.alpha, idle ? .24f : 1f, Time.unscaledDeltaTime * 5);
            if (_page == Page.Tracking) TickTracking();
            if (time < _nextTick) return;
            _nextTick = time + .08f;
            if (_page == Page.Parameters) TickParameters();
            if (_page == Page.Channels) TickChannels();
            if (_page == Page.Animation) TickAnimation();
        }

        static bool Compact(Vector2 size) =>
            size.x < 1100 || size.y < 760 || Screen.width < 1100 || Screen.height < 760;

        static float Margin(Vector2 size) => size.x < 620 || size.y < 520 ? 8 : 18;

        const int ToolCount = 13;
        static int ToolColumns(Vector2 size) => size.x < 488 ? 7 : ToolCount;
        static float ButtonStep(Vector2 size) => Mathf.Min(52, (size.x - 2*Margin(size) - 12) / ToolColumns(size));
        static float BarHeight(Vector2 size) => ButtonStep(size) * (ToolColumns(size) == ToolCount ? 1 : 2) + 12;

        void Redraw()
        {
            _size = Rect.rect.size;
            _compact = Compact(_size);
            _edge = Margin(_size);
            if (_chrome)
            {
                _chrome.gameObject.SetActive(false);
                Destroy(_chrome.gameObject);
            }
            _popup = null;
            _led = null;
            _lastMotion = Time.unscaledTime;
            if (_hidden || _size.x < 1 || _size.y < 1) return;
            _chrome = Area(Rect, "Controls", 0, 0, 0, 0);
            Stretch(_chrome);
            if (_page == Page.None && Layers.Count == 0 && !_loading && !_restoring) Welcome();
            Navigation();
            if (_page != Page.None) PanelBody();
            _tip = Box(_chrome, "Tooltip", 0, 0, 155, 35, Bg, "rounded").rectTransform;
            _tipLabel = Label(_tip, "", 8, 0, 139, 35, 14, White, false, Center);
            _tip.gameObject.SetActive(false);
            _message.transform.SetAsLastSibling();
            RefreshReadout(_session);
        }

        void Welcome()
        {
            float width = Mathf.Min(420, _size.x - 32);
            var welcome = Area(_chrome, "Welcome", (_size.x-width)*.5f, (_size.y-154)*.5f+12, width, 154);
            Label(welcome, "Nijirank", 0, 0, width, 50, 32, White, true, Center);
            Label(welcome, _window.Supported ? L("拖入模型或图片，或从本机打开", "Drop a model or image here") :
                "INP    /    INX    /    PNG    /    JPG", 0, 50, width, 32, 15, Muted, false, Center);
            ActionButton(welcome, "Open", width/2-88, 104, 176, 44, () => Switch(Page.Files),
                L("打开模型", "Open model"), "folderOpen", Accent);
        }

        string Title(Page p) => p switch
        {
            Page.Layers => L("模型与图层", "Models & layers"),
            Page.Parameters => L("模型参数", "Parameters"),
            Page.Tracking => L("面部追踪", "Tracking"),
            Page.Display => L("显示设置", "Display"),
            Page.Animation => L("动画与物理", "Animation"),
            Page.Channels => L("表情通道", "Blend shapes"),
            Page.Language => L("语言", "Language"),
            Page.Files => L("添加模型或图片", "Add model or image"),
            Page.Background => L("舞台背景", "Stage background"),
            Page.Media => L("选择媒体文件", "Choose media"),
            Page.Audio => L("音频源", "Audio sources"),
            Page.Room => L("并行演出", "Ensemble"),
            _ => L("菜单", "Menu")
        };

        void Navigation()
        {
            bool wide = !_compact && _expanded;
            float w = wide ? 196 : 64;
            float step = _compact ? ButtonStep(_size) : 52;
            int columns = ToolColumns(_size);
            _navSize = _compact ? BarHeight(_size) : w;
            var nav = Box(_chrome, "Navigation", _edge, _edge, _compact ? step*columns+12 : w,
                _compact ? _navSize : _size.y-2*_edge, Sidebar, "rounded");
            nav.raycastTarget = true;
            _rail = nav.gameObject.AddComponent<CanvasGroup>();
            if (!_compact)
            {
                nav.rectTransform.anchorMin = Vector2.zero;
                nav.rectTransform.offsetMin = new Vector2(_edge, _edge);
                nav.rectTransform.offsetMax = new Vector2(_edge+w,-_edge);
            }

            void Item(int index, string icon, string label, Action click, bool active=false)
            {
                float bh = step-6, bw = _compact ? bh : w-18;
                float x = _compact ? 9 + (index % columns)*step : 9;
                float y = _compact ? 9 + (index / columns)*step : index == ToolCount-1 ? nav.rectTransform.rect.height-bh-10 : 10+index*step;
                var b = ActionButton(nav.transform, icon, x, y, bw, bh, click, fill: active ? Accent : Panel);
                float sz = Mathf.Min(22, bh-8);
                string tint = active ? Cyan : index == ToolCount-1 ? "E29491" : White;
                if (icon == "ensemble" || icon == "audio")
                    Symbol(b.transform, icon == "ensemble" ? 6 : 7, (bh-sz)*.5f, (bh-sz)*.5f, sz, tint);
                else Box(b.transform, "Glyph", (bh-sz)*.5f, (bh-sz)*.5f, sz, sz, tint, icon).preserveAspect = true;
                if (index == 3) _led = Box(b.transform, "Signal", bh-10, 4, 6, 6, Muted, "rounded");
                if (wide) Label(b.transform, label, 48, 0, bw-50, bh, 15, active ? Cyan : White);
                else
                {
                    var hint = b.gameObject.AddComponent<StageHint>();
                    hint.Hover = show =>
                    {
                        if (!_tip) return;
                        _tip.gameObject.SetActive(show);
                        if (!show) return;
                        _tipLabel.text = label;
                        _tip.anchoredPosition = _compact ?
                            new Vector2(Mathf.Clamp(_edge+x+(bw-155)*.5f, 4, _size.x-159), -_edge-_navSize-5) :
                            new Vector2(_edge+w+6, -_edge-y-5);
                    };
                }
            }

            void Tab(int index, string icon, Page page) => Item(index, icon, Title(page),
                () => Switch(_page == page ? Page.None : page), _page == page);
            Item(0, "menu", Title(Page.Menu), () =>
            {
                if (_compact) Switch(_page == Page.Menu ? Page.None : Page.Menu);
                else { _expanded = !_expanded; Redraw(); }
            }, wide || _page == Page.Menu);
            Tab(1, "folderOpen", Page.Layers);
            Tab(2, "tune", Page.Parameters);
            Tab(3, "watch", Page.Tracking);
            Tab(4, "movie", Page.Display);
            Tab(5, "photo", Page.Background);
            Tab(6, "play", Page.Animation);
            Tab(7, "graph", Page.Channels);
            Tab(8, "ensemble", Page.Room);
            Tab(9, "audio", Page.Audio);
            Tab(10, "language", Page.Language);
            Item(11, "fit", L("隐藏界面  F10", "Hide UI  F10"), () => HideUI(true));
            Item(12, "bin", L("移除所选", "Remove item"), RemoveLayer);
        }

        void PanelBody()
        {
            float top = _edge + (_compact ? _navSize+10 : 0);
            float left = _edge + (_compact ? 0 : _navSize+12);
            float available = _size.x-left-_edge;
            float w = Mathf.Min(available, Mathf.Clamp(.24f*_size.x, 330, 404));
            _popup = Box(_chrome, "Panel", 0, 0, 0, 0, Panel, "rounded").rectTransform;
            _popup.GetComponent<Image>().raycastTarget = true;
            _popup.anchorMin = Vector2.zero;
            _popup.offsetMin = new Vector2(left, _edge);
            _popup.offsetMax = new Vector2(left+w, -top);
            const float inset = 12;
            Label(_popup, Title(_page), inset, 0, w-2*inset-42, 54, 18, White, true);
            ActionButton(_popup, "Close", w-inset-32, 11, 32, 32, () => Switch(_page == Page.Media ? _mediaReturn : Page.None), icon: "close");
            var line = Box(_popup, "Rule", 0, 0, 0, 0, Line);
            FileBar(line.rectTransform, 0, 54, 0, 1);
            var body = Area(_popup, "Body", 0, 0, 0, 0);
            Stretch(body, inset, 68, inset, 14);
            switch (_page)
            {
                case Page.Room: ShowRoom(body); break;
                case Page.Audio: ShowAudio(body); break;
                case Page.Media: case Page.Files: ShowFiles(body); break;
                case Page.Background: ShowColorPicker(body); break;
                case Page.Parameters: ShowParameters(body); break;
                case Page.Channels: ShowChannels(body); break;
                case Page.Tracking: ShowTracking(body); break;
                case Page.Display: ShowDisplay(body); break;
                case Page.Animation: ShowAnimation(body); break;
                case Page.Layers: ShowLayers(body); break;
                case Page.Language: case Page.Menu: ShowMenu(body); break;
            }
        }
    }

    public sealed class StageHint : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        public Action<bool> Hover;
        public void OnPointerEnter(PointerEventData eventData) => Hover(true);
        public void OnPointerExit(PointerEventData eventData) => Hover(false);
    }
}
