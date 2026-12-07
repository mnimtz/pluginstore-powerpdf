// install.cpp - see install.h.

#include "stdafx.h"
#include "install.h"
#include "catalog.h"
#include "http.h"
#include "powerpdfpath.h"
#include "layoutpatch.h"
#include "logging.h"
#include "settings.h"
#include "signature.h"
#include "blocklist.h"
#include "manualentry.h"
#include "loc.h"
#include "Resource.h"
#include "access.h"
#include "hostversion.h"
#include "selfresult.h"
#include "version.h"
#include <bcrypt.h>
#include <shellapi.h>
#include <wincrypt.h>
#include <vector>
#include <algorithm>

#pragma comment(lib, "bcrypt.lib")
#pragma comment(lib, "crypt32.lib")

extern "C" HINSTANCE gHINSTANCE;

namespace {
// C2.6.3, HKCU kPSRegKey: the self-update in flight and its outcome (selfresult.h)
const wchar_t* kSelfTarget = L"SelfUpdateTarget";
const wchar_t* kSelfResult = L"SelfUpdateResult";
const wchar_t* kSelfNoticed = L"SelfUpdateNoticed";
}

// ---------------------------------------------------------------------------
// helpers
// ---------------------------------------------------------------------------

static std::wstring PluginsDir()
{
    std::wstring bin = cspath::FindBin((HMODULE)gHINSTANCE);
    if (bin.empty()) return L"";
    return bin + L"\\Plug-Ins";
}

static std::wstring Sha256File(const std::wstring& path)
{
    std::wstring result;
    BCRYPT_ALG_HANDLE alg = NULL;
    BCRYPT_HASH_HANDLE hash = NULL;
    if (BCryptOpenAlgorithmProvider(&alg, BCRYPT_SHA256_ALGORITHM, NULL, 0) != 0)
        return result;

    do
    {
        if (BCryptCreateHash(alg, &hash, NULL, 0, NULL, 0, 0) != 0) break;

        HANDLE f = CreateFileW(path.c_str(), GENERIC_READ, FILE_SHARE_READ, NULL,
                               OPEN_EXISTING, FILE_FLAG_SEQUENTIAL_SCAN, NULL);
        if (f == INVALID_HANDLE_VALUE) break;

        std::vector<BYTE> buf(1 << 20);
        DWORD got = 0;
        BOOL ok = TRUE;
        while ((ok = ReadFile(f, buf.data(), (DWORD)buf.size(), &got, NULL)) && got > 0)
            if (BCryptHashData(hash, buf.data(), got, 0) != 0) { ok = FALSE; break; }
        CloseHandle(f);
        if (!ok) break;

        BYTE digest[32] = { 0 };
        if (BCryptFinishHash(hash, digest, sizeof(digest), 0) != 0) break;

        wchar_t hex[65] = { 0 };
        for (int i = 0; i < 32; ++i) swprintf_s(hex + i * 2, 3, L"%02x", digest[i]);
        result = hex;
    } while (false);

    if (hash) BCryptDestroyHash(hash);
    if (alg) BCryptCloseAlgorithmProvider(alg, 0);
    return result;
}

// Minimal value scraper for OUR OWN manifest.json files ("key": "value").
static std::wstring JsonValue(const std::string& json, const char* key)
{
    std::string needle = std::string("\"") + key + "\"";
    size_t k = json.find(needle);
    if (k == std::string::npos) return L"";
    size_t colon = json.find(':', k + needle.size());
    if (colon == std::string::npos) return L"";
    size_t q1 = json.find('"', colon + 1);
    if (q1 == std::string::npos) return L"";
    size_t q2 = json.find('"', q1 + 1);
    if (q2 == std::string::npos) return L"";
    std::string v = json.substr(q1 + 1, q2 - q1 - 1);
    wchar_t w[512] = { 0 };
    MultiByteToWideChar(CP_UTF8, 0, v.c_str(), -1, w, 511);
    return w;
}

std::vector<PSOldInstall> PSFindOldInstalls()
{
    std::vector<PSOldInstall> out = PSFindOldInstallsFrom(cspath::FindRoot((HMODULE)gHINSTANCE));
    FPLogW(L"[Store] %u add-on(s) found in other Power PDF folders", (unsigned)out.size());
    return out;
}

std::wstring PSInstalledVersion(const std::wstring& zxtName)
{
    std::wstring dir = PluginsDir();
    if (dir.empty() || !PSIsValidZxtName(zxtName)) return L"";
    std::wstring manifest = dir + L"\\" + zxtName + L"\\manifest.json";
    HANDLE f = CreateFileW(manifest.c_str(), GENERIC_READ, FILE_SHARE_READ, NULL,
                           OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, NULL);
    if (f == INVALID_HANDLE_VALUE)
    {
        // No manifest: treat a present .zxt as installed with unknown version.
        if (cspath::FileExists(dir + L"\\" + zxtName + L".zxt")) return L"?";
        return L"";
    }
    DWORD size = GetFileSize(f, NULL);
    std::string json(size > 0 && size < 1 << 20 ? size : 0, 0);
    DWORD got = 0;
    if (!json.empty() && (!ReadFile(f, json.data(), size, &got, NULL) || got != size)) json.clear();
    CloseHandle(f);
    return JsonValue(json, "version");
}

// Id in the installed store manifest of <zxtName> ("" when there is none).
static std::wstring InstalledId(const std::wstring& zxtName)
{
    std::wstring dir = PluginsDir();
    if (dir.empty()) return L"";
    return JsonValue(psold::ReadSmall(dir + L"\\" + zxtName + L"\\manifest.json"), "id");
}

// Download cap: what the catalog announced, never more than 300 MB (C1.3.1).
static unsigned long long DownloadCap(unsigned long long announced)
{
    const unsigned long long max = 300ull * 1024 * 1024;
    return announced > 0 && announced < max ? announced + 65536 : max;
}

// ---------------------------------------------------------------------------
// PowerShell children: full path, script passed in memory (-EncodedCommand),
// so no script file exists that another process could change in between.
// ---------------------------------------------------------------------------

// PowerShell single-quoted literal: every single-quote character doubles
// (PowerShell also treats U+2018, U+2019, U+201A and U+201B as quotes).
// Download target in the user's TEMP, unique per run: two runs for the same
// package (a store window reopened while the first one still works) never
// share or delete each other's file.
// The name is built from a fresh GUID only (no catalog values in file paths).
static std::wstring TempPackagePath(const PSCatalogEntry& e)
{
    (void)e;
    wchar_t tempDir[MAX_PATH] = { 0 };
    DWORD n = GetTempPathW(MAX_PATH, tempDir);
    if (n == 0 || n >= MAX_PATH) return L"";   // never fall back to a relative path
    GUID g = { 0 };
    if (FAILED(CoCreateGuid(&g))) return L"";
    wchar_t name[64] = { 0 };
    swprintf_s(name, 64, L"addonstore-%08lx%04x%04x%02x%02x%02x%02x%02x%02x%02x%02x.ppak",
               g.Data1, g.Data2, g.Data3, g.Data4[0], g.Data4[1], g.Data4[2], g.Data4[3],
               g.Data4[4], g.Data4[5], g.Data4[6], g.Data4[7]);
    return std::wstring(tempDir) + name;
}

