using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using Nijirank.Tracking;
using UnityEngine;
using UnityEngine.UI;

namespace Nijirank.Features.Tracking
{
    public sealed partial class CaptureView
    {
        public event Action ToggleRequested;
        internal event Action SourceChanged, CalibrationRequested, ResetCalibrationRequested;
        public InputField Address { get; private set; }
        public InputField DevicePort { get; private set; }
        public InputField LocalPort { get; private set; }
        public bool UseCamera { get; private set; }

        string _draftAddress, _draftDevicePort, _draftLocalPort;
        PoseGraphic _trackingPose;
        Image _trackingLight, _trackingAction;
        Button _trackingCalibrate, _trackingReset;
        Button _cameraSelector, _cameraSettings;
        CameraDevice[] _cameraDevices;
        CameraMode[] _cameraModes;
        int _modeField = -1, _probe;
        bool _probing;
        Text _trackingCommand, _trackingMessage, _trackingEndpoint, _trackingCount, _trackingFps;
        readonly Text[] _trackingAngles = new Text[3];
        readonly int[] _trackingValues = new int[3];
        int _poseFrame, _readoutTotal, _readoutInvalid, _readoutRate;
        bool _poseCalibrated;
        double _trackingReadAt;
        string _trackingLastMessage;

        ScrollRect _trackingScroll;

