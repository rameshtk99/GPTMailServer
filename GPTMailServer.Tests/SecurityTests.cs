using System.Security.Cryptography;
using System.Text;
using GPTMailServer.Data.Repositories;
using GPTMailServer.Options;
using GPTMailServer.Services.Mail;
using GPTMailServer.Services.Security;
using Microsoft.Extensions.Options;
using Xunit;

namespace GPTMailServer.Tests
{
    public class PasswordHasherTests
    {
        [Fact]
        public void NewHashVerifiesAndRejectsWrongPassword()
        {
            var hash = PasswordHasher.Hash("Correct horse 1");
            Assert.StartsWith("pbkdf2", hash);
            Assert.Equal(PasswordVerification.Success, PasswordHasher.Verify("Correct horse 1", hash, PasswordHasher.ModernSaltMarker));
            Assert.Equal(PasswordVerification.Failed, PasswordHasher.Verify("correct horse 1", hash, PasswordHasher.ModernSaltMarker));
        }

        [Fact]
        public void SamePasswordGetsDifferentHashes()
        {
            Assert.NotEqual(PasswordHasher.Hash("same-password"), PasswordHasher.Hash("same-password"));
        }

        [Fact]
        public void OldSha256HashesStillSignInAndAskForRehash()
        {
            const string salt = "old-salt";
            var legacy = Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes("secret123" + salt)));
            Assert.Equal(PasswordVerification.SuccessRehashNeeded, PasswordHasher.Verify("secret123", legacy, salt));
            Assert.Equal(PasswordVerification.Failed, PasswordHasher.Verify("secret124", legacy, salt));
        }

        [Theory]
        [InlineData("")]
        [InlineData("not base64 !!")]
        [InlineData("pbkdf2$x$y$z")]
        public void MalformedStoredHashFails(string stored)
        {
            Assert.Equal(PasswordVerification.Failed, PasswordHasher.Verify("anything", stored, "salt"));
        }
    }

    public class ApiCredentialValidatorTests
    {
        private static ApiCredentialValidator Create(string? user, string? password)
        {
            var monitor = new StaticOptionsMonitor<MailApiOptions>(new MailApiOptions { Username = user ?? string.Empty, Password = password ?? string.Empty });
            return new ApiCredentialValidator(monitor);
        }

        private static string Basic(string user, string password) =>
            "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(user + ":" + password));

        [Fact]
        public void AcceptsConfiguredCredentials()
        {
            Assert.True(Create("api", "s3cret").IsAuthorized(Basic("api", "s3cret")));
        }

        [Theory]
        [InlineData("api", "wrong")]
        [InlineData("API2", "s3cret")]
        [InlineData("", "")]
        public void RejectsWrongCredentials(string user, string password)
        {
            Assert.False(Create("api", "s3cret").IsAuthorized(Basic(user, password)));
        }

        [Fact]
        public void NothingIsAllowedWhenNoCredentialsAreConfigured()
        {
            var validator = Create(null, null);
            Assert.False(validator.IsConfigured);
            Assert.False(validator.IsAuthorized(Basic("", "")));
            Assert.False(validator.IsAuthorized(null));
        }

        [Theory]
        [InlineData("Bearer abc")]
        [InlineData("Basic")]
        [InlineData("Basic !!!notbase64")]
        public void RejectsMalformedHeaders(string header)
        {
            Assert.False(Create("api", "s3cret").IsAuthorized(header));
        }
    }

    public class FileNameSanitizerTests
    {
        [Theory]
        [InlineData("../../etc/passwd", "passwd")]
        [InlineData(@"..\..\Windows\win.ini", "win.ini")]
        [InlineData("report<1>.pdf", "report_1_.pdf")]
        [InlineData("   ", "attachment")]
        [InlineData(null, "attachment")]
        [InlineData("..", "attachment")]
        public void ProducesPlainSafeNames(string? input, string expected)
        {
            Assert.Equal(expected, FileNameSanitizer.Sanitize(input));
        }

        [Fact]
        public void ReservedWindowsNamesAreChanged()
        {
            var name = FileNameSanitizer.Sanitize("CON.txt");
            Assert.NotEqual("CON.txt", name, StringComparer.OrdinalIgnoreCase);
        }

        [Fact]
        public void LongNamesAreShortenedButKeepTheExtension()
        {
            var name = FileNameSanitizer.Sanitize(new string('a', 400) + ".docx");
            Assert.True(name.Length <= 150);
            Assert.EndsWith(".docx", name);
        }
    }

    public class SearchPatternTests
    {
        [Theory]
        [InlineData("lunch", "%lunch%")]
        [InlineData("50%", "%50\\%%")]
        [InlineData("a_b", "%a\\_b%")]
        [InlineData("c:\\x", "%c:\\\\x%")]
        public void EscapesWildcards(string input, string expected)
        {
            Assert.Equal(expected, MailboxRepository.LikePattern(input));
        }
    }

    internal sealed class StaticOptionsMonitor<T> : IOptionsMonitor<T>
    {
        public StaticOptionsMonitor(T value) => CurrentValue = value;
        public T CurrentValue { get; }
        public T Get(string? name) => CurrentValue;
        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }

    public class MobileNumberTests
    {
        [Theory]
        [InlineData("9841000000", "+9779841000000")]
        [InlineData("+977 984-1000000", "+9779841000000")]
        [InlineData("+1 650 253 0000", "+16502530000")]
        public void ValidNumbersAreStoredInInternationalForm(string input, string expected)
        {
            Assert.True(GPTMailServer.Services.Account.AccountService.TryParseMobile(input, out var e164));
            Assert.Equal(expected, e164);
        }

        [Theory]
        [InlineData("")]
        [InlineData("12")]
        [InlineData("not a number")]
        public void InvalidNumbersAreRefused(string input)
        {
            Assert.False(GPTMailServer.Services.Account.AccountService.TryParseMobile(input, out _));
        }
    }
}
