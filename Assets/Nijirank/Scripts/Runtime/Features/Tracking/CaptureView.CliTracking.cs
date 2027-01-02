using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Nijirank.Rendering;
using Nijirank.Tracking;
using UnityEngine;
using static Nijirank.Features.Tracking.CliArgs;

namespace Nijirank.Features.Tracking
{
    public sealed partial class CaptureView
    {
        async UniTask<JToken> CliTrackingCommand(string command, JObject args)
        {
            switch (command)
            {
                case "tracking.status":
                case "tracking.channels":
                    Only(args);
                    return CliTrackingStatus(command == "tracking.channels");
                case "tracking.devices":
                    return await CliDevices(args);
                case "tracking.start":
                    await CliStartTracking(args);
                    break;
                case "tracking.stop":
                    Only(args);
                    _session.Stop();
                    break;
                case "tracking.calibrate":
                    Only(args, "reset");
                    if (Bool(args, "reset", false)) _session.ResetCalibration();
                    else if (_session.Frame.Tracked) _session.Calibrate();
                    else throw new InvalidOperationException("Calibration requires a tracked face.");
                    break;
                case "tracking.inject":
                    CliInject(args);
                    break;
                default:
                    return await CliRoomCommand(command, args);
            }
            return CliTrackingStatus(command == "tracking.inject");
        }

        JObject CliTrackingStatus(bool channels)
        {
            var f = _session.Frame;
            var status = new JObject
            {
                ["state"] = _session.State.ToString(), ["message"] = _session.EnglishMessage,
                ["source"] = !_session.Listening ? "none" : _session.Injected ? "injected" :
                    _session.UsingCamera ? "camera" : "vts",
                ["listening"] = _session.Listening, ["tracked"] = f.Tracked,
                ["calibrated"] = _session.Calibrated, ["frames"] = _session.Total,
                ["invalid"] = _session.Invalid, ["rate"] = _session.Rate,
                ["timeMs"] = f.TimestampMilliseconds, ["hotkey"] = f.Hotkey,
                ["yaw"] = f.RotationDegrees.x, ["pitch"] = f.RotationDegrees.y, ["roll"] = f.RotationDegrees.z,
                ["cameraAvailable"] = CameraFaceSource.Available
            };
            if (_session.UsingCamera)
            {
                status["device"] = _session.CameraDevice;
                status["deviceName"] = _session.CameraName;
                status["mode"] = _session.CameraModeKey;
            }
            if (_session.LocalAddress != null)
            {
                status["address"] = _session.Address;
                status["port"] = _session.DevicePort;
                status["localAddress"] = _session.LocalAddress;
                status["localPort"] = _session.LocalPort;
            }
            if (channels)
            {
                var values = new JObject();
                for (int i = 0; i < FaceFrame.ChannelCount; i++)
                    values[ModelAxis.Sources[i]] = f[(FaceChannel)i];
                values["HeadYaw"] = f.RotationDegrees.x;
                values["HeadPitch"] = f.RotationDegrees.y;
                values["HeadRoll"] = f.RotationDegrees.z;
                values["PositionX"] = f.Position.x;
                values["PositionY"] = f.Position.y;
                values["PositionZ"] = f.Position.z;
                values["LeftEyeX"] = f.EyeLeft.x;
                values["LeftEyeY"] = f.EyeLeft.y;
                values["RightEyeX"] = f.EyeRight.x;
                values["RightEyeY"] = f.EyeRight.y;
                status["channels"] = values;
            }
            return status;
        }

        void CliInject(JObject args)
        {
            Only(args, "channels", "yaw", "pitch", "roll");
            if (_session.Listening && !_session.Injected)
                throw new InvalidOperationException("Stop live tracking before injecting a pose.");

            // Validate the full snapshot before replacing the live pose. Axis names follow
            // the same ordering as ModelAxis.Sources, independent of the display locale.
            const int head = FaceFrame.ChannelCount;
            var sample = new float[ModelAxis.Sources.Length];
            var seen = new HashSet<int>();
            void Set(int index, JObject source, string key)
            {
                if (!seen.Add(index)) throw new ArgumentException("Duplicate channel: " + key);
                sample[index] = index < head ? Num(source, key, null, 0, 1) : Num(source, key, null, -360, 360);
            }
            if (Has(args, "yaw")) Set(head, args, "yaw");
            if (Has(args, "pitch")) Set(head + 1, args, "pitch");
            if (Has(args, "roll")) Set(head + 2, args, "roll");
            if (Has(args, "channels"))
            {
                if (args["channels"] is not JObject weights)
                    throw new ArgumentException("channels must be a JSON object.");
                foreach (var property in weights.Properties())
                {
                    int index = Array.FindIndex(ModelAxis.Sources, n =>
                        string.Equals(n, property.Name, StringComparison.OrdinalIgnoreCase));
                    if (index < 0) throw new ArgumentException("Unknown channel: " + property.Name);
                    Set(index, weights, property.Name);
                }
            }
            bool changed = !_session.Injected;
            _session.Inject(new Vector3(sample[head], sample[head + 1], sample[head + 2]),
                new Vector3(sample[head + 3], sample[head + 4], sample[head + 5]),
                new Vector3(sample[head + 6], sample[head + 7], 0),
                new Vector3(sample[head + 8], sample[head + 9], 0), sample);
            if (changed && _page == Page.Tracking) Redraw();
        }

