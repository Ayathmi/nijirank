using System;
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
using System.Runtime.InteropServices;
using System.Text;
#endif

namespace Nijirank.Features.Tracking
{
    /// <summary>The current Unity player window. Never change the frame, styles or desktop opacity.</summary>
    public sealed class StageWindow : IDisposable
    {
        public bool Supported { get; private set; }
        public bool Focused => UnityEngine.Application.isFocused && OwnsFocus;
#if UNITY_EDITOR || UNITY_STANDALONE_OSX || UNITY_STANDALONE_LINUX
        public bool CanStream => UnityEngine.SystemInfo.supportsAsyncGPUReadback;
#else
        public bool CanStream => Supported && UnityEngine.SystemInfo.supportsAsyncGPUReadback;
#endif

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        internal IntPtr Handle => _window;
        bool OwnsFocus => _window != IntPtr.Zero && GetForegroundWindow() == _window;
        const int ExStyle = -20;
        const uint AcceptFiles = 0x10;
        const uint DropFiles = 0x0233, NcDestroy = 0x0082;

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        delegate IntPtr WindowProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam, IntPtr id, IntPtr data);

        static readonly WindowProc Callback = HandleMessage;
        IntPtr _window, _drop;
        GCHandle _handle;
        bool _acceptedFiles;

        public event Action<string> FileDropped;

        public StageWindow()
        {
            if (RuntimeInformation.ProcessArchitecture != Architecture.X64) return;
            uint thread = GetCurrentThreadId(), process = GetCurrentProcessId();
            IntPtr hwnd = IntPtr.Zero;
            while ((hwnd = FindWindowExW(IntPtr.Zero, hwnd, "UnityWndClass", null)) != IntPtr.Zero)
            {
                // The subclass API requires the owning thread. Never use the foreground window.
                if (GetWindowThreadProcessId(hwnd, out uint pid) != thread || pid != process ||
                    GetWindow(hwnd, 4) != IntPtr.Zero) continue; // GW_OWNER
                _handle = GCHandle.Alloc(this);
                IntPtr id = GCHandle.ToIntPtr(_handle);
                if (!SetWindowSubclass(hwnd, Callback, id, IntPtr.Zero))
                {
                    _handle.Free();
                    return;
                }
                _window = hwnd;
                _acceptedFiles = (GetWindowLongW(hwnd, ExStyle) & AcceptFiles) != 0;
                if (!_acceptedFiles) DragAcceptFiles(hwnd, true);
                Supported = true;
                return;
            }
        }

        [AOT.MonoPInvokeCallback(typeof(WindowProc))]
        static IntPtr HandleMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam, IntPtr id, IntPtr data)
        {
            if (message == DropFiles || message == NcDestroy)
            {
                var owner = (StageWindow)GCHandle.FromIntPtr(id).Target;
                if (message == DropFiles)
                {
                    // Hand off the HDROP to Tick. Never run game callbacks inside the native window procedure.
                    if (owner._drop != IntPtr.Zero) DragFinish(owner._drop);
                    owner._drop = wParam;
                    return IntPtr.Zero;
                }
                owner.Detach();
            }
            return DefSubclassProc(hwnd, message, wParam, lParam);
        }

        public void Tick()
        {
            if (_drop == IntPtr.Zero) return;
            IntPtr drop = _drop;
            _drop = IntPtr.Zero;
            string path;
            try
            {
                if (DragQueryFileW(drop, uint.MaxValue, null, 0) != 1) return;
                uint length = DragQueryFileW(drop, 0, null, 0);
                if (length == 0) return;
                var buffer = new StringBuilder((int)length + 1);
                if (DragQueryFileW(drop, 0, buffer, length + 1) != length) return;
                path = buffer.ToString();
            }
            finally { DragFinish(drop); }

            const StringComparison cmp = StringComparison.OrdinalIgnoreCase;
            if (path.EndsWith(".inp", cmp) || path.EndsWith(".inx", cmp) || path.EndsWith(".png", cmp) ||
                path.EndsWith(".jpg", cmp) || path.EndsWith(".jpeg", cmp)) FileDropped?.Invoke(path);
        }

        public void Dispose()
        {
            if (!Supported) return;
            if (!_acceptedFiles) DragAcceptFiles(_window, false);
            Detach();
        }

        void Detach()
        {
            RemoveWindowSubclass(_window, Callback, GCHandle.ToIntPtr(_handle));
            _handle.Free();
            _window = IntPtr.Zero;
            if (_drop != IntPtr.Zero) DragFinish(_drop);
            _drop = IntPtr.Zero;
            Supported = false;
            FileDropped = null;
        }

        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
        [DllImport("kernel32.dll")] static extern uint GetCurrentProcessId();
        [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern IntPtr FindWindowExW(IntPtr parent, IntPtr after, string className, string title);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hwnd, uint command);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowLongW(IntPtr hwnd, int index);
        [DllImport("comctl32.dll")] static extern bool SetWindowSubclass(IntPtr hwnd, WindowProc proc, IntPtr id, IntPtr data);
        [DllImport("comctl32.dll")] static extern bool RemoveWindowSubclass(IntPtr hwnd, WindowProc proc, IntPtr id);
        [DllImport("comctl32.dll")] static extern IntPtr DefSubclassProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
        [DllImport("shell32.dll")] static extern void DragAcceptFiles(IntPtr hwnd, bool accept);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern uint DragQueryFileW(IntPtr drop, uint index, [Out] StringBuilder path, uint capacity);
        [DllImport("shell32.dll")] static extern void DragFinish(IntPtr drop);
#else
        bool OwnsFocus => true;
        public event Action<string> FileDropped { add { } remove { } }
        public void Tick() { }
        public void Dispose() { }
#endif
    }
}
