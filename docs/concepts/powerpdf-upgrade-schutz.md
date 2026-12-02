# Konzept: Add-ons überstehen ein Power-PDF-Upgrade

Stand: Dec 2, 2026 · Status: Entscheidungen 1 bis 4 getroffen, nichts gebaut · Bezug: Client 2.4.0

## Ziel

Nach einem Upgrade von Power PDF auf eine neue Hauptversion sind Add-on Store
und alle Add-ons wieder da, ohne dass Anwender oder IT etwas tun müssen.
Einstellungen, Richtlinien und der Zustand "außer Betrieb" bleiben erhalten.
Was sich nicht automatisch wiederherstellen lässt, zeigt der Store beim ersten
Start mit einem Knopf zum Nachholen.

## Anlass (geprüfte Fakten, Dec 2, 2026)

Upgrade von Power PDF Business 2025.3 Update 8 auf 2026.4.0.0.26530 auf einem
ARM64-Rechner mit Store-Client 2.4.0 und neun Add-ons:

- Power PDF installiert sich in einen neuen Ordner
  (`Power PDF 2025` -> `Power PDF 2026`). `HKLM\SOFTWARE\Kofax\PDF\V1`
  (`InstallPath`, `BinPath`, `VersionLong`) zeigt danach auf den neuen Ordner.
- Das Setup **leert den alten Ordner vollständig**, auch Dateien, die einem
  anderen MSI gehören (`PluginStore.zxt`, `AddonStoreLink.exe` aus unserem
  Store-MSI), und alle Add-ons, die der Store installiert hat, samt
  `manifest.json`. Übrig bleiben leere Verzeichnisse.
- In den neuen Ordner übernimmt das Setup nichts.
- Gelöscht sind auch `HKLM\SOFTWARE\Kofax\PDF\Tungsten Power PDF` (darunter
  `PluginStore\Policies`, also die Firmenrichtlinien des Stores) und
  `HKLM\SOFTWARE\Kofax\PDF\FeaturePack`.
- Erhalten bleibt `HKCU\Software\Kofax\PDF\Tungsten Power PDF\<Add-on>`, also
  die Benutzereinstellungen aller Add-ons.
- Windows führt den Store-Client weiter als installiert. Seine Quelle
  (`InstallSource`, ein `.psupdate-...`-Ordner im alten Plug-Ins-Ordner) ist
  weg, der MSI-Cache unter `C:\Windows\Installer` ist noch da.
- Der Link-Handler `addonstore://` zeigt auf die gelöschte `AddonStoreLink.exe`.
- Ein erneuter Start des Store-MSI bietet nur "Reparieren" an, und die
  Reparatur bricht mit Fehler 1603 ab ("Setup stopped"). Erst Deinstallieren
  und danach neu Installieren funktioniert, das MSI landet dann im neuen
  Ordner (`V1\InstallPath`).

**Warum der Bestand nicht hilft:** `oldinstalls.h` (C1.1.4) sucht Add-ons, die
im alten Ordner liegen geblieben sind, und braucht dafür einen laufenden
Client. Beides trifft nicht zu. Der Client kennt installierte Add-ons nur über
`Plug-Ins\<Name>\manifest.json`, eine Liste außerhalb davon gibt es nicht.

**Folge bei Kunden:** Jeder Rechner verliert mit dem Upgrade Store und Add-ons.
Ohne Softwareverteilung merkt der Anwender es erst, wenn eine Funktion fehlt.

## Grundsätze

1. **Was das Upgrade überleben soll, liegt außerhalb des Power-PDF-Ordners.**
2. **Wiederherstellen ohne Netz.** Der Wächter arbeitet nur mit der lokalen
   Sicherung. Alles, was einen Download braucht, übernimmt danach der Client im
   Benutzerkontext (Proxy, Anmeldung und Freigaben wie heute).
3. **Nur geprüfte Pakete.** Eingespielt wird nur, was beim Installieren schon
   gegen den signierten Katalog geprüft wurde und beim Wiederherstellen noch
   denselben SHA-256 hat.
4. **Die Sicherung ist so gut geschützt wie Program Files.** Sonst wird sie zum
   Weg, mit Benutzerrechten Code nach Program Files zu bringen.
5. **Abschaltbar** für Firmen, die selbst neu verteilen.

## Bausteine

### 1. Stammkopie außerhalb von Power PDF

