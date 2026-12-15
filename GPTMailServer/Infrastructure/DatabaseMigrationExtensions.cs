using GPTMailServer.Data;
using GPTMailServer.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using static GPTMailServer.Models.MailDbModel;

namespace GPTMailServer.Infrastructure
{
    /// <summary>
    /// Creates the database when it does not exist and applies the EF Core migrations at startup,
    /// the same way CoreAccountingSystem does.
    ///
    /// Safe to run on every startup:
    ///   - EF Core records applied migrations in __MailMigrationsHistory, so only new ones run.
    ///   - MigrateAsync creates the database itself when the login may create databases.
    ///   - Retries while PostgreSQL is still starting (Docker, a service that starts after the app).
    ///   - Then makes sure every configured mail domain (SMTP:Domain, SMTP:AdditionalDomains) is in domainlist.
    /// </summary>
    public static class DatabaseMigrationExtensions
    {
        private const int MaxRetries = 5;
        private const int RetryDelayMs = 3000;

        public static async Task RunMigrationsAsync(this WebApplication app)
        {
            using var scope = app.Services.CreateScope();
            var services = scope.ServiceProvider;
            var logger = services.GetRequiredService<ILogger<MailDbContext>>();

            logger.LogInformation("=== Database migration started ===");
            await MigrateAsync(services.GetRequiredService<MailDbContext>(), logger);

            var smtp = services.GetRequiredService<IOptions<SmtpOptions>>().Value;
            await EnsureDomainsAsync(services.GetRequiredService<MailDbContext>(), smtp, logger);
            logger.LogInformation("=== Database migration completed ===");
        }

        /// <summary>Applies pending migrations, retrying while the database server is not reachable yet.</summary>
        public static async Task MigrateAsync(MailDbContext db, ILogger logger, CancellationToken ct = default)
        {
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    var pending = (await db.Database.GetPendingMigrationsAsync(ct)).ToList();
                    if (pending.Count == 0)
                    {
                        logger.LogInformation("MailDbContext: up to date, no pending migrations.");
                        return;
                    }

                    logger.LogInformation("MailDbContext: applying {Count} pending migration(s): {Names}", pending.Count, string.Join(", ", pending));
                    await db.Database.MigrateAsync(ct);
                    logger.LogInformation("MailDbContext: migrations applied.");
                    return;
                }
                catch (NpgsqlException ex) when (attempt < MaxRetries && ex.IsTransient)
                {
                    logger.LogWarning("MailDbContext: database not ready (attempt {Attempt}/{Max}), retrying in {Delay} ms. {Message}",
                        attempt, MaxRetries, RetryDelayMs, ex.Message);
                    await Task.Delay(RetryDelayMs, ct);
                }
                catch (Exception ex)
                {
                    // Mail must never be accepted into a half-built schema, so the app stops here.
                    logger.LogCritical(ex, "MailDbContext: migration failed. Startup cannot continue until the database is repaired.");
                    throw;
                }
            }
        }

        /// <summary>Adds every configured domain to domainlist. Existing rows, including switched-off ones, are left alone.</summary>
        public static async Task EnsureDomainsAsync(MailDbContext db, SmtpOptions smtp, ILogger logger, CancellationToken ct = default)
        {
            var configured = new[] { smtp.Domain }
                .Concat(smtp.AdditionalDomains ?? Array.Empty<string>())
                .Select(d => (d ?? string.Empty).Trim().TrimEnd('.').ToLowerInvariant())
                .Where(d => d.Length > 0)
                .Distinct()
                .ToList();

            if (configured.Count == 0)
            {
                logger.LogWarning("No mail domain is configured (SMTP:Domain). Nobody can sign up or receive mail until one is added.");
                return;
            }

            var existing = await db.DomainLists.Where(d => configured.Contains(d.DomainName)).Select(d => d.DomainName).ToListAsync(ct);
            var added = configured.Except(existing).ToList();
            if (added.Count == 0)
            {
                return;
            }

            foreach (var name in added)
            {
                db.DomainLists.Add(new DomainList { DomainName = name });
            }

            try
            {
                await db.SaveChangesAsync(ct);
                logger.LogInformation("Mail domain(s) added: {Domains}", string.Join(", ", added));
            }
            catch (DbUpdateException)
            {
                // Another app instance added the same domain at the same moment; the unique index kept one row.
                db.ChangeTracker.Clear();
            }
        }
    }
}
