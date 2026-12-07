using System.Security.Claims;
using System.Text.Json;
using AddonStore.Web.Data;
using AddonStore.Web.Services;
using AddonStore.Web.Validation;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace AddonStore.Web.Api;

public static class ApiEndpoints
{
    public static void MapApi(this IEndpointRouteBuilder app)
    {
        // The installer for end users: the MSI inside the newest client package.
        // Stable URL, linked from the landing page; no account needed.
        // Web app manifest for bookmarks, desktop shortcuts and "install as app":
        // Power PDF's own application icon, brand colours, localized name.
        app.MapGet("/site.webmanifest", (Microsoft.Extensions.Localization.IStringLocalizer<SharedResource> L) =>
            Results.Json(new
            {
                name = L["Add-on Store for Tungsten Power PDF"].Value,
                short_name = "Add-on Store",
                description = L["Add-ons for Tungsten Power PDF: discover them here and install them directly in Power PDF."].Value,
                lang = System.Globalization.CultureInfo.CurrentUICulture.Name,
                start_url = "/",
                scope = "/",
                display = "standalone",
                background_color = "#FFFFFF",
                theme_color = "#FFFFFF",
                icons = new object[]
                {
                    new { src = "/img/icon-192.png", sizes = "192x192", type = "image/png", purpose = "any" },
                    new { src = "/img/icon-256.png", sizes = "256x256", type = "image/png", purpose = "any" },
                    new { src = "/img/icon-512.png", sizes = "512x512", type = "image/png", purpose = "any" }
                }
            }, contentType: "application/manifest+json"));

        // Install click on a shared add-on page (/a/{slug}); counted per ref, see ShareService.
        app.MapPost("/a/{slug}/click", async (string slug, string? what, HttpContext ctx, AppDbContext db, ShareService share) =>
        {
            if (what != "install") return Results.NoContent();
            var ids = (await db.PackageVersions.Where(v => v.Status == VersionStatus.Live || v.Status == VersionStatus.Beta)
                .Where(v => db.Packages.Any(p => p.Id == v.PackageId && p.Visibility != "private"))
                .Select(v => v.PackageId).Distinct().ToListAsync()).Where(i => i != SubmissionService.ClientPackageId).ToList();
            var id = ShareService.Resolve(slug, ids);
            if (id is not null) await share.CountAsync(id, ctx.Request.Query["ref"].ToString(), "install");
            return Results.NoContent();
        });

        app.MapGet("/download/pluginstore.msi", async (AppDbContext db, SubmissionService svc, UsageService usage, ShareService share, HttpContext ctx) =>
        {
            var versions = await db.PackageVersions
                .Where(v => v.PackageId == SubmissionService.ClientPackageId &&
                            (v.Status == VersionStatus.Live || v.Status == VersionStatus.Beta))
                .AsNoTracking().Select(PackageVersion.Light)   // S2.8.10: without the review columns (were 1.5 s per download)
                .ToListAsync();
            var cmp = new SemVerComparer();
            var pick = versions.Where(v => v.Status == VersionStatus.Live).OrderByDescending(v => v.Version, cmp).FirstOrDefault()
                       ?? versions.OrderByDescending(v => v.Version, cmp).FirstOrDefault();
            if (pick is null) return Results.NotFound();

            var path = Path.Combine(svc.StorageRoot, pick.FilePath);
            if (!File.Exists(path)) return Results.NotFound();

            // extracted once per package version into a disk cache, then streamed (no 100 MB buffers per request)
            var cacheDir = Path.Combine(Path.GetTempPath(), "addonstore-msi");
            Directory.CreateDirectory(cacheDir);
            var cached = Path.Combine(cacheDir, pick.Sha256[..32] + ".msi");
            if (!File.Exists(cached))
            {
                using var zip = System.IO.Compression.ZipFile.OpenRead(path);
                var msi = zip.Entries.FirstOrDefault(e =>
                    e.FullName.StartsWith("installer/", StringComparison.OrdinalIgnoreCase) &&
                    e.FullName.EndsWith(".msi", StringComparison.OrdinalIgnoreCase));
                if (msi is null || msi.Length > 100 * 1024 * 1024) return Results.NotFound();
                var part = cached + "." + Guid.NewGuid().ToString("N") + ".part";
                await using (var es = msi.Open())
                await using (var fs = File.Create(part))
                    await es.CopyToAsync(fs);
                try { File.Move(part, cached, overwrite: true); } catch (IOException) { TryDelete(part); }
            }
            usage.CountDownload(pick.Id);   // S2.0.4: buffered
            await usage.CountAsync(ctx, "msi", pick.PackageId, pick.Version);
            // Client installer fetched from a shared add-on page: attribute it to that add-on and ref.
            var fromPkg = ctx.Request.Query["pkg"].ToString();
            if (fromPkg.Length > 0 && await db.Packages.AnyAsync(p => p.Id == fromPkg))
                await share.CountAsync(fromPkg, ctx.Request.Query["ref"].ToString(), "client");
            // S2.8.8: from a customer page with its code of its own: "AddonStore-Code-FINANCE.msi"; the store client (C2.4.0)
            // reads the code from the name once and fills it in. Only the format is checked: no answer tells whether a code exists.
            return Results.File(cached, "application/x-msi", CustomerPageService.InstallerName(ctx.Request.Query["code"].ToString(), pick.Version));
        });

        // llms.txt (llmstxt.org): entry point for any language model or AI assistant.
        app.MapGet("/llms.txt", (HttpContext ctx, AppVersion ver) => MarkdownText(ctx, AgentGuide.LlmsTxt(Base(ctx), ver.Value)));

        // The agent guide as a plain HTML page (S1.0.4): the web readers of some
        // assistants (ChatGPT, Gemini) refuse text/markdown but read any web page.
        // short excerpts as web pages too (S1.0.8)
        app.MapGet("/agent-guide/checklist", (HttpContext ctx, AppVersion ver) =>
            Results.Content(GuideHtml("Pre-flight checklist - Add-on Store for Tungsten Power PDF", AgentGuide.Checklist(Base(ctx), ver.Value)), "text/html; charset=utf-8"));
        app.MapGet("/agent-guide/manual-upload", (HttpContext ctx, AppVersion ver) =>
            Results.Content(GuideHtml("Manual upload package - Add-on Store for Tungsten Power PDF", AgentGuide.ManualUpload(Base(ctx), ver.Value)), "text/html; charset=utf-8"));

        app.MapGet("/agent-guide", (HttpContext ctx, AppVersion ver) =>
        {
            var md = AgentGuide.Markdown(Base(ctx), ver.Value);
            var html = "<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">" +
                       "<title>Agent guide - Add-on Store for Tungsten Power PDF</title>" +
                       "<meta name=\"description\" content=\"How an AI assistant publishes, updates and maintains Power PDF add-ons through the Add-on Store API.\"></head>" +
                       "<style>@font-face{font-family:\"Red Hat Display\";font-weight:400;src:url(\"/fonts/RedHatDisplay-Regular.ttf\") format(\"truetype\")}</style>" + "<body style=\"font-family:'Red Hat Display',Arial,sans-serif;max-width:980px;margin:24px auto;padding:0 16px;color:#002854\">" +
                       "<p>Machine-readable versions: <a href=\"/api/agent-guide\">/api/agent-guide</a> (Markdown), " +
                       "<a href=\"/api/openapi.json\">/api/openapi.json</a>, <a href=\"/llms.txt\">/llms.txt</a>.</p>" +
                       "<pre style=\"white-space:pre-wrap;word-wrap:break-word;font:14px/1.5 Consolas,monospace\">" +
                       System.Net.WebUtility.HtmlEncode(md) + "</pre></body></html>";
            return Results.Content(html, "text/html; charset=utf-8");
        });

        // robots.txt: public pages and every documentation entry point may be read by anyone.
        app.MapGet("/robots.txt", () => Results.Text(
            """
            User-agent: *
            Allow: /
            Allow: /llms.txt
            Allow: /agent-guide
            Allow: /api/agent-guide
            Allow: /api/openapi.json
            Disallow: /Admin/
            Disallow: /Account/
            Disallow: /api/packages/*/manual
            Disallow: /Dashboard
            Disallow: /Profile
            Disallow: /Customer
            Disallow: /Customers
            """, "text/plain; charset=utf-8"));

        var api = app.MapGroup("/api");

        api.MapGet("/", (AppVersion ver, HttpContext ctx) => Results.Json(new
        {
            ok = true,
            data = new
            {
                name = "Add-on Store for Tungsten Power PDF",
                version = ver.Value,
                docs = Base(ctx) + "/api/agent-guide",
                endpoints = new[]
                {
                    "GET  /api/agent-guide            full instructions for developers and AI agents (markdown)",
                    "GET  /api/schema/manifest        JSON schema of manifest.json",
                    "GET  /api/openapi.json           OpenAPI 3.1 description of this API (ChatGPT actions, Gemini function calling, tools)",
                    "GET  /api/agents-md              AGENTS.md for coding assistants (Codex, Copilot, Cursor, Gemini CLI)",
                    "GET  /api/skill                  Claude Code skill (SKILL.md) for this store",
                    "GET  /llms.txt                   short index of this site for language models",
                    "GET  /api/me                     verify your token, see your packages (auth)",
                    "GET  /api/client/access          may this store client be used with its Power PDF license (header X-License-Mode)",
                    "POST /api/client/inventory       store client: daily state for the existing-customer evaluation (if switched on)",
                    "GET  /api/powerpdf/update?version=2025.3.8.0.26414&lang=de   newer Power PDF update of that release line (if switched on)",
                    "GET|POST|DELETE /api/me/test-code your personal test code for the store window (auth)",
                    "GET  /api/catalog?channel=beta   released packages; beta channel includes versions approved for beta",
                    "GET  /api/packages/{id}          status and history of one package",
                    "POST /api/packages/validate      dry-run: full validation, nothing stored (auth)",
                    "POST /api/packages               submit a package (auth)",
                    "GET  /api/categories             catalog categories (slug, names, usage, limit)",
                    "PATCH  /api/packages/{id}  change the catalog entry: name, description, author, contactEmail, category, visibility (owner/admin, auth)",
                    "PUT  /api/packages/{id}/{version}/source  upload the source code ZIP of a version (owner/admin, auth)",
                    "GET  /api/packages/{id}/{version}/source  download the source code (admins only)",
                    "GET  /api/packages/{id}/source/latest  source code of the newest version that has one (admins only; header X-Source-Version)",
                    "GET  /api/packages/{id}/screenshots  screenshot list with captions (?lang=, ?format=tsv); /screenshots/{n} the image",
                    "POST /api/packages/{id}/rating  {installId, stars 1-5, version} from the store client (anonymous)",
                    "POST /api/packages/{id}/feedback  {installId, kind problem|comment, message, email?, version, log?, attachments?[{name,contentType,data base64}]} from the store client",
                    "GET  /api/packages/{id}/feedback  ratings and feedback of your package (owner/admin, ?status=)",
                    "PATCH /api/packages/{id}/feedback/{fid}  {status: open|in_progress|waiting|done|declined} (owner/admin)",
                    "GET  /api/feedback               problem report queue: your add-ons, admins all (?status=active|closed|all|<status>, package, kind, assignee, q, limit, offset)",
                    "GET  /api/feedback/{id}          one report with log, attachments, notes and AI assessment",
                    "GET  /api/feedback/{id}/attachments/{aid}  download an attachment",
                    "PATCH /api/feedback/{id}         {status?, assignedTo?} change status or assignment",
                    "POST /api/feedback/{id}/notes    {text, reply?: true mails the reporter} internal note or reply",
                    "GET  /api/insights               developer dashboard: downloads, versions, Power PDF versions, ratings, reports (?days=, package)",
                    "GET  /api/packages/{id}/{version}/dossier  audit dossier: hashes, signature, compliance, checks with the rules in force, source, AI aid, review with conditions, blocks, audit trail (owner/admin/reviewer)",
                    "GET  /api/features               which optional AI features are switched on",
                    "GET  /api/search?q=&lang=&channel=  find add-ons by need (AI ranking with reasons when enabled, else word search; ?format=tsv)",
                    "GET  /api/signing-key              public key of the catalog signatures (ECDSA P-256)",
                    "GET  /api/admin/uat                UAT environments: mode, paired UATs, pairing codes (admins; see agent guide)",
                    "POST /api/federation/pair          a UAT pairs with a one-time code (404 while no UAT is added)",
                    "GET|POST /api/packages/{id}/{version}/ai-review  read or create the AI review aid (reviewers/admins)",
                    "GET|POST /api/customers          customer deliveries: list or create customers (auth)",
                    "GET|PATCH /api/customers/{cid}   one customer with codes and deliveries (creator/admin; reviewers read); DELETE removes it with its codes and deliveries",
                    "POST /api/customers/{cid}/codes  new code for the customer or one delivery {deliveryId?, transitionDays?}; DELETE .../codes/{codeId} revokes",
                    "POST /api/customers/{cid}/deliveries  deliver an add-on {packageId, beta{mode,version}, live{mode,version}, startsAt?, endsAt?, ownCode?}",
                    "PATCH /api/deliveries/{did}       change stages, dates or status; POST /api/deliveries/{did}/promote = beta version goes live",
                    "GET|POST /api/templates          delivery templates: list or create {name, description?, restrictCatalog?, items[{packageId, version?}]}",
                    "PATCH|DELETE /api/templates/{tid}  change (items replaces the list; every customer with it follows) or delete a template",
                    "POST /api/customers/{cid}/templates  assign a template {templateId}; DELETE .../templates/{tid} removes it",
                    "DELETE /api/packages/{id}/{version}  withdraw your own beta version (auth)",
                    "GET  /api/packages/{id}/{version}/download",
                    "GET  /api/customer-code          check the customer code in the X-Customer-Code header (valid, customer, add-ons and their ids)",
                    "GET  /api/packages/{id}/icon[?v=version]  catalog icon (PNG), of the given or the newest released version",
                    "GET  /api/devkit                 SDK documentation and developer kit files",
                    "GET  /api/sdk/pluginstore_bin.h  loader header for the add-on's own DLLs in bin/ (MIT)",
                    "GET  /api/sdk/aiservices.h       interface of the AI Plug-in: shared AI connection for your add-on (MIT; guide section 'Using the AI Plug-in from your add-on')",
                    "GET  /api/sdk/aiservices_client.h  helper class AISClient for the AI Plug-in (MIT)",
                    "GET  /api/agent-guide/checklist  every hard rule on one short page (HTML: /agent-guide/checklist)",
                    "GET  /api/rules                  every rule grouped by area, with the store's own rules (house rules, stricter warnings)",
                    "GET  /api/agent-guide/manual-upload  package format, step-by-step creation and the one-file manual upload",
                    "GET  /api/blocked                security blocks: sha256(package id), version or *, reason (format=tsv for the client)",
                    "POST|DELETE /api/packages/{id}/{version}/block  block a version for a security reason {reason} (admins)",
                    "POST|DELETE /api/packages/{id}/block  block the whole add-on {reason} (admins)",
                    "GET  /api/suspended              add-ons out of service (S2.8.0): sha256(package id), level paused|disabled, reason (format=tsv for the client)",
                    "POST|DELETE /api/packages/{id}/suspend  take out of service {level, reason, reviewAt?, notifyCustomers?} (admins, emergency users) / back into service (admins)",
                    "POST /api/packages/{id}/rollback  back to the last good version: newest live version withdrawn, the earlier one live (admins)",
                    "POST /api/git/webhook            webhook of the linked git server (signature X-Hub-Signature-256; set up under Git & Veracode)",
                    "GET  /api/tools/make-ppak.ps1    offline packer: .ppak and the upload package (.ppak + source ZIP) for a manual upload on the website"
                }
            }
        }));

        // S2.4.0: also the operating mode ("production" or "beta"); a database hiccup never fails the health check
        api.MapGet("/ping", async (AppVersion ver, SettingsService settings, IConfiguration config) =>
        {
            var serverMode = Services.ServerMode.Production;
            try { serverMode = await Services.ServerMode.GetAsync(settings, config); } catch (Exception) { }
            return Results.Json(new { ok = true, data = new { name = "pluginstore-powerpdf", version = ver.Value, serverMode } });
        });

        // "?download=1" saves it as a file, for assistants without network access (S1.0.7)
        api.MapGet("/agent-guide", (HttpContext ctx, AppVersion ver) => ctx.Request.Query.ContainsKey("download")
            ? Results.File(System.Text.Encoding.UTF8.GetBytes(AgentGuide.Markdown(Base(ctx), ver.Value).Replace("\r\n", "\n")), "text/markdown; charset=utf-8", "AGENT-GUIDE.md")
            : MarkdownText(ctx, AgentGuide.Markdown(Base(ctx), ver.Value)));

        api.MapGet("/agent-guide/checklist", (HttpContext ctx, AppVersion ver) => MarkdownText(ctx, AgentGuide.Checklist(Base(ctx), ver.Value)));
        api.MapGet("/agent-guide/manual-upload", (HttpContext ctx, AppVersion ver) => MarkdownText(ctx, AgentGuide.ManualUpload(Base(ctx), ver.Value)));

        api.MapGet("/schema/manifest", () => Results.Text(AgentGuide.ManifestSchema, "application/json"));

        // Every rule grouped by area, with the store's own rules (S1.0.9).
        api.MapGet("/rules", () =>
        {
            var house = AddonStore.Web.Validation.RuleCatalog.House;
            var rules = AddonStore.Web.Validation.RuleCatalog.Rules;
            return Results.Json(new
            {
                ok = true,
                data = new
                {
                    areas = AddonStore.Web.Validation.RuleCatalog.Areas.Select(a => new
                    {
                        name = a,
                        rules = rules.Where(r => r.Area == a).Select(r => new
                        {
                            code = r.Code,
                            severity = r.Severity == "warning" && house.Escalated.Contains(r.Code) ? "error" : r.Severity,
                            kind = r.Api ? "api" : "package",
                            stricterHere = house.Escalated.Contains(r.Code),
                            description = r.Description
                        }),
                        houseRules = house.Rules.Where(h => h.Area == a).Select(h => new { id = h.Id, title = h.Title, text = h.Text, kind = h.Kind })
                    }),
                    escalated = house.Escalated,
                    // the numbered mandatory conditions (S1.0.10), in the store's wording
                    conditions = new
                    {
                        import = AddonStore.Web.Validation.RuleCatalog.ImportConditions().Select(c => new
                            { id = c.Id, group = c.Group, groupTitle = c.GroupTitle, text = c.Text, codes = c.Codes, online = c.Online, edited = c.Edited }),
                        approval = AddonStore.Web.Validation.RuleCatalog.ApprovalConditions().Select(c => new
                            { id = c.Id, text = c.Text, edited = c.Edited, addedByStore = c.HouseRuleId is not null })
                    },
                    counts = new
                    {
                        rules = rules.Count,
                        errors = rules.Count(r => !r.Api && (r.Severity == "error" || house.Escalated.Contains(r.Code))),
                        warnings = rules.Count(r => !r.Api && r.Severity == "warning" && !house.Escalated.Contains(r.Code)),
                        info = rules.Count(r => !r.Api && r.Severity == "info"),
                        api = rules.Count(r => r.Api),
                        houseRules = house.Rules.Count
                    }
                }
            });
        });

        // Vendor-neutral entry points (S0.13.0): OpenAPI for tools and function calling, AGENTS.md for coding assistants.
        api.MapGet("/openapi.json", (HttpContext ctx, AppVersion ver) =>
            Results.Text(OpenApiDoc.Json(Base(ctx), ver.Value), "application/json; charset=utf-8"));

        // Shown inline (readable by web readers); "?download=1" saves it as a file.
        api.MapGet("/agents-md", (HttpContext ctx) => ctx.Request.Query.ContainsKey("download")
            ? Results.File(System.Text.Encoding.UTF8.GetBytes(AgentGuide.AgentsMarkdown(Base(ctx)).Replace("\r\n", "\n")), "text/markdown; charset=utf-8", "AGENTS.md")
            : MarkdownText(ctx, AgentGuide.AgentsMarkdown(Base(ctx))));

        api.MapGet("/skill", (HttpContext ctx) => ctx.Request.Query.ContainsKey("download")
            ? Results.File(System.Text.Encoding.UTF8.GetBytes(AgentGuide.SkillMarkdown(Base(ctx)).Replace("\r\n", "\n")), "text/markdown; charset=utf-8", "SKILL.md")
            : MarkdownText(ctx, AgentGuide.SkillMarkdown(Base(ctx))));

        // Offline packer (S1.0.7): builds the .ppak and the upload package (.ppak + source ZIP).
        // Shown inline as text for web readers; "?download=1" saves it as a file.
        api.MapGet("/tools/make-ppak.ps1", (HttpContext ctx) => ctx.Request.Query.ContainsKey("download")
            ? Results.File(System.Text.Encoding.ASCII.GetBytes(PackTool.Script.Replace("\r\n", "\n").Replace("\n", "\r\n")),
                           "text/plain; charset=us-ascii", PackTool.FileName)
            : Results.Text(PackTool.Script.Replace("\r\n", "\n"), "text/plain; charset=utf-8"));

        api.MapGet("/me", async (HttpContext ctx, AppDbContext db, UserManager<AppUser> users) =>
        {
            var user = await RequireUserAsync(ctx, users);
            if (user is null) return Unauthorized();
            var roles = await users.GetRolesAsync(user);
            var packages = await db.Packages.Where(p => p.OwnerId == user.Id)
                .Select(p => new
                {
                    id = p.Id,
                    versions = p.Versions.OrderByDescending(v => v.SubmittedAt)
                        .Select(v => new { v.Version, status = v.Status.ToString().ToLowerInvariant(), v.SubmittedAt, v.Downloads })
                }).ToListAsync();
            return Results.Json(new
            {
                ok = true,
                data = new
                {
                    user = user.DisplayName,
                    email = user.Email,
                    roles,
                    token = ctx.User.FindFirstValue("token_name"),
                    packages
                }
            });
        }).RequireAuthorization("ApiOrCookie");

        // Personal test code (S1.6.0): the developer's own versions that wait for review, in the store window.
        api.MapGet("/me/test-code", async (HttpContext ctx, UserManager<AppUser> users, CustomerService customers) =>
        {
            var user = await RequireUserAsync(ctx, users);
            if (user is null) return Unauthorized();
            var code = await customers.TestCodeOfAsync(user.Id);
            return Results.Json(new { ok = true, data = new { code, hint = code is null
                ? "No test code yet: POST /api/me/test-code creates one."
                : "Enter it in the Power PDF store window with \"Customer code\". It shows the newest version of each of your add-ons, also one that waits for review. Treat it like a password." } });
        }).RequireAuthorization("BearerOnly");
        api.MapPost("/me/test-code", async (HttpContext ctx, UserManager<AppUser> users, CustomerService customers) =>
        {
            var user = await RequireUserAsync(ctx, users);
            if (user is null) return Unauthorized();
            var code = await customers.NewTestCodeAsync(user);
            return Results.Json(new { ok = true, data = new { code, hint = "The previous test code stopped working. Enter this one in the Power PDF store window with \"Customer code\"." } }, statusCode: 201);
        }).RequireAuthorization("BearerOnly");
        api.MapDelete("/me/test-code", async (HttpContext ctx, UserManager<AppUser> users, CustomerService customers) =>
        {
            var user = await RequireUserAsync(ctx, users);
            if (user is null) return Unauthorized();
            return Results.Json(new { ok = true, data = new { deleted = await customers.RevokeTestCodeAsync(user) } });
        }).RequireAuthorization("BearerOnly");

        // Public key the catalog signatures can be checked with (clients pin it).
        api.MapGet("/signing-key", async (PackageSigning signing) =>
        {
            await signing.EnsureLoadedAsync();
            return Results.Json(new { ok = true, data = new {
                keyId = signing.KeyId, algorithm = PackageSigning.Algorithm, publicKeyPem = signing.PublicKeyPem,
                publicKeyRaw = signing.PublicKeyRaw,
                message = PackageSigning.MessagePrefix + "\\n{id}\\n{version}\\n{sha256 lowercase hex}\\n{zxtName}",
                available = signing.Problem is null,
                signatureFormat = "keyId:base64(r||s), IEEE P1363, in the catalog (TSV column 21, JSON field signature)" } });
        });

        api.MapGet("/catalog", async (AppDbContext db, HttpContext ctx, UsageService usage, CustomerService customers,
                                      PackageSigning signing, SeatService seatsSvc, SettingsService settings, IConfiguration config,
                                      string? channel, string? format, string? lang) =>
        {
            var beta = string.Equals(channel, "beta", StringComparison.OrdinalIgnoreCase);
            await signing.EnsureLoadedAsync();
            // allowed license modes (S1.7.0): otherwise only the store client itself, so it can still update
            var storeAllowed = await StoreAccess.AllowedAsync(ctx, settings);
            // Customer codes in the X-Customer-Code header unlock delivered add-ons (S0.14.0).
            var grants = storeAllowed ? await customers.GrantsAsync(ctx) : new();
            if (grants.Count > 0) await seatsSvc.TouchAsync(ctx, grants.Select(g => g.Delivery));   // installations still in use (S1.4.2)

            // TSV variant for native clients (the Power PDF ribbon add-on): one
            // line per package, text fields with tabs/newlines flattened.
            if (string.Equals(format, "tsv", StringComparison.OrdinalIgnoreCase))
            {
                var culture = (lang ?? "en").Trim();
                culture = MapHostLang(culture);
                // Store window opened (or refreshed) in a client: basis of the
                // "clients in use" report; anonymous, see UsageService.
                await usage.CountAsync(ctx, "catalog", lang: culture);
                var binOk = Services.CatalogUi.ClientSupportsBin(ctx);   // S1.4.0
                var items = await Services.CatalogUi.GetAsync(db, culture, beta, binOk);
                if (!storeAllowed) items.RemoveAll(i => i.Id != SubmissionService.ClientPackageId);
                // S1.17.3: setup refuses Power PDF with a serial number (C1.9.6); offering the update there made clients
                // up to 1.9.5 ask for it at every start and fail every time
                var caller = Services.UsageService.Classify(ctx);
                if (StoreAccess.ModeOf(ctx) == "serial" && caller.Source == "client")
                    items.RemoveAll(i => i.Id == SubmissionService.ClientPackageId && new Validation.SemVerComparer().Compare(i.Version, "1.9.6") >= 0);
                // S2.8.14: nor to a Power PDF older than the new client needs: its setup would refuse it at every attempt
                if (caller.Source == "client")
                    items.RemoveAll(i => i.Id == SubmissionService.ClientPackageId && Services.ClientOffer.HostTooOld(caller.HostVersion, i.MinHost));
                var tests = storeAllowed ? await customers.TestGrantsAsync(ctx) : new();   // the developer's test code (S1.6.0)
                // a customer whose catalog is limited to its deliveries (S1.12.0): only the store client stays public
                if (storeAllowed && await customers.IsRestrictedAsync(ctx)) items.RemoveAll(i => i.Id != SubmissionService.ClientPackageId);
                if (grants.Count > 0 || tests.Count > 0)
                {
                    var cctx = await Services.CatalogUi.Context.LoadAsync(db);
                    var deliveredIds = new HashSet<string>();
                    var suspendedIds = await Services.GitScan.SuspensionService.IdsAsync(db);   // S2.8.0
                    foreach (var g in grants)
                    {
                        var (v, ch) = CustomerService.Pick(g, beta);
                        if (v is null || suspendedIds.Contains(v.PackageId) || (!binOk && Services.CatalogUi.HasBin(v)) || !deliveredIds.Add(v.PackageId)) continue;
                        items.RemoveAll(i => i.Id == v.PackageId);   // a delivery overrides the public entry
                        items.Add(Services.CatalogUi.Item(cctx, v, ch, culture, g.Customer.Name));
                    }
                    // the developer's newest version of each own add-on overrides public entries and deliveries
                    foreach (var t in tests)
                    {
                        if (!binOk && Services.CatalogUi.HasBin(t.Version)) continue;
                        items.RemoveAll(i => i.Id == t.Package.Id);
                        items.Add(Services.CatalogUi.Item(cctx, t.Version, t.Channel, culture, t.Label));
                    }
                }
                // one TSV cell: tabs and line breaks become spaces, other control and bidi-override characters go (audit S1.3.1)
                static string Flat(string s) => string.Concat(s.Select(ch => ch is '\t' or '\r' or '\n' ? " "
                    : char.IsControl(ch) || ch is '\u202A' or '\u202B' or '\u202C' or '\u202D' or '\u202E' or '\u2066' or '\u2067' or '\u2068' or '\u2069' ? ""
                    : ch.ToString()));
                var sb = new System.Text.StringBuilder();
                foreach (var i in items)
                {
                    sb.Append(Flat(i.Id)).Append('\t').Append(Flat(i.Version)).Append('\t').Append(Flat(i.Channel)).Append('\t')
                      .Append(Flat(i.Name)).Append('\t').Append(Flat(i.Description)).Append('\t')
                      .Append(Flat(i.Changelog)).Append('\t').Append(Flat(i.MinHost)).Append('\t')
                      .Append(i.SizeBytes).Append('\t').Append(i.Sha256).Append('\t')
                      .Append($"{Base(ctx)}/api/packages/{i.Id}/{i.Version}/download?lang={Uri.EscapeDataString(culture)}").Append('\t')   // the language counts with the download (audit S1.3.1)
                      .Append(Flat(i.ZxtName)).Append('\t').Append(Flat(i.Category)).Append('\t')
                      .Append(Flat(i.Author)).Append('\t').Append(Flat(i.ContactEmail)).Append('\t')
                      .Append(Flat(i.CategoryName)).Append('\t')
                      .Append($"{Base(ctx)}/api/packages/{i.Id}/icon?v={Uri.EscapeDataString(i.Version)}").Append('\t')
                      .Append(i.Rating.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)).Append('\t')
                      .Append(i.RatingCount).Append('\t').Append(i.Screenshots).Append('\t')
                      .Append(Flat(i.Customer)).Append('\t')
                      .Append(signing.Sign(i.Id, i.Version, i.Sha256, i.ZxtName)).Append('\t')
                      .Append(i.NoUi ? "none" : "ribbon").Append('\t')   // column 22 (S1.1.1)
                      .Append(Flat(i.Connections.ToClientJson())).Append('\n');   // column 23 (S1.19.0): "connects to", ASCII JSON
                }
                return Results.Text(sb.ToString(), "text/tab-separated-values; charset=utf-8");
            }

            var testGrants = storeAllowed ? await customers.TestGrantsAsync(ctx) : new();
            var restrictedCatalog = storeAllowed && await customers.IsRestrictedAsync(ctx);
            // S2.0.2: without customer or test codes the answer is the same for everyone: cached like the TSV catalog
            var cacheKey = grants.Count == 0 && testGrants.Count == 0 && !restrictedCatalog ? $"catalog|{beta}|{!storeAllowed}|{Base(ctx)}" : null;
            if (cacheKey is not null && Services.CatalogUi.CachedObject(cacheKey) is List<object> cached)
                return Results.Json(new { ok = true, data = new { channel = beta ? "beta" : "live",
                    environment = FederationService.MarkedAsTest ? "uat" : "production",
                    serverMode = await Services.ServerMode.GetAsync(settings, config), packages = cached } });
            var gen = Services.CatalogUi.Generation;
            var entries = await CatalogAsync(db, beta, Base(ctx), grants, signing, testGrants,
                                             clientOnly: !storeAllowed, restricted: restrictedCatalog);
            if (cacheKey is not null) Services.CatalogUi.CacheObject(cacheKey, gen, entries);
            return Results.Json(new { ok = true, data = new { channel = beta ? "beta" : "live",
                environment = FederationService.MarkedAsTest ? "uat" : "production",
                serverMode = await Services.ServerMode.GetAsync(settings, config), packages = entries } });
        });

