using System;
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
        Button _cameraSelector;
        WebCamDevice[] _cameraDevices;
        Text _trackingCommand, _trackingMessage, _trackingEndpoint, _trackingCount, _trackingFps, _trackingLive;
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
            float deviceListHeight = _cameraDevices == null ? 0 : (_cameraDevices.Length + 1) * 36;
            float commandY = UseCamera ? 125 + deviceListHeight : 182;
            if (UseCamera)
            {
                string notice = L("画面仅在本机处理。启动后，MediaPipe 会向 Google 发送性能与使用统计。",
                    "Frames stay on this device. When started, MediaPipe sends performance and usage metrics to Google.");
                var privacy = Label(content, notice, 12, 8 + commandY, width, 0, 13, Muted, false, TextAnchor.UpperLeft);
                float height = Mathf.Ceil(privacy.preferredHeight);
                privacy.rectTransform.sizeDelta = new Vector2(width, height);
                commandY += height + 8;
            }
            float previewY = commandY + 126;
            var settings = Area(content, "Source settings", 12, 8, width, previewY);
            ActionButton(settings, "VTube Studio", 0, 0, half, 35, () => SelectSource(false),
                "VTube Studio", fill: UseCamera ? Tile : Accent, size: 14);
            var camera = ActionButton(settings, "Camera", half + 8, 0, half, 35, () => SelectSource(true),
                available ? L("本机摄像头", "Camera") : L("摄像头不可用", "Unavailable"),
                fill: UseCamera ? Accent : Tile, size: 14);
            camera.interactable = available;
            Box(settings, "Active source", (UseCamera ? half + 8 : 0) + 10, 33, half - 20, 2, Cyan);

            if (UseCamera)
            {
                Address = DevicePort = LocalPort = null;
                Label(settings, "MediaPipe   ·   640 × 480   ·   30 FPS", 0, 44, width, 25, 14, Muted);
                _cameraSelector = ActionButton(settings, "SelectCamera", 0, 75, width, 39,
                    ChooseCamera, CameraLabel(_session.CameraDevice), "movie", size: 13);
                if (_cameraDevices != null)
                {
                    for (int i = -1; i < _cameraDevices.Length; i++)
                    {
                        string name = i < 0 ? "" : _cameraDevices[i].name;
                        ActionButton(settings, "Device " + i, 0, 118 + (i + 1) * 36, width, 32, () =>
                        {
                            _session.CameraDevice = name;
                            _cameraDevices = null;
                            Redraw();
                        }, CameraLabel(name), fill: name == _session.CameraDevice ? Accent : Panel, size: 13);
                    }
                }
            }
            else
            {
                Label(settings, L("iPad 的 IPv4 地址", "iPad IPv4 address"), 0, 40, width, 21, 13, Muted);
                Address = Field(settings, "DeviceAddress", _draftAddress ?? _session.Address,
                    L("例如 192.168.1.100", "e.g. 192.168.1.100"), 0, 62, width, true);
                Label(settings, L("设备端口", "Device port"), 0, 109, half, 21, 13, Muted);
                Label(settings, L("本机端口", "Local port"), half + 8, 109, half, 21, 13, Muted);
                DevicePort = Field(settings, "DevicePort", _draftDevicePort ?? _session.DevicePort.ToString(), "", 0, 130, half, false);
                LocalPort = Field(settings, "LocalPort", _draftLocalPort ?? _session.LocalPort.ToString(), "", half + 8, 130, half, false);
                Address.onValueChanged.AddListener(value => _draftAddress = value);
                DevicePort.onValueChanged.AddListener(value => _draftDevicePort = value);
                LocalPort.onValueChanged.AddListener(value => _draftLocalPort = value);
                Address.onSubmit.AddListener(SubmitConnection);
                DevicePort.onSubmit.AddListener(SubmitConnection);
                LocalPort.onSubmit.AddListener(SubmitConnection);
            }

            var toggle = ActionButton(settings, "ToggleConnection", 0, commandY, width, 38, () => ToggleRequested?.Invoke(), fill: Accent);
            toggle.interactable = !UseCamera || _cameraDevices == null;
            _trackingAction = Box(toggle.transform, "Action", 13, 11, 16, 16, White);
            _trackingCommand = Label(toggle.transform, "", 32, 0, width - 64, 38, 15, White, true, Center);
            _trackingLight = Box(settings, "Status", 1, commandY + 55, 9, 9, Muted, "rounded");
            _trackingMessage = Label(settings, "", 18, commandY + 40, width - 18, 39, 14);
            _trackingEndpoint = Label(settings, "", 0, commandY + 79, width, 20, 13, Muted);
            _trackingCount = Label(settings, "", 0, commandY + 99, width, 20, 13, Muted);

            string help = UseCamera
                ? L("点击设备名选择摄像头。正对镜头后点击校准。吐舌通道仅适用于 iPad。",
                    "Click the device to choose a camera. Face the lens and calibrate. TongueOut requires iPad.")
                : L("在同一局域网内，打开 iPad 的 VTube Studio 面捕和「3rd Party PC Clients」，输入 iPad 地址后连接。",
                    "On the same network, enable tracking and 3rd Party PC Clients in VTube Studio. Enter the iPad address and connect.");
            var note = Label(content, help, 12, 0, width, 0, 13, Muted, false, TextAnchor.UpperLeft);
            float noteHeight = Mathf.Ceil(note.preferredHeight);
            // Allocate surplus space to the live preview. At short heights, the whole column scrolls.
            const float readoutHeight = 104;
            float fixedHeight = 8 + previewY + readoutHeight + noteHeight + 10;
            float meshHeight = Mathf.Clamp(body.rect.height - fixedHeight, 152, width * 1.1f);
            float total = fixedHeight + meshHeight;
            content.sizeDelta = new Vector2(0, total);
            note.rectTransform.anchoredPosition = new Vector2(12, -8 - previewY - meshHeight - readoutHeight);
            note.rectTransform.sizeDelta = new Vector2(width, noteHeight);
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
            _trackingLive = Label(mesh, "", 10, 3, width - 104, 22, 13, Muted);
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
            _trackingCalibrate = ActionButton(pose, "Calibrate", 0, buttonY, cell, 36,
                () => CalibrationRequested?.Invoke(), L("校准", "Calibrate"), fill: Accent, size: 13);
            _trackingReset = ActionButton(pose, "ResetCalibration", cell + 6, buttonY, cell, 36,
                () => ResetCalibrationRequested?.Invoke(), L("重置校准", "Reset"), size: 13);
            ActionButton(pose, "OpenChannels", 2 * (cell + 6), buttonY, cell, 36, () => Switch(Page.Channels),
                L("表情通道", "Channels"), size: 13);
            _poseFrame = _readoutTotal = _readoutInvalid = _readoutRate = -1;
            _trackingLastMessage = null;
            _trackingReadAt = 0;
            TickTracking();
        }

        string CameraLabel(string name) => string.IsNullOrEmpty(name)
            ? L("系统默认摄像头", "Default camera") : name;

        void ChooseCamera()
        {
            if (_session.Listening) return;
            try
            {
                _cameraDevices = _cameraDevices == null ? CameraFaceSource.Devices() : null;
                Redraw();
            }
            catch (Exception ex) when (ex is UnityException || ex is InvalidOperationException)
            {
                Toast(L(ex.Message, "Check camera device and permissions."));
            }
        }

        void SelectSource(bool camera)
        {
            if (UseCamera == camera) return;
            SourceChanged?.Invoke();
            UseCamera = camera;
            _cameraDevices = null;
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
                if (_cameraSelector) _cameraSelector.interactable = !active;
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
                _trackingEndpoint.text = UseCamera ? L("MediaPipe    ·    本机", "MediaPipe    ·    Local")
                    : L("本机    ", "Local    ") + (active ? _session.LocalAddress + ":" + _session.LocalPort : "—");
                _trackingLive.text = !frame.Tracked ? L("中性姿态", "Neutral pose")
                    : _session.Calibrated ? L("已校准", "Calibrated") : L("实时姿态", "Live pose");
                _trackingLive.color = C(frame.Tracked ? Cyan : Muted);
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
