using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Nijirank.Features.Tracking
{
    // Launched explicitly by Tools/Cli. One worker serializes requests, including async loads.
    // No listener, preference changes or background polling for normal desktop launches.
    internal sealed class CliServer : IDisposable
    {
        readonly Func<string, JObject, UniTask<JToken>> _dispatch;
        readonly TcpListener _listener;
        readonly byte[] _key;
        readonly string _endpoint;
        volatile bool _closing;
        volatile TcpClient _client;

        public static CliServer Start(Func<string, JObject, UniTask<JToken>> dispatch)
        {
            if (Application.isEditor) return null;
            string key = Environment.GetEnvironmentVariable("NIJIRANK_CLI_SECRET");
            string endpoint = Environment.GetEnvironmentVariable("NIJIRANK_CLI_ENDPOINT");
            if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(endpoint)) return null;
            Environment.SetEnvironmentVariable("NIJIRANK_CLI_SECRET", null);
            Environment.SetEnvironmentVariable("NIJIRANK_CLI_ENDPOINT", null);
            return new CliServer(dispatch, Convert.FromBase64String(key), endpoint);
        }

        CliServer(Func<string, JObject, UniTask<JToken>> dispatch, byte[] key, string endpoint)
        {
            _dispatch = dispatch;
            _key = key;
            _endpoint = endpoint;
            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start(8);
            try
            {
                var port = ((IPEndPoint)_listener.LocalEndpoint).Port;
                File.WriteAllText(endpoint + ".tmp", port.ToString(), Encoding.ASCII);
                File.Move(endpoint + ".tmp", endpoint);
                new Thread(Serve) { IsBackground = true, Name = "Nijirank CLI" }.Start();
            }
            catch { _listener.Stop(); throw; }
            Application.quitting += Dispose;
        }

        static byte[] Read(Stream stream, int count)
        {
            var bytes = new byte[count];
            for (int offset = 0; offset < count;)
            {
                int n = stream.Read(bytes, offset, count - offset);
                if (n == 0) throw new EndOfStreamException();
                offset += n;
            }
            return bytes;
        }

        void Serve()
        {
            while (!_closing)
            {
                try
                {
                    using var client = _listener.AcceptTcpClient();
                    _client = client;
                    if (_closing) break;
                    client.NoDelay = true;
                    client.ReceiveTimeout = 4000;
                    client.SendTimeout = 4000;
                    using var stream = client.GetStream();
                    // Prove the process owns this session before the launcher sends any command.
                    // Independent nonces prevent a saved request being accepted on a later connection.
                    using var mac = new HMACSHA256(_key);
                    var hello = Read(stream, 32);
                    var nonce = new byte[32];
                    RandomNumberGenerator.Fill(nonce);
                    stream.Write(nonce, 0, 32);
                    stream.Write(mac.ComputeHash(hello), 0, 32);
                    int size = IPAddress.NetworkToHostOrder(BitConverter.ToInt32(Read(stream, 4), 0));
                    if (size <= 0 || size > 1024 * 1024) continue;
                    var proof = Read(stream, 32);
                    var body = Read(stream, size);
                    mac.TransformBlock(nonce, 0, nonce.Length, null, 0);
                    mac.TransformFinalBlock(body, 0, body.Length);
                    if (!CryptographicOperations.FixedTimeEquals(proof, mac.Hash)) continue;
                    var request = JObject.Parse(Encoding.UTF8.GetString(body), new JsonLoadSettings
                        { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
                    var response = Execute(request).AsTask().GetAwaiter().GetResult();
                    byte[] bytes = Encoding.UTF8.GetBytes(response.ToString(Formatting.None));
                    stream.Write(bytes, 0, bytes.Length);
                    if ((string)request["command"] == "app.stop" && (bool)response["ok"])
                    {
                        Quit().Forget();
                        break;
                    }
                }
                catch (Exception e) when (e is IOException || e is SocketException ||
                    e is ObjectDisposedException || e is JsonException || e is OperationCanceledException)
                {
                    // A disconnected client must not stop the next command.
                }
                catch (Exception e) { if (!_closing) Debug.LogException(e); }
                finally { _client = null; }
            }
        }

        static async UniTaskVoid Quit()
        {
            await UniTask.SwitchToMainThread();
            Application.Quit();
        }

        async UniTask<JObject> Execute(JObject request)
        {
            await UniTask.SwitchToMainThread();
            try
            {
                if (_closing) throw new InvalidOperationException("Player is shutting down");
                var name = (string)request["command"];
                if (string.IsNullOrEmpty(name) || request["args"] is not JObject args)
                    throw new ArgumentException("Expected command and args");
                var result = await _dispatch(name, args);
                return new JObject { ["ok"] = true, ["result"] = result };
            }
            catch (Exception e)
            {
                if (e is not (ArgumentException or InvalidOperationException or IOException or
                    OperationCanceledException or TimeoutException or NotSupportedException)) Debug.LogException(e);
                return new JObject { ["ok"] = false, ["error"] = e.Message, ["type"] = e.GetType().Name };
            }
        }

        public void Dispose()
        {
            if (_closing) return;
            _closing = true;
            Application.quitting -= Dispose;
            _listener.Stop();
            _client?.Close();
            try { File.Delete(_endpoint); }
            catch (IOException e) { Debug.LogWarning(e.Message); }
        }
    }
}
