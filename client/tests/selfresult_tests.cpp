// selfresult_tests.cpp - C2.6.3: the reason why the last self-update did not arrive (store/selfresult.h).
#include "../store/selfresult.h"
#include <cstdio>

static int g_fail = 0, g_run = 0;
#define CHECK(c) do { ++g_run; if (!(c)) { ++g_fail; std::printf("FAIL line %d: %s\n", __LINE__, #c); } } while (0)

int main()
{
    using psself::Reason;
    using psself::Classify;
    CHECK(Classify(L"1223") == Reason::Uac);        // elevation cancelled (Start-Process -Verb RunAs)
    CHECK(Classify(L"1602") == Reason::Uac);        // cancelled in the setup's own progress window
    CHECK(Classify(L" 1223\r\n") == Reason::Uac);   // blanks around do not count
    CHECK(Classify(L"1618") == Reason::Busy);
    CHECK(Classify(L"1625") == Reason::Policy);
    CHECK(Classify(L"1643") == Reason::Policy);
    CHECK(Classify(L"1260") == Reason::Policy);
    CHECK(Classify(L"0") == Reason::Stale);         // setup said yes, old client still runs
    CHECK(Classify(L"3010") == Reason::Stale);
    CHECK(Classify(L"") == Reason::NoResult);       // helper gave up or was stopped
    CHECK(Classify(L"   ") == Reason::NoResult);
    CHECK(Classify(L"1603") == Reason::Code);       // launch condition or setup error
    CHECK(Classify(L"9") == Reason::Code);          // package changed after the download
    CHECK(Classify(L"x") == Reason::Code);          // unknown exception in the helper
    CHECK(Classify(L"12230") == Reason::Code);      // no prefix matches

    CHECK(psself::SafeCode(L"1603") == L"1603");
    CHECK(psself::SafeCode(L" 1603 ") == L"1603");
    CHECK(psself::SafeCode(L"-2147023673") == L"-2147023673");
    CHECK(psself::SafeCode(L"16-03") == L"?");
    CHECK(psself::SafeCode(L"<b>") == L"?");
    CHECK(psself::SafeCode(L"") == L"?");
    CHECK(psself::SafeCode(L"1234567890123") == L"?");   // more than 12 characters

    CHECK(psself::SafeVersion(L"2.6.2") == L"2.6.2");
    CHECK(psself::SafeVersion(L"2.6.2-beta") == L"");
    CHECK(psself::SafeVersion(L"") == L"");
    CHECK(psself::SafeVersion(L"1.2.3.4.5.6.7.8.9.10.11.12") == L"");

    CHECK(psself::NoticeKey(L"2.6.2", L"1223") == L"2.6.2|1223");
    CHECK(psself::NoticeKey(L"2.6.2", L"") == L"2.6.2|?");
    CHECK(psself::NoticeKey(L"2.6.3", L"1223") != psself::NoticeKey(L"2.6.2", L"1223"));   // a new attempt is told again

    // stand-in for PSCompareVersions: numeric parts left to right
    auto cmp = [](const std::wstring& a, const std::wstring& b) {
        size_t i = 0, j = 0;
        while (i < a.size() || j < b.size())
        {
            unsigned long x = 0, y = 0;
            while (i < a.size() && a[i] != L'.') x = x * 10 + (a[i++] - L'0');
            while (j < b.size() && b[j] != L'.') y = y * 10 + (b[j++] - L'0');
            if (x != y) return x < y ? -1 : 1;
            ++i; ++j;
        }
        return 0;
    };
    CHECK(psself::HostTooOld(L"2025.3.5", L"2025.3.7", cmp));
    CHECK(psself::HostTooOld(L"2025.3.6", L"2025.3.7", cmp));
    CHECK(!psself::HostTooOld(L"2025.3.7", L"2025.3.7", cmp));
    CHECK(!psself::HostTooOld(L"2025.3.10", L"2025.3.7", cmp));
    CHECK(!psself::HostTooOld(L"2026.4.0", L"2025.3.7", cmp));
    CHECK(!psself::HostTooOld(L"2025.3.0.72", L"2025.3.7", cmp));   // exe file version: no fix pack, never blocks
    CHECK(!psself::HostTooOld(L"", L"2025.3.7", cmp));
    CHECK(!psself::HostTooOld(L"2025.3.5", L"", cmp));
    CHECK(!psself::HostTooOld(L"2025.3.x", L"2025.3.7", cmp));
    CHECK(psself::HostTooOld(L"2025.3.8", L"2026.4", cmp));         // a higher minimum counts

    std::printf("selfresult_tests: %d checks, %d failed\n", g_run, g_fail);
    return g_fail ? 1 : 0;
}
