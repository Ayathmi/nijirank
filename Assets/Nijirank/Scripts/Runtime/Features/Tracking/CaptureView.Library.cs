using System;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.UI;

namespace Nijirank.Features.Tracking
{
    public sealed partial class CaptureView
    {
        void RememberModel(string path)
        {
            var entries = _layout.library;
            var cmp = Application.platform is RuntimePlatform.WindowsPlayer or RuntimePlatform.WindowsEditor
                ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            int i = entries.FindIndex(p => string.Equals(path, p, cmp));
            if (i >= 0) entries.RemoveAt(i);
            entries.Insert(0, path);
        }

        void ShowLibrary(RectTransform body)
        {
            StartRows(body);
            ActionButton(_rows, "Browse", 0, Row(), RowWidth, 40, BrowseModel, L("打开模型", "Open model"), "folderOpen", Accent);
            if (_layout.library.Count == 0) Heading(L("还没有打开模型", "No model open"));
            foreach (string path in _layout.library)
            {
                float y = Row(56);
                var entry = ActionButton(_rows, "Reopen", 0, y, RowWidth-46, 56, () =>
                {
                    if (!File.Exists(path)) { Toast(L("找不到模型文件", "Model file not found")); return; }
                    OpenFile(path);
                });
                Label(entry.transform, Path.GetFileName(path), 10, 2, RowWidth-66, 26, 15);
                var clip = Area(entry.transform, "Path", 10, 27, RowWidth-66, 26);
                clip.gameObject.AddComponent<RectMask2D>();
                var subtitle = Label(clip, path, 0, 0, RowWidth-66, 26, 12, Muted);
                subtitle.horizontalOverflow = HorizontalWrapMode.Overflow;
                subtitle.alignment = TextAnchor.MiddleRight;
                ActionButton(_rows, "Forget", RowWidth-40, y+8, 40, 40, () =>
                {
                    _layout.library.Remove(path);
                    SaveStage();
                    Redraw();
                }, icon: "bin");
            }
        }

        void BrowseModel()
        {
#if UNITY_EDITOR_WIN || UNITY_EDITOR_OSX || (!UNITY_EDITOR && (UNITY_STANDALONE_WIN || UNITY_STANDALONE_OSX))
            PickNative(new[] { ".inp", ".inx", ".png", ".jpg", ".jpeg" }, OpenFile);
#else
            Switch(Page.Files);
#endif
        }

#if UNITY_EDITOR_WIN || UNITY_EDITOR_OSX || (!UNITY_EDITOR && (UNITY_STANDALONE_WIN || UNITY_STANDALONE_OSX))
        void PickNative(string[] extensions, Action<string> complete)
        {
            string path = NativeFileDialog.Open(_lastDirectory, extensions);
            if (string.IsNullOrEmpty(path) || !FileAllowed(path, extensions)) return;
            _lastDirectory = Path.GetDirectoryName(path);
            complete(path);
            if (_page != Page.None) Redraw();
        }
#endif
    }

#if UNITY_EDITOR_WIN || (!UNITY_EDITOR && UNITY_STANDALONE_WIN)
    internal static class NativeFileDialog
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct FileDialog
        {
            public int size;
            public IntPtr owner, instance, filter, customFilter;
            public int maxCustomFilter, filterIndex;
            public IntPtr file;
            public int maxFile;
            public IntPtr fileTitle;
            public int maxFileTitle;
            public string initialDir, title;
            public uint flags;
            public ushort offset, extension;
            public IntPtr defaultExt, data, hook, template, reserved;
            public uint reserved2, flagsEx;
        }
        [DllImport("user32.dll")] static extern IntPtr GetActiveWindow();
        [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern bool GetOpenFileNameW(ref FileDialog dialog);

        public static string Open(string directory, string[] extensions)
        {
            string pattern = "*" + string.Join(";*", extensions);
            var dialog = new FileDialog
            {
                size = Marshal.SizeOf<FileDialog>(), owner = GetActiveWindow(),
                initialDir = Directory.Exists(directory) ? directory : null,
                filter = Marshal.StringToHGlobalUni(pattern+"\0"+pattern+"\0\0"),
                filterIndex = 1, maxFile = 32768, file = Marshal.AllocHGlobal(65536),
                flags = 0x80000 | 0x1000 | 0x800 | 0x8 | 0x4 // Explorer, existing path and file, keep working directory
            };
            try
            {
                Marshal.WriteInt16(dialog.file, 0);
                return GetOpenFileNameW(ref dialog) ? Marshal.PtrToStringUni(dialog.file) : null;
            }
            finally { Marshal.FreeHGlobal(dialog.file); Marshal.FreeHGlobal(dialog.filter); }
        }
    }
#elif UNITY_EDITOR_OSX || (!UNITY_EDITOR && UNITY_STANDALONE_OSX)
    internal static class NativeFileDialog
    {
        const string ObjC = "/usr/lib/libobjc.A.dylib";
        [DllImport(ObjC)] static extern IntPtr objc_getClass(string name);
        [DllImport(ObjC)] static extern IntPtr sel_registerName(string name);
        [DllImport(ObjC, EntryPoint="objc_msgSend")] static extern IntPtr Send(IntPtr target, IntPtr sel);
        [DllImport(ObjC, EntryPoint="objc_msgSend")] static extern IntPtr SendObject(IntPtr target, IntPtr sel, IntPtr arg);
        [DllImport(ObjC, EntryPoint="objc_msgSend")] static extern IntPtr SendText(IntPtr target, IntPtr sel, [MarshalAs(UnmanagedType.LPUTF8Str)] string text);
        static IntPtr Text(string text) => SendText(objc_getClass("NSString"), sel_registerName("stringWithUTF8String:"), text);
        public static string Open(string directory, string[] extensions)
        {
            var panel = Send(objc_getClass("NSOpenPanel"), sel_registerName("openPanel"));
            var types = Send(objc_getClass("NSMutableArray"), sel_registerName("array"));
            foreach (var ext in extensions) SendObject(types, sel_registerName("addObject:"), Text(ext.TrimStart('.')));
            SendObject(panel, sel_registerName("setAllowedFileTypes:"), types);
            if (Directory.Exists(directory))
                SendObject(panel, sel_registerName("setDirectoryURL:"), SendObject(objc_getClass("NSURL"), sel_registerName("fileURLWithPath:"), Text(directory)));
            if (Send(panel, sel_registerName("runModal")).ToInt64() != 1) return null;
            var path = Send(Send(panel, sel_registerName("URL")), sel_registerName("path"));
            return Marshal.PtrToStringUTF8(Send(path, sel_registerName("UTF8String")));
        }
    }
#endif
}
