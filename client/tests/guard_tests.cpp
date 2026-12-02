// guard_tests.cpp - the update guard's file part (guard\guardcore.h, C2.5.0) with temporary folders:
// snapshot, the upgrade case (new empty Plug-Ins folder), changed copies, links, minimum host
// version, out-of-service add-ons, state.tsv parsing and the client deployment.

#include "../guard/guardcore.h"
#include <cstdio>
#include <cstdlib>

using namespace psguard;

namespace {

int gFail = 0, gChecks = 0;
std::vector<std::wstring> gLog;

void Check(bool ok, const char* what)
{
    ++gChecks;
    if (!ok) { ++gFail; std::printf("FAIL: %s\n", what); }
}

void L(const std::wstring& m) { gLog.push_back(m); }

void Put(const std::wstring& path, const std::string& text)
{
    size_t cut = path.find_last_of(L'\\');
    MakeDirs(path.substr(0, cut));
    HANDLE f = CreateFileW(path.c_str(), GENERIC_WRITE, 0, NULL, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, NULL);
    DWORD n = 0;
    WriteFile(f, text.data(), (DWORD)text.size(), &n, NULL);
    CloseHandle(f);
}

std::string Get(const std::wstring& path) { return ReadAll(path, 1u << 20); }

void AddAddon(const std::wstring& plugins, const std::wstring& name, const char* version, const char* minHost, bool suspended)
{
    std::string m = std::string("{\"id\": \"com.test.") + ToUtf8(Lower(name)) + "\", \"version\": \"" + version + "\"";
    if (minHost) m += std::string(", \"minPowerPdfVersion\": \"") + minHost + "\"";
    m += ", \"name\": {\"en\": \"Test\"}}";
    Put(plugins + L"\\" + name + L"\\manifest.json", m);
    Put(plugins + L"\\" + name + L"\\UILayout\\NameAndTitle.xml", "<x/>");
    Put(plugins + L"\\" + name + L"\\bin\\helper.dll", std::string("dll of ") + ToUtf8(name) + " " + version);
    Put(plugins + L"\\" + name + (suspended ? L".zxt.suspended" : L".zxt"), std::string("zxt of ") + ToUtf8(name) + " " + version);
}

bool HasLog(const wchar_t* part)
{
    for (const std::wstring& l : gLog) if (l.find(part) != std::wstring::npos) return true;
    return false;
}

const Addon* InState(const State& s, const wchar_t* name) { return Find(s.addons, name); }

} // namespace

