<div align="center">

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/img/tungsten-logo-white.svg">
  <img src="docs/img/tungsten-logo-navy.svg" alt="Tungsten Automation" width="320">
</picture>

# Add-on Store for Tungsten Power PDF

**A private plugin store for Tungsten Power PDF.**
Publish `.ppak` plugin packages through a reviewed pipeline; end users browse
and install them with one click from an *Add-on Store* ribbon inside Power PDF.

[![Deploy to Azure](https://aka.ms/deploytoazurebutton)](https://portal.azure.com/#create/Microsoft.Template/uri/https%3A%2F%2Fraw.githubusercontent.com%2Fmnimtz%2Fpluginstore-powerpdf%2Fmain%2Finfra%2Fazuredeploy.json)

![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4?style=flat-square)
![C++ /MFC client](https://img.shields.io/badge/client-C%2B%2B%20%2F%20MFC%20.zxt-00A0FB?style=flat-square)
![i18n](https://img.shields.io/badge/i18n-16%20European%20languages-00EB86?style=flat-square)
![Brand](https://img.shields.io/badge/design-Tungsten%20Brand%20Book-002854?style=flat-square)
![License: MIT](https://img.shields.io/badge/license-MIT-brightgreen?style=flat-square)

<img src="docs/img/web-catalog.svg" alt="The Add-on Store web catalog" width="760">

</div>

---

## Why

The Add-on Store consolidates Power PDF extensions in one place. Anyone who
builds a plugin with the Plugin SDK can offer it here centrally: it passes
automatic quality checks and a review, and users find, install and update it
directly inside Power PDF.

## How it works

```
 Developer (+ AI assistant, API token)       Admin                 End user
        │                                      │                       │
        │ POST /api/packages/validate          │ review queue          │ Add-on Store ribbon
        │ POST /api/packages                   │ approve / reject      │ browse · install · update
        ▼                                      ▼                       ▼
  ┌──────────────────────────────────────────────────────────────────────────┐
  │   Add-on Store server · Azure Web App · SQLite + packages on /data      │
  │                                                                          │
  │   submitted ──(automatic checks)──▶ BETA channel ──(approval)──▶ LIVE    │
  └──────────────────────────────────────────────────────────────────────────┘
```

| | |
|---|---|
| 🏪 **End users never see this server** | The catalog is read anonymously by the Add-on Store ribbon add-on. Accounts exist only for plugin developers and admins; registration is an access *request* that an admin approves. Roles: **Developer** (uploads and maintains own add-ons; called "User" before S0.9.0), **Reviewer**, **Admin**. |
| 🔍 **Every upload is validated** | Manifest schema, SemVer monotonicity, x64 + ARM64 PE checks, debug-runtime detection, import-table scan, SHA-256 verification, ribbon governance, reserved names, layout and localization pitfalls. Every finding carries a stable `code` and a concrete `hint`. |
| 🗄️ **Source code escrow** | After every upload the agent also sends the source code of that version. It is checked (credentials, GPL/AGPL, build output), stored next to the version, visible to admins only and part of every backup; by default a version cannot be approved without it. |
| 🔁 **Source round trip for admins** | An admin (or their AI assistant) fetches an add-on's stored source (`GET /api/packages/{id}/source/latest`), changes it, publishes a higher version for the original owner together with the changed source (one upload package), so the store holds matching source for every version. Steps in the agent guide and SKILL.md. |
| 🔗 **Share links for sales** | Every add-on has its own public page `/a/<short name>` (e.g. `/a/smartbookmarks`; the full id works too) with icon, description, what's new, the "Install in Power PDF" button, the client download and a share box: copy the link or open a prepared email in the page's language. Link previews in Teams/Outlook show name, description and icon (Open Graph). An optional `?ref=<short name>` attributes page views, install clicks and client downloads to the person who shared the link (reports, "Shared links"); link-preview bots are not counted. Catalog cards have a "Share link" button; the JSON catalog carries `pageUrl`. |
| ⭐ **Ratings, problem reports, screenshots** | Users rate add-ons (1 to 5 stars, one rating per installation, anonymous install id) and send problem reports or comments from the store window inside Power PDF, optionally with a reply address and a log excerpt. The average shows on catalog cards, add-on pages and in the client; reports reach the owner by email and are listed on the plug-in page and via `GET /api/packages/{id}/feedback` (owner/admin, so an AI assistant can work through them). Packages may carry up to 6 screenshots with captions (manifest `screenshots`), shown as a gallery on the website and in the client. |
| 🤖 **AI assistant (optional)** | Off by default; an admin picks Claude (official Anthropic SDK) or Gemini, enters the key (encrypted with the server's data protection keys), clicks "Connect and load models" and then chooses the model from the list the provider offers for that key (loaded live), switches each part on and runs a test request: problem reports are sorted in the background (category, urgency, summary in English and German, reply draft, duplicate hint); reviewers get a review aid per version (what changed against the previous version, does the changelog match, concerns such as new hosts or third-party code, a recommendation), on request or automatically, in any of the 16 store languages (automatic ones in the language set by the admin; a viewer whose UI language differs can recreate it in theirs); visitors and the store window search by need ("split scanned invoices by barcode") with a reason per hit. Never sent: email or IP addresses, log excerpts, accounts; changed source lines only with an extra option. Daily request limit, connection test, every change audited. Without AI the plain word search answers. |
| 🔏 **Signed catalog** | Every catalog entry is signed by the server (ECDSA P-256 over id, version, SHA-256 and binary name; TSV column 21, JSON `signature`, key at `/api/signing-key`). Clients 0.7.1+ install only packages signed with a key they trust (built in, or HKLM policy `TrustedSigningKeys`), so a changed server address in the user profile cannot deliver foreign packages. Key: App Setting `Signing__PrivateKeyPem`, else created once and stored encrypted in the database. |
| 🛡️ **Admin safeguards** | Backups download with the data protection key ring encrypted by a password (AES-256-GCM, PBKDF2) or without it; optional four-eyes rule (nobody approves a version they uploaded or own); first-run setup needs a one-time token from the server log or `data/setup-token.txt` (24 h). |
| 🏢 **Customer deliveries** | Register "Customers": developers and admins create customers, deliver add-ons (also private ones that never appear in the catalog) with a beta and a live stage each ("newest", fixed version or off; "Make live" moves the tested beta version to all workstations), an optional period, pause or end. Codes per customer (all its deliveries) and per delivery, shown any time to the people who manage the customer, replaced with a transition period or revoked. Clients send codes only in the `X-Customer-Code` header; private add-ons answer 404 to everyone else; brute-force protection per address. The customer page offers private add-ons only and can delete the customer with its codes and deliveries (also `DELETE /api/customers/{cid}`); new customers are created behind a "New customer" button; the plug-in list shows each add-on's visibility with a switch (public / private, with confirmation), and `GET /api/packages/{id}` reports it; `make_ppak.py` takes `"visibility": "private"` from the spec so a customer add-on is private from its first upload. Developers manage their own customers and may deliver every add-on, also other developers' private ones (the owner is informed by email); admins are informed by email. |
| 🔖 **Bookmarks and shortcuts** | The Power PDF symbol of the original Tungsten Power PDF lockup (`/img/tungsten-power-pdf-icon.svg`, only the viewBox differs from the brand file) as favicon (16/32/48), Apple touch icon and web-app icon (`/site.webmanifest`, localized name, white brand colours); page titles in the visitor's language ("Add-on Store für Tungsten Power PDF", sub pages "<page> · Add-on Store für Power PDF"); meta description and an Open Graph preview card (`/img/social-card-2026.png`) for links in Teams, Outlook and messengers. |
| 📊 **Reports** | Admin tab with downloads per add-on (ranking, trend against the previous period, share, sparkline), downloads and store-window openings per day, week or month, client versions in use, Power PDF and Windows versions, architecture (x64/ARM64), client languages, download sources, countries, cities and network operators (IP geolocation by DB-IP, CC BY 4.0), submissions and review times, developers and versions without source. A navigation on the left splits the report into sections (overview, add-ons, shared links, clients, locations, submissions, developers, source code, IP address logging); long lists are paged with 25, 50 or 100 rows per page, and the IP requests are paged in the database. The same paging applies to the audit log (paged in the database), users, open invitations and accounts awaiting approval, plug-ins (filter chips and search keep the rows per page), customers with their codes and deliveries, API tokens, versions, problem reports, Send to reports, the add-ons in Insights, the domains in the inventory and the public catalog (in the browser, on top of search and category filter). Filters for period, add-on, country and source; report language selectable (16 languages); CSV export and a print view for "Save as PDF" with all sections. **Settings → Reset statistics** deletes collected test data (downloads and usage, shared links, stored IP addresses, optionally ratings and problem reports) after an automatic safety backup, so the reports count from a chosen point on; add-ons, accounts, customers and the audit log stay. |
| 🕵️ **IP address logging (optional, GDPR)** | Off by default. Daily counters never store the IP address itself. An admin can switch on per-request logging (IP, host name, location, network, user agent) in the settings after a one-time GDPR confirmation (who and when is kept and audited), with a retention period (1 to 730 days, deleted automatically) or, after a second explicit choice, permanent storage; one button deletes all stored IP addresses. Every export is audited. |
| 🏷️ **Growing categories** | Every upload names a category. If none fits, the upload may propose a new high-level one (16 languages); the server rejects names that are too close to an existing category, too specific or beyond the limit, and creates it on submission. Admins merge or delete categories. |
| ✏️ **Editable catalog entry** | Owners and admins correct name, description (16 languages), author and contact on the server or via `PATCH /api/packages/{id}`, without a new version; the Power PDF client shows the change immediately. |
| 🧪 **Beta channel** | Versions that pass all automatic checks become instantly installable for users who enabled the beta option in Power PDF, while an admin reviews them for the live store. |
| 🤖 **Agent-friendly API, any assistant** | `GET /api/agent-guide` teaches any AI assistant (Claude, ChatGPT, Gemini, Copilot or your own agent) the full workflow with zero prior knowledge. Vendor-neutral entry points: `/llms.txt`, an OpenAPI 3.1 description at `/api/openapi.json` (ChatGPT custom GPT actions, Gemini function calling, Postman, code generators) and an `AGENTS.md` at `/api/agents-md` for coding assistants (Codex, Copilot, Cursor, Gemini CLI); the Claude Code skill is one more option. Plain HTTPS, bearer token, JSON. Personal tokens let the assistant validate, fix and submit packages in a loop until the report is green. CI fails when a route is missing from the OpenAPI document. |
| 📜 **Audit trail** | Registrations, approvals, tokens, submissions (version + changelog are mandatory), reviews and downloads are recorded and searchable. |
| 💾 **Backup and restore** | One click downloads a full backup (database including usage counters and stored IP events, packages and source code, avatars, developer kit); restore checks the archive, refuses to lock out the acting admin, keeps an automatic safety backup of the previous state, unpacks everything next to its target before anything is replaced (a damaged archive or a full disk puts the previous state back automatically), asks before a backup without key ring is restored on a server that cannot read its signing key, and upgrades an older backup to the current schema right away. The geolocation databases (data/geo) are not backed up; the server downloads them again. **Automatic backup** (S0.18.0) to Azure Blob Storage: one access key (connection string or SAS URL), a passphrase that encrypts the whole backup before it leaves the server (AES-256-GCM in chunks, PBKDF2-SHA256), time and weekdays in the server time zone, how many backups to keep; "Back up now", connection test, restore straight from the container or from a downloaded .psbak file, email to the admins when a run fails. |
| ✉️ **Notifications** | Email via Resend with a test button (free recipient); admins choose which events send mail: access requests, submissions, client releases, and for authors upload receipts, approval or rejection, withdrawn or restored versions and catalog changes by an admin. Authors can opt out in their profile. Every sent or failed mail is in the audit log. |
| 🗂️ **Plug-in management** | One compact overview (admins: all plug-ins, authors: their own) with search and filters (awaiting approval, live, beta, private, not in the store) and a visibility switch per plug-in; a details page per plug-in to approve, reject, withdraw or restore versions, set a live version back to beta (admins; it needs approval again), take a plug-in out of the store and edit its catalog entry. |
| 📱 **Phone-ready** | Menu button and card layout on small screens; the whole portal works on a smartphone. |
| 🛡️ **Licenses, legal and privacy** | Every upload carries a mandatory, truthful compliance statement (`thirdParty` components with SPDX licenses, `complianceAudit` with the external services a plugin contacts). The server verifies independently: copyleft and known-library signatures in binaries, credentials and key files, hosts compiled into the code, third-party brand names. Only MIT/BSD/Apache-2.0 code passes without review; GPL/AGPL/LGPL fails. |
| ⚖️ **Disclaimer** | Landing page, a dedicated disclaimer page and the Power PDF client state that plugins come from independent authors, without warranty or official support, and that Tungsten Automation accepts no liability. |
| 🌍 **21 Power PDF languages** | The 16 European ones plus Simplified and Traditional Chinese, Japanese, Korean and Arabic (right to left); auto-detected from the browser (including `no`/`nn` for Norwegian, `zh-CN`/`zh-TW`), manually switchable, with localized catalog texts straight from the package manifests. |

## Deploy in one click

Press **Deploy to Azure** above and fill in one required parameter:

| Parameter | Default | Meaning |
|---|---|---|
| `siteName` | *(required)* | Globally unique name → `https://<siteName>.azurewebsites.net` |
| `sku` | `B1` | ~13 USD/month, always-on. `F1` is free but sleeps when idle. |
| `containerImage` | `ghcr.io/mnimtz/pluginstore-powerpdf:latest` | Pin a version tag for reproducible deployments |
| `tz` | `Europe/Berlin` | IANA timezone |

The template provisions a Linux App Service running the GHCR container plus a
storage account with a file share mounted at `/data` (SQLite database, plugin
packages, developer kit). No connection strings, no secrets to manage.

**Deployment fails with "SubscriptionIsOverQuotaForSku"** (B1 VMs: limit 0):
the Azure subscription has no App Service quota in that region yet. Request a
quota of 1, pick another region or size, or use a company subscription; step by
step in [docs/azure-quota.md](docs/azure-quota.md).

**First run:** open the site, the setup wizard creates the first administrator
account. Colleagues use *Request access* on the login page; admins approve on
the Users page.

**Email notifications** via [Resend](https://resend.com): enter the API key
and sender on the admin **Settings** page (or as app settings
`Email__ResendApiKey` / `Email__From`), use **Send test email** to check the
setup, and choose which events send mail. Without a key the app runs
normally; skipped mails are recorded in the audit log.

**Sign in with Microsoft (optional):** admin **Settings → Sign in with Microsoft**
shows the redirect URI to copy into a new Entra app registration (single tenant,
platform Web), takes the application (client) ID, the directory (tenant ID or a
verified domain) and a client secret (stored encrypted, never shown again), tests
them against Microsoft without saving, and switches the *Sign in with Microsoft*
button on the login page on or off at once, without a restart. No optional claims
or API permissions are needed. The app settings `Entra__ClientId`,
`Entra__ClientSecret`, `Entra__TenantId` (or `Entra__Authority`) and
`Entra__AllowedTenants` still work and take precedence (the page then shows them
read-only). OpenID Connect, code flow with PKCE, callback `/signin-oidc`. A
Microsoft sign-in with the address of an existing account is linked to that
account, never a second one; a new address becomes an access request like
*Request access*; personal Microsoft accounts and guests are refused. Setup guide
(German): [docs/entra-setup.md](docs/entra-setup.md).

**Backup and restore:** admin **Settings → Backup and restore**. Store backup
files like passwords: they contain password hashes and settings. For automatic
backups, paste the connection string of an Azure storage account (Azure portal:
storage account → Access keys → Connection string) or a SAS URL under
**Automatic backup**, set a passphrase (keep it outside the server), time and
weekdays; the page has a short guide. Restore works straight from the container
or from a downloaded `.psbak` file with the passphrase. Disaster recovery on a new server: run the
first-run setup, enter the same access key and passphrase, restore from the
container, then sign in with an admin account from the backup.

## The Power PDF client

The `client/` folder holds the **Add-on Store ribbon add-on** (C++/MFC `.zxt`,
built with the Power PDF Plugin SDK):

- Adds its own **Store** ribbon tab (client 1.1.0+; before: a group on the shared tab).
- **Modern store window** (client 0.4+): cards with icon, status and one-click
  action, search, category chips and a detail panel, rendered by Microsoft
  WebView2 from a page compiled into the plug-in (`client/ui/store.html`). Data
  is inserted as text only; the page cannot navigate or load anything external.
  Without the WebView2 runtime, or with `ClassicUI = 1` (HKCU or the HKLM
  policy key), the classic list dialog opens instead.
- **Restart and self-update** (client 0.4.1+/0.4.2+): after an install or
  removal Power PDF closes and a helper starts it again. Updating the store
  client asks once, closes Power PDF, installs the new MSI with a progress
  bar (one UAC prompt) and starts Power PDF again, also when the installation
  was cancelled. Helper steps are logged to `%TEMP%\PluginStore.log`, the MSI
  log to `%TEMP%\AddonStoreUpdate.log`.
- **Ratings, problem reports, screenshots** (client 0.5.0+): stars on every
  card, the user's own rating (installed add-ons, one per installation; a
  random install id in HKCU, only a per-package hash reaches the server),
  "Report a problem" with an optional reply address and log excerpt, and a
  screenshot strip with enlarged view in the detail panel.
- **Update badge, search by need, customer code** (client 0.6.0+): about
  15 s after Power PDF starts (and after the store window closes) the client
  reads the catalog in the background and puts an amber dot on the ribbon
  button when the store client or an installed add-on has a NEWER version
  (an older catalog version is never offered). Enter in the search box asks
  the server's search by need. A customer code (store window, button *Customer code*, or policy
  `CustomerCode`) is sent as `X-Customer-Code` and unlocks add-ons delivered
  to that customer; they show a "For <customer>" label.
- **Hardened installation** (client 0.6.0+): catalog fields are validated
  (id, version, SHA-256, binary name, URLs); WinHTTP follows no redirects and
  uses TLS 1.2 or newer; downloads stop at the announced size. The elevated
  step runs `%SystemRoot%\System32\...\powershell.exe` with the script in
  memory (`-EncodedCommand`, no script file), copies the package into an
  admin-only staging folder under `Plug-Ins`, checks the hash there again and
  only then unpacks it. The self-update helper checks the hash again before
  it starts `msiexec.exe` by full path.
- **Signed packages, responsive window** (client 0.7.1+): the client installs
  only catalog entries signed by a trusted store key (built in: the store
  instance and an offline recovery key; HKLM policy `TrustedSigningKeys` adds
  keys of a company's own instance, `AllowUnsigned = 1` switches the check off
  for test servers; nothing in HKCU can add a key). Network work of the store
  window (catalog, icons, screenshots, ratings, reports, search, install and
  removal) runs on worker threads. The self-update copies the package into an
  admin-only staging folder under `Plug-Ins`, checks the hash there and runs
  the MSI from there (one UAC prompt).
- **Usage statistics** (client 0.4.2+): the client's user agent carries its
  version, the Power PDF and Windows version and the native architecture
  (x64/arm64), e.g. `AddonStore-PowerPDF/0.4.2 (PowerPDF 15.1.0.555; Windows
  10.0.26200; arm64)`. Technical data only, used for the admin reports.
- Lists the catalog with localized names, changelogs, installed versions and
  update status; installs with SHA-256 verification and a single UAC prompt.
- Drops each package's `manifest.json` next to the plugin, so updates are
  detected for every plugin, including MSI-deployed ones.
- Options page under *File → Options → Add-on Store*: server URL (defaults to
  your instance, enforceable via HKLM policy) and the beta-channel switch.
- **One firewall rule is enough:** catalog, downloads and self-updates use
  HTTPS (port 443) to the configured store host only, through the system proxy.
  The client refuses plain HTTP (except localhost for development) and any
  other host, whatever the catalog says. With the built-in address the rule
  needs two names: `addon.power-pdf.de` and `ppdf-store.azurewebsites.net`
  (the second address, see below).
- **Second store address** (client 1.9.17+): with the built-in address (no
  `ServerUrl` policy, no other address in the options; a user value equal to
  the built-in address counts as built-in) a request that fails on
  `https://addon.power-pdf.de` is sent once more to the store's Azure address
  `https://ppdf-store.azurewebsites.net`. "Fails" means no connection, a TLS or
  certificate error, a dropped answer, or an HTTP error while `GET /api/ping`
  of that host does not answer `"name":"pluginstore-powerpdf"`. The client
  switches only after the other host passed that ping, stays on it for the
  running Power PDF and asks the main address again every 10 minutes (pings
  wait 5 s at most). A POST that may have reached the store (no answer after
  sending) is never sent twice. HTTPS with certificate checks, the catalog
  signature and the package hashes stay as they are on both hosts; any other
  host stays refused. The log (`%TEMP%\PluginStore.log`) says when the client
  switches and back. Background: on Nov 10, 2026 the DNS name pointed at a
  foreign web server for a while and every client lost the store, although
  the Azure address kept answering.
- **"Install in Power PDF" buttons** on the catalog website: the MSI registers
  the `addonstore://` URL scheme with a small helper (`AddonStoreLink.exe`) that
  passes a validated package id to the client; Power PDF opens the store dialog
  with that add-on selected and asks before installing. A website can only open
  the dialog, never install anything by itself.
- The first browser download of the unsigned MSI may trigger Windows SmartScreen
  ("More info" → "Run anyway"); the landing page explains this. Updates and
  plug-ins installed from the client are not affected.
- A fresh MSI installation (not an update) clears leftovers of removed plugins
  from the shared *Enhanced Features* tab once per user; installed plugins add
  their groups again on their next start.
- **Accessibility tab** (client 2.3.1+, server S2.8.3): for an installed add-on whose manifest says `"ribbonTab": "accessibility"` (approved by the server, see Ribbon governance) `fplayout::EnsureAccessGroup` (`client/common/layoutpatch.h`) puts its group into Power PDF's own `tool::accessibility` tab right after `group::accessibility::fonts` (at the end of the tab without it), rebuilt from checked atoms like every add-on group, and takes it off the shared tab (update from a version that was there). On uninstall `RemoveGoneFromAccessTab` takes groups of add-ons that are gone out of that tab again (an add-on switched off stays); Power PDF's own groups are never touched. Without that tab in the profile the group goes to the shared tab. The manual ZIP (`AddonSetup.ps1`) does the same. Tests: `client/tests/layout_access_test.cpp`.
- **Out of service** (client 2.3.0+, server S2.8.0): 30 seconds after the start and every 4 hours the client reads `GET /api/suspended?format=tsv` (only an answer with the header line `# hash<TAB>level<TAB>reason` counts; anything else, like a proxy page, changes nothing). For an installed add-on at level `disabled` it asks to switch it off: one elevated step renames `Plug-Ins\<zxt>.zxt` to `<zxt>.zxt.suspended` (a loaded DLL can be renamed), manifest, data folder and settings stay. When the add-on is no longer listed (or only paused) it offers to switch it on again. Off and on for several add-ons share one UAC prompt; a declined prompt is asked again in the next session. Install and uninstall move a leftover `.zxt.suspended` aside. The store window shows a banner with the state and a button. Logic in `store/suspendcore.h` (tested in `client/tests/suspend_tests.cpp`), the rest in `store/suspend.cpp`.
- **Operating mode badge** (client 2.2.0+, server S2.4.0/S2.6.0): the store window shows the server's mode next to the title: a red "Beta" pill, a yellow "Maintenance" pill with a wrench plus a notice that ratings and reports pause while installing and updating keep working, a blue "Test" pill with a flask. The client reads `serverMode` from `GET /api/client/access` (start, every 4 h) and `GET /api/ping` (each time the window opens or refreshes), keeps it in HKCU `ServerMode` and ignores unknown values (`store/servermode.h`, tested in `client/tests/servermode_tests.cpp`). In beta the notes start with the beta conditions.
- **Central help** (client 2.1.0+): one help window for every installed add-on
  and the store itself, opened with *Help* (own group `FeaturePack::AddonStoreHelp`,
  the last group of the shared *Enhanced Features* tab), with *Help*/F1 in the
  store window, and by add-ons through the HFT `TungstenAddonHelp` version 1
  (`client/common/addonhelp.h`, selector 1 `ShowHelp(addonId, topic)`, 0 = no help
  here; the helper `addonhelp_client.h` falls back to the add-on's own HTML in the
  browser). Sources: `Plug-Ins\<Name>\docs\help\help.json` (format
  `tungsten-addon-help` version 1, its `addon` must equal the id in the add-on's
  `manifest.json`) plus `<lang>.html` (UI language, else `en`). Search while typing
  over all helps (several words, no case, no accents), results with add-on, chapter,
  excerpt and highlights. Untrusted content: size limits (4 MB per page, 2 MB per
  picture), no reparse points, an allow list in C++ (`client/store/helpcore.h`) and
  again in the page, strict CSP; https links open in the default browser, never in
  the window. The window has no owner, so add-ons may call it from modal dialogs.
  The client's own help is built from `client/docs/manual/*.src.html` by
  `python -I client/docs/manual/build_help.py` into `client/docs/help` (installed by
  the MSI into `Plug-Ins\PluginStore\docs\help`).

End users install it with the MSI from the store's landing page
(`/download/pluginstore.msi`); afterwards the client offers its own updates.

### Deploying the client in companies

The MSI installs per machine and runs silently, best as its own step right
after Power PDF (Intune, SCCM, GPO, scripts):

```bat
msiexec /i PluginStore-<version>.msi /qn /norestart /l*v "%TEMP%\AddonStore.log"
```

- Requires Power PDF to be installed first (the MSI finds it via App Paths or
  `HKLM\SOFTWARE\Kofax\PDF`). Installing before Power PDF was ever started is
  fine: the layout is merged on the first start.
- Preconfigure for all users under
  `HKLM\SOFTWARE\Kofax\PDF\Tungsten Power PDF\PluginStore\Policies\Store`:
  `ServerUrl` (REG_SZ, locks the URL; from client 1.9.17 on it also switches
  the second store address off), `BetaChannel` (DWORD), `LockPage`
  (DWORD 1 locks the options page), `ClassicUI` (DWORD 1),
  `DisableInstall` (DWORD 1: browse only, no install or removal; client
  0.4.3+), `DisableSelfUpdate` (DWORD 1: no store-client update from the
  store, for IT-managed MSI rollouts; client 0.4.3+), `CustomerCode` (REG_SZ,
  sets and locks the customer code; client 0.6.0+), `UpdateBadge` (DWORD 0:
  no background update check; client 0.6.0+). DWORD values may also be
  deployed as a decimal REG_SZ such as "1" (client 0.6.0+),
  `TrustedSigningKeys` (REG_SZ or REG_MULTI_SZ, `keyId:base64` of the public
  key from `/api/signing-key`, for an own store instance; client 0.7.1+),
  `AllowUnsigned` (DWORD 1, test servers only; client 0.7.1+),
  `PowerPdfUpdates` and `UpdateNotice` (DWORD 0/1; clients 1.6.0+ and
  1.7.0+), `Inventory` (DWORD 0: no daily report for the store's
  existing-customer evaluation; client 1.8.0+), `UpgradeGuard` (DWORD 0: the
  update guard neither backs up nor restores after a Power PDF upgrade) and
  `UpgradeGuardPackages` (DWORD 0: the backup keeps only the list of add-ons;
  after an upgrade the client offers each user to install them again from
  the store with one UAC prompt), both client 2.6.0+; the guard reads them
  from its own registry backup while an upgrade has deleted the key. From
  32-bit deployment agents use `reg add ... /reg:64`.
- Intune detection rule: the file
  `%ProgramFiles%\Tungsten\Add-on Store\Client\PluginStore.zxt` with a
  minimum version (client 2.5.0+; before that `<bin>\Plug-Ins\PluginStore.zxt`;
  the ProductCode changes with every version).
- **Customer code in the store window, MSI in 21 languages** (client
  0.8.0+): a "Customer code" button in the store header opens a dialog that
  checks the code at `GET /api/customer-code` before saving it (unknown codes
  count toward the brute-force limit) and shows the customer and the number
  of unlocked add-ons; customer add-ons come first in the list and get their
  own filter chip; "Remove code" clears it (both locked when the policy
  `CustomerCode` is set). The client MSI carries all 21 languages as embedded
  language transforms (`python client\installer\build_msi.py`, texts in
  `client\installer\make_l10n.py`); Windows picks the user's language, and
  the self-update passes the store window's language as `TRANSFORMS=:<LCID>`.
- **Own ribbon tab "Store"** (client 1.1.0+): the store client sits on its own
  tab "Store" (toolbar atom `AddonStore`, Alt then A); add-ons stay on the
  shared "Enhanced Features" tab. The client moves itself there in existing
  profiles (removes its old group from the shared tab) at the first start.
  Tab order (client 1.1.2+): ... *Enhanced Features*, own tabs of private
  add-ons, *Store*, and Power PDF's *Help* always last.
- **Installation folder, version, edition** (client 1.1.3+): the MSI and the
  client take the folder from `HKLM\SOFTWARE\Kofax\PDF\V1` `InstallPath`
  (the product's record of the current installation; App Paths can still
  name the folder of an older release after an update, "Power PDF 2025" ->
  "2026"), App Paths only as fallback. Version (`VersionLong`, third number =
  hotfix) and edition (`ProductName`) are read for the running Power PDF.
  Power PDF 2025 loads plug-ins in **Business** from 2025.3.7; from **2026.4**
  every edition (Standard, Advanced, Business) does. The MSI refuses other
  editions before 2026.4, the store window explains it.
- **Add-ons left in an older Power PDF folder** (client 1.1.4+): after an update
  to a new release the store window finds add-ons the store had installed in
  another "Power PDF ..." folder (next to the running one, under Program Files
  \Tungsten and \Kofax; by their `Plug-Ins\<Name>\manifest.json`) that this
  installation lacks, and offers "Install here" (one after the other, one
  restart question). "Later" hides the hint for these add-ons
  (HKCU `...\PluginStore\MigrateDismissed`).
- **Problem reports and "What's new"** (client 1.2.0+): the report form takes up
  to 3 attachments (PNG, JPEG, PDF, txt/log; 5 MB each, 10 MB together), and the
  footer of the store window reports a problem with the store itself. After an
  update (by the store, IT or the self-update) the store window shows once what
  is new in the installed add-ons and the store (HKCU `...\PluginStore\Seen`
  keeps the versions seen; installs from the store window count as seen).
- The Power PDF Customization Kit can add the files of a plug-in ("Additional
  Files"), but no registry values (URL scheme, policies); the separate silent
  MSI step is the recommended way.

Build with `python tools\fetch_webview2.py` (once), `client\build.cmd` and `client\installer\build_msi.cmd`
(Visual Studio 2022, WiX v3 in C:\Claude\Tools\wix314, Python 3.12 or older for msilib), deploy for testing with an elevated
`client\deploy.cmd`. Publishing a new client version (own lane: admin-only,
live immediately) is described step by step in
[docs/RELEASING.md](docs/RELEASING.md).

## API in 30 seconds

**One URL is enough for an AI assistant** (Claude, ChatGPT, Gemini, Copilot
or any other): tell it
*"Read https://<host>/agent-guide and publish the plugin in this folder."* (`/agent-guide` is the guide as a web page, which every assistant's web reader accepts; `/api/agent-guide` is the same text as text/plain, or text/markdown when the Accept header asks for it; HEAD works on all documentation addresses, and `/robots.txt` allows them)
The guide explains the token (environment variable `PPAK_TOKEN`), lets the
assistant remember the store in the way its tool supports (`AGENTS.md`, the
OpenAPI description or the Claude Code skill) and walks through packaging,
validation and submission. Signed-in users find the same instructions on the
**API** page of the web UI.

```bash
curl https://<host>/api                  # discover all endpoints
curl https://<host>/api/agent-guide      # the full guide (markdown text)
curl https://<host>/api/schema/manifest  # manifest.json schema

curl https://<host>/llms.txt             # short index for language models
curl https://<host>/api/openapi.json     # OpenAPI 3.1 (GPT actions, function calling, tools)
curl https://<host>/api/agents-md        # AGENTS.md for coding assistants
curl https://<host>/api/skill            # Claude Code skill (SKILL.md)

# with a personal token from your profile page:
curl -H "Authorization: Bearer ppak_..." https://<host>/api/me

# dry-run validation, then submit:
curl -X POST -H "Authorization: Bearer ppak_..." -H "Content-Type: application/zip" \
     --data-binary @my-plugin.ppak https://<host>/api/packages/validate
curl -X POST -H "Authorization: Bearer ppak_..." -H "Content-Type: application/zip" \
     --data-binary @my-plugin.ppak https://<host>/api/packages

# find add-ons by need (AI ranking when the store's AI assistant is on, else word search):
curl "https://<host>/api/search?q=split+invoices+by+barcode&lang=en"
curl https://<host>/api/features         # which optional AI features are on

# correct the catalog entry without a new version (null resets a field):
curl -X PATCH -H "Authorization: Bearer ppak_..." -H "Content-Type: application/json" \
     -d '{"author": "Team Signing", "contactEmail": "team@example.com"}' \
     https://<host>/api/packages/com.example.myplugin
```

Every response uses one envelope:
`{ ok, error{code,message,hint}, findings[{code,severity,message,hint}], data }`.
Hard errors return the exact fix in `hint`; repeat until `passed` is true.

## Package format (.ppak)

A ZIP container, authoritative schema at `/api/schema/manifest`:

```
manifest.json          id · version (SemVer, must increase) · names per language ·
                       changelog (mandatory) · sha256 · ribbonAtomNamespace · uninstall info
x64/MyPlugin.zxt       required
arm64/MyPlugin.zxt     required (both architectures, always)
assets/icon.png        square icon for the catalog
LICENSES.md            third-party licenses (MIT/BSD/Apache-2.0/CC0-1.0 only): full texts with
                       copyright, including code inside libraries (S1.25.0, NOTICE_INCOMPLETE)
```

**Ribbon governance:** all store plugins share ONE ribbon tab (toolbar atom
`FeaturePack`, title *Enhanced Features* / *Erweiterte Funktionen*) and add
only their own group `FeaturePack::<YourName>`. The validator checks this.
Exception: a **private** customer add-on may bring its own tab
(`ribbonAtomNamespace` = tab atom, e.g. `CustomerSign`); it then stays private
(switching it to public is refused). Second exception (S2.8.3): add-ons the store
admins approved (allow list, today only Smart Accessibility,
`com.tungsten.accessibilityreview`) may set `"ribbonTab": "accessibility"`; the
store client (2.3.1+) then puts their group `FeaturePack::<Name>` into Power PDF's
own *Accessibility* tab (`tool::accessibility`, after the *Fonts* group). The
layout and atoms stay those of the shared tab. Every manifest names `author` and
`contactEmail` (mandatory since S1.4.1).

**Manual upload package (S1.0.7):** when an AI assistant cannot reach the store
(for example a cloud sandbox whose network policy blocks it) or has no token,
it builds `<id>-<version>-upload.zip` with exactly `<id>-<version>.ppak` and
`<id>-<version>-source.zip` at its root and hands it over. The user uploads it
under *Plug-ins*, *Submit a package*: the store submits the .ppak and stores the
source code at the new version in one step (`POST /api/packages` accepts it too).
One line for the assistant:

```text
Read https://addon.power-pdf.de/agent-guide and build a manual upload package for the plugin in this folder.
```

**Manual (PDF, English):** `docs/manual/AddonStore-Manual-<version>.pdf`,
generated by `python tools/make_manual.py --base https://addon.power-pdf.de`
from the live guide, `/api/rules`, the OpenAPI description and the manifest
schema: introduction and principles, the full developer and agent guide, every
rule by area, the API reference and the manifest reference.

**Audit dossier (S1.3.0):** each version on the plug-in page has an *Audit
dossier* button (`/Dossier/{id}/{version}`, print or save as PDF; JSON at
`GET /api/packages/{id}/{version}/dossier`) for owners, admins and reviewers:
package and binary hashes with the catalog signature, the compliance
declaration, the automatic checks together with the rules in force at that
time (every upload now stores a rules snapshot: server version, rules hash,
house rules, warnings made mandatory, condition wording), the source code
check, the AI review aid, the review decision with the approval conditions in
the wording confirmed, blocks, problem reports and the audit trail. Admins also
get *Audit log of this add-on* on the plug-in page. JSON exports are audited.
The AI review aid in the dossier is shown to reviewers and admins only.

**Source code with every submission (S1.20.0):** under the source policy
`required` (the default) a version can no longer be submitted without its
source code.
- `POST /api/packages` and the upload under *Plug-ins* take the upload
  package (one ZIP with the .ppak and the source ZIP of that version). A bare
  .ppak is refused with `SOURCE_REQUIRED`, a source that fails its checks with
  `SOURCE_REJECTED`; in both cases nothing is stored. Before, the version was
  stored and only its approval waited for the source.
- The dry run (`POST /api/packages/validate`) checks the source in an upload
  package too; under the policy `required` a bare .ppak fails it with the error
  `SOURCE_NOT_INCLUDED` (S1.20.2: the dry run passes exactly when the
  submission would). A source ZIP without any C, C++ or C# file
  (`SOURCE_NO_CODE`) is an error at submission, so a readme or the built
  package alone is no source.
- `PUT /api/packages/{id}/{version}/source` stays for replacing the source of
  a version that is not reviewed yet. The Add-on Store client is exempt.

**Send to storage test (S1.17.1):** "Test connection" no longer stops when a
SAS for the container alone may not create the container (HTTP 403); the
container must then exist, which the write test proves.

**Send to (S1.17.0, off by default):** server side of the "Send to" add-on:
Power PDF users exchange documents with contacts they confirmed by e-mail,
end-to-end encrypted, relayed through the store's own Blob container. Nothing
changes until an admin switches it on under *Settings, Features*; see the
section *Send to* below.

**Connects to (S1.19.0, client 1.9.9; S1.19.1, client 1.9.10):** an add-on
that connects to online services says so.
- The add-on page and the details in the store window have a section
  *Connects to*: the provider with a link to its website and the online
  services from the compliance declaration (name, host, what is sent). Since
  S1.19.1 and client 1.9.10 the section appears only when the add-on really
  connects somewhere; an offline add-on shows nothing (the JSON catalog keeps
  `"offline": true`). Versions from before the declaration show nothing,
  unless an admin entered a provider.
- New manifest field `providers` (`[{"name", "website"}]`, at most 5, https
  websites only). **Rule:** a plugin whose `externalServices` contain a fixed
  public address must name its providers, or the upload is refused
  (`PROVIDERS_MISSING`; invalid entries `PROVIDERS_INVALID`). Since S1.20.2
  any scheme counts (https, http, wss ...), also an address without scheme or
  a public IP address. Servers the user or IT configures, local and private
  endpoints need none.
- Owners and admins set the providers without a new upload: *Edit catalog
  entry*, section *Service providers*, or `PATCH /api/packages/{id}` with
  `providers` (`[]` none, `null` back to the manifest). `[]` is refused with
  `PROVIDERS_MISSING` for an add-on that connects to a fixed public service
  (S1.20.2). The edit form shows the declared connections of the newest
  version; the add-on page shows the provider's host in its ASCII (Punycode)
  form, so a look-alike domain is visible.
- JSON catalog: `connections` per entry; client catalog: TSV column 23 (ASCII
  JSON, older clients ignore it). The store window opens a provider's website
  only when the catalog names exactly that https address.

**Setup on serial-number Power PDF (client 1.9.8):** an interactive setup on a
Power PDF licensed with a serial number shows a dialog before it stops: the
store needs Power PDF Business SaaS, and *Request a quote* opens Tungsten
Automation's quote page in the browser (tungstenautomation.de in German,
.fr in French, .com in every other language; the page exists in these three
only). Nothing opens without that click; silent installs (`/qn`) stop with
the message as before, and `ALLOWNONSAAS=1` still installs anyway.

**Tidier navigation (S1.18.0):** the classic top bar has fewer tabs.
- *Deliveries* is a menu with deliveries, delivery templates and (while the
  evaluation is on) existing customers.
- For admins, *Settings* is a menu with the settings, problem reports, Send to
  (while switched on), the audit log, backup, categories and rules; it shows the
  number of new problem reports. Developers and reviewers keep *Problem reports*
  as a tab.
- *Help* holds the documentation and the API (for non-admins also the rules).
- Profile, language and *Sign out* sit in the account menu (avatar), as in the
  new navigation. The current area is underlined; the menus close on a click
  elsewhere or Escape and open inline on phones.
- *Review* and *Users* show their counters (submissions waiting, access
  requests) in the top bar too.
- Problem reports, Send to and the audit log link back to *Settings*; the
  section list of the settings page links them.
- New navigation (sidebar): the same grouping; problem reports, Send to and the
  audit log are sub-items of *Settings* for admins. The section lists of problem
  reports, backup, rules and documentation are visible there again (they were
  hidden in the sidebar mode).

**Code check of the day (S1.17.3, client 1.9.7):** four independent reviews
(server security, server logic, client and installer, Send to add-on).
- Send to server: limits per client address on registration (200/h),
  invitations (300/h) and reports (30/h), at most 5 invitation mails per
  recipient and day from all senders; the declared size must match the block
  count (1 MiB blocks) and each block its share of the size (before, a transfer
  declared as 0 bytes could store about 4 GB outside the quota); blocks of a
  complete transfer cannot be replaced, one upload at a time per transfer; the
  undo window starts with the last block; a block also withdraws the blocker's
  own open invitation and no contact is made where one side blocked the other;
  two accepted invitations for the same pair no longer break the registration
  (500); an accepted invitation waiting for the invitee's device counts as
  invited; expired invitations can no longer be accepted in the add-on;
  declined invitations of non-users are kept through the 30-day cooldown;
  reports only about existing users.
- Highlights: the limit counts the highlights the start page shows; a private
  add-on loses its highlight; PATCH checks the visibility it ends with.
- Store client for serial-number clients: not offered (setup refuses them),
  so clients up to 1.9.5 no longer try to update at every start.
- Client bundle: a manual upload of the same version counts as current; the
  audit tells whether the source check accepted the source.
- Templates: adding add-ons reads and writes in one locked step; deliveries
  take the single-field path only when the add-on choice sent nothing; the
  catalog cache also starts a new generation when a transaction commits.

**SaaS edition on the start page, Send to invitations (S1.17.2):** the start
page title reads "Add-on Store for Tungsten Power PDF SaaS", with a line that
the store is for the Business SaaS edition only (21 languages). Send to: an
invitation accepted on the page by someone who has no device yet
(`pending_setup` in the inviter's contacts, Power PDF without sign-in) carries
its `invitationId` and can be withdrawn with `DELETE
/api/sendto/invitations/{id}`; it no longer stays on the inviter's list for good.

**Start page highlights (S1.16.0):** admins mark public add-ons as highlights
with the star button on a catalog tile (or `PATCH /api/packages/{id}
{"featured": true}`). Highlights come first, in the order they were marked, so
on the first page, with a frame in the PDF gradient of the brand book, a soft
glow, a slow light sweep (off with reduced motion) and a "Highlight" badge. At
most 9 (one page); private add-ons and the store client cannot be highlights;
the JSON catalog reports `featured`; every change is in the audit log.

**Store client comes with the server (S1.15.0):** every client release puts its
package and source ZIP into `packaging/client-bundle/` (`python
tools/bundle_client.py <version>`, committed with the `C1.x.y:` commit), and the
container image carries the folder (`ClientBundle__Path=/app/client-bundle`). A
server that knows no client yet, or only older ones, releases the bundled one
about 20 seconds after its start through the normal upload path (same checks,
client lane, source stored, audit `client.bundle.imported`, staff email), and
looks again every 10 minutes (every minute while no administrator exists yet).
A version that exists in any status, also one withdrawn on purpose, is never
taken again; a bundle that fails the checks is logged (`client.bundle.failed`)
and not tried again until the next start. An empty `ClientBundle__Path` switches
the import off (local development and tests).

**Database speed on the data share (S1.25.2):** the SQLite database lives on the
Azure Files share (/data). SQLite's page cache is raised from 2 MB to 128 MB
(`Storage__SqliteCacheMb`, 0 = SQLite's default; shared by all connections of
the process, no memory mapping), and catalog and list queries leave out the large
review columns of each version (validation and source reports, rules snapshot,
AI review and its translations). Before, every catalog build read hundreds of MB
from the share again and took 10 to 20 seconds once the data had grown.

**Static analysis pre-check (S1.26.0 + C1.9.15):** server and client were reviewed
against the CWE classes a Veracode policy scan reports, before the company's
release scan. Values from requests, packages and other servers pass `LogSafe.Of`
before they reach the log (no forged log lines); pages no longer embed JSON with
`Html.Raw` but read it from Razor-encoded `data-*` attributes; `/set-lang` and
`/set-shell` answer with `LocalRedirect`; the culture cookie is HttpOnly, Secure
and SameSite=Lax; devkit, SDK, avatar and safety-backup downloads pick one of the
files that really exist instead of building a path from the request; every
regular expression has a 2-second default timeout; validation answers no longer
carry exception texts; the public base address is checked when saved. The client
is built with Control Flow Guard, CET compatibility, `/DEPENDENTLOADFLAG:0x800`
and full PDBs, fills its localized messages without printf formats, keeps catalog
values out of temp file names, refuses to download when TLS 1.2 or the redirect
block cannot be set, and its elevated step loads PowerShell modules only from
the PowerShell folder. Findings, fixes and the prepared mitigation texts:
`docs/security-review-2026-10.md`, section "Veracode pre-check".

**Code security checks for every add-on (S1.27.0):** the weakness classes of the
release scan are part of the store's checks for every upload. A new report and
rules area "Code security" covers the exploit mitigations of the .zxt and bin/
DLLs (`PE_EXPLOIT_MITIGATIONS`: /guard:cf, /GS, /CETCOMPAT, /HIGHENTROPYVA),
imports of unbounded copy/format functions (`PE_UNSAFE_FUNCTIONS`) and eleven
source checks on the developer's own files (`SOURCE_UNSAFE_FUNCTION`,
`SOURCE_FORMAT_STRING`, `SOURCE_COMMAND_EXEC`, `SOURCE_DLL_SEARCH_PATH`,
`SOURCE_WEAK_CRYPTO`, `SOURCE_UNSAFE_HTML`, `SOURCE_XML_EXTERNAL_ENTITIES`,
`SOURCE_TEMP_FILE`, `SOURCE_WEAK_PERMISSIONS`, `SOURCE_HARDCODED_KEY`,
`SOURCE_WEBVIEW_EXPOSURE`), each with file and line. All are warnings; admins can
make any of them mandatory on the Rules page, which now also applies to the source
report. The agent guide has a "Code security" section (what to write instead, the
release build settings and the separate scan build), checklist part F and the
workflow of SKILL.md and AGENTS.md point at it. The AI review aid gets the
findings with their places and a review brief by CWE class; every weakness becomes
its own concern with the CWE number. Trial run and sources:
`docs/security-review-2026-10.md`, section "Code security checks for every add-on".

**Sharper AI review aid (S1.27.1):** concerns name only weaknesses still open in the new
version (a removed one belongs in the summary and is never "high"); in a multi-module
repository the shared build tooling, generator tables and string tables in the source ZIP
are not taken for this plug-in's code, a third-party component counts only when the
binary checks report it or the plug-in's own code compiles it, and UI texts alone are no
evidence of a function. The server enforces "a high concern means at least check_more"
when the review is stored, shown on the page and read through the API, also for reviews
stored before.

**AI review aid on facts (S1.27.2):** the review compares with the newest released
version (live or beta), the one users have and the changelog describes; versions
submitted in between and never released are named and folded in. The server hands the
AI a fixed line with the third-party code the binary checks found (THIRDPARTY_DETECTED,
THIRDPARTY_UNDECLARED, NOTICE_INCOMPLETE, LICENSE_*_BINARY) or "none", as the
authoritative answer; warnings on code the version does not change are no reason for
"check_more" on their own.

**AI review aid reads shippable files only (S1.27.3):** the changed lines it receives
come only from files that can end up in a plug-in (C/C++/C#, resources, project files,
web pages); build tooling, documents and data tables (`.py`, `.md`, `.json`, `.cmd` ...,
for example a generator table that also describes other modules) are only named.
What ships is covered by the binary checks.

**AI review aid sees the code first (S1.27.4):** changed files are sent code first
(C/C++/C#), then web pages, then resources and project files, each at most 12,000
characters of the 60,000; files that were shortened or left out are named, so the AI
does not conclude that nothing changed there (before, a string table with five new
languages used up the budget and hid the code change behind a changelog entry).

**Running changelogs in the AI review aid (S1.27.5):** many add-ons keep the texts of
earlier versions in their changelog (new text in front or behind). The server works out
the part that is new against the compared version and hands only that part to the AI as
this version's claim; a changelog that does not match the changes is a "warning", never
"high".

**Security scans on GitHub (S1.27.6):** CodeQL (C#, JavaScript, C++, workflows) and
Trivy (repository and container image) report to Security > Code scanning, see
docs/RELEASING.md. First findings fixed: the local Send to storage builds its paths from
the parsed transfer GUID, avatars are picked from the folder listing, the update-watch
pattern is compiled with a timeout, all actions are pinned to commit hashes. The Azure
template now asks for infrastructure encryption, soft delete for blobs and the data share
(7 days) and the App Service health check on /api/ping; findings decided against are
listed with their reasons in `.trivyignore`.

**Review queue card head (S1.29.1):** each waiting version opens with the add-on itself: its icon, the
name as a heading, id and version, and the short description; the submitter block follows below.

**Customer pages (S2.8.6, Nov 25, 2026):** a customer can get its own catalog page at `/<slug>`, for example `www.power-pdf.de/finance` (admins: customer page section "Customer page", API `PUT /api/customers/{cid}/page`, `PUT|DELETE /api/customers/{cid}/logo`). It shows the logo (PNG or JPEG, at most 1 MB, `data/logos`, in backup and restore), the customer name as heading, an optional intro and only the public add-ons of the current deliveries; private, blocked, paused and unreleased add-ons never. Off until switched on; it names the customer's code of its own only with "show code", never a generated code; gone while the customer is paused; a rename by a non-admin switches it off. The route is one free segment: every store address wins, and reserved first segments (`admin`, `api`, `a`, `docs` ...) cannot be page names (`Services/CustomerPageService.cs`, `Pages/CustomerCatalog.cshtml`). Review fixes for S2.8.5 in the same release: a code of your own and a generated code no longer end each other, another customer may take over an ended code of your own only after 30 days, the guessing limit counts IPv6 per /64, releasing seats follows the grants rule, format errors answer 400. Server tests `CustomerPageTests`, `ManualCodeTests`.

**Banner image on customer pages (S2.8.7, Nov 25, 2026):** besides the logo, a customer page can show a photo across its head (admins: "Banner image" in the "Customer page" section, API `PUT|DELETE /api/customers/{cid}/banner`). PNG or JPEG, at most 2 MB, landscape such as 1500 x 1000 pixels; a navy veil on the side of the text keeps name and intro readable, on phones over the whole picture. Stored as `data/logos/<id>-banner.png|jpg` (in backup and restore with the logos), served at `/customer-banner/<id>` only while the page is on and the customer active, deleted with the customer. Error code `BANNER_INVALID`. Server tests `CustomerPageTests`.

**Customer code with the download (S2.8.8 + client C2.4.0, Nov 25, 2026):** a customer page that names its code of its own ("show code") hands that code to the store client in two ways. The download button fetches `/download/pluginstore.msi?code=FINANCE`, saved as `AddonStore-Code-FINANCE.msi` (the same file, only the name differs; the server checks only the format, so the answer never tells whether a code exists). The MSI keeps its own path in `HKLM\SOFTWARE\Kofax\PDF\Tungsten Power PDF\PluginStore\InstallSource`; at the next Power PDF start the client opens the code dialog once per user with FINANCE filled in. The button "Add code FINANCE to the Power PDF Add-on Store" (S2.8.9: names the code) opens `addonstore://code/FINANCE` (AddonStoreLink.exe) for an installed client. Either way the user adds the code with "Add code"; nothing is added silently, nothing happens under a code policy or when the code is there already, and the code never goes into the log (`client/store/linkcode.h`, tests `client/tests/linkcode_tests.cpp`, server `CustomerPageService.InstallerName`).

**Speed on the small plan (S2.8.10, Nov 30, 2026):** visitors saw page loads of 2 to 15 s now and then (production runs on one instance, Basic B1 with 1 vCPU until Nov 30, 2026, then B2). Three causes in the code: every change to an account, a sign-in included (security stamp, failed attempts), started a new catalog generation, and the next callers waited for the catalog to be read again over the data share; parallel callers then built the same catalog several times on one core; the store client MSI download read every client version with its review columns (1.5 to 2 s each). Now an account counts only with a field the catalog shows (`AppDbContext.CatalogTouch`), one build per catalog key at a time (`CatalogUi`), the MSI download reads the light rows. Every new catalog generation is kept with its cause, and a slow request (Storage:SlowRequestMs) logs CPU, memory, garbage collections, thread pool and the catalog renewals of the last 5 minutes; `GET /api/admin/timing` returns the same as `process`. Tests `CatalogCacheTests`.

**Tidy-up, beta filter (S2.8.11, Dec 1, 2026):** "Send to" is out of the server (see the section *Send to* below): add-on API, invitation page, admin pages, the switch under *Settings → Features*, agent guide and OpenAPI section, 61 texts in every language and the backup special case. At start-up the server drops the ten `SendTo*` tables and the `SendTo.*` settings once (`SchemaUpgrade.DropSendTo`, also after restoring an older backup); the backup copy is compacted so freed pages stay out. The document storage of the feature (its own Blob storage account) is not touched by the server; remove it in Azure. Plug-ins list: the chip *Beta* and its count only take add-ons whose beta version is newer than the live one, as the status badge and the catalog do; an older beta version left behind when a newer one went live no longer counts. Tests `SendToRemovalTests`.

**Highlight star and old catalogs (S2.8.12, Dec 1, 2026):** after a click on the highlight star the start page took 12 to 16 s on production: every change to what the catalog shows started a new generation, and the next caller read every version again with its manifest over the data share. The version rows now have a generation of their own (`CatalogUi.VersionGeneration`): a change to an add-on alone (highlight, visibility, catalog texts), a category, a rating or an account keeps them; a save that touches a version counts as a version change first (`AppDbContext.CatalogTouch`). Manifest and changelog of a version never change after the upload; `LightVersions` keeps them per version id and package hash and reads only the small columns again (about a twentieth of the data). The add-ons with owners, categories and ratings are read once per generation for every language and channel. A catalog that is only old (ten minutes, no change) is served at once and rebuilt in the background. Tests `LightVersionTextTests`, `CatalogCacheTests`.

**AI review aid buttons answer at the box (S2.8.13, Dec 5, 2026):** a reviewer reported that "Show in this language" did nothing. The translation worked, but the page came back at its top while the review aid sat further down, and during the 10 to 30 s of the AI call the button gave no sign of work. Both forms of the review aid ("Create again", "Show in this language") now post to `#ai-<version id>`, so the answer opens at the box; a failed AI call shows its message inside the box as well as at the top (`ViewData["AiError:<id>"]`). Buttons with `data-busy` (layout script) switch to "Please wait…", are disabled and marked `aria-busy` once the form is sent, and work again when the page comes back from the browser's back/forward cache. New text "Please wait…" in every language.

**The approved add-on names the Accessibility tab itself (S2.8.15, Dec 9, 2026):** a fresh Power PDF 2026.4 profile has no user layout file (`%APPDATA%\Kofax\PDF\PowerPDF\UILayout\Publish.xml` is missing; only profiles that came from 2025 keep one), so the store client had nothing to patch and Smart Accessibility stayed on the shared tab. The host builds such a ribbon at every start from its template plus each add-on's own layout; a live test on a fresh 2026.4 PC showed the group in the Accessibility tab as soon as the add-on's `Publish Mode.xml` named `<toolbar name="tool::accessibility">`. The validator now accepts that toolbar for an approved `"ribbonTab": "accessibility"` add-on (`PackageValidator.AccessibilityToolbar`; not for any other add-on or tab: `ATOM_NOT_SHARED_TAB`, `ATOM_OUTSIDE_NAMESPACE`); `FeaturePack` stays accepted. Agent guide, SKILL.md and the JSON schema describe the exception and how to ask for one. The manual ZIP (`AddonSetup.ps1`) and store client 2.6.4 read the group from either toolbar. Tests: `RibbonTabTests`.

**No store-client update a Power PDF cannot take (S2.8.14, Dec 7, 2026):** the TSV catalog for the store client (`/catalog`, source `client`) no longer lists the client package when the caller's Power PDF is older than the package's `minPowerPdfVersion`: its MSI refuses fix packs before 2025.3.7 (launch condition), so the offer could only fail again and again. The host version comes from the client's User-Agent (`UsageService.Classify`); only the hotfix form "2025.3.8" counts (`Services/ClientOffer.HostTooOld`), the exe file version "2025.3.0.72" that older clients send without a registry entry never blocks. Same rule in the client from 2.6.3 (`PSSelfUpdateOffered`). Tests: `server/tests/AddonStore.Web.Tests/ClientOfferTests.cs`.

**Customer codes of your own (S2.8.5, Nov 25, 2026):** admins may choose a readable customer-wide code instead of a generated one, for example `FINANCE` for a campaign or a theme (customer page: field "Code of your own"; API `POST /api/customers/{cid}/codes` with `"code"`). Letters, digits and hyphens, 5 to 32 letters and digits with at least one letter; case and hyphens do not count, like every code; unique (`CODE_TAKEN`), an expired or revoked row with the same code is taken over. Everybody who enters it in the store window gets the customer's deliveries (with "limit the catalog" exactly those add-ons); store clients accept such codes already. Because a word can be guessed it is refused while the customer receives private add-ons (`CODE_PRIVATE_DELIVERY`), and `CustomerService.GrantsCoreAsync` never lets a code of your own unlock a private add-on delivered later. New column `CustomerCodes.Manual`; the code lookup now accepts 5 to 32 letters and digits besides the generated 20. Server test `ManualCodeTests`.

**AI Plug-in interface for developers (S2.8.4, Nov 24, 2026):** an assistant that wanted to connect its add-on to the AI Plug-in found only an empty developer kit. The store now serves the interface itself: `GET /api/sdk/aiservices.h` and `/api/sdk/aiservices_client.h` (MIT, identical to `AiCore/include`), the agent guide has the section "Using the AI Plug-in from your add-on" (quick start, rules, capabilities, limits, status reactions, what the store expects for compliance and privacy), `GET /api/devkit` always lists the store's own SDK files (`sdk`) and no longer answers only "empty".

**Smart Accessibility in the Accessibility tab (S2.8.3, Nov 24, 2026):** new manifest field `ribbonTab` (`"shared"`, the default, or `"accessibility"`). Only add-ons on the server's allow list (`PackageValidator.AccessibilityTabAllowList`, today `com.tungsten.accessibilityreview`, approved by Marcus after a live test in Power PDF 2025.3) may use `"accessibility"`; their group `FeaturePack::<Name>` then appears in Power PDF's own *Accessibility* tab (store client 2.3.1+, manual ZIP). New codes `RIBBON_TAB_INVALID`, `RIBBON_TAB_NAMESPACE`, `RIBBON_TAB_NOT_ALLOWED` (errors) and `RIBBON_TAB_ACCESSIBILITY` (info). Server test `RibbonTabTests`.

**Review aid sees the source of an upload package (S2.8.2, Nov 24, 2026):** the automatic AI review aid could run in the second between storing a new version and storing the source ZIP of the same upload package, and then said "source code not deposited". The submission (API, web upload form, UAT handover and mirror) now holds the version back from the AI worker until its source step has ended (stored or rejected; in memory, lapses after 10 minutes), and the worker builds the aid again when the source of a version waiting for review was stored after its aid (also a later `PUT .../source`). Server test `ReviewAidSourceTests`.

**Review fixes (S2.8.1, Nov 23, 2026):** the plain "Take out of service" form never overwrites an existing entry (only "Change", which shows level, reason and date first); an omitted review date keeps the stored one, `clearReviewAt` removes it, emergency users never change it; a deleted add-on that was `disabled` stays in `/api/suspended` so clients never switch it on again; a new git host removes every stored secret not entered anew; webhook: only a real duplicate (unique index) counts as one, a busy database answers 503 `WEBHOOK_BUSY`, body hashes unique and kept a year; reasons without bidi overrides, `since` in UTC; customer mails follow the notification switch and count only mails that went out; conflicts answer 409 `SUSPEND_CONFLICT`.

**Git & Veracode, step 1 (S2.8.0, Nov 23, 2026):** one new admin page, Settings > Git & Veracode
(`Pages/Admin/GitScan`, services in `Services/GitScan/`, own tables `AddonSuspensions`, `GitScanLinks`,
`GitScanEvents`), so the module stays out of the rest of the server. Concept and later steps:
`docs/konzept-git-veracode.md`.
- *Git connection*, not fixed to one server: GitHub.com or GitHub Enterprise Server (API address), sign-in as a
  GitHub App (JWT built with .NET's RSA, short-lived installation token) or with a fine-grained token, optional
  owner filter, connection test, webhook `POST /api/git/webhook` (HMAC-SHA256 signature checked before anything
  else, each delivery id once, at most 1 MB). Secrets are stored encrypted with the data protection keys and never
  shown again; the HTTP clients never follow redirects with credentials.
- *Veracode* (prepared): region, API ID and key (HMAC sign-in after Veracode's own sample), expected policy, day and
  hour of the scans on a schedule, connection test.
- *Add-on links*: add-on, the store server or the store client -> repository, folder, tag pattern, workflow file and
  automatic approval per add-on (the store itself never automatically). Settings for *automatic approval* and
  *deadlines* are stored; they take effect with the import of built and scanned versions in the next step.
- *Take out of service*, for every add-on: `paused` (no installations, updates, manual ZIP or downloads,
  `ADDON_SUSPENDED`; installed copies keep running; the developer's test code still gets it) or `disabled` (in
  addition, store clients from 2.3.0 switch installed copies off at the next start, list `GET /api/suspended`).
  Review date with a daily reminder, mail to owner and admins and optionally to the contacts of customers with a
  delivery, "back to the last good version" (`POST /api/packages/{id}/rollback`), emergency users who may only take
  out or raise the level. API `POST|DELETE /api/packages/{id}/suspend`; the plug-in page shows the state and a button.

**Review fixes (S2.7.1, Nov 22, 2026):** the maintenance gate opens exact paths only (a package id such as
`validator.tools` opened writes before); the admin minimum Power PDF version only raises (the higher of it and each
version's own, everywhere; a lower value is refused); the help check follows the client's parser exactly (UTF-8 BOM,
`"version": 1.0`, two-letter language codes, invalid topics and GIF/WebP pictures are `HELP_IGNORED` warnings, PNG/JPEG
only), `HELP_INVALID` is a warning for released add-ons; a maintenance end in the summer time gap no longer fails, the
SendTo invitation form gets the maintenance page, `?sort=__proto__` no longer breaks the catalog script.

**Help rule in the upload check (S2.7.0, Nov 22, 2026):** add-ons must join the central help window of Power PDF
(client 2.1.0+) with `docs/help/help.json` and one `docs/help/<lang>.html` per language (`Validation/HelpCheck.cs`).
`HELP_MISSING` is an error for add-ons not released yet and an urgent warning for released ones (also for copies of
released versions: UAT mirror, bundled client). `HELP_INVALID` (error) applies the help window's own rules: format and
version, `addon` = package id, `langs` with `en` and a page each, 256 KB / 4 MB / 2 MB limits, valid topics.
Warnings: `HELP_LANGUAGES` (not all six manual languages), `HELP_TOPIC_UNKNOWN`, and on updates of released add-ons
`HELP_NOT_UPDATED` (help byte for byte as in the latest released version, compared with the stored package) and
`HELP_HISTORY_MISSING` (the English help does not name the new version); `HELP_PRESENT` (info) sums it up for the
reviewer, and the AI review aid judges whether the help covers the changes. Step by step in the agent guide section
"Help for the central help window"; `GET /api/sdk/addonhelp.h` serves the HFT header.

**Badge at the top right (S2.6.1, Nov 22, 2026):** the mode badge sits small and raised at the top right of "Add-on
Store" in the header (it used to hang below the title block).

**Maintenance and test mode (S2.6.0, Nov 22, 2026):** the operating mode has four values. `maintenance`: a yellow badge
with a wrench at the logo and a notice on every page (optional expected end and note); every change (POST, PUT, PATCH,
DELETE) pauses for everybody except admins (Services/MaintenanceGate.cs): the API answers `503 SERVER_MAINTENANCE` with
`Retry-After`, web forms lead to `/Maintenance`. Reading keeps working (catalog, add-on pages, downloads, installs), and so
do sign-in, the dry-run package check, the share click counter and the store client's daily state and seat release.
`test`: a blue badge with a flask and a notice on every page, `noindex`; a server marked as UAT test system counts as test
while production is selected. Badges and notices come from `_ModeBadge`; 14 new texts in 21 languages.

**Minimum Power PDF version per add-on (S2.5.0, Nov 22, 2026):** "All plug-ins" shows the minimum Power PDF version in
force for each add-on; admins change it right there (field with suggestions from every known minimum, empty = the
package's own value) or with `PATCH /api/packages/{id}` `{"minPowerPdfVersion": "2025.3.7"}` (admins only, `null` resets).
The value is stored per add-on (`Packages.MinPowerPdfOverride`) and wins over every version's manifest value, also for
later uploads, in both catalog formats (store window), on the add-on page and in the manual ZIP. There `package.json`
carries it and setup checks the higher of it and the signed manifest's value, so editing the file can never lower the
bar. A value equal to the package's own is stored as "none"; every change is audited.

**Operating mode: production or beta (S2.4.0, Nov 22, 2026):** Settings > Server > Operating mode (or the app setting
`Server:Mode`, which wins). In beta every page shows a red "Beta" badge at the end of the title block (#E30613, linked to
the disclaimer), tabs start with "Beta ·", the start page has a short beta note in the head and a beta line below the
catalog, and the disclaimer opens with a "Beta phase" section; all in 21 languages. Nothing is locked. `GET /api/ping`,
`GET /api/catalog` and `GET /api/client/access` report `serverMode` (`production` or `beta`) so store clients can show the
badge in the store window. Switching is admin only, takes effect at once and is written to the audit log.

**Never the company as author (S2.3.3, Nov 21, 2026):** "Tungsten Automation" alone (with or without a legal suffix) is
not an author: from a manifest or a catalog entry it counts as "not given" and the catalog shows the publishing account's
name; an account that hides its name shows no author (it used to be "Tungsten Automation"). Uploads get the warning
AUTHOR_COMPANY, catalog edits refuse it (AUTHOR_INVALID). Saving the catalog entry form unchanged no longer freezes the
manifest's author and contact as a catalog entry.

**Recommended row on the tile grid (S2.3.2, Nov 21, 2026):** the highlights use the same grid as the tiles below (same
columns, widths and gaps at every window size) and wrap instead of scrolling sideways.

**List columns aligned at every width (S2.3.1, Nov 21, 2026):** below 1,100 px the button column of the list had an
automatic width, so rows without the manual ZIP were narrower and every column shifted. All list tracks now have a fixed
size or a fixed minimum, and the buttons sit in fixed slots (install, share, manual, star); checked at 1,400, 1,180, 968,
800 and 375 px, for visitors and admins.

**Calmer start page (S2.3.0, Nov 21, 2026):** a compact head (title, edition, one sentence, download, key figures in one row);
highlights in their own "Recommended" row above the catalog (no glow in the catalog any more); tiles open the add-on page
with a click anywhere, show four lines of text, category and version, and the author without an e-mail address (downloads
from 100 on). Badges "New" (two weeks after the first release) and "New version" (two weeks after an update). Sorting:
recommended (highlights, then most downloaded), newest, most popular, best rated, A to Z (`?sort=`). Chips show the number
of add-ons per category and stay in one row; AI search sits inside the search field. The list is a framed table with one
line per add-on (48 px) and sortable column heads. "Add-ons" throughout; the disclaimer is one line below the catalog.

**Catalog as tiles or list (S2.2.0, Nov 21, 2026):** a switch next to the search shows the released add-ons as tiles
(9 a page) or as a compact list (one row each: icon, name, rating, two lines of description, details, buttons; 25, 50
or 100 rows a page). Search, category chips, author filter and paging work the same in both; the search filters while
typing, every word must match in any order, the category name counts too, and a count of the matches shows next to
the switch. The view is kept in the address (`?view=list`) and in the browser for the next visit.

**Sign in with Microsoft (S2.1.0, Nov 20, 2026):** optional Entra ID sign-in next to e-mail and password, fully off
until `Entra:ClientId`, `Entra:ClientSecret` and `Entra:TenantId` (or `Entra:Authority` plus `Entra:AllowedTenants`) are set
as app settings. Code flow with PKCE; the address comes from `upn`/`preferred_username` of an allowed tenant. An
existing account with the same address is linked, never duplicated (other sessions end, the address gets a notice);
a new address becomes an access request like a manual registration; roles stay in the store. A wrong tenant ends on
the login page with a notice instead of an error page. Setup guide (German): `docs/entra-setup.md`.

**Remaining speed items (S2.0.7, Nov 20, 2026):** the add-on page, screenshots and the AI search take the shown version
from the in-memory rows; share and page-view counters go through the minute buffer like the other counters; cached
catalog answers live ten minutes (every write still starts a new generation); a ratings reset invalidates the catalog.

**Version rows in memory (S2.0.6, Nov 20, 2026):** the light rows of all versions (a few hundred) are kept in process
memory (`LightVersions.AllAsync`): even with a held connection, SQLite's page cache did not survive pauses on the
share, and every list page read the version table again (22 s for the start page after 200 s without requests). A
write to packages or versions starts a new generation and the next caller loads afresh; otherwise the rows refresh in
the background after ten minutes (download counters may lag that long). Catalogs, start page, dashboard, insights,
reports, report lists, categories and icons use them.

**Page cache that stays (S2.0.5, Nov 20, 2026):** SQLite frees the shared page cache when the last connection
closes, and Microsoft.Data.Sqlite's pool closes idle connections (prune timer), so after every short pause the next
page started cold (about 50 ms per page on the share, 7 to 17 s for a list page). `Data/CacheKeeper.cs` holds one
connection open for the life of the process (released and reopened around a restore) and warms the main list
queries in the background after the start.

**Fewer writes on the data share (S2.0.4, Nov 20, 2026):** usage counters, download counters and IP events are
collected in memory and written once a minute in one transaction (`Services/UsageBuffer.cs`; on the share every single
write cost 0.2 to 2 s and locked out every reader). The rollback journal stays between writes
(`journal_mode=PERSIST`, never WAL). Settings are kept in memory for 30 s (`SetAsync` updates at once, a restore clears
them). Admins read the last requests that took 500 ms or more with their database share at `GET /api/admin/timing`.

**Review findings (S2.0.3, Nov 20, 2026):** catalog icons are read once per version and kept in memory; tiles ask for
`/icon?v=<version>` and get `Cache-Control: public, max-age=31536000, immutable` for a released version of a public
add-on (everything else stays private and short). The manual-install zip is built once per version, language, address
and signing key and served from the container's local disk; crawlers and link previews are not counted, a busy database
never breaks a finished download, HEAD answers without building anything, `robots.txt` and `rel="nofollow"` keep
crawlers away. `AddonSetup.ps1` stops with exit code 12 and a clear message under Constrained Language Mode
(AppLocker/WDAC) and with 13 when Power PDF is older than the add-on's `minPowerPdfVersion`. The review page uses the
icon cache instead of opening every package; `DESCRIPTION_LENGTH` sits under "Manifest and versioning".

**Speed on the data share (S2.0.2, Nov 20, 2026):** PackageVersions is rebuilt once at start-up with the small
columns first and the large review reports at the end (`Data/VersionTableLayout.cs`): SQLite walks the overflow pages
of every column before the one it reads, and the columns added over time sat behind the reports, so even the light
version query read every report over the network (6 to 8 s for the catalog and the categories, over a minute after
sign-in). A column added later moves forward at the next start. Sign-in (start page insights), dashboard, report
lists, categories and the reports page load versions without the reports; the JSON catalog without customer codes
and `/api/categories` are cached like the TSV catalog. Every response carries `Server-Timing` (database time and
number of queries); requests slower than `Storage:SlowRequestMs` (2000) are logged with path and slowest query.

**Catalog tiles of equal height (S2.0.1, Nov 20, 2026):** a tile shows at most twelve lines of the description
(the full text on the add-on page and as a tooltip), the author line sits at the bottom. A new warning
`DESCRIPTION_LENGTH` recommends about 300 to 450 characters in English (three or four sentences). Fixed: a
catalog entry with "zh-Hans"/"zh-Hant" was refused, because the codes were lowercased before the check.

**Store 2.0 (S2.0.0 + C2.0.0, Nov 19, 2026):** a full brand audit of server and client against the Brand Book
November 2026. Favicon, Apple touch icon and web-app icons now come from the Power PDF symbol of the original
lockup (no more icon taken from PowerPDF.exe, the older Power PDF files are gone); manifest and browser bar
colour white. Status texts use dark shades of the accents (`--tun-ok` #016839, `--tun-err` #B3261E) instead of
the bright accents, which were unreadable on white. The documentation page, the Send to invitation page and
its e-mail, the issue and feedback e-mails and the agent guide pages follow the brand: Red Hat Display, the
2026 logo, navy buttons, no gradient line. In the client the setup banner is white with the original 2026 logo
and a navy title, and the update view of the store window shows the Power PDF symbol for a Power PDF update.

**Brand Book November 2026 (S1.31.0):** the web UI follows the new brand book (rules in `docs/brand.md`):
the 2026 logo (the old one with the box behind "AUTOMATION" is a "don't" now), a white top bar, headings in
Red Hat Display Light in the primary blue, flat light tiles, callouts with a blue line, a navy footer, the
flow lines of the 2026 template as an accent on the start page, category icons of the brand icon library,
the Power PDF lockup and counted key figures in the start page block, a new preview card for shared links.
Red Hat Display is now served by the store itself (`wwwroot/fonts`, SIL OFL 1.1); before, only visitors
who had it installed saw it. Only original brand files are used. The store window of the client follows
since C1.9.18 (Tungsten Plug-in UI 1.1.0: white header with the 2026 logo, the brand font embedded in the
page, Light names in the detail pane).

**Manual installation (S1.30.0):** every public add-on with a live version has a small "Manual (ZIP)"
button on its catalog card and on its add-on page (`GET /api/packages/{id}/manual`, no sign-in). The zip is
built on request from the newest live version, so each newly released add-on and each update has it without
any extra step. It holds `install.bat`, `uninstall.bat`, the generic `AddonSetup.ps1`
(`server/src/AddonStore.Web/ManualInstall/`, embedded in the server), the unchanged signed `.ppak`,
`package.json` (id, version, SHA-256, store signature) and the add-on's `LICENSES.md`. The script checks the
store signature (the same pinned keys and HKLM policies as the client) and the hash, copies the add-on from an
admin-only staging folder into `Plug-Ins\` after one UAC prompt, adds its group to the shared tab of the
user's ribbon layout (other users through Active Setup at their next sign-in) and registers an entry under
"Apps and features". `/quiet` runs without questions (Intune, SCCM). Such installations get no updates and no
security block; a store client installed later recognises and updates them. Script messages are German or
English, following the Windows display language.

**Second store address (client 1.9.17):** with the built-in address the client sends
a failed request once more to `https://ppdf-store.azurewebsites.net`, after that host
answered `GET /api/ping` as the store, and stays there for the running Power PDF
(main address asked again every 10 minutes). A `ServerUrl` policy or an own address
switches it off. Details under "The Power PDF client".

**Delete for good (S1.29.0):** besides "Take out of the store" (withdraw, restorable) and the
security block, an admin can delete an add-on for good on its plug-in page, after typing its package id
again. It removes every version with its package and source files, the ratings, problem reports with
notes and attachments, usage and share figures and UAT handover records. It is refused while a customer
delivery or a delivery template names the add-on, and for the store client. The audit log keeps
`package.deleted`, the owner gets an e-mail, and the id stays taken: an upload with it is refused with
`PACKAGE_ID_RETIRED`. Installed copies keep working; the store client shows them as no longer offered.

**Who submitted it (S1.28.2):** the review queue names the submitters of all waiting
versions at the top, and each version shows a submitter block: name, picture or initial,
e-mail address, account date, whether it is a new add-on or an update of the live or beta
version, and the owner and catalog author when they differ; private add-ons carry a badge.

**Author filter (S1.28.0, client 1.9.16):** the start page and the store window
in Power PDF offer an author choice next to the search ("Author: All" and the
names), shown once at least two authors have add-ons in the catalog. It works
together with category and search; the start page keeps it in the address
(`?author=`, an unknown name is ignored).

**Windows text and graphics DLLs (S1.28.1):** the import check no longer reports
FOREIGN_DEPENDENCY for System32 libraries a plug-in uses for text and graphics:
usp10 (Uniscribe, found with Zone Tools 1.0.0), shcore, msftedit, riched20, t2embed,
fontsub, d3d11, dxgi and dcomp (gdiplus, uxtheme, dwmapi, msimg32, d2d1, dwrite and
windowscodecs were already allowed). These names are also reserved in bin/. First unit
tests of the server: `dotnet test server/tests/AddonStore.Web.Tests`.

**Catalog pages (S1.14.1):** the start page shows 9 tiles a page (3 x 3 on a
wide screen) with numbered pages under the grid (1 2 3, on long lists
1 ... 4 5 6 ... 12) instead of 25/50/100 rows; search and category start again
on page 1, and the page is kept in the address (`?page=3`), so going back from
an add-on returns to it.

**Add-on choice (S1.14.0):** deliveries and delivery templates no longer list
every add-on in one drop-down. "Choose add-ons" opens an in-page dialog: search
by name, ID or author, filters public / private / only mine and category, 25,
50 or 100 rows per page, several add-ons at a time with a version each (empty =
newest approved). Add-ons delivered to the customer already are shown but cannot
be chosen; in a template choosing one again changes its version. On the customer
page the stages, the period and the own code apply to every chosen add-on
(a "fixed" stage takes the version chosen per add-on, else the newest approved
one; an add-on waiting for its first approval follows "newest"); the page
reports which add-ons could not be delivered. A template takes all chosen
add-ons in one change (one update of its customers, one email). The forms still
accept the single `packageId` field of before. The page builds the list with
three queries instead of one per add-on.

**Faster store window (S1.13.2, client 1.9.3):** the public catalog is kept in
server memory (on the production share every query reads the database over the
network: about a second per catalog); a write to packages, versions,
categories, ratings or accounts, a restore or a statistics reset starts a new
generation, and an entry is at most a minute old. The client keeps the last
catalog fetched with its stored codes in memory and in
`%LOCALAPPDATA%\Tungsten\AddonStore\cache\catalog.tsv` (the server's TSV behind a
header with the SHA-256 of server, language, channel and codes; the codes
themselves are not written). The window opens with it, loads a fresh one
behind it and keeps it when the server cannot be reached; until a first
catalog is there it shows a loading indicator instead of "no add-ons". The file
is parsed with the same checks as a server answer and installing still needs
the server's signature.

**Code check of the day (S1.13.1, client 1.9.2):** four independent reviews
(security, logic, client, validator) and a hardening run.
- Customer catalog limit: decided from the customers of the valid codes, so
  it also holds for a paused customer or one without a current delivery
  (before, such a code saw the full catalog).
- Templates: a manual delivery ended by hand is never revived by someone
  else's template (only an admin or the add-on's owner may take over an ended
  or expired one); template deliveries notify the add-on's owner and staff
  like manual ones; changes and deletion notify the owners of affected
  customers; a seat limit alone no longer detaches; adding an add-on is not
  blocked by a withdrawn fixed version elsewhere; items replaced in one
  transaction; all template writes serialized; names without control or
  text-direction characters.
- Validator: language-neutral resources no longer pass the 21-language rule;
  elevation also via runas with any process start, CreateProcessWithLogon or
  Token and the COM elevation moniker; reason at most 500 characters; network
  through COM (WinHttpRequest, MSXML2) and processes through WMI count;
  `IMPORT_BY_ORDINAL` (warning) for numbered imports from system DLLs; name
  entries at most 80 characters on upload; a caption must be an object.
- A private add-on switched to public is reviewed again; AI review and
  translation buttons only for reviewers and admins; a ReadMe link must pass
  the host check; release notes go to the AI as data.
- Existing customers: retention also applies while switched off; 2000
  reports per address and hour, then 429 (the client tries again later); at
  most 20 new domains per address and day; an admin correction made while the
  AI answers is kept; unknown domains are matched again against portal
  customers; the audit log no longer lists domains.
- API tokens: the last-used stamp is written at most once a minute and a
  locked database no longer fails the request (20 parallel calls answered 500
  before); audit entries retry briefly when SQLite is locked; the S1.6.0
  status migration runs once.
- Client 1.9.2: the ReadMe host check ends at `?` and `#`; a waiting notice is
  dropped when a newer check result arrives; updates that need a newer Power
  PDF are not counted or offered in the updates view; old Help groups removed
  safely (also self-closing); no dot from a kept count when the background
  check is off; the classic dialog opens normally from "Updates"; the access
  answer tolerates whitespace; thread-safe host version and install id; more
  free-mail providers and no daily report where the license mode may not use
  the store; updates view keeps its scroll position and waits for the catalog.

**Delivery templates (S1.13.0):**
- New page "Delivery templates" (next to Deliveries): a template is a named
  set of add-ons, public and private mixed, each with "newest approved
  version" or a fixed approved version, optionally "Limit the catalog of its
  customers to their deliveries".
- Templates are linked: on the customer page one or more are assigned, their
  add-ons are delivered at once, and every later change of a template
  reaches all customers that have it. Manual deliveries stay possible next to
  them; for the same add-on the manual one wins. Changing a template delivery
  by hand (stages, pause, make live) or "Detach from the template" makes it
  manual. Add-ons that leave every template end; deleting a template ends its
  deliveries.
- Tables DeliveryTemplates, DeliveryTemplateItems, CustomerTemplates and
  Deliveries.TemplateId (all in the database, so in every backup). API:
  `/api/templates` (GET, POST, PATCH, DELETE) and
  `/api/customers/{cid}/templates` (POST, DELETE).

**Deliveries of any add-on, catalog limited to them (S1.12.0):**
- The customer page offers every add-on for a delivery, public and private
  (marked), not only private ones. A delivery of a public add-on fixes its
  version for the customer or, with the option below, is what it may use.
- New customer option "Limit the catalog to its deliveries" (off by
  default; on the new-customer form, under customer data and as
  `restrictCatalog` in `POST`/`PATCH /api/customers`). With one of its codes
  the store client lists only the delivered add-ons and the store client
  itself; other downloads answer 403 `NOT_DELIVERED`. With several codes the
  limit applies as soon as one belongs to such a customer; everything the
  codes deliver together is allowed. `GET /api/customer-code` reports
  `restricted`. Together with the policy `Store\CustomerCode` users cannot
  leave the limit; it is a usage rule, not copy protection. No client change.

**One "Updates" button in the Help tab (client 1.9.1):** the Help tab group
is `AddonStore::HelpTab` with a single button `AddonStore::HelpTab::Updates`,
always there; it opens the "Available updates" view, and while updates are
pending its icon gets the amber dot and its tooltip the number. The groups of
1.7.0 and 1.9.0 (`AddonStore::Updates`, `AddonStore::Help` with its extra
"Add-on Store" button) are removed from the user layout.

**Each own group once only (client 2.6.1, Dec 4, 2026):** colleagues with
client 1.9.1 (MSI of Oct 8, 2026, never updated: 1.9.x offers its own update
only in the store window) saw "Updates" four times in the Help tab; their user
layout held `AddonStore::HelpTab` four times, and the client only checked
whether the group was there. At every start the client now keeps the first
copy of `AddonStore::HelpTab`, `AddonStore::Store` and
`FeaturePack::AddonStoreHelp` and removes the others (`RemoveExtraGroups` in
`client/common/layoutpatch.h`, also self-closing copies; a copy without an end
tag is left alone; test `client/tests/layout_dedup_test.cpp`). The store
window's footer shows the client version ("Add-on Store 2.6.1"), which was
visible nowhere before.

**Find a Tool and SDK hygiene (client 2.6.2, Dec 4, 2026):** found with the plugin-checker skill of the
development team. The buttons "Add-on Store", "Updates" (Help tab) and the add-on help are registered with
`RVSearchToolAdd`, so Power PDF's search box at the top right lists them; short labels get the store name
in front ("Add-on Store Updates"). `std::wstring` locals moved out of `DURING` blocks (the SDK's longjmp
skips their destructors), and `AFX_MANAGE_MODULE_STATE` is the first statement of every host callback.

**Why a self-update did not arrive (client 2.6.3, Dec 7, 2026):** before, a failed self-update looked like
one that worked: Power PDF closed, started again, and the old client offered the same update at once (a
colleague on 2.4.0 tried again and again). Now `PSSelfUpdateFinish` writes `SelfUpdateTarget` to HKCU
(`kPSRegKey`) before the helper starts; the helper writes `SelfUpdateResult`: the exit code of the elevated
step (msiexec), or the Win32 code of the elevation that did not happen (1223 = Windows confirmation
cancelled; the PowerShell function is `Set-UpdateResult`, because a one-letter `R` is the built-in alias of
`Invoke-History`). At the next start (timer 10 s, after the restore notice) the client compares the target
with its own version; when it is still older it tells the user once per attempt why
(`SelfUpdateNoticed` = target|code), and the store window shows the same reason in the bar and on the
Updates card. Reasons in `store/selfresult.h` (test `client/tests/selfresult_tests.cpp`): cancelled, another
setup running (1618), Windows policy (1625/1643/1260), setup said yes but the old client still runs, no
result (Power PDF not closed in time), any other code with the path of the MSI log. Once the target version
runs, the record is cleared. The self-update is also no longer offered when the Power PDF fix pack is
older than the client entry's `minPowerPdfVersion` (`PSSelfUpdateOffered`); only the hotfix form
"2025.3.8" counts, the exe file version "2025.3.0.72" never blocks. Server S2.8.14 does the same in the
catalog.

**Accessibility tab from the add-on's own layout (client 2.6.4, Dec 9, 2026):** `fplayout::AddonGroupsFrom` reads an add-on's group from `<toolbar name="FeaturePack">` and from `<toolbar name="tool::accessibility">` (server S2.8.15). A fresh Power PDF 2026.4 profile has no user layout file and takes the add-on's layout as it is; where a profile keeps one (updated from 2025), `EnsureAccessGroup` still puts the group into the Accessibility tab. Test: section 12 of `client/tests/layout_access_test.cpp`. Open: on a fresh 2026.4 profile the other layout repairs (tab order, "Updates" group) have no file to work on either.

**Self-update 1624 when Windows and Power PDF share a language (client 2.6.5, Dec 9, 2026):** with a language in the MSI's summary template, msiexec applies the embedded transform of the Windows display language by itself ("Looking for storage transform: 1031"). The self-update passes Power PDF's language as `TRANSFORMS=:<LCID>`; when both were the same and not English, msiexec opened the same storage a second time (error 2203, STG_E_ACCESSDENIED) and stopped with 1624. Seen on a German Windows with German Power PDF, reproduced with an administrative install of a test MSI. `build_msi.py` now writes the template `x64;1033` and keeps all transforms embedded, so every client (also 2.6.4 and older, which write the update command) applies exactly one transform. Started by hand the MSI shows English dialogs unless `TRANSFORMS=:<LCID>` is given.

**Available updates (client 1.9.0):**
- The Help tab group is now `AddonStore::Help` (new atoms; the C1.7.0 group
  `AddonStore::Updates` is removed from the user layout) and always there
  with an "Add-on Store" button, so "Updates available" appears in it as soon
  as updates are found. Before, Power PDF left the group out when it had no
  visible button at start, and the button came only with the next start.
- "Updates available" and the one-time notice open the store window in its
  "Available updates" view: the Power PDF update (title, installed and new
  version, build date, the end-user text, "What's new" and "Hide"), the store
  client and every add-on update with its changelog, "Update all" for several
  add-ons, "All add-ons" switches to the full store.

**Stricter checks (S1.11.0):**
- All 21 Power PDF languages are required now. Name, description, changelog
  and screenshot captions need `zh-Hans`, `zh-Hant`, `ja`, `ko` and `ar` as
  well, the layout needs the UILayout folders `CHS`, `CHT`, `JPN`, `KOR` and
  `ARA`, and the .zxt needs string tables in these five languages.
  `NAME_NOT_LOCALIZED`, `LANG_TEXT_EXTENDED`, `LANGS_EXTENDED_MISSING` and
  `UI_LANGS_EXTENDED` used to be warnings; they are errors now. The offline
  packer `make-ppak.ps1` checks all 21 languages too.
- Every version of a private add-on needs an approval before a customer
  delivery hands it out. It waits in the review queue like a public one
  (status `submitted`), and a reviewer approves it in one step. Until then
  only the developer's personal test code shows it.
- New security checks on the .zxt. `ELEVATION_UNDECLARED` (error): the
  binary can start programs with administrator rights (ShellExecute with
  `runas`), but the manifest has no `"elevation": {"reason": "..."}` (20 to
  500 characters). `ELEVATION_DECLARED` (warning): the reason is given, and
  the reviewer checks what runs elevated and why. `COMMAND_SHELL` (warning):
  the binary can start cmd.exe, PowerShell or another script host.
  Short words such as `runas` or `cmd.exe` are now searched directly in the
  binary (ASCII and UTF-16, any position); the string scan before only saw
  texts of 8 characters or more.
- Versions already in the store are not checked again. Uploads of the store
  client need all 21 languages and the elevation reason too (its packaging
  spec declares the elevated install step; `tools/make_ppak.py` passes
  `elevation` through).
- A customer delivery of a private add-on can be set up while its first
  version still waits for review; it follows "newest" and hands out the
  version once it is approved. Switching an approved private add-on to public
  offers its approved versions.
- AI review aid: written in English by default (setting `Ai.ReviewLanguage`,
  Settings, AI assistant). Next to it a language list and "Show in this
  language" translate the stored aid once and keep the translation
  (`PackageVersion.AiReviewTranslationsJson`); "Show the original" goes back.
  Creating it again drops the translations.
- Power PDF updates: "Check now" also reads suggested release lines and shows
  what it found as a preview in "Detected as current"; clients get no hint
  and no mail goes out until the line is set to "Maintained". Saving a
  suggested line as maintained checks it right away (detection mail, client
  hint). The release line fields use the full width.

**Existing customers (S1.10.0, client 1.8.0):**
- The navigation entry "Customers" is now "Deliveries" (customer codes and
  private add-ons, unchanged).
- New admin area "Existing customers": which companies use the store, with
  installations (active in the last 30 days), Power PDF and store versions,
  installed add-ons and how many installations run an older add-on version.
  Search over company, domain and add-on, pages of 25/50/100, a detail view
  per company with the installation list (hash only).
- Off by default. Settings, data protection, card "Existing customers
  (evaluation)": switched on only after the GDPR confirmation (legal basis,
  users informed, retention period 7 to 730 days, default 180), recorded with
  name and time in the audit log. While it is off, the area and its
  navigation entry do not exist and reports are ignored. Switching off can
  also delete all data.
- Client 1.8.0 reports once a day `POST /api/client/inventory` (store client
  User-Agent only, otherwise 403 `CLIENT_ONLY`): install id (stored as a
  hash), the **domain** of the Cloud License Server sign-in (HKCU
  `Identity\email`; never the address), license mode, Power PDF and client
  version, installed add-ons with versions. Free-mail domains are refused.
  Only the last state per installation is kept; not seen within the retention
  period: deleted. Policy `Store\Inventory` 0 switches the report off.
- The company behind a domain is found every 15 minutes: first the contact
  e-mails of the portal's customers, then the AI assistant (the domain is
  passed as data; unknown gives an empty answer, at most 3 tries). Admins
  correct the name, look it up again or delete a domain's data; a corrected
  name is never overwritten.

**Store notification instead of own Power PDF updates (S1.9.0, client 1.7.0):**
- Power PDF Business brings its own Update Manager from 2026.4; the store is
  not part of it. So the store installs no Power PDF updates (stages 2 and 3
  of the concept are dropped), and release lines have "Power PDF updates
  itself" (preset from 2026.4): their clients get no store hint.
- Client 1.7.0: a button "Updates available" in Power PDF's Help tab
  (group `AddonStore::Updates`, added to the user layout at start), visible
  only while updates for the store, installed add-ons or Power PDF (lines
  without an Update Manager) are pending; the last count is kept in HKCU
  `PendingUpdates`, so the button shows right at the next start.
- One notice per new update ("Open the Add-on Store now?"), on by default
  under Options and switchable off (policy `Store\UpdateNotice` 0/1); the
  updates already shown are kept in HKCU `NotifiedUpdates`.

**Power PDF update hints, stage 1 (S1.8.0, client 1.6.0; concept
docs/concepts/powerpdf-updates.md):**
- Settings, "Power PDF updates": off by default. Once switched on, the server
  reads the documentation overview and the watched page of every release line
  once a day (also "Check now"). A new major version on the overview becomes a
  proposed release line (status "Suggested") that an admin confirms; lines run
  in parallel (e.g. 2025.3 and 2026.4).
- Each line has its watched page (DocShield portal page), a pattern (group 1 =
  update version, default `ReadMe-TungstenPowerPDFBusiness-(2025\.3\.\d+)\.htm`),
  a status (maintained, security updates only, ended), an optional end of
  support and an optional hint about a newer major version.
- The portal page builds its ReadMe link in JavaScript, so the pattern is
  searched in the whole page and the ReadMe address follows the DocShield
  scheme `/PowerPDF/<lang>/<folder>/print/<file>`; title and build date come
  from the ReadMe. A page that no longer matches is reported, not ignored.
- New update or new major version: email to the admins (event
  "PowerPdfUpdate") and a tile on their start page. Optional AI text for end
  users in 21 languages, accepted or discarded by an admin; the ReadMe is
  passed to the AI as data.
- Fetching: HTTPS on the allowed hosts only (default
  `docshield.tungstenautomation.com`), no redirects to other hosts, 2 MB and
  20 s limits; http://localhost only on a development server (tests).
- S1.8.1: the section shows "Detected as current" (newest update, build
  date, detection and last check per line, ReadMe link) and "How a client
  sees it": enter a version and see whether a client gets the hint, and why
  not.
- `GET /api/powerpdf/update?version=<VersionLong>&lang=` answers the store
  client; nothing for a license mode the store does not allow.
- Client 1.6.0: Options, "Show a hint when an update for Power PDF is
  available" (on by default since client 1.6.1, as the server answers
  nothing until its admins switch the hints on; policy
  `Store\PowerPdfUpdates` 0/1 locks it).
  The store window shows a banner with the update, the text, "What's new"
  (opens the official ReadMe, only https on tungstenautomation.com) and "Hide"
  (until a newer update). Nothing is downloaded or installed.

**Allowed license modes (S1.7.0, client 1.5.0):**
- Settings has a new category "Add-on Store": the admins choose which Power
  PDF installations may use the store, by license mode: Cloud License Server
  (SaaS), License Server on premises, serial number, unknown (also store
  clients before 1.5.0). All are allowed by default.
- Client 1.5.0 reads the mode from `HKLM\SOFTWARE\Kofax\PDF\V1` (subkey
  `CLS` with `LicenseURL` = cloud, `SerialNumber` filled = serial, otherwise
  unknown; on-premise License Server is not told apart yet) and sends it as
  `X-License-Mode` with every request.
- At start and every 4 hours it asks `GET /api/client/access`. For a mode
  that is off it hides its ribbon button (the decision is kept in HKCU
  `StoreAccess`, so the button stays hidden offline); installed add-ons keep
  working.
- For a mode that is off, the catalog lists only the store client itself
  (so every client can still update) and add-on downloads answer 403
  `LICENSE_MODE_NOT_ALLOWED`. The website and API callers are not affected.
  The mode is reported by the client: a usage rule, not copy protection.

**Approval for beta or live, personal test code (S1.6.0):**
- A new upload waits for review (status `submitted`). No store client gets
  it yet, also not in the beta channel.
- Reviewers approve it **for beta** (clients with the beta option) or **for
  the live store**, or reject it. A version approved for beta can go live
  later; the review queue lists those under "In beta, ready for the live
  store".
- Setting a live version back to beta keeps it approved for beta. A withdrawn
  version is restored to the stage it was approved for.
- Every developer can create a **personal test code** (profile page or
  `GET`/`POST`/`DELETE /api/me/test-code`). Entered in the store window like a
  customer code, it shows the newest version of each of the developer's
  add-ons, also one that waits for review ("For Test: <name>", catalog
  channel `test`). It shares the guessing limit of customer codes.
- Private add-ons still need no approval: customer deliveries hand out a
  version that waits for review. (Changed in S1.11.0: private versions need
  an approval too.)
- Existing data: beta versions nobody reviewed become `submitted`; reviewed
  ones stay approved for beta.

**S1.5.1:** the customer page tells where the code goes now: the store
window's *Customer code* button (up to 10 codes per computer) or the policy
`CustomerCode`.

**Client 1.4.3:** the store window lists the add-ons installed on this
computer first, under *Installed (n)* with the number of updates; updates come
first, then the rest by name, add-ons no longer offered last. *More add-ons*
follows below. A search by need keeps its own ranking. Client 1.4.4 orders the
installed ones by origin: from a customer code first, then installed by hand,
then no longer offered (updates first in each group). Client 1.4.5 fixes the
code dialog after adding or removing a code (it read the host's code object as
the list and stopped half-drawn); a faulty page message now closes the dialog
instead of freezing the window. Client 1.4.6 manages customer codes in the
store window only; the Options page just shows how many codes are stored
(policy-set codes count too). Without the WebView2 runtime or with ClassicUI
the classic dialog opens, which has no code management, so the Options page
keeps its input field there.

**New navigation, preview (S1.5.0):**
- After signing in, everyone can switch to a new navigation: the footer link
  *Try the new navigation (preview)* turns it on, and *Classic navigation* in
  the account menu turns it off again. The choice is stored per browser
  (cookie `pp_shell`); the classic top bar stays the default.
- The new navigation has a sidebar with groups (My work, Review,
  Administration, Help). Reports and Settings show their sections as
  sub-items in the sidebar; since S1.18.0 Settings also holds problem reports,
  Send to and the audit log for admins. On small screens the sidebar opens from the menu
  button.
- The account menu (avatar) holds the profile, the language, the switch back
  and *Sign out*.
- The new start page `/Start` shows tiles: downloads of the last 30 days,
  add-ons, new problem reports, the review queue, customers, the rating and
  access requests, each role with its own tiles. Quick actions and the newest
  problem reports follow. With the new navigation, signing in opens this page.
- The catalog, the add-on pages and the disclaimer keep their layout in both
  modes.
- Long values in table cards wrap on phones (one page overflowed at 390 px).

**Code check of the day (S1.4.3, client 1.4.2):** three independent reviews of
all changes since S1.3.0, with these fixes:
- Installation seats are claimed one at a time (6 parallel downloads for 2
  seats: exactly 2), with a unique index and retries on a busy database.
- Links in mails to admins only follow trusted hosts.
- Display names are compared culture-independently, and the reply limit is
  counted per account.
- The plug-in page pages through all reports again.
- The packers require author and contact.
- `pluginstore_bin.h` gets `PLUGINSTORE_BIN_DLLS` and
  `PluginStoreBinAvailable()`: a missing DLL never falls back to the Windows
  search.
- Client 1.4.2 removes several add-ons one by one (a locked one does not stop
  the others) and fetches the whole catalog for the code preview.
- The client keeps the last security block list across restarts, and its
  staging folder gives its owner no implicit rights.
- Installed add-ons that are no longer offered are named from the manifest's
  name and never offer an update.

**Customer codes and installations (S1.4.2, client 1.4.1):**
- The store window keeps up to 10 customer codes. Each code shows its customer
  and the add-ons it unlocks.
- Removing a code first names the add-ons that came with that code only, then
  removes them together with the code (one administrator confirmation).
- Add-ons the catalog no longer offers stay listed as "No longer offered", so
  they can still be removed.
- A delivery of a private add-on may allow a number of installations
  (`maxInstalls`, default unlimited). The client sends its random installation
  id with the codes, and the server stores only a hash per delivery.
- A download takes a seat and an update keeps it. Removing the add-on frees
  the seat (`POST /api/deliveries/release`).
- When every seat is in use, a new installation is refused with a clear
  message (`SEATS_EXHAUSTED`).
- The limit is a fair-use count, not copy protection (S1.4.3). Claims are
  serialized, and a unique index keeps one seat per installation. New seats
  are limited to 200 per address and hour.
- Releases also work for paused or ended deliveries. Freed entries are
  deleted after 180 days, and the portal can free all installations not seen
  for 90 days at once.
- `maxInstalls` is checked before anything is saved and applies to private
  add-ons only.
- The customer page shows "Installations: 3 / 10" with every installation and
  a "Free" button. The store window shows the same count per add-on.
- `GET /api/customer-code` also returns the add-on ids and installations.
- Changelogs are read by end users as "What's new"; the guide asks for plain
  wording.

**S1.4.1:**
- `author` and `contactEmail` are mandatory (`AUTHOR_MISSING`,
  `CONTACT_MISSING`); `make_ppak.py` stops early without them.
- The plug-in page of a private add-on shows its author, contact and
  category.
- The portal is 1280 px wide, every table scrolls in its own frame, and long
  ids, mail addresses and codes wrap. Checked at 390 to 1440 px: no page
  overflows any more.

**Four-part versions (S1.4.1):** a version has three numbers and an optional
fourth, e.g. `1.2.0` or Power PDF's Year.Quarter.Update(.Fix) `2026.4.0.3`.
Every part is compared as a number, and a missing fourth part counts as 0.
With three parts the binary's fourth FILEVERSION field stays free for a build
number; a four-part version must match the whole FILEVERSION. The current
store clients already compare four parts, so no client update is needed.

**Own DLLs, localized names, English dossier (S1.4.0, client 1.4.0):**
- Add-ons may bring their own x64 DLLs in `bin/` (listed in `files.bin`).
  The client installs them to `Plug-Ins\<Name>\bin\`; nothing is installed
  outside the Plug-Ins folder.
- The .zxt must delay-load them through the MIT loader header
  `GET /api/sdk/pluginstore_bin.h`.
- The server checks every DLL like the .zxt. It refuses programs, direct
  imports, system or runtime names and names another add-on already ships.
- Store clients before 1.4.0 are offered the newest version without `bin/`.
  DLLs that Power PDF has loaded are moved aside on update or removal and swept
  later, no reboot.
- `tools/make_ppak.py` takes `"bin": [...]` in the spec.
- The catalog name should exist in every language (`NAME_NOT_LOCALIZED`, a
  warning that admins can make mandatory under Settings, Rules; an error
  since S1.11.0).
- The audit dossier opens in English and offers all 21 languages.
- Private add-ons show approval as an optional review, since customer
  deliveries hand out the newest checked version anyway. (Changed in
  S1.11.0: the approval is required.)

**Security hardening (S1.3.1, client 1.3.1):** after a full code audit and
hardening test:
- Password reset links are only built on the configured public address (or
  localhost and the App Service host name). A forged `Host` header gets none.
- Behind Azure's forwarded headers the client IP can no longer be spoofed.
- Reviewers never approve their own add-ons. Admins can do so only while the
  four-eyes rule is off.
- Admins never see another admin's reset link.
- Changing or resetting a password revokes all API tokens of the account.
- Display names are unique.
- Uploads: at most 60 per account and hour. ZIP entry counts are checked
  before unpacking.
- Request bodies outside the uploads are limited to 2 MB.
- The import-table scan and the text checks are protected against crafted
  binaries and backtracking patterns.
- AI prompts keep all third-party text (names, file names, hosts) inside
  marked data blocks with control characters removed.
- Developer replies to reporters are labelled as such and limited to 50 a day.
- Catalog texts refuse text-direction overrides.
- The retention purge runs set-based in the database.
- Dates use the Gregorian calendar in every language.

Client 1.3.1 refuses downgrades, protects its staging folder, keeps the last
good blocklist when the server is unreachable and locks down the store
window's WebView2.

**21 Power PDF languages (S1.2.0, client 1.3.0):** Power PDF has 21 UI
languages. Portal, store window, MSI and catalog follow all of them: the 16
European ones plus Simplified Chinese (`zh-Hans`, UILayout `CHS`), Traditional
Chinese (`zh-Hant`, `CHT`), Japanese (`ja`, `JPN`), Korean (`ko`, `KOR`) and
Arabic (`ar`, `ARA`, right to left: the portal and the store window mirror
their layout, message boxes read right to left). For add-ons the 16 stay
mandatory; the five further ones are recommended and reported as warnings
(`LANG_TEXT_EXTENDED`, `LANGS_EXTENDED_MISSING`, `UI_LANGS_EXTENDED`), which
admins can make mandatory under *Settings, Rules*. Since S1.11.0 all 21 are
required and these codes are errors. The translations of the
five languages were machine-made; a review by native speakers is recommended
before customers in these markets use the store.

**Add-ons without ribbon buttons (S1.1.1):** an add-on that only works inside
a Power PDF feature (for example an engine for an assistant) declares
`"ui": "none"` in manifest.json. It ships no `UILayout/` and no
`ribbonAtomNamespace` (a layout is refused with `UI_NONE_HAS_LAYOUT`; since
S1.2.1 a package without UILayout and without this declaration is refused
with `UILAYOUT_MISSING`, so the declaration is the creator's confirmation), the
ribbon rules do not apply, every other check does (binaries, licenses, source,
compliance, network/injection/download checks, languages of visible texts).
The description must say where the function appears and how to switch it off
(`UI_NONE_DESCRIPTION`, approval condition R5). The catalog carries
`"ui": "none"` (TSV column 22); client 1.2.1+ shows "no ribbon buttons" in the
store window. The offline packer no longer requires UILayout for such add-ons.

**Problem report queue and dashboard (S1.1.0):** reports from the store window
(with up to 3 attachments: PNG, JPEG, PDF or text, 5 MB each, 10 MB together,
checked by content) land in the queue *Problem reports* (`/Issues`): developers
see their own add-ons, admins all. Sections by status on the left (open,
in progress, waiting, done, declined), filters, paging; each report has its
log, attachments, AI assessment, assignment, internal notes and replies that
are mailed to the reporter. The same queue is an API for AI assistants with a
token: `GET /api/feedback`, `GET /api/feedback/{id}` (+ `/attachments/{aid}`),
`PATCH /api/feedback/{id}`, `POST /api/feedback/{id}/notes`. Attachments live
in the database (so in every backup); attachments, log and reply address of
reports closed longer than the retention period (Settings, IP address logging;
default 180 days) are deleted. *Dashboard* (`/Insights`, `GET /api/insights`)
shows each developer downloads per day and version, ratings, active reports and
the Power PDF and Windows versions, architecture, language, country and channel
of the users; admins see all add-ons and can pick one developer.

**Documentation page (S1.0.12):** *Documentation* in the top menu (`/Docs`, also `/Admin/Docs`;
all signed-in users, so developers too; also under Settings and linked from the API and Rules pages)
lists every document in one place: the two PDFs, the rules and checklist, the
guides AI assistants read (agent guide, manual upload, llms.txt, AGENTS.md,
SKILL.md) and the API tools. Every link opens in a new tab; each card shows the
full address with a copy button.

**Security checks and blocks (S1.0.11):** the validator reads the import
tables of every binary. Network functions without a declared external service
(`NETWORK_UNDECLARED`), writing into other processes (`PROCESS_INJECTION`) and
downloading code at run time (`RUNTIME_DOWNLOAD`) are errors; starting
processes (`PROCESS_START`), services or Run keys (`PERSISTENCE`) and plain
http:// addresses (`INSECURE_HTTP`) are warnings the reviewer sees. A source
that switches off HTTPS certificate validation is refused
(`TLS_CHECK_DISABLED`). Admins block a version or a whole add-on on its plug-in
page, with a reason users see: a block withdraws it, a blocked add-on takes no
uploads (`PACKAGE_BLOCKED`), and `GET /api/blocked` publishes the list (SHA-256
of the lowercase id, version or `*`, reason). Client 1.1.5+ reads that list 20
seconds after start and every 4 hours (also with update notices off), asks
once per session to remove a blocked add-on, and shows a red notice with
"Remove now" in the store window. Lifting a block leaves the versions
withdrawn until they are restored.

**Mandatory conditions (S1.0.10):** the Rules page opens on the numbered
conditions a plug-in must meet, first for the **import** (A1 to E4, checked
automatically on every upload) and then for the **approval** (R1 to R4 and the
store's own, confirmed by the reviewer). Admins change the wording of any
condition (reset restores the standard) and add approval conditions. The
approval form lists every approval condition as a required box; the server
refuses an approval without all of them and records the confirmed ids in the
audit log. The agent guide shows the store's wording (checklist sections F and
G) and `GET /api/rules` lists the conditions under `data.conditions`.
The two PDFs, *Mandatory requirements for add-ons* and the *Manual*, are on the
API page (`/docs/AddonStore-Requirements.pdf`, `/docs/AddonStore-Manual.pdf`);
`tools/make_manual.py` regenerates both and copies them to `wwwroot/docs`.

**Rules page and API (S1.0.9):** every rule the store checks, grouped into
13 areas, is listed under *Settings, Rules* (`/Admin/Rules`, readable by all
signed-in users) and at `GET /api/rules`. Admins extend them there: **house
rules** (guidelines in plain words that reviewers check at approval, or
recommendations) and **mandatory warnings** (the validator then refuses the
upload). Both appear in the agent guide's pre-flight checklist (section F) and
in the manual; they are stored in AppSettings and therefore in every backup.

Web readers that summarize long pages lose detail, so the hard rules and the
manual upload also have short pages of their own (S1.0.8):
`/api/agent-guide/checklist` (HTML `/agent-guide/checklist`) and
`/api/agent-guide/manual-upload`.

The offline packer `GET /api/tools/make-ppak.ps1` (Windows PowerShell 5.1, no
network, no token) fills `architectures`/`files`/`sha256` and writes the .ppak,
the source ZIP and the upload package:

```powershell
powershell -ExecutionPolicy Bypass -File make-ppak.ps1 -Package .\ppak -Source . -Out .\dist
```

## Send to (S1.17.0 to S2.8.10, removed)

"Send to" (documents between confirmed contacts in Power PDF) was part of the
server from S1.17.0 to S2.8.10. It is not meant for the business offering and
was taken out in S2.8.11: code, admin pages, texts, documentation and, once at
start-up, its tables and settings. Installed copies of the add-on get
`503 SENDTO_DISABLED` on `/api/sendto/*` (the answer they know for a
switched-off service), old invitation links a short page (410).

## UAT environments (S1.21.0)

A second, separate store can serve as UAT (test system) of the production
store; concept and stages in `docs/concepts/master-child.md`. Stage E1 is the
pairing:

- The mode (on its own or UAT) and the test system marking are set under
  *Settings, Features* (S1.22.1); pairing, codes and handovers are on
  *UAT environments* (`/Admin/Uat`).
- A server runs on its own until an admin adds a UAT on `/Admin/Uat`. "Add UAT" creates a one-time
  pairing code (15 minutes, only its hash is stored). Without a UAT and without
  an open code `/api/federation/*` answers 404.
- The UAT admin switches the mode to *UAT* and enters the production address
  (https) and the code. The UAT sends its own ECDSA P-256 key and receives the
  production server's federation key (separate from the package signing key,
  both protected by Data Protection like the signing key and part of backups).
- Every later request of the UAT is signed (method, path, Unix time, nonce,
  SHA-256 of the body; at most 5 minutes off, each nonce once), every answer of
  production as well. Production admins block or remove a UAT at any time.
- A UAT shows the band "UAT environment, not production" on every page and
  "UAT" in the page title; the JSON catalog and `/api/client/access` report
  `"environment": "uat"`.
- Admin API: `/api/admin/uat` (agent guide, section *UAT environments*).
- Test PCs (S1.21.1, E1b): the UAT page offers a `.reg` for test PCs
  (`ServerUrl` and `TrustedSigningKeys` under HKLM, see the agent guide) and one
  back to production, and warns when the UAT signs with the production key.
- Handing versions to production (S1.22.0, E2): on a paired UAT the owner of an
  add-on or an admin clicks "Hand over to production" at an approved version.
  The UAT sends the exact .ppak and source ZIP it tested (two signed steps);
  production checks the hashes, runs every automatic check and stores the version
  as submitted with its UAT origin. Production reviewers decide; whoever uploaded
  the version in the UAT cannot approve it in production.
- State and catalog (S1.23.0, E3): the UAT shows the state of every handed-over
  version on production (submitted, beta, live, rejected with its reason,
  withdrawn), asked every 15 minutes and on demand. Production sees where the
  UAT's catalog entry differs and an admin takes it over with one click. Handed
  over versions are always submitted as the admin who added the UAT.
- Production's released state in the UAT (S1.24.0, E4): on a paired UAT
  "Take over now" (and once a day, when switched on under Settings, Features)
  copies production's released public add-ons the UAT is missing, released there
  without review or mails; versions the UAT tests in a newer version stay. Never
  private deliveries, customers or the store client.
- Delivery templates (S1.24.0, E5): a UAT hands a template to production
  without its customers; production creates or updates it, unless it has
  assigned that template to customers already.
- Without a pairing none of this runs; a server on its own works as before.
- The role and the marking are separate: a UAT can drop the test system marking
  (band, environment `uat`) when it stays in productive use for its own
  customers, for example our Azure store as development server of a company store.
- The client marking "from the test system" follows (client part of E1b).

## Local development

```bash
dotnet run --project server/src/AddonStore.Web --urls http://localhost:5190
```

SQLite and package storage land in `server/src/AddonStore.Web/data/`.
The client's default server URL is `https://addon.power-pdf.de` (the Azure address `https://ppdf-store.azurewebsites.net` keeps working and is the client's second address since 1.9.17); point it at `http://localhost:5190` for local development via *File → Options → Add-on Store* (an own address switches the second address off).

Client tests (console programs, no Power PDF needed): `client\tests\run_tests.cmd`
runs the unit tests of the second address (`client/tests/failover_tests.cpp`);
`client\tests\run_tests.cmd live` also runs the real `client/store/http.cpp`
against the real hosts (`client/tests/http_live.cpp`, needs the internet).

## Versions and releases

Server and client are versioned independently and are easy to tell apart on GitHub:

| Part | Prefix | Source of the number | Example |
|---|---|---|---|
| Server (web app, API) | `S` | `VERSION` | `S0.5.0` |
| Client (ribbon add-on, MSI) | `C` | `client/common/version.h` | `C0.3.4` |

- Every release commit starts with its version, e.g. `S0.5.0: …` or `S0.5.0 + C0.3.4: …`,
  so the Actions run list shows which version a build carries.
- After a successful build on `main`, CI creates the Git tag and a GitHub Release
  for every server or client version that does not have one yet (*Releases* in
  the sidebar). Server builds are also pushed as container tag `ghcr.io/mnimtz/pluginstore-powerpdf:S<version>`.
- The running server shows its version in the page footer (`Add-on Store S0.5.0`)
  and in `GET /api/ping`.

## Repository layout

```
server/src/AddonStore.Web/   ASP.NET Core 10 app (Razor Pages + minimal API)
  Api/                       endpoints, agent guide, manifest schema
  Validation/                the package validation pipeline
  Services/                  submission, tokens, audit, notifications, catalog
  Pages/                     publisher + admin web UI, Tungsten-branded
  Resources/                 SharedResource.<lang>.resx, 21 languages (English = the keys)
client/                      Add-on Store ribbon add-on (C++/MFC .zxt)
infra/azuredeploy.json       1-click ARM template
Dockerfile                   container build, published to GHCR by Actions
docs/                        project plan, brand guide, images
VERSION                      single source of truth, shown in the footer
```

## License

MIT, see [LICENSE](LICENSE).

Third-party components keep their own licenses: the server image carries
`/app/THIRD-PARTY-NOTICES.md` ([server/THIRD-PARTY-NOTICES.md](server/THIRD-PARTY-NOTICES.md),
generated by `tools/gen_third_party_notices.py`), the inventory of server, client and
plug-ins is [docs/LICENSES-THIRD-PARTY.md](docs/LICENSES-THIRD-PARTY.md).

**Trademark note:** *Tungsten Automation*, *Power PDF* and the Tungsten logo
are property of Tungsten Automation Corporation. This project uses the brand
for internal look-and-feel consistency.