        void ShowTracking(RectTransform body)
        {
            bool available = CameraFaceSource.Available;
            if (_session.Listening) UseCamera = _session.UsingCamera;
            else if (!available) UseCamera = false;

            float previousY = _trackingScroll ? _trackingScroll.content.anchoredPosition.y : 0;
            var scroll = _trackingScroll = body.gameObject.AddComponent<ScrollRect>();
            var viewport = Box(body, "Tracking viewport", 0, 0, 0, 0, Sidebar, "rounded");
            Stretch(viewport.rectTransform);
            viewport.raycastTarget = true;
            viewport.gameObject.AddComponent<RectMask2D>();
            scroll.viewport = viewport.rectTransform;
            var content = scroll.content = Area(viewport.transform, "Tracking content", 0, 0, 0, 0);
            content.anchorMax = Vector2.one;
            scroll.horizontal = false;
            scroll.scrollSensitivity = 35;
            scroll.movementType = ScrollRect.MovementType.Clamped;

            float width = body.rect.width - 24;
            float half = (width - 8) * .5f;
            var settings = Area(content, "Source settings", 12, 8, width, 0);
            ActionButton(settings, "VTube Studio", 0, 0, half, 35, () => SelectSource(false),
                "VTube Studio", fill: UseCamera ? Tile : Accent, size: 14);
            var camera = ActionButton(settings, "Camera", half + 8, 0, half, 35, () => SelectSource(true),
                available ? L("本机摄像头", "Camera") : L("摄像头不可用", "Unavailable"),
                fill: UseCamera ? Accent : Tile, size: 14);
            camera.interactable = available;
            Box(settings, "Active source", (UseCamera ? half + 8 : 0) + 10, 33, half - 20, 2, Cyan);

            float commandY;
            if (UseCamera)
            {
                Address = DevicePort = LocalPort = null;
                commandY = CameraSettings(settings, width);
                string notice = L("Nijirank使用Google Mediapipe实现面部捕捉，Google将收集性能与使用统计信息。Mediapipe不支持舌头捕捉。",
                    "Nijirank uses Google MediaPipe for face tracking. Google collects performance and usage statistics. MediaPipe does not support tongue tracking.");
                var privacy = Label(settings, notice, 0, commandY, width, 0, 13, Muted, false, TextAnchor.UpperLeft);
                float height = Mathf.Ceil(privacy.preferredHeight);
                privacy.rectTransform.sizeDelta = new Vector2(width, height);
                commandY += height + 8;
            }
            else
            {
                float portWidth = Mathf.Clamp(width * .24f, 76, 94);
                float addressWidth = width - portWidth - 8;
                var app = Label(settings, L("Vtuber Studio App的地址", "VTube Studio App address"),
                    0, 42, addressWidth, 22, 13, Muted);
                app.resizeTextForBestFit = true;
                app.resizeTextMinSize = 9;
                app.resizeTextMaxSize = 13;
                Label(settings, L("App端口", "App port"), addressWidth+8, 42, portWidth, 22, 13, Muted);
                Address = Field(settings, "DeviceAddress", _draftAddress ?? _session.Address,
                    "IPv4 / IPv6", 0, 65, addressWidth, true);
                DevicePort = Field(settings, "DevicePort", _draftDevicePort ?? _session.DevicePort.ToString(),
                    "", addressWidth + 8, 65, portWidth, false);
                Label(settings, L("本机端口", "Local port"), 0, 115, addressWidth, 42, 13, Muted);
                LocalPort = Field(settings, "LocalPort", _draftLocalPort ?? _session.LocalPort.ToString(),
                    "", addressWidth + 8, 115, portWidth, false);
                commandY = 167;
                Address.onValueChanged.AddListener(value => _draftAddress = value);
                DevicePort.onValueChanged.AddListener(value => _draftDevicePort = value);
                LocalPort.onValueChanged.AddListener(value => _draftLocalPort = value);
                Address.onSubmit.AddListener(SubmitConnection);
                DevicePort.onSubmit.AddListener(SubmitConnection);
                LocalPort.onSubmit.AddListener(SubmitConnection);
            }

            var toggle = ActionButton(settings, "ToggleConnection", 0, commandY, width, 38, () =>
            {
                bool redraw = _cameraModes != null;
                CloseCameraChoices();
                ToggleRequested?.Invoke();
                if (redraw) Redraw();
            }, fill: Accent);
            toggle.interactable = !UseCamera || (!_probing && _cameraDevices == null);
            _trackingAction = Box(toggle.transform, "Action", 13, 11, 16, 16, White);
            _trackingCommand = Label(toggle.transform, "", 32, 0, width - 64, 38, 15, White, true, Center);
            _trackingLight = Box(settings, "Status", 1, commandY + 55, 9, 9, Muted, "rounded");
            _trackingMessage = Label(settings, "", 18, commandY + 40, width - 18, 39, 14);
            float countY = commandY + 79;
            _trackingEndpoint = null;
            if (!UseCamera)
            {
                _trackingEndpoint = Label(settings, "", 0, countY, width, 22, 13, Muted);
                _trackingEndpoint.resizeTextForBestFit = true;
                _trackingEndpoint.resizeTextMinSize = 9;
                _trackingEndpoint.resizeTextMaxSize = 13;
                countY += 22;
            }
            _trackingCount = Label(settings, "", 0, countY, width, 20, 13, Muted);
            float previewY = countY + 27;
            settings.sizeDelta = new Vector2(width, previewY);
            const float readoutHeight = 138;
            float fixedHeight = 8 + previewY + readoutHeight + 10;
            float meshHeight = Mathf.Clamp(body.rect.height - fixedHeight, 152, width * 1.1f);
            float total = fixedHeight + meshHeight;
            content.sizeDelta = new Vector2(0, total);
            if (total > body.rect.height)
            {
                content.anchoredPosition = new Vector2(0, Mathf.Clamp(previousY, 0, total - body.rect.height));
                var track = Box(body, "Scroll", 0, 0, 0, 0, Panel, "rounded");
                var rect = track.rectTransform;
                rect.anchorMin = Vector2.right;
                rect.anchorMax = Vector2.one;
                rect.offsetMin = new Vector2(-9, 5);
                rect.offsetMax = new Vector2(-3, -5);
                track.raycastTarget = true;
                var thumb = Box(track.transform, "Handle", 0, 0, 0, 0, Accent, "rounded");
                thumb.raycastTarget = true;
                var bar = track.gameObject.AddComponent<Scrollbar>();
                bar.handleRect = thumb.rectTransform;
                bar.targetGraphic = thumb;
                bar.direction = Scrollbar.Direction.BottomToTop;
                scroll.verticalScrollbar = bar;
            }

            var pose = Area(content, "Head pose", 12, 8 + previewY, width, meshHeight + readoutHeight);
            var mesh = Box(pose, "Preview", 0, 0, width, meshHeight, Panel, "rounded").transform;
            var grid = Area(mesh, "Grid", 0, 0, 0, 0).gameObject.AddComponent<RawImage>();
            Stretch(grid.rectTransform, 3, 3, 3, 3);
            grid.texture = Resources.Load<Texture2D>("NijirankUI/grid");
            grid.uvRect = new Rect(0, 0, (width - 6) / 24, (meshHeight - 6) / 24);
            grid.color = C("555555");
            grid.raycastTarget = false;
            _trackingPose = Area(mesh, "Live face mesh", 0, 0, 0, 0).gameObject.AddComponent<PoseGraphic>();
            Stretch(_trackingPose.rectTransform, 0, 20, 0, 2);
            _trackingPose.raycastTarget = false;
            _trackingFps = Label(mesh, "", width - 94, 3, 84, 22, 13, Muted, false, Right);
            string[] axes = { L("偏航", "Yaw"), L("俯仰", "Pitch"), L("侧倾", "Roll") };
            float cell = (width - 12) / 3;
            for (int i = 0; i < 3; i++)
            {
                var item = Box(pose, axes[i], i * (cell + 6), meshHeight + 6, cell, 46, Panel, "rounded").transform;
                Label(item, axes[i], 0, 1, cell, 20, 12, Muted, false, Center);
                _trackingAngles[i] = Label(item, "—", 0, 18, cell, 26, 16, White, true, Center);
                _trackingValues[i] = int.MinValue;
            }
            float buttonY = meshHeight + 58;
            _trackingCalibrate = ActionButton(pose, "Calibrate", 0, buttonY, half, 36,
                () => CalibrationRequested?.Invoke(), L("校准", "Calibrate"), fill: Accent, size: 13);
            _trackingReset = ActionButton(pose, "ResetCalibration", half + 8, buttonY, half, 36,
                () => ResetCalibrationRequested?.Invoke(), L("重置校准", "Reset"), size: 13);
            ActionButton(pose, "OpenChannels", 0, buttonY + 44, width, 36, () => Switch(Page.Channels),
                L("表情通道", "Channels"), "graph", size: 13);
            _poseFrame = _readoutTotal = _readoutInvalid = _readoutRate = -1;
            _trackingLastMessage = null;
            _trackingReadAt = 0;
            TickTracking();
        }

