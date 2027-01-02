using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;

namespace Nijirank.Tracking
{
    public readonly struct CameraDevice
    {
        public readonly string Id, Name;
        internal CameraDevice(string id, string name) { Id = id; Name = name; }
    }

    // Match the native struct in Native/Camera/camera.h. Never round 29.97 to 30 for negotiation.
    [StructLayout(LayoutKind.Sequential)]
    public readonly struct CameraMode
    {
        public readonly int Width, Height, Numerator, Denominator;
        public readonly uint Codec;
        public string Resolution => $"{Width} × {Height}";
        public double Rate => (double)Numerator / Denominator;
        public string Fps => Rate.ToString("0.###", CultureInfo.InvariantCulture) + " FPS";
        public string Encoding => System.Text.Encoding.ASCII.GetString(BitConverter.GetBytes(Codec)).Trim();
        public string Key => $"{Width}:{Height}:{Numerator}:{Denominator}:{Codec}";

        internal double Score => Math.Abs(Math.Log((double)Width * Height / (1280 * 720))) +
            Math.Abs(Math.Log(Rate / 30)) * 2;
    }

    // Native camera APIs own capture and negotiate an exact hardware format. No JPEG/texture round trip.
    internal sealed unsafe class CameraCapture : IDisposable
    {
        const string Library = "nijirank_camera";

        [StructLayout(LayoutKind.Sequential)]
        struct Device
        {
            public fixed byte Id[1024];
            public fixed byte Name[256];
        }

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        static extern int nr_devices(Device* devices, int capacity);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        static extern int nr_modes([MarshalAs(UnmanagedType.LPUTF8Str)] string id, CameraMode* modes, int capacity);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        static extern IntPtr nr_open([MarshalAs(UnmanagedType.LPUTF8Str)] string id, in CameraMode mode);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        static extern int nr_read(IntPtr handle, IntPtr rgba, int capacity);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        static extern void nr_close(IntPtr handle);

        internal static CameraDevice[] Devices()
        {
            var devices = new Device[64];
            fixed (Device* data = devices)
            {
                int count = nr_devices(data, devices.Length);
                if (count <= 0) throw new InvalidOperationException("No camera found. Check the device and permissions.");
                var result = new CameraDevice[count];
                for (int i = 0; i < count; i++)
                    result[i] = new CameraDevice(Marshal.PtrToStringUTF8((IntPtr)data[i].Id),
                        Marshal.PtrToStringUTF8((IntPtr)data[i].Name));
                return result;
            }
        }

        internal static CameraDevice Select(string id)
        {
            var devices = Devices();
            if (string.IsNullOrEmpty(id)) return devices[0];
            foreach (var device in devices)
                if (device.Id == id || device.Name == id) return device;
            throw new InvalidOperationException("Device disconnected. Select a camera again.");
        }

        internal static CameraMode[] Modes(string id)
        {
            var modes = new CameraMode[2048];
            int count;
            fixed (CameraMode* data = modes) count = nr_modes(id, data, modes.Length);
            if (count <= 0) throw new InvalidOperationException("No camera modes available. Check the device and permissions.");
            var unique = new HashSet<string>();
            var result = new List<CameraMode>();
            for (int i = 0; i < count; i++)
                if (unique.Add(modes[i].Key)) result.Add(modes[i]);
            result.Sort((a,b) => a.Score.CompareTo(b.Score));
            return result.ToArray();
        }

        IntPtr _handle;
        public CameraCapture(string id, CameraMode mode)
        {
            _handle = nr_open(id, in mode);
            if (_handle == IntPtr.Zero) throw new InvalidOperationException("The selected camera mode is unavailable. Select another mode.");
        }

        public bool Read(IntPtr rgba, int length)
        {
            int status = nr_read(_handle, rgba, length);
            if (status < 0) throw new InvalidOperationException("Camera stopped. Check the device and permissions.");
            return status > 0;
        }

        public void Dispose()
        {
            if (_handle == IntPtr.Zero) return;
            nr_close(_handle);
            _handle = IntPtr.Zero;
        }
    }
}