static std::wstring PsQuote(const std::wstring& v)
{
    std::wstring r = L"'";
    for (wchar_t c : v)
    {
        r += c;
        if (c == L'\'' || c == 0x2018 || c == 0x2019 || c == 0x201A || c == 0x201B) r += c;
    }
    return r + L"'";
}

static std::wstring SystemPath(const wchar_t* rel)
{
    wchar_t sys[MAX_PATH] = { 0 };
    UINT n = GetSystemDirectoryW(sys, MAX_PATH);
    if (n == 0 || n >= MAX_PATH) return std::wstring(L"C:\\Windows\\System32\\") + rel;
    return std::wstring(sys) + L"\\" + rel;
}

static std::wstring PowerShellExe() { return SystemPath(L"WindowsPowerShell\\v1.0\\powershell.exe"); }

// PowerShell helpers for an add-on's own DLLs in Plug-Ins\<Name>\bin\ (C1.4.0). A DLL that
// Power PDF has loaded cannot be deleted, but it can be moved: Clear-Bin moves such files
// aside as Plug-Ins\.psold-<guid>-<file>, which the next store operation sweeps. Install-Bin
// copies only *.dll directly from the package's bin\ (the server allows nothing else).
// The lines between the markers are also run by the client test (scratchpad c140_bin_test).
static std::wstring BinFunctions()
{
    return std::wstring() +
        // BIN-PS-BEGIN
        L"function Clear-Bin($dir) {\r\n" +
        L"  if (-not (Test-Path -LiteralPath $dir)) { return }\r\n" +
        L"  foreach ($f in @(Get-ChildItem -LiteralPath $dir -Force -Recurse -File)) {\r\n" +
        L"    try { Remove-Item -LiteralPath $f.FullName -Force }\r\n" +
        L"    catch { Move-Item -LiteralPath $f.FullName -Destination (Join-Path $plugins ('.psold-'+[guid]::NewGuid().ToString('N')+'-'+$f.Name)) -Force }\r\n" +
        L"  }\r\n" +
        L"  Remove-Item -LiteralPath $dir -Recurse -Force\r\n" +
        L"}\r\n" +
        L"function Install-Bin($from, $to) {\r\n" +
        L"  Clear-Bin $to\r\n" +
        L"  $dlls = @(Get-ChildItem -LiteralPath $from -Filter '*.dll' -File -ErrorAction SilentlyContinue | Where-Object { $_.Extension -eq '.dll' })\r\n" +
        L"  if ($dlls.Count -eq 0) { return }\r\n" +
        L"  New-Item -ItemType Directory -Force -Path $to | Out-Null\r\n" +
        L"  foreach ($f in $dlls) { Copy-Item -LiteralPath $f.FullName -Destination (Join-Path $to $f.Name) -Force }\r\n" +
        L"}\r\n" +
        L"Get-ChildItem -LiteralPath $plugins -Filter '.psold-*' -File -Force -ErrorAction SilentlyContinue | Remove-Item -Force -ErrorAction SilentlyContinue\r\n";
        // BIN-PS-END
}

// Script lines that create $stage with its own protected ACL (C1.3.1): SYSTEM and
// Administrators only, nothing inherited from a Plug-Ins folder whose rights an
// installer may have widened. Created in one call, so there is no moment with
// the inherited rights.
static std::wstring StageCreate()
{
    return std::wstring() +
        L"  $acl=New-Object System.Security.AccessControl.DirectorySecurity\r\n" +
        L"  $acl.SetAccessRuleProtection($true,$false)\r\n" +
        L"  foreach ($sid in @('S-1-5-18','S-1-5-32-544')) { $acl.AddAccessRule((New-Object System.Security.AccessControl.FileSystemAccessRule((New-Object System.Security.Principal.SecurityIdentifier $sid),'FullControl','ContainerInherit,ObjectInherit','None','Allow'))) }\r\n" +
        // OWNER RIGHTS (C1.4.2): whoever owns the folder gets no implicit WRITE_DAC, only reading
        L"  $acl.AddAccessRule((New-Object System.Security.AccessControl.FileSystemAccessRule((New-Object System.Security.Principal.SecurityIdentifier 'S-1-3-4'),'ReadAndExecute','ContainerInherit,ObjectInherit','None','Allow')))\r\n" +
        L"  [System.IO.Directory]::CreateDirectory($stage,$acl) | Out-Null\r\n";
}

// C2.5.0: the last line of every elevated step that changes Plug-Ins: the update guard refreshes
// its backup of the add-ons (docs/concepts/powerpdf-upgrade-schutz.md). Fixed path in Program
// Files (admin-only), the only argument is the command. Not waited for: a first backup can copy
// for a while, and the step's own time limit and exit code stay as they were. Never fails the step.
static std::wstring GuardSnapshot()
{
    return std::wstring() +
        L"try { $g=Join-Path ([Environment]::GetFolderPath('ProgramFiles')) 'Tungsten\\Add-on Store\\AddonStoreGuard.exe'\r\n" +
        L"  if (Test-Path -LiteralPath $g -PathType Leaf) { Start-Process -FilePath $g -ArgumentList '--snapshot' -WindowStyle Hidden } } catch {}\r\n";
}

// "-NoProfile ... -EncodedCommand <base64 of the UTF-16LE script>"
static std::wstring EncodedArgs(const std::wstring& script)
{
    const BYTE* p = reinterpret_cast<const BYTE*>(script.data());
    DWORD n = (DWORD)(script.size() * sizeof(wchar_t)), len = 0;
    std::wstring b64;
    if (CryptBinaryToStringW(p, n, CRYPT_STRING_BASE64 | CRYPT_STRING_NOCRLF, NULL, &len) && len > 0)
    {
        b64.assign(len, L'\0');
        if (!CryptBinaryToStringW(p, n, CRYPT_STRING_BASE64 | CRYPT_STRING_NOCRLF, &b64[0], &len)) b64.clear();
        else b64.resize(len);
    }
    return L"-NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -EncodedCommand " + b64;
}

// The ONE UAC prompt. Returns false when the user declined; exit code in *code.
static bool RunElevated(const std::wstring& script, HWND owner, DWORD timeoutMs, DWORD* code)
{
    // Modules only from the PowerShell folder (admin-only): a module of the same
    // name in the user's Documents could otherwise run in the elevated step.
    // Plain string assignment, no cmdlet runs before it.
    std::wstring exe = PowerShellExe(),
                 args = EncodedArgs(L"$env:PSModulePath=$PSHOME+'\\Modules'\r\n" + script);
    SHELLEXECUTEINFOW sei = { sizeof(sei) };
    sei.fMask = SEE_MASK_NOCLOSEPROCESS;
    sei.hwnd = owner;
    sei.lpVerb = L"runas";
    sei.lpFile = exe.c_str();
    sei.lpParameters = args.c_str();
    sei.nShow = SW_HIDE;
    if (!ShellExecuteExW(&sei) || !sei.hProcess) return false;
    *code = 1;
    if (WaitForSingleObject(sei.hProcess, timeoutMs) == WAIT_OBJECT_0)
        GetExitCodeProcess(sei.hProcess, code);
    else
        FPLogW(L"[Store] elevated step did not finish within %lu s", timeoutMs / 1000);
    CloseHandle(sei.hProcess);
    return true;
}

