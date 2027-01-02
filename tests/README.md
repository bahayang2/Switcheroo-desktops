# Windows integration probes

For matched before/after captures in the two themes and at 100% and 150%
WPF rendering scale, see [Visual QA](VISUAL-QA.md). For native input tests,
use an unlocked interactive Windows desktop: a passing bitmap capture does
not establish that Alt release transfers foreground ownership.

From the repository root on Windows, using the .NET 11 SDK:

```powershell
$root = 'C:\Users\baha\AppData\Local\SwitcherooDesktopsBuild'
$probeOutput = Join-Path $root 'tests\probes'
dotnet build .\tests\Switcheroo.Probes.csproj -c Release --artifacts-path (Join-Path $root 'tests\build') `
    '-p:DefaultItemExcludesInProjectFolder=bin/**%3Bobj/**' -o $probeOutput
if ($LASTEXITCODE -ne 0) { throw 'Probe build failed' }
$probe = Join-Path $probeOutput 'Switcheroo.Probes.exe'
# Run only the relevant checks below.
& $probe settings
& $probe panel
& $probe panel-regressions
& $probe search-ux --capture (Join-Path $root 'tests\captures\after')
& $probe same-app
& $probe close-confirmation (Join-Path $root 'tests\captures\after')
& $probe saved-searches (Join-Path $root 'tests\captures\after')
& $probe batch-actions
& $probe filter-controls
& $probe window-preview
& $probe process-highlights
& $probe marker-layout
& $probe alt-held-pin
& $probe tray
& $probe startup-link
& $probe hook
& $probe app-shortcuts
& $probe window-actions
& $probe icon-hover
& $probe icon-drag
& $probe window-actions --quick-toggles
& $probe appearance-preview
& $probe alt-tab-callback
& $probe desktops --same-desktop
& $probe desktops
```

`search-ux` checks word selection with the keyboard, title trimming and wrapping,
relative desktop scopes, unknown desktop IDs and saved-filter compatibility.
It also checks stale selection recovery, keyboard-only repairs, keyword clearing,
minimized counts and monitor buttons using a simulated two-display layout.
It uses fixture titles and in-memory desktop assignments to test
global ranking, multi-term matches, expansion and window preferences.
`same-app` needs an interactive desktop to activate its own fixture windows.
`saved-searches` and `close-confirmation` exercise the picker and confirmation
dialog with isolated settings. `batch-actions` injects a simulated
move function, including failures and undo. `filter-controls` exercises the
WPF picker and tags. `window-preview` requires an interactive desktop with
DWM and checks thumbnail registration, cancellation and privacy mode.

The project references the production `switcheroo.dll`. It does not start
`switcheroo.exe` or use an installed app's settings. Each desktop run creates
and removes its own temporary settings directory. The settings probe creates
its own fixtures; `settings --verify-deployed <path>` is an optional read-only
check for a **copy** of a settings file.

For a baseline portable settings copy already staged under `tests\obj`, verify
the format and that the copy remains byte-identical:

```powershell
$copy = '.\tests\obj\net11-parity-legacy\switcheroo.settings'
$before = (Get-FileHash -LiteralPath $copy).Hash
& $probe settings --verify-deployed $copy
if ($LASTEXITCODE -ne 0) { throw 'Legacy portable settings format validation failed' }
if ((Get-FileHash -LiteralPath $copy).Hash -ne $before) { throw 'Settings copy changed' }
```

This checks portable format compatibility, not installed `user.config` migration.

`marker-layout` renders the production window-row template with a test window's
app icon. It measures marker placement and spacing, then saves and reloads the
settings through an isolated Options session. Pass `--capture <directory>` to
save light and dark samples of the rendered rows.

`process-highlights` verifies that legacy class/title rules load without
applying, then uses the WPF editor to reassign a rule and verify its color and
emoji after a settings reload. `panel` exercises the production quick menu and,
when available, checks Brave and ChatGPT windows that share a window class.
Pass `--capture <directory>` to either probe to save rendered evidence.

Run `& $probe app-shortcuts` on an unlocked desktop without other input. It
opens its own fixture windows and sends Alt+Tab and top-row digits only while
the fixtures or probe panel are foreground. It checks the real Options picker
and persisted slots, jumping to the `Alt+Z` assignment, same-app cycling,
`0`, search, and a single switch when Alt
is released. Unassigned digits and closed targets must leave the panel open.
Use `& $probe app-shortcuts --plain-alt-tab` to check that two, three, or four
Tab presses under one Alt hold commit the selected window on release, with app
shortcuts configured and two-column mode enabled. It checks that the legacy
neutral activation input is sent while leaving Alt held. It also checks a rapid
sequence, one where the Windows Alt-up message is withheld from WPF, and one
where dismissing a non-foreground panel restores the original foreground. In the
last case, the selected window must still be foreground after dismissal settles.
This mode only allows committing owned fixtures and checks that the opt-in tray
report describes a native fallback without recording fixture titles.

`panel-regressions` closes only its own windows. It simulates a changed owner PID,
rejects close requests to check timeout and retry behavior, reloads search during
close, and checks selection changes within and across desktops. It also checks
batch cancellation, limited search refill, and dot-search after a repeated Tab.
It uses in-memory desktop assignments for mixed wheel navigation and supplies
two hosted process names for a single PID to check per-frame names. It also
checks that closed windows leave no icon or executable path entries after a
reload and that a live window retains both.
It does not send global input or change virtual desktops.

Run `& $probe app-shortcuts --caps-lock` on an unlocked desktop without other input.
It temporarily toggles the system Caps Lock state on owned windows and restores it
on exit. It checks the first Alt+Tab in both directions, changes direction while
Alt stays down, wraps three owned rows and verifies the foreground on release.

Run `window-actions` on an unlocked desktop without other input. It sends
Ctrl+G only with the probe panel in front and its search box focused. It checks
shortcut assignments and persistence, grouping, structured filters and
selecting a hidden group member with a repeated digit. It closes its own
fixtures to check that switching, copying a title, opening a file location
and the Alt+N command preserve the search when the target disappears.
The final switch brings a live fixture to the foreground.

`window-actions --quick-toggles` clicks the real WPF header controls and checks
the temporary settings after reload, including two-way Options synchronization
and Cancel, the disabled AutoSwitch action without the Alt+Tab hook, and
visible grouping while keeping the panel and search open and selecting the
representative if the chosen member is collapsed. It checks header bounds
and labels at 760 and 240 DIPs. It also replays the production Alt-release
callback before and after a click, without a switch target or global input.

Run `icon-hover` and `icon-drag` on an unlocked desktop without other input.
Both move and restore the pointer. `icon-hover` checks clicking the actual row icon,
crossing rows, small movements, early departure, reload, hiding, closed
targets and the two-column layout. `icon-drag` presses the left button on
an owned source window and drags an isolated file across threads. It checks
foreground activation before release, moving to a different drop location,
cancellation and a target that does not accept files.

`appearance-preview` checks the Main header version against the application
assembly, then uses the real QuickTheme button to apply and reload both themes.
It changes the language in the open Options window and checks that both windows
preview Traditional Chinese, Cancel restores English, and OK persists the
language in isolated settings. It does not synthesize global input.

`desktops --move-window` verifies invalid input handling and, with two existing
virtual desktops, moves just an external test process's window through the
production row menu. It verifies the new desktop assignment, refreshed row, and
that the original desktop remains current. With one desktop it verifies that
Windows accepts an idempotent move of the external fixture on its current
desktop, then exits `3` because there is no other destination. The probe
neither switches nor creates desktops.

`hook` verifies native registration. `alt-tab-callback` opens its own two
fixture windows without activating them and checks that the real panel lists
both. It checks forward/reverse wrapping and replays native release messages
without WPF KeyUp. It verifies that releasing Tab, holding Ctrl, a disabled
auto-switch option, and an unassigned digit keep the panel open. It sends no
keystrokes and cannot verify physical Alt+Tab delivery or foreground switching.

Run `& $probe alt-tab-foreground` on an unlocked Windows desktop to verify
physical Alt+Tab in the production panel with isolated settings. Wait for
`READY`, click fixture **A**, hold **left Alt**, tap **Tab** until fixture **B**
is selected, then release Alt without clicking B. The probe sends no input,
routes the native hook to the panel only while A or the probe panel is
foreground, and does not allow a keyboard commit to an unrelated row.
Exit `0` requires both the panel and B to become the Windows foreground window,
in that order, and the panel to dismiss. Exit `2` means an intercepted gesture
failed its foreground check; exit `3` means the 45-second run was inconclusive.
Other Alt+Tab replacements can interfere; do not change their settings as
part of this probe.

For a physical-input failure involving your actual application windows, exit
Switcheroo and run `& $probe alt-tab-trace <settings-path>`. The trace runs the
panel with a temporary copy of those settings, without changing the original.
After `READY`, reproduce the failure within 35 seconds. After releasing left Alt,
leave the mouse and keyboard alone for at least one second. The probe sends no
input and reports the foreground role at release, at panel dismissal, and after
300 ms, without printing window titles, application names, or handles.

Run `panel` and `alt-held-pin` sequentially on an unlocked, interactive Windows
desktop. Open at least three fixture windows from at least two different
applications on the same virtual desktop. `panel` tests the real WPF layout,
search and popup behavior; `panel --benchmark` runs the optional search timing
probe instead. `panel --two-column` checks the Options tabs and saved layout,
window placement and selection, search, overflow scrolling, and full-width
layout when another desktop is empty.

Run `& $probe panel --benchmark-reopen` on an interactive desktop to measure
warm two-column opens. Keep other windows and input unchanged for comparisons.
The probe owns six fixture windows and alternates one extra row for the
one-row case. The reordered case raises only an owned window in Z-order,
without activating it. Each case uses six warmups and 32 measurements.
`median_open_ms` includes production `LoadData` (also reported separately),
nonactivating `Show`, and a WPF layout/dispatcher drain, not native hook or
foreground activation time. Navigation uses `NextItem`; search times a
textbox edit in separate reopen cycles. `rows` includes any ambient windows
observed by the real enumerator. Reuse compares references across consecutive
opens for matching owned rows; container counts consider only realized pairs.
After timing, the probe forces collection and reports `retired_models_alive`
for earlier fixture view models tracked by weak references. It fails if any
survive. Reused row containers and the panel's current models are not leaks.
The probe sends no input and reports neither window titles nor handles.

Run `& $probe panel --benchmark-input` to measure edits with the panel already
open. It alternates two queries for six warmups and 32 measured edits per case.
`stable` keeps six results, `subset` alternates six and one, and `reorder`
changes the top match while keeping six. Each case runs with short titles
and with 360 characters of padding on each side. The probe reports median
UI-thread allocations and elapsed milliseconds from setting the search text
through layout and dispatcher idle, not physical keyboard or display latency.
Keep desktop contents, monitor scaling and panel width constant between runs.

For `alt-held-pin`, the probe opens its own panel: do **not** press Alt+Tab.
Hold left Alt, right-click a fixture row that is not already at the top, and
click **Pin** while still holding Alt. Keep Alt held until the first `PASS`.
Right-click the pinned fixture row and click **Unpin** while still holding Alt.
The probe exits successfully only after both actions pass. Its diagnostic
trace is printed to the invoking console.

`tray` exercises Options, About and Exit on the probe's own tray icon, leaving
Run on Startup untouched. `startup-link` uses the production shortcut writer
and reads the saved target and working directory with WScript. It writes only
to a temporary directory and expects the **probe** apphost as its target, so use
the `.exe`, not `dotnet Switcheroo.Probes.dll`. `desktops --same-desktop` selects and switches
between two windows owned by the probe. `desktops` requires two **existing**
virtual desktops (otherwise exits 3 as inconclusive); it moves only its second
fixture window, then uses the real panel's switch command to foreground it and
return to the starting desktop. Run it only when a temporary focus and desktop
change is acceptable. It does not create or remove desktops or close other apps.
