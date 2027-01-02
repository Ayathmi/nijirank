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
        InputField _playingTime, _rangeEditor;
        StageLayer _expandedLayer;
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
            _rangeEditor = Numeric(readout, slider, 2);
            slider.onValueChanged.AddListener(v => { set(v); SaveStage(); });
            return slider;
        }

        void ShowMenu(RectTransform body)
        {
            StartRows(body);
            if (_page == Page.Language)
            {
                LanguageChoices();
                return;
            }
            foreach (var page in new[]{ Page.Layers, Page.Parameters, Page.Tracking, Page.Display, Page.Background,
                Page.Animation, Page.Channels, Page.Room, Page.Audio, Page.Language })
                Choice((Title(page), () => Switch(page), false));
        }

        void ShowLayers(RectTransform body)
        {
            StartRows(body);
            ActionButton(_rows, "Add", 0, Row(44), RowWidth, 44, BrowseModel,
                L("options.AddModelShortcut"), "add", Accent);
            ActionButton(_rows, "Library", 0, Row(), RowWidth, 40, () => Switch(Page.Library),
                Title(Page.Library), "folderOpen");
            if (Layers.Count == 0) return;
            Heading(L("options.LayerOrder"));
            for (int i = Layers.Count-1; i >= 0; i--)
            {
                int index = i;
                var layer = Layers[i];
                float y = Row();
                var b = ActionButton(_rows, "Select", 0, y, RowWidth-94, 40, () =>
                {
                    if (Selection != layer) _expandedLayer = null;
                    SelectLayer(index);
                }, fill: Selection == layer ? Accent : Tile);
                var name = Label(b.transform, (layer.Remote ? "LAN  ·  " : "") + (layer.Model?.Name ?? Path.GetFileName(layer.path)),
                    10, 0, RowWidth-112, 40, 15, layer.Model == null ? "FF9689" : Selection == layer ? Cyan : White);
                name.resizeTextForBestFit = true;
                name.resizeTextMaxSize = 15;
                name.resizeTextMinSize = 10;
                ActionButton(_rows, "Visibility", RowWidth-87, y, 40, 40,
                    () => { layer.hidden = !layer.hidden; SaveStage(); Redraw(); }, icon: layer.hidden ? "minus" : "watch");
                bool expanded = _expandedLayer == layer && Selection == layer;
                var arrow = ActionButton(_rows, "Layer controls", RowWidth-40, y, 40, 40, () =>
                {
                    _expandedLayer = expanded ? null : layer;
                    _layout.selected = index;
                    SaveStage();
                    Redraw();
                }, icon: "next");
                var glyph = (RectTransform)arrow.transform.GetChild(0);
                glyph.pivot = Vector2.one*.5f;
                glyph.anchoredPosition = new Vector2(20,-20);
                glyph.localEulerAngles = new Vector3(0,0,expanded ? 90 : -90);
                if (!expanded) continue;
                Choice((L("options.Forward"), () => MoveLayer(1), false),
                    (L("options.Back"), () => MoveLayer(-1), false),
                    (L("common.Remove"), RemoveLayer, false));
                if (layer.Model == null) continue;
                TransformControls();
                if (layer.parent >= 0)
                {
                    Heading(L("common.Following") + Layers[layer.parent].Model?.Name);
                    Choice((L("options.Detach"), () => { layer.parent = -1; SaveStage(); Redraw(); }, false));
                }
            }
        }

        void FitSelection()
        {
            _moving = null;
            _drag = -1;
            TransformGroup(_layout.selected, Vector2.one*.5f, 1);
            Redraw();
        }

        void TransformControls()
        {
            Choice((L("options.Fit"), FitSelection, false),
                   (L("options.Mirror"), () => { Selection.mirror = !Selection.mirror; SaveStage(); Redraw(); }, Selection.mirror));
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
            Heading(L("options.Appearance"));
            if (Layers.Count == 0) Choice((Title(Page.Layers), () => Switch(Page.Layers), false));
            for (int i = 0; i < Layers.Count; i++)
            {
                int index = i;
                var actor = Layers[i];
                if (actor.Model == null) continue;
                Choice(((actor.Remote ? "LAN  ·  " : "") + actor.Model.Name, () => SelectLayer(index), actor == Selection));
                Range(L("options.Brightness"), actor.light, 0, 2, v => actor.light = v);
                Range(L("options.Opacity"), actor.opacity, 0, 1, v => actor.opacity = v);
            }
            if (SelectedModel != null) TransformControls();
            WindowSettings();
            Heading(L("common.FrameRate"));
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
            Choice((L("options.HideUiWide"), () => HideUI(true), false));
            LauncherSettings();
        }

        string _launcherPath;

        void LauncherSettings()
        {
            Heading(L("launcher.title"));
            _launcherPath = ReadLauncherPath();
            float width = RowWidth;
            var field = Box(_rows, "Registered installation", 0, _rows.sizeDelta.y, width, 0, Bg, "rounded");
            var label = Label(field.transform, _launcherPath ?? "", 10, 0, width - 20, 0, 14);
            float height = Mathf.Max(40, Mathf.Ceil(label.preferredHeight) + 16);
            Row(height);
            field.rectTransform.sizeDelta = new Vector2(width, height);
            label.rectTransform.sizeDelta = new Vector2(width - 20, height);
            float y = Row(), half = (width - 6) / 2;
            ActionButton(_rows, "Register", 0, y, half, 40, () => ChangeLauncher(true),
                L("launcher.register"), fill: Accent).interactable = !Application.isEditor;
            ActionButton(_rows, "Unregister", half + 6, y, half, 40, () => ChangeLauncher(false),
                L("launcher.remove")).interactable = !Application.isEditor;
        }

        static string ReadLauncherPath()
        {
            try { return DesktopLauncher.Target(); }
            catch (Exception error) { Debug.LogException(error); return null; }
        }

        void ChangeLauncher(bool enable)
        {
            try { DesktopLauncher.Set(enable); }
            catch (Exception error) { Debug.LogException(error); }
            Redraw();
        }

        void OnApplicationFocus(bool focused)
        {
            if (focused && _layout != null && _page == Page.Display && _launcherPath != ReadLauncherPath())
                Redraw();
        }

        void WindowSettings()
        {
            Heading(L("options.WindowSize"));
            float y = Row(42), width = (RowWidth-94)/2;
            int w = Screen.fullScreen ? _layout.windowWidth : Screen.width;
            int h = Screen.fullScreen ? _layout.windowHeight : Screen.height;
            var x = Field(_rows, "Width", w.ToString(), "", 0, y, width, false);
            Label(_rows, "×", width, y, 22, 42, 15, Muted, false, Center);
            var z = Field(_rows, "Height", h.ToString(), "", width+22, y, width, false);
            ActionButton(_rows, "Resize", RowWidth-64, y, 64, 42, () =>
            {
                if (!int.TryParse(x.text, out int a) || !int.TryParse(z.text, out int b) ||
                    a < 320 || b < 240 || a > SystemInfo.maxTextureSize || b > SystemInfo.maxTextureSize)
                {
                    Bubble((RectTransform)x.transform, L("options.InvalidWindowSize"));
                    return;
                }
                SetWindow(a,b);
            }, L("options.Apply"), fill: Accent);
            Choice(((Screen.fullScreen ? L("options.Windowed") : L("options.FullScreen")) + "    F11",
                ToggleFullscreen, Screen.fullScreen));
        }

        void SetWindow(int w, int h)
        {
            if (Application.isEditor) { Toast(L("options.AvailableInTheDesktopApp")); return; }
            _layout.windowWidth = w;
            _layout.windowHeight = h;
            SaveStage();
            Screen.SetResolution(w, h, FullScreenMode.Windowed);
        }

        void ToggleFullscreen()
        {
            if (Application.isEditor) { Toast(L("options.AvailableInTheDesktopApp")); return; }
            if (Screen.fullScreen) SetWindow(_layout.windowWidth, _layout.windowHeight);
            else
            {
                _layout.windowWidth = Screen.width;
                _layout.windowHeight = Screen.height;
                SaveStage();
                var monitor = Screen.mainWindowDisplayInfo;
                Screen.SetResolution(monitor.width, monitor.height, FullScreenMode.FullScreenWindow);
            }
        }

        void ShowAnimation(RectTransform body)
        {
            _progress = null;
            StartRows(body);
            if (Selection?.Remote == true) { RemoteNotice(body); return; }
            var m = SelectedModel;
            if (m == null || m.IsImage)
            {
                Heading(L("options.SelectAnAnimatedModel"));
                Choice((Title(Page.Layers), () => Switch(Page.Layers), false));
                return;
            }
            Heading(m.Name + "    ·    " + m.PartCount + L("options.Parts"));
            void Changed() { SaveStage(); Redraw(); }
            SwitchRow(L("options.PauseClock"), !m.Playing, paused => { m.Playing = !paused; SaveStage(); });
            SwitchRow(L("options.Physics"), m.Physics, enabled => { m.Physics = enabled; SaveStage(); });
            Choice((L("options.Restart"), () => { m.TimeSeconds = m.ClipTime = 0; m.Playing = true; m.ClipPlaying = m.ClipIndex >= 0; Changed(); }, false));
            Range(L("options.Speed"), m.Speed, .1f, 3, v => m.Speed = v);
            Heading(L("options.EmbeddedClips"));
            if (m.Clips.Count == 0)
            {
                Heading(L("options.NoClips"));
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
            _progress = Range(L("options.Seconds"), m.ClipTime, 0, duration, t => m.ClipTime=t);
            _playingTime = _rangeEditor;
            Choice((L("common.Play"), () => {
                if (m.ClipTime >= duration) m.ClipTime = 0;
                m.ClipPlaying = !m.ClipPlaying; SaveStage(); TickAnimation();
            }, false), (L("common.Stop"), () => { m.ClipPlaying=false; m.ClipIndex=-1; Changed(); }, false),
            (L("common.Loop"), () => { m.Loop = !m.Loop; Changed(); }, m.Loop));
            _clipToggle = _rows.GetChild(_rows.childCount-3).GetComponent<Button>();
            TickAnimation();
        }

        void TickAnimation()
        {
            var m = SelectedModel;
            if (!_progress || m == null || m.ClipIndex < 0) return;
            _clipToggle.GetComponentInChildren<Text>().text = m.ClipPlaying ? L("common.Pause") : L("common.Play");
            _progress.SetValueWithoutNotify(m.ClipTime);
            if (!_playingTime.isFocused) _playingTime.SetTextWithoutNotify(m.ClipTime.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
        }
    }
}
