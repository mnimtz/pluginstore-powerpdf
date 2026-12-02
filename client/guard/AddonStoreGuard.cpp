// AddonStoreGuard.exe - update guard of the Add-on Store (C2.5.0).
//
// Lives in %ProgramFiles%\Tungsten\Add-on Store\ next to the MSI's master copy of the client
// (Client\PluginStore.zxt + Client\PluginStore\). A Power PDF upgrade empties the old Power PDF
// folder, store and add-ons included, and never touches this folder.
//
//   --deploy    (MSI, install and repair; SYSTEM) client from the master copy into the current
//               Power PDF; when the host changed or the client was missing, the add-ons and our
//               HKLM keys from the backup; then a fresh backup
//   --snapshot  (the client's elevated step after an install, removal or switch) restores first
//               when the host changed, then backs up the add-ons and our HKLM keys
//   --remove    (MSI, uninstall only, never on an upgrade) client out of Power PDF, backup and
//               scheduled task gone
//   --check     (scheduled task "Tungsten Add-on Store Guard", SYSTEM) nothing when the client is
//               in the current Power PDF and the backup belongs to it; otherwise like --deploy.
//               --deploy registers the task. Triggers: an MSI installation or reconfiguration
//               finished (Application log, MsiInstaller 1022, 1033, 1035: seconds after a Power
//               PDF setup ends, before the user opens Power PDF), start of Windows, user sign-in.
//
// Policies (C2.6.0, HKLM ...\PluginStore\Policies\Store, or their copy in our registry backup while
// the upgrade has deleted that key): UpgradeGuard = 0 no restore and no backup; UpgradeGuardPackages
// = 0 inventory only (no copies; the client offers to install the add-ons again). A Power PDF with a
// serial number gets nothing back unless the MSI ran with ALLOWNONSAAS=1 (HKLM AllowNonSaas = 1).
//
// No other argument, no network, no window. Every path comes from HKLM\SOFTWARE\Kofax\PDF\V1 and
// from this program's own folder; nothing from the command line or from the backup is ever used
// as a target. Runs only elevated. Log: <folder>\Logs\guard.log. Exit code 0 = done (also
// "no Power PDF here"), 1 = failed, 2 = wrong arguments, 5 = not elevated, 6 = busy.

#include "guardcore.h"
#include <aclapi.h>
#include <sddl.h>
#include <shellapi.h>
#include <taskschd.h>

#pragma comment(lib, "advapi32.lib")
#pragma comment(lib, "shell32.lib")
#pragma comment(lib, "taskschd.lib")
#pragma comment(lib, "oleaut32.lib")

namespace {

const wchar_t* kV1Key = L"SOFTWARE\\Kofax\\PDF\\V1";
const wchar_t* kTppKey = L"SOFTWARE\\Kofax\\PDF\\Tungsten Power PDF";
const wchar_t* kFeaturePackKey = L"SOFTWARE\\Kofax\\PDF\\FeaturePack";
const wchar_t* kRegBackup = L"SOFTWARE\\Tungsten\\Add-on Store\\Backup\\Registry";
const wchar_t* kRegBase = L"SOFTWARE\\Tungsten\\Add-on Store";
// SYSTEM and Administrators full control, Users read and execute; nothing inherited
const wchar_t* kBackupSddl = L"O:BAG:SYD:PAI(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;0x1200a9;;;BU)";

std::wstring gLogFile;

void WriteLog(const std::wstring& line)
{
    if (gLogFile.empty()) return;
    WIN32_FILE_ATTRIBUTE_DATA a;
    if (GetFileAttributesExW(gLogFile.c_str(), GetFileExInfoStandard, &a) && a.nFileSizeLow > (1u << 20))
        MoveFileExW(gLogFile.c_str(), (gLogFile + L".old").c_str(), MOVEFILE_REPLACE_EXISTING);
    SYSTEMTIME t;
    GetLocalTime(&t);
    wchar_t stamp[32];
    swprintf_s(stamp, 32, L"%04u-%02u-%02u %02u:%02u:%02u  ", t.wYear, t.wMonth, t.wDay, t.wHour, t.wMinute, t.wSecond);
    std::string text = psguard::ToUtf8(stamp + line + L"\r\n");
    HANDLE f = CreateFileW(gLogFile.c_str(), FILE_APPEND_DATA, FILE_SHARE_READ, NULL, OPEN_ALWAYS,
                           FILE_ATTRIBUTE_NORMAL | FILE_FLAG_OPEN_REPARSE_POINT, NULL);
    if (f == INVALID_HANDLE_VALUE) return;
    DWORD put = 0;
    WriteFile(f, text.data(), (DWORD)text.size(), &put, NULL);
    CloseHandle(f);
}

bool IsElevated()
{
    HANDLE token = NULL;
    if (!OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, &token)) return false;
    TOKEN_ELEVATION e = { 0 };
    DWORD n = 0;
    bool ok = GetTokenInformation(token, TokenElevation, &e, sizeof(e), &n) && e.TokenIsElevated;
    CloseHandle(token);
    return ok;
}