        async UniTask<JObject> CliDevices(JObject args)
        {
            Only(args, "device");
            if (_session.UsingCamera || _probing)
                throw new InvalidOperationException("Stop camera capture or wait for device enumeration.");
            if (!CameraFaceSource.Available) throw new InvalidOperationException("MediaPipe unavailable.");
            await CameraFaceSource.Authorize(Lifetime);
            var result = new JArray();
            if (Has(args, "device"))
            {
                var (device, supported) = await CliCameraModes(Str(args, "device"));
                var modes = new JArray();
                foreach (var mode in supported)
                    modes.Add(new JObject { ["key"] = mode.Key, ["width"] = mode.Width, ["height"] = mode.Height,
                        ["fps"] = mode.Rate, ["encoding"] = mode.Encoding });
                result.Add(new JObject { ["id"] = device.Id, ["name"] = device.Name, ["modes"] = modes });
            }
            else
            {
                var devices = await UniTask.RunOnThreadPool(CameraFaceSource.Devices, cancellationToken: Lifetime);
                foreach (var item in devices)
                    result.Add(new JObject { ["id"] = item.Id, ["name"] = item.Name });
            }
            return new JObject { ["devices"] = result };
        }

        UniTask<(CameraDevice device, CameraMode[] modes)> CliCameraModes(string id) =>
            UniTask.RunOnThreadPool(() =>
            {
                var device = CameraFaceSource.SelectDevice(id == "default" ? "" : id);
                return (device, CameraFaceSource.Modes(device.Id));
            }, cancellationToken: Lifetime);

        async UniTask CliStartTracking(JObject args)
        {
            if (_session.Listening) throw new InvalidOperationException("Stop tracking before changing the source.");
            string source = Str(args, "source", "vts");
            int wait = Int(args, "waitMs", 0, 0, 60000);
            if (source == "camera")
            {
                Only(args, "source", "device", "mode", "waitMs");
                if (_probing) throw new InvalidOperationException("Camera enumeration in progress.");
                if (!CameraFaceSource.Available) throw new InvalidOperationException("MediaPipe unavailable.");
                var id = Str(args, "device", _session.CameraDevice);
                var requested = Str(args, "mode", Has(args, "device") ? "" : _session.CameraModeKey);
                await CameraFaceSource.Authorize(Lifetime);
                var (device, modes) = await CliCameraModes(id);
                int index = requested.Length == 0 ? 0 : Array.FindIndex(modes, m => m.Key == requested);
                if (index < 0) throw new ArgumentException("Unsupported camera mode. Query tracking devices --device first.");
                if (_session.Listening) throw new InvalidOperationException("Tracking already started.");
                CloseCameraChoices();
                UseCamera = true;
                _session.CameraDevice = device.Id;
                _session.CameraName = device.Name;
                _session.CameraModeKey = modes[index].Key;
                await _session.ConnectCameraAsync(Lifetime);
            }
            else if (source == "vts")
            {
                Only(args, "source", "address", "port", "localPort", "waitMs");
                string address = Str(args, "address", _session.Address);
                int port = Int(args, "port", _session.DevicePort, 1, 65535);
                int local = Int(args, "localPort", _session.LocalPort, 1, 65535);
                CloseCameraChoices();
                UseCamera = false;
                await _session.ConnectAsync(address, port.ToString(), local.ToString(), Lifetime);
                if (_session.Listening) _draftAddress = _draftDevicePort = _draftLocalPort = null;
            }
            else throw new ArgumentException("source must be vts or camera.");

            if (_page == Page.Tracking) Redraw();
            double until = Time.realtimeSinceStartupAsDouble + wait / 1000d;
            while (_session.Listening && _session.Total == 0 && Time.realtimeSinceStartupAsDouble < until)
                await UniTask.NextFrame(cancellationToken: Lifetime);
            if (!_session.Listening)
                throw new InvalidOperationException(_session.State == CaptureState.Error
                    ? _session.EnglishMessage : "Tracking stopped before receiving data.");
        }
    }
}
