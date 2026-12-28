using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Crm.UnitTests;

/// <summary>Qo'lda yasalgan ZIP (istalgan sarlavha qiymatlari bilan — bomba, shifrlangan bayroq, ZIP64, nomuvofiqliklar).</summary>
public sealed record ZEntry(string Name, byte[] Data, ushort Flags = 0, ushort Method = 0, long? ClaimUncompressed = null,
    byte[]? CdExtra = null, byte[]? LocalExtra = null, string? LocalName = null, long? CdOffsetOverride = null,
    uint? Crc = null, long? LocalCompressed = null, long? LocalUncompressed = null,
    uint? LocalCrc = null, ushort? LocalFlags = null, byte[]? Descriptor = null);

public static class ZipCraft
{
    public static byte[] Build(IReadOnlyList<ZEntry> entries, bool zip64 = false, byte[]? beforeCd = null, string comment = "", byte[]? afterEocd = null)
    {
        using var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        var offsets = new List<long>();
        foreach (var e in entries)
        {
            offsets.Add(ms.Position);
            var name = Encoding.UTF8.GetBytes(e.LocalName ?? e.Name);
            var extra = e.LocalExtra ?? [];
            w.Write(0x04034b50u); w.Write((ushort)20); w.Write(e.LocalFlags ?? e.Flags); w.Write(e.Method); w.Write((ushort)0); w.Write((ushort)0);
            w.Write(e.LocalCrc ?? CrcOf(e));
            w.Write((uint)(e.LocalCompressed ?? e.Data.Length)); w.Write((uint)Math.Min(e.LocalUncompressed ?? e.ClaimUncompressed ?? e.Data.Length, uint.MaxValue - 1));
            w.Write((ushort)name.Length); w.Write((ushort)extra.Length); w.Write(name); w.Write(extra); w.Write(e.Data);
            if (e.Descriptor is not null) w.Write(e.Descriptor);
        }
        if (beforeCd is not null) w.Write(beforeCd);
        var cdStart = ms.Position;
        for (var i = 0; i < entries.Count; i++)
        {
            var e = entries[i];
            var name = Encoding.UTF8.GetBytes(e.Name);
            var unc = e.ClaimUncompressed ?? e.Data.Length;
            var off = e.CdOffsetOverride ?? offsets[i];
            byte[] extra = e.CdExtra ?? [];
            if (zip64)
            {
                var z = new byte[4 + 24];
                BinaryPrimitives.WriteUInt16LittleEndian(z, 0x0001); BinaryPrimitives.WriteUInt16LittleEndian(z.AsSpan(2), 24);
                BinaryPrimitives.WriteUInt64LittleEndian(z.AsSpan(4), (ulong)unc);
                BinaryPrimitives.WriteUInt64LittleEndian(z.AsSpan(12), (ulong)e.Data.Length);
                BinaryPrimitives.WriteUInt64LittleEndian(z.AsSpan(20), (ulong)off);
                extra = [.. z, .. extra];
            }
            w.Write(0x02014b50u); w.Write((ushort)45); w.Write((ushort)(zip64 ? 45 : 20)); w.Write(e.Flags); w.Write(e.Method);
            w.Write((ushort)0); w.Write((ushort)0); w.Write(CrcOf(e));
            w.Write(zip64 ? uint.MaxValue : (uint)e.Data.Length);
            w.Write(zip64 ? uint.MaxValue : (uint)Math.Min(unc, uint.MaxValue - 1));
            w.Write((ushort)name.Length); w.Write((ushort)extra.Length); w.Write((ushort)0); w.Write((ushort)0); w.Write((ushort)0); w.Write(0u);
            w.Write(zip64 ? uint.MaxValue : (uint)off);
            w.Write(name); w.Write(extra);
        }
        var cdSize = ms.Position - cdStart;
        if (zip64)
        {
            var z64 = ms.Position;
            w.Write(0x06064b50u); w.Write(44UL); w.Write((ushort)45); w.Write((ushort)45); w.Write(0u); w.Write(0u);
            w.Write((ulong)entries.Count); w.Write((ulong)entries.Count); w.Write((ulong)cdSize); w.Write((ulong)cdStart);
            w.Write(0x07064b50u); w.Write(0u); w.Write((ulong)z64); w.Write(1u);
        }
        var c = Encoding.ASCII.GetBytes(comment);
        w.Write(0x06054b50u); w.Write((ushort)0); w.Write((ushort)0);
        w.Write(zip64 ? ushort.MaxValue : (ushort)entries.Count); w.Write(zip64 ? ushort.MaxValue : (ushort)entries.Count);
        w.Write(zip64 ? uint.MaxValue : (uint)cdSize); w.Write(zip64 ? uint.MaxValue : (uint)cdStart);
        w.Write((ushort)c.Length); w.Write(c);
        if (afterEocd is not null) w.Write(afterEocd);
        w.Flush();
        return ms.ToArray();
    }

