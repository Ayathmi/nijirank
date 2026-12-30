using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Nijirank.Tweening
{
    /// <summary>
    /// A fixed-capacity timeline owned by the main thread. Tick once per frame.
    /// UI methods use unscaled time by default. Durations of zero snap on the first tick
    /// after their delay, so fluent options and awaiters can still be attached.
    /// Cache delegates passed to Value and OnComplete to avoid caller-side closures.
    /// </summary>
    public sealed class TweenEngine : IDisposable
    {
        private enum Kind : byte
        {
            None, Scalar, Vector, CanvasAlpha, GraphicAlpha, Tint,
            Position, LocalPosition, LocalScale, LocalRotation, Anchor, Size
        }

        private struct Slot
        {
            public ulong Version;
            public int Position;
            public Kind Kind;
            public Object Target;
            public Vector4 From, To;
            public Delegate Setter;
            public Action Callback;
            public float Duration, Delay;
            public double Elapsed;
            public int Passes;
            public Ease Ease;
            public bool Yoyo, Paused, Unscaled, Writing, Succeeded;
            public CancellationToken Cancellation;
            public AutoResetUniTaskCompletionSource Pending;
        }

        private readonly Slot[] _slots;
        // Indices before Count are active. Remaining indices are the free stack.
        private readonly int[] _indices;
        private readonly TweenHandle[] _snapshot;
        private bool _ticking, _disposed;

        public int Capacity => _slots.Length;
        public int Count { get; private set; }

        public TweenEngine(int capacity = 256)
        {
            if (capacity < 1) throw new ArgumentOutOfRangeException(nameof(capacity));
            _slots = new Slot[capacity];
            _indices = new int[capacity];
            _snapshot = new TweenHandle[capacity];
            for (int i = 0; i < capacity; i++) _indices[i] = i;
        }

        /// <summary>Optionally prime UniTask's shared source pool up to Capacity before first use.</summary>
        public void Warmup()
        {
            ThrowIfDisposed();
            if (Count != 0) throw new InvalidOperationException("Warm up before starting any tweens.");
            for (int i = 0; i < Capacity; i++) _slots[i].Pending = AutoResetUniTaskCompletionSource.Create();
            for (int i = 0; i < Capacity; i++)
            {
                var pending = _slots[i].Pending;
                _slots[i].Pending = null;
                pending.TrySetResult();
                pending.Task.GetAwaiter().GetResult();
            }
        }

        public TweenHandle Value(float from, float to, float duration, Action<float> setter, bool unscaled = false) =>
            Rent(Kind.Scalar, null, new Vector4(from, 0, 0, 0), new Vector4(to, 0, 0, 0), duration, unscaled,
                setter ?? throw new ArgumentNullException(nameof(setter)));

        public TweenHandle Value(Vector3 from, Vector3 to, float duration, Action<Vector3> setter, bool unscaled = false) =>
            Rent(Kind.Vector, null, from, to, duration, unscaled, setter ?? throw new ArgumentNullException(nameof(setter)));

        public TweenHandle Fade(CanvasGroup target, float to, float duration, bool unscaled = true) =>
            Rent(Kind.CanvasAlpha, target, new Vector4(target.alpha, 0, 0, 0), new Vector4(to, 0, 0, 0), duration, unscaled);

        public TweenHandle Fade(Graphic target, float to, float duration, bool unscaled = true) =>
            Rent(Kind.GraphicAlpha, target, new Vector4(target.color.a, 0, 0, 0), new Vector4(to, 0, 0, 0), duration, unscaled);

        public TweenHandle Tint(Graphic target, Color to, float duration, bool unscaled = true) =>
            Rent(Kind.Tint, target, target.color, to, duration, unscaled);

        public TweenHandle Move(Transform target, Vector3 to, float duration, bool unscaled = false) =>
            Rent(Kind.Position, target, target.position, to, duration, unscaled);

        public TweenHandle LocalMove(Transform target, Vector3 to, float duration, bool unscaled = false) =>
            Rent(Kind.LocalPosition, target, target.localPosition, to, duration, unscaled);

        public TweenHandle Scale(Transform target, Vector3 to, float duration, bool unscaled = false) =>
            Rent(Kind.LocalScale, target, target.localScale, to, duration, unscaled);

        public TweenHandle LocalRotate(Transform target, Quaternion to, float duration, bool unscaled = false)
        {
            var from = target.localRotation;
            return Rent(Kind.LocalRotation, target, new Vector4(from.x, from.y, from.z, from.w),
                new Vector4(to.x, to.y, to.z, to.w), duration, unscaled);
        }

        public TweenHandle Anchor(RectTransform target, Vector2 to, float duration, bool unscaled = true) =>
            Rent(Kind.Anchor, target, target.anchoredPosition, to, duration, unscaled);

        public TweenHandle SizeDelta(RectTransform target, Vector2 to, float duration, bool unscaled = true) =>
            Rent(Kind.Size, target, target.sizeDelta, to, duration, unscaled);

        private TweenHandle Rent(Kind kind, Object target, Vector4 from, Vector4 to, float duration,
            bool unscaled, Delegate setter = null)
        {
            ThrowIfDisposed();
            CheckTime(duration, nameof(duration));
            if (Count == Capacity) throw new InvalidOperationException("Tween capacity exhausted.");
            int index = _indices[Count];
            ref Slot slot = ref _slots[index];
            slot = new Slot
            {
                Version = unchecked(slot.Version + 1),
                Kind = kind, Target = target, Setter = setter, From = from, To = to,
                Position = Count++, Duration = duration, Passes = 1, Unscaled = unscaled
            };
            return new TweenHandle(this, index, slot.Version);
        }

        private static void CheckTime(float value, string name)
        {
            if (!(value >= 0f) || float.IsInfinity(value)) throw new ArgumentOutOfRangeException(name);
        }

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(TweenEngine));
        }

        internal bool IsActive(TweenHandle h)
        {
            ref Slot slot = ref _slots[h.Index];
            return slot.Version == h.Version && slot.Kind != Kind.None;
        }

        internal bool IsPaused(TweenHandle h) => _slots[h.Index].Paused;

        internal bool SetPaused(TweenHandle h, bool paused)
        {
            _slots[h.Index].Paused = paused;
            return true;
        }

        internal void SetCallback(TweenHandle h, Action callback)
        {
            if (IsActive(h)) _slots[h.Index].Callback = callback;
        }

        internal void SetEase(TweenHandle h, Ease ease)
        {
            if (IsActive(h)) _slots[h.Index].Ease = ease;
        }

        internal void SetDelay(TweenHandle h, float seconds)
        {
            if (!IsActive(h)) return;
            CheckTime(seconds, nameof(seconds));
            _slots[h.Index].Delay = seconds;
        }

        internal void SetLoops(TweenHandle h, int count, bool yoyo)
        {
            if (!IsActive(h)) return;
            if (count == 0 || count < -1 || (count == -1 && _slots[h.Index].Duration == 0f))
                throw new ArgumentOutOfRangeException(nameof(count));
            _slots[h.Index].Passes = count;
            _slots[h.Index].Yoyo = yoyo;
        }

        internal UniTask Wait(TweenHandle h, CancellationToken token)
        {
            ref Slot slot = ref _slots[h.Index];
            if (!IsActive(h))
                return slot.Version == h.Version && slot.Succeeded ? UniTask.CompletedTask : UniTask.FromCanceled();
            if (slot.Pending != null) throw new InvalidOperationException("This tween already has a waiter.");
            slot.Cancellation = token;
            if (Canceled(ref slot))
            {
                Kill(h);
                return UniTask.FromCanceled(token.IsCancellationRequested ? token : new CancellationToken(true));
            }
            slot.Pending = AutoResetUniTaskCompletionSource.Create();
            return slot.Pending.Task;
        }

        public void Tick(float deltaTime, float unscaledDeltaTime)
        {
            ThrowIfDisposed();
            CheckTime(deltaTime, nameof(deltaTime));
            CheckTime(unscaledDeltaTime, nameof(unscaledDeltaTime));
            if (_ticking) throw new InvalidOperationException("Recursive Tick is not supported.");
            _ticking = true;
            try
            {
                // Any setter, completion callback or await continuation can kill or replace other
                // slots. New timelines must wait for the next tick, even at the same array index.
                int count = Count;
                for (int i = 0; i < count; i++)
                {
                    int index = _indices[i];
                    _snapshot[i] = new TweenHandle(this, index, _slots[index].Version);
                }
                for (int i = 0; i < count; i++)
                {
                    var h = _snapshot[i];
                    if (!IsActive(h)) continue;
                    ref Slot slot = ref _slots[h.Index];
                    if (Canceled(ref slot)) { Kill(h); continue; }
                    if (slot.Paused || slot.Writing) continue;
                    slot.Elapsed += slot.Unscaled ? unscaledDeltaTime : deltaTime;
                    double elapsed = slot.Elapsed - slot.Delay;
                    if (elapsed < 0d) continue;
                    if (slot.Duration == 0 || (slot.Passes > 0 && elapsed >= (double)slot.Duration * slot.Passes))
                    {
                        Complete(h);
                        continue;
                    }

                    double phase = elapsed / slot.Duration;
                    double pass = Math.Floor(phase);
                    float progress = (float)(phase - pass);
                    if (slot.Yoyo && pass % 2d >= 1d) progress = 1f - progress;
                    Write(h, Easing.Evaluate(slot.Ease, progress));
                }
            }
            finally { _ticking = false; }
        }

        private static bool Canceled(ref Slot slot) =>
            slot.Cancellation.IsCancellationRequested || (slot.Setter == null && !slot.Target);

        internal bool Kill(TweenHandle h)
        {
            if (!IsActive(h)) return false;
            Finish(h, false);
            return true;
        }

        internal bool Complete(TweenHandle h)
        {
            if (!IsActive(h)) return false;
            ref Slot slot = ref _slots[h.Index];
            if (slot.Writing) return false;
            if (Canceled(ref slot)) { Kill(h); return false; }
            float end = slot.Yoyo && slot.Passes > 0 && slot.Passes % 2 == 0 ? 0f : 1f;
            Write(h, end);
            if (!IsActive(h)) return false;
            if (Canceled(ref slot)) { Kill(h); return false; }
            Finish(h, true);
            return true;
        }

        private void Write(TweenHandle h, float progress)
        {
            ref Slot slot = ref _slots[h.Index];
            slot.Writing = true;
            try
            {
                var value = progress == 1f ? slot.To : progress == 0f ? slot.From :
                    Vector4.LerpUnclamped(slot.From, slot.To, progress);
                switch (slot.Kind)
                {
                    case Kind.Scalar: ((Action<float>)slot.Setter)(value.x); break;
                    case Kind.Vector: ((Action<Vector3>)slot.Setter)(value); break;
                    case Kind.CanvasAlpha: ((CanvasGroup)slot.Target).alpha = Mathf.Clamp01(value.x); break;
                    case Kind.GraphicAlpha:
                        var graphic = (Graphic)slot.Target;
                        var color = graphic.color;
                        color.a = Mathf.Clamp01(value.x);
                        graphic.color = color;
                        break;
                    case Kind.Tint: ((Graphic)slot.Target).color = value; break;
                    case Kind.Position: ((Transform)slot.Target).position = value; break;
                    case Kind.LocalPosition: ((Transform)slot.Target).localPosition = value; break;
                    case Kind.LocalScale: ((Transform)slot.Target).localScale = value; break;
                    case Kind.LocalRotation:
                        var a = slot.From;
                        var b = slot.To;
                        ((Transform)slot.Target).localRotation = Quaternion.SlerpUnclamped(
                            new Quaternion(a.x, a.y, a.z, a.w), new Quaternion(b.x, b.y, b.z, b.w), progress);
                        break;
                    case Kind.Anchor: ((RectTransform)slot.Target).anchoredPosition = value; break;
                    case Kind.Size: ((RectTransform)slot.Target).sizeDelta = value; break;
                }
            }
            catch (Exception error)
            {
                if (IsActive(h)) Finish(h, false, error);
                else Debug.LogException(error);
            }
            finally { if (IsActive(h)) slot.Writing = false; }
        }

        private void Finish(TweenHandle h, bool success, Exception error = null)
        {
            ref Slot slot = ref _slots[h.Index];
            var pending = slot.Pending;
            var cancellation = slot.Cancellation;
            var callback = slot.Callback;

            // Release first, including all captured references. The callback may use this very slot.
            int moved = _indices[--Count];
            _indices[slot.Position] = moved;
            _slots[moved].Position = slot.Position;
            _indices[Count] = h.Index;
            slot = new Slot { Version = h.Version, Succeeded = success };

            if (success && callback != null)
            {
                try { callback(); }
                catch (Exception ex)
                {
                    error = ex;
                    if (slot.Version == h.Version) slot.Succeeded = false;
                }
            }
            if (error != null)
            {
                if (pending != null) pending.TrySetException(error);
                else Debug.LogException(error);
            }
            else if (success) pending?.TrySetResult();
            else if (pending != null) pending.TrySetCanceled(
                cancellation.IsCancellationRequested ? cancellation : new CancellationToken(true));
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            while (Count > 0)
            {
                int index = _indices[Count - 1];
                Finish(new TweenHandle(this, index, _slots[index].Version), false);
            }
        }
    }
}
