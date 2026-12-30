# CLAUDE.md

Guidance for working in this repository. Keep it in sync with the code: update it whenever architecture, interfaces or conventions change.

## What ThixClip is

A clipboard history for **Windows, macOS and Linux** (desktop app, tray / menu bar). **MatCloud** (the cloud of all Thix apps, the sibling
repository `../MatCloud`, Docker, port **4950**) keeps the history the same on every device and in the browser. ThixClip's web
side – the history in the browser, the sync API of the devices, its tables – lives HERE (`src/ThixClip.Web`) and is MatCloud's
module through the adapter `src/ThixClip.CloudModule`; MatCloud takes both as packages by version and holds no code of ThixClip
(MatDesign `docs/PRODUCT-MODULES.md`; see "The web side" below). The desktop app records text, links
and images (with OCR), opens with a global shortcut (default `Ctrl+Shift+V` on Windows, `Ctrl+Option+V` on macOS, `Ctrl+Alt+V` on Linux, it takes
precedence over other apps) and pastes the chosen entry into the app that was in front. **It must open instantly and be
fully usable with the keyboard** (owner's requirement): the main window is built once and only shown/hidden, search
filters in memory on every key. UI in **German and English** (MatDesign docs/LANGUAGES.md): the system decides, the setting
Sprache/Language (Einstellungen › Allgemein) overrides it at the next start; code, comments and identifiers English. The mockup of the main
window is `docs/mockups/hauptfenster.png`.
The sign-in at MatCloud starts with `https://matcloud.info` (`SyncService.DefaultServerUrl`) while no cloud was used yet; the address used before stays, also after signing out.

Stack: **.NET 10**, C#. Desktop: **Avalonia 11.3** with **MatDesktop** (the desktop toolkit of the sister project MatDesign:
Fluent in the colours of the tokens, title bar, menu, tray, setup window), SQLite (Microsoft.Data.Sqlite), SkiaSharp.
The cloud speaks the copied contract of MatCloud (`src/ThixClip.Contract/MatCloud/`). The desktop app follows MatDesign's
rules DESK, TRAY and SETUP (MatDesign docs/DESKTOP.md).

## Build / run / test

- `dotnet build ThixClip.slnx` – expected: 0 warnings, 0 errors. On Windows the desktop projects target
  `net10.0-windows10.0.19041.0` (Windows OCR), elsewhere `net10.0` (`DesktopTargetFramework` in `Directory.Build.props`).
- `dotnet test tests/ThixClip.Tests` – business layer, sync against `FakeCloud` (in memory), image codec, hotkeys, setup
  (test locations only), and the **UI rendered headless** with Avalonia + Skia (`UiTests`: keyboard flows; with
  `THIXCLIP_SCREENSHOTS=<folder>` screenshots of every page in light and dark – look at them). Tests never touch the real
  history, settings, clipboard, Keychain, registry values or LaunchAgents (`TestData`).
  `FakeCloud` is MatCloud with the clip module in memory: password and browser sign-in (`ApproveLink` / `DenyLink` /
  `ExpireLink` play the person in the browser, `LeaveHandoff` plays MatLauncher; the hand-overs live in the test folder), `/api/v1/clip/settings`, changes, a real long poll, push, images.
  `THIXCLIP_CLOUD_URL` / `_USER` / `_PASSWORD` enable `CloudEndToEndTests` (two devices against a real MatCloud, e.g. the local
  stack, an account with a password).
- **UI tests** (`[AvaloniaFact]`) run on the UI thread, so the app goes on only when the test lets it: through `Settle`, `WaitUntil` and `RunFor` of
  `UiLoop` (`using static ThixClip.Tests.UiLoop;`), never through a pump of their own. `Dispatcher.RunJobs` looks at the timers only after a job it ran:
  in a window at rest no `DispatcherTimer` fired. `TestData` begins and ends every test: it waits until the app of the UI test before is gone, and closes
  the windows a test left (`UiTestApp`; `UiTestAppTests` holds both). Every step that runs tests has `timeout-minutes` and `--blame-hang-timeout`
  (`WorkflowTests`): a test that hangs is named and ends the job.
