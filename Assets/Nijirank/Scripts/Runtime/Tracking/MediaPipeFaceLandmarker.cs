using System;
using System.IO;
using System.Runtime.InteropServices;

namespace Nijirank.Tracking
{
    // C ABI pinned to Google MediaPipe v1.5.0, mediapipe/tasks/c/vision/face_landmarker.
    // One instance per camera, owned exclusively by its inference thread.
    internal sealed unsafe class MediaPipeFaceLandmarker : IDisposable
    {
        const string Library = "mediapipe";
        const int Video = 2, Cpu = 1, SRgba = 2;

        [StructLayout(LayoutKind.Sequential)]
        struct BaseOptions
        {
            public byte* Model;
            public uint ModelBytes;
            public IntPtr Path;
            public int FileDescriptor, Delegate, HostEnvironment, HostSystem;
            public IntPtr HostVersion, CaBundle, AppId, AppVersion, NpuDispatch;
            public int CpuThreads;
            public byte Xnnpack;
            public IntPtr GpuKernel, GpuDirectory, GpuToken;
            public int GpuBackend;
            public IntPtr Runtime, Accelerator, Context;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct Options
        {
            public BaseOptions Base;
            public int Mode, Faces;
            public float Detection, Presence, Tracking;
            public byte Blendshapes, Transforms;
            public IntPtr Callback, UserData;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct Processing
        {
            public byte HasRegion;
            public float Left, Top, Bottom, Right;
            public int Rotation;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct Category
        {
            public int Index;
            public float Score;
            public IntPtr Name, DisplayName;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct Categories
        {
            public Category* Items;
            public uint Count;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct Matrix
        {
            public uint Rows, Columns;
            public float* Values;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct Result
        {
            public IntPtr Landmarks;
            public uint FaceCount;
            public Categories* Shapes;
            public uint ShapeCount;
            public Matrix* Transforms;
            public uint TransformCount;
        }

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        static extern int MpFaceLandmarkerCreate(ref Options options, out IntPtr handle, out IntPtr error);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        static extern int MpImageCreateFromUint8Data(int format, int width, int height, IntPtr rgba, int size,
            out IntPtr image, out IntPtr error);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        static extern int MpFaceLandmarkerDetectForVideo(IntPtr handle, IntPtr image, ref Processing options,
            long timestamp, out Result result, out IntPtr error);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        static extern void MpFaceLandmarkerCloseResult(ref Result result);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        static extern void MpImageFree(IntPtr image);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        static extern void MpErrorFree(IntPtr error);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        static extern int MpFaceLandmarkerClose(IntPtr handle, out IntPtr error);

        IntPtr _handle;
        int[] _channels;
        internal readonly float[] Weights = new float[(int)FaceChannel.TongueOut + 1];
        internal readonly float[] Transform = new float[16];

        internal MediaPipeFaceLandmarker(string modelPath)
        {
            // Supplying the bytes also handles non-ASCII install paths on Windows.
            var model = File.ReadAllBytes(modelPath);
            fixed (byte* buffer = model)
            {
                var options = new Options
                {
                    Base = new BaseOptions
                    {
                        Model = buffer, ModelBytes = (uint)model.Length, FileDescriptor = -1,
                        Delegate = Cpu, CpuThreads = 2, Xnnpack = 1
                    },
                    Mode = Video, Faces = 1, Detection = .5f, Presence = .5f, Tracking = .5f,
                    Blendshapes = 1, Transforms = 1
                };
                Check(MpFaceLandmarkerCreate(ref options, out _handle, out var error), error);
            }
        }

        internal bool Detect(IntPtr rgba, int width, int height, int clockwise, long timestamp)
        {
            if (_handle == IntPtr.Zero) throw new ObjectDisposedException(nameof(MediaPipeFaceLandmarker));
            Check(MpImageCreateFromUint8Data(SRgba, width, height, rgba, checked(width * height * 4),
                out var image, out var error), error);
            try
            {
                var settings = new Processing { Rotation = clockwise };
                Check(MpFaceLandmarkerDetectForVideo(_handle, image, ref settings, timestamp, out var result, out error), error);
                try
                {
                    if (result.FaceCount == 0 || result.TransformCount == 0 || result.ShapeCount == 0) return false;
                    var matrix = *result.Transforms;
                    if (matrix.Rows != 4 || matrix.Columns != 4) return false;
                    for (int i = 0; i < 16; i++)
                    {
                        float value = matrix.Values[i];
                        if (!float.IsFinite(value)) return false;
                        Transform[i] = value;
                    }

                    var shapes = *result.Shapes;
                    // The classifier order is fixed by face_landmarker.task. Ignore its _neutral label.
                    if (_channels == null || _channels.Length != shapes.Count)
                    {
                        _channels = new int[shapes.Count];
                        for (int i = 0; i < shapes.Count; i++)
                        {
                            string name = Marshal.PtrToStringUTF8(shapes.Items[i].Name);
                            _channels[i] = Enum.TryParse<FaceChannel>(name, true, out var id) ? (int)id : -1;
                        }
                    }
                    for (int i = 0; i < shapes.Count; i++)
                        if (_channels[i] >= 0) Weights[_channels[i]] = shapes.Items[i].Score;
                    return true;
                }
                finally { MpFaceLandmarkerCloseResult(ref result); }
            }
            finally { MpImageFree(image); }
        }

        static void Check(int status, IntPtr error)
        {
            if (status == 0) return;
            string reason = error == IntPtr.Zero ? status.ToString() : Marshal.PtrToStringUTF8(error);
            if (error != IntPtr.Zero) MpErrorFree(error);
            throw new InvalidOperationException("MediaPipe · " + reason);
        }

        public void Dispose()
        {
            if (_handle == IntPtr.Zero) return;
            int status = MpFaceLandmarkerClose(_handle, out var error);
            _handle = IntPtr.Zero;
            Check(status, error);
        }
    }
}
