using System.Text.Json;
using System.Text.Json.Serialization;

namespace MoneroShameList.Services;

public class Sponsor
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("link")] public string Link { get; set; } = "";
    [JsonPropertyName("expirationDate")] public DateTime? ExpirationDate { get; set; }
    [JsonPropertyName("reviewRating")] public double? ReviewRating { get; set; }
    [JsonPropertyName("reviewCount")] public int ReviewCount { get; set; }
    [JsonPropertyName("description")] public string Description { get; set; } = "";
    [JsonPropertyName("sponsorshipType")] public string SponsorshipType { get; set; } = "";
}

/// <summary>
/// The main sponsors of the Monerica directory, read from Monerica's public JSON feed. They are
/// shown in a clearly labeled block: their support of Monerica is what pays for this list.
/// Pages always render from a copy held in memory, so no visitor waits on the feed; when the
/// feed fails the last good copy stays (or the block is simply not shown).
/// </summary>
public class SponsorService(IHttpClientFactory httpFactory, IConfiguration cfg, ILogger<SponsorService> log)
{
    public const string HttpClientName = "sponsors";
    public const string DefaultFeedUrl = "https://app.monerica.com/sponsoredlisting/activesponsor.json";
    private const string MainType = "MainSponsor";
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    private volatile List<Sponsor>? snapshot;
    private DateTime fetchedUtc = DateTime.MinValue;
    private DateTime lastAttemptUtc = DateTime.MinValue;
    private int refreshing;

    /// <summary>The main sponsors that are still running, longest remaining time first.</summary>
    public async Task<List<Sponsor>> GetMainAsync()
    {
        var current = snapshot;
        if (current is null)
        {
            await RefreshAsync();
            current = snapshot ?? [];
        }
        else
        {
            var now = DateTime.UtcNow;
            bool stale = now - fetchedUtc > TimeSpan.FromMinutes(15);
            bool backedOff = now - lastAttemptUtc < TimeSpan.FromMinutes(2);
            if (stale && !backedOff)
            {
                _ = Task.Run(RefreshAsync);
            }
        }

        return MainSponsors(current, DateTime.UtcNow);
    }

    /// <summary>Loads the feed now (one at a time). Called at startup to warm the copy.</summary>
    public async Task RefreshAsync()
    {
        if (Interlocked.Exchange(ref refreshing, 1) == 1)
        {
            return;
        }

        try
        {
            lastAttemptUtc = DateTime.UtcNow;
            var url = cfg["Sponsors:Url"];
            if (string.IsNullOrWhiteSpace(url))
            {
                url = DefaultFeedUrl;
            }

            var client = httpFactory.CreateClient(HttpClientName);
            client.Timeout = TimeSpan.FromSeconds(10);
            var json = await client.GetStringAsync(url);
            snapshot = JsonSerializer.Deserialize<List<Sponsor>>(json, JsonOpts) ?? [];
            fetchedUtc = DateTime.UtcNow;
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Could not load the sponsor feed; keeping the previous list");
            snapshot ??= [];
        }
        finally
        {
            Interlocked.Exchange(ref refreshing, 0);
        }
    }

    /// <summary>
    /// Main sponsors only, not expired, with a usable http(s) link, one card per link, the
    /// longest remaining time first.
    /// </summary>
    public static List<Sponsor> MainSponsors(IEnumerable<Sponsor> feed, DateTime nowUtc) =>
        feed
            .Where(s => string.Equals(s.SponsorshipType, MainType, StringComparison.OrdinalIgnoreCase))
            .Where(s => !string.IsNullOrWhiteSpace(s.Name) && IsHttpLink(s.Link))
            .Where(s => s.ExpirationDate is null || s.ExpirationDate > nowUtc)
            .GroupBy(s => s.Link.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderByDescending(s => s.ExpirationDate ?? DateTime.MaxValue).First())
            .OrderByDescending(s => s.ExpirationDate ?? DateTime.MaxValue)
            .ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

    private static bool IsHttpLink(string? link) =>
        Uri.TryCreate((link ?? string.Empty).Trim(), UriKind.Absolute, out var u)
        && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps);
}
