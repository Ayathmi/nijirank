using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Nijirank.Features.Tracking
{
    public sealed partial class CaptureView
    {
        const string Bg = "161616", Sidebar = "1F1F1F", Panel = "232323", Tile = "333333",
            Line = "424242", White = "F4F4F4", Muted = "B2B2B2", Accent = "494949", Cyan = "69D9E9";
        const TextAnchor Center = TextAnchor.MiddleCenter, Right = TextAnchor.MiddleRight;
        readonly Dictionary<string, Sprite> _sprites = new();
        Font _font;

        static Color C(string hex)
        {
            ColorUtility.TryParseHtmlString("#" + hex, out var value);
            return value;
        }

        static RectTransform Area(Transform parent, string name, float x, float y, float w, float h)
        {
            var r = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            r.gameObject.layer = 5;
            r.SetParent(parent, false);
            r.pivot = r.anchorMin = r.anchorMax = Vector2.up;
            r.anchoredPosition = new Vector2(x, -y);
            r.sizeDelta = new Vector2(w, h);
            return r;
        }

        Sprite Icon(string id)
        {
            if (_sprites.TryGetValue(id, out var sprite)) return sprite;
            var t = Resources.Load<Texture2D>("NijirankUI/" + id);
            Vector4 border = id == "rounded" ? new Vector4(15, 15, 15, 15) : default;
            return _sprites[id] = Sprite.Create(t, new Rect(0, 0, t.width, t.height), Vector2.one * .5f,
                100, 0, SpriteMeshType.FullRect, border);
        }

        Image Box(Transform parent, string name, float x, float y, float w, float h, string tint, string icon = null)
        {
            var image = Area(parent, name, x, y, w, h).gameObject.AddComponent<Image>();
            image.raycastTarget = false;
            image.color = C(tint);
            if (icon != null) image.sprite = Icon(icon);
            if (icon == "rounded")
            {
                image.type = Image.Type.Sliced;
                image.pixelsPerUnitMultiplier = 1.6f;
            }
            return image;
        }

        Text Label(Transform parent, string value, float x, float y, float w, float h,
            int size = 15, string tint = White, bool bold = false, TextAnchor align = TextAnchor.MiddleLeft)
        {
            var label = Area(parent, value == "" ? "Value" : value, x, y, w, h).gameObject.AddComponent<Text>();
            label.raycastTarget = false;
            label.font = _font;
            label.fontSize = size;
            label.supportRichText = false;
            label.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            label.alignment = align;
            label.color = C(tint);
            if (value.Length > 0 && h > 0 && h <= 54)
            {
                label.resizeTextForBestFit = true;
                label.resizeTextMinSize = Mathf.Min(11, size);
                label.resizeTextMaxSize = size;
            }
            label.text = value;
            return label;
        }

        Button ActionButton(Transform parent, string name, float x, float y, float w, float h,
            Action clicked, string text = "", string icon = null, string fill = Tile, int size = 15)
        {
            var root = Box(parent, name, x, y, w, h, fill, "rounded");
            root.raycastTarget = true;
            var b = root.gameObject.AddComponent<Button>();
            b.targetGraphic = root;
            var colors = b.colors;
            colors.colorMultiplier = 1.3f;
            colors.normalColor = colors.selectedColor = new Color(.77f, .77f, .77f);
            colors.highlightedColor = Color.white;
            colors.pressedColor = new Color(.62f, .62f, .62f);
            colors.fadeDuration = .1f;
            b.colors = colors;
            b.onClick.AddListener(() => clicked());
            float start = icon == null ? 0 : 36;
            if (icon != null) Box(root.transform, "Icon", text.Length == 0 ? (w-18)/2 : 11, (h-18)/2, 18, 18, White, icon);
            if (text.Length != 0) Label(root.transform, text, start, 0, w-start, h, size,
                White, false, start == 0 ? Center : TextAnchor.MiddleLeft);
            return b;
        }

        InputField Field(Transform parent, string name, string value, string hint, float x, float y, float width, bool address)
        {
            var outline = Box(parent, name + " Border", x, y, width, 42, Line, "rounded");
            var box = Box(outline.transform, name, 1, 1, width-2, 40, Bg, "rounded");
            box.raycastTarget = true;
            var f = box.gameObject.AddComponent<InputField>();
            f.textComponent = Label(box.transform, "", 11, 0, width-24, 40, 16);
            f.placeholder = Label(box.transform, hint, 11, 0, width-24, 40, 14, "919191");
            f.targetGraphic = box;
            f.customCaretColor = true;
            f.caretColor = Color.white;
            f.selectionColor = C("3F727D");
            f.characterLimit = address ? 64 : 5;
            f.onValidateInput = (_, _, c) => c >= '0' && c <= '9' || address &&
                (c >= 'a' && c <= 'f' || c >= 'A' && c <= 'F' || c is '.' or ':' or '%' or '[' or ']') ? c : '\0';
            f.text = value;
            return f;
        }

        static void Symbol(Transform parent, int id, float x, float y, float size, string tint)
        {
            var symbol = Area(parent, "Symbol", x, y, size, size).gameObject.AddComponent<CaptureSymbol>();
            symbol.Symbol = id;
            symbol.color = C(tint);
            symbol.raycastTarget = false;
        }

        protected override void OnClosed()
        {
            Unity.Localization.LocalizationSettings.SelectedLocaleChanged -= OnLanguageChanged;
            _cli?.Dispose();
            DisposeStage();
            foreach (var sprite in _sprites.Values) Destroy(sprite);
            Destroy(_font);
        }
    }
}