- **The cloud is MatCloud** (`../MatCloud`, its own tests and docs). Run it locally – always rebuilt and redeployed –
  with `../MatCloud/scripts/redeploy.ps1` (http://localhost:4950).
- **The MatCloud contract** (`src/ThixClip.Contract/MatCloud/`: `CloudContract`, `CloudApps`, the sign-in DTOs, `MatCloudClient`,
  `Clip/ClipContract`, `Clip/ClearRange`; namespaces `MatCloud.Contract` and `MatCloud.Contract.Clip`) is a COPY: never edit it
  here. Change it in MatCloud (`src/MatCloud.Contract`) and copy it again with `node ../MatCloud/tools/contract-copy.js src/ThixClip.Contract`;
  the copy writes `matcloud.version` (version, SHA-256 of every file) and `UiTests.The_copy_of_the_MatCloud_contract_is_unchanged`
  holds the files to it. What the contract lacks is worked around here and raised in MatCloud, not patched into the copy.
- Run the desktop app with sample data: `THIXCLIP_DATA_DIR=<folder>` (own instance, never meets the installed one).
  Windows screenshots of the real window need a real screen; a disconnected RDP session has a 640x480 display and
  rejects `SendInput` – use the headless UI tests there.
- Icons: `cd tools && npm install && node render-icons.js` renders `branding/*.svg` (Playwright's headless shell) into
  `branding/png` and `src/ThixClip/Assets`. The line icons of the app are MatDesktop's
  (every symbol of MatDesign's sprite, `<mat:MatIcon Icon="copy"/>`); an icon the sprite lacks is added to MatDesign first.
- **MatDesktop** (`src/ThixClip/MatDesktop/`, compiled into the app) is a COPY from MatDesign: never edit it here. Change it in
  MatDesign and copy it again there with `node tools/matdesktop-copy.js <path>/ThixClip/src/ThixClip`; the copy writes
  `matdesktop.version` (the hash of every file) and `UiTests.The_copy_of_MatDesktop_is_unchanged` holds the files to it. Its
  README (MatDesign `src/MatDesktop/README.md`) lists the resource keys and control themes. The copy is MatDesktop 0.6.8.
  The menu of the program on macOS is MatDesktop's (`MatAppMenu.Install` in `App.Initialize`; no `UseMatAppMenu()`: the program's own
  `MacOSPlatformOptions` – no Dock icon – set `DisableDefaultApplicationMenuItems`, which the menu reads): "Über ThixClip" opens the main window on About,
  "Einstellungen …" (⌘,) on the settings, "ThixClip beenden" (⌘Q) ends it like the tray's "Beenden".
- The Windows publish (win-x64) is a **trimmed** single file (`TrimMode=partial`: only trimmable libraries shrink, our own
  assemblies stay whole; about 38 MB). No `dynamic`, no built-in COM: COM goes through `[GeneratedComInterface]`
  (`Platform/Windows/ShellLink`). `ThixClip.exe --self-test <report>` checks the published program (JSON, SQLite, Skia,
  token store, OCR, COM, every window) in a temporary data folder; CI runs it after every Windows publish.
- **Snapshots:** `dotnet run --project src/ThixClip -- --snapshot docs/images [--language en]` (or `ThixClip.exe --snapshot <folder>`; German without `--language`) draws
  the windows headless (Avalonia.Headless + Skia, fonts of the machine) into PNGs, light and dark, 1x, natural size:
  `setup-{welcome,options,progress,finish,update,uninstall}`, `main-{history,settings,cloud,cloud-code,about,folded,paused}`,
  `dialog-{pause,clear-history,viewer}`, `toast` (`-light`/`-dark`) and `tray-icon-{windows,macos}[-paused]` (64 px). Temporary data folder with `SampleHistory`, pinned
  `AppClock` (12.11.2026 14:32), `AppInfo.Pin` (1.0.0, release, ANNA-PC), clipboard/tokens/policies/autostart in memory; no
  tray, hotkey, network or update check (the code of `main-cloud-code` is a fixed one). Same output every run; MatDesign shows them and the README uses them. `UiTests` runs
  it in-process. A new window or page: add it to `Snapshot.cs` (and `FileNames`), look at the pictures. Pictures for the
  README or MatDesign come from here only: the screenshots of the UI tests show the real computer name and today's date.
- **Texts: German and English.** Every text a person reads is a pair, German first: `T("Speichern", "Save")` / `F("{0} Einträge", "{0} entries", n)` in
  `src/ThixClip` (global static using of `MatDesktop.MatLanguage`), the same in `src/ThixClip.Core` (`CoreLanguage`), `{mat:T Speichern, Save}` in AXAML.
  `App.ApplyLanguage` (in `App.Initialize`, from `AppSettings.Language`; `App.LanguageForTests` first) sets the cultures of the process; `Program.Main`
  starts with `MatRestart.WaitForPrevious`; the row `MatLanguageRow` in Einstellungen › Allgemein saves the setting and offers the restart. Data stays as it
  is: the entries of the history (what a person copied, `SampleHistory` too), the contract copy (its `ClearRanges.Text` is German: `ClearHistoryDialog`
  shows a pair of its own), log lines, the problem reports (crash-/hang-*.txt), the stored shortcut (`Ctrl+Shift+V`; the parser still reads Strg/Umschalt,
  the display follows the language). Dates a person reads follow the culture (`Ui.FormatTime`: German unchanged). The web side (`src/ThixClip.Web`) is
  not part of this. Never change the German text of a pair without the tests (they read German: `GermanTexts` pins the words and the de-DE formats;
  `THIXCLIP_TEST_SYSTEM_CULTURE=en-US` plays an English CI runner – run the tests once with it before a push); `LanguageTests` opens the history,
  every tab of the settings, About, the dialogs and the setup in English and fails for a German word. The self test runs in German.
- `scripts/package-macos.sh` builds `ThixClip.app` (Info.plist WITHOUT `LSUIElement` – the Dock follows "Anwendung ins Tray
  minimieren", TrayBehavior –, icns, ad-hoc signature), the update zip and the dmg.
- **Linux** (x86-64): `scripts/package-linux.sh` builds `ThixClip-linux-x64.tar.gz` with its `install.sh` (no root,
  `~/.local/opt/ThixClip`; the app's own values in `scripts/linux-app.conf`), `scripts/smoke-linux.sh` installs and starts it on
  an empty desktop in the CI job `linux`. In an X11 session `LinuxDesk` does the global shortcut, the clipboard and the
  direct paste. Under Wayland the desktop keeps the shortcut (`LinuxShortcut`, the portal GlobalShortcuts; `AppSettings.DesktopShortcut` = its id, the keys
  the person chose there, whether they refused; it asks once per id, a new id only after a change in the settings; without the portal the settings name the
  path to give a shortcut in the desktop, `HotkeyService.CanChoose`), the clipboard goes through its interface for clipboard managers (`LinuxClipboard`:
  Plasma, Sway, Hyprland, COSMIC – there X11 shows a copy only to the program in front; GNOME has no such interface and passes every copy on to X11), and a
  direct paste is not possible: the entry is copied. `LinuxClipboardTests` run against a Sway without a screen (CI step "Clipboard under Wayland").
  The three scripts and `LinuxApp.cs`, `LinuxDesk.cs`, `LinuxShortcut.cs`, `LinuxClipboard.cs` are COPIES from MatLauncher (`tools/linux`; package,
  places and limits: its docs/LINUX.md): never edit them here, change them there and run `node tools/linux/copy.mjs ../ThixClip`.

## The web side (MatCloud's module)

MatDesign `docs/PRODUCT-MODULES.md` (sections 1a and 7): a product without a Mat web app keeps its web side in its own repository; MatCloud
is only its host. Four layers, each rule a test (`tests/ThixClip.Web.Tests/LayerTests`):

- **Contract** – `src/ThixClip.Contract` (the copy above, assembly `MatCloud.Contract`): the one copy for the desktop app and the web side.
  ThixClip.Web and the adapter compile against it with `PrivateAssets="all"`; inside MatCloud the host's own `MatCloud.Contract.dll`
  supplies the same types (AssemblyVersion 0.0.0.0 here, so any host version satisfies it; the contract only grows).
- **Product** – `src/ThixClip.Web` (Razor class library, package `ThixClip.Web`): `Data/` (`ClipDb`, its own DbContext: tables
  `ClipEntry`, `ClipImage`, `ClipAccount`, sequence `ClipRevision` in the schema **`clip`**, history `clip."__EFMigrationsHistory"`;
  `UserId` is the host's account id, no foreign key), `Business/` (static classes taking `ClipDb` and `ClipActor`: `ClipService`,
  `ClipSyncService`, `ClipSettingsService`, `ClipData` (usage, erasure, housekeeping), `Revisions` (advisory lock per account, sequence,
  in-memory signals of the long poll), `ImageTools` (SkiaSharp)), `Api/` (the device routes `/api/v1/clip/...` on a group the host
  guards, `/live/clip/...` behind the host's browser sign-in; JSON always `CloudContract.Json`, read by the library itself), `Pages/`
  (`/Clip`, `/Clip/Edit`, `/Clip/Settings`, the menu partial `_ClipMenu`, drawn with **MatUi's Razor helpers** – the package `MatUi`
  (`MatUiVersion`, MatDesign docs/RAZOR.md): `<mat-field>`, `<mat-buttons>`, `_MatToolbar`, `_MatPager`, `_MatEmpty`, `_MatFormSummary`, `UiHtml`,
  `UiDates`, `UiPageModel` (base of `ClipPageModel`); no copy of them here (`LayerTests`), only `Presentation/ClipText` (sizes, the menu's active entry);
  every Razor file in `Pages/Clip` – its `_ViewStart`/`_ViewImports` too, `Pages/_ViewStart.cshtml` is every
  library's path – except `Pages/Shared/_ClipMenu`, which the host's layout renders by name), `wwwroot/` (`clip.css` and `clip-image.js` – linked by
  the host from `ClipWeb.Stylesheets`/`Scripts` together with `matui-razor.css` –, `clip-live.js` on the history page
  under `_content/ThixClip.Web/`).
  The seam is `Hosting/IClipHost` (who acts: `Person(http)`, `Device(http)`; the host's `Layout`); `Hosting/ClipWeb` gives a host the
  facts (app id, home, icon, menu, body limit), `AddClipWeb<THost>(connection)` and `MapClipEndpoints(deviceGroup, routes)`. It knows
  nothing of MatCloud but the contract; the business layer and the data never see `HttpContext`.
- **Adapter** – `src/ThixClip.CloudModule` (package `ThixClip.CloudModule`): `ClipModule : ICloudModule` of MatCloud's module SDK
  (`MatCloud.Modules`, package from GitHub Packages, `MatCloudModulesVersion`) and `ClipCloudHost : IClipHost` (MatCloud's `Actor`
  becomes a `ClipActor` at the edge). Only the SDK and the product – not even `MatCloud.Contract` (MatCloud's `CloudModules.Install`
  refuses any other assembly of MatCloud). Tests: `tests/ThixClip.CloudModule.Tests` (translation, facts, services, references).
  Restoring the SDK locally needs `NUGET_AUTH_TOKEN` with `read:packages`.
- **Host** – MatCloud takes both packages by `ThixClipModuleVersion` and runs `ClipDb`'s migrations after its own.
- **Migrations**: `dotnet ef migrations add <Name> --project src/ThixClip.Web --output-dir Data/Migrations`. The first one, `Initial`,
  TAKES OVER the tables MatCloud kept in `public` until module 1.0 (`ALTER … SET SCHEMA clip`, its foreign keys to MatCloud's accounts
  dropped; no row copied) and creates them otherwise; `MigrationTests` holds both ways to what EF Core creates.
- **Tests**: `dotnet test tests/ThixClip.Web.Tests` with `THIXCLIP_TEST_DB=<PostgreSQL connection that may CREATE DATABASE>` (never Docker
  Desktop on pc-terminal: a throwaway container on ve-docker-2); without it the database tests are skipped. The test host
  (`TestHost`) plays a host: a device guard, a browser sign-in, `_TestLayout`.
- **Release**: `.github/workflows/module.yml` tests, packs and – once the adapter builds – publishes both packages with
  `ThixClipModuleVersion` and tags `ThixClip.Module/v<version>`; a change without a new version fails it.

## Map

```
src/ThixClip.Web          the web side (MatCloud's module), see "The web side"
src/ThixClip.CloudModule  the adapter to MatCloud.Modules, see "The web side"
src/ThixClip.Contract     the copy of MatCloud's contract (assembly MatCloud.Contract), for the desktop app and the web side
src/ThixClip.Core     (no UI) models, business layer (static classes), infrastructure, native code
  (ThixClip.Contract) MatCloud/: COPY of MatCloud's contract (never edited here, see Build / run / test): CloudContract (sign-in routes, protocol
                      header X-MatCloud-Protocol, JSON options), CloudApps ("clip"), DeviceLogin/DeviceLink* DTOs, AccountInfo, ApiError,
                      WaitResult, MatCloudClient + CloudException, CloudHandoff (the sign-in MatLauncher leaves for ThixClip), Sync.cs (the general sync, unused by ThixClip),
                      Clip/ClipContract (routes /api/v1/clip/...: Settings, Changes, Wait, Push, Image, Thumbnail; ClipDto, ClipChangeSet,
                      ClipPush*, ClipSettings, limits, retention choices), Clip/ClearRange (the ranges of "Verlauf löschen", the same in the browser)
  Models/             ClipEntry (immutable record; OcrState, SyncState), AppSettings (+ CloudSettings; MinimizeToTray = "Anwendung ins
                      Tray minimieren", on by default), ClipQuery, Hotkey, BusinessException,
                      InstallerConfig (+ InstallerSwitch, InstallerFileType, InstallChoices, SetupAction, SetupRequest)
  Business/           ClipService (the history in memory + HistoryStore: capture, dedupe by content hash, query/search incl. OCR,
                      favourite/pin/delete, ClearHistory(ClearRange) by last copy time, BrowserLink / ReadImageToView for the viewer (AppPaths.OpenDirectory: files of old versions, emptied at start), retention, the sync hooks), ClipboardMonitor (polls the change counter, 250 ms),
                      OcrService (queue), HotkeyService (parse/format/display/validate, registration), SettingsService,
                      SyncService (sign-in in the browser: ConnectInBrowserAsync -> code via onCode, page via openAddress, wait for the
                      confirmation; or ConnectAsync with user name and password; or ConnectFromLauncherAsync at start: the sign-in
                      MatLauncher left when it installed ThixClip (CloudHandoff, used once, kept while the cloud does not answer; a toast says so); after either GET clip settings = the account's retention;
                      PushRetentionAsync = PUT clip settings; disconnect; the loop: push -> upload images -> pull -> download images -> long poll),
                      AccessPolicy (LockConfiguration, DisableCloud, DisableUpdates), AutostartService (HKCU Run / LaunchAgent),
                      RecordingService (pause: 15/30 min, 1 h stored with its end, until restart in memory, until resumed),
                      InstallService (Windows self-installing exe), UpdateService + MacAppBundle (OTA from GitHub releases;
                      the update restarts ThixClip with "--tray" - an update asked for in the window or with the window open leaves
                      the marker "show-window-after-update" in the update folder (ShowWindowAfterUpdate, written before the
                      installer starts, stale after 15 min) and the restart shows the window once; a background update stays in the tray),
                      InstallerOptions (SETUP-08 of MatDesign: installer.json – embedded, and as "installer" in the update
                      manifest – says what the setup offers: desktop shortcut, autostart, automatic updates, minimizeToTray
                      ("Anwendung ins Tray minimieren", default on), no file types ("fileTypes": [], ThixClip opens no files); the
                      command line --quiet / --update / --configure [--desktop-shortcut=yes|no --autostart=yes|no
                      --automatic-updates=yes|no --minimize-to-tray=yes|no --file-types=none|default]
                      [--start], a wrong value = exit code 2, nothing installed; a bare --autostart stays the start at sign-in;
                      Current/Apply; the setup assistant's switches come from it (ThixClipSetup.Options/Choices)),
                      SampleHistory (the mockup's history, drawn with Skia: UI tests and snapshots, only into a test/temp folder)
  Infrastructure/     HistoryStore (SQLite history.db: ClipEntry, ClipImage), SettingsStore (settings.json), ImageCodec (SkiaSharp:
                      normalise to PNG, DIB in/out, thumbnails), CloudClient (thin wrapper around MatCloudClient: app "clip", User-Agent "ThixClip/<version> (<platform>)", the clip routes;
                      HandlerForTests), TokenStore (DPAPI / Keychain),
                      AppPaths, AppInfo (Pin: fixed version for snapshots), AppClock (the time of history and UI; Pin for snapshots), Log, ProblemReports (unhandled exceptions -> logs/crash-*.txt + message box on Windows,
                      hangs -> logs/hang-*.txt + .dmp on Windows; shown once at the next start)
  Platform/           NativeClipboard (+ Windows/WindowsClipboard, Mac/MacClipboard), PasteTarget (+ WindowsPaste, MacPaste:
                      remember the app in front, bring it back, Ctrl+V / Cmd+V), TextRecognition (WindowsOcr / MacOcr = Vision),
                      WindowActivation (foreground on Windows), Windows/WindowsKeyboardHook (low-level hook: the global shortcut,
                      swallows it, masks the Start menu; message-only window = clipboard owner), Windows/ShellLink (.lnk, generated COM),
                      Mac/MacHotkey (Carbon),
                      Mac/ObjC (objc_msgSend helpers)
src/ThixClip          (Avalonia app)
  Program / App       start-up: ProblemReports first, self test, Windows setup mode, single instance (MatSingleInstance), services, tray,
                      hotkey, prewarm, timers, TogglePauseAsync (the pause dialog for header, tray, settings, Ctrl/Cmd+Shift+P);
                      Initialize applies the language (ApplyLanguage, Restart for the setting) and installs MatDesktop's theme with ThixClip's accent (App.Accent, #C026D3) and the app icon of every window (MatThemeOptions.Icon)
  MatDesktop/         COPY of MatDesign's desktop toolkit (never edited here, see Build / run / test): MatTheme, MatWindow, MatTitleBar, MatNav,
                      MatIcon, MatSettingRow/MatFormField, MatTray/MatTrayMenu/MatTrayIcons, MatNotification, MatSetupWindow, MatVersion ...
  TrayBehavior        "Anwendung ins Tray minimieren" (AppSettings.MinimizeToTray): Title / Description (Windows / macOS words, the same in
                      Einstellungen, the setup and MatLauncher), ApplyTrayIcon (the tray icon only while on; at start and on
                      SettingsService.Changed – the TrayIcon object stays, notifications are MatNotification windows), ApplyDock (macOS:
                      the activation policy – regular while the window opened from the menu bar / a second start / the Dock is shown,
                      accessory when it hides; the shortcut's quick window stays out of the Dock; off: always in the Dock; Program sets
                      ShowInDock from the setting). Off: no tray icon, the X / Alt+F4 / Cmd+W end ThixClip (MainWindow.ExitRequested →
                      App.ExitApplication), every start shows the window; Esc hides only while on, it never ends ThixClip
  Ui                  helpers: app icon and logo, Theme(key) for object initializers, the UI thread, opening addresses (OpenExternalForTests:
                      tests never open a browser), texts of times
  UiWatchdog          knocks on the UI thread every second; 8 s without an answer = hang report (ProblemReports.WriteHang)
  SelfTest            --self-test of the published program (CI)
  Snapshot            --snapshot <folder>: every window as PNG, headless (see Build / run / test)
  MainWindow          a MatWindow (closing goes through CloseToTrayOrExit: on, it hides into the tray, off, ExitRequested): MatTitleBar (logo and word mark; search, pause button: framed "Pausieren" / warning "Fortsetzen · pausiert bis …",
                      shortcut chip; caption buttons on Windows / traffic lights on macOS), MatNav (sections, Settings; at its foot the
                      retention card and the cloud state in MatNav.Foot, a waiting update as MatNav's link (UpdateVersion -> About),
                      "Version x · channel" = about; folds to a 68 px rail with Ctrl/Cmd+B or the button at its foot, remembered in
                      AppSettings.IsSidebarCollapsed), page host; ALL keyboard handling (OnPreviewKeyDown)
  Pages/              HistoryPage (title and filters in one line; list grouped by day + detail pane with ONE row of icon buttons
                      Einfügen, Kopieren, Öffnen, Anheften, Favorit … Löschen; Ctrl/Cmd+click, +O or a click on the image opens the viewer; Delete takes the chosen
                      entry and keeps the focus; count / notes bottom right; the chosen row is scrolled into view only after
                      layout (BringIntoView), else the virtualizing panel leaves a growing gap; adaptive below 820 px), ClipRowViewModel, SettingsPage
                      (tabs Allgemein | Aufzeichnung | Cloud | Updates | Erweitert; Cloud: address and device name, then "Im Browser anmelden"
                      (primary: the code big in a card, "Bestätige den Code im Browser", Seite erneut öffnen, Abbrechen) or "Mit Benutzername
                      und Passwort" (second way)), AboutPage (update card -> Einstellungen › Updates)
  Controls/           ThixClip's own, ONE code base per control: IconLabel (a sprite icon and a text; MatIcon.IsFilled for a chosen star or pin),
                      ActionBar (left, positive -> negative, Separated gap before delete), FormErrors (FormErrors.Field on a MatFormField:
                      shows BusinessException.Field), InfoBar (like mat-alert), KeyCaps (MatKeyCap), HotkeyRecorder
  Tray/               TrayIcon: MatTrayMenu + MatTray (TRAY-01 order: "ThixClip 1.0.0", the state, "ThixClip öffnen", own items = last five
                      entries, then a group pause …/resume, sync; Open shows the shortcut, the tooltip "Öffnen mit …"; filled again in MatTray.MenuOpening; Einstellungen, Log-Ordner, update, Beenden); state Läuft (green dot) or paused (amber
                      dot with a pause sign, MatState.Custom); notifications are MatNotification
  Setup/              ThixClipSetup: MatSetupWindow for install (Welcome → Options → Progress → Finish; the switches autostart, "tray",
                      shortcut, updates from installer.json), update and uninstall; the work is
                      InstallService on a background task
  Dialogs/            ConfirmDialog, ClearHistoryDialog ("Verlauf löschen" as in a browser: range list with counts, Enter deletes;
                      Ctrl/Cmd+Shift+Delete or the button below the list), PauseDialog (how long), ViewerDialog ("Öffnen" inside ThixClip: image fitted / 100 %, text selectable; Enter pastes, Ctrl/Cmd+C copies, Esc closes – no other program, no file), ProblemReportDialog (crash / hang
                      of the last run: the report to read and copy, the log folder)
tests/ThixClip.Tests  the tests (see above); FakeCloud = MatCloud in memory
tests/ThixClip.Web.Tests  the tests of the web side (see "The web side")
```

## Conventions

- **Microsoft C# coding conventions**, file-scoped namespaces, `_camelCase` fields, human-readable names, early returns.
- **Business layer = static classes.** UI never touches `HistoryStore`, `SettingsStore`, files, registry or HTTP; page models
  never query. Validation **and permission checks** (AccessPolicy, connection state) live in the business layer. Errors are
  `BusinessException(message, field)`; the UI shows them at the `MatFormField` whose `controls:FormErrors.Field` is that
  `Field`. A `CloudException` of MatCloud becomes a `BusinessException` in `SyncService` (its camelCase field "deviceName" ->
  "DeviceName"; "app" -> no field); the business layer gets what it must not do itself (opening the browser) as a delegate.
- **Relational rules** (the local SQLite, like MatCloud's Postgres): PascalCase tables/columns, key `Id` (64 bit), `CreateDate`,
  `CreateUserId`, `UpdateDate`, `UpdateUserId`, `UpdateState` (0 deleted, 1 created, 2 updated) for soft deletes / tombstones.
- **Sync rules** (here and in the web side, `src/ThixClip.Web`): one revision sequence per server; last writer wins by `UpdatedAt`; deleting wins and leaves a
  tombstone without content; the same content (SHA-256 of the UTF-8 text / the normalised PNG) under another key is merged
  (`MergedInto`); images go up after their entry (`NeedsImage`); retention is an account setting. Never log clipboard
  contents, passwords or tokens.
- **UI rules:** toolbar above lists (search, filter, sort), actions below, left-aligned, positive to negative, delete with a
  gap; buttons in one row (`Einfügen`, `Kopieren`, `Anheften` … gap … `Löschen`); icons where they help; tabs for areas of one
  item; hide what does not apply (OCR section only for images); cards keep their distance; the about page opens from the
  version bottom left. **Colours only from MatDesktop's theme** (DESK-02): `{DynamicResource Mat.Surface}`, `Mat.TextMuted`,
  `Mat.AccentText` … in XAML, `control.Use(property, "Mat.TextMuted")` in code (a brush looked up once would not follow a
  switch of light and dark); named looks are MatDesktop's control themes (`MatButton.Primary`, `.Danger`, `.Icon`, `.Link`,
  `MatText.PageTitle`, `MatCard` …), `Themed(key)` in code. No literal colour (`UiTests.No_window_writes_a_colour_of_its_own`):
  the only value ThixClip gives is its accent. Selected is a tint with the accent as its line, never a bar (COLOR-08). The
  version reads `Version x · channel` everywhere (MatVersion, SETUP-07). Icon-only buttons get `AutomationProperties.Name`. Several instances of a control on one page must work (no static state in controls).
- **Avalonia:** ControlThemes cannot contain descendant selectors (`^ Border.row` throws at runtime) – put those styles on
  the page. No `DispatcherTimer` debouncing on hot paths (search runs per key; refreshes coalesce through `Dispatcher.Post`).
- **Platforms:** one code base. Differences live in Core behind `OperatingSystem.IsWindows()/IsMacOS()` or Windows/macOS-only
  types; Windows OCR is under `#if WINDOWS`. macOS cannot be checked from the Windows machine: CI builds and tests it, the
  owner tries it on a Mac (clipboard, Carbon hot key, accessibility prompt, Vision).
- Edit text files with the editor tools or `[IO.File]` with UTF-8: Windows PowerShell 5.1 `Get-Content`/`Set-Content`
  double-encode umlauts.

## Versioning, branches, CI

- `Directory.Build.props` holds major/minor. CI sets `Channel`, `BuildNumber` (GitHub run number of the workflow),
  `BuildDate`: release `0.1.42-20261115` (main), nightly `nightly-43-20261115` (dev), local `local-20261115` (everything else).
- Branches: `main` = release, `dev` = nightly. **Commits are authored by Matthias Schmoldt only – no co-author trailers, no
  other names, no "generated with" lines.**
- `.github/workflows/desktop.yml`: Windows (test, publish win-x64 single file = `ThixClipSetup.exe`), macOS (test, publish
  osx-arm64 + osx-x64, `package-macos.sh` → dmg/zip), Linux (test, publish linux-x64, `package-linux.sh` → tar.gz, `smoke-linux.sh`), publish (manifest `thixclip-update.json`, rolling releases
  `release-channel` / `nightly-channel`, versioned release `v<version>` on main).
- The server, its image and its compose files are MatCloud's (`../MatCloud`); this repository builds the desktop app (`desktop.yml`) and the packages of the web side (`module.yml`).
