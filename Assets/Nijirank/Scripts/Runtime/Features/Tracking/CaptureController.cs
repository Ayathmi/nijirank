using System.Threading;
using Cysharp.Threading.Tasks;
using Nijirank.UI;
using UnityEngine;

namespace Nijirank.Features.Tracking
{
    public sealed class CaptureController : UIController<CaptureSession, CaptureView>
    {
        public CaptureController(CaptureSession model, CaptureView view) : base(model, view) { }

        public static UIRoute<CaptureView> Route() => new UIRoute<CaptureView>((parent, token) =>
        {
            var root = new GameObject("Capture", typeof(RectTransform), typeof(CaptureView));
            root.layer = parent.gameObject.layer;
            var view = root.GetComponent<CaptureView>();
            view.Rect.anchorMin = Vector2.zero;
            view.Rect.anchorMax = Vector2.one;
            view.Rect.sizeDelta = Vector2.zero;
            return UniTask.FromResult(view);
        }, scope => scope.RegisterScoped<IUIController>(s =>
            new CaptureController(s.Resolve<CaptureSession>(), s.Resolve<CaptureView>())));

        protected override UniTask OnBindAsync(CancellationToken token)
        {
            View.Initialize(Model);
            View.ToggleRequested += Toggle;
            View.SourceChanged += StopSource;
            View.CalibrationRequested += Model.Calibrate;
            View.ResetCalibrationRequested += Model.ResetCalibration;
            return UniTask.CompletedTask;
        }

        void StopSource() => Model.Stop();

        void Toggle()
        {
            if (!View.CanInteract) return;
            if (Model.Listening) Model.Stop();
            else if (View.UseCamera) Model.ConnectCameraAsync(View.Lifetime).Forget();
            else Model.ConnectAsync(View.Address.text, View.DevicePort.text, View.LocalPort.text, View.Lifetime).Forget();
        }

        protected override void Render() => View.RefreshReadout(Model);
        protected override void OnUnbind()
        {
            View.ToggleRequested -= Toggle;
            View.SourceChanged -= StopSource;
            View.CalibrationRequested -= Model.Calibrate;
            View.ResetCalibrationRequested -= Model.ResetCalibration;
        }
    }
}
