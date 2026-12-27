using System.Security.Claims;
using Crm.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Crm.Modules.Access;

public sealed record RoleRequest(string Name, Dictionary<string, string> Permissions);
public sealed record MemberPatch(Guid? RoleId, Guid? TeamId, bool? ClearTeam);
public sealed record TeamRequest(string Name, string Kind, Guid? ParentId);
public sealed record TeamPatch(string? Name, Guid? ParentId, bool? MoveToRoot);
public sealed record SettingsPatch(bool? MfaRequired, bool? CrossOrgTasksEnabled, bool? TeamScopeIncludesChildren, bool? AiEnabled = null, bool? NotificationEmails = null, string? Currency = null, string? VatMode = null, decimal? VatRate = null, bool? CbuRates = null,
    int? SmsDailyLimit = null, int? SmsDailyLimitPerNumber = null, string? SmsPublicPlaceholders = null);
public sealed record TransferRequest(Guid UserId, string? Password, string? Code);

public static class PermissionExtensions
{
    private const string Key = "crm.access";

    /// <summary>Endpoint uchun ruxsatni majburlaydi. A'zolik olib tashlangan yoki rol o'zgargan bo'lsa token amalda bo'lsa ham 403.</summary>
    public static RouteHandlerBuilder RequirePermission(this RouteHandlerBuilder b, string code) =>
        b.RequireAuthorization().WithMetadata(new ApiKeyAllowedAttribute()).AddEndpointFilter(async (ctx, next) =>
        {
            var http = ctx.HttpContext;
            if (!Guid.TryParse(http.User.FindFirstValue("sub"), out var uid) || !Guid.TryParse(http.User.FindFirstValue("org"), out var org))
                return Results.Json(new { title = "Korxona tanlanmagan", status = 403 }, statusCode: 403);
            var access = await http.RequestServices.GetRequiredService<IAccessService>().Get(org, uid, http.RequestAborted);
            // API kalit: yaratuvchining joriy huquqi ∩ kalitga berilgan doiralar
            if (access is not null && http.User.HasClaim(c => c.Type == AuthSchemes.KeyClaim))
                access = access.Restrict(http.User.FindAll(AuthSchemes.ScopeClaim).Select(c => c.Value).ToHashSet());
            if (access is null || !access.Can(code))
                return Results.Json(new { title = "Ruxsat yo'q", status = 403, code = "forbidden" }, statusCode: 403);
            // Markaziy MFA siyosati: korxona talab qilsa-yu, foydalanuvchida MFA bo'lmasa, qaysi yo'l bilan token olgan bo'lmasin, kirish yo'q
            if (access.MfaBlocked)
                return Results.Json(new { title = "Bu korxona ikki bosqichli kirishni talab qiladi", status = 403, code = "mfa_enrollment_required" }, statusCode: 403);
            http.Items[Key] = access;
            return await next(ctx);
        });

    /// <summary>Aniq ruxsat kodi endpoint darajasida emas, handler ichida (ota yozuv turiga qarab) tekshiriladigan yo'llar uchun: faqat a'zolik va MFA siyosati majburlanadi.</summary>
    public static RouteHandlerBuilder RequireMember(this RouteHandlerBuilder b) =>
        b.RequireAuthorization().AddEndpointFilter(async (ctx, next) =>
        {
            var http = ctx.HttpContext;
            if (!Guid.TryParse(http.User.FindFirstValue("sub"), out var uid) || !Guid.TryParse(http.User.FindFirstValue("org"), out var org))
                return Results.Json(new { title = "Korxona tanlanmagan", status = 403 }, statusCode: 403);
            var access = await http.RequestServices.GetRequiredService<IAccessService>().Get(org, uid, http.RequestAborted);
            if (access is null) return Results.Json(new { title = "Ruxsat yo'q", status = 403, code = "forbidden" }, statusCode: 403);
            if (access.MfaBlocked)
                return Results.Json(new { title = "Bu korxona ikki bosqichli kirishni talab qiladi", status = 403, code = "mfa_enrollment_required" }, statusCode: 403);
            http.Items[Key] = access;
            return await next(ctx);
        });

