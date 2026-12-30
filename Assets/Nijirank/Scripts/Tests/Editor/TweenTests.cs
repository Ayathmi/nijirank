using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Nijirank.Tweening;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Nijirank.Tests.Editor
{
    public sealed class TweenTests
    {
        private float _sample;
        private void Sample(float value) => _sample = value;

        [Test]
        public void WarmedValueTweensAllocateNoManagedMemoryIncludingSingleConsumerAwaitables()
        {
            using var engine = new TweenEngine(4);
            engine.Warmup();
            Action<float> setter = Sample;
            for (int i = 0; i < 32; i++) OnePass(engine, setter);
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++) OnePass(engine, setter);
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.That(bytes, Is.Zero);
            Assert.That(engine.Count, Is.Zero);
            Assert.That(_sample, Is.EqualTo(1f));
        }

        private static void OnePass(TweenEngine engine, Action<float> setter)
        {
            var pending = AwaitValue(engine, setter);
            engine.Tick(0.25f, 1f);
            engine.Tick(0.75f, 1f);
            pending.GetAwaiter().GetResult();
        }

        private static async UniTask AwaitValue(TweenEngine engine, Action<float> setter)
        {
            await engine.Value(-1f, 1f, 1f, setter).SetEase(Ease.OutCubic);
        }

        [Test]
        public void WarmedCanvasGroupAndRectTransformTweensAllocateNoManagedMemory()
        {
            using var engine = new TweenEngine(2);
            engine.Warmup();
            var go = new GameObject("Tween allocation test", typeof(RectTransform), typeof(CanvasGroup));
            try
            {
                var rect = (RectTransform)go.transform;
                var group = go.GetComponent<CanvasGroup>();
                for (int i = 0; i < 32; i++) UiPass(engine, group, rect, i & 1);
                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 1000; i++) UiPass(engine, group, rect, i & 1);
                long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
                Assert.That(bytes, Is.Zero);
                Assert.That(engine.Count, Is.Zero);
                Assert.That(group.alpha, Is.EqualTo(1f));
                Assert.That(rect.anchoredPosition.y, Is.EqualTo(20f));
            }
            finally { Object.DestroyImmediate(go); }
        }

        private static void UiPass(TweenEngine engine, CanvasGroup group, RectTransform rect, int target)
        {
            var fade = engine.Fade(group, target, 1f).ToUniTask();
            var move = engine.Anchor(rect, new Vector2(0, 20 * target), 1f).ToUniTask();
            engine.Tick(0f, .5f);
            engine.Tick(0f, .5f);
            fade.GetAwaiter().GetResult();
            move.GetAwaiter().GetResult();
        }

        [Test]
        public void UnscaledUiAdvancesWhenSceneIsPausedAndDestroyedTargetsCancel()
        {
            using var engine = new TweenEngine(4);
            var go = new GameObject("Tween UI test", typeof(RectTransform), typeof(CanvasGroup), typeof(Image));
            try
            {
                var group = go.GetComponent<CanvasGroup>();
                var graphic = go.GetComponent<Image>();
                var rect = (RectTransform)go.transform;
                var fade = engine.Fade(group, 0, 1f).ToUniTask();
                engine.Fade(graphic, 0, 1f);
                engine.Anchor(rect, new Vector2(0, 20), 1f);
                var scale = engine.Scale(rect, Vector3.one * 2f, 1f).ToUniTask();
                engine.Tick(0f, 0.5f);
                Assert.That(group.alpha, Is.EqualTo(0.5f).Within(0.001f));
                Assert.That(graphic.color.a, Is.EqualTo(0.5f).Within(0.001f));
                Assert.That(rect.anchoredPosition.y, Is.EqualTo(10f).Within(0.001f));
                Assert.That(rect.localScale.x, Is.EqualTo(1f).Within(0.001f));
                engine.Tick(0f, 0.5f);
                fade.GetAwaiter().GetResult();
                Object.DestroyImmediate(go);
                engine.Tick(1f, 1f);
                Assert.That(scale.Status, Is.EqualTo(UniTaskStatus.Canceled));
                Assert.Throws<OperationCanceledException>(() => scale.GetAwaiter().GetResult());
                Assert.That(engine.Count, Is.Zero);
            }
            finally { if (go) Object.DestroyImmediate(go); }
        }

        [Test]
        public void DelayYoyoPauseAndLargeStepsFollowAbsoluteTime()
        {
            using var engine = new TweenEngine(1);
            _sample = -1;
            var handle = engine.Value(0, 1, 1, Sample).SetLoops(4, true).SetDelay(0.5f);
            handle.Pause();
            engine.Tick(100, 100);
            Assert.That(handle.IsPaused, Is.True);
            handle.Resume();
            engine.Tick(0.25f, 0);
            Assert.That(_sample, Is.EqualTo(-1));
            engine.Tick(1.5f, 0);
            Assert.That(_sample, Is.EqualTo(0.75f));
            engine.Tick(100, 0);
            Assert.That(_sample, Is.Zero);
            Assert.That(handle.IsActive, Is.False);
            var forever = engine.Value(0, 5, 1, Sample).SetLoops(-1, true);
            engine.Tick(1001.25f, 0);
            Assert.That(_sample, Is.EqualTo(3.75f));
            Assert.That(forever.Complete(), Is.True);
            Assert.That(_sample, Is.EqualTo(5));
        }

        [Test]
        public void CanceledPausedTweenDoesNotTouchReplacement()
        {
            using var engine = new TweenEngine(1);
            using var cts = new CancellationTokenSource();
            var h = engine.Value(1, 2, 1, Sample);
            var wait = h.ToUniTask(cts.Token);
            h.Pause();
            cts.Cancel();
            engine.Tick(0, 0);
            var error = Assert.Throws<OperationCanceledException>(() => wait.GetAwaiter().GetResult());
            Assert.That(error.CancellationToken, Is.EqualTo(cts.Token));
            var replacement = engine.Value(0, 2, 2, Sample);
            Assert.That(h.Kill(), Is.False);
            Assert.That(h.Complete(), Is.False);
            Assert.That(h.Pause(), Is.False);
            engine.Tick(1, 0);
            Assert.That(replacement.IsActive, Is.True);
            Assert.That(_sample, Is.EqualTo(1));
        }

        [Test]
        public void AlreadyCanceledTokenAndDisposalCancelWithoutCompletionCallback()
        {
            using var engine = new TweenEngine(1);
            int callbacks = 0;
            var h = engine.Value(0, 1, 1, Sample).OnComplete(() => callbacks++);
            var first = h.ToUniTask(new CancellationToken(true));
            Assert.Throws<OperationCanceledException>(() => first.GetAwaiter().GetResult());
            var second = engine.Value(0, 1, 1, Sample).OnComplete(() => callbacks++).ToUniTask();
            engine.Dispose();
            Assert.Throws<OperationCanceledException>(() => second.GetAwaiter().GetResult());
            Assert.That(callbacks, Is.Zero);
            Assert.That(engine.Count, Is.Zero);
            Assert.Throws<ObjectDisposedException>(() => engine.Value(0, 1, 1, Sample));
        }

        [Test]
        public void SetterMayReplaceSelfAndAnotherSlotWithoutConsumingTheirFirstTick()
        {
            using var engine = new TweenEngine(2);
            TweenHandle a = default, b = default, replacement = default;
            int newWrites = 0;
            a = engine.Value(0, 1, 1, _ =>
            {
                a.Kill();
                b.Kill();
                engine.Value(3, 4, 1, x => newWrites++);
                replacement = engine.Value(5, 6, 1, x => newWrites++);
            });
            b = engine.Value(0, 1, 1, Sample);
            var canceled = a.ToUniTask();
            engine.Tick(1, 1);
            Assert.Throws<OperationCanceledException>(() => canceled.GetAwaiter().GetResult());
            Assert.That(replacement.IsActive, Is.True);
            Assert.That(newWrites, Is.Zero);
            Assert.That(engine.Count, Is.EqualTo(2));
            engine.Tick(1, 1);
            Assert.That(newWrites, Is.EqualTo(2));
            Assert.That(engine.Count, Is.Zero);
        }

        [Test]
        public void CompletionCanReuseCapacityOneBeforeTheOriginalAwaitResumes()
        {
            using var engine = new TweenEngine(1);
            TweenHandle next = default;
            var first = engine.Value(1, 2, 0, Sample).OnComplete(() => next = engine.Value(5, 10, 1, Sample));
            var wait = first.ToUniTask();
            Assert.Throws<InvalidOperationException>(() => first.ToUniTask());
            bool resumed = false;
            var awaiter = wait.GetAwaiter();
            awaiter.OnCompleted(() => { awaiter.GetResult(); resumed = next.IsActive; });
            engine.Tick(1, 0);
            Assert.That(resumed, Is.True);
            Assert.That(_sample, Is.EqualTo(2));
            engine.Tick(0.5f, 0);
            Assert.That(_sample, Is.EqualTo(7.5f));
        }

        [Test]
        public void SetterAndCallbackErrorsFaultWaitersWithoutAbortingTheFrame()
        {
            using var engine = new TweenEngine(3);
            var fault = engine.Value(0f, 1f, 1f, _ => throw new ArgumentException()).ToUniTask();
            var second = engine.Value(0f, 1f, 1f, Sample)
                .OnComplete(() => throw new InvalidOperationException()).ToUniTask();
            engine.Value(0, 10, 1, Sample);
            engine.Tick(1, 1);
            Assert.Throws<ArgumentException>(() => fault.GetAwaiter().GetResult());
            Assert.Throws<InvalidOperationException>(() => second.GetAwaiter().GetResult());
            Assert.That(_sample, Is.EqualTo(10));
            Assert.That(engine.Count, Is.Zero);
        }
    }
}
