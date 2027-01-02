using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace Nijirank.Features.Tracking
{
    // The room is single-use. Only Tick and Dispose invoke callbacks, on the caller's thread.
    // Each connection owns one seat and a bounded set of independently published actors.
    public sealed class PerformanceRoom : IDisposable
    {
        public const int MaxMembers = 8;
        public const int MaxModelBytes = 96 * 1024 * 1024;
        public const int MaxValues = 4096;
        const int ChunkBytes = 64 * 1024;
        public const int MaxActorsPerMember = 8;
        const int MaxActors = MaxMembers * MaxActorsPerMember;
        const int MaxMemberBytes = 256 * 1024 * 1024;
        enum Message : byte { Heartbeat, Begin, Chunk, Pose, Leave, Roster }

        public event Action<int, string, byte[]> Arrived;
        public event Action<int, float[]> Motion;
        public event Action<int> Departed;
        public event Action<string> Closed;
        public event Action<int, string> ShareFailed;
        public bool Connected => _connected;
        public bool IsHost { get; private set; }
        public int Port { get; private set; }
        public int MemberCount => _connected ? _memberCount : 0;

        static int Seat(int actor) => actor / MaxActorsPerMember;

        static void CheckLength(long length)
        {
            if (length < 32 || length > MaxModelBytes)
                throw new InvalidDataException("Use an INP or INX file up to 96 MiB.");
        }

        sealed class Actor
        {
            public readonly int Id;
            public readonly string Name;
            public readonly byte[] Model;
            public bool Ready;
            public int Received;
            public long NextPose;
            public float[] Latest, Delivered;
            public long Revision, Shown;

            public Actor(int id, string name, int length)
            {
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
        readonly Actor[] _actors = new Actor[MaxActors];
        readonly Actor[] _visible = new Actor[MaxActors];
        readonly TcpClient[] _peers = new TcpClient[MaxMembers];
        readonly bool[] _admitted = new bool[MaxMembers];
        readonly int[] _requests = new int[MaxActorsPerMember];
        readonly string[] _shareErrors = new string[MaxActorsPerMember];
        TcpListener _listener;
        volatile bool _connected, _stopped;
        volatile int _memberCount;
        bool _started;
        int _local, _nextId;
        string _code, _error;

        public static string NewCode() => RoomTls.GenerateCode();
        public void Host(int port, string code) => Start(null, port, code);
        public void Join(string ipv4, int port, string code) => Start(ipv4?.Trim() ?? "", port, code);

        void Start(string address, int port, string code)
        {
            if (_started || _stopped) throw new InvalidOperationException("Room already started.");
            _started = true;
            IsHost = address == null;
            Port = port;
            _code = code?.Trim();
            Run(() =>
            {
                if (port < 1 || port > 65535) throw new ArgumentException("Invalid room port.");
                if (!RoomTls.Valid(_code)) throw new ArgumentException("Invalid room code.");
                if (IsHost) Listen();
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
                    Serve(peer, 0);
                }
            }, error => Stop(error.Message));
        }

        // Reserve memory under the lock so parallel uploads cannot exceed a seat's budget.
        Actor Reserve(int index, string name, long length)
        {
            CheckLength(length);
            long total = length;
            int start = Seat(index) * MaxActorsPerMember;
            for (int i = start; i < start + MaxActorsPerMember; i++) total += _actors[i]?.Model.Length ?? 0;
            if (total > MaxMemberBytes) throw new InvalidDataException("Shared models exceed 256 MiB per member.");
            return _actors[index] = new Actor(++_nextId, name, (int)length);
        }

        // Local readiness only. Each peer still needs to receive and decode this actor.
        internal bool IsShareReady(int slot)
        {
            lock (_gate)
                return _connected && (uint)slot < MaxActorsPerMember &&
                    _actors[_local * MaxActorsPerMember + slot]?.Ready == true;
        }

        // A null path revokes a share, including any upload still loading from disk.
        public void Share(int slot, string path)
        {
            if ((uint)slot >= MaxActorsPerMember) throw new ArgumentOutOfRangeException(nameof(slot));
            int index, request;
            lock (_gate)
            {
                if (!_connected) return;
                request = ++_requests[slot];
                _shareErrors[slot] = null;
                index = _local * MaxActorsPerMember + slot;
                Drop(index);
                if (path == null) return;
            }
            Run(() =>
            {
                using var file = File.OpenRead(path);
                Actor actor;
                lock (_gate)
                {
                    if (_stopped || request != _requests[slot]) return;
                    actor = Reserve(index, Path.GetFileName(path), file.Length);
                }
                var buffer = new byte[ChunkBytes];
                try
                {
                    while (!actor.Ready && !_stopped)
                        if (!ReadChunk(file, buffer, actor, index)) return;
                }
                finally { Array.Clear(buffer, 0, buffer.Length); }
            }, error =>
            {
                lock (_gate)
                {
                    if (_stopped || request != _requests[slot]) return;
                    Drop(index);
                    _shareErrors[slot] = error.Message;
                }
            });
        }

        internal static bool Local(IPAddress ip)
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

        void Listen()
        {
            var listener = new TcpListener(IPAddress.Any, Port);
            lock (_gate)
            {
                if (_stopped) return;
                _listener = listener;
                listener.Start(MaxMembers);
                _memberCount = 1;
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
                Run(() => Serve(peer, slot), error => Disconnect(peer, slot, error));
            }
        }

        void Serve(TcpClient peer, int slot)
        {
            peer.NoDelay = true;
            peer.SendTimeout = peer.ReceiveTimeout = 10000;
            // All application data, including seats, filenames, model bytes and poses, uses TLS.
            using var stream = RoomTls.Connect(peer.GetStream(), IsHost, _code);
            var reader = new BinaryReader(stream);
            var writer = new BinaryWriter(new BufferedStream(stream, 16384));
            if (IsHost)
            {
                writer.Write((byte)slot);
                writer.Flush();
                lock (_gate)
                {
                    if (_stopped || _peers[slot] != peer) return;
                    _admitted[slot] = true;
                    _memberCount++;
                }
            }
            else
            {
                int seat = reader.ReadByte();
                if (seat == 0 || seat >= MaxMembers) throw new InvalidDataException("Invalid room seat.");
                lock (_gate)
                {
                    if (_stopped) return;
                    _local = seat;
                    _connected = true;
                }
            }
            Run(() => WriteLoop(writer, slot, peer), error => Disconnect(peer, slot, error));
            ReadLoop(reader, slot, peer);
        }

        static void Header(BinaryWriter writer, Actor actor)
        {
            byte[] name = Encoding.UTF8.GetBytes(actor.Name);
            writer.Write((ushort)name.Length);
            writer.Write(name);
            writer.Write(actor.Model.Length);
        }

        bool ReadChunk(Stream stream, byte[] buffer, Actor actor, int index)
        {
            int count = Math.Min(ChunkBytes, actor.Model.Length - actor.Received);
            Read(stream, buffer, 0, count);
            lock (_gate)
            {
                if (actor != _actors[index]) return false;
                Buffer.BlockCopy(buffer, 0, actor.Model, actor.Received, count);
                actor.Received += count;
                if (actor.Received == actor.Model.Length) actor.Complete();
                return true;
            }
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
        void WriteLoop(BinaryWriter writer, int target, TcpClient peer)
        {
            var snapshot = new Actor[MaxActors];
            var known = new int[MaxActors];
            var sent = new int[MaxActors];
            var revision = new long[MaxActors];
            var payload = new byte[ChunkBytes];
            int roster = 0;
            long nextHeartbeat = 0;
            while (!_stopped)
            {
                bool uploading = false;
                int countNow;
                lock (_gate)
                {
                    if (_peers[target] != peer) return;
                    countNow = _memberCount;
                    for (int i = 0; i < MaxActors; ++i)
                    {
                        if (IsHost ? Seat(i) == target : Seat(i) != _local) continue;
                        snapshot[i] = _actors[i]?.Ready == true ? _actors[i] : null;
                    }
                }
                if (IsHost && countNow != roster)
                {
                    writer.Write((byte)Message.Roster);
                    writer.Write((byte)countNow);
                    roster = countNow;
                }
                // Release old reservations before sending any replacement from the same seat.
                for (int i = 0; i < MaxActors; ++i)
                {
                    if (known[i] == 0 || known[i] == snapshot[i]?.Id) continue;
                    writer.Write((byte)Message.Leave);
                    writer.Write((byte)i);
                    known[i] = sent[i] = 0;
                    revision[i] = 0;
                }
                for (int i = 0; i < MaxActors; ++i)
                {
                    Actor source = snapshot[i];
                    if (source == null) continue;
                    if (known[i] == 0)
                    {
                        writer.Write((byte)Message.Begin);
                        writer.Write((byte)i);
                        Header(writer, source);
                        known[i] = source.Id;
                    }
                    if (sent[i] < source.Model.Length)
                    {
                        int count = Math.Min(ChunkBytes, source.Model.Length - sent[i]);
                        lock (_gate)
                        {
                            if (source != _actors[i]) continue;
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
                        if (source.Revision == revision[i] || source != _actors[i]) continue;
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
                writer.Flush();
                if (!uploading) Thread.Sleep(8);
            }
        }

        void ReadLoop(BinaryReader reader, int source, TcpClient peer)
        {
            var payload = new byte[ChunkBytes];
            var values = new float[MaxActors][];
            while (!_stopped)
            {
                var kind = (Message)reader.ReadByte();
                if (kind == Message.Heartbeat) continue;
                int i = reader.ReadByte();
                if (!IsHost && kind == Message.Roster && i >= 1 && i <= MaxMembers)
                {
                    _memberCount = i;
                    continue;
                }
                if (i >= MaxActors || Seat(i) == _local || (IsHost && Seat(i) != source))
                    throw new InvalidDataException("Invalid room sender.");
                Actor actor;
                lock (_gate)
                {
                    if (_peers[source] != peer) return;
                    actor = _actors[i];
                }
                switch (kind)
                {
                    case Message.Begin when actor == null:
                        int length = reader.ReadUInt16();
                        if (length < 1 || length > 800) throw new InvalidDataException("Invalid model name.");
                        Read(reader.BaseStream, payload, 0, length);
                        string name = Encoding.UTF8.GetString(payload, 0, length);
                        int size = reader.ReadInt32();
                        lock (_gate)
                        {
                            if (_peers[source] != peer) return;
                            Reserve(i, name, size);
                        }
                        break;
                    case Message.Chunk when actor != null && !actor.Ready:
                        if (!ReadChunk(reader.BaseStream, payload, actor, i)) return;
                        Array.Clear(payload, 0, payload.Length);
                        break;
                    case Message.Pose when actor != null && actor.Ready:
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
                            if (_actors[i] != actor) return;
                            actor.Set(frame);
                        }
                        break;
                    case Message.Leave when actor != null:
                        lock (_gate)
                        {
                            if (_actors[i] != actor) return;
                            Drop(i);
                        }
                        values[i] = null;
                        break;
                    default:
                        throw new InvalidDataException("Invalid room packet.");
                }
            }
        }

        public void Publish(int slot, float[] values)
        {
            if (!_connected || (uint)slot >= MaxActorsPerMember || values == null || values.Length == 0) return;
            int index = _local * MaxActorsPerMember + slot;
            long now = Stopwatch.GetTimestamp();
            lock (_gate)
            {
                var actor = _actors[index];
                if (actor == null || !actor.Ready || now < actor.NextPose) return;
                actor.NextPose = now + Stopwatch.Frequency / 30;
                if (values.Length > MaxValues)
                {
                    Drop(index);
                    _shareErrors[slot] = "Model exceeds 4096 pose values.";
                    return;
                }
                foreach (var value in values)
                    if (float.IsNaN(value) || float.IsInfinity(value)) return;
                actor.Set(values);
            }
        }

        public void Tick()
        {
            string error;
            lock (_gate) { error = _error; _error = null; }
            for (int slot = 0; slot < MaxActorsPerMember; ++slot)
            {
                string message;
                lock (_gate) { message = _shareErrors[slot]; _shareErrors[slot] = null; }
                if (message != null) ShareFailed?.Invoke(slot, message);
            }
            for (int i = 0; i < MaxActors; ++i)
            {
                Actor before = _visible[i], current;
                float[] updated = null;
                lock (_gate)
                {
                    if (Seat(i) == _local) continue;
                    current = _actors[i];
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
            var member = _actors[slot];
            _actors[slot] = null;
            if (member != _visible[slot]) member?.Clear();
        }

        void Disconnect(TcpClient peer, int slot, Exception error)
        {
            if (!IsHost) { Stop(error.Message); return; }
            lock (_gate)
            {
                if (_peers[slot] != peer) return;
                _peers[slot] = null;
                if (_admitted[slot]) { _memberCount--; _admitted[slot] = false; }
                for (int i = 0; i < MaxActorsPerMember; i++) Drop(slot * MaxActorsPerMember + i);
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
                _code = null;
                _listener?.Stop();
                for (int i = 0; i < MaxMembers; ++i)
                {
                    _peers[i]?.Close();
                    _peers[i] = null;
                }
                for (int i = 0; i < MaxActors; ++i) Drop(i);
                Array.Clear(_shareErrors, 0, _shareErrors.Length);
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
            ShareFailed = null;
            Closed = null;
        }
    }
}
