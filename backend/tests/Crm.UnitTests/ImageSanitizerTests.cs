using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;
using Crm.Infrastructure.Uploads;
using SkiaSharp;

namespace Crm.UnitTests;

public class ImageSanitizerTests
{
    private static readonly ImageSanitizer S = new();
    private static SanitizedImage? San(Stream s) => S.SanitizeAsync(s, CancellationToken.None).GetAwaiter().GetResult();

    /// <summary>Chap yarmi qizil, o'ng yarmi ko'k rasm.</summary>
    private static byte[] Make(int w, int h, SKEncodedImageFormat fmt, int quality = 95)
    {
        using var bmp = new SKBitmap(w, h);
        using (var c = new SKCanvas(bmp))
        {
            using var red = new SKPaint { Color = SKColors.Red };
            using var blue = new SKPaint { Color = SKColors.Blue };
            c.DrawRect(0, 0, w / 2f, h, red);
            c.DrawRect(w / 2f, 0, w - w / 2f, h, blue);
        }
        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(fmt, quality);
        return data.ToArray();
    }

    private static SKBitmap Decode(byte[] b) => SKBitmap.Decode(b) ?? throw new InvalidOperationException("yechilmadi");

    private static bool IsWebP(byte[] b) => b.Length > 12 && b.AsSpan(0, 4).SequenceEqual("RIFF"u8) && b.AsSpan(8, 4).SequenceEqual("WEBP"u8);

    private static bool Reddish(SKColor c) => c.Red > 180 && c.Blue < 90;
    private static bool Bluish(SKColor c) => c.Blue > 180 && c.Red < 90;

    [Theory]
    [InlineData(SKEncodedImageFormat.Png)]
    [InlineData(SKEncodedImageFormat.Jpeg)]
    [InlineData(SKEncodedImageFormat.Webp)]
    public void Reencodes_to_webp_with_thumbnail(SKEncodedImageFormat fmt)
    {
        var r = San(new MemoryStream(Make(300, 200, fmt)));
        Assert.NotNull(r);
        Assert.Equal("image/webp", r.ContentType);
        Assert.True(IsWebP(r.Image));
        Assert.True(IsWebP(r.Thumbnail));
        Assert.Equal((300, 200), (r.Width, r.Height));
        Assert.Equal((300, 200), (r.ThumbWidth, r.ThumbHeight)); // 480 dan kichik — kattalashtirilmaydi
        using var d = Decode(r.Image);
        Assert.Equal((300, 200), (d.Width, d.Height));
        Assert.True(Reddish(d.GetPixel(20, 100)));
        Assert.True(Bluish(d.GetPixel(280, 100)));
    }

    [Fact]
    public void Large_image_is_downscaled_and_thumbnail_is_small()
    {
        var r = San(new MemoryStream(Make(5000, 1000, SKEncodedImageFormat.Png)));
        Assert.NotNull(r);
        Assert.Equal((4096, 819), (r.Width, r.Height));
        Assert.Equal((480, 96), (r.ThumbWidth, r.ThumbHeight));
        using var t = Decode(r.Thumbnail);
        Assert.Equal((480, 96), (t.Width, t.Height));
        var jpg = San(new MemoryStream(Make(6000, 4000, SKEncodedImageFormat.Jpeg)));
        Assert.NotNull(jpg);
        Assert.Equal(4096, Math.Max(jpg.Width, jpg.Height));
    }

    [Fact]
    public void Exif_orientation_is_applied_and_metadata_is_stripped()
    {
        var jpeg = WithExif(Make(200, 100, SKEncodedImageFormat.Jpeg), orientation: 6, description: "GPS-MAXFIY-41.3111,69.2797");
        using (var codec = SKCodec.Create(new MemoryStream(jpeg))) Assert.Equal(SKEncodedOrigin.RightTop, codec.EncodedOrigin); // EXIF to'g'ri yozilgan
        var r = San(new MemoryStream(jpeg));
        Assert.NotNull(r);
        Assert.Equal((100, 200), (r.Width, r.Height)); // 90° soat yo'nalishida: chap (qizil) tepaga
        using var d = Decode(r.Image);
        Assert.True(Reddish(d.GetPixel(50, 20)), d.GetPixel(50, 20).ToString());
        Assert.True(Bluish(d.GetPixel(50, 180)), d.GetPixel(50, 180).ToString());
        Assert.DoesNotContain("GPS-MAXFIY", Encoding.Latin1.GetString(r.Image));
        Assert.DoesNotContain("Exif", Encoding.Latin1.GetString(r.Image));

        var left = San(new MemoryStream(WithExif(Make(200, 100, SKEncodedImageFormat.Jpeg), orientation: 8, description: "x")));
        Assert.NotNull(left);
        using var l = Decode(left.Image);
        Assert.True(Bluish(l.GetPixel(50, 20)) && Reddish(l.GetPixel(50, 180))); // 90° teskari: o'ng (ko'k) tepaga
    }

