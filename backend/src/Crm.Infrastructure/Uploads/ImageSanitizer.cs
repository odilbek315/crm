using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SkiaSharp;

namespace Crm.Infrastructure.Uploads;

/// <summary>Qayta kodlangan rasm va uning kichik nusxasi (ikkalasi WebP; animatsiyali GIF — asl baytlar, image/gif).</summary>
public sealed record SanitizedImage(byte[] Image, string ContentType, int Width, int Height, byte[] Thumbnail, int ThumbWidth, int ThumbHeight);

public interface IImageSanitizer
{
    /// <summary>
    /// Oqim yechiladigan rastr rasm (jpeg/png/webp/gif) bo'lmasa yoki piksel chegarasidan oshsa — null. Yomon kirishda istisno bermaydi.
    /// Bir vaqtda qayta kodlash soni cheklangan (har biri ~200 MB gacha xotira); navbat <c>queueTimeout</c> (standart 30 s) dan
    /// oshsa — <see cref="TimeoutException"/> (server band: chaqiruvchi 503 qaytarsin, "rasm emas" demasin).
    /// Navbatda kutish thread-pool oqimini band qilmaydi (WaitAsync).
    /// </summary>
    Task<SanitizedImage?> SanitizeAsync(Stream content, CancellationToken ct, TimeSpan? queueTimeout = null);
}

/// <summary>
/// SkiaSharp bilan rasmni qayta kodlash: sarlavha avval o'qiladi (o'lcham chegaralari to'liq yechishdan oldin — "dekompressiya bombasi"),
/// EXIF yo'nalishi qo'llanadi, uzun tomoni 4096 gacha kichraytiriladi va WebP (q85) ga qayta kodlanadi. Natijada EXIF/GPS
/// va rasm ichiga yashirilgan boshqa ma'lumot (poliglot: rasm + skript/arxiv) yo'qoladi. Kichik nusxa: uzun tomoni ≤ 480, WebP q80.
/// Animatsiyali GIF: animatsiya saqlanadi (asl baytlar, image/gif) — bunday faylni chaqiruvchi faqat sandbox CSP bilan berishi kerak.
/// </summary>
public sealed class ImageSanitizer : IImageSanitizer, IDisposable
{
    public const int MaxSide = 12_000;
    public const long MaxPixels = 50_000_000;
    public const int MaxOutputSide = 4096;
    public const int ThumbSide = 480;
    /// <summary>Animatsiyali GIF: kadrlar × piksel shundan oshsa (brauzerni qotiradi) — birinchi kadr statik WebP bo'lib qaytadi.</summary>
    public const long MaxAnimatedPixels = 400_000_000;
    public const int MaxAnimatedFrames = 1000;

    private readonly SemaphoreSlim _gate;
    private readonly ILogger _log;

    public ImageSanitizer(UploadSafetyOptions? opt = null, ILogger<ImageSanitizer>? log = null)
    {
        _gate = new SemaphoreSlim(Math.Max(1, opt?.MaxConcurrentImageDecodes ?? 2));
        _log = (ILogger?)log ?? NullLogger.Instance;
    }

    public async Task<SanitizedImage?> SanitizeAsync(Stream content, CancellationToken ct, TimeSpan? queueTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (!await _gate.WaitAsync(queueTimeout ?? TimeSpan.FromSeconds(30), ct))
            throw new TimeoutException("Rasmlarni qayta ishlash navbati to'la");
        try
        {
            // Rasm xotiraga nusxalanadi (SKCodec butun ma'lumotga tayanadi; hajmni chaqiruvchi cheklaydi — yuklash chegarasi)
            if (content.CanSeek) content.Position = 0;
            byte[] bytes;
            using (var copy = new MemoryStream())
            {
                await content.CopyToAsync(copy, ct);
                bytes = copy.ToArray();
            }
            return SanitizeCore(bytes); // CPU ishi (dekodlash/kodlash) — sinxron, lekin qisqa va soni cheklangan
        }
        catch (Exception e) when (e is not (OutOfMemoryException or OperationCanceledException))
        {
            _log.LogWarning(e, "Rasmni qayta kodlab bo'lmadi");
            return null;
        }
        finally { _gate.Release(); }
    }

