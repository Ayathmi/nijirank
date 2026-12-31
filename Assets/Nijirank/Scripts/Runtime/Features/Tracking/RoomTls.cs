using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Org.BouncyCastle.Tls;
using Org.BouncyCastle.Tls.Crypto.Impl.BC;

namespace Nijirank.Features.Tracking
{
    // The identity is a public protocol label. Only a freshly generated room code is a secret.
    static class RoomTls
    {
        public const int CodeLength = 22;
        static readonly byte[] Identity = Encoding.ASCII.GetBytes("nijirank/2");

        public static string GenerateCode()
        {
            using var rng = RandomNumberGenerator.Create();
            var key = new byte[16];
            rng.GetBytes(key);
            try { return Encode(key); }
            finally { Array.Clear(key, 0, key.Length); }
        }

        static string Encode(byte[] key) =>
            Convert.ToBase64String(key).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        static byte[] Decode(string code)
        {
            if (code == null || code.Length != CodeLength) throw new FormatException("Invalid room code.");
            byte[] key = Convert.FromBase64String(code.Replace('-', '+').Replace('_', '/') + "==");
            if (key.Length == 16 && Encode(key) == code) return key;
            Array.Clear(key, 0, key.Length);
            throw new FormatException("Invalid room code.");
        }

        public static bool Valid(string code)
        {
            try { var key = Decode(code); Array.Clear(key, 0, key.Length); return true; }
            catch (FormatException) { return false; }
        }

        public static Stream Connect(Stream transport, bool host, string code)
        {
            var crypto = new BcTlsCrypto();
            byte[] key = Decode(code);
            var secret = crypto.CreateSecret(key);
            try
            {
                var psk = new BasicTlsPskExternal(Identity, secret, PrfAlgorithm.tls13_hkdf_sha256);
                if (host)
                {
                    var server = new TlsServerProtocol(transport);
                    server.Accept(new Server(crypto, psk));
                    return server.Stream;
                }
                var client = new TlsClientProtocol(transport);
                client.Connect(new Client(crypto, psk));
                return client.Stream;
            }
            catch (IOException error)
            {
                throw new IOException("Room authentication failed. Check the room code and app version.", error);
            }
            finally
            {
                secret.Destroy();
                Array.Clear(key, 0, key.Length);
            }
        }

        // PSK authentication with an ephemeral key exchange. No certificate or plaintext mode.
        sealed class Server : AbstractTlsServer
        {
            readonly TlsPskExternal _psk;
            public Server(BcTlsCrypto crypto, TlsPskExternal psk) : base(crypto) => _psk = psk;
            protected override ProtocolVersion[] GetSupportedVersions() => ProtocolVersion.TLSv13.Only();
            protected override int[] GetSupportedCipherSuites() => new[] { CipherSuite.TLS_CHACHA20_POLY1305_SHA256 };
            public override short[] GetPskKeyExchangeModes() => new[] { PskKeyExchangeMode.psk_dhe_ke };
            public override int GetHandshakeTimeoutMillis() => 10000;
            public override TlsCredentials GetCredentials() => throw new TlsFatalAlert(AlertDescription.handshake_failure);
            public override TlsPskExternal GetExternalPsk(IList<PskIdentity> identities)
            {
                if (identities.Contains(new PskIdentity(Identity, 0L))) return _psk;
                throw new TlsFatalAlert(AlertDescription.unknown_psk_identity);
            }
        }

        sealed class Client : AbstractTlsClient
        {
            readonly TlsPskExternal _psk;
            public Client(BcTlsCrypto crypto, TlsPskExternal psk) : base(crypto) => _psk = psk;
            protected override ProtocolVersion[] GetSupportedVersions() => ProtocolVersion.TLSv13.Only();
            protected override int[] GetSupportedCipherSuites() => new[] { CipherSuite.TLS_CHACHA20_POLY1305_SHA256 };
            public override short[] GetPskKeyExchangeModes() => new[] { PskKeyExchangeMode.psk_dhe_ke };
            public override int GetHandshakeTimeoutMillis() => 10000;
            public override IList<TlsPskExternal> GetExternalPsks() => new[] { _psk };
            public override void NotifySelectedPsk(TlsPsk psk)
            {
                if (psk == null) throw new TlsFatalAlert(AlertDescription.handshake_failure);
            }
            public override TlsAuthentication GetAuthentication() => throw new TlsFatalAlert(AlertDescription.handshake_failure);
        }
    }
}
