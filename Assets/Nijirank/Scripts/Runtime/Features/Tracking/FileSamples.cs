using System;
using System.IO;
using System.Threading;

namespace Nijirank.Features.Tracking
{
    // File I/O and decoding stay off the Wwise render thread. The writer owns
    // _write and the single reader owns _read, both measured in interleaved samples.
    sealed class FileSamples : IDisposable
    {
        const int Capacity = 131072;
        readonly float[] _ring = new float[Capacity];
        readonly string _path;
        volatile int _read, _write;
        volatile bool _stopping, _ended;
        public volatile bool Loop, Ready;
        public volatile string Error;
        public int Channels { get; private set; }
        public int Rate { get; private set; }
        public bool Drained => _ended && _read == _write;

        public FileSamples(string path, bool loop)
        {
            _path = path;
            Loop = loop;
            new Thread(Decode) { IsBackground = true, Name = "Nijirank audio decoder" }.Start();
        }

        public void Dispose() => _stopping = true;

        public int Read(float[] output, int frames)
        {
            int count = Math.Min(frames * Channels, (_write - _read) & (Capacity-1));
            int first = Math.Min(count, Capacity - _read);
            Array.Copy(_ring, _read, output, 0, first);
            if (first < count) Array.Copy(_ring, 0, output, first, count - first);
            _read = (_read + count) & (Capacity - 1);
            return count / Channels;
        }

        void Decode()
        {
            try
            {
                using var file = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read, 32768);
                switch (Path.GetExtension(_path).ToLowerInvariant())
                {
                    case ".mp3":
                        using (var mp3 = new NLayer.MpegFile(file))
                            Produce(mp3.Channels, mp3.SampleRate, mp3.ReadSamples, () => mp3.Position = 0);
                        break;
                    case ".ogg":
                        using (var ogg = new NVorbis.VorbisReader(file, false))
                            Produce(ogg.Channels, ogg.SampleRate, ogg.ReadSamples, () => ogg.SamplePosition = 0);
                        break;
                    case ".wav":
                        var wave = new WavePcm(file);
                        Produce(wave.Channels, wave.Rate, wave.Read, wave.Rewind);
                        break;
                    default: throw new InvalidDataException("WAV / MP3 / OGG Vorbis");
                }
            }
            catch (Exception error) { Error = error.Message; }
            finally { _ended = true; }
        }

        void Produce(int channels, int rate, Func<float[], int, int, int> read, Action rewind)
        {
            if (channels < 1 || channels > 2 || rate < 8000 || rate > 192000)
                throw new InvalidDataException("Use mono or stereo audio at 8–192 kHz.");
            Channels = channels;
            Rate = rate;
            bool first = true;
            while (!_stopping)
            {
                int free = (_read - _write - channels) & (Capacity - 1);
                if (free < 4096)
                {
                    Thread.Sleep(8);
                    continue;
                }
                int count = read(_ring, _write, Math.Min(4096, Capacity - _write));
                if (count == 0)
                {
                    if (first) throw new InvalidDataException("Empty audio stream.");
                    if (!Loop) break;
                    rewind();
                    first = true;
                    continue;
                }
                if (count % channels != 0) throw new InvalidDataException("Incomplete audio frame.");
                _write = (_write + count) & (Capacity - 1);
                Ready = true;
                first = false;
            }
        }

        sealed class WavePcm
        {
            readonly BinaryReader _reader;
            readonly long _start, _end;
            readonly int _bytes;
            readonly bool _float;
            readonly byte[] _scratch = new byte[4096*4];
            public readonly int Channels, Rate;

            public WavePcm(Stream file)
            {
                _reader = new BinaryReader(file);
                if (_reader.ReadUInt32() != 0x46464952 || file.Length < 44) throw new InvalidDataException("Invalid RIFF.");
                _reader.ReadUInt32();
                if (_reader.ReadUInt32() != 0x45564157) throw new InvalidDataException("Invalid WAVE.");
                while (file.Position + 8 <= file.Length)
                {
                    uint id = _reader.ReadUInt32(), size = _reader.ReadUInt32();
                    long end = file.Position + size;
                    if (end > file.Length) throw new InvalidDataException("Truncated WAV.");
                    if (id == 0x20746D66 && size >= 16) // fmt
                    {
                        int format = _reader.ReadUInt16();
                        Channels = _reader.ReadUInt16();
                        Rate = _reader.ReadInt32();
                        _reader.ReadUInt32();
                        int align = _reader.ReadUInt16(), bits = _reader.ReadUInt16();
                        if (format == 65534 && size >= 40)
                        {
                            file.Position += 8;
                            format = _reader.ReadUInt16();
                        }
                        _float = format == 3;
                        _bytes = bits / 8;
                        if ((_float ? bits != 32 : format != 1 || bits < 8 || bits > 32 || bits % 8 != 0)
                            || align != _bytes * Channels)
                            throw new InvalidDataException("Use PCM or 32-bit float WAV.");
                    }
                    else if (id == 0x61746164 && _bytes > 0) // data
                    {
                        _start = file.Position;
                        _end = end;
                        return;
                    }
                    file.Position = end + (size & 1);
                }
                throw new InvalidDataException("Missing WAV samples.");
            }

            public void Rewind() => _reader.BaseStream.Position = _start;

            public int Read(float[] data, int offset, int count)
            {
                count = (int)Math.Min(count, (_end - _reader.BaseStream.Position)/_bytes);
                if (_reader.Read(_scratch, 0, count*_bytes) != count*_bytes) throw new EndOfStreamException();
                for (int i=0, p=0; i<count; i++, p+=_bytes)
                    data[offset+i] = _bytes switch
                    {
                        1 => (_scratch[p]-128)/128f,
                        2 => BitConverter.ToInt16(_scratch,p)/32768f,
                        3 => ((_scratch[p]<<8) | (_scratch[p+1]<<16) | (_scratch[p+2]<<24))/2147483648f,
                        _ => _float ? BitConverter.ToSingle(_scratch,p) : BitConverter.ToInt32(_scratch,p)/2147483648f
                    };
                return count;
            }
        }
    }
}
