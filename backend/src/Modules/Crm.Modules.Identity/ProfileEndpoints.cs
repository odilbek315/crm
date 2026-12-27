using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Crm.Infrastructure.Storage;
using Crm.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;

namespace Crm.Modules.Identity;

/// <summary>null — o'zgarmaydi; "" — tozalaydi (ism bundan mustasno: ismni bo'sh qilib bo'lmaydi).</summary>
/// <summary>OrgId — forma qaysi korxona uchun ochilgan (boshqa oynada korxona almashgan bo'lsa, ma'lumot boshqasiga yozilmasin).</summary>
public sealed record ProfilePatch(string? Name, string? About, string? JobTitle, string? Phone, bool? PhoneVisible, Guid? OrgId = null);
public sealed record EmailChangeRequest(string? NewEmail, string? Password, string? Code);

/// <summary>
/// Profil: o'z ma'lumotlari, rasm, email almashtirish. Rasm faqat o'zi va joriy korxonadagi hamkasblarga ko'rinadi.
/// </summary>
public static partial class ProfileEndpoints
{
    /// <summary>Rasm fayli chegarasi. Brauzer rasmni 512×512 ga kichraytirib yuboradi (odatda 30–150 KB).</summary>
    public const int MaxAvatarBytes = 1024 * 1024 - 1024;
    public const int MaxAvatarSide = 2048;
    private const int EmailChangeMinutes = 24 * 60;

    public static void MapProfile(this IEndpointRouteBuilder api)
    {
        api.MapGet("/me/profile", Get).RequireAuthorization();
        api.MapPatch("/me/profile", Patch).RequireAuthorization();
        api.MapPut("/me/avatar", PutAvatar).RequireAuthorization().RequireRateLimiting("upload");
        api.MapDelete("/me/avatar", DeleteAvatar).RequireAuthorization();
        api.MapGet("/users/{id:guid}/avatar", GetAvatar).RequireAuthorization();
        api.MapPost("/auth/email-change", RequestEmailChange).RequireAuthorization().RequireRateLimiting("auth");
        api.MapDelete("/auth/email-change", CancelEmailChange).RequireAuthorization();
        api.MapPost("/auth/email-change/confirm", ConfirmEmailChange).RequireRateLimiting("auth");
    }

    /// <summary>Rasm versiyasi (URL'da ?v= — rasm almashsa brauzer keshi eskisini ko'rsatmaydi). Rasm yo'q — null.</summary>
    public static long? AvatarVersion(DateTimeOffset? at) => at?.ToUnixTimeMilliseconds();

    private static Guid? Claim(ClaimsPrincipal u, string t) => Guid.TryParse(u.FindFirstValue(t), out var g) ? g : null;
    private static IResult Problem(int status, string title, string? code = null) => Results.Json(new { title, status, code }, statusCode: status);
    private static string? Ip(HttpContext h) => h.Connection.RemoteIpAddress?.ToString();

    // ---------- tekshiruvlar ----------
    /// <summary>
    /// Boshqaruv belgilari (ko'p qatorli matnda yangi qatordan tashqari), ko'rinmas "format" belgilari (yo'nalish, nol kenglikdagi,
    /// U+FEFF, teglar) va qator/xatboshi ajratgichlari taqiqlanadi — ko'rinmas yoki aldamchi ismlar bo'lmasin. Ko'p qatorli matnda
    /// emoji birikmalari uchun U+200D/U+200C ruxsat.
    /// </summary>
    internal static bool CleanText(string s, bool allowNewlines)
    {
        foreach (var r in s.EnumerateRunes())
        {
            var cat = System.Text.Rune.GetUnicodeCategory(r);
            if (cat == System.Globalization.UnicodeCategory.Control && !(allowNewlines && r.Value is '\n' or '\r' or '\t')) return false;
            if (cat is System.Globalization.UnicodeCategory.LineSeparator or System.Globalization.UnicodeCategory.ParagraphSeparator) return false;
            if (cat == System.Globalization.UnicodeCategory.Format && !(allowNewlines && r.Value is 0x200D or 0x200C)) return false;
        }
        return true;
    }

