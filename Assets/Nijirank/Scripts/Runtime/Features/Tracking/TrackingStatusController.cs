using Cysharp.Threading.Tasks;
using Nijirank.Foundation;
using Nijirank.UI;
using System.Threading;

namespace Nijirank.Features.Tracking
{
    public sealed class TrackingStatusModel : UIModel
    {
        bool _tracked;
        public bool Tracked
        {
            get => _tracked;
            set => Set(ref _tracked, value);
        }
    }

    public sealed class TrackingStatusController : UIController<TrackingStatusModel, TrackingStatusView>
    {
        readonly UIStack _stack;

        public TrackingStatusController(TrackingStatusModel model, TrackingStatusView view, UIStack stack)
            : base(model, view) => _stack = stack;

        public static UIRoute<TrackingStatusView> Route(TrackingStatusView prefab, TrackingStatusModel model) =>
            UIRoute<TrackingStatusView>.FromPrefab(prefab, scope => Register(scope, model));

        public static void Register(ServiceScope scope, TrackingStatusModel model)
        {
            scope.RegisterInstance(model);
            scope.RegisterScoped<IUIController>(s => new TrackingStatusController(
                s.Resolve<TrackingStatusModel>(), s.Resolve<TrackingStatusView>(), s.Resolve<UIStack>()));
        }

        protected override UniTask OnBindAsync(CancellationToken token)
        {
            View.CloseRequested += Close;
            return UniTask.CompletedTask;
        }

        protected override void Render() => View.Present(UiStrings.Get(Model.Tracked ? "state.Tracked" : "state.Waiting"));
        protected override void OnUnbind() => View.CloseRequested -= Close;

        void Close()
        {
            if (!_stack.IsBusy && ReferenceEquals(_stack.Top, View))
                _stack.PopAsync().Forget();
        }
    }
}
