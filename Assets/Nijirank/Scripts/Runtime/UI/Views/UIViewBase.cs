using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Nijirank.Foundation;
using UnityEngine;

namespace Nijirank.UI
{
    [DisallowMultipleComponent, RequireComponent(typeof(RectTransform), typeof(CanvasGroup))]
    public abstract class UIViewBase : MonoBehaviour, IUIView
    {
        public RectTransform Rect => (RectTransform)transform;
        public ViewState State { get; private set; }
        public CancellationToken Lifetime { get; private set; }
        public bool CanInteract => State == ViewState.Active && this && isActiveAndEnabled;
        protected ServiceScope Services { get; private set; }
        protected CanvasGroup Group { get; private set; }

        internal void Attach(ServiceScope scope, RectTransform parent)
        {
            if (State != ViewState.New) throw new InvalidOperationException("A view instance cannot be pushed twice.");
            Services = scope;
            Lifetime = scope.Lifetime;
            Group = GetComponent<CanvasGroup>();
            Rect.SetParent(parent, false);
            Rect.SetAsLastSibling();
            Group.alpha = 0f;
            State = ViewState.Preparing;
            SetInput(false);
            gameObject.SetActive(true);
        }

        internal UniTask PrepareAsync(CancellationToken token) => OnPrepareAsync(token);

        internal UniTask TransitionAsync(bool entering, CancellationToken token)
        {
            State = entering ? ViewState.Entering : ViewState.Exiting;
            SetInput(false);
            return entering ? OnEnterAsync(token) : OnExitAsync(token);
        }

        internal void SetCovered(bool covered)
        {
            State = covered ? ViewState.Covered : ViewState.Active;
            Group.alpha = 1f;
            SetInput(!covered);
        }

        internal void Close()
        {
            if (State == ViewState.Closed) return;
            State = ViewState.Closed;
            SetInput(false);
            gameObject.SetActive(false);
            try { OnClosed(); }
            finally { Services = null; }
        }

        void SetInput(bool enabledForInput)
        {
            Group.blocksRaycasts = enabledForInput;
            Group.interactable = enabledForInput;
        }

        protected virtual UniTask OnPrepareAsync(CancellationToken token) => UniTask.CompletedTask;
        protected abstract UniTask OnEnterAsync(CancellationToken token);
        protected abstract UniTask OnExitAsync(CancellationToken token);
        protected virtual void OnClosed() { }
    }
}
