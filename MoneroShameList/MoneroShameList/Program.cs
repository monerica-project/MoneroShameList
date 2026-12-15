using System.Net;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using MoneroShameList.Data;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorPages();

// Main sponsors of Monerica, shown in a labeled block (see Services/SponsorService.cs).
builder.Services.AddHttpClient(MoneroShameList.Services.SponsorService.HttpClientName);
builder.Services.AddSingleton<MoneroShameList.Services.SponsorService>();

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("DefaultConnection")));

builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/Admin/Login";
        options.AccessDeniedPath = "/Admin/Login";
        options.ExpireTimeSpan = TimeSpan.FromDays(7);
        options.SlidingExpiration = true;
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
    });

builder.Services.AddAuthorization();

// The site runs behind the host nginx on the same machine (Kestrel on 127.0.0.1). Trust its
// X-Forwarded-Proto / X-Forwarded-For, and only from loopback, so the app knows when a visitor
// came over https: the admin cookie is then marked Secure there (the default SameAsRequest
// policy) and HSTS is sent. Onion visitors arrive over http and keep working as before.
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
    options.KnownProxies.Add(IPAddress.Loopback);
    options.KnownProxies.Add(IPAddress.IPv6Loopback);
});

var keysPath = builder.Environment.IsDevelopment()
    ? Path.Combine(builder.Environment.ContentRootPath, "dataprotection-keys")
    : "/var/www/moneroshamelist/dataprotection-keys";

Directory.CreateDirectory(keysPath);

builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo(keysPath))
    .SetApplicationName("MoneroShameList");

var app = builder.Build();

// First, so everything after it (HSTS, cookies, redirects) sees the visitor's real scheme.
app.UseForwardedHeaders();

// -- Migrate-only mode --------------------------------------------------------
if (args.Contains("--migrate-only"))
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await db.Database.MigrateAsync();
    Console.WriteLine("Migrations complete.");
    return;
}

// -- Auto-migrate on startup --------------------------------------------------
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await db.Database.MigrateAsync();
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/error");
    app.UseHsts();
}


// Onion-Location header — advertises .onion equivalent to Tor Browser.
// Tor Browser auto-detects this and offers to switch to the onion version,
// preserving the current path so the user lands on the same page.
var onionHost = builder.Configuration["Tor:OnionHost"];
if (!string.IsNullOrEmpty(onionHost))
{
    app.Use(async (context, next) =>
    {
        context.Response.OnStarting(() =>
        {
            var statusCode = context.Response.StatusCode;
            var contentType = context.Response.ContentType ?? "";
            var path = context.Request.Path.Value ?? "/";

            if (statusCode == 200
                && contentType.Contains("text/html", StringComparison.OrdinalIgnoreCase)
                && !path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase))
            {
                var onionUrl = $"http://{onionHost}{path}{context.Request.QueryString}";
                context.Response.Headers["Onion-Location"] = onionUrl;
            }
            return Task.CompletedTask;
        });
        await next();
    });
}

app.UseHttpsRedirection();
app.UseStaticFiles();

// Canonical lowercase URLs: 301 any GET whose path has uppercase to its lowercase form.
// Runs after static files so real asset filenames are served untouched.
app.Use(async (context, next) =>
{
    var path = context.Request.Path.Value;
    if (HttpMethods.IsGet(context.Request.Method) && !string.IsNullOrEmpty(path) && path.Any(char.IsUpper))
    {
        // Exactly one leading slash: "//Evil.com" must not become a protocol-relative redirect off-site.
        context.Response.Redirect("/" + path.ToLowerInvariant().TrimStart('/', '\\') + context.Request.QueryString, permanent: true);
        return;
    }
    await next();
});

// Branded 404 (and other status codes) via the /error page. Placed AFTER the lowercase-
// redirect middleware so the re-executed request isn't 301'd by it.
app.UseStatusCodePagesWithReExecute("/error", "?code={0}");

app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.MapRazorPages();

// XML sitemap: the fixed public pages plus one URL per active company. Linked from /llms.txt.
app.MapGet("/sitemap.xml", async (AppDbContext db, CancellationToken ct) =>
{
    const string origin = "https://moneroshamelist.com";
    var sb = new System.Text.StringBuilder();
    sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n");
    sb.Append("<urlset xmlns=\"http://www.sitemaps.org/schemas/sitemap/0.9\">\n");
    void Add(string path, DateTime? lastMod = null)
    {
        sb.Append("  <url><loc>").Append(System.Security.SecurityElement.Escape(origin + path)).Append("</loc>");
        if (lastMod is DateTime d) sb.Append("<lastmod>").Append(d.ToString("yyyy-MM-dd")).Append("</lastmod>");
        sb.Append("</url>\n");
    }

    foreach (var path in new[] { "/", "/adoptionproof", "/adopt", "/submit", "/about", "/network", "/privacy" })
        Add(path);

    var companies = await db.ShameEntries
        .Where(e => e.IsActive && e.Slug != "")
        .OrderBy(e => e.Slug)
        .Select(e => new { e.Slug, e.DateAdded })
        .ToListAsync(ct);
    foreach (var c in companies)
        Add("/company/" + Uri.EscapeDataString(c.Slug), c.DateAdded);

    sb.Append("</urlset>\n");
    return Results.Content(sb.ToString(), "application/xml");
});

// Load the sponsor list once at startup so the first visitor does not wait for it.
app.Lifetime.ApplicationStarted.Register(() => _ = Task.Run(() => app.Services.GetRequiredService<MoneroShameList.Services.SponsorService>().RefreshAsync()));

app.Run();