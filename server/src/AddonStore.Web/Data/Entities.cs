using Microsoft.AspNetCore.Identity;

namespace AddonStore.Web.Data;

public enum UserStatus
{
    Pending = 0,
    Active = 1,
    Rejected = 2,
    Disabled = 3
}

public class AppUser : IdentityUser
{
    public string DisplayName { get; set; } = "";
    public UserStatus Status { get; set; } = UserStatus.Pending;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    /// <summary>File name of the avatar under data/avatars, e.g. "<id>.png"; null = none.</summary>
    public string? AvatarFile { get; set; }
    /// <summary>Show name + email as author on the public catalog; off = "Tungsten Automation".</summary>
    public bool ShowContactPublicly { get; set; } = true;
    /// <summary>Emails about the user's own plug-ins (upload receipt, review result, status changes).</summary>
    public bool NotifyAboutPlugins { get; set; } = true;
}

/// <summary>
/// Catalog category. The store starts with eight built-in ones; uploads may
/// propose a new high-level category (see CategoryService), admins merge or
/// delete them.
/// </summary>
/// <summary>S1.29.0: an add-on an admin deleted for good. Its id stays taken (PACKAGE_ID_RETIRED), so nobody can
/// later publish something else under the id of a once released add-on; who deleted it and when is kept here and in the audit log.</summary>
public class RetiredPackage
{
    public string Id { get; set; } = "";
    public DateTime RetiredAt { get; set; } = DateTime.UtcNow;
    public string RetiredBy { get; set; } = "";
    public string OwnerName { get; set; } = "";
    public string Versions { get; set; } = "";   // the versions it had, comma separated
}

