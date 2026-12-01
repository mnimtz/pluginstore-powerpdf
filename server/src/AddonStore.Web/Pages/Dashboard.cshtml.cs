using AddonStore.Web.Data;
using AddonStore.Web.Services;
using AddonStore.Web.Validation;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AddonStore.Web.Pages;

public class DashboardModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly UserManager<AppUser> _users;
    private readonly SubmissionService _svc;
    private readonly SourceService _sources;

    public record Row(Package Pkg, string Name, string Owner, PackageVersion? Live, PackageVersion? Beta,
                      PackageVersion? Newest, int Downloads, DateTime LastActivity, PackageVersion? Submitted = null)
    {
        /// <summary>A version waits for review (S1.6.0: status Submitted; private add-ons too since S1.11.0).</summary>
        public bool Pending => Submitted is not null;
        /// <summary>The beta channel offers something newer than live.</summary>
        public bool BetaAhead => Beta is not null && (Live is null || new SemVerComparer().Compare(Beta.Version, Live.Version) > 0);
        public bool InStore => Live is not null || Beta is not null;
        /// <summary>S2.5.0: the version whose minimum is shown (live, else beta, else the newest).</summary>
        public PackageVersion? Shown => Live ?? Beta ?? Newest;
        /// <summary>S2.5.0: the minimum Power PDF version in force (admin value, else the package's own).</summary>
        public string MinHostInForce => AddonStore.Web.Services.MinHost.Effective(Pkg, Shown);
        public string MinHostOfPackage => (Shown?.MinPowerPdfVersion ?? "").Trim();
        public bool MinHostSetByAdmin => !string.IsNullOrWhiteSpace(Pkg.MinPowerPdfOverride);
    }

    public List<Package> Packages { get; private set; } = new();
    public List<Row> Rows { get; private set; } = new();
    public List<Row> Visible { get; private set; } = new();
    /// <summary>S2.5.0: suggestions for the minimum version field (admins).</summary>
    public List<string> MinHostChoices { get; private set; } = new();
    [BindProperty(SupportsGet = true)] public string Filter { get; set; } = "all";
    [BindProperty(SupportsGet = true)] public string? Q { get; set; }
    public List<Finding> Findings { get; private set; } = new();
    /// <summary>Checks of the source ZIP from an upload package (S1.0.7).</summary>
    public List<Finding> SourceFindings { get; private set; } = new();
    public string? SourceNotice { get; private set; }
    public string SourceNoticeKind { get; private set; } = "ok";
    public string? Notice { get; private set; }
    public string UserId => _users.GetUserId(User) ?? "";
    public string NoticeKind { get; private set; } = "ok";

    public DashboardModel(AppDbContext db, UserManager<AppUser> users, SubmissionService svc, SourceService sources)
    {
        _db = db; _users = users; _svc = svc; _sources = sources;
    }

    public async Task OnGetAsync(string? deleted)
    {
        // S1.29.0: back from deleting an add-on for good (shown only for an id that really was deleted)
        if (!string.IsNullOrEmpty(deleted) && User.IsInRole("Admin") && await _db.RetiredPackages.AnyAsync(r => r.Id == deleted))
            DeletedId = deleted;
        await LoadAsync();
    }

    public string? DeletedId { get; private set; }

    public async Task OnPostAsync(IFormFile? package)
    {
        if (UploadLimits.TooMany(HttpContext))   // same limit as the API (audit S1.3.1)
        {
            Notice = "Too many uploads from this account in the last hour."; NoticeKind = "error";
            await LoadAsync();
            return;
        }
        var user = await _users.GetUserAsync(User);
        if (user is null || package is null || package.Length == 0)
        {
            Notice = "No package received.";
            NoticeKind = "error";
            await LoadAsync();
            return;
        }

        var tmp = Path.GetTempFileName();
        UploadBundle.Result? bundle = null;
        try
        {
            await using (var fs = System.IO.File.Create(tmp))
                await package.CopyToAsync(fs);

            // Upload package (S1.0.7): .ppak + source ZIP in one file
            try { bundle = UploadBundle.TryUnpack(tmp); }
            catch (InvalidDataException ex)
            {
                Notice = ex.Message;
                NoticeKind = "error";
                await LoadAsync();
                return;
            }

            // policy "required" (S1.20.0): no version without its source, checked before anything is stored
            if (await _sources.RequiredAtSubmitAsync(bundle?.PpakPath ?? tmp))
            {
                var pre = bundle?.SourcePath is { } src ? SourceService.CheckForSubmit(src) : null;
                if (pre is null || !pre.Passed)
                {
                    if (pre is not null) SourceFindings = pre.Findings.ToList();
                    Notice = pre is null
                        ? "The source code must come with the upload: choose the upload package (one ZIP with the .ppak and the source ZIP of this version, e.g. <id>-<version>-upload.zip). Nothing was stored."
                        : "The source code in the upload package did not pass its checks; nothing was stored. Fix the findings below and upload again.";
                    NoticeKind = "error";
                    await LoadAsync();
                    return;
                }
            }
            var result = await _svc.SubmitAsync(bundle?.PpakPath ?? tmp, user, "web", sourceFollows: bundle?.SourcePath is not null);
            Findings = result.Report.Findings;
            if (result.ErrorCode == "CLIENT_ADMIN_ONLY")
            {
                Notice = "Only administrators can publish new versions of the Add-on Store client.";
                NoticeKind = "error";
            }
            else if (result.ErrorCode == "VERSION_EXISTS")
            {
                Notice = result.ErrorHint;
                NoticeKind = "warn";
            }
            else if (result.Version is null)
            {
                Notice = "The package did not pass the automatic checks; nothing was stored. Fix the errors below and upload again.";
                NoticeKind = "error";
            }
            else if (result.Version.Status == VersionStatus.Live)
            {
                Notice = "Add-on Store client released. Installed clients offer the update now.";
            }
            else
            {
                Notice = "Submitted. The version waits for review; try it with your personal test code (profile page).";
            }

            if (result.Version is not null && bundle is not null)
            {
                if (bundle.SourcePath is null)
                {
                    SourceNotice = "The upload package held no source ZIP. Upload the source code on the plug-in page at this version.";
                    SourceNoticeKind = "warn";
                }
                else
                {
                    ValidationReport report;
                    try { report = await _sources.UploadAsync(result.Version, bundle.SourcePath, user, User.IsInRole("Admin")); }
                    finally { ReviewHold.Release(result.Version.PackageId, result.Version.Version); }   // S2.8.2
                    SourceFindings = report.Findings.ToList();
                    SourceNotice = report.Passed
                        ? "Source code from the upload package stored at this version."
                        : "The source code from the upload package was not stored. Fix the findings below and upload the source ZIP on the plug-in page.";
                    SourceNoticeKind = report.Passed ? "ok" : "error";
                }
            }
        }
        finally
        {
            bundle?.Dispose();
            try { System.IO.File.Delete(tmp); } catch { }
        }
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        var userId = _users.GetUserId(User);
        // Admins see every package so they can maintain the whole store.
        var isAdmin = User.IsInRole("Admin");
        // S2.0.2: read only, versions without their large review columns
        Packages = await _db.Packages.AsNoTracking()
            .Where(p => isAdmin || p.OwnerId == userId)
            .Include(p => p.Owner)
            .OrderBy(p => p.Id)
            .ToListAsync();
        await AddonStore.Web.Data.LightVersions.AttachAsync(_db, Packages);

        var lang = AddonStore.Web.Services.Lang.Current;
        var cmp = new SemVerComparer();
        Rows = Packages.Select(p =>
        {
            var live = p.Versions.Where(v => v.Status == VersionStatus.Live).OrderByDescending(v => v.Version, cmp).FirstOrDefault();
            var beta = p.Versions.Where(v => v.Status == VersionStatus.Beta).OrderByDescending(v => v.Version, cmp).FirstOrDefault();
            var sub = p.Versions.Where(v => v.Status == VersionStatus.Submitted).OrderByDescending(v => v.Version, cmp).FirstOrDefault();
            var newest = p.Versions.OrderByDescending(v => v.SubmittedAt).FirstOrDefault();
            var last = new[] { newest?.SubmittedAt, p.Versions.Max(v => v.ReviewedAt), p.MetaUpdatedAt }
                .Where(d => d is not null).Select(d => d!.Value).DefaultIfEmpty(p.CreatedAt).Max();
            return new Row(p, CatalogUi.DisplayName(p, live ?? beta ?? newest, lang), p.Owner?.DisplayName ?? "",
                           live, beta, newest, p.Versions.Sum(v => v.Downloads), last, sub);
        }).ToList();

        IEnumerable<Row> rows = Rows;
        rows = Filter switch
        {
            "pending" => rows.Where(r => r.Pending),
            "live" => rows.Where(r => r.Live is not null),
            // S2.8.11: only a beta newer than live counts (as the status badge and the catalog); an older beta
            // version left behind when a newer one went live is not offered to anybody
            "beta" => rows.Where(r => r.BetaAhead),
            "private" => rows.Where(r => r.Pkg.Visibility == "private"),
            "offline" => rows.Where(r => !r.InStore),
            _ => rows
        };
        if (!string.IsNullOrWhiteSpace(Q))
            rows = rows.Where(r => r.Name.Contains(Q, StringComparison.OrdinalIgnoreCase)
                                || r.Pkg.Id.Contains(Q, StringComparison.OrdinalIgnoreCase)
                                || r.Owner.Contains(Q, StringComparison.OrdinalIgnoreCase));
        Visible = rows.OrderByDescending(r => r.Pending).ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        if (isAdmin) MinHostChoices = await AddonStore.Web.Services.MinHost.SuggestionsAsync(_db);
    }
}
