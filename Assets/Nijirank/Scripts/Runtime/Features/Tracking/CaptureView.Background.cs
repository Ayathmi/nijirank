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
            _swatchButtons.Clear();
            float size = (RowWidth - 36) / 7, y = Row(36);
            for (int i=0; i<=_layout.favorites.Count; i++)
            {
                if (i > 0 && i%7 == 0) y = Row(36);
                float x = (size+6) * (i%7);
                if (i == _layout.favorites.Count)
                {
                    Button add = null;
                    add = ActionButton(_rows, "Add favorite", x, y, size, 36, () =>
                        Flyout((RectTransform)add.transform,
                            (L("存储当前颜色", "Save current color"), "add", () => AddSwatch(null)),
                            (L("导入媒体文件", "Import media"), "folderOpen", () =>
                                BrowseMedia(new[] { ".png", ".jpg", ".jpeg", ".mp4", ".webm", ".mov", ".m4v", ".ogv" }, AddSwatch))),
                        icon: "add");
                    break;
                }
                var item = _layout.favorites[i];
                bool color = string.IsNullOrEmpty(item.path);
                var button = ActionButton(_rows, "Background favorite", x, y, size, 36, () =>
                {
                    if (color)
                    {
                        SetBackgroundColor(C(item.color));
                        SetBackgroundAlpha(item.alpha);
                    }
                    else ActivateMedia(item.path);
                    RedrawBackground();
                }, icon: color ? null : IsPhoto(item.path) ? "photo" : "movie", fill: color ? item.color : Tile);
                var tick = Box(button.transform, "Selected", 4, 30, size-8, 3, Cyan);
                tick.gameObject.AddComponent<Outline>().effectDistance = Vector2.one;
                _swatchButtons.Add(tick);
                var context = button.gameObject.AddComponent<FavoriteMenu>();
                context.Open = () => Flyout((RectTransform)button.transform,
                    (color ? "#" + item.color : Path.GetFileName(item.path), "check", () => button.onClick.Invoke()),
                    (L("移除", "Remove"), "bin", () =>
                    {
                        if (!color && _layout.backdrop == item.path) SetBackgroundColor(_clear);
                        _layout.favorites.Remove(item);
                        if (!color) ForgetVideoAudio(item.path);
                        SaveStage();
                        RedrawBackground();
                    }));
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
                _swatchButtons[i].enabled = active;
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

    internal sealed class FavoriteMenu : MonoBehaviour, UnityEngine.EventSystems.IPointerClickHandler
    {
        public Action Open;
        public void OnPointerClick(UnityEngine.EventSystems.PointerEventData e)
        {
            if (e.button == UnityEngine.EventSystems.PointerEventData.InputButton.Right) Open();
        }
    }
}