public class Category
{
    public string Slug { get; set; } = "";
    /// <summary>{"en": "...", "de": "...", ...} in all 16 languages.</summary>
    public string? NameJson { get; set; }
    public bool Builtin { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public string CreatedBy { get; set; } = "";
}

/// <summary>Runtime-editable instance settings (admin area), e.g. the Resend key.</summary>
public class AppSetting
{
    public string Key { get; set; } = "";
    public string Value { get; set; } = "";
}

/// <summary>
/// Daily usage counter for the admin reports (S0.9.0). One row per day and
/// combination; the IP address itself is not stored here, only what was
/// derived from it (country, region, city, network operator).
/// Kind: "download" (package file), "msi" (client installer from the
/// website), "catalog" (catalog fetch = store window opened).
/// Source: "client" (Add-on Store client), "web" (browser), "api" (other).
/// </summary>
public class UsageStat
{
    public string Day { get; set; } = "";            // yyyy-MM-dd (UTC)
    public string Kind { get; set; } = "";
    public string PackageId { get; set; } = "";
    public string Version { get; set; } = "";
    public string Source { get; set; } = "";
    public string Lang { get; set; } = "";
    public string ClientVersion { get; set; } = "";
    public string Country { get; set; } = "";        // ISO 3166 alpha-2 from the IP, IP not stored
    public string Region { get; set; } = "";         // state / region from the IP
    public string City { get; set; } = "";           // city from the IP
    public string Org { get; set; } = "";            // network operator (ASN organisation) from the IP
    public string Arch { get; set; } = "";           // client: x64 / arm64
    public string HostVersion { get; set; } = "";    // client: Power PDF version
    public string OsVersion { get; set; } = "";      // client: Windows version (major.minor.build)
    public int Count { get; set; }
}

/// <summary>
/// Single request with IP address (S0.9.0). Written ONLY while an admin has
/// switched on IP logging with the GDPR confirmation (setting Usage.IpLogging);
/// deleted after Usage.IpRetentionDays by UsageMaintenance.
/// </summary>
public class UsageEvent
{
    public long Id { get; set; }
    public DateTime At { get; set; } = DateTime.UtcNow;
    public string Kind { get; set; } = "";
    public string PackageId { get; set; } = "";
    public string Version { get; set; } = "";
    public string Source { get; set; } = "";
    public string Lang { get; set; } = "";
    public string ClientVersion { get; set; } = "";
    public string HostVersion { get; set; } = "";
    public string OsVersion { get; set; } = "";
    public string Arch { get; set; } = "";
    public string Country { get; set; } = "";
    public string Region { get; set; } = "";
    public string City { get; set; } = "";
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public long? Asn { get; set; }
    public string Org { get; set; } = "";
    public string Ip { get; set; } = "";
    /// <summary>Reverse DNS name, resolved in the background; null = not tried yet, "" = none.</summary>
    public string? Hostname { get; set; }
    public string UserAgent { get; set; } = "";
}

/// <summary>
/// Star rating from an Add-on Store client (S0.11.0): one per installation and
/// package (InstallHash = SHA-256 of the client's random install id + package
/// id, so ratings of different packages cannot be linked). No personal data.
/// </summary>
public class Rating
{
    public int Id { get; set; }
    public string PackageId { get; set; } = "";
    public string InstallHash { get; set; } = "";
    public int Stars { get; set; }
    public string Version { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// Problem report or comment sent from the Add-on Store client (S0.11.0); visible
/// to the package owner and admins (portal and API), never public.
/// </summary>
public class Feedback
{
    public int Id { get; set; }
    public string PackageId { get; set; } = "";
    public string Version { get; set; } = "";
    public string Kind { get; set; } = "problem";       // problem, comment
    public string Message { get; set; } = "";
    public string? Email { get; set; }                   // optional, given by the user for a reply
    public string ClientInfo { get; set; } = "";         // client user agent (versions, architecture)
    public string? LogExcerpt { get; set; }              // only when the user ticked "attach log"
    public string Country { get; set; } = "";
    public string InstallHash { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public string Status { get; set; } = "open";         // open, in_progress, waiting, done, declined (S1.1.0)
    public DateTime? DoneAt { get; set; }
    public string? DoneBy { get; set; }
    // Queue (S1.1.0)
    public string? AssignedTo { get; set; }              // display name of the user working on it
    public DateTime? UpdatedAt { get; set; }
    public int AttachmentCount { get; set; }

    // AI triage (S0.12.0, optional): filled by AiWorker when the admin enabled it.
    public string? AiCategory { get; set; }              // bug, wish, question, praise, other
    public string? AiSeverity { get; set; }              // low, medium, high
    public string? AiLanguage { get; set; }              // language of the report (ISO 639-1)
    public string? AiSummaryEn { get; set; }
    public string? AiSummaryDe { get; set; }
    public string? AiReply { get; set; }                 // suggested reply in the reporter's language
    public int? AiDuplicateOf { get; set; }
    public DateTime? AiAt { get; set; }
}

/// <summary>Note on a problem report (S1.1.0): internal note, reply mailed to the reporter, or status change.</summary>
public class FeedbackNote
{
    public int Id { get; set; }
    public int FeedbackId { get; set; }
    public DateTime At { get; set; } = DateTime.UtcNow;
    public string Author { get; set; } = "";
    public string Kind { get; set; } = "note";           // note, reply, status
    public string Text { get; set; } = "";
    public string? SentTo { get; set; }                  // reply: address it was mailed to
    public bool ViaApi { get; set; }
}

/// <summary>File attached to a problem report by the reporter (S1.1.0); kept in the database, so in every backup.</summary>
public class FeedbackAttachment
{
    public int Id { get; set; }
    public int FeedbackId { get; set; }
    public string FileName { get; set; } = "";
    public string ContentType { get; set; } = "";
    public long Size { get; set; }
    public string Sha256 { get; set; } = "";
    public byte[]? Data { get; set; }                    // null after the retention period
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? PurgedAt { get; set; }
}

/// <summary>Daily counter for shared add-on links /a/{slug}?ref= (S0.10.0); Kind: view, install, client.</summary>
public class ShareStat
{
    public string Day { get; set; } = "";
    public string PackageId { get; set; } = "";
    public string Ref { get; set; } = "";
    public string Kind { get; set; } = "";
    public int Count { get; set; }
}

/// <summary>An email invitation; only the token hash is stored.</summary>
public class Invite
{
    public int Id { get; set; }
    public string Email { get; set; } = "";
    public string TokenHash { get; set; } = "";
    public string Role { get; set; } = "Developer";
    public string InvitedBy { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? AcceptedAt { get; set; }
}

/// <summary>Personal API token; only the SHA-256 hash is stored.</summary>
public class ApiToken
{
    public int Id { get; set; }
    public string UserId { get; set; } = "";
    public AppUser? User { get; set; }
    public string Name { get; set; } = "";
    public string TokenHash { get; set; } = "";
    public string Prefix { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastUsedAt { get; set; }
    public DateTime? RevokedAt { get; set; }
}

public class Package
{
    /// <summary>Reverse-DNS id from the manifest, e.g. com.tungsten.smartbookmarks.</summary>
    public string Id { get; set; } = "";
    public string OwnerId { get; set; } = "";
    public AppUser? Owner { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public List<PackageVersion> Versions { get; set; } = new();

    // Catalog entry edited on the server; null = take the value from the newest manifest.
    public string? NameJson { get; set; }          // {"en": "...", "de": "..."}
    public string? DescriptionJson { get; set; }   // all 16 languages
    public string? Author { get; set; }
    public string? ContactEmail { get; set; }
    /// <summary>Category set on the server (catalog entry or category merge); wins over the manifest.</summary>
    public string? CategoryOverride { get; set; }
    /// <summary>S2.5.0: minimum Power PDF version set by an admin; wins over every version's manifest value (null = the package's own).</summary>
    public string? MinPowerPdfOverride { get; set; }
    public DateTime? MetaUpdatedAt { get; set; }
    public string? MetaUpdatedBy { get; set; }
    /// <summary>"public" (catalog) or "private" (only via customer deliveries).</summary>
    public string Visibility { get; set; } = "public";
    /// <summary>Security block of the whole add-on (S1.0.11): every version withdrawn, uploads refused, clients told to remove it.</summary>
    public DateTime? BlockedAt { get; set; }
    public string? BlockReason { get; set; }
    public string? BlockedBy { get; set; }
    /// <summary>Highlight of the start page (S1.16.0), set by an admin: highlights come first, on the first page, and glow.</summary>
    public DateTime? FeaturedAt { get; set; }
    public string? FeaturedBy { get; set; }
    /// <summary>Service providers set on the server (S1.19.0), JSON [{"name","website"}]; null = from the newest manifest, "[]" = none.</summary>
    public string? ProvidersJson { get; set; }
}

public enum VersionStatus
{
    Submitted = 0, // passed all hard automatic checks, waits for review (S1.6.0); only its developer's test code shows it
    Beta = 1,      // approved for the beta channel by a reviewer (S1.6.0; before: every checked upload)
    Live = 2,      // approved for the live store
    Rejected = 3,
    Withdrawn = 4
}

public class PackageVersion
{
    public int Id { get; set; }
    public string PackageId { get; set; } = "";
    public Package? Package { get; set; }
    public string Version { get; set; } = "";
    public VersionStatus Status { get; set; } = VersionStatus.Submitted;
    public string Changelog { get; set; } = "";
    public string ManifestJson { get; set; } = "{}";
    public string AtomNamespace { get; set; } = "";
    public string MinPowerPdfVersion { get; set; } = "";
    public string FilePath { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public long SizeBytes { get; set; }
    /// <summary>Source code ZIP next to the package (admins only), relative to the package storage.</summary>
    public string? SourcePath { get; set; }
    public long SourceSizeBytes { get; set; }
    public string? SourceSha256 { get; set; }
    public DateTime? SourceUploadedAt { get; set; }
    public string? SourceUploadedBy { get; set; }
    public string? SourceReportJson { get; set; }
    public DateTime SubmittedAt { get; set; } = DateTime.UtcNow;
    public string SubmittedBy { get; set; } = "";
    public string? SubmittedById { get; set; }   // S0.15.0: account that uploaded (four-eyes rule)
    public string SubmittedVia { get; set; } = "";   // "web" or "api:<token name>"
    public string ValidationReportJson { get; set; } = "{}";
    /// <summary>Rules in force when the upload was checked (S1.3.0): server version, rules hash, house rules, mandatory warnings, condition wording.</summary>
    public string? RulesSnapshotJson { get; set; }
    /// <summary>The review decision (S1.3.0): approve or reject, reviewer, time, comment and the approval conditions confirmed in their wording at that time.</summary>
    public string? ApprovalJson { get; set; }
    public string? ReviewedById { get; set; }
    public DateTime? ReviewedAt { get; set; }
    public string? ReviewComment { get; set; }
    public int Downloads { get; set; }
    // AI review aid (S0.12.0, optional): JSON result, when and with which model.
    public string? AiReviewJson { get; set; }
    public DateTime? AiReviewAt { get; set; }
    public string? AiReviewModel { get; set; }
    // Language of the review aid text (S0.17.0; null = created before that).
    public string? AiReviewLang { get; set; }
    /// <summary>Translations of the review aid shown on request (S1.11.0): {"de": review JSON, ...}.</summary>
    public string? AiReviewTranslationsJson { get; set; }
    /// <summary>Security block of this version (S1.0.11): withdrawn, and clients that have it installed are told to remove it.</summary>
    public DateTime? BlockedAt { get; set; }
    public string? BlockReason { get; set; }
    public string? BlockedBy { get; set; }
    /// <summary>UAT origin (S1.22.0, master-child E2): the version came from this paired UAT, with the UAT's note,
    /// its uploader (four-eyes across both environments) and an excerpt of its review there. Null = normal upload.</summary>
    public string? OriginChildId { get; set; }
    public string? OriginUat { get; set; }
    public string? OriginNote { get; set; }
    public string? OriginUploaderEmail { get; set; }
    public string? OriginUploader { get; set; }
    public string? OriginReviewJson { get; set; }
    public DateTime? OriginAt { get; set; }

    /// <summary>S1.25.2: a version without its large review columns (validation and source reports, rules snapshot,
    /// approval, AI review and its translations, UAT review excerpt) for the catalog and other lists. Loading
    /// those for every version over the data share made each catalog build take 10 to 20 seconds. Untracked.</summary>
    public static readonly System.Linq.Expressions.Expression<Func<PackageVersion, PackageVersion>> Light = v => new PackageVersion
    {
        Id = v.Id, PackageId = v.PackageId, Version = v.Version, Status = v.Status, Changelog = v.Changelog,
        ManifestJson = v.ManifestJson, AtomNamespace = v.AtomNamespace, MinPowerPdfVersion = v.MinPowerPdfVersion,
        FilePath = v.FilePath, Sha256 = v.Sha256, SizeBytes = v.SizeBytes,
        SourcePath = v.SourcePath, SourceSizeBytes = v.SourceSizeBytes, SourceSha256 = v.SourceSha256,
        SourceUploadedAt = v.SourceUploadedAt, SourceUploadedBy = v.SourceUploadedBy,
        SubmittedAt = v.SubmittedAt, SubmittedBy = v.SubmittedBy, SubmittedById = v.SubmittedById, SubmittedVia = v.SubmittedVia,
        ReviewedById = v.ReviewedById, ReviewedAt = v.ReviewedAt, ReviewComment = v.ReviewComment, Downloads = v.Downloads,
        AiReviewAt = v.AiReviewAt, AiReviewModel = v.AiReviewModel, AiReviewLang = v.AiReviewLang,
        BlockedAt = v.BlockedAt, BlockReason = v.BlockReason, BlockedBy = v.BlockedBy,
        OriginChildId = v.OriginChildId, OriginUat = v.OriginUat, OriginNote = v.OriginNote,
        OriginUploaderEmail = v.OriginUploaderEmail, OriginUploader = v.OriginUploader, OriginAt = v.OriginAt,
    };

    /// <summary>S2.8.12: <see cref="Light"/> without changelog and manifest (written once at the upload, never changed);
    /// LightVersions keeps those two per version in memory and reads only these small columns again.</summary>
    public static readonly System.Linq.Expressions.Expression<Func<PackageVersion, PackageVersion>> Small = v => new PackageVersion
    {
        Id = v.Id, PackageId = v.PackageId, Version = v.Version, Status = v.Status,
        AtomNamespace = v.AtomNamespace, MinPowerPdfVersion = v.MinPowerPdfVersion,
        FilePath = v.FilePath, Sha256 = v.Sha256, SizeBytes = v.SizeBytes,
        SourcePath = v.SourcePath, SourceSizeBytes = v.SourceSizeBytes, SourceSha256 = v.SourceSha256,
        SourceUploadedAt = v.SourceUploadedAt, SourceUploadedBy = v.SourceUploadedBy,
        SubmittedAt = v.SubmittedAt, SubmittedBy = v.SubmittedBy, SubmittedById = v.SubmittedById, SubmittedVia = v.SubmittedVia,
        ReviewedById = v.ReviewedById, ReviewedAt = v.ReviewedAt, ReviewComment = v.ReviewComment, Downloads = v.Downloads,
        AiReviewAt = v.AiReviewAt, AiReviewModel = v.AiReviewModel, AiReviewLang = v.AiReviewLang,
        BlockedAt = v.BlockedAt, BlockReason = v.BlockReason, BlockedBy = v.BlockedBy,
        OriginChildId = v.OriginChildId, OriginUat = v.OriginUat, OriginNote = v.OriginNote,
        OriginUploaderEmail = v.OriginUploaderEmail, OriginUploader = v.OriginUploader, OriginAt = v.OriginAt,
    };
}

public class AuditEntry
{
    public int Id { get; set; }
    public DateTime At { get; set; } = DateTime.UtcNow;
    public string Actor { get; set; } = "";
    public string Action { get; set; } = "";
    public string Subject { get; set; } = "";
    public string Details { get; set; } = "";
}

/// <summary>A customer (organisation or project) that receives add-ons by code.</summary>
public class Customer
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string? ContactName { get; set; }
    public string? ContactEmail { get; set; }
    public string Language { get; set; } = "de";
    public string? Note { get; set; }
    public string Status { get; set; } = "active";       // active, paused
    public string OwnerId { get; set; } = "";             // user who created it (sees and edits it)
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastSeenAt { get; set; }             // last catalog request with one of its codes
    /// <summary>S1.12.0: its codes show only its deliveries (and store client updates), not the public catalog.</summary>
    public bool RestrictCatalog { get; set; }
    /// <summary>S2.8.6: own catalog page at /{PageSlug} (e.g. /finance) with the public add-ons of its deliveries; admins.</summary>
    public string? PageSlug { get; set; }
    public bool PageEnabled { get; set; }
    /// <summary>The page names the customer's code of its own (e.g. FINANCE); a generated code is never shown.</summary>
    public bool PageShowCode { get; set; }
    public string? PageIntro { get; set; }
    /// <summary>Logo file in data/logos ("12.png" or "12.jpg"); null = none.</summary>
    public string? LogoFile { get; set; }
    public DateTime? LogoUpdatedAt { get; set; }
    /// <summary>S2.8.7: banner image (a photo across the head of the page) in data/logos ("12-banner.jpg"); null = none.</summary>
    public string? BannerFile { get; set; }
    public DateTime? BannerUpdatedAt { get; set; }
}

/// <summary>
/// Access code of a customer: for all its deliveries (DeliveryId null) or for
/// one delivery. Stored encrypted (shown any time to the people who manage
/// the customer) plus a SHA-256 for the lookup.
/// </summary>
public class CustomerCode
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public int? DeliveryId { get; set; }
    public string CodeHash { get; set; } = "";
    public string CodeProtected { get; set; } = "";
    public string Prefix { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public string CreatedBy { get; set; } = "";
    public DateTime? ExpiresAt { get; set; }               // set when replaced: old code keeps working until then
    public DateTime? RevokedAt { get; set; }
    public DateTime? LastUsedAt { get; set; }
    /// <summary>S2.8.5: chosen by an admin (a readable word such as FINANCE, e.g. for a marketing campaign), not random.</summary>
    public bool Manual { get; set; }
}

/// <summary>An add-on delivered to a customer, with a beta and a live stage.</summary>
public class Delivery
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public string PackageId { get; set; } = "";
    public string BetaMode { get; set; } = "latest";      // latest, fixed, off
    public string? BetaVersion { get; set; }
    public string LiveMode { get; set; } = "fixed";       // latest, fixed, off
    public string? LiveVersion { get; set; }
    public DateTime? StartsAt { get; set; }
    public DateTime? EndsAt { get; set; }
    public string Status { get; set; } = "active";        // active, paused, ended
    public string CreatedBy { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }
    public DateTime? LastSeenAt { get; set; }
    /// <summary>Installations allowed for this delivery (S1.4.2); null = unlimited.</summary>
    public int? MaxInstalls { get; set; }
    /// <summary>S1.13.0: made from this delivery template and kept in step with it; null = a manual delivery.</summary>
    public int? TemplateId { get; set; }
}

/// <summary>A delivery template (S1.13.0): a named set of add-ons that customers get together; linked, see TemplateService.</summary>
public class DeliveryTemplate
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    /// <summary>Customers with this template see only their deliveries (like Customer.RestrictCatalog).</summary>
    public bool RestrictCatalog { get; set; }
    public string OwnerId { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }
    /// <summary>UAT (S1.24.0, stage E5). Production: the template came from this UAT and its template id there.
    /// UAT: when it was last handed to production.</summary>
    public string? OriginChildId { get; set; }
    public int? OriginTemplateId { get; set; }
    public DateTime? HandedOverAt { get; set; }
}

/// <summary>One add-on of a template: Version null = the newest approved version, else that fixed version.</summary>
public class DeliveryTemplateItem
{
    public int Id { get; set; }
    public int TemplateId { get; set; }
    public string PackageId { get; set; } = "";
    public string? Version { get; set; }
}

/// <summary>A template assigned to a customer (S1.13.0); the order of assignment decides when two templates share an add-on.</summary>
public class CustomerTemplate
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public int TemplateId { get; set; }
    public string AssignedBy { get; set; } = "";
    public DateTime AssignedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// One installation of a delivered add-on (S1.4.2): a seat. Only a hash of the store
/// client's random installation id per delivery is stored (like ratings), never a name,
/// address or machine. Released when the client removes the add-on or a manager frees it.
/// </summary>
/// <summary>
/// A developer's personal test code (S1.6.0): entered in the store window like a customer
/// code, it shows that developer's own versions that still wait for review, so they can be
/// tried in Power PDF before anybody else gets them. Stored as hash plus a protected copy
/// (shown again on the profile page), same 20-character format as customer codes.
/// </summary>
public class TestCode
{
    public int Id { get; set; }
    public string UserId { get; set; } = "";
    public string CodeHash { get; set; } = "";
    public string CodeProtected { get; set; } = "";
    public string Prefix { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? RevokedAt { get; set; }
    public DateTime? LastUsedAt { get; set; }
}

/// <summary>
/// A release line of Power PDF Business (S1.8.0), e.g. 2025.3 with its updates 2025.3.n. The server
/// watches the line's documentation page once a day and remembers the newest update it finds; store
/// clients whose Power PDF belongs to the line get a hint with a link to the official ReadMe.
/// </summary>
public class PowerPdfLine
{
    public int Id { get; set; }
    /// <summary>Start of VersionLong, e.g. "2025.3".</summary>
    public string Key { get; set; } = "";
    public string Title { get; set; } = "";
    /// <summary>The page that links the newest ReadMe (the DocShield portal page of the version).</summary>
    public string WatchUrl { get; set; } = "";
    /// <summary>Regular expression applied to every link of the page; group 1 is the update version.</summary>
    public string Pattern { get; set; } = "";
    /// <summary>suggested (found on the overview, not confirmed), maintained, security, ended.</summary>
    public string Status { get; set; } = "suggested";
    public DateTime? SupportEnd { get; set; }
    /// <summary>Tell clients of this line that a newer major version exists (off by default).</summary>
    public bool OfferMajorHint { get; set; }
    /// <summary>
    /// Power PDF updates itself (Update Manager, Power PDF Business 2026.4 and later): the store gives no
    /// hint for this line, so users do not get two notices (S1.9.0). Preset for lines from 2026.4 on.
    /// </summary>
    public bool OwnUpdateManager { get; set; }
    public string? LatestVersion { get; set; }
    public string? LatestReadmeUrl { get; set; }
    public string? LatestTitle { get; set; }
    public string? LatestBuildDate { get; set; }
    public DateTime? DetectedAt { get; set; }
    public DateTime? LastCheckAt { get; set; }
    /// <summary>"ok" or why the check failed (page not reachable, pattern not found).</summary>
    public string? LastCheckResult { get; set; }
    /// <summary>End-user text per language (JSON object), shown with the hint; admin-approved.</summary>
    public string? SummaryJson { get; set; }
    /// <summary>The AI's proposal, until an admin accepts or discards it.</summary>
    public string? SummaryDraftJson { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// The last state one store client reported (S1.10.0, existing-customer evaluation, off until an admin
/// confirms the GDPR statement): no history, deleted after the retention period. The installation id
/// is stored as a hash; the e-mail of the Cloud License Server sign-in arrives as its domain only.
/// </summary>
public class ClientInstall
{
    public int Id { get; set; }
    public string InstallHash { get; set; } = "";
    public string Domain { get; set; } = "";
    public string LicenseMode { get; set; } = "";
    public string HostVersion { get; set; } = "";
    public string ClientVersion { get; set; } = "";
    /// <summary>[{"id","version"}] of the installed add-ons.</summary>
    public string AddonsJson { get; set; } = "[]";
    public DateTime FirstSeen { get; set; } = DateTime.UtcNow;
    public DateTime LastSeen { get; set; } = DateTime.UtcNow;
}

/// <summary>The company behind an e-mail domain (S1.10.0): found automatically, corrected by an admin.</summary>
public class CustomerDomain
{
    public int Id { get; set; }
    public string Domain { get; set; } = "";
    public string CompanyName { get; set; } = "";
    /// <summary>customer (from the portal's customers), ai, admin (corrected, never overwritten), unknown, pending.</summary>
    public string Source { get; set; } = "pending";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ResolvedAt { get; set; }
    public string? ChangedBy { get; set; }
    public int Attempts { get; set; }
}

public class DeliverySeat
{
    public int Id { get; set; }
    public int DeliveryId { get; set; }
    public string InstallHash { get; set; } = "";
    public string Version { get; set; } = "";
    public DateTime FirstAt { get; set; } = DateTime.UtcNow;
    public DateTime LastSeenAt { get; set; } = DateTime.UtcNow;
    public DateTime? ReleasedAt { get; set; }
    public string? ReleasedBy { get; set; }
}