std::wstring OwnPath()
{
    wchar_t path[MAX_PATH * 2] = { 0 };
    DWORD n = GetModuleFileNameW(NULL, path, MAX_PATH * 2);
    return n == 0 || n >= MAX_PATH * 2 ? L"" : path;
}

std::wstring RegText(HKEY root, const wchar_t* key, const wchar_t* name)
{
    wchar_t buf[1024] = { 0 };
    DWORD size = sizeof(buf);
    if (RegGetValueW(root, key, name, RRF_RT_REG_SZ | RRF_SUBKEY_WOW6464KEY, NULL, buf, &size) != ERROR_SUCCESS) return L"";
    return buf;
}

// The current Power PDF: V1 InstallPath, accepted only when bin\PowerPDF.exe is really there.
bool CurrentHost(std::wstring& root, std::wstring& versionLong)
{
    root = psguard::TrimSlash(RegText(HKEY_LOCAL_MACHINE, kV1Key, L"InstallPath"));
    versionLong = RegText(HKEY_LOCAL_MACHINE, kV1Key, L"VersionLong");
    if (root.size() < 4 || root[1] != L':' || root[2] != L'\\') return false;
    std::wstring exe = root + L"\\bin\\PowerPDF.exe";
    DWORD a = GetFileAttributesW(exe.c_str());
    return a != INVALID_FILE_ATTRIBUTES && !(a & (FILE_ATTRIBUTE_DIRECTORY | FILE_ATTRIBUTE_REPARSE_POINT)) &&
           !psguard::IsReparse(root + L"\\bin\\Plug-Ins");
}

// Store policies (C2.6.0), read like the client reads them: HKLM ...\Tungsten Power PDF\PluginStore\
// Policies\Store, DWORD or a decimal string. The Power PDF upgrade deletes that key, and the guard runs
// before the next Group Policy refresh: while the PluginStore key is missing, its copy in our registry
// backup counts. Whenever the live key exists it wins, so a policy IT removed stays removed.
bool PolicyDword(const wchar_t* name, DWORD& v)
{
    std::wstring live = std::wstring(kTppKey) + L"\\PluginStore";
    HKEY h = NULL;
    bool liveThere = RegOpenKeyExW(HKEY_LOCAL_MACHINE, live.c_str(), 0, KEY_READ | KEY_WOW64_64KEY, &h) == ERROR_SUCCESS;
    if (liveThere) RegCloseKey(h);
    std::wstring key = (liveThere ? live : std::wstring(kRegBackup) + L"\\PluginStore") + L"\\Policies\\Store";
    DWORD val = 0, size = sizeof(val);
    if (RegGetValueW(HKEY_LOCAL_MACHINE, key.c_str(), name, RRF_RT_REG_DWORD | RRF_SUBKEY_WOW6464KEY, NULL, &val, &size) == ERROR_SUCCESS)
    { v = val; return true; }
    std::wstring s = RegText(HKEY_LOCAL_MACHINE, key.c_str(), name);
    wchar_t* end = nullptr;
    unsigned long n = wcstoul(s.c_str(), &end, 10);
    if (!s.empty() && end && end != s.c_str()) { v = (DWORD)n; return true; }
    return false;
}

