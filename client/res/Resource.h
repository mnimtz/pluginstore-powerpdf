// Resource.h — Plugin-Store client for Tungsten Power PDF.
//
// Ranges:
//   100..199   strings (ribbon, dialog, options)
//   250..259   bitmaps
//   1460..1470 options page controls
//   300..399   more strings (C0.6.0 on)
//   1500..1519 store dialog controls
//
// Every IDS_ must exist in ALL language blocks of PluginStore.rc; English is
// the runtime fallback.

#pragma once

// ---- pack-wide ----
#define IDS_PS_TITLE            100     // options category: "Plugin-Store"
#define IDS_PS_TAB_TITLE        101     // shared ribbon tab, IDENTICAL to the Feature Pack title (fresh-install reset only)
#define IDS_PS_TAB_STORE        102     // the store's own ribbon tab (C1.1.0)

// ---- ribbon ----
#define IDS_PS_GROUP            110
#define IDS_PS_BTN_OPEN         111
#define IDS_PS_TIP_OPEN         112

// ---- store dialog ----
#define IDS_PSD_TITLE           120
#define IDS_PSD_C_NAME          121
#define IDS_PSD_C_AVAIL         122
#define IDS_PSD_C_INSTALLED     123
#define IDS_PSD_C_STATUS        124
#define IDS_PSD_C_SIZE          125
#define IDS_PSD_BTN_INSTALL     126
#define IDS_PSD_BTN_REFRESH     127
#define IDS_PSD_BTN_CLOSE       128
#define IDS_PSD_ST_NOTINST      129
#define IDS_PSD_ST_INSTALLED    130
#define IDS_PSD_ST_UPDATE       131
#define IDS_PSD_MSG_FAIL        132
#define IDS_PSD_MSG_INSTOK      133
#define IDS_PSD_MSG_INSTFAIL    134
#define IDS_PSD_CONFIRM         135
#define IDS_PSD_ADMIN_NOTE      136
#define IDS_PSD_MSG_HASH        137
#define IDS_PSD_EMPTY           138
#define IDS_PSD_BETA_TAG        139
#define IDS_PSD_BTN_UNINSTALL   140
#define IDS_PSD_CONFIRM_UNINST  141
#define IDS_PSD_MSG_UNINSTOK    142
#define IDS_PSD_SELF_UPDATE     143
#define IDS_PSD_BTN_SELFUPD     144
#define IDS_PSD_ASK_SELFUPD     145
#define IDS_PSD_AUTHOR          146
#define IDS_PSD_ASK_RESTART     147
#define IDS_PSD_ASK_RESTART_UN  148
#define IDS_PSD_C_AUTHOR        149
#define IDS_PSD_DISCLAIMER      159
#define IDS_PSD_DISCLAIMER_FULL 160
#define IDS_PSD_BTN_DISCLAIMER  161
#define IDS_PSD_C_CONTACT       158

