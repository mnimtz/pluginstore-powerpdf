// layout_dedup_test.cpp - the store's own ribbon groups once only (C2.6.1, common/layoutpatch.h): profiles that ran
// client 1.9.1 showed the Help tab's "Updates" four times because the user layout held the group four times.
// The first copy stays where it is, every further copy goes, Power PDF's own groups and similar names stay.
// Run: client\tests\run_tests.cmd.

#include "../common/layoutpatch.h"
#include <cstdio>

using namespace fplayout;

static int g_failed = 0, g_checks = 0;
#define CHECK(cond) do { ++g_checks; if (!(cond)) { ++g_failed; std::printf("FAIL %s:%d  %s\n", __FILE__, __LINE__, #cond); } } while (0)

static size_t Count(const std::wstring& t, const std::wstring& x)
{
    size_t n = 0;
    for (size_t p = t.find(x); p != std::wstring::npos; p = t.find(x, p + 1)) ++n;
    return n;
}

int main()
{
    const std::wstring head = L"<GaaihoLayout name=\"Publish\" type=\"ZeonUILayout\"><Frisbee><Top panelcount=\"0\" cursel=\"0\">\r\n";
    const std::wstring tail = L"</Top></Frisbee></GaaihoLayout>\r\n";
    const std::wstring native = L"<PFFGroup name=\"group::help\" GroupType=\"PFFTitleBlock\">\r\n<PFFButton name=\"tool::help\"/>\r\n"
                                L"<PFFButton name=\"tool::about\"/>\r\n</PFFGroup>\r\n";
    const std::wstring upd = L"<PFFGroup name=\"AddonStore::HelpTab\" GroupType=\"PFFTitleBlock\">\r\n"
                             L"<PFFButton name=\"AddonStore::HelpTab::Updates\" IconMode=\"4\"/>\r\n</PFFGroup>\r\n";
    const std::wstring tag = L"<PFFGroup name=\"AddonStore::HelpTab\"";

    // 1. four copies in the Help tab (one of them self-closing): one stays, at the place of the first
    const std::wstring one = head + L"<toolbar name=\"help\" shortKey=\"P\">\r\n" + native + upd + L"</toolbar>\r\n" + tail;
    std::wstring t = head + L"<toolbar name=\"help\" shortKey=\"P\">\r\n" + native + upd + upd +
                     L"<PFFGroup name=\"AddonStore::HelpTab\" GroupType=\"PFFTitleBlock\"/>\r\n" + upd + L"</toolbar>\r\n" + tail;
    CHECK(Count(t, tag) == 4);
    CHECK(EnsureHelpGroup(t));
    CHECK(Count(t, tag) == 1);
    CHECK(Count(t, L"AddonStore::HelpTab::Updates") == 1);
    CHECK(t == one);                                   // byte for byte the layout with one group
    CHECK(Count(t, L"<PFFGroup name=\"group::help\"") == 1 && t.find(L"tool::about") != std::wstring::npos);
    CHECK(!EnsureHelpGroup(t) && t == one);            // second start: nothing to do

    // 2. one copy: nothing changes
    std::wstring u = one;
    CHECK(!RemoveExtraGroups(u, kHelpGroup) && u == one);

    // 3. a copy outside the Help tab (moved by the user) counts as the first one; a similar name stays
    std::wstring v = head + L"<toolbar name=\"home\">\r\n" + upd +
                     L"<PFFGroup name=\"AddonStore::HelpTabExtra\" GroupType=\"PFFTitleBlock\">\r\n</PFFGroup>\r\n"
                     L"</toolbar>\r\n<toolbar name=\"help\">\r\n" + native + upd + L"</toolbar>\r\n" + tail;
    CHECK(RemoveExtraGroups(v, kHelpGroup));
    CHECK(Count(v, tag) == 1 && v.find(tag) < v.find(L"<toolbar name=\"help\""));
    CHECK(v.find(L"AddonStore::HelpTabExtra") != std::wstring::npos);

    // 4. the store tab's group and the central help's group: once each, buttons of the first copy kept
    const std::wstring store = L"<PFFGroup name=\"AddonStore::Store\" GroupType=\"PFFTitleBlock\">\r\n"
                               L"<PFFButton name=\"AddonStore::Store::Open\" IconMode=\"4\"/>\r\n</PFFGroup>\r\n";
    const std::wstring hc = L"<PFFGroup name=\"FeaturePack::AddonStoreHelp\" GroupType=\"PFFTitleBlock\">\r\n"
                            L"<PFFButton name=\"FeaturePack::AddonStoreHelp::Open\" IconMode=\"4\"/>\r\n</PFFGroup>\r\n";
    std::wstring w = head + L"<toolbar name=\"FeaturePack\">\r\n" + hc + hc + hc + L"</toolbar>\r\n<toolbar name=\"AddonStore\" shortKey=\"A\">\r\n" +
                     store + store + L"</toolbar>\r\n" + tail;
    CHECK(RemoveExtraGroups(w, kGroups[0].name));
    CHECK(RemoveExtraGroups(w, kHelpCenterGroup));
    CHECK(Count(w, L"<PFFGroup name=\"AddonStore::Store\"") == 1 && Count(w, L"AddonStore::Store::Open") == 1);
    CHECK(Count(w, L"<PFFGroup name=\"FeaturePack::AddonStoreHelp\"") == 1 && Count(w, L"FeaturePack::AddonStoreHelp::Open") == 1);
    CHECK(w == head + L"<toolbar name=\"FeaturePack\">\r\n" + hc + L"</toolbar>\r\n<toolbar name=\"AddonStore\" shortKey=\"A\">\r\n" + store + L"</toolbar>\r\n" + tail);

    // 5. a broken copy (no end tag) is left alone instead of cutting the file short
    std::wstring x = head + L"<toolbar name=\"help\">\r\n" + upd + L"<PFFGroup name=\"AddonStore::HelpTab\" GroupType=\"PFFTitleBlock\">\r\n" + tail;
    const std::wstring x0 = x;
    CHECK(!RemoveExtraGroups(x, kHelpGroup) && x == x0);

    std::printf("layout_dedup_test: %d checks, %d failed\n", g_checks, g_failed);
    return g_failed ? 1 : 0;
}
