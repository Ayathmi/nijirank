using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;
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

        [Serializable]
        sealed class AudioEntry
        {
            public string path;
            public bool sfx, loop, muted;
            public float gain = 1;
            [NonSerialized] public AudioSource source;
            [NonSerialized] public UnityWebRequest loading;
            [NonSerialized] public bool paused;

            public bool Active => loading != null || source;

            public void StopFile()
            {
                if (loading != null)
                {
                    if (!loading.isDone) loading.Abort();
                    else if (loading.result == UnityWebRequest.Result.Success)
                        Destroy(DownloadHandlerAudioClip.GetContent(loading));
                    loading.Dispose();
                    loading = null;
                }
                if (source)
                {
                    source.Stop();
                    var clip = source.clip;
                    source.clip = null;
                    Destroy(clip);
                    Destroy(source);
                    source = null;
                }
                paused = false;
            }
        }

        const string AudioKey = "Nijirank.Audio.v1";
        AudioMix _audio;
        VideoPlayer _audioPlayer;
        AudioEntry _videoTrack, _selectedTrack;
        float _saveAudioAt;
        bool _saveAudio;

        void StartAudio()
        {
            _audio = new AudioMix();
            if (CliPreferences.HasKey(AudioKey)) JsonUtility.FromJsonOverwrite(CliPreferences.GetString(AudioKey), _audio);
            if (_audio.files.Count > 0) _selectedTrack = _audio.files[0];
        }

        void ApplyVolume(AudioEntry track)
        {
            if (track == null || !track.source) return;
            track.source.volume = track.gain * (track.sfx ? _audio.sfx : _audio.music);
            track.source.mute = track.muted;
        }

        void ApplyBusVolumes()
        {
            foreach (var file in _audio.files) ApplyVolume(file);
            ApplyVolume(_videoTrack);
            AudioChanged();
        }

        void AudioChanged()
        {
            _saveAudio = true;
            _saveAudioAt = Time.unscaledTime + .4f;
        }

        void SaveAudio()
        {
            CliPreferences.SetString(AudioKey, JsonUtility.ToJson(_audio));
            CliPreferences.Save();
            _saveAudio = false;
        }

        void StopAudio()
        {
            if (_audio == null) return;
            BindVideoAudio(null);
            foreach (var track in _audio.files) track.StopFile();
            if (_saveAudio) SaveAudio();
            _audio = null;
        }

        static AudioSource AddSource(GameObject owner)
        {
            var source = owner.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 0;
            return source;
        }

        void BindVideoAudio(VideoPlayer player)
        {
            if (_audioPlayer) _audioPlayer.prepareCompleted -= VideoAudioReady;
            if (_videoTrack != null) _videoTrack.source = null;
            if (_selectedTrack == _videoTrack) _selectedTrack = null;
            _videoTrack = null;
            _audioPlayer = player;
            if (!player) return;
            // The player owns the source and keeps its audio in sync through seeks and loops.
            player.audioOutputMode = VideoAudioOutputMode.AudioSource;
            player.controlledAudioTrackCount = 1;
            player.EnableAudioTrack(0, true);
            player.SetTargetAudioSource(0, AddSource(player.gameObject));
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
            _videoTrack = _audio.videos.Find(t => t.path == player.url);
            if (_videoTrack == null)
            {
                _videoTrack = new AudioEntry { path = player.url };
                _audio.videos.Add(_videoTrack);
                AudioChanged();
            }
            _videoTrack.source = player.GetTargetAudioSource(0);
            ApplyVolume(_videoTrack);
            if (_selectedTrack == null) _selectedTrack = _videoTrack;
            if (_page == Page.Audio) Redraw();
        }

        void BrowseAudio() => BrowseMedia(new[] { ".wav", ".mp3", ".ogg" }, AddAudioFile);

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
            if (!track.Active) LoadAudioFile(track);
        }

        void LoadAudioFile(AudioEntry track)
        {
            try
            {
                var type = Path.GetExtension(track.path).ToLowerInvariant() switch
                {
                    ".wav" => AudioType.WAV,
                    ".mp3" => AudioType.MPEG,
                    ".ogg" => AudioType.OGGVORBIS,
                    _ => throw new InvalidDataException()
                };
                var url = new Uri(track.path, UriKind.Absolute);
                if (!url.IsFile || !File.Exists(track.path)) throw new FileNotFoundException();
                track.loading = UnityWebRequestMultimedia.GetAudioClip(url.AbsoluteUri, type);
                ((DownloadHandlerAudioClip)track.loading.downloadHandler).streamAudio = true;
                track.loading.SendWebRequest();
            }
            catch (Exception) { AudioFileError(track); }
        }

        void AudioFileError(AudioEntry track)
        {
            track.StopFile();
            Toast(L("audio.CannotLoadAudio") + Path.GetFileName(track.path), 5);
        }

        void TickAudio()
        {
            if (_saveAudio && Time.unscaledTime >= _saveAudioAt) SaveAudio();
            bool changed = false;
            foreach (var track in _audio.files)
            {
                if (track.loading != null)
                {
                    if (!track.loading.isDone) continue;
                    using var request = track.loading;
                    track.loading = null;
                    if (request.result != UnityWebRequest.Result.Success)
                    {
                        AudioFileError(track);
                        changed = true;
                        continue;
                    }
                    var clip = DownloadHandlerAudioClip.GetContent(request);
                    if (!clip || clip.loadState == AudioDataLoadState.Failed)
                    {
                        Destroy(clip);
                        AudioFileError(track);
                        changed = true;
                        continue;
                    }
                    track.source = AddSource(gameObject);
                    track.source.clip = clip;
                    track.source.loop = track.loop;
                    ApplyVolume(track);
                    track.source.Play();
                    if (track.paused) track.source.Pause();
                }
                else if (track.source && !track.paused && !track.source.isPlaying
                    && track.source.clip.loadState != AudioDataLoadState.Loading)
                {
                    if (track.source.clip.loadState == AudioDataLoadState.Failed) AudioFileError(track);
                    else track.StopFile();
                    changed = true;
                }
            }
            if (changed && _page == Page.Audio) Redraw();
        }

        void ShowAudio(RectTransform body)
        {
            StartRows(body);
            Heading(L("audio.GroupVolume"));
            Range(L("audio.Music"), _audio.music, 0, 1, value => { _audio.music = value; ApplyBusVolumes(); });
            Range(L("audio.SFX"), _audio.sfx, 0, 1, value => { _audio.sfx = value; ApplyBusVolumes(); });
            Choice((L("audio.AddAudio"), BrowseAudio, false));

            var track = _selectedTrack;
            if (track != null)
            {
                bool video = track == _videoTrack;
                var name = video ? L("audio.BackgroundVideoAudio") : Path.GetFileName(track.path);
                Heading(name.Length > 35 ? name.Substring(0, 32) + "…" : name);
                void Gain()
                {
                    ApplyVolume(track);
                    AudioChanged();
                }
                void Route(bool sfx)
                {
                    if (track.sfx == sfx) return;
                    track.sfx = sfx;
                    Gain();
                    Redraw();
                }
                Choice((L("audio.Music"), () => Route(false), !track.sfx), (L("audio.SFX"), () => Route(true), track.sfx),
                    (L("audio.Mute"), () => { track.muted = !track.muted; Gain(); Redraw(); }, track.muted));
                Range(L("audio.Volume"), track.gain, 0, 1, value => { track.gain = value; Gain(); });
                if (!video)
                {
                    bool playing = track.Active && !track.paused;
                    void PlayPause()
                    {
                        if (!track.Active) LoadAudioFile(track);
                        else
                        {
                            track.paused = !track.paused;
                            if (track.source)
                            {
                                if (track.paused) track.source.Pause();
                                else track.source.UnPause();
                            }
                        }
                        Redraw();
                    }
                    void Remove()
                    {
                        track.StopFile();
                        _audio.files.Remove(track);
                        _selectedTrack = _videoTrack ?? (_audio.files.Count > 0 ? _audio.files[0] : null);
                        AudioChanged();
                        Redraw();
                    }
                    Choice((playing ? L("common.Pause") : L("common.Play"), PlayPause, playing),
                        (L("common.Stop"), () => { track.StopFile(); Redraw(); }, false),
                        (L("common.Loop"), () => {
                            track.loop = !track.loop;
                            if (track.source) track.source.loop = track.loop;
                            AudioChanged();
                            Redraw();
                        }, track.loop),
                        (L("common.Remove"), Remove, false));
                }
            }

            if (_audio.files.Count == 0 && _videoTrack == null) return;
            Heading(L("audio.SelectASource"));
            void Select(AudioEntry t) { _selectedTrack = t; Redraw(); }
            if (_videoTrack != null)
                Choice((L("audio.BackgroundVideo"), () => Select(_videoTrack), track == _videoTrack));
            foreach (var entry in _audio.files)
            {
                var name = Path.GetFileName(entry.path);
                var label = L(entry.sfx ? "audio.SFX" : "audio.Music") + "   " + (name.Length > 28 ? name.Substring(0,25) + "…" : name);
                Choice((label, () => Select(entry), track == entry));
            }
        }
    }
}
