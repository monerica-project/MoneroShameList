using MoneroShameList.Services;
using Xunit;

namespace MoneroShameList.Tests;

public class SponsorServiceTests
{
    private static readonly DateTime Now = new(2026, 12, 15, 0, 0, 0, DateTimeKind.Utc);

    private static Sponsor S(string name, string link, string type = "MainSponsor", int daysLeft = 10) =>
        new() { Name = name, Link = link, SponsorshipType = type, ExpirationDate = Now.AddDays(daysLeft) };

    [Fact]
    public void OnlyMainSponsorsAreShown()
    {
        var list = SponsorService.MainSponsors(
            [S("Main", "https://main.example"), S("Cat", "https://cat.example", "CategorySponsor"), S("Sub", "https://sub.example", "SubcategorySponsor")],
            Now);

        Assert.Equal(["Main"], list.Select(s => s.Name));
    }

    [Fact]
    public void ExpiredSponsorsAreDropped()
    {
        var list = SponsorService.MainSponsors([S("Old", "https://old.example", daysLeft: -1), S("Live", "https://live.example")], Now);

        Assert.Equal(["Live"], list.Select(s => s.Name));
    }

    [Fact]
    public void OneCardPerLink_LongestRunningFirst()
    {
        var list = SponsorService.MainSponsors(
            [S("B", "https://b.example", daysLeft: 5), S("A", "https://a.example", daysLeft: 30), S("A again", "https://A.example", daysLeft: 3)],
            Now);

        Assert.Equal(["A", "B"], list.Select(s => s.Name));
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("")]
    [InlineData("not a link")]
    public void SponsorsWithoutAWebLinkAreDropped(string link)
    {
        Assert.Empty(SponsorService.MainSponsors([S("X", link)], Now));
    }
}
