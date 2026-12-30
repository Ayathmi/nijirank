using System;
using System.IO;
using UnityEngine;
using UnityEngine.UI;

namespace Nijirank.Features.Tracking
{
    public sealed partial class CaptureView
    {
        RectTransform _rows;
        float RowWidth => _rows.rect.width;
        Slider _progress;
        Text _playingTime;
        Button _clipToggle;

        void StartRows(RectTransform body)
        {
            var viewport = Box(body, "Viewport", 0, 0, 0, 0, Panel);
            viewport.raycastTarget = true;
            Stretch(viewport.rectTransform);
            viewport.gameObject.AddComponent<RectMask2D>();
            _rows = Area(viewport.transform, "Rows", 0, 0, 0, 0);
            _rows.anchorMax = Vector2.one;
            var scroll = viewport.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = viewport.rectTransform;
            scroll.content = _rows;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 32;
        }

        float Row(float height = 40)
        {
            float y = _rows.sizeDelta.y;
            _rows.sizeDelta = new Vector2(0, y+height+8);
            return y;
        }

        void Heading(string text)
        {
            float h = RowWidth < 400 && text.Length > 30 ? 42 : 26;
            Label(_rows, text, 2, Row(h), RowWidth-4, h, 14, Muted);
        }

        void Choice(params (string title, Action run, bool active)[] choices)
        {
            float y = Row(), width = (RowWidth - 6 * (choices.Length-1)) / choices.Length;
            for (int i=0; i<choices.Length; i++)
            {
                var c = choices[i];
                var b = ActionButton(_rows, c.title, i*(width+6), y, width, 40, c.run,
                    c.title, null, c.active ? Accent : Tile, width < 110 ? 13 : 15);
                if (c.active) b.GetComponentInChildren<Text>().color = C(Cyan);
            }
        }

        Slider Range(string caption, float value, float min, float max, Action<float> set)
        {
            float y = Row(38);
            float label = Mathf.Min(130, RowWidth*.28f);
            Label(_rows, caption, 2, y, label, 38, 14);
            var readout = Label(_rows, "", RowWidth-64, y, 60, 38, 14, Cyan, false, Right);
            var box = Box(_rows, caption, label, y, RowWidth-label-68, 38, Panel);
            box.raycastTarget = true;
            var rail = Box(box.transform, "Track", 0, 0, 0, 0, Accent, "rounded");
            Stretch(rail.rectTransform, 6, 16, 6, 16);
            var fill = Box(rail.transform, "Fill", 0, 0, 0, 0, Cyan, "rounded");
            var handle = Box(rail.transform, "Handle", 0, 0, 12, 12, White, "rounded");
            handle.rectTransform.pivot = Vector2.one*.5f;
            var slider = box.gameObject.AddComponent<Slider>();
            slider.minValue = min;
            slider.maxValue = max;
            slider.targetGraphic = handle;
            slider.fillRect = fill.rectTransform;
            slider.handleRect = handle.rectTransform;
            slider.SetValueWithoutNotify(value);
            readout.text = value.ToString("0.00");
            slider.onValueChanged.AddListener(v => { set(v); readout.text = v.ToString("0.00"); SaveStage(); });
            return slider;
        }

        void ShowMenu(RectTransform body)
        {
            StartRows(body);
            if (_page == Page.Language)
            {
                void Language(bool english) { _layout.english = english; SaveStage(); Switch(Page.None); }
                Choice(("简体中文", () => Language(false), !_layout.english), ("English", () => Language(true), _layout.english));
                Heading(L("界面语言立即生效", "Changes apply immediately"));
                return;
            }
            foreach (var page in new[]{ Page.Layers, Page.Parameters, Page.Tracking, Page.Display, Page.Background,
                Page.Animation, Page.Channels, Page.Room, Page.Audio, Page.Language })
                Choice((Title(page), () => Switch(page), false));
        }