    /// <summary>Oddiy manzil: qo'shtirnoq, bo'shliq, ikkinchi "@" yo'q (xat matniga begona matn kirmasin).</summary>
    [GeneratedRegex(@"^[A-Za-z0-9._%+\-]+@[A-Za-z0-9\-]+(\.[A-Za-z0-9\-]+)*\.[A-Za-z]{2,}$")]
    internal static partial Regex PlainEmailRe();

    [GeneratedRegex(@"^\+?[0-9(][0-9 ()\-]{5,30}$")]
    private static partial Regex PhoneRe();

    /// <summary>Telefon: raqamlar, bo'shliq, qavs, tire; boshida "+" yoki "(" bo'lishi mumkin; 7–15 raqam.</summary>
    internal static bool ValidPhone(string p) => p.Length <= 32 && PhoneRe().IsMatch(p) && p.Count(char.IsAsciiDigit) is >= 7 and <= 15;

    private static object View(ProfileRow p) => new
    {
        id = p.Id,
        email = p.Email,
        name = p.Name,
        about = p.About,
        avatarV = AvatarVersion(p.AvatarUpdatedAt),
        mfaEnabled = p.MfaEnabled,
        org = p.Org is { } o ? new { orgId = o.OrgId, jobTitle = o.JobTitle, phone = o.Phone, phoneVisible = o.PhoneVisible } : null,
        pendingEmail = p.PendingEmail is { } e ? new { email = e.Email, expiresAt = e.ExpiresAt } : null,
    };

    private static async Task<IResult> Get(ClaimsPrincipal u, ProfileStore s, CancellationToken ct)
    {
        var uid = Claim(u, "sub"); if (uid is null) return Problem(401, "Autentifikatsiya kerak");
        var p = await s.Get(uid.Value, Claim(u, "org"), ct);
        return p is null ? Problem(401, "Autentifikatsiya kerak") : Results.Ok(View(p));
    }

    private static async Task<IResult> Patch(ProfilePatch req, ClaimsPrincipal u, HttpContext h, ProfileStore s, CancellationToken ct)
    {
        var uid = Claim(u, "sub"); if (uid is null) return Problem(401, "Autentifikatsiya kerak");
        var org = Claim(u, "org");
        var changed = new List<string>();

        string? name = null;
        if (req.Name is not null)
        {
            name = req.Name.Trim();
            if (name.Length is < 1 or > 100 || !CleanText(name, false)) return Problem(400, "Ism 1–100 belgi bo'lishi kerak", "invalid_name");
            changed.Add("name");
        }
        string? about = null;
        if (req.About is not null)
        {
            about = req.About.Trim();
            if (about.Length > 500 || !CleanText(about, true)) return Problem(400, "\"O'zim haqimda\" ko'pi bilan 500 belgi", "invalid_about");
            if (about.Length == 0) about = null;
            changed.Add("about");
        }
        string? title = null;
        if (req.JobTitle is not null)
        {
            title = req.JobTitle.Trim();
            if (title.Length > 100 || !CleanText(title, false)) return Problem(400, "Lavozim ko'pi bilan 100 belgi", "invalid_job_title");
            if (title.Length == 0) title = null;
            changed.Add("jobTitle");
        }
        string? phone = null;
        if (req.Phone is not null)
        {
            phone = Regex.Replace(req.Phone.Trim(), @"\s+", " ");
            if (phone.Length == 0) phone = null;
            else if (!ValidPhone(phone)) return Problem(400, "Telefon raqami noto'g'ri", "invalid_phone");
            changed.Add("phone");
        }
        if (req.PhoneVisible is not null) changed.Add("phoneVisible");

        var orgFields = req.JobTitle is not null || req.Phone is not null || req.PhoneVisible is not null;
        if (orgFields && org is null) return Problem(400, "Lavozim va telefon korxona tanlanganda saqlanadi", "no_org");
        if (orgFields && req.OrgId is { } formOrg && formOrg != org)
            return Problem(409, "Boshqa oynada korxona almashtirilgan. Sahifani yangilang.", "org_changed");
        if (changed.Count > 0 && !await s.Update(uid.Value, org, name, about, req.About is not null, title, req.JobTitle is not null,
                phone, req.Phone is not null, req.PhoneVisible, changed, Ip(h), ct))
            return Problem(403, "Bu korxonaga a'zo emassiz", "not_member");
        var p = await s.Get(uid.Value, org, ct);
        return p is null ? Problem(401, "Autentifikatsiya kerak") : Results.Ok(View(p));
    }

