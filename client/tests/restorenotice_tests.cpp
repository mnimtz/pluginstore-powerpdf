// restorenotice_tests.cpp - C2.6.0: the client's reading of the guard's restore report (store\restorecore.h).
// The report lines are the ones guard\guardcore.h writes (guard_tests.cpp checks that side).

#include "../store/restorecore.h"
#include <cstdio>

static int g_fail = 0, g_checks = 0;
#define CHECK(c) do { ++g_checks; if (!(c)) { ++g_fail; std::printf("FAIL line %d: %s\n", __LINE__, #c); } } while (0)

int main()
{
    using namespace psrestore;

    // a full report as the guard writes it (LF), with every kind
    std::wstring text =
        L"# Add-on Store update guard, restore after a Power PDF change\n"
        L"from\tC:\\Program Files\\Tungsten\\Power PDF Old\t2026.3.1\n"
        L"to\tC:\\Program Files\\Tungsten\\Power PDF\t2026.4.0\n"
        L"restored\tSmartCompare\t2.3.2\tcom.tungsten.smartcompare\tSmart Compare\n"
        L"repaired\tFrankyFrank\t0.10.1\tcom.tungsten.frankyfrank\tPower PDF Coach\n"
        L"reinstall\tMailMerge\t2.1.3\tcom.tungsten.mailmerge\tMail Merge\n"
        L"newer-host\tFutureTool\t1.0.0\tcom.test.futuretool\tTest\n"
        L"damaged\tBroken\t1.0.0\tcom.test.broken\t\n"
        L"incomplete\tHalf\t1.0.0\tcom.test.half\tHalf Tool\n"
        L"failed\tCopyFail\t1.0.0\tcom.test.copyfail\tCopy Fail\n"
        L"weird\tUnknown\t1.0.0\tcom.test.unknown\tUnknown kind\n";
    Report r;
    CHECK(Parse(text, r));
    CHECK(r.fromVersion == L"2026.3.1" && r.toVersion == L"2026.4.0");
    CHECK(r.toRoot == L"C:\\Program Files\\Tungsten\\Power PDF");
    CHECK(r.back.size() == 2 && r.back[0].name == L"SmartCompare" && r.back[1].kind == L"repaired");
    CHECK(r.reinstall.size() == 1 && r.reinstall[0].id == L"com.tungsten.mailmerge" && r.reinstall[0].version == L"2.1.3");
    CHECK(r.failed.size() == 4);                                // newer-host, damaged, incomplete, failed; "weird" skipped
    CHECK(r.failed[1].Display() == L"Broken");                  // no title: the folder name
    CHECK(r.back[1].Display() == L"Power PDF Coach");

    // CRLF and a UTF-8 BOM taken off by the caller: same result
    std::wstring crlf;
    for (wchar_t c : text) { if (c == L'\n') crlf += L'\r'; crlf += c; }
    Report r2;
    CHECK(Parse(crlf, r2) && r2.back.size() == 2 && r2.reinstall.size() == 1 && r2.toVersion == L"2026.4.0");

    // the host check: "to" root + \bin is the client's bin folder (case, trailing slash)
    CHECK(ForThisHost(r, L"c:\\program files\\tungsten\\power pdf\\BIN\\"));
    CHECK(!ForThisHost(r, L"C:\\Program Files\\Tungsten\\Power PDF Old\\bin"));
    CHECK(!ForThisHost(r, L""));

    // no "to" line: no report
    Report r3;
    CHECK(!Parse(L"restored\tA\t1.0\tcom.a.b\tA\n", r3));
    CHECK(!Parse(L"", r3));

    // outside input: bad names skipped, bad ids dropped, titles cleaned and shortened
    std::wstring bad =
        L"to\tC:\\PP\t1\n"
        L"restored\t..\\evil\t1.0\tcom.a.b\tEvil\n"            // path in the name: skipped
        L"restored\t.hidden\t1.0\tcom.a.b\tHidden\n"           // leading dot: skipped
        L"reinstall\tGood\t1.0\tCOM.UPPER.ID\tGood\n"          // id not in the store form: kept without id
        L"reinstall\tLong\t1.0\tcom.a.long\t" + std::wstring(200, L'x') + L"\n"
        L"failed\tCtl\t1.0\tcom.a.ctl\tA\x0001" L"B\x202e" L"C\n"
        L"restored\tShort\n";                                   // too few fields: skipped
    Report r4;
    CHECK(Parse(bad, r4));
    CHECK(r4.back.empty());
    CHECK(r4.reinstall.size() == 2 && r4.reinstall[0].id.empty() && r4.reinstall[0].name == L"Good");
    CHECK(r4.reinstall[1].title.size() == kMaxTitle && r4.reinstall[1].title.substr(kMaxTitle - 3) == L"...");
    CHECK(r4.failed.size() == 1 && r4.failed[0].title == L"ABC");
    CHECK(!SafeName(std::wstring(65, L'a')) && SafeName(L"Smart_Compare-2.x"));
    CHECK(SafeId(L"com.tungsten.smart-compare") && !SafeId(L"comtungsten") && !SafeId(L"com.a.") && !SafeId(L"com.a b"));

    // too big: refused as a whole
    Report r5;
    CHECK(!Parse(L"to\tC:\\PP\t1\n" + std::wstring(kMaxReportBytes, L'#'), r5));

    // what is installed now needs no word: only reinstall and failed are filtered, "back" stays
    Report r6 = r;
    DropInstalled(r6, [](const std::wstring& n) { return n == L"MailMerge" || n == L"Half" || n == L"SmartCompare"; });
    CHECK(r6.reinstall.empty());
    CHECK(r6.failed.size() == 3);
    CHECK(r6.back.size() == 2);
    CHECK(!r6.Empty());
    Report r7;
    r7.toRoot = L"C:\\PP";
    CHECK(r7.Empty());

    // the list in the message: at most max lines, then "..."
    CHECK(List(r.back) == L"\n- Smart Compare\n- Power PDF Coach");
    CHECK(List(r.failed, 2) == L"\n- Test\n- Broken\n- ...");
    CHECK(List({}) == L"");

    std::printf("%d checks, %d failed\n", g_checks, g_fail);
    return g_fail == 0 ? 0 : 1;
}
