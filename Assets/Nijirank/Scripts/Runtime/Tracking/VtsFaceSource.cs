using System;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace Nijirank.Tracking
{
    /// <summary>
    /// VTube Studio iOS third-party client. Call TryReadLatest once per Update,
    /// including while waiting for the first data packet, to renew the five-second lease.
    /// </summary>
    public sealed class VtsFaceSource : IFaceSource
    {
        public const int DefaultDevicePort = 21412;
        public const int DefaultLocalPort = 11125;

        readonly IPEndPoint _device;
        readonly int _localPort;
        readonly byte[] _request;
        readonly byte[] _buffer = new byte[65535];
        readonly FaceFrame _sample = new FaceFrame();
        EndPoint _sender;
        Socket _socket;
        long _nextRequest;
        long _lastTimestamp;
        bool _disposed;

        public int ReceivedPackets { get; private set; }
        public int InvalidPackets { get; private set; }
        public string LocalAddress { get; private set; }

        public VtsFaceSource(string deviceAddress, int devicePort = DefaultDevicePort, int localPort = DefaultLocalPort)
        {
            if (deviceAddress?.StartsWith("[") == true && deviceAddress.EndsWith("]"))
                deviceAddress = deviceAddress.Substring(1, deviceAddress.Length - 2);
            if (!IPAddress.TryParse(deviceAddress, out var address) ||
                (address.AddressFamily == AddressFamily.InterNetwork
                    ? address.ToString() != deviceAddress || address.GetAddressBytes()[0] is 0 or >= 224
                    : address.Equals(IPAddress.IPv6Any) || address.IsIPv6Multicast || address.IsIPv4MappedToIPv6))
                throw new ArgumentException("Enter an IPv4 or IPv6 address.", nameof(deviceAddress));
            if (devicePort < 1 || devicePort > 65535) throw new ArgumentOutOfRangeException(nameof(devicePort));
            if (localPort < 1 || localPort > 65535) throw new ArgumentOutOfRangeException(nameof(localPort));
            _device = new IPEndPoint(address, devicePort);
            _sender = new IPEndPoint(address.AddressFamily == AddressFamily.InterNetwork
                ? IPAddress.Any : IPAddress.IPv6Any, 0);
            _localPort = localPort;
            _request = Encoding.UTF8.GetBytes(
                "{\"messageType\":\"iOSTrackingDataRequest\",\"time\":5,\"sentBy\":\"Nijirank\",\"ports\":[" + localPort + "]}");
        }

        public UniTask ConnectAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_disposed) throw new ObjectDisposedException(nameof(VtsFaceSource));
            if (_socket != null) throw new InvalidOperationException("Already listening for VTube Studio.");

            // Ask the OS which local interface routes to this device. The listening
            // socket stays unconnected because VTS can reply from a different port.
            IPAddress local;
            using (var route = new Socket(_device.AddressFamily, SocketType.Dgram, ProtocolType.Udp))
            {
                route.Connect(_device);
                local = ((IPEndPoint)route.LocalEndPoint).Address;
            }
            if (_device.Address.IsIPv6LinkLocal && _device.Address.ScopeId == 0 && local.ScopeId != 0)
                _device.Address.ScopeId = local.ScopeId;
            LocalAddress = local.AddressFamily == AddressFamily.InterNetworkV6 ? $"[{local}]" : local.ToString();
            var socket = new Socket(_device.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
            try
            {
                socket.Bind(new IPEndPoint(local, _localPort));
                socket.Blocking = false;
                Request(socket);
                _socket = socket;
                return UniTask.CompletedTask;
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }

        void Request(Socket socket)
        {
            socket.SendTo(_request, _device);
            _nextRequest = Stopwatch.GetTimestamp() + Stopwatch.Frequency;
        }

        public bool TryReadLatest(FaceFrame destination)
        {
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            if (_socket == null) return false;
            if (Stopwatch.GetTimestamp() >= _nextRequest) Request(_socket);
            bool updated = false;
            // Bound work per frame, and keep the latest timestamp across UDP bursts.
            for (int i = 0; i < 32 && _socket.Poll(0, SelectMode.SelectRead); i++)
            {
                int bytes;
                try { bytes = _socket.ReceiveFrom(_buffer, ref _sender); }
                catch (SocketException e) when (e.SocketErrorCode == SocketError.WouldBlock) { break; }
                if (!((IPEndPoint)_sender).Address.Equals(_device.Address)) continue;
                if (!VtsPacket.TryRead(_buffer.AsSpan(0, bytes), _sample))
                {
                    InvalidPackets++;
                    continue;
                }
                ReceivedPackets++;
                if (_sample.TimestampMilliseconds > 0)
                {
                    if (_sample.TimestampMilliseconds < _lastTimestamp) continue;
                    _lastTimestamp = _sample.TimestampMilliseconds;
                }
                destination.CopyFrom(_sample);
                updated = true;
            }
            return updated;
        }

        public void Dispose()
        {
            _disposed = true;
            _socket?.Dispose();
            _socket = null;
        }
    }
}
