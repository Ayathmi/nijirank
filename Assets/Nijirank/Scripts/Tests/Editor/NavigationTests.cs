using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Nijirank.Foundation;
using Nijirank.Features.Tracking;
using Nijirank.Tracking;
using Nijirank.Tweening;
using Nijirank.UI;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Nijirank.Tests.Editor
{
    public sealed class NavigationTests
    {
        ServiceScope _services;
        UIStack _stack;
        TweenEngine _tweens;
        RectTransform _root;
        TrackingStatusView _template;
        TrackingStatusModel _model;

        [SetUp]
        public void Start()
        {
            _root = (RectTransform)new GameObject("Navigation test", typeof(RectTransform)).transform;
            _template = new GameObject("Status", typeof(RectTransform), typeof(TrackingStatusView))
                .GetComponent<TrackingStatusView>();
            _template.gameObject.SetActive(false);
            _template.FadeSeconds = 0f;
            _model = new TrackingStatusModel();
            _services = new ServiceScope();
            _tweens = new TweenEngine(4);
            _stack = new UIStack(_root, _services);
            _services.RegisterInstance(_tweens, true).RegisterInstance(_stack);
        }

        [TearDown]
        public void End()
        {
            _stack.Dispose();
            _services.Dispose();
            Object.DestroyImmediate(_template.gameObject);
            Object.DestroyImmediate(_root.gameObject);
        }

        UIRoute<TrackingStatusView> Route() => TrackingStatusController.Route(_template, _model);
        TrackingStatusView Push() => _stack.PushAsync(Route()).GetAwaiter().GetResult();

        [Test]
        public void StackIsLifoAndOnlyTheTopViewReceivesInput()
        {
            var a = Push();
            var b = Push();
            Assert.AreSame(b, _stack.Top);
            Assert.AreEqual(ViewState.Covered, a.State);
            Assert.IsFalse(a.GetComponent<CanvasGroup>().blocksRaycasts);
            Assert.IsTrue(b.CanInteract);
            Assert.AreEqual("等待面捕", b.StatusText);
            _model.Tracked = true;
            Assert.AreEqual("已追踪", b.StatusText);
            a.RequestClose();
            Assert.AreEqual(2, _stack.Count);
            var lifetime = b.Lifetime;
            b.RequestClose();
            Assert.IsTrue(lifetime.IsCancellationRequested);
            Assert.IsTrue(b == null);
            Assert.IsTrue(a.CanInteract);
            Assert.AreSame(a, _stack.Top);
            _model.Tracked = false;
            Assert.AreEqual("等待面捕", a.StatusText);
            _stack.ClearAsync().GetAwaiter().GetResult();
            Assert.IsFalse(_stack.PopAsync().GetAwaiter().GetResult());
            Assert.Zero(_root.childCount);
        }

        [Test]
        public void InvalidFactoryRegistrationRollsBackWithoutLosingPreviousView()
        {
            var a = Push();
            var bad = UIRoute<TrackingStatusView>.FromPrefab(_template,
                _ => throw new InvalidOperationException("Missing controller"));
            Assert.Throws<InvalidOperationException>(() => _stack.PushAsync(bad).GetAwaiter().GetResult());
            Assert.AreSame(a, _stack.Top);
            Assert.IsTrue(a.CanInteract);
            Assert.AreEqual(1, _root.childCount);
            Assert.IsFalse(_stack.IsBusy);
        }

        [Test]
        public void CanceledEntryAndExitRestoreUnderlyingStackAndOpacity()
        {
            var first = Push();
            _template.FadeSeconds = 1;
            using var push = new CancellationTokenSource();
            var adding = _stack.PushAsync(Route(), push.Token);
            Assert.IsTrue(_stack.IsBusy);
            Assert.Throws<InvalidOperationException>(() => _stack.PopAsync().GetAwaiter().GetResult());
            _tweens.Tick(0, .5f);
            push.Cancel();
            _tweens.Tick(0, .1f);
            Assert.Catch<OperationCanceledException>(() => adding.GetAwaiter().GetResult());
            Assert.IsTrue(first.CanInteract);
            Assert.AreSame(first, _stack.Top);
            using var pop = new CancellationTokenSource();
            first.FadeSeconds = 1;
            var removing = _stack.PopAsync(pop.Token);
            _tweens.Tick(0, .5f);
            Assert.AreEqual(.5f, first.GetComponent<CanvasGroup>().alpha, .001f);
            pop.Cancel();
            _tweens.Tick(0, .1f);
            Assert.Catch<OperationCanceledException>(() => removing.GetAwaiter().GetResult());
            Assert.IsTrue(first.CanInteract);
            Assert.AreEqual(1f, first.GetComponent<CanvasGroup>().alpha);
            Assert.Zero(_tweens.Count);
        }

        [Test]
        public void FailedAsyncLoadRestoresInteractionAndReleasesBusyState()
        {
            var first = Push();
            var pending = new UniTaskCompletionSource<TrackingStatusView>();
            var route = new UIRoute<TrackingStatusView>((parent, token) => pending.Task,
                s => TrackingStatusController.Register(s, _model));
            var push = _stack.PushAsync(route);
            Assert.IsFalse(first.CanInteract);
            Assert.IsTrue(_stack.IsBusy);
            pending.TrySetException(new InvalidOperationException("Load failed"));
            Assert.Throws<InvalidOperationException>(() => push.GetAwaiter().GetResult());
            Assert.AreSame(first, _stack.Top);
            Assert.IsTrue(first.CanInteract);
            Assert.IsFalse(_stack.IsBusy);
            Assert.AreEqual(1, _root.childCount);
        }

        [Test]
        public void DisposedStackReleasesLateLoaderResultOnce()
        {
            var pending = new UniTaskCompletionSource<TrackingStatusView>();
            int released = 0;
            var route = new UIRoute<TrackingStatusView>((parent, token) => pending.Task,
                s => TrackingStatusController.Register(s, _model), view =>
                {
                    released++;
                    Object.DestroyImmediate(view.gameObject);
                });
            var push = _stack.PushAsync(route);
            _stack.Dispose();
            pending.TrySetResult(Object.Instantiate(_template, _root));
            Assert.Catch<OperationCanceledException>(() => push.GetAwaiter().GetResult());
            Assert.Zero(_root.childCount);
            Assert.AreEqual(1, released);
        }

        [Test]
        public void AFrameCanBeReusedWithoutCarryingTrackingAcrossFaces()
        {
            var f = new FaceFrame { Tracked = true, TimestampMilliseconds = 123 };
            Assert.AreEqual(52, FaceFrame.ChannelCount);
            f[FaceChannel.TongueOut] = 2f;
            f[FaceChannel.EyeWideRight] = float.NaN;
            Assert.AreEqual(1f, f[FaceChannel.TongueOut]);
            Assert.Zero(f[FaceChannel.EyeWideRight]);
            f.Clear();
            Assert.IsFalse(f.Tracked);
            Assert.Zero(f.TimestampMilliseconds);
            Assert.Zero(f[FaceChannel.TongueOut]);
        }
    }
}
