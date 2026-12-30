using System;
using System.Collections.Generic;
using System.Threading;

namespace Nijirank.Foundation
{
    /// <summary>
    /// Main-thread service container. Factories construct synchronously; pass Lifetime
    /// to asynchronous initialization and switch back to the owner thread before access.
    /// </summary>
    public sealed class ServiceScope : IDisposable
    {
        private enum Reuse { Singleton, Scoped, Transient }

        private sealed class Registration
        {
            public readonly Reuse Mode;
            public readonly Func<ServiceScope, object> Factory;
            public bool Constructing;

            public Registration(Reuse mode, Func<ServiceScope, object> factory)
            {
                Mode = mode;
                Factory = factory;
            }
        }

        private ServiceScope _parent;
        private readonly CancellationTokenSource _lifetime = new CancellationTokenSource();
        private readonly Dictionary<Type, Registration> _registrations = new Dictionary<Type, Registration>();
        // A child can register an override after first using an inherited scoped service.
        private readonly Dictionary<Registration, object> _instances = new Dictionary<Registration, object>();
        private readonly List<ServiceScope> _children = new List<ServiceScope>();
        private readonly List<IDisposable> _owned = new List<IDisposable>();

        public CancellationToken Lifetime { get; }
        public bool IsDisposed { get; private set; }

        public ServiceScope() => Lifetime = _lifetime.Token;

        public ServiceScope CreateChild()
        {
            EnsureActive();
            var child = new ServiceScope { _parent = this };
            _children.Add(child);
            return child;
        }

        /// <summary>Instances are borrowed unless the caller explicitly transfers ownership.</summary>
        public ServiceScope RegisterInstance<T>(T instance, bool owned = false)
        {
            if (instance is null) throw new ArgumentNullException(nameof(instance));
            var registration = new Registration(Reuse.Singleton, null);
            Add(typeof(T), registration);
            _instances.Add(registration, instance);
            if (owned && instance is IDisposable disposable) Own(disposable);
            return this;
        }

        /// <summary>One lazy instance in the declaring scope. Its dependencies also resolve there.</summary>
        public ServiceScope RegisterSingleton<T>(Func<ServiceScope, T> factory) =>
            Register(Reuse.Singleton, factory);

        /// <summary>One lazy instance per requesting scope, including the declaring scope.</summary>
        public ServiceScope RegisterScoped<T>(Func<ServiceScope, T> factory) =>
            Register(Reuse.Scoped, factory);

        /// <summary>One instance per call. Disposable results live until the requesting scope ends.</summary>
        public ServiceScope RegisterTransient<T>(Func<ServiceScope, T> factory) =>
            Register(Reuse.Transient, factory);

        private ServiceScope Register<T>(Reuse mode, Func<ServiceScope, T> factory)
        {
            if (factory == null) throw new ArgumentNullException(nameof(factory));
            Add(typeof(T), new Registration(mode, scope => factory(scope)));
            return this;
        }

        private void Add(Type type, Registration registration)
        {
            EnsureActive();
            if (_registrations.ContainsKey(type))
                throw new InvalidOperationException($"Already registered in this scope: {type}.");
            _registrations.Add(type, registration);
        }

        public T Resolve<T>()
        {
            if (TryResolve<T>(out var instance)) return instance;
            throw new KeyNotFoundException($"Missing service: {typeof(T)}.");
        }

        /// <summary>Returns false only for a missing registration. Construction errors propagate.</summary>
        public bool TryResolve<T>(out T value)
        {
            EnsureActive();
            for (var scope = this; scope != null; scope = scope._parent)
            {
                if (!scope._registrations.TryGetValue(typeof(T), out var entry)) continue;
                var owner = entry.Mode == Reuse.Singleton ? scope : this;
                value = (T)owner.GetOrCreate(typeof(T), entry);
                // A factory may synchronously close the caller's view.
                EnsureActive();
                return true;
            }
            value = default;
            return false;
        }

        private object GetOrCreate(Type type, Registration entry)
        {
            if (entry.Mode != Reuse.Transient && _instances.TryGetValue(entry, out var existing))
                return existing;
            if (entry.Constructing)
                throw new InvalidOperationException($"Circular dependency while resolving {type}.");

            entry.Constructing = true;
            try
            {
                var result = entry.Factory(this) ??
                    throw new InvalidOperationException($"Factory returned null for {type}.");
                if (IsDisposed)
                {
                    (result as IDisposable)?.Dispose();
                    throw new ObjectDisposedException(nameof(ServiceScope));
                }
                if (result is IDisposable disposable) Own(disposable);
                if (entry.Mode != Reuse.Transient) _instances.Add(entry, result);
                return result;
            }
            finally { entry.Constructing = false; }
        }

        private void Own(IDisposable instance)
        {
            // Aliases can expose the same object as multiple contracts.
            for (var scope = this; scope != null; scope = scope._parent)
                foreach (var owned in scope._owned)
                    if (ReferenceEquals(instance, owned)) return;
            _owned.Add(instance);
        }

        private void EnsureActive()
        {
            for (var scope = this; scope != null; scope = scope._parent)
                if (scope.IsDisposed) throw new ObjectDisposedException(nameof(ServiceScope));
        }

        /// <summary>Cancel first, then close children and owned objects in reverse order.</summary>
        public void Dispose()
        {
            if (IsDisposed) return;
            IsDisposed = true;
            _parent?._children.Remove(this);
            _parent = null;
            List<Exception> errors = null;
            try { _lifetime.Cancel(); }
            catch (Exception error) { (errors ??= new List<Exception>()).Add(error); }
            _lifetime.Dispose();

            // A cancellation callback may already have closed a sibling or another child.
            while (_children.Count > 0)
            {
                try { _children[_children.Count - 1].Dispose(); }
                catch (Exception error) { (errors ??= new List<Exception>()).Add(error); }
            }
            for (int i = _owned.Count - 1; i >= 0; --i)
            {
                try { _owned[i].Dispose(); }
                catch (Exception error) { (errors ??= new List<Exception>()).Add(error); }
            }
            _owned.Clear();
            _instances.Clear();
            _registrations.Clear();
            if (errors != null) throw new AggregateException("Service scope cleanup failed.", errors);
        }
    }
}
