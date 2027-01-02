using System;
using System.Net.Sockets;
using System.Threading;
using Cysharp.Threading.Tasks;
using Nijirank.Tracking;
using Nijirank.UI;
using UnityEngine;

namespace Nijirank.Features.Tracking
{
    public enum CaptureState { Idle, Waiting, Tracking, NoFace, Timeout, Error }

    // The live frame belongs to the host. Consumers read it synchronously after the host's Update.
    public sealed class CaptureSession : UIModel, IDisposable
    {
        public const string AddressKey = "Nijirank.VTS.IP";
        public const string DevicePortKey = "Nijirank.VTS.DevicePort";
        public const string LocalPortKey = "Nijirank.VTS.LocalPort";
        public string Address { get; private set; } = CliPreferences.GetString(AddressKey, "");
        public int DevicePort { get; private set; } = CliPreferences.GetInt(DevicePortKey, VtsFaceSource.DefaultDevicePort);
        public int LocalPort { get; private set; } = CliPreferences.GetInt(LocalPortKey, VtsFaceSource.DefaultLocalPort);
        public FaceFrame Frame { get; } = new FaceFrame();
        public CaptureState State { get; private set; }
        // A status may outlive a language change. Resolve it in the requested
        // locale when read, keeping CLI diagnostics in English.
        string _messageKey, _detail;
        public string Message => ReadMessage(null);
        public string EnglishMessage => ReadMessage(UiStrings.English);
        string ReadMessage(Unity.Localization.Locale locale)
        {
            if (string.IsNullOrEmpty(_messageKey)) return _detail ?? string.Empty;
            string text = UiStrings.Get(_messageKey, locale);
            return _detail == null ? text : text + _detail;
        }
        public int Rate { get; private set; }
        public int Total => Vts?.ReceivedPackets ?? _localFrames;
        public int Invalid => Vts?.InvalidPackets ?? 0;
        public bool Listening => _source != null || Injected;
        internal bool Injected { get; private set; }
        public bool UsingCamera => _source is CameraFaceSource;
        public string CameraDevice { get; set; } = CliPreferences.GetString("Nijirank.Camera.Device", "");
        public string CameraName { get; set; } = CliPreferences.GetString("Nijirank.Camera.Name",
            CliPreferences.GetString("Nijirank.Camera.Device", ""));
        public string CameraModeKey { get; set; } = CliPreferences.GetString("Nijirank.Camera.Mode", "");
        public bool Calibrated { get; private set; }
        public string LocalAddress => Vts?.LocalAddress;

        IFaceSource _source;
        VtsFaceSource Vts => _source as VtsFaceSource;
        double _lastFrame, _sampleStart, _nextReadout;
        int _samplePackets, _localFrames;
        bool _received;
        Vector3 _rawPosition, _rawAngles, _neutralPosition, _neutralAngles;

        public async UniTask ConnectAsync(string address, string remotePort, string localPort, CancellationToken token)
        {
            if (UsingCamera) Stop();
            if (Listening) return;
            if (!ushort.TryParse(remotePort, out var remote) || remote == 0 ||
                !ushort.TryParse(localPort, out var local) || local == 0)
            {
                SetState(CaptureState.Error, "state.UsePortsFrom1To65535");
                return;
            }
            address = address?.Trim();
            try
            {
                _source = new VtsFaceSource(address, remote, local);
                await _source.ConnectAsync(token);
            }
            catch (ArgumentException) { StopWithStatus("state.EnterAnIPv4OrIPv6Address"); return; }
            catch (SocketException ex) { NetworkError(ex); return; }
            catch (OperationCanceledException) { Stop(); throw; }

            Address = address;
            DevicePort = remote;
            LocalPort = local;
            BeginSampling();
        }

        public async UniTask ConnectCameraAsync(CancellationToken token)
        {
            if (UsingCamera) return;
            token.ThrowIfCancellationRequested();
            if (!CameraFaceSource.Available)
            {
                StopWithStatus("state.MediaPipeUnavailable");
                return;
            }
            if (Listening) Stop();
            var camera = new CameraFaceSource(CameraDevice, CameraModeKey);
            _source = camera;
            try { await camera.ConnectAsync(token); }
            catch (OperationCanceledException) { if (_source == camera) Stop(); throw; }
            catch (Exception ex) when (ex is InvalidOperationException || ex is UnityException)
            {
                if (_source == camera) CameraError(ex.Message, "camera.CannotStart");
                return;
            }
            if (_source == camera) BeginSampling();
        }

        void BeginSampling()
        {
            _lastFrame = _sampleStart = Time.realtimeSinceStartupAsDouble;
            _nextReadout = _sampleStart;
            _received = false;
            _samplePackets = 0;
            if (UsingCamera) SetState(CaptureState.Waiting, "state.WaitingForCameraFrames");
            else SetState(CaptureState.Waiting, "state.WaitingForDeviceData");
        }

