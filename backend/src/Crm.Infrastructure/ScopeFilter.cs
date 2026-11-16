using Crm.SharedKernel;
using Npgsql;

namespace Crm.Infrastructure;

/// <summary>
/// Markaziy ko'lam filtri: har bir ro'yxat/yagona yozuv so'rovi shu orqali o'tadi, endpointlar o'zicha filtr yozmaydi.
/// Jadvalda owner_user_id va team_id ustunlari bo'lishi kerak.
/// </summary>
public static class ScopeFilter
{
    /// <summary>WHERE ga qo'shiladigan shart. Parametrlarni Bind() qo'shadi.</summary>
    /// <param name="extraOwn">"O'ziniki" hisoblanadigan qo'shimcha shart (masalan, vazifa ijrochisi: "t.assignee_user_id = @sc_user").</param>
    public static string Where(AccessGrant g, string alias = "", string? extraOwn = null)
    {
        var own = extraOwn is null ? $"{P(alias)}owner_user_id = @sc_user" : $"({P(alias)}owner_user_id = @sc_user or {extraOwn})";
        return g.Scope switch
        {
            Scope.Org => "true",
            Scope.Team => $"({own} or {P(alias)}team_id = any(@sc_teams))",
            _ => own,
        };
    }

    public static void Bind(NpgsqlCommand cmd, AccessGrant g)
    {
        cmd.Parameters.AddWithValue("sc_user", g.UserId);
        cmd.Parameters.AddWithValue("sc_teams", g.TeamIds.ToArray());
    }

    private static string P(string alias) => alias.Length == 0 ? "" : alias + ".";
}