// The checks before any download. 0 = fine, else the install return code (install.h).
static int CheckEntry(const PSCatalogEntry& e, const std::wstring& pluginsDir)
{
    if (PSPolicyNoInstall())
    {
        FPLogW(L"[Store] install/remove blocked by policy DisableInstall");
        return 7;
    }
    if (!PSIsValidZxtName(e.zxtName)) return 4;
    if (!PSSignatureValid(e)) return 6;   // not signed by a trusted store key
    if (pluginsDir.empty()) return 5;

    // C1.3.1: the store client updates itself only through its MSI; a block of the
    // store wins over a stale catalog; no downgrades; never over another add-on
    if (_wcsicmp(e.zxtName.c_str(), L"PluginStore") == 0) return 12;
    if (PSIsBlockedVersion(e.id, e.version))
    {
        FPLogW(L"[Store] %s %s is blocked by the store, not installed", e.id.c_str(), e.version.c_str());
        return 10;
    }
    std::wstring have = PSInstalledVersion(e.zxtName);
    if (!have.empty() && have != L"?" && PSCompareVersions(e.version, have) < 0)
    {
        FPLogW(L"[Store] %s %s is older than the installed %s, not installed", e.id.c_str(), e.version.c_str(), have.c_str());
        return 11;
    }
    std::wstring ownerId = InstalledId(e.zxtName);
    if (!ownerId.empty() && _wcsicmp(ownerId.c_str(), e.id.c_str()) != 0)
    {
        FPLogW(L"[Store] %s.zxt belongs to %s, not to %s; not installed", e.zxtName.c_str(), ownerId.c_str(), e.id.c_str());
        return 12;
    }
    return 0;
}

// Download (user context, never more than the catalog announced) and hash check against the
// catalog. 0 = ppak holds the verified package; 1, 2 or 13 as in install.h (nothing left behind).
static int DownloadVerified(const PSCatalogEntry& e, std::wstring& ppak)
{
    ppak = TempPackagePath(e);
    if (ppak.empty()) return 1;
    DWORD status = 0;
    unsigned long long cap = DownloadCap(e.sizeBytes);
    if (!PSHttpGetFile(e.downloadUrl, ppak, &status, cap))
    {
        if (status == 403 && !e.customer.empty())
        {
            FPLogW(L"[Store] %s: every installation of the delivery is in use", e.id.c_str());
            return 13;
        }
        return 1;
    }
    std::wstring actual = Sha256File(ppak);
    if (_wcsicmp(actual.c_str(), e.sha256.c_str()) != 0)
    {
        FPLogW(L"[Store] hash mismatch for %s: %s != %s", e.id.c_str(), actual.c_str(), e.sha256.c_str());
        DeleteFileW(ppak.c_str());
        return 2;
    }
    return 0;
}

static std::wstring UpperHash(const PSCatalogEntry& e)
{
    std::wstring sha = e.sha256;
    for (auto& c : sha) c = (wchar_t)towupper(c);
    return sha;
}

// The elevated lines that install ONE package: $src (verified .ppak), $name (zxt name), $sha (upper
// case) in, $rc out (0, 4 failed, 8 no x64 binary, 9 hash changed). It copies the package into a
// staging folder under Plug-Ins (writable for administrators only), checks the hash AGAIN there and
// only then extracts it, so nothing can swap the file in the user's TEMP folder between the check
// and the install. x64 binary on every machine for now; Power PDF on Windows-on-ARM runs ARM64EC and
// loads x64 plug-ins (verified on an ARM64 machine). A plug-in that is loaded in the running Power
// PDF cannot be overwritten, but a loaded DLL CAN be renamed; the stale copy is swept on the next
// store operation.
static std::wstring InstallBody()
{
    return std::wstring() +
        L"$stage=Join-Path $plugins ('.psstage-'+[guid]::NewGuid().ToString('N'))\r\n" +
        L"try {\r\n" +
        L"  Add-Type -AssemblyName System.IO.Compression.FileSystem\r\n" +
        StageCreate() +
        L"  $pkg=Join-Path $stage 'package.ppak'\r\n" +
        L"  Copy-Item -LiteralPath $src -Destination $pkg -Force\r\n" +
        L"  if ((Get-FileHash -LiteralPath $pkg -Algorithm SHA256).Hash -ne $sha) { $rc=9 }\r\n" +
        L"  else {\r\n" +
        L"    $tmp=Join-Path $stage 'x'\r\n" +
        L"    [System.IO.Compression.ZipFile]::ExtractToDirectory($pkg,$tmp)\r\n" +
        L"    $bin=Join-Path $tmp ('x64\\'+$name+'.zxt')\r\n" +
        L"    if (-not (Test-Path -LiteralPath $bin)) { $rc=8 }\r\n" +
        L"    else {\r\n" +
        L"      Get-ChildItem -LiteralPath $plugins -Filter '*.zxt.old-*' -ErrorAction SilentlyContinue | Remove-Item -Force -ErrorAction SilentlyContinue\r\n" +
        L"      $target=Join-Path $plugins ($name+'.zxt')\r\n" +
        L"      if (Test-Path -LiteralPath $target) { try { Remove-Item -LiteralPath $target -Force } catch { Rename-Item -LiteralPath $target ($name+'.zxt.old-'+[guid]::NewGuid().ToString('N')) } }\r\n" +
        L"      Copy-Item -LiteralPath $bin -Destination $target -Force\r\n" +
        // C2.3.0: a copy the store had switched off (out of service) is replaced by the new one
        L"      $susp=Join-Path $plugins ($name+'.zxt.suspended')\r\n" +
        L"      if (Test-Path -LiteralPath $susp) { try { Remove-Item -LiteralPath $susp -Force } catch { Rename-Item -LiteralPath $susp ($name+'.zxt.old-'+[guid]::NewGuid().ToString('N')) } }\r\n" +
        L"      $data=Join-Path $plugins $name\r\n" +
        L"      New-Item -ItemType Directory -Force -Path $data | Out-Null\r\n" +
        L"      Copy-Item -LiteralPath (Join-Path $tmp 'manifest.json') -Destination (Join-Path $data 'manifest.json') -Force\r\n" +
        // replace each extra folder as a whole (copying onto an existing one nests it)
        L"      foreach ($extra in @('assets','docs','UILayout')) {\r\n" +
        L"        $s=Join-Path $tmp $extra; $d=Join-Path $data $extra\r\n" +
        L"        if (Test-Path -LiteralPath $s) { if (Test-Path -LiteralPath $d) { Remove-Item -LiteralPath $d -Recurse -Force }; Copy-Item -LiteralPath $s -Destination $d -Recurse -Force }\r\n" +
        L"      }\r\n" +
        // the add-on's own DLLs (C1.4.0): replaced as a whole, loaded ones moved aside
        L"      Install-Bin (Join-Path $tmp 'bin') (Join-Path $data 'bin')\r\n" +
        L"    }\r\n" +
        L"  }\r\n" +
        L"} catch { $rc=4 }\r\n" +
        L"finally { Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction SilentlyContinue }\r\n";
}

// C2.0.1: an add-on installed manually keeps its "Apps and features" entry; show the new version there
static std::wstring ManualVersionLine(const PSCatalogEntry& e)
{
    return L"Set-ManualVersion " + PsQuote(psmanual::SafeId(e.id)) + L" (Join-Path $plugins $name) " +
           PsQuote(psmanual::IsValidVersion(e.version) ? e.version : std::wstring()) + L"\r\n";
}