        // Power PDF update hint for the store client (S1.8.0): is there a newer update for its release line?
        // Off unless the admins switched it on; nothing for a license mode the store does not allow.
        api.MapGet("/powerpdf/update", async (string? version, string? lang, HttpContext ctx, SettingsService settings,
                                              PowerPdfUpdateService updates) =>
        {
            if (!await StoreAccess.AllowedAsync(ctx, settings)) return Results.Json(new { ok = true, data = new { enabled = false } });
            if (version is { Length: > 40 }) return Fail("VERSION_INVALID", "version is a Power PDF VersionLong such as 2025.3.8.0.26414.", 400);
            return Results.Json(new { ok = true, data = await updates.ClientInfoAsync(version, Services.Lang.Normalize(MapHostLang((lang ?? "en").Trim()))) });
        });

        // Existing-customer evaluation (S1.10.0): the store client's daily state, only while the admins
        // switched it on (GDPR confirmation). Store clients only; never the e-mail address, only its domain.
        api.MapPost("/client/inventory", async (HttpContext ctx, InventoryService inventory, InventoryService.Report body) =>
        {
            if (UsageService.Classify(ctx).Source != "client") return Fail("CLIENT_ONLY", "Only the Add-on Store client reports its state.", 403);
            var r = await inventory.RecordAsync(ctx, body);
            // 429 lets a store client try again at its next check instead of taking the day as done (S1.13.1)
            if (r == "rate limited") return Fail("RATE_LIMITED", "Too many reports from this address; try again later.", 429);
            return Results.Json(new { ok = true, data = new { stored = r == "stored", result = r } });
        });

        // May this store client be used with its Power PDF license (S1.7.0)? Anonymous like the catalog;
        // the client asks at start and hides its ribbon button when not.
        api.MapGet("/client/access", async (HttpContext ctx, SettingsService settings, IConfiguration config) =>
        {
            var allowedModes = await StoreAccess.AllowedModesAsync(settings);
            var mode = StoreAccess.ModeOf(ctx);
            return Results.Json(new { ok = true, data = new { allowed = allowedModes.Contains(mode), mode,
                allowedModes = StoreAccess.Modes.Select(m => m.Key).Where(allowedModes.Contains),
                environment = FederationService.MarkedAsTest ? "uat" : "production",   // S1.21.0
                serverMode = await Services.ServerMode.GetAsync(settings, config) } });   // S2.4.0: the store window shows the beta badge
        });

        api.MapGet("/packages/{id}", async (string id, HttpContext ctx, AppDbContext db, UserManager<AppUser> users, CustomerService customers) =>
        {
            var package = await db.Packages.Include(p => p.Owner)
                .FirstOrDefaultAsync(p => p.Id == id);
            if (package is null) return NotFound("PACKAGE_NOT_FOUND", $"No package with id '{id}'.");
            if (package.Visibility == "private")
            {
                // details (all versions, changelogs, owner) are for the people who manage it,
                // not for customers: they see what was delivered in the catalog
                var u = await TryUserAsync(ctx, users);
                if (u is null || !(package.OwnerId == u.Id || ctx.User.IsInRole("Admin") || ctx.User.IsInRole("Reviewer")))
                    return NotFound("PACKAGE_NOT_FOUND", $"No package with id '{id}'.");
            }

            var user = await TryUserAsync(ctx, users);
            var isOwner = user is not null &&
                (package.OwnerId == user.Id || ctx.User.IsInRole("Admin"));

            // S2.1.2: the version rows from memory; only owners and admins get the check results, and only that column
            // is read for them (before, every column of every version, review reports included, was loaded: 2 to 4 s)
            var versions = (await AddonStore.Web.Data.LightVersions.AllAsync(db)).Where(v => v.PackageId == id)
                .OrderByDescending(v => v.SubmittedAt).ToList();
            if (!isOwner)
                versions = versions.Where(v => v.Status is VersionStatus.Live or VersionStatus.Beta).ToList();
            var reports = isOwner
                ? await db.PackageVersions.AsNoTracking().Where(v => v.PackageId == id).Select(v => new { v.Id, v.ValidationReportJson }).ToDictionaryAsync(v => v.Id, v => v.ValidationReportJson)
                : new Dictionary<int, string>();

            return Results.Json(new
            {
                ok = true,
                data = new
                {
                    id = package.Id,
                    owner = isOwner ? package.Owner?.DisplayName : Services.CatalogUi.PublicName(package.Owner),
                    visibility = package.Visibility == "private" ? "private" : "public",
                    catalogEntry = new
                    {
                        name = ParseOrNull(package.NameJson),
                        description = ParseOrNull(package.DescriptionJson),
                        author = package.Author,
                        contactEmail = package.ContactEmail,
                        category = package.CategoryOverride,
                        minPowerPdfVersion = package.MinPowerPdfOverride,   // S2.5.0: set by an admin; null = each version's own
                        providers = package.ProvidersJson is null ? null : Connections.ParseProviders(package.ProvidersJson).Select(p => new { name = p.Name, website = p.Website }),
                        updatedAt = package.MetaUpdatedAt,
                        updatedBy = package.MetaUpdatedBy,
                        note = "null fields come from the newest manifest; change them with PATCH /api/packages/" + package.Id
                    },
                    versions = versions.Select(v => new
                    {
                        v.Version,
                        status = v.Status.ToString().ToLowerInvariant(),
                        v.Changelog,
                        v.SubmittedAt,
                        v.Downloads,
                        reviewComment = isOwner ? v.ReviewComment : null,
                        hasSource = v.SourcePath is not null,
                        sourceUploadedAt = isOwner ? v.SourceUploadedAt : null,
                        // Admins only: where to fetch it (source round trip, see the agent guide).
                        sourceUrl = v.SourcePath is not null && ctx.User.IsInRole("Admin")
                            ? $"{Base(ctx)}/api/packages/{v.PackageId}/{v.Version}/source" : null,
                        findings = isOwner && reports.TryGetValue(v.Id, out var rep) && !string.IsNullOrEmpty(rep) ? JsonSerializer.Deserialize<JsonElement>(rep) : (object?)null
                    })
                }
            });
        });

        api.MapPost("/packages/validate", async (HttpContext ctx, UserManager<AppUser> users, SubmissionService svc, SourceService sources, IMemoryCache cache) =>
        {
            if (TooManyUploads(ctx, cache)) return Results.Json(new { ok = false, error = new { code = "RATE_LIMITED",
                message = "Too many package checks from this account in the last hour.", hint = "Wait a while; at most 60 checks and submissions per account and hour." } }, statusCode: 429);
            var user = await RequireUserAsync(ctx, users);
            if (user is null) return Unauthorized();
            var tmp = await SaveUploadAsync(ctx.Request);
            if (tmp is null) return BadUpload();
            UploadBundle.Result? bundle = null;
            try
            {
                try { bundle = UploadBundle.TryUnpack(tmp); }
                catch (InvalidDataException ex) { return BundleInvalid(ex.Message); }
                var report = await svc.ValidateOnlyAsync(bundle?.PpakPath ?? tmp, user);
                var required = await sources.RequiredAtSubmitAsync(bundle?.PpakPath ?? tmp);
                // S1.20.2: under "required" the dry run passes only when the submission would (same rules)
                if (bundle?.SourcePath is null && required)
                    report.Error("SOURCE_NOT_INCLUDED", "This check had no source ZIP; the submission must bring it.",
                        "Submit the upload package (one ZIP with <id>-<version>.ppak and <id>-<version>-source.zip, as make-ppak.ps1 writes it); a bare .ppak is refused with SOURCE_REQUIRED.");
                else if (bundle?.SourcePath is { } checkedSource)
                    foreach (var f in (required ? SourceService.CheckForSubmit(checkedSource) : SourceService.Check(checkedSource))
                                 .Findings.Where(f => f.Severity != "info"))
                        report.Findings.Add(f);       // the source is checked in the dry run too
                return Results.Json(new { ok = true, findings = report.Findings, data = new
                {
                    passed = report.Passed,
                    uploadPackage = bundle is not null,
                    sourceIncluded = bundle?.SourcePath is not null
                } });
            }
            finally { bundle?.Dispose(); TryDelete(tmp); }
        }).RequireAuthorization("ApiOrCookie");

