// restorecore.h - C2.6.0: the restore report of the update guard, read by the client.
//
// After a Power PDF upgrade the guard (client\guard, AddonStoreGuard.exe) puts the add-ons back and
// writes Backup\restore-report.tsv (guard\guardcore.h, Restore and WriteReport):
//   # comment
//   from <TAB> root <TAB> version          the Power PDF the backup belonged to
//   to   <TAB> root <TAB> version          the Power PDF it was restored into
//   restored|repaired|reinstall|newer-host|damaged|incomplete|failed <TAB> name <TAB> version <TAB> id <TAB> title
// The client tells the user once what happened (restorenotice.cpp). Header-only and without Windows
// calls, so that client\tests\restorenotice_tests.cpp checks it without Power PDF.
// The file comes from an admin-only folder, but it is read like any outside input: limited in size
// and lines, names and ids checked, titles cleaned and shortened.

#pragma once
#include <string>
#include <vector>
#include <cwctype>

namespace psrestore {

struct Item
{
    std::wstring kind, name, version, id, title;
    std::wstring Display() const { return title.empty() ? name : title; }
};

struct Report
{
    std::wstring fromRoot, fromVersion, toRoot, toVersion;
    std::vector<Item> back;        // restored, repaired: in Plug-Ins again
    std::vector<Item> reinstall;   // inventory only (policy UpgradeGuardPackages = 0): from the store again
    std::vector<Item> failed;      // newer-host, damaged, incomplete, failed: not put back
    bool Empty() const { return back.empty() && reinstall.empty() && failed.empty(); }
};

constexpr size_t kMaxReportBytes = 256 * 1024;
constexpr size_t kMaxLines = 2000;
constexpr size_t kMaxTitle = 80;

// The name of the add-on's .zxt and data folder: letters, digits, '.', '_', '-', at most 64, no leading dot.
inline bool SafeName(const std::wstring& n)
{
    if (n.empty() || n.size() > 64 || n[0] == L'.') return false;
    for (wchar_t c : n)
        if (!((c >= L'a' && c <= L'z') || (c >= L'A' && c <= L'Z') || (c >= L'0' && c <= L'9') || c == L'.' || c == L'_' || c == L'-'))
            return false;
    return true;
}

// A store id ("com.tungsten.smartcompare"): the rule of PSLinkIsValidId.
inline bool SafeId(const std::wstring& id)
{
    if (id.size() < 3 || id.size() > 100 || id.front() == L'.' || id.back() == L'.') return false;
    bool dot = false;
    for (wchar_t c : id)
    {
        if (c == L'.') { dot = true; continue; }
        if (!((c >= L'a' && c <= L'z') || (c >= L'0' && c <= L'9') || c == L'-')) return false;
    }
    return dot;
}

// Control characters out, at most kMaxTitle characters (with "...").
inline std::wstring CleanTitle(const std::wstring& t)
{
    std::wstring out;
    for (wchar_t c : t) if (c >= 0x20 && c != 0x7f && !(c >= 0x200e && c <= 0x202e)) out += c;
    while (!out.empty() && out.back() == L' ') out.pop_back();
    if (out.size() > kMaxTitle) out = out.substr(0, kMaxTitle - 3) + L"...";
    return out;
}

inline std::vector<std::wstring> SplitTabs(const std::wstring& line)
{
    std::vector<std::wstring> f;
    size_t start = 0;
    for (;;)
    {
        size_t tab = line.find(L'\t', start);
        f.push_back(line.substr(start, tab == std::wstring::npos ? std::wstring::npos : tab - start));
        if (tab == std::wstring::npos) return f;
        start = tab + 1;
    }
}

// false when it is no restore report (no "to" line). Lines of an unknown kind or with a bad name
// are skipped; an item with a bad id keeps no id (it cannot be installed from the store then).
inline bool Parse(const std::wstring& text, Report& r)
{
    r = Report();
    if (text.size() > kMaxReportBytes) return false;
    size_t start = 0, count = 0;
    while (start < text.size() && count++ < kMaxLines)
    {
        size_t nl = text.find(L'\n', start);
        std::wstring line = text.substr(start, nl == std::wstring::npos ? std::wstring::npos : nl - start);
        start = nl == std::wstring::npos ? text.size() : nl + 1;
        if (!line.empty() && line.back() == L'\r') line.pop_back();
        if (line.empty() || line[0] == L'#') continue;
        std::vector<std::wstring> f = SplitTabs(line);
        if ((f[0] == L"from" || f[0] == L"to") && f.size() >= 3)
        {
            if (f[1].size() > 260 || f[2].size() > 40) continue;
            (f[0] == L"from" ? r.fromRoot : r.toRoot) = f[1];
            (f[0] == L"from" ? r.fromVersion : r.toVersion) = f[2];
            continue;
        }
        if (f.size() < 3 || !SafeName(f[1])) continue;
        Item it;
        it.kind = f[0];
        it.name = f[1];
        it.version = f[2].size() <= 40 ? f[2] : std::wstring();
        if (f.size() > 3 && SafeId(f[3])) it.id = f[3];
        if (f.size() > 4) it.title = CleanTitle(f[4]);
        if (it.kind == L"restored" || it.kind == L"repaired") r.back.push_back(it);
        else if (it.kind == L"reinstall") r.reinstall.push_back(it);
        else if (it.kind == L"newer-host" || it.kind == L"damaged" || it.kind == L"incomplete" || it.kind == L"failed")
            r.failed.push_back(it);
    }
    return !r.toRoot.empty();
}

inline std::wstring LowerTrim(std::wstring s)
{
    while (!s.empty() && (s.back() == L'\\' || s.back() == L'/')) s.pop_back();
    for (auto& c : s) c = (wchar_t)towlower(c);
    return s;
}

// The report belongs to this Power PDF: its "to" root is the parent of the client's bin folder.
inline bool ForThisHost(const Report& r, const std::wstring& binDir)
{
    return !r.toRoot.empty() && !binDir.empty() && LowerTrim(r.toRoot + L"\\bin") == LowerTrim(binDir);
}

// What is in Plug-Ins now needs no word any more (installed meanwhile, by this or another user).
template <class Installed>
void DropInstalled(Report& r, Installed installed)
{
    for (std::vector<Item>* v : { &r.reinstall, &r.failed })
    {
        std::vector<Item> keep;
        for (const Item& it : *v) if (!installed(it.name)) keep.push_back(it);
        v->swap(keep);
    }
}

// "\n- A\n- B" with at most max lines (then "\n- ...").
inline std::wstring List(const std::vector<Item>& v, size_t max = 8)
{
    std::wstring s;
    for (size_t i = 0; i < v.size() && i < max; ++i) s += L"\n- " + v[i].Display();
    if (v.size() > max) s += L"\n- ...";
    return s;
}

} // namespace psrestore
