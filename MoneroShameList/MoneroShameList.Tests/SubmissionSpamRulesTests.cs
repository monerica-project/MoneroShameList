using Xunit;

namespace MoneroShameList.Tests;

public class SubmissionSpamRulesTests
{
    [Theory]
    [InlineData("http://127.0.0.1.nip.io:8081/")]
    [InlineData("http://127.0.0.1.nip.io/")]
    [InlineData("https://example.com/")]
    [InlineData("https://quadseer-probe-1.example.com/")]
    [InlineData("https://example.org/17679-canary")]
    [InlineData("http://10.0.0.5/")]
    [InlineData("https://shop.test/")]
    [InlineData("https://abc.webhook.site/")]
    [InlineData("https://nura.eco:8443/")]
    public void Rejects_probe_hosts(string url) =>
        Assert.False(SubmissionSpamRules.IsAcceptableHost(new Uri(url)));

    [Theory]
    [InlineData("https://nura.eco/")]
    [InlineData("https://404media.co")]
    [InlineData("https://www.thunderbird.net/en-US/donate/")]
    [InlineData("https://notexample.com/")]
    public void Accepts_real_sites(string url) =>
        Assert.True(SubmissionSpamRules.IsAcceptableHost(new Uri(url)));

    [Theory]
    [InlineData("x' OR '1'='1")]
    [InlineData("CanaryCo<img src=x onerror=alert(1)>")]
    [InlineData("Zz'),alert(document.domain),('")]
    public void Flags_code_in_names(string name) => Assert.True(SubmissionSpamRules.NameLooksLikeCode(name));

    [Theory]
    [InlineData("Joe's VPN")]
    [InlineData("Buy me a coffee")]
    [InlineData("Mozilla Thunderbird")]
    public void Allows_real_names(string name) => Assert.False(SubmissionSpamRules.NameLooksLikeCode(name));

    [Fact]
    public void Drops_self_described_probes() =>
        Assert.True(SubmissionSpamRules.ShouldDropQuietly("QuadSeer", "https://quadseer.io/", "Benign authorized security test row, please ignore.", "x", null));

    [Fact]
    public void Drops_business_submitting_itself() =>
        Assert.True(SubmissionSpamRules.ShouldDropQuietly("Auteo", "https://auteo.ai/", "AI creative studio", "AI creative studio", "team@auteo.ai"));

    [Fact]
    public void Keeps_a_normal_submission() =>
        Assert.False(SubmissionSpamRules.ShouldDropQuietly("404Media", "https://404media.co", "Independent media that probes into surveillance", "They claim privacy but only take Stripe.", "someone@proton.me"));
}