// C1.9.4: the add-on's group into the user's ribbon layout right away (user context, no admin):
// the host merges it only into a profile that does not know the shared tab yet
static void AfterInstall(const PSCatalogEntry& e, const std::wstring& pluginsDir)
{
    int fixed = fplayout::ApplyButtons(pluginsDir, kPSRegKey, e.zxtName);   // its group even if removed before (C1.9.7)
    if (fixed > 0) FPLogW(L"[Store] ribbon layout: group of %s added (%d file(s))", e.zxtName.c_str(), fixed);
}

int PSInstallPackage(const PSCatalogEntry& e, HWND owner)
{
    std::wstring pluginsDir = PluginsDir();
    int check = CheckEntry(e, pluginsDir);
    if (check != 0) return check;

    std::wstring ppak;
    int got = DownloadVerified(e, ppak);
    if (got != 0) return got;

    // ONE elevated PowerShell (see InstallBody)
    std::wstring script = std::wstring() +
        L"$ErrorActionPreference='Stop'\r\n" +
        L"$src=" + PsQuote(ppak) + L"\r\n" +
        L"$plugins=" + PsQuote(pluginsDir) + L"\r\n" +
        L"$name=" + PsQuote(e.zxtName) + L"\r\n" +
        L"$sha=" + PsQuote(UpperHash(e)) + L"\r\n" +
        L"$rc=0\r\n" +
        BinFunctions() +
        psmanual::RegistryFunctions() +
        InstallBody() +
        L"if ($rc -eq 0) { " + ManualVersionLine(e) + L" }\r\n" +
        L"if ($rc -eq 0) {\r\n" + GuardSnapshot() + L"}\r\n" +
        L"exit $rc\r\n";

    int result;
    DWORD code = 1;
    if (!RunElevated(script, owner, 180000, &code))
        result = 3;                        // user declined elevation
    else
        result = code == 0 ? 0 : code == 9 ? 2 : 4;
    if (code == 8) FPLogW(L"[Store] package %s has no x64\\%s.zxt", e.id.c_str(), e.zxtName.c_str());

    DeleteFileW(ppak.c_str());
    if (result == 0) AfterInstall(e, pluginsDir);
    FPLogW(L"[Store] install %s %s -> %d", e.id.c_str(), e.version.c_str(), result);
    return result;
}

int PSInstallPackages(const std::vector<PSCatalogEntry>& list, HWND owner, std::vector<int>* results)
{
    std::vector<int> rc(list.size(), 4);
    std::wstring pluginsDir = PluginsDir();
    std::vector<size_t> ready;                 // index into list, of the verified downloads
    std::vector<std::wstring> ppaks(list.size());
    for (size_t i = 0; i < list.size() && i < kPSMaxBatchInstall; ++i)
    {
        rc[i] = CheckEntry(list[i], pluginsDir);
        if (rc[i] == 0) rc[i] = DownloadVerified(list[i], ppaks[i]);
        if (rc[i] == 0) ready.push_back(i);
    }
    if (!ready.empty())
    {
        // ONE elevated PowerShell for all of them: Install-One per package, exit code = bit k set
        // when package k (of the ready ones) failed. The body is the one of the single install.
        std::wstring script = std::wstring() +
            L"$ErrorActionPreference='Stop'\r\n" +
            L"$plugins=" + PsQuote(pluginsDir) + L"\r\n" +
            BinFunctions() +
            psmanual::RegistryFunctions() +
            L"function Install-One($src, $name, $sha) {\r\n" +
            L"$rc=0\r\n" +
            InstallBody() +
            L"$script:one=$rc\r\n" +
            L"}\r\n" +
            L"$failed=0\r\n";
        for (size_t k = 0; k < ready.size(); ++k)
        {
            const PSCatalogEntry& e = list[ready[k]];
            script += L"$script:one=4; $name=" + PsQuote(e.zxtName) + L"\r\n" +
                      L"try { Install-One " + PsQuote(ppaks[ready[k]]) + L" $name " + PsQuote(UpperHash(e)) + L" } catch { $script:one=4 }\r\n" +
                      L"if ($script:one -eq 0) { " + ManualVersionLine(e) + L" } else { $failed = $failed -bor " + std::to_wstring(1u << k) + L" }\r\n";
        }
        // exit 1000 + mask: anything below 1000 (time limit, the script itself failed) = all failed
        const DWORD all = (1u << ready.size()) - 1;
        script += L"if ($failed -ne " + std::to_wstring(all) + L") {\r\n" + GuardSnapshot() + L"}\r\n" +
                  L"exit (1000 + $failed)\r\n";
        DWORD code = 1;
        DWORD wait = (DWORD)((std::min)(ready.size(), (size_t)5) * 180000);
        bool asked = RunElevated(script, owner, wait, &code);
        DWORD failed = code >= 1000 && code - 1000 <= all ? code - 1000 : all;
        for (size_t k = 0; k < ready.size(); ++k)
        {
            size_t i = ready[k];
            rc[i] = !asked ? 3 : (failed & (1u << k)) ? 4 : 0;
            DeleteFileW(ppaks[i].c_str());
            if (rc[i] == 0) AfterInstall(list[i], pluginsDir);
            FPLogW(L"[Store] install %s %s -> %d (batch)", list[i].id.c_str(), list[i].version.c_str(), rc[i]);
        }
    }
    if (results) *results = rc;
    bool declined = false, all = true;
    for (size_t i = 0; i < rc.size(); ++i) { declined = declined || rc[i] == 3; all = all && rc[i] == 0; }
    return all ? 0 : declined ? 3 : 4;
}

// Starts a PowerShell helper (user context) that must outlive this process.
static bool LaunchHelper(const std::wstring& script, const wchar_t* what)
{
    std::wstring cmd = L"\"" + PowerShellExe() + L"\" " + EncodedArgs(script);
    std::vector<wchar_t> buf(cmd.begin(), cmd.end());
    buf.push_back(0);
    std::wstring exe = PowerShellExe();
    STARTUPINFOW si = { sizeof(si) };
    si.dwFlags = STARTF_USESHOWWINDOW;
    si.wShowWindow = SW_HIDE;
    PROCESS_INFORMATION pi = { 0 };
    // Break away from a job the host may run in, so the helper survives the
    // host's exit; fall back to a plain start where that is denied.
    // Never DETACHED_PROCESS: powershell.exe 5.1 started without any console
    // exits at once without running the script (C0.3.3 to C0.4.0 restart bug).
    // CREATE_NO_WINDOW gives it a hidden console of its own instead.
    BOOL ok = CreateProcessW(exe.c_str(), buf.data(), NULL, NULL, FALSE,
                             CREATE_NO_WINDOW | CREATE_BREAKAWAY_FROM_JOB,
                             NULL, NULL, &si, &pi);
    if (!ok)
        ok = CreateProcessW(exe.c_str(), buf.data(), NULL, NULL, FALSE, CREATE_NO_WINDOW,
                            NULL, NULL, &si, &pi);
    if (!ok)
    {
        FPLogW(L"[Store] %s helper could not start (%lu)", what, GetLastError());
        return false;
    }
    CloseHandle(pi.hThread);
    // The helper waits for this process, so an exit within the first second
    // means it did not run; report that instead of closing Power PDF for good.
    if (WaitForSingleObject(pi.hProcess, 1000) == WAIT_OBJECT_0)
    {
        DWORD code = 0;
        GetExitCodeProcess(pi.hProcess, &code);
        CloseHandle(pi.hProcess);
        FPLogW(L"[Store] %s helper exited at once (code %lu)", what, code);
        return false;
    }
    CloseHandle(pi.hProcess);
    FPLogW(L"[Store] %s requested, helper started", what);
    return true;
}

