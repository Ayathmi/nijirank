using System.Threading;
using Cysharp.Threading.Tasks;
using Nijirank.Tweening;
using UnityEngine;

namespace Nijirank.UI
{
    public abstract class UIView : UIViewBase
    {
        [SerializeField, Min(0)] float fadeSeconds = 0.14f;
        public float FadeSeconds
        {
            get => fadeSeconds;
            set => fadeSeconds = Mathf.Max(0f, value);
        }

        protected override UniTask OnEnterAsync(CancellationToken token) => FadeAsync(1f, token);
        protected override UniTask OnExitAsync(CancellationToken token) => FadeAsync(0f, token);

        protected UniTask FadeAsync(float alpha, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (fadeSeconds > 0)
                return Services.Resolve<TweenEngine>().Fade(Group, alpha, fadeSeconds).ToUniTask(token);
            Group.alpha = alpha;
            return UniTask.CompletedTask;
        }
    }
}
