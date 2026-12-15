using System.Net;
using GPTMailServer.Data;
using GPTMailServer.Data.Repositories;
using GPTMailServer.Infrastructure;
using GPTMailServer.Models.ViewModel;
using GPTMailServer.Options;
using GPTMailServer.Services.Account;
using GPTMailServer.Services.Admin;
using GPTMailServer.Services.Mail;
using GPTMailServer.Services.Smtp;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MimeKit;
using MimeKit.Cryptography;
using Xunit;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace GPTMailServer.Tests
{
    public class DomainNameTests
    {
        [Theory]
        [InlineData("abc.com.np", "abc.com.np")]
        [InlineData("  BBC.Com.NP. ", "bbc.com.np")]
        [InlineData("mail.company-a.com", "mail.company-a.com")]
        [InlineData("नेपाल.com", "xn--l2bey1c2b.com")]
        [InlineData("http://abc.com.np", null)]
        [InlineData("info@abc.com.np", null)]
        [InlineData("abc.com.np/mail", null)]
        [InlineData("abc", null)]
        [InlineData("-abc.com", null)]
        [InlineData("abc..com", null)]
        [InlineData("", null)]
        public void DomainsAreCleanedOrRefused(string input, string? expected)
        {
            Assert.Equal(expected, MasterSettingsService.NormalizeDomain(input));
        }

        [Fact]
        public void ApiKeysAreHashedTheSameWayEveryTime()
        {
            var hash = MasterSettingsService.HashApiKey("gpm_example");
            Assert.Equal(64, hash.Length);
            Assert.Equal(hash, MasterSettingsService.HashApiKey("gpm_example"));
            Assert.NotEqual(hash, MasterSettingsService.HashApiKey("gpm_examplf"));
        }

        [Fact]
        public void DkimKeysAreEncryptedAndCanBeImported()
        {
            var keys = new DkimKeyService(new EphemeralDataProtectionProvider());
            var pair = keys.Generate();
            Assert.DoesNotContain("PRIVATE KEY", pair.ProtectedPrivateKey);
            Assert.Contains("PRIVATE KEY", keys.Unprotect(pair.ProtectedPrivateKey));

            Assert.True(keys.TryImport(keys.Unprotect(pair.ProtectedPrivateKey), out var imported, out _));
            Assert.Equal(pair.PublicKey, imported!.PublicKey);
            Assert.False(keys.TryImport("not a key", out _, out var error));
            Assert.False(string.IsNullOrEmpty(error));
        }
    }

    public class DnsCheckTests
    {
        private sealed class FakeDns : IDnsQuery
        {
            public Dictionary<string, string[]> Txt { get; } = new(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, MxHost[]> Mx { get; } = new(StringComparer.OrdinalIgnoreCase);

            public Task<(DnsStatus Status, IReadOnlyList<string> Records)> GetTxtAsync(string domain, CancellationToken cancellationToken = default) =>
                Task.FromResult<(DnsStatus, IReadOnlyList<string>)>(Txt.TryGetValue(domain, out var r) ? (DnsStatus.Ok, r) : (DnsStatus.NotFound, Array.Empty<string>()));

            public Task<(DnsStatus Status, IReadOnlyList<MxHost> Records)> GetMxAsync(string domain, CancellationToken cancellationToken = default) =>
                Task.FromResult<(DnsStatus, IReadOnlyList<MxHost>)>(Mx.TryGetValue(domain, out var r) ? (DnsStatus.Ok, r) : (DnsStatus.NotFound, Array.Empty<MxHost>()));

            public Task<(DnsStatus Status, IReadOnlyList<IPAddress> Records)> GetAddressesAsync(string host, CancellationToken cancellationToken = default) =>
                Task.FromResult<(DnsStatus, IReadOnlyList<IPAddress>)>((DnsStatus.NotFound, Array.Empty<IPAddress>()));
        }

        [Fact]
        public async Task RecordsThatMatchPassAndMissingOnesAreNamed()
        {
            var dns = new FakeDns();
            var smtp = MsOptions.Create(new SmtpOptions { Domain = "mail.host.example", HostName = "mx.host.example" });
            var service = new DnsCheckService(dns, smtp);
            const string key = "MIIBIjANBgkqhkiG9w0BAQEFAAOCAQ8AMIIBCgKCAQEA";

            var expected = service.ExpectedRecords("abc.com.np", "default", key);
            Assert.Contains(expected, r => r.Type == "MX" && r.Value == "10 mx.host.example");
            Assert.Contains(expected, r => r.Host == "default._domainkey.abc.com.np" && r.Value.EndsWith("p=" + key, StringComparison.Ordinal));

            dns.Mx["abc.com.np"] = new[] { new MxHost("mx.host.example", 10) };
            dns.Txt["abc.com.np"] = new[] { "v=spf1 mx -all" };
            dns.Txt["default._domainkey.abc.com.np"] = new[] { "v=DKIM1; k=rsa; p=" + key };
            var ok = await service.CheckAsync("abc.com.np", "default", key);
            Assert.All(ok.Take(3), r => Assert.Equal(DnsCheckStatus.Ok, r.Status));
            Assert.Equal(DnsCheckStatus.Missing, ok[3].Status); // no DMARC yet

            dns.Mx["bbc.com.np"] = new[] { new MxHost("other.example", 5), new MxHost("mx.host.example", 10) };
            dns.Txt["default._domainkey.bbc.com.np"] = new[] { "v=DKIM1; k=rsa; p=OLDKEY" };
            var bad = await service.CheckAsync("bbc.com.np", "default", key);
            Assert.Equal(DnsCheckStatus.Warning, bad[0].Status);
            Assert.Equal(DnsCheckStatus.Missing, bad[1].Status);
            Assert.NotEqual(DnsCheckStatus.Ok, bad[2].Status);
        }
    }

    public class SignUpFormRuleTests
    {
        private static bool Valid(object model, out List<System.ComponentModel.DataAnnotations.ValidationResult> errors)
        {
            errors = new();
            return System.ComponentModel.DataAnnotations.Validator.TryValidateObject(
                model, new System.ComponentModel.DataAnnotations.ValidationContext(model), errors, validateAllProperties: true);
        }

        private static RegisterViewModel Form(string user, string fullName = "Ram Sharma") => new()
        {
            FullName = fullName, Gender = "M", DateOfBirth = new DateOnly(1990, 1, 1), MobileNo = "9841000000",
            UserName = user, Domain = "abc.com.np", Password = "Correct-horse-1", ConfirmPassword = "Correct-horse-1"
        };

        [Theory]
        [InlineData("ram", true)]
        [InlineData("ram.sharma", true)]
        [InlineData("ram_sharma-2", true)]
        [InlineData("ram--sharma", true)]
        [InlineData("ram..sharma", false)]
        [InlineData("a..b", false)]
        [InlineData(".ram", false)]
        [InlineData("ram.", false)]
        public void UserNamesMustBeValidMailAddresses(string user, bool expected)
        {
            Assert.Equal(expected, Valid(Form(user), out _));
            Assert.Equal(expected, Valid(new MailboxForm { FullName = "Ram Sharma", UserName = user, Password = "Correct-horse-1" }, out _));
        }

        [Fact]
        public void FullNameLongerThanTheColumnIsRefusedWithAClearMessage()
        {
            Assert.True(Valid(Form("ram", new string('N', 100)), out _));
            Assert.False(Valid(Form("ram", new string('N', 101)), out var errors));
            Assert.Contains(errors, e => e.MemberNames.Contains(nameof(RegisterViewModel.FullName)) && e.ErrorMessage == "Use 2 to 100 characters.");
        }
    }

    /// <summary>Two clients, abc.com.np and bbc.com.np, set up through Master Settings on one server.</summary>
    public sealed class MasterSettingsTests : IAsyncLifetime
    {
        private static readonly AdminActor Admin = new("admin@host.example", "127.0.0.1");
        private TempDatabase _db = null!;
        private ServiceProvider _services = null!;

        public async Task InitializeAsync()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("GPTMAIL_TEST_DB")))
            {
                return;
            }

            _db = await TempDatabase.CreateAsync();
            await _db.MigrateAsync();

            var services = new ServiceCollection();
            services.AddLogging();
            services.AddMemoryCache();
            services.AddDbContext<MailDbContext>(o => o.UseNpgsql(_db.ConnectionString, n => n.MigrationsHistoryTable(MailDbContext.MigrationsHistoryTable)));
            services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
            services.AddSingleton<DkimKeyService>();
            services.AddSingleton(MsOptions.Create(new SmtpOptions { Domain = "host.example", DKIMEnabled = true, Selector = "default" }));
            services.AddSingleton(sp => new DkimSigningService(
                sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<SmtpOptions>>(),
                NullLogger<DkimSigningService>.Instance,
                sp.GetRequiredService<IServiceScopeFactory>(),
                sp.GetRequiredService<DkimKeyService>()));
            services.AddScoped<AccountRepository>();
            services.AddSingleton<Microsoft.Extensions.Options.IOptionsMonitor<AdminOptions>>(
                new StaticOptionsMonitor<AdminOptions>(new AdminOptions { Emails = new[] { "owner@abc.com.np", "Boss@abc.com.np" } }));
            services.AddScoped<AccountService>();
            services.AddScoped<LocalDomainService>();
            services.AddScoped<MasterSettingsRepository>();
            services.AddScoped<MasterSettingsService>();
            _services = services.BuildServiceProvider();
        }

        public async Task DisposeAsync()
        {
            if (_services != null)
            {
                await _services.DisposeAsync();
            }

            if (_db != null)
            {
                await _db.DisposeAsync();
            }
        }

        private async Task<T> RunAsync<T>(Func<IServiceProvider, Task<T>> work)
        {
            await using var scope = _services.CreateAsyncScope();
            return await work(scope.ServiceProvider);
        }

        private Task<AdminResult> Settings(Func<MasterSettingsService, Task<AdminResult>> work) =>
            RunAsync(sp => work(sp.GetRequiredService<MasterSettingsService>()));

        private async Task<(long Abc, long Bbc, long AbcDomain, long BbcDomain)> TwoClientsAsync(bool signUp = false, int? maxUsers = null)
        {
            var abc = await Settings(s => s.SaveClientAsync(new ClientForm { Name = "ABC Traders" }, Admin));
            var bbc = await Settings(s => s.SaveClientAsync(new ClientForm { Name = "BBC Suppliers" }, Admin));
            Assert.True(abc.Success && bbc.Success);
            var abcDomain = await Settings(s => s.CreateDomainAsync(new DomainForm { ClientId = abc.Id, DomainName = "ABC.com.np", AllowSignUp = signUp, MaxUsers = maxUsers }, Admin));
            var bbcDomain = await Settings(s => s.CreateDomainAsync(new DomainForm { ClientId = bbc.Id, DomainName = "bbc.com.np", DkimSelector = "mail2026" }, Admin));
            Assert.True(abcDomain.Success, abcDomain.Error);
            Assert.True(bbcDomain.Success, bbcDomain.Error);
            return (abc.Id, bbc.Id, abcDomain.Id, bbcDomain.Id);
        }

        private static MailboxForm Mailbox(string user) => new() { FullName = "Test " + user, UserName = user, Password = "Correct-horse-1" };

        [PostgresFact]
        public async Task TwoClientsGetTheirOwnDomainsKeysAndMailboxes()
        {
            var ids = await TwoClientsAsync();

            Assert.True((await Settings(s => s.CreateMailboxAsync(ids.AbcDomain, Mailbox("ram"), Admin))).Success);
            Assert.True((await Settings(s => s.CreateMailboxAsync(ids.BbcDomain, Mailbox("sita"), Admin))).Success);
            Assert.False((await Settings(s => s.CreateMailboxAsync(ids.AbcDomain, Mailbox("ram"), Admin))).Success);   // taken
            Assert.False((await Settings(s => s.CreateDomainAsync(new DomainForm { ClientId = ids.Bbc, DomainName = "abc.com.np" }, Admin))).Success); // other client can't take it

            await using var ctx = _db.Context();
            var domains = await ctx.DomainLists.Include(d => d.Client).OrderBy(d => d.DomainName).ToListAsync();
            Assert.Equal(new[] { "abc.com.np", "bbc.com.np" }, domains.Select(d => d.DomainName));
            Assert.Equal(new[] { "ABC Traders", "BBC Suppliers" }, domains.Select(d => d.Client!.Name));
            Assert.Equal("mail2026", domains[1].DkimSelector);
            Assert.All(domains, d =>
            {
                Assert.NotNull(d.DkimPublicKey);
                Assert.DoesNotContain("PRIVATE KEY", d.DkimPrivateKeyProtected);
            });
            Assert.NotEqual(domains[0].DkimPublicKey, domains[1].DkimPublicKey);

            var users = await ctx.MailUsers.OrderBy(u => u.emailaddress).Select(u => new { u.emailaddress, u.domainlistid, u.mobileno }).ToListAsync();
            Assert.Equal(new[] { "ram@abc.com.np", "sita@bbc.com.np" }, users.Select(u => u.emailaddress));
            Assert.Null(users[0].mobileno);
            Assert.True(await ctx.AuditLogs.CountAsync() >= 6);

            // The mailbox made by the admin can sign in.
            var signedIn = await RunAsync(sp => sp.GetRequiredService<AccountService>().SignInAsync("ram@abc.com.np", "Correct-horse-1"));
            Assert.NotNull(signedIn);
        }

        [PostgresFact]
        public async Task MailIsSignedWithTheKeyStoredInTheDatabase()
        {
            var ids = await TwoClientsAsync();
            var publicKeys = new Dictionary<string, string>();
            await using (var ctx = _db.Context())
            {
                foreach (var d in await ctx.DomainLists.ToListAsync())
                {
                    publicKeys[d.DkimSelector + "._domainkey." + d.DomainName] = d.DkimPublicKey!;
                }
            }

            var signer = _services.GetRequiredService<DkimSigningService>();
            foreach (var domain in new[] { "abc.com.np", "bbc.com.np" })
            {
                var message = new MimeMessage();
                message.From.Add(MailboxAddress.Parse("info@" + domain));
                message.To.Add(MailboxAddress.Parse("someone@example.org"));
                message.Subject = "Signed from the database";
                message.Date = DateTimeOffset.UtcNow;
                message.MessageId = MimeKit.Utils.MimeUtils.GenerateMessageId(domain);
                message.Body = new TextPart("plain") { Text = "hello" };
                message.Prepare(EncodingConstraint.SevenBit);
                signer.Sign(message);

                var header = message.Headers[message.Headers.IndexOf(HeaderId.DkimSignature)];
                Assert.Contains("d=" + domain, header.Value);
                var result = new DkimVerifier(new Resolver(publicKeys)).Verify(message, header);
                Assert.True(result.Status == DkimSignatureStatus.Pass, domain + ": " + result.Status + " " + result.Reason);
            }

            // After a new key is made, the next message uses it without a restart.
            var oldKey = publicKeys["default._domainkey.abc.com.np"];
            Assert.True((await Settings(s => s.GenerateDkimKeyAsync(ids.AbcDomain, Admin))).Success);
            await using (var ctx = _db.Context())
            {
                publicKeys["default._domainkey.abc.com.np"] = (await ctx.DomainLists.SingleAsync(d => d.DomainName == "abc.com.np")).DkimPublicKey!;
            }

            Assert.NotEqual(oldKey, publicKeys["default._domainkey.abc.com.np"]);
            var again = new MimeMessage();
            again.From.Add(MailboxAddress.Parse("info@abc.com.np"));
            again.To.Add(MailboxAddress.Parse("someone@example.org"));
            again.Subject = "New key";
            again.Body = new TextPart("plain") { Text = "hello again" };
            again.Prepare(EncodingConstraint.SevenBit);
            signer.Sign(again);
            var newHeader = again.Headers[again.Headers.IndexOf(HeaderId.DkimSignature)];
            Assert.Equal(DkimSignatureStatus.Pass, new DkimVerifier(new Resolver(publicKeys)).Verify(again, newHeader).Status);
        }

        private static RegisterViewModel Person(string user, string domain, string? fullName = null) => new()
        {
            FullName = fullName ?? "Person " + user, Gender = "F", DateOfBirth = new DateOnly(1995, 5, 5), MobileNo = "9841000000",
            UserName = user, Domain = domain, Password = "Correct-horse-1", ConfirmPassword = "Correct-horse-1"
        };

        private Task<RegisterResult> SignUp(string user, string domain) =>
            RunAsync(sp => sp.GetRequiredService<AccountService>().RegisterAsync(Person(user, domain)));

        [PostgresFact]
        public async Task SignUpCannotTakeRoleNamesOrASecondAdminAddress()
        {
            var ids = await TwoClientsAsync(signUp: true);

            // Role names stay with the domain owner, whatever the case.
            foreach (var role in new[] { "postmaster", "Abuse", "hostmaster", "webmaster", "mailer-daemon", "no-reply", "noreply", "root" })
            {
                var refused = await SignUp(role, "abc.com.np");
                Assert.False(refused.Success, role);
                Assert.Equal("That user name is reserved. Try another.", refused.Error);
            }

            // The first listed admin may still sign up, so a new server can get its first admin.
            var owner = await SignUp("owner", "abc.com.np");
            Assert.True(owner.Success, owner.Error);

            // Once an admin mailbox exists, nobody can sign up as another listed admin address.
            var boss = await SignUp("boss", "abc.com.np");
            Assert.False(boss.Success);
            Assert.Equal("That user name is reserved. Try another.", boss.Error);

            // Ordinary names are not affected, and an admin can still create a role mailbox.
            Assert.True((await SignUp("hari", "abc.com.np")).Success);
            Assert.True((await Settings(s => s.CreateMailboxAsync(ids.AbcDomain, Mailbox("postmaster"), Admin))).Success);
            Assert.True((await Settings(s => s.CreateMailboxAsync(ids.AbcDomain, Mailbox("boss"), Admin))).Success);
        }

        [PostgresFact]
        public async Task AnAdminPasswordResetEndsSessionsSignedInWithTheOldPassword()
        {
            var ids = await TwoClientsAsync();
            var created = await Settings(s => s.CreateMailboxAsync(ids.AbcDomain, Mailbox("ram"), Admin));
            Assert.True(created.Success, created.Error);

            var user = await RunAsync(sp => sp.GetRequiredService<AccountService>().SignInAsync("ram@abc.com.np", "Correct-horse-1"));
            var oldStamp = SessionStamp.For(user!.passwordhash);

            Assert.True(await CookieStillValidAsync(created.Id, oldStamp));
            Assert.True(await CookieStillValidAsync(created.Id, stamp: null)); // cookies from before this change keep working

            Assert.True((await Settings(s => s.ResetPasswordAsync(ids.AbcDomain, created.Id, "Brand-new-pass-9", Admin))).Success);

            Assert.False(await CookieStillValidAsync(created.Id, oldStamp));
            var again = await RunAsync(sp => sp.GetRequiredService<AccountService>().SignInAsync("ram@abc.com.np", "Brand-new-pass-9"));
            Assert.True(await CookieStillValidAsync(created.Id, SessionStamp.For(again!.passwordhash)));
        }

        /// <summary>Runs the cookie check the way the app does on each request, and says whether the sign-in survives.</summary>
        private async Task<bool> CookieStillValidAsync(long userId, string? stamp)
        {
            await using var scope = _services.CreateAsyncScope();
            var claims = new List<System.Security.Claims.Claim>
            {
                new(System.Security.Claims.ClaimTypes.NameIdentifier, userId.ToString(System.Globalization.CultureInfo.InvariantCulture))
            };
            if (stamp != null)
            {
                claims.Add(new(SessionStamp.ClaimType, stamp));
            }

            var principal = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(claims, "Cookies"));
            var http = new Microsoft.AspNetCore.Http.DefaultHttpContext { RequestServices = new SignOutCatcher(scope.ServiceProvider) };
            var scheme = new Microsoft.AspNetCore.Authentication.AuthenticationScheme("Cookies", null, typeof(Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationHandler));
            var ticket = new Microsoft.AspNetCore.Authentication.AuthenticationTicket(principal, "Cookies");
            var context = new Microsoft.AspNetCore.Authentication.Cookies.CookieValidatePrincipalContext(
                http, scheme, new Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationOptions(), ticket);

            await ActiveUserValidator.ValidateAsync(context);
            return context.Principal != null;
        }

        /// <summary>Hands out the test services, plus an authentication service that accepts a sign-out.</summary>
        private sealed class SignOutCatcher : IServiceProvider, Microsoft.AspNetCore.Authentication.IAuthenticationService
        {
            private readonly IServiceProvider _inner;

            public SignOutCatcher(IServiceProvider inner) => _inner = inner;

            public object? GetService(Type serviceType) =>
                serviceType == typeof(Microsoft.AspNetCore.Authentication.IAuthenticationService) ? this : _inner.GetService(serviceType);

            public Task<Microsoft.AspNetCore.Authentication.AuthenticateResult> AuthenticateAsync(Microsoft.AspNetCore.Http.HttpContext context, string? scheme) =>
                Task.FromResult(Microsoft.AspNetCore.Authentication.AuthenticateResult.NoResult());

            public Task ChallengeAsync(Microsoft.AspNetCore.Http.HttpContext context, string? scheme, Microsoft.AspNetCore.Authentication.AuthenticationProperties? properties) => Task.CompletedTask;

            public Task ForbidAsync(Microsoft.AspNetCore.Http.HttpContext context, string? scheme, Microsoft.AspNetCore.Authentication.AuthenticationProperties? properties) => Task.CompletedTask;

            public Task SignInAsync(Microsoft.AspNetCore.Http.HttpContext context, string? scheme, System.Security.Claims.ClaimsPrincipal principal, Microsoft.AspNetCore.Authentication.AuthenticationProperties? properties) => Task.CompletedTask;

            public Task SignOutAsync(Microsoft.AspNetCore.Http.HttpContext context, string? scheme, Microsoft.AspNetCore.Authentication.AuthenticationProperties? properties) => Task.CompletedTask;
        }

        [PostgresFact]
        public async Task SignUpFollowsEachDomainsSettings()
        {
            var ids = await TwoClientsAsync(signUp: true, maxUsers: 1);
            var listed = await RunAsync(sp => sp.GetRequiredService<AccountRepository>().GetSignUpDomainsAsync());
            Assert.Equal(new[] { "abc.com.np" }, listed); // bbc.com.np has sign-up off

            var refused = await RunAsync(sp => sp.GetRequiredService<AccountService>().RegisterAsync(Person("hari", "bbc.com.np")));
            Assert.False(refused.Success);
            var first = await RunAsync(sp => sp.GetRequiredService<AccountService>().RegisterAsync(Person("hari", "abc.com.np")));
            Assert.True(first.Success, first.Error);
            var overLimit = await RunAsync(sp => sp.GetRequiredService<AccountService>().RegisterAsync(Person("gita", "abc.com.np")));
            Assert.False(overLimit.Success);
            Assert.False((await Settings(s => s.CreateMailboxAsync(ids.AbcDomain, Mailbox("gita"), Admin))).Success); // admin is held to the limit too
        }

        [PostgresFact]
        public async Task PostmasterMailGoesToTheMailboxEachDomainChose()
        {
            var ids = await TwoClientsAsync();
            Assert.True((await Settings(s => s.CreateMailboxAsync(ids.AbcDomain, Mailbox("admin"), Admin))).Success);
            Assert.False((await Settings(s => s.UpdateDomainAsync(new DomainForm { DomainId = ids.AbcDomain, ClientId = ids.Abc, DomainName = "abc.com.np", PostmasterAddress = "sita@bbc.com.np" }, Admin))).Success);
            Assert.True((await Settings(s => s.UpdateDomainAsync(new DomainForm { DomainId = ids.AbcDomain, ClientId = ids.Abc, DomainName = "abc.com.np", PostmasterAddress = "admin@abc.com.np" }, Admin))).Success);

            var rules = await RunAsync(sp => sp.GetRequiredService<AccountRepository>().GetSignUpRulesAsync("abc.com.np"));
            Assert.Equal("admin@abc.com.np", rules!.PostmasterAddress);
        }

        [PostgresFact]
        public async Task ApiKeysOnlyWorkForTheirOwnClient()
        {
            var ids = await TwoClientsAsync();
            var created = await Settings(s => s.CreateApiKeyAsync(ids.Abc, "Billing system", Admin));
            Assert.True(created.Success);
            Assert.StartsWith(MasterSettingsService.ApiKeyPrefix, created.Secret);

            await using (var ctx = _db.Context())
            {
                var stored = await ctx.ClientApiKeys.SingleAsync();
                Assert.NotEqual(created.Secret, stored.KeyHash);
                Assert.DoesNotContain(created.Secret!, stored.KeyHash);
            }

            var hash = MasterSettingsService.HashApiKey(created.Secret!);
            await RunAsync(async sp =>
            {
                var repo = sp.GetRequiredService<MasterSettingsRepository>();
                Assert.Equal(ids.Abc, await repo.FindClientForApiKeyAsync(hash));
                Assert.True(await repo.ClientOwnsActiveDomainAsync(ids.Abc, "abc.com.np"));
                Assert.False(await repo.ClientOwnsActiveDomainAsync(ids.Abc, "bbc.com.np"));
                Assert.Null(await repo.FindClientForApiKeyAsync(MasterSettingsService.HashApiKey("gpm_wrong")));
                return true;
            });

            await using (var ctx = _db.Context())
            {
                var keyId = (await ctx.ClientApiKeys.SingleAsync()).ClientApiKeyId;
                Assert.True((await Settings(s => s.RevokeApiKeyAsync(ids.Abc, keyId, Admin))).Success);
            }

            Assert.Null(await RunAsync(sp => sp.GetRequiredService<MasterSettingsRepository>().FindClientForApiKeyAsync(hash)));
        }

        [PostgresFact]
        public async Task MailApiRefusesAClientKeyOutsideItsOwnDomains()
        {
            var ids = await TwoClientsAsync();
            var created = await Settings(s => s.CreateApiKeyAsync(ids.Abc, "Billing system", Admin));
            Assert.True(created.Success);
            var key = created.Secret!;

            // Refusals happen before any mail is built, so the send pipeline is not needed here.
            async Task<int?> CallAsync(string? sender, string? apiKey, string? authorization = null)
            {
                await using var scope = _services.CreateAsyncScope();
                var sp = scope.ServiceProvider;
                var controller = new GPTMailServer.Controllers.SMTPController(
                    new GPTMailServer.Services.Security.ApiCredentialValidator(new StaticOptionsMonitor<MailApiOptions>(new MailApiOptions { Username = "api", Password = "server-secret" })),
                    null!, null!,
                    sp.GetRequiredService<AccountRepository>(),
                    sp.GetRequiredService<MasterSettingsRepository>(),
                    sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<SmtpOptions>>(),
                    NullLogger<GPTMailServer.Controllers.SMTPController>.Instance);
                var http = new Microsoft.AspNetCore.Http.DefaultHttpContext();
                if (apiKey != null)
                {
                    http.Request.Headers["X-Api-Key"] = apiKey;
                }

                if (authorization != null)
                {
                    http.Request.Headers.Authorization = authorization;
                }

                controller.ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext { HttpContext = http };
                var result = await controller.SendSingleMailAsync(new GPTMailServer.Models.SingleMailRequest
                {
                    Sender = sender, Recipient = "sita@bbc.com.np", Subject = "Hello", Body = "Hi"
                }, CancellationToken.None);
                return (result as Microsoft.AspNetCore.Mvc.Infrastructure.IStatusCodeActionResult)?.StatusCode;
            }

            Assert.Equal(401, await CallAsync("info@abc.com.np", null));                     // no credentials
            Assert.Equal(401, await CallAsync("info@abc.com.np", "gpm_unknown"));            // unknown key
            Assert.Equal(401, await CallAsync("info@abc.com.np", null, "Basic " + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("api:" + key))));
            Assert.Equal(403, await CallAsync("info@bbc.com.np", key));                      // other client's domain
            Assert.Equal(403, await CallAsync("Info@BBC.com.np", key));                      // case does not get round it
            Assert.Equal(403, await CallAsync("info@gmail.com", key));                       // a domain nobody hosts
            Assert.Equal(403, await CallAsync("info@bbc.com.np", null, "Bearer " + key));    // Bearer form, same rule
            Assert.Equal(400, await CallAsync(null, key));                                   // a key has no default sender

            Assert.True((await Settings(s => s.SetDomainActiveAsync(ids.AbcDomain, false, Admin))).Success);
            Assert.Equal(403, await CallAsync("info@abc.com.np", key));                      // own domain, switched off
            Assert.True((await Settings(s => s.SetDomainActiveAsync(ids.AbcDomain, true, Admin))).Success);

            Assert.True((await Settings(s => s.SetClientActiveAsync(ids.Abc, false, Admin))).Success);
            Assert.Equal(401, await CallAsync("info@abc.com.np", key));                      // client switched off
        }

        [PostgresFact]
        public async Task TurningAClientOffStopsItsDomainsAndUsers()
        {
            var ids = await TwoClientsAsync();
            Assert.True((await Settings(s => s.CreateMailboxAsync(ids.AbcDomain, Mailbox("ram"), Admin))).Success);
            Assert.True((await Settings(s => s.CreateMailboxAsync(ids.BbcDomain, Mailbox("sita"), Admin))).Success);

            Assert.True((await Settings(s => s.SetClientActiveAsync(ids.Abc, false, Admin))).Success);
            var domains = await RunAsync(sp => sp.GetRequiredService<AccountRepository>().GetActiveDomainsAsync());
            Assert.DoesNotContain("abc.com.np", domains);
            Assert.Contains("bbc.com.np", domains);
            Assert.Null(await RunAsync(sp => sp.GetRequiredService<AccountService>().SignInAsync("ram@abc.com.np", "Correct-horse-1")));
            Assert.NotNull(await RunAsync(sp => sp.GetRequiredService<AccountService>().SignInAsync("sita@bbc.com.np", "Correct-horse-1")));

            Assert.True((await Settings(s => s.SetClientActiveAsync(ids.Abc, true, Admin))).Success);
            Assert.True((await Settings(s => s.SetDomainActiveAsync(ids.BbcDomain, false, Admin))).Success);
            Assert.NotNull(await RunAsync(sp => sp.GetRequiredService<AccountService>().SignInAsync("ram@abc.com.np", "Correct-horse-1")));
            Assert.Null(await RunAsync(sp => sp.GetRequiredService<AccountService>().SignInAsync("sita@bbc.com.np", "Correct-horse-1")));
        }

        [PostgresFact]
        public async Task AnAdminCannotLockThemselvesOut()
        {
            var ids = await TwoClientsAsync();
            Assert.True((await Settings(s => s.CreateMailboxAsync(ids.AbcDomain, Mailbox("boss"), Admin))).Success);
            var me = new AdminActor("boss@abc.com.np", null);
            long bossId;
            await using (var ctx = _db.Context())
            {
                bossId = (await ctx.MailUsers.SingleAsync(u => u.emailaddress == "boss@abc.com.np")).mailuserid;
            }

            Assert.False((await Settings(s => s.SetClientActiveAsync(ids.Abc, false, me))).Success);
            Assert.False((await Settings(s => s.SetDomainActiveAsync(ids.AbcDomain, false, me))).Success);
            Assert.False((await Settings(s => s.SetMailboxActiveAsync(ids.AbcDomain, bossId, false, me))).Success);
            Assert.True((await Settings(s => s.SetClientActiveAsync(ids.Bbc, false, me))).Success);
        }

        /// <summary>Answers DKIM key lookups from the keys in the test database, with no real DNS.</summary>
        private sealed class Resolver : IDnsResolver
        {
            private readonly Dictionary<string, string> _keys;

            public Resolver(Dictionary<string, string> keys) => _keys = keys;

            public DnsTxtResponse QueryTxt(string domain, CancellationToken cancellationToken = default) =>
                _keys.TryGetValue(domain.TrimEnd('.').ToLowerInvariant(), out var key)
                    ? new DnsTxtResponse(new[] { DkimKeyService.DnsRecordValue(key) })
                    : new DnsTxtResponse(DnsQueryStatus.NonExistentDomain);

            public Task<DnsTxtResponse> QueryTxtAsync(string domain, CancellationToken cancellationToken = default) =>
                Task.FromResult(QueryTxt(domain, cancellationToken));
        }
    }

    public class MigrationUpgradeTests
    {
        [PostgresFact]
        public async Task DomainsFromBeforeMasterSettingsMoveToTheDefaultClient()
        {
            await using var db = await TempDatabase.CreateAsync(create: false);
            await using (var ctx = db.Context())
            {
                await ctx.GetService<IMigrator>().MigrateAsync("20261215104453_InitialCreate");
            }

            await db.ExecuteAsync("INSERT INTO domainlist (domainname, isactive, isdelete) VALUES ('old.example', true, false)");
            await db.MigrateAsync();

            Assert.Equal("Default client", await db.ScalarAsync<string>("SELECT c.name FROM domainlist d JOIN client c ON c.clientid = d.clientid WHERE d.domainname = 'old.example'"));
            Assert.True(await db.ScalarAsync<bool>("SELECT allowsignup FROM domainlist WHERE domainname = 'old.example'"));
        }
    }
}
