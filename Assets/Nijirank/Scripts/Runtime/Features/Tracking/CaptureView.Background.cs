using System;
using System.Collections.Generic;
using System.IO;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Video;

namespace Nijirank.Features.Tracking
{
    public sealed partial class CaptureView
    {
        static readonly string[] Photos = { ".png", ".jpg", ".jpeg" };
        static readonly string[] Movies = { ".mp4", ".webm", ".mov", ".m4v", ".ogv" };
        Texture2D _backdropImage;
        VideoPlayer _video;
        int _mediaRevision;
        Button _copyOutput;
        readonly List<Image> _swatchButtons = new();
        Texture BackdropTexture => _video && _video.isPrepared ? _video.texture : _backdropImage;

        void SetBackgroundAlpha(float alpha)
        {
            _alphaOverride = null;
            _layout.backgroundAlpha = Mathf.Clamp01(alpha);
            UpdateOutput();
            UpdateSwatches();
            if (_copyOutput) _copyOutput.interactable = _stream?.Url != null;
            SaveStage();
        }

        void AddOutputHint()
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            var hint = L("Alpha 为 0 时只输出角色。OBS 游戏捕获需勾选「允许透明」，关闭预乘 Alpha。",
                "At zero, only actors appear in OBS Game Capture. Allow transparency and disable premultiplied alpha.");
#else
            var hint = L("Alpha 小于 1 时，复制下方地址到本机 OBS 浏览器源。设为 0 时只输出角色。",
                "Below 1, copy the URL into a local OBS Browser Source. At zero, only actors appear.");
#endif
            Label(_rows, hint, 2, Row(53), RowWidth-4, 53, 13, Muted, false, TextAnchor.UpperLeft);
#if !UNITY_STANDALONE_WIN || UNITY_EDITOR
            _copyOutput = ActionButton(_rows, "Copy OBS URL", 0, Row(), RowWidth, 40, () =>
            {
                GUIUtility.systemCopyBuffer = _stream.Url;
                Toast(L("已复制浏览器源地址", "Browser URL copied"));
            }, L("复制 OBS 浏览器源地址", "Copy OBS browser URL"));
            _copyOutput.interactable = _stream?.Url != null;
#endif
        }

        void CustomSwatches()
        {
            Heading(L("自定义", "Custom"));
            Choice((L("存颜色", "Save color"), () => AddSwatch(null), false),
                (L("加图片", "Image"), () => BrowseMedia(Photos, AddSwatch), false),
                (L("加视频", "Video"), () => BrowseMedia(Movies, AddSwatch), false));
            _swatchButtons.Clear();
            foreach (var item in _layout.favorites)
            {
                bool color = string.IsNullOrEmpty(item.path);
                var caption = color ? "#" + item.color + "    ·    " + item.alpha.ToString("0.00") : Path.GetFileName(item.path);
                float y = Row();
                var button = ActionButton(_rows, "Background favorite", 0, y, RowWidth-46, 40, () =>
                {
                    if (color)
                    {
                        SetBackgroundColor(C(item.color));
                        SetBackgroundAlpha(item.alpha);
                    }
                    else ActivateMedia(item.path);
                    RedrawBackground();
                });
                _swatchButtons.Add(button.GetComponent<Image>());
                if (color) Box(button.transform, "Color", 9, 9, 22, 22, item.color, "rounded");
                else Box(button.transform, "Media", 10, 10, 20, 20, Cyan, IsPhoto(item.path) ? "photo" : "movie");
                var text = Label(button.transform, caption, 42, 0, RowWidth-96, 40, 14);
                text.resizeTextForBestFit = true;
                text.resizeTextMinSize = 10;
                text.resizeTextMaxSize = 14;
                ActionButton(_rows, "Remove favorite", RowWidth-40, y, 40, 40, () =>
                {
                    if (!color && _layout.backdrop == item.path) SetBackgroundColor(_clear);
                    _layout.favorites.Remove(item);
                    if (!color) ForgetVideoAudio(item.path);
                    SaveStage();
                    RedrawBackground();
                }, icon: "bin");
            }
            UpdateSwatches();
        }

