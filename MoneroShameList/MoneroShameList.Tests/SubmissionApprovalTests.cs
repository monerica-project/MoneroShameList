using Microsoft.EntityFrameworkCore;
using MoneroShameList.Data;
using MoneroShameList.Helpers;
using MoneroShameList.Models;
using MoneroShameList.Pages;
using Xunit;

namespace MoneroShameList.Tests;

public class SubmissionApprovalTests
{
    private static AppDbContext NewDb() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString())
        .Options);

    private static Submission NewSubmission(string name, string website, SubmissionStatus status = SubmissionStatus.Pending) => new()
    {
        Name = name,
        Website = website,
        Description = "d",
        WhyShamed = "w",
        Status = status,
    };

    [Fact]
    public async Task Approve_creates_one_entry_and_a_second_approve_changes_nothing()
    {
        await using var db = NewDb();
        var s = NewSubmission("Acme Shop", "https://acme.example");
        db.Submissions.Add(s);
        await db.SaveChangesAsync();

        Assert.Equal(SubmissionApproval.Outcome.Created, await SubmissionApproval.ApprovePendingAsync(db, s));
        Assert.Equal(SubmissionApproval.Outcome.WrongStatus, await SubmissionApproval.ApprovePendingAsync(db, s));

        Assert.Equal(1, await db.ShameEntries.CountAsync());
        Assert.Equal(SubmissionStatus.Approved, s.Status);
    }

    [Theory]
    [InlineData(SubmissionStatus.Approved)]
    [InlineData(SubmissionStatus.Rejected)]
    public async Task Approve_refuses_anything_that_is_not_pending(SubmissionStatus status)
    {
        await using var db = NewDb();
        var s = NewSubmission("Acme Shop", "https://acme.example", status);
        db.Submissions.Add(s);
        await db.SaveChangesAsync();

        Assert.Equal(SubmissionApproval.Outcome.WrongStatus, await SubmissionApproval.ApprovePendingAsync(db, s));
        Assert.Equal(0, await db.ShameEntries.CountAsync());
        Assert.Equal(status, s.Status);
    }

    [Fact]
    public async Task Reject_never_hides_an_entry_that_only_shares_the_name()
    {
        await using var db = NewDb();
        db.ShameEntries.Add(new ShameEntry { Name = "Acme Shop", Website = "https://acme.example", Slug = "acme-shop", IsActive = true });
        var stranger = NewSubmission("ACME SHOP", "https://acme.example/");
        db.Submissions.Add(stranger);
        await db.SaveChangesAsync();

        Assert.True(SubmissionApproval.RejectPending(stranger));
        await db.SaveChangesAsync();

        Assert.True((await db.ShameEntries.SingleAsync()).IsActive);
        Assert.False(SubmissionApproval.RejectPending(stranger)); // already rejected
    }

    [Fact]
    public async Task ReApprove_does_not_touch_or_duplicate_an_existing_entry()
    {
        await using var db = NewDb();
        db.ShameEntries.Add(new ShameEntry { Name = "Acme Shop", Website = "https://acme.example", Slug = "acme-shop", Description = "real", IsActive = false });
        var s = NewSubmission("Acme Shop", "https://other.example", SubmissionStatus.Rejected);
        s.Description = "stranger text";
        db.Submissions.Add(s);
        await db.SaveChangesAsync();

        Assert.Equal(SubmissionApproval.Outcome.AlreadyListed, await SubmissionApproval.ReApproveRejectedAsync(db, s));

        var entry = await db.ShameEntries.SingleAsync();
        Assert.False(entry.IsActive);
        Assert.Equal("real", entry.Description);
    }

    [Fact]
    public async Task ReApprove_creates_an_entry_when_none_exists()
    {
        await using var db = NewDb();
        var s = NewSubmission("Acme Shop", "https://acme.example", SubmissionStatus.Rejected);
        db.Submissions.Add(s);
        await db.SaveChangesAsync();

        Assert.Equal(SubmissionApproval.Outcome.Created, await SubmissionApproval.ReApproveRejectedAsync(db, s));
        Assert.Equal("acme-shop", (await db.ShameEntries.SingleAsync()).Slug);
        Assert.Equal(SubmissionApproval.Outcome.WrongStatus, await SubmissionApproval.ReApproveRejectedAsync(db, s));
    }

    [Theory]
    [InlineData("https://acme-shop.com", true)]
    [InlineData("http://acme-shop.com/path", true)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("https://localhost", false)]
    [InlineData("", true)] // optional fields; [Required] handles empty where needed
    public void Admin_url_fields_use_the_public_form_check(string url, bool ok)
        => Assert.Equal(ok, new StrictUrlAttribute().IsValid(url));
}
