using System;
using Nijirank.Foundation;
using Cysharp.Threading.Tasks;
using Nijirank.Features.Tracking;
using Nijirank.Tweening;
using Nijirank.UI;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Nijirank.Host
{
    [DisallowMultipleComponent, DefaultExecutionOrder(-9000)]
    public sealed class NijirankHost : MonoBehaviour
    {
        const string BootScene = "Assets/Nijirank/Scenes/Bootstrap.unity";
        public static NijirankHost Current { get; private set; }
        public ServiceScope Services { get; private set; }
        public UIStack Views { get; private set; }
        public TweenEngine Tweens { get; private set; }
        public Canvas Canvas { get; private set; }
        public CaptureSession Tracking { get; private set; }
        CanvasScaler _scaler;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Current = null;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void StartApplication()
        {
            if (!Current && SceneManager.GetActiveScene().path == BootScene)
                new GameObject(nameof(NijirankHost), typeof(NijirankHost));
        }

        void Awake()
        {
            if (Current && Current != this)
            {
                Destroy(gameObject);
                return;
            }

            Current = this;
            if (!transform.parent) DontDestroyOnLoad(gameObject);
            Services = new ServiceScope();
            Tweens = new TweenEngine(256);
            Tweens.Warmup();
            Services.RegisterInstance(Tweens, owned: true);

            var root = new GameObject("UI", typeof(RectTransform), typeof(Canvas),
                typeof(CanvasScaler), typeof(GraphicRaycaster));
            root.layer = 5; // Screen-space camera culling uses the root canvas layer.
            root.transform.SetParent(transform, false);
            Canvas = root.GetComponent<Canvas>();
            Canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _scaler = root.GetComponent<CanvasScaler>();
            _scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
            ScaleUI();

            if (!EventSystem.current && !FindAnyObjectByType<EventSystem>())
            {
                var input = new GameObject("UI Input", typeof(EventSystem), typeof(InputSystemUIInputModule));
                input.transform.SetParent(transform, false);
            }

            Views = new UIStack((RectTransform)root.transform, Services);
            Services.RegisterInstance(Views);
            Tracking = new CaptureSession();
            Services.RegisterInstance(Tracking, owned: true);
        }

        void Start()
        {
            if (Current != this || SceneManager.GetActiveScene().path != BootScene) return;
            Application.runInBackground = true;
            Views.PushAsync(CaptureController.Route(), Services.Lifetime).Forget();
        }

        void ScaleUI()
        {
            float pixels = Mathf.Min(Screen.width / 1440f, Screen.height / 850f);
            float factor = Mathf.Clamp(pixels, .875f, 2f);
            _scaler.scaleFactor = Mathf.Max(.05f, Mathf.Min(factor, Mathf.Min(Screen.width / 360f, Screen.height / 344f)));
        }

        void Update()
        {
            ScaleUI();
            Tracking?.Tick();
            Tweens?.Tick(Time.deltaTime, Time.unscaledDeltaTime);
        }

        void OnDestroy()
        {
            if (Current == this) Current = null;
            try { Views?.Dispose(); }
            finally { Services?.Dispose(); }
        }
    }
}
