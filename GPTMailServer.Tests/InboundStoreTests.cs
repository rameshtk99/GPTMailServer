using System.Text;
using GPTMailServer.Data;
using GPTMailServer.Data.Repositories;
using GPTMailServer.Options;
using GPTMailServer.Services.Mail;
using GPTMailServer.Services.Smtp;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using static GPTMailServer.Models.MailDbModel;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace GPTMailServer.Tests
{
    internal sealed class TestEnvironment : IWebHostEnvironment
    {
        public TestEnvironment(string root)
        {
            ContentRootPath = root;
            WebRootPath = root;
        }

        public string WebRootPath { get; set; }
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string ApplicationName { get; set; } = "GPTMailServer";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public string ContentRootPath { get; set; }
        public string EnvironmentName { get; set; } = "Testing";
    }

    /// <summary>
    /// Feeds real-world shaped messages (Gmail, Outlook, Apple Mail, old mailers) into the inbox store
    /// with a real PostgreSQL database and checks that every part lands in the inbox, not only the raw copy.
    /// </summary>
    public sealed class InboundStoreTests : IAsyncLifetime
    {
        private TempDatabase _db = null!;
        private string _root = null!;
        private readonly SmtpOptions _smtp = new() { Domain = "test.local", DefaultSenderId = "bikash@test.local" };
        private long _bikash;
        private long _asha;

        public async Task InitializeAsync()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("GPTMAIL_TEST_DB")))
            {
                return;
            }

            _db = await TempDatabase.CreateAsync();
            await _db.MigrateAsync();
            _root = Path.Combine(Path.GetTempPath(), "gptmail-qa-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);

            await using var ctx = _db.Context();
            var owner = DatabaseTests.NewClient();
            var main = new DomainList { DomainName = "test.local", Client = owner };
            var second = new DomainList { DomainName = "second.example", Client = DatabaseTests.NewClient("Second client") };
            var off = new DomainList { DomainName = "off.example", IsActive = false, Client = owner };
            ctx.DomainLists.AddRange(main, second, off);
            await ctx.SaveChangesAsync();
            var b = DatabaseTests.NewUser("bikash@test.local", main.DomainListId);
            var a = DatabaseTests.NewUser("asha@test.local", main.DomainListId);
            ctx.MailUsers.AddRange(b, a,
                DatabaseTests.NewUser("sita@second.example", second.DomainListId),
                DatabaseTests.NewUser("gita@off.example", off.DomainListId));
            await ctx.SaveChangesAsync();
            (_bikash, _asha) = (b.mailuserid, a.mailuserid);
        }

        public async Task DisposeAsync()
        {
            if (_db != null)
            {
                await _db.DisposeAsync();
            }

            if (_root != null && Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }

        private (InboundMailStore Store, MailDbContext Ctx) NewStore()
        {
            var ctx = _db.Context();
            var accounts = new AccountRepository(ctx);
            var domains = new LocalDomainService(accounts, new MemoryCache(new MemoryCacheOptions()));
            var files = new AttachmentStore(
                MsOptions.Create(new StorageOptions { Inbox = Path.Combine(_root, "Inbox"), Sent = Path.Combine(_root, "Sent"), Draft = Path.Combine(_root, "Draft") }),
                new TestEnvironment(_root));
            return (new InboundMailStore(ctx, accounts, domains, files, MsOptions.Create(_smtp), NullLogger<InboundMailStore>.Instance), ctx);
        }

        private async Task<Inbox> DeliverAsync(string raw, string to = "bikash@test.local", string mailFrom = "sender@example.org")
        {
            return await DeliverBytesAsync(Encoding.UTF8.GetBytes(raw.Replace("\r\n", "\n").Replace("\n", "\r\n")), to, mailFrom);
        }

        private async Task<Inbox> DeliverBytesAsync(byte[] raw, string to = "bikash@test.local", string mailFrom = "sender@example.org")
        {
            var (store, ctx) = NewStore();
            await using (ctx)
            {
                var result = await store.DeliverToLocalAsync(new[] { to }, raw, mailFrom, spam: false, CancellationToken.None);
                Assert.Equal(new[] { to }, result.Delivered);
            }

            await using var read = _db.Context();
            return await read.Inboxes.Include(i => i.attachments).OrderByDescending(i => i.inboxid).FirstAsync();
        }

        [PostgresFact]
        public async Task GmailAlternativeWithNepaliSubjectIsStored()
        {
            var mail = await DeliverAsync(@"From: =?UTF-8?B?4KSw4KS+4KSuIOCkuOCkvuCkuQ==?= <ram@gmail.com>
To: bikash@test.local
Subject: =?UTF-8?B?4KSo4KSu4KS44KWN4KSk4KWHIOCkleCkviDgpKrgpLDgpYDgpJXgpY3gpLfgpL4=?=
Date: Tue, 15 Dec 2026 10:00:00 +0545
Message-ID: <CAgmail-1@mail.gmail.com>
MIME-Version: 1.0
Content-Type: multipart/alternative; boundary=""000000000000abc""

--000000000000abc
Content-Type: text/plain; charset=""UTF-8""
Content-Transfer-Encoding: base64

4KSo4KSu4KS44KWN4KSk4KWHLCDgpLDgpL7gpK7gpKzgpL4K
--000000000000abc
Content-Type: text/html; charset=""UTF-8""
Content-Transfer-Encoding: quoted-printable

<div dir=3D""ltr"">Hello <b>Bikash</b></div>
--000000000000abc--
");
            Assert.Equal("राम साह", mail.sendername);
            Assert.Equal("ram@gmail.com", mail.senderemail);
            Assert.Equal("नमस्ते का परीक्षा", mail.subject);
            Assert.StartsWith("नमस्ते", mail.body!);
            Assert.Contains("<b>Bikash</b>", mail.htmlbody);
            Assert.Equal("<CAgmail-1@mail.gmail.com>", "<" + mail.messageid + ">");
            Assert.True(File.Exists(mail.rawpath));
            Assert.Empty(mail.attachments);
        }

        [PostgresFact]
        public async Task AttachmentsWithAndWithoutDispositionAreStored()
        {
            var pdf = Convert.ToBase64String(Encoding.ASCII.GetBytes("%PDF-1.4 fake"));
            var mail = await DeliverAsync($@"From: Office <office@example.org>
To: bikash@test.local
Subject: Two files
Message-ID: <files-1@example.org>
MIME-Version: 1.0
Content-Type: multipart/mixed; boundary=""b1""

--b1
Content-Type: text/plain; charset=us-ascii

See attached.
--b1
Content-Type: application/pdf; name=""report.pdf""
Content-Disposition: attachment; filename=""report.pdf""
Content-Transfer-Encoding: base64

{pdf}
--b1
Content-Type: application/vnd.ms-excel; name=""old-mailer.xls""
Content-Transfer-Encoding: base64

{pdf}
--b1
Content-Type: application/octet-stream
Content-Disposition: attachment; filename*=UTF-8''%E0%A4%AC%E0%A4%BF%E0%A4%B2.txt
Content-Transfer-Encoding: base64

{pdf}
--b1--
");
            Assert.Equal("See attached.", mail.body!.Trim());
            Assert.True(mail.hasattachments);
            var names = mail.attachments.Select(a => a.filename).OrderBy(n => n).ToList();
            Assert.Equal(new[] { "old-mailer.xls", "report.pdf", "बिल.txt" }, names);
            Assert.All(mail.attachments, a => Assert.Equal("%PDF-1.4 fake", File.ReadAllText(a.filepath!)));
        }

        [PostgresFact]
        public async Task InlineImagesAndSplitTextBodiesAreKept()
        {
            var png = Convert.ToBase64String(new byte[] { 0x89, 0x50, 0x4E, 0x47, 1, 2, 3 });
            var mail = await DeliverAsync($@"From: Apple <apple@example.org>
To: bikash@test.local
Subject: Inline
Message-ID: <inline-1@example.org>
MIME-Version: 1.0
Content-Type: multipart/mixed; boundary=""outer""

--outer
Content-Type: text/plain; charset=us-ascii

Before the picture.
--outer
Content-Type: image/png; name=""photo.png""
Content-Disposition: inline; filename=""photo.png""
Content-Transfer-Encoding: base64

{png}
--outer
Content-Type: text/plain; charset=us-ascii

After the picture.
--outer
Content-Type: multipart/related; boundary=""rel""

--rel
Content-Type: text/html; charset=us-ascii

<p>Logo: <img src=""cid:logo@x""></p>
--rel
Content-Type: image/png
Content-ID: <logo@x>
Content-Transfer-Encoding: base64

{png}
--rel--
--outer--
");
            Assert.Contains("Before the picture.", mail.body);
            Assert.Contains("After the picture.", mail.body);
            Assert.Contains("cid:logo@x", mail.htmlbody);
            Assert.Contains(mail.attachments, a => a.filename == "photo.png");
            Assert.Contains(mail.attachments, a => a.isinline && a.contentid == "logo@x");
        }

        [PostgresFact]
        public async Task LegacyCharsetsAndBareMessagesAreStored()
        {
            var latin = Encoding.Latin1.GetBytes("From: José <jose@example.es>\r\nTo: bikash@test.local\r\nSubject: =?windows-1252?Q?Caf=E9_=80?=\r\nMIME-Version: 1.0\r\nContent-Type: text/plain; charset=windows-1252\r\nContent-Transfer-Encoding: 8bit\r\n\r\nPrix: 5 \u0080, café\r\n".Replace('\u0080', (char)0x80));
            var mail = await DeliverBytesAsync(latin);
            Assert.Equal("Café €", mail.subject);
            Assert.Contains("café", mail.body);
            Assert.Contains("€", mail.body);

            // No From, no Message-ID, no MIME headers at all: the envelope sender is used and an id is made up.
            var bare = await DeliverAsync("Subject: bare\n\njust text\n", mailFrom: "bounce@example.net");
            Assert.Equal("bounce@example.net", bare.senderemail);
            Assert.False(string.IsNullOrWhiteSpace(bare.messageid));
            Assert.Equal("just text", bare.body!.Trim());
        }

        [PostgresFact]
        public async Task NulBytesAndOversizedFieldsDoNotBreakTheSave()
        {
            var longName = new string('क', 300) + ".pdf";
            var raw = "From: \"" + new string('N', 400) + "\" <odd@example.org>\r\n" +
                      "To: bikash@test.local\r\n" +
                      "Subject: " + new string('S', 900) + "\r\n" +
                      "X-Weird: a\0b\r\n" +
                      "Message-ID: <" + new string('m', 1200) + "@example.org>\r\n" +
                      "MIME-Version: 1.0\r\n" +
                      "Content-Type: multipart/mixed; boundary=\"z\"\r\n\r\n" +
                      "--z\r\nContent-Type: text/plain; charset=utf-8\r\n\r\nnul\0here\r\n" +
                      "--z\r\nContent-Type: application/" + new string('x', 150) + "; name=\"" + longName + "\"\r\n" +
                      "Content-Disposition: attachment; filename=\"" + longName + "\"\r\n" +
                      "Content-ID: <" + new string('c', 400) + ">\r\n\r\nfile\r\n--z--\r\n";
            var mail = await DeliverBytesAsync(Encoding.UTF8.GetBytes(raw));
            Assert.Equal("nulhere", mail.body!.Trim());
            Assert.True(mail.subject!.Length <= 500);
            Assert.True(mail.sendername!.Length <= 255);
            Assert.Single(mail.attachments);
            Assert.True(mail.attachments[0].filename.Length <= 255);
        }

        [PostgresFact]
        public async Task ForwardedMessagesAndCalendarInvitesAreStored()
        {
            var mail = await DeliverAsync(@"From: Fwd <fwd@example.org>
To: bikash@test.local
Subject: Fwd: invite
Message-ID: <fwd-1@example.org>
MIME-Version: 1.0
Content-Type: multipart/mixed; boundary=""f""

--f
Content-Type: text/plain

See below.
--f
Content-Type: message/rfc822

From: someone@example.com
Subject: Original note
Message-ID: <orig@example.com>

original body
--f
Content-Type: text/calendar; method=REQUEST; charset=UTF-8

BEGIN:VCALENDAR
END:VCALENDAR
--f--
");
            Assert.Contains(mail.attachments, a => a.filename == "Original note.eml");
            Assert.Contains(mail.attachments, a => a.filename.EndsWith(".ics", StringComparison.Ordinal));
            Assert.Equal("See below.", mail.body!.Trim());
        }

        [PostgresFact]
        public async Task SameMessageForTwoUsersAndARetryIsStoredOncePerUser()
        {
            var raw = Encoding.ASCII.GetBytes("From: a@example.org\r\nTo: bikash@test.local, asha@test.local\r\nSubject: both\r\nMessage-ID: <both@example.org>\r\n\r\nhi\r\n");
            var (store, ctx) = NewStore();
            await using (ctx)
            {
                await store.DeliverToLocalAsync(new[] { "bikash@test.local", "ASHA@test.local" }, raw, "a@example.org", false, CancellationToken.None);
            }

            (store, ctx) = NewStore();
            await using (ctx)
            {
                await store.DeliverToLocalAsync(new[] { "bikash@test.local" }, raw, "a@example.org", false, CancellationToken.None);
            }

            await using var read = _db.Context();
            Assert.Equal(1, await read.Inboxes.CountAsync(i => i.mailuserid == _bikash && i.messageid == "both@example.org"));
            Assert.Equal(1, await read.Inboxes.CountAsync(i => i.mailuserid == _asha && i.messageid == "both@example.org"));
        }

        [PostgresFact]
        public async Task SecondDomainAndRoleAddressesAreDelivered()
        {
            var (store, ctx) = NewStore();
            await using (ctx)
            {
                Assert.Equal(RecipientCheck.Accept, await store.CheckRecipientAsync("sita@second.example", CancellationToken.None));
                Assert.Equal(RecipientCheck.Accept, await store.CheckRecipientAsync("postmaster@test.local", CancellationToken.None));
                Assert.Equal(RecipientCheck.UnknownUser, await store.CheckRecipientAsync("nobody@second.example", CancellationToken.None));
                Assert.Equal(RecipientCheck.NotLocalDomain, await store.CheckRecipientAsync("x@gmail.com", CancellationToken.None));
                Assert.Equal(RecipientCheck.NotLocalDomain, await store.CheckRecipientAsync("gita@off.example", CancellationToken.None));
            }

            var mail = await DeliverAsync("From: a@example.org\nTo: sita@second.example\nSubject: second\nMessage-ID: <sec@example.org>\n\nhi\n", to: "sita@second.example");
            Assert.Equal("second", mail.subject);
        }

        [PostgresFact]
        public async Task MailSentToTheRealSmtpListenerEndsUpInTheInbox()
        {
            var (store, ctx) = NewStore();
            await using (ctx)
            {
                var options = new SmtpOptions
                {
                    Domain = "test.local", InboundEnabled = true, ListenAddress = "127.0.0.1", InboundPort = 0,
                    MaxMessageSizeBytes = 1024 * 1024, MaxRecipientsPerMessage = 10, MaxConcurrentSessions = 5, CommandTimeoutSeconds = 30
                };
                using var host = new SmtpServerHost(MsOptions.Create(options), store, new FixedSpf(), NullLoggerFactory.Instance);
                await host.StartAsync(CancellationToken.None);
                var port = await host.Started.WaitAsync(TimeSpan.FromSeconds(10));

                var message = new MimeKit.MimeMessage();
                message.From.Add(new MimeKit.MailboxAddress("Ram", "ram@example.org"));
                message.To.Add(MimeKit.MailboxAddress.Parse("bikash@test.local"));
                message.Subject = "Over the wire";
                var builder = new MimeKit.BodyBuilder { TextBody = "wire text", HtmlBody = "<p>wire html</p>" };
                builder.Attachments.Add("notes.txt", Encoding.UTF8.GetBytes("attached notes"));
                message.Body = builder.ToMessageBody();

                using (var client = new SmtpClient { Timeout = 15000 })
                {
                    await client.ConnectAsync("127.0.0.1", port, SecureSocketOptions.None);
                    await client.SendAsync(new SmtpSendRequest(message));
                    await client.DisconnectAsync(true);
                }

                await host.StopAsync(CancellationToken.None);
            }

            await using var read = _db.Context();
            var mail = await read.Inboxes.Include(i => i.attachments).SingleAsync(i => i.subject == "Over the wire");
            Assert.Equal("wire text", mail.body!.Trim());
            Assert.Contains("wire html", mail.htmlbody);
            Assert.Equal("notes.txt", Assert.Single(mail.attachments).filename);
            Assert.Contains("Received-SPF", mail.headers!.Keys);
        }
    }
}
