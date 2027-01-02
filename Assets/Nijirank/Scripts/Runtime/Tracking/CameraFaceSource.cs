using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using F = Nijirank.Tracking.FaceChannel;

namespace Nijirank.Tracking
{
    // Capture and inference share a worker. Only the latest completed pose crosses to the UI.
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

        readonly string _device, _mode;
        readonly FaceFrame _latest = new();
        Thread _worker;
        bool _pending;
        volatile bool _disposed;
        volatile Exception _failure;
        public CameraDevice SelectedDevice { get; private set; }
        public CameraMode SelectedMode { get; private set; }

        public CameraFaceSource(string device = "", string mode = "")
        {
            _device = device;
            _mode = mode;
        }

        public static CameraDevice[] Devices() => CameraCapture.Devices();
        public static CameraDevice SelectDevice(string id) => CameraCapture.Select(id);
        public static CameraMode[] Modes(string id) => CameraCapture.Modes(id);

        public static async UniTask Authorize(CancellationToken token)
        {
#if UNITY_STANDALONE_OSX && !UNITY_EDITOR || UNITY_EDITOR_OSX
            if (!Application.HasUserAuthorization(UserAuthorization.WebCam))
                await Application.RequestUserAuthorization(UserAuthorization.WebCam).WithCancellation(token);
            if (!Application.HasUserAuthorization(UserAuthorization.WebCam))
                throw new InvalidOperationException("Allow camera access in system settings.");
#else
            await UniTask.CompletedTask;
#endif
            token.ThrowIfCancellationRequested();
        }

        public async UniTask ConnectAsync(CancellationToken cancellationToken)
        {
            if (_worker != null) throw new InvalidOperationException("Camera already started.");
            await Authorize(cancellationToken);
            if (_disposed) return;
            string path = ModelPath;
            _worker = new Thread(() => Run(path)) { Name = "Nijirank MediaPipe", IsBackground = true };
            _worker.Start();
        }

        void Run(string path)
        {
            try
            {
                SelectedDevice = SelectDevice(_device);
                var modes = Modes(SelectedDevice.Id);
                int index = string.IsNullOrEmpty(_mode) ? 0 : Array.FindIndex(modes, m => m.Key == _mode);
                if (index < 0) throw new InvalidOperationException("The selected camera mode is unavailable. Select another mode.");
                SelectedMode = modes[index];
                if (_disposed) return;
                using var camera = new CameraCapture(SelectedDevice.Id, SelectedMode);
                using var tracker = new MediaPipeFaceLandmarker(path);
                int width = SelectedMode.Width, height = SelectedMode.Height;
                int length = checked(width * height * 4);
                var buffer = Marshal.AllocHGlobal(length);
                try
                {
                    var timer = System.Diagnostics.Stopwatch.StartNew();
                    long time = 0;
                    while (!_disposed)
                    {
                        if (!camera.Read(buffer, length) || _disposed) continue;
                        time = Math.Max(time + 1, timer.ElapsedMilliseconds);
                        bool tracked = tracker.Detect(buffer, width, height, 0, time);
                        lock (_latest)
                        {
                            _latest.Clear();
                            _latest.TimestampMilliseconds = time;
                            if (tracked) ReadPose(tracker, _latest);
                            _pending = true;
                        }
                    }
                }
                finally { Marshal.FreeHGlobal(buffer); }
            }
            catch (Exception ex) { _failure = ex; }
        }

        public bool TryReadLatest(FaceFrame destination)
        {
            if (_failure != null) throw new InvalidOperationException(_failure.Message, _failure);
            lock (_latest)
            {
                if (!_pending || _disposed) return false;
                destination.CopyFrom(_latest);
                _pending = false;
                return true;
            }
        }

        static void ReadPose(MediaPipeFaceLandmarker tracker, FaceFrame frame)
        {
            // Report raw pose just like VTS. Only CaptureSession owns the neutral pose and its reset.
            var m = tracker.Transform;
            var forward = new Vector3(-m[8], -m[9], m[10]);
            var up = new Vector3(m[4], m[5], -m[6]);
            if (forward.sqrMagnitude < 1e-6f || up.sqrMagnitude < 1e-6f) return;
            frame.Position = new Vector3(-m[12], m[13], m[14]) * .01f;
            frame.Rotation = Quaternion.LookRotation(forward, up);
            var e = frame.Rotation.eulerAngles;
            frame.RotationDegrees = new Vector3(-Mathf.DeltaAngle(0, e.y), -Mathf.DeltaAngle(0, e.x),
                Mathf.DeltaAngle(0, e.z));
            frame.Tracked = true;
            for (int i = 0; i < FaceFrame.ChannelCount; i++) frame[(F)i] = tracker.Weights[i];
            frame.EyeLeft = new Vector3(frame[F.EyeLookOutLeft] - frame[F.EyeLookInLeft],
                frame[F.EyeLookUpLeft] - frame[F.EyeLookDownLeft], 0);
            frame.EyeRight = new Vector3(frame[F.EyeLookInRight] - frame[F.EyeLookOutRight],
                frame[F.EyeLookUpRight] - frame[F.EyeLookDownRight], 0);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _worker?.Join();
        }
    }
}