    [Fact]
    public void Polyglot_payload_after_image_is_destroyed()
    {
        var payload = "<script>alert(1)</script>PK\x03\x04setup.exe"u8.ToArray();
        var r = San(new MemoryStream([.. Make(64, 64, SKEncodedImageFormat.Png), .. payload]));
        Assert.NotNull(r);
        Assert.DoesNotContain("<script>", Encoding.Latin1.GetString(r.Image));
        Assert.DoesNotContain("setup.exe", Encoding.Latin1.GetString(r.Image));
    }

    [Fact]
    public void Not_images_truncated_or_unsupported_formats_return_null()
    {
        Assert.Null(San(new MemoryStream("%PDF-1.4 salom"u8.ToArray())));
        Assert.Null(San(new MemoryStream([])));
        Assert.Null(San(new MemoryStream("<svg onload=alert(1)>"u8.ToArray())));
        Assert.Null(San(new MemoryStream([0x4D, 0x5A, 0x90, 0, 3, 0, 0, 0, 4, 0])));
        var png = MakeNoise(300, 300);
        Assert.NotNull(San(new MemoryStream(png)));
        Assert.Null(San(new MemoryStream(png[..(png.Length / 2)])));
        var jpg = Make(300, 300, SKEncodedImageFormat.Jpeg);
        Assert.Null(San(new MemoryStream(jpg[..(jpg.Length / 2)])));
        Assert.Null(San(new MemoryStream(Bmp1x1()))); // BMP — ruxsat etilgan turlar ro'yxatida yo'q
    }

    [Theory]
    [InlineData(20_000, 100)]   // bir tomoni 12 000 dan katta
    [InlineData(8_000, 8_000)]  // 64 MP > 50 MP
    [InlineData(100, 60_000)]
    public void Decompression_bomb_header_is_rejected_before_decoding(int w, int h)
    {
        var png = PatchPngSize(Make(10, 10, SKEncodedImageFormat.Png), w, h);
        using (var codec = SKCodec.Create(new MemoryStream(png))) Assert.Equal(w, codec.Info.Width); // sarlavha haqiqatan ulkan
        var sw = Stopwatch.StartNew();
        Assert.Null(San(new MemoryStream(png)));
        Assert.True(sw.ElapsedMilliseconds < 2000, $"{sw.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void Animated_gif_keeps_original_bytes_and_static_gif_becomes_webp()
    {
        var anim = Gif(16, 12, frames: 3);
        using (var codec = SKCodec.Create(new MemoryStream(anim))) Assert.Equal(3, codec.FrameCount);
        var r = San(new MemoryStream(anim));
        Assert.NotNull(r);
        Assert.Equal("image/gif", r.ContentType);
        Assert.Equal(anim, r.Image);
        Assert.Equal((16, 12), (r.Width, r.Height));
        Assert.True(IsWebP(r.Thumbnail));
        using var t = Decode(r.Thumbnail);
        Assert.True(Reddish(t.GetPixel(1, 1)), t.GetPixel(1, 1).ToString()); // birinchi kadr (qizil)

        var still = San(new MemoryStream(Gif(16, 12, frames: 1)));
        Assert.NotNull(still);
        Assert.Equal("image/webp", still.ContentType);
        Assert.True(IsWebP(still.Image));
    }

    [Fact]
    public async Task Concurrent_use_is_safe()
    {
        var png = Make(400, 300, SKEncodedImageFormat.Png);
        var results = await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => Task.Run(() => S.SanitizeAsync(new MemoryStream(png), CancellationToken.None))));
        Assert.All(results, r => Assert.Equal(400, r!.Width));
    }

