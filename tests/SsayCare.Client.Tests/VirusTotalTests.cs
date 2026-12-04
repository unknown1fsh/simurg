using System.Net;
using System.Text;
using SsayCare.Client.VirusTotal;
using SsayCare.Testing;

namespace SsayCare.Client.Tests;

public sealed class VirusTotalTests : IDisposable
{
    private const string Hash = "275a021bbfb6489e54d471899f7db9d1663fc695ec2fe2a2c4538aabf651fd0f";
    private static readonly string Key = new('a', 64);

    private readonly TempDirectory _temp = new();
    private readonly ManualTime _time = new();
    private readonly FakeHandler _handler = new();

    public void Dispose()
    {
        _temp.Dispose();
        _handler.Dispose();
    }

    [Fact]
    public async Task Only_the_hash_and_key_header_are_sent()
    {
        _handler.Respond(HttpStatusCode.OK, """{"data":{"attributes":{"last_analysis_date":1700000000,"last_analysis_stats":{"malicious":2,"suspicious":1,"harmless":0,"undetected":60}}}}""");

        var result = await Client().LookupAsync(Hash, Key, CancellationToken.None);

        var request = _handler.Requests.Single();
        request.Method.Should().Be(HttpMethod.Get);
        request.RequestUri.Should().Be(new Uri("https://www.virustotal.com/api/v3/files/" + Hash));
        request.Content.Should().BeNull();
        request.Headers.GetValues("x-apikey").Should().Equal(Key);
        (result with { Permalink = null }).Should().Be(new LookupResult(LookupStatus.Found, 2, 1, 0, 60, DateTimeOffset.FromUnixTimeSeconds(1700000000)));
        result.Permalink.Should().Be(new Uri("https://www.virustotal.com/gui/file/" + Hash));
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, LookupStatus.NotFound)]
    [InlineData(HttpStatusCode.Unauthorized, LookupStatus.InvalidKey)]
    [InlineData(HttpStatusCode.TooManyRequests, LookupStatus.RateLimited)]
    [InlineData(HttpStatusCode.InternalServerError, LookupStatus.Failed)]
    public async Task Http_status_maps_to_an_outcome(HttpStatusCode status, LookupStatus expected)
    {
        _handler.Respond(status, "{}");

        (await Client().LookupAsync(Hash, Key, CancellationToken.None)).Status.Should().Be(expected);
    }

    [Fact]
    public async Task Unexpected_json_is_a_failure_not_a_crash()
    {
        _handler.Respond(HttpStatusCode.OK, """{"data":{}}""");

        (await Client().LookupAsync(Hash, Key, CancellationToken.None)).Status.Should().Be(LookupStatus.Failed);
    }

    [Fact]
    public async Task The_fifth_request_in_a_minute_does_not_reach_the_network()
    {
        _handler.Respond(HttpStatusCode.NotFound, "{}");
        var client = Client();
        for (var i = 0; i < VirusTotalClient.RequestsPerMinute; i++)
        {
            await client.LookupAsync(Hash, Key, CancellationToken.None);
            _time.Advance(TimeSpan.FromSeconds(10));
        }

        var limited = await client.LookupAsync(Hash, Key, CancellationToken.None);
        limited.Status.Should().Be(LookupStatus.RateLimited);
        limited.RetryAfter.Should().Be(TimeSpan.FromSeconds(20));
        _handler.Requests.Should().HaveCount(VirusTotalClient.RequestsPerMinute);

        _time.Advance(TimeSpan.FromSeconds(20));
        (await client.LookupAsync(Hash, Key, CancellationToken.None)).Status.Should().Be(LookupStatus.NotFound);
    }

    [Fact]
    public async Task Bad_input_never_reaches_the_network()
    {
        var client = Client();

        (await client.LookupAsync(Hash, "not-a-key", CancellationToken.None)).Status.Should().Be(LookupStatus.InvalidKey);
        var badHash = () => client.LookupAsync("../../users/me", Key, CancellationToken.None);
        await badHash.Should().ThrowAsync<ArgumentException>();
        _handler.Requests.Should().BeEmpty();
    }

    [Fact]
    public void Sha256_of_a_file_is_lowercase_hex()
    {
        var path = _temp.CreateFile("f.txt", "hello");

        VirusTotalClient.Sha256(path).Should().Be("2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824");
    }

    [Fact]
    public void The_key_is_stored_encrypted_and_reads_back()
    {
        var vault = new DpapiApiKeyVault(_temp.Combine("vt.key"));
        var key = "0123456789abcdef" + new string('f', 48);

        vault.Save(key);

        vault.HasKey.Should().BeTrue();
        Encoding.ASCII.GetString(File.ReadAllBytes(_temp.Combine("vt.key"))).Should().NotContain(key);
        vault.Read().Should().Be(key);
        vault.Clear();
        vault.HasKey.Should().BeFalse();
        vault.Read().Should().BeNull();
    }

    [Fact]
    public void A_malformed_key_is_not_saved_and_a_tampered_file_reads_as_no_key()
    {
        var path = _temp.Combine("vt.key");
        var vault = new DpapiApiKeyVault(path);

        var save = () => vault.Save("short");
        save.Should().Throw<ArgumentException>();

        File.WriteAllBytes(path, [1, 2, 3]);
        vault.Read().Should().BeNull();
    }

    private VirusTotalClient Client() => new(new HttpClient(_handler, disposeHandler: false), _time);

    private sealed class ManualTime : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    private sealed class FakeHandler : HttpMessageHandler
    {
        private HttpStatusCode _status = HttpStatusCode.OK;
        private string _body = "{}";

        public List<HttpRequestMessage> Requests { get; } = [];

        public void Respond(HttpStatusCode status, string body) => (_status, _body) = (status, body);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(new HttpResponseMessage(_status) { Content = new StringContent(_body, Encoding.UTF8, "application/json") });
        }
    }
}
