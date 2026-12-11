# Switcheroo visual QA

From the repository root in Windows PowerShell, build the probe using the
standard `tests\build` and `tests\probes` command in `tests/README.md`. Do not
build or capture concurrently against the shared `tests\probes` output.

```powershell
.\tests\Capture-VisualQa.ps1 -Phase before -ProductionDirectory C:\path\to\frozen-publish
# Publish Switcheroo and build the final probes before capturing after.
.\tests\Capture-VisualQa.ps1 -Phase after
```

Both phases take the launcher from `tests\probes` and load the supplied
portable-publish assemblies, not the rebuilt application assembly from the
probe directory. If omitted, the before directory is
`tests\probes\visual-baseline-05bd0a0\portable-publish` and the after directory
is `portable\publish`. Supply `-ExpectedProductionSha256 <hash>` to enforce
a specific `switcheroo.dll` identity before running.

Under `%LOCALAPPDATA%\SwitcherooDesktopsBuild`, the results are:

- `tests\captures\{before,after}\{light-100,light-150,dark-100,dark-150}\`
  contains the selected switcher, `Atlas` search, `Zebra` empty search, row
  context menu, help, visible Options tabs (with synthetic shortcut
  assignments), highlight editor, and About client PNGs. Help is a strip
  inside the legacy switcher and a separately captured popup in the redesign.
- At native 100% there is also a PNG of the application-owned WinForms tray
  menu using `ContextMenuStrip.DrawToBitmap`, not Windows Explorer. Cross-check
  appearance in an interactive session where native tray fidelity matters:
  the Session 0 draw path can render a native background differently.
- Each fixture's `render.txt` records the assembly SHA-256, Windows session,
  layout dimensions, PNG dimensions, and actual WPF visual DPI.
- `tests\results\visual-{before,after}\` contains the four runner logs.

The STA probe creates production WPF windows off screen, sets an isolated
temporary settings provider, and renders only owned client visuals. It
supplies synthetic window titles, shortcut assignments, and highlight rules.
It does not start `switcheroo.exe`, take a desktop image, persist user-facing
configuration, or change the physical monitor scale. At 150%, the client
visual tree is laid out at 144 DPI and rendered to a 144-DPI bitmap; the
system HWND stays at its original monitor DPI. That does not test native
window chrome, per-monitor transition behavior, focus, the Windows notification
area, native tray scaling, or live keyboard and mouse input. The row menu is a separate client
capture; in Session 0 its Move action is disabled if the Windows shell
denies the real virtual desktop query.