    public static EffectiveAccess Access(this HttpContext ctx) => (EffectiveAccess)ctx.Items[Key]!;
}

public static class AccessEndpoints
{
    public static void MapAccess(this IEndpointRouteBuilder api)
    {
        // Joriy korxonadagi o'z huquqlarim (interfeys tugmalarni ko'rsatish/yashirish uchun; haqiqiy tekshiruv serverda)
        api.MapGet("/org/access", async (ClaimsPrincipal u, IAccessService acl, AccessStore store, CancellationToken ct) =>
        {
            if (!Guid.TryParse(u.FindFirstValue("sub"), out var uid) || !Guid.TryParse(u.FindFirstValue("org"), out var org)) return Problem(403, "Korxona tanlanmagan");
            var a = await acl.Get(org, uid, ct);
            if (a is null) return Problem(403, "A'zo emassiz");
            var settings = await store.GetSettings(a.OrgId, ct);
            return Results.Ok(new
            {
                orgId = a.OrgId,
                mfaBlocked = a.MfaBlocked,
                roleId = a.RoleId,
                roleKey = a.RoleKey,
                isOwner = a.IsOwner,
                teamId = a.TeamId,
                currency = settings.Currency, // summalarni ko'rsatish va faktura oynasi uchun hamma a'zoga
                vatMode = settings.VatMode,
                vatRate = settings.VatRate,
                permissions = a.Permissions.ToDictionary(k => k.Key, k => AccessStore.ScopeName(k.Value))
            });
        }).RequireAuthorization();

        api.MapGet("/permissions", async (AccessStore s, CancellationToken ct) => Results.Ok(await s.Permissions(ct))).RequirePermission("members.read");

        api.MapGet("/roles", async (HttpContext h, AccessStore s, CancellationToken ct) =>
            Results.Ok(await s.ListRoles(h.Access().OrgId, h.Access().UserId, ct))).RequirePermission("members.read");
        api.MapPost("/roles", CreateRole).RequirePermission("roles.manage").RequireFeature("custom_roles");
        api.MapPut("/roles/{id:guid}", UpdateRole).RequirePermission("roles.manage");
        api.MapDelete("/roles/{id:guid}", DeleteRole).RequirePermission("roles.manage");

        api.MapGet("/members", async (HttpContext h, AccessStore s, CancellationToken ct) =>
            Results.Ok(await s.Members(h.Access().OrgId, h.Access().UserId, ct,
                // Yashirilgan telefonlar — faqat Ega/Admin o'zi (API kalit — tashqi tizim, unga hech qachon)
                seeAllPhones: !h.User.HasClaim(c => c.Type == AuthSchemes.KeyClaim) && (h.Access().IsOwner || h.Access().RoleId == SystemRoles.Admin)))).RequirePermission("members.read");
        api.MapPatch("/members/{userId:guid}", PatchMember).RequirePermission("members.manage");
        api.MapDelete("/members/{userId:guid}", RemoveMember).RequirePermission("members.manage");
        api.MapPost("/org/leave", Leave).RequireAuthorization();
        api.MapPost("/orgs/{orgId:guid}/leave", LeaveOrg).RequireAuthorization();
        // Kutilayotgan takliflar (yaratish — Identity moduli: POST /orgs/current/invites)
        api.MapGet("/orgs/current/invites", async (HttpContext h, AccessStore s, CancellationToken ct) =>
            Results.Ok(await s.PendingInvites(h.Access().OrgId, h.Access().UserId, ct))).RequirePermission("members.invite");
        api.MapDelete("/orgs/current/invites/{id:guid}", RevokeInvite).RequirePermission("members.invite");
        api.MapPost("/org/transfer-ownership", Transfer).RequirePermission("org.transfer").RequireRateLimiting("auth");

        api.MapGet("/teams", async (HttpContext h, AccessStore s, CancellationToken ct) =>
            Results.Ok(await s.Teams(h.Access().OrgId, h.Access().UserId, ct))).RequirePermission("members.read");
        api.MapPost("/teams", CreateTeam).RequirePermission("teams.manage");
        api.MapPatch("/teams/{id:guid}", PatchTeam).RequirePermission("teams.manage");
        api.MapDelete("/teams/{id:guid}", DeleteTeam).RequirePermission("teams.manage");

        api.MapGet("/org/settings", async (HttpContext h, AccessStore s, CancellationToken ct) =>
            Results.Ok(await s.GetSettings(h.Access().OrgId, ct))).RequirePermission("members.read");
        api.MapPatch("/org/settings", PatchSettings).RequirePermission("org.settings");

        api.MapGet("/audit-logs", async (HttpContext h, AccessStore s, long? before, int? limit, CancellationToken ct) =>
            Results.Ok(await s.AuditPage(h.Access().OrgId, h.Access().UserId, before, Math.Clamp(limit ?? 50, 1, 200), ct))).RequirePermission("audit.read");
        api.MapGet("/audit-logs/verify", async (HttpContext h, AccessStore s, CancellationToken ct) =>
        {
            var broken = await s.AuditVerify(h.Access().OrgId, h.Access().UserId, ct);
            return Results.Ok(new { intact = broken is null, firstBrokenId = broken });
        }).RequirePermission("audit.read");
    }