// ---- options page ----
#define IDS_PSO_PAGE            150
#define IDS_PSO_GRP             151
#define IDS_PSO_URL_LBL         152
#define IDS_PSO_BETA            153
#define IDS_PSO_VERSIONLBL      154
#define IDS_PSO_HINT            155
#define IDS_PSO_VERBOSE         156
#define IDS_PSO_GRP_DIAG        157
#define IDS_PSO_URL_HTTPS       162
#define IDS_PSD_LINK_NOTFOUND   163
#define IDS_PSW_SEARCH          164
#define IDS_PSW_ALL             165
#define IDS_PSW_NONE            166
#define IDS_PSW_VERSION         167
#define IDS_PSW_WHATSNEW        168
#define IDS_PSW_UPDATE          169
#define IDS_PSW_REMOVE          170
#define IDS_PSW_CANCEL          171
#define IDS_PSW_LATER           172
#define IDS_PSW_RESTARTNOW      173
#define IDS_PSW_INSTALLING      174
#define IDS_PSW_REMOVING        175
#define IDS_PSW_BETA            176
#define IDS_PSD_RESTART_FAIL    177
#define IDS_PSD_POLICY_INSTALL  178
#define IDS_PSW_RATINGS         179
#define IDS_PSW_YOUR_RATING     180
#define IDS_PSW_RATE_HINT       181
#define IDS_PSW_RATED           182
#define IDS_PSW_RATE_FAIL       183
#define IDS_PSW_REPORT          184
#define IDS_PSW_REPORT_PROBLEM  185
#define IDS_PSW_REPORT_COMMENT  186
#define IDS_PSW_REPORT_TEXT     187
#define IDS_PSW_REPORT_EMAIL    188
#define IDS_PSW_REPORT_LOG      189
#define IDS_PSW_REPORT_PRIVACY  190
#define IDS_PSW_SEND            191
#define IDS_PSW_REPORT_SENT     192
#define IDS_PSW_REPORT_FAIL     193
#define IDS_PSW_SCREENSHOTS     194
#define IDS_PSW_CLOSE           195
// C0.6.0: 100..199 is full, more strings from 300 on
#define IDS_PS_TIP_UPDATES      300
#define IDS_PSW_FOR             301
#define IDS_PSW_NEED_HINT       302
#define IDS_PSW_NEED_HITS       303
#define IDS_PSW_NEED_NONE       304
#define IDS_PSW_NEED_ALL        305
#define IDS_PSO_CODE_LBL        306
#define IDS_PSO_CODE_BAD        307
#define IDS_PSD_MSG_SIG         308
#define IDS_PSW_CODE_BTN        309
#define IDS_PSW_CODE_INTRO      310
#define IDS_PSW_CODE_APPLY      311
#define IDS_PSW_CODE_REMOVE     312
#define IDS_PSW_CODE_VALID      313
#define IDS_PSW_CODE_VALID_NONE 314
#define IDS_PSW_CODE_INVALID    315
#define IDS_PSW_CODE_LOCKED     316
#define IDS_PSW_CODE_REMOVED    317
#define IDS_PSW_CODE_ACTIVE     318
#define IDS_PSW_NEEDS_HOST      319
#define IDS_PS_HOST_TOO_OLD     320
#define IDS_PS_HOST_EDITION     321
#define IDS_PSW_MIGRATE_TEXT    322
#define IDS_PSW_MIGRATE_BTN     323
#define IDS_PSW_MIGRATE_DONE    324
#define IDS_PS_BLOCKED_ASK      325
#define IDS_PS_BLOCKED_FAILED   326
#define IDS_PS_BLOCKED_REMOVED  327
#define IDS_PSW_BLOCKED_BANNER  328
#define IDS_PSW_BLOCKED_BTN     329
#define IDS_PSW_ATTACH          330
#define IDS_PSW_ATTACH_HINT     331
#define IDS_PSW_ATTACH_REFUSED  332
#define IDS_PSW_REPORT_STORE    333
#define IDS_PSW_NEWS_TITLE      334
#define IDS_PSW_NEWS_OK         335
#define IDS_PSW_NO_UI           336
#define IDS_PSW_CODE_LIST       337
#define IDS_PSW_CODE_ADD        338
#define IDS_PSW_CODE_FULL       339
#define IDS_PSW_CODE_DUP        340
#define IDS_PSW_CODE_NONE       341
#define IDS_PSW_CODE_ASK        342
#define IDS_PSW_CODE_ASK_ADDONS 343
#define IDS_PSW_CODE_REMOVED_ADDONS 344
#define IDS_PSW_CODE_KEPT       345
#define IDS_PSW_ORPHAN          346
#define IDS_PSW_ORPHAN_PILL     347
#define IDS_PSW_SEATS           348
#define IDS_PSD_MSG_SEATS       349
#define IDS_PSW_SEC_INSTALLED   350
#define IDS_PSW_SEC_UPDATES     351
#define IDS_PSW_SEC_MORE        352
#define IDS_PSO_CODE_INFO       353
#define IDS_PSO_PPUPD           354
#define IDS_PSW_PP_UPDATE       355
#define IDS_PSW_PP_NEWS         356
#define IDS_PSW_PP_HIDE         357
#define IDS_PSW_PP_INSTALL_HINT 358
#define IDS_PSO_NOTICE          359
#define IDS_PS_BTN_UPDATES      360
#define IDS_PS_TIP_UPDATES_HELP 361
#define IDS_PS_NOTICE_TEXT      362
#define IDS_PSW_UPD_TITLE       363
#define IDS_PSW_UPD_ALL         364
#define IDS_PSW_UPD_NONE        365
#define IDS_PSW_UPD_STORE       366
#define IDS_PSW_UPD_FROMTO      367
#define IDS_PS_BTN_UPD_SHORT    368
#define IDS_PS_TIP_UPD_NONE     369
#define IDS_PS_TIP_UPD_SOME     370
#define IDS_PSW_CONNECTS        371
#define IDS_PSW_CONN_PROVIDER   372
#define IDS_PSW_CONN_NOTE       374
#define IDS_PSW_CONN_DATA       375
#define IDS_PSW_HELP            376   // C2.0.3: the manual (store window, classic dialog, Options)
#define IDS_PSW_HELP_MISSING    377
#define IDS_PSH_TITLE           378
#define IDS_PSH_SEARCH          379
#define IDS_PSH_HITS            380
#define IDS_PSH_NOHITS          381
#define IDS_PSH_EMPTY           382
#define IDS_PSH_CONTENTS        383
#define IDS_PSH_PRINT           384
#define IDS_PSH_LINK            385
#define IDS_PSH_HINT            386
#define IDS_PSH_PREV            387
#define IDS_PSH_NEXT            388
#define IDS_PSH_CLEAR           389
#define IDS_PSH_NOWEBVIEW       390
#define IDS_PSH_TIP             391
#define IDS_PSW_MODE_BETA       392   // C2.2.0
#define IDS_PSW_MODE_MAINT      393
#define IDS_PSW_MODE_TEST       394
#define IDS_PSW_MODE_BETA_TIP   395
#define IDS_PSW_MODE_MAINT_NOTE 396
#define IDS_PSW_MODE_TEST_TIP   397
#define IDS_PSW_MODE_BETA_DISC  398
#define IDS_PS_SUSPEND_ASK      399
#define IDS_PS_RESUME_ASK       400
#define IDS_PS_SUSPEND_FAILED   401
#define IDS_PS_SUSPEND_RESTART  402
#define IDS_PS_SUSPEND_POLICY   403
#define IDS_PSW_SUSP_BANNER     404
#define IDS_PSW_SUSP_OFF_BTN    405
#define IDS_PSW_SUSP_ON_BTN     406
#define IDS_PSW_SUSP_PAUSED     407
#define IDS_PSW_SUSP_DISABLED   408
#define IDS_PSW_SUSP_OFF        409
#define IDS_PSW_SUSP_BACK       410
#define IDS_PSW_CODE_MORE       411
#define IDS_PSW_CODE_OFFER_LINK 412
#define IDS_PSW_CODE_OFFER_DL   413
#define IDS_PSW_CODE_OFFER_HAVE 414
#define IDS_PS_RST_DONE           420
#define IDS_PS_RST_RESTART        421
#define IDS_PS_RST_REINSTALL      422
#define IDS_PS_RST_FAILED         423
#define IDS_PS_RST_ASK_INSTALL    424
#define IDS_PS_RST_ASK_STORE      425
#define IDS_PS_RST_NO_INSTALL     426
#define IDS_PS_RST_RESULT         427
#define IDS_PS_RST_NOT_INSTALLED  428
// C2.6.3: the last self-update did not arrive (store/selfresult.h)
#define IDS_PSW_SF_TEXT           429
#define IDS_PSW_SF_UAC            430
#define IDS_PSW_SF_BUSY           431
#define IDS_PSW_SF_POLICY         432
#define IDS_PSW_SF_STALE          433
#define IDS_PSW_SF_NORESULT       434
#define IDS_PSW_SF_CODE           435
#define IDR_HELP_HTML           262   // C2.1.0: the central help page
#define IDB_HELP                254
#define IDB_HELP16              255
#define IDD_PS_WEB              1480
#define IDR_STORE_HTML          260
#define IDI_PS_STORE            261

