// restorenotice.h - C2.6.0: the notice after the update guard restored add-ons (restorecore.h).
//
// Once per user and report: which add-ons the guard put back after a Power PDF upgrade, which could
// not be put back, and, with the policy UpgradeGuardPackages = 0, which have to come from the store
// again. Those it offers to install at once, all with ONE UAC prompt (PSInstallPackages).
// UI thread only, called from the link window (link.cpp).

#pragma once
#include <windows.h>

// A report for this Power PDF that this user has not seen yet (read once and kept until shown).
bool PSRestoreNoticeWaiting();

// Shows the waiting notice over the Power PDF main window and marks it seen. A reinstall runs on a
// worker; its result comes back as message `doneMsg` to `notify` (lParam for PSRestoreNoticeResult).
void PSRestoreNoticeShow(HWND main, HWND notify, UINT doneMsg);

// The result of the reinstall (takes ownership of lp): installed count, the ones that failed, restart offer.
void PSRestoreNoticeResult(HWND main, LPARAM lp);
