using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Nijirank.Features.Tracking
{
    public sealed partial class CaptureView
    {
        Slider AlphaStrip(float y, float height)
        {
            var hit = Box(_rows, "Alpha", 0, y, 36, height, Panel);
            hit.raycastTarget = true;
            var rail = Area(hit.transform, "Alpha gradient", 8, 8, 22, height-16);
            rail.gameObject.AddComponent<AlphaGrid>().raycastTarget = false;
            var marker = Box(rail, "Handle", 0, 0, 8, 6, "000000");
            marker.rectTransform.pivot = Vector2.one*.5f;
            var bar = Box(marker.transform, "Marker", 0, 0, 0, 0, White);
            Stretch(bar.rectTransform, 1, 1, 1, 1);
            var slider = hit.gameObject.AddComponent<Slider>();
            slider.direction = Slider.Direction.BottomToTop;
            slider.transition = Selectable.Transition.None;
            slider.handleRect = marker.rectTransform;
            slider.SetValueWithoutNotify(OutputAlpha);
            slider.onValueChanged.AddListener(SetBackgroundAlpha);
            return slider;
        }

        void ShowColorPicker(RectTransform body)
        {
            StartRows(body);
            float width = RowWidth;
            float height = Mathf.Clamp(width - 50, 180, 272);
            float top = Row(height);
            var alpha = AlphaStrip(top, height);
            var palette = Area(_rows, "HSV", 36, top, width-36, height).gameObject.AddComponent<StageColorField>();
            float y = Row(42);
            float previewWidth = Mathf.Clamp(width*.16f, 38, 62);
            var preview = Box(_rows, "Preview", 0, y, previewWidth, 42, White, "rounded");
            Label(_rows, "HEX", previewWidth, y, 43, 42, 13, Muted, false, Center);
            var hex = Field(_rows, "Hex", "", "#RRGGBB", previewWidth+43, y, width-previewWidth-143, false);
            Label(_rows, "Alpha", width-98, y, 48, 42, 13, Muted, false, Center);
            var readout = Label(_rows, "", width-50, y, 48, 42, 15, Cyan, false, Right);
            Numeric(readout, alpha, 2);
            hex.characterLimit = 7;
            hex.onValidateInput = (_, index, c) => (c == '#' && index == 0) || Uri.IsHexDigit(c) ? c : '\0';
            string[] colors = { "2B303B", "000000", "808080", "FFFFFF", "00FF00", "0000FF", "FF00FF" };
            var ticks = new Image[colors.Length];
            var channels = new InputField[3];
            float cell = (width - 12) / 3;
            y = Row(42);
            for (int i = 0; i < 3; i++)
            {
                int channel = i;
                string name = "RGB"[i].ToString();
                var field = channels[i] = Field(_rows, name, "", "", i * (cell + 6), y, cell, false);
                field.characterLimit = 3;
                Label(field.transform, name, 7, 0, 15, 40, 13, Muted, false, Center);
                field.textComponent.alignment = Right;
                Stretch(field.textComponent.rectTransform, 23, 0, 9);
                field.onEndEdit.AddListener(text =>
                {
                    if (!field.isActiveAndEnabled) return;
                    Color32 rgb = preview.color;
                    if (int.TryParse(text, out int value))
                    {
                        rgb[channel] = (byte)Mathf.Clamp(value, 0, 255);
                        Pick(rgb);
                    }
                    else field.SetTextWithoutNotify(rgb[channel].ToString());
                });
            }

            AddOutputHint();
            Heading(L("常用颜色", "Swatches"));
            float swatch = (width - 6 * (colors.Length - 1)) / colors.Length;
            y = Row(36);
            for (int i = 0; i < colors.Length; i++)
            {
                string code = colors[i];
                var button = ActionButton(_rows, code, i * (swatch + 6), y, swatch, 36,
                    () => Pick(C(code)), fill: code);
                ticks[i] = Box(button.transform, "Selected", (swatch - 16) / 2, 10, 16, 16,
                    code is "FFFFFF" or "00FF00" ? Bg : White, "check");
            }

            CustomSwatches();
            void DisplayColor(Color color)
            {
                preview.color = color;
                Color32 rgb = color;
                string code = ColorUtility.ToHtmlStringRGB(color);
                hex.SetTextWithoutNotify("#" + code);
                for (int i = 0; i < 3; i++) channels[i].SetTextWithoutNotify(rgb[i].ToString());
                for (int i = 0; i < ticks.Length; i++) ticks[i].enabled = string.IsNullOrEmpty(_layout.backdrop) && code == colors[i];
            }

            void ApplyColor(Color color)
            {
                SetBackgroundColor(color);
                DisplayColor(color);
            }

            void Pick(Color color)
            {
                palette.SetColor(color);
                ApplyColor(color);
            }

            hex.onEndEdit.AddListener(text =>
            {
                if (!hex.isActiveAndEnabled) return;
                string code = text.TrimStart('#');
                if (code.Length == 6 && ColorUtility.TryParseHtmlString("#" + code, out var color))
                    Pick(color);
                else
                {
                    hex.SetTextWithoutNotify("#" + ColorUtility.ToHtmlStringRGB(preview.color));
                    Toast(L("请输入六位颜色值，例如 #2B303B", "Enter six hex digits, e.g. #2B303B"));
                }
            });
            palette.Changed = ApplyColor;
            palette.SetColor(_clear);
            DisplayColor(_clear);
        }
    }

    // The gradient and markers share the same local coordinates for drawing and hit testing.
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class StageColorField : MaskableGraphic, IPointerDownHandler, IDragHandler, IInitializePotentialDragHandler
    {
        public Action<Color> Changed;
        float _hue, _sat, _value;
        bool _onHue;

        Rect Plane => new Rect(8, -rectTransform.rect.height + 8, rectTransform.rect.width - 52, rectTransform.rect.height - 16);
        Rect Hue => new Rect(rectTransform.rect.width - 30, Plane.y, 22, Plane.height);

        public void SetColor(Color rgb)
        {
            Color.RGBToHSV(rgb, out float hue, out float saturation, out _value);
            // Black has no saturation and grays have no hue. Preserve the user's last choice.
            if (_value > 0) _sat = saturation;
            if (saturation > 0) _hue = hue;
            SetVerticesDirty();
        }

        public void OnInitializePotentialDrag(PointerEventData e) => e.useDragThreshold = false;
        public void OnPointerDown(PointerEventData e) => Read(e, true);
        public void OnDrag(PointerEventData e) => Read(e, false);

        void Read(PointerEventData e, bool pressed)
        {
            if (e.button != PointerEventData.InputButton.Left ||
                !RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform, e.position, e.pressEventCamera, out var p)) return;
            if (pressed) _onHue = p.x >= (Plane.xMax + Hue.xMin) / 2;
            if (_onHue) _hue = Mathf.InverseLerp(Hue.yMin, Hue.yMax, p.y);
            else
            {
                _sat = Mathf.InverseLerp(Plane.xMin, Plane.xMax, p.x);
                _value = Mathf.InverseLerp(Plane.yMin, Plane.yMax, p.y);
            }
            SetVerticesDirty();
            Changed(Color.HSVToRGB(_hue, _sat, _value));
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            Rect plane = Plane, hue = Hue;
            // Sample HSV at the vertices to keep the displayed colors accurate in linear projects.
            void Gradient(Rect rect, int nx, int ny, bool hueStrip)
            {
                int stride = nx + 1;
                for (int y = 0; y <= ny; y++)
                for (int x = 0; x <= nx; x++)
                {
                    float u = (float)x / nx, v = (float)y / ny;
                    var color = hueStrip ? Color.HSVToRGB(v, 1, 1) : Color.HSVToRGB(_hue, u, v);
                    int i = mesh.currentVertCount;
                    mesh.AddVert(new Vector2(rect.x + u * rect.width, rect.y + v * rect.height), color, default);
                    if (x == 0 || y == 0) continue;
                    mesh.AddTriangle(i - stride - 1, i - 1, i);
                    mesh.AddTriangle(i, i - stride, i - stride - 1);
                }
            }
            Gradient(plane, 18, 18, false);
            Gradient(hue, 1, 72, true);
            var center = new Vector2(plane.x + _sat * plane.width, plane.y + _value * plane.height);
            void Ring(float inner, float outer, Color tint)
            {
                for (int j = 0; j <= 32; j++)
                {
                    float a = j * Mathf.PI / 16;
                    var dir = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                    int i = mesh.currentVertCount;
                    mesh.AddVert(center + dir * inner, tint, default);
                    mesh.AddVert(center + dir * outer, tint, default);
                    if (j == 0) continue;
                    mesh.AddTriangle(i - 2, i, i + 1);
                    mesh.AddTriangle(i - 2, i + 1, i - 1);
                }
            }
            Ring(4, 5, Color.black);
            Ring(5, 7, Color.white);
            Ring(7, 8, Color.black);
            void Bar(float extend, float height, Color tint)
            {
                float y = hue.y + _hue * hue.height;
                int i = mesh.currentVertCount;
                mesh.AddVert(new Vector2(hue.xMin - extend, y - height), tint, default);
                mesh.AddVert(new Vector2(hue.xMin - extend, y + height), tint, default);
                mesh.AddVert(new Vector2(hue.xMax + extend, y + height), tint, default);
                mesh.AddVert(new Vector2(hue.xMax + extend, y - height), tint, default);
                mesh.AddTriangle(i, i + 1, i + 2);
                mesh.AddTriangle(i, i + 2, i + 3);
            }
            Bar(4, 3, Color.black);
            Bar(3, 2, Color.white);
        }
    }

    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class AlphaGrid : MaskableGraphic
    {
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            var r = rectTransform.rect;
            float side = r.width / 3;
            if (side <= 0 || r.height <= 0) return;
            for (int row=0; row*side < r.height; row++)
            for (int column=0; column<3; column++)
            {
                float y = row*side, top = Mathf.Min(y+side,r.height);
                float x = r.xMin + column*side;
                Color gray = Color.white * (((row + column) & 1) == 0 ? .28f : .60f);
                gray.a = 1;
                Color a = Color.Lerp(gray,Color.white,y/r.height), b = Color.Lerp(gray,Color.white,top/r.height);
                int i = mesh.currentVertCount;
                mesh.AddVert(new Vector2(x,r.yMin+y),a,default);
                mesh.AddVert(new Vector2(x,r.yMin+top),b,default);
                mesh.AddVert(new Vector2(x+side,r.yMin+top),b,default);
                mesh.AddVert(new Vector2(x+side,r.yMin+y),a,default);
                mesh.AddTriangle(i,i+1,i+2);
                mesh.AddTriangle(i,i+2,i+3);
            }
        }
    }
}