    private static IResult Problem(int status, string title, string? code = null) => Results.Json(new { title, status, code }, statusCode: status);
    private static string? Ip(HttpContext h) => h.Connection.RemoteIpAddress?.ToString();

    /// <summary>"customers.read": "team" ko'rinishidagi so'rovni tekshiradi: katalogda bor, ko'lam to'g'ri, Owner-only emas.</summary>
    private static async Task<(Dictionary<string, Scope>? Perms, IResult? Error)> ParsePerms(Dictionary<string, string>? req, EffectiveAccess actor, AccessStore s, CancellationToken ct)
    {
        if (req is null) return (null, Problem(400, "Ruxsatlar ko'rsatilmagan"));
        var catalog = (await s.Permissions(ct)).ToDictionary(p => p.Code);
        var perms = new Dictionary<string, Scope>();
        foreach (var (code, scopeText) in req)
        {
            if (!catalog.TryGetValue(code, out var def)) return (null, Problem(400, $"Noma'lum ruxsat: {code}"));
            if (def.OwnerOnly) return (null, Problem(400, $"{code} faqat Ownerga tegishli"));
            if (scopeText is not ("own" or "team" or "org")) return (null, Problem(400, "Ko'lam own, team yoki org bo'lishi kerak"));
            var scope = AccessStore.ParseScope(scopeText);
            if (!def.Scoped && scope != Scope.Org) return (null, Problem(400, $"{code} uchun ko'lam qo'llanmaydi (org)"));
            perms[code] = scope;
        }
        if (!actor.Covers(perms)) return (null, Problem(403, "O'zingizda yo'q huquqni bera olmaysiz", "escalation"));
        return (perms, null);
    }

    private static async Task<IResult> CreateRole(RoleRequest req, HttpContext h, AccessStore s, IAccessService acl, CancellationToken ct)
    {
        var a = h.Access();
        var name = (req.Name ?? "").Trim();
        if (name.Length is < 2 or > 60) return Problem(400, "Rol nomi 2–60 belgi");
        var (perms, err) = await ParsePerms(req.Permissions, a, s, ct);
        if (err is not null) return err;
        try { var id = await s.CreateRole(a.OrgId, a.UserId, name, perms!, Ip(h), ct); return Results.Json(new { id }, statusCode: 201); }
        catch (Npgsql.PostgresException e) when (e.SqlState == Npgsql.PostgresErrorCodes.UniqueViolation) { return Problem(409, "Bunday nomli rol mavjud"); }
    }

