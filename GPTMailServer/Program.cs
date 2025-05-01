using GPTMailServer.Data;
using GPTMailServer.Data.Repo;
using GPTMailServer.Services;
using GPTMailServer.Services.Account;
using GPTMailServer.Services.Receive;
using GPTMailServer.Services.Send;
using GPTMailServer.Services.SMTPServer;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

namespace GPTMailServer
{
    public class Program
    {
        public static async Task Main(string[] args)
        {
            var builder = WebApplication.CreateBuilder(args);

            // Add services to the container
            builder.Services.AddRazorPages();
            builder.Services.AddControllersWithViews();
            builder.Services.AddControllers();

            // Register application services
            builder.Services.AddScoped<SendMail>();
            builder.Services.AddScoped<MailDataValidation>();
            builder.Services.AddScoped<ReceiveMailValidation>();
            builder.Services.AddScoped<KeySignManager>();
            builder.Services.AddScoped<AccountService>();
            builder.Services.AddScoped<AccountDB>();
            builder.Services.AddScoped<Encryption>();
            builder.Services.AddScoped<LargeObjectService>();
            builder.Services.AddScoped<ReceiveMailInbox>();
            builder.Services.AddScoped<LogWriter>();
            builder.Services.AddHttpContextAccessor();

            // Add SMTP background service
            builder.Services.AddHostedService<SmtpServerBackgroundService>();

            // Fix: Create LocalSmtpServer with a factory that gets services from the right scope
            builder.Services.AddSingleton<LocalSmtpServer>(provider =>
            {
                using var scope = provider.CreateScope();
                var receiveMailValidation = scope.ServiceProvider.GetRequiredService<ReceiveMailValidation>();
                var configuration = scope.ServiceProvider.GetRequiredService<IConfiguration>();
                var logWriter = scope.ServiceProvider.GetRequiredService<LogWriter>();
                var mailDataValidation = scope.ServiceProvider.GetRequiredService<MailDataValidation>();
                return new LocalSmtpServer(receiveMailValidation, configuration, logWriter, mailDataValidation);
            });

            // connect the database
            try
            {
                builder.Services.AddDbContext<MailDbContext>(options =>
                    options.UseNpgsql(builder.Configuration.GetConnectionString("DefaultConnection")));
                Console.WriteLine("Database connection established successfully.");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Failed to connect to the database: {ex.Message}");
            }



            builder.Services.AddSession(options =>
            {
                options.IdleTimeout = TimeSpan.FromMinutes(15);
                options.Cookie.HttpOnly = true;
                options.Cookie.IsEssential = true;
            });

            builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
                .AddCookie(options =>
                {
                    options.ExpireTimeSpan = TimeSpan.FromMinutes(15);
                    options.SlidingExpiration = true;
                    options.LoginPath = "/Account/Login";
                    options.AccessDeniedPath = "/Account/AccessDenied";
                });

            // Configure Kestrel server options
            builder.WebHost.ConfigureKestrel(serverOptions =>
            {
                serverOptions.Limits.MaxRequestBodySize = 25 * 1024 * 1024; // 25MB
            });

            // Configure Form options
            builder.Services.Configure<FormOptions>(options =>
            {
                options.MultipartBodyLengthLimit = 25 * 1024 * 1024; // 25MB
            });


            var app = builder.Build();

            // Configure the HTTP request pipeline.
            if (!app.Environment.IsDevelopment())
            {
                app.UseExceptionHandler("/Home/Error");
                app.UseHsts();
            }

            app.UseHttpsRedirection();
            app.UseStaticFiles();
            app.UseRouting();
            app.UseAuthentication();
            app.UseAuthorization();
            app.UseSession();

            app.MapRazorPages();
            app.MapControllers();
            app.MapControllerRoute(
                name: "default",
                pattern: "{controller=Home}/{action=Index}/{id?}");

            await app.RunAsync();
        }
    }
}