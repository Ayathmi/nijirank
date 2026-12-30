using System.Collections;
using System.Threading;
using Cysharp.Threading.Tasks;
using Nijirank.Features.Tracking;
using Nijirank.Host;
using Nijirank.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;

namespace Nijirank.Tests.PlayMode
{
    public sealed class HostTests
    {
        [UnityTest, Timeout(15000)]
        public IEnumerator HostDrivesModalStackAndRollsBackCancellationWhilePaused() =>
            UniTask.ToCoroutine(async () =>
            {
                bool ownsHost = !NijirankHost.Current;
                var host = ownsHost ? new GameObject("Test Host").AddComponent<NijirankHost>() : NijirankHost.Current;
                var template = new GameObject("Status", typeof(RectTransform));
                template.SetActive(false);
                var prefab = template.AddComponent<TrackingStatusView>();
                prefab.FadeSeconds = .05f;
                var previousScale = Time.timeScale;
                var stack = host.Views;
                try
                {
                    Time.timeScale = 0f;
                    Assert.That(stack.Count, Is.Zero);
                    Assert.That(host.Canvas.renderMode, Is.EqualTo(RenderMode.ScreenSpaceOverlay));
                    Assert.That(EventSystem.current, Is.Not.Null);
                    Assert.That(host.Services.Resolve<UIStack>(), Is.SameAs(stack));
                    var model = new TrackingStatusModel();
                    var route = TrackingStatusController.Route(prefab, model);
                    var first = await stack.PushAsync(route);
                    Assert.That(first.StatusText, Is.EqualTo("等待面捕"));
                    Assert.That(first.CanInteract, Is.True);
                    var second = await stack.PushAsync(route);
                    Assert.That(first.CanInteract, Is.False);
                    Assert.That(first.GetComponent<CanvasGroup>().blocksRaycasts, Is.False);
                    model.Tracked = true;
                    Assert.That(second.StatusText, Is.EqualTo("已追踪"));
                    Assert.That(first.StatusText, Is.EqualTo("已追踪"));
                    using var cancel = new CancellationTokenSource();
                    var pop = stack.PopAsync(cancel.Token);
                    Assert.That(stack.IsBusy, Is.True);
                    cancel.Cancel();
                    var (cancelled, _) = await pop.SuppressCancellationThrow();
                    Assert.That(cancelled, Is.True);
                    Assert.That(stack.Top, Is.SameAs(second));
                    Assert.That(second.CanInteract, Is.True);
                    Assert.That(second.GetComponent<CanvasGroup>().alpha, Is.EqualTo(1f));

                    var lifetime = second.Lifetime;
                    second.RequestClose();
                    await UniTask.WaitUntil(() => !stack.IsBusy);
                    Assert.That(lifetime.IsCancellationRequested, Is.True);
                    Assert.That(stack.Top, Is.SameAs(first));
                    Assert.That(first.CanInteract, Is.True);
                    await stack.ClearAsync();
                    Assert.That(stack.Count, Is.Zero);
                    Assert.That(host.Tweens.Count, Is.Zero);
                }
                finally
                {
                    Time.timeScale = previousScale;
                    Object.Destroy(template);
                    if (ownsHost) Object.Destroy(host.gameObject);
                }
                await UniTask.NextFrame();
                if (ownsHost) Assert.That(NijirankHost.Current, Is.Null);
            });
    }
}
