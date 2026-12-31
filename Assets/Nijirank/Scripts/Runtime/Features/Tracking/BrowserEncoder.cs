#if !UNITY_STANDALONE_WIN || UNITY_EDITOR
using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;

namespace Nijirank.Features.Tracking
{
    // Owns the native codec on a single background thread, including its teardown.
    internal sealed unsafe class BrowserEncoder : IDisposable
    {
        const string Library = "nijirank_vpx";
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        static extern IntPtr nr_vp9_create(int width, int height);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        static extern int nr_vp9_encode(IntPtr context, byte* rgba, byte* mask, int requestKey,
            out IntPtr bytes, out int key, out int opacity);
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        static extern void nr_vp9_destroy(IntPtr context);

        IntPtr _codec;
        int _width, _height;
        byte[] _mask;

        public bool Encode(byte[] rgba, int width, int height, bool requestKey, MemoryStream packet)
        {
            if (width < 1 || height < 1 || (long)width * height * 4 != rgba.Length)
                throw new InvalidDataException("Unexpected frame size");
            if (_codec == IntPtr.Zero || _width != width || _height != height)
            {
                Dispose();
                _codec = nr_vp9_create(width, height);
                if (_codec == IntPtr.Zero) throw new InvalidOperationException("VP9 encoder initialization failed");
                _width = width;
                _height = height;
                _mask = new byte[(width + 1) * height];
                requestKey = true;
            }

            int videoBytes, key, opacity;
            IntPtr data;
            fixed (byte* pixels = rgba, mask = _mask)
                videoBytes = nr_vp9_encode(_codec, pixels, mask, requestKey ? 1 : 0, out data, out key, out opacity);
            if (videoBytes < 1 || videoBytes > 16*1024*1024 || data == IntPtr.Zero || (requestKey && key == 0))
                throw new InvalidOperationException("Invalid VP9 encoder output");

            // One record per source frame. No IVF container, raw pixels or separate mask clock.
            const int headerSize = 16;
            packet.SetLength(headerSize + videoBytes);
            Marshal.Copy(data, packet.GetBuffer(), headerSize, videoBytes);
            packet.Position = packet.Length;
            if (opacity < 0) AlphaPng.Write(packet, _mask, width, height);
            int alphaBytes = (int)packet.Length - headerSize - videoBytes;
            var header = packet.GetBuffer().AsSpan(0, headerSize);
            BinaryPrimitives.WriteInt32LittleEndian(header, videoBytes);
            BinaryPrimitives.WriteInt32LittleEndian(header.Slice(4), alphaBytes);
            BinaryPrimitives.WriteUInt16LittleEndian(header.Slice(8), (ushort)width);
            BinaryPrimitives.WriteUInt16LittleEndian(header.Slice(10), (ushort)height);
            header[12] = (byte)key;
            header[13] = opacity < 0 ? (byte)0 : (byte)opacity;
            header[14] = header[15] = 0;
            return key != 0;
        }

        public void Dispose()
        {
            if (_codec != IntPtr.Zero) nr_vp9_destroy(_codec);
            _codec = IntPtr.Zero;
            _mask = null;
        }
    }

    // Indexed PNG: index n is white with opacity n. The browser can composite this
    // directly with destination-in; neither endpoint needs to expand a second RGBA plane.
    internal static class AlphaPng
    {
        static readonly byte[] Signature = { 137, 80, 78, 71, 13, 10, 26, 10 };
        static readonly uint[] CrcTable = BuildCrcTable();
        static readonly byte[] Palette = BuildPalette();

        static uint[] BuildCrcTable()
        {
            var table = new uint[256];
            for (uint i = 0; i < table.Length; i++)
            {
                uint n = i;
                for (int k = 0; k < 8; k++) n = (n & 1) == 0 ? n >> 1 : 0xedb88320u ^ (n >> 1);
                table[i] = n;
            }
            return table;
        }

        static void BigEndian(MemoryStream output, uint value)
        {
            output.WriteByte((byte)(value >> 24));
            output.WriteByte((byte)(value >> 16));
            output.WriteByte((byte)(value >> 8));
            output.WriteByte((byte)value);
        }

        static int Begin(MemoryStream output, uint type)
        {
            int start = (int)output.Position;
            BigEndian(output, 0);
            BigEndian(output, type);
            return start;
        }

        static void Finish(MemoryStream output, int start)
        {
            int end = (int)output.Position;
            var bytes = output.GetBuffer();
            BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(start), end-start-8);
            uint crc = uint.MaxValue;
            for (int i = start+4; i < end; i++) crc = (crc >> 8) ^ CrcTable[(crc ^ bytes[i]) & 255];
            BigEndian(output, ~crc);
        }

        static byte[] BuildPalette()
        {
            using var s = new MemoryStream();
            int chunk = Begin(s, 0x504c5445); // PLTE
            for (int i = 0; i < 768; i++) s.WriteByte(255);
            Finish(s, chunk);
            chunk = Begin(s, 0x74524e53); // tRNS
            for (int i = 0; i < 256; i++) s.WriteByte((byte)i);
            Finish(s, chunk);
            return s.ToArray();
        }

        static uint Adler32(byte[] bytes)
        {
            uint a = 1, b = 0;
            int i = 0;
            while (i < bytes.Length)
            {
                int end = Math.Min(i+5552, bytes.Length);
                for (; i < end; i++) { a += bytes[i]; b += a; }
                a %= 65521;
                b %= 65521;
            }
            return (b << 16) | a;
        }

        public static void Write(MemoryStream output, byte[] mask, int width, int height)
        {
            output.Write(Signature, 0, Signature.Length);
            int chunk = Begin(output, 0x49484452); // IHDR
            BigEndian(output, (uint)width);
            BigEndian(output, (uint)height);
            output.WriteByte(8);
            output.WriteByte(3);
            output.WriteByte(0);
            output.WriteByte(0);
            output.WriteByte(0);
            Finish(output, chunk);
            output.Write(Palette, 0, Palette.Length);
            chunk = Begin(output, 0x49444154); // IDAT, zlib-wrapped DEFLATE
            output.WriteByte(0x78);
            output.WriteByte(0x01);
            using (var zip = new DeflateStream(output, CompressionLevel.Fastest, true))
                zip.Write(mask, 0, mask.Length);
            BigEndian(output, Adler32(mask));
            Finish(output, chunk);
            Finish(output, Begin(output, 0x49454e44)); // IEND
        }
    }
}
#endif
