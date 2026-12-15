using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using MoneroShameList.Data;
using MoneroShameList.Models;

namespace MoneroShameList.Pages;

public class SubmitModel(AppDbContext db) : PageModel
{
    [BindProperty]
    public SubmitInput Input { get; set; } = new();

    public void OnGet() { }

    public async Task<IActionResult> OnPostAsync()
    {
        // Trim everything before validation
        Input.Name = Input.Name?.Trim() ?? "";
        Input.Website = Input.Website?.Trim() ?? "";
        Input.Description = Input.Description?.Trim() ?? "";
        Input.WhyShamed = Input.WhyShamed?.Trim() ?? "";
        Input.ContactUrl = string.IsNullOrWhiteSpace(Input.ContactUrl) ? null : Input.ContactUrl.Trim();
        Input.MoneroAlternativeUrl = string.IsNullOrWhiteSpace(Input.MoneroAlternativeUrl) ? null : Input.MoneroAlternativeUrl.Trim();
        Input.SubmitterEmail = string.IsNullOrWhiteSpace(Input.SubmitterEmail) ? null : Input.SubmitterEmail.Trim();

        ModelState.Clear();
        if (SubmissionSpamRules.NameLooksLikeCode(Input.Name))
            ModelState.AddModelError("Input.Name", "Please enter the company name only.");
        if (!TryValidateModel(Input, nameof(Input)) || !ModelState.IsValid)
            return Page();

        // Scanner probes and businesses advertising themselves: drop without saying so.
        if (SubmissionSpamRules.ShouldDropQuietly(Input.Name, Input.Website, Input.Description, Input.WhyShamed, Input.SubmitterEmail))
        {
            TempData["Submitted"] = true;
            return RedirectToPage();
        }

        // Hidden trap field: people never fill it, form-filling scripts usually do.
        if (!string.IsNullOrEmpty(Request.Form["fax_number"]))
        {
            TempData["Submitted"] = true;
            return RedirectToPage();
        }

        // Flood brakes: a few submissions an hour, and a ceiling on the review queue.
        if (!FloodBrake.TakeSubmissionSlot()
            || await db.Submissions.CountAsync(s => s.Status == SubmissionStatus.Pending) >= FloodBrake.MaxPendingSubmissions)
        {
            ModelState.AddModelError(string.Empty, "A lot of submissions are arriving right now. Please try again in an hour.");
            return Page();
        }

        var nameNorm = Input.Name.ToLower();
        var websiteNorm = Input.Website.ToLower().TrimEnd('/');

        bool duplicate = await db.ShameEntries.AnyAsync(e =>
            e.Name.ToLower() == nameNorm ||
            e.Website.ToLower().TrimEnd('/') == websiteNorm)
            || await db.Submissions.AnyAsync(s =>
                s.Status == SubmissionStatus.Pending &&
                (s.Name.ToLower() == nameNorm ||
                 s.Website.ToLower().TrimEnd('/') == websiteNorm));

        if (duplicate)
        {
            ModelState.AddModelError(string.Empty, "This company or website has already been submitted or is already on the list.");
            return Page();
        }

        db.Submissions.Add(new Submission
        {
            Name = Input.Name,
            Website = Input.Website,
            Description = Input.Description,
            WhyShamed = Input.WhyShamed,
            ContactUrl = Input.ContactUrl,
            MoneroAlternativeUrl = Input.MoneroAlternativeUrl,
            SubmitterEmail = Input.SubmitterEmail,
            Category = Input.Category,
            SubmittedAt = DateTime.UtcNow,
            Status = SubmissionStatus.Pending
        });

        await db.SaveChangesAsync();
        TempData["Submitted"] = true;
        return RedirectToPage();
    }
}

public class SubmitInput
{
    [Required(ErrorMessage = "Company name is required.")]
    [MaxLength(200, ErrorMessage = "Company name must be 200 characters or fewer.")]
    public string Name { get; set; } = "";

    [Required(ErrorMessage = "Website is required.")]
    [MaxLength(500, ErrorMessage = "Website URL must be 500 characters or fewer.")]
    [StrictUrl(ErrorMessage = "Please enter a valid URL starting with https:// or http://.")]
    public string Website { get; set; } = "";

    public ShameCategory Category { get; set; } = ShameCategory.NeverAdded;

    [Required(ErrorMessage = "Description is required.")]
    [MaxLength(1000, ErrorMessage = "Description must be 1000 characters or fewer.")]
    public string Description { get; set; } = "";

    [Required(ErrorMessage = "Please explain why they should be shamed.")]
    [MaxLength(1000, ErrorMessage = "Must be 1000 characters or fewer.")]
    public string WhyShamed { get; set; } = "";

    [MaxLength(500, ErrorMessage = "URL must be 500 characters or fewer.")]
    [StrictUrl(ErrorMessage = "Please enter a valid URL starting with https:// or http://.")]
    public string? ContactUrl { get; set; }

    [MaxLength(500, ErrorMessage = "URL must be 500 characters or fewer.")]
    [StrictUrl(ErrorMessage = "Please enter a valid URL starting with https:// or http://.")]
    public string? MoneroAlternativeUrl { get; set; }

    [MaxLength(200, ErrorMessage = "Email must be 200 characters or fewer.")]
    [EmailAddress(ErrorMessage = "Please enter a valid email address.")]
    public string? SubmitterEmail { get; set; }
}

public class StrictUrlAttribute : ValidationAttribute
{
    public override bool IsValid(object? value)
    {
        if (value == null || string.IsNullOrWhiteSpace(value.ToString()))
            return true; // optional fields — Required handles the not-null case

        var url = value.ToString()!.Trim();

        if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) &&
            !url.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            return false;

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return false;

        // Must have a host with at least one dot (rules out http://localhost, http://x, etc.)
        var host = uri.Host;
        if (!host.Contains('.')) return false;

        // Host segments must be non-empty on both sides of the dot
        var parts = host.Split('.');
        if (parts.Any(p => string.IsNullOrWhiteSpace(p))) return false;

        // TLD must be at least 2 chars
        if (parts.Last().Length < 2) return false;

        // No IP addresses, unusual ports, or test/loopback domains (scanner probes used all three).
        if (!SubmissionSpamRules.IsAcceptableHost(uri)) return false;

        return true;
    }
}