        void RedrawBackground()
        {
            float offset = _rows.anchoredPosition.y;
            Redraw();
            _rows.anchoredPosition = Vector2.up * Mathf.Clamp(offset, 0,
                Mathf.Max(0, _rows.rect.height - _rows.parent.GetComponent<RectTransform>().rect.height));
        }

        void UpdateSwatches()
        {
            for (int i = 0; i < _swatchButtons.Count && i < _layout.favorites.Count; i++)
            {
                if (!_swatchButtons[i]) continue;
                var item = _layout.favorites[i];
                bool active = string.IsNullOrEmpty(item.path)
                    ? string.IsNullOrEmpty(_layout.backdrop) && item.color == _layout.color && Mathf.Approximately(item.alpha, OutputAlpha)
                    : _layout.backdrop == item.path;
                _swatchButtons[i].color = C(active ? Accent : Tile);
            }
        }

        void AddSwatch(string path)
        {
            bool color = string.IsNullOrEmpty(path);
            if (!_layout.favorites.Exists(s => color
                ? string.IsNullOrEmpty(s.path) && s.color == _layout.color && Mathf.Approximately(s.alpha, OutputAlpha)
                : s.path == path))
            {
                _layout.favorites.Add(new StageLayout.Swatch { color = color ? _layout.color : null, path = path, alpha = OutputAlpha });
                SaveStage();
            }
            if (!color) ActivateMedia(path);
            else RedrawBackground();
        }

        static bool IsPhoto(string path) => Array.IndexOf(Photos, Path.GetExtension(path).ToLowerInvariant()) >= 0;

        void RestoreBackground()
        {
            if (!string.IsNullOrEmpty(_layout.backdrop)) ActivateMedia(_layout.backdrop);
        }

        void ActivateMedia(string path)
        {
            if (!File.Exists(path))
            {
                Toast(L("找不到背景文件  ", "Background file unavailable  ") + Path.GetFileName(path), 5);
                return;
            }
            ReleaseBackground();
            _layout.backdrop = path;
            SaveStage();
            if (IsPhoto(path)) LoadPhoto(path, _mediaRevision).Forget();
            else
            {
                _video = new GameObject("Stage video").AddComponent<VideoPlayer>();
                _video.transform.SetParent(transform, false);
                _video.playOnAwake = false;
                _video.source = VideoSource.Url;
                _video.url = new Uri(path).AbsoluteUri;
                _video.isLooping = true;
                _video.renderMode = VideoRenderMode.APIOnly;
                _video.errorReceived += VideoError;
                BindVideoAudio(_video);
                _video.prepareCompleted += PlayBackground;
                _video.Prepare();
            }
        }

        async UniTask LoadPhoto(string path, int revision)
        {
            try
            {
                var data = await UniTask.RunOnThreadPool(() => File.ReadAllBytes(path), cancellationToken: Lifetime);
                if (revision != _mediaRevision) return;
                _backdropImage = new Texture2D(2, 2, TextureFormat.RGBA32, false)
                    { wrapMode = TextureWrapMode.Clamp, name = "Stage image" };
                if (!ImageConversion.LoadImage(_backdropImage, data, true)) throw new InvalidDataException();
            }
            catch (OperationCanceledException) { }
            catch (Exception)
            {
                if (revision != _mediaRevision) return;
                SetBackgroundColor(_clear);
                Toast(L("无法读取背景图片", "Cannot open image"), 5);
            }
        }

        void PlayBackground(VideoPlayer source)
        {
            if (source == _video) source.Play();
        }

        void VideoError(VideoPlayer source, string message)
        {
            if (source != _video) return;
            SetBackgroundColor(_clear);
            Toast(L("无法播放该视频，请检查媒体格式", "Cannot play this video format"), 5);
        }

        void ReleaseBackground()
        {
            _mediaRevision++;
            if (_backdropImage) Destroy(_backdropImage);
            _backdropImage = null;
            if (!_video) return;
            _video.prepareCompleted -= PlayBackground;
            _video.errorReceived -= VideoError;
            BindVideoAudio(null);
            _video.Stop();
            Destroy(_video.gameObject);
            _video = null;
        }
    }
}