    [Fact]
    public async Task Full_queue_times_out_without_blocking_and_honours_cancellation()
    {
        using var one = new ImageSanitizer(new UploadSafetyOptions { MaxConcurrentImageDecodes = 1 });
        var slow = new SlowStream(Make(64, 64, SKEncodedImageFormat.Png));
        var first = one.SanitizeAsync(slow, CancellationToken.None); // navbatni egallaydi (oqim o'qilishini kutadi)
        await slow.Started.Task;
        await Assert.ThrowsAsync<TimeoutException>(() => one.SanitizeAsync(new MemoryStream(Make(8, 8, SKEncodedImageFormat.Png)), CancellationToken.None, TimeSpan.FromMilliseconds(100)));
        using var cts = new CancellationTokenSource(50);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => one.SanitizeAsync(new MemoryStream([1]), cts.Token, TimeSpan.FromSeconds(10)));
        slow.Release.SetResult();
        Assert.Equal(64, (await first)!.Width);
        Assert.NotNull(await one.SanitizeAsync(new MemoryStream(Make(8, 8, SKEncodedImageFormat.Png)), CancellationToken.None)); // navbat bo'shadi
    }

    /// <summary>Birinchi o'qishda tashqi signalni kutadigan oqim.</summary>
    private sealed class SlowStream(byte[] data) : MemoryStream(data)
    {
        public readonly TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct)
        {
            Started.TrySetResult();
            await Release.Task.WaitAsync(ct);
            return await base.ReadAsync(buffer, offset, count, ct);
        }
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            Started.TrySetResult();
            await Release.Task.WaitAsync(ct);
            return await base.ReadAsync(buffer, ct);
        }
    }

    // ---------- yordamchilar ----------
    private static byte[] MakeNoise(int w, int h)
    {
        using var bmp = new SKBitmap(w, h);
        var rnd = new Random(1);
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++) bmp.SetPixel(x, y, new SKColor((byte)rnd.Next(256), (byte)rnd.Next(256), (byte)rnd.Next(256)));
        using var img = SKImage.FromBitmap(bmp);
        return img.Encode(SKEncodedImageFormat.Png, 100).ToArray();
    }

    /// <summary>JPEG'ga APP1 EXIF qo'shadi: ImageDescription (matn) va Orientation.</summary>
    private static byte[] WithExif(byte[] jpeg, ushort orientation, string description)
    {
        var desc = Encoding.ASCII.GetBytes(description + "\0");
        var tiff = new byte[38 + desc.Length];
        "II"u8.CopyTo(tiff);
        BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(2), 42);
        BinaryPrimitives.WriteUInt32LittleEndian(tiff.AsSpan(4), 8);
        BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(8), 2);
        // 0x010E ImageDescription, ASCII
        BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(10), 0x010E); BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(12), 2);
        BinaryPrimitives.WriteUInt32LittleEndian(tiff.AsSpan(14), (uint)desc.Length); BinaryPrimitives.WriteUInt32LittleEndian(tiff.AsSpan(18), 38);
        // 0x0112 Orientation, SHORT
        BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(22), 0x0112); BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(24), 3);
        BinaryPrimitives.WriteUInt32LittleEndian(tiff.AsSpan(26), 1); BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(30), orientation);
        desc.CopyTo(tiff, 38);
        byte[] payload = [.. "Exif\0\0"u8.ToArray(), .. tiff];
        var seg = new byte[4 + payload.Length];
        seg[0] = 0xFF; seg[1] = 0xE1;
        BinaryPrimitives.WriteUInt16BigEndian(seg.AsSpan(2), (ushort)(payload.Length + 2));
        payload.CopyTo(seg, 4);
        return [.. jpeg[..2], .. seg, .. jpeg[2..]];
    }

    private static byte[] PatchPngSize(byte[] png, int w, int h)
    {
        var b = (byte[])png.Clone();
        BinaryPrimitives.WriteInt32BigEndian(b.AsSpan(16), w);
        BinaryPrimitives.WriteInt32BigEndian(b.AsSpan(20), h);
        BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(29), Crc32.Compute(b.AsSpan(12, 17))); // IHDR turi + 13 bayt ma'lumot
        return b;
    }

    private static byte[] Bmp1x1()
    {
        var b = new byte[58];
        "BM"u8.CopyTo(b);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(2), 58); BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(10), 54);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(14), 40); BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(18), 1);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(22), 1); BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(26), 1);
        BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(28), 24); BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(34), 4);
        b[54] = 0xFF;
        return b;
    }

    /// <summary>Minimal GIF89a: 4 rangli palitra; har kadr bitta rangda (qizil, yashil, ko'k ...). LZW har 2 pikselda tozalanadi (kod uzunligi o'zgarmaydi).</summary>
    private static byte[] Gif(int w, int h, int frames)
    {
        using var ms = new MemoryStream();
        var bw = new BinaryWriter(ms);
        bw.Write("GIF89a"u8);
        bw.Write((ushort)w); bw.Write((ushort)h);
        bw.Write((byte)0xF1); bw.Write((byte)0); bw.Write((byte)0);
        bw.Write(new byte[] { 255, 0, 0, 0, 255, 0, 0, 0, 255, 255, 255, 255 }); // palitra
        if (frames > 1) { bw.Write(new byte[] { 0x21, 0xFF, 0x0B }); bw.Write("NETSCAPE2.0"u8); bw.Write(new byte[] { 3, 1, 0, 0, 0 }); }
        for (var f = 0; f < frames; f++)
        {
            bw.Write(new byte[] { 0x21, 0xF9, 4, 0, 10, 0, 0, 0 });
            bw.Write((byte)0x2C); bw.Write((ushort)0); bw.Write((ushort)0); bw.Write((ushort)w); bw.Write((ushort)h); bw.Write((byte)0);
            bw.Write((byte)2); // LZW minimal kod uzunligi
            var bits = new List<bool>();
            void Code(int c) { for (var i = 0; i < 3; i++) bits.Add(((c >> i) & 1) != 0); }
            var color = f % 3;
            for (var p = 0; p < w * h; p++) { if (p % 2 == 0) Code(4); Code(color); }
            Code(5);
            var data = new byte[(bits.Count + 7) / 8];
            for (var i = 0; i < bits.Count; i++) if (bits[i]) data[i / 8] |= (byte)(1 << (i % 8));
            for (var i = 0; i < data.Length; i += 255)
            {
                var n = Math.Min(255, data.Length - i);
                bw.Write((byte)n); bw.Write(data, i, n);
            }
            bw.Write((byte)0);
        }
        bw.Write((byte)0x3B);
        bw.Flush();
        return ms.ToArray();
    }
}
