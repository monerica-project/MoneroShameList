using Microsoft.EntityFrameworkCore;
using MoneroShameList.Data;
using MoneroShameList.Models;

namespace MoneroShameList.Helpers;

/// <summary>
/// Turns an approved submission into a list entry.
///
/// A submission does not store which list entry it became, so there is no reliable way to find
/// "its" entry later. Matching by name or website could pick a real entry that a stranger's
/// submission merely shares a name with, and then rejecting or editing the submission would hide
/// or overwrite that real entry. So the rule is: a list entry is only ever created at the moment
/// a submission is approved, and rejecting or editing a submission never changes or hides an
/// existing list entry. Existing entries are managed on the Listings page.
/// </summary>
public static class SubmissionApproval
{
    public enum Outcome
    {
        /// <summary>A new list entry was created from the submission.</summary>
        Created,

        /// <summary>The submission was not in a state that allows this action; nothing changed.</summary>
        WrongStatus,

        /// <summary>The submission was marked approved, but a list entry with the same name or
        /// website already exists, so no duplicate was created and that entry was left alone.</summary>
        AlreadyListed,
    }

    /// <summary>
    /// Approves a Pending submission and creates its list entry. Anything other than Pending
    /// (for example a second click of the same Approve button) is refused, so double submits
    /// cannot create duplicate entries.
    /// </summary>
    public static Task<Outcome> ApprovePendingAsync(AppDbContext db, Submission submission)
        => ApproveFromAsync(db, submission, SubmissionStatus.Pending, refuseIfListed: false);

    /// <summary>
    /// Approves a Rejected submission. A new entry is created only when no entry with the same
    /// name or website exists; an existing one is never changed or re-shown from here.
    /// </summary>
    public static Task<Outcome> ReApproveRejectedAsync(AppDbContext db, Submission submission)
        => ApproveFromAsync(db, submission, SubmissionStatus.Rejected, refuseIfListed: true);

    /// <summary>
    /// Rejects a Pending submission. Only the submission changes; list entries are left alone.
    /// </summary>
    public static bool RejectPending(Submission submission)
    {
        if (submission.Status != SubmissionStatus.Pending)
        {
            return false;
        }

        submission.Status = SubmissionStatus.Rejected;
        return true;
    }

    /// <summary>
    /// Creates the list entry for a submission that is changing from Pending to Approved on the
    /// edit page (the same moment the Approve button would create it). Saves nothing itself.
    /// </summary>
    private static async Task AddEntryAsync(AppDbContext db, Submission submission)
    {
        var baseSlug = SlugHelper.Generate(submission.Name);
        if (string.IsNullOrEmpty(baseSlug))
        {
            baseSlug = "entry";
        }

        var slug = baseSlug;
        var i = 2;
        while (await db.ShameEntries.AnyAsync(e => e.Slug == slug))
        {
            slug = $"{baseSlug}-{i++}";
        }

        db.ShameEntries.Add(new ShameEntry
        {
            Name = submission.Name,
            Website = submission.Website,
            Description = submission.Description,
            WhyShamed = submission.WhyShamed,
            ContactUrl = submission.ContactUrl,
            MoneroAlternativeUrl = submission.MoneroAlternativeUrl,
            Category = submission.Category,
            Slug = slug,
            DateAdded = DateTime.UtcNow,
            IsActive = true,
        });
    }

    private static async Task<Outcome> ApproveFromAsync(AppDbContext db, Submission submission, SubmissionStatus requiredStatus, bool refuseIfListed)
    {
        if (submission.Status != requiredStatus)
        {
            return Outcome.WrongStatus;
        }

        if (db.Database.IsRelational())
        {
            // Claim the status change in one conditional UPDATE, so two clicks arriving at the
            // same moment cannot both pass the check above and both create an entry.
            var claimed = await db.Submissions
                .Where(s => s.Id == submission.Id && s.Status == requiredStatus)
                .ExecuteUpdateAsync(u => u.SetProperty(s => s.Status, SubmissionStatus.Approved));
            if (claimed == 0)
            {
                return Outcome.WrongStatus;
            }
        }

        submission.Status = SubmissionStatus.Approved;

        if (refuseIfListed)
        {
            // Name/website is used here only to avoid creating a duplicate, never to change an entry.
            var nameNorm = submission.Name.ToLower();
            var websiteNorm = submission.Website.ToLower().TrimEnd('/');
            var listed = await db.ShameEntries.AnyAsync(e =>
                e.Name.ToLower() == nameNorm || e.Website.ToLower().TrimEnd('/') == websiteNorm);
            if (listed)
            {
                await db.SaveChangesAsync();
                return Outcome.AlreadyListed;
            }
        }

        await AddEntryAsync(db, submission);
        await db.SaveChangesAsync();
        return Outcome.Created;
    }
}
