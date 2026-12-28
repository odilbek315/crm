using System.Security.Cryptography;
using System.Text;

namespace Crm.Modules.Chat;

public sealed class ChatOptions
{
    public string DataKey { get; set; } = "";
    public string[] AllowedOrigins { get; set; } = [];
    public int MaxMessageChars { get; set; } = 4000;
    public int MaxConnectionsPerUser { get; set; } = 5;
    public int RevalidateSeconds { get; set; } = 20;
    public int SendsPerWindow { get; set; } = 30;
    public int SendWindowSeconds { get; set; } = 10;
    /// <summary>Bitta foydalanuvchining bitta suhbatdagi yuborilmagan fayllari chegarasi.</summary>
    public int MaxPendingAttachments { get; set; } = 30;
    /// <summary>Daqiqasiga yuklashlar (foydalanuvchi bo'yicha).</summary>
    public int UploadsPerMinute { get; set; } = 40;
}

/// <summary>
/// Xabarlar bazada AES-GCM bilan shifrlangan holda saqlanadi. Kalit har korxona uchun alohida (HKDF), AAD = suhbat id'si:
/// bir suhbat shifrlangan matnini boshqasiga ko'chirib bo'lmaydi. Bu serverda saqlash shifrlashi (E2E emas): baza nusxasi o'g'irlansa ham matn o'qilmaydi.
/// </summary>
public sealed class ChatCrypto(ChatOptions o)
{
    private byte[] KeyFor(Guid orgId) =>
        HKDF.DeriveKey(HashAlgorithmName.SHA256, SHA256.HashData(Encoding.UTF8.GetBytes(o.DataKey)), 32, salt: orgId.ToByteArray(), info: "crm-chat-v1"u8.ToArray());

    /// <summary>Chat fayllari uchun alohida kalit (matn kalitidan mustaqil). AAD — biriktirma id'si.</summary>
    public byte[] FileKey(Guid orgId) =>
        HKDF.DeriveKey(HashAlgorithmName.SHA256, SHA256.HashData(Encoding.UTF8.GetBytes(o.DataKey)), 32, salt: orgId.ToByteArray(), info: "crm-chat-file-v1"u8.ToArray());

    /// <summary>So'rovnomadagi ovoz beruvchi kaliti: HMAC(korxona kaliti, so'rovnoma + foydalanuvchi). Kalit bazada yo'q — anonim ovozlarni
    /// baza nusxasi yoki to'g'ridan-to'g'ri SQL orqali foydalanuvchiga bog'lab bo'lmaydi.</summary>
    public byte[] Voter(Guid orgId, long pollMessageId, Guid userId)
    {
        var key = HKDF.DeriveKey(HashAlgorithmName.SHA256, SHA256.HashData(Encoding.UTF8.GetBytes(o.DataKey)), 32, salt: orgId.ToByteArray(), info: "crm-chat-voter-v1"u8.ToArray());
        Span<byte> data = stackalloc byte[24];
        BitConverter.TryWriteBytes(data[..8], pollMessageId);
        userId.TryWriteBytes(data[8..]);
        return HMACSHA256.HashData(key, data);
    }

    public byte[] Encrypt(Guid orgId, Guid conversationId, string text)
    {
        var nonce = RandomNumberGenerator.GetBytes(12);
        var plain = Encoding.UTF8.GetBytes(text);
        var ct = new byte[plain.Length]; var tag = new byte[16];
        using var g = new AesGcm(KeyFor(orgId), 16);
        g.Encrypt(nonce, plain, ct, tag, conversationId.ToByteArray());
        return [.. nonce, .. tag, .. ct];
    }

    public string Decrypt(Guid orgId, Guid conversationId, byte[] blob)
    {
        try
        {
            var plain = new byte[blob.Length - 28];
            using var g = new AesGcm(KeyFor(orgId), 16);
            g.Decrypt(blob[..12], blob[28..], blob[12..28], plain, conversationId.ToByteArray());
            return Encoding.UTF8.GetString(plain);
        }
        catch (CryptographicException) { return ""; } // buzilgan/begona yozuv: matn chiqarilmaydi
    }
}
