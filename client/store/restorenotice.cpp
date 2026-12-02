// restorenotice.cpp - see restorenotice.h.

#include "stdafx.h"
#include "restorenotice.h"
#include "restorecore.h"
#include "catalog.h"
#include "install.h"
#include "settings.h"
#include "access.h"
#include "hostversion.h"
#include "powerpdfpath.h"
#include "logging.h"
#include "loc.h"
#include "Resource.h"
#include <shlobj.h>
#include <memory>

extern "C" HINSTANCE gHINSTANCE;
void PSRibbonOpenStore();                                // ribbon.cpp: the same checks as the ribbon button

namespace {

const wchar_t* kSeenValue = L"RestoreReportSeen";   // HKCU kPSRegKey: write time of the report last shown

std::unique_ptr<psrestore::Report> g_report;         // read, not shown yet (UI thread only)
std::wstring g_stamp;                                // its write time, written when shown
bool g_looked = false;                               // read once per session
bool g_restartHint = false;                          // written after this Power PDF started
volatile LONG g_installRunning = 0;

struct ReinstallJob
{
    std::wstring lang;
    std::vector<psrestore::Item> items;
    HWND owner = NULL, notify = NULL;
    UINT msg = 0;
};

struct ReinstallResult
{
    int installed = 0, total = 0;
    bool declined = false;
    std::wstring failedList;
};

std::wstring ReportPath()
{
    PWSTR pf = NULL;
    std::wstring path;
    if (SUCCEEDED(SHGetKnownFolderPath(FOLDERID_ProgramFiles, 0, NULL, &pf)) && pf)
        path = std::wstring(pf) + L"\\Tungsten\\Add-on Store\\Backup\\restore-report.tsv";
    CoTaskMemFree(pf);
    return path;
}

std::wstring SeenStamp()
{
    wchar_t buf[40] = { 0 };
    DWORD sz = sizeof(buf);
    if (RegGetValueW(HKEY_CURRENT_USER, kPSRegKey, kSeenValue, RRF_RT_REG_SZ, NULL, buf, &sz) != ERROR_SUCCESS) return L"";
    return buf;
}

unsigned long long ToUll(const FILETIME& ft) { return ((unsigned long long)ft.dwHighDateTime << 32) | ft.dwLowDateTime; }

// The report as text, its write time; false when there is none or it is too big.
bool ReadReport(const std::wstring& path, std::wstring& text, unsigned long long& written)
{
    HANDLE f = CreateFileW(path.c_str(), GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_DELETE, NULL, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, NULL);
    if (f == INVALID_HANDLE_VALUE) return false;
    LARGE_INTEGER size = {};
    FILETIME ft = {};
    bool ok = GetFileSizeEx(f, &size) && size.QuadPart > 0 && size.QuadPart <= (LONGLONG)psrestore::kMaxReportBytes &&
              GetFileTime(f, NULL, NULL, &ft);
    std::string bytes;
    if (ok)
    {
        bytes.resize((size_t)size.QuadPart);
        DWORD got = 0;
        ok = ReadFile(f, &bytes[0], (DWORD)bytes.size(), &got, NULL) && got == bytes.size();
    }
    CloseHandle(f);
    if (!ok) return false;
    if (bytes.size() >= 3 && (unsigned char)bytes[0] == 0xEF && (unsigned char)bytes[1] == 0xBB && (unsigned char)bytes[2] == 0xBF) bytes.erase(0, 3);
    int n = MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, bytes.data(), (int)bytes.size(), NULL, 0);
    if (n <= 0) return false;
    text.assign((size_t)n, L'\0');
    MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, bytes.data(), (int)bytes.size(), &text[0], n);
    written = ToUll(ft);
    return true;
}

void MarkSeen()
{
    if (g_stamp.empty()) return;
    RegSetKeyValueW(HKEY_CURRENT_USER, kPSRegKey, kSeenValue, REG_SZ, g_stamp.c_str(), (DWORD)((g_stamp.size() + 1) * sizeof(wchar_t)));
}

bool InstalledNow(const std::wstring& name) { return !PSInstalledVersion(name).empty(); }