// UpgradeGuard = 0: nothing is put back and nothing is backed up (IT deploys after an upgrade itself).
bool GuardOn() { DWORD v = 1; return !PolicyDword(L"UpgradeGuard", v) || v != 0; }
// UpgradeGuardPackages = 0: inventory only, no copies; the client installs the add-ons again.
bool CopiesOn() { DWORD v = 1; return !PolicyDword(L"UpgradeGuardPackages", v) || v != 0; }

// Power PDF licensed with a serial number (V1 SerialNumber, the rule of the client and the MSI since
// C1.9.6): the store is for Power PDF with sign-in. Only when the store MSI was installed with
// ALLOWNONSAAS=1 (it keeps AllowNonSaas = 1 under HKLM\SOFTWARE\Tungsten\Add-on Store) does the guard
// put the store back on such a Power PDF.
bool SerialHostRefused()
{
    if (RegText(HKEY_LOCAL_MACHINE, kV1Key, L"SerialNumber").empty()) return false;
    DWORD v = 0, size = sizeof(v);
    return !(RegGetValueW(HKEY_LOCAL_MACHINE, kRegBase, L"AllowNonSaas", RRF_RT_REG_DWORD | RRF_SUBKEY_WOW6464KEY, NULL, &v, &size) == ERROR_SUCCESS && v == 1);
}

// Creates the backup folder (or takes it over) with its own protected rights.
bool SecureFolder(const std::wstring& dir)
{
    if (psguard::IsReparse(dir)) { WriteLog(L"refused: " + dir + L" is a link"); return false; }
    if (!psguard::IsDir(dir) && !CreateDirectoryW(dir.c_str(), NULL)) return false;
    PSECURITY_DESCRIPTOR sd = NULL;
    if (!ConvertStringSecurityDescriptorToSecurityDescriptorW(kBackupSddl, SDDL_REVISION_1, &sd, NULL)) return false;
    BOOL present = FALSE, defaulted = FALSE;
    PACL dacl = NULL;
    PSID owner = NULL;
    bool ok = GetSecurityDescriptorDacl(sd, &present, &dacl, &defaulted) && GetSecurityDescriptorOwner(sd, &owner, &defaulted);
    if (ok)
        ok = SetNamedSecurityInfoW(const_cast<wchar_t*>(dir.c_str()), SE_FILE_OBJECT,
                                   OWNER_SECURITY_INFORMATION | DACL_SECURITY_INFORMATION | PROTECTED_DACL_SECURITY_INFORMATION,
                                   owner, NULL, dacl, NULL) == ERROR_SUCCESS;
    LocalFree(sd);
    if (!ok) WriteLog(L"rights of " + dir + L" could not be set");
    return ok;
}

// ---------------------------------------------------------------------------
// our HKLM keys, which the upgrade deletes as well
// ---------------------------------------------------------------------------

struct RegItem { std::wstring source, label; };

std::vector<RegItem> RegItems(const psguard::State& s)
{
    std::vector<RegItem> items;
    items.push_back({ std::wstring(kTppKey) + L"\\PluginStore", L"PluginStore" });
    items.push_back({ kFeaturePackKey, L"FeaturePack" });
    for (const psguard::Addon& a : s.addons)
        items.push_back({ std::wstring(kTppKey) + L"\\" + a.name, L"Addon-" + a.name });
    return items;
}

bool KeyExists(const std::wstring& key)
{
    HKEY h = NULL;
    if (RegOpenKeyExW(HKEY_LOCAL_MACHINE, key.c_str(), 0, KEY_READ | KEY_WOW64_64KEY, &h) != ERROR_SUCCESS) return false;
    RegCloseKey(h);
    return true;
}

