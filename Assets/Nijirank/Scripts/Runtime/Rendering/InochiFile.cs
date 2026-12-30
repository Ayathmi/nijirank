using System;
using System.IO;
using System.Text;
using System.Threading;
using Newtonsoft.Json.Linq;

namespace Nijirank.Rendering
{
    // The length fields in the INP/INX container are network-order uint32s.
    internal sealed class InochiFile
    {
        internal JObject Root;
        internal JArray Bindings = new JArray();
        internal byte[][] Textures;

        internal static InochiFile Read(string path, CancellationToken token)
        {
            using var file = File.OpenRead(path);
            return Read(file, token);
        }

        internal static InochiFile Read(byte[] data, CancellationToken token)
        {
            using var stream = new MemoryStream(data, false);
            return Read(stream, token);
        }

        static InochiFile Read(Stream file, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            using var r = new BinaryReader(file);
            string Text(byte[] bytes) => Encoding.UTF8.GetString(bytes);
            int Count()
            {
                int value = System.Net.IPAddress.NetworkToHostOrder(r.ReadInt32());
                if (value < 0 || value > file.Length - file.Position)
                    throw new InvalidDataException("Invalid INP section size.");
                return value;
            }
            byte[] Block() => r.ReadBytes(Count());
            var package = new InochiFile();
            if (Text(r.ReadBytes(8)) != "TRNSRTS\0") throw new InvalidDataException("Invalid INP/INX header.");
            package.Root = JObject.Parse(Text(Block()));
            token.ThrowIfCancellationRequested();
            if (Text(r.ReadBytes(8)) != "TEX_SECT") throw new InvalidDataException("Missing TEX_SECT.");
            int count = Count();
            if (count > 4096) throw new InvalidDataException("Too many textures.");
            package.Textures = new byte[count][];
            for (int i = 0; i < count; i++)
            {
                token.ThrowIfCancellationRequested();
                var size = Count();
                byte encoding = r.ReadByte();
                if (encoding > 1 && size > 0) throw new NotSupportedException($"Texture encoding {encoding}");
                package.Textures[i] = r.ReadBytes(size);
            }
            if (file.Position == file.Length) return package;
            if (Text(r.ReadBytes(8)) != "EXT_SECT") throw new InvalidDataException("Invalid EXT_SECT.");
            int extensions = Count();
            for (int i = 0; i < extensions; i++)
            {
                string name = Text(Block());
                int size = Count();
                if (name == "com.inochi2d.inochi-session.bindings" && size > 0)
                    package.Bindings = JArray.Parse(Text(r.ReadBytes(size)));
                else file.Position += size;
            }
            return package;
        }
    }
}
