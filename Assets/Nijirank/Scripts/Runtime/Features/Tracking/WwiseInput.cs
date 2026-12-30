using System;
using UnityEngine;
using UnityEngine.Experimental.Audio;

namespace Nijirank.Features.Tracking
{
    [Serializable]
    sealed class AudioEntry
    {
        public string path;
        public bool sfx, loop, muted;
        public float gain = 1;
        [NonSerialized] public FileSamples file;
        [NonSerialized] public WwiseInput voice;
        [NonSerialized] public bool paused;

        public void Stop()
        {
            voice?.Dispose();
            voice = null;
            file?.Dispose();
            file = null;
            paused = false;
        }
    }

    // The VideoPlayer owns the provider. Stop its reader before detaching the
    // video, and only use the native consume function on Wwise's mixer thread.
    sealed class WwiseInput : IDisposable
    {
        readonly object _gate = new object();
        readonly AudioSampleProvider.ConsumeSampleFramesNativeFunction _consume;
        readonly uint _providerId, _rate;
        readonly FileSamples _file;
        readonly int _channels;
        readonly float[] _interleaved;
        bool _retired;
        int _frames;
        float _gain;
        public volatile float Gain;
        public volatile bool Pause;
        public uint PlayingId { get; private set; }
        public long FramesRead { get; private set; }

        public WwiseInput(GameObject emitter, AudioEntry track, AudioSampleProvider video = null)
        {
            _file = track.file;
            if (video != null)
            {
                _consume = AudioSampleProvider.consumeSampleFramesNativeFunction;
                _providerId = video.id;
                _rate = video.sampleRate;
                _channels = video.channelCount;
            }
            else
            {
                _rate = (uint)_file.Rate;
                _channels = _file.Channels;
            }
            if (_channels < 1 || _channels > 8 || _rate == 0) throw new InvalidOperationException("Invalid audio format.");
            _interleaved = new float[8192 * _channels];
            Gain = track.muted ? 0 : track.gain;
            Pause = track.paused;
            PlayingId = AkAudioInputManager.PostAudioInputEvent(
                track.sfx ? "Play_Input_SFX" : "Play_Input_Music", emitter, Samples, Format);
            if (PlayingId == AkUnitySoundEngine.AK_INVALID_PLAYING_ID)
                throw new InvalidOperationException("Wwise Audio Input");
        }

        void Format(uint id, AkAudioFormat format)
        {
            using var config = new AkChannelConfig();
            config.SetStandard(AkUnitySoundEngine.AK_SPEAKER_SETUP_STEREO);
            format.SetAll(_rate, config, 32, 8, AkUnitySoundEngine.AK_FLOAT, AkUnitySoundEngine.AK_NONINTERLEAVED);
        }

        unsafe bool Samples(uint id, uint channel, float[] output)
        {
            lock (_gate)
            {
                if (_retired || output.Length * _channels > _interleaved.Length)
                {
                    Array.Clear(output, 0, output.Length);
                    return false;
                }
                // The Audio Input plug-in requests left then right for each buffer.
                if (channel == 0)
                {
                    _gain = Gain;
                    if (Pause) _frames = 0;
                    else if (_file != null) _frames = _file.Read(_interleaved, output.Length);
                    else
                    {
                        fixed (float* target = _interleaved)
                            _frames = (int)_consume(_providerId, (IntPtr)target, (uint)output.Length);
                    }
                    FramesRead += _frames;
                }
                int side = _channels == 1 ? 0 : (int)channel;
                for (int i=0, p=0; i<_frames; i++, p+=_channels)
                {
                    float value = _interleaved[p + side];
                    // Preserve dialogue and surround content on multi-channel
                    // videos. The LFE channel is excluded from stereo playback.
                    if (_channels >= 5)
                    {
                        value += .7071f * _interleaved[p+2];
                        value += .7071f * _interleaved[p+(_channels == 5 ? 3 : 4)+side];
                        if (_channels == 8) value += .5f * _interleaved[p+6+side];
                    }
                    else if (_channels == 3) value += .7071f * _interleaved[p+2];
                    else if (_channels == 4) value += .7071f * _interleaved[p+2+side];
                    output[i] = value * _gain;
                }
                Array.Clear(output, _frames, output.Length - _frames);
                return true;
            }
        }

        public void Dispose()
        {
            lock (_gate) _retired = true;
            if (PlayingId != 0 && AkUnitySoundEngine.IsInitialized())
                AkUnitySoundEngine.ExecuteActionOnPlayingID(AkActionOnEventType.AkActionOnEventType_Stop, PlayingId);
            PlayingId = 0;
        }
    }
}
