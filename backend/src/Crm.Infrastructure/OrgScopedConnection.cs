using Crm.SharedKernel;
using Npgsql;

namespace Crm.Infrastructure;

public static class OrgScopedConnection
{
    /// <summary>Ulanishni ochadi va tranzaksiya ichida app.org_id/app.user_id ni o'rnatadi (tranzaksiya-lokal: pool orqali sizmaydi).</summary>
    public static Task<(NpgsqlConnection Conn, NpgsqlTransaction Tx)> OpenAsync(
        NpgsqlDataSource ds, ITenantContext ctx, CancellationToken ct = default) =>
        OpenAsync(ds, ctx, System.Data.IsolationLevel.Unspecified, ct);

    /// <summary>Izolyatsiya darajasi bilan (masalan, eksport uchun bir lahzalik izchil ko'rinish — RepeatableRead).</summary>
    public static async Task<(NpgsqlConnection Conn, NpgsqlTransaction Tx)> OpenAsync(
        NpgsqlDataSource ds, ITenantContext ctx, System.Data.IsolationLevel isolation, CancellationToken ct = default)
    {
        var conn = await ds.OpenConnectionAsync(ct);
        var tx = await conn.BeginTransactionAsync(isolation, ct);
        await using var cmd = new NpgsqlCommand(
            "select set_config('app.org_id', @o, true), set_config('app.user_id', @u, true)", conn, tx);
        cmd.Parameters.AddWithValue("o", ctx.OrgId?.ToString() ?? "");
        cmd.Parameters.AddWithValue("u", ctx.UserId?.ToString() ?? "");
        await cmd.ExecuteNonQueryAsync(ct);
        return (conn, tx);
    }
}