    // ---------- rasm ----------
    /// <summary>
    /// Rasm tanasi to'g'ridan-to'g'ri (multipart emas), Content-Type: image/jpeg|png|webp. Fayl ichidagi haqiqiy tur e'lon
    /// qilingani bilan mos bo'lishi va o'lchami 32…2048 px bo'lishi shart. Eski rasm fayli yangisi yozilgandan keyin o'chiriladi.
    /// </summary>
    private static async Task<IResult> PutAvatar(ClaimsPrincipal u, HttpContext h, ProfileStore s, IFileStorage storage, ILoggerFactory lf, CancellationToken ct)
    {
        var uid = Claim(u, "sub"); if (uid is null) return Problem(401, "Autentifikatsiya kerak");
        var declared = (h.Request.ContentType ?? "").Split(';')[0].Trim().ToLowerInvariant();
        if (declared is not ("image/jpeg" or "image/png" or "image/webp"))
            return Problem(415, "Faqat JPEG, PNG yoki WebP rasm", "unsupported_type");
        if (h.Request.ContentLength is > MaxAvatarBytes) return Problem(413, "Rasm hajmi 1 MB dan oshmasin", "too_large");

        byte[] bytes;
        using (var ms = new MemoryStream())
        {
            var buf = new byte[16 * 1024];
            int n;
            while ((n = await h.Request.Body.ReadAsync(buf, ct)) > 0)
            {
                if (ms.Length + n > MaxAvatarBytes) return Problem(413, "Rasm hajmi 1 MB dan oshmasin", "too_large");
                ms.Write(buf, 0, n);
            }
            bytes = ms.ToArray();
        }
        var info = ImageProbe.Probe(bytes);
        if (info is null || info.ContentType != declared) return Problem(400, "Fayl rasm emas yoki buzilgan", "invalid_image");
        if (info.Width is < 32 or > MaxAvatarSide || info.Height is < 32 or > MaxAvatarSide)
            return Problem(400, $"Rasm o'lchami 32–{MaxAvatarSide} px bo'lishi kerak", "invalid_dimensions");

        var key = StorageKeys.NewAvatar(uid.Value);
        using (var content = new MemoryStream(bytes, writable: false))
            await storage.PutAsync(key, content, bytes.Length, info.ContentType, ct);
        var (ok, old) = await s.SetAvatar(uid.Value, key, info.ContentType, ct);
        var log = lf.CreateLogger("Crm.Profile");
        if (!ok) { await TryDelete(storage, key, log); return Problem(401, "Autentifikatsiya kerak"); }
        if (old is not null) await TryDelete(storage, old, log);
        var p = await s.Get(uid.Value, Claim(u, "org"), ct);
        return Results.Ok(new { avatarV = AvatarVersion(p?.AvatarUpdatedAt) });
    }

    private static async Task<IResult> DeleteAvatar(ClaimsPrincipal u, ProfileStore s, IFileStorage storage, ILoggerFactory lf, CancellationToken ct)
    {
        var uid = Claim(u, "sub"); if (uid is null) return Problem(401, "Autentifikatsiya kerak");
        var old = await s.ClearAvatar(uid.Value, ct);
        if (old is not null) await TryDelete(storage, old, lf.CreateLogger("Crm.Profile"));
        return Results.NoContent();
    }

    internal static async Task TryDelete(IFileStorage storage, string key, ILogger log)
    {
        try { await storage.DeleteAsync(key, CancellationToken.None); }
        catch (Exception e) { log.LogWarning(e, "Profil rasmi fayli o'chirilmadi"); }
    }

    /// <summary>
    /// Rasmni beradi. Har doim "inline" va aniq tur bilan (nosniff umumiy), sahifa sifatida ochilsa ham hech narsa bajarilmaydi (CSP sandbox).
    /// Kesh shaxsiy: URL'dagi ?v= versiyasi bilan — rasm almashsa yangi manzil bo'ladi.
    /// </summary>
    private static async Task<IResult> GetAvatar(Guid id, ClaimsPrincipal u, HttpContext h, ProfileStore s, IFileStorage storage, CancellationToken ct)
    {
        var uid = Claim(u, "sub"); if (uid is null) return Problem(401, "Autentifikatsiya kerak");
        var a = await s.AvatarFor(uid.Value, Claim(u, "org"), id, ct);
        if (a is null) return Problem(404, "Rasm topilmadi");
        var stream = await storage.OpenReadAsync(a.Key, ct);
        if (stream is null) return Problem(404, "Rasm topilmadi");
        h.Response.Headers.CacheControl = "private, max-age=86400";
        h.Response.Headers.ContentSecurityPolicy = "default-src 'none'; sandbox";
        h.Response.Headers.ContentDisposition = "inline; filename=\"avatar\"";
        return Results.Stream(stream, a.ContentType);
    }

    // ---------- email almashtirish ----------
    /// <summary>
    /// Qayta tasdiqlash (parol + 2FA yoqilgan bo'lsa kod). Javob manzil bandmi-yo'qmi oshkor qilmaydi: band bo'lsa ham so'rov yoziladi,
    /// lekin u manzilga havola emas — "hisob mavjud" xabari boradi. Eski manzilga darhol ogohlantirish.
    /// </summary>
    private static async Task<IResult> RequestEmailChange(EmailChangeRequest req, ClaimsPrincipal u, HttpContext h, IdentityStore ids, ProfileStore s,
        IReauthVerifier reauth, IEmailSender mail, AuthOptions o, AuthMailQueue queue, CancellationToken ct)
    {
        var uid = Claim(u, "sub"); if (uid is null) return Problem(401, "Autentifikatsiya kerak");
        var user = await ids.GetUser(uid.Value, ct); if (user is null || user.Status != "active") return Problem(401, "Autentifikatsiya kerak");
        var email = (req.NewEmail ?? "").Trim();
        if (!(email.Length is > 3 and <= 254 && PlainEmailRe().IsMatch(email) && System.Net.Mail.MailAddress.TryCreate(email, out var m) && m.Address == email))
            return Problem(400, "Email noto'g'ri", "invalid_email");
        if (string.Equals(email, user.Email, StringComparison.OrdinalIgnoreCase)) return Problem(400, "Bu sizning hozirgi emailingiz", "same_email");
        if (user.TotpEnabled && string.IsNullOrWhiteSpace(req.Code)) return Problem(403, "Ikki bosqichli kod kerak", "mfa_required");
        if (!await reauth.Verify(user.Id, req.Password, req.Code, ct)) return Problem(403, "Parol yoki kod noto'g'ri", "reauth_failed");

        var raw = TokenService.Base64Url(RandomNumberGenerator.GetBytes(32));
        var status = await s.RequestEmailChange(user.Id, user.Email, email, TokenService.Hash(raw), EmailChangeMinutes, user.CredentialsChangedAt, Claim(u, "org"), Ip(h), ct);
        if (status == EmailRequestStatus.TooSoon) return Problem(429, "Birozdan keyin qayta urining", "too_soon");
        if (status == EmailRequestStatus.TooMany) return Problem(429, "Bugun juda ko'p so'rov yuborildi, ertaga urining", "too_many");
        if (status == EmailRequestStatus.Stale) return Problem(403, "Parol yoki kod noto'g'ri", "reauth_failed");

        var oldEmail = user.Email;
        // Tasdiqlanmagan manzilga erkin matn (ism) yuborilmaydi — fishing matni bo'lib qolmasin; faqat yashirilgan eski email
        var requester = PlainEmailRe().IsMatch(oldEmail) ? IdentityEndpoints.MaskEmail(oldEmail) : null;
        await queue.Enqueue(async jt =>
        {
            var taken = await ids.FindUserByEmail(email, jt);
            // Bitta manzilga tez-tez xat yuborilmasin (so'rovlar har xil hisobdan bo'lsa ham)
            if (taken is null && await ids.TakeMailSlot(email, "email-change", o.MailCooldownSeconds, jt))
                await mail.Send(email, "CRM: yangi emailni tasdiqlang",
                    $"CRM hisobining{(requester is null ? "" : $" ({requester})")} emailini shu manzilga o'zgartirish so'raldi. Tasdiqlash uchun havolani bosing (24 soat amal qiladi):\n\n{o.AppBaseUrl}/auth/confirm-email?token={raw}\n\n"
                    + "Bu hisob sizniki bo'lmasa yoki so'rovni siz yubormagan bo'lsangiz, havolani BOSMANG va xatni e'tiborsiz qoldiring.", jt);
            else if (await ids.TakeMailSlot(email, "exists", o.MailCooldownSeconds, jt))
                await mail.Send(email, "CRM: hisob allaqachon mavjud",
                    "Boshqa hisob emailini shu manzilga o'zgartirishga urinish bo'ldi, lekin bu manzil bilan hisob allaqachon mavjud. Hech narsa o'zgarmadi.", jt);
            await mail.Send(oldEmail, "CRM: email o'zgartirish so'raldi",
                $"Hisobingiz emailini {IdentityEndpoints.MaskEmail(email)} manziliga o'zgartirish so'raldi. Yangi manzil tasdiqlangandan keyin kirish shu manzil bilan bo'ladi.\n\n"
                + $"Agar buni siz qilmagan bo'lsangiz, darhol tizimga kirib, Profil → Email bo'limida so'rovni bekor qiling va parolni almashtiring: {o.AppBaseUrl}/profile", jt);
        }, ct);
        return Results.Accepted(value: new { pendingEmail = email });
    }

    private static async Task<IResult> CancelEmailChange(ClaimsPrincipal u, HttpContext h, ProfileStore s, CancellationToken ct)
    {
        var uid = Claim(u, "sub"); if (uid is null) return Problem(401, "Autentifikatsiya kerak");
        await s.CancelEmailChange(uid.Value, Claim(u, "org"), Ip(h), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> ConfirmEmailChange(TokenRequest req, HttpContext h, ProfileStore s, IEmailSender mail, AuthOptions o, AuthMailQueue queue, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(req.Token) || req.Token.Length > 200) return Problem(400, "Havola yaroqsiz", "invalid_link");
        var r = await s.ConfirmEmailChange(TokenService.Hash(req.Token), Ip(h), ct);
        if (r.Status == EmailChangeStatus.Invalid) return Problem(400, "Havola yaroqsiz yoki muddati tugagan", "invalid_link");
        if (r.Status == EmailChangeStatus.Taken) return Problem(409, "Bu email bilan boshqa hisob mavjud", "email_taken");
        var (oldEmail, newEmail) = (r.OldEmail!, r.NewEmail!);
        await queue.Enqueue(jt => mail.Send(oldEmail, "CRM: hisobingiz emaili o'zgartirildi",
            $"Hisobingiz emaili {IdentityEndpoints.MaskEmail(newEmail)} manziliga o'zgartirildi. Endi tizimga shu manzil bilan kirasiz.\n\n"
            + "Agar buni siz qilmagan bo'lsangiz, darhol korxonangiz administratori bilan bog'laning.", jt), CancellationToken.None);
        return Results.Ok(new { email = newEmail });
    }
}
