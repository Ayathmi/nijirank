using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using UnityEngine;
using UnityEngine.Rendering;

namespace Nijirank.Features.Tracking
{
    // Local OBS Browser Source. The only routes are the transparent canvas and the next RGBA frame.
    // Nothing from the interactive canvas or the room transport is exposed here.
    internal sealed class BrowserOutput : IDisposable
    {
        const string Preference = "Nijirank.BrowserOutput.Path";
        const int MaxPixels = 3840 * 2160;
        const string Headers = "Cache-Control: no-store\r\nReferrer-Policy: no-referrer\r\n" +
            "X-Content-Type-Options: nosniff\r\nCross-Origin-Resource-Policy: same-origin\r\n";
        const string Html = @"<!doctype html>
<meta charset=utf-8><title>Nijirank</title>
<style>
html,body,canvas{margin:0;width:100%;height:100%;overflow:hidden;background:transparent}
canvas{display:block;object-fit:contain;transform:scaleY(-1)}
</style>
<canvas></canvas><script>
const canvas = document.querySelector('canvas'), ctx = canvas.getContext('2d');
const clear = () => ctx.clearRect(0,0,canvas.width,canvas.height);
async function update(){
    const stop = new AbortController();
    const alarm = setTimeout(() => { clear(); stop.abort(); }, 1500);
    let retry = 250;
    try {
        const response = await fetch('frame', {cache:'no-store', credentials:'omit', signal:stop.signal});
        if(response.status !== 200) { clear(); return; }
        const w = Number(response.headers.get('X-Width')), h = Number(response.headers.get('X-Height'));
        const rgba = new Uint8ClampedArray(await response.arrayBuffer());
        if(rgba.length !== w*h*4) { clear(); return; }
        if(canvas.width !== w || canvas.height !== h) { canvas.width = w; canvas.height = h; }
        ctx.putImageData(new ImageData(rgba,w,h),0,0);
        retry = 0;
    } catch { clear(); }
    finally { clearTimeout(alarm); setTimeout(update,retry); }
}
update();
</script>";

        static readonly byte[] Page = Encoding.UTF8.GetBytes(Html);
        static readonly byte[] PageHeader = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\n" + Headers +
            "Content-Security-Policy: default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; connect-src 'self'; frame-ancestors 'none'\r\n" +
            "Content-Type: text/html; charset=utf-8\r\nContent-Length: " + Page.Length + "\r\n\r\n");
        static readonly byte[] Empty = Encoding.ASCII.GetBytes("HTTP/1.1 204 No Content\r\n" + Headers + "\r\n");
        static readonly byte[] Missing = Encoding.ASCII.GetBytes("HTTP/1.1 404 Not Found\r\n" + Headers +
            "Content-Length: 0\r\nConnection: close\r\n\r\n");

        sealed class Frame
        {
            public readonly int Width, Height;
            public readonly byte[] Pixels, Header;
            public int Readers;

