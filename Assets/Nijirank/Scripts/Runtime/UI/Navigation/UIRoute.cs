using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Nijirank.Foundation;
using UnityEngine;

namespace Nijirank.UI
{
    // Always return a fresh view. For a custom loader, pair it with its release callback.
    public sealed class UIRoute<TView> where TView : UIViewBase
    {
        internal readonly Func<RectTransform, CancellationToken, UniTask<TView>> Create;
        internal readonly Action<ServiceScope> Configure;
        internal readonly Action<TView> Release;

        public UIRoute(Func<RectTransform, CancellationToken, UniTask<TView>> create,
            Action<ServiceScope> configure, Action<TView> release = null)
        {
            Create = create ?? throw new ArgumentNullException(nameof(create));
            Configure = configure ?? throw new ArgumentNullException(nameof(configure));
            Release = release ?? Destroy;
        }

        public static UIRoute<TView> FromPrefab(TView prefab, Action<ServiceScope> configure)
        {
            if (!prefab) throw new ArgumentNullException(nameof(prefab));
            return new UIRoute<TView>((parent, token) =>
            {
                token.ThrowIfCancellationRequested();
                return UniTask.FromResult(UnityEngine.Object.Instantiate(prefab, parent, false));
            }, configure);
        }

        static void Destroy(TView view)
        {
            if (!view) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(view.gameObject);
            else UnityEngine.Object.DestroyImmediate(view.gameObject);
        }
    }
}