        void ShowLayers(RectTransform body)
        {
            StartRows(body);
            ActionButton(_rows, "Add", 0, Row(44), RowWidth, 44, () => Switch(Page.Files),
                L("添加模型或图片    Ctrl + O", "Add model or image    Ctrl + O"), "add", Accent);
            if (Layers.Count == 0) { Heading("INP    /    INX    /    PNG    /    JPG    /    JPEG"); return; }
            Heading(L("图层顺序    ·    上方优先显示", "Layers    ·    Front to back"));
            for (int i = Layers.Count-1; i >= 0; i--)
            {
                int index = i;
                var layer = Layers[i];
                float y = Row();
                var b = ActionButton(_rows, "Select", 0, y, RowWidth-48, 40, () => SelectLayer(index),
                    fill: Selection == layer ? Accent : Tile);
                var name = Label(b.transform, (layer.Remote ? "LAN  ·  " : "") + (layer.Model?.Name ?? Path.GetFileName(layer.path)), 14, 0, RowWidth-76, 40, 15,
                    layer.Model == null ? "FF9689" : Selection == layer ? Cyan : White);
                name.resizeTextForBestFit = true;
                name.resizeTextMaxSize = 15;
                name.resizeTextMinSize = 10;
                ActionButton(_rows, "Visibility", RowWidth-40, y, 40, 40,
                    () => { layer.hidden = !layer.hidden; SaveStage(); Redraw(); }, icon: layer.hidden ? "minus" : "watch");
            }
            if (Selection == null) return;
            Heading(L("所选图层", "Selected layer"));
            Choice((L("上移", "Forward"), () => MoveLayer(1), false),
                (L("下移", "Back"), () => MoveLayer(-1), false),
                (L("移除", "Remove"), RemoveLayer, false));
            if (SelectedModel == null) return;
            TransformControls();
            if (Selection.parent >= 0)
            {
                Heading(L("跟随  ", "Following  ") + Layers[Selection.parent].Model?.Name);
                Choice((L("解除关联", "Detach"), () => { Selection.parent = -1; SaveStage(); Redraw(); }, false));
            }
            Heading(L("拖动定位，滚轮缩放，按住 Ctrl 拖到另一图层可跟随", "Drag to move, scroll to zoom, Ctrl-drag onto another layer to follow it"));
        }

        void FitSelection()
        {
            TransformGroup(_layout.selected, Vector2.one*.5f, 1);
            Redraw();
        }

        void TransformControls()
        {
            Choice((L("适应窗口", "Fit"), FitSelection, false),
                   (L("水平翻转", "Mirror"), () => { Selection.mirror = !Selection.mirror; SaveStage(); Redraw(); }, Selection.mirror));
        }

        void SetBackgroundColor(Color color)
        {
            if (!string.IsNullOrEmpty(_layout.backdrop))
            {
                ReleaseBackground();
                _layout.backdrop = null;
            }
            color.a = 1;
            _clear = color;
            _layout.color = ColorUtility.ToHtmlStringRGB(color);
            UpdateSwatches();
            SaveStage();
        }

        void ShowDisplay(RectTransform body)
        {
            StartRows(body);
            Heading(L("角色显示", "Appearance"));
            if (Layers.Count == 0) Choice((Title(Page.Layers), () => Switch(Page.Layers), false));
            for (int i = 0; i < Layers.Count; i++)
            {
                int index = i;
                var actor = Layers[i];
                if (actor.Model == null) continue;
                Choice(((actor.Remote ? "LAN  ·  " : "") + actor.Model.Name, () => SelectLayer(index), actor == Selection));
                Range(L("亮度", "Brightness"), actor.light, 0, 2, v => actor.light = v);
                Range(L("透明度", "Opacity"), actor.opacity, 0, 1, v => actor.opacity = v);
            }
            if (SelectedModel != null)
            {
                Heading(L("拖动定位，滚轮缩放", "Drag to move, scroll to zoom"));
                TransformControls();
            }
            Heading(L("帧率", "Frame rate"));
            void Rate(int fps)
            {
                _layout.vSync = fps == 0;
                if (fps > 0) _layout.fps = fps;
                UpdateFrameRate();
                SaveStage();
                Redraw();
            }
            Choice(("30", () => Rate(30), !_layout.vSync && _layout.fps == 30),
                ("60", () => Rate(60), !_layout.vSync && _layout.fps == 60),
                ("120", () => Rate(120), !_layout.vSync && _layout.fps == 120),
                ("VSync", () => Rate(0), _layout.vSync));
            Choice((L("隐藏界面    F10", "Hide UI    F10"), () => HideUI(true), false));
#if !UNITY_EDITOR
            Choice((Screen.fullScreen ? L("切换为窗口", "Windowed") : L("全屏", "Full screen"),
                () => { Screen.fullScreen = !Screen.fullScreen; Switch(Page.None); }, false));
#endif
        }