            public Frame(int width, int height)
            {
                Width = width;
                Height = height;
                Pixels = new byte[width * height * 4];
                Header = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\n" + Headers +
                    "Content-Type: application/octet-stream\r\nX-Width: " + width + "\r\nX-Height: " + height +
                    "\r\nContent-Length: " + Pixels.Length + "\r\n\r\n");
            }
        }

        readonly object _gate = new();
        readonly Frame[] _buffers = new Frame[2];
        readonly TcpClient[] _clients = new TcpClient[4];
        readonly Action<AsyncGPUReadbackRequest> _complete;
        readonly TcpListener _listener;
        readonly string _pageRequest, _frameRequest, _host;
        long _demandUntil, _next, _serial;
        int _inFlight;
        Frame _latest;
        volatile bool _disposed;
        public string Url { get; }

        // The renderer can skip its straight-alpha conversion when no viewer is connected.
        public bool Active
        {
            get
            {
                lock (_gate)
                {
                    if (_disposed) return false;
                    if (Stopwatch.GetTimestamp() < _demandUntil) return true;
                    if (_latest != null) ReleaseFrames();
                    return false;
                }
            }
        }

        public BrowserOutput()
        {
            string token = PlayerPrefs.GetString(Preference, "");
            if (!Guid.TryParseExact(token, "N", out _))
            {
                token = Guid.NewGuid().ToString("N");
                PlayerPrefs.SetString(Preference, token);
                PlayerPrefs.Save();
            }
            _complete = Complete;
            _listener = Bind();
            var authority = _listener.LocalEndpoint.ToString();
            string path = "/" + token + "/";
            Url = "http://" + authority + path;
            _host = "\r\nHost: " + authority + "\r\n";
            _pageRequest = "GET " + path + " HTTP/1.1\r\n";
            _frameRequest = "GET " + path + "frame HTTP/1.1\r\n";
            new Thread(Listen) { IsBackground = true, Name = "Nijirank OBS" }.Start();
        }

        static TcpListener Bind()
        {
            for (int port = 38506; ; ++port)
            {
                if (port == 38507) continue; // The default performance room port.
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

        public void Present(RenderTexture straight)
        {
            if (!Active || _inFlight >= 2 || !straight || (long)straight.width * straight.height > MaxPixels) return;
            long now = Stopwatch.GetTimestamp();
            if (now < _next) return;
            long interval = Stopwatch.Frequency / 30;
            _next = Math.Max(_next + interval, now + interval / 2);
            ++_inFlight;
            AsyncGPUReadback.Request(straight, 0, TextureFormat.RGBA32, _complete);
        }

        void Complete(AsyncGPUReadbackRequest request)
        {
            --_inFlight;
            if (_disposed || request.hasError || !Active) return;
            int w = request.width, h = request.height;
            var data = request.GetData<byte>();
            if (w < 1 || h < 1 || data.Length != w * h * 4) return;
            lock (_gate)
            {
                if (_disposed) return;
                for (int i = 0; i < _buffers.Length; ++i)
                {
                    Frame frame = _buffers[i];
                    if (frame != null && (frame == _latest || frame.Readers != 0)) continue;
                    if (frame == null || w != frame.Width || h != frame.Height) _buffers[i] = frame = new Frame(w, h);
                    data.CopyTo(frame.Pixels);
                    _latest = frame;
                    ++_serial;
                    Monitor.PulseAll(_gate);
                    break;
                }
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
                if (!_disposed) Dispose();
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
                var buffer = new byte[8192];
                while (!_disposed)
                {
                    var request = ReadRequest(stream, buffer);
                    if (request == null) return;
                    bool host = request.IndexOf(_host, StringComparison.OrdinalIgnoreCase) >= 0;
                    if (host && request.StartsWith(_pageRequest, StringComparison.Ordinal))
                    {
                        stream.Write(PageHeader, 0, PageHeader.Length);
                        stream.Write(Page, 0, Page.Length);
                    }
                    else if (host && request.StartsWith(_frameRequest, StringComparison.Ordinal)) SendFrame(stream);
                    else
                    {
                        stream.Write(Missing, 0, Missing.Length);
                        return;
                    }
                    if (request.IndexOf("\r\nConnection: close", StringComparison.OrdinalIgnoreCase) >= 0) return;
                }
            }
            catch (Exception e) when (e is IOException || e is SocketException || e is InvalidOperationException)
            {
                // OBS closes its connections when a source is unloaded or refreshed.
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

        static string ReadRequest(NetworkStream stream, byte[] buffer)
        {
            int n = 0;
            while (n < buffer.Length)
            {
                int count = stream.Read(buffer, n, buffer.Length - n);
                if (count == 0) return null;
                n += count;
                if (n >= 4 && buffer[n - 4] == 13 && buffer[n - 3] == 10 &&
                    buffer[n - 2] == 13 && buffer[n - 1] == 10)
                    return Encoding.ASCII.GetString(buffer, 0, n);
            }
            return null;
        }

        void SendFrame(NetworkStream stream)
        {
            Frame frame;
            lock (_gate)
            {
                _demandUntil = Stopwatch.GetTimestamp() + Stopwatch.Frequency;
                long start = _serial;
                if (!_disposed) Monitor.Wait(_gate, 500);
                if (_disposed) return;
                frame = start == _serial ? null : _latest;
                if (frame != null) ++frame.Readers;
            }
            if (frame == null)
            {
                stream.Write(Empty, 0, Empty.Length);
                return;
            }
            try
            {
                stream.Write(frame.Header, 0, frame.Header.Length);
                stream.Write(frame.Pixels, 0, frame.Pixels.Length);
            }
            finally { lock (_gate) --frame.Readers; }
        }

        void ReleaseFrames()
        {
            _latest = null;
            for (int i = 0; i < _buffers.Length; ++i)
            {
                var frame = _buffers[i];
                if (frame != null) Array.Clear(frame.Pixels, 0, frame.Pixels.Length);
                _buffers[i] = null;
            }
        }

        public void Dispose()
        {
            lock (_gate)
            {
                if (_disposed) return;
                _disposed = true;
                _listener.Stop();
                foreach (var client in _clients) client?.Close();
                ReleaseFrames();
                Monitor.PulseAll(_gate);
            }
        }
    }
}