        api.MapPost("/packages", async (HttpContext ctx, UserManager<AppUser> users, SubmissionService svc, SourceService sources, IMemoryCache cache) =>
        {
            if (TooManyUploads(ctx, cache)) return Results.Json(new { ok = false, error = new { code = "RATE_LIMITED",
                message = "Too many package checks from this account in the last hour.", hint = "Wait a while; at most 60 checks and submissions per account and hour." } }, statusCode: 429);
            var user = await RequireUserAsync(ctx, users);
            if (user is null) return Unauthorized();
            var tmp = await SaveUploadAsync(ctx.Request);
            if (tmp is null) return BadUpload();
            UploadBundle.Result? bundle = null;
            try
            {
                // upload package (S1.0.7): .ppak + source ZIP of the same version in one file
                try { bundle = UploadBundle.TryUnpack(tmp); }
                catch (InvalidDataException ex) { return BundleInvalid(ex.Message); }
                var via = ctx.User.FindFirstValue("token_name") is { } t ? $"api:{t}" : "web";
                if (await sources.RequiredAtSubmitAsync(bundle?.PpakPath ?? tmp))
                {
                    if (bundle?.SourcePath is null)
                        return Results.Json(new
                        {
                            ok = false,
                            error = new
                            {
                                code = "SOURCE_REQUIRED",
                                message = "The source code must come with the submission; nothing was stored.",
                                hint = "Send the upload package instead of the bare .ppak: one ZIP with <id>-<version>.ppak and <id>-<version>-source.zip (make-ppak.ps1 writes it as <id>-<version>-upload.zip). The store checks and stores both in one step."
                            }
                        }, statusCode: 422);
                    var pre = SourceService.CheckForSubmit(bundle.SourcePath);
                    if (!pre.Passed)
                        return Results.Json(new
                        {
                            ok = false,
                            error = new { code = "SOURCE_REJECTED", message = "The source code did not pass its checks; nothing was stored.", hint = "Fix every finding with severity 'error' in the source ZIP and send the upload package again." },
                            findings = pre.Findings
                        }, statusCode: 422);
                }
                var result = await svc.SubmitAsync(bundle?.PpakPath ?? tmp, user, via, sourceFollows: bundle?.SourcePath is not null);

                if (result.ErrorCode == "CLIENT_ADMIN_ONLY")
                    return Results.Json(new
                    {
                        ok = false,
                        error = new { code = result.ErrorCode, message = "Not allowed.", hint = result.ErrorHint },
                        findings = result.Report.Findings
                    }, statusCode: 403);

                if (result.ErrorCode == "VERSION_EXISTS")
                    return Results.Json(new
                    {
                        ok = false,
                        error = new { code = result.ErrorCode, message = "This version already exists.", hint = result.ErrorHint },
                        findings = result.Report.Findings
                    }, statusCode: 409);

                if (result.Version is null)
                    return Results.Json(new
                    {
                        ok = false,
                        error = new
                        {
                            code = "VALIDATION_FAILED",
                            message = "The package did not pass the automatic checks; nothing was stored.",
                            hint = "Fix every finding with severity 'error' (each carries a concrete hint), then upload again. Use POST /api/packages/validate for dry runs."
                        },
                        findings = result.Report.Findings
                    }, statusCode: 422);

                var v = result.Version;
                var policy = await sources.PolicyAsync();
                ValidationReport? sourceReport;
                try
                {
                    sourceReport = bundle?.SourcePath is { } sp
                        ? await sources.UploadAsync(v, sp, user, ctx.User.IsInRole("Admin")) : null;
                }
                finally { ReviewHold.Release(v.PackageId, v.Version); }   // S2.8.2: the review aid may run now, with the source
                return Results.Json(new
                {
                    ok = true,
                    findings = result.Report.Findings,
                    data = new
                    {
                        id = v.PackageId,
                        version = v.Version,
                        status = v.Status.ToString().ToLowerInvariant(),
                        sourcePolicy = policy,
                        // set for an upload package with a source ZIP: stored at this version, or why not
                        source = sourceReport is null ? null : new { stored = sourceReport.Passed, findings = sourceReport.Findings },
                        sourceUploadUrl = $"{Base(ctx)}/api/packages/{v.PackageId}/{v.Version}/source",
                        sourceNext = policy == "off" || sourceReport?.Passed == true ? null
                            : $"Now upload the source code of this version: PUT {Base(ctx)}/api/packages/{v.PackageId}/{v.Version}/source with a ZIP of the source tree (Content-Type: application/zip)."
                              + (policy == "required" && v.Status != VersionStatus.Live ? " Required: an admin cannot approve the version without it." : ""),
                        sha256 = v.Sha256,
                        sizeBytes = v.SizeBytes,
                        downloadUrl = $"{Base(ctx)}/api/packages/{v.PackageId}/{v.Version}/download",
                        next = v.Status == VersionStatus.Live
                            ? "The Add-on Store client version is live immediately; installed clients offer it as an update."
                            : "The version waits for review (status submitted): no store client gets it yet, except yours with your personal test code (profile page). A reviewer approves it for beta or for the live store; you will be notified by email. Check GET /api/packages/" + v.PackageId + " for status."
                    }
                }, statusCode: 201);
            }
            finally { bundle?.Dispose(); TryDelete(tmp); }
        }).RequireAuthorization("BearerOnly");

        api.MapPut("/packages/{id}/{version}/source", async (string id, string version, HttpContext ctx,
            UserManager<AppUser> users, AppDbContext db, SourceService sources) =>
        {
            var user = await RequireUserAsync(ctx, users);
            if (user is null) return Unauthorized();
            if (UploadLimits.TooMany(ctx)) return Results.Json(new { ok = false, error = new { code = "RATE_LIMITED",
                message = "Too many uploads from this account in the last hour.", hint = "Wait a while; at most 60 checks, submissions and source uploads per account and hour." } }, statusCode: 429);
            var v = await db.PackageVersions.Include(x => x.Package).FirstOrDefaultAsync(x => x.PackageId == id && x.Version == version);
            if (v is null) return NotFound("VERSION_NOT_FOUND", $"No version {version} of '{id}'. Upload the package first (POST /api/packages).");
            if (v.Package!.OwnerId != user.Id && !ctx.User.IsInRole("Admin"))
                return Results.Json(new { ok = false, error = new { code = "NOT_OWNER", message = "This package belongs to another user.", hint = "Only the owner or an admin can upload its source code." } }, statusCode: 403);
            var tmp = await SaveUploadAsync(ctx.Request);
            if (tmp is null) return BadUpload();
            try
            {
                var report = await sources.UploadAsync(v, tmp, user, ctx.User.IsInRole("Admin"));
                if (!report.Passed)
                    return Results.Json(new
                    {
                        ok = false,
                        error = new { code = "SOURCE_REJECTED", message = "The source code was not stored.", hint = "Fix every finding with severity 'error' and upload again." },
                        findings = report.Findings
                    }, statusCode: 422);
                return Results.Json(new
                {
                    ok = true,
                    findings = report.Findings,
                    data = new { id, version, sizeBytes = v.SourceSizeBytes, sha256 = v.SourceSha256, next = "Source stored. It is visible to store admins only and is not delivered to Power PDF clients." }
                });
            }
            finally { TryDelete(tmp); }
        }).RequireAuthorization("BearerOnly");

        api.MapGet("/packages/{id}/{version}/source", async (string id, string version, HttpContext ctx,
            AppDbContext db, SourceService sources) =>
        {
            if (!ctx.User.IsInRole("Admin"))
                return Results.Json(new { ok = false, error = new { code = "ADMIN_ONLY", message = "Source code is visible to store admins only.", hint = "Use an admin account or an admin's API token." } }, statusCode: 403);
            var v = await db.PackageVersions.FirstOrDefaultAsync(x => x.PackageId == id && x.Version == version);
            if (v?.SourcePath is null) return NotFound("SOURCE_MISSING", $"No source code stored for {id} {version}.");
            var path = sources.FullPath(v);
            if (!File.Exists(path)) return NotFound("FILE_MISSING", "The source file is missing on the server; restore it from a backup.");
            return Results.File(path, "application/zip", $"{id}-{version}-source.zip");
        }).RequireAuthorization("ApiOrCookie");

        // Source of the newest version that has one: the starting point when an
        // admin (or their Claude session) changes an existing add-on.
        api.MapGet("/packages/{id}/source/latest", async (string id, HttpContext ctx, AppDbContext db, SourceService sources) =>
        {
            if (!ctx.User.IsInRole("Admin"))
                return Results.Json(new { ok = false, error = new { code = "ADMIN_ONLY", message = "Source code is visible to store admins only.", hint = "Use an admin account or an admin's API token." } }, statusCode: 403);
            var withSource = await db.PackageVersions.Where(x => x.PackageId == id && x.SourcePath != null).ToListAsync();
            var v = withSource.OrderByDescending(x => x.Version, new SemVerComparer()).FirstOrDefault();
            if (v is null) return NotFound("SOURCE_MISSING", $"No source code stored for any version of '{id}'.");
            var path = sources.FullPath(v);
            if (!File.Exists(path)) return NotFound("FILE_MISSING", "The source file is missing on the server; restore it from a backup.");
            ctx.Response.Headers["X-Source-Version"] = v.Version;
            return Results.File(path, "application/zip", $"{id}-{v.Version}-source.zip");
        }).RequireAuthorization("ApiOrCookie");

        // Customer code check for the store window (S0.19.0): code in the X-Customer-Code header,
        // never in the URL. Anonymous like the catalog; unknown codes count against the limit.
        api.MapGet("/customer-code", async (HttpContext ctx, CustomerService customers, SeatService seatsSvc) =>
        {
            if (string.IsNullOrWhiteSpace(ctx.Request.Headers[CustomerService.HeaderName].ToString()))
                return Results.Json(new { ok = false, error = new { code = "CODE_MISSING", message = "Send the customer code in the X-Customer-Code header.", hint = "The code never goes into the URL." } }, statusCode: 400);
            var (valid, customer, addons, packages, seats) = await customers.CheckWithSeatsAsync(ctx);
            var restricted = await customers.IsRestrictedAsync(ctx);   // also for a paused customer (S1.13.1)
            return Results.Json(new { ok = true, data = new { valid, customer = valid ? customer : null, addons, packages,
                installs = seats.Select(s => new { package = s.Package, used = s.Used, max = s.Max }), restricted } });
        });