// Script lines shared by the restart and the self-update helper: log
// function, wait for this process, then for every PowerPDF.exe (a second
// instance still shutting down would swallow the new start via the
// single-instance hand-over). Generous timeout: the user may take a while
// with "save changes?" prompts.
static std::wstring HelperPrologue(const wchar_t* tag, const wchar_t* giveUp)
{
    wchar_t exe[MAX_PATH] = { 0 };
    GetModuleFileNameW(NULL, exe, MAX_PATH);
    wchar_t pid[16];
    swprintf_s(pid, 16, L"%lu", GetCurrentProcessId());
    return std::wstring() +
        L"$log = Join-Path $env:TEMP 'PluginStore.log'\r\n" +
        L"function L($m) { Add-Content -Path $log -Encoding UTF8 -Value ((Get-Date -Format 'yyyy-MM-dd HH:mm:ss.fff') + '  [" + tag + L"] ' + $m) }\r\n" +
        L"$p0 = " + pid + L"\r\n" +
        L"$exe = " + PsQuote(exe) + L"\r\n" +
        L"L ('helper waiting for pid ' + $p0)\r\n" +
        L"Wait-Process -Id $p0 -Timeout 900 -ErrorAction SilentlyContinue\r\n" +
        L"if (Get-Process -Id $p0 -ErrorAction SilentlyContinue) { L " + PsQuote(giveUp) + L"; exit 1 }\r\n" +
        L"$deadline = (Get-Date).AddSeconds(60)\r\n" +
        L"while ((Get-Process -Name PowerPDF -ErrorAction SilentlyContinue) -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 500 }\r\n";
}

bool PSScheduleRestart()
{
    std::wstring script = HelperPrologue(L"Restart", L"Power PDF still running after 15 min, giving up") +
        L"if (Get-Process -Name PowerPDF -ErrorAction SilentlyContinue) { L 'another PowerPDF.exe is still running, not starting a second one'; exit 2 }\r\n" +
        L"Start-Sleep -Seconds 2\r\n" +
        L"try { Start-Process -FilePath $exe; L 'Power PDF restarted' } catch { L ('start failed: ' + $_.Exception.Message) }\r\n";
    return LaunchHelper(script, L"restart");
}

int PSCompareVersions(const std::wstring& a, const std::wstring& b)
{
    size_t ia = 0, ib = 0;
    for (int seg = 0; seg < 4; ++seg)
    {
        unsigned long va = 0, vb = 0;
        if (ia < a.size()) va = wcstoul(a.c_str() + ia, nullptr, 10);
        if (ib < b.size()) vb = wcstoul(b.c_str() + ib, nullptr, 10);
        if (va != vb) return va < vb ? -1 : 1;
        ia = a.find(L'.', ia); ia = ia == std::wstring::npos ? a.size() : ia + 1;
        ib = b.find(L'.', ib); ib = ib == std::wstring::npos ? b.size() : ib + 1;
    }
    return 0;
}

// Helper script of the self-update (user context): wait until Power PDF has
// exited, then ONE elevated step copies the package into an admin-only
// staging folder under Plug-Ins, checks the hash there, unpacks it and runs
// the MSI from there with a progress bar (so no file the user can write is
// ever executed elevated); afterwards clean up and start Power PDF again,
// also when the installation was cancelled.
std::wstring PSSelfUpdateScript(const std::wstring& ppak, const std::wstring& sha256)
{
    // The installer shows its dialogs in Power PDF's language: the MSI carries all 16
    // languages as embedded transforms named by their LCID (C0.8.0).
    // Only names that exist: an unknown transform makes msiexec fail (1624).
    // C1.3.1: plus Simplified and Traditional Chinese, Japanese, Korean and Arabic (MSI since C1.3.0)
    static const unsigned kEmbedded[] = { 1031, 1036, 1040, 3082, 1043, 1046, 1030, 1035, 1044, 1053, 1045, 1029, 1038, 1049, 1055,
                                          2052, 1028, 1041, 1042, 1025 };
    unsigned lcid = 1033;
    for (unsigned l : kEmbedded) if (l == FPLocLangId()) lcid = l;
    std::wstring sha = sha256;
    for (auto& c : sha) c = (wchar_t)towupper(c);
    std::wstring elevated = std::wstring() +
        L"$ErrorActionPreference='Stop'\r\n" +
        L"$src=" + PsQuote(ppak) + L"\r\n" +
        L"$sha=" + PsQuote(sha) + L"\r\n" +
        L"$plugins=" + PsQuote(PluginsDir()) + L"\r\n" +
        // The MSI log goes to the Windows TEMP under a fresh name, never into a
        // folder the user can prepare (a link there would redirect the write
        // of an administrator).
        L"$mlog=Join-Path ([Environment]::GetFolderPath('Windows')) ('Temp\\AddonStoreUpdate-'+[guid]::NewGuid().ToString('N')+'.log')\r\n" +
        L"$msiexec=Join-Path ([Environment]::GetFolderPath('System')) 'msiexec.exe'\r\n" +
        L"$lang=@(" + (lcid == 1033 ? std::wstring() : L"'TRANSFORMS=:" + std::to_wstring(lcid) + L"'") + L")\r\n" +
        L"$rc=1\r\n" +
        L"$stage=Join-Path $plugins ('.psupdate-'+[guid]::NewGuid().ToString('N'))\r\n" +
        L"try {\r\n" +
        L"  Add-Type -AssemblyName System.IO.Compression.FileSystem\r\n" +
        StageCreate() +
        L"  $pkg=Join-Path $stage 'package.ppak'\r\n" +
        L"  Copy-Item -LiteralPath $src -Destination $pkg -Force\r\n" +
        L"  if ((Get-FileHash -LiteralPath $pkg -Algorithm SHA256).Hash -ne $sha) { $rc=9 }\r\n" +
        L"  else {\r\n" +
        L"    $x=Join-Path $stage 'x'\r\n" +
        L"    [System.IO.Compression.ZipFile]::ExtractToDirectory($pkg,$x)\r\n" +
        L"    $msi=Get-ChildItem -LiteralPath (Join-Path $x 'installer') -Filter '*.msi' | Select-Object -First 1\r\n" +
        L"    if (-not $msi) { $rc=8 }\r\n" +
        L"    else { $p=Start-Process -FilePath $msiexec -ArgumentList (@('/i', ('\"'+$msi.FullName+'\"'), '/passive', '/norestart', '/l*v', ('\"'+$mlog+'\"')) + $lang) -Wait -PassThru; $rc=$p.ExitCode }\r\n" +
        L"  }\r\n" +
        L"} catch { $rc=4 }\r\n" +
        L"finally { Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction SilentlyContinue }\r\n" +
        L"exit $rc\r\n";
    return HelperPrologue(L"SelfUpdate", L"Power PDF still running after 15 min, update not installed") +
        L"$ppak = " + PsQuote(ppak) + L"\r\n" +
        // C2.6.3: the result for the next start of the client (HKCU, this user): exit code of the elevated
        // step, or the Win32 code of the elevation that did not happen (1223 = confirmation cancelled)
        L"$rk = " + PsQuote(std::wstring(L"HKCU:\\") + kPSRegKey) + L"\r\n" +
        // A Verb-Noun name: a one-letter "R" would run the built-in alias of Invoke-History instead.
        L"function Set-UpdateResult($v) { try { New-ItemProperty -LiteralPath $rk -Name 'SelfUpdateResult' -Value ([string]$v) -PropertyType String -Force | Out-Null } catch { L ('result not stored: ' + $_.Exception.Message) } }\r\n" +
        L"$ps = Join-Path ([Environment]::GetFolderPath('System')) 'WindowsPowerShell\\v1.0\\powershell.exe'\r\n" +
        L"try {\r\n" +
        L"  L 'installing the update (one administrator confirmation)'\r\n" +
        L"  $p = Start-Process -FilePath $ps -Verb RunAs -WindowStyle Hidden -Wait -PassThru -ArgumentList " +
            PsQuote(EncodedArgs(elevated)) + L"\r\n" +
        L"  L ('update step exit code ' + $p.ExitCode + ' (0 = ok, 3010 = ok, 1602 = cancelled, 1603 = setup error, 9 = hash changed, 8 = no MSI)')\r\n" +
        L"  Set-UpdateResult $p.ExitCode\r\n" +
        L"} catch {\r\n" +
        L"  L ('update not installed: ' + $_.Exception.Message)\r\n" +
        L"  $c = 'x'; $x = $_.Exception\r\n" +
        L"  while ($x) { if ($x.NativeErrorCode) { $c = $x.NativeErrorCode; break }; $x = $x.InnerException }\r\n" +
        L"  Set-UpdateResult $c\r\n" +
        L"}\r\n" +
        L"Remove-Item -LiteralPath $ppak -Force -ErrorAction SilentlyContinue\r\n" +
        L"if (-not (Get-Process -Name PowerPDF -ErrorAction SilentlyContinue)) {\r\n" +
        L"  Start-Sleep -Seconds 2\r\n" +
        L"  try { Start-Process -FilePath $exe; L 'Power PDF restarted' } catch { L ('start failed: ' + $_.Exception.Message) }\r\n" +
        L"}\r\n";
}

