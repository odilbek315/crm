using Crm.Infrastructure;
using Crm.SharedKernel;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace Crm.SecurityTests;

public sealed class PgFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _pg = new PostgreSqlBuilder("postgres:16").Build();
    public NpgsqlDataSource App = null!;
    private string AppPassword = "";
    public async Task InitializeAsync()
    {
        await _pg.StartAsync();
        var dir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../db/migrations"));
        AppPassword = "test-only-" + Guid.NewGuid().ToString("N");
        Migrator.Run(_pg.GetConnectionString(), dir, AppPassword);
        var b = new NpgsqlConnectionStringBuilder(_pg.GetConnectionString()) { Username = "crm_app", Password = AppPassword };
        App = NpgsqlDataSource.Create(b.ConnectionString);
    }
    public async Task DisposeAsync() { await App.DisposeAsync(); await _pg.DisposeAsync(); }
}

public class RlsTests(PgFixture fx) : IClassFixture<PgFixture>
{
    static readonly Guid A = Guid.NewGuid(), B = Guid.NewGuid();

    static async Task<long> Count(NpgsqlDataSource ds, ITenantContext c)
    {
        var (conn, tx) = await OrgScopedConnection.OpenAsync(ds, c);
        await using var _ = conn; await using var __ = tx;
        return (long)(await new NpgsqlCommand("select count(*) from tenant_ping", conn, tx).ExecuteScalarAsync())!;
    }

    static async Task Insert(NpgsqlDataSource ds, ITenantContext c, Guid orgId)
    {
        var (conn, tx) = await OrgScopedConnection.OpenAsync(ds, c);
        await using var _ = conn; await using var __ = tx;
        var cmd = new NpgsqlCommand("insert into tenant_ping(org_id, note) values (@o, 'x')", conn, tx);
        cmd.Parameters.AddWithValue("o", orgId);
        await cmd.ExecuteNonQueryAsync();
        await tx.CommitAsync();
    }

    [Fact]
    public async Task Without_org_context_no_rows()
    {
        await Insert(fx.App, new TenantContext(A, null), A);
        Assert.Equal(0, await Count(fx.App, new TenantContext(null, null)));
    }

    [Fact]
    public async Task Org_cannot_see_other_org()
    {
        await Insert(fx.App, new TenantContext(A, null), A);
        await Insert(fx.App, new TenantContext(B, null), B);
        Assert.Equal(1, await Count(fx.App, new TenantContext(B, null)));
    }

    [Fact]
    public async Task Org_cannot_write_other_org_row()
    {
        await Assert.ThrowsAsync<PostgresException>(() => Insert(fx.App, new TenantContext(A, null), B));
    }

    [Fact]
    public async Task App_role_cannot_disable_rls()
    {
        await using var conn = await fx.App.OpenConnectionAsync();
        await Assert.ThrowsAnyAsync<PostgresException>(async () =>
            await new NpgsqlCommand("alter table tenant_ping disable row level security", conn).ExecuteNonQueryAsync());
        // row_security=off RLS'ni chetlab o'tmaydi: siyosat baribir qo'llanadi yoki xato beradi
        await new NpgsqlCommand("set row_security = off", conn).ExecuteNonQueryAsync();
        long n;
        try { n = (long)(await new NpgsqlCommand("select count(*) from tenant_ping", conn).ExecuteScalarAsync())!; }
        catch (PostgresException) { n = 0; }
        Assert.Equal(0, n);
    }
}