int wmain()
{
    wchar_t tmp[MAX_PATH] = { 0 };
    GetTempPathW(MAX_PATH, tmp);
    std::wstring base = std::wstring(tmp) + L"guard_tests_" + NewGuidText();
    std::wstring oldRoot = base + L"\\Power PDF 2025", newRoot = base + L"\\Power PDF 2026";
    std::wstring oldPlugins = oldRoot + L"\\bin\\Plug-Ins", newPlugins = newRoot + L"\\bin\\Plug-Ins";
    std::wstring backup = base + L"\\Add-on Store\\Backup", master = base + L"\\Add-on Store\\Client";
    MakeDirs(oldPlugins);
    MakeDirs(newPlugins);

    // --- helpers -----------------------------------------------------------
    Check(SafeRel(L"A\\b.txt") && SafeRel(L"A.zxt"), "SafeRel accepts plain relative paths");
    Check(!SafeRel(L"..\\x") && !SafeRel(L"A\\..\\x") && !SafeRel(L"\\x") && !SafeRel(L"C:\\x") && !SafeRel(L"a:b") && !SafeRel(L"a/b") && !SafeRel(L"a\\\\b"),
          "SafeRel refuses traversal, absolute paths, streams, slashes, empty parts");
    Check(SafeName(L"Smart_Compare-2") && !SafeName(L"..") && !SafeName(L"a b") && !SafeName(L""), "SafeName");
    Check(HostFits(L"", L"2026.4.0.0.26530") && HostFits(L"2026.4", L"2026.4.0.0.26530") && HostFits(L"2025.3.7", L"2026.4.0.0.1"), "HostFits: fits");
    Check(!HostFits(L"2026.4", L"2025.3.8.0.26414") && !HostFits(L"2026.5", L"2026.4.0.0.26530"), "HostFits: newer host needed");

    // --- snapshot of the old host ---------------------------------------------
    AddAddon(oldPlugins, L"SmartCompare", "2.3.2", nullptr, false);
    AddAddon(oldPlugins, L"ScanCleanup", "0.2.0", "2025.3.7", true);       // out of service
    AddAddon(oldPlugins, L"FutureTool", "1.0.0", "2027.1", false);          // needs a newer Power PDF
    Put(oldPlugins + L"\\PluginStore.zxt", "client");                       // the store itself: never in the backup
    Put(oldPlugins + L"\\PluginStore\\manifest.json", "{\"id\": \"com.tungsten.pluginstore\", \"version\": \"2.5.0\"}");
    Put(oldPlugins + L"\\Annot.zxt", "power pdf's own plug-in");            // no manifest: not ours
    Put(oldPlugins + L"\\NoZxt\\manifest.json", "{\"id\": \"com.test.nozxt\", \"version\": \"1\"}");   // data folder without .zxt

    Check(Snapshot(oldPlugins, backup, oldRoot + L"\\", L"2025.3.8.0.26414", L), "snapshot of the old host");
    State s;
    Check(LoadState(backup, s), "state.tsv readable");
    Check(s.root == oldRoot && s.versionLong == L"2025.3.8.0.26414", "state: host without trailing backslash");
    Check(s.addons.size() == 3, "state: the three add-ons, not the store, not Power PDF's own, not a folder without .zxt");
    Check(InState(s, L"PluginStore") == nullptr && InState(s, L"NoZxt") == nullptr, "state: store and folder without .zxt left out");
    const Addon* sc = InState(s, L"ScanCleanup");
    Check(sc && sc->suspended && sc->minHost == L"2025.3.7" && sc->version == L"0.2.0", "state: out of service, version, minimum host");
    Check(sc && sc->files.size() == 4 && sc->files[0].rel == L"ScanCleanup.zxt.suspended", "state: .zxt.suspended first, then the folder's files");
    Check(Exists(backup + L"\\addons\\SmartCompare\\SmartCompare\\bin\\helper.dll"), "backup holds the add-on's own DLLs");
    bool hashes = true;
    for (const Addon& a : s.addons) for (const FileRec& f : a.files) hashes = hashes && f.sha.size() == 64;
    Check(hashes, "every file has a SHA-256");

    // unchanged add-ons keep their copy (no new copy, the same hash)
    gLog.clear();
    Check(Snapshot(oldPlugins, backup, oldRoot, L"2025.3.8.0.26414", L), "second snapshot");
    Check(!HasLog(L"backed up"), "second snapshot copies nothing unchanged");

    // a changed add-on is copied again
    Sleep(20);
    AddAddon(oldPlugins, L"SmartCompare", "2.3.3", nullptr, false);
    gLog.clear();
    Snapshot(oldPlugins, backup, oldRoot, L"2025.3.8.0.26414", L);
    LoadState(backup, s);
    Check(HasLog(L"backed up SmartCompare 2.3.3") && InState(s, L"SmartCompare")->version == L"2.3.3", "changed add-on copied again");
    Check(Get(backup + L"\\addons\\SmartCompare\\SmartCompare.zxt") == "zxt of SmartCompare 2.3.3", "the new copy replaced the old one");

    // a removed add-on leaves the backup
    AddAddon(oldPlugins, L"Gone", "1.0", nullptr, false);
    Snapshot(oldPlugins, backup, oldRoot, L"2025.3.8.0.26414", L);
    DeleteTree(oldPlugins + L"\\Gone");
    DeleteFileW((oldPlugins + L"\\Gone.zxt").c_str());
    gLog.clear();
    Snapshot(oldPlugins, backup, oldRoot, L"2025.3.8.0.26414", L);
    LoadState(backup, s);
    Check(InState(s, L"Gone") == nullptr && !Exists(backup + L"\\addons\\Gone") && HasLog(L"dropped backup of Gone"), "removed add-on dropped from the backup");

    // a link inside an add-on folder: the add-on is skipped, the link never followed
    std::wstring outside = base + L"\\outside";
    Put(outside + L"\\secret.txt", "not to be copied");
    AddAddon(oldPlugins, L"Linked", "1.0", nullptr, false);
    std::wstring cmd = L"cmd /c mklink /J \"" + oldPlugins + L"\\Linked\\j\" \"" + outside + L"\" >nul";
    _wsystem(cmd.c_str());
    Check(IsReparse(oldPlugins + L"\\Linked\\j"), "test junction created");
    gLog.clear();
    Snapshot(oldPlugins, backup, oldRoot, L"2025.3.8.0.26414", L);
    LoadState(backup, s);
    Check(InState(s, L"Linked") == nullptr && HasLog(L"skipped Linked"), "add-on with a link inside is not backed up");
    RemoveDirectoryW((oldPlugins + L"\\Linked\\j").c_str());
    DeleteTree(oldPlugins + L"\\Linked");
    DeleteFileW((oldPlugins + L"\\Linked.zxt").c_str());

    // --- the upgrade: new empty Plug-Ins folder --------------------------------
    Snapshot(oldPlugins, backup, oldRoot, L"2025.3.8.0.26414", L);
    LoadState(backup, s);
    DeleteTree(oldRoot);                                            // what the Power PDF setup did
    gLog.clear();
    RestoreResult r = Restore(backup, s, newPlugins, L"2026.4.0.0.26530", L);
    Check(r.restored == 2 && r.failed == 1 && r.skipped == 0, "restore: two add-ons back, the one for a newer host not");
    Check(Get(newPlugins + L"\\SmartCompare.zxt") == "zxt of SmartCompare 2.3.3" && Exists(newPlugins + L"\\SmartCompare\\bin\\helper.dll"),
          "restore: .zxt, data folder and DLLs in the new folder");
    Check(Exists(newPlugins + L"\\ScanCleanup.zxt.suspended") && !Exists(newPlugins + L"\\ScanCleanup.zxt"), "restore: out of service stays out of service");
    Check(!Exists(newPlugins + L"\\FutureTool.zxt") && !Exists(newPlugins + L"\\FutureTool"), "restore: add-on for a newer host not copied");
    bool reportNewer = false;
    for (const std::wstring& l : r.report) reportNewer = reportNewer || l == L"newer-host\tFutureTool\t1.0.0\tcom.test.futuretool\tTest";
    Check(reportNewer, "report names the add-on that needs a newer Power PDF");

    // a second restore overwrites nothing
    Put(newPlugins + L"\\SmartCompare.zxt", "installed meanwhile");
    r = Restore(backup, s, newPlugins, L"2026.4.0.0.26530", L);
    Check(r.restored == 0 && r.skipped == 2 && Get(newPlugins + L"\\SmartCompare.zxt") == "installed meanwhile", "restore never overwrites what is there");

    // a changed copy in the backup is not restored
    std::wstring other = base + L"\\Power PDF 2027\\bin\\Plug-Ins";
    MakeDirs(other);
    Put(backup + L"\\addons\\SmartCompare\\SmartCompare\\bin\\helper.dll", "tampered");
    gLog.clear();
    r = Restore(backup, s, other, L"2027.1.0.0.1", L);
    Check(!Exists(other + L"\\SmartCompare.zxt") && !Exists(other + L"\\SmartCompare") && HasLog(L"was changed"), "changed copy refused");
    Check(Exists(other + L"\\FutureTool.zxt") && Exists(other + L"\\ScanCleanup.zxt.suspended"), "the intact ones are restored on a newer host");

    // partly deleted (the live simulation of Dec 2, 2026: the folder gone, the .zxt left)
    DeleteTree(other + L"\\FutureTool");
    gLog.clear();
    r = Restore(backup, s, other, L"2027.1.0.0.1", L);
    Check(HasLog(L"repaired FutureTool") && Exists(other + L"\\FutureTool\\bin\\helper.dll") && Get(other + L"\\FutureTool.zxt") == "zxt of FutureTool 1.0.0",
          "partly deleted add-on completed from the backup");
    bool reportRepaired = false;
    for (const std::wstring& l : r.report) reportRepaired = reportRepaired || l == L"repaired\tFutureTool\t1.0.0\tcom.test.futuretool\tTest";
    Check(reportRepaired, "report names the repaired add-on");

    // partly deleted, and what is left is another version: left alone
    Put(other + L"\\ScanCleanup.zxt.suspended", "zxt of ScanCleanup 0.3.0");
    DeleteFileW((other + L"\\ScanCleanup\\bin\\helper.dll").c_str());
    gLog.clear();
    r = Restore(backup, s, other, L"2027.1.0.0.1", L);
    Check(!Exists(other + L"\\ScanCleanup\\bin\\helper.dll") && Get(other + L"\\ScanCleanup.zxt.suspended") == "zxt of ScanCleanup 0.3.0" &&
          Listed(r.notRestored, L"ScanCleanup"), "partly there in another version: nothing mixed in, reported");

    // the other form of the .zxt counts as a change
    std::wstring third = base + L"\\Power PDF 2028\\bin\\Plug-Ins";
    Put(third + L"\\ScanCleanup.zxt", "activated meanwhile");
    r = Restore(backup, s, third, L"2028.1.0.0.1", L);
    Check(!Exists(third + L"\\ScanCleanup.zxt.suspended") && !Exists(third + L"\\ScanCleanup") && Listed(r.notRestored, L"ScanCleanup"),
          "active .zxt where the backup has it out of service: left alone");

    // what could not be put back keeps its copy, across later snapshots, until it is installed again
    std::wstring otherRoot = base + L"\\Power PDF 2027";
    r = Restore(backup, s, other, L"2027.1.0.0.1", L);          // SmartCompare damaged, ScanCleanup incomplete
    DeleteTree(other + L"\\FutureTool");                         // the folder gone, the .zxt left: not an add-on for the scan
    gLog.clear();
    Snapshot(other, backup, otherRoot, L"2027.1.0.0.1", L, r.notRestored);
    State kept;
    LoadState(backup, kept);
    Check(InState(kept, L"SmartCompare") && InState(kept, L"SmartCompare")->pending && Exists(backup + L"\\addons\\SmartCompare"),
          "not restored: copy kept and marked pending");
    Check(InState(kept, L"FutureTool") && !InState(kept, L"FutureTool")->pending && HasLog(L"kept backup of FutureTool 1.0.0 (incomplete") &&
          Exists(backup + L"\\addons\\FutureTool\\FutureTool\\bin\\helper.dll"), "incomplete in Plug-Ins: copy kept (the bug of the live simulation)");
    Snapshot(other, backup, otherRoot, L"2027.1.0.0.1", L);
    LoadState(backup, kept);
    Check(InState(kept, L"SmartCompare") && InState(kept, L"SmartCompare")->pending, "pending survives a later snapshot");
    State again;
    Check(ParseState(FormatState(kept), again) && InState(again, L"SmartCompare")->pending, "parse: pending round trip");
    AddAddon(other, L"SmartCompare", "2.4.0", nullptr, false);
    Snapshot(other, backup, otherRoot, L"2027.1.0.0.1", L);
    LoadState(backup, kept);
    Check(InState(kept, L"SmartCompare") && !InState(kept, L"SmartCompare")->pending && InState(kept, L"SmartCompare")->version == L"2.4.0",
          "installed again: pending ends, the new version is backed up");

    // --- report lines carry id and English name (C2.6.0) -------------------------
    {
        std::wstring ip = base + L"\\inv\\Power PDF 2025\\bin\\Plug-Ins", ib = base + L"\\inv\\Backup";
        std::wstring ip2 = base + L"\\inv\\Power PDF 2026\\bin\\Plug-Ins";
        AddAddon(ip, L"Alpha", "1.0.0", nullptr, false);
        Put(ip + L"\\Alpha\\manifest.json", "{\"id\": \"com.test.alpha\", \"version\": \"1.0.0\", \"name\": {\"de\": \"Alpha DE\", \"en\": \"Alpha Tool\"}, \"description\": {\"en\": \"not the name\"}}");
        AddAddon(ip, L"Beta", "2.0.0", nullptr, false);
        Put(ip + L"\\Beta\\manifest.json", "{\"id\": \"com.test.beta\", \"version\": \"2.0.0\", \"name\": \"plain\", \"description\": {\"en\": \"not the name\"}}");
        Check(Snapshot(ip, ib, base + L"\\inv\\Power PDF 2025", L"2025.3.8.0.1", L), "inventory test: first snapshot with copies");
        State is;
        LoadState(ib, is);
        Check(InState(is, L"Alpha")->title == L"Alpha Tool" && InState(is, L"Beta")->title.empty(), "title: English name of a name object, never another field");
        MakeDirs(ip2);
        RestoreResult ir = Restore(ib, is, ip2, L"2026.4.0.0.1", L);
        bool full = false;
        for (const std::wstring& l : ir.report) full = full || l == L"restored\tAlpha\t1.0.0\tcom.test.alpha\tAlpha Tool";
        Check(full, "report line: kind, folder, version, id, title");

        // --- inventory only (policy UpgradeGuardPackages = 0) ---------------------
        gLog.clear();
        Check(Snapshot(ip, ib, base + L"\\inv\\Power PDF 2025", L"2025.3.8.0.1", L, {}, false), "inventory snapshot");
        LoadState(ib, is);
        Check(is.addons.size() == 2 && InState(is, L"Alpha")->files.empty() && !Exists(ib + L"\\addons\\Alpha") && !Exists(ib + L"\\addons\\Beta"),
              "inventory only: add-ons listed, no file lines, every copy removed");
        State back;
        Check(ParseState(FormatState(is), back) && back.addons.size() == 2 && back.addons[0].files.empty(), "inventory state round trip");
        std::wstring ip3 = base + L"\\inv\\Power PDF 2027\\bin\\Plug-Ins";
        MakeDirs(ip3);
        AddAddon(ip3, L"Beta", "2.1.0", nullptr, false);                    // installed again meanwhile
        ir = Restore(ib, is, ip3, L"2027.1.0.0.1", L);
        bool reinstall = false;
        for (const std::wstring& l : ir.report) reinstall = reinstall || l == L"reinstall\tAlpha\t1.0.0\tcom.test.alpha\tAlpha Tool";
        Check(reinstall && ir.skipped == 1 && Listed(ir.notRestored, L"Alpha") && !Listed(ir.notRestored, L"Beta") && !Exists(ip3 + L"\\Alpha.zxt"),
              "inventory restore: nothing copied, the missing one reported for reinstall, the installed one left alone");
        Snapshot(ip3, ib, base + L"\\inv\\Power PDF 2027", L"2027.1.0.0.1", L, ir.notRestored, false);
        LoadState(ib, is);
        Check(InState(is, L"Alpha") && InState(is, L"Alpha")->pending && InState(is, L"Beta")->version == L"2.1.0",
              "inventory: the one to reinstall stays listed as pending");
        Snapshot(ip3, ib, base + L"\\inv\\Power PDF 2027", L"2027.1.0.0.1", L);           // policy back to copies
        LoadState(ib, is);
        Check(Exists(ib + L"\\addons\\Beta\\Beta.zxt") && InState(is, L"Beta")->files.size() == 4 && InState(is, L"Alpha")->pending &&
              InState(is, L"Alpha")->files.empty(), "copies again: installed ones copied, the pending inventory entry kept");
    }

    // --- state.tsv parsing ----------------------------------------------------
    State bad;
    Check(!ParseState("host\tC:\\x\t1\nfile\tA\t..\\evil\t1\t1\t" + std::string(64, 'a') + "\n", bad), "parse: file before its add-on refused");
    Check(!ParseState("host\tC:\\x\t1\naddon\tA\tid\t1\t\t0\nfile\tA\t..\\evil\t1\t1\t" + std::string(64, 'a') + "\n", bad), "parse: traversal refused");
    Check(!ParseState("host\tC:\\x\t1\naddon\t..\tid\t1\t\t0\n", bad), "parse: unsafe add-on name refused");
    Check(!ParseState("addon\tA\tid\t1\t\t0\n", bad), "parse: no host line, no state");
    Check(!ParseState("host\tC:\\x\t1\nwhatever\n", bad), "parse: unknown line refused");
    Check(ParseState(FormatState(s), bad) && bad.addons.size() == s.addons.size(), "parse: own output round trip");

    // --- the client ------------------------------------------------------------
    Put(master + L"\\PluginStore.zxt", "client 2.5.0");
    Put(master + L"\\PluginStore\\AddonStoreLink.exe", "link");
    Put(master + L"\\PluginStore\\UILayout\\Publish Mode.xml", "<layout/>");
    Put(newPlugins + L"\\PluginStore.zxt", "client 2.4.0");
    HANDLE locked = CreateFileW((newPlugins + L"\\PluginStore.zxt").c_str(), GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_DELETE, NULL, OPEN_EXISTING, 0, NULL);
    Check(DeployClient(master, newPlugins, L), "client deployed while the old one is open (like a loaded DLL)");
    CloseHandle(locked);
    Check(Get(newPlugins + L"\\PluginStore.zxt") == "client 2.5.0" && Exists(newPlugins + L"\\PluginStore\\UILayout\\Publish Mode.xml"), "client files in Plug-Ins");
    DeployClient(master, newPlugins, L);
    WIN32_FIND_DATAW fd;
    HANDLE h = FindFirstFileW((newPlugins + L"\\PluginStore.zxt.old-*").c_str(), &fd);
    Check(h == INVALID_HANDLE_VALUE, "set-aside copy swept on the next run");
    if (h != INVALID_HANDLE_VALUE) FindClose(h);
    RemoveClient(newPlugins, L);
    Check(!Exists(newPlugins + L"\\PluginStore.zxt") && !Exists(newPlugins + L"\\PluginStore") && Exists(newPlugins + L"\\SmartCompare.zxt"),
          "client removed, add-ons stay");
    Check(!DeployClient(base + L"\\nothing", newPlugins, L), "no master copy, no deployment");

    DeleteTree(base);
    std::printf("%d checks, %d failed\n", gChecks, gFail);
    return gFail == 0 ? 0 : 1;
}
