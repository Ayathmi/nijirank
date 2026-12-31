#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
using System;
using System.Runtime.InteropServices;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.Rendering;

namespace Nijirank.Features.Tracking
{
    // A non-activating child covers only the Unity client area. Windows passes input
    // through the layered child to the original player, which also owns file drops.
    internal sealed class WindowPreview : IDisposable
    {
        const uint Child = 0x40000000;
        const uint Layered = 0x80000, Transparent = 0x20, NoActivate = 0x08000000;
        const uint Opaque = 4;
        // A resize can complete before the GPU has returned the previous surface.
        // Each surface keeps one callback and owns its texture until its last request completes.
        sealed class Surface
        {
            public readonly RenderTexture Texture;
            public readonly Action<AsyncGPUReadbackRequest> Callback;
            public int Pending;
            public bool Retired;
            public Surface(WindowPreview preview, RenderTexture texture)
            {
                Texture = texture;
                Callback = request =>
                {
                    preview._inFlight--;
                    Pending--;
                    if (!Retired) preview.Complete(request);
                    else if (Pending == 0) UnityEngine.Object.Destroy(Texture);
                };
            }
        }

        Surface _current;
        public void Retire(RenderTexture texture)
        {
            if (_current == null || _current.Texture != texture) UnityEngine.Object.Destroy(texture);
            else
            {
                _current.Retired = true;
                if (_current.Pending == 0) UnityEngine.Object.Destroy(texture);
                _current = null;
            }
        }
        readonly IntPtr _owner;
        IntPtr _child, _dc, _dib, _previous, _address;
        int _width, _height, _inFlight;
        bool _shown, _failed;
        double _next;

        [StructLayout(LayoutKind.Sequential)]
        struct Pair { public int x, y; }

        [StructLayout(LayoutKind.Sequential)]
        struct BitmapInfo
        {
            public uint size;
            public int width, height;
            public ushort planes, bits;
            public uint compression, bytes;
            public int xResolution, yResolution;
            public uint colors, used, palette;
        }

        public WindowPreview(IntPtr owner)
        {
            _owner = owner;
            _child = CreateWindowExW(Layered | Transparent | NoActivate, "STATIC", "Nijirank preview",
                Child, 0, 0, 1, 1, owner, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            if (_child == IntPtr.Zero)
                throw new InvalidOperationException("Win32 " + Marshal.GetLastWin32Error());
            _dc = CreateCompatibleDC(IntPtr.Zero);
            if (_dc == IntPtr.Zero)
            {
                Dispose();
                throw new InvalidOperationException("CreateCompatibleDC");
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        struct ClientRect { public int left, top, right, bottom; }

        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hwnd, out ClientRect rect);

        public Vector2Int ClientSize
        {
            get
            {
                if (IsIconic(_owner) || !GetClientRect(_owner, out var r)) return default;
                return new Vector2Int(r.right - r.left, r.bottom - r.top);
            }
        }

        // Keep readback work bounded even if the GPU is saturated. OBS itself stays on the GPU.
        public void Present(RenderTexture texture)
        {
            if (_child == IntPtr.Zero || _failed || _inFlight >= 3 || IsIconic(_owner)) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (now < _next) return;
            _next = now + 1.0/65;
            _inFlight++;
            _current ??= new Surface(this, texture);
            _current.Pending++;
            AsyncGPUReadback.Request(texture, 0, _current.Callback);
        }

        unsafe void Complete(AsyncGPUReadbackRequest request)
        {
            if (_child == IntPtr.Zero || _failed) return;
            if (request.hasError)
            {
                Fail("GPU readback");
                return;
            }
            int width = request.width, height = request.height;
            var client = ClientSize;
            if (width != client.x || height != client.y) return;
            if (width != _width || height != _height)
            {
                ReleaseBitmap();
                // A Unity render texture starts with its bottom scan line.
                var info = new BitmapInfo { size=40, width=width, height=height, planes=1, bits=32 };
                _dib = CreateDIBSection(_dc, ref info, 0, out _address, IntPtr.Zero, 0);
                if (_dib == IntPtr.Zero)
                {
                    Fail("CreateDIBSection");
                    return;
                }
                _previous = SelectObject(_dc, _dib);
                _width = width;
                _height = height;
            }

            var data = request.GetData<byte>();
            int bytes = checked(width * height * 4);
            if (data.Length != bytes)
            {
                Fail("Unexpected preview stride");
                return;
            }
            UnsafeUtility.MemCpy(_address.ToPointer(), NativeArrayUnsafeUtility.GetUnsafeReadOnlyPtr(data), bytes);
            var size = new Pair { x = width, y = height };
            var origin = new Pair();
            if (!UpdateLayeredWindow(_child, IntPtr.Zero, IntPtr.Zero, ref size, _dc, ref origin, 0, IntPtr.Zero, Opaque))
            {
                Fail("UpdateLayeredWindow " + Marshal.GetLastWin32Error());
                return;
            }
            if (!_shown)
            {
                ShowWindow(_child, 4); // SW_SHOWNOACTIVATE
                _shown = true;
            }
        }

        void Fail(string reason)
        {
            _failed = true;
            Debug.LogError("Nijirank local preview failed: " + reason);
        }

        void ReleaseBitmap()
        {
            if (_dib == IntPtr.Zero) return;
            SelectObject(_dc, _previous);
            DeleteObject(_dib);
            _dib = IntPtr.Zero;
        }

        public void Dispose()
        {
            if (_child != IntPtr.Zero) DestroyWindow(_child);
            _child = IntPtr.Zero;
            ReleaseBitmap();
            if (_dc != IntPtr.Zero) DeleteDC(_dc);
            _dc = IntPtr.Zero;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        static extern IntPtr CreateWindowExW(uint extended, string className, string title, uint style, int x, int y,
            int w, int h, IntPtr parent, IntPtr menu, IntPtr module, IntPtr data);
        [DllImport("user32.dll", SetLastError = true)]
        static extern bool UpdateLayeredWindow(IntPtr window, IntPtr screen, IntPtr destination, ref Pair size,
            IntPtr dc, ref Pair origin, uint key, IntPtr blend, uint flags);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int command);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr window);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapInfo info,
            uint colorUse, out IntPtr bits, IntPtr section, uint offset);
    }
}
#endif