    private static SanitizedImage? SanitizeCore(byte[] bytes)
    {
        if (bytes.Length < 8) return null;

        using var data = SKData.CreateCopy(bytes);
        using var codec = SKCodec.Create(data);
        if (codec is null) return null;
        var format = codec.EncodedFormat;
        if (format is not (SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Png or SKEncodedImageFormat.Webp or SKEncodedImageFormat.Gif)) return null;
        var info = codec.Info;
        if (info.Width <= 0 || info.Height <= 0 || info.Width > MaxSide || info.Height > MaxSide || (long)info.Width * info.Height > MaxPixels) return null;

        var origin = codec.EncodedOrigin;
        var frames = codec.FrameCount;
        var animatedGif = format == SKEncodedImageFormat.Gif && frames > 1
            && frames <= MaxAnimatedFrames && (long)frames * info.Width * info.Height <= MaxAnimatedPixels;

        // Kodek o'zi kichraytirib yecha olsa (JPEG 1/2, 1/4, 1/8; WebP) — xotira kamroq
        var scale = Math.Min(1f, (float)MaxOutputSide / Math.Max(info.Width, info.Height));
        // Kodek eng yaqin qo'llaydigan masshtabni tanlaydi (JPEG: n/8) — natija kerakli o'lchamdan kichik bo'lmasin, keyin aniq kichraytiriladi
        var dims = new SKSizeI(info.Width, info.Height);
        if (scale < 1f)
            for (var k = (int)Math.Ceiling(scale * 8); k < 8; k++)
            {
                var d = codec.GetScaledDimensions(k / 8f);
                if (d.Width <= 0 || d.Height <= 0 || d.Width > info.Width || d.Height > info.Height) break;
                if (Math.Max(d.Width, d.Height) >= Math.Min(MaxOutputSide, Math.Max(info.Width, info.Height))) { dims = d; break; }
            }

        using var decoded = Decode(codec, dims) ?? (dims.Width != info.Width ? Decode(codec, new SKSizeI(info.Width, info.Height)) : null);
        if (decoded is null) return null;

        using var oriented = Orient(decoded, origin);
        using var full = FitWithin(oriented, MaxOutputSide);
        using var thumb = FitWithin(full, ThumbSide);
        var thumbBytes = Encode(thumb, 80);
        if (thumbBytes is null) return null;

        if (animatedGif)
            return new SanitizedImage(bytes, "image/gif", oriented.Width, oriented.Height, thumbBytes, thumb.Width, thumb.Height);

        var imageBytes = Encode(full, 85);
        return imageBytes is null ? null : new SanitizedImage(imageBytes, "image/webp", full.Width, full.Height, thumbBytes, thumb.Width, thumb.Height);
    }

    private static SKBitmap? Decode(SKCodec codec, SKSizeI size)
    {
        var info = new SKImageInfo(size.Width, size.Height, SKImageInfo.PlatformColorType, SKAlphaType.Premul);
        var bmp = new SKBitmap(info);
        // Faqat birinchi kadr; kesilgan fayl (IncompleteInput) ham rad etiladi
        var r = codec.GetPixels(info, bmp.GetPixels(), new SKCodecOptions(0));
        if (r == SKCodecResult.Success) return bmp;
        bmp.Dispose();
        return null;
    }

    /// <summary>EXIF yo'nalishi: piksellarni ko'rinadigan holatga keltiradi (natijada yo'nalish metama'lumoti kerak emas).</summary>
    internal static SKBitmap Orient(SKBitmap src, SKEncodedOrigin origin)
    {
        float w = src.Width, h = src.Height;
        var swap = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        // x' = ScaleX*x + SkewX*y + TransX ; y' = SkewY*x + ScaleY*y + TransY
        SKMatrix? m = origin switch
        {
            SKEncodedOrigin.TopRight => new SKMatrix(-1, 0, w, 0, 1, 0, 0, 0, 1),
            SKEncodedOrigin.BottomRight => new SKMatrix(-1, 0, w, 0, -1, h, 0, 0, 1),
            SKEncodedOrigin.BottomLeft => new SKMatrix(1, 0, 0, 0, -1, h, 0, 0, 1),
            SKEncodedOrigin.LeftTop => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),
            SKEncodedOrigin.RightTop => new SKMatrix(0, -1, h, 1, 0, 0, 0, 0, 1),
            SKEncodedOrigin.RightBottom => new SKMatrix(0, -1, h, -1, 0, w, 0, 0, 1),
            SKEncodedOrigin.LeftBottom => new SKMatrix(0, 1, 0, -1, 0, w, 0, 0, 1),
            _ => null,
        };
        if (m is null) return src.Copy();
        var dst = new SKBitmap(new SKImageInfo(swap ? src.Height : src.Width, swap ? src.Width : src.Height, src.ColorType, src.AlphaType));
        using var canvas = new SKCanvas(dst);
        canvas.Clear(SKColors.Transparent);
        canvas.SetMatrix(m.Value);
        canvas.DrawBitmap(src, 0, 0, new SKSamplingOptions(SKFilterMode.Nearest)); // 90° burilish — interpolyatsiya kerak emas
        canvas.Flush();
        return dst;
    }

    private static SKBitmap FitWithin(SKBitmap src, int maxSide)
    {
        var longSide = Math.Max(src.Width, src.Height);
        if (longSide <= maxSide) return src.Copy();
        var k = (double)maxSide / longSide;
        var w = Math.Max(1, (int)Math.Round(src.Width * k));
        var h = Math.Max(1, (int)Math.Round(src.Height * k));
        return src.Resize(new SKImageInfo(w, h, src.ColorType, src.AlphaType), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear))
            ?? throw new InvalidOperationException("Rasmni kichraytirib bo'lmadi");
    }

    private static byte[]? Encode(SKBitmap bmp, int quality)
    {
        using var image = SKImage.FromBitmap(bmp);
        using var enc = image.Encode(SKEncodedImageFormat.Webp, quality);
        return enc?.ToArray();
    }

    public void Dispose() => _gate.Dispose();
}
