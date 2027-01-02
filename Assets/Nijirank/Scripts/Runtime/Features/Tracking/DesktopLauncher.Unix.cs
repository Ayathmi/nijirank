#if UNITY_STANDALONE_LINUX || UNITY_STANDALONE_OSX
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;

namespace Nijirank.Features.Tracking
{
    internal static partial class DesktopLauncher
    {
        // Build the replacement next to its destination, then publish it in one rename.
        // All installations share this user's launcher.
        [DllImport(LibC, EntryPoint = "rename", SetLastError = true)]
        static extern int RenameEntry(string source, string destination);

        static string UnixHome()
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!Path.IsPathRooted(home)) throw new IOException("No user home directory.");
            return home;
        }

        static string UnixEntry()
        {
#if UNITY_STANDALONE_OSX
            return Path.Combine(UnixHome(), "Applications", "Nijirank");
#else
            string data = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
            if (!Path.IsPathRooted(data)) data = Path.Combine(UnixHome(), ".local", "share");
            return Path.Combine(data, "applications", "com.ayathmi.nijirank.desktop");
#endif
        }

        internal static void UnixSet(string path, bool enable)
        {
            string entry = UnixEntry();
#if UNITY_STANDALONE_LINUX
            string command = Path.Combine(UnixHome(), ".local", "bin", "nijirank");
#endif
            if (!enable)
            {
#if UNITY_STANDALONE_LINUX
                if (Directory.Exists(Path.GetDirectoryName(command))) File.Delete(command);
#endif
                if (Directory.Exists(Path.GetDirectoryName(entry))) File.Delete(entry);
                return;
            }
            if (!Path.IsPathRooted(path)) throw new IOException("Expected an absolute Player path.");
            string temp = TempEntry(entry);
            try
            {
                WriteEntry(temp, path);
#if UNITY_STANDALONE_LINUX
                WriteCommand(command, path);
#endif
                Publish(temp, entry);
            }
            finally { File.Delete(temp); }
        }

        static string TempEntry(string path)
        {
            string directory = Path.GetDirectoryName(path);
            Directory.CreateDirectory(directory);
            return Path.Combine(directory, ".nijirank-" + Guid.NewGuid().ToString("N"));
        }

        static void Publish(string temp, string path)
        {
            if (RenameEntry(temp, path) != 0)
                throw new IOException("Cannot publish launcher, errno " + Marshal.GetLastWin32Error());
        }

