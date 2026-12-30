using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Experimental.Audio;
using UnityEngine.Experimental.Video;
using UnityEngine.Video;

namespace Nijirank.Features.Tracking
{
    public sealed partial class CaptureView
    {
        [Serializable]
        sealed class AudioMix
        {
            public float music = 1, sfx = 1;
            public List<AudioEntry> files = new();
            public List<AudioEntry> videos = new();
        }

        const string AudioKey = "Nijirank.Audio.v1";
        AudioMix _audio;
        VideoPlayer _audioPlayer;
        AudioSampleProvider _videoProvider;
        AudioEntry _videoTrack, _selectedTrack;
        uint _audioBank;
        string _audioError;
        float _saveAudioAt;
        bool _saveAudio;

        void StartAudio()
        {
            _audio = new AudioMix();
            if (PlayerPrefs.HasKey(AudioKey)) JsonUtility.FromJsonOverwrite(PlayerPrefs.GetString(AudioKey), _audio);
            if (_audio.files.Count > 0) _selectedTrack = _audio.files[0];
        }

        void OpenAudioBank()
        {
            var result = AkUnitySoundEngine.LoadBank("NijirankAudio", out var bank);
            if (result != AKRESULT.AK_Success && result != AKRESULT.AK_BankAlreadyLoaded)
            {
                _audioError = "NijirankAudio.bnk  ·  " + result;
                Toast(_audioError, 6);
                return;
            }
            _audioBank = bank;
            ApplyBusVolumes();
        }

        void ApplyBusVolumes()
        {
            // The existing project maps RTPC 0..100 to -200..0 dB.
            static float ToRtpc(float gain) => gain <= 0 ? 0 : Mathf.Clamp(100 + 10 * Mathf.Log10(gain), 0, 100);
            AkUnitySoundEngine.SetRTPCValue("Music_Volume", ToRtpc(_audio.music));
            AkUnitySoundEngine.SetRTPCValue("SFX_Volume", ToRtpc(_audio.sfx));
        }

        void AudioChanged()
        {
            _saveAudio = true;
            _saveAudioAt = Time.unscaledTime + .4f;
        }

        void SaveAudio()
        {
            PlayerPrefs.SetString(AudioKey, JsonUtility.ToJson(_audio));
            PlayerPrefs.Save();
            _saveAudio = false;
        }

        void StopAudio()
        {
            if (_audio == null) return;
            BindVideoAudio(null);
            foreach (var track in _audio.files) track.Stop();
            if (_audioBank != 0 && AkUnitySoundEngine.IsInitialized())
                AkUnitySoundEngine.UnloadBank(_audioBank, IntPtr.Zero);
            _audioBank = 0;
            if (_saveAudio) SaveAudio();
            _audio = null;
        }

        void BindVideoAudio(VideoPlayer player)
        {
            if (_audioPlayer) _audioPlayer.prepareCompleted -= VideoAudioReady;
            _videoTrack?.Stop();
            if (_selectedTrack == _videoTrack) _selectedTrack = null;
            _videoTrack = null;
            _videoProvider = null;
            _audioPlayer = player;
            if (!player) return;
            player.audioOutputMode = VideoAudioOutputMode.APIOnly;
            player.controlledAudioTrackCount = 1;
            player.EnableAudioTrack(0, true);
            player.prepareCompleted += VideoAudioReady;
        }

        void ForgetVideoAudio(string path)
        {
            var url = new Uri(path).AbsoluteUri;
            if (_audio.videos.RemoveAll(track => track.path == url) != 0) AudioChanged();
        }

        void VideoAudioReady(VideoPlayer player)
        {
            if (player != _audioPlayer || player.audioTrackCount == 0) return;
            try
            {
                _videoProvider = player.GetAudioSampleProvider(0);
                if (_videoProvider == null || !_videoProvider.valid) throw new InvalidOperationException("Video PCM");
                _videoTrack = _audio.videos.Find(t => t.path == player.url);
                if (_videoTrack == null)
                {
                    _videoTrack = new AudioEntry { path = player.url };
                    _audio.videos.Add(_videoTrack);
                }
                if (_selectedTrack == null) _selectedTrack = _videoTrack;
            }
            catch (Exception error) { Toast(L("无法读取视频音轨  ", "Video audio unavailable  ") + error.Message, 5); }
            if (_page == Page.Audio) Redraw();
        }

        void AddAudioFile(string path)
        {
            var track = _audio.files.Find(t => t.path == path);
            if (track == null)
            {
                track = new AudioEntry { path = path };
                _audio.files.Add(track);
                AudioChanged();
            }
            _selectedTrack = track;
            if (track.file == null) track.file = new FileSamples(path, track.loop);
        }

