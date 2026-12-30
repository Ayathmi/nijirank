using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace Nijirank.Features.Tracking
{
    // The room is single-use. Only Tick and Dispose invoke callbacks, on the caller's thread.
    // A member is a single avatar. No other data from the local stage is part of this protocol.
    public sealed class PerformanceRoom : IDisposable
    {
        public const int MaxMembers = 8;
        public const int MaxModelBytes = 96 * 1024 * 1024;
        public const int MaxValues = 4096;
        const int ChunkBytes = 64 * 1024;
        const int Magic = 0x31524A4E; // NJR1
        enum Message : byte { Heartbeat, Begin, Chunk, Pose, Leave }

        public event Action<int, string, byte[]> Arrived;
        public event Action<int, float[]> Motion;
        public event Action<int> Departed;
        public event Action<string> Closed;
        public bool Connected => _connected;
        public bool IsHost { get; private set; }
        public int Port { get; private set; }
        public int MemberCount
        {
            get
            {
                lock (_gate)
                {
                    int count = 0;
                    foreach (var member in _members)
                        if (member != null && member.Ready) count++;
                    return _connected ? count : 0;
                }
            }
        }

        sealed class Member
        {
            public readonly int Id;
            public readonly string Name;
            public readonly byte[] Model;
            public bool Ready;
            public int Received;
            public float[] Latest, Delivered;
            public long Revision, Shown;

            public Member(int id, string name, int length)
            {
                if (length < 32 || length > MaxModelBytes)
                    throw new InvalidDataException("Use an INP or INX file up to 96 MiB.");
                string ext = Path.GetExtension(name).ToLowerInvariant();
                if (name.Length > 200 || name.IndexOfAny(new[] { ':', '\\', '/', '<', '>', '\r', '\n', '\0' }) >= 0 ||
                    (ext != ".inp" && ext != ".inx"))
                    throw new InvalidDataException("Invalid INP/INX file name.");
                Id = id;
                Name = name;
                Model = new byte[length];
            }

            public void Complete()
            {
                if (Encoding.ASCII.GetString(Model, 0, 8) != "TRNSRTS\0")
                    throw new InvalidDataException("Invalid INP/INX header.");
                Ready = true;
            }

            public void Set(float[] values)
            {
                if (Latest == null) Latest = new float[values.Length];
                if (Latest.Length != values.Length) throw new InvalidDataException("Avatar parameter count changed.");
                Array.Copy(values, Latest, values.Length);
                Revision++;
            }

            public void Clear()
            {
                Array.Clear(Model, 0, Model.Length);
                if (Latest != null) Array.Clear(Latest, 0, Latest.Length);
                if (Delivered != null) Array.Clear(Delivered, 0, Delivered.Length);
            }
        }

        readonly object _gate = new();
        readonly Member[] _members = new Member[MaxMembers];
        readonly Member[] _visible = new Member[MaxMembers];
        readonly TcpClient[] _peers = new TcpClient[MaxMembers];
        TcpListener _listener;
        volatile bool _connected, _stopped;
        bool _started;
        int _local, _nextId;
        long _nextPose;
        string _code, _error;

        public static string NewCode()
        {
            using var rng = RandomNumberGenerator.Create();
            var data = new byte[4];
            rng.GetBytes(data);
            return (BitConverter.ToUInt32(data, 0) % 1000000).ToString("D6");
        }

        public void Host(int port, string code, string path) => Start(null, port, code, path);
        public void Join(string ipv4, int port, string code, string path) => Start(ipv4?.Trim() ?? "", port, code, path);

        void Start(string address, int port, string code, string path)
        {
            if (_started || _stopped) throw new InvalidOperationException("Room already started.");
            _started = true;
            IsHost = address == null;
            Port = port;
            _code = code?.Trim();
            Run(() =>
            {
                if (port < 1 || port > 65535) throw new ArgumentException("Invalid room port.");
                if (_code == null || _code.Length != 6 || !int.TryParse(_code,
                    System.Globalization.NumberStyles.None, null, out _)) throw new ArgumentException("Enter the six-digit room code.");
                Member own;
                using (var file = File.OpenRead(path))
                {
                    own = new Member(Interlocked.Increment(ref _nextId), Path.GetFileName(path), checked((int)file.Length));
                    Read(file, own.Model, 0, own.Model.Length);
                    own.Complete();
                }
                if (IsHost) Listen(own);
                else
                {
                    if (!IPAddress.TryParse(address, out var ip) || !Local(ip))
                        throw new ArgumentException("Enter the host's LAN IPv4 address.");
                    var peer = new TcpClient(AddressFamily.InterNetwork);
                    lock (_gate)
                    {
                        if (_stopped) { peer.Close(); return; }
                        _peers[0] = peer;
                    }
                    peer.Connect(ip, Port);
                    Serve(peer, 0, own);
                }
            }, error => Stop(error.Message));
        }

        static bool Local(IPAddress ip)
        {
            var bytes = ip.GetAddressBytes();
            return bytes.Length == 4 && (bytes[0] == 10 || bytes[0] == 127 ||
                (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31) ||
                (bytes[0] == 192 && bytes[1] == 168) || (bytes[0] == 169 && bytes[1] == 254));
        }

        static void Run(Action work, Action<Exception> failed)
        {
            new Thread(() =>
            {
                try { work(); }
                catch (Exception error) { failed(error); }
            }) { Name = "Nijirank room", IsBackground = true }.Start();
        }

        void Listen(Member own)
        {
            var listener = new TcpListener(IPAddress.Any, Port);
            lock (_gate)
            {
                if (_stopped) return;
                _listener = listener;
                listener.Start(MaxMembers);
                _members[0] = own;
                _connected = true;
            }
            while (!_stopped)
            {
                var peer = listener.AcceptTcpClient();
                if (!Local(((IPEndPoint)peer.Client.RemoteEndPoint).Address)) { peer.Close(); continue; }
                int slot;
                lock (_gate)
                {
                    slot = Array.IndexOf(_peers, null, 1);
                    if (_stopped || slot < 0) { peer.Close(); continue; }
                    _peers[slot] = peer;
                }
                Run(() => Serve(peer, slot, null), error => Disconnect(peer, slot, error));
            }
        }

        // Authenticate both endpoints before sending model bytes. A code is for trusted LAN use only.
        static byte[] Challenge()
        {
            using var rng = RandomNumberGenerator.Create();
            var nonce = new byte[32];
            rng.GetBytes(nonce);
            return nonce;
        }

        static byte[] Bytes(BinaryReader reader, int count)
        {
            var result = reader.ReadBytes(count);
            if (result.Length != count) throw new EndOfStreamException("Room connection closed.");
            return result;
        }

        void Serve(TcpClient peer, int slot, Member own)
        {
            peer.NoDelay = true;
            peer.SendTimeout = peer.ReceiveTimeout = 10000;
            var stream = peer.GetStream();
            var reader = new BinaryReader(stream);
            var writer = new BinaryWriter(stream);
            using (var mac = new HMACSHA256(Encoding.ASCII.GetBytes(_code)))
            {
                var nonce = Challenge();
                nonce[0] = IsHost ? (byte)1 : (byte)0;
                writer.Write(Magic);
                writer.Write(nonce);
                if (reader.ReadInt32() != Magic) throw new InvalidDataException("Incompatible room protocol.");
                var challenge = Bytes(reader, 32);
                if (challenge[0] == nonce[0]) throw new InvalidDataException("Incompatible room endpoint.");
                writer.Write(mac.ComputeHash(challenge));
                if (!mac.ComputeHash(nonce).AsSpan().SequenceEqual(Bytes(reader, 32)))
                    throw new InvalidDataException("Incorrect room code.");
            }
            if (IsHost)
            {
                writer.Write((byte)slot);
                var guest = Header(reader);
                Read(stream, guest.Model, 0, guest.Model.Length);
                guest.Complete();
                lock (_gate)
                {
                    if (_stopped) return;
                    _members[slot] = guest;
                }
            }
            else
            {
                int seat = reader.ReadByte();
                if (seat == 0 || seat >= MaxMembers) throw new InvalidDataException("Invalid room seat.");
                Header(writer, own);
                writer.Write(own.Model);
                lock (_gate)
                {
                    if (_stopped) return;
                    _local = seat;
                    _members[seat] = own;
                    _connected = true;
                }
            }
            Run(() => WriteLoop(writer, slot), error => Disconnect(peer, slot, error));
            ReadLoop(reader, slot);
        }

        static void Header(BinaryWriter writer, Member member)
        {
            byte[] name = Encoding.UTF8.GetBytes(member.Name);
            writer.Write((ushort)name.Length);
            writer.Write(name);
            writer.Write(member.Model.Length);
        }

        Member Header(BinaryReader reader)
        {
            int length = reader.ReadUInt16();
            if (length < 1 || length > 800) throw new InvalidDataException("Invalid model name.");
            return new Member(Interlocked.Increment(ref _nextId), Encoding.UTF8.GetString(Bytes(reader, length)), reader.ReadInt32());
        }

        void Read(Stream stream, byte[] bytes, int offset, int count)
        {
            while (count > 0)
            {
                if (_stopped) throw new OperationCanceledException();
                int n = stream.Read(bytes, offset, Math.Min(ChunkBytes, count));
                if (n <= 0) throw new EndOfStreamException("Room connection closed.");
                offset += n;
                count -= n;
            }
        }

        // A late joiner receives the current roster. Small chunks let previously loaded avatars
        // keep moving while another avatar loads. No per-peer backlog of motion packets is kept.
        void WriteLoop(BinaryWriter writer, int target)
        {
            var known = new int[MaxMembers];
            var sent = new int[MaxMembers];
            var revision = new long[MaxMembers];
            var payload = new byte[ChunkBytes];
            long nextHeartbeat = 0;
            while (!_stopped)
            {
                bool uploading = false;
                for (int i = 0; i < MaxMembers; ++i)
                {
                    if (IsHost ? i == target : i != _local) continue;
                    Member source;
                    lock (_gate) source = _members[i];
                    if (IsHost && known[i] != 0 && known[i] != source?.Id)
                    {
                        writer.Write((byte)Message.Leave);
                        writer.Write((byte)i);
                        known[i] = sent[i] = 0;
                        revision[i] = 0;
                    }
                    if (source == null) continue;
                    if (IsHost && known[i] == 0)
                    {
                        writer.Write((byte)Message.Begin);
                        writer.Write((byte)i);
                        Header(writer, source);
                        known[i] = source.Id;
                    }
                    if (IsHost && sent[i] < source.Model.Length)
                    {
                        int count = Math.Min(ChunkBytes, source.Model.Length - sent[i]);
                        lock (_gate)
                        {
                            if (source != _members[i]) continue;
                            Buffer.BlockCopy(source.Model, sent[i], payload, 0, count);
                        }
                        writer.Write((byte)Message.Chunk);
                        writer.Write((byte)i);
                        writer.Write(payload, 0, count);
                        Array.Clear(payload, 0, count);
                        sent[i] += count;
                        uploading = true;
                        if (sent[i] < source.Model.Length) continue;
                    }
                    int bytes;
                    lock (_gate)
                    {
                        if (source.Revision == revision[i] || source != _members[i]) continue;
                        revision[i] = source.Revision;
                        bytes = source.Latest.Length * sizeof(float);
                        Buffer.BlockCopy(source.Latest, 0, payload, 0, bytes);
                    }
                    writer.Write((byte)Message.Pose);
                    writer.Write((byte)i);
                    writer.Write((ushort)(bytes / sizeof(float)));
                    writer.Write(payload, 0, bytes);
                }
                if (Stopwatch.GetTimestamp() >= nextHeartbeat)
                {
                    writer.Write((byte)Message.Heartbeat);
                    nextHeartbeat = Stopwatch.GetTimestamp() + 2 * Stopwatch.Frequency;
                }
                if (!uploading) Thread.Sleep(8);
            }
        }

        void ReadLoop(BinaryReader reader, int source)
        {
            var payload = new byte[MaxValues * sizeof(float)];
            var values = new float[MaxMembers][];
            while (!_stopped)
            {
                var kind = (Message)reader.ReadByte();
                if (kind == Message.Heartbeat) continue;
                int i = reader.ReadByte();
                if (i >= MaxMembers || i == _local || (IsHost && (kind != Message.Pose || i != source)))
                    throw new InvalidDataException("Invalid room sender.");
                Member member;
                lock (_gate) member = _members[i];
                switch (kind)
                {
                    case Message.Begin when member == null:
                        var guest = Header(reader);
                        lock (_gate)
                        {
                            if (_stopped) return;
                            _members[i] = guest;
                        }
                        break;
                    case Message.Chunk when member != null && !member.Ready:
                        int n = Math.Min(ChunkBytes, member.Model.Length - member.Received);
                        Read(reader.BaseStream, member.Model, member.Received, n);
                        member.Received += n;
                        if (member.Received == member.Model.Length)
                        {
                            lock (_gate) member.Complete();
                        }
                        break;
                    case Message.Pose when member != null && member.Ready:
                        int count = reader.ReadUInt16();
                        if (count == 0 || count > MaxValues) throw new InvalidDataException("Invalid pose size.");
                        var frame = values[i] ??= new float[count];
                        if (count != frame.Length) throw new InvalidDataException("Invalid pose layout.");
                        Read(reader.BaseStream, payload, 0, count * sizeof(float));
                        Buffer.BlockCopy(payload, 0, frame, 0, count * sizeof(float));
                        foreach (float x in frame)
                            if (float.IsNaN(x) || float.IsInfinity(x)) throw new InvalidDataException("Invalid parameter.");
                        lock (_gate)
                        {
                            if (_members[i] != member) return;
                            member.Set(frame);
                        }
                        break;
                    case Message.Leave when member != null:
                        lock (_gate) Drop(i);
                        values[i] = null;
                        break;
                    default:
                        throw new InvalidDataException("Invalid room packet.");
                }
            }
        }

        public void Publish(float[] values)
        {
            if (!_connected || values == null || values.Length == 0) return;
            long now = Stopwatch.GetTimestamp();
            if (now < _nextPose) return;
            _nextPose = now + Stopwatch.Frequency / 30;
            if (values.Length > MaxValues) { Stop("Model exceeds 4096 pose values."); return; }
            foreach (var value in values)
                if (float.IsNaN(value) || float.IsInfinity(value)) return;
            lock (_gate) _members[_local]?.Set(values);
        }

        public void Tick()
        {
            string error;
            lock (_gate) { error = _error; _error = null; }
            for (int i = 0; i < MaxMembers; ++i)
            {
                Member before = _visible[i], current;
                float[] updated = null;
                lock (_gate)
                {
                    if (i == _local) continue;
                    current = _members[i];
                    if (current != null && !current.Ready) current = null;
                    _visible[i] = current;
                    if (current != null && current.Shown != current.Revision)
                    {
                        current.Shown = current.Revision;
                        updated = current.Delivered ??= new float[current.Latest.Length];
                        Array.Copy(current.Latest, updated, updated.Length);
                    }
                }
                if (before != current)
                {
                    if (before != null)
                    {
                        try { Departed?.Invoke(before.Id); }
                        finally { before.Clear(); }
                    }
                    if (current != null) Arrived?.Invoke(current.Id, current.Name, current.Model);
                }
                if (updated != null) Motion?.Invoke(current.Id, updated);
            }
            if (error != null) Closed?.Invoke(error);
        }

        // Caller holds the lock. Objects handed out to the main thread are cleared there,
        // after the receiver has cancelled decoding and removed the corresponding layer.
        void Drop(int slot)
        {
            var member = _members[slot];
            _members[slot] = null;
            if (member != _visible[slot]) member?.Clear();
        }

        void Disconnect(TcpClient peer, int slot, Exception error)
        {
            if (!IsHost) { Stop(error.Message); return; }
            lock (_gate)
            {
                if (_peers[slot] != peer) return;
                _peers[slot] = null;
                Drop(slot);
            }
            peer.Close();
        }

        void Stop(string error)
        {
            lock (_gate)
            {
                if (_stopped) return;
                _connected = false;
                _stopped = true;
                _error = error;
                _listener?.Stop();
                for (int i = 0; i < MaxMembers; ++i)
                {
                    _peers[i]?.Close();
                    _peers[i] = null;
                    Drop(i);
                }
            }
        }

        public void Dispose()
        {
            Stop(null);
            lock (_gate) _error = null;
            Tick();
            Arrived = null;
            Motion = null;
            Departed = null;
            Closed = null;
        }
    }
}
