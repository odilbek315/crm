using System.Buffers.Binary;

namespace Crm.Modules.Identity;

/// <summary>
/// Rasm faylining haqiqiy turi va o'lchami — kutubxonasiz, faqat sarlavhadan. Brauzer yuborgan Content-Type'ga ishonilmaydi:
/// fayl boshidagi imzo (PNG/JPEG/WebP) va undagi o'lcham tekshiriladi. Juda katta o'lchamli "siqilgan bomba" rasmlar
/// (kichik fayl, ulkan piksel soni — ko'rgan brauzerni qotiradi) shu yerda rad etiladi.
/// </summary>
public static class ImageProbe
{
    public sealed record Info(string ContentType, int Width, int Height);

    public static Info? Probe(ReadOnlySpan<byte> b)
    {
        try { return Png(b) ?? Jpeg(b) ?? WebP(b); }
        catch (Exception e) when (e is ArgumentOutOfRangeException or IndexOutOfRangeException) { return null; } // qisqa/buzilgan sarlavha
    }

    private static Info? Png(ReadOnlySpan<byte> b)
    {
        ReadOnlySpan<byte> sig = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        if (b.Length < 24 || !b[..8].SequenceEqual(sig) || !b.Slice(12, 4).SequenceEqual("IHDR"u8)) return null;
        var w = BinaryPrimitives.ReadUInt32BigEndian(b.Slice(16, 4));
        var h = BinaryPrimitives.ReadUInt32BigEndian(b.Slice(20, 4));
        return w is 0 or > int.MaxValue || h is 0 or > int.MaxValue ? null : new("image/png", (int)w, (int)h);
    }

    private static Info? Jpeg(ReadOnlySpan<byte> b)
    {
        if (b.Length < 4 || b[0] != 0xFF || b[1] != 0xD8 || b[2] != 0xFF) return null;
        var pos = 2;
        while (pos + 4 <= b.Length)
        {
            if (b[pos] != 0xFF) return null;
            var marker = b[pos + 1];
            if (marker == 0xFF) { pos++; continue; } // to'ldiruvchi bayt
            // Uzunliksiz markerlar: TEM, RST0-7
            if (marker is 0x01 or >= 0xD0 and <= 0xD7) { pos += 2; continue; }
            if (marker is 0xD9 or 0xDA) return null; // SOF'dan oldin rasm oxiri yoki skan boshlandi
            var len = BinaryPrimitives.ReadUInt16BigEndian(b.Slice(pos + 2, 2));
            if (len < 2) return null;
            // SOF0..SOF15 (C4 = DHT, C8 = JPG, CC = DAC emas)
            if (marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC)
            {
                if (len < 7) return null;
                var h = BinaryPrimitives.ReadUInt16BigEndian(b.Slice(pos + 5, 2));
                var w = BinaryPrimitives.ReadUInt16BigEndian(b.Slice(pos + 7, 2));
                return w == 0 || h == 0 ? null : new("image/jpeg", w, h);
            }
            pos += 2 + len;
        }
        return null;
    }

    private static Info? WebP(ReadOnlySpan<byte> b)
    {
        if (b.Length < 30 || !b[..4].SequenceEqual("RIFF"u8) || !b.Slice(8, 4).SequenceEqual("WEBP"u8)) return null;
        var chunk = b.Slice(12, 4);
        if (chunk.SequenceEqual("VP8 "u8))
        {
            // kadr sarlavhasi (3 bayt) + boshlanish kodi 9D 01 2A
            if (b[23] != 0x9D || b[24] != 0x01 || b[25] != 0x2A) return null;
            int w = BinaryPrimitives.ReadUInt16LittleEndian(b.Slice(26, 2)) & 0x3FFF;
            int h = BinaryPrimitives.ReadUInt16LittleEndian(b.Slice(28, 2)) & 0x3FFF;
            return w == 0 || h == 0 ? null : new("image/webp", w, h);
        }
        if (chunk.SequenceEqual("VP8L"u8))
        {
            if (b[20] != 0x2F) return null;
            var w = 1 + (b[21] | ((b[22] & 0x3F) << 8));
            var h = 1 + ((b[22] >> 6) | (b[23] << 2) | ((b[24] & 0x0F) << 10));
            return new("image/webp", w, h);
        }
        if (chunk.SequenceEqual("VP8X"u8))
        {
            if ((b[20] & 0x02) != 0) return null; // animatsiya — profil rasmi uchun qabul qilinmaydi
            var w = 1 + (b[24] | (b[25] << 8) | (b[26] << 16));
            var h = 1 + (b[27] | (b[28] << 8) | (b[29] << 16));
            return new("image/webp", w, h);
        }
        return null;
    }
}
