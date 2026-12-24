using Crm.Infrastructure;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace Crm.SecurityTests;

/// <summary>Har migratsiya o'z tranzaksiyasida: xato bergan skript yarim qo'llanmaydi va jurnalga yozilmaydi.</summary>
public sealed class MigratorTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _pg = new PostgreSqlBuilder("postgres:16").Build();
    private readonly string _dir = Directory.CreateTempSubdirectory("crm-migr-").FullName;

    public Task InitializeAsync() => _pg.StartAsync();
    public async Task DisposeAsync() { await _pg.DisposeAsync(); Directory.Delete(_dir, true); }

    private async Task<object?> Scalar(string sql)
    {
        await using var c = new NpgsqlConnection(_pg.GetConnectionString());
        await c.OpenAsync();
        return await new NpgsqlCommand(sql, c).ExecuteScalarAsync();
    }

    [Fact]
    public async Task Failed_script_is_rolled_back_and_retried_next_run()
    {
        File.WriteAllText(Path.Combine(_dir, "V0001__ok.sql"),
            "do $$ begin if not exists (select 1 from pg_roles where rolname='crm_app') then create role crm_app login; end if; end $$;\n" +
            "create table first_t(id int);");
        File.WriteAllText(Path.Combine(_dir, "V0002__broken.sql"), "create table second_t(id int);\nselect 1/0;");

        Assert.Throws<InvalidOperationException>(() => Migrator.Run(_pg.GetConnectionString(), _dir, "pw-" + Guid.NewGuid()));
        Assert.Equal(true, await Scalar("select to_regclass('first_t') is not null"));
        Assert.Equal(false, await Scalar("select to_regclass('second_t') is not null")); // xato bergan skriptning yarmi qolmagan
        Assert.Equal(1L, await Scalar("select count(*) from schemaversions"));

        File.WriteAllText(Path.Combine(_dir, "V0002__broken.sql"), "create table second_t(id int);");
        Migrator.Run(_pg.GetConnectionString(), _dir, "pw-" + Guid.NewGuid());
        Assert.Equal(true, await Scalar("select to_regclass('second_t') is not null"));
        Assert.Equal(2L, await Scalar("select count(*) from schemaversions"));
    }
}
