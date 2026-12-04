using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SsayCare.Client.VirusTotal;

public enum LookupStatus
{
    /// <summary>VirusTotal bu karmayı biliyor; sayılar son analizden.</summary>
    Found,

    /// <summary>VirusTotal bu dosyayı hiç görmemiş. "Temiz" anlamına gelmez.</summary>
    NotFound,

    InvalidKey,

    /// <summary>Dakikalık sınır doldu (yerel ya da sunucu); <see cref="LookupResult.RetryAfter"/> sonra yeniden denenebilir.</summary>
    RateLimited,

    Failed,
}

public sealed record LookupResult(
    LookupStatus Status,
    int Malicious = 0,
    int Suspicious = 0,
    int Harmless = 0,
    int Undetected = 0,
    DateTimeOffset? LastAnalysis = null,
    TimeSpan? RetryAfter = null)
{
    public Uri? Permalink { get; init; }
}

/// <summary>
/// VirusTotal v3 karma sorgusu (ADR-0020 §6). Yalnızca SHA-256 gönderilir; dosya, yol ya da dosya adı gönderilmez.
/// Yalnızca kullanıcı bir dosya için tıkladığında çağrılır; arka planda ya da toplu sorgu yapılmaz.
/// Ücretsiz anahtarın dakikada 4 istek sınırı yerelde de uygulanır: sınır doluysa ağa çıkılmaz.
/// </summary>
public sealed partial class VirusTotalClient(HttpClient http, TimeProvider time)
{
    public const int RequestsPerMinute = 4;

    private static readonly Uri Api = new("https://www.virustotal.com/api/v3/files/");
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    private readonly Queue<DateTimeOffset> _recent = new();
    private readonly Lock _gate = new();

    public static string Sha256(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    public async Task<LookupResult> LookupAsync(string sha256, string apiKey, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(sha256);
        if (!HashFormat().IsMatch(sha256))
        {
            throw new ArgumentException("Expected a lowercase SHA-256.", nameof(sha256));
        }

        if (!DpapiApiKeyVault.IsValidFormat(apiKey))
        {
            return new LookupResult(LookupStatus.InvalidKey);
        }

        if (TryReserve() is { } wait)
        {
            return new LookupResult(LookupStatus.RateLimited, RetryAfter: wait);
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(Api, sha256));
        request.Headers.Add("x-apikey", apiKey);
        try
        {
            using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
            return response.StatusCode switch
            {
                HttpStatusCode.OK => Parse(await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false), sha256),
                HttpStatusCode.NotFound => new LookupResult(LookupStatus.NotFound),
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => new LookupResult(LookupStatus.InvalidKey),
                HttpStatusCode.TooManyRequests => new LookupResult(LookupStatus.RateLimited, RetryAfter: Window),
                _ => new LookupResult(LookupStatus.Failed),
            };
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return new LookupResult(LookupStatus.Failed);
        }
    }

    /// <summary>Sınır doluysa bekleme süresi; değilse isteği kaydeder ve <c>null</c> döner.</summary>
    private TimeSpan? TryReserve()
    {
        lock (_gate)
        {
            var now = time.GetUtcNow();
            while (_recent.Count > 0 && now - _recent.Peek() >= Window)
            {
                _recent.Dequeue();
            }

            if (_recent.Count >= RequestsPerMinute)
            {
                return Window - (now - _recent.Peek());
            }

            _recent.Enqueue(now);
            return null;
        }
    }

    private static LookupResult Parse(Stream body, string sha256)
    {
        using var json = JsonDocument.Parse(body);
        var attributes = json.RootElement.GetProperty("data").GetProperty("attributes");
        var stats = attributes.GetProperty("last_analysis_stats");
        DateTimeOffset? last = attributes.TryGetProperty("last_analysis_date", out var date) && date.TryGetInt64(out var seconds)
            ? DateTimeOffset.FromUnixTimeSeconds(seconds)
            : null;
        return new LookupResult(LookupStatus.Found, Count(stats, "malicious"), Count(stats, "suspicious"), Count(stats, "harmless"), Count(stats, "undetected"), last)
        {
            Permalink = new Uri("https://www.virustotal.com/gui/file/" + sha256),
        };
    }

    private static int Count(JsonElement stats, string name) =>
        stats.TryGetProperty(name, out var value) && value.TryGetInt32(out var count) ? count : 0;

    [GeneratedRegex("^[0-9a-f]{64}$")]
    private static partial Regex HashFormat();
}
