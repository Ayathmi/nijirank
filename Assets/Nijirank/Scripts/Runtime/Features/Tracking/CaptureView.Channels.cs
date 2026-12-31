using System;
using System.Globalization;
using Nijirank.Tracking;
using UnityEngine;
using UnityEngine.UI;

namespace Nijirank.Features.Tracking
{
    public sealed partial class CaptureView
    {
        // The first 52 entries follow FaceChannel. Keep its keys searchable in all locales.
        static readonly (string cn, string ja, string ko, string tw)[] SignalLabels =
        {
            ("左眼眨眼", "左目を閉じる", "왼눈 깜빡임", "左眼眨眼"),
            ("左眼下看", "左目を下へ", "왼눈 아래 보기", "左眼向下看"),
            ("左眼内看", "左目を内側へ", "왼눈 안쪽 보기", "左眼向內看"),
            ("左眼外看", "左目を外側へ", "왼눈 바깥쪽 보기", "左眼向外看"),
            ("左眼上看", "左目を上へ", "왼눈 위 보기", "左眼向上看"),
            ("左眼眯眼", "左目を細める", "왼눈 찡그림", "左眼瞇眼"),
            ("左眼睁大", "左目を見開く", "왼눈 크게 뜨기", "左眼睜大"),
            ("右眼眨眼", "右目を閉じる", "오른눈 깜빡임", "右眼眨眼"),
            ("右眼下看", "右目を下へ", "오른눈 아래 보기", "右眼向下看"),
            ("右眼内看", "右目を内側へ", "오른눈 안쪽 보기", "右眼向內看"),
            ("右眼外看", "右目を外側へ", "오른눈 바깥쪽 보기", "右眼向外看"),
            ("右眼上看", "右目を上へ", "오른눈 위 보기", "右眼向上看"),
            ("右眼眯眼", "右目を細める", "오른눈 찡그림", "右眼瞇眼"),
            ("右眼睁大", "右目を見開く", "오른눈 크게 뜨기", "右眼睜大"),
            ("下颌前移", "あごを前へ", "턱 앞으로", "下顎前移"),
            ("下颌右移", "あごを右へ", "턱 오른쪽으로", "下顎右移"),
            ("下颌左移", "あごを左へ", "턱 왼쪽으로", "下顎左移"),
            ("张嘴", "口を開く", "입 벌리기", "張嘴"),
            ("闭嘴", "口を閉じる", "입 다물기", "閉嘴"),
            ("嘴唇收圆", "口を丸める", "입술 둥글게", "嘴唇收圓"),
            ("噘嘴", "口をすぼめる", "입술 내밀기", "噘嘴"),
            ("嘴向左", "口を左へ", "입 왼쪽으로", "嘴向左"),
            ("嘴向右", "口を右へ", "입 오른쪽으로", "嘴向右"),
            ("左嘴角微笑", "左の口角を上げる", "왼쪽 미소", "左嘴角微笑"),
            ("右嘴角微笑", "右の口角を上げる", "오른쪽 미소", "右嘴角微笑"),
            ("左嘴角下垂", "左の口角を下げる", "왼쪽 입꼬리 내리기", "左嘴角下垂"),
            ("右嘴角下垂", "右の口角を下げる", "오른쪽 입꼬리 내리기", "右嘴角下垂"),
            ("左酒窝", "左のえくぼ", "왼쪽 보조개", "左酒窩"),
            ("右酒窝", "右のえくぼ", "오른쪽 보조개", "右酒窩"),
            ("左嘴角拉伸", "左の口角を引く", "왼쪽 입꼬리 당기기", "左嘴角拉伸"),
            ("右嘴角拉伸", "右の口角を引く", "오른쪽 입꼬리 당기기", "右嘴角拉伸"),
            ("下唇内卷", "下唇を巻き込む", "아랫입술 말기", "下唇內捲"),
            ("上唇内卷", "上唇を巻き込む", "윗입술 말기", "上唇內捲"),
            ("下唇上提", "下唇を上げる", "아랫입술 올리기", "下唇上提"),
            ("上唇上提", "上唇を上げる", "윗입술 올리기", "上唇上提"),
            ("左抿嘴", "唇の左側を結ぶ", "왼쪽 입술 누르기", "左側抿嘴"),
            ("右抿嘴", "唇の右側を結ぶ", "오른쪽 입술 누르기", "右側抿嘴"),
            ("左下唇下拉", "下唇の左を下げる", "왼쪽 아랫입술 내리기", "左下唇下拉"),
            ("右下唇下拉", "下唇の右を下げる", "오른쪽 아랫입술 내리기", "右下唇下拉"),
            ("左上唇上提", "上唇の左を上げる", "왼쪽 윗입술 올리기", "左上唇上提"),
            ("右上唇上提", "上唇の右を上げる", "오른쪽 윗입술 올리기", "右上唇上提"),
            ("左眉下压", "左眉を下げる", "왼쪽 눈썹 내리기", "左眉下壓"),
            ("右眉下压", "右眉を下げる", "오른쪽 눈썹 내리기", "右眉下壓"),
            ("眉心上提", "眉頭を上げる", "눈썹 안쪽 올리기", "眉心上提"),
            ("左眉梢上提", "左眉尻を上げる", "왼쪽 눈썹 끝 올리기", "左眉梢上提"),
            ("右眉梢上提", "右眉尻を上げる", "오른쪽 눈썹 끝 올리기", "右眉梢上提"),
            ("鼓腮", "頬を膨らませる", "볼 부풀리기", "鼓腮"),
            ("左颊上提", "左頬を上げる", "왼쪽 볼 올리기", "左頰上提"),
            ("右颊上提", "右頬を上げる", "오른쪽 볼 올리기", "右頰上提"),
            ("左皱鼻", "鼻の左を寄せる", "왼쪽 코 찡그리기", "左側皺鼻"),
            ("右皱鼻", "鼻の右を寄せる", "오른쪽 코 찡그리기", "右側皺鼻"),
            ("吐舌", "舌を出す", "혀 내밀기", "吐舌"),
            // The remaining entries in ModelAxis.Sources are pose axes, not expression weights.
            ("头部偏航", "頭のヨー", "머리 좌우 회전", "頭部偏航"),
            ("头部俯仰", "頭のピッチ", "머리 상하 회전", "頭部俯仰"),
            ("头部侧倾", "頭のロール", "머리 기울기", "頭部側傾"),
            ("面部位置 X", "顔の位置 X", "얼굴 위치 X", "臉部位置 X"),
            ("面部位置 Y", "顔の位置 Y", "얼굴 위치 Y", "臉部位置 Y"),
            ("面部位置 Z", "顔の位置 Z", "얼굴 위치 Z", "臉部位置 Z"),
            ("左眼旋转 X", "左目の回転 X", "왼눈 회전 X", "左眼旋轉 X"),
            ("左眼旋转 Y", "左目の回転 Y", "왼눈 회전 Y", "左眼旋轉 Y"),
            ("右眼旋转 X", "右目の回転 X", "오른눈 회전 X", "右眼旋轉 X"),
            ("右眼旋转 Y", "右目の回転 Y", "오른눈 회전 Y", "右眼旋轉 Y"),
        };

