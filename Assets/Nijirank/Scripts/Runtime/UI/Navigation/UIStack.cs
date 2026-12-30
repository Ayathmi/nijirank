using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Nijirank.Foundation;
using UnityEngine;

namespace Nijirank.UI
{
    /// <summary>
    /// Main-thread navigation. Transitions reject re-entry. Await each navigation
    /// before starting the next one, or ignore repeated input while IsBusy.
    /// </summary>
    public sealed class UIStack : IDisposable
    {
        abstract class Entry : IDisposable
        {
            internal readonly ServiceScope Scope;
            internal UIViewBase View;
            bool _released;

            protected Entry(ServiceScope scope) => Scope = scope;
            protected abstract void Release();

            public void Dispose()
            {
                if (_released) return;
                _released = true;
                try { Scope.Dispose(); }
                finally
                {
                    try { if (View && View.State != ViewState.New) View.Close(); }
                    finally { if (!ReferenceEquals(View, null)) Release(); }
                }
            }
        }

        sealed class Entry<T> : Entry where T : UIViewBase
        {
            readonly Action<T> _release;
            internal Entry(ServiceScope scope, Action<T> release) : base(scope) => _release = release;
            protected override void Release() => _release((T)View);
        }

        readonly List<Entry> _views = new List<Entry>();
        readonly RectTransform _root;
        readonly ServiceScope _services;
        Entry _pending;
        bool _disposed;

        public UIStack(RectTransform root, ServiceScope services)
        {
            _root = root ? root : throw new ArgumentNullException(nameof(root));
            _services = services ?? throw new ArgumentNullException(nameof(services));
        }

        public bool IsBusy { get; private set; }
        public int Count => _views.Count;
        public IUIView Top => Current;
        UIViewBase Current => Count == 0 ? null : _views[Count - 1].View;

        void Begin(CancellationToken token)
        {
            if (_disposed || _services.IsDisposed || !_root) throw new ObjectDisposedException(nameof(UIStack));
            token.ThrowIfCancellationRequested();
            if (IsBusy) throw new InvalidOperationException("Another navigation transition is running.");
            IsBusy = true;
        }

        public async UniTask<T> PushAsync<T>(UIRoute<T> route, CancellationToken token = default)
            where T : UIViewBase
        {
            if (route == null) throw new ArgumentNullException(nameof(route));
            Begin(token);
            var previous = Current;
            try
            {
                // An asynchronous factory may take many frames. Block stale input immediately.
                if (previous) previous.SetCovered(true);
                var entry = new Entry<T>(_services.CreateChild(), route.Release);
                _pending = entry;
                var scope = entry.Scope;
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(scope.Lifetime, token);
                var ct = linked.Token;
                T view = await route.Create(_root, ct);
                await UniTask.SwitchToMainThread();
                if (!view || view.State != ViewState.New)
                    throw new InvalidOperationException("A view factory must return a new view.");
                if (_disposed)
                {
                    route.Release(view);
                    throw new OperationCanceledException(ct);
                }

                entry.View = view;
                ct.ThrowIfCancellationRequested();
                view.Attach(scope, _root);
                scope.RegisterInstance(view);
                route.Configure(scope);
                await view.PrepareAsync(ct);
                await UniTask.SwitchToMainThread();
                ct.ThrowIfCancellationRequested();
                await scope.Resolve<IUIController>().BindAsync(ct);
                await UniTask.SwitchToMainThread();
                ct.ThrowIfCancellationRequested();

                await view.TransitionAsync(true, ct);
                await UniTask.SwitchToMainThread();
                ct.ThrowIfCancellationRequested();
                view.SetCovered(false);
                _views.Add(entry);
                _pending = null;
                return view;
            }
            catch
            {
                await UniTask.SwitchToMainThread();
                try { _pending?.Dispose(); }
                finally { if (!_disposed && previous) previous.SetCovered(false); }
                throw;
            }
            finally
            {
                _pending = null;
                IsBusy = false;
            }
        }

        public async UniTask<bool> PopAsync(CancellationToken token = default)
        {
            Begin(token);
            try
            {
                if (Count == 0) return false;
                var entry = _views[Count - 1];
                if (entry.View)
                {
                    using var linked = CancellationTokenSource.CreateLinkedTokenSource(entry.Scope.Lifetime, token);
                    var ct = linked.Token;
                    try
                    {
                        await entry.View.TransitionAsync(false, ct);
                        await UniTask.SwitchToMainThread();
                        ct.ThrowIfCancellationRequested();
                    }
                    catch
                    {
                        await UniTask.SwitchToMainThread();
                        if (!_disposed && entry.View) entry.View.SetCovered(false);
                        throw;
                    }
                }

                _views.RemoveAt(Count - 1);
                try { entry.Dispose(); }
                finally { if (Current) Current.SetCovered(false); }
                return true;
            }
            finally { IsBusy = false; }
        }

        public async UniTask ClearAsync(CancellationToken token = default)
        {
            while (await PopAsync(token)) { }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            List<Exception> errors = null;
            void Close(Entry entry)
            {
                try { entry?.Dispose(); }
                catch (Exception ex) { (errors ??= new List<Exception>()).Add(ex); }
            }
            Close(_pending);
            for (int i = Count - 1; i >= 0; i--) Close(_views[i]);
            _views.Clear();
            if (errors != null) throw new AggregateException(errors);
        }
    }
}
