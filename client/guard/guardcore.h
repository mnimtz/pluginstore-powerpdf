// guardcore.h - the file part of the update guard (C2.5.0, docs/concepts/powerpdf-upgrade-schutz.md).
//
// An upgrade of Power PDF to a new release installs into a new folder and empties the old one,
// including the store client and every add-on. The guard keeps a copy of the installed add-ons
// next to its own program in Program Files (admin-only, never under Power PDF) and puts the
// client and the add-ons back into the new folder.
//
//   Snapshot   Plug-Ins\<name>.zxt[.suspended] + Plug-Ins\<name>\ of every add-on with a store
//              manifest -> <backup>\addons\<name>\..., plus state.tsv (host, add-ons, SHA-256)
//   Restore    every add-on of state.tsv that is missing in the new Plug-Ins folder, when the
//              manifest's minPowerPdfVersion fits the new host and every file still has its hash
//   Deploy     the client from the MSI's master copy (<exe>\Client) into Plug-Ins
//
// Header-only, plain Win32, no Power PDF: tested by client\tests\guard_tests.cpp with temporary
// folders. Paths come from the caller; the program (AddonStoreGuard.cpp) takes them from
// HKLM\SOFTWARE\Kofax\PDF\V1 and its own location, never from the command line or the backup.

#pragma once
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <bcrypt.h>
#include <objbase.h>
#include <string>
#include <vector>
#include <functional>

#pragma comment(lib, "bcrypt.lib")
#pragma comment(lib, "ole32.lib")
#pragma comment(lib, "user32.lib")

