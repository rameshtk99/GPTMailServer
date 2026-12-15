using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace GPTMailServer.Data
{
    /// <summary>
    /// Used only by the dotnet-ef tool ("dotnet ef migrations add ..."), so that adding a migration
    /// needs no running app, SMTP listener or real connection string.
    /// "dotnet ef database update" reads ConnectionStrings__DefaultConnection when it is set.
    /// </summary>
    public sealed class DesignTimeMailDbContextFactory : IDesignTimeDbContextFactory<MailDbContext>
    {
        public MailDbContext CreateDbContext(string[] args)
        {
            var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection")
                ?? "Host=localhost;Database=gptmailserver;Username=postgres";
            var options = new DbContextOptionsBuilder<MailDbContext>()
                .UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable(MailDbContext.MigrationsHistoryTable))
                .Options;
            return new MailDbContext(options);
        }
    }
}