#if UNITY_STANDALONE_OSX
        const string LibC = "/usr/lib/libSystem.B.dylib";
        const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
        const string TargetAttribute = "com.ayathmi.nijirank.launch-target";
        const int NoFollow = 1;
        const ulong SuitableForBookmarkFile = 1UL << 10;

        [DllImport(CoreFoundation)]
        static extern IntPtr CFURLCreateFromFileSystemRepresentation(IntPtr allocator, byte[] path, long length, byte directory);
        [DllImport(CoreFoundation)]
        static extern IntPtr CFURLCreateBookmarkData(IntPtr allocator, IntPtr url, ulong options, IntPtr keys, IntPtr relative, IntPtr error);
        [DllImport(CoreFoundation)]
        static extern byte CFURLWriteBookmarkDataToFile(IntPtr bookmark, IntPtr file, ulong options, IntPtr error);
        [DllImport(CoreFoundation)]
        static extern void CFRelease(IntPtr value);
        [DllImport(LibC)]
        static extern long getxattr(string file, string key, [Out] byte[] value, ulong size, uint position, int options);
        [DllImport(LibC)]
        static extern int setxattr(string file, string key, byte[] value, ulong size, uint position, int options);

        internal static string UnixPlayerPath()
        {
            string bundle = Directory.GetParent(Application.dataPath)?.FullName;
            if (bundle == null || !bundle.EndsWith(".app", StringComparison.OrdinalIgnoreCase))
                throw new IOException("Cannot determine the application bundle path.");
            return bundle;
        }

        internal static string UnixTarget()
        {
            // Reading the stored registration also works if the destination volume is offline.
            byte[] data = new byte[4096];
            long length = getxattr(UnixEntry(), TargetAttribute, data, (ulong)data.Length, 0, NoFollow);
            return length > 0 ? Encoding.UTF8.GetString(data, 0, (int)length) : null;
        }

        static void WriteEntry(string temp, string path)
        {
            // A native Finder alias leaves the original signed application bundle untouched.
            byte[] target = Encoding.UTF8.GetBytes(path), output = Encoding.UTF8.GetBytes(temp);
            IntPtr app = CFURLCreateFromFileSystemRepresentation(IntPtr.Zero, target, target.Length, 1);
            IntPtr file = CFURLCreateFromFileSystemRepresentation(IntPtr.Zero, output, output.Length, 0);
            IntPtr bookmark = IntPtr.Zero;
            try
            {
                if (app == IntPtr.Zero || file == IntPtr.Zero) throw new IOException("Invalid Finder alias path.");
                bookmark = CFURLCreateBookmarkData(IntPtr.Zero, app, SuitableForBookmarkFile, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                if (bookmark == IntPtr.Zero || CFURLWriteBookmarkDataToFile(bookmark, file, 0, IntPtr.Zero) == 0 ||
                    setxattr(temp, TargetAttribute, target, (ulong)target.Length, 0, NoFollow) != 0)
                    throw new IOException("Cannot create the Finder alias.");
            }
            finally
            {
                if (bookmark != IntPtr.Zero) CFRelease(bookmark);
                if (file != IntPtr.Zero) CFRelease(file);
                if (app != IntPtr.Zero) CFRelease(app);
            }
        }
#else
        const string LibC = "libc.so.6";
        const string TargetKey = "X-Nijirank-Target=";

        [DllImport(LibC)]
        static extern long readlink(string file, [Out] byte[] buffer, ulong size);

        [DllImport(LibC, SetLastError = true)]
        static extern int chmod(string file, uint mode);

        static void WriteCommand(string command, string player)
        {
            string script = Path.Combine(Path.GetDirectoryName(player), "cli", "nijirank.py");
            if (!File.Exists(script)) throw new FileNotFoundException("Missing CLI launcher.", script);
            string temp = TempEntry(command);
            try
            {
                static string Quote(string value) => "'" + value.Replace("'", "'\\''") + "'";
                string wrapper = "#!/bin/sh\nexport NIJIRANK_PLAYER=" + Quote(player) +
                    "\nexec python3 " + Quote(script) + " \"$@\"\n";
                File.WriteAllText(temp, wrapper, new UTF8Encoding(false));
                if (chmod(temp, 0x1ED) != 0) // 0755
                    throw new IOException("Cannot mark launcher executable, errno " + Marshal.GetLastWin32Error());
                Publish(temp, command);
            }
            finally { File.Delete(temp); }
        }

        internal static string UnixPlayerPath()
        {
            byte[] buffer = new byte[4096];
            long length = readlink("/proc/self/exe", buffer, (ulong)buffer.Length);
            if (length <= 0 || length == buffer.Length) throw new IOException("Cannot determine the Player path.");
            return Encoding.UTF8.GetString(buffer, 0, (int)length);
        }

        internal static string UnixTarget()
        {
            string entry = UnixEntry();
            if (!File.Exists(entry)) return null;
            foreach (string line in File.ReadLines(entry))
                if (line.StartsWith(TargetKey, StringComparison.Ordinal))
                    return line.Substring(TargetKey.Length).Replace("\\\\", "\\");
            return null;
        }

        static string DesktopValue(string value) => value.Replace("\\", "\\\\");

        static void WriteEntry(string temp, string path)
        {
            if (path.IndexOfAny(new[] { '\r', '\n', '=', '\t' }) >= 0)
                throw new IOException("Unsupported desktop entry path.");
            // Exec values are unescaped twice, first as a desktop string and then as a quoted argument.
            string command = path.Replace("\\", "\\\\").Replace("\"", "\\\"")
                .Replace("$", "\\$").Replace("\u0060", "\\\u0060").Replace("%", "%%");
            string icon = Path.Combine(Application.dataPath, "Resources", "UnityPlayer.png");
            File.WriteAllText(temp, "[Desktop Entry]\nType=Application\nName=Nijirank\nTerminal=false\n" +
                "Exec=/usr/bin/env -- \"" + DesktopValue(command) + "\"\nIcon=" + DesktopValue(icon) +
                "\nCategories=AudioVideo;Video;\nKeywords=VTuber;Inochi2D;\n" +
                TargetKey + DesktopValue(path) + "\n", new UTF8Encoding(false));
        }
#endif
    }
}
#endif