        void TickAudio()
        {
            if (_saveAudio && Time.unscaledTime >= _saveAudioAt) SaveAudio();
            if (_audioBank == 0 && _audioError == null && AkUnitySoundEngine.IsInitialized())
            {
                OpenAudioBank();
                if (_page == Page.Audio) Redraw();
            }
            if (_audioBank == 0) return;
            if (_videoTrack != null && _videoTrack.voice == null)
            {
                try { _videoTrack.voice = new WwiseInput(gameObject, _videoTrack, _videoProvider); }
                catch (Exception error)
                {
                    BindVideoAudio(null);
                    Toast(error.Message, 5);
                    if (_page == Page.Audio) Redraw();
                }
            }

            foreach (var track in _audio.files)
            {
                var file = track.file;
                if (file == null) continue;
                if (file.Drained || file.Error != null)
                {
                    string error = file.Error;
                    track.Stop();
                    if (error != null) Toast(Path.GetFileName(track.path) + "  ·  " + error, 5);
                    else if (track.loop) track.file = new FileSamples(track.path, true);
                    if (_page == Page.Audio) Redraw();
                    continue;
                }
                if (!file.Ready || track.voice != null) continue;
                try { track.voice = new WwiseInput(gameObject, track); }
                catch (Exception error)
                {
                    track.Stop();
                    Toast(error.Message, 5);
                    if (_page == Page.Audio) Redraw();
                }
            }
        }

        void ShowAudio(RectTransform body)
        {
            StartRows(body);
            if (_audioBank == 0)
            {
                Heading(_audioError ?? L("等待 Wwise 初始化", "Waiting for Wwise"));
                return;
            }
            Heading(L("Wwise 总线", "Wwise buses"));
            Range("Music", _audio.music, 0, 1, value => { _audio.music = value; ApplyBusVolumes(); AudioChanged(); });
            Range("SFX", _audio.sfx, 0, 1, value => { _audio.sfx = value; ApplyBusVolumes(); AudioChanged(); });
            Choice((L("添加音频    WAV / MP3 / OGG", "Add audio    WAV / MP3 / OGG"),
                () => BrowseMedia(new[] { ".wav", ".mp3", ".ogg" }, AddAudioFile), false));

            var track = _selectedTrack;
            if (track != null)
            {
                bool video = track == _videoTrack;
                var name = video ? L("视频背景音轨", "Background video audio") : Path.GetFileName(track.path);
                Heading(name.Length > 35 ? name.Substring(0, 32) + "…" : name);
                void Route(bool sfx)
                {
                    if (track.sfx == sfx) return;
                    track.voice?.Dispose();
                    track.voice = null;
                    track.sfx = sfx;
                    AudioChanged();
                    Redraw();
                }
                void Gain()
                {
                    if (track.voice != null) track.voice.Gain = track.muted ? 0 : track.gain;
                    AudioChanged();
                }
                Choice(("Music", () => Route(false), !track.sfx), ("SFX", () => Route(true), track.sfx),
                    (L("静音", "Mute"), () => { track.muted = !track.muted; Gain(); Redraw(); }, track.muted));
                Range(L("音量", "Volume"), track.gain, 0, 1, value => { track.gain = value; Gain(); });
                if (!video)
                {
                    bool playing = track.file != null && !track.paused;
                    void PlayPause()
                    {
                        if (track.file == null) track.file = new FileSamples(track.path, track.loop);
                        track.paused = playing;
                        if (track.voice != null) track.voice.Pause = track.paused;
                        Redraw();
                    }
                    void Remove()
                    {
                        track.Stop();
                        _audio.files.Remove(track);
                        _selectedTrack = _videoTrack ?? (_audio.files.Count > 0 ? _audio.files[0] : null);
                        AudioChanged();
                        Redraw();
                    }
                    Choice((playing ? L("暂停", "Pause") : L("播放", "Play"), PlayPause, playing),
                        (L("停止", "Stop"), () => { track.Stop(); Redraw(); }, false),
                        (L("循环", "Loop"), () => {
                            track.loop = !track.loop;
                            if (track.file != null) track.file.Loop = track.loop;
                            AudioChanged();
                            Redraw();
                        }, track.loop),
                        (L("移除", "Remove"), Remove, false));
                }
            }

            Heading(L("选择音频源", "Select a source"));
            void Select(AudioEntry t) { _selectedTrack = t; Redraw(); }
            if (_videoTrack != null)
                Choice((L("视频背景", "Background video"), () => Select(_videoTrack), track == _videoTrack));
            foreach (var entry in _audio.files)
            {
                var name = Path.GetFileName(entry.path);
                var label = (entry.sfx ? "SFX   " : "Music   ") + (name.Length > 28 ? name.Substring(0,25) + "…" : name);
                Choice((label, () => Select(entry), track == entry));
            }
            if (_audio.files.Count == 0 && _videoTrack == null)
                Heading(L("带音轨的视频背景会自动加入。", "Video audio appears here automatically."));
        }
    }
}
