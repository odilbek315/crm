using System.Text;
using Crm.Infrastructure;
using Crm.Modules.Access;
using Crm.SharedKernel;
using Microsoft.AspNetCore.Http;
using Npgsql;

namespace Crm.Modules.Business;

/// <summary>
/// Bildirishnomalar: faqat o'ziga tegishlisini ko'radi (RLS: org + user). Yaratishni DB trigger bajaradi
/// (vazifa ijrochisi yoki mijoz/lid/bitim egasi tayinlanganda); bu yerda faqat o'qish va "o'qildi" belgisi.
/// </summary>
public sealed class NotificationStore(NpgsqlDataSource ds)
{
    private static IResult Json(string json) => Results.Content(json, "application/json; charset=utf-8", Encoding.UTF8, 200);

    private Task<(NpgsqlConnection, NpgsqlTransaction)> Open(EffectiveAccess a, CancellationToken ct) =>
        OrgScopedConnection.OpenAsync(ds, new TenantContext(a.OrgId, a.UserId), ct);

    public async Task<IResult> List(int? limit, bool? unreadOnly, HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        var (c, tx) = await Open(a, ct);
        await using var _ = c; await using var __ = tx;
        await using var q = new NpgsqlCommand(
            """
            select coalesce(json_agg(r order by r."createdAt" desc), '[]'::json)::text from (
              select n.id, n.kind, n.entity, n.entity_id as "entityId", n.title, n.created_at as "createdAt", n.read_at as "readAt", u.name as "actorName"
                from notifications n left join users u on u.id = n.actor_user_id
               where (@unread = false or n.read_at is null)
               order by n.created_at desc limit @lim) r
            """, c, tx);
        q.Parameters.AddWithValue("unread", unreadOnly ?? false);
        q.Parameters.AddWithValue("lim", Math.Clamp(limit ?? 30, 1, 100));
        var items = (string)(await q.ExecuteScalarAsync(ct))!;
        await using var cnt = new NpgsqlCommand("select count(*) from notifications where read_at is null", c, tx);
        var unread = (long)(await cnt.ExecuteScalarAsync(ct))!;
        return Json($"{{\"unread\":{unread},\"items\":{items}}}");
    }

    public async Task<IResult> MarkRead(Guid id, HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        var (c, tx) = await Open(a, ct);
        await using var _ = c; await using var __ = tx;
        await using var q = new NpgsqlCommand("update notifications set read_at = coalesce(read_at, now()) where id = @id", c, tx);
        q.Parameters.AddWithValue("id", id);
        var n = await q.ExecuteNonQueryAsync(ct);
        await tx.CommitAsync(ct);
        return n == 0 ? Results.Json(new { title = "Topilmadi", status = 404 }, statusCode: 404) : Results.NoContent();
    }

    public async Task<IResult> MarkAllRead(HttpContext h, CancellationToken ct)
    {
        var a = h.Access();
        var (c, tx) = await Open(a, ct);
        await using var _ = c; await using var __ = tx;
        await using var q = new NpgsqlCommand("update notifications set read_at = now() where read_at is null", c, tx);
        await q.ExecuteNonQueryAsync(ct);
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }
}
