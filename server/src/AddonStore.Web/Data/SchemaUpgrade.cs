using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using AddonStore.Web.Services;

namespace AddonStore.Web.Data;

/// <summary>
/// Brings any database (fresh, current or restored from an older backup) to
/// the current schema and data conventions. Runs at startup and right after a
/// restore; every step is idempotent.
/// </summary>
public static class SchemaUpgrade
{
    /// <summary>The roles in display order; "Developer" was called "User" before S0.9.0.</summary>
    public static readonly string[] Roles = { "Developer", "Reviewer", "Admin" };
    public const string DefaultRole = "Developer";

    public static async Task RunAsync(IServiceProvider services)
    {
        var db = services.GetRequiredService<AppDbContext>();
        var log = services.GetRequiredService<ILoggerFactory>().CreateLogger("AddonStore.Startup");
        db.Database.EnsureCreated();

        // Rollback journal instead of WAL (S0.17.1). The database lives on the
        // Azure Files share (/data, SMB): WAL keeps its index in a memory-mapped
        // -shm file, which SQLite does not support on network file systems; a
        // second container during a restart then crashed the new one (exit 139).
        // The journal mode is stored in the file, so this runs once per database.
        try
        {
            var conn = db.Database.GetDbConnection();
            if (conn.State != System.Data.ConnectionState.Open) conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "PRAGMA journal_mode=PERSIST";   // S2.0.4: rollback journal kept between writes (see SqliteCacheInterceptor)
            log.LogInformation("Startup: SQLite journal mode {Mode}", AddonStore.Web.Services.LogSafe.Of(cmd.ExecuteScalar()));
        }
        catch (Exception ex) { log.LogWarning(ex, "Startup: SQLite journal mode could not be changed"); }

        // Poor-man migrations: EnsureCreated never alters an existing database, so
        // additions arrive as idempotent statements here.
        var schema = ReadSchema(db);
        foreach (var sql in new[]
        {
            "ALTER TABLE AspNetUsers ADD COLUMN AvatarFile TEXT NULL",
            "ALTER TABLE AspNetUsers ADD COLUMN ShowContactPublicly INTEGER NOT NULL DEFAULT 1",
            "CREATE TABLE IF NOT EXISTS AppSettings (Key TEXT NOT NULL PRIMARY KEY, Value TEXT NOT NULL)",
            "CREATE TABLE IF NOT EXISTS Invites (Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT, " +
                "Email TEXT NOT NULL, TokenHash TEXT NOT NULL, Role TEXT NOT NULL, InvitedBy TEXT NOT NULL, " +
                "CreatedAt TEXT NOT NULL, AcceptedAt TEXT NULL)",
            "CREATE UNIQUE INDEX IF NOT EXISTS IX_Invites_TokenHash ON Invites (TokenHash)",
            "ALTER TABLE AspNetUsers ADD COLUMN NotifyAboutPlugins INTEGER NOT NULL DEFAULT 1",
            "ALTER TABLE Packages ADD COLUMN NameJson TEXT NULL",
            "ALTER TABLE Packages ADD COLUMN CategoryOverride TEXT NULL",
            "ALTER TABLE Packages ADD COLUMN MinPowerPdfOverride TEXT NULL",   // S2.5.0
            "ALTER TABLE PackageVersions ADD COLUMN SourcePath TEXT NULL",
            "ALTER TABLE PackageVersions ADD COLUMN SubmittedById TEXT NULL",
            "ALTER TABLE PackageVersions ADD COLUMN SourceSizeBytes INTEGER NOT NULL DEFAULT 0",
            "ALTER TABLE PackageVersions ADD COLUMN SourceSha256 TEXT NULL",
            "ALTER TABLE PackageVersions ADD COLUMN BlockedAt TEXT NULL",
            "ALTER TABLE PackageVersions ADD COLUMN BlockReason TEXT NULL",
            "ALTER TABLE PackageVersions ADD COLUMN BlockedBy TEXT NULL",
            "ALTER TABLE Packages ADD COLUMN BlockedAt TEXT NULL",
            "ALTER TABLE Packages ADD COLUMN BlockReason TEXT NULL",
            "ALTER TABLE Packages ADD COLUMN BlockedBy TEXT NULL",
            // start page highlights (S1.16.0)
            "ALTER TABLE Packages ADD COLUMN FeaturedAt TEXT NULL",
            "ALTER TABLE Packages ADD COLUMN FeaturedBy TEXT NULL",
            // service providers of the catalog entry (S1.19.0)
            "ALTER TABLE Packages ADD COLUMN ProvidersJson TEXT NULL",
            "ALTER TABLE PackageVersions ADD COLUMN SourceUploadedAt TEXT NULL",
            // audit dossier (S1.3.0)
            "ALTER TABLE PackageVersions ADD COLUMN RulesSnapshotJson TEXT NULL",
            "ALTER TABLE PackageVersions ADD COLUMN ApprovalJson TEXT NULL",
            "ALTER TABLE PackageVersions ADD COLUMN SourceUploadedBy TEXT NULL",
            "ALTER TABLE PackageVersions ADD COLUMN SourceReportJson TEXT NULL",
            "CREATE TABLE IF NOT EXISTS Categories (Slug TEXT NOT NULL PRIMARY KEY, NameJson TEXT NULL, " +
                "Builtin INTEGER NOT NULL DEFAULT 0, CreatedAt TEXT NOT NULL, CreatedBy TEXT NOT NULL)",
            // S1.29.0: ids of deleted add-ons stay taken
            "CREATE TABLE IF NOT EXISTS RetiredPackages (Id TEXT NOT NULL PRIMARY KEY, RetiredAt TEXT NOT NULL, " +
                "RetiredBy TEXT NOT NULL, OwnerName TEXT NOT NULL, Versions TEXT NOT NULL)",
            "ALTER TABLE Packages ADD COLUMN DescriptionJson TEXT NULL",
            "ALTER TABLE Packages ADD COLUMN Author TEXT NULL",
            "ALTER TABLE Packages ADD COLUMN ContactEmail TEXT NULL",
            "ALTER TABLE Packages ADD COLUMN MetaUpdatedAt TEXT NULL",
            "ALTER TABLE Packages ADD COLUMN MetaUpdatedBy TEXT NULL",
            // S0.9.0: role "User" became "Developer". Renaming keeps the role id,
            // so every existing user-role link stays valid.
            "UPDATE AspNetRoles SET Name = 'Developer', NormalizedName = 'DEVELOPER' " +
                "WHERE Name = 'User' AND NOT EXISTS (SELECT 1 FROM AspNetRoles WHERE Name = 'Developer')",
            "UPDATE Invites SET Role = 'Developer' WHERE Role = 'User'",
            "CREATE TABLE IF NOT EXISTS UsageStats (Day TEXT NOT NULL, Kind TEXT NOT NULL, PackageId TEXT NOT NULL, " +
                "Version TEXT NOT NULL, Source TEXT NOT NULL, Lang TEXT NOT NULL, ClientVersion TEXT NOT NULL, " +
                "Country TEXT NOT NULL, Region TEXT NOT NULL, City TEXT NOT NULL, Org TEXT NOT NULL, " +
                "Arch TEXT NOT NULL, HostVersion TEXT NOT NULL, OsVersion TEXT NOT NULL, " +
                "Count INTEGER NOT NULL, PRIMARY KEY (Day, Kind, PackageId, Version, Source, Lang, ClientVersion, " +
                "Country, Region, City, Org, Arch, HostVersion, OsVersion))",
            "CREATE TABLE IF NOT EXISTS UsageEvents (Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT, At TEXT NOT NULL, " +
                "Kind TEXT NOT NULL, PackageId TEXT NOT NULL, Version TEXT NOT NULL, Source TEXT NOT NULL, Lang TEXT NOT NULL, " +
                "ClientVersion TEXT NOT NULL, HostVersion TEXT NOT NULL, OsVersion TEXT NOT NULL, Arch TEXT NOT NULL, " +
                "Country TEXT NOT NULL, Region TEXT NOT NULL, City TEXT NOT NULL, Latitude REAL NULL, Longitude REAL NULL, " +
                "Asn INTEGER NULL, Org TEXT NOT NULL, Ip TEXT NOT NULL, Hostname TEXT NULL, UserAgent TEXT NOT NULL)",
            "CREATE INDEX IF NOT EXISTS IX_UsageEvents_At ON UsageEvents (At)",
            "CREATE TABLE IF NOT EXISTS ShareStats (Day TEXT NOT NULL, PackageId TEXT NOT NULL, Ref TEXT NOT NULL, " +
                "Kind TEXT NOT NULL, Count INTEGER NOT NULL, PRIMARY KEY (Day, PackageId, Ref, Kind))",
            "CREATE TABLE IF NOT EXISTS Ratings (Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT, PackageId TEXT NOT NULL, " +
                "InstallHash TEXT NOT NULL, Stars INTEGER NOT NULL, Version TEXT NOT NULL, CreatedAt TEXT NOT NULL, UpdatedAt TEXT NOT NULL)",
            "CREATE UNIQUE INDEX IF NOT EXISTS IX_Ratings_PackageId_InstallHash ON Ratings (PackageId, InstallHash)",
            "CREATE TABLE IF NOT EXISTS Feedback (Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT, PackageId TEXT NOT NULL, " +
                "Version TEXT NOT NULL, Kind TEXT NOT NULL, Message TEXT NOT NULL, Email TEXT NULL, ClientInfo TEXT NOT NULL, " +
                "LogExcerpt TEXT NULL, Country TEXT NOT NULL, InstallHash TEXT NOT NULL, CreatedAt TEXT NOT NULL, " +
                "Status TEXT NOT NULL, DoneAt TEXT NULL, DoneBy TEXT NULL)",
            "CREATE INDEX IF NOT EXISTS IX_Feedback_PackageId_CreatedAt ON Feedback (PackageId, CreatedAt)",
            "ALTER TABLE Feedback ADD COLUMN AiCategory TEXT NULL",
            "ALTER TABLE Feedback ADD COLUMN AiSeverity TEXT NULL",
            "ALTER TABLE Feedback ADD COLUMN AiLanguage TEXT NULL",
            "ALTER TABLE Feedback ADD COLUMN AiSummaryEn TEXT NULL",
            "ALTER TABLE Feedback ADD COLUMN AiSummaryDe TEXT NULL",
            "ALTER TABLE Feedback ADD COLUMN AiReply TEXT NULL",
            "ALTER TABLE Feedback ADD COLUMN AiDuplicateOf INTEGER NULL",
            "ALTER TABLE Feedback ADD COLUMN AiAt TEXT NULL",
            // Problem report queue (S1.1.0)
            "ALTER TABLE Feedback ADD COLUMN AssignedTo TEXT NULL",
            "ALTER TABLE Feedback ADD COLUMN UpdatedAt TEXT NULL",
            "ALTER TABLE Feedback ADD COLUMN AttachmentCount INTEGER NOT NULL DEFAULT 0",
            "CREATE INDEX IF NOT EXISTS IX_Feedback_Status ON Feedback (Status)",
            "CREATE TABLE IF NOT EXISTS FeedbackNotes (Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT, FeedbackId INTEGER NOT NULL, " +
                "At TEXT NOT NULL, Author TEXT NOT NULL, Kind TEXT NOT NULL, Text TEXT NOT NULL, SentTo TEXT NULL, ViaApi INTEGER NOT NULL DEFAULT 0)",
            "CREATE INDEX IF NOT EXISTS IX_FeedbackNotes_FeedbackId ON FeedbackNotes (FeedbackId)",
            "CREATE TABLE IF NOT EXISTS FeedbackAttachments (Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT, FeedbackId INTEGER NOT NULL, " +
                "FileName TEXT NOT NULL, ContentType TEXT NOT NULL, Size INTEGER NOT NULL, Sha256 TEXT NOT NULL, Data BLOB NULL, " +
                "CreatedAt TEXT NOT NULL, PurgedAt TEXT NULL)",
            "CREATE INDEX IF NOT EXISTS IX_FeedbackAttachments_FeedbackId ON FeedbackAttachments (FeedbackId)",
            "ALTER TABLE PackageVersions ADD COLUMN AiReviewJson TEXT NULL",
            "ALTER TABLE PackageVersions ADD COLUMN AiReviewAt TEXT NULL",
            "ALTER TABLE PackageVersions ADD COLUMN AiReviewModel TEXT NULL",
            "ALTER TABLE PackageVersions ADD COLUMN AiReviewLang TEXT NULL",
            "ALTER TABLE PackageVersions ADD COLUMN AiReviewTranslationsJson TEXT NULL",   // S1.11.0
            // Customer deliveries (S0.14.0)
            "ALTER TABLE Packages ADD COLUMN Visibility TEXT NOT NULL DEFAULT 'public'",
            "CREATE TABLE IF NOT EXISTS Customers (Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT, Name TEXT NOT NULL, " +
                "ContactName TEXT NULL, ContactEmail TEXT NULL, Language TEXT NOT NULL, Note TEXT NULL, Status TEXT NOT NULL, " +
                "OwnerId TEXT NOT NULL, CreatedAt TEXT NOT NULL, LastSeenAt TEXT NULL)",
            "CREATE TABLE IF NOT EXISTS CustomerCodes (Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT, CustomerId INTEGER NOT NULL, " +
                "DeliveryId INTEGER NULL, CodeHash TEXT NOT NULL, CodeProtected TEXT NOT NULL, Prefix TEXT NOT NULL, " +
                "CreatedAt TEXT NOT NULL, CreatedBy TEXT NOT NULL, ExpiresAt TEXT NULL, RevokedAt TEXT NULL, LastUsedAt TEXT NULL)",
            "CREATE UNIQUE INDEX IF NOT EXISTS IX_CustomerCodes_CodeHash ON CustomerCodes (CodeHash)",
            "ALTER TABLE CustomerCodes ADD COLUMN Manual INTEGER NOT NULL DEFAULT 0",   // S2.8.5: a code an admin chose (e.g. FINANCE)
            // limit a customer's catalog to its deliveries (S1.12.0); after CREATE TABLE Customers
            "ALTER TABLE Customers ADD COLUMN RestrictCatalog INTEGER NOT NULL DEFAULT 0",  // S1.12.0
            // S2.8.6: the customer's own catalog page (/finance) with logo
            "ALTER TABLE Customers ADD COLUMN PageSlug TEXT NULL",
            "ALTER TABLE Customers ADD COLUMN PageEnabled INTEGER NOT NULL DEFAULT 0",
            "ALTER TABLE Customers ADD COLUMN PageShowCode INTEGER NOT NULL DEFAULT 0",
            "ALTER TABLE Customers ADD COLUMN PageIntro TEXT NULL",
            "ALTER TABLE Customers ADD COLUMN LogoFile TEXT NULL",
            "ALTER TABLE Customers ADD COLUMN LogoUpdatedAt TEXT NULL",
            "ALTER TABLE Customers ADD COLUMN BannerFile TEXT NULL",        // S2.8.7: banner image of the customer page
            "ALTER TABLE Customers ADD COLUMN BannerUpdatedAt TEXT NULL",
            "CREATE UNIQUE INDEX IF NOT EXISTS IX_Customers_PageSlug ON Customers (PageSlug) WHERE PageSlug IS NOT NULL",
            "CREATE TABLE IF NOT EXISTS Deliveries (Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT, CustomerId INTEGER NOT NULL, " +
                "PackageId TEXT NOT NULL, BetaMode TEXT NOT NULL, BetaVersion TEXT NULL, LiveMode TEXT NOT NULL, LiveVersion TEXT NULL, " +
                "StartsAt TEXT NULL, EndsAt TEXT NULL, Status TEXT NOT NULL, CreatedBy TEXT NOT NULL, CreatedAt TEXT NOT NULL, " +
                "UpdatedAt TEXT NULL, LastSeenAt TEXT NULL)",
            "CREATE UNIQUE INDEX IF NOT EXISTS IX_Deliveries_CustomerId_PackageId ON Deliveries (CustomerId, PackageId)",
            // delivery templates (S1.13.0)
            "ALTER TABLE Deliveries ADD COLUMN TemplateId INTEGER NULL",
            "CREATE TABLE IF NOT EXISTS DeliveryTemplates (Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT, Name TEXT NOT NULL, Description TEXT NULL, " +
                "RestrictCatalog INTEGER NOT NULL DEFAULT 0, OwnerId TEXT NOT NULL, CreatedAt TEXT NOT NULL, UpdatedAt TEXT NULL)",
            "CREATE TABLE IF NOT EXISTS DeliveryTemplateItems (Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT, TemplateId INTEGER NOT NULL, " +
                "PackageId TEXT NOT NULL, Version TEXT NULL)",
            "CREATE UNIQUE INDEX IF NOT EXISTS IX_DeliveryTemplateItems_TemplateId_PackageId ON DeliveryTemplateItems (TemplateId, PackageId)",
            "CREATE TABLE IF NOT EXISTS CustomerTemplates (Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT, CustomerId INTEGER NOT NULL, " +
                "TemplateId INTEGER NOT NULL, AssignedBy TEXT NOT NULL, AssignedAt TEXT NOT NULL)",
            "CREATE UNIQUE INDEX IF NOT EXISTS IX_CustomerTemplates_CustomerId_TemplateId ON CustomerTemplates (CustomerId, TemplateId)",
            // installations per delivery (S1.4.2)
            "ALTER TABLE Deliveries ADD COLUMN MaxInstalls INTEGER NULL",
            "CREATE TABLE IF NOT EXISTS DeliverySeats (Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT, DeliveryId INTEGER NOT NULL, " +
                "InstallHash TEXT NOT NULL, Version TEXT NOT NULL, FirstAt TEXT NOT NULL, LastSeenAt TEXT NOT NULL, ReleasedAt TEXT NULL, ReleasedBy TEXT NULL)",
            "CREATE INDEX IF NOT EXISTS IX_DeliverySeats_DeliveryId_InstallHash ON DeliverySeats (DeliveryId, InstallHash)",
            // one active seat per installation and delivery (S1.4.3)
            "CREATE UNIQUE INDEX IF NOT EXISTS UX_DeliverySeats_Active ON DeliverySeats (DeliveryId, InstallHash) WHERE ReleasedAt IS NULL",
            // personal test codes of developers (S1.6.0)
            "CREATE TABLE IF NOT EXISTS TestCodes (Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT, UserId TEXT NOT NULL, CodeHash TEXT NOT NULL, " +
                "CodeProtected TEXT NOT NULL, Prefix TEXT NOT NULL, CreatedAt TEXT NOT NULL, RevokedAt TEXT NULL, LastUsedAt TEXT NULL)",
            "CREATE UNIQUE INDEX IF NOT EXISTS IX_TestCodes_CodeHash ON TestCodes (CodeHash)",
            "CREATE INDEX IF NOT EXISTS IX_TestCodes_UserId ON TestCodes (UserId)",
            // release lines of Power PDF for the update hints (S1.8.0)
            "CREATE TABLE IF NOT EXISTS PowerPdfLines (Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT, Key TEXT NOT NULL, Title TEXT NOT NULL, " +
                "WatchUrl TEXT NOT NULL, Pattern TEXT NOT NULL, Status TEXT NOT NULL, SupportEnd TEXT NULL, OfferMajorHint INTEGER NOT NULL DEFAULT 0, " +
                "LatestVersion TEXT NULL, LatestReadmeUrl TEXT NULL, LatestTitle TEXT NULL, LatestBuildDate TEXT NULL, DetectedAt TEXT NULL, " +
                "LastCheckAt TEXT NULL, LastCheckResult TEXT NULL, SummaryJson TEXT NULL, SummaryDraftJson TEXT NULL, CreatedAt TEXT NOT NULL)",
            "CREATE UNIQUE INDEX IF NOT EXISTS IX_PowerPdfLines_Key ON PowerPdfLines (Key)",
            // Power PDF 2026.4 brings its own Update Manager: no store hint for such lines (S1.9.0)
            "ALTER TABLE PowerPdfLines ADD COLUMN OwnUpdateManager INTEGER NOT NULL DEFAULT 0",
            // existing-customer evaluation (S1.10.0)
            "CREATE TABLE IF NOT EXISTS ClientInstalls (Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT, InstallHash TEXT NOT NULL, Domain TEXT NOT NULL, " +
                "LicenseMode TEXT NOT NULL, HostVersion TEXT NOT NULL, ClientVersion TEXT NOT NULL, AddonsJson TEXT NOT NULL, FirstSeen TEXT NOT NULL, LastSeen TEXT NOT NULL)",
            "CREATE UNIQUE INDEX IF NOT EXISTS IX_ClientInstalls_InstallHash ON ClientInstalls (InstallHash)",
            "CREATE INDEX IF NOT EXISTS IX_ClientInstalls_Domain ON ClientInstalls (Domain)",
            "CREATE TABLE IF NOT EXISTS CustomerDomains (Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT, Domain TEXT NOT NULL, CompanyName TEXT NOT NULL, " +
                "Source TEXT NOT NULL, CreatedAt TEXT NOT NULL, ResolvedAt TEXT NULL, ChangedBy TEXT NULL, Attempts INTEGER NOT NULL DEFAULT 0)",
            "CREATE UNIQUE INDEX IF NOT EXISTS IX_CustomerDomains_Domain ON CustomerDomains (Domain)",
            // approval for beta or live (S1.6.0): a beta version nobody reviewed waits for review now;
            // reviewed beta versions stay approved for beta (idempotent: new uploads land in Submitted)
            "UPDATE PackageVersions SET Status = 0 WHERE Status = 1 AND ReviewedAt IS NULL AND PackageId <> 'com.tungsten.pluginstore' " +
                "AND NOT EXISTS (SELECT 1 FROM AppSettings WHERE \"Key\" = 'Migration.S160')",
            // S1.13.1: from now on the migration above is done
            "INSERT INTO AppSettings (\"Key\", \"Value\") SELECT 'Migration.S160', 'done' WHERE NOT EXISTS (SELECT 1 FROM AppSettings WHERE \"Key\" = 'Migration.S160')"
        }.Concat(FederationSchema.Statements).Concat(GitScanSchema.Statements))
        {
            // Only what is missing runs (S0.18.1): on the network share every statement
            // costs a round trip and every write a lock and a journal file, and a failing
            // ALTER would show as an error in the log. Usually nothing runs at all.
            var add = System.Text.RegularExpressions.Regex.Match(sql, @"^ALTER TABLE (\w+) ADD COLUMN (\w+) ");
            if (add.Success && schema.Columns.Contains(add.Groups[1].Value + "." + add.Groups[2].Value)) continue;
            var create = System.Text.RegularExpressions.Regex.Match(sql, @"^CREATE (?:UNIQUE )?(?:TABLE|INDEX) IF NOT EXISTS (\w+)");
            if (create.Success && schema.Objects.Contains(create.Groups[1].Value)) continue;
            var update = System.Text.RegularExpressions.Regex.Match(sql, @"^UPDATE (\w+) SET .*? WHERE (.*)$", System.Text.RegularExpressions.RegexOptions.Singleline);
            if (update.Success && !Any(db, $"SELECT EXISTS(SELECT 1 FROM {update.Groups[1].Value} WHERE {update.Groups[2].Value})")) continue;
            try { db.Database.ExecuteSqlRaw(sql); }
            catch (Microsoft.Data.Sqlite.SqliteException) { /* column/table already there */ }
        }

        // S2.0.2: small columns of PackageVersions before the large reports (once; see VersionTableLayout)
        VersionTableLayout.Ensure(db, log);

        // S2.8.11: "Send to" is no longer part of the store
        DropSendTo(db, schema, log);

        await CategoryService.SeedAsync(db, services.GetRequiredService<IStringLocalizer<SharedResource>>());

        var roles = services.GetRequiredService<RoleManager<IdentityRole>>();
        foreach (var role in Roles)
            if (!await roles.RoleExistsAsync(role))
                await roles.CreateAsync(new IdentityRole(role));
    }