public class OwnerRuleTests(PgFixture fx) : IClassFixture<PgFixture>
{
    [Fact]
    public async Task Org_cannot_have_two_owners()
    {
        var org = Guid.NewGuid(); var u1 = Guid.NewGuid(); var u2 = Guid.NewGuid();
        var (conn, tx) = await OrgScopedConnection.OpenAsync(fx.App, new TenantContext(org, u1));
        await using var _ = conn; await using var __ = tx;
        async Task Exec(string sql) { await using var c = new NpgsqlCommand(sql, conn, tx); await c.ExecuteNonQueryAsync(); }
        await Exec($"insert into organizations(id,name) values ('{org}','O')");
        await Exec($"insert into users(id,email,name,password_hash) values ('{u1}','{u1}@t.uz','a','h'),('{u2}','{u2}@t.uz','b','h')");
        await Exec($"insert into memberships(org_id,user_id,role_id,is_owner) values ('{org}','{u1}','00000000-0000-0000-0000-0000000000a1',true)");
        await Assert.ThrowsAsync<PostgresException>(() =>
            Exec($"insert into memberships(org_id,user_id,role_id,is_owner) values ('{org}','{u2}','00000000-0000-0000-0000-0000000000a1',true)"));
    }

    [Fact]
    public async Task Membership_rows_of_other_orgs_are_invisible_without_user_context()
    {
        var org = Guid.NewGuid(); var u = Guid.NewGuid();
        var (c1, t1) = await OrgScopedConnection.OpenAsync(fx.App, new TenantContext(org, u));
        await using (c1) await using (t1)
        {
            async Task Exec(string sql) { await using var c = new NpgsqlCommand(sql, c1, t1); await c.ExecuteNonQueryAsync(); }
            await Exec($"insert into organizations(id,name) values ('{org}','O')");
            await Exec($"insert into users(id,email,name,password_hash) values ('{u}','{u}@t.uz','a','h')");
            await Exec($"insert into memberships(org_id,user_id,role_id,is_owner) values ('{org}','{u}','00000000-0000-0000-0000-0000000000a1',true)");
            await t1.CommitAsync();
        }
        var (c2, t2) = await OrgScopedConnection.OpenAsync(fx.App, new TenantContext(Guid.NewGuid(), Guid.NewGuid()));
        await using (c2) await using (t2)
        {
            var n = (long)(await new NpgsqlCommand("select count(*) from memberships", c2, t2).ExecuteScalarAsync())!;
            Assert.Equal(0, n);
        }
    }
}

public class RlsCoverageTests(PgFixture fx) : IClassFixture<PgFixture>
{
    /// <summary>org_id ustuni bor har bir jadvalda FORCE RLS yoqilgan bo'lishi shart: yangi jadval unutilsa test qizaradi.</summary>
    [Fact]
    public async Task Every_org_scoped_table_has_forced_rls_and_policy()
    {
        await using var conn = await fx.App.OpenConnectionAsync();
        await using var cmd = new NpgsqlCommand("""
            select c.relname from pg_class c
            join pg_namespace n on n.oid = c.relnamespace and n.nspname = 'public'
            join pg_attribute a on a.attrelid = c.oid and a.attname = 'org_id' and not a.attisdropped
            where c.relkind = 'r'
              and (not c.relrowsecurity or not c.relforcerowsecurity
                   or not exists (select 1 from pg_policies p where p.schemaname='public' and p.tablename = c.relname))
            order by 1
            """, conn);
        var bad = new List<string>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync()) bad.Add(r.GetString(0));
        // organizations/sessions kabi global jadvallarda org_id ustuni RLS'siz bo'lishi mumkin: ularning ro'yxati aniq belgilanadi
        // chat_members: FORCE yo'q (a'zolik tekshiruvi funksiyasi rekursiyasiz ishlashi uchun); ilova roli baribir siyosatlarga bo'ysunadi va yozish huquqi faqat funksiyalar orqali
        var allowed = new HashSet<string> { "sessions", "chat_members" };
        Assert.DoesNotContain(bad, x => !allowed.Contains(x));
    }

    [Fact]
    public async Task App_role_cannot_modify_audit_log_or_insert_directly()
    {
        await using var conn = await fx.App.OpenConnectionAsync();
        await Assert.ThrowsAsync<PostgresException>(async () =>
            await new NpgsqlCommand("update audit_log set action='x'", conn).ExecuteNonQueryAsync());
        await Assert.ThrowsAsync<PostgresException>(async () =>
            await new NpgsqlCommand("insert into audit_log(org_id,action,at,hash) values (gen_random_uuid(),'x',now(),'\\x00')", conn).ExecuteNonQueryAsync());
    }
}
