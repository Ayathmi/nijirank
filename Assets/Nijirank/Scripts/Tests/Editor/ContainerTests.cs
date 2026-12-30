using System;
using System.Collections.Generic;
using Nijirank.Foundation;
using NUnit.Framework;

namespace Nijirank.Tests
{
    public sealed class ContainerTests
    {
        private sealed class Service : IDisposable
        {
            private readonly Action _onDispose;
            public int Disposals { get; private set; }
            public Service(Action onDispose = null) => _onDispose = onDispose;
            public void Dispose()
            {
                Disposals++;
                _onDispose?.Invoke();
            }
        }

        [Test]
        public void SingletonUsesDeclaringScopeEvenWhenFirstResolvedByView()
        {
            using var root = new ServiceScope();
            root.RegisterInstance("app").RegisterSingleton(s => new[] { s.Resolve<string>() });
            var view = root.CreateChild().RegisterInstance("view");
            var nested = view.CreateChild();
            Assert.AreEqual("view", nested.Resolve<string>());
            var singleton = nested.Resolve<string[]>();
            Assert.AreEqual("app", singleton[0]);
            view.Dispose();
            Assert.AreSame(singleton, root.Resolve<string[]>());
        }

        [Test]
        public void ScopedAndTransientInstancesRespectRequestingScope()
        {
            using var root = new ServiceScope();
            root.RegisterScoped(_ => new Service()).RegisterTransient(_ => new object());
            var a = root.CreateChild();
            var b = root.CreateChild();
            var first = a.Resolve<Service>();
            var second = b.Resolve<Service>();
            Assert.AreSame(first, a.Resolve<Service>());
            Assert.AreNotSame(first, second);
            Assert.AreNotSame(a.Resolve<object>(), a.Resolve<object>());
            var replacement = new Service();
            a.RegisterInstance(replacement);
            Assert.AreSame(replacement, a.Resolve<Service>());
            a.Dispose();
            Assert.AreEqual(1, first.Disposals);
            Assert.AreEqual(0, replacement.Disposals);
            Assert.AreEqual(0, second.Disposals);
            root.Dispose();
            Assert.AreEqual(1, second.Disposals);
        }

        [Test]
        public void MissingServicesAndBrokenFactoriesAreDifferentFailures()
        {
            using var scope = new ServiceScope();
            Assert.IsFalse(scope.TryResolve<Service>(out var missing));
            Assert.IsNull(missing);
            Assert.Throws<KeyNotFoundException>(() => scope.Resolve<Service>());
            Assert.Throws<ArgumentNullException>(() => scope.RegisterInstance<Service>(null));
            Assert.Throws<ArgumentNullException>(() => scope.RegisterScoped<Service>(null));
            scope.RegisterScoped<Service>(_ => null);
            Assert.Throws<InvalidOperationException>(() => scope.TryResolve<Service>(out _));
            Assert.Throws<InvalidOperationException>(() => scope.RegisterInstance(new Service()));
        }

        [Test]
        public void AFailedCycleDoesNotPoisonAFutureResolution()
        {
            using var scope = new ServiceScope();
            bool recurse = true;
            scope.RegisterSingleton(s => recurse ? s.Resolve<int>().ToString() : "42");
            scope.RegisterTransient(s => int.Parse(s.Resolve<string>()));
            var error = Assert.Throws<InvalidOperationException>(() => scope.Resolve<string>());
            StringAssert.Contains("Circular", error.Message);
            recurse = false;
            Assert.AreEqual(42, scope.Resolve<int>());
        }

        [Test]
        public void CancellationAndReverseDisposalIncludeAliasesAndTransients()
        {
            var records = new List<string>();
            var root = new ServiceScope();
            root.RegisterInstance(new Service(() => records.Add("root")), owned: true);
            var child = root.CreateChild();
            child.Lifetime.Register(() => records.Add("cancel"));
            child.RegisterScoped<IDisposable>(s => s.Resolve<Service>());
            child.Resolve<IDisposable>();
            child.RegisterTransient(_ => new Service(() => records.Add("first")));
            child.Resolve<Service>();
            child.RegisterInstance<object>(new Service(() => records.Add("last")), owned: true);
            root.Dispose();
            child.Dispose();
            Assert.IsTrue(child.Lifetime.IsCancellationRequested);
            CollectionAssert.AreEqual(new[] { "cancel", "last", "first", "root" }, records);
            Assert.Throws<ObjectDisposedException>(() => child.Resolve<Service>());
            Assert.Throws<ObjectDisposedException>(() => root.CreateChild());
        }

        [Test]
        public void ReentrantCancellationAndFailingServicesDoNotAbandonCleanup()
        {
            var root = new ServiceScope();
            var a = root.CreateChild();
            var b = root.CreateChild();
            var good = new Service();
            var bad = new Service(() => throw new InvalidOperationException("cleanup"));
            a.RegisterInstance(good, owned: true);
            b.RegisterInstance(bad, owned: true);
            b.Lifetime.Register(a.Dispose);
            root.Lifetime.Register(root.Dispose);
            root.Lifetime.Register(() => throw new InvalidOperationException("cancel"));
            var error = Assert.Throws<AggregateException>(() => root.Dispose());
            Assert.AreEqual(2, error.Flatten().InnerExceptions.Count);
            Assert.AreEqual(1, good.Disposals);
            Assert.AreEqual(1, bad.Disposals);
            Assert.DoesNotThrow(root.Dispose);
        }

        [Test]
        public void ClosingDuringConstructionDisposesTheNewInstance()
        {
            var scope = new ServiceScope();
            var late = new Service();
            scope.RegisterScoped(s => { s.Dispose(); return late; });
            Assert.Throws<ObjectDisposedException>(() => scope.Resolve<Service>());
            Assert.AreEqual(1, late.Disposals);
        }
    }
}
