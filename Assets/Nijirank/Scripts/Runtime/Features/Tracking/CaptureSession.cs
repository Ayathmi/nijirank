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
        public string Address { get; private set; } = PlayerPrefs.GetString(AddressKey, "");
        public int DevicePort { get; private set; } = PlayerPrefs.GetInt(DevicePortKey, VtsFaceSource.DefaultDevicePort);
        public int LocalPort { get; private set; } = PlayerPrefs.GetInt(LocalPortKey, VtsFaceSource.DefaultLocalPort);
        public FaceFrame Frame { get; } = new FaceFrame();
        public CaptureState State { get; private set; }
        public string Message { get; private set; } = "";
        public string EnglishMessage { get; private set; } = "";
        public int Rate { get; private set; }
        public int Total => Vts?.ReceivedPackets ?? _cameraFrames;
        public int Invalid => Vts?.InvalidPackets ?? 0;
        public bool Listening => _source != null;
        public bool UsingCamera => _source is CameraFaceSource;
        public string CameraDevice { get; set; } = PlayerPrefs.GetString("Nijirank.Camera.Device", "");
        public string CameraName { get; set; } = PlayerPrefs.GetString("Nijirank.Camera.Name",
            PlayerPrefs.GetString("Nijirank.Camera.Device", ""));
        public string CameraModeKey { get; set; } = PlayerPrefs.GetString("Nijirank.Camera.Mode", "");
        public bool Calibrated { get; private set; }
        public string LocalAddress => Vts?.LocalAddress;

        IFaceSource _source;
        VtsFaceSource Vts => _source as VtsFaceSource;
        double _lastFrame, _sampleStart, _nextReadout;
        int _samplePackets, _cameraFrames;
        bool _received;
        Vector3 _rawPosition, _rawAngles, _neutralPosition, _neutralAngles;

        public async UniTask ConnectAsync(string address, string remotePort, string localPort, CancellationToken token)
        {
            if (UsingCamera) Stop();
            if (Listening) return;
            if (!ushort.TryParse(remotePort, out var remote) || remote == 0 ||
                !ushort.TryParse(localPort, out var local) || local == 0)
            {
                SetState(CaptureState.Error, "端口范围为 1 至 65535", "Use ports from 1 to 65535");
                return;
            }
            address = address?.Trim();
            try
            {
                _source = new VtsFaceSource(address, remote, local);
                await _source.ConnectAsync(token);
            }
            catch (ArgumentException) { Stop("请填写 IPv4 或 IPv6 地址", "Enter an IPv4 or IPv6 address"); return; }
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
                Stop("MediaPipe 不可用", "MediaPipe unavailable");
                return;
            }
            if (Listening) Stop();
            var camera = new CameraFaceSource(CameraDevice, CameraModeKey);
            _source = camera;
            try { await camera.ConnectAsync(token); }
            catch (OperationCanceledException) { if (_source == camera) Stop(); throw; }
            catch (Exception ex) when (ex is InvalidOperationException || ex is UnityException)
            {
                if (_source == camera) Stop(ex.Message, "Cannot start camera. Check device access.");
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
            if (UsingCamera) SetState(CaptureState.Waiting, "等待摄像头画面", "Waiting for camera frames");
            else SetState(CaptureState.Waiting, "等待设备回传", "Waiting for device data");
        }

        // Network and preview both run on unscaled time. Keep requesting after a signal interruption.
        public void Tick()
        {
            if (!Listening) return;
            bool fresh;
            try { fresh = _source.TryReadLatest(Frame); }
            catch (SocketException ex) { NetworkError(ex); return; }
            catch (Exception ex) when (UsingCamera && (ex is InvalidOperationException || ex is UnityException))
            {
                Stop(ex.Message, "Camera stopped. Check device access and capture settings.");
                return;
            }

            var now = Time.realtimeSinceStartupAsDouble;
            if (fresh)
            {
                _lastFrame = now;
                if (UsingCamera)
                {
                    _cameraFrames++;
                    if (!_received)
                    {
                        PlayerPrefs.SetString("Nijirank.Camera.Device", CameraDevice);
                        PlayerPrefs.SetString("Nijirank.Camera.Name", CameraName);
                        PlayerPrefs.SetString("Nijirank.Camera.Mode", CameraModeKey);
                        PlayerPrefs.Save();
                    }
                }
                else if (!_received)
                {
                    PlayerPrefs.SetString(AddressKey, Address);
                    PlayerPrefs.SetInt(DevicePortKey, DevicePort);
                    PlayerPrefs.SetInt(LocalPortKey, LocalPort);
                    PlayerPrefs.Save();
                }
                _received = true;
                if (Frame.Tracked)
                {
                    _rawPosition = Frame.Position;
                    _rawAngles = Frame.RotationDegrees;
                    if (Calibrated) ApplyNeutralPose();
                    SetState(CaptureState.Tracking, "追踪中", "Tracking", false);
                }
                else SetState(CaptureState.NoFace, "已连接，未检测到面部", "Connected, no face detected", false);
            }
            else if (now - _lastFrame >= (_received ? 1.2 : 4) && State != CaptureState.Timeout)
            {
                Frame.Clear();
                Rate = 0;
                if (UsingCamera) SetState(CaptureState.Timeout, "未收到画面，请检查摄像头权限", "No frames. Check camera access.", false);
                else if (_received) SetState(CaptureState.Timeout, "信号中断，等待恢复", "Waiting for signal", false);
                else SetState(CaptureState.Timeout, "未收到数据，请检查地址和端口", "No data. Check the address and ports.", false);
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

        static string Describe(SocketException error) => error.SocketErrorCode switch
        {
            SocketError.AddressAlreadyInUse or SocketError.AccessDenied => "本机端口不可用，请更换端口",
            SocketError.ConnectionReset or SocketError.ConnectionRefused => "设备拒绝连接，请检查端口",
            SocketError.NetworkUnreachable or SocketError.HostUnreachable => "设备不可达，请检查局域网",
            _ => "网络错误 " + error.SocketErrorCode
        };

        void NetworkError(SocketException error) => Stop(Describe(error), error.SocketErrorCode switch
        {
            SocketError.AddressAlreadyInUse or SocketError.AccessDenied => "Local port unavailable. Choose another port.",
            SocketError.ConnectionReset or SocketError.ConnectionRefused => "Device refused the connection. Check the port.",
            SocketError.NetworkUnreachable or SocketError.HostUnreachable => "Device unreachable. Check the network.",
            _ => "Network error " + error.SocketErrorCode
        });

        void SetState(CaptureState state, string message, string english, bool notify = true)
        {
            State = state;
            Message = message;
            EnglishMessage = english;
            if (notify) NotifyChanged();
        }

        public void Stop(string error = "") => Stop(error, error);

        void Stop(string error, string english)
        {
            _source?.Dispose();
            _source = null;
            Rate = _cameraFrames = 0;
            Calibrated = false;
            _rawPosition = _rawAngles = _neutralPosition = _neutralAngles = Vector3.zero;
            Frame.Clear();
            SetState(error.Length == 0 ? CaptureState.Idle : CaptureState.Error, error, english);
        }

        public void Dispose() => Stop();
    }
}
