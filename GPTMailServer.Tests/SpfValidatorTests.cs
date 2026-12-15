using System.Net;
using GPTMailServer.Services.Smtp;
using Xunit;

namespace GPTMailServer.Tests
{
    /// <summary>DNS answers held in memory, so SPF and MX logic can be tested without the internet.</summary>
    internal sealed class FakeDns : IDnsQuery
    {
        public Dictionary<string, string[]> Txt { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, MxHost[]> Mx { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, IPAddress[]> Addresses { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> Failing { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Task<(DnsStatus Status, IReadOnlyList<string> Records)> GetTxtAsync(string domain, CancellationToken cancellationToken = default)
            => Task.FromResult(Answer(domain, Txt));

        public Task<(DnsStatus Status, IReadOnlyList<MxHost> Records)> GetMxAsync(string domain, CancellationToken cancellationToken = default)
            => Task.FromResult(Answer(domain, Mx));

        public Task<(DnsStatus Status, IReadOnlyList<IPAddress> Records)> GetAddressesAsync(string host, CancellationToken cancellationToken = default)
            => Task.FromResult(Answer(host, Addresses));

        private (DnsStatus, IReadOnlyList<T>) Answer<T>(string name, Dictionary<string, T[]> table)
        {
            if (Failing.Contains(name)) return (DnsStatus.TemporaryFailure, Array.Empty<T>());
            return table.TryGetValue(name, out var records) ? (DnsStatus.Ok, records) : (DnsStatus.NotFound, Array.Empty<T>());
        }
    }

    public class SpfValidatorTests
    {
        private static readonly IPAddress Allowed = IPAddress.Parse("192.0.2.10");
        private static readonly IPAddress Other = IPAddress.Parse("198.51.100.7");

        [Fact]
        public async Task Ip4RangeWithHardFail()
        {
            var dns = new FakeDns();
            dns.Txt["example.org"] = new[] { "v=spf1 ip4:192.0.2.0/24 -all" };
            var spf = new SpfValidator(dns);

            Assert.Equal(SpfResult.Pass, await spf.CheckAsync(Allowed, "example.org"));
            Assert.Equal(SpfResult.Fail, await spf.CheckAsync(Other, "example.org"));
        }

        [Fact]
        public async Task SoftFailAndNeutral()
        {
            var dns = new FakeDns();
            dns.Txt["soft.example"] = new[] { "v=spf1 ~all" };
            dns.Txt["neutral.example"] = new[] { "v=spf1 ?all" };
            var spf = new SpfValidator(dns);

            Assert.Equal(SpfResult.SoftFail, await spf.CheckAsync(Other, "soft.example"));
            Assert.Equal(SpfResult.Neutral, await spf.CheckAsync(Other, "neutral.example"));
        }

        [Fact]
        public async Task NoRecordMeansNone()
        {
            var dns = new FakeDns();
            dns.Txt["plain.example"] = new[] { "google-site-verification=abc" };
            Assert.Equal(SpfResult.None, await new SpfValidator(dns).CheckAsync(Other, "plain.example"));
        }

        [Fact]
        public async Task IncludeAndMxMechanisms()
        {
            var dns = new FakeDns();
            dns.Txt["example.com"] = new[] { "v=spf1 mx include:_spf.provider.example -all" };
            dns.Mx["example.com"] = new[] { new MxHost("mail.example.com", 10) };
            dns.Addresses["mail.example.com"] = new[] { IPAddress.Parse("203.0.113.5") };
            dns.Txt["_spf.provider.example"] = new[] { "v=spf1 ip4:192.0.2.10 -all" };
            var spf = new SpfValidator(dns);

            Assert.Equal(SpfResult.Pass, await spf.CheckAsync(IPAddress.Parse("203.0.113.5"), "example.com"));
            Assert.Equal(SpfResult.Pass, await spf.CheckAsync(Allowed, "example.com"));
            Assert.Equal(SpfResult.Fail, await spf.CheckAsync(Other, "example.com"));
        }

        [Fact]
        public async Task DnsTroubleIsTemporary()
        {
            var dns = new FakeDns();
            dns.Failing.Add("down.example");
            Assert.Equal(SpfResult.TempError, await new SpfValidator(dns).CheckAsync(Other, "down.example"));
        }

        [Fact]
        public async Task TwoRecordsArePermError()
        {
            var dns = new FakeDns();
            dns.Txt["double.example"] = new[] { "v=spf1 -all", "v=spf1 +all" };
            Assert.Equal(SpfResult.PermError, await new SpfValidator(dns).CheckAsync(Other, "double.example"));
        }

        [Fact]
        public async Task IncludeLoopStopsWithPermError()
        {
            var dns = new FakeDns();
            dns.Txt["loop.example"] = new[] { "v=spf1 include:loop.example -all" };
            Assert.Equal(SpfResult.PermError, await new SpfValidator(dns).CheckAsync(Other, "loop.example"));
        }

        [Theory]
        [InlineData("192.0.2.77", "192.0.2.0/24", true)]
        [InlineData("192.0.3.1", "192.0.2.0/24", false)]
        [InlineData("2001:db8::1", "2001:db8::/32", true)]
        [InlineData("2001:db9::1", "2001:db8::/32", false)]
        public void CidrMatching(string ip, string network, bool expected)
        {
            Assert.Equal(expected, SpfValidator.MatchesCidr(IPAddress.Parse(ip), network, ip.Contains(':') ? 128 : 32));
        }
    }
}
