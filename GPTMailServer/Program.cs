using System.Threading.RateLimiting;
using GPTMailServer.Controllers;
using GPTMailServer.Data;
using GPTMailServer.Data.Migrations;
using GPTMailServer.Data.Repositories;
using GPTMailServer.Options;
using GPTMailServer.Services.Account;
using GPTMailServer.Services.Delivery;
using GPTMailServer.Services.Mail;
using GPTMailServer.Services.Security;
using GPTMailServer.Services.Smtp;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GPTMailServer
{
    public class Program
    {
        public static async Task Main(string[] args)
        {
            var builder = WebApplication.CreateBuilder(args);
            ConfigureServices(builder);

            var app = builder.Build();
            await MigrateDatabaseAsync(app);
            ConfigurePipeline(app);

            await app.RunAsync();
        }

        public static void ConfigureServices(WebApplicationBuilder builder)
        {
            var services = builder.Services;
            var configuration = builder.Configuration;

            services.Configure<SmtpOptions>(configuration.GetSection(SmtpOptions.SectionName));
            services.Configure<StorageOptions>(configuration.GetSection(StorageOptions.SectionName));
            services.Configure<MailApiOptions>(configuration.GetSection(MailApiOptions.SectionName));
            services.Configure<DeliveryOptions>(configuration.GetSection(DeliveryOptions.SectionName));

            var connectionString = configuration.GetConnectionString("DefaultConnection");
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                throw new InvalidOperationException(
                    "ConnectionStrings:DefaultConnection is not set. Put it in user secrets or the environment variable ConnectionStrings__DefaultConnection.");
            }

            services.AddDbContext<MailDbContext>(options =>
                options.UseNpgsql(connectionString, npgsql => npgsql.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery)));

            services.AddMemoryCache();
            services.AddHttpContextAccessor();
            services.AddControllersWithViews(options =>
            {
                // Every form post from the web pages must carry the anti-forgery token (CSRF protection).
                options.Filters.Add(new AutoValidateAntiforgeryTokenAttribute());
            });
            services.AddAntiforgery(options =>
            {
                options.HeaderName = "RequestVerificationToken";
                options.Cookie.HttpOnly = true;
                options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                options.Cookie.SameSite = SameSiteMode.Strict;
            });

            // Repositories
            services.AddScoped<AccountRepository>();
            services.AddScoped<MailboxRepository>();
            services.AddScoped<OutboundQueueRepository>();

            // Mail services
            services.AddSingleton<AttachmentStore>();
            services.AddSingleton<DkimSigningService>();
            services.AddSingleton<ApiCredentialValidator>();
            services.AddScoped<LocalDomainService>();
            services.AddScoped<AccountService>();
            services.AddScoped<InboundMailStore>();
            services.AddScoped<OutgoingMailService>();
            services.AddScoped<MailboxService>();
            services.AddScoped<BounceService>();

            // Built-in SMTP server (receiving) and delivery queue (sending)
            services.AddSingleton<IDnsQuery, DnsQuery>();
            services.AddSingleton<ISpfValidator, SpfValidator>();
            services.AddSingleton<IMxResolver, MxResolver>();
            services.AddSingleton<IRemoteDeliveryAgent, RemoteDeliveryAgent>();
            services.AddSingleton<IInboundMailHandler, ScopedInboundMailHandler>();
            services.AddSingleton<SmtpServerHost>();
            services.AddHostedService(sp => sp.GetRequiredService<SmtpServerHost>());
            services.AddSingleton<OutboundDeliveryWorker>();
            services.AddHostedService(sp => sp.GetRequiredService<OutboundDeliveryWorker>());

            services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
                .AddCookie(options =>
                {
                    options.Cookie.Name = "GPTMail.Auth";
                    options.Cookie.HttpOnly = true;
                    options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                    options.Cookie.SameSite = SameSiteMode.Lax;
                    options.ExpireTimeSpan = TimeSpan.FromMinutes(60);
                    options.SlidingExpiration = true;
                    options.LoginPath = "/Account/Login";
                    options.LogoutPath = "/Account/Logout";
                    options.AccessDeniedPath = "/Account/AccessDenied";
                    options.Events.OnRedirectToLogin = context =>
                    {
                        // Background calls from the page get 401 instead of the login page's HTML.
                        if (context.Request.Headers.XRequestedWith == "XMLHttpRequest")
                        {
                            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                            return Task.CompletedTask;
                        }

                        context.Response.Redirect(context.RedirectUri);
                        return Task.CompletedTask;
                    };
                });
            services.AddAuthorization();

            services.AddRateLimiter(options =>
            {
                options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
                options.AddPolicy(RateLimitPolicies.SignIn, context => RateLimitPartition.GetFixedWindowLimiter(
                    context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
                options.AddPolicy(RateLimitPolicies.Api, context => RateLimitPartition.GetFixedWindowLimiter(
                    context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    _ => new FixedWindowRateLimiterOptions { PermitLimit = 120, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
            });

            builder.WebHost.ConfigureKestrel(options =>
            {
                options.Limits.MaxRequestBodySize = 30 * 1024 * 1024;
            });
            services.Configure<FormOptions>(options =>
            {
                options.MultipartBodyLengthLimit = 30 * 1024 * 1024;
            });
        }

        public static async Task MigrateDatabaseAsync(WebApplication app)
        {
            var connectionString = app.Configuration.GetConnectionString("DefaultConnection")!;
            var migrator = new SchemaMigrator(connectionString, app.Services.GetRequiredService<ILogger<SchemaMigrator>>());
            await migrator.MigrateAsync();
        }

        public static void ConfigurePipeline(WebApplication app)
        {
            if (!app.Environment.IsDevelopment())
            {
                app.UseExceptionHandler("/Home/Error");
                app.UseHsts();
            }

            app.Use(async (context, next) =>
            {
                var headers = context.Response.Headers;
                headers["X-Content-Type-Options"] = "nosniff";
                headers["Referrer-Policy"] = "same-origin";
                if (!headers.ContainsKey("Content-Security-Policy"))
                {
                    headers["X-Frame-Options"] = "SAMEORIGIN";
                }

                await next();
            });

            app.UseHttpsRedirection();
            app.UseStaticFiles();
            app.UseRouting();
            app.UseRateLimiter();
            app.UseAuthentication();
            app.UseAuthorization();

            app.MapControllers();
            app.MapControllerRoute(
                name: "default",
                pattern: "{controller=Home}/{action=Index}/{id?}");
        }
    }
}
