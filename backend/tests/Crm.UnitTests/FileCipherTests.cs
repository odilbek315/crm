using System.Security.Cryptography;
using Crm.Infrastructure.Uploads;

namespace Crm.UnitTests;

public class FileCipherTests
{
    private static readonly byte[] Key = RandomNumberGenerator.GetBytes(32);
    private static readonly byte[] Aad = "orgs/abc/chat/123"u8.ToArray();
    private const int C = FileCipher.ChunkSize;

    private static async Task<byte[]> Encrypt(byte[] plain, byte[]? key = null, byte[]? aad = null)
    {
        using var o = new MemoryStream();
        await FileCipher.EncryptAsync(new MemoryStream(plain), o, key ?? Key, aad ?? Aad, CancellationToken.None);
        return o.ToArray();
    }

    private static async Task<byte[]> DecryptAsync(byte[] enc, byte[]? key = null, byte[]? aad = null)
    {
        await using var d = FileCipher.OpenDecrypt(new MemoryStream(enc), key ?? Key, aad ?? Aad);
        using var o = new MemoryStream();
        await d.CopyToAsync(o, 7_777); // bo'lak chegarasiga to'g'ri kelmaydigan bufer
        return o.ToArray();
    }

    private static byte[] DecryptSync(byte[] enc)
    {
        using var d = FileCipher.OpenDecrypt(new MemoryStream(enc), Key, Aad);
        using var o = new MemoryStream();
        var buf = new byte[1000];
        int n;
        while ((n = d.Read(buf, 0, buf.Length)) > 0) o.Write(buf, 0, n);
        return o.ToArray();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(C - 1)]
    [InlineData(C)]
    [InlineData(C + 1)]
    [InlineData(3 * C)]
    [InlineData(5_000_000)]
    public async Task Roundtrip_sync_and_async_with_exact_length(int size)
    {
        var plain = RandomNumberGenerator.GetBytes(size);
        var enc = await Encrypt(plain);
        Assert.Equal(FileCipher.EncryptedLength(size), enc.Length);
        Assert.Equal("CRMF"u8.ToArray(), enc[..4]);
        Assert.Equal(1, enc[4]);
        Assert.Equal(plain, await DecryptAsync(enc));
        Assert.Equal(plain, DecryptSync(enc));
    }

    [Fact]
    public async Task Same_plaintext_encrypts_differently_and_stream_is_forward_only()
    {
        var plain = new byte[1000];
        Assert.NotEqual(await Encrypt(plain), await Encrypt(plain));
        using var d = FileCipher.OpenDecrypt(new MemoryStream(await Encrypt(plain)), Key, Aad);
        Assert.True(d.CanRead);
        Assert.False(d.CanSeek);
        Assert.False(d.CanWrite);
        Assert.Throws<NotSupportedException>(() => d.Length);
        Assert.Throws<NotSupportedException>(() => d.Seek(0, SeekOrigin.Begin));
    }

    [Fact]
    public void Lengths_are_exact()
    {
        Assert.Equal(17 + 16, FileCipher.EncryptedLength(0));
        Assert.Equal(17 + C + 16 + 16, FileCipher.EncryptedLength(C)); // to'liq bo'lak + bo'sh oxirgi bo'lak
        Assert.Equal(17 + C + 1 + 32, FileCipher.EncryptedLength(C + 1));
    }

    public static TheoryData<int, string> TamperOffsets => new()
    {
        { 0, "magic" }, { 4, "versiya" }, { 5, "nonce" }, { 16, "nonce oxiri" }, { 17, "1-bo'lak shifr matni" },
        { 17 + C - 1, "1-bo'lak oxiri" }, { 17 + C + 5, "1-bo'lak tegi" }, { 17 + C + 16 + 3, "oxirgi bo'lak" },
    };

    [Theory, MemberData(nameof(TamperOffsets))]
    public async Task Any_flipped_bit_is_detected(int offset, string what)
    {
        var enc = await Encrypt(RandomNumberGenerator.GetBytes(C + 100));
        enc[offset] ^= 0x01;
        await Assert.ThrowsAnyAsync<CryptographicException>(() => DecryptAsync(enc));
        Assert.ThrowsAny<CryptographicException>(() => DecryptSync(enc));
        _ = what;
    }

    [Fact]
    public async Task Reordered_chunks_are_detected()
    {
        var enc = await Encrypt(RandomNumberGenerator.GetBytes(3 * C + 10));
        const int Block = C + 16;
        var swapped = (byte[])enc.Clone();
        enc.AsSpan(17, Block).CopyTo(swapped.AsSpan(17 + Block));
        enc.AsSpan(17 + Block, Block).CopyTo(swapped.AsSpan(17));
        await Assert.ThrowsAnyAsync<CryptographicException>(() => DecryptAsync(swapped));
        // o'rta bo'lak tashlab yuborilgan
        var dropped = enc[..17].Concat(enc[(17 + Block)..]).ToArray();
        await Assert.ThrowsAnyAsync<CryptographicException>(() => DecryptAsync(dropped));
    }

    [Theory]
    [InlineData(2 * C)]      // oxirgi bo'lak bo'sh: uni olib tashlash
    [InlineData(2 * C + 50)] // oxirgi bo'lak 50 bayt
    public async Task Truncation_is_detected(int size)
    {
        var enc = await Encrypt(RandomNumberGenerator.GetBytes(size));
        var lastLen = size % C + 16;
        await Assert.ThrowsAnyAsync<CryptographicException>(() => DecryptAsync(enc[..^lastLen])); // butun oxirgi bo'lak yo'q
        await Assert.ThrowsAnyAsync<CryptographicException>(() => DecryptAsync(enc[..^1]));
        await Assert.ThrowsAnyAsync<CryptographicException>(() => DecryptAsync(enc[..10]));       // sarlavha ham to'liq emas
        await Assert.ThrowsAnyAsync<CryptographicException>(() => DecryptAsync([]));
        await Assert.ThrowsAnyAsync<CryptographicException>(() => DecryptAsync([.. enc, 0]));    // oxirida ortiqcha bayt
    }

    [Fact]
    public async Task Wrong_key_or_aad_is_detected()
    {
        var enc = await Encrypt("maxfiy shartnoma"u8.ToArray());
        await Assert.ThrowsAnyAsync<CryptographicException>(() => DecryptAsync(enc, key: RandomNumberGenerator.GetBytes(32)));
        await Assert.ThrowsAnyAsync<CryptographicException>(() => DecryptAsync(enc, aad: "orgs/abc/chat/124"u8.ToArray()));
        await Assert.ThrowsAnyAsync<CryptographicException>(() => DecryptAsync(enc, aad: []));
        Assert.Equal("maxfiy shartnoma"u8.ToArray(), await DecryptAsync(enc));
    }

    [Fact]
    public async Task Key_must_be_32_bytes()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => FileCipher.EncryptAsync(new MemoryStream(), new MemoryStream(), new byte[16], default, CancellationToken.None));
        Assert.Throws<ArgumentException>(() => FileCipher.OpenDecrypt(new MemoryStream(), new byte[31], default));
    }

    [Fact]
    public async Task Disposing_decrypt_stream_disposes_inner_stream()
    {
        var inner = new MemoryStream(await Encrypt([1, 2, 3]));
        var d = FileCipher.OpenDecrypt(inner, Key, Aad);
        await d.DisposeAsync();
        Assert.False(inner.CanRead);
        Assert.False(d.CanRead);
    }
}