bool CopyKey(const std::wstring& from, const std::wstring& to)
{
    HKEY src = NULL, dst = NULL;
    if (RegOpenKeyExW(HKEY_LOCAL_MACHINE, from.c_str(), 0, KEY_READ | KEY_WOW64_64KEY, &src) != ERROR_SUCCESS) return false;
    bool ok = RegCreateKeyExW(HKEY_LOCAL_MACHINE, to.c_str(), 0, NULL, 0, KEY_ALL_ACCESS | KEY_WOW64_64KEY, NULL, &dst, NULL) == ERROR_SUCCESS &&
              RegCopyTreeW(src, NULL, dst) == ERROR_SUCCESS;
    if (dst) RegCloseKey(dst);
    RegCloseKey(src);
    return ok;
}

void DeleteKey(const std::wstring& key)
{
    HKEY parent = NULL;
    size_t cut = key.find_last_of(L'\\');
    if (cut == std::wstring::npos) return;
    if (RegOpenKeyExW(HKEY_LOCAL_MACHINE, key.substr(0, cut).c_str(), 0, KEY_ALL_ACCESS | KEY_WOW64_64KEY, &parent) != ERROR_SUCCESS) return;
    RegDeleteTreeW(parent, key.substr(cut + 1).c_str());
    RegCloseKey(parent);
}

// The backup mirrors the keys: a key that is gone is gone from the backup too.
void BackupRegistry(const psguard::State& s)
{
    for (const RegItem& it : RegItems(s))
    {
        std::wstring dst = std::wstring(kRegBackup) + L"\\" + it.label;
        DeleteKey(dst);
        if (KeyExists(it.source) && !CopyKey(it.source, dst)) WriteLog(L"registry backup failed: " + it.source);
    }
}

// A key comes back only when it is missing as a whole: one the IT changed stays as it is, and a
// group policy that is still assigned writes its values again on the next refresh anyway.
int RestoreRegistry(const psguard::State& s)
{
    int n = 0;
    for (const RegItem& it : RegItems(s))
    {
        std::wstring from = std::wstring(kRegBackup) + L"\\" + it.label;
        if (KeyExists(it.source) || !KeyExists(from)) continue;
        if (CopyKey(from, it.source)) { WriteLog(L"restored HKLM\\" + it.source); ++n; }
        else WriteLog(L"restore failed: HKLM\\" + it.source);
    }
    return n;
}

// ---------------------------------------------------------------------------
// the scheduled task
// ---------------------------------------------------------------------------

const wchar_t* kTaskName = L"Tungsten Add-on Store Guard";

std::wstring XmlEscape(const std::wstring& s)
{
    std::wstring r;
    for (wchar_t c : s)
    {
        if (c == L'&') r += L"&amp;";
        else if (c == L'<') r += L"&lt;";
        else if (c == L'>') r += L"&gt;";
        else if (c == L'"') r += L"&quot;";
        else r += c;
    }
    return r;
}

