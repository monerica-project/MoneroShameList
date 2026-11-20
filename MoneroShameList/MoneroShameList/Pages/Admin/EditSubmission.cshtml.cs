using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using MoneroShameList.Data;
using MoneroShameList.Helpers;
using MoneroShameList.Models;

namespace MoneroShameList.Pages.Admin;

[Authorize]
public class EditSubmissionModel(AppDbContext db) : PageModel
{
    [BindProperty]
    public SubmissionInput Input { get; set; } = new();

    public async Task<IActionResult> OnGetAsync(int id)
    {
        var s = await db.Submissions.FindAsync(id);
        if (s == null) return NotFound();

        Input = new SubmissionInput
        {
            Id = s.Id,
            Name = s.Name,
            Website = s.Website,
            Description = s.Description,
            WhyShamed = s.WhyShamed,
            ContactUrl = s.ContactUrl,
            MoneroAlternativeUrl = s.MoneroAlternativeUrl,
            AdminNote = s.AdminNote,
            SubmitterEmail = s.SubmitterEmail,
            Category = s.Category,
            Status = s.Status.ToString()
        };

        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!ModelState.IsValid) return Page();

        var s = await db.Submissions.FindAsync(Input.Id);
        if (s == null) return NotFound();

        s.Name = Input.Name.Trim();
        s.Website = Input.Website.Trim();
        s.Description = Input.Description.Trim();
        s.WhyShamed = Input.WhyShamed.Trim();
        s.ContactUrl = string.IsNullOrWhiteSpace(Input.ContactUrl) ? null : Input.ContactUrl.Trim();
        s.MoneroAlternativeUrl = string.IsNullOrWhiteSpace(Input.MoneroAlternativeUrl) ? null : Input.MoneroAlternativeUrl.Trim();
        s.AdminNote = string.IsNullOrWhiteSpace(Input.AdminNote) ? null : Input.AdminNote.Trim();
        s.SubmitterEmail = string.IsNullOrWhiteSpace(Input.SubmitterEmail) ? null : Input.SubmitterEmail.Trim();
        s.Category = Input.Category;
        var oldStatus = s.Status;
        var newStatus = Enum.Parse<SubmissionStatus>(Input.Status);

        // A submission has no stored link to a list entry, so editing it never changes or hides
        // an existing entry (matching by name or website could hit a real, unrelated entry).
        // The one exception is the moment of approval, which creates a new entry from this
        // submission exactly like the Approve buttons on the admin list.
        SubmissionApproval.Outcome? outcome = null;
        if (newStatus == SubmissionStatus.Approved && oldStatus == SubmissionStatus.Pending)
        {
            outcome = await SubmissionApproval.ApprovePendingAsync(db, s);
        }
        else if (newStatus == SubmissionStatus.Approved && oldStatus == SubmissionStatus.Rejected)
        {
            outcome = await SubmissionApproval.ReApproveRejectedAsync(db, s);
        }
        else
        {
            s.Status = newStatus;
        }

        // Saves the edited fields (approval above may already have saved them; this is then a no-op).
        await db.SaveChangesAsync();

        TempData["Message"] = outcome switch
        {
            SubmissionApproval.Outcome.Created => $"'{s.Name}' approved and added to the list.",
            SubmissionApproval.Outcome.AlreadyListed =>
                $"'{s.Name}' approved. A listing with the same name or website already exists and was left unchanged; check it on the Listings page.",
            SubmissionApproval.Outcome.WrongStatus => $"'{s.Name}' changed status in the meantime; its status was not changed.",
            _ => oldStatus == SubmissionStatus.Approved
                ? $"'{s.Name}' updated. List entries are not changed from here; edit the listing on the Listings page if needed."
                : $"'{s.Name}' updated.",
        };
        return RedirectToPage("/Admin/Index", new { status = Input.Status.ToLower() });
    }
}

public class SubmissionInput
{
    public int Id { get; set; }

    [Required]
    public string Status { get; set; } = "Pending";

    [Required, MaxLength(200)]
    public string Name { get; set; } = "";

    [Required, MaxLength(500)]
    [StrictUrl(ErrorMessage = "Please enter a valid URL starting with https:// or http://.")]
    public string Website { get; set; } = "";

    [Required, MaxLength(1000)]
    public string Description { get; set; } = "";

    [Required, MaxLength(1000)]
    public string WhyShamed { get; set; } = "";

    [MaxLength(500)]
    [StrictUrl(ErrorMessage = "Please enter a valid URL starting with https:// or http://.")]
    public string? ContactUrl { get; set; }

    [MaxLength(500)]
    [StrictUrl(ErrorMessage = "Please enter a valid URL starting with https:// or http://.")]
    public string? MoneroAlternativeUrl { get; set; }

    public string? AdminNote { get; set; }

    [MaxLength(200), EmailAddress]
    public string? SubmitterEmail { get; set; }

    public ShameCategory Category { get; set; } = ShameCategory.NeverAdded;
}