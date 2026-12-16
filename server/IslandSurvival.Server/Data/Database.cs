using System.Reflection;
using Npgsql;

namespace IslandSurvival.Server.Data;

/// <summary>Applies embedded SQL migrations in order, once each, inside a transaction with an advisory lock.</summary>
public static class Migrator
{
    public static async Task MigrateAsync(NpgsqlDataSource ds, ILogger logger, CancellationToken ct = default)
    {
        await using var conn = await ds.OpenConnectionAsync(ct);
        await using (var lockCmd = new NpgsqlCommand("SELECT pg_advisory_lock(424242)", conn)) await lockCmd.ExecuteNonQueryAsync(ct);
        try
        {
            await using (var c = new NpgsqlCommand(
                "CREATE TABLE IF NOT EXISTS schema_migrations (name text PRIMARY KEY, applied_at timestamptz NOT NULL DEFAULT now())", conn))
                await c.ExecuteNonQueryAsync(ct);

            var asm = Assembly.GetExecutingAssembly();
            var names = asm.GetManifestResourceNames().Where(n => n.EndsWith(".sql")).OrderBy(n => n, StringComparer.Ordinal);
            foreach (var res in names)
            {
                var name = res.Split(".Migrations.").Last();
                await using (var check = new NpgsqlCommand("SELECT 1 FROM schema_migrations WHERE name=@n", conn))
                {
                    check.Parameters.AddWithValue("n", name);
                    if (await check.ExecuteScalarAsync(ct) != null) continue;
                }
                using var reader = new StreamReader(asm.GetManifestResourceStream(res)!);
                var sql = await reader.ReadToEndAsync(ct);
                await using var tx = await conn.BeginTransactionAsync(ct);
                await using (var cmd = new NpgsqlCommand(sql, conn, tx)) await cmd.ExecuteNonQueryAsync(ct);
                await using (var ins = new NpgsqlCommand("INSERT INTO schema_migrations(name) VALUES (@n)", conn, tx))
                {
                    ins.Parameters.AddWithValue("n", name);
                    await ins.ExecuteNonQueryAsync(ct);
                }
                await tx.CommitAsync(ct);
                logger.LogInformation("Applied migration {Name}", name);
            }
        }
        finally
        {
            await using var unlock = new NpgsqlCommand("SELECT pg_advisory_unlock(424242)", conn);
            await unlock.ExecuteNonQueryAsync(ct);
        }
    }
}