        // The store client removed delivered add-ons (S1.4.2): free their installations. Anonymous like the
        // catalog; it needs the customer code(s) and the installation id that took the seats.
        api.MapPost("/deliveries/release", async (HttpContext ctx, CustomerService customers, SeatService seatsSvc, ReleaseBody body) =>
        {
            var ids = (body.Packages ?? new List<string>()).Concat(body.PackageId is null ? Array.Empty<string>() : new[] { body.PackageId })
                .Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim()).Distinct().Take(50).ToList();
            if (ids.Count == 0) return Fail("RELEASE_INVALID", "Send packageId or packages.", 400);
            if (SeatService.InstallIdOf(ctx) is null) return Fail("INSTALL_ID_MISSING", "Send the installation id in the X-Install-Id header.", 400);
            var dels = await customers.DeliveriesOfCodesAsync(ctx, ids);   // also paused or ended deliveries (S1.4.3)
            var released = await seatsSvc.ReleaseAsync(ctx, dels);
            return Results.Json(new { ok = true, data = new { released } });
        });

        // Catalog icon (assets/icon.png of the version the catalog shows: ?v=, else the newest
        // live, else beta, version); public like the catalog.
        api.MapGet("/packages/{id}/icon", async (string id, string? v, HttpContext ctx, AppDbContext db, SubmissionService svc,
                                                 UserManager<AppUser> users, CustomerService customers) =>
        {
            if (!await MayAccessAsync(ctx, id, db, users, customers)) return NotFound("PACKAGE_NOT_FOUND", $"No released package with id '{id}'.");
            var cmp = new SemVerComparer();
            // S2.0.3: versions without their review columns, not tracked (every catalog tile asks here)
            var allRows = await AddonStore.Web.Data.LightVersions.AllAsync(db);   // S2.0.6: from memory
            var versions = allRows.Where(x => x.PackageId == id && (x.Status == VersionStatus.Live || x.Status == VersionStatus.Beta)).ToList();
            var released = v is null || versions.Any(x => x.Version == v);
            if (v is not null && !versions.Any(x => x.Version == v) && await customers.IsTestVersionAsync(ctx, id, v))   // S1.6.0
                versions.AddRange(allRows.Where(x => x.PackageId == id && x.Version == v));
            // S1.29.1: admins and reviewers see the icon of a version still waiting for review (review queue)
            if (v is not null && !versions.Any(x => x.Version == v) && (ctx.User.IsInRole("Admin") || ctx.User.IsInRole("Reviewer")))
                versions.AddRange(allRows.Where(x => x.PackageId == id && x.Version == v));
            var pick = (v is null ? null : versions.FirstOrDefault(x => x.Version == v))
                       ?? versions.Where(x => x.Status == VersionStatus.Live).OrderByDescending(x => x.Version, cmp).FirstOrDefault()
                       ?? versions.OrderByDescending(x => x.Version, cmp).FirstOrDefault();
            if (pick is null) return NotFound("PACKAGE_NOT_FOUND", $"No released package with id '{id}'.");
            // S2.0.3: a version never changes: its icon is kept in memory (by package hash) and, when the URL names the
            // released version (?v=), browsers and proxies may keep it for a year; other answers stay private and short
            var publicPkg = await db.Packages.AsNoTracking().AnyAsync(p => p.Id == id && p.Visibility != "private");
            ctx.Response.Headers.CacheControl = v is not null && v == pick.Version && released && publicPkg
                ? "public, max-age=31536000, immutable" : "private, max-age=300";
            var bytes = await IconCache.GetAsync(pick.Sha256, Path.Combine(svc.StorageRoot, pick.FilePath));
            if (bytes is null) return NotFound("ICON_MISSING", "This package has no valid PNG icon.");
            return Results.File(bytes, "image/png", lastModified: pick.SubmittedAt, entityTag: new Microsoft.Net.Http.Headers.EntityTagHeaderValue($"\"{pick.Sha256[..16]}\""));
        });

        // Screenshots (S0.11.0): list with localized captions (JSON, or TSV "url<TAB>caption" for the client) and images.
        api.MapGet("/packages/{id}/screenshots", async (string id, string? lang, string? format, HttpContext ctx, AppDbContext db,
                                                        UserManager<AppUser> users, CustomerService customers) =>
        {
            if (!await MayAccessAsync(ctx, id, db, users, customers)) return NotFound("PACKAGE_NOT_FOUND", $"No released package with id '{id}'.");
            var v = await ScreenshotService.DisplayVersionAsync(db, id);
            if (v is null) return NotFound("PACKAGE_NOT_FOUND", $"No released package with id '{id}'.");
            var culture = (lang ?? AddonStore.Web.Services.Lang.Current).Trim();
            culture = MapHostLang(culture);
            var shots = ScreenshotService.FromManifest(v.ManifestJson, culture);
            string Url(int n) => $"{Base(ctx)}/api/packages/{id}/screenshots/{n}?v={v.Version}";
            if (string.Equals(format, "tsv", StringComparison.OrdinalIgnoreCase))
                return Results.Text(string.Concat(shots.Select(s => Url(s.Index) + "\t" + s.Caption.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ') + "\n")),
                                    "text/tab-separated-values; charset=utf-8");
            return Results.Json(new { ok = true, data = new { id, version = v.Version, screenshots = shots.Select(s => new { index = s.Index, url = Url(s.Index), caption = s.Caption }) } });
        });

        api.MapGet("/packages/{id}/screenshots/{n:int}", async (string id, int n, HttpContext ctx, AppDbContext db, SubmissionService svc,
                                                                UserManager<AppUser> users, CustomerService customers) =>
        {
            if (!await MayAccessAsync(ctx, id, db, users, customers)) return NotFound("PACKAGE_NOT_FOUND", $"No released package with id '{id}'.");
            var v = await ScreenshotService.DisplayVersionAsync(db, id);
            if (v is null) return NotFound("PACKAGE_NOT_FOUND", $"No released package with id '{id}'.");
            var shot = ScreenshotService.FromManifest(v.ManifestJson, "en").FirstOrDefault(s => s.Index == n);
            if (shot is null) return NotFound("SCREENSHOT_NOT_FOUND", $"No screenshot {n}.");
            var img = await ScreenshotService.ReadAsync(Path.Combine(svc.StorageRoot, v.FilePath), shot.File);
            if (img is null) return NotFound("SCREENSHOT_NOT_FOUND", "The screenshot could not be read.");
            return Results.File(img.Value.Bytes, img.Value.Type, lastModified: v.SubmittedAt,
                entityTag: new Microsoft.Net.Http.Headers.EntityTagHeaderValue($"\"{v.Sha256[..16]}-{n}\""));
        });

        // Ratings and problem reports from Add-on Store clients (anonymous install id, see FeedbackService).
        api.MapPost("/packages/{id}/rating", async (string id, HttpContext ctx, FeedbackService fb, RatingBody body,
                                                    AppDbContext db, UserManager<AppUser> users, CustomerService customers) =>
        {
            if (!await MayAccessAsync(ctx, id, db, users, customers))
                return Results.Json(new { ok = false, error = new { code = "PACKAGE_NOT_FOUND", message = $"No released package with id '{id}'.", hint = "" } }, statusCode: 404);
            var (r, sum) = await fb.RateAsync(ctx, id, body.InstallId, body.Stars, body.Version);
            if (!r.Ok) return Results.Json(new { ok = false, error = new { code = r.Code, message = r.Message, hint = "" } },
                                           statusCode: r.Code == "PACKAGE_NOT_FOUND" ? 404 : r.Code == "RATE_LIMITED" ? 429 : 400);
            return Results.Json(new { ok = true, data = new { id, average = sum?.Average ?? 0, count = sum?.Count ?? 0 } });
        });

        api.MapPost("/packages/{id}/feedback", async (string id, HttpContext ctx, FeedbackService fb, FeedbackBody body,
                                                      AppDbContext db, UserManager<AppUser> users, CustomerService customers) =>
        {
            if (!await MayAccessAsync(ctx, id, db, users, customers))
                return Results.Json(new { ok = false, error = new { code = "PACKAGE_NOT_FOUND", message = $"No released package with id '{id}'.", hint = "" } }, statusCode: 404);
            var r = await fb.AddAsync(ctx, id, body.InstallId, body.Kind, body.Message, body.Email, body.Version, body.Log, body.Attachments);
            if (!r.Ok) return Results.Json(new { ok = false, error = new { code = r.Code, message = r.Message, hint = "" } },
                                           statusCode: r.Code switch { "PACKAGE_NOT_FOUND" => 404, "RATE_LIMITED" => 429, "ATTACHMENT_TOO_LARGE" => 413, _ => 400 });
            return Results.Json(new { ok = true, data = new { id, message = r.Message } });
        });

        // Owner/admin: read and close reports (portal and Claude sessions).
        api.MapGet("/packages/{id}/feedback", async (string id, string? status, HttpContext ctx, AppDbContext db, UserManager<AppUser> users) =>
        {
            var user = await RequireUserAsync(ctx, users);
            if (user is null) return Unauthorized();
            var pkg = await db.Packages.FirstOrDefaultAsync(p => p.Id == id);
            if (pkg is null) return NotFound("PACKAGE_NOT_FOUND", $"No package with id '{id}'.");
            if (pkg.OwnerId != user.Id && !ctx.User.IsInRole("Admin"))
                return Results.Json(new { ok = false, error = new { code = "NOT_OWNER", message = "This package belongs to another user.", hint = "Only the owner or an admin can read its feedback." } }, statusCode: 403);
            var q = db.Feedbacks.AsNoTracking().Where(f => f.PackageId == id);
            var st = (status ?? "").Trim().ToLowerInvariant();
            if (st == "active") q = q.Where(f => f.Status != "done" && f.Status != "declined");
            else if (st == "closed") q = q.Where(f => f.Status == "done" || f.Status == "declined");
            else if (IssueService.Statuses.Contains(st)) q = q.Where(f => f.Status == st);
            var rows = await q.OrderByDescending(f => f.Id).Take(500).ToListAsync();
            var ratings = await db.Ratings.AsNoTracking().Where(r => r.PackageId == id).GroupBy(r => r.Stars)
                .Select(g => new { stars = g.Key, count = g.Count() }).ToListAsync();
            return Results.Json(new
            {
                ok = true,
                data = new
                {
                    id,
                    ratings = Enumerable.Range(1, 5).ToDictionary(s => s.ToString(), s => ratings.FirstOrDefault(r => r.stars == s)?.count ?? 0),
                    feedback = rows.Select(f => new
                    {
                        f.Id, f.Kind, f.Version, f.Message, f.Email, f.ClientInfo, log = f.LogExcerpt, f.Country, f.CreatedAt, f.Status, f.DoneAt, f.DoneBy,
                        assignedTo = f.AssignedTo, attachments = f.AttachmentCount, url = $"{Base(ctx)}/api/feedback/{f.Id}",
                        ai = f.AiAt is null ? null : new
                        {
                            category = f.AiCategory, severity = f.AiSeverity, language = f.AiLanguage, summaryEn = f.AiSummaryEn,
                            summaryDe = f.AiSummaryDe, suggestedReply = f.AiReply, duplicateOf = f.AiDuplicateOf, at = f.AiAt
                        }
                    })
                }
            });
        }).RequireAuthorization("ApiOrCookie");

        api.MapMethods("/packages/{id}/feedback/{fid:int}", new[] { "PATCH" }, async (string id, int fid, HttpContext ctx, AppDbContext db,
            UserManager<AppUser> users, IssueService issues, FeedbackStatusBody body) =>
        {
            var user = await RequireUserAsync(ctx, users);
            if (user is null) return Unauthorized();
            var pkg = await db.Packages.FirstOrDefaultAsync(p => p.Id == id);
            if (pkg is null) return NotFound("PACKAGE_NOT_FOUND", $"No package with id '{id}'.");
            if (pkg.OwnerId != user.Id && !ctx.User.IsInRole("Admin"))
                return Results.Json(new { ok = false, error = new { code = "NOT_OWNER", message = "This package belongs to another user.", hint = "" } }, statusCode: 403);
            var f = await db.Feedbacks.FirstOrDefaultAsync(x => x.Id == fid && x.PackageId == id);
            if (f is null) return NotFound("FEEDBACK_NOT_FOUND", $"No feedback {fid} for '{id}'.");
            var err = await issues.SetStatusAsync(f, body.Status ?? "", user, viaApi: true);
            if (err is not null)
                return Results.Json(new { ok = false, error = new { code = err.Code, message = err.Message, hint = "" } }, statusCode: 400);
            return Results.Json(new { ok = true, data = new { id, feedback = fid, status = f.Status } });
        }).RequireAuthorization("ApiOrCookie");

        // ---- problem report queue (S1.1.0) ------------------------------------
        // Owners see the reports of their own add-ons, admins all; an AI assistant
        // with a token works through the same queue (see the agent guide).
        api.MapGet("/feedback", async (HttpContext ctx, AppDbContext db, UserManager<AppUser> users, IssueService issues,
            string? status, string? package, string? kind, string? assignee, string? q, int? limit, int? offset) =>
        {
            var user = await RequireUserAsync(ctx, users);
            if (user is null) return Unauthorized();
            var query = issues.Scope(user, ctx.User.IsInRole("Admin")).AsNoTracking();
            status = (status ?? "active").Trim().ToLowerInvariant();
            if (status == "active") query = query.Where(f => f.Status != "done" && f.Status != "declined");
            else if (status == "closed") query = query.Where(f => f.Status == "done" || f.Status == "declined");
            else if (IssueService.Statuses.Contains(status)) query = query.Where(f => f.Status == status);
            else if (status != "all")
                return Results.Json(new { ok = false, error = new { code = "FEEDBACK_STATUS_INVALID", message = "status must be active, closed, all or one of: " + string.Join(", ", IssueService.Statuses) + ".", hint = "" } }, statusCode: 400);
            if (!string.IsNullOrWhiteSpace(package)) query = query.Where(f => f.PackageId == package);
            if (kind is "problem" or "comment") query = query.Where(f => f.Kind == kind);
            if (assignee == "none") query = query.Where(f => f.AssignedTo == null);
            else if (!string.IsNullOrWhiteSpace(assignee)) query = query.Where(f => f.AssignedTo == assignee);
            if (!string.IsNullOrWhiteSpace(q)) query = query.Where(f => f.Message.Contains(q) || f.PackageId.Contains(q));
            var total = await query.CountAsync();
            var take = Math.Clamp(limit ?? 50, 1, 200);
            var rows = await query.OrderByDescending(f => f.Id).Skip(Math.Max(0, offset ?? 0)).Take(take).ToListAsync();
            var b = Base(ctx);
            return Results.Json(new
            {
                ok = true,
                data = new
                {
                    total, offset = Math.Max(0, offset ?? 0), limit = take,
                    items = rows.Select(f => new
                    {
                        f.Id, package = f.PackageId, f.Version, f.Kind, f.Status, assignedTo = f.AssignedTo, f.CreatedAt, f.UpdatedAt,
                        preview = f.Message.Length > 300 ? f.Message[..300] + " ..." : f.Message,
                        attachments = f.AttachmentCount, hasLog = f.LogExcerpt != null, canReply = f.Email != null,
                        ai = f.AiAt is null ? null : new { category = f.AiCategory, severity = f.AiSeverity, duplicateOf = f.AiDuplicateOf },
                        url = $"{b}/api/feedback/{f.Id}", portal = $"{b}/Issues/{f.Id}",
                    }),
                    next = "Read one report with GET /api/feedback/{id}; see the agent guide, section 'Problem reports'.",
                }
            });
        }).RequireAuthorization("ApiOrCookie");

        api.MapGet("/feedback/{fid:int}", async (int fid, HttpContext ctx, AppDbContext db, UserManager<AppUser> users, IssueService issues) =>
        {
            var user = await RequireUserAsync(ctx, users);
            if (user is null) return Unauthorized();
            var f = await issues.FindAsync(fid, user, ctx.User.IsInRole("Admin"));
            if (f is null) return NotFound("FEEDBACK_NOT_FOUND", $"No problem report {fid} that you may see.");
            var notes = await db.FeedbackNotes.AsNoTracking().Where(n => n.FeedbackId == fid).OrderBy(n => n.Id).ToListAsync();
            var files = await db.FeedbackAttachments.AsNoTracking().Where(a => a.FeedbackId == fid).OrderBy(a => a.Id)
                .Select(a => new { a.Id, a.FileName, a.ContentType, a.Size, a.Sha256, a.CreatedAt, available = a.Data != null }).ToListAsync();
            var b = Base(ctx);
            return Results.Json(new
            {
                ok = true,
                data = new
                {
                    f.Id, package = f.PackageId, f.Version, f.Kind, f.Status, assignedTo = f.AssignedTo, f.Message,
                    canReply = f.Email != null, f.ClientInfo, log = f.LogExcerpt, f.Country, f.CreatedAt, f.UpdatedAt, f.DoneAt, f.DoneBy,
                    ai = f.AiAt is null ? null : new
                    {
                        category = f.AiCategory, severity = f.AiSeverity, language = f.AiLanguage, summaryEn = f.AiSummaryEn,
                        summaryDe = f.AiSummaryDe, suggestedReply = f.AiReply, duplicateOf = f.AiDuplicateOf, at = f.AiAt
                    },
                    attachments = files.Select(a => new { a.Id, name = a.FileName, type = a.ContentType, a.Size, a.Sha256, a.CreatedAt, a.available,
                                                          url = a.available ? $"{b}/api/feedback/{fid}/attachments/{a.Id}" : null }),
                    notes = notes.Select(n => new { n.Id, n.At, n.Author, n.Kind, n.Text, sentTo = n.SentTo is null ? null : "reporter", viaApi = n.ViaApi }),
                    assignees = await issues.AssigneesAsync(f.PackageId),
                    portal = $"{b}/Issues/{f.Id}",
                }
            });
        }).RequireAuthorization("ApiOrCookie");

        api.MapGet("/feedback/{fid:int}/attachments/{aid:int}", async (int fid, int aid, bool? inline, HttpContext ctx, AppDbContext db,
            UserManager<AppUser> users, IssueService issues) =>
        {
            var user = await RequireUserAsync(ctx, users);
            if (user is null) return Unauthorized();
            if (await issues.FindAsync(fid, user, ctx.User.IsInRole("Admin")) is null)
                return NotFound("FEEDBACK_NOT_FOUND", $"No problem report {fid} that you may see.");
            var a = await db.FeedbackAttachments.AsNoTracking().FirstOrDefaultAsync(x => x.Id == aid && x.FeedbackId == fid);
            if (a is null) return NotFound("ATTACHMENT_NOT_FOUND", $"No attachment {aid} on report {fid}.");
            if (a.Data is null)
                return Results.Json(new { ok = false, error = new { code = "ATTACHMENT_PURGED", message = "The attachment was deleted after the retention period.", hint = "" } }, statusCode: 410);
            ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
            ctx.Response.Headers["Cache-Control"] = "private, no-store";
            ctx.Response.Headers["Content-Security-Policy"] = "default-src 'none'; img-src 'self'; style-src 'unsafe-inline'; sandbox";
            // images may show inline in the portal; everything else is a download
            var asInline = inline == true && a.ContentType.StartsWith("image/", StringComparison.Ordinal);
            return asInline ? Results.File(a.Data, a.ContentType) : Results.File(a.Data, a.ContentType, a.FileName);
        }).RequireAuthorization("ApiOrCookie");

        api.MapMethods("/feedback/{fid:int}", new[] { "PATCH" }, async (int fid, HttpContext ctx, UserManager<AppUser> users,
            IssueService issues, FeedbackPatchBody body) =>
        {
            var user = await RequireUserAsync(ctx, users);
            if (user is null) return Unauthorized();
            var f = await issues.FindAsync(fid, user, ctx.User.IsInRole("Admin"));
            if (f is null) return NotFound("FEEDBACK_NOT_FOUND", $"No problem report {fid} that you may see.");
            if (body.Status is null && body.AssignedTo is null)
                return Results.Json(new { ok = false, error = new { code = "FEEDBACK_PATCH_EMPTY", message = "Send status and/or assignedTo.", hint = "assignedTo \"\" clears the assignment." } }, statusCode: 400);
            // both values checked first, so a bad assignee does not leave a half-applied change (audit S1.3.1)
            if (body.Status is not null && !IssueService.Statuses.Contains(body.Status.Trim().ToLowerInvariant()))
                return Results.Json(new { ok = false, error = new { code = "FEEDBACK_STATUS_INVALID", message = "status must be one of: " + string.Join(", ", IssueService.Statuses) + ".", hint = "" } }, statusCode: 400);
            if (!string.IsNullOrWhiteSpace(body.AssignedTo) && !(await issues.AssigneesAsync(f.PackageId)).Contains(body.AssignedTo.Trim()))
                return Results.Json(new { ok = false, error = new { code = "ASSIGNEE_INVALID", message = "assignedTo must be the owner of the add-on or an admin (display name), or empty.", hint = "" } }, statusCode: 400);
            var err = body.Status is null ? null : await issues.SetStatusAsync(f, body.Status, user, viaApi: true);
            err ??= body.AssignedTo is null ? null : await issues.AssignAsync(f, body.AssignedTo, user, viaApi: true);
            if (err is not null) return Results.Json(new { ok = false, error = new { code = err.Code, message = err.Message, hint = "" } }, statusCode: 400);
            return Results.Json(new { ok = true, data = new { f.Id, f.Status, assignedTo = f.AssignedTo } });
        }).RequireAuthorization("ApiOrCookie");

        // Audit dossier of one version (S1.3.0): owner, admins and reviewers; every export is audited.
        api.MapGet("/packages/{id}/{version}/dossier", async (string id, string version, HttpContext ctx, UserManager<AppUser> users,
            AppDbContext db, DossierService dossiers, AuditService audit) =>
        {
            var user = await RequireUserAsync(ctx, users);
            if (user is null) return Unauthorized();
            var owner = await db.Packages.AsNoTracking().Where(p => p.Id == id).Select(p => p.OwnerId).FirstOrDefaultAsync();
            if (owner is null || (owner != user.Id && !ctx.User.IsInRole("Admin") && !Services.VersionActionService.CanReview(ctx.User)))
                return NotFound("VERSION_NOT_FOUND", $"No version {version} of '{id}' that you may see.");
            var d = await dossiers.BuildAsync(id, version, user, ctx.User.IsInRole("Admin") || Services.VersionActionService.CanReview(ctx.User));
            if (d is null) return NotFound("VERSION_NOT_FOUND", $"No version {version} of '{id}'.");
            await audit.LogAsync(user.DisplayName, "dossier.export", $"{id} {version}", "API");
            return Results.Json(new
            {
                ok = true,
                data = new
                {
                    dossier = d with { AiReview = null },
                    aiReview = d.AiReview is null ? null : new
                    {
                        summary = d.AiReview.Summary, changes = d.AiReview.Changes, changelogFits = d.AiReview.ChangelogFits,
                        recommendation = d.AiReview.Recommendation,
                        concerns = d.AiReview.Concerns.Select(c => new { severity = c.Severity, text = c.Text }),
                    },
                    page = $"{Base(ctx)}/Dossier/{Uri.EscapeDataString(id)}/{Uri.EscapeDataString(version)}",
                }
            });
        }).RequireAuthorization("ApiOrCookie");

        // Developer dashboard as data (S1.1.0): own add-ons, admins all (?dev= one developer).
        api.MapGet("/insights", async (HttpContext ctx, UserManager<AppUser> users, InsightsService insights, int? days, string? package, string? dev) =>
        {
            var user = await RequireUserAsync(ctx, users);
            if (user is null) return Unauthorized();
            var r = await insights.ComputeAsync(user, ctx.User.IsInRole("Admin"), days ?? 30, package, dev, "en");
            static object S(List<InsightsService.Share> l) => l.Select(s => new { key = s.Key, count = s.Count, percent = s.Percent });
            return Results.Json(new
            {
                ok = true,
                data = new
                {
                    r.Days, from = r.From, to = r.To, package = r.Package, developer = r.OwnerId,
                    downloads = r.Downloads, downloadsPrevious = r.DownloadsPrevious, downloadsAllTime = r.DownloadsAllTime,
                    liveAddons = r.LiveAddons, pendingReviews = r.PendingReviews, rating = r.Rating, ratings = r.Ratings,
                    activeReports = r.ActiveReports, openReports = r.OpenReports,
                    daily = r.Daily.Select(d => new { date = d.Date, downloads = d.Downloads }),
                    addons = r.Addons.Select(a => new
                    {
                        id = a.Id, name = a.Name, owner = a.Owner, live = a.Live, beta = a.Beta, pendingReview = a.PendingReview,
                        downloads = a.Period, downloadsPrevious = a.Previous, downloadsAllTime = a.AllTime,
                        rating = a.Rating, ratings = a.Ratings, activeReports = a.ActiveReports, openReports = a.OpenReports,
                        versions = a.Versions.Select(v => new { version = v.Version, status = v.Status, downloads = v.Downloads, submittedAt = v.SubmittedAt }),
                    }),
                    powerPdf = S(r.PowerPdf), windows = S(r.Windows), architectures = S(r.Architectures), languages = S(r.Languages),
                    countries = S(r.Countries), channels = S(r.Channels),
                }
            });
        }).RequireAuthorization("ApiOrCookie");

        api.MapPost("/feedback/{fid:int}/notes", async (int fid, HttpContext ctx, UserManager<AppUser> users,
            IssueService issues, FeedbackNoteBody body) =>
        {
            var user = await RequireUserAsync(ctx, users);
            if (user is null) return Unauthorized();
            var f = await issues.FindAsync(fid, user, ctx.User.IsInRole("Admin"));
            if (f is null) return NotFound("FEEDBACK_NOT_FOUND", $"No problem report {fid} that you may see.");
            var (note, err) = await issues.AddNoteAsync(f, body.Text, body.Reply == true, user, viaApi: true);
            if (err is not null)
                return Results.Json(new { ok = false, error = new { code = err.Code, message = err.Message, hint = "" } },
                                    statusCode: err.Code switch { "NO_REPLY_ADDRESS" => 409, "MAIL_FAILED" => 502, _ => 400 });
            return Results.Json(new { ok = true, data = new { note = note!.Id, kind = note.Kind, mailed = note.SentTo is not null, status = f.Status } });
        }).RequireAuthorization("ApiOrCookie");

        // Optional AI features (S0.12.0). The probe tells clients which ones are switched on.
        api.MapGet("/features", async (AiService ai) =>
        {
            var cfg = await ai.ConfigAsync();
            return Results.Json(new { ok = true, data = new { aiSearch = cfg.On && cfg.Search, aiTriage = cfg.On && cfg.Triage, aiReview = cfg.On && cfg.Review } });
        });

        // Search by need ("I want to split invoices by barcode"): AI ranking with reasons when enabled, else word search.
        api.MapGet("/search", async (string? q, string? lang, string? channel, string? format, HttpContext ctx, AiAssist assist,
                                     IMemoryCache cache) =>
        {
            q = (q ?? "").Trim();
            if (q.Length < 2 || q.Length > 300)
                return Results.Json(new { ok = false, error = new { code = "QUERY_INVALID", message = "q must have 2 to 300 characters.", hint = "" } }, statusCode: 400);
            var culture = (lang ?? "en").Trim();
            culture = MapHostLang(culture);
            var beta = string.Equals(channel, "beta", StringComparison.OrdinalIgnoreCase);
            // At most 40 AI searches per address and day; after that the plain word search answers.
            var ip = GeoService.ClientIp(ctx)?.ToString() ?? "";
            var counter = cache.GetOrCreate("ai-search-ip:" + ip + ":" + DateTime.UtcNow.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture),
                e => { e.AbsoluteExpirationRelativeToNow = TimeSpan.FromDays(1); return new int[1]; })!;
            bool allowAi;
            lock (counter) { allowAi = counter[0] < 40; if (allowAi) counter[0]++; }
            var (usedAi, hits) = await assist.SearchAsync(q, culture, beta, allowAi, ctx.RequestAborted);
            if (string.Equals(format, "tsv", StringComparison.OrdinalIgnoreCase))
                return Results.Text((usedAi ? "#ai\n" : "#text\n") + string.Concat(hits.Select(h =>
                    h.Id + "\t" + h.Reason.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ') + "\n")),
                    "text/tab-separated-values; charset=utf-8");
            return Results.Json(new { ok = true, data = new { query = q, ai = usedAi, results = hits.Select(h => new { id = h.Id, name = h.Name, reason = h.Reason }) } });
        });

        // Review aid for one version (reviewers/admins): GET the stored one, POST to (re)create it.
        api.MapGet("/packages/{id}/{version}/ai-review", async (string id, string version, AppDbContext db) =>
        {
            var v = await db.PackageVersions.AsNoTracking().FirstOrDefaultAsync(x => x.PackageId == id && x.Version == version);
            if (v is null) return NotFound("VERSION_NOT_FOUND", $"No version {version} of '{id}'.");
            if (v.AiReviewJson is null) return NotFound("AI_REVIEW_MISSING", "No review aid has been created for this version.");
            using var raw = System.Text.Json.JsonDocument.Parse(v.AiReviewJson);
            // S1.27.1: reviews stored before also answer with the enforced recommendation
            using var doc = System.Text.Json.JsonDocument.Parse(AddonStore.Web.Services.AiAssist.EnforceRecommendation(raw.RootElement));
            return Results.Json(new { ok = true, data = new { id, version, model = v.AiReviewModel, at = v.AiReviewAt, language = v.AiReviewLang, review = doc.RootElement.Clone() } });
        }).RequireAuthorization("ReviewerOrAdmin");

        api.MapPost("/packages/{id}/{version}/ai-review", async (string id, string version, string? lang, HttpContext ctx, AppDbContext db,
                                                               AiService ai, AiAssist assist, AuditService audit, UserManager<AppUser> users) =>
        {
            var cfg = await ai.ConfigAsync();
            if (!cfg.On || !cfg.Review)
                return Results.Json(new { ok = false, error = new { code = "AI_OFF", message = "The AI review aid is switched off.", hint = "An admin can switch it on in Admin > Settings." } }, statusCode: 409);
            var v = await db.PackageVersions.AsNoTracking().FirstOrDefaultAsync(x => x.PackageId == id && x.Version == version);
            if (v is null) return NotFound("VERSION_NOT_FOUND", $"No version {version} of '{id}'.");
            if (!await assist.ReviewAsync(v, AiAssist.ReviewLanguage(lang), ctx.RequestAborted))
                return Results.Json(new { ok = false, error = new { code = "AI_FAILED", message = "The AI provider gave no usable answer.", hint = "Check the connection test in Admin > Settings and the server log." } }, statusCode: 502);
            var user = await users.GetUserAsync(ctx.User);
            await audit.LogAsync(user?.DisplayName ?? "?", "ai.review", $"{id} {version}");
            var stored = await db.PackageVersions.AsNoTracking().FirstAsync(x => x.Id == v.Id);
            using var doc = System.Text.Json.JsonDocument.Parse(stored.AiReviewJson!);
            return Results.Json(new { ok = true, data = new { id, version, model = stored.AiReviewModel, at = stored.AiReviewAt, language = stored.AiReviewLang, review = doc.RootElement.Clone() } });
        }).RequireAuthorization("ReviewerOrAdmin");

        // ---- Customer deliveries (S0.14.0): customers, codes, deliveries ----
        static IResult Fail(string code, string message, int status, string hint = "") =>
            Results.Json(new { ok = false, error = new { code, message, hint } }, statusCode: status);
        static string UiLang(HttpContext c) => AddonStore.Web.Services.Lang.Current;
        // A date without an offset counts as UTC (create and change alike).
        static DateTime? AsUtc(DateTime? d) => d is null ? null
            : d.Value.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(d.Value, DateTimeKind.Utc) : d.Value.ToUniversalTime();

        api.MapGet("/customers", async (HttpContext ctx, AppDbContext db, UserManager<AppUser> users, CustomerService cs) =>
        {
            var user = await RequireUserAsync(ctx, users);
            if (user is null) return Unauthorized();
            var list = await cs.Visible(ctx.User, user.Id).OrderBy(c => c.Name).ToListAsync();
            var counts = await db.Deliveries.GroupBy(d => d.CustomerId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
            return Results.Json(new { ok = true, data = list.Select(c => new
            {
                id = c.Id, name = c.Name, status = c.Status, contactName = c.ContactName, language = c.Language,
                deliveries = counts.GetValueOrDefault(c.Id), lastSeenAt = c.LastSeenAt, createdAt = c.CreatedAt,
                mine = c.OwnerId == user.Id, restrictCatalog = c.RestrictCatalog,
            }) });
        }).RequireAuthorization("ApiOrCookie");

        api.MapPost("/customers", async (HttpContext ctx, UserManager<AppUser> users, CustomerService cs, CustomerBody body) =>
        {
            var user = await RequireUserAsync(ctx, users);
            if (user is null) return Unauthorized();
            if (ctx.User.IsInRole("Reviewer") && !ctx.User.IsInRole("Admin"))
                return Fail("NOT_OWNER", "Reviewers read customers; creating them is for developers and admins.", 403);
            if (CustomerService.CheckCustomer(body.Name, body.ContactEmail, body.Language) is { } err)
                return Fail(err, "name (1 to 120 characters) is required; contactEmail must be an address; language a two-letter code.", 400,
                    "Example: {\"name\": \"Muster AG\", \"contactName\": \"Erika Muster\", \"contactEmail\": \"it@muster.example\", \"language\": \"de\"}");
            var c = await cs.CreateCustomerAsync(body.Name!, body.ContactName, body.ContactEmail, body.Language, body.Note, user, body.WithCode ?? true,
                                                 body.RestrictCatalog ?? false);
            return Results.Json(new { ok = true, data = await cs.DescribeAsync(c, true, UiLang(ctx)) }, statusCode: 201);
        }).RequireAuthorization("ApiOrCookie");

        api.MapGet("/customers/{cid:int}", async (int cid, HttpContext ctx, AppDbContext db, UserManager<AppUser> users, CustomerService cs) =>
        {
            var user = await RequireUserAsync(ctx, users);
            if (user is null) return Unauthorized();
            var c = await db.Customers.FirstOrDefaultAsync(x => x.Id == cid);
            if (c is null || !CustomerService.CanSee(ctx.User, c, user.Id)) return NotFound("CUSTOMER_NOT_FOUND", $"No customer {cid}.");
            return Results.Json(new { ok = true, data = await cs.DescribeAsync(c, CustomerService.CanManage(ctx.User, c, user.Id), UiLang(ctx)) });
        }).RequireAuthorization("ApiOrCookie");

        api.MapMethods("/customers/{cid:int}", new[] { "PATCH" }, async (int cid, HttpContext ctx, AppDbContext db, UserManager<AppUser> users,
                                                                         CustomerService cs, CustomerBody body) =>
        {
            var user = await RequireUserAsync(ctx, users);
            if (user is null) return Unauthorized();
            var c = await db.Customers.FirstOrDefaultAsync(x => x.Id == cid);
            if (c is null || !CustomerService.CanSee(ctx.User, c, user.Id)) return NotFound("CUSTOMER_NOT_FOUND", $"No customer {cid}.");
            if (!CustomerService.CanManage(ctx.User, c, user.Id)) return Fail("NOT_OWNER", "Only the creator of the customer or an admin can change it.", 403);
            if (CustomerService.CheckCustomer(body.Name ?? c.Name, body.ContactEmail, body.Language) is { } err ||
                body.Status is not (null or "active" or "paused"))
                return Fail("CUSTOMER_INVALID", "Check name, contactEmail, language and status (active or paused).", 400);
            await cs.UpdateCustomerAsync(c, body.Name, body.ContactName ?? c.ContactName, body.ContactEmail ?? c.ContactEmail,
                body.Language, body.Note ?? c.Note, body.Status, user.DisplayName, body.RestrictCatalog, ctx.User.IsInRole("Admin"));
            return Results.Json(new { ok = true, data = await cs.DescribeAsync(c, true, UiLang(ctx)) });
        }).RequireAuthorization("ApiOrCookie");

        // ---- delivery templates (S1.13.0): shared by all developers and admins, edited by the creator or an admin
        api.MapGet("/templates", async (HttpContext ctx, UserManager<AppUser> users, TemplateService ts) =>
        {
            var user = await RequireUserAsync(ctx, users);
            if (user is null) return Unauthorized();
            var list = await ts.ListAsync();
            return Results.Json(new { ok = true, data = list.Select(v => TemplateJson(v, ctx.User, user.Id)) });
        }).RequireAuthorization("ApiOrCookie");

        api.MapPost("/templates", async (HttpContext ctx, UserManager<AppUser> users, TemplateService ts, TemplateBody body) =>
        {
            var user = await RequireUserAsync(ctx, users);
            if (user is null) return Unauthorized();
            if (ctx.User.IsInRole("Reviewer") && !ctx.User.IsInRole("Admin"))
                return Fail("NOT_OWNER", "Reviewers read templates; creating them is for developers and admins.", 403);
            if (TemplateService.CheckName(body.Name, body.Description) is { } e)
                return Fail(e, "name (1 to 80 characters) is required; description at most 1000 characters.", 400,
                    "Example: {\"name\": \"Bank package\", \"items\": [{\"packageId\": \"com.example.sign\"}, {\"packageId\": \"com.example.stamps\", \"version\": \"1.2.0\"}]}");
            var items = (body.Items ?? new()).Select(i => new TemplateService.ItemInput(i.PackageId, i.Version)).ToList();
            if (await ts.CheckItemsAsync(items) is { } ie) return Fail("TEMPLATE_ITEM_INVALID", ie, 400);
            var t = await ts.CreateAsync(body.Name!, body.Description, body.RestrictCatalog ?? false, items, user);
            var v = (await ts.ListAsync()).First(x => x.Template.Id == t.Id);
            return Results.Json(new { ok = true, data = TemplateJson(v, ctx.User, user.Id) }, statusCode: 201);
        }).RequireAuthorization("ApiOrCookie");

        api.MapMethods("/templates/{tid:int}", new[] { "PATCH" }, async (int tid, HttpContext ctx, AppDbContext db, UserManager<AppUser> users,
                                                                         TemplateService ts, TemplateBody body) =>
        {
            var user = await RequireUserAsync(ctx, users);
            if (user is null) return Unauthorized();
            var t = await db.DeliveryTemplates.FirstOrDefaultAsync(x => x.Id == tid);
            if (t is null) return NotFound("TEMPLATE_NOT_FOUND", $"No template {tid}.");
            if (!TemplateService.CanEdit(ctx.User, t, user.Id)) return Fail("NOT_OWNER", "Only the creator of the template or an admin can change it.", 403);
            if (TemplateService.CheckName(body.Name ?? t.Name, body.Description) is { } e) return Fail(e, "name 1 to 80 characters; description at most 1000.", 400);
            List<TemplateService.ItemInput>? items = body.Items?.Select(i => new TemplateService.ItemInput(i.PackageId, i.Version)).ToList();
            if (items is not null && await ts.CheckItemsAsync(items) is { } ie) return Fail("TEMPLATE_ITEM_INVALID", ie, 400);
            await ts.UpdateAsync(t, body.Name, body.Description, body.RestrictCatalog, items, user);
            var v = (await ts.ListAsync()).First(x => x.Template.Id == t.Id);
            return Results.Json(new { ok = true, data = TemplateJson(v, ctx.User, user.Id) });
        }).RequireAuthorization("ApiOrCookie");

        api.MapDelete("/templates/{tid:int}", async (int tid, HttpContext ctx, AppDbContext db, UserManager<AppUser> users, TemplateService ts) =>
        {
            var user = await RequireUserAsync(ctx, users);
            if (user is null) return Unauthorized();
            var t = await db.DeliveryTemplates.FirstOrDefaultAsync(x => x.Id == tid);
            if (t is null) return NotFound("TEMPLATE_NOT_FOUND", $"No template {tid}.");
            if (!TemplateService.CanEdit(ctx.User, t, user.Id)) return Fail("NOT_OWNER", "Only the creator of the template or an admin can delete it.", 403);
            await ts.DeleteAsync(t, user);
            return Results.Json(new { ok = true, data = new { deleted = tid } });
        }).RequireAuthorization("ApiOrCookie");

        api.MapPost("/customers/{cid:int}/templates", async (int cid, HttpContext ctx, AppDbContext db, UserManager<AppUser> users,
                                                             TemplateService ts, CustomerService cs, AssignBody body) =>
        {
            var user = await RequireUserAsync(ctx, users);
            if (user is null) return Unauthorized();
            var c = await db.Customers.FirstOrDefaultAsync(x => x.Id == cid);
            if (c is null || !CustomerService.CanSee(ctx.User, c, user.Id)) return NotFound("CUSTOMER_NOT_FOUND", $"No customer {cid}.");
            if (!CustomerService.CanManage(ctx.User, c, user.Id)) return Fail("NOT_OWNER", "Only the creator of the customer or an admin can change it.", 403);
            if (await ts.AssignAsync(c, body.TemplateId ?? 0, user) is { } err) return NotFound(err, $"No template {body.TemplateId}.");
            return Results.Json(new { ok = true, data = await cs.DescribeAsync(c, true, UiLang(ctx)) });
        }).RequireAuthorization("ApiOrCookie");

        api.MapDelete("/customers/{cid:int}/templates/{tid:int}", async (int cid, int tid, HttpContext ctx, AppDbContext db, UserManager<AppUser> users,
                                                                         TemplateService ts, CustomerService cs) =>
        {
            var user = await RequireUserAsync(ctx, users);
            if (user is null) return Unauthorized();
            var c = await db.Customers.FirstOrDefaultAsync(x => x.Id == cid);
            if (c is null || !CustomerService.CanSee(ctx.User, c, user.Id)) return NotFound("CUSTOMER_NOT_FOUND", $"No customer {cid}.");
            if (!CustomerService.CanManage(ctx.User, c, user.Id)) return Fail("NOT_OWNER", "Only the creator of the customer or an admin can change it.", 403);
            await ts.UnassignAsync(c, tid, user);
            return Results.Json(new { ok = true, data = await cs.DescribeAsync(c, true, UiLang(ctx)) });
        }).RequireAuthorization("ApiOrCookie");

        api.MapDelete("/customers/{cid:int}", async (int cid, HttpContext ctx, AppDbContext db, UserManager<AppUser> users, CustomerService cs) =>
        {
            var user = await RequireUserAsync(ctx, users);
            if (user is null) return Unauthorized();
            var c = await db.Customers.FirstOrDefaultAsync(x => x.Id == cid);
            if (c is null || !CustomerService.CanSee(ctx.User, c, user.Id)) return NotFound("CUSTOMER_NOT_FOUND", $"No customer {cid}.");
            if (!CustomerService.CanManage(ctx.User, c, user.Id)) return Fail("NOT_OWNER", "Only the creator of the customer or an admin can delete it.", 403);
            await cs.DeleteCustomerAsync(c, user.DisplayName);
            return Results.Json(new { ok = true, data = new { deleted = cid } });
        }).RequireAuthorization("ApiOrCookie");

        api.MapPost("/customers/{cid:int}/codes", async (int cid, HttpContext ctx, AppDbContext db, UserManager<AppUser> users,
                                                          CustomerService cs, CodeBody? body) =>
        {
            var user = await RequireUserAsync(ctx, users);
            if (user is null) return Unauthorized();
            var c = await db.Customers.FirstOrDefaultAsync(x => x.Id == cid);
            if (c is null || !CustomerService.CanSee(ctx.User, c, user.Id)) return NotFound("CUSTOMER_NOT_FOUND", $"No customer {cid}.");
            if (!CustomerService.CanManage(ctx.User, c, user.Id)) return Fail("NOT_OWNER", "Only the creator of the customer or an admin can create codes.", 403);
            if (body?.DeliveryId is int did && !await db.Deliveries.AnyAsync(d => d.Id == did && d.CustomerId == cid))
                return NotFound("DELIVERY_NOT_FOUND", $"No delivery {did} for customer {cid}.");
            // S2.8.5: "code": a code of the admin's own choice (e.g. FINANCE), customer-wide, public add-ons only
            if (!string.IsNullOrWhiteSpace(body?.Code))
            {
                if (!ctx.User.IsInRole("Admin")) return Fail("ADMIN_ONLY", "Only admins choose a code of their own.", 403);
                if (body.DeliveryId is not null) return Fail("CODE_INVALID", "A code of your own is always for the whole customer; leave out deliveryId.", 400);
                var m = await cs.CreateManualCodeAsync(cid, body.Code, user.DisplayName, body.TransitionDays ?? 14);
                if (!m.Ok) return Fail(m.Code ?? "CODE_INVALID", m.Message, m.Code is "CODE_INVALID" or null ? 400 : 409);
                return Results.Json(new { ok = true, data = new { id = m.Entity!.Id, scope = "customer", deliveryId = (int?)null, code = m.Plain, manual = true } }, statusCode: 201);
            }
            var (code, plain) = await cs.CreateCodeAsync(cid, body?.DeliveryId, user.DisplayName, body?.TransitionDays ?? 14);
            return Results.Json(new { ok = true, data = new { id = code.Id, scope = code.DeliveryId is null ? "customer" : "delivery",
                deliveryId = code.DeliveryId, code = plain, manual = false } }, statusCode: 201);
        }).RequireAuthorization("ApiOrCookie");

        api.MapDelete("/customers/{cid:int}/codes/{codeId:int}", async (int cid, int codeId, HttpContext ctx, AppDbContext db,
                                                                         UserManager<AppUser> users, CustomerService cs) =>
        {
            var user = await RequireUserAsync(ctx, users);
            if (user is null) return Unauthorized();
            var c = await db.Customers.FirstOrDefaultAsync(x => x.Id == cid);
            if (c is null || !CustomerService.CanSee(ctx.User, c, user.Id)) return NotFound("CUSTOMER_NOT_FOUND", $"No customer {cid}.");
            if (!CustomerService.CanManage(ctx.User, c, user.Id)) return Fail("NOT_OWNER", "Only the creator of the customer or an admin can revoke codes.", 403);
            return await cs.RevokeCodeAsync(cid, codeId, user.DisplayName)
                ? Results.Json(new { ok = true, data = new { id = codeId, revoked = true } })
                : NotFound("CODE_NOT_FOUND", $"No code {codeId} for customer {cid}.");
        }).RequireAuthorization("ApiOrCookie");

        // S2.8.6: the customer's own catalog page (/{slug}) and its logo; admins
        api.MapPut("/customers/{cid:int}/page", async (int cid, HttpContext ctx, AppDbContext db, UserManager<AppUser> users,
                                                       CustomerPageService pages, PageBody? body) =>
        {
            var user = await RequireUserAsync(ctx, users);
            if (user is null) return Unauthorized();
            if (!ctx.User.IsInRole("Admin")) return Fail("ADMIN_ONLY", "Only admins set up customer pages.", 403);
            var c = await db.Customers.FirstOrDefaultAsync(x => x.Id == cid);
            if (c is null) return NotFound("CUSTOMER_NOT_FOUND", $"No customer {cid}.");
            if (body is null) return Fail("PAGE_INVALID", "Send {\"slug\": \"finance\", \"enabled\": true, \"showCode\": false, \"intro\": \"...\"}.", 400);
            var r = await pages.SaveAsync(c, body.Slug, body.Enabled ?? false, body.ShowCode ?? false, body.Intro, user.DisplayName);
            if (!r.Ok) return Fail(r.Message.StartsWith("Another customer") ? "PAGE_SLUG_TAKEN" : "PAGE_INVALID", r.Message, r.Message.StartsWith("Another customer") ? 409 : 400);
            return Results.Json(new { ok = true, data = new { id = cid, slug = c.PageSlug, enabled = c.PageEnabled, showCode = c.PageShowCode,
                url = c.PageSlug is null ? null : $"{Base(ctx)}/{c.PageSlug}" } });
        }).RequireAuthorization("BearerOnly");

        // S2.8.6 logo, S2.8.7 banner image: the same rules, each with its own size limit and error code
        foreach (var (route, kind, code, field) in new[] { ("/customers/{cid:int}/logo", CustomerPageService.Picture.Logo, "LOGO_INVALID", "logo"),
                                                         ("/customers/{cid:int}/banner", CustomerPageService.Picture.Banner, "BANNER_INVALID", "banner") })
        {
            api.MapPut(route, async (int cid, HttpContext ctx, AppDbContext db, UserManager<AppUser> users, CustomerPageService pages) =>
            {
                var user = await RequireUserAsync(ctx, users);
                if (user is null) return Unauthorized();
                if (!ctx.User.IsInRole("Admin")) return Fail("ADMIN_ONLY", "Only admins set up customer pages.", 403);
                var c = await db.Customers.FirstOrDefaultAsync(x => x.Id == cid);
                if (c is null) return NotFound("CUSTOMER_NOT_FOUND", $"No customer {cid}.");
                var max = CustomerPageService.MaxBytes(kind);
                if (ctx.Request.ContentLength > max) return Fail(code, CustomerPageService.RuleText(kind), 400);
                using var ms = new MemoryStream();
                var buf = new byte[16384];
                int n;
                while ((n = await ctx.Request.Body.ReadAsync(buf, ctx.RequestAborted)) > 0)
                {
                    if (ms.Length + n > max) return Fail(code, CustomerPageService.RuleText(kind), 400);
                    ms.Write(buf, 0, n);
                }
                var r = await pages.SavePictureAsync(c, kind, ms.ToArray(), user.DisplayName);
                return r.Ok ? Results.Json(new Dictionary<string, object?> { ["ok"] = true, ["data"] = new Dictionary<string, object?> { ["id"] = cid, [field] = CustomerPageService.FileOf(c, kind) } })
                            : Fail(code, r.Message, 400);
            }).RequireAuthorization("BearerOnly");

            api.MapDelete(route, async (int cid, HttpContext ctx, AppDbContext db, UserManager<AppUser> users, CustomerPageService pages) =>
            {
                var user = await RequireUserAsync(ctx, users);
                if (user is null) return Unauthorized();
                if (!ctx.User.IsInRole("Admin")) return Fail("ADMIN_ONLY", "Only admins set up customer pages.", 403);
                var c = await db.Customers.FirstOrDefaultAsync(x => x.Id == cid);
                if (c is null) return NotFound("CUSTOMER_NOT_FOUND", $"No customer {cid}.");
                await pages.RemovePictureAsync(c, kind, user.DisplayName);
                return Results.Json(new Dictionary<string, object?> { ["ok"] = true, ["data"] = new Dictionary<string, object?> { ["id"] = cid, [field] = null } });
            }).RequireAuthorization("BearerOnly");
        }

        api.MapPost("/customers/{cid:int}/deliveries", async (int cid, HttpContext ctx, AppDbContext db, UserManager<AppUser> users,
                                                               CustomerService cs, DeliveryBody body) =>
        {
            var user = await RequireUserAsync(ctx, users);
            if (user is null) return Unauthorized();
            var c = await db.Customers.FirstOrDefaultAsync(x => x.Id == cid);
            if (c is null || !CustomerService.CanSee(ctx.User, c, user.Id)) return NotFound("CUSTOMER_NOT_FOUND", $"No customer {cid}.");
            if (!CustomerService.CanManage(ctx.User, c, user.Id)) return Fail("NOT_OWNER", "Only the creator of the customer or an admin can deliver to it.", 403);
            if (await cs.CheckMaxInstallsAsync(body.PackageId ?? "", body.MaxInstalls) is { } maxErr) return Fail("DELIVERY_INVALID", maxErr, 400);
            var r = await cs.CreateDeliveryAsync(c, body.PackageId ?? "", new(body.Beta?.Mode, body.Beta?.Version),
                new(body.Live?.Mode, body.Live?.Version), AsUtc(body.StartsAt), AsUtc(body.EndsAt), body.OwnCode ?? false, user, ctx.User.IsInRole("Admin"));
            if (!r.Ok) return Fail(r.Code, r.Message, r.Code is "PACKAGE_NOT_FOUND" ? 404 : r.Code is "NOT_OWNER" ? 403 : r.Code is "DELIVERY_EXISTS" ? 409 : 400,
                "beta/live: {\"mode\": \"latest\"|\"fixed\"|\"off\", \"version\": \"1.2.0\"}; live defaults to the newest version, fixed.");
            if (body.MaxInstalls is not null && r.Data is Delivery nd)
            {
                var m = await cs.SetMaxInstallsAsync(nd, body.MaxInstalls, user);
                if (!m.Ok) return Fail(m.Code, m.Message, 400);
            }
            return Results.Json(new { ok = true, data = await cs.DescribeAsync(c, true, UiLang(ctx)) }, statusCode: 201);
        }).RequireAuthorization("ApiOrCookie");

        async Task<(Delivery? D, Customer? C, IResult? Error, AppUser? User)> LoadDelivery(int did, HttpContext ctx, AppDbContext db,
                                                                                           UserManager<AppUser> users)
        {
            var user = await RequireUserAsync(ctx, users);
            if (user is null) return (null, null, Unauthorized(), null);
            var d = await db.Deliveries.FirstOrDefaultAsync(x => x.Id == did);
            var c = d is null ? null : await db.Customers.FirstOrDefaultAsync(x => x.Id == d.CustomerId);
            if (d is null || c is null || !CustomerService.CanSee(ctx.User, c, user.Id))
                return (null, null, NotFound("DELIVERY_NOT_FOUND", $"No delivery {did}."), user);
            if (!CustomerService.CanManage(ctx.User, c, user.Id) ||
                (!ctx.User.IsInRole("Admin") && !await db.Packages.AnyAsync(p => p.Id == d.PackageId && p.OwnerId == user.Id)))
                return (null, null, Fail("NOT_OWNER", "Only the add-on's owner (as creator of the customer) or an admin can change this delivery.", 403), user);
            return (d, c, null, user);
        }

        api.MapMethods("/deliveries/{did:int}", new[] { "PATCH" }, async (int did, HttpContext ctx, AppDbContext db, UserManager<AppUser> users,
                                                                           CustomerService cs, DeliveryBody body) =>
        {
            var (d, c, error, user) = await LoadDelivery(did, ctx, db, users);
            if (error is not null) return error;
            if (await cs.CheckMaxInstallsAsync(d!.PackageId, body.MaxInstalls) is { } maxErr) return Fail("DELIVERY_INVALID", maxErr, 400);
            var clear = body.ClearDates == true;
            var r = await cs.UpdateDeliveryAsync(d!, body.Beta is null ? null : new(body.Beta.Mode, body.Beta.Version),
                body.Live is null ? null : new(body.Live.Mode, body.Live.Version),
                clear ? null : (AsUtc(body.StartsAt) ?? d!.StartsAt), clear ? null : (AsUtc(body.EndsAt) ?? d!.EndsAt),
                body.StartsAt is not null || body.EndsAt is not null || clear, body.Status, user!, ctx.User.IsInRole("Admin"));
            if (!r.Ok) return Fail(r.Code, r.Message, 400);
            if (body.MaxInstalls is not null)
            {
                var m = await cs.SetMaxInstallsAsync(d!, body.MaxInstalls, user!);
                if (!m.Ok) return Fail(m.Code, m.Message, 400);
            }
            return Results.Json(new { ok = true, data = await cs.DescribeAsync(c!, true, UiLang(ctx)) });
        }).RequireAuthorization("ApiOrCookie");

        // a manager frees one installation (a computer reset without removing the add-on, S1.4.2)
        api.MapDelete("/deliveries/{did:int}/seats/{sid:int}", async (int did, int sid, HttpContext ctx, AppDbContext db, UserManager<AppUser> users,
                                                                     CustomerService cs, SeatService seatsSvc) =>
        {
            var (d, c, error, user) = await LoadDelivery(did, ctx, db, users);
            if (error is not null) return error;
            if (!await seatsSvc.ReleaseSeatAsync(d!.Id, sid, user!)) return NotFound("SEAT_NOT_FOUND", $"No active installation {sid} in delivery {did}.");
            return Results.Json(new { ok = true, data = await cs.DescribeAsync(c!, true, UiLang(ctx)) });
        }).RequireAuthorization("ApiOrCookie");

        api.MapGet("/deliveries/{did:int}/seats", async (int did, int? limit, int? offset, HttpContext ctx, AppDbContext db, UserManager<AppUser> users) =>
        {
            var (d, c, error, user) = await LoadDelivery(did, ctx, db, users);
            if (error is not null) return error;
            var q = db.DeliverySeats.AsNoTracking().Where(s => s.DeliveryId == did && s.ReleasedAt == null);
            var used = await q.CountAsync();
            var take = Math.Clamp(limit ?? 100, 1, 500); var skip = Math.Max(offset ?? 0, 0);
            var seats = await q.OrderByDescending(s => s.LastSeenAt).Skip(skip).Take(take)
                .Select(s => new { id = s.Id, installation = s.InstallHash.Substring(0, 8), version = s.Version, firstAt = s.FirstAt, lastSeenAt = s.LastSeenAt }).ToListAsync();
            return Results.Json(new { ok = true, data = new { delivery = did, max = d!.MaxInstalls, used, limit = take, offset = skip, seats } });
        }).RequireAuthorization("ApiOrCookie");

        api.MapPost("/deliveries/{did:int}/promote", async (int did, HttpContext ctx, AppDbContext db, UserManager<AppUser> users, CustomerService cs) =>
        {
            var (d, c, error, user) = await LoadDelivery(did, ctx, db, users);
            if (error is not null) return error;
            var r = await cs.PromoteAsync(d!, user!, ctx.User.IsInRole("Admin"));
            if (!r.Ok) return Fail(r.Code, r.Message, 409);
            return Results.Json(new { ok = true, data = await cs.DescribeAsync(c!, true, UiLang(ctx)) });
        }).RequireAuthorization("ApiOrCookie");

        api.MapGet("/categories", async (AppDbContext db, CategoryService categories) =>
        {
            // S2.0.2: the answer is the same for everyone: kept like the catalogs (new generation on writes, at most a minute)
            if (Services.CatalogUi.CachedObject("categories") is { } hit) return Results.Json(hit);
            var gen = Services.CatalogUi.Generation;
            var all = await categories.AllAsync();
            // S1.25.2: versions without their large review columns (was Include(p => p.Versions): every column of every version)
            var pkgs = await db.Packages.AsNoTracking().Where(p => p.Visibility != "private").ToListAsync();
            await AddonStore.Web.Data.LightVersions.AttachAsync(db, pkgs);   // S2.0.2: only the versions of these packages
            var used = pkgs.GroupBy(CategoryService.EffectiveSlug).ToDictionary(g => g.Key, g => g.Count());
            var answer = new
            {
                ok = true,
                data = new
                {
                    limit = await categories.MaxAsync(),
                    categories = all.Select(c => new
                    {
                        slug = c.Slug,
                        name = ParseOrNull(c.NameJson),
                        builtin = c.Builtin,
                        packages = used.GetValueOrDefault(c.Slug)
                    }),
                    hint = "Use an existing slug as manifest 'category'. Propose a new one only if none fits (see the agent guide, section Categories)."
                }
            };
            Services.CatalogUi.CacheObject("categories", gen, answer);
            return Results.Json(answer);
        });

        api.MapPatch("/packages/{id}", async (string id, HttpContext ctx, UserManager<AppUser> users,
            AppDbContext db, PackageMetaService meta, AuditService audit) =>
        {
            var user = await RequireUserAsync(ctx, users);
            if (user is null) return Unauthorized();
            var pkg = await db.Packages.FirstOrDefaultAsync(p => p.Id == id);
            if (pkg is null) return NotFound("PACKAGE_NOT_FOUND", $"No package with id '{id}'.");
            if (pkg.OwnerId != user.Id && !ctx.User.IsInRole("Admin"))
                return Results.Json(new { ok = false, error = new { code = "NOT_OWNER", message = "This package belongs to another user.", hint = "Only the owner or an admin can change the catalog entry." } }, statusCode: 403);

            JsonElement body;
            try
            {
                if (ctx.Request.ContentLength is > 256 * 1024) throw new JsonException();
                using var doc = await JsonDocument.ParseAsync(ctx.Request.Body);
                body = doc.RootElement.Clone();
                if (body.ValueKind != JsonValueKind.Object) throw new JsonException();
            }
            catch (JsonException)
            {
                return Results.Json(new { ok = false, error = new { code = "METADATA_INVALID", message = "The body must be a JSON object (max. 256 KB).",
                    hint = "Example: {\"author\": \"Team Signing\", \"contactEmail\": \"team@example.com\", \"name\": {\"en\": \"...\"}, \"description\": {\"en\": \"...\", ...all 16 languages}}. Omit a field to keep it, send null to reset it to the manifest value; providers: [{\"name\": \"Example\", \"website\": \"https://example.com\"}]." } }, statusCode: 400);
            }

            var change = new MetaChange();
            bool? featured = null;   // start page highlight (S1.16.0): admins only
            bool minHostSet = false; string? minHostValue = null;   // S2.5.0: minimum Power PDF version, admins only
            Dictionary<string, string>? Map(JsonElement el) => el.ValueKind == JsonValueKind.Object
                ? el.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.String)
                    .GroupBy(p => p.Name).ToDictionary(g => g.Key, g => g.Last().Value.GetString() ?? "")
                : null;
            var typeErrors = new List<MetaIssue>();
            foreach (var prop in body.EnumerateObject())
            {
                var v = prop.Value;
                switch (prop.Name)
                {
                    case "name":
                        change.SetName = true; change.Name = v.ValueKind == JsonValueKind.Null ? null : Map(v);
                        if (v.ValueKind is not (JsonValueKind.Null or JsonValueKind.Object)) typeErrors.Add(new("NAME_INVALID", "error", "'name' must be an object or null.", "Example: {\"en\": \"My Plugin\"}."));
                        break;
                    case "description":
                        change.SetDescription = true; change.Description = v.ValueKind == JsonValueKind.Null ? null : Map(v);
                        if (v.ValueKind is not (JsonValueKind.Null or JsonValueKind.Object)) typeErrors.Add(new("LANG_TEXT_INCOMPLETE", "error", "'description' must be an object with all 16 languages, or null.", "Example: {\"en\": \"...\", \"de\": \"...\", ...}."));
                        break;
                    case "author":
                        change.SetAuthor = true; change.Author = v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                        break;
                    case "contactEmail":
                        change.SetContact = true; change.ContactEmail = v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                        break;
                    case "category":
                        change.SetCategory = true; change.Category = v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                        break;
                    case "visibility":
                        change.SetVisibility = true; change.Visibility = v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                        break;
                    case "featured":
                        if (v.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                            typeErrors.Add(new("METADATA_INVALID", "error", "'featured' must be true or false.", "Example: {\"featured\": true}."));
                        else if (!ctx.User.IsInRole("Admin"))
                            typeErrors.Add(new("METADATA_INVALID", "error", "Only administrators set start page highlights.", "Leave 'featured' out of the request."));
                        else featured = v.GetBoolean();
                        break;
                    case "minPowerPdfVersion":   // S2.5.0: wins over every version's manifest value; null = back to the package's own
                        if (!ctx.User.IsInRole("Admin"))
                            typeErrors.Add(new("METADATA_INVALID", "error", "Only administrators set the minimum Power PDF version of an add-on.", "Leave 'minPowerPdfVersion' out of the request."));
                        else if (v.ValueKind == JsonValueKind.Null || (v.ValueKind == JsonValueKind.String && (v.GetString() ?? "").Trim().Length == 0))
                            minHostSet = true;
                        else if (v.ValueKind != JsonValueKind.String || !Services.MinHost.IsValid((v.GetString() ?? "").Trim()))
                            typeErrors.Add(new("MIN_HOST_VERSION_INVALID", "error", "'minPowerPdfVersion' must be a version such as \"2025.3.7\", or null.", "Example: {\"minPowerPdfVersion\": \"2025.3.7\"}; null = the value from the package."));
                        else { minHostSet = true; minHostValue = (v.GetString() ?? "").Trim(); }
                        break;
                    case "providers":   // S1.19.0: the companies behind the declared services
                        change.SetProviders = true;
                        if (v.ValueKind == JsonValueKind.Null) change.Providers = null;
                        else if (v.ValueKind != JsonValueKind.Array || v.EnumerateArray().Any(p => p.ValueKind != JsonValueKind.Object))
                            typeErrors.Add(new("PROVIDERS_INVALID", "error", "'providers' must be an array of objects, or null.",
                                "Example: {\"providers\": [{\"name\": \"Example Analytics\", \"website\": \"https://example.com\"}]}; [] = none, null = back to the manifest."));
                        else change.Providers = v.EnumerateArray().Select(p => new AddonProvider(
                            p.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() ?? "" : "",
                            p.TryGetProperty("website", out var w) && w.ValueKind == JsonValueKind.String ? w.GetString() ?? "" : "")).ToList();
                        break;
                    default:
                        typeErrors.Add(new("METADATA_INVALID", "error", $"Unknown field '{prop.Name}'.", "Allowed fields: name, description, author, contactEmail, category, visibility, providers, featured and minPowerPdfVersion (admins)."));
                        break;
                }
            }

            if (typeErrors.Count == 0 && featured is { } on
                && await Highlights.CheckAsync(db, pkg, on, change.SetVisibility ? change.Visibility : null) is { } hlErr)
                typeErrors.Add(new("METADATA_INVALID", "error", hlErr, on ? "Remove another highlight first, or keep the add-on public." : ""));
            var issues = typeErrors.Count > 0 ? typeErrors : await meta.ApplyAsync(pkg, user, change);
            if (featured is { } f && !issues.Any(i => i.Severity == "error")) await Highlights.SetAsync(db, audit, pkg, f, user);
            if (minHostSet && !issues.Any(i => i.Severity == "error"))
            {
                var cmpMin = new Validation.SemVerComparer();
                var rows = (await AddonStore.Web.Data.LightVersions.AllAsync(db)).Where(x => x.PackageId == pkg.Id).ToList();
                var shownRow = rows.Where(x => x.Status == VersionStatus.Live).OrderByDescending(x => x.Version, cmpMin).FirstOrDefault()
                    ?? rows.Where(x => x.Status == VersionStatus.Beta).OrderByDescending(x => x.Version, cmpMin).FirstOrDefault()
                    ?? rows.OrderByDescending(x => x.Version, cmpMin).FirstOrDefault();
                // S2.7.2: the admin's value wins in both directions (higher or lower than the package's own)
                if (await Services.MinHost.SetAsync(db, audit, pkg, minHostValue, shownRow?.MinPowerPdfVersion ?? "", user.DisplayName) is { } minErr)
                    issues = issues.Append(new MetaIssue("MIN_HOST_VERSION_INVALID", "error", minErr,
                        "Example: {\"minPowerPdfVersion\": \"2025.3.7\"}; null = the value from the package.")).ToList();
            }
            var findings = issues.Select(i => new { code = i.Code, severity = i.Severity, message = i.Message, hint = i.Hint });
            if (issues.Any(i => i.Severity == "error"))
                return Results.Json(new { ok = false, error = new { code = "METADATA_INVALID", message = "The catalog entry was not changed.", hint = "Fix every finding with severity 'error' and send the request again." }, findings }, statusCode: 422);
            return Results.Json(new
            {
                ok = true,
                findings,
                data = new
                {
                    id = pkg.Id,
                    name = ParseOrNull(pkg.NameJson), description = ParseOrNull(pkg.DescriptionJson),
                    author = pkg.Author, contactEmail = pkg.ContactEmail, category = pkg.CategoryOverride,
                    featured = pkg.FeaturedAt is not null,
                    minPowerPdfVersion = pkg.MinPowerPdfOverride,
                    providers = pkg.ProvidersJson is null ? null : Connections.ParseProviders(pkg.ProvidersJson).Select(p => new { name = p.Name, website = p.Website }),
                    updatedAt = pkg.MetaUpdatedAt, updatedBy = pkg.MetaUpdatedBy,
                    next = "The catalog, the web UI and the Power PDF client show the new values immediately; no new version is needed."
                }
            });
        }).RequireAuthorization("BearerOnly");

        api.MapDelete("/packages/{id}/{version}", async (string id, string version, HttpContext ctx,
            UserManager<AppUser> users, AppDbContext db, VersionActionService actions) =>
        {
            var user = await RequireUserAsync(ctx, users);
            if (user is null) return Unauthorized();
            var v = await db.PackageVersions.Include(x => x.Package)
                .FirstOrDefaultAsync(x => x.PackageId == id && x.Version == version);
            if (v is null) return NotFound("VERSION_NOT_FOUND", $"No version {version} of '{id}'.");

            var isAdmin = ctx.User.IsInRole("Admin");
            if (v.Package!.OwnerId != user.Id && !isAdmin)
                return Results.Json(new { ok = false, error = new { code = "NOT_OWNER", message = "This package belongs to another user.", hint = "Only the owner or an admin can withdraw a version." } }, statusCode: 403);
            if (v.Status == VersionStatus.Live && !isAdmin)
                return Results.Json(new { ok = false, error = new { code = "LIVE_VERSION", message = "Live versions can only be withdrawn by an admin.", hint = "Ask an admin, or submit a higher fixed version instead." } }, statusCode: 403);
            if (v.Status is not (VersionStatus.Submitted or VersionStatus.Beta or VersionStatus.Live))
                return Results.Json(new { ok = false, error = new { code = "VERSION_NOT_WITHDRAWABLE", message = $"Version {version} is {v.Status.ToString().ToLowerInvariant()} and cannot be withdrawn.", hint = "Only versions waiting for review or in beta (and, for admins, live versions) can be withdrawn." } }, statusCode: 409);

            var pinned = await db.Deliveries.CountAsync(d => d.PackageId == id && (d.LiveVersion == version || d.BetaVersion == version) && d.Status == "active");
            await actions.WithdrawAsync(v.Id, user, isAdmin);
            return Results.Json(new { ok = true, data = new { id, version, status = "withdrawn",
                warning = pinned > 0 ? $"{pinned} customer deliveries were fixed to this version and hand out nothing now; change them." : null } });
        }).RequireAuthorization("BearerOnly");

        // ---- security blocks (S1.0.11) ----------------------------------------
        // Every client reads this list at start and asks its user to remove blocked add-ons.
        // Package ids are published as SHA-256 hashes, so private add-ons stay unnamed.
        api.MapGet("/blocked", async (HttpContext ctx, AppDbContext db) =>
        {
            static string H(string id) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes(id.Trim().ToLowerInvariant()))).ToLowerInvariant();
            var versions = await db.PackageVersions.AsNoTracking().Where(v => v.BlockedAt != null)
                .Select(v => new { v.PackageId, v.Version, v.BlockReason, v.BlockedAt }).ToListAsync();
            var packages = await db.Packages.AsNoTracking().Where(p => p.BlockedAt != null)
                .Select(p => new { p.Id, p.BlockReason, p.BlockedAt }).ToListAsync();
            var list = packages.Select(p => new { hash = H(p.Id), version = "*", reason = p.BlockReason ?? "", at = p.BlockedAt })
                .Concat(versions.Select(v => new { hash = H(v.PackageId), version = v.Version, reason = v.BlockReason ?? "", at = v.BlockedAt }))
                .ToList();
            if (ctx.Request.Query["format"] == "tsv")
            {
                var sb = new System.Text.StringBuilder("# hash\tversion\treason\n");
                foreach (var e in list)
                    sb.Append(e.hash).Append('\t').Append(e.version).Append('\t')
                      .Append(e.reason.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ')).Append('\n');
                return Results.Text(sb.ToString(), "text/tab-separated-values; charset=utf-8");
            }
            return Results.Json(new { ok = true, data = new { hash = "sha256(lowercase package id)", entries = list } });
        });

        api.MapPost("/packages/{id}/{version}/block", async (string id, string version, HttpContext ctx,
            UserManager<AppUser> users, AppDbContext db, VersionActionService actions) =>
        {
            var user = await RequireUserAsync(ctx, users);
            if (user is null) return Unauthorized();
            if (!ctx.User.IsInRole("Admin")) return Results.Json(new { ok = false, error = new { code = "ADMIN_ONLY", message = "Only admins block versions.", hint = "Ask a store admin." } }, statusCode: 403);
            var v = await db.PackageVersions.FirstOrDefaultAsync(x => x.PackageId == id && x.Version == version);
            if (v is null) return NotFound("VERSION_NOT_FOUND", $"No version {version} of '{id}'.");
            var reason = await ReasonAsync(ctx);
            var msg = await actions.BlockVersionAsync(v.Id, user, true, reason);
            if (msg is null || !msg.StartsWith("Version blocked"))
                return Results.Json(new { ok = false, error = new { code = "BLOCK_INVALID", message = msg ?? "This version cannot be blocked (already blocked, or the store client).", hint = "Send {\"reason\": \"...\"} with 3 to 300 characters." } }, statusCode: 400);
            return Results.Json(new { ok = true, data = new { id, version, blocked = true, message = msg } });
        }).RequireAuthorization("BearerOnly");

        api.MapDelete("/packages/{id}/{version}/block", async (string id, string version, HttpContext ctx,
            UserManager<AppUser> users, AppDbContext db, VersionActionService actions) =>
        {
            var user = await RequireUserAsync(ctx, users);
            if (user is null) return Unauthorized();
            if (!ctx.User.IsInRole("Admin")) return Results.Json(new { ok = false, error = new { code = "ADMIN_ONLY", message = "Only admins lift blocks.", hint = "Ask a store admin." } }, statusCode: 403);
            var v = await db.PackageVersions.FirstOrDefaultAsync(x => x.PackageId == id && x.Version == version);
            if (v is null) return NotFound("VERSION_NOT_FOUND", $"No version {version} of '{id}'.");
            var msg = await actions.UnblockVersionAsync(v.Id, user, true);
            return msg is null ? NotFound("VERSION_NOT_FOUND", $"Version {version} of '{id}' is not blocked.")
                               : Results.Json(new { ok = true, data = new { id, version, blocked = false, message = msg } });
        }).RequireAuthorization("BearerOnly");

        api.MapPost("/packages/{id}/block", async (string id, HttpContext ctx, UserManager<AppUser> users, VersionActionService actions) =>
        {
            var user = await RequireUserAsync(ctx, users);
            if (user is null) return Unauthorized();
            if (!ctx.User.IsInRole("Admin")) return Results.Json(new { ok = false, error = new { code = "ADMIN_ONLY", message = "Only admins block add-ons.", hint = "Ask a store admin." } }, statusCode: 403);
            var msg = await actions.BlockPackageAsync(id, user, true, await ReasonAsync(ctx));
            if (msg is null || !msg.StartsWith("Add-on blocked"))
                return Results.Json(new { ok = false, error = new { code = "BLOCK_INVALID", message = msg ?? "This add-on cannot be blocked (unknown, already blocked, or the store client).", hint = "Send {\"reason\": \"...\"} with 3 to 300 characters." } }, statusCode: 400);
            return Results.Json(new { ok = true, data = new { id, blocked = true, message = msg } });
        }).RequireAuthorization("BearerOnly");

        api.MapDelete("/packages/{id}/block", async (string id, HttpContext ctx, UserManager<AppUser> users, VersionActionService actions) =>
        {
            var user = await RequireUserAsync(ctx, users);
            if (user is null) return Unauthorized();
            if (!ctx.User.IsInRole("Admin")) return Results.Json(new { ok = false, error = new { code = "ADMIN_ONLY", message = "Only admins lift blocks.", hint = "Ask a store admin." } }, statusCode: 403);
            var msg = await actions.UnblockPackageAsync(id, user, true);
            return msg is null ? NotFound("PACKAGE_NOT_FOUND", $"'{id}' is not blocked.")
                               : Results.Json(new { ok = true, data = new { id, blocked = false, message = msg } });
        }).RequireAuthorization("BearerOnly");

        api.MapGet("/packages/{id}/{version}/download", async (string id, string version,
            AppDbContext db, SubmissionService svc, UsageService usage, HttpContext ctx, UserManager<AppUser> users, CustomerService customers,
            SeatService seatsSvc, SettingsService settings) =>
        {
            if (id != SubmissionService.ClientPackageId && !await StoreAccess.AllowedAsync(ctx, settings))
                return Results.Json(new { ok = false, error = new { code = "LICENSE_MODE_NOT_ALLOWED",
                    message = "This store does not serve Power PDF installations with this kind of license.",
                    hint = "The store admins choose the allowed license modes under Settings, Add-on Store." } }, statusCode: 403);
            if (!await MayAccessAsync(ctx, id, db, users, customers, version))
                return NotFound("VERSION_NOT_FOUND", $"No downloadable version {version} of '{id}'.");
            var v = await db.PackageVersions.FirstOrDefaultAsync(x => x.PackageId == id && x.Version == version &&
                (x.Status == VersionStatus.Live || x.Status == VersionStatus.Beta || x.Status == VersionStatus.Submitted));
            if (v is null) return NotFound("VERSION_NOT_FOUND", $"No downloadable version {version} of '{id}'.");
            var pkgRow = await db.Packages.AsNoTracking().FirstAsync(p => p.Id == id);
            var staff = await TryUserAsync(ctx, users) is { } su && (pkgRow.OwnerId == su.Id || ctx.User.IsInRole("Admin") || ctx.User.IsInRole("Reviewer"));
            // waiting for review (S1.6.0): the people who check it, a private delivery or the developer's test code
            if (v.Status == VersionStatus.Submitted && !staff && !await customers.MayGetSubmittedAsync(ctx, pkgRow, version))
                return NotFound("VERSION_NOT_FOUND", $"No downloadable version {version} of '{id}'.");
            // S2.8.0: out of service: only the people who check it and the developer's test code
            if (!staff && (await Services.GitScan.SuspensionService.AllAsync(db)).TryGetValue(id, out var susp) && !await customers.IsTestVersionAsync(ctx, id, version))
                return Results.Json(new { ok = false, error = new { code = "ADDON_SUSPENDED",
                    message = $"{id} is temporarily {(susp.Level == "disabled" ? "out of service" : "paused")}: {susp.Reason}",
                    hint = "The store admins take it back into service once the problem is solved." } }, statusCode: 403);
            if (!staff && id != SubmissionService.ClientPackageId && !await customers.IsTestVersionAsync(ctx, id, version))
            {
                var held = await customers.GrantsAsync(ctx);
                if (await customers.IsRestrictedAsync(ctx) &&
                    !held.Any(g => g.Package.Id == id && (g.Beta?.Version == version || g.Live?.Version == version)))
                    return Results.Json(new { ok = false, error = new { code = "NOT_DELIVERED",
                        message = $"{id} {version} is not delivered to this customer.",
                        hint = "The customer's catalog is limited to its deliveries; add a delivery of this add-on on the customer page." } }, statusCode: 403);
            }
            var path = Path.Combine(svc.StorageRoot, v.FilePath);
            if (!File.Exists(path)) return NotFound("FILE_MISSING", "The package file is missing on the server; contact an admin.");
            // a delivered private add-on, downloaded with a customer code: one installation takes a seat (S1.4.2);
            // the developer's own test install takes none
            if (pkgRow.Visibility == "private" && !staff && !await customers.IsTestVersionAsync(ctx, id, version))
            {
                var dels = (await customers.GrantsAsync(ctx)).Where(g => g.Package.Id == id && (g.Beta?.Version == version || g.Live?.Version == version))
                    .Select(g => g.Delivery).ToList();
                var claim = await seatsSvc.ClaimAsync(ctx, dels, version);
                if (!claim.Ok)
                    return Results.Json(new { ok = false, error = new { code = claim.Code, message = claim.Message,
                        hint = "Installations are counted per Windows user of the store client; a removal frees one.", used = claim.Used, max = claim.Max } },
                        statusCode: claim.Code switch { "SEATS_BUSY" => 503, "SEATS_RATE_LIMITED" => 429, _ => 403 });
            }
            // atomic increment: concurrent downloads must not lose counts
            usage.CountDownload(v.Id);   // S2.0.4: buffered
            var dlLang = Services.Lang.Normalize(ctx.Request.Query["lang"].ToString());
            await usage.CountAsync(ctx, "download", v.PackageId, v.Version, lang: PackageValidator.AllLanguages.Contains(dlLang) ? dlLang : "");
            return Results.File(path, "application/zip", $"{id}-{version}.ppak");
        });

        // S1.30.0: manual installation without the store client: a zip with install.bat/uninstall.bat, built on request
        // from the newest live version of a public add-on (so every newly released one has it, too)
        api.MapGet("/packages/{id}/manual", async (string id, AppDbContext db, SubmissionService svc, UsageService usage,
                                                    PackageSigning signing, HttpContext ctx) =>
        {
            var avail = await ManualInstall.AvailableAsync(db, id);
            if (!avail.TryGetValue(id, out var hit)) return NotFound("PACKAGE_NOT_FOUND", $"No public live version of '{id}' for a manual installation.");
            var pick = await db.PackageVersions.AsNoTracking().Where(x => x.Id == hit.Id).Select(PackageVersion.Light).FirstAsync();
            var path = Path.Combine(svc.StorageRoot, pick.FilePath);
            if (!File.Exists(path)) return NotFound("FILE_MISSING", "The package file is missing on the server; contact an admin.");
            var zxt = ManualInstall.Zxt(pick);
            if (zxt.Length == 0) return NotFound("FILE_MISSING", "The package declares no x64 binary for a manual installation.");
            await signing.EnsureLoadedAsync();
            var signature = signing.Sign(pick.PackageId, pick.Version, pick.Sha256, zxt);
            if (signature.Length == 0)
                return Results.Json(new { ok = false, error = new { code = "SIGNING_UNAVAILABLE",
                    message = "The package cannot be signed right now, so no manual installation is offered.",
                    hint = "Try again later; an admin finds the signing key status in the server log." } }, statusCode: 503);
            var pkg = await db.Packages.AsNoTracking().Include(p => p.Owner).FirstAsync(p => p.Id == id);
            var lang = Services.Lang.Current;
            using var mdoc = JsonDocument.Parse(pick.ManifestJson);
            var author = Services.CatalogUi.EffectiveAuthor(pkg, mdoc.RootElement, Services.CatalogUi.PublicName(pkg.Owner));
            // the same id set the add-on page resolves its short links against
            var slugIds = await db.PackageVersions.Where(v => v.Status == VersionStatus.Live || v.Status == VersionStatus.Beta)
                .Where(v => v.PackageId != SubmissionService.ClientPackageId && db.Packages.Any(p => p.Id == v.PackageId && p.Visibility != "private"))
                .Select(v => v.PackageId).Distinct().ToListAsync();
            var page = $"{Base(ctx)}/a/{ShareService.Slug(id, slugIds)}";
            var name = Services.CatalogUi.DisplayName(pkg, pick, lang);
            // S2.0.3: built once per version, language, address, author and signing key, then served from the container's
            // local disk (before, every request copied the whole package from the data share)
            var fs = ManualInstall.CachedZip(pick, path, name, author, signature, page, Services.MinHost.Effective(pkg, pick));
            if (fs is null) return NotFound("FILE_MISSING", "The package has no x64 binary for a manual installation.");
            // S2.0.3: crawlers and link previews do not count, and a busy database never breaks a finished download
            if (!UsageService.IsBot(ctx))
                try
                {
                    usage.CountDownload(pick.Id);   // S2.0.4: buffered
                    await usage.CountAsync(ctx, "download", pick.PackageId, pick.Version);
                }
                catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or InvalidOperationException) { }
            return Results.File(fs, "application/zip", ManualInstall.FileName(pick));
        });

        // S2.0.4: the last slow requests (500 ms or more) with their database share, for admins (diagnosis of speed)
        api.MapGet("/admin/timing", async (HttpContext ctx, UserManager<AppUser> users) =>
        {
            var user = await RequireUserAsync(ctx, users);
            if (user is null) return Unauthorized();
            if (!ctx.User.IsInRole("Admin"))
                return Results.Json(new { ok = false, error = new { code = "ADMIN_ONLY", message = "Only administrators see the request timings.", hint = "Use an admin account or token." } }, statusCode: 403);
            return Results.Json(new { ok = true, data = new { since = System.Diagnostics.Process.GetCurrentProcess().StartTime.ToUniversalTime(),
                requests = AddonStore.Web.Data.RequestTiming.RecentSlow(),
                process = AddonStore.Web.Data.RequestTiming.ProcessState() } });   // S2.8.10: CPU, memory, thread pool, catalog renewals
        }).RequireAuthorization("AdminOnly");

        // S2.0.3: HEAD on the manual download (link checkers, download managers): available or not, nothing built or counted
        api.MapMethods("/packages/{id}/manual", new[] { "HEAD" }, async (string id, AppDbContext db, HttpContext ctx) =>
        {
            var avail = await ManualInstall.AvailableAsync(db, id);
            if (!avail.ContainsKey(id)) return Results.StatusCode(404);
            ctx.Response.ContentType = "application/zip";
            return Results.Ok();
        });

        api.MapGet("/devkit", (IConfiguration config, IWebHostEnvironment env, HttpContext ctx) =>
        {
            var root = DevkitRoot(config, env);
            var files = Directory.Exists(root)
                ? Directory.GetFiles(root, "*", SearchOption.AllDirectories)
                    .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/')).OrderBy(f => f).ToArray()
                : Array.Empty<string>();
            return Results.Json(new
            {
                ok = true,
                data = new
                {
                    files,
                    // S2.8.4: the store's own SDK files, always there (also when this folder is empty)
                    sdk = new[] { "pluginstore_bin.h", "addonhelp.h", "aiservices.h", "aiservices_client.h" }
                        .Select(n => new { name = n, url = $"{Base(ctx)}/api/sdk/{n}" }).ToArray(),
                    hint = files.Length == 0
                        ? "No extra developer kit files on this instance. The store's own SDK files are always available: GET /api/sdk/pluginstore_bin.h, /api/sdk/addonhelp.h, /api/sdk/aiservices.h, /api/sdk/aiservices_client.h; how to use them is in GET /api/agent-guide."
                        : "Fetch a file via GET /api/devkit/{path}."
                }
            });
        });

        // Store SDK files that ship with the server (S1.4.0): the bin/ loader header
        api.MapGet("/sdk/{name}", (string name, IWebHostEnvironment env) =>
        {
            // S2.7.0: also addonhelp.h, the HFT of the central help (identical to client/common/addonhelp.h)
            // S2.8.4: also aiservices.h and aiservices_client.h, the interface of the AI Plug-in (identical to AiCore/include)
            var file = name switch
            {
                "pluginstore_bin.h" => "pluginstore_bin.h", "addonhelp.h" => "addonhelp.h",
                "aiservices.h" => "aiservices.h", "aiservices_client.h" => "aiservices_client.h", _ => null,
            };
            if (file is null) return NotFound("FILE_NOT_FOUND", $"No SDK file '{name}'. Available: pluginstore_bin.h, addonhelp.h, aiservices.h, aiservices_client.h.");
            // S1.26.0: the path is built from the constant, the request only selects it
            var full = Path.Combine(env.WebRootPath, "sdk", file);
            return File.Exists(full) ? Results.File(full, "text/plain; charset=utf-8", file) : NotFound("FILE_NOT_FOUND", $"No SDK file '{file}'.");
        });

        api.MapGet("/devkit/{**path}", (string path, IConfiguration config, IWebHostEnvironment env) =>
        {
            var root = DevkitRoot(config, env);
            // S1.26.0: the request path only selects one of the files that really are in the
            // devkit; the file served is the one found there (no request value in a file path)
            var wanted = (path ?? "").Replace('\\', '/').TrimStart('/');
            var full = Directory.Exists(root)
                ? Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
                    .FirstOrDefault(f => string.Equals(Path.GetRelativePath(root, f).Replace('\\', '/'), wanted, StringComparison.Ordinal))
                : null;
            if (full is null || !IsUnder(root, Path.GetFullPath(full)))
                return NotFound("FILE_NOT_FOUND", $"No devkit file '{path}'. List files via GET /api/devkit.");
            var ext = Path.GetExtension(full).ToLowerInvariant();
            var type = ext switch
            {
                ".md" => "text/markdown; charset=utf-8",
                ".json" => "application/json",
                ".zip" or ".ppak" => "application/zip",
                ".png" => "image/png",
                _ => "application/octet-stream"
            };
            return Results.File(full, type, Path.GetFileName(full));
        });
    }

    // ---- helpers -----------------------------------------------------------

    private static string Base(HttpContext ctx) => $"{ctx.Request.Scheme}://{ctx.Request.Host}";

    /// <summary>
    /// Markdown documents for assistants: text/markdown only when the caller asks for it
    /// (Accept), otherwise text/plain. The web readers of several assistants refuse
    /// text/markdown outright although the text is the same.
    /// </summary>
    private static IResult MarkdownText(HttpContext ctx, string text)
    {
        var accept = ctx.Request.Headers.Accept.ToString();
        var type = accept.Contains("text/markdown", StringComparison.OrdinalIgnoreCase) ? "text/markdown" : "text/plain";
        // LF everywhere: the texts are raw string literals, whose line ends follow the checkout (CRLF on Windows).
        return Results.Text(text.Replace("\r\n", "\n"), type + "; charset=utf-8");
    }

    /// <summary>Maps Power PDF's 3-letter resource codes (DEU, FRA, ...) to two-letter culture names.</summary>
    private static string MapHostLang(string code) => code.Length == 2 || code.StartsWith("zh-", StringComparison.OrdinalIgnoreCase)
        ? Services.Lang.Normalize(code) is var c2 && PackageValidator.AllLanguages.Contains(c2) ? c2 : "en"
        : code.Length > 2 && (code[2] == '-' || code[2] == '_')
        ? Services.Lang.Normalize(code) is var two && PackageValidator.AllLanguages.Contains(two) ? two : "en"
        : code.ToUpperInvariant() switch
    {
        "CHS" or "ZHS" or "ZH" => "zh-Hans",
        "CHT" or "ZHT" => "zh-Hant",
        "JPN" or "JAP" or "JA" => "ja",
        "KOR" or "KO" => "ko",
        "ARA" or "AR" => "ar",
        "DEU" or "GER" => "de",
        "FRA" or "FRE" => "fr",
        "ITA" => "it",
        "ESP" or "SPA" => "es",
        "NLD" or "DUT" => "nl",
        "PTB" or "POR" => "pt",
        "DAN" => "da",
        "FIN" => "fi",
        "NOR" => "nb",
        "SVE" or "SWE" => "sv",
        "PLK" or "POL" => "pl",
        "CSY" or "CZE" => "cs",
        "HUN" => "hu",
        "RUS" => "ru",
        "TRK" or "TUR" => "tr",
        _ => "en"
    };

    private static string DevkitRoot(IConfiguration config, IWebHostEnvironment env)
    {
        var root = config["Storage:Devkit"];
        return string.IsNullOrWhiteSpace(root) ? Path.Combine(env.ContentRootPath, "data", "devkit") : root;
    }

    /// <summary>True when <paramref name="full"/> lies INSIDE root (separator-aware prefix check).</summary>
    private static bool IsUnder(string root, string full)
    {
        var rootFull = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                       + Path.DirectorySeparatorChar;
        return full.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase);
    }

    private static IResult Unauthorized() => Results.Json(new
    {
        ok = false,
        error = new { code = "UNAUTHENTICATED", message = "Authentication required.", hint = "Send 'Authorization: Bearer ppak_...' with a personal token from your profile page, then call GET /api/me to verify." }
    }, statusCode: 401);

    private static IResult NotFound(string code, string message) => Results.Json(new
    {
        ok = false,
        error = new { code, message, hint = "Check GET /api/catalog for available packages and versions." }
    }, statusCode: 404);

    private static string GuideHtml(string title, string md) =>
        "<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">" +
        $"<title>{System.Net.WebUtility.HtmlEncode(title)}</title></head>" +
        "<style>@font-face{font-family:\"Red Hat Display\";font-weight:400;src:url(\"/fonts/RedHatDisplay-Regular.ttf\") format(\"truetype\")}</style>" + "<body style=\"font-family:'Red Hat Display',Arial,sans-serif;max-width:980px;margin:24px auto;padding:0 16px;color:#002854\">" +
        "<p>Full guide: <a href=\"/agent-guide\">/agent-guide</a> (Markdown: <a href=\"/api/agent-guide\">/api/agent-guide</a>).</p>" +
        "<pre style=\"white-space:pre-wrap;word-wrap:break-word;font:14px/1.5 Consolas,monospace\">" +
        System.Net.WebUtility.HtmlEncode(md) + "</pre></body></html>";

    /// <summary>{"reason": "..."} from a JSON body, or null.</summary>
    private static async Task<string?> ReasonAsync(HttpContext ctx)
    {
        try
        {
            using var doc = await JsonDocument.ParseAsync(ctx.Request.Body);
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("reason", out var r) && r.ValueKind == JsonValueKind.String
                ? r.GetString() : null;
        }
        catch (JsonException) { return null; }
    }

    private static IResult BundleInvalid(string message) => Results.Json(new
    {
        ok = false,
        error = new
        {
            code = "BUNDLE_INVALID",
            message,
            hint = "An upload package is a ZIP with exactly one .ppak and at most one source ZIP of the same version (make-ppak.ps1 -Source builds it); or upload the .ppak alone."
        }
    }, statusCode: 400);

    private static IResult BadUpload() => Results.Json(new
    {
        ok = false,
        error = new
        {
            code = "NO_PACKAGE",
            message = "No package data received.",
            hint = "Send the .ppak either as the raw request body (Content-Type: application/zip) or as multipart/form-data with a file field named 'package'. Example: curl -X POST -H \"Authorization: Bearer ppak_...\" --data-binary @my.ppak -H \"Content-Type: application/zip\" <base>/api/packages/validate"
        }
    }, statusCode: 400);

    /// <summary>Resolves the acting user from either auth scheme; null when unauthenticated or inactive.</summary>
    private static async Task<AppUser?> RequireUserAsync(HttpContext ctx, UserManager<AppUser> users)
    {
        var id = ctx.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (id is null) return null;
        var user = await users.FindByIdAsync(id);
        return user is { Status: UserStatus.Active } ? user : null;
    }

    private static async Task<AppUser?> TryUserAsync(HttpContext ctx, UserManager<AppUser> users)
    {
        if (ctx.User.Identity?.IsAuthenticated != true)
        {
            var result = await ctx.AuthenticateAsync(Auth.ApiTokenAuthHandler.Scheme);
            if (result.Succeeded) ctx.User = result.Principal;
        }
        return await RequireUserAsync(ctx, users);
    }

    private static bool TooManyUploads(HttpContext ctx, IMemoryCache cache) => UploadLimits.TooMany(ctx, cache);

    private static async Task<string?> SaveUploadAsync(HttpRequest request)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "ppak-" + Guid.NewGuid().ToString("N") + ".zip");
        if (request.HasFormContentType)
        {
            var form = await request.ReadFormAsync();
            var file = form.Files["package"] ?? form.Files.FirstOrDefault();
            if (file is null || file.Length == 0) return null;
            try
            {
                await using var fs = File.Create(tmp);
                await file.CopyToAsync(fs);
            }
            catch { TryDelete(tmp); throw; }
            return tmp;
        }
        if (request.ContentLength is null or 0) return null;
        try
        {
            await using (var fs = File.Create(tmp))
                await request.Body.CopyToAsync(fs);
        }
        catch
        {
            TryDelete(tmp);   // aborted or oversized upload: no 220 MB leftovers in TEMP
            throw;
        }
        if (new FileInfo(tmp).Length > 0) return tmp;
        TryDelete(tmp);
        return null;
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch { /* temp cleanup is best effort */ }
    }

    /// <summary>A delivery template as the API shows it (S1.13.0).</summary>
    private static object TemplateJson(TemplateService.View v, System.Security.Claims.ClaimsPrincipal user, string userId) => new
    {
        id = v.Template.Id, name = v.Template.Name, description = v.Template.Description, restrictCatalog = v.Template.RestrictCatalog,
        owner = v.Owner, canEdit = TemplateService.CanEdit(user, v.Template, userId), customers = v.Customers,
        createdAt = v.Template.CreatedAt, updatedAt = v.Template.UpdatedAt,
        items = v.Items.Select(i => new { id = i.Id, packageId = i.PackageId, version = i.Version, mode = i.Version is null ? "latest" : "fixed" }),
    };

    public static async Task<List<object>> CatalogAsync(AppDbContext db, bool includeBeta, string baseUrl,
                                                         List<CustomerService.Granted>? grants = null, PackageSigning? signing = null,
                                                         List<CustomerService.TestGrant>? tests = null, bool clientOnly = false, bool restricted = false)
    {
        tests ??= new();
        if (signing is not null) await signing.EnsureLoadedAsync();
        // S2.0.6: the light rows from memory (LightVersions)
        // S2.8.0: add-ons out of service are not offered (the developer's test code still gets them, to test a fix)
        var suspended = await Services.GitScan.SuspensionService.IdsAsync(db);
        var all = (await AddonStore.Web.Data.LightVersions.AllAsync(db))
            .Where(v => (v.Status == VersionStatus.Live || (includeBeta && v.Status == VersionStatus.Beta)) && !suspended.Contains(v.PackageId)).ToList();
        var cmp = new SemVerComparer();
        var result = new List<object>();
        var ownerRows = await db.Packages.Include(p => p.Owner).ToListAsync();
        var owners = ownerRows.ToDictionary(p => p.Id, p => Services.CatalogUi.PublicName(p.Owner));
        var ownerMails = ownerRows.ToDictionary(p => p.Id, p => Services.CatalogUi.PublicEmail(p.Owner));
        var pkgs = ownerRows.ToDictionary(p => p.Id);
        var known = await db.Categories.ToDictionaryAsync(c => c.Slug);
        var ratingSums = await FeedbackService.SummariesAsync(db);
        // Share page slugs over live and beta ids, the same set /a/{slug} resolves against.
        var slugIds = (await db.PackageVersions.Where(v => v.Status == VersionStatus.Live || v.Status == VersionStatus.Beta)
            .Where(v => db.Packages.Any(p => p.Id == v.PackageId && p.Visibility != "private"))
            .Select(v => v.PackageId).Distinct().ToListAsync()).Where(i => i != SubmissionService.ClientPackageId).ToList();
        // a customer whose catalog is limited to its deliveries (S1.12.0): its codes hide the public catalog
        foreach (var group in all.GroupBy(v => v.PackageId).OrderBy(g => g.Key))
        {
            var live = group.Where(v => v.Status == VersionStatus.Live)
                .OrderByDescending(v => v.Version, cmp).FirstOrDefault();
            var beta = group.Where(v => v.Status == VersionStatus.Beta)
                .OrderByDescending(v => v.Version, cmp).FirstOrDefault();

            var pick = live;
            var channel = "live";
            if (includeBeta && beta is not null && (live is null || cmp.Compare(beta.Version, live.Version) > 0))
            {
                pick = beta;
                channel = "beta";
            }
            if (pick is null) continue;
            if (clientOnly && pick.PackageId != SubmissionService.ClientPackageId) continue;   // license mode switched off (S1.7.0)
            if (restricted && pick.PackageId != SubmissionService.ClientPackageId) continue;
            if (pkgs.GetValueOrDefault(pick.PackageId)?.Visibility == "private") continue;
            if (grants?.Any(g => g.Package.Id == pick.PackageId && CustomerService.Pick(g, includeBeta).Version is not null) == true) continue;
            if (tests.Any(t => t.Package.Id == pick.PackageId)) continue;
            result.Add(Entry(pick, channel, null));
        }
        var delivered = new HashSet<string>(tests.Select(t => t.Package.Id));
        foreach (var g in grants ?? new())
        {
            var (v, ch) = CustomerService.Pick(g, includeBeta);
            if (v is not null && !suspended.Contains(v.PackageId) && delivered.Add(v.PackageId)) result.Add(Entry(v, ch, g.Customer.Name));
        }
        foreach (var t in tests) result.Add(Entry(t.Version, t.Channel, t.Label));   // developer test code (S1.6.0)
        return result;

        object Entry(PackageVersion pick, string channel, string? customer)
        {
            using var doc = JsonDocument.Parse(pick.ManifestJson);
            var root = doc.RootElement;
            var pkg = pkgs.GetValueOrDefault(pick.PackageId);
            var isPrivate = pkg?.Visibility == "private";
            return new
            {
                id = pick.PackageId,
                name = ParseOrNull(pkg?.NameJson) ?? CloneOrNull(root, "name"),
                description = ParseOrNull(pkg?.DescriptionJson) ?? CloneOrNull(root, "description"),
                category = Services.CatalogUi.EffectiveCategory(pkg, root, known),
                author = Services.CatalogUi.EffectiveAuthor(pkg, root, owners.GetValueOrDefault(pick.PackageId, pick.SubmittedBy)),
                contactEmail = Services.CatalogUi.EffectiveContact(pkg, root, ownerMails.GetValueOrDefault(pick.PackageId, "")),
                version = pick.Version,
                channel,
                changelog = pick.Changelog,
                minPowerPdfVersion = Services.MinHost.Effective(pkg, pick),   // S2.5.0: the admin's minimum wins
                sha256 = pick.Sha256,
                sizeBytes = pick.SizeBytes,
                downloads = pick.Downloads,
                rating = ratingSums.GetValueOrDefault(pick.PackageId) is { } rs ? new { average = rs.Average, count = rs.Count } : null,
                screenshots = ScreenshotService.Count(pick.ManifestJson),
                pageUrl = pick.PackageId == SubmissionService.ClientPackageId || isPrivate ? null
                    : $"{baseUrl}/a/{ShareService.Slug(pick.PackageId, slugIds)}",
                downloadUrl = $"{baseUrl}/api/packages/{pick.PackageId}/{pick.Version}/download",
                iconUrl = $"{baseUrl}/api/packages/{pick.PackageId}/icon?v={Uri.EscapeDataString(pick.Version)}",
                zxtName = ZxtNameOf(root),
                ui = Services.CatalogUi.IsNoUi(root) ? "none" : "ribbon",
                customer,
                signature = signing?.Sign(pick.PackageId, pick.Version, pick.Sha256, ZxtNameOf(root)),
                featured = !isPrivate && pkg?.FeaturedAt is not null,   // start page highlight (S1.16.0)
                connections = ConnectionsJson(Connections.From(pkg?.ProvidersJson, root)),   // "connects to" (S1.19.0)
            };
        }
    }

    /// <summary>
    /// Private packages (S0.14.0) are visible to their owner, admins and
    /// reviewers, and to clients whose customer code unlocks a delivery of
    /// them (a given version only when a delivery stage hands it out).
    /// Everyone else gets 404, so the package's existence is not revealed.
    /// </summary>
    private static async Task<bool> MayAccessAsync(HttpContext ctx, string packageId, AppDbContext db, UserManager<AppUser> users,
                                                   CustomerService customers, string? version = null)
    {
        var pkg = await db.Packages.AsNoTracking().FirstOrDefaultAsync(p => p.Id == packageId);
        if (pkg is null || pkg.Visibility != "private") return true;
        var u = await TryUserAsync(ctx, users);
        if (u is not null && (pkg.OwnerId == u.Id || ctx.User.IsInRole("Admin") || ctx.User.IsInRole("Reviewer"))) return true;
        return version is null ? await customers.MaySeeAsync(ctx, pkg) : await customers.MayDownloadAsync(ctx, pkg, version);
    }

    /// <summary>"connects to" in the JSON catalog (S1.19.0); null when the version declares nothing and no provider is set.</summary>
    private static object? ConnectionsJson(Connections c) => !c.Declared && c.Providers.Count == 0 ? null : new
    {
        providers = c.Providers.Select(p => new { name = p.Name, website = p.Website.Length > 0 ? p.Website : null }),
        services = c.Services.Select(s => new { name = s.Name, host = s.Host, data = s.Data }),
        offline = c.Offline,
    };

    /// <summary>Base name of the x64 binary ("SmartBookmarks" for x64/SmartBookmarks.zxt).</summary>
    public static string ZxtNameOf(JsonElement manifest) =>
        manifest.TryGetProperty("files", out var f) && f.ValueKind == JsonValueKind.Object &&
        f.TryGetProperty("x64", out var x) && x.ValueKind == JsonValueKind.String
            ? Path.GetFileNameWithoutExtension(x.GetString() ?? "") : "";

    private static JsonElement? CloneOrNull(JsonElement root, string name) =>
        root.TryGetProperty(name, out var el) ? el.Clone() : null;

    private static JsonElement? ParseOrNull(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { using var d = JsonDocument.Parse(json); return d.RootElement.Clone(); }
        catch (JsonException) { return null; }
    }
}

