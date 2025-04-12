using GPTMailServer.Controllers;
using GPTMailServer.Data;
using GPTMailServer.Models.ViewModel;
using GPTMailServer.Services.Receive;
using GPTMailServer.Services.Send;
using GPTMailServer.Services.SMTPServer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MimeKit.Cryptography;
using System.Threading.Tasks;
using static GPTMailServer.Models.MailDbModel;

namespace GPTMailServer
{
    public class Program
    {
        public static async Task Main(string[] args)
        {
            var builder = WebApplication.CreateBuilder(args);


            // Add services to the container.
            builder.Services.AddRazorPages();
            builder.Services.AddControllersWithViews();
            builder.Services.AddControllers();
            builder.Services.AddScoped<SendMail>();
            builder.Services.AddScoped<MailDataValidation>();
            builder.Services.AddScoped<ReceiveMailValidation>();
            builder.Services.AddScoped<KeySignManager>();
            builder.Services.AddSession();

            builder.Services.AddHostedService<SmtpServerBackgroundService>();

            builder.Services.AddSingleton<LocalSmtpServer>(sp =>
            {
                var receiveMailValidation = sp.CreateScope().ServiceProvider.GetRequiredService<ReceiveMailValidation>();
                return new LocalSmtpServer(receiveMailValidation);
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




            var app = builder.Build();

            // Configure the HTTP request pipeline.
            if (!app.Environment.IsDevelopment())
            {
                app.UseExceptionHandler("/Home/Error");
                app.UseHsts();
            }

            
            app.MapRazorPages();
            app.UseHttpsRedirection();
            app.UseStaticFiles();
            app.UseRouting();
            app.UseAuthorization();
            app.UseSession();

            app.MapControllerRoute(
                name: "default",
                pattern: "{controller=Home}/{action=Index}/{id?}");

            // Run the application
            await app.RunAsync();
        }
    }

}