    private static async Task<IResult> UpdateRole(Guid id, RoleRequest req, HttpContext h, AccessStore s, IAccessService acl, CancellationToken ct)
    {
        var a = h.Access();
        var existing = await s.RoleDetail(a.OrgId, a.UserId, id, ct);
        if (existing is null || existing.Value.IsSystem) return Problem(404, "Maxsus rol topilmadi (tizim rollarini o'zgartirib bo'lmaydi)");
        if (!a.Covers(existing.Value.Perms)) return Problem(403, "Sizdan kuchliroq rolni o'zgartira olmaysiz", "escalation");
        var (perms, err) = await ParsePerms(req.Permissions, a, s, ct);
        if (err is not null) return err;
        var name = req.Name?.Trim();
        if (name is { Length: < 2 or > 60 }) return Problem(400, "Rol nomi 2–60 belgi");
        try { if (!await s.UpdateRole(a.OrgId, a.UserId, id, name, perms!, Ip(h), ct)) return Problem(404, "Rol topilmadi"); }
        catch (Npgsql.PostgresException e) when (e.SqlState == Npgsql.PostgresErrorCodes.UniqueViolation) { return Problem(409, "Bunday nomli rol mavjud"); }
        acl.Invalidate(a.OrgId);
        return Results.NoContent();
    }

    private static async Task<IResult> DeleteRole(Guid id, HttpContext h, AccessStore s, IAccessService acl, CancellationToken ct)
    {
        var a = h.Access();
        var existing = await s.RoleDetail(a.OrgId, a.UserId, id, ct);
        if (existing is not null && !existing.Value.IsSystem && !a.Covers(existing.Value.Perms)) return Problem(403, "Sizdan kuchliroq rolni o'chira olmaysiz", "escalation");
        var r = await s.DeleteRole(a.OrgId, a.UserId, id, Ip(h), ct);
        if (r == 0) acl.Invalidate(a.OrgId);
        return r switch { 0 => Results.NoContent(), 1 => Problem(404, "Maxsus rol topilmadi"), _ => Problem(409, "Rol a'zolarga yoki takliflarga biriktirilgan") };
    }

    private static async Task<IResult> PatchMember(Guid userId, MemberPatch req, HttpContext h, AccessStore s, IAccessService acl, CancellationToken ct)
    {
        var a = h.Access();
        if (userId == a.UserId) return Problem(403, "O'z rolingizni o'zgartira olmaysiz");
        var target = await s.LoadAccess(a.OrgId, userId, ct);
        if (target is null) return Problem(404, "A'zo topilmadi");
        if (target.IsOwner) return Problem(403, "Ownerga tegib bo'lmaydi (faqat topshirish mumkin)");
        if (target.RoleId == SystemRoles.Admin && !a.IsOwner) return Problem(403, "Adminni faqat Owner o'zgartira oladi");
        if (!a.Covers(target.Permissions)) return Problem(403, "Sizdan kuchliroq a'zoni o'zgartira olmaysiz", "escalation");
        if (req.RoleId is { } r && !await acl.CanAssignRole(a, r, ct)) return Problem(403, "Bu rolni berishga huquqingiz yo'q", "escalation");
        if (req.TeamId is { } tm && !await s.TeamExists(a.OrgId, a.UserId, tm, ct)) return Problem(404, "Jamoa topilmadi");
        if (!await s.UpdateMember(a.OrgId, a.UserId, userId, req.RoleId, req.TeamId, req.ClearTeam == true, Ip(h), ct)) return Problem(404, "A'zo topilmadi");
        acl.Invalidate(a.OrgId);
        return Results.NoContent();
    }

    private static async Task<IResult> RemoveMember(Guid userId, HttpContext h, AccessStore s, IAccessService acl, CancellationToken ct)
    {
        var a = h.Access();
        if (userId == a.UserId) return Problem(403, "O'zingizni olib tashlash uchun 'chiqish'dan foydalaning");
        var target = await s.LoadAccess(a.OrgId, userId, ct);
        if (target is null) return Problem(404, "A'zo topilmadi");
        if (target.IsOwner) return Problem(403, "Ownerni olib tashlab bo'lmaydi");
        if (target.RoleId == SystemRoles.Admin && !a.IsOwner) return Problem(403, "Adminni faqat Owner olib tashlay oladi");
        if (!a.Covers(target.Permissions)) return Problem(403, "Sizdan kuchliroq a'zoni olib tashlay olmaysiz", "escalation");
        await s.RemoveMember(a.OrgId, a.UserId, userId, "member.removed", Ip(h), ct);
        acl.Invalidate(a.OrgId);
        return Results.NoContent();
    }

