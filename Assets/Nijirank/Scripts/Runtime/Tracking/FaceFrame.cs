using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace Nijirank.Tracking
{
    // Internal indices. Each wire protocol must map its own keys explicitly.
    public enum FaceChannel
    {
        EyeBlinkLeft, EyeLookDownLeft, EyeLookInLeft, EyeLookOutLeft, EyeLookUpLeft, EyeSquintLeft, EyeWideLeft,
        EyeBlinkRight, EyeLookDownRight, EyeLookInRight, EyeLookOutRight, EyeLookUpRight, EyeSquintRight, EyeWideRight,
        JawForward, JawRight, JawLeft, JawOpen, MouthClose, MouthFunnel, MouthPucker, MouthLeft, MouthRight,
        MouthSmileLeft, MouthSmileRight, MouthFrownLeft, MouthFrownRight, MouthDimpleLeft, MouthDimpleRight,
        MouthStretchLeft, MouthStretchRight, MouthRollLower, MouthRollUpper, MouthShrugLower, MouthShrugUpper,
        MouthPressLeft, MouthPressRight, MouthLowerDownLeft, MouthLowerDownRight, MouthUpperUpLeft, MouthUpperUpRight,
        BrowDownLeft, BrowDownRight, BrowInnerUp, BrowOuterUpLeft, BrowOuterUpRight,
        CheekPuff, CheekSquintLeft, CheekSquintRight, NoseSneerLeft, NoseSneerRight, TongueOut
    }

    // The consumer owns the frame and reuses it across samples.
    public sealed class FaceFrame
    {
        public const int ChannelCount = (int)FaceChannel.TongueOut + 1;
        readonly float[] _weights = new float[ChannelCount];

        public long TimestampMilliseconds { get; set; }
        public bool Tracked { get; set; }
        public int Hotkey { get; set; } = -1;
        public Vector3 Position { get; set; }
        // VTube Studio transmits yaw, pitch and roll in x, y and z respectively.
        public Vector3 RotationDegrees { get; set; }
        public Vector3 EyeLeft { get; set; }
        public Vector3 EyeRight { get; set; }
        public Quaternion Rotation { get; set; } = Quaternion.identity;
        public float this[FaceChannel key]
        {
            get => _weights[(int)key];
            set => _weights[(int)key] = float.IsNaN(value) ? 0f : Mathf.Clamp01(value);
        }

        public void Clear()
        {
            TimestampMilliseconds = 0;
            Tracked = false;
            Hotkey = -1;
            Position = Vector3.zero;
            RotationDegrees = EyeLeft = EyeRight = Vector3.zero;
            Rotation = Quaternion.identity;
            Array.Clear(_weights, 0, _weights.Length);
        }

        internal void CopyFrom(FaceFrame sample)
        {
            if (!sample.Tracked) Clear();
            TimestampMilliseconds = sample.TimestampMilliseconds;
            Tracked = sample.Tracked;
            Hotkey = sample.Hotkey;
            if (!Tracked) return;
            Position = sample.Position;
            RotationDegrees = sample.RotationDegrees;
            Rotation = sample.Rotation;
            EyeLeft = sample.EyeLeft;
            EyeRight = sample.EyeRight;
            Array.Copy(sample._weights, _weights, ChannelCount);
        }
    }

    public interface IFaceSource : IDisposable
    {
        UniTask ConnectAsync(CancellationToken cancellationToken);
        bool TryReadLatest(FaceFrame destination);
    }
}
