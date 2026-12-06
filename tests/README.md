# Windows integration probes

From the repository root on Windows, using the .NET 11 SDK:

```powershell
dotnet build .\tests\Switcheroo.Probes.csproj -c Release
$probe = '.\tests\bin\Release\net11.0-windows10.0.19041.0\Switcheroo.Probes.exe'
& $probe settings
& $probe panel
& $probe process-highlights
& $probe marker-layout
& $probe alt-held-pin
& $probe tray
& $probe startup-link
& $probe hook
& $probe alt-tab-callback
& $probe desktops --same-desktop
& $probe desktops
```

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

`hook` verifies native registration. `alt-tab-callback` opens its own two
fixture windows without activating them and checks that the real panel lists
both. Once the panel is visible, the probe verifies that the disabled shortcut
passes through and forward/reverse cycling wrap correctly. It sends no
keystrokes and cannot verify physical Alt+Tab delivery, first activation, or
foreground switching.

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

Run `panel` and `alt-held-pin` sequentially on an unlocked, interactive Windows
desktop. Open at least three fixture windows from at least two different
applications on the same virtual desktop. `panel` tests the real WPF layout,
search and popup behavior; `panel --benchmark` runs the optional search timing
probe instead. `panel --two-column` checks the Options tabs and saved layout,
window placement and selection, search, overflow scrolling, and full-width
layout when another desktop is empty.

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