// ---- bitmaps ----
#define IDB_STORE               250
#define IDB_STORE16             251
#define IDB_STORE_UPD           252
#define IDB_STORE16_UPD         253

// ---- options page dialog ----
#define IDD_PS_OPTIONS          1460
#define IDC_PSO_GRP             1461
#define IDC_PSO_URL_LBL         1462
#define IDC_PSO_URL             1463
#define IDC_PSO_BETA            1464
#define IDC_PSO_VERSION         1465
#define IDC_PSO_HINT            1466
#define IDC_PSO_GRP_DIAG        1467
#define IDC_PSO_VERBOSE         1468
#define IDC_PSO_CODE_LBL        1469
#define IDC_PSO_CODE            1470
#define IDC_PSO_CODE_INFO       1471
#define IDC_PSO_PPUPD           1472
#define IDC_PSO_NOTICE          1473

// ---- store dialog ----
#define IDD_PS_DIALOG           1500
#define IDC_PS_LIST             1501
#define IDC_PS_DESC             1502
#define IDC_PS_REFRESH          1503
#define IDC_PS_INSTALL          1504
#define IDC_PS_STATUS           1505
#define IDC_PS_ADMIN_NOTE       1506
#define IDC_PS_UNINSTALL        1507
#define IDC_PS_SELFUPDATE       1508
#define IDC_PS_DISCLAIMER       1509
#define IDC_PS_DISCLAIMER_BTN   1510
#define IDC_PS_HELP             1511   // C2.0.3