Das Store-MSI installiert seine Dateien künftig nach
`%ProgramFiles%\Tungsten\Add-on Store\`:

| Datei | Zweck |
|---|---|
| `PluginStore.zxt` + Ordner `PluginStore\` | Stammkopie des Clients |
| `AddonStoreLink.exe` | Link-Handler `addonstore://`, Registrierung zeigt hierher |
| `AddonStoreGuard.exe` | Update-Wächter (neu, klein, ohne Netzwerkzugriff) |

Der Wächter kopiert `PluginStore.zxt` und `PluginStore\` in den aktuellen
`<Power PDF>\bin\Plug-Ins\`. Diese Kopie gehört keinem MSI mehr. Das Store-MSI
bleibt dadurch auch nach einem Power-PDF-Upgrade vollständig, und eine
Reparatur oder Deinstallation des Store-MSI funktioniert weiter.

Die Selbstaktualisierung des Clients läuft über das Store-MSI. Sie erneuert
damit die Stammkopie, und der Wächter verteilt sie gleich danach.

Umgesetzt (C2.5.0): Die Client-Dateien liegen in `Add-on Store\Client\`,
`AddonStoreGuard.exe` direkt in `Add-on Store\`. Eine Custom Action
(`--deploy`, als SYSTEM, direkt vor `InstallFinalize`) kopiert den Client in
den aktuellen Plug-Ins-Ordner. Eine geladene Datei wird zur Seite umbenannt
(`.old-<GUID>`) und beim nächsten Lauf weggeräumt.

### 2. Sicherung in Program Files

`%ProgramFiles%\Tungsten\Add-on Store\Backup\` (umgesetzt in C2.5.0):

| Inhalt | Wann geschrieben |
|---|---|
| `state.tsv`: Host (Ordner, `VersionLong`), je Add-on Ordnername, ID, Version, `minPowerPdfVersion`, Zustand (aktiv/außer Betrieb), je Datei relativer Pfad, Größe, Zeit, SHA-256 | jede Installation, Aktualisierung, Entfernung, jedes Außer-Betrieb-Setzen, jede MSI-Installation des Stores |
| `addons\<Ordner>\`: Kopie der installierten Dateien des Add-ons (`.zxt` bzw. `.zxt.suspended` und Unterordner) | wie oben; unveränderte Add-ons werden nicht neu kopiert |
| `restore-report.tsv`: Ergebnis der letzten Wiederherstellung | nach einer Wiederherstellung |
| Registry-Spiegel unter `HKLM\SOFTWARE\Tungsten\Add-on Store\Backup\Registry`: `...\Tungsten Power PDF\PluginStore`, `...\FeaturePack`, Schlüssel `Addon-<Ordner>` je Add-on | wie oben |

- Abweichung vom ersten Entwurf: **Program Files statt ProgramData.** In
  ProgramData dürfen Benutzer Ordner anlegen und könnten den Sicherungsordner
  vor der ersten Installation selbst anlegen. Program Files ist von Haus aus
  nur für Administratoren beschreibbar.
- Abweichung: **Dateikopie statt `.ppak`.** Gesichert werden die installierten
  Dateien selbst. Das deckt Bestand, Auslieferungs- und manuell installierte
  Add-ons ab, braucht kein erneutes Herunterladen (ersetzt Variante A, siehe
  Entscheidung 4) und keine Katalogsignatur im Wächter. Geprüft wird beim
  Wiederherstellen der SHA-256 jeder Datei gegen `state.tsv`.
- Ausgelöst wird die Sicherung nach dem erhöhten Installationsschritt
  (`install.cpp`, `GuardSnapshot`): Der Schritt startet
  `AddonStoreGuard.exe --snapshot`, eine zusätzliche UAC-Abfrage entsteht
  nicht.
- Rechte: Der Wächter setzt auf `Backup\` Besitzer Administratoren und eine
  geschützte ACL (Vollzugriff SYSTEM und Administratoren, Benutzer nur lesen,
  keine Vererbung). Er folgt keinem Junction- bzw. Reparse-Punkt und lehnt
  `state.tsv` mit unsicheren Namen oder Pfaden ab.
- Grenzen je Add-on: 5000 Dateien, 2 GB.

### 3. Update-Wächter

Geplante Aufgabe `Tungsten Add-on Store Guard`, angelegt bei `--deploy`,
läuft als SYSTEM mit `AddonStoreGuard.exe --check`. Auslöser:

- Ereignis im Anwendungsprotokoll, Quelle `MsiInstaller`, ID 1022 (Update
  installiert), 1033 (Produkt installiert) und 1035 (Produkt geändert bzw.
  repariert). Damit läuft die Wiederherstellung **Sekunden nach dem
  Power-PDF-Setup**, bevor ein Anwender Power PDF öffnet. Das war der Grund,
  die Aufgabe in Etappe 1 vorzuziehen: Ein Store, der erst Stunden später
  zurückkommt, bedeutet Anrufe beim Helpdesk.
- Systemstart (30 Sekunden verzögert)
- Anmeldung eines beliebigen Benutzers

`--check` ist im Normalfall nach Millisekunden fertig (Client da, Host
unverändert: nichts kopiert, nichts geschrieben). Der Wächter öffnet keine
Netzwerkverbindung und zeigt keine Oberfläche. Er protokolliert nach
`%ProgramFiles%\Tungsten\Add-on Store\Logs\guard.log` (1 MB, dann rotiert).
Ein benannter Mutex verhindert gleichzeitige Läufe.

## Ablauf eines Wächterlaufs

1. **Zustand lesen:** `V1\InstallPath`, `VersionLong`, `ProductName`,
   `ProcessorArchitecture`. Dazu `state.json`.
2. **Fall bestimmen:**

| Fall | Erkennung | Aktion |
|---|---|---|
| Nichts geändert | Host gleich, `PluginStore.zxt` vorhanden | Ende |
| Upgrade oder Reparatur hat geleert | `PluginStore.zxt` fehlt im aktuellen `bin\Plug-Ins` | Wiederherstellen (Schritt 3) |
| Power PDF entfernt | kein V1-Eintrag oder keine `PowerPDF.exe` | nichts tun, Sicherung behalten |
| Host nicht geeignet | Perpetual-Build, nicht Business, älter als 2025.3.7 | nichts tun, Grund ins Protokoll und in den Bericht |
| Wächter abgeschaltet | Richtlinie `UpgradeGuard = 0` in der Sicherung | Ende |

3. **Wiederherstellen:**
   1. Rechte der Sicherung prüfen (siehe oben), sonst Abbruch.
   2. SHA-256 jeder gesicherten Datei gegen `state.tsv` prüfen (C2.5.0;
      der Entwurf sah eine Katalogsignatur vor, siehe Abschnitt 2).
   3. Client aus der Stammkopie nach `bin\Plug-Ins\` kopieren.
   4. Je Add-on: Passt das gesicherte Paket zum neuen Host
      (`minPowerPdfVersion`, Architektur)? Dann entpacken wie bei einer
      normalen Installation, Zustand "außer Betrieb" wieder anwenden. Sonst
      als "braucht neue Version" vormerken.
   5. HKLM-Schlüssel aus `registry\` einspielen. `Policies` nur, wenn der
      Schlüssel ganz fehlt: Kommt er per Gruppenrichtlinie, setzt sie ihn
      beim nächsten Abgleich ohnehin wieder, und eine Richtlinie, die die IT
      bewusst entfernt hat, soll nicht zurückkommen.
   5a. Teilweise vorhandene Add-ons (z. B. Ordner weg, `.zxt` noch da)
      werden nur ergänzt, wenn jede vorhandene Datei per SHA-256 der
      gesicherten entspricht und die `.zxt` in derselben Form (aktiv bzw.
      außer Betrieb) vorliegt. Sonst bleibt alles stehen, Bericht
      `incomplete`. Gefunden in der Live-Simulation vom Dec 2, 2026.
   5b. Was nicht zurückgespielt werden kann (`newer-host`, `damaged`,
      `incomplete`, `failed`), behält seine Kopie und steht in `state.tsv`
      als ausstehend, bis es wieder installiert ist. Die Kopie eines Add-ons
      verwirft die Sicherung nur, wenn es ganz verschwunden ist (Entfernen im
      Store hinterlässt nichts unter seinem Namen). Vorher verwarf die
      Sicherung nach einer Wiederherstellung jede Kopie, die nicht
      zurückgespielt war.
   6. Neue Sicherung für den neuen Host schreiben und
      `restore-report.tsv` (`restored`, `newer-host`, `damaged`, `failed` je
      Add-on). Vorhandene Dateien überschreibt die Wiederherstellung nie.
4. **Power PDF läuft gerade:** Kopieren ist möglich, weil die Dateien neu
   sind. Geladen werden sie beim nächsten Start. Der Bericht sagt das.

## Erster Start nach der Wiederherstellung

Der Client findet `restore-report.json` und zeigt einen In-Page-Dialog im
Store-Stil (kein Browser-Popup):

> Power PDF wurde auf 2026.4 aktualisiert. Der Add-on Store hat 8 Add-ons
> wiederhergestellt. 1 Add-on braucht eine neue Version.
> [Jetzt aktualisieren] [Später]

- "Jetzt aktualisieren" läuft über den normalen Installationsweg (Download,
  Prüfung, eine UAC-Abfrage für alle vorgemerkten Add-ons).
- Der Client repariert seine Menüband-Einträge wie nach einer Installation
  (`layoutpatch.h`), denn die Vorlage in Program Files ist neu.
- Danach löscht er den Bericht. Dieselbe Information steht im Store unter
  "Installiert" als Hinweiszeile, bis der Anwender sie schließt.

## Einstellungen und Richtlinien

| Ort | Einstellung | Standard |
|---|---|---|
| HKLM-Richtlinie `Store\UpgradeGuard` | 0 = Wächter aus, 1 = an | an |
| HKLM-Richtlinie `Store\UpgradeGuardPackages` | 0 = nur Inventar sichern, Pakete nach dem Upgrade neu laden | 1 (Pakete sichern) |

Da das Upgrade die HKLM-Richtlinien löscht, spiegelt der Client beide Werte
in `state.json`. Der Wächter liest sie dort.

Für Firmen mit Intune oder SCCM: Erkennungsregel des Store-MSI auf
`%ProgramFiles%\Tungsten\Add-on Store\PluginStore.zxt` legen. Wer nach einem
Upgrade selbst neu verteilt, setzt `UpgradeGuard = 0`.

## Deinstallation des Stores

Das Store-MSI entfernt per Custom Action:
- die Kopie von `PluginStore.zxt` und `PluginStore\` im aktuellen Power-PDF-Ordner
- die geplante Aufgabe
- den Ordner `Backup\`

Installierte Add-ons bleiben wie heute unverändert.

## Sicherheit

- **Rechteausweitung:** Der Wächter läuft als SYSTEM und kopiert nach Program
  Files. Er kopiert deshalb nur aus einem Ordner, auf den Benutzer nicht
  schreiben können, prüft das bei jedem Lauf, folgt keinen Reparse-Punkten
  und prüft jedes Paket gegen den signierten Katalog. Ziel ist immer der
  Ordner aus `HKLM\...\V1\InstallPath`, nie ein Pfad aus der Sicherung.
- **Angriffsfläche:** kein Netzwerk, keine Oberfläche, genau ein Argument
  (`--deploy`, `--snapshot`, `--check`, `--remove`), keine Pfade von außen.
  Ohne Administratorrechte endet der Wächter sofort (Code 5). Keine eigene
  Skriptsprache, kein PowerShell im SYSTEM-Kontext.
- **Signatur:** `AddonStoreGuard.exe` wird wie `AddonStoreLink.exe` über Azure
  Trusted Signing signiert. Die geplante Aufgabe zeigt auf den festen Pfad in
  Program Files.
- **Gesperrte Add-ons:** Ein Add-on, das bei der letzten Synchronisierung auf
  der Blockliste stand oder "disabled" war, wird nicht wieder aktiv gesetzt.
  Die Blockliste liegt dafür ebenfalls in der Sicherung.
- Veracode-Vorabcheck und Security-Review vor der ersten Auslieferung.

## Tests

| Test | Erwartung |
|---|---|
| Echtes Upgrade 2025.3 -> 2026.4, x64 und ARM64 | Store und alle Add-ons nach dem ersten Start da, Bericht korrekt |
| Simuliert: `bin\Plug-Ins` leeren, Wächter starten | wie oben |
| Standardbenutzer ohne Admin-Rechte | Wiederherstellung ohne UAC |
| Power PDF läuft während der Wiederherstellung | Dateien da, Hinweis "nach Neustart" |
| Paket in der Sicherung verändert | Add-on nicht eingespielt, Grund im Bericht und Protokoll |
| Benutzer hat Schreibrecht auf `Backup\` oder Junction darin | Wächter bricht ab, nichts kopiert |
| Add-on mit `minPowerPdfVersion` über dem Host | vorgemerkt, nicht eingespielt |
| Add-on außer Betrieb oder auf Blockliste | bleibt aus |
| Richtlinie per GPO, Upgrade, GPO-Abgleich | Wert stimmt, keine Doppelung |
| Perpetual-Build installiert | nichts eingespielt, Grund im Bericht |
| Store-MSI deinstallieren | Kopie, Aufgabe und Sicherung weg |

Gezählt wird, was der Anwender in Power PDF sieht: Store-Knopf, Register der
Add-ons und ihre Funktionen, nicht nur Dateien auf der Platte.

## Etappen

1. **Stammkopie, Sicherung, Wächter (C2.5.0, gebaut):** MSI-Umbau (Ordner
   `Add-on Store`, Link-Handler dorthin), `AddonStoreGuard.exe` mit
   `--deploy`, `--snapshot`, `--check`, `--remove`, geplante Aufgabe,
   Wiederherstellung offline mit Bericht `restore-report.tsv`. Der Bestand
   wird beim Installieren von 2.5.0 sofort gesichert (`--deploy` macht eine
   Sicherung), eine Erst-Sicherung beim ersten Client-Start entfällt.
   40 Prüfungen in `client/tests/guard_tests.cpp`.
2. **Bericht und Richtlinien:** Dialog im Client aus `restore-report.tsv`,
   Hinweis "braucht neue Version" unter "Installiert", Richtlinien
   `UpgradeGuard` und `UpgradeGuardPackages`.
3. **Perpetual-Erkennung** (Entscheidung 5), danach Veracode-Vorabcheck und
   echtes Upgrade auf x64 und ARM64.

**Zeitdruck:** Die neue Client-Version muss auf den Rechnern sein, **bevor**
dort Power PDF 2026.4 installiert wird. Bis dahin gilt für Kunden die
Anleitung "nach dem Upgrade Store-MSI deinstallieren und neu installieren,
dann Add-ons neu installieren".

## Parallel mit dem Power-PDF-Team

- Das Setup sollte im Plug-Ins-Ordner nur eigene Dateien entfernen.
- Besser wäre ein offizieller zusätzlicher Plug-in-Pfad außerhalb von
  Program Files (z. B. `%ProgramData%\Tungsten\Power PDF\Plug-Ins`), den jede
  Version liest. Dann bräuchte der Wächter nur noch die HKLM-Schlüssel.
- Frage: Bleiben HKLM-Schlüssel unter `SOFTWARE\Kofax\PDF\` außer `V1`
  künftig erhalten?

## Entscheidungen (Dec 2, 2026)

Getroffen (Marcus, Empfehlungen übernommen):

1. **Wächter als SYSTEM-Aufgabe.** Die Wiederherstellung läuft ohne
   UAC-Abfrage, auch bei Standardbenutzern. Ein Wächter im Benutzerkontext
   mit UAC-Abfrage wird nicht gebaut.
2. **Pakete werden gesichert**, nicht nur das Inventar. Die Wiederherstellung
   geht offline und auch dann, wenn eine Version nicht mehr angeboten wird.
   Die Richtlinie `UpgradeGuardPackages = 0` schaltet auf "nur Inventar" um.
3. **Gleiche Version wie vorher**, solange sie zum neuen Host passt.
   Aktualisieren bleibt eine bewusste Entscheidung im Store.
4. **Erst-Sicherung nach Variante A:** Beim ersten Start der neuen
   Client-Version lädt der Client die installierten Versionen einmal neu vom
   Server, prüft sie gegen den Katalog und sichert sie. Das geschieht im
   erhöhten Schritt der Selbstaktualisierung, also ohne zusätzliche
   UAC-Abfrage. Versionen, die der Server nicht mehr anbietet, stehen nur im
   Inventar und werden nach einem Upgrade als "braucht neue Version"
   vorgemerkt.
   **Ersetzt in C2.5.0:** Der Wächter kopiert die installierten Dateien
   selbst. Das MSI von 2.5.0 sichert den Bestand gleich bei der Installation,
   ohne Download und auch für Versionen, die der Server nicht mehr anbietet.

Noch offen:

5. **Perpetual-Build erkennen:** Welcher Registry-Wert unterscheidet SaaS und
   Perpetual in 2026.4 (`LicensingType` = 9 bei SaaS?) Klären mit dem
   Power-PDF-Team oder einer Perpetual-Testinstallation. Bis dahin erkennt
   der Wächter nur "Business" und die Mindestversion.