        void ShowAnimation(RectTransform body)
        {
            _progress = null;
            StartRows(body);
            if (Selection?.Remote == true) { RemoteNotice(body); return; }
            var m = SelectedModel;
            if (m == null || m.IsImage)
            {
                Heading(L("选择一个带动画的模型", "Select an animated model"));
                Choice((Title(Page.Layers), () => Switch(Page.Layers), false));
                return;
            }
            Heading(m.Name + "    ·    " + m.PartCount + L(" 个部件", " parts"));
            void Changed() { SaveStage(); Redraw(); }
            Choice((m.Playing ? L("暂停时间", "Pause clock") : L("继续时间", "Resume clock"),
                () => { m.Playing = !m.Playing; Changed(); }, m.Playing),
                (L("重播", "Restart"), () => { m.TimeSeconds = m.ClipTime = 0; m.Playing = true; m.ClipPlaying = m.ClipIndex >= 0; Changed(); }, false),
                (L("物理", "Physics"), () => { m.Physics = !m.Physics; Changed(); }, m.Physics));
            Range(L("播放速度", "Speed"), m.Speed, .1f, 3, v => m.Speed = v);
            Heading(L("模型动画", "Embedded clips"));
            if (m.Clips.Count == 0)
            {
                Heading(L("无关键帧片段。模型仍可由面捕驱动。", "No clips. Face input can still animate the model."));
                Choice((Title(Page.Parameters), () => Switch(Page.Parameters), false));
                return;
            }
            for (int i=0; i<m.Clips.Count; i++)
            {
                int index = i;
                Choice((m.Clips[i].Name, () => {
                    m.ClipIndex = index;
                    m.ClipTime = 0;
                    m.ClipPlaying = true;
                    Changed();
                }, m.ClipIndex == i));
            }
            if (m.ClipIndex < 0) return;
            float duration = m.Clips[m.ClipIndex].Duration;
            _progress = Range(L("时间", "Seconds"), m.ClipTime, 0, duration, t => m.ClipTime=t);
            var labels = _rows.GetComponentsInChildren<Text>();
            _playingTime = labels[labels.Length-1];
            Choice((L("播放", "Play"), () => {
                if (m.ClipTime >= duration) m.ClipTime = 0;
                m.ClipPlaying = !m.ClipPlaying; SaveStage(); TickAnimation();
            }, false), (L("停止", "Stop"), () => { m.ClipPlaying=false; m.ClipIndex=-1; Changed(); }, false),
            (L("循环", "Loop"), () => { m.Loop = !m.Loop; Changed(); }, m.Loop));
            _clipToggle = _rows.GetChild(_rows.childCount-3).GetComponent<Button>();
            TickAnimation();
        }

        void TickAnimation()
        {
            var m = SelectedModel;
            if (!_progress || m == null || m.ClipIndex < 0) return;
            _clipToggle.GetComponentInChildren<Text>().text = m.ClipPlaying ? L("暂停", "Pause") : L("播放", "Play");
            _progress.SetValueWithoutNotify(m.ClipTime);
            _playingTime.text = m.ClipTime.ToString("0.00");
        }
    }
}