        string CameraLabel(string name) => string.IsNullOrEmpty(name)
            ? L("系统默认摄像头", "Default camera") : name;

        float CameraSettings(RectTransform settings, float width)
        {
            _cameraSelector = ActionButton(settings, "SelectCamera", 0, 45, width - 46, 39,
                () => ProbeCamera(false).Forget(), CameraLabel(_session.CameraName), "movie", size: 13);
            _cameraSettings = ActionButton(settings, "CameraSettings", width - 39, 45, 39, 39,
                () => ProbeCamera(true).Forget(), icon: "next", fill: _cameraModes == null ? Tile : Accent);
            var arrow = (RectTransform)_cameraSettings.transform.GetChild(0);
            arrow.pivot = Vector2.one * .5f;
            arrow.anchoredPosition = new Vector2(19.5f, -19.5f);
            arrow.localRotation = Quaternion.Euler(0, 0, _cameraModes == null ? -90 : 90);
            float y = 91;
            if (_probing)
            {
                Label(settings, L("正在读取设备…", "Reading camera…"), 0, y, width, 26, 13, Muted);
                y += 32;
            }
            if (_cameraDevices != null)
            {
                for (int i = -1; i < _cameraDevices.Length; i++)
                {
                    var device = i < 0 ? default : _cameraDevices[i];
                    string id = device.Id ?? "";
                    ActionButton(settings, "Device " + i, 0, y, width, 32, () =>
                    {
                        if (_session.CameraDevice != id) _session.CameraModeKey = "";
                        _session.CameraDevice = id;
                        _session.CameraName = device.Name ?? "";
                        CloseCameraChoices();
                        Redraw();
                    }, CameraLabel(device.Name), fill: id == _session.CameraDevice ? Accent : Panel, size: 13);
                    y += 36;
                }
            }
            if (_cameraModes != null)
            {
                int index = Array.FindIndex(_cameraModes, m => m.Key == _session.CameraModeKey);
                var current = _cameraModes[Mathf.Max(0,index)];
                string[] names = { L("分辨率", "Resolution"), L("帧率", "Frame rate"), L("编码格式", "Encoding") };
                for (int i = 0; i < names.Length; i++)
                {
                    int field = i;
                    float labelWidth = Mathf.Min(width * .4f, 108);
                    Label(settings, names[i], 0, y, labelWidth, 33, 13, Muted);
                    ActionButton(settings, "CameraOption " + i, labelWidth, y, width - labelWidth, 33, () =>
                    {
                        _modeField = _modeField == field ? -1 : field;
                        Redraw();
                    }, ModeText(current, field), fill: field == _modeField ? Accent : Tile, size: 13);
                    y += 39;
                    if (field != _modeField) continue;

                    // Select complete device tuples, preserving the other fields where possible.
                    var options = new Dictionary<string,CameraMode>();
                    foreach (var mode in _cameraModes)
                    {
                        if (field > 0 && (mode.Width != current.Width || mode.Height != current.Height)) continue;
                        if (field == 2 && mode.Rate != current.Rate) continue;
                        string key = ModeText(mode, field);
                        if (!options.TryGetValue(key, out var old) || Preference(mode) > Preference(old)) options[key] = mode;
                    }
                    int Preference(CameraMode mode) => (mode.Rate == current.Rate ? 2 : 0) + (mode.Codec == current.Codec ? 1 : 0);
                    foreach (var pair in options)
                    {
                        ActionButton(settings, "CameraMode " + pair.Key, labelWidth, y, width - labelWidth, 30,
                            () => { _session.CameraModeKey = pair.Value.Key; _modeField = -1; Redraw(); },
                            pair.Key, fill: pair.Key == ModeText(current,field) ? Accent : Panel, size: 13);
                        y += 34;
                    }
                }
            }
            return y + 3;
        }