        // Network and preview both run on unscaled time. Keep requesting after a signal interruption.
        public void Tick()
        {
            if (_source == null) return;
            bool fresh;
            try { fresh = _source.TryReadLatest(Frame); }
            catch (SocketException ex) { NetworkError(ex); return; }
            catch (Exception ex) when (UsingCamera && (ex is InvalidOperationException || ex is UnityException))
            {
                CameraError(ex.Message, "camera.Stopped");
                return;
            }

            var now = Time.realtimeSinceStartupAsDouble;
            if (fresh)
            {
                _lastFrame = now;
                if (UsingCamera)
                {
                    _localFrames++;
                    if (!_received)
                    {
                        CliPreferences.SetString("Nijirank.Camera.Device", CameraDevice);
                        CliPreferences.SetString("Nijirank.Camera.Name", CameraName);
                        CliPreferences.SetString("Nijirank.Camera.Mode", CameraModeKey);
                        CliPreferences.Save();
                    }
                }
                else if (!_received)
                {
                    CliPreferences.SetString(AddressKey, Address);
                    CliPreferences.SetInt(DevicePortKey, DevicePort);
                    CliPreferences.SetInt(LocalPortKey, LocalPort);
                    CliPreferences.Save();
                }
                _received = true;
                if (Frame.Tracked) AcceptPose();
                else SetState(CaptureState.NoFace, "state.ConnectedNoFaceDetected", false);
            }
            else if (now - _lastFrame >= (_received ? 1.2 : 4) && State != CaptureState.Timeout)
            {
                Frame.Clear();
                Rate = 0;
                if (UsingCamera) SetState(CaptureState.Timeout, "state.NoFrames", false);
                else if (_received) SetState(CaptureState.Timeout, "state.WaitingForSignal", false);
                else SetState(CaptureState.Timeout, "state.NoData", false);
            }

            if (now - _sampleStart >= 1)
            {
                Rate = State == CaptureState.Timeout ? 0 :
                    Mathf.RoundToInt((float)((Total - _samplePackets) / (now - _sampleStart)));
                _sampleStart = now;
                _samplePackets = Total;
            }
            if (now >= _nextReadout)
            {
                _nextReadout = now + .08;
                NotifyChanged();
            }
        }

        // A test pose is held until replaced or stopped. It never starts device I/O or
        // enters the device sampling loop, so it cannot update connection preferences.
        internal void Inject(Vector3 angles, Vector3 position, Vector3 leftEye, Vector3 rightEye, float[] weights)
        {
            if (_source != null) throw new InvalidOperationException("Stop live tracking before injecting a pose.");
            Injected = true;
            _localFrames++;
            Frame.Clear();
            Frame.Tracked = true;
            Frame.TimestampMilliseconds = (long)(Time.realtimeSinceStartupAsDouble * 1000);
            Frame.Position = position;
            Frame.RotationDegrees = angles;
            Frame.Rotation = Quaternion.Euler(-angles.y, -angles.x, angles.z);
            Frame.EyeLeft = leftEye;
            Frame.EyeRight = rightEye;
            for (int i = 0; i < FaceFrame.ChannelCount; i++) Frame[(FaceChannel)i] = weights[i];
            AcceptPose();
            NotifyChanged();
        }

        void AcceptPose()
        {
            _rawPosition = Frame.Position;
            _rawAngles = Frame.RotationDegrees;
            if (Calibrated) ApplyNeutralPose();
            SetState(CaptureState.Tracking, "state.Tracking", false);
        }

        // Keep the unmodified pose so repeated calibration and reset work even between frames.
        public void Calibrate()
        {
            if (!Frame.Tracked) return;
            _neutralPosition = _rawPosition;
            _neutralAngles = _rawAngles;
            Calibrated = true;
            ApplyNeutralPose();
            NotifyChanged();
        }

        public void ResetCalibration()
        {
            if (!Calibrated) return;
            Calibrated = false;
            if (Frame.Tracked)
            {
                Frame.Position = _rawPosition;
                Frame.RotationDegrees = _rawAngles;
                Frame.Rotation = Quaternion.Euler(-_rawAngles.y, -_rawAngles.x, _rawAngles.z);
            }
            NotifyChanged();
        }

        void ApplyNeutralPose()
        {
            Frame.Position = _rawPosition - _neutralPosition;
            var r = new Vector3(Mathf.DeltaAngle(_neutralAngles.x, _rawAngles.x),
                Mathf.DeltaAngle(_neutralAngles.y, _rawAngles.y),
                Mathf.DeltaAngle(_neutralAngles.z, _rawAngles.z));
            Frame.RotationDegrees = r;
            Frame.Rotation = Quaternion.Euler(-r.y, -r.x, r.z);
        }

        void NetworkError(SocketException error)
        {
            string key = error.SocketErrorCode switch
            {
                SocketError.AddressAlreadyInUse or SocketError.AccessDenied => "network.PortInUse",
                SocketError.ConnectionReset or SocketError.ConnectionRefused => "network.Refused",
                SocketError.NetworkUnreachable or SocketError.HostUnreachable => "network.Unreachable",
                _ => "network.Error"
            };
            StopWithStatus(key, key == "network.Error" ? error.SocketErrorCode.ToString() : null);
        }

        void CameraError(string message, string genericKey)
        {
            string key = UiStrings.DiagnosticKey(message);
            if (UiStrings.Contains(key)) StopWithStatus(key);
            else StopWithStatus(genericKey, "  ·  " + message);
        }

        void SetState(CaptureState state, string key, bool notify = true, string detail = null)
        {
            State = state;
            _messageKey = key;
            _detail = detail;
            if (notify) NotifyChanged();
        }

        public void Stop(string error = "") => StopWithStatus(null, error);

        void StopWithStatus(string key, string detail = null)
        {
            _source?.Dispose();
            _source = null;
            Injected = false;
            Rate = _localFrames = 0;
            Calibrated = false;
            _rawPosition = _rawAngles = _neutralPosition = _neutralAngles = Vector3.zero;
            Frame.Clear();
            SetState(key == null && string.IsNullOrEmpty(detail) ? CaptureState.Idle : CaptureState.Error, key, detail: detail);
        }

        public void Dispose() => Stop();
    }
}
