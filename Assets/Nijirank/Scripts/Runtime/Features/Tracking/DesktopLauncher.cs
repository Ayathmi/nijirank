using System;
using System.IO;
using System.Runtime.InteropServices;

namespace Nijirank.Features.Tracking
{
    // Registration is per OS user, shared by all releases and independent of the stage profile.
    internal static partial class DesktopLauncher
    {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        const string Native = "nijirank_launcher";
        static readonly char[] PathBuffer = new char[32768];

        [DllImport(Native, CallingConvention = CallingConvention.Cdecl)]
        static extern unsafe int nr_launcher_target(char* path, int count);

        [DllImport(Native, CallingConvention = CallingConvention.Cdecl)]
        static extern int nr_launcher_set(int enable);

        static void Check(int hr)
        {
            if (hr < 0) throw new IOException($"Windows launcher operation failed (0x{hr:X8}).", hr);
        }
#endif

        internal static string Target()
        {
#if UNITY_EDITOR
            return null;
#elif UNITY_STANDALONE_WIN
            unsafe
            {
                fixed (char* path = PathBuffer)
                {
                    Check(nr_launcher_target(path, PathBuffer.Length));
                    return *path == 0 ? null : new string(path);
                }
            }
#elif UNITY_STANDALONE_LINUX || UNITY_STANDALONE_OSX
            return UnixTarget();
#else
            return null;
#endif
        }

        internal static void Set(bool enable)
        {
#if UNITY_EDITOR
            throw new NotSupportedException("Registration requires a standalone Player.");
#elif UNITY_STANDALONE_WIN
            Check(nr_launcher_set(enable ? 1 : 0));
#elif UNITY_STANDALONE_LINUX || UNITY_STANDALONE_OSX
            UnixSet(enable ? UnixPlayerPath() : null, enable);
#else
            throw new NotSupportedException();
#endif
        }
    }
}