std::wstring TaskXml(const std::wstring& exe)
{
    return std::wstring() +
        L"<?xml version=\"1.0\" encoding=\"UTF-16\"?>\n"
        L"<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\n"
        L"  <RegistrationInfo><Author>Tungsten Automation</Author>"
        L"<Description>Add-on Store for Tungsten Power PDF: puts the store and its add-ons back after an upgrade of Power PDF.</Description></RegistrationInfo>\n"
        L"  <Triggers>\n"
        L"    <EventTrigger><Enabled>true</Enabled><Subscription>&lt;QueryList&gt;&lt;Query Id=\"0\" Path=\"Application\"&gt;"
        L"&lt;Select Path=\"Application\"&gt;*[System[Provider[@Name='MsiInstaller'] and (EventID=1022 or EventID=1033 or EventID=1035)]]"
        L"&lt;/Select&gt;&lt;/Query&gt;&lt;/QueryList&gt;</Subscription></EventTrigger>\n"
        L"    <BootTrigger><Enabled>true</Enabled><Delay>PT30S</Delay></BootTrigger>\n"
        L"    <LogonTrigger><Enabled>true</Enabled></LogonTrigger>\n"
        L"  </Triggers>\n"
        L"  <Principals><Principal id=\"System\"><UserId>S-1-5-18</UserId><RunLevel>HighestAvailable</RunLevel></Principal></Principals>\n"
        L"  <Settings>\n"
        L"    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>\n"
        L"    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries><StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>\n"
        L"    <StartWhenAvailable>true</StartWhenAvailable><RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>\n"
        L"    <IdleSettings><StopOnIdleEnd>false</StopOnIdleEnd><RestartOnIdle>false</RestartOnIdle></IdleSettings>\n"
        L"    <AllowStartOnDemand>true</AllowStartOnDemand><Enabled>true</Enabled><Hidden>false</Hidden>\n"
        L"    <RunOnlyIfIdle>false</RunOnlyIfIdle><ExecutionTimeLimit>PT30M</ExecutionTimeLimit><Priority>7</Priority>\n"
        L"  </Settings>\n"
        L"  <Actions Context=\"System\"><Exec><Command>\"" + XmlEscape(exe) + L"\"</Command><Arguments>--check</Arguments></Exec></Actions>\n"
        L"</Task>\n";
}

// Connects to the Task Scheduler and hands its root folder to fn.
bool WithTaskRoot(const std::function<bool(ITaskFolder*)>& fn)
{
    HRESULT init = CoInitializeEx(NULL, COINIT_MULTITHREADED);
    bool ok = false;
    ITaskService* svc = NULL;
    ITaskFolder* root = NULL;
    if (SUCCEEDED(CoCreateInstance(CLSID_TaskScheduler, NULL, CLSCTX_INPROC_SERVER, IID_ITaskService, (void**)&svc)))
    {
        VARIANT none;
        VariantInit(&none);
        BSTR path = SysAllocString(L"\\");
        if (SUCCEEDED(svc->Connect(none, none, none, none)) && SUCCEEDED(svc->GetFolder(path, &root)))
            ok = fn(root);
        SysFreeString(path);
        if (root) root->Release();
        svc->Release();
    }
    if (SUCCEEDED(init)) CoUninitialize();
    return ok;
}

bool RegisterTask(const std::wstring& exe)
{
    bool ok = WithTaskRoot([&](ITaskFolder* root) {
        BSTR name = SysAllocString(kTaskName), xml = SysAllocString(TaskXml(exe).c_str());
        VARIANT user, none, sddl;
        VariantInit(&user); VariantInit(&none); VariantInit(&sddl);
        user.vt = VT_BSTR;
        user.bstrVal = SysAllocString(L"S-1-5-18");
        IRegisteredTask* task = NULL;
        HRESULT hr = root->RegisterTask(name, xml, TASK_CREATE_OR_UPDATE, user, none, TASK_LOGON_SERVICE_ACCOUNT, sddl, &task);
        if (task) task->Release();
        VariantClear(&user);
        SysFreeString(name);
        SysFreeString(xml);
        if (FAILED(hr)) { wchar_t t[32]; swprintf_s(t, 32, L"0x%08lx", (unsigned long)hr); WriteLog(std::wstring(L"task not registered: ") + t); }
        return SUCCEEDED(hr);
    });
    if (ok) WriteLog(L"scheduled task registered");
    return ok;
}

void DeleteTask()
{
    WithTaskRoot([](ITaskFolder* root) {
        BSTR name = SysAllocString(kTaskName);
        HRESULT hr = root->DeleteTask(name, 0);
        SysFreeString(name);
        return SUCCEEDED(hr);
    });
}

// ---------------------------------------------------------------------------

struct Paths { std::wstring self, exe, master, backup, root, plugins, versionLong; bool host = false; };