int PSSelfUpdateDownload(const PSCatalogEntry& e, std::wstring& ppak)
{
    ppak.clear();
    if (PSPolicyNoSelfUpdate())
    {
        FPLogW(L"[Store] self-update blocked by policy DisableSelfUpdate");
        return 7;
    }
    if (!PSSignatureValid(e)) return 6;
    if (PluginsDir().empty()) return 8;
    std::wstring path = TempPackagePath(e);
    if (path.empty()) return 1;

    DWORD status = 0;
    if (!PSHttpGetFile(e.downloadUrl, path, &status, DownloadCap(e.sizeBytes))) return 1;
    if (_wcsicmp(Sha256File(path).c_str(), e.sha256.c_str()) != 0)
    {
        DeleteFileW(path.c_str());
        return 2;
    }
    ppak = path;
    return 0;
}

int PSSelfUpdate(const PSCatalogEntry& e, HWND owner)
{
    std::wstring ppak;
    int rc = PSSelfUpdateDownload(e, ppak);
    return rc == 0 ? PSSelfUpdateFinish(e, ppak, owner) : rc;
}

int PSSelfUpdateFinish(const PSCatalogEntry& e, const std::wstring& ppak, HWND owner)
{
    // The MSI cannot replace PluginStore.zxt while Power PDF has it loaded, so
    // Power PDF closes first; ask before that happens ("No" is the default).
    if (FPMessageBox(owner, FPLoc(IDS_PSD_ASK_SELFUPD).c_str(), FPLoc(IDS_PSD_TITLE).c_str(),
                    MB_YESNO | MB_ICONQUESTION | MB_DEFBUTTON2) != IDYES)
    {
        DeleteFileW(ppak.c_str());
        return 5;
    }

    // C2.6.3: what this attempt wants; the helper adds the result (SelfUpdateResult), the next start compares
    const std::wstring target = psself::SafeVersion(e.version);
    RegDeleteKeyValueW(HKEY_CURRENT_USER, kPSRegKey, kSelfResult);
    RegSetKeyValueW(HKEY_CURRENT_USER, kPSRegKey, kSelfTarget, REG_SZ, target.c_str(), (DWORD)((target.size() + 1) * sizeof(wchar_t)));

    int result = 4;
    if (LaunchHelper(PSSelfUpdateScript(ppak, e.sha256), L"self-update"))
        result = 0;
    else
    {
        DeleteFileW(ppak.c_str());
        RegDeleteKeyValueW(HKEY_CURRENT_USER, kPSRegKey, kSelfTarget);   // nothing started: nothing to report later
    }
    FPLogW(L"[Store] self-update to %s -> %d", e.version.c_str(), result);
    return result;
}

// ---------------------------------------------------------------------------
// C2.6.3: offer and outcome of the self-update
// ---------------------------------------------------------------------------

bool PSSelfUpdateOffered(const PSCatalogEntry& e)
{
    if (PSPolicyNoSelfUpdate() || PSSelfUpdateBlockedBySerial()) return false;
    if (PSCompareVersions(e.version, FP_VERSION_W) <= 0) return false;
    // the new client's setup refuses a Power PDF older than its minimum: offering it would only fail again
    return !psself::HostTooOld(PSHostVersion(), e.minHost, PSCompareVersions);
}

static std::wstring ReadUserValue(const wchar_t* name)
{
    wchar_t buf[64] = { 0 };
    DWORD sz = sizeof(buf);
    if (RegGetValueW(HKEY_CURRENT_USER, kPSRegKey, name, RRF_RT_REG_SZ, NULL, buf, &sz) != ERROR_SUCCESS) return L"";
    return buf;
}

std::wstring PSSelfUpdateFailText()
{
    const std::wstring target = psself::SafeVersion(ReadUserValue(kSelfTarget));
    if (target.empty()) return L"";
    if (PSCompareVersions(FP_VERSION_W, target) >= 0)
    {
        // arrived: forget the attempt
        RegDeleteKeyValueW(HKEY_CURRENT_USER, kPSRegKey, kSelfTarget);
        RegDeleteKeyValueW(HKEY_CURRENT_USER, kPSRegKey, kSelfResult);
        RegDeleteKeyValueW(HKEY_CURRENT_USER, kPSRegKey, kSelfNoticed);
        return L"";
    }
    const std::wstring raw = ReadUserValue(kSelfResult);
    std::wstring why;
    switch (psself::Classify(raw))
    {
    case psself::Reason::Uac:      why = FPLoc(IDS_PSW_SF_UAC); break;
    case psself::Reason::Busy:     why = FPLoc(IDS_PSW_SF_BUSY); break;
    case psself::Reason::Policy:   why = FPLoc(IDS_PSW_SF_POLICY); break;
    case psself::Reason::Stale:    why = FPLocFormat(IDS_PSW_SF_STALE, { FP_VERSION_W }); break;
    case psself::Reason::NoResult: why = FPLoc(IDS_PSW_SF_NORESULT); break;
    default:                       why = FPLocFormat(IDS_PSW_SF_CODE, { psself::SafeCode(raw) }); break;
    }
    return FPLocFormat(IDS_PSW_SF_TEXT, { target, why });
}

