using System;
using System.IO;
using System.IO.Compression;

namespace FMAdboards;

/// <summary>
/// Minimal PNG writer. Unity's EncodeToPNG can't return its byte array through Il2CppInterop
/// ("Instances of abstract classes cannot be created"), so we encode ourselves.
/// </summary>
internal static class Png
{
    /// <summary>rgba is bottom-up (Unity's pixel order), 4 bytes per pixel.</summary>
    internal static byte[] Encode(byte[] rgba, int w, int h)
    {
        var raw = new byte[(w * 4 + 1) * h];
        for (int y = 0; y < h; y++)
        {
            int dst = y * (w * 4 + 1);
            raw[dst] = 0; // filter: none
            Buffer.BlockCopy(rgba, (h - 1 - y) * w * 4, raw, dst + 1, w * 4);
        }

        byte[] idat;
        using (var ms = new MemoryStream())
        {
            using (var z = new ZLibStream(ms, CompressionLevel.Optimal, true)) z.Write(raw, 0, raw.Length);
            idat = ms.ToArray();
        }

        using var o = new MemoryStream();
        o.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        var ihdr = new byte[13];
        BE(ihdr, 0, (uint)w); BE(ihdr, 4, (uint)h);
        ihdr[8] = 8; ihdr[9] = 6; // 8-bit RGBA
        Chunk(o, "IHDR", ihdr);
        Chunk(o, "IDAT", idat);
        Chunk(o, "IEND", Array.Empty<byte>());
        return o.ToArray();
    }

    static void Chunk(Stream s, string type, byte[] data)
    {
        var len = new byte[4]; BE(len, 0, (uint)data.Length); s.Write(len);
        var td = new byte[4 + data.Length];
        for (int i = 0; i < 4; i++) td[i] = (byte)type[i];
        Buffer.BlockCopy(data, 0, td, 4, data.Length);
        s.Write(td);
        var crc = new byte[4]; BE(crc, 0, Crc(td)); s.Write(crc);
    }

    static void BE(byte[] b, int at, uint v)
    {
        b[at] = (byte)(v >> 24); b[at + 1] = (byte)(v >> 16); b[at + 2] = (byte)(v >> 8); b[at + 3] = (byte)v;
    }

    static readonly uint[] Table = MakeTable();

    static uint[] MakeTable()
    {
        var t = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            t[n] = c;
        }
        return t;
    }

    static uint Crc(byte[] d)
    {
        uint c = 0xFFFFFFFFu;
        foreach (var b in d) c = Table[(c ^ b) & 0xFF] ^ (c >> 8);
        return c ^ 0xFFFFFFFFu;
    }
}