    /// <summary>Taklifni bekor qilish: faqat o'zi bera oladigan roldagi takliflarni (Admin taklifini — faqat Owner).</summary>
    private static async Task<IResult> RevokeInvite(Guid id, HttpContext h, AccessStore s, IAccessService acl, CancellationToken ct)
    {
        var a = h.Access();
        var role = await s.PendingInviteRole(a.OrgId, a.UserId, id, ct);
        if (role is null) return Problem(404, "Taklif topilmadi");
        if (!await acl.CanAssignRole(a, role.Value, ct)) return Problem(403, "Bu taklifni bekor qilishga huquqingiz yo'q", "escalation");
        return await s.RevokeInvite(a.OrgId, a.UserId, id, Ip(h), ct) ? Results.NoContent() : Problem(404, "Taklif topilmadi");
    }

    private static async Task<IResult> Leave(ClaimsPrincipal u, HttpContext h, AccessStore s, IAccessService acl, CancellationToken ct)
    {
        if (!Guid.TryParse(u.FindFirstValue("sub"), out var uid) || !Guid.TryParse(u.FindFirstValue("org"), out var org)) return Problem(403, "Korxona tanlanmagan");
        var me = await acl.Get(org, uid, ct);
        if (me is null) return Problem(403, "A'zo emassiz");
        if (me.IsOwner) return Problem(409, "Owner chiqib keta olmaydi: avval ownerlikni topshiring");
        await s.RemoveMember(org, uid, uid, "member.left", Ip(h), ct);
        acl.Invalidate(org);
        return Results.NoContent();
    }

    /// <summary>
    /// Profil → Korxonalarim: istalgan (joriy bo'lmagan ham) korxonadan chiqish. Owner chiqa olmaydi. Joriy korxonadan chiqilsa
    /// sessiya korxonasiz qoladi — interfeys boshqa korxonaga o'tkazadi.
    /// </summary>
    private static async Task<IResult> LeaveOrg(Guid orgId, ClaimsPrincipal u, HttpContext h, AccessStore s, IAccessService acl, CancellationToken ct)
    {
        if (!Guid.TryParse(u.FindFirstValue("sub"), out var uid)) return Problem(401, "Autentifikatsiya kerak");
        var me = await acl.Get(orgId, uid, ct);
        if (me is null) return Problem(404, "Korxona topilmadi");
        if (me.IsOwner) return Problem(409, "Owner chiqib keta olmaydi: avval ownerlikni topshiring", "owner_cannot_leave");
        if (!await s.RemoveMember(orgId, uid, uid, "member.left", Ip(h), ct)) return Problem(404, "Korxona topilmadi");
        acl.Invalidate(orgId);
        return Results.NoContent();
    }

    private static async Task<IResult> Transfer(TransferRequest req, HttpContext h, AccessStore s, IAccessService acl, IReauthVerifier reauth, CancellationToken ct)
    {
        var a = h.Access();
        if (req.UserId == a.UserId) return Problem(400, "O'zingizga topshira olmaysiz");
        // Qayta tasdiqlash: parol + (2FA bo'lsa) kod; xato urinish hisoblanadi va hisobni bloklaydi, bloklangan hisob o'tmaydi
        if (!await reauth.Verify(a.UserId, req.Password, req.Code, ct))
            return Problem(403, "Parol yoki kod noto'g'ri", "reauth_failed");
        var target = await s.LoadAccess(a.OrgId, req.UserId, ct);
        if (target is null) return Problem(404, "A'zo topilmadi");
        var (result, limit) = await s.TransferOwnership(a.OrgId, a.UserId, req.UserId, Ip(h), ct);
        if (result == AccessStore.TransferResult.LimitReached)
            return Results.Json(new { title = $"Qabul qiluvchi allaqachon {limit} ta korxonaga egalik qiladi (limit)", status = 409, code = "org_limit", limit }, statusCode: 409);
        if (result != AccessStore.TransferResult.Ok) return Problem(409, "Topshirib bo'lmadi");
        acl.Invalidate(a.OrgId);
        return Results.NoContent();
    }