// The catalog entry to install for an item: same id, not installed, fits this Power PDF; live before beta.
const PSCatalogEntry* Pick(const std::vector<PSCatalogEntry>& all, const psrestore::Item& it)
{
    const PSCatalogEntry* best = nullptr;
    std::wstring host = PSHostVersion();
    for (const auto& e : all)
    {
        if (it.id.empty() || _wcsicmp(e.id.c_str(), it.id.c_str()) != 0 || e.orphan || !e.installedVersion.empty()) continue;
        if (!e.minHost.empty() && !host.empty() && PSCompareVersions(host, e.minHost) < 0) continue;
        if (!best || (best->channel != L"live" && e.channel == L"live")) best = &e;
    }
    return best;
}

// Worker: catalog, then ONE elevated step for all of them. Holds its own reference on this DLL.
DWORD WINAPI ReinstallThread(LPVOID p)
{
    std::unique_ptr<ReinstallJob> job(static_cast<ReinstallJob*>(p));
    ReinstallResult* r = new ReinstallResult();
    r->total = (int)job->items.size();
    // COM for ShellExecuteEx in the elevated install step (as the store window's worker, webui.cpp)
    HRESULT co = CoInitializeEx(NULL, COINIT_APARTMENTTHREADED | COINIT_DISABLE_OLE1DDE);
    // an exception leaving a thread ends Power PDF (std::terminate): none gets out
    try
    {
        std::vector<PSCatalogEntry> all, list;
        std::vector<std::wstring> listNames;
        std::wstring err;
        bool got = PSFetchCatalogFor(job->lang, all, err);
        for (const auto& it : job->items)
        {
            const PSCatalogEntry* e = got ? Pick(all, it) : nullptr;
            if (e && list.size() < kPSMaxBatchInstall) { list.push_back(*e); listNames.push_back(e->name.empty() ? it.Display() : e->name); }
            else
            {
                r->failedList += L"\n- " + it.Display();
                FPLogW(L"[Store] restore: %s not offered by the store here", it.id.empty() ? it.name.c_str() : it.id.c_str());
            }
        }
        if (!list.empty())
        {
            std::vector<int> rc;
            int all3 = PSInstallPackages(list, job->owner, &rc);
            r->declined = all3 == 3;
            for (size_t i = 0; i < list.size(); ++i)
            {
                if (i < rc.size() && rc[i] == 0) ++r->installed;
                else if (!(i < rc.size() && rc[i] == 3)) r->failedList += L"\n- " + listNames[i];
            }
        }
        FPLogW(L"[Store] restore: %d of %d add-on(s) installed again%s", r->installed, r->total, r->declined ? L" (UAC declined)" : L"");
    }
    catch (...) { FPLogW(L"[Store] restore: reinstall failed"); }
    if (SUCCEEDED(co)) CoUninitialize();
    HWND notify = job->notify;
    UINT msg = job->msg;
    job.reset();
    if (!notify || !PostMessageW(notify, msg, 0, (LPARAM)r)) delete r;
    InterlockedExchange(&g_installRunning, 0);
    FreeLibraryAndExitThread(gHINSTANCE, 0);
}

bool StartReinstall(const std::vector<psrestore::Item>& items, HWND owner, HWND notify, UINT msg)
{
    if (InterlockedCompareExchange(&g_installRunning, 1, 0) != 0) return false;
    char code[64] = { 0 };
    DURING DVAppGetLanguage(code); HANDLER END_HANDLER   // host call: UI thread only
    wchar_t w[64] = { 0 };
    MultiByteToWideChar(CP_ACP, 0, code, -1, w, 63);
    HMODULE self = NULL;
    if (!GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS, reinterpret_cast<LPCWSTR>(&ReinstallThread), &self))
    { InterlockedExchange(&g_installRunning, 0); return false; }
    ReinstallJob* job = new ReinstallJob();
    job->lang = w;
    job->items = items;
    job->owner = owner;
    job->notify = notify;
    job->msg = msg;
    HANDLE t = CreateThread(NULL, 0, ReinstallThread, job, 0, NULL);
    if (t) { CloseHandle(t); return true; }
    delete job;
    FreeLibrary(self);
    InterlockedExchange(&g_installRunning, 0);
    return false;
}

} // namespace