    private sealed record Schema(HashSet<string> Objects, HashSet<string> Columns);

    /// <summary>The tables of the former "Send to" feature (S1.17.0 to S2.8.10).</summary>
    internal static readonly string[] SendToTables =
    {
        "SendToEnvelopes", "SendToTransfers", "SendToQuicks", "SendToLists", "SendToReports",
        "SendToBlocks", "SendToContacts", "SendToInvitations", "SendToDevices", "SendToUsers",
    };

    /// <summary>
    /// S2.8.11: drops the tables and settings of the former "Send to" feature once (also after a restore of an older
    /// backup). Runs only while one of the tables still exists; the waiting documents in the blob container of the
    /// feature are not touched here (that storage account is removed in Azure).
    /// </summary>
    internal static void DropSendTo(AppDbContext db, ILogger log) => DropSendTo(db, ReadSchema(db), log);

    private static void DropSendTo(AppDbContext db, Schema schema, ILogger log)
    {
        var present = SendToTables.Where(schema.Objects.Contains).ToList();
        if (present.Count == 0) return;
        using var tx = db.Database.BeginTransaction();
        foreach (var t in present) db.Database.ExecuteSqlRaw($"DROP TABLE IF EXISTS \"{t}\"");   // names from the fixed list above
        db.Database.ExecuteSqlRaw("DELETE FROM AppSettings WHERE \"Key\" LIKE 'SendTo.%'");
        tx.Commit();
        log.LogInformation("Startup: removed the former Send to data ({Count} tables)", present.Count);
    }

    /// <summary>All tables, indexes and "Table.Column" names in one query.</summary>
    private static Schema ReadSchema(AppDbContext db)
    {
        var objects = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var conn = db.Database.GetDbConnection();
        if (conn.State != System.Data.ConnectionState.Open) conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT m.name, m.type, p.name FROM sqlite_master m " +
                          "LEFT JOIN pragma_table_info(m.name) p ON m.type = 'table' WHERE m.type IN ('table', 'index')";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            objects.Add(r.GetString(0));
            if (!r.IsDBNull(2)) columns.Add(r.GetString(0) + "." + r.GetString(2));
        }
        return new Schema(objects, columns);
    }

    private static bool Any(AppDbContext db, string sql)
    {
        try
        {
            var conn = db.Database.GetDbConnection();
            if (conn.State != System.Data.ConnectionState.Open) conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = sql;
            return Convert.ToInt64(cmd.ExecuteScalar()) != 0;
        }
        catch (Microsoft.Data.Sqlite.SqliteException) { return true; }   // unsure: let the statement decide
    }
}
