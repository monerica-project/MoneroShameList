using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using MoneroShameList.Data;
using MoneroShameList.Helpers;
using MoneroShameList.Models;

namespace MoneroShameList.Pages.Admin;

[Authorize]
public class AdminIndexModel(AppDbContext db) : PageModel
{
    public List<Submission> Submissions { get; set; } = [];
    public string Status { get; set; } = "pending";
    public int PendingCount { get; set; }
    public int ConvertedCount { get; set; }
    public int MixedCount { get; set; }
    public int ApprovedCount { get; set; }
    public int RejectedCount { get; set; }

    public async Task OnGetAsync(string? status)
    {
        Status = status is "approved" or "rejected" or "converted" or "mixed" ? status : "pending";

        if (Status == "converted")
        {
            Submissions = await db.Submissions
                .Where(s => s.Category == ShameCategory.Converted)
                .OrderByDescending(s => s.SubmittedAt)
                .ToListAsync();
        }
        else if (Status == "mixed")
        {
            Submissions = await db.Submissions
                .Where(s => s.Category == ShameCategory.MixedSupport)
                .OrderByDescending(s => s.SubmittedAt)
                .ToListAsync();
        }
        else
        {
            var parsed = Enum.Parse<SubmissionStatus>(Status, ignoreCase: true);
            Submissions = await db.Submissions
                .Where(s => s.Status == parsed
                    && s.Category != ShameCategory.Converted
                    && s.Category != ShameCategory.MixedSupport)
                .OrderByDescending(s => s.SubmittedAt)
                .ToListAsync();
        }

        PendingCount = await db.Submissions.CountAsync(s =>
            s.Status == SubmissionStatus.Pending
            && s.Category != ShameCategory.Converted
            && s.Category != ShameCategory.MixedSupport);

        MixedCount = await db.Submissions.CountAsync(s =>
            s.Category == ShameCategory.MixedSupport);

        ConvertedCount = await db.Submissions.CountAsync(s =>
            s.Category == ShameCategory.Converted);

        ApprovedCount = await db.Submissions.CountAsync(s =>
            s.Status == SubmissionStatus.Approved
            && s.Category != ShameCategory.Converted
            && s.Category != ShameCategory.MixedSupport);

        RejectedCount = await db.Submissions.CountAsync(s =>
            s.Status == SubmissionStatus.Rejected
            && s.Category != ShameCategory.Converted
            && s.Category != ShameCategory.MixedSupport);
    }

    public async Task<IActionResult> OnPostApproveAsync(int id)
    {
        var submission = await db.Submissions.FindAsync(id);
        if (submission == null) return NotFound();

        // Only a Pending submission can be approved; a repeated click changes nothing.
        var outcome = await SubmissionApproval.ApprovePendingAsync(db, submission);
        TempData["Message"] = outcome == SubmissionApproval.Outcome.WrongStatus
            ? $"'{submission.Name}' is no longer pending, so nothing was changed."
            : $"'{submission.Name}' approved and added to the list.";

        return RedirectToPage(new { status = ReturnStatus(submission) });
    }

    public async Task<IActionResult> OnPostRejectAsync(int id)
    {
        var submission = await db.Submissions.FindAsync(id);
        if (submission == null) return NotFound();

        // Rejecting only changes the submission. It never hides a list entry: a submission has no
        // stored link to an entry, and matching by name could hide a real, unrelated entry.
        if (SubmissionApproval.RejectPending(submission))
        {
            await db.SaveChangesAsync();
            TempData["Message"] = $"'{submission.Name}' rejected. List entries are not changed from here; use the Listings page to hide one.";
        }
        else
        {
            TempData["Message"] = $"'{submission.Name}' is no longer pending, so nothing was changed.";
        }

        return RedirectToPage(new { status = ReturnStatus(submission) });
    }

    public async Task<IActionResult> OnPostReApproveAsync(int id)
    {
        var submission = await db.Submissions.FindAsync(id);
        if (submission == null) return NotFound();

        var outcome = await SubmissionApproval.ReApproveRejectedAsync(db, submission);
        TempData["Message"] = outcome switch
        {
            SubmissionApproval.Outcome.Created => $"'{submission.Name}' approved and added to the list.",
            SubmissionApproval.Outcome.AlreadyListed =>
                $"'{submission.Name}' approved. A listing with the same name or website already exists and was left unchanged; check it on the Listings page.",
            _ => $"'{submission.Name}' is not rejected, so nothing was changed.",
        };
        return RedirectToPage(new { status = "rejected" });
    }

    private static string ReturnStatus(Submission submission) => submission.Category switch
    {
        ShameCategory.Converted => "converted",
        ShameCategory.MixedSupport => "mixed",
        _ => "pending"
    };
}
