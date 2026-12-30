using System;
using UnityEngine;
using UnityEngine.UI;
using Nijirank.UI;

namespace Nijirank.Features.Tracking
{
    // A small view contract for the first tracking status panel. The host never
    // instantiates a demo screen over the avatar without an explicit navigation.
    public sealed class TrackingStatusView : UIView
    {
        [SerializeField] Text status;
        [SerializeField] Button close;

        public event Action CloseRequested;
        public string StatusText { get; private set; }

        protected override Cysharp.Threading.Tasks.UniTask OnPrepareAsync(System.Threading.CancellationToken token)
        {
            if (close) close.onClick.AddListener(RequestClose);
            return Cysharp.Threading.Tasks.UniTask.CompletedTask;
        }

        public void RequestClose()
        {
            if (CanInteract) CloseRequested?.Invoke();
        }

        public void Present(string text)
        {
            StatusText = text;
            if (status) status.text = text;
        }

        protected override void OnClosed()
        {
            if (close) close.onClick.RemoveListener(RequestClose);
            CloseRequested = null;
        }
    }
}
