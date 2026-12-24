using System.Reflection;
using DbUp;

namespace Crm.Infrastructure;

public static class Migrator
{
    /// <summary>db/migrations/*.sql fayllarini tartib bilan, faqat oldinga qo'llaydi (migrator roli bilan).</summary>
    /// <remarks>
    /// Har skript o'z tranzaksiyasida: xato bo'lsa skript to'liq bekor qilinadi va jurnalga yozilmaydi (yarim qo'llanmaydi),
    /// oldingi skriptlar esa qo'llangan holda qoladi. Shu sabab migratsiyada tranzaksiya ichida ishlamaydigan buyruqlar
    /// (CREATE INDEX CONCURRENTLY, VACUUM, ALTER SYSTEM, CREATE DATABASE) ishlatilmaydi — deploy/README.md "Migratsiya qoidalari".
    /// </remarks>
    public static void Run(string migratorConnectionString, string migrationsDir, string appRolePassword)
    {
        EnsureDatabase.For.PostgresqlDatabase(migratorConnectionString);
        var result = DeployChanges.To.PostgresqlDatabase(migratorConnectionString)
            .WithScriptsFromFileSystem(migrationsDir)
            .WithTransactionPerScript()
            .LogToConsole().Build().PerformUpgrade();
        if (!result.Successful) throw new InvalidOperationException("Migratsiya muvaffaqiyatsiz", result.Error);
        if (string.IsNullOrWhiteSpace(appRolePassword)) throw new InvalidOperationException("crm_app paroli berilmagan");

        // Parol kodda/migratsiyada emas, deploy vaqtida sirlar manbasidan keladi. format(%L) to'g'ri qochiradi.
        using var conn = new Npgsql.NpgsqlConnection(migratorConnectionString);
        conn.Open();
        string sql;
        using (var q = new Npgsql.NpgsqlCommand("select format('alter role crm_app password %L', @p)", conn))
        {
            q.Parameters.AddWithValue("p", appRolePassword);
            sql = (string)q.ExecuteScalar()!;
        }
        using var alter = new Npgsql.NpgsqlCommand(sql, conn);
        alter.ExecuteNonQuery();
    }
}
