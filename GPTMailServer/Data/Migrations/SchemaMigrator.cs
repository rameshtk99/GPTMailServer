using System.Reflection;
using Npgsql;

namespace GPTMailServer.Data.Migrations
{
    /// <summary>
    /// Applies the embedded SQL scripts in Data/Migrations/Scripts once each, in name order, at startup.
    /// Each script runs in its own transaction and is recorded in schema_migrations.
    /// An advisory lock keeps two app instances from migrating at the same time.
    /// </summary>
    public class SchemaMigrator
    {
        private const long AdvisoryLockKey = 0x47_50_54_4D_41_49_4C; // "GPTMAIL"
        private readonly string _connectionString;
        private readonly ILogger<SchemaMigrator> _logger;

        public SchemaMigrator(string connectionString, ILogger<SchemaMigrator> logger)
        {
            _connectionString = connectionString;
            _logger = logger;
        }

        public static IReadOnlyList<(string Id, string Sql)> LoadScripts()
        {
            var assembly = typeof(SchemaMigrator).Assembly;
            const string marker = ".Data.Migrations.Scripts.";
            return assembly.GetManifestResourceNames()
                .Where(n => n.Contains(marker, StringComparison.Ordinal) && n.EndsWith(".sql", StringComparison.OrdinalIgnoreCase))
                .Select(n => (Id: n[(n.IndexOf(marker, StringComparison.Ordinal) + marker.Length)..^4], Resource: n))
                .OrderBy(x => x.Id, StringComparer.Ordinal)
                .Select(x => (x.Id, ReadResource(assembly, x.Resource)))
                .ToList();
        }

        public async Task<IReadOnlyList<string>> MigrateAsync(CancellationToken cancellationToken = default)
        {
            var applied = new List<string>();

            await using var connection = new NpgsqlConnection(_connectionString);
            await connection.OpenAsync(cancellationToken);

            await using (var lockCmd = new NpgsqlCommand("SELECT pg_advisory_lock(@key)", connection))
            {
                lockCmd.Parameters.AddWithValue("key", AdvisoryLockKey);
                await lockCmd.ExecuteNonQueryAsync(cancellationToken);
            }

            try
            {
                await using (var create = new NpgsqlCommand(
                    "CREATE TABLE IF NOT EXISTS schema_migrations (id varchar(200) PRIMARY KEY, appliedat timestamptz NOT NULL DEFAULT now())",
                    connection))
                {
                    await create.ExecuteNonQueryAsync(cancellationToken);
                }

                var done = new HashSet<string>(StringComparer.Ordinal);
                await using (var read = new NpgsqlCommand("SELECT id FROM schema_migrations", connection))
                await using (var reader = await read.ExecuteReaderAsync(cancellationToken))
                {
                    while (await reader.ReadAsync(cancellationToken))
                    {
                        done.Add(reader.GetString(0));
                    }
                }

                foreach (var (id, sql) in LoadScripts())
                {
                    if (done.Contains(id))
                    {
                        continue;
                    }

                    await using var tx = await connection.BeginTransactionAsync(cancellationToken);
                    try
                    {
                        await using (var cmd = new NpgsqlCommand(sql, connection, tx))
                        {
                            await cmd.ExecuteNonQueryAsync(cancellationToken);
                        }

                        await using (var mark = new NpgsqlCommand("INSERT INTO schema_migrations (id) VALUES (@id)", connection, tx))
                        {
                            mark.Parameters.AddWithValue("id", id);
                            await mark.ExecuteNonQueryAsync(cancellationToken);
                        }

                        await tx.CommitAsync(cancellationToken);
                        applied.Add(id);
                        _logger.LogInformation("Applied database migration {MigrationId}", id);
                    }
                    catch (Exception ex)
                    {
                        await tx.RollbackAsync(cancellationToken);
                        _logger.LogError(ex, "Database migration {MigrationId} failed and was rolled back", id);
                        throw;
                    }
                }
            }
            finally
            {
                await using var unlock = new NpgsqlCommand("SELECT pg_advisory_unlock(@key)", connection);
                unlock.Parameters.AddWithValue("key", AdvisoryLockKey);
                await unlock.ExecuteNonQueryAsync(CancellationToken.None);
            }

            return applied;
        }

        private static string ReadResource(Assembly assembly, string name)
        {
            using var stream = assembly.GetManifestResourceStream(name)
                ?? throw new InvalidOperationException($"Missing migration resource {name}");
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
    }
}
