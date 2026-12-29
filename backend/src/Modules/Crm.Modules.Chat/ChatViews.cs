using System.Globalization;
using System.Text;
using Npgsql;

namespace Crm.Modules.Chat;

public sealed record ReplyPreview(long Id, Guid SenderId, string Snippet, bool Deleted, string Kind, int Attachments, int Images);
public sealed record AttachmentView(Guid Id, string Kind, string Name, string ContentType, long Size, int? Width, int? Height, bool HasThumb);
public sealed record ReactionView(string Emoji, List<Guid> UserIds);
public sealed record PollOptionView(string Text, int? Votes, List<Guid>? Voters);
/// <summary>Natija (soni, to'g'ri javob, izoh) faqat ovoz bergan yoki yopilgan so'rovnomada ko'rinadi (muallif ham avval ovoz beradi); anonimda ovoz berganlar ro'yxati hech qachon.</summary>
public sealed record PollView(string Kind, bool Anonymous, bool Multiple, List<PollOptionView> Options, int? TotalVoters, List<int> MyVotes,
    int? CorrectOption, string? Explanation, DateTimeOffset? ClosesAt, bool Closed);

public sealed record MessageView(long Id, Guid ConversationId, Guid SenderId, string Body, long? ReplyTo, DateTimeOffset CreatedAt, DateTimeOffset? EditedAt, bool Deleted,
    string Kind, ReplyPreview? Reply, List<AttachmentView> Attachments, List<ReactionView> Reactions, PollView? Poll, SystemEvent? System = null);

/// <summary>
/// Tizim xabari (kind = "system"): kim (SenderId) nima qildi. Matn bazada shifrlangan JSON. Turlari: created, added, removed, left, joined,
/// admin, unadmin, promoted, title, description, photo, photo_removed, settings, archived, unarchived, pinned.
/// Users — tegishli a'zolar (qo'shilgan, chiqarilgan, admin bo'lgan); Text — yangi nom; Ref — qadalgan xabar.
/// </summary>
public sealed record SystemEvent(string Type, List<Guid> Users, string? Text = null, long? Ref = null)
{
    private static readonly System.Text.Json.JsonSerializerOptions Json = new(System.Text.Json.JsonSerializerDefaults.Web);
    public static readonly HashSet<string> Types = ["created", "added", "removed", "left", "joined", "admin", "unadmin", "promoted", "title", "description",
        "photo", "photo_removed", "settings", "archived", "unarchived", "pinned"];
    public string ToJson() => System.Text.Json.JsonSerializer.Serialize(this, Json);
    public static SystemEvent? Parse(string json)
    {
        try
        {
            var e = System.Text.Json.JsonSerializer.Deserialize<SystemEvent>(json, Json);
            return e is not null && Types.Contains(e.Type) ? e with { Users = e.Users ?? [] } : null;
        }
        catch (System.Text.Json.JsonException) { return null; }
    }
}

/// <summary>Bazadan o'qilgan xom xabar (matn hali shifrlangan).</summary>
internal sealed record MessageRow(long Id, Guid ConversationId, Guid SenderId, byte[] BodyEnc, long? ReplyTo, DateTimeOffset CreatedAt, DateTimeOffset? EditedAt, bool Deleted, string Kind)
{
    public const string Columns = "m.id, m.conversation_id, m.sender_id, m.body_enc, m.reply_to, m.created_at, m.edited_at, m.deleted_at is not null, m.kind";

    public static MessageRow Read(NpgsqlDataReader r) => new(r.GetInt64(0), r.GetGuid(1), r.GetGuid(2), (byte[])r[3], r.IsDBNull(4) ? null : r.GetInt64(4),
        r.GetFieldValue<DateTimeOffset>(5), r.IsDBNull(6) ? null : r.GetFieldValue<DateTimeOffset>(6), r.GetBoolean(7), r.GetString(8));
}

/// <summary>Reaksiya uchun faqat bitta emoji (bitta grafema, faqat emoji kod nuqtalari). Matn, belgilar, ko'rinmas boshqaruv belgilar rad etiladi.</summary>
public static class EmojiRules
{
    public static bool IsEmoji(string? s)
    {
        if (string.IsNullOrEmpty(s) || s.Length > 32 || new StringInfo(s).LengthInTextElements != 1) return false;
        var pictographic = false; var keycap = false; var regional = 0;
        foreach (var r in s.EnumerateRunes())
        {
            var v = r.Value;
            if (v is 0x200D or 0xFE0F or 0xFE0E) continue;                 // ZWJ, variant tanlovchilar
            if (v == 0x20E3) { keycap = true; continue; }                   // 1️⃣ kabi
            if (v is >= 0x1F3FB and <= 0x1F3FF) continue;                  // teri rangi
            if (v is >= 0xE0020 and <= 0xE007F) continue;                  // bayroq teglari (🏴 ichidagi)
            if (v is >= 0x1F1E6 and <= 0x1F1FF) { regional++; continue; }  // bayroqlar
            if (v is >= '0' and <= '9' or '#' or '*') continue;              // faqat keycap bilan (pastda)
            var cat = Rune.GetUnicodeCategory(r);
            // So (🙂 ❤ ✅) yoki ASCII bo'lmagan matematik belgilar (↔ ⤴) yoki emoji sifatida ishlatiladigan alohida belgilar (‼ ⁉ ℹ 〰 〽 © ®)
            if (cat == UnicodeCategory.OtherSymbol || (cat == UnicodeCategory.MathSymbol && v > 0x2000) || v is 0x203C or 0x2049 or 0x2139 or 0x3030 or 0x303D or 0xA9 or 0xAE)
            { pictographic = true; continue; }
            return false;
        }
        var digits = s.EnumerateRunes().Any(r => r.Value is >= '0' and <= '9' or '#' or '*');
        if (digits && !keycap) return false;
        return pictographic || keycap || regional == 2;
    }
}