public record AppVersion(string Value);

/// <summary>POST /api/packages/{id}/rating</summary>
public record RatingBody(string? InstallId, int Stars, string? Version);
/// <summary>POST /api/packages/{id}/feedback</summary>
public record FeedbackBody(string? InstallId, string? Kind, string? Message, string? Email, string? Version, string? Log,
                           List<IssueService.AttachmentIn>? Attachments = null);
/// <summary>PATCH /api/packages/{id}/feedback/{fid}</summary>
public record FeedbackStatusBody(string? Status);
/// <summary>PATCH /api/feedback/{id} (S1.1.0); assignedTo "" clears the assignment.</summary>
public record FeedbackPatchBody(string? Status, string? AssignedTo);
/// <summary>POST /api/feedback/{id}/notes (S1.1.0)</summary>
public record FeedbackNoteBody(string? Text, bool? Reply);

/// <summary>POST/PATCH /api/customers[/{cid}] (S0.14.0)</summary>
public record CustomerBody(string? Name, string? ContactName, string? ContactEmail, string? Language, string? Note, string? Status, bool? WithCode,
                           bool? RestrictCatalog = null);
public record TemplateItemBody(string? PackageId, string? Version);
public record TemplateBody(string? Name, string? Description, bool? RestrictCatalog, List<TemplateItemBody>? Items);
public record AssignBody(int? TemplateId);
/// <summary>POST /api/customers/{cid}/codes: deliveryId null = code for all deliveries of the customer</summary>
public record CodeBody(int? DeliveryId, int? TransitionDays, string? Code = null);
public record PageBody(string? Slug, bool? Enabled, bool? ShowCode, string? Intro);   // S2.8.6
public record StageBody(string? Mode, string? Version);
/// <summary>POST /api/customers/{cid}/deliveries and PATCH /api/deliveries/{did}</summary>
public record DeliveryBody(string? PackageId, StageBody? Beta, StageBody? Live, DateTime? StartsAt, DateTime? EndsAt,
                           bool? ClearDates, string? Status, bool? OwnCode, int? MaxInstalls = null);   // MaxInstalls: 0 = unlimited (S1.4.2)
/// <summary>POST /api/deliveries/release (S1.4.2)</summary>
public record ReleaseBody(string? PackageId, List<string>? Packages);
