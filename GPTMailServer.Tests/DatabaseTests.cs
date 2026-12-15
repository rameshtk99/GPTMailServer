using GPTMailServer.Data;
using GPTMailServer.Data.Migrations;
using GPTMailServer.Data.Repositories;
using GPTMailServer.Models.ViewModel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Xunit;
using static GPTMailServer.Models.MailDbModel;

namespace GPTMailServer.Tests
{
    /// <summary>
    /// Runs only when GPTMAIL_TEST_DB holds a PostgreSQL connection string for a role that may create databases.
    /// Each test gets its own throwaway database, which is dropped afterwards.
    /// </summary>
    public sealed class PostgresFactAttribute : FactAttribute
    {
        public PostgresFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("GPTMAIL_TEST_DB")))
            {
                Skip = "Set GPTMAIL_TEST_DB to a PostgreSQL connection string to run database tests.";
            }
        }
    }

    internal sealed class TempDatabase : IAsyncDisposable
    {
        private readonly string _admin;
        private readonly string _name;

        private TempDatabase(string admin, string name, string connectionString)
        {
            _admin = admin;
            _name = name;
            ConnectionString = connectionString;
        }

        public string ConnectionString { get; }

        public static async Task<TempDatabase> CreateAsync()
        {
            var admin = Environment.GetEnvironmentVariable("GPTMAIL_TEST_DB")!;
            var name = "gptmail_test_" + Guid.NewGuid().ToString("N")[..12];
            await using (var conn = new NpgsqlConnection(admin))
            {
                await conn.OpenAsync();
                await using var cmd = new NpgsqlCommand($"CREATE DATABASE \"{name}\"", conn);
                await cmd.ExecuteNonQueryAsync();
            }

            var builder = new NpgsqlConnectionStringBuilder(admin) { Database = name, Pooling = false };
            return new TempDatabase(admin, name, builder.ConnectionString);
        }

        public MailDbContext Context() =>
            new(new DbContextOptionsBuilder<MailDbContext>().UseNpgsql(ConnectionString).Options);

        public async Task ExecuteAsync(string sql)
        {
            await using var conn = new NpgsqlConnection(ConnectionString);
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand(sql, conn);
            await cmd.ExecuteNonQueryAsync();
        }

        public async Task<T> ScalarAsync<T>(string sql)
        {
            await using var conn = new NpgsqlConnection(ConnectionString);
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand(sql, conn);
            return (T)(await cmd.ExecuteScalarAsync())!;
        }

        public async ValueTask DisposeAsync()
        {
            NpgsqlConnection.ClearAllPools();
            await using var conn = new NpgsqlConnection(_admin);
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{_name}\" WITH (FORCE)", conn);
            await cmd.ExecuteNonQueryAsync();
        }
    }

    public class DatabaseTests
    {
        private static SchemaMigrator Migrator(TempDatabase db) => new(db.ConnectionString, NullLogger<SchemaMigrator>.Instance);

        [PostgresFact]
        public async Task FreshDatabaseMigratesAndSecondRunChangesNothing()
        {
            await using var db = await TempDatabase.CreateAsync();

            var first = await Migrator(db).MigrateAsync();
            var second = await Migrator(db).MigrateAsync();

            Assert.Equal(new[] { "0001_baseline", "0002_builtin_mail_server" }, first);
            Assert.Empty(second);
            Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM information_schema.tables WHERE table_name = 'outboundmessage'"));
        }

        [PostgresFact]
        public async Task UpgradesTheOriginalSchemaWithoutLosingMail()
        {
            await using var db = await TempDatabase.CreateAsync();
            var original = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "OriginalSchema.sql"));
            await db.ExecuteAsync(original);
            await db.ExecuteAsync(@"
                INSERT INTO mailuser (fullname, gender, dateofbirth, mobileno, emailaddress, passwordhash, salt)
                VALUES ('Old User', 'M', '1990-01-01', 9800000000, 'old@test.local', 'x', 'y');
                INSERT INTO inbox (mailuserid, senderemail, subject, body, messageid)
                VALUES (1, 'a@example.org', 'Kept subject', 'Kept body', '<old-1@example.org>');");

            await Migrator(db).MigrateAsync();

            Assert.Equal("Kept subject", await db.ScalarAsync<string>("SELECT subject FROM inbox WHERE messageid = '<old-1@example.org>'"));
            Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM information_schema.columns WHERE table_name = 'inbox' AND column_name = 'htmlbody'"));
        }

        [PostgresFact]
        public async Task RollbackScriptUndoesMigration0002AndItCanBeReapplied()
        {
            await using var db = await TempDatabase.CreateAsync();
            await Migrator(db).MigrateAsync();

            var down = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Rollback0002.sql"));
            await db.ExecuteAsync(down);
            Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM information_schema.tables WHERE table_name = 'outboundmessage'"));

            Assert.Equal(new[] { "0002_builtin_mail_server" }, await Migrator(db).MigrateAsync());
        }

        [PostgresFact]
        public async Task OneUserCannotReadOrChangeAnotherUsersMail()
        {
            await using var db = await TempDatabase.CreateAsync();
            await Migrator(db).MigrateAsync();

            long asha, bikash, ashaMail;
            await using (var ctx = db.Context())
            {
                var a = NewUser("asha@test.local");
                var b = NewUser("bikash@test.local");
                ctx.MailUsers.AddRange(a, b);
                await ctx.SaveChangesAsync();
                var mail = new Inbox { mailuserid = a.mailuserid, senderemail = "x@example.org", subject = "Private 50% plan", body = "secret", messageid = "<p1@example.org>", receivedat = DateTime.UtcNow };
                ctx.Inboxes.Add(mail);
                await ctx.SaveChangesAsync();
                (asha, bikash, ashaMail) = (a.mailuserid, b.mailuserid, mail.inboxid);
            }

            await using (var ctx = db.Context())
            {
                var repo = new MailboxRepository(ctx);
                Assert.Null(await repo.GetInboxAsync(bikash, ashaMail));
                Assert.Equal(0, await repo.SetInboxReadAsync(bikash, new[] { ashaMail }, true));
                Assert.Equal(0, await repo.SetInboxTrashAsync(bikash, new[] { ashaMail }, true));
                Assert.Equal(0, await repo.DeleteInboxForeverAsync(bikash, new[] { ashaMail }));
                Assert.Equal(0, (await repo.ListInboxAsync(bikash, MailboxFolder.Inbox, null, 1, 50)).Total);

                Assert.NotNull(await repo.GetInboxAsync(asha, ashaMail));
                Assert.Equal(1, (await repo.ListInboxAsync(asha, MailboxFolder.Inbox, "50%", 1, 50)).Total);
                Assert.Equal(0, (await repo.ListInboxAsync(asha, MailboxFolder.Inbox, "5_%", 1, 50)).Total);
            }
        }

        private static MailUser NewUser(string email) => new()
        {
            fullname = email,
            gender = 'O',
            dateofbirth = new DateOnly(1995, 1, 1),
            mobileno = 9841000000,
            emailaddress = email,
            passwordhash = "x",
            salt = "pbkdf2"
        };
    }
}
