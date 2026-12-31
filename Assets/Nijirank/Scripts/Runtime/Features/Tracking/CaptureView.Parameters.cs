using System;
using System.Collections.Generic;
using Nijirank.Rendering;
using Nijirank.Tracking;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Nijirank.Features.Tracking
{
    public sealed partial class CaptureView
    {
        sealed class AxisRow
        {
            public ModelAxis Axis;
            public RectTransform Root;
            public Slider Bar;
            public InputField Editor;
            public Text Value;
            public int Last = int.MinValue;
        }

        static readonly string[] AxisSources = ModelAxis.Sources;
        static readonly Color AxisAuto = C(Muted), AxisManual = C("F5B35B"), AxisInvalid = C("EF907A");
        readonly List<AxisRow> _axisRows = new();
        RectTransform _axisBody, _axisPanel, _axisEditor;
        PuppetModel _axisModel;
        AxisRow _editingAxis;
        Text _liveInput;

        // All rows stretch horizontally, including when the dock is resized.
        static void AxisBand(RectTransform rect, float y, float h, float left = 0, float right = 0)
        {
            rect.anchorMin = Vector2.up;
            rect.anchorMax = Vector2.one;
            rect.anchoredPosition = new Vector2(left, -y);
            rect.sizeDelta = new Vector2(-left-right, h);
        }

        RectTransform AxisScroll(RectTransform parent, float top)
        {
            var outer = Area(parent, "Scroll", 0, 0, 0, 0);
            Stretch(outer, 10, top, 10, 6);
            var viewport = Box(outer, "Viewport", 0, 0, 0, 0, Sidebar);
            Stretch(viewport.rectTransform);
            viewport.raycastTarget = true;
            viewport.gameObject.AddComponent<RectMask2D>();
            var content = Area(viewport.transform, "Rows", 0, 0, 0, 0);
            AxisBand(content, 0, 0);
            var scroll = outer.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = viewport.rectTransform;
            scroll.content = content;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 28;
            return content;
        }

        InputField AxisField(RectTransform parent, string hint, float y, float right)
        {
            var box = Box(parent, "Input", 0, 0, 0, 0, Bg, "rounded");
            AxisBand(box.rectTransform, y, 34, 10, right);
            box.raycastTarget = true;
            var field = box.gameObject.AddComponent<InputField>();
            field.targetGraphic = box;
            field.characterLimit = 80;
            field.textComponent = Label(box.transform, "", 0, 0, 0, 0, 13, White, false, TextAnchor.MiddleLeft);
            field.placeholder = Label(box.transform, hint, 0, 0, 0, 0, 13, Muted, false, TextAnchor.MiddleLeft);
            Stretch(field.textComponent.rectTransform, 8, 5, 8, 5);
            Stretch(field.placeholder.rectTransform, 8, 5, 8, 5);
            field.customCaretColor = true;
            field.caretColor = Color.white;
            field.selectionColor = C("3F727D");
            return field;
        }

        Button AxisButton(RectTransform parent, string title, float y, float left, float right, Action click)
        {
            var b = ActionButton(parent, title, 0, 0, 0, 30, click, title, size: 13);
            AxisBand((RectTransform)b.transform, y, 30, left, right);
            Stretch(b.GetComponentInChildren<Text>(true).rectTransform, 4, 0, 4);
            return b;
        }

        void ShowParameters(RectTransform body)
        {
            _axisBody = body;
            _axisModel = SelectedModel;
            _axisRows.Clear();
            _editingAxis = null;
            if (_axisPanel) Destroy(_axisPanel.gameObject);
            _axisPanel = Area(body, "Parameters", 0, 0, 0, 0);
            Stretch(_axisPanel);
            if (Selection?.Remote == true) { RemoteNotice(_axisPanel); return; }
            if (_axisModel == null || _axisModel.Axes.Count == 0)
            {
                var empty = Label(_axisPanel, L("请选择带参数的模型", "Select a rigged model"), 0, 0, 0, 0, 14, Muted, false, Center);
                Stretch(empty.rectTransform, 12, 0, 12);
                return;
            }

            var search = AxisField(_axisPanel, L("搜索参数", "Find parameter"), 8, 144);
            var reset = ActionButton(_axisPanel, "Reset mappings", -136, 8, 126, 34, () =>
            {
                foreach (var row in _axisRows)
                    if (!row.Axis.Physical) row.Axis.RestoreMapping();
                SaveStage();
                TickParameters();
            }, L("恢复默认映射", "Reset mappings"), size: 13);
            var edge = (RectTransform)reset.transform;
            edge.anchorMin = edge.anchorMax = Vector2.one;
            var list = AxisScroll(_axisPanel, 51);
            foreach (var axis in _axisModel.Axes) _axisRows.Add(AxisMeter(list, axis, true));
            var noMatch = Label(list, L("没有匹配的参数", "No matching parameters"), 0, 0, 0, 0, 13, Muted, false, Center);
            AxisBand(noMatch.rectTransform, 0, 44);
            void Filter(string term)
            {
                float y = 0;
                foreach (var row in _axisRows)
                {
                    bool show = row.Axis.Name.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0;
                    row.Root.gameObject.SetActive(show);
                    if (!show) continue;
                    AxisBand(row.Root, y, 50);
                    y += 54;
                }
                noMatch.gameObject.SetActive(y == 0);
                list.sizeDelta = new Vector2(0, y);
                list.anchoredPosition = Vector2.zero;
            }
            search.onValueChanged.AddListener(Filter);
            Filter("");
            TickParameters();
        }

        AxisRow AxisMeter(RectTransform parent, ModelAxis axis, bool canEdit)
        {
            var root = Box(parent, axis.Name, 0, 0, 0, 50, Panel, "rounded");
            var rect = root.rectTransform;
            bool edit = canEdit && !axis.Physical;
            if (edit)
            {
                root.raycastTarget = true;
                var button = root.gameObject.AddComponent<Button>();
                button.targetGraphic = root;
                button.onClick.AddListener(() => EditAxis(axis));
                var arrow = Box(rect, "Edit", -23, 7, 14, 14, Muted, "next");
                arrow.rectTransform.anchorMin = arrow.rectTransform.anchorMax = Vector2.one;
            }
            var name = Label(rect, axis.Physical ? axis.Name + L(" · 物理", " · Physics") : axis.Name,
                0, 0, 0, 0, 13, axis.Physical ? Muted : White);
            AxisBand(name.rectTransform, 1, 26, 10, edit ? 86 : 71);
            name.resizeTextForBestFit = true;
            name.resizeTextMinSize = 10;
            name.resizeTextMaxSize = 13;
            var value = Label(rect, "", edit ? -85 : -70, 1, 60, 26, 13, Muted, false, Right);
            value.rectTransform.anchorMin = value.rectTransform.anchorMax = Vector2.one;
            var track = Box(rect, "Axis", 0, 0, 0, 0, Panel);
            AxisBand(track.rectTransform, 25, 22, 10, 10);
            var line = Box(track.transform, "Line", 0, 0, 0, 0, Line);
            Stretch(line.rectTransform, 0, 9, 0, 9);
            var fill = Box(line.transform, "Level", 0, 0, 0, 0, axis.Physical ? Muted : Cyan);
            Stretch(fill.rectTransform);
            var slider = track.gameObject.AddComponent<Slider>();
            slider.transition = Selectable.Transition.None;
            slider.minValue = axis.Min;
            slider.maxValue = axis.Max;
            slider.fillRect = fill.rectTransform;
            slider.interactable = !axis.Physical;
            if (!axis.Physical)
            {
                track.raycastTarget = true;
                var handle = Box(track.transform, "Drag", 0, 0, 9, 0, White, "rounded");
                handle.rectTransform.pivot = new Vector2(.5f, .5f);
                handle.rectTransform.offsetMin = new Vector2(-4.5f, 4);
                handle.rectTransform.offsetMax = new Vector2(4.5f, -4);
                slider.handleRect = handle.rectTransform;
                slider.onValueChanged.AddListener(v => { axis.Manual = v; axis.Override = true; });
                var trigger = track.gameObject.AddComponent<EventTrigger>();
                var release = new EventTrigger.Entry {eventID = EventTriggerType.PointerUp};
                release.callback.AddListener(_ => SaveStage());
                trigger.triggers.Add(release);
                var scroll = new EventTrigger.Entry {eventID = EventTriggerType.Scroll};
                scroll.callback.AddListener(e => track.GetComponentInParent<ScrollRect>().OnScroll((PointerEventData)e));
                trigger.triggers.Add(scroll);
            }
            var editor = axis.Physical ? null : Numeric(value, slider, 3, () =>
            {
                axis.Manual = slider.value;
                axis.Override = true;
                SaveStage();
            });
            return new AxisRow { Axis = axis, Root = rect, Bar = slider, Value = value, Editor = editor };
        }

        void TickParameters()
        {
            if (!_axisBody) return;
            if (_axisModel != SelectedModel) { ShowParameters(_axisBody); return; }
            if (_editingAxis != null)
            {
                UpdateAxis(_editingAxis);
                if (_liveInput) _liveInput.text = _editingAxis.Axis.LastInput.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture);
            }
            else foreach (var row in _axisRows) UpdateAxis(row);
        }

        static void UpdateAxis(AxisRow row)
        {
            if (!row.Root || !row.Root.gameObject.activeInHierarchy) return;
            var axis = row.Axis;
            float v = axis.Override ? axis.Manual : axis.Current;
            row.Bar.SetValueWithoutNotify(v);
            int rounded = Mathf.RoundToInt(v * 1000f);
            if (rounded != row.Last && (!row.Editor || !row.Editor.isFocused))
            {
                var text = v.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture);
                if (row.Editor) row.Editor.SetTextWithoutNotify(text);
                else row.Value.text = text;
                row.Last = rounded;
            }
            row.Value.color = axis.Override ? AxisManual : axis.Source < 0 && axis.Issue != null ? AxisInvalid : AxisAuto;
        }

        void EditAxis(ModelAxis axis)
        {
            var bg = Box(_axisPanel, "Edit axis", 0, 0, 0, 0, Sidebar);
            bg.raycastTarget = true;
            _axisEditor = bg.rectTransform;
            Stretch(_axisEditor);
            Enter(_axisEditor);
            ActionButton(_axisEditor, "Parameters", 10, 8, 34, 32, () =>
            {
                _editingAxis = null;
                Destroy(bg.gameObject);
                TickParameters();
            }, icon: "back");
            var title = Label(_axisEditor, L("参数设置", "Parameter settings"), 0, 0, 0, 0, 14, White, true);
            AxisBand(title.rectTransform, 8, 32, 56, 8);
            var content = AxisScroll(_axisEditor, 48);
            _editingAxis = AxisMeter(content, axis, false);
            AxisBand(_editingAxis.Root, 0, 50);
            TickParameters();
            var range = Label(content, $"{axis.Min:0.###}    —    {axis.Max:0.###}", 0, 0, 0, 0, 12, Muted, false, Center);
            AxisBand(range.rectTransform, 51, 22);
            ActionButton(content, "Automatic", 0, 77, 100, 30, () =>
            {
                axis.Override = false;
                SaveStage();
                TickParameters();
            }, L("恢复自动", "Automatic"), size: 13);
            AxisButton(content, L("固定为默认值", "Hold default"), 77, 107, 0, () =>
            {
                axis.Manual = axis.Default;
                axis.Override = true;
                SaveStage();
                TickParameters();
            });
            Label(content, L("面捕来源", "Tracking source"), 0, 118, 160, 24, 13, Muted);
            var limits = new InputField[4];
            void RefreshLimits()
            {
                float[] values = { axis.InputLow, axis.InputHigh, axis.OutputLow, axis.OutputHigh };
                for (int i = 0; i < 4; i++)
                    limits[i].SetTextWithoutNotify(values[i].ToString("G7", System.Globalization.CultureInfo.InvariantCulture));
            }
            void ResetLimits()
            {
                axis.ResetRange();
                RefreshLimits();
                SaveStage();
            }
            string Source() => AxisTitle(axis.Source);
            Text source = null;
            source = AxisButton(content, Source(), 145, 0, 0, () => PickAxisSource(axis, () =>
            {
                source.text = Source();
                ResetLimits();
            })).GetComponentInChildren<Text>(true);
            string Inversion() => axis.Invert ? L("已反向", "Inverted") : L("正向", "Normal");
            Text direction = null;
            direction = AxisButton(content, Inversion(), 183, 0, 143, () =>
            {
                axis.Invert = !axis.Invert;
                direction.text = Inversion();
                SaveStage();
            }).GetComponentInChildren<Text>(true);
            var damping = Area(content, "Damping", -136, 183, 136, 30);
            damping.anchorMin = damping.anchorMax = Vector2.one;
            var damp = Label(damping, "", 26, 0, 84, 30, 12, Muted, false, Center);
            string Damping() => L("阻尼 ", "Damping ") + axis.Damping;
            damp.text = Damping();
            void ChangeDamping(int delta)
            {
                axis.Damping = Mathf.Clamp(axis.Damping + delta, 0, 10);
                damp.text = Damping();
                SaveStage();
            }
            ActionButton(damping, "Less", 0, 0, 26, 30, () => ChangeDamping(-1), "−");
            ActionButton(damping, "More", 110, 0, 26, 30, () => ChangeDamping(1), "+");
            Label(content, L("输入范围", "Input range"), 0, 220, 152, 26, 13, Muted);
            _liveInput = Label(content, "", -92, 220, 92, 26, 13, Cyan, false, Right);
            _liveInput.rectTransform.anchorMin = _liveInput.rectTransform.anchorMax = Vector2.one;
            Label(content, L("输出范围", "Output range"), 0, 288, 150, 26, 13, Muted);
            for (int i = 0; i < limits.Length; i++)
            {
                int index = i;
                float y = 248 + 68 * (i / 2);
                var f = limits[i] = AxisField(content, "", y, 0);
                f.gameObject.name = new[] { "Input start", "Input end", "Output start", "Output end" }[i];
                var r = (RectTransform)f.transform;
                r.anchorMin = new Vector2(i % 2 * .5f, 1);
                r.anchorMax = new Vector2(i % 2 * .5f + .5f, 1);
                r.offsetMin = new Vector2(i % 2 * 4, -y-34);
                r.offsetMax = new Vector2(i % 2 == 0 ? -4 : 0, -y);
                f.onEndEdit.AddListener(text =>
                {
                    if (!f.isActiveAndEnabled) return;
                    if (float.TryParse(text, System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out float value) && float.IsFinite(value) &&
                        (index > 1 || (Mathf.Abs(value) <= 1e6f && value != (index == 0 ? axis.InputHigh : axis.InputLow))))
                    {
                        axis.Override = false;
                        if (index == 0) axis.InputLow = value;
                        if (index == 1) axis.InputHigh = value;
                        if (index == 2) axis.OutputLow = Mathf.Clamp(value, axis.Min, axis.Max);
                        if (index == 3) axis.OutputHigh = Mathf.Clamp(value, axis.Min, axis.Max);
                        SaveStage();
                    }
                    else Toast(L("请输入有效数值，输入两端不能相同", "Use distinct, numeric input limits"));
                    RefreshLimits();
                });
            }
            RefreshLimits();
            AxisButton(content, L("重置映射范围", "Reset mapping range"), 358, 0, 0, ResetLimits);
            var tip = Label(content, L("输入两端分别对应下方输出值。超出输入范围时，输出停在相应端点。", "Input endpoints map linearly to the outputs below. Values outside the input range stop at the nearest endpoint."), 0, 0, 0, 0, 12, Muted, false, TextAnchor.UpperLeft);
            AxisBand(tip.rectTransform, 400, 66);
            content.sizeDelta = new Vector2(0, 466);
        }

        void PickAxisSource(ModelAxis axis, Action changed)
        {
            var overlay = Box(_axisEditor, "Sources", 0, 0, 0, 0, Sidebar);
            overlay.raycastTarget = true;
            var root = overlay.rectTransform;
            Stretch(root);
            var search = AxisField(root, L("搜索通道", "Find channel"), 8, 52);
            var close = ActionButton(root, "Back", -44, 8, 34, 34, () => Destroy(root.gameObject), icon: "back");
            var edge = (RectTransform)close.transform;
            edge.anchorMin = edge.anchorMax = Vector2.one;
            var list = AxisScroll(root, 50);
            var entries = new List<(int id, Text text)>();
            for (int i = -1; i < AxisSources.Length; i++)
            {
                int id = i;
                var title = AxisTitle(id);
                var button = AxisButton(list, title, 0, 0, 0, () =>
                {
                    axis.Override = false;
                    if (axis.Source != id) { axis.Source = id; changed(); }
                    else SaveStage();
                    Destroy(root.gameObject);
                });
                var text = button.GetComponentInChildren<Text>(true);
                if (id == axis.Source) text.color = C(Cyan);
                entries.Add((id, text));
            }
            void Filter(string term)
            {
                term = term.Trim();
                float y = 0;
                foreach (var (id, text) in entries)
                {
                    bool match = text.text.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        (id >= 0 && SignalMatches(id, term));
                    text.transform.parent.gameObject.SetActive(match);
                    if (!match) continue;
                    AxisBand((RectTransform)text.transform.parent, y, 30);
                    y += 34;
                }
                list.sizeDelta = new Vector2(0, y);
                list.anchoredPosition = Vector2.zero;
            }
            search.onValueChanged.AddListener(Filter);
            Filter("");
        }
    }
}
