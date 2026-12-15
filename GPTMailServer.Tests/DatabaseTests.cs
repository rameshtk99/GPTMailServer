using GPTMailServer.Data;
using GPTMailServer.Infrastructure;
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

        /// <summary>Creates an empty database, or with create false only picks a name and leaves creating it to EF Core.</summary>
        public static async Task<TempDatabase> CreateAsync(bool create = true)
        {
            var admin = Environment.GetEnvironmentVariable("GPTMAIL_TEST_DB")!;
            var name = "gptmail_test_" + Guid.NewGuid().ToString("N")[..12];
            if (create)
            {
                await using var conn = new NpgsqlConnection(admin);
                await conn.OpenAsync();
                await using var cmd = new NpgsqlCommand($"CREATE DATABASE \"{name}\"", conn);
                await cmd.ExecuteNonQueryAsync();
            }

            var builder = new NpgsqlConnectionStringBuilder(admin) { Database = name, Pooling = false };
            return new TempDatabase(admin, name, builder.ConnectionString);
        }

        public MailDbContext Context() => ContextFor(ConnectionString);

        public static MailDbContext ContextFor(string connectionString) =>
            new(new DbContextOptionsBuilder<MailDbContext>()
                .UseNpgsql(connectionString, o => o.MigrationsHistoryTable(MailDbContext.MigrationsHistoryTable))
                .Options);

        /// <summary>Builds the schema the same way the app does at startup.</summary>
        public async Task MigrateAsync()
        {
            await using var ctx = Context();
            await DatabaseMigrationExtensions.MigrateAsync(ctx, NullLogger.Instance);
        }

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
        [PostgresFact]
        public async Task StartupCreatesTheDatabaseAndASecondRunChangesNothing()
        {
            await using var db = await TempDatabase.CreateAsync(create: false);

            await db.MigrateAsync();
            await using (var ctx = db.Context())
            {
                Assert.Empty(await ctx.Database.GetPendingMigrationsAsync());
                Assert.NotEmpty(await ctx.Database.GetAppliedMigrationsAsync());
            }

            await db.MigrateAsync();
            Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM information_schema.tables WHERE table_name = 'outboundmessage'"));
        }

        [Fact]
        public void TheMigrationsMatchTheModel()
        {
            // Fails when an entity or MailDbContext changes without "dotnet ef migrations add".
            using var ctx = TempDatabase.ContextFor("Host=localhost;Database=unused");
            Assert.False(ctx.Database.HasPendingModelChanges());
        }

        [PostgresFact]
        public async Task ConfiguredDomainsAreAddedOnceAndKeepTheirState()
        {
            await using var db = await TempDatabase.CreateAsync();
            await db.MigrateAsync();
            var smtp = new GPTMailServer.Options.SmtpOptions { Domain = "Mail.Example.COM.", AdditionalDomains = new[] { "second.example", "mail.example.com" } };

            await using (var ctx = db.Context())
            {
                await DatabaseMigrationExtensions.EnsureDomainsAsync(ctx, smtp, NullLogger.Instance);
            }

            await db.ExecuteAsync("UPDATE domainlist SET isactive = false WHERE domainname = 'second.example'");
            await using (var ctx = db.Context())
            {
                await DatabaseMigrationExtensions.EnsureDomainsAsync(ctx, smtp, NullLogger.Instance);
            }

            Assert.Equal(2L, await db.ScalarAsync<long>("SELECT count(*) FROM domainlist"));
            Assert.False(await db.ScalarAsync<bool>("SELECT isactive FROM domainlist WHERE domainname = 'second.example'"));
            Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM client"));
            Assert.Equal(2L, await db.ScalarAsync<long>("SELECT count(*) FROM domainlist d JOIN client c ON c.clientid = d.clientid WHERE c.name = 'Default client' AND d.allowsignup"));
        }

        [PostgresFact]
        public async Task TheSchemaRefusesBadRows()
        {
            await using var db = await TempDatabase.CreateAsync();
            await db.MigrateAsync();
            await db.ExecuteAsync("INSERT INTO client (name, isactive) VALUES ('Test client', true)");
            await db.ExecuteAsync("INSERT INTO domainlist (domainname, isactive, isdelete, clientid) VALUES ('test.local', true, false, 1)");
            const string user = "INSERT INTO mailuser (fullname, gender, dateofbirth, mobileno, emailaddress, passwordhash, salt, isactive, isdelete, domainlistid) " +
                                "VALUES ('A', 'M', '1990-01-01', '+9779841000000', '{0}', 'x', 'y', true, false, {1})";
            await db.ExecuteAsync(string.Format(user, "a@test.local", 1));

            await Assert.ThrowsAsync<PostgresException>(() => db.ExecuteAsync(string.Format(user, "a@test.local", 1)));   // duplicate address
            await Assert.ThrowsAsync<PostgresException>(() => db.ExecuteAsync(string.Format(user, "B@test.local", 1)));   // not lower case
            await Assert.ThrowsAsync<PostgresException>(() => db.ExecuteAsync(string.Format(user, "c@test.local", 99)));  // unknown domain
            await Assert.ThrowsAsync<PostgresException>(() => db.ExecuteAsync("INSERT INTO domainlist (domainname, isactive, isdelete, clientid) VALUES ('Upper.Example', true, false, 1)"));
            await Assert.ThrowsAsync<PostgresException>(() => db.ExecuteAsync("INSERT INTO domainlist (domainname, isactive, isdelete, clientid) VALUES ('other.example', true, false, 99)")); // unknown client
            await Assert.ThrowsAsync<PostgresException>(() => db.ExecuteAsync("INSERT INTO domainlist (domainname, isactive, isdelete, clientid, maxusers) VALUES ('zero.example', true, false, 1, 0)")); // limit must be positive
            await Assert.ThrowsAsync<PostgresException>(() => db.ExecuteAsync("INSERT INTO client (name, isactive) VALUES ('Test client', true)")); // duplicate client name
        }

        [PostgresFact]
        public async Task OneUserCannotReadOrChangeAnotherUsersMail()
        {
            await using var db = await TempDatabase.CreateAsync();
            await db.MigrateAsync();

            long asha, bikash, ashaMail;
            await using (var ctx = db.Context())
            {
                var domain = new DomainList { DomainName = "test.local", Client = NewClient() };
                ctx.DomainLists.Add(domain);
                await ctx.SaveChangesAsync();
                var a = NewUser("asha@test.local", domain.DomainListId);
                var b = NewUser("bikash@test.local", domain.DomainListId);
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
                Assert.Equal(0, await repo.SetSpamAsync(bikash, new[] { ashaMail }, true));
                Assert.Equal(0, await repo.DeleteInboxForeverAsync(bikash, new[] { ashaMail }));
                Assert.Equal(0, (await repo.ListInboxAsync(bikash, MailboxFolder.Inbox, null, 1, 50)).Total);

                Assert.NotNull(await repo.GetInboxAsync(asha, ashaMail));
                Assert.Equal(1, (await repo.ListInboxAsync(asha, MailboxFolder.Inbox, "50%", 1, 50)).Total);
                Assert.Equal(0, (await repo.ListInboxAsync(asha, MailboxFolder.Inbox, "5_%", 1, 50)).Total);

                Assert.Equal(1, await repo.SetSpamAsync(asha, new[] { ashaMail }, true));
                Assert.Equal(0, (await repo.ListInboxAsync(asha, MailboxFolder.Inbox, null, 1, 50)).Total);
                Assert.Equal(1, (await repo.ListInboxAsync(asha, MailboxFolder.Spam, null, 1, 50)).Total);
            }
        }

        internal static Client NewClient(string name = "Test client") => new() { Name = name };

        internal static MailUser NewUser(string email, long domainId) => new()
        {
            fullname = email,
            gender = 'O',
            dateofbirth = new DateOnly(1995, 1, 1),
            mobileno = "+9779841000000",
            emailaddress = email,
            passwordhash = "x",
            salt = "pbkdf2",
            domainlistid = domainId
        };
    }
}
