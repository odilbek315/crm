using System.Security.Cryptography;
using System.Text;

namespace Crm.Modules.Identity;

/// <summary>RFC 6238 TOTP (HMAC-SHA1, 30 s, 6 raqam), RFC 4648 base32.</summary>
public static class Totp
{
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    public static byte[] NewSecret() => RandomNumberGenerator.GetBytes(20);

    public static string Base32(byte[] data)
    {
        var sb = new StringBuilder();
        int buffer = 0, bits = 0;
        foreach (var b in data)
        {
            buffer = (buffer << 8) | b; bits += 8;
            while (bits >= 5) { sb.Append(Alphabet[(buffer >> (bits - 5)) & 31]); bits -= 5; }
        }
        if (bits > 0) sb.Append(Alphabet[(buffer << (5 - bits)) & 31]);
        return sb.ToString();
    }

    public static string Code(byte[] secret, long step)
    {
        Span<byte> msg = stackalloc byte[8];
        for (var i = 7; i >= 0; i--) { msg[i] = (byte)(step & 0xff); step >>= 8; }
        var h = HMACSHA1.HashData(secret, msg);
        var o = h[^1] & 0x0f;
        var bin = ((h[o] & 0x7f) << 24) | (h[o + 1] << 16) | (h[o + 2] << 8) | h[o + 3];
        return (bin % 1_000_000).ToString("D6");
    }

    public static long CurrentStep(DateTimeOffset now) => now.ToUnixTimeSeconds() / 30;

    /// <summary>Mos kelgan qadamni qaytaradi (±1 oyna), aks holda null.</summary>
    public static long? Verify(byte[] secret, string code, DateTimeOffset now)
    {
        if (code.Length != 6 || !code.All(char.IsAsciiDigit)) return null;
        var cur = CurrentStep(now);
        for (var s = cur - 1; s <= cur + 1; s++)
            if (CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Code(secret, s)), Encoding.ASCII.GetBytes(code))) return s;
        return null;
    }

    public static string OtpAuthUri(string issuer, string account, byte[] secret) =>
        $"otpauth://totp/{Uri.EscapeDataString(issuer)}:{Uri.EscapeDataString(account)}?secret={Base32(secret)}&issuer={Uri.EscapeDataString(issuer)}&digits=6&period=30";
}

/// <summary>Sirlarni (TOTP kaliti) AES-GCM bilan shifrlaydi. Kalit muhitdan keladi.</summary>
public sealed class DataProtector(AuthOptions o) : Crm.SharedKernel.ISecretProtector
{
    // Maqsad bo'yicha alohida kalit (HKDF): TOTP sirlari va integratsiya kalitlari bir-birining kaliti bilan ochilmaydi.
    private byte[] SubKey(string purpose) =>
        HKDF.DeriveKey(HashAlgorithmName.SHA256, Encoding.UTF8.GetBytes(o.DataKey), 32, info: Encoding.UTF8.GetBytes("crm:" + purpose));

    public byte[] Protect(string purpose, Guid orgId, byte[] plain)
    {
        var nonce = RandomNumberGenerator.GetBytes(12);
        var tag = new byte[16]; var ct = new byte[plain.Length];
        using var g = new AesGcm(SubKey(purpose), 16);
        g.Encrypt(nonce, plain, ct, tag, orgId.ToByteArray()); // boshqa korxona yozuviga ko'chirilgan shifr ochilmaydi
        return [.. nonce, .. tag, .. ct];
    }

    public byte[] Unprotect(string purpose, Guid orgId, byte[] blob)
    {
        var nonce = blob[..12]; var tag = blob[12..28]; var ct = blob[28..];
        var plain = new byte[ct.Length];
        using var g = new AesGcm(SubKey(purpose), 16);
        g.Decrypt(nonce, ct, tag, plain, orgId.ToByteArray());
        return plain;
    }

    private byte[] Key => SHA256.HashData(Encoding.UTF8.GetBytes(o.DataKey));

    public byte[] Protect(byte[] plain)
    {
        var nonce = RandomNumberGenerator.GetBytes(12);
        var tag = new byte[16]; var ct = new byte[plain.Length];
        using var g = new AesGcm(Key, 16);
        g.Encrypt(nonce, plain, ct, tag);
        return [.. nonce, .. tag, .. ct];
    }

    public byte[] Unprotect(byte[] blob)
    {
        var nonce = blob[..12]; var tag = blob[12..28]; var ct = blob[28..];
        var plain = new byte[ct.Length];
        using var g = new AesGcm(Key, 16);
        g.Decrypt(nonce, ct, tag, plain);
        return plain;
    }
}