bool PSSelfUpdateFailPending()
{
    if (PSSelfUpdateFailText().empty()) return false;
    return ReadUserValue(kSelfNoticed) != psself::NoticeKey(ReadUserValue(kSelfTarget), ReadUserValue(kSelfResult));
}

bool PSSelfUpdateFailNotice(HWND owner)
{
    if (!PSSelfUpdateFailPending()) return false;   // nothing to tell, or told once for this attempt already
    const std::wstring text = PSSelfUpdateFailText();
    const std::wstring key = psself::NoticeKey(ReadUserValue(kSelfTarget), ReadUserValue(kSelfResult));
    RegSetKeyValueW(HKEY_CURRENT_USER, kPSRegKey, kSelfNoticed, REG_SZ, key.c_str(), (DWORD)((key.size() + 1) * sizeof(wchar_t)));
    FPLogW(L"[Store] self-update did not arrive: %s", key.c_str());
    FPMessageBox(owner, text.c_str(), FPLoc(IDS_PSD_TITLE).c_str(), MB_OK | MB_ICONWARNING);
    return true;
}

std::vector<PSInstalledAddon> PSListInstalledAddons(const std::wstring& lang)
{
    std::vector<PSInstalledAddon> out;
    std::wstring dir = PluginsDir();
    if (dir.empty()) return out;
    WIN32_FIND_DATAW fd;
    HANDLE h = FindFirstFileW((dir + L"\\*").c_str(), &fd);
    if (h == INVALID_HANDLE_VALUE) return out;
    do
    {
        if (!(fd.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) || fd.cFileName[0] == L'.') continue;
        std::wstring zxt = fd.cFileName;
        if (!PSIsValidZxtName(zxt) || _wcsicmp(zxt.c_str(), L"PluginStore") == 0) continue;
        std::string json = psold::ReadSmall(dir + L"\\" + zxt + L"\\manifest.json");
        if (json.empty()) continue;
        PSInstalledAddon a;
        a.id = JsonValue(json, "id");
        if (a.id.empty()) continue;
        a.version = JsonValue(json, "version");
        a.zxtName = zxt;
        size_t n = json.find("\"name\"");
        size_t open = n == std::string::npos ? n : json.find('{', n);
        size_t close = open == std::string::npos ? open : json.find('}', open);
        if (close != std::string::npos && json.find(':', n) < open)
        {
            // only inside the name object (C1.4.2): a language missing there must not pick the description
            std::string nameObj = json.substr(open, close - open + 1);
            std::string lc;
            for (wchar_t ch : lang) if (ch < 0x80) lc += (char)ch;   // ASCII language codes only
            a.name = psold::Value(nameObj, lc.c_str());
            if (a.name.empty()) a.name = psold::Value(nameObj, "en");
        }
        if (a.name.empty()) a.name = a.id;
        out.push_back(a);
    } while (FindNextFileW(h, &fd));
    FindClose(h);
    return out;
}

int PSUninstallPackage(const std::wstring& zxtName, HWND owner)
{
    return PSUninstallPackages({ zxtName }, owner);
}

void PSReleaseInstallations(const std::vector<std::wstring>& packageIds)
{
    if (packageIds.empty() || PSCustomerCode().empty()) return;
    std::string body = "{\"packages\":[";
    for (size_t i = 0; i < packageIds.size(); ++i)
    {
        std::string id;
        for (wchar_t c : packageIds[i]) if (c < 0x80 && c != L'"' && c != L'\\') id += (char)c;   // ids are ASCII
        body += (i ? ",\"" : "\"") + id + "\"";
    }
    body += "]}";
    std::string answer;
    DWORD status = 0;
    bool ok = PSHttpPostJson(PSServerUrl() + L"/api/deliveries/release", body, answer, &status);
    FPLogW(L"[Store] released installations of %u add-on(s): %s (HTTP %lu)", (unsigned)packageIds.size(), ok ? L"ok" : L"failed", status);
}

int PSUninstallPackages(const std::vector<std::wstring>& zxtNames, HWND owner, std::vector<bool>* removed)
{
    if (removed) removed->assign(zxtNames.size(), false);
    if (zxtNames.size() > 29) return 4;   // the exit code carries one bit per add-on (bit 0: the script failed)
    if (PSPolicyNoInstall())
    {
        FPLogW(L"[Store] install/remove blocked by policy DisableInstall");
        return 7;
    }
    if (zxtNames.empty()) return 0;
    // Only plug-ins with a store manifest (installed by the store or by one of
    // our MSIs) can be removed here: a catalog entry naming one of Power PDF's
    // own plug-ins must never offer to delete it.
    std::wstring manifestDir = PluginsDir();
    for (const auto& zxtName : zxtNames)
    {
        if (!PSIsValidZxtName(zxtName) || _wcsicmp(zxtName.c_str(), L"PluginStore") == 0) return 4;
        if (manifestDir.empty() || !cspath::FileExists(manifestDir + L"\\" + zxtName + L"\\manifest.json"))
        {
            FPLogW(L"[Store] %s has no store manifest, not removed", zxtName.c_str());
            return 4;
        }
    }
    std::wstring pluginsDir = PluginsDir();
    if (pluginsDir.empty()) return 5;
    std::wstring names, ids;
    for (const auto& z : zxtNames)
    {
        names += (names.empty() ? L"" : L",") + PsQuote(z);
        // C2.0.1: the entries of a manual installation, by the id in the add-on's own manifest
        ids += (ids.empty() ? L"" : L",") + PsQuote(psmanual::SafeId(InstalledId(z)));
    }

    // One elevated step removes the Program-Files part; the HKCU settings key
    // is removed afterwards in USER context (elevated processes can resolve the
    // wrong profile, a lesson learned the hard way).
    std::wstring script = std::wstring() +
        L"$ErrorActionPreference='Stop'\r\n" +
        L"$plugins=" + PsQuote(pluginsDir) + L"\r\n" +
        BinFunctions() +
        psmanual::RegistryFunctions() +
        L"$ids=@(" + ids + L")\r\n" +
        L"Get-ChildItem -LiteralPath $plugins -Filter '*.zxt.old-*' -ErrorAction SilentlyContinue | Remove-Item -Force -ErrorAction SilentlyContinue\r\n" +
        // each add-on on its own (C1.4.2): one that is locked must not stop the others; bit i+1 = add-on i
        // failed, bit 0 (any other error, e.g. exit 1 of PowerShell itself) = nothing is certain
        L"$failed=0; $i=0\r\n" +
        L"foreach ($name in @(" + names + L")) {\r\n" +
        L"  try {\r\n" +
        L"    $zxt=Join-Path $plugins ($name + '.zxt')\r\n" +
        L"    if (Test-Path -LiteralPath $zxt) { try { Remove-Item -LiteralPath $zxt -Force } catch { Rename-Item -LiteralPath $zxt ($name + '.zxt.old-' + [guid]::NewGuid().ToString('N')) } }\r\n" +
        // C2.3.0: also a copy the store had switched off (out of service)
        L"    $susp=Join-Path $plugins ($name + '.zxt.suspended')\r\n" +
        // still loaded when switched off in this session: moved aside like the .zxt above (review C2.3.0)
        L"    if (Test-Path -LiteralPath $susp) { try { Remove-Item -LiteralPath $susp -Force } catch { Rename-Item -LiteralPath $susp ($name + '.zxt.old-' + [guid]::NewGuid().ToString('N')) } }\r\n" +
        L"    $data=Join-Path $plugins $name\r\n" +
        L"    Clear-Bin (Join-Path $data 'bin')\r\n" +
        L"    if (Test-Path -LiteralPath $data) { Remove-Item -LiteralPath $data -Recurse -Force }\r\n" +
        // C2.0.1: with its setup folder gone, the manual installation's entries go too (never another id's)
        L"    Remove-ManualEntries $ids[$i]\r\n" +
        L"  } catch { $failed = $failed -bor (1 -shl $i) }\r\n" +
        L"  $i++\r\n" +
        L"}\r\n" +
        GuardSnapshot() +
        L"exit ($failed -shl 1)\r\n";

    int result;
    DWORD code = 1;
    // a timeout or a crashed script reports every add-on as not removed
    if (!RunElevated(script, owner, 60000, &code))
        result = 3;
    else
        result = code == 0 ? 0 : 4;
    if (result == 3) code = 0xFFFFFFFF;

    for (size_t i = 0; i < zxtNames.size(); ++i)
    {
        bool gone = result != 3 && (code & 1u) == 0 && (code & (1u << (i + 1))) == 0;
        if (removed) (*removed)[i] = gone;
        if (!gone) continue;
        std::wstring key = L"Software\\Kofax\\PDF\\Tungsten Power PDF\\" + zxtNames[i];
        RegDeleteTreeW(HKEY_CURRENT_USER, key.c_str());
    }
    // C2.3.1: a removed add-on's group goes out of Power PDF's Accessibility tab right away (user context)
    if (result == 0)
    {
        int fixed = fplayout::ApplyButtons(pluginsDir, kPSRegKey);
        if (fixed > 0) FPLogW(L"[Store] ribbon layout updated after removal (%d file(s))", fixed);
    }

    FPLogW(L"[Store] uninstall %s -> %d", names.c_str(), result);
    return result;
}

