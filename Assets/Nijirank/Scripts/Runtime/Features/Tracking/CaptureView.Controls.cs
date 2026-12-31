using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;

namespace Nijirank.Features.Tracking
{
    public sealed partial class CaptureView
    {
        RectTransform _bubble, _flyout;
        bool _hideTipShown;
        Page _drawnPage;
        bool _wasHidden, _wasExpanded;

        Button Switch(Transform parent, string name, float x, float y, bool state, Action<bool> changed)
        {
            Image track = null, dot = null;
            void Draw()
            {
                track.color = C(state ? Cyan : Accent);
                dot.color = C(state ? Bg : White);
                dot.rectTransform.anchoredPosition = new Vector2(state ? 23 : 3, -3);
            }
            var button = ActionButton(parent, name, x, y, 44, 24, () =>
            {
                state = !state;
                Draw();
                changed(state);
            });
            track = button.GetComponent<Image>();
            track.pixelsPerUnitMultiplier = 1.25f;
            dot = Box(track.transform, "Knob", 0, 3, 18, 18, White, "rounded");
            Draw();
            return button;
        }

        void SwitchRow(string label, bool state, Action<bool> changed)
        {
            float y = Row(32);
            Label(_rows, label, 2, y, RowWidth-56, 32);
            Switch(_rows, label, RowWidth-46, y+4, state, changed);
        }

        RectTransform Popover(RectTransform host, RectTransform anchor, float w, float h, string name)
        {
            var corners = new Vector3[4];
            anchor.GetWorldCorners(corners);
            var origin = host.rect;
            Vector2 lo = host.InverseTransformPoint(corners[0]), hi = host.InverseTransformPoint(corners[2]);
            float x = (lo.x + hi.x - w)*.5f - origin.xMin;
            float y = origin.yMax - lo.y + 6;
            if (y+h > origin.height - 4) y = origin.yMax-hi.y-h-6;
            var box = Box(host, name, Mathf.Clamp(x, 4, Mathf.Max(4,origin.width-w-4)),
                Mathf.Clamp(y, 4, Mathf.Max(4,origin.height-h-4)), w, h, Bg, "rounded");
            if (anchor == Rect)
                box.rectTransform.anchoredPosition = new Vector2((origin.width-w)/2, -origin.height+74);
            Enter(box.rectTransform);
            return box.rectTransform;
        }

        void Bubble(RectTransform anchor, string message)
        {
            if (_bubble) Destroy(_bubble.gameObject);
            float w = Mathf.Min(Rect.rect.width-16, Mathf.Max(110, message.Length * 15+24));
            _bubble = Popover(Rect, anchor, w, 38, "Notice");
            Label(_bubble, message, 8, 0, w-16, 38, 14, White, false, Center);
            Destroy(_bubble.gameObject, 1.6f);
        }

        void Flyout(RectTransform anchor, params (string title, string icon, Action action)[] items)
        {
            if (_flyout) Destroy(_flyout.gameObject);
            var dismiss = Box(_chrome, "Dismiss", 0, 0, 0, 0, "00000000");
            _flyout = dismiss.rectTransform;
            Stretch(_flyout);
            dismiss.raycastTarget = true;
            void Close() { if (dismiss) Destroy(dismiss.gameObject); }
            dismiss.gameObject.AddComponent<Button>().onClick.AddListener(Close);
            float width = Mathf.Min(230, _size.x-20);
            var card = Popover(_flyout, anchor, width, items.Length*42+10, "Actions");
            for (int i=0; i<items.Length; i++)
            {
                var item = items[i];
                ActionButton(card, item.title, 7, 7+i*42, width-14, 38, () =>
                {
                    Close();
                    item.action();
                }, item.title, item.icon, Tile, 14);
            }
        }

        static void Enter(RectTransform rect) => rect.gameObject.AddComponent<PanelMotion>().Begin(false);

        // The text remains a plain readout until focused. Slider events are the single write path.
        InputField Numeric(Text label, Slider slider, int precision, Action commit = null)
        {
            var r = label.rectTransform;
            var hit = Box(r.parent, "Edit value", 0, 0, 0, 0, "00000000");
            var t = hit.rectTransform;
            t.anchorMin = r.anchorMin;
            t.anchorMax = r.anchorMax;
            t.pivot = r.pivot;
            t.sizeDelta = r.sizeDelta;
            t.anchoredPosition = r.anchoredPosition;
            hit.raycastTarget = true;
            r.SetParent(t, false);
            Stretch(r);
            var field = hit.gameObject.AddComponent<InputField>();
            field.targetGraphic = hit;
            field.textComponent = label;
            field.characterLimit = 16;
            field.customCaretColor = true;
            field.caretColor = Color.white;
            field.selectionColor = C("3F727D");
            field.onValidateInput = (_, _, c) => c is >= '0' and <= '9' or '-' or '.' ? c : c == ',' ? '.' : (char)0;
            string format = precision == 3 ? "0.000" : "0.00";
            void Show(float v) => field.SetTextWithoutNotify(v.ToString(format, CultureInfo.InvariantCulture));
            Show(slider.value);
            slider.onValueChanged.AddListener(v => { if (!field.isFocused) Show(v); });
            bool edited = false;
            field.onValueChanged.AddListener(_ => edited = true);
            field.onEndEdit.AddListener(s =>
            {
                if (!field.isActiveAndEnabled || !slider) return;
                bool submit = edited && !field.wasCanceled;
                edited = false;
                if (submit && float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) && float.IsFinite(v))
                {
                    slider.value = v;
                    commit?.Invoke();
                }
                Show(slider.value);
            });
            return field;
        }
    }

    internal sealed class PanelMotion : MonoBehaviour
    {
        CanvasGroup _group;
        RectTransform _target;
        Vector2 _rest;
        float _progress;
        bool _closing;
        public void Begin(bool closing)
        {
            _closing = closing;
            _target = (RectTransform)transform;
            _rest = _target.anchoredPosition;
            if (!TryGetComponent(out _group)) _group = gameObject.AddComponent<CanvasGroup>();
            if (closing) _group.interactable = _group.blocksRaycasts = false;
            else _group.alpha = 0;
        }
        void Update()
        {
            _progress = Mathf.Min(1, _progress + Time.unscaledDeltaTime / (_closing ? .09f : .15f));
            float t = _closing ? 1-_progress : 1-Mathf.Pow(1-_progress, 3);
            _group.alpha = t;
            _target.anchoredPosition = _rest + Vector2.down * ((1-t)*9);
            if (_progress >= 1)
            {
                if (_closing) Destroy(gameObject);
                else Destroy(this);
            }
        }
    }
}