        static string ModeText(CameraMode mode, int option) =>
            option == 0 ? mode.Resolution : option == 1 ? mode.Fps : mode.Encoding;

        void CloseCameraChoices()
        {
            _probe++;
            _probing = false;
            _cameraDevices = null;
            _cameraModes = null;
            _modeField = -1;
        }

        async UniTask ProbeCamera(bool modes)
        {
            if (_session.Listening || _probing) return;
            bool close = modes ? _cameraModes != null : _cameraDevices != null;
            CloseCameraChoices();
            if (close) { Redraw(); return; }
            int probe = _probe;
            _probing = true;
            Redraw();
            try
            {
                await CameraFaceSource.Authorize(Lifetime);
                string id = _session.CameraDevice;
                if (modes)
                {
                    var device = await UniTask.RunOnThreadPool(() => CameraFaceSource.SelectDevice(id));
                    var supported = await UniTask.RunOnThreadPool(() => CameraFaceSource.Modes(device.Id));
                    if (probe != _probe || Lifetime.IsCancellationRequested) return;
                    _cameraModes = supported;
                    _session.CameraDevice = device.Id;
                    _session.CameraName = device.Name;
                    if (!Array.Exists(supported, m => m.Key == _session.CameraModeKey))
                        _session.CameraModeKey = supported[0].Key;
                }
                else
                {
                    var devices = await UniTask.RunOnThreadPool(CameraFaceSource.Devices);
                    if (probe == _probe && !Lifetime.IsCancellationRequested) _cameraDevices = devices;
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) when (ex is UnityException || ex is InvalidOperationException ||
                ex is DllNotFoundException || ex is EntryPointNotFoundException)
            {
                if (probe == _probe && !Lifetime.IsCancellationRequested)
                    Toast(L(ex.Message, "Check camera device and permissions."));
            }
            finally
            {
                if (probe == _probe && !Lifetime.IsCancellationRequested)
                {
                    _probing = false;
                    if (_page == Page.Tracking) Redraw();
                }
            }
        }

        void SelectSource(bool camera)
        {
            if (UseCamera == camera) return;
            SourceChanged?.Invoke();
            UseCamera = camera;
            CloseCameraChoices();
            _trackingScroll = null;
            Redraw();
        }

        void SubmitConnection(string _) { if (_window.Focused && !_session.Listening) ToggleRequested?.Invoke(); }

        void TickTracking()
        {
            if (!_trackingPose) return;
            var frame = _session.Frame;
            bool changed = _trackingLastMessage != _session.Message || _poseCalibrated != _session.Calibrated;
            if (changed || _poseFrame != _session.Total)
            {
                _poseFrame = _session.Total;
                _poseCalibrated = _session.Calibrated;
                _trackingPose.Present(frame);
            }
            if (changed)
            {
                bool active = _session.Listening;
                _trackingLastMessage = _session.Message;
                _trackingCalibrate.interactable = frame.Tracked;
                _trackingReset.interactable = _session.Calibrated;
                if (Address) Address.interactable = DevicePort.interactable = LocalPort.interactable = !active;
                if (_cameraSelector) _cameraSelector.interactable = _cameraSettings.interactable = !active && !_probing;
                _trackingCommand.text = UseCamera
                    ? (active ? L("停止摄像头", "Stop camera") : L("启动摄像头", "Start camera"))
                    : (active ? L("断开连接", "Disconnect") : L("连接", "Connect"));
                _trackingAction.sprite = Icon(active ? "end" : "play");
                _trackingLight.color = C(_session.State switch
                {
                    CaptureState.Tracking => "65DBAF",
                    CaptureState.Idle => Muted,
                    CaptureState.Error => "F77E76",
                    _ => "F5B35B"
                });
                _trackingMessage.text = _session.State == CaptureState.Idle
                    ? L("未连接", "Disconnected") : L(_session.Message, _session.EnglishMessage);
                if (_trackingEndpoint)
                    _trackingEndpoint.text = L("本机    ", "Local    ") +
                        (active ? _session.LocalAddress + ":" + _session.LocalPort : "—");
            }
            double now = Time.realtimeSinceStartupAsDouble;
            if (!changed && now < _trackingReadAt) return;
            _trackingReadAt = now + .08;
            if (_readoutRate != _session.Rate)
            {
                _readoutRate = _session.Rate;
                _trackingFps.text = _readoutRate + " FPS";
            }
            if (_readoutTotal != _session.Total || _readoutInvalid != _session.Invalid)
            {
                _readoutTotal = _session.Total;
                _readoutInvalid = _session.Invalid;
                _trackingCount.text = UseCamera ? L("已采集帧    ", "Frames    ") + _readoutTotal
                    : L("已接收  ", "Received  ") + _readoutTotal + L("    无效  ", "    Invalid  ") + _readoutInvalid;
            }
            for (int i = 0; i < 3; i++)
            {
                int angle = frame.Tracked ? Mathf.RoundToInt(Mathf.DeltaAngle(0, frame.RotationDegrees[i])) : int.MinValue;
                if (_trackingValues[i] == angle) continue;
                _trackingValues[i] = angle;
                _trackingAngles[i].text = frame.Tracked ? angle + "°" : "—";
            }
        }
    }
}