// C2.3.0: switch add-ons off (out of service) or on again with ONE elevated step. Off renames
// Plug-Ins\<name>.zxt to <name>.zxt.suspended (a loaded DLL can be renamed), so Power PDF does not
// load it from the next start on; on renames it back. Manifest, data folder and HKCU settings stay.
// Return codes like PSUninstallPackages; done[i] = add-on i is in the wanted state now. Off and on for
// several add-ons in ONE elevated step (review C2.3.0: never two UAC prompts); a name that is not a store
// add-on fails on its own, the others are still switched.
int PSSetAddonsSuspended(const std::vector<std::pair<std::wstring, bool>>& changes, HWND owner, std::vector<bool>* done)
{
    if (done) done->assign(changes.size(), false);
    if (changes.size() > 29) return 4;   // one exit-code bit per add-on
    if (PSPolicyNoInstall())
    {
        FPLogW(L"[Store] switching add-ons blocked by policy DisableInstall");
        return 7;
    }
    if (changes.empty()) return 0;
    std::wstring pluginsDir = PluginsDir();
    if (pluginsDir.empty()) return 5;
    std::wstring items, offs, names;
    std::vector<size_t> index;   // position in the script -> position in changes
    for (size_t i = 0; i < changes.size(); ++i)
    {
        const std::wstring& z = changes[i].first;
        // only add-ons with a store manifest, never one of Power PDF's own plug-ins or the store itself
        if (!PSIsValidZxtName(z) || _wcsicmp(z.c_str(), L"PluginStore") == 0 ||
            !cspath::FileExists(pluginsDir + L"\\" + z + L"\\manifest.json"))
        {
            FPLogW(L"[Store] switch: %s is not a store add-on here, skipped", z.c_str());
            continue;
        }
        // two parallel arrays: @(@('a',$true)) would be flattened by PowerShell into 'a',$true
        items += (items.empty() ? L"" : L",") + PsQuote(z);
        offs += (offs.empty() ? L"" : L",") + std::wstring(changes[i].second ? L"$true" : L"$false");
        names += (names.empty() ? L"" : L",") + z + (changes[i].second ? L":off" : L":on");
        index.push_back(i);
    }
    if (index.empty()) return 4;
    // a file that is still loaded (switched off earlier in this session) cannot be deleted: moved aside as
    // *.zxt.old-<guid>, which the next store operation sweeps
    std::wstring script = std::wstring() +
        L"$ErrorActionPreference='Stop'\r\n" +
        L"$plugins=" + PsQuote(pluginsDir) + L"\r\n" +
        L"function Drop-File($path, $name) { try { Remove-Item -LiteralPath $path -Force } catch { Rename-Item -LiteralPath $path ($name + '.zxt.old-' + [guid]::NewGuid().ToString('N')) } }\r\n" +
        L"$names=@(" + items + L")\r\n" +
        L"$offs=@(" + offs + L")\r\n" +
        L"$failed=0\r\n" +
        L"for ($i=0; $i -lt $names.Count; $i++) {\r\n" +
        L"  try {\r\n" +
        L"    $name=$names[$i]; $off=$offs[$i]\r\n" +
        L"    $zxt=Join-Path $plugins ($name + '.zxt')\r\n" +
        L"    $susp=Join-Path $plugins ($name + '.zxt.suspended')\r\n" +
        L"    if ($off) {\r\n" +
        L"      if (Test-Path -LiteralPath $zxt) {\r\n" +
        L"        if (Test-Path -LiteralPath $susp) { Drop-File $susp $name }\r\n" +
        L"        Rename-Item -LiteralPath $zxt ($name + '.zxt.suspended')\r\n" +
        L"      }\r\n" +
        L"      if (Test-Path -LiteralPath $zxt) { throw 'still there' }\r\n" +
        L"    } else {\r\n" +
        // a newer copy installed meanwhile wins; the switched-off one goes
        L"      if (Test-Path -LiteralPath $susp) { if (Test-Path -LiteralPath $zxt) { Drop-File $susp $name } else { Rename-Item -LiteralPath $susp ($name + '.zxt') } }\r\n" +
        L"      if (-not (Test-Path -LiteralPath $zxt)) { throw 'missing' }\r\n" +
        L"    }\r\n" +
        L"  } catch { $failed = $failed -bor (1 -shl $i) }\r\n" +
        L"}\r\n" +
        GuardSnapshot() +
        L"exit ($failed -shl 1)\r\n";
    DWORD code = 1;
    int result;
    if (!RunElevated(script, owner, 60000, &code)) { result = 3; code = 0xFFFFFFFF; }
    else result = code == 0 && index.size() == changes.size() ? 0 : 4;
    for (size_t k = 0; k < index.size(); ++k)
    {
        bool ok = result != 3 && (code & 1u) == 0 && (code & (1u << (k + 1))) == 0;
        if (done) (*done)[index[k]] = ok;
    }
    FPLogW(L"[Store] switch %s -> %d", names.c_str(), result);
    return result;
}