    /// <summary>Data descriptor: [imzo] CRC, siqilgan, ochilgan (wide — 8 baytli hajmlar).</summary>
    public static byte[] Descriptor(uint crc, long comp, long uncomp, bool sig = true, bool wide = false)
    {
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        if (sig) w.Write(0x08074b50u);
        w.Write(crc);
        if (wide) { w.Write((ulong)comp); w.Write((ulong)uncomp); } else { w.Write((uint)comp); w.Write((uint)uncomp); }
        w.Flush();
        return ms.ToArray();
    }

    /// <summary>Yozuv CRC'si: berilgan bo'lsa shu, aks holda ochilgan mazmunniki (deflate ochilmasa 0).</summary>
    private static uint CrcOf(ZEntry e)
    {
        if (e.Crc is { } c) return c;
        if (e.Method == 0) return Crc32.Compute(e.Data);
        if (e.Method != 8) return 0;
        try
        {
            using var d = new DeflateStream(new MemoryStream(e.Data), CompressionMode.Decompress);
            var o = new MemoryStream();
            var buf = new byte[65536];
            int n;
            while ((n = d.Read(buf)) > 0) { o.Write(buf, 0, n); if (o.Length > 64 << 20) return 0; }
            return Crc32.Compute(o.ToArray());
        }
        catch (InvalidDataException) { return 0; }
    }

    /// <summary>System.IO.Compression bilan haqiqiy ZIP. nonSeekable — "data descriptor" (bayroq 3-bit) bilan yoziladi.</summary>
    public static byte[] Real(bool nonSeekable, params (string Name, byte[] Data)[] files)
    {
        var ms = new MemoryStream();
        using (var z = new ZipArchive(nonSeekable ? new ForwardOnly(ms) : ms, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (n, d) in files)
            {
                using var s = z.CreateEntry(n, CompressionLevel.Optimal).Open();
                s.Write(d);
            }
        return ms.ToArray();
    }

    /// <summary>Info-ZIP Unicode Path (0x7075) extra maydoni.</summary>
    /// <param name="crcOfName">NameCRC32 qaysi asosiy nomdan hisoblansin (standart — shu nomning o'zi).</param>
    public static byte[] UnicodePathExtra(string name, string? crcOfName = null)
    {
        var n = Encoding.UTF8.GetBytes(name);
        var b = new byte[4 + 5 + n.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(b, 0x7075); BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(2), (ushort)(5 + n.Length));
        b[4] = 1; n.CopyTo(b, 9);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(5), Crc32.Compute(Encoding.UTF8.GetBytes(crcOfName ?? name)));
        return b;
    }

    private sealed class ForwardOnly(Stream inner) : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);
        protected override void Dispose(bool disposing) { }
    }
}

/// <summary>OLE2 (eski Office) faylining minimal ko'rinishi: sarlavha + katalog sektori.</summary>
public static class OleCraft
{
    public static readonly byte[] Magic = [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1];

    public static byte[] Build(byte[]? rootClsid = null, params (string Name, byte Type)[] entries)
    {
        var b = new byte[512 + 512 + 512];
        Magic.CopyTo(b, 0);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(0x1E), 9); // 512 baytli sektor
        WriteEntry(b.AsSpan(512, 128), "Root Entry", 5, rootClsid);
        for (var i = 0; i < entries.Length; i++) WriteEntry(b.AsSpan(512 + 128 * (i + 1), 128), entries[i].Name, entries[i].Type, null);
        return b;
    }

    private static void WriteEntry(Span<byte> e, string name, byte type, byte[]? clsid)
    {
        var n = Encoding.Unicode.GetBytes(name + "\0");
        n.CopyTo(e);
        BinaryPrimitives.WriteUInt16LittleEndian(e[64..], (ushort)n.Length);
        e[66] = type;
        clsid?.CopyTo(e[80..]);
    }
}

public static class Crc32
{
    private static readonly uint[] Table = Enumerable.Range(0, 256).Select(n =>
    {
        var c = (uint)n;
        for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();

    public static uint Compute(ReadOnlySpan<byte> data)
    {
        var c = 0xFFFFFFFFu;
        foreach (var x in data) c = Table[(c ^ x) & 0xFF] ^ (c >> 8);
        return c ^ 0xFFFFFFFFu;
    }
}
