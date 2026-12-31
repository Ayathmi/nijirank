#if !UNITY_STANDALONE_WIN || UNITY_EDITOR
using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace Nijirank.Features.Tracking
{
    // A loopback-only, receive-only OBS source. One VP9 encoder serves every viewer.
    internal sealed class BrowserOutput : IDisposable
    {
        const string Headers = "Cache-Control: no-store\r\nReferrer-Policy: no-referrer\r\n" +
            "X-Content-Type-Options: nosniff\r\nCross-Origin-Resource-Policy: same-origin\r\nConnection: close\r\n";
        static readonly byte[] VideoHeader = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\n" + Headers +
            "Content-Type: application/x-nijirank-vp9\r\n\r\n");
        static readonly byte[] Missing = Encoding.ASCII.GetBytes("HTTP/1.1 404 Not Found\r\n" + Headers +
            "Content-Length: 0\r\n\r\n");

        sealed class Input
        {
            public int Width, Height;
            public byte[] Pixels;
        }

        sealed class Packet
        {
            public readonly MemoryStream Data = new();
            public bool Key;
            public int Readers;
            public long Sequence;
        }

        readonly object _gate = new();
        readonly Packet[] _history = new Packet[4];
        readonly TcpClient[] _clients = new TcpClient[4];
        readonly TcpListener _listener;
        readonly Thread _worker;
        readonly string _pageRequest, _videoRequest, _host;
        readonly byte[] _page, _pageHeader;
        long _serial;
        int _viewers, _session;
        bool _requestKey;
        Input _pending, _spare;
        volatile bool _disposed;
        volatile string _error;
        public string Url { get; }
        public string Error => _error;
        public bool Active => !_disposed && Volatile.Read(ref _viewers) != 0;

        public BrowserOutput(Guid token, byte[] page)
        {
            _page = page;
            _pageHeader = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\n" + Headers +
                "Content-Security-Policy: default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; connect-src 'self'; frame-ancestors 'none'\r\n" +
                "Content-Type: text/html; charset=utf-8\r\nContent-Length: " + page.Length + "\r\n\r\n");
            _listener = Bind();
            string authority = _listener.LocalEndpoint.ToString();
            string path = "/" + token.ToString("N") + "/";
            Url = "http://" + authority + path;
            _host = "\r\nHost: " + authority + "\r\n";
            _pageRequest = "GET " + path + " HTTP/1.1\r\n";
            _videoRequest = "GET " + path + "video HTTP/1.1\r\n";
            _worker = new Thread(Encode) { IsBackground = true, Name = "Nijirank VP9" };
            _worker.Start();
            new Thread(Listen) { IsBackground = true, Name = "Nijirank OBS" }.Start();
        }

        static TcpListener Bind()
        {
            for (int port = 38506; ; ++port)
            {
                if (port == 38507) continue;
                var listener = new TcpListener(IPAddress.Loopback, port);
                try
                {
                    listener.Start(4);
                    return listener;
                }
                catch (SocketException e) when (port < 38514 && e.SocketErrorCode == SocketError.AddressAlreadyInUse)
                {
                    listener.Stop();
                }
            }
        }

        // Only the latest *unencoded* input is needed. Dropping a VP9 reference frame
        // after it has been encoded would corrupt subsequent delta frames.
        public void Submit(ReadOnlySpan<byte> rgba, int width, int height)
        {
            if (width < 1 || height < 1 || (long)width * height > 1920 * 1080 || rgba.Length != width * height * 4) return;
            lock (_gate)
            {
                if (_disposed || _viewers == 0) return;
                _pending ??= _spare ?? new Input();
                _spare = null;
                if (_pending.Pixels?.Length != rgba.Length) _pending.Pixels = new byte[rgba.Length];
                _pending.Width = width;
                _pending.Height = height;
                rgba.CopyTo(_pending.Pixels);
                Monitor.PulseAll(_gate);
            }
        }

        void Encode()
        {
            try
            {
                using var encoder = new BrowserEncoder();
                int session = 0;
                while (true)
                {
                    Input input;
                    Packet packet;
                    bool key;
                    int slot;
                    lock (_gate)
                    {
                        while (!_disposed && _pending == null && session == _session) Monitor.Wait(_gate);
                        if (_disposed) return;
                        if (session != _session)
                        {
                            session = _session;
                            input = null;
                            packet = null;
                            slot = -1;
                            key = false;
                        }
                        else
                        {
                            input = _pending;
                            _pending = null;
                            key = _requestKey;
                            _requestKey = false;
                            slot = (int)((_serial + 1) % _history.Length);
                            packet = _history[slot];
                            _history[slot] = null;
                            if (packet == null || packet.Readers != 0) packet = new Packet();
                        }
                    }
                    if (input == null) { encoder.Dispose(); continue; }
                    packet.Key = encoder.Encode(input.Pixels, input.Width, input.Height, key, packet.Data);
                    lock (_gate)
                    {
                        if (_disposed) return;
                        if (_session != session) continue;
                        _spare = input;
                        packet.Sequence = ++_serial;
                        _history[slot] = packet;
                        Monitor.PulseAll(_gate);
                    }
                }
            }
            catch (Exception error)
            {
                _error = error.Message;
                Stop();
            }
        }

        void Listen()
        {
            try
            {
                while (!_disposed)
                {
                    var client = _listener.AcceptTcpClient();
                    lock (_gate)
                    {
                        int slot = Array.IndexOf(_clients, null);
                        if (_disposed || slot < 0) { client.Close(); continue; }
                        _clients[slot] = client;
                        ThreadPool.QueueUserWorkItem(Serve, client);
                    }
                }
            }
            catch (Exception e) when (e is SocketException || e is InvalidOperationException)
            {
                if (!_disposed) { _error = e.Message; Stop(); }
            }
        }

        void Serve(object state)
        {
            using var client = (TcpClient)state;
            try
            {
                client.NoDelay = true;
                client.SendTimeout = 1500;
                client.ReceiveTimeout = 3000;
                using var stream = client.GetStream();
                var request = ReadRequest(stream);
                if (request == null) return;
                bool host = request.IndexOf(_host, StringComparison.OrdinalIgnoreCase) >= 0;
                if (host && request.StartsWith(_pageRequest, StringComparison.Ordinal))
                {
                    stream.Write(_pageHeader, 0, _pageHeader.Length);
                    stream.Write(_page, 0, _page.Length);
                }
                else if (host && request.StartsWith(_videoRequest, StringComparison.Ordinal))
                    SendVideo(stream);
                else stream.Write(Missing, 0, Missing.Length);
            }
            catch (Exception e) when (e is IOException || e is SocketException || e is InvalidOperationException)
            {
                // OBS may close a stream at any time, including during a write.
            }
            finally
            {
                lock (_gate)
                {
                    int index = Array.IndexOf(_clients, client);
                    if (index >= 0) _clients[index] = null;
                }
            }
        }

        static string ReadRequest(NetworkStream stream)
        {
            var buffer = new byte[8192];
            int n = 0;
            while (n < buffer.Length)
            {
                int count = stream.Read(buffer, n, buffer.Length - n);
                if (count == 0) return null;
                n += count;
                if (n >= 4 && buffer[n-4] == 13 && buffer[n-3] == 10 && buffer[n-2] == 13 && buffer[n-1] == 10)
                    return Encoding.ASCII.GetString(buffer, 0, n);
            }
            return null;
        }

        void SendVideo(NetworkStream stream)
        {
            stream.Write(VideoHeader, 0, VideoHeader.Length);
            long next;
            bool waitingForKey = true;
            lock (_gate)
            {
                if (_disposed) return;
                ++_viewers;
                next = _serial + 1;
                _requestKey = true;
            }
            try
            {
                while (!_disposed)
                {
                    Packet packet;
                    lock (_gate)
                    {
                        long deadline = Stopwatch.GetTimestamp() + Stopwatch.Frequency * 3 / 2;
                        while (!_disposed && _serial < next)
                        {
                            long ticks = deadline - Stopwatch.GetTimestamp();
                            if (ticks <= 0) return;
                            Monitor.Wait(_gate, Math.Max(1, (int)(ticks * 1000 / Stopwatch.Frequency)));
                        }
                        if (_disposed) return;
                        packet = _history[(int)(next % _history.Length)];
                        if (packet == null || packet.Sequence != next)
                        {
                            // A slow connection must resume at a keyframe, never an arbitrary delta.
                            next = _serial + 1;
                            _requestKey = waitingForKey = true;
                            continue;
                        }
                        ++next;
                        if (waitingForKey && !packet.Key) continue;
                        waitingForKey = false;
                        ++packet.Readers;
                    }
                    try { stream.Write(packet.Data.GetBuffer(), 0, (int)packet.Data.Length); }
                    finally { lock (_gate) --packet.Readers; }
                }
            }
            finally
            {
                lock (_gate)
                {
                    if (--_viewers == 0)
                    {
                        ++_session;
                        _pending = _spare = null;
                        Array.Clear(_history, 0, _history.Length);
                        Monitor.PulseAll(_gate);
                    }
                }
            }
        }

        void Stop()
        {
            lock (_gate)
            {
                if (_disposed) return;
                _disposed = true;
                _listener.Stop();
                foreach (var client in _clients) client?.Close();
                _pending = _spare = null;
                Array.Clear(_history, 0, _history.Length);
                Monitor.PulseAll(_gate);
            }
        }

        public void Dispose()
        {
            Stop();
            _worker.Join();
        }
    }
}
#endif
