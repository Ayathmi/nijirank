using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using F = Nijirank.Tracking.FaceChannel;

namespace Nijirank.Tracking
{
    // WebCamTexture belongs to the main thread. At most one frame can be in flight.
    public sealed class CameraFaceSource : IFaceSource
    {
        static string ModelPath => Path.Combine(Application.streamingAssetsPath, "MediaPipe", "face_landmarker.task");
        public static bool Available => File.Exists(ModelPath) && (Application.platform switch
        {
            RuntimePlatform.OSXEditor or RuntimePlatform.OSXPlayer =>
                RuntimeInformation.ProcessArchitecture == Architecture.Arm64,
            RuntimePlatform.WindowsEditor or RuntimePlatform.WindowsPlayer or
            RuntimePlatform.LinuxEditor or RuntimePlatform.LinuxPlayer =>
                RuntimeInformation.ProcessArchitecture == Architecture.X64,
            _ => false
        });

        readonly string _device;
        readonly AutoResetEvent _signal = new(false);
        WebCamTexture _camera;
        Thread _worker;
        Color32[] _pixels, _row;
        int _width, _height, _rotation;
        bool _invertRows, _pending, _tracked, _calibrated;
        long _timestamp;
        MediaPipeFaceLandmarker _tracker;
        volatile bool _busy, _disposed;
        volatile Exception _failure;
        Vector3 _origin;
        Quaternion _neutralInverse;

        public CameraFaceSource(string device = "") => _device = device;

        public static WebCamDevice[] Devices()
        {
            if (!Available) throw new InvalidOperationException("MediaPipe 不可用");
            var devices = WebCamTexture.devices;
            if (devices.Length == 0) throw new InvalidOperationException("未找到摄像头，请检查设备与访问权限");
            return devices;
        }

        public UniTask ConnectAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_disposed) throw new ObjectDisposedException(nameof(CameraFaceSource));
            if (_camera != null) throw new InvalidOperationException("摄像头已启动");
            var devices = Devices();
            int index = string.IsNullOrEmpty(_device) ? 0 : Array.FindIndex(devices, d => d.name == _device);
            if (index < 0) throw new InvalidOperationException("设备已断开，请重新选择摄像头");
            _camera = new WebCamTexture(devices[index].name, 640, 480, 30);
            // AVFoundation requests permission on first capture via NSCameraUsageDescription.
            _camera.Play();
            string path = ModelPath;
            _worker = new Thread(() => Run(path)) { Name = "Nijirank MediaPipe", IsBackground = true };
            _worker.Start();
            return UniTask.CompletedTask;
        }

        void Run(string path)
        {
            try
            {
                using var tracker = new MediaPipeFaceLandmarker(path);
                _tracker = tracker;
                while (!_disposed)
                {
                    _signal.WaitOne();
                    if (_disposed) break;
                    // Unity returns rows bottom-up. Keep anatomical left and right intact.
                    if (_invertRows)
                    {
                        if (_row == null || _row.Length < _width) _row = new Color32[_width];
                        for (int y = 0; y < _height / 2; y++)
                        {
                            int top = y * _width, bottom = (_height - y - 1) * _width;
                            Array.Copy(_pixels, top, _row, 0, _width);
                            Array.Copy(_pixels, bottom, _pixels, top, _width);
                            Array.Copy(_row, 0, _pixels, bottom, _width);
                        }
                    }
                    _tracked = Process(tracker);
                    _busy = false; // publish the result and release the pixel buffer
                }
            }
            catch (Exception ex) { _failure = ex; }
        }

        unsafe bool Process(MediaPipeFaceLandmarker tracker)
        {
            fixed (Color32* buffer = _pixels)
                return tracker.Detect((IntPtr)buffer, _width, _height, _rotation, _timestamp);
        }

        public bool TryReadLatest(FaceFrame destination)
        {
            if (_failure != null) throw new InvalidOperationException("MediaPipe · " + _failure.Message, _failure);
            if (_camera == null || _disposed || _busy) return false;
            bool fresh = _pending;
            if (fresh)
            {
                _pending = false;
                destination.Clear();
                destination.TimestampMilliseconds = _timestamp;
                if (_tracked) ReadPose(destination);
            }
            if (!_camera.isPlaying)
            {
                if (_timestamp == 0) return false; // permission prompt or camera startup
                throw new InvalidOperationException("摄像头已停止，请检查访问权限");
            }
            if (_camera.didUpdateThisFrame && _camera.width > 16 && _camera.height > 16)
            {
                _width = _camera.width;
                _height = _camera.height;
                if (_pixels == null || _pixels.Length != _width * _height) _pixels = new Color32[_width * _height];
                _pixels = _camera.GetPixels32(_pixels);
                _rotation = _camera.videoRotationAngle;
                _invertRows = !_camera.videoVerticallyMirrored;
                _timestamp = Math.Max(_timestamp + 1, (long)(Time.realtimeSinceStartupAsDouble * 1000));
                _busy = _pending = true;
                _signal.Set();
            }
            return fresh;
        }

        void ReadPose(FaceFrame frame)
        {
            // MediaPipe uses column-major matrices with +Z towards the viewer and centimetres.
            // Reflect Z to obtain Unity's camera space. BONE_X in the expression parser negates X.
            var m = _tracker.Transform;
            var position = new Vector3(-m[12], m[13], m[14]) * .01f;
            var forward = new Vector3(-m[8], -m[9], m[10]);
            var up = new Vector3(m[4], m[5], -m[6]);
            if (forward.sqrMagnitude < 1e-6f || up.sqrMagnitude < 1e-6f) return;
            var rotation = Quaternion.LookRotation(forward, up);
            if (!_calibrated)
            {
                _origin = position;
                _neutralInverse = Quaternion.Inverse(rotation);
                _calibrated = true;
            }
            else
            {
                frame.Position = position - _origin;
                frame.Rotation = (rotation * _neutralInverse).normalized;
                var e = frame.Rotation.eulerAngles;
                frame.RotationDegrees = new Vector3(-Mathf.DeltaAngle(0, e.y), -Mathf.DeltaAngle(0, e.x),
                    Mathf.DeltaAngle(0, e.z));
            }

            frame.Tracked = true;
            for (int i = 0; i < FaceFrame.ChannelCount; i++) frame[(F)i] = _tracker.Weights[i];
            frame.EyeLeft = new Vector3(frame[F.EyeLookOutLeft] - frame[F.EyeLookInLeft],
                frame[F.EyeLookUpLeft] - frame[F.EyeLookDownLeft], 0);
            frame.EyeRight = new Vector3(frame[F.EyeLookInRight] - frame[F.EyeLookOutRight],
                frame[F.EyeLookUpRight] - frame[F.EyeLookDownRight], 0);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _signal.Set();
            if (_worker != null && _worker.IsAlive) _worker.Join();
            _signal.Dispose();
            _tracker = null;
            _pixels = _row = null;
            if (_camera != null)
            {
                _camera.Stop();
                UnityEngine.Object.Destroy(_camera);
                _camera = null;
            }
        }
    }
}
