using AddonStore.Web.Data;
using AddonStore.Web.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AddonStore.Web.Pages.Admin;

public class ReviewModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly UserManager<AppUser> _users;
    private readonly VersionActionService _actions;
    private readonly AiService _ai;
    private readonly AiAssist _assist;

    public List<PackageVersion> Queue { get; private set; } = new();
    /// <summary>Approved for beta, newer than the live version: candidates for the live store (S1.6.0).</summary>
    public List<PackageVersion> InBeta { get; private set; } = new();
    public Dictionary<string, Package> Packages { get; private set; } = new();
    public string? Notice { get; private set; }
    public bool AiReviewOn { get; private set; }
    /// <summary>UAT handovers (S1.23.0): intake per version id and the catalog proposal differences per intake.</summary>
    public Dictionary<int, FederationIntake> Intakes { get; private set; } = new();
    public Dictionary<string, List<FederationService.CatalogDiff>> CatalogDiffs { get; private set; } = new();
    /// <summary>S1.28.2: who submitted each version (account by id), and the live version per add-on (none = a new add-on).</summary>
    public Dictionary<string, AppUser> Submitters { get; private set; } = new();
    public Dictionary<string, (bool Live, string Version)> Released { get; private set; } = new();
    /// <summary>S1.29.1: versions in the queue whose package carries assets/icon.png.</summary>
    public HashSet<int> HasIcon { get; private set; } = new();

    public async Task OnPostApplyCatalogAsync(string intakeId)
    {
        var r = await HttpContext.RequestServices.GetRequiredService<FederationService>().ApplyCatalogAsync(intakeId, (await _users.GetUserAsync(User))!);
        Notice = r.Ok ? "Catalog entry taken over from the UAT." : "The catalog proposal could not be taken over; it does not pass the catalog checks or was taken over already.";
        await LoadAsync();
    }

    public ReviewModel(AppDbContext db, UserManager<AppUser> users, VersionActionService actions, AiService ai, AiAssist assist)
    {
        _db = db; _users = users; _actions = actions; _ai = ai; _assist = assist;
    }

    public async Task OnGetAsync() => await LoadAsync();

    public async Task OnPostApproveAsync(int id, string[]? confirmed, string? stage)
    {
        Notice = await _actions.DecideAsync(id, (await _users.GetUserAsync(User))!, approve: true, comment: null, confirmed, stage ?? "live");
        await LoadAsync();
    }

    public async Task OnPostRejectAsync(int id, string comment)
    {
        Notice = await _actions.DecideAsync(id, (await _users.GetUserAsync(User))!, approve: false, comment);
        await LoadAsync();
    }

    public async Task OnPostWithdrawAsync(int id)
    {
        Notice = await _actions.WithdrawAsync(id, (await _users.GetUserAsync(User))!, User.IsInRole("Admin"));
        await LoadAsync();
    }

    public async Task OnPostAiReviewAsync(int versionId)
    {
        await LoadAsync();
        var v = Queue.FirstOrDefault(x => x.Id == versionId);
        if (v is null || !AiReviewOn) { Notice = "This action is not allowed for this version."; return; }
        var lang = (await HttpContext.RequestServices.GetRequiredService<AddonStore.Web.Services.AiService>().ConfigAsync()).ReviewLanguage;
        var ok = await _assist.ReviewAsync(v, lang, HttpContext.RequestAborted);
        Notice = ok ? "AI review aid created." : AiFailed;
        if (!ok) ViewData["AiError:" + versionId] = AiFailed;   // S2.8.13: the answer opens at the box, show it there too
        await LoadAsync();
    }

    private const string AiFailed = "The AI provider gave no usable answer. Check the connection test in the settings.";

    /// <summary>Shows the review aid in another language (S1.11.0).</summary>
    public async Task OnPostAiTranslateAsync(int versionId, string? lang)
    {
        await LoadAsync();
        var v = Queue.FirstOrDefault(x => x.Id == versionId);
        if (v is null || !AiReviewOn) { Notice = "This action is not allowed for this version."; return; }
        var code = AddonStore.Web.Services.AiAssist.ReviewLanguage(lang);
        if (await _assist.TranslateReviewAsync(v, code, HttpContext.RequestAborted)) ViewData["AiLang:" + versionId] = code;
        else { Notice = AiFailed; ViewData["AiError:" + versionId] = AiFailed; }
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        var ai = await _ai.ConfigAsync();
        AiReviewOn = ai.On && ai.Review;
        _db.ChangeTracker.Clear();
        // private add-ons are reviewed too (S1.11.0): no customer gets a version before its approval
        Queue = await _db.PackageVersions.Where(v => v.Status == VersionStatus.Submitted && v.PackageId != SubmissionService.ClientPackageId)
            .OrderBy(v => v.SubmittedAt).ToListAsync();
        var cmp = new AddonStore.Web.Validation.SemVerComparer();
        var betas = await _db.PackageVersions.Where(v => v.Status == VersionStatus.Beta &&
                                                         !_db.Packages.Any(p => p.Id == v.PackageId && p.Visibility == "private")).ToListAsync();
        var lives = await _db.PackageVersions.Where(v => v.Status == VersionStatus.Live).Select(v => new { v.PackageId, v.Version }).ToListAsync();
        InBeta = betas.GroupBy(v => v.PackageId)
            .Select(g => g.OrderByDescending(v => v.Version, cmp).First())
            .Where(b => !lives.Any(l => l.PackageId == b.PackageId && cmp.Compare(l.Version, b.Version) >= 0))
            .OrderBy(v => v.PackageId).ToList();
        var ids = Queue.Concat(InBeta).Select(q => q.PackageId).Distinct().ToList();
        Packages = await _db.Packages.Include(p => p.Owner).Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id);
        var userIds = Queue.Select(q => q.SubmittedById).Where(u => u != null).Distinct().ToList();
        Submitters = await _db.Users.Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id);
        // newest approved version (live, else beta) of each add-on in the queue; none = a new add-on
        var queued = Queue.Select(q => q.PackageId).Distinct().ToList();
        Released = (await _db.PackageVersions.Where(v => queued.Contains(v.PackageId) && (v.Status == VersionStatus.Live || v.Status == VersionStatus.Beta))
                .Select(v => new { v.PackageId, v.Version, v.Status }).ToListAsync())
            .GroupBy(v => v.PackageId)
            .ToDictionary(g => g.Key, g => g.Where(v => v.Status == VersionStatus.Live).Select(v => v.Version).OrderByDescending(x => x, cmp).FirstOrDefault() is { } live
                ? (true, live) : (false, g.Select(v => v.Version).OrderByDescending(x => x, cmp).First()));
        var root = HttpContext.RequestServices.GetRequiredService<SubmissionService>().StorageRoot;
        // S2.0.3: the icon cache (by package hash) instead of opening every package on the data share at every view;
        // only a valid PNG counts, the same the icon endpoint serves
        foreach (var q in Queue.Concat(InBeta))
        {
            try { if (await AddonStore.Web.Services.IconCache.GetAsync(q.Sha256, Path.Combine(root, q.FilePath)) is not null) HasIcon.Add(q.Id); }
            catch (UnauthorizedAccessException) { }
        }
        var originIds = Queue.Where(q => q.OriginChildId != null).Select(q => (int?)q.Id).ToList();
        if (originIds.Count > 0)
        {
            var fed = HttpContext.RequestServices.GetRequiredService<FederationService>();
            Intakes = (await _db.FederationIntakes.Where(x => originIds.Contains(x.VersionId)).ToListAsync())
                .GroupBy(x => x.VersionId!.Value).ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.CreatedAt).First());
            foreach (var ik in Intakes.Values) CatalogDiffs[ik.Id] = await fed.CatalogDiffAsync(ik);
        }
    }
}