    private static async Task<IResult> CreateTeam(TeamRequest req, HttpContext h, AccessStore s, CancellationToken ct)
    {
        var a = h.Access();
        var name = (req.Name ?? "").Trim();
        if (name.Length is < 1 or > 80 || req.Kind is not ("branch" or "department" or "group")) return Problem(400, "Nom (1–80) va tur (branch/department/group) kerak");
        var id = await s.CreateTeam(a.OrgId, a.UserId, name, req.Kind, req.ParentId, Ip(h), ct);
        return id is null ? Problem(404, "Ota jamoa topilmadi") : Results.Json(new { id }, statusCode: 201);
    }

    private static async Task<IResult> PatchTeam(Guid id, TeamPatch req, HttpContext h, AccessStore s, IAccessService acl, CancellationToken ct)
    {
        var a = h.Access();
        if (req.Name is { } n && n.Trim().Length is < 1 or > 80) return Problem(400, "Nom 1–80 belgi");
        var r = await s.UpdateTeam(a.OrgId, a.UserId, id, req.Name?.Trim(), req.MoveToRoot == true, req.ParentId, Ip(h), ct);
        if (r == 0) acl.Invalidate(a.OrgId); // daraxt o'zgardi: jamoa ko'lami qayta hisoblanadi
        return r switch { 0 => Results.NoContent(), 1 => Problem(404, "Jamoa topilmadi"), _ => Problem(409, "Jamoani o'zining quyi jamoasiga ko'chirib bo'lmaydi") };
    }

    private static async Task<IResult> DeleteTeam(Guid id, HttpContext h, AccessStore s, IAccessService acl, CancellationToken ct)
    {
        var a = h.Access();
        var r = await s.DeleteTeam(a.OrgId, a.UserId, id, Ip(h), ct);
        if (r == 0) acl.Invalidate(a.OrgId);
        return r switch { 0 => Results.NoContent(), 1 => Problem(404, "Jamoa topilmadi"), _ => Problem(409, "Jamoada quyi jamoa yoki a'zolar bor") };
    }

    private static async Task<IResult> PatchSettings(SettingsPatch req, HttpContext h, AccessStore s, IAccessService acl, CancellationToken ct)
    {
        var a = h.Access();
        if (req.VatMode is not (null or "none" or "included" or "added")) return Problem(400, "QQS rejimi: none, included yoki added");
        if (req.VatRate is { } vr && (vr < 0 || vr > 100 || Math.Round(vr, 2) != vr)) return Problem(400, "QQS stavkasi 0 dan 100 gacha, ko'pi bilan 2 kasr xonasi");
        if (req.Currency is { } code && !(code.Length == 3 && code.All(char.IsAsciiLetterUpper))) return Problem(400, "Valyuta kodi 3 ta lotin bosh harfi bo'lishi kerak (ISO 4217)");
        // MFA majburiy qilayotgan odamning o'zida MFA bo'lmasa, o'zini korxonadan qulflab qo'yadi
        if (req.MfaRequired == true && !await s.UserHasTotp(a.UserId, ct)) return Problem(409, "Avval o'zingiz ikki bosqichli kirishni yoqing", "mfa_enrollment_required");
        if (req.SmsDailyLimit is < 0 or > 100_000 || req.SmsDailyLimitPerNumber is < 0 or > 1000) return Problem(400, "SMS chegarasi: korxona uchun 0–100000, raqam uchun 0–1000 (kuniga)");
        if (req.SmsPublicPlaceholders is not (null or "strip" or "sanitize" or "allow")) return Problem(400, "Ommaviy lid matni: strip, sanitize yoki allow");
        await s.UpdateSettings(a.OrgId, a.UserId, req.MfaRequired, req.CrossOrgTasksEnabled, req.TeamScopeIncludesChildren, req.AiEnabled, req.NotificationEmails, req.Currency, req.VatMode, req.VatRate, req.CbuRates, Ip(h), ct,
            req.SmsDailyLimit, req.SmsDailyLimitPerNumber, req.SmsPublicPlaceholders);
        acl.Invalidate(a.OrgId);
        return Results.NoContent();
    }
}
