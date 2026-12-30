using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace Nijirank.Tweening
{
    public enum Ease
    {
        Linear, InQuad, OutQuad, InOutQuad, InCubic, OutCubic, InOutCubic,
        InSine, OutSine, InOutSine, SmoothStep, OutBack
    }

    public static class Easing
    {
        public static float Evaluate(Ease ease, float t)
        {
            if (t <= 0f) return 0f;
            if (t >= 1f) return 1f;
            float u = 1f - t;
            switch (ease)
            {
                case Ease.InQuad: return t * t;
                case Ease.OutQuad: return 1f - u * u;
                case Ease.InOutQuad: return t < 0.5f ? 2f * t * t : 1f - 2f * u * u;
                case Ease.InCubic: return t * t * t;
                case Ease.OutCubic: return 1f - u * u * u;
                case Ease.InOutCubic: return t < 0.5f ? 4f * t * t * t : 1f - 4f * u * u * u;
                case Ease.InSine: return 1f - Mathf.Cos(t * Mathf.PI * 0.5f);
                case Ease.OutSine: return Mathf.Sin(t * Mathf.PI * 0.5f);
                case Ease.InOutSine: return (1f - Mathf.Cos(t * Mathf.PI)) * 0.5f;
                case Ease.SmoothStep: return t * t * (3f - 2f * t);
                case Ease.OutBack: return 1f + u * u * (1.70158f - 2.70158f * u);
                default: return t;
            }
        }
    }

    /// <summary>A main-thread lease. Stale handles never affect replacement tweens.</summary>
    public readonly struct TweenHandle
    {
        private readonly TweenEngine _owner;
        internal readonly int Index;
        internal readonly ulong Version;

        internal TweenHandle(TweenEngine owner, int index, ulong version)
        {
            _owner = owner;
            Index = index;
            Version = version;
        }

        public bool IsActive => _owner != null && _owner.IsActive(this);
        public bool IsPaused => IsActive && _owner.IsPaused(this);

        public TweenHandle SetEase(Ease ease)
        {
            _owner?.SetEase(this, ease);
            return this;
        }

        /// <summary>Delay before the first pass only. Configure before the first tick.</summary>
        public TweenHandle SetDelay(float seconds)
        {
            _owner?.SetDelay(this, seconds);
            return this;
        }

        /// <summary>Total passes, including the first. Use -1 to repeat indefinitely.</summary>
        public TweenHandle SetLoops(int count, bool yoyo = false)
        {
            _owner?.SetLoops(this, count, yoyo);
            return this;
        }

        /// <summary>Replaces the completion callback. Canceled tweens skip the callback.</summary>
        public TweenHandle OnComplete(Action callback)
        {
            _owner?.SetCallback(this, callback);
            return this;
        }

        public bool Pause() => IsActive && _owner.SetPaused(this, true);
        public bool Resume() => IsActive && _owner.SetPaused(this, false);
        public bool Kill() => IsActive && _owner.Kill(this);
        public bool Complete() => IsActive && _owner.Complete(this);

        /// <summary>
        /// Attach once while active and consume once on the main thread. Cancellation is
        /// sampled even while paused. Kill, target destruction and disposal cancel the wait.
        /// Attach all waits before composing them with UniTask.WhenAll.
        /// </summary>
        public UniTask ToUniTask(CancellationToken token = default) =>
            _owner == null ? UniTask.FromCanceled() : _owner.Wait(this, token);

        public UniTask.Awaiter GetAwaiter() => ToUniTask().GetAwaiter();
    }
}