bool PSRestoreNoticeWaiting()
{
    if (g_report) return true;
    if (g_looked) return false;
    g_looked = true;
    std::wstring path = ReportPath(), text;
    unsigned long long written = 0;
    if (path.empty() || !ReadReport(path, text, written)) return false;
    wchar_t stamp[32];
    swprintf_s(stamp, 32, L"%llu", written);
    if (SeenStamp() == stamp) return false;
    auto r = std::make_unique<psrestore::Report>();
    if (!psrestore::Parse(text, *r) || !psrestore::ForThisHost(*r, cspath::FindBin((HMODULE)gHINSTANCE))) return false;
    psrestore::DropInstalled(*r, InstalledNow);
    g_stamp = stamp;
    // only "put back" left and older than two weeks: nothing to do any more, no word
    FILETIME now;
    GetSystemTimeAsFileTime(&now);
    const unsigned long long twoWeeks = 14ull * 24 * 60 * 60 * 10000000ull;
    if (r->Empty() || (r->reinstall.empty() && r->failed.empty() && ToUll(now) > written + twoWeeks))
    {
        MarkSeen();
        return false;
    }
    // restored while this Power PDF was already running: they load with the next start
    FILETIME created, exited, kernel, user;
    g_restartHint = GetProcessTimes(GetCurrentProcess(), &created, &exited, &kernel, &user) && written > ToUll(created);
    g_report = std::move(r);
    return true;
}

void PSRestoreNoticeShow(HWND main, HWND notify, UINT doneMsg)
{
    if (!g_report) return;
    std::unique_ptr<psrestore::Report> r = std::move(g_report);
    bool restartHint = g_restartHint;
    MarkSeen();                                          // told once, whatever the answer

    std::wstring text;
    auto add = [&](const std::wstring& part) { text += (text.empty() ? L"" : L"\n\n") + part; };
    if (!r->back.empty())
    {
        add(FPLocFormat(IDS_PS_RST_DONE, { psrestore::List(r->back) }));
        if (restartHint) add(FPLoc(IDS_PS_RST_RESTART));
    }
    if (!r->reinstall.empty()) add(FPLocFormat(IDS_PS_RST_REINSTALL, { psrestore::List(r->reinstall) }));
    if (!r->failed.empty()) add(FPLocFormat(IDS_PS_RST_FAILED, { psrestore::List(r->failed) }));

    bool canInstall = !PSPolicyNoInstall() && PSStoreAllowed();
    UINT type = MB_OK | MB_ICONINFORMATION;
    enum { None, Install, Store } ask = None;
    if (!r->reinstall.empty() && canInstall) { add(FPLoc(IDS_PS_RST_ASK_INSTALL)); ask = Install; }
    else if (!r->reinstall.empty() || !r->failed.empty())
    {
        if (PSPolicyNoInstall()) add(FPLoc(IDS_PS_RST_NO_INSTALL));
        else if (canInstall) { add(FPLoc(IDS_PS_RST_ASK_STORE)); ask = Store; }
    }
    if (ask != None) type = MB_YESNO | MB_ICONINFORMATION;
    FPLogW(L"[Store] restore notice: %u back, %u to install again, %u not put back",
           (unsigned)r->back.size(), (unsigned)r->reinstall.size(), (unsigned)r->failed.size());
    int answer = FPMessageBox(main, text.c_str(), FPLoc(IDS_PSD_TITLE).c_str(), type);
    if (answer != IDYES) return;
    if (ask == Install && !StartReinstall(r->reinstall, main, notify, doneMsg))
        FPLogW(L"[Store] restore: reinstall not started");
    if (ask == Store) PSRibbonOpenStore();
}

void PSRestoreNoticeResult(HWND main, LPARAM lp)
{
    std::unique_ptr<ReinstallResult> r(reinterpret_cast<ReinstallResult*>(lp));
    if (!r || r->declined) return;                       // UAC declined: the user decided
    std::wstring failed = r->failedList.empty() ? std::wstring() : FPLocFormat(IDS_PS_RST_NOT_INSTALLED, { r->failedList });
    if (r->installed == 0)
    {
        if (!failed.empty()) FPMessageBox(main, failed.c_str(), FPLoc(IDS_PSD_TITLE).c_str(), MB_OK | MB_ICONWARNING);
        return;
    }
    std::wstring text = (failed.empty() ? L"" : failed + L"\n\n") +
                        FPLocFormat(IDS_PS_RST_RESULT, { std::to_wstring(r->installed), std::to_wstring(r->total) });
    if (FPMessageBox(main, text.c_str(), FPLoc(IDS_PSD_TITLE).c_str(), MB_YESNO | MB_ICONINFORMATION) == IDYES && PSScheduleRestart())
    {
        HWND top = main ? GetAncestor(main, GA_ROOTOWNER) : NULL;
        if (top) PostMessageW(top, WM_CLOSE, 0, 0);
    }
}
