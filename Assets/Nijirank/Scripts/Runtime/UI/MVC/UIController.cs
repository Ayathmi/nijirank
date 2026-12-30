using System;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace Nijirank.UI
{
    public interface IUIController : IDisposable
    {
        UniTask BindAsync(CancellationToken token);
    }

    // One controller per route scope. Constructors take explicit dependencies.
    public abstract class UIController<TModel, TView> : IUIController
        where TModel : UIModel where TView : UIViewBase
    {
        protected TModel Model { get; }
        protected TView View { get; }
        bool _bound, _disposed;

        protected UIController(TModel model, TView view)
        {
            Model = model ?? throw new ArgumentNullException(nameof(model));
            View = view ? view : throw new ArgumentNullException(nameof(view));
        }

        public async UniTask BindAsync(CancellationToken token)
        {
            if (_disposed) throw new ObjectDisposedException(GetType().Name);
            if (_bound) throw new InvalidOperationException("A controller may only be bound once.");
            token.ThrowIfCancellationRequested();
            _bound = true;
            await OnBindAsync(token);
            await UniTask.SwitchToMainThread();
            token.ThrowIfCancellationRequested();
            if (_disposed || !View) throw new ObjectDisposedException(GetType().Name);
            Model.Changed += Refresh;
            Refresh();
        }

        void Refresh()
        {
            if (!_disposed && View) Render();
        }

        protected virtual UniTask OnBindAsync(CancellationToken token) => UniTask.CompletedTask;
        protected abstract void Render();
        protected virtual void OnUnbind() { }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Model.Changed -= Refresh;
            if (_bound) OnUnbind();
        }
    }
}
