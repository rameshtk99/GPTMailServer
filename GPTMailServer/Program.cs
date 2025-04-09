using GPTMailServer.Controllers;
using GPTMailServer.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MimeKit.Cryptography;
using System.Threading.Tasks;

namespace GPTMailServer
{
    public class Program
    {
        public static async Task Main(string[] args)
        {
            var builder = WebApplication.CreateBuilder(args);

            
            //// Paths to save the generated keys
            //string privateKeyPath = "C:\\DKIM\\dkim_private.pem";
            //string publicKeyPath = "C:\\DKIM\\dkim_public.pem";

            //// Generate DKIM keys
            //DkimKeyGenerator.GenerateDkimKeys(privateKeyPath, publicKeyPath);

            // Add services to the container.
            builder.Services.AddControllersWithViews();
            builder.Services.AddControllers();
            builder.Services.AddScoped<SendMail>();
            builder.Services.AddScoped<MailDataValidation>();
            builder.Services.AddScoped<ReceiveMailValidation>();
            builder.Services.AddScoped<KeySignManager>();

            builder.Services.AddHostedService<SmtpServerBackgroundService>();

            builder.Services.AddSingleton<LocalSmtpServer>(sp =>
            {
                var receiveMailValidation = sp.CreateScope().ServiceProvider.GetRequiredService<ReceiveMailValidation>();
                return new LocalSmtpServer(receiveMailValidation);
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
            app.UseAuthorization();

            app.MapControllerRoute(
                name: "default",
                pattern: "{controller=Home}/{action=Index}/{id?}");

            // Run the application
            await app.RunAsync();
        }
    }

}
