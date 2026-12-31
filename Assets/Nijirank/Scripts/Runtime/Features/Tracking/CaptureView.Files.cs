using System;
using System.Collections.Generic;
using System.IO;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;

namespace Nijirank.Features.Tracking
{
    public sealed partial class CaptureView
    {
        Page _mediaReturn;
        string[] _extensions;
        Action<string> _mediaChosen;

        void BrowseMedia(string[] extensions, Action<string> chosen)
        {
#if UNITY_EDITOR_WIN || UNITY_EDITOR_OSX || (!UNITY_EDITOR && (UNITY_STANDALONE_WIN || UNITY_STANDALONE_OSX))
            PickNative(extensions, chosen);
#else
            _mediaReturn = _page;
            _extensions = extensions;
            _mediaChosen = chosen;
            Switch(Page.Media);
#endif
        }

        const float FileRowHeight = 32;

        static void FileBar(RectTransform rect, float left, float top, float right, float height)
        {
            rect.anchorMin = Vector2.up;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(left, -top - height);
            rect.offsetMax = new Vector2(-right, -top);
        }

        static bool FileAllowed(string path, string[] extensions = null)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (extensions != null) return Array.IndexOf(extensions, ext) >= 0;
            return ext is ".png" or ".jpg" or ".jpeg" or ".inp" or ".inx";
        }

        static List<(string path, bool folder)> ReadFolder(string directory, string[] extensions)
        {
            var entries = new List<(string path, bool folder)>();
            if (directory == null)
            {
                foreach (string drive in Directory.GetLogicalDrives()) entries.Add((drive, true));
                return entries;
            }
            foreach (string path in Directory.EnumerateDirectories(directory)) entries.Add((path, true));
            foreach (string path in Directory.EnumerateFiles(directory))
                if (FileAllowed(path, extensions)) entries.Add((path, false));
            entries.Sort((a, b) => a.folder == b.folder
                ? StringComparer.OrdinalIgnoreCase.Compare(a.path, b.path) : b.folder.CompareTo(a.folder));
            return entries;
        }

        void ShowFiles(RectTransform body)
        {
            var extensions = _page == Page.Media ? _extensions : null;
            void SelectPath(string path)
            {
                if (extensions == null) { OpenFile(path); return; }
                var chosen = _mediaChosen;
                _lastDirectory = Path.GetDirectoryName(path);
                _mediaChosen = null;
                _page = _mediaReturn;
                chosen(path);
                Redraw();
            }
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string current = null;
            int generation = 0, first = -1;
            var entries = new List<(string path, bool folder)>();
            Button up = null;

            var pathBox = Box(body, "File path", 0, 0, 0, 0, Bg, "rounded");
            FileBar(pathBox.rectTransform, 130, 0, 58, 34);
            pathBox.raycastTarget = true;
            var field = pathBox.gameObject.AddComponent<InputField>();
            field.targetGraphic = pathBox;
            field.textComponent = Label(pathBox.transform, "", 0, 0, 0, 0, 14);
            field.placeholder = Label(pathBox.transform, L("路径", "Path"), 0, 0, 0, 0, 14, Muted);
            Stretch(field.textComponent.rectTransform, 8, 0, 8);
            Stretch(field.placeholder.rectTransform, 8, 0, 8);
            field.customCaretColor = true;
            field.caretColor = Color.white;
            field.selectionColor = C("3F727D");
            var status = Label(body, "", 0, 0, 0, 0, 13, Muted);
            status.rectTransform.anchorMin = Vector2.zero;
            status.rectTransform.anchorMax = Vector2.right;
            status.rectTransform.offsetMin = new Vector2(2, 0);
            status.rectTransform.offsetMax = new Vector2(-2, 24);
            var list = Box(body, "File list", 0, 0, 0, 0, Sidebar, "rounded");
            Stretch(list.rectTransform, 0, 42, 0, 28);
            list.raycastTarget = true;
            var scroll = list.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 30;
            scroll.viewport = Area(list.transform, "Viewport", 0, 0, 0, 0);
            Stretch(scroll.viewport, 4, 4, 14, 4);
            scroll.viewport.gameObject.AddComponent<RectMask2D>();
            var content = scroll.content = Area(scroll.viewport, "Files", 0, 0, 0, 0);
            content.anchorMax = Vector2.one;
            var track = Area(list.transform, "Scroll", -12, 0, 10, 0);
            track.anchorMin = Vector2.right;
            track.anchorMax = Vector2.one;
            track.offsetMin = new Vector2(-12, 6);
            track.offsetMax = new Vector2(-2, -6);
            var bar = track.gameObject.AddComponent<Scrollbar>();
            var thumb = Box(track, "Thumb", 0, 0, 0, 0, Accent, "rounded");
            thumb.raycastTarget = true;
            bar.handleRect = thumb.rectTransform;
            bar.targetGraphic = thumb;
            bar.direction = Scrollbar.Direction.BottomToTop;
            scroll.verticalScrollbar = bar;
            scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;

            // Only the visible range and one partial row at each end need UGUI objects.
            int capacity = Mathf.CeilToInt(scroll.viewport.rect.height / FileRowHeight) + 1;
            var rows = new (RectTransform rect, Text title, Text kind, GameObject folder, GameObject file)[capacity];
            for (int i = 0; i < rows.Length; i++)
            {
                int index = i;
                var row = (RectTransform)ActionButton(content, "File entry", 0, 0, 0, 30,
                    () => Choose(first + index), fill: Panel).transform;
                FileBar(row, 0, i * FileRowHeight, 0, 30);
                var folder = Area(row, "Folder", 9, 8, 17, 14);
                Box(folder, "Tab", 0, 0, 8, 4, "DBA054");
                Box(folder, "Cover", 0, 3, 17, 11, "F0BC73");
                var file = Area(row, "Document", 11, 7, 13, 16);
                Box(file, "Sheet", 0, 0, 13, 16, Cyan);
                Box(file, "Line", 3, 5, 7, 1, Sidebar);
                Box(file, "Line", 3, 9, 5, 1, Sidebar);
                var clip = Area(row, "File name", 0, 0, 0, 0);
                Stretch(clip, 35, 0, 55);
                clip.gameObject.AddComponent<RectMask2D>();
                var title = Label(clip, "", 0, 0, 0, 0, 14);
                title.horizontalOverflow = HorizontalWrapMode.Overflow;
                Stretch(title.rectTransform);
                var kind = Label(row, "", -54, 0, 44, 30, 12, Muted, false, Right);
                kind.rectTransform.anchorMin = kind.rectTransform.anchorMax = Vector2.one;
                rows[i] = (row, title, kind, folder.gameObject, file.gameObject);
                row.gameObject.SetActive(false);
            }
            up = ActionButton(body, "Parent directory", 0, 0, 32, 34,
                () => Browse(Directory.GetParent(current)?.FullName).Forget(), icon: "back");
            up.interactable = false;
            ActionButton(body, "Home", 37, 0, 32, 34, () => Browse(home).Forget(), icon: "home");
            ActionButton(body, "Drives", 74, 0, 50, 34, () => Browse(null).Forget(), L("磁盘", "Disks"), size: 13);
            var open = ActionButton(body, "Open path", -52, 0, 52, 34, () => Submit(field.text),
                L("打开", "Open"), fill: Accent, size: 14);
            var buttonRect = (RectTransform)open.transform;
            buttonRect.anchorMin = buttonRect.anchorMax = Vector2.one;
            field.onSubmit.AddListener(value => { if (_window.Focused) Submit(value); });
            scroll.onValueChanged.AddListener(_ => DrawRows());
            Browse(string.IsNullOrEmpty(_lastDirectory) ? home : _lastDirectory).Forget();

            void DrawRows()
            {
                int start = Mathf.Max(0, Mathf.FloorToInt(content.anchoredPosition.y / FileRowHeight));
                if (start == first) return;
                first = start;
                for (int i = 0; i < rows.Length; i++)
                {
                    var row = rows[i];
                    int index = first + i;
                    row.rect.gameObject.SetActive(index < entries.Count);
                    if (index >= entries.Count) continue;
                    var entry = entries[index];
                    row.rect.anchoredPosition = new Vector2(0, -index * FileRowHeight);
                    row.folder.SetActive(entry.folder);
                    row.file.SetActive(!entry.folder);
                    row.title.text = current == null ? entry.path : Path.GetFileName(entry.path);
                    row.kind.text = entry.folder ? "›" : Path.GetExtension(entry.path).Substring(1).ToUpperInvariant();
                }
            }

            void Choose(int index)
            {
                if ((uint)index >= (uint)entries.Count) return;
                var entry = entries[index];
                if (entry.folder) Browse(entry.path).Forget();
                else SelectPath(entry.path);
            }

            void Submit(string value)
            {
                string path = value.Trim().Trim('"');
                if (path.Length == 0) return;
                Browse(path, true).Forget();
            }

            async UniTask Browse(string path, bool typed = false)
            {
                int request = ++generation;
                status.text = L("读取中…", "Loading…");
                status.color = C(Muted);
                try
                {
                    if (typed) path = Path.GetFullPath(Path.Combine(current ?? home, path));
                    var result = await UniTask.RunOnThreadPool(() =>
                        typed && File.Exists(path) ? null : ReadFolder(path, extensions));
                    if (!body || request != generation) return;
                    if (result == null)
                    {
                        if (FileAllowed(path, extensions)) SelectPath(path);
                        else Error(L("不支持此文件类型", "Unsupported file type"));
                        return;
                    }
                    current = path;
                    entries = result;
                    up.interactable = current != null;
                    field.SetTextWithoutNotify(current ?? "");
                    scroll.StopMovement();
                    content.sizeDelta = new Vector2(0, entries.Count * FileRowHeight);
                    content.anchoredPosition = Vector2.zero;
                    first = -1;
                    DrawRows();
                    status.text = entries.Count == 0 ? L("无匹配文件", "No matching files")
                        : entries.Count + L(" 项", " items");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                {
                    if (body && request == generation)
                        Error(ex is UnauthorizedAccessException ? L("无权读取该目录", "Access denied")
                            : L("无法打开路径，请检查后重试", "Cannot open this path"));
                }
            }

            void Error(string message)
            {
                status.text = message;
                status.color = C("F77E76");
            }
        }
    }
}