        string AxisTitle(int index)
        {
            if (index < 0) return L("模型默认", "Model default");
            string key = AxisSources[index];
            if (_layout.language == 1) return key;
            var label = SignalLabels[index];
            string name = _layout.language switch { 2 => label.ja, 3 => label.ko, 4 => label.tw, _ => label.cn };
            return name + "    " + key;
        }

        static bool SignalMatches(int index, string query)
        {
            var label = SignalLabels[index];
            return AxisSources[index].IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                label.cn.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                label.ja.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                label.ko.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                label.tw.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // UGUI Text needs strings. Reuse labels for weights, signed integers and
        // decimal suffixes, so moving all channels does not format numbers each frame.
        static readonly string[] SignalPercents = SignalStrings(101, 0, "0'%'");
        static readonly string[] SignalIntegers = SignalStrings(721, -360, "0");
        static readonly string[] SignalFractions = SignalStrings(1000, 0, "'.'000");
        static string[] SignalStrings(int count, int offset, string format)
        {
            var labels = new string[count];
            for (int i = 0; i < count; i++) labels[i] = (i + offset).ToString(format, CultureInfo.InvariantCulture);
            return labels;
        }

        sealed class SignalMeter
        {
            public RectTransform Row, Fill;
            public Text Value;
            public float Level = -1f;
            public int Percent = -1;
        }

        readonly SignalMeter[] _signalMeters = new SignalMeter[FaceFrame.ChannelCount];
        readonly Text[] _signalDigits = new Text[24];
        RectTransform _signalPanel, _signalContent, _signalPose;
        Text _signalCount, _signalFace, _signalKey, _signalEmpty;
        InputField _signalSearch;
        int _signalColumns, _previousKey;

        void ShowChannels(RectTransform body)
        {
            if (_signalPanel) Destroy(_signalPanel.gameObject);
            _signalPanel = Area(body, "Tracking data", 0, 0, 0, 0);
            Stretch(_signalPanel);
            var input = Box(_signalPanel, "Search channels", 0, 0, 0, 0, Bg, "rounded");
            SignalBand(input.rectTransform, 8, 34, 10, 82);
            input.raycastTarget = true;
            _signalSearch = input.gameObject.AddComponent<InputField>();
            _signalSearch.targetGraphic = input;
            _signalSearch.characterLimit = 64;
            _signalSearch.textComponent = Label(input.transform, "", 0, 0, 0, 0, 13);
            _signalSearch.placeholder = Label(input.transform, L("搜索表情通道", "Search channels"), 0, 0, 0, 0, 13, Muted);
            Stretch(_signalSearch.textComponent.rectTransform, 10, 0, 8);
            Stretch(_signalSearch.placeholder.rectTransform, 10, 0, 8);
            _signalSearch.customCaretColor = true;
            _signalSearch.caretColor = Color.white;
            _signalCount = Label(_signalPanel, "", -78, 8, 66, 34, 13, Muted, false, Right);
            _signalCount.rectTransform.anchorMin = _signalCount.rectTransform.anchorMax = Vector2.one;

            var outer = Area(_signalPanel, "Channels", 0, 0, 0, 0);
            Stretch(outer, 10, 50, 8, 6);
            var scroll = outer.gameObject.AddComponent<ScrollRect>();
            var view = Box(outer, "Viewport", 0, 0, 0, 0, Sidebar);
            view.raycastTarget = true;
            Stretch(view.rectTransform, 0, 0, 10);
            view.gameObject.AddComponent<RectMask2D>();
            scroll.viewport = view.rectTransform;
            scroll.content = _signalContent = Area(view.transform, "Live channels", 0, 0, 0, 0);
            _signalContent.anchorMax = Vector2.one;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 30;
            var rail = Area(outer, "Scroll", 0, 0, 0, 0);
            rail.anchorMin = Vector2.right;
            rail.anchorMax = Vector2.one;
            rail.offsetMin = new Vector2(-6, 0);
            rail.offsetMax = Vector2.zero;
            var bar = rail.gameObject.AddComponent<Scrollbar>();
            var thumb = Box(rail, "Thumb", 0, 0, 0, 0, Accent, "rounded");
            thumb.raycastTarget = true;
            bar.handleRect = thumb.rectTransform;
            bar.targetGraphic = thumb;
            bar.direction = Scrollbar.Direction.BottomToTop;
            scroll.verticalScrollbar = bar;
            scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;

            BuildSignalPose();
            for (int i = 0; i < _signalMeters.Length; i++)
            {
                var row = Box(_signalContent, AxisSources[i], 0, 0, 0, 0, Panel, "rounded").rectTransform;
                var title = Label(row, AxisTitle(i), 0, 0, 0, 0, 12);
                SignalBand(title.rectTransform, 0, 25, 9, 48);
                title.resizeTextForBestFit = true;
                title.resizeTextMinSize = 9;
                title.resizeTextMaxSize = 12;
                var number = Label(row, "", -46, 0, 37, 25, 12, Muted, false, Right);
                number.rectTransform.anchorMin = number.rectTransform.anchorMax = Vector2.one;
                var line = Box(row, "Range", 0, 0, 0, 0, Line);
                SignalBand(line.rectTransform, 25, 3, 9, 9);
                var level = Box(line.transform, "Weight", 0, 0, 0, 0, "D5D5D5").rectTransform;
                Stretch(level);
                _signalMeters[i] = new SignalMeter { Row = row, Fill = level, Value = number };
            }
            _signalEmpty = Label(_signalContent, L("没有匹配的通道", "No matching channels"), 0, 0, 0, 0, 13, Muted, false, Center);
            SignalBand(_signalEmpty.rectTransform, 0, 42);
            _signalSearch.onValueChanged.AddListener(FilterSignals);
            FilterSignals("");
            TickChannels();
        }

        static void SignalBand(RectTransform r, float y, float h, float left = 0, float right = 0)
        {
            r.anchorMin = Vector2.up;
            r.anchorMax = Vector2.one;
            r.offsetMin = new Vector2(left, -y - h);
            r.offsetMax = new Vector2(-right, -y);
        }

        void BuildSignalPose()
        {
            _signalPose = Box(_signalContent, "Face pose", 0, 0, 0, 0, Panel, "rounded").rectTransform;
            SignalBand(_signalPose, 0, 151);
            _signalFace = Label(_signalPose, "", 10, 1, 132, 28, 13, White, true);
            var key = Label(_signalPose, L("热键", "Hotkey"), -110, 1, 58, 28, 12, Muted, false, Right);
            key.rectTransform.anchorMin = key.rectTransform.anchorMax = Vector2.one;
            _signalKey = Label(_signalPose, "", -50, 1, 39, 28, 12, White, false, Right);
            _signalKey.rectTransform.anchorMin = _signalKey.rectTransform.anchorMax = Vector2.one;
            _previousKey = int.MinValue;
            SignalBand(Box(_signalPose, "Divider", 0, 0, 0, 0, Line).rectTransform, 30, 1, 10, 10);
            var grid = Area(_signalPose, "Components", 0, 0, 0, 0);
            Stretch(grid, 75, 0, 6);
            string[] names = { L("面部位置", "Position"), L("头部旋转", "Head rot."), L("左眼旋转", "Left eye"), L("右眼旋转", "Right eye") };
            for (int i = 0; i < names.Length; i++)
                Label(_signalPose, names[i], 10, 54 + i * 23, 68, 23, 12, Muted);
            for (int col = 0; col < 3; col++)
            {
                var column = Area(grid, "XYZ", 0, 0, 0, 0);
                column.anchorMin = new Vector2(col/3f, 0);
                column.anchorMax = new Vector2((col+1)/3f, 1);
                var heading = Label(column, "XYZ"[col].ToString(), 0, 0, 0, 0, 12, Muted, true, Center);
                SignalBand(heading.rectTransform, 32, 22);
                for (int row = 0; row < 4; row++)
                {
                    int index = (row * 3 + col) * 2;
                    float y = 54 + 23 * row;
                    var integer = _signalDigits[index] = Label(column, "", -29, y, 29, 23, 11, White, false, Right);
                    var fraction = _signalDigits[index + 1] = Label(column, "", 0, y, 28, 23, 11);
                    integer.rectTransform.anchorMin = integer.rectTransform.anchorMax =
                        fraction.rectTransform.anchorMin = fraction.rectTransform.anchorMax = new Vector2(.5f, 1);
                }
            }
        }

        void FilterSignals(string query)
        {
            query = query.Trim();
            _signalColumns = _signalPanel.rect.width >= 540 ? 2 : 1;
            int count = 0;
            float top = query.Length == 0 ? 158 : 0;
            _signalPose.gameObject.SetActive(query.Length == 0);
            for (int i = 0; i < _signalMeters.Length; i++)
            {
                var row = _signalMeters[i].Row;
                bool show = SignalMatches(i, query);
                row.gameObject.SetActive(show);
                if (!show) continue;
                int col = count % _signalColumns;
                float y = top + 39 * (count / _signalColumns);
                row.anchorMin = new Vector2((float)col / _signalColumns, 1);
                row.anchorMax = new Vector2((col + 1f) / _signalColumns, 1);
                row.offsetMin = new Vector2(col * 3, -y - 35);
                row.offsetMax = new Vector2(col + 1 == _signalColumns ? 0 : -3, -y);
                count++;
            }
            _signalCount.text = count + " / " + _signalMeters.Length;
            _signalEmpty.gameObject.SetActive(count == 0);
            _signalContent.sizeDelta = new Vector2(0, top + 39 * ((count + _signalColumns - 1) / _signalColumns));
            _signalContent.anchoredPosition = Vector2.zero;
        }

        void TickChannels()
        {
            if (!_signalPanel || !_signalPanel.gameObject.activeInHierarchy) return;
            if (_signalColumns != (_signalPanel.rect.width >= 540 ? 2 : 1)) FilterSignals(_signalSearch.text);
            var frame = _session.Frame;
            _signalFace.text = frame.Tracked ? L("已追踪", "Tracking") : L("未追踪", "No tracking");
            if (frame.Hotkey != _previousKey)
            {
                _previousKey = frame.Hotkey;
                _signalKey.text = _previousKey < 0 ? "—" : _previousKey.ToString(CultureInfo.InvariantCulture);
            }
            SignalVector(0, frame.Position);
            SignalVector(6, frame.RotationDegrees);
            SignalVector(12, frame.EyeLeft);
            SignalVector(18, frame.EyeRight);
            for (int i = 0; i < _signalMeters.Length; i++)
            {
                var meter = _signalMeters[i];
                if (!meter.Row.gameObject.activeSelf) continue;
                float unit = frame[(FaceChannel)i];
                if (unit == meter.Level) continue;
                meter.Level = unit;
                meter.Fill.anchorMax = new Vector2(unit, 1);
                int percent = Mathf.RoundToInt(100 * unit);
                if (percent == meter.Percent) continue;
                meter.Percent = percent;
                meter.Value.text = SignalPercents[percent];
            }
        }

        void SignalVector(int index, Vector3 v)
        {
            for (int i = 0; i < 3; i++)
            {
                if (Mathf.Abs(v[i]) > 360f)
                {
                    _signalDigits[index++].text = v[i] < 0 ? "<" : ">";
                    _signalDigits[index++].text = v[i] < 0 ? "-360" : "360";
                    continue;
                }
                int milli = Mathf.RoundToInt(v[i] * 1000);
                int whole = milli / 1000;
                _signalDigits[index++].text = whole == 0 && milli < 0 ? "-0" : SignalIntegers[whole + 360];
                _signalDigits[index++].text = SignalFractions[Math.Abs(milli % 1000)];
            }
        }
    }
}
