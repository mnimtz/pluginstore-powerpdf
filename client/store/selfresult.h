// selfresult.h - why the last self-update of the store client did not arrive (C2.6.3).
//
// Before C2.6.3 a self-update that went wrong looked like one that worked: Power PDF closed, started
// again, and the old client offered the same update at once (a colleague with client 2.4.0 tried
// again and again). Now the client writes the target version to HKCU (SelfUpdateTarget) before the
// helper starts, the helper writes the result of the elevated step (SelfUpdateResult): the exit code
// of msiexec or of the elevation (1223 = the Windows confirmation was cancelled). At the next start
// the client compares the target with its own version and, when it is still older, tells the user
// once why, and shows the reason with the offered update.
//
// Header only, no Windows or MFC: tests/selfresult_tests.cpp.

#pragma once
#include <string>

namespace psself {

enum class Reason
{
    Uac,        // elevation cancelled or not possible (1223, 1602 = cancelled in the setup)
    Busy,       // another installation was running (1618)
    Policy,     // a Windows policy forbids it (1625, 1643, 1260)
    Stale,      // the setup reported success but this Power PDF still runs the old client
    NoResult,   // no result: Power PDF was not closed in time or the helper was stopped
    Code,       // any other exit code (1603 launch condition or setup error, 4/8/9 of our own step)
};

// "1223", "1603", "" ... -> the reason. Leading and trailing blanks do not count.
inline Reason Classify(const std::wstring& raw)
{
    size_t a = raw.find_first_not_of(L" \t\r\n"), b = raw.find_last_not_of(L" \t\r\n");
    std::wstring code = a == std::wstring::npos ? std::wstring() : raw.substr(a, b - a + 1);
    if (code.empty()) return Reason::NoResult;
    if (code == L"1223" || code == L"1602") return Reason::Uac;
    if (code == L"1618") return Reason::Busy;
    if (code == L"1625" || code == L"1643" || code == L"1260") return Reason::Policy;
    if (code == L"0" || code == L"3010") return Reason::Stale;
    return Reason::Code;
}

// Only a short, plain code goes into a message: digits, a minus sign, at most 12 characters.
inline std::wstring SafeCode(const std::wstring& raw)
{
    std::wstring out;
    for (wchar_t c : raw)
    {
        if ((c >= L'0' && c <= L'9') || (c == L'-' && out.empty())) out += c;
        else if (c == L' ' || c == L'\t' || c == L'\r' || c == L'\n') continue;
        else return L"?";
        if (out.size() > 12) return L"?";
    }
    return out.empty() ? L"?" : out;
}

// A version text as the catalog gives it ("2.6.2"): digits and dots, at most 23 characters, else empty.
inline std::wstring SafeVersion(const std::wstring& v)
{
    if (v.empty() || v.size() > 23) return L"";
    for (wchar_t c : v) if (!((c >= L'0' && c <= L'9') || c == L'.')) return L"";
    return v;
}

// Only the hotfix form "2025.3.8" (from the registry) says which fix pack runs; the exe file version
// "2025.3.0.72" is the same for every 2025.3 fix pack and so never counts as too old (same rule as the
// server, S2.8.14 ClientOffer). compare = PSCompareVersions or a stand-in in the tests.
template <class Compare>
inline bool HostTooOld(const std::wstring& host, const std::wstring& minHost, Compare compare)
{
    if (host.empty() || minHost.empty() || host.size() > 23) return false;
    int dots = 0;
    for (wchar_t c : host)
    {
        if (c == L'.') { if (++dots > 2) return false; }
        else if (c < L'0' || c > L'9') return false;
    }
    return dots == 2 && compare(host, minHost) < 0;
}

// The key of one failed attempt, for "told once": target and result.
inline std::wstring NoticeKey(const std::wstring& target, const std::wstring& result)
{
    return SafeVersion(target) + L"|" + SafeCode(result);
}

} // namespace psself
