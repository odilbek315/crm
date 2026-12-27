using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Crm.IntegrationTests;

/// <summary>Sinov rasmlari: haqiqiy (dekodlanadigan) PNG va sarlavhasi to'g'ri JPEG/WebP baytlari.</summary>
public static class TestImages
{
    public static byte[] Png(int w, int h)
    {
        using var ms = new MemoryStream();
        ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var ihdr = new byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(ihdr.AsSpan(0), (uint)w);
        BinaryPrimitives.WriteUInt32BigEndian(ihdr.AsSpan(4), (uint)h);
        ihdr[8] = 8; ihdr[9] = 0; // 8 bit, kulrang
        Chunk(ms, "IHDR", ihdr);
        var raw = new byte[(w + 1) * h]; // har qator: filtr bayti + piksellar (nol)
        using (var z = new MemoryStream())
        {
            using (var zs = new ZLibStream(z, CompressionLevel.Optimal, leaveOpen: true)) zs.Write(raw);
            Chunk(ms, "IDAT", z.ToArray());
        }
        Chunk(ms, "IEND", []);
        return ms.ToArray();
    }

    public static byte[] Jpeg(int w, int h)
    {
        var b = new List<byte> { 0xFF, 0xD8 };
        b.AddRange([0xFF, 0xE0, 0x00, 0x10, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0, 1, 1, 0, 0, 1, 0, 1, 0, 0]);
        b.AddRange([0xFF, 0xC0, 0x00, 0x0B, 0x08, (byte)(h >> 8), (byte)h, (byte)(w >> 8), (byte)w, 0x01, 0x01, 0x11, 0x00]);
        b.AddRange([0xFF, 0xD9]);
        return [.. b];
    }

    /// <summary>VP8X sarlavhali WebP; <paramref name="animated"/> — animatsiya belgisi.</summary>
    public static byte[] WebPx(int w, int h, bool animated = false)
    {
        var b = new byte[30];
        "RIFF"u8.CopyTo(b); BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(4), 22); "WEBP"u8.CopyTo(b.AsSpan(8)); "VP8X"u8.CopyTo(b.AsSpan(12));
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(16), 10);
        b[20] = animated ? (byte)0x02 : (byte)0;
        int W = w - 1, H = h - 1;
        b[24] = (byte)W; b[25] = (byte)(W >> 8); b[26] = (byte)(W >> 16);
        b[27] = (byte)H; b[28] = (byte)(H >> 8); b[29] = (byte)(H >> 16);
        return b;
    }

    private static void Chunk(Stream s, string type, byte[] data)
    {
        Span<byte> len = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(len, (uint)data.Length);
        s.Write(len);
        var td = Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
        s.Write(td);
        Span<byte> crc = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crc, Crc32(td));
        s.Write(crc);
    }

    private static uint Crc32(byte[] data)
    {
        var c = 0xFFFFFFFFu;
        foreach (var x in data)
        {
            c ^= x;
            for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
        }
        return c ^ 0xFFFFFFFFu;
    }
}
