using System.Net;
using System.Text.RegularExpressions;

namespace MoneroShameList;

/// <summary>
/// Rules for the public submit form, built from what actually landed in the review queue:
/// scanner probes (example.com sites, 127.0.0.1.nip.io with odd ports, "benign security test"
/// text, SQL and script snippets in the name) and businesses submitting themselves as an advert.
/// A rule that 29 of 88 approved submissions would have failed ("must mention Monero") was
/// deliberately not used.
/// </summary>
public static partial class SubmissionSpamRules
{
    private static readonly string[] BlockedHostSuffixes =
    [
        // Reserved for documentation and testing (RFC 2606 / 6761).
        "example.com", "example.org", "example.net", ".example", ".test", ".invalid", ".localhost", ".local",

        // Hostnames that point back at any IP address, and request-capture services used by scanners.
        "nip.io", "sslip.io", "xip.io", "localtest.me", "lvh.me", "webhook.site", "beeceptor.com",
        "requestbin.net", "pipedream.net", "interact.sh", "oast.fun", "oast.pro", "oast.live", "oast.site",
        "oast.online", "oast.me", "burpcollaborator.net", "ngrok.io", "ngrok-free.app",
    ];

    /// <summary>True when a URL's host is a real public name: no IP address, no unusual port, no test or loopback domain.</summary>
    public static bool IsAcceptableHost(Uri uri)
    {
        if (!uri.IsDefaultPort)
        {
            return false;
        }

        var host = uri.Host.TrimEnd('.').ToLowerInvariant();
        if (IPAddress.TryParse(host.Trim('[', ']'), out _))
        {
            return false;
        }

        return !BlockedHostSuffixes.Any(s => s.StartsWith('.')
            ? host.EndsWith(s, StringComparison.Ordinal)
            : host == s || host.EndsWith("." + s, StringComparison.Ordinal));
    }

    /// <summary>True when a company name contains markup or injection-style quoting no real name needs.</summary>
    public static bool NameLooksLikeCode(string? name) => !string.IsNullOrEmpty(name) && CodeInName().IsMatch(name);

    /// <summary>
    /// True for submissions that should be quietly dropped (the sender still sees "thank you"):
    /// self-described security probes, and a business submitting its own site from its own address.
    /// </summary>
    public static bool ShouldDropQuietly(string name, string website, string description, string whyShamed, string? submitterEmail)
    {
        if (ProbeWords().IsMatch($"{name} {description} {whyShamed}") || ProbeName().IsMatch(name))
        {
            return true;
        }

        var at = submitterEmail?.LastIndexOf('@') ?? -1;
        if (at > 0 && Uri.TryCreate(website, UriKind.Absolute, out var uri))
        {
            var emailDomain = submitterEmail![(at + 1)..].Trim().TrimEnd('.').ToLowerInvariant();
            var host = uri.Host.ToLowerInvariant();
            if (host.StartsWith("www.", StringComparison.Ordinal))
            {
                host = host[4..];
            }

            if (emailDomain.Length > 0 && (host == emailDomain || host.EndsWith("." + emailDomain, StringComparison.Ordinal)))
            {
                return true;
            }
        }

        return false;
    }

    [GeneratedRegex(@"[<>`{}]|['""]\s*\)|'\s*or\s*'|--\s|;\s*(drop|select|insert|delete|update)\b", RegexOptions.IgnoreCase)]
    private static partial Regex CodeInName();

    [GeneratedRegex(@"\b(penetration test(ing)?|pen ?test(ing)?|security (test|assessment|audit|scan)|benign (assessment|test|probe)|(assessment|audit|test) probe|please ignore|qa test)\b", RegexOptions.IgnoreCase)]
    private static partial Regex ProbeWords();

    // Scanner names seen in the queue: "ProbeCo2", "QuadSeerProbe…", "Privacy Audit Probe", "CanaryCo".
    [GeneratedRegex(@"probe|canary", RegexOptions.IgnoreCase)]
    private static partial Regex ProbeName();
}