void WriteReport(const Paths& p, const psguard::State& before, const psguard::RestoreResult& r)
{
    std::wstring t = L"# Add-on Store update guard, restore after a Power PDF change\n";
    t += L"from\t" + before.root + L"\t" + before.versionLong + L"\n";
    t += L"to\t" + p.root + L"\t" + p.versionLong + L"\n";
    for (const std::wstring& line : r.report) t += line + L"\n";
    psguard::WriteAllAtomic(p.backup + L"\\restore-report.tsv", psguard::ToUtf8(t));
}

// Restores when the backup belongs to another host, or when the client itself was missing
// (the folder was emptied without a change of host). Returns the add-ons it could not put back,
// so that the following snapshot keeps their copies.
std::vector<std::wstring> RestoreIfNeeded(const Paths& p, bool clientWasThere)
{
    psguard::State state;
    if (!psguard::LoadState(p.backup, state)) return {};
    bool moved = !psguard::SamePath(state.root, p.root);
    if (!moved && clientWasThere) return {};
    WriteLog(moved ? L"Power PDF changed: " + state.root + L" " + state.versionLong + L" -> " + p.root + L" " + p.versionLong
                   : L"store client was missing in " + p.plugins);
    psguard::RestoreResult r = psguard::Restore(p.backup, state, p.plugins, p.versionLong, WriteLog);
    int keys = RestoreRegistry(state);
    WriteReport(p, state, r);
    WriteLog(L"restore: " + std::to_wstring(r.restored) + L" add-on(s) restored, " + std::to_wstring(r.skipped) +
             L" already there, " + std::to_wstring(r.failed) + L" not restored, " + std::to_wstring(keys) + L" key(s)");
    return r.notRestored;
}

bool TakeSnapshot(const Paths& p, const std::vector<std::wstring>& notRestored = {})
{
    bool copies = CopiesOn();
    bool ok = psguard::Snapshot(p.plugins, p.backup, p.root, p.versionLong, WriteLog, notRestored, copies);
    psguard::State now;
    if (ok && psguard::LoadState(p.backup, now))
    {
        BackupRegistry(now);
        WriteLog(L"backup: " + std::to_wstring(now.addons.size()) + L" add-on(s) of " + p.root +
                 (copies ? L"" : L" (inventory only, policy UpgradeGuardPackages = 0)"));
    }
    return ok;
}

int Deploy(const Paths& p)
{
    RegisterTask(p.exe);                       // also without Power PDF: it may be installed later
    if (!p.host) { WriteLog(L"deploy: no Power PDF found (V1 InstallPath), nothing to do"); return 0; }
    bool clientWasThere = psguard::Exists(p.plugins + L"\\PluginStore.zxt");
    if (!psguard::DeployClient(p.master, p.plugins, WriteLog)) return 1;
    if (!GuardOn()) { WriteLog(L"policy UpgradeGuard = 0: no restore, no backup"); return 0; }
    if (!SecureFolder(p.backup)) return 0;     // the client works; only the backup is not possible
    TakeSnapshot(p, RestoreIfNeeded(p, clientWasThere));
    return 0;
}

// The scheduled task: quick when nothing changed (no copy, no backup), else like --deploy.
int Check(const Paths& p)
{
    if (!p.host || !GuardOn()) return 0;
    bool clientThere = psguard::Exists(p.plugins + L"\\PluginStore.zxt");
    psguard::State state;
    bool moved = psguard::LoadState(p.backup, state) && !psguard::SamePath(state.root, p.root);
    if (clientThere && !moved) return 0;
    if (SerialHostRefused())
    {
        WriteLog(L"Power PDF in " + p.root + L" is licensed with a serial number: store and add-ons not put back (backup kept)");
        return 0;
    }
    if (!psguard::DeployClient(p.master, p.plugins, WriteLog)) return 1;
    if (!SecureFolder(p.backup)) return 1;
    return TakeSnapshot(p, RestoreIfNeeded(p, clientThere)) ? 0 : 1;
}

