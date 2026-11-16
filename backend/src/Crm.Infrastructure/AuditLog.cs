using System.Text.Json;
using Npgsql;

namespace Crm.Infrastructure;

/// <summary>Hash zanjirli, o'zgarmas audit. Yozuv o'zgarish bilan bir tranzaksiyada (bir xil org kontekstida) qo'shiladi.</summary>
public static class AuditLog
{
    public static async Task Append(NpgsqlConnection c, NpgsqlTransaction t, string action, string? entityType, string? entityId,
        object? data = null, string? ip = null, CancellationToken ct = default)
    {
        await using var cmd = new NpgsqlCommand("select audit_append(@a,@et,@eid,@d::jsonb,@ip)", c, t);
        cmd.Parameters.AddWithValue("a", action);
        cmd.Parameters.AddWithValue("et", (object?)entityType ?? DBNull.Value);
        cmd.Parameters.AddWithValue("eid", (object?)entityId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("d", JsonSerializer.Serialize(data ?? new { }));
        cmd.Parameters.AddWithValue("ip", (object?)ip ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
