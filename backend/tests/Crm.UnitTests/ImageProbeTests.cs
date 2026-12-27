using Crm.Modules.Identity;

namespace Crm.UnitTests;

public class ImageProbeTests
{
    [Fact]
    public void Reads_png_header()
    {
        byte[] b = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R', 0, 0, 1, 0, 0, 0, 0, 200, 8, 0, 0, 0, 0];
        Assert.Equal(new ImageProbe.Info("image/png", 256, 200), ImageProbe.Probe(b));
    }

    [Fact]
    public void Reads_jpeg_sof_after_other_segments()
    {
        byte[] b = [0xFF, 0xD8, 0xFF, 0xE1, 0x00, 0x04, 0xAA, 0xBB, 0xFF, 0xFF, 0xC2, 0x00, 0x0B, 0x08, 0x01, 0x2C, 0x02, 0x58, 0x01, 0x01, 0x11, 0x00];
        Assert.Equal(new ImageProbe.Info("image/jpeg", 600, 300), ImageProbe.Probe(b));
    }

    [Fact]
    public void Reads_webp_lossless_and_rejects_animation()
    {
        var l = new byte[30];
        "RIFF"u8.CopyTo(l); "WEBP"u8.CopyTo(l.AsSpan(8)); "VP8L"u8.CopyTo(l.AsSpan(12));
        l[20] = 0x2F;
        // width-1 = 99 (14 bit), height-1 = 49
        var bits = 99 | (49 << 14);
        l[21] = (byte)bits; l[22] = (byte)(bits >> 8); l[23] = (byte)(bits >> 16); l[24] = (byte)(bits >> 24);
        Assert.Equal(new ImageProbe.Info("image/webp", 100, 50), ImageProbe.Probe(l));

        var x = new byte[30];
        "RIFF"u8.CopyTo(x); "WEBP"u8.CopyTo(x.AsSpan(8)); "VP8X"u8.CopyTo(x.AsSpan(12));
        x[20] = 0x02; // animatsiya
        Assert.Null(ImageProbe.Probe(x));
    }

    [Theory]
    [InlineData(new byte[0])]
    [InlineData(new byte[] { 0x89, 0x50, 0x4E, 0x47 })]
    [InlineData(new byte[] { 0xFF, 0xD8, 0xFF, 0xC0, 0x00 })]
    [InlineData(new byte[] { 0xFF, 0xD8, 0xFF, 0xDA, 0x00, 0x04, 0, 0 })]
    [InlineData(new byte[] { 0x3C, 0x73, 0x76, 0x67, 0x3E })] // <svg>
    [InlineData(new byte[] { 0x47, 0x49, 0x46, 0x38, 0x39, 0x61 })] // GIF89a — qabul qilinmaydi
    public void Rejects_truncated_and_foreign_formats(byte[] b) => Assert.Null(ImageProbe.Probe(b));
}