int SnapshotCmd(const Paths& p)
{
    if (!p.host) { WriteLog(L"snapshot: no Power PDF found"); return 0; }
    if (!GuardOn()) { WriteLog(L"policy UpgradeGuard = 0: no backup"); return 0; }
    if (!SecureFolder(p.backup)) return 1;
    return TakeSnapshot(p, RestoreIfNeeded(p, true)) ? 0 : 1;
}

int Remove(const Paths& p)
{
    DeleteTask();
    psguard::State state;
    psguard::LoadState(p.backup, state);
    if (p.host) psguard::RemoveClient(p.plugins, WriteLog);
    // the client of the backup's host as well, when that is another Power PDF folder that still exists
    if (!state.root.empty() && !psguard::SamePath(state.root, p.root) && psguard::IsDir(state.root + L"\\bin\\Plug-Ins") &&
        !psguard::IsReparse(state.root + L"\\bin\\Plug-Ins"))
        psguard::RemoveClient(state.root + L"\\bin\\Plug-Ins", WriteLog);
    psguard::DeleteTree(p.backup);
    DeleteKey(std::wstring(kRegBase) + L"\\Backup");
    WriteLog(L"backup removed");
    HKEY h = NULL;
    if (RegOpenKeyExW(HKEY_LOCAL_MACHINE, kRegBase, 0, KEY_READ | KEY_WOW64_64KEY, &h) == ERROR_SUCCESS)
    {
        DWORD subkeys = 0, values = 0;
        RegQueryInfoKeyW(h, NULL, NULL, NULL, &subkeys, NULL, NULL, &values, NULL, NULL, NULL, NULL);
        RegCloseKey(h);
        if (subkeys == 0 && values == 0) DeleteKey(kRegBase);
    }
    gLogFile.clear();
    psguard::DeleteTree(p.self + L"\\Logs");
    return 0;
}

} // namespace

int WINAPI wWinMain(HINSTANCE, HINSTANCE, LPWSTR, int)
{
    int argc = 0;
    LPWSTR* argv = CommandLineToArgvW(GetCommandLineW(), &argc);
    std::wstring cmd = argv && argc == 2 ? argv[1] : L"";
    if (argv) LocalFree(argv);
    if (cmd != L"--deploy" && cmd != L"--snapshot" && cmd != L"--remove" && cmd != L"--check") return 2;
    if (!IsElevated()) return 5;

    Paths p;
    p.exe = OwnPath();
    size_t cut = p.exe.find_last_of(L'\\');
    if (cut == std::wstring::npos) return 1;
    p.self = p.exe.substr(0, cut);
    if (psguard::IsReparse(p.self)) return 1;
    p.master = p.self + L"\\Client";
    p.backup = p.self + L"\\Backup";
    if (psguard::MakeDirs(p.self + L"\\Logs")) gLogFile = p.self + L"\\Logs\\guard.log";

    // one run at a time (the MSI and a client step may meet)
    HANDLE mutex = CreateMutexW(NULL, FALSE, L"Global\\TungstenAddonStoreGuard");
    if (mutex && WaitForSingleObject(mutex, 300000) == WAIT_TIMEOUT) { WriteLog(cmd + L": busy, gave up"); CloseHandle(mutex); return 6; }

    p.host = CurrentHost(p.root, p.versionLong);
    if (p.host) p.plugins = p.root + L"\\bin\\Plug-Ins";

    int rc;
    if (cmd == L"--check")
    {
        rc = Check(p);                         // logs only when it had something to do
    }
    else
    {
        WriteLog(cmd + L" (Power PDF " + (p.host ? p.root + L" " + p.versionLong : std::wstring(L"not found")) + L")");
        rc = cmd == L"--deploy" ? Deploy(p) : cmd == L"--snapshot" ? SnapshotCmd(p) : Remove(p);
        WriteLog(cmd + L" -> " + std::to_wstring(rc));
    }
    if (mutex) { ReleaseMutex(mutex); CloseHandle(mutex); }
    return rc;
}