namespace psguard {

using Log = std::function<void(const std::wstring&)>;

struct FileRec
{
    std::wstring rel;                  // relative to Plug-Ins, e.g. "SmartCompare.zxt", "SmartCompare\manifest.json"
    unsigned long long size = 0;
    unsigned long long mtime = 0;      // last write time (FILETIME as one number)
    std::wstring sha;                  // SHA-256 of the copy in the backup (lowercase hex)
};

struct Addon
{
    std::wstring name;                 // zxt name = folder name in Plug-Ins
    std::wstring id, version, minHost;
    bool suspended = false;            // Plug-Ins\<name>.zxt.suspended (out of service, C2.3.0)
    bool pending = false;              // could not be put back into the current host; the copy is kept
    std::wstring title;                // English name from the manifest ("" = none), for the client's notice
    std::vector<FileRec> files;        // empty: inventory only (policy UpgradeGuardPackages = 0), no copy
};

struct State
{
    std::wstring root;                 // Power PDF root of the snapshot (V1 InstallPath, no trailing backslash)
    std::wstring versionLong;          // V1 VersionLong of that host
    std::vector<Addon> addons;
};

const size_t kMaxFilesPerAddon = 5000;
const unsigned long long kMaxBytesPerAddon = 2048ull * 1024 * 1024;

// ---------------------------------------------------------------------------
// small helpers
// ---------------------------------------------------------------------------

inline std::wstring Lower(std::wstring s)
{
    if (!s.empty()) CharLowerBuffW(&s[0], (DWORD)s.size());
    return s;
}

inline std::wstring TrimSlash(std::wstring s)
{
    while (!s.empty() && (s.back() == L'\\' || s.back() == L'/')) s.pop_back();
    return s;
}

inline bool SamePath(const std::wstring& a, const std::wstring& b)
{
    return Lower(TrimSlash(a)) == Lower(TrimSlash(b));
}

inline bool Exists(const std::wstring& p) { return GetFileAttributesW(p.c_str()) != INVALID_FILE_ATTRIBUTES; }

inline bool IsDir(const std::wstring& p)
{
    DWORD a = GetFileAttributesW(p.c_str());
    return a != INVALID_FILE_ATTRIBUTES && (a & FILE_ATTRIBUTE_DIRECTORY);
}

inline bool IsReparse(const std::wstring& p)
{
    DWORD a = GetFileAttributesW(p.c_str());
    return a != INVALID_FILE_ATTRIBUTES && (a & FILE_ATTRIBUTE_REPARSE_POINT);
}

// Folder names the store writes: letters, digits, '-', '_' (same rule as the client).
inline bool SafeName(const std::wstring& n)
{
    if (n.empty() || n.size() > 64) return false;
    for (wchar_t c : n)
        if (!((c >= L'a' && c <= L'z') || (c >= L'A' && c <= L'Z') || (c >= L'0' && c <= L'9') || c == L'-' || c == L'_'))
            return false;
    return true;
}

// A relative path read back from state.tsv: no drive, no "..", no leading separator, no stream.
inline bool SafeRel(const std::wstring& rel)
{
    if (rel.empty() || rel.size() > 400 || rel[0] == L'\\' || rel[0] == L'/') return false;
    if (rel.find(L':') != std::wstring::npos || rel.find(L'/') != std::wstring::npos) return false;
    size_t start = 0;
    while (start <= rel.size())
    {
        size_t end = rel.find(L'\\', start);
        std::wstring part = rel.substr(start, end == std::wstring::npos ? std::wstring::npos : end - start);
        if (part.empty() || part == L"." || part == L"..") return false;
        if (end == std::wstring::npos) break;
        start = end + 1;
    }
    return true;
}

inline std::wstring NewGuidText()
{
    GUID g = { 0 };
    if (FAILED(CoCreateGuid(&g))) return L"0";
    wchar_t t[40] = { 0 };
    swprintf_s(t, 40, L"%08lx%04x%04x%02x%02x%02x%02x%02x%02x%02x%02x", g.Data1, g.Data2, g.Data3,
               g.Data4[0], g.Data4[1], g.Data4[2], g.Data4[3], g.Data4[4], g.Data4[5], g.Data4[6], g.Data4[7]);
    return t;
}

inline std::string ToUtf8(const std::wstring& w)
{
    if (w.empty()) return std::string();
    int n = WideCharToMultiByte(CP_UTF8, 0, w.data(), (int)w.size(), NULL, 0, NULL, NULL);
    std::string s(n > 0 ? n : 0, 0);
    if (n > 0) WideCharToMultiByte(CP_UTF8, 0, w.data(), (int)w.size(), &s[0], n, NULL, NULL);
    return s;
}

inline std::wstring FromUtf8(const std::string& s)
{
    if (s.empty()) return std::wstring();
    int n = MultiByteToWideChar(CP_UTF8, 0, s.data(), (int)s.size(), NULL, 0);
    std::wstring w(n > 0 ? n : 0, 0);
    if (n > 0) MultiByteToWideChar(CP_UTF8, 0, s.data(), (int)s.size(), &w[0], n);
    return w;
}

inline std::string ReadAll(const std::wstring& path, size_t cap)
{
    HANDLE f = CreateFileW(path.c_str(), GENERIC_READ, FILE_SHARE_READ, NULL, OPEN_EXISTING,
                           FILE_ATTRIBUTE_NORMAL | FILE_FLAG_OPEN_REPARSE_POINT, NULL);
    if (f == INVALID_HANDLE_VALUE) return std::string();
    LARGE_INTEGER size = { 0 };
    std::string data;
    if (GetFileSizeEx(f, &size) && size.QuadPart > 0 && (unsigned long long)size.QuadPart <= cap)
    {
        data.assign((size_t)size.QuadPart, 0);
        DWORD got = 0;
        if (!ReadFile(f, &data[0], (DWORD)data.size(), &got, NULL) || got != data.size()) data.clear();
    }
    CloseHandle(f);
    return data;
}

// Writes the file next to its target first, then replaces it in one step.
inline bool WriteAllAtomic(const std::wstring& path, const std::string& data)
{
    std::wstring tmp = path + L".tmp-" + NewGuidText();
    HANDLE f = CreateFileW(tmp.c_str(), GENERIC_WRITE, 0, NULL, CREATE_NEW, FILE_ATTRIBUTE_NORMAL, NULL);
    if (f == INVALID_HANDLE_VALUE) return false;
    DWORD put = 0;
    bool ok = data.empty() || (WriteFile(f, data.data(), (DWORD)data.size(), &put, NULL) && put == data.size());
    ok = FlushFileBuffers(f) && ok;
    CloseHandle(f);
    if (ok) ok = MoveFileExW(tmp.c_str(), path.c_str(), MOVEFILE_REPLACE_EXISTING | MOVEFILE_WRITE_THROUGH) != 0;
    if (!ok) DeleteFileW(tmp.c_str());
    return ok;
}

// "key": "value" from OUR OWN manifest.json (first occurrence; id, version and
// minPowerPdfVersion are plain strings in every store manifest).
inline std::wstring JsonValue(const std::string& json, const char* key)
{
    std::string needle = std::string("\"") + key + "\"";
    size_t k = json.find(needle);
    if (k == std::string::npos) return L"";
    size_t colon = json.find(':', k + needle.size());
    size_t q1 = colon == std::string::npos ? colon : json.find('"', colon + 1);
    size_t q2 = q1 == std::string::npos ? q1 : json.find('"', q1 + 1);
    if (q2 == std::string::npos || q2 - q1 > 200) return L"";
    return FromUtf8(json.substr(q1 + 1, q2 - q1 - 1));
}

// -1, 0, 1 over up to five dotted numbers ("2026.4" < "2026.4.0.0.26530" counts as equal on the given parts).
inline int CompareVersions(const std::wstring& a, const std::wstring& b)
{
    size_t ia = 0, ib = 0;
    for (int seg = 0; seg < 5; ++seg)
    {
        if (ia >= a.size() || ib >= b.size()) return 0;
        unsigned long va = wcstoul(a.c_str() + ia, nullptr, 10), vb = wcstoul(b.c_str() + ib, nullptr, 10);
        if (va != vb) return va < vb ? -1 : 1;
        ia = a.find(L'.', ia); ia = ia == std::wstring::npos ? a.size() : ia + 1;
        ib = b.find(L'.', ib); ib = ib == std::wstring::npos ? b.size() : ib + 1;
    }
    return 0;
}

// The add-on fits the host when it names no minimum or the host is at least that version.
inline bool HostFits(const std::wstring& minHost, const std::wstring& hostVersionLong)
{
    if (minHost.empty() || hostVersionLong.empty()) return true;
    return CompareVersions(hostVersionLong, minHost) >= 0;
}

inline std::wstring Sha256File(const std::wstring& path)
{
    std::wstring result;
    BCRYPT_ALG_HANDLE alg = NULL;
    BCRYPT_HASH_HANDLE hash = NULL;
    if (BCryptOpenAlgorithmProvider(&alg, BCRYPT_SHA256_ALGORITHM, NULL, 0) != 0) return result;
    HANDLE f = INVALID_HANDLE_VALUE;
    do
    {
        if (BCryptCreateHash(alg, &hash, NULL, 0, NULL, 0, 0) != 0) break;
        f = CreateFileW(path.c_str(), GENERIC_READ, FILE_SHARE_READ, NULL, OPEN_EXISTING,
                        FILE_FLAG_SEQUENTIAL_SCAN | FILE_FLAG_OPEN_REPARSE_POINT, NULL);
        if (f == INVALID_HANDLE_VALUE) break;
        std::vector<BYTE> buf(1 << 20);
        DWORD got = 0;
        BOOL ok = TRUE;
        while ((ok = ReadFile(f, buf.data(), (DWORD)buf.size(), &got, NULL)) && got > 0)
            if (BCryptHashData(hash, buf.data(), got, 0) != 0) { ok = FALSE; break; }
        if (!ok) break;
        BYTE digest[32] = { 0 };
        if (BCryptFinishHash(hash, digest, sizeof(digest), 0) != 0) break;
        wchar_t hex[65] = { 0 };
        for (int i = 0; i < 32; ++i) swprintf_s(hex + i * 2, 3, L"%02x", digest[i]);
        result = hex;
    } while (false);
    if (f != INVALID_HANDLE_VALUE) CloseHandle(f);
    if (hash) BCryptDestroyHash(hash);
    if (alg) BCryptCloseAlgorithmProvider(alg, 0);
    return result;
}

inline bool MakeDirs(const std::wstring& dir)
{
    if (dir.empty()) return false;
    if (IsDir(dir)) return !IsReparse(dir);
    size_t cut = dir.find_last_of(L'\\');
    if (cut != std::wstring::npos && cut > 2 && !MakeDirs(dir.substr(0, cut))) return false;
    return CreateDirectoryW(dir.c_str(), NULL) || GetLastError() == ERROR_ALREADY_EXISTS;
}

// Deletes a folder tree. Reparse points are removed as links, never followed.
inline void DeleteTree(const std::wstring& dir)
{
    if (!Exists(dir)) return;
    if (IsReparse(dir)) { RemoveDirectoryW(dir.c_str()); DeleteFileW(dir.c_str()); return; }
    WIN32_FIND_DATAW fd;
    HANDLE h = FindFirstFileW((dir + L"\\*").c_str(), &fd);
    if (h != INVALID_HANDLE_VALUE)
    {
        do
        {
            std::wstring n = fd.cFileName;
            if (n == L"." || n == L"..") continue;
            std::wstring p = dir + L"\\" + n;
            if (fd.dwFileAttributes & FILE_ATTRIBUTE_REPARSE_POINT) { RemoveDirectoryW(p.c_str()); DeleteFileW(p.c_str()); }
            else if (fd.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) DeleteTree(p);
            else { SetFileAttributesW(p.c_str(), FILE_ATTRIBUTE_NORMAL); DeleteFileW(p.c_str()); }
        } while (FindNextFileW(h, &fd));
        FindClose(h);
    }
    RemoveDirectoryW(dir.c_str());
}

// Every file below base\relDir (relative names, "relDir\..."). False on a reparse point
// (never followed), on too many files or bytes.
inline bool ListTree(const std::wstring& base, const std::wstring& relDir, std::vector<FileRec>& out, unsigned long long& bytes)
{
    std::wstring dir = base + L"\\" + relDir;
    if (IsReparse(dir)) return false;
    WIN32_FIND_DATAW fd;
    HANDLE h = FindFirstFileW((dir + L"\\*").c_str(), &fd);
    if (h == INVALID_HANDLE_VALUE) return true;
    bool ok = true;
    do
    {
        std::wstring n = fd.cFileName;
        if (n == L"." || n == L"..") continue;
        if (fd.dwFileAttributes & FILE_ATTRIBUTE_REPARSE_POINT) { ok = false; break; }
        std::wstring rel = relDir + L"\\" + n;
        if (fd.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) { if (!ListTree(base, rel, out, bytes)) { ok = false; break; } continue; }
        FileRec r;
        r.rel = rel;
        r.size = ((unsigned long long)fd.nFileSizeHigh << 32) | fd.nFileSizeLow;
        r.mtime = ((unsigned long long)fd.ftLastWriteTime.dwHighDateTime << 32) | fd.ftLastWriteTime.dwLowDateTime;
        bytes += r.size;
        out.push_back(r);
        if (out.size() > kMaxFilesPerAddon || bytes > kMaxBytesPerAddon) { ok = false; break; }
    } while (FindNextFileW(h, &fd));
    FindClose(h);
    return ok;
}

inline FileRec StatFile(const std::wstring& base, const std::wstring& rel)
{
    FileRec r;
    r.rel = rel;
    WIN32_FILE_ATTRIBUTE_DATA a;
    if (GetFileAttributesExW((base + L"\\" + rel).c_str(), GetFileExInfoStandard, &a))
    {
        r.size = ((unsigned long long)a.nFileSizeHigh << 32) | a.nFileSizeLow;
        r.mtime = ((unsigned long long)a.ftLastWriteTime.dwHighDateTime << 32) | a.ftLastWriteTime.dwLowDateTime;
    }
    return r;
}

inline bool CopyOne(const std::wstring& src, const std::wstring& dst)
{
    size_t cut = dst.find_last_of(L'\\');
    if (cut == std::wstring::npos || !MakeDirs(dst.substr(0, cut))) return false;
    return CopyFileExW(src.c_str(), dst.c_str(), NULL, NULL, NULL, COPY_FILE_COPY_SYMLINK) != 0;
}

// Puts a file into a Power PDF folder. A file that Power PDF has loaded cannot be overwritten or
// deleted, but it can be renamed: it goes aside as <file>.old-<guid> (swept by SweepOld).
inline bool PlaceFile(const std::wstring& src, const std::wstring& dst)
{
    if (Exists(dst) && !DeleteFileW(dst.c_str()))
    {
        std::wstring aside = dst + L".old-" + NewGuidText();
        if (!MoveFileExW(dst.c_str(), aside.c_str(), 0)) return false;
    }
    return CopyOne(src, dst);
}

inline void SweepOld(const std::wstring& dir, const std::wstring& prefix)
{
    WIN32_FIND_DATAW fd;
    HANDLE h = FindFirstFileW((dir + L"\\" + prefix + L".old-*").c_str(), &fd);
    if (h == INVALID_HANDLE_VALUE) return;
    do
    {
        if (!(fd.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY)) DeleteFileW((dir + L"\\" + fd.cFileName).c_str());
    } while (FindNextFileW(h, &fd));
    FindClose(h);
}

// ---------------------------------------------------------------------------
// state.tsv: one record per line, fields separated by TAB (never part of a Windows file name)
//   host <TAB> root <TAB> versionLong
//   addon <TAB> name <TAB> id <TAB> version <TAB> minPowerPdfVersion <TAB> 0|1 (suspended) <TAB> 0|1 (pending) <TAB> title
//   (an add-on without file lines is inventory only: nothing to copy back, the client installs it again)
//   file <TAB> name <TAB> rel <TAB> size <TAB> mtime <TAB> sha256
// ---------------------------------------------------------------------------

inline bool CleanField(const std::wstring& v)
{
    for (wchar_t c : v) if (c == L'\t' || c == L'\r' || c == L'\n') return false;
    return true;
}

inline std::string FormatState(const State& s)
{
    std::wstring t = L"# Add-on Store update guard, state of the backup\n";
    t += L"host\t" + s.root + L"\t" + s.versionLong + L"\n";
    for (const Addon& a : s.addons)
    {
        t += L"addon\t" + a.name + L"\t" + a.id + L"\t" + a.version + L"\t" + a.minHost + L"\t" + (a.suspended ? L"1" : L"0") + L"\t" + (a.pending ? L"1" : L"0") + L"\t" + a.title + L"\n";
        for (const FileRec& f : a.files)
            t += L"file\t" + a.name + L"\t" + f.rel + L"\t" + std::to_wstring(f.size) + L"\t" + std::to_wstring(f.mtime) + L"\t" + f.sha + L"\n";
    }
    return ToUtf8(t);
}

inline std::vector<std::wstring> SplitTabs(const std::wstring& line)
{
    std::vector<std::wstring> f;
    size_t start = 0;
    for (;;)
    {
        size_t tab = line.find(L'\t', start);
        f.push_back(line.substr(start, tab == std::wstring::npos ? std::wstring::npos : tab - start));
        if (tab == std::wstring::npos) break;
        start = tab + 1;
    }
    return f;
}

// False when the text is not a complete state (then the backup counts as empty).
inline bool ParseState(const std::string& utf8, State& s)
{
    s = State();
    std::wstring text = FromUtf8(utf8);
    bool host = false;
    size_t pos = 0;
    while (pos < text.size())
    {
        size_t nl = text.find(L'\n', pos);
        std::wstring line = text.substr(pos, nl == std::wstring::npos ? std::wstring::npos : nl - pos);
        pos = nl == std::wstring::npos ? text.size() : nl + 1;
        if (!line.empty() && line.back() == L'\r') line.pop_back();
        if (line.empty() || line[0] == L'#') continue;
        std::vector<std::wstring> f = SplitTabs(line);
        if (f[0] == L"host" && f.size() == 3) { s.root = f[1]; s.versionLong = f[2]; host = true; }
        else if (f[0] == L"addon" && f.size() >= 6 && f.size() <= 8)
        {
            if (!SafeName(f[1])) return false;
            Addon a;
            a.name = f[1]; a.id = f[2]; a.version = f[3]; a.minHost = f[4]; a.suspended = f[5] == L"1";
            a.pending = f.size() >= 7 && f[6] == L"1";
            if (f.size() == 8 && f[7].size() <= 200) a.title = f[7];
            s.addons.push_back(a);
        }
        else if (f[0] == L"file" && f.size() == 6)
        {
            if (s.addons.empty() || s.addons.back().name != f[1] || !SafeRel(f[2]) || f[5].size() != 64) return false;
            FileRec r;
            r.rel = f[2];
            r.size = _wcstoui64(f[3].c_str(), nullptr, 10);
            r.mtime = _wcstoui64(f[4].c_str(), nullptr, 10);
            r.sha = f[5];
            s.addons.back().files.push_back(r);
        }
        else return false;
    }
    return host;
}

inline bool LoadState(const std::wstring& backup, State& s)
{
    std::string data = ReadAll(backup + L"\\state.tsv", 16u << 20);
    return !data.empty() && ParseState(data, s);
}

// ---------------------------------------------------------------------------
// what is installed in a Plug-Ins folder
// ---------------------------------------------------------------------------

// Every add-on with a store manifest (Plug-Ins\<name>\manifest.json and its .zxt, active or
// out of service); never the store itself. File lists without hashes.
inline std::vector<Addon> ScanInstalled(const std::wstring& plugins, const Log& log)
{
    std::vector<Addon> out;
    WIN32_FIND_DATAW fd;
    HANDLE h = FindFirstFileW((plugins + L"\\*").c_str(), &fd);
    if (h == INVALID_HANDLE_VALUE) return out;
    do
    {
        std::wstring n = fd.cFileName;
        if (!(fd.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) || n[0] == L'.' || !SafeName(n) || _wcsicmp(n.c_str(), L"PluginStore") == 0) continue;
        if (fd.dwFileAttributes & FILE_ATTRIBUTE_REPARSE_POINT) { log(L"skipped " + n + L": its folder is a link"); continue; }
        std::string json = ReadAll(plugins + L"\\" + n + L"\\manifest.json", 1u << 20);
        if (json.empty()) continue;
        Addon a;
        a.name = n;
        a.id = JsonValue(json, "id");
        a.version = JsonValue(json, "version");
        a.minHost = JsonValue(json, "minPowerPdfVersion");
        if (a.id.empty() || !CleanField(a.id) || !CleanField(a.version) || !CleanField(a.minHost)) continue;
        size_t nameAt = json.find("\"name\"");
        size_t brace = nameAt == std::string::npos ? nameAt : json.find_first_not_of(" \t\r\n:", nameAt + 6);
        if (brace != std::string::npos && json[brace] == '{')                    // "name": {"en": "..."}
            a.title = JsonValue(json.substr(brace, json.find('}', brace) - brace), "en");
        if (!CleanField(a.title)) a.title.clear();
        std::wstring zxt = n + L".zxt";
        if (!Exists(plugins + L"\\" + zxt)) { zxt += L".suspended"; a.suspended = true; }
        if (!Exists(plugins + L"\\" + zxt) || IsDir(plugins + L"\\" + zxt) || IsReparse(plugins + L"\\" + zxt))
        {
            log(L"skipped " + n + L": no " + n + L".zxt");
            continue;
        }
        unsigned long long bytes = 0;
        a.files.push_back(StatFile(plugins, zxt));
        bytes += a.files.back().size;
        if (!ListTree(plugins, n, a.files, bytes)) { log(L"skipped " + n + L": link inside, or more than the limit"); continue; }
        out.push_back(a);
    } while (FindNextFileW(h, &fd));
    FindClose(h);
    return out;
}

inline bool SameFiles(const Addon& now, const Addon& before)
{
    if (now.files.size() != before.files.size() || now.version != before.version || now.suspended != before.suspended) return false;
    for (size_t i = 0; i < now.files.size(); ++i)
    {
        const FileRec& a = now.files[i];
        const FileRec& b = before.files[i];
        if (_wcsicmp(a.rel.c_str(), b.rel.c_str()) != 0 || a.size != b.size || a.mtime != b.mtime) return false;
    }
    return true;
}

inline const Addon* Find(const std::vector<Addon>& list, const std::wstring& name)
{
    for (const Addon& a : list) if (_wcsicmp(a.name.c_str(), name.c_str()) == 0) return &a;
    return nullptr;
}

inline bool Listed(const std::vector<std::wstring>& names, const std::wstring& name)
{
    for (const std::wstring& n : names) if (_wcsicmp(n.c_str(), name.c_str()) == 0) return true;
    return false;
}

// Something of the add-on is still in Plug-Ins under its own name (.zxt, .zxt.suspended or its
// folder). The store's own removal leaves nothing under that name (a loaded .zxt becomes
// <name>.zxt.old-<guid>), so a trace means damage, not a removal.
inline bool HasTrace(const std::wstring& plugins, const std::wstring& name)
{
    return Exists(plugins + L"\\" + name + L".zxt") || Exists(plugins + L"\\" + name + L".zxt.suspended") || Exists(plugins + L"\\" + name);
}

// Removes the files a failed restore copied, then the folders it left empty (never anything else).
inline void UndoCopies(const std::wstring& plugins, const std::vector<std::wstring>& copied)
{
    for (const std::wstring& rel : copied)
    {
        DeleteFileW((plugins + L"\\" + rel).c_str());
        std::wstring dir = rel;
        for (size_t cut = dir.find_last_of(L'\\'); cut != std::wstring::npos; cut = dir.find_last_of(L'\\'))
        {
            dir.resize(cut);
            RemoveDirectoryW((plugins + L"\\" + dir).c_str());   // fails while not empty, as intended
        }
    }
}

// Every file of the add-on's copy in the backup still has its recorded size and hash.
inline bool BackupIntact(const std::wstring& backup, const Addon& a)
{
    std::wstring base = backup + L"\\addons\\" + a.name;
    if (IsReparse(base)) return false;
    for (const FileRec& f : a.files)
    {
        std::wstring p = base + L"\\" + f.rel;
        if (!SafeRel(f.rel) || IsReparse(p) || StatFile(base, f.rel).size != f.size) return false;
        if (_wcsicmp(Sha256File(p).c_str(), f.sha.c_str()) != 0) return false;
    }
    return true;
}

// ---------------------------------------------------------------------------
// Snapshot: the backup mirrors the Plug-Ins folder. An add-on whose files have not changed
// keeps its copy; a changed one is copied into a fresh folder and swapped in. A copy is dropped
// only when the add-on is gone completely (removed in the store). It is kept when the add-on
// is still partly there (damaged), and kept as pending when the last restore could not put it
// back (notRestored) or it was pending already; pending ends when the add-on is installed again.
// The caller restores first when the host changed. copies = false (policy UpgradeGuardPackages = 0):
// inventory only, every copy is removed and the add-ons are listed without files.
// ---------------------------------------------------------------------------

inline bool Snapshot(const std::wstring& plugins, const std::wstring& backup, const std::wstring& root,
                     const std::wstring& versionLong, const Log& log,
                     const std::vector<std::wstring>& notRestored = std::vector<std::wstring>(), bool copies = true)
{
    if (!MakeDirs(backup + L"\\addons")) { log(L"backup folder not usable"); return false; }
    State before;
    LoadState(backup, before);
    State now;
    now.root = TrimSlash(root);
    now.versionLong = versionLong;
    for (Addon a : ScanInstalled(plugins, log))
    {
        const Addon* old = Find(before.addons, a.name);
        if (!copies)
        {
            a.files.clear();
            now.addons.push_back(a);
            continue;
        }
        if (old && SameFiles(a, *old) && Exists(backup + L"\\addons\\" + a.name))
        {
            for (size_t i = 0; i < a.files.size(); ++i) a.files[i].sha = old->files[i].sha;
            now.addons.push_back(a);
            continue;
        }
        std::wstring fresh = backup + L"\\addons\\.new-" + a.name + L"-" + NewGuidText();
        bool ok = true;
        for (FileRec& f : a.files)
        {
            std::wstring dst = fresh + L"\\" + f.rel;
            if (!CopyOne(plugins + L"\\" + f.rel, dst)) { ok = false; break; }
            f.sha = Sha256File(dst);
            if (f.sha.size() != 64) { ok = false; break; }
        }
        std::wstring target = backup + L"\\addons\\" + a.name;
        if (ok)
        {
            DeleteTree(target);
            ok = MoveFileExW(fresh.c_str(), target.c_str(), 0) != 0;
        }
        if (!ok)
        {
            DeleteTree(fresh);
            log(L"backup of " + a.name + L" failed");
            if (old) now.addons.push_back(*old);   // keep the older copy rather than none
            continue;
        }
        log(L"backed up " + a.name + L" " + a.version);
        now.addons.push_back(a);
    }
    // add-ons of the backup that are not (completely) installed
    for (const Addon& old : before.addons)
    {
        if (Find(now.addons, old.name) || (!old.files.empty() && !Exists(backup + L"\\addons\\" + old.name))) continue;
        bool waiting = old.pending || Listed(notRestored, old.name);
        bool trace = HasTrace(plugins, old.name);
        if (!waiting && !trace) continue;            // removed: dropped below
        Addon keep = old;
        keep.pending = waiting;
        if (!copies) keep.files.clear();
        now.addons.push_back(keep);
        log(L"kept backup of " + old.name + L" " + old.version + (waiting ? L" (not restored yet)" : L" (incomplete in Plug-Ins)"));
    }
    // copies of add-ons that are no longer installed, and leftovers of an interrupted run
    WIN32_FIND_DATAW fd;
    HANDLE h = FindFirstFileW((backup + L"\\addons\\*").c_str(), &fd);
    if (h != INVALID_HANDLE_VALUE)
    {
        do
        {
            std::wstring n = fd.cFileName;
            if (n == L"." || n == L"..") continue;
            if (!copies || !Find(now.addons, n)) { DeleteTree(backup + L"\\addons\\" + n); if (n[0] != L'.') log(L"dropped backup of " + n); }
        } while (FindNextFileW(h, &fd));
        FindClose(h);
    }
    if (!WriteAllAtomic(backup + L"\\state.tsv", FormatState(now))) { log(L"state.tsv not written"); return false; }
    return true;
}

// ---------------------------------------------------------------------------
// Restore into a (new) Plug-Ins folder. Never overwrites. An add-on whose files are all there is
// left alone. One that is partly there is completed only when every file that is there is the
// backed-up one (same SHA-256) and its .zxt is in the backed-up form (active / out of service);
// else it is left alone and reported "incomplete". An inventory-only entry (no files) is reported
// "reinstall". Report lines "restored|repaired|reinstall|newer-host|damaged|incomplete|failed <TAB>
// name <TAB> version <TAB> id <TAB> title" (read by the client, store/restorenotice.h). notRestored
// names every add-on that is still missing something afterwards, so the next snapshot keeps it.
// ---------------------------------------------------------------------------

struct RestoreResult
{
    int restored = 0, skipped = 0, failed = 0;
    std::vector<std::wstring> report, notRestored;
};

inline RestoreResult Restore(const std::wstring& backup, const State& state, const std::wstring& plugins,
                             const std::wstring& hostVersionLong, const Log& log)
{
    RestoreResult r;
    for (const Addon& a : state.addons)
    {
        auto line = [&](const wchar_t* kind) { return std::wstring(kind) + L"\t" + a.name + L"\t" + a.version + L"\t" + a.id + L"\t" + a.title; };
        auto fail = [&](const wchar_t* kind, const std::wstring& why) {
            log(L"not restored " + a.name + L" " + a.version + L": " + why);
            r.report.push_back(line(kind));
            r.notRestored.push_back(a.name);
            ++r.failed;
        };
        if (a.files.empty())                       // inventory only: the client installs it again from the store
        {
            if (Exists(plugins + L"\\" + a.name + L"\\manifest.json") &&
                (Exists(plugins + L"\\" + a.name + L".zxt") || Exists(plugins + L"\\" + a.name + L".zxt.suspended")))
            { ++r.skipped; continue; }
            fail(L"reinstall", L"inventory only, to be installed again from the store");
            continue;
        }
        std::vector<const FileRec*> missing, there;
        for (const FileRec& f : a.files)
            (Exists(plugins + L"\\" + f.rel) ? there : missing).push_back(&f);
        if (missing.empty()) { ++r.skipped; continue; }
        // the other form of the .zxt (out of service instead of active, or the reverse) counts as a change
        std::wstring otherZxt = plugins + L"\\" + a.name + (a.suspended ? L".zxt" : L".zxt.suspended");
        bool partly = !there.empty() || Exists(otherZxt);
        if (partly)
        {
            bool same = !Exists(otherZxt);
            for (const FileRec* f : there)
                same = same && !IsReparse(plugins + L"\\" + f->rel) && _wcsicmp(Sha256File(plugins + L"\\" + f->rel).c_str(), f->sha.c_str()) == 0;
            if (!same) { fail(L"incomplete", L"partly in Plug-Ins and not the backed-up version"); continue; }
        }
        if (!HostFits(a.minHost, hostVersionLong)) { fail(L"newer-host", L"needs Power PDF " + a.minHost); continue; }
        if (!BackupIntact(backup, a)) { fail(L"damaged", L"the copy in the backup was changed"); continue; }
        bool ok = true;
        std::vector<std::wstring> copied;
        std::wstring base = backup + L"\\addons\\" + a.name;
        for (const FileRec* f : missing)
        {
            if (!CopyOne(base + L"\\" + f->rel, plugins + L"\\" + f->rel)) { ok = false; break; }
            copied.push_back(f->rel);
        }
        if (!ok)
        {
            UndoCopies(plugins, copied);
            fail(L"failed", L"copy failed");
            continue;
        }
        if (partly)
        {
            log(L"repaired " + a.name + L" " + a.version + L" (" + std::to_wstring(copied.size()) + L" file(s) were missing)");
            r.report.push_back(line(L"repaired"));
        }
        else
        {
            log(L"restored " + a.name + L" " + a.version + (a.suspended ? L" (out of service)" : L""));
            r.report.push_back(line(L"restored"));
        }
        ++r.restored;
    }
    return r;
}

// ---------------------------------------------------------------------------
// The client: master copy (<exe>\Client\PluginStore.zxt + PluginStore\) -> Plug-Ins
// ---------------------------------------------------------------------------

inline bool DeployClient(const std::wstring& master, const std::wstring& plugins, const Log& log)
{
    std::vector<FileRec> files;
    unsigned long long bytes = 0;
    if (!Exists(master + L"\\PluginStore.zxt") || IsReparse(master + L"\\PluginStore.zxt")) { log(L"master copy has no PluginStore.zxt"); return false; }
    files.push_back(StatFile(master, L"PluginStore.zxt"));
    if (!ListTree(master, L"PluginStore", files, bytes)) { log(L"master copy not usable"); return false; }
    if (IsReparse(plugins + L"\\PluginStore")) { log(L"Plug-Ins\\PluginStore is a link, not deployed"); return false; }
    SweepOld(plugins, L"PluginStore.zxt");
    for (const FileRec& f : files)
        if (!PlaceFile(master + L"\\" + f.rel, plugins + L"\\" + f.rel)) { log(L"could not place " + f.rel); return false; }
    log(L"client deployed (" + std::to_wstring(files.size()) + L" files)");
    return true;
}

inline void RemoveClient(const std::wstring& plugins, const Log& log)
{
    std::wstring zxt = plugins + L"\\PluginStore.zxt";
    if (Exists(zxt) && !DeleteFileW(zxt.c_str()))
    {
        std::wstring aside = zxt + L".old-" + NewGuidText();
        if (MoveFileExW(zxt.c_str(), aside.c_str(), 0)) MoveFileExW(aside.c_str(), NULL, MOVEFILE_DELAY_UNTIL_REBOOT);
    }
    SweepOld(plugins, L"PluginStore.zxt");
    DeleteTree(plugins + L"\\PluginStore");
    log(L"client removed from " + plugins);
}

} // namespace psguard
