# Switcheroo Desktops

**English** · [繁體中文](README.zh-TW.md) · Windows x64 · `main` version **9.3.1.102**

Find an open window across Windows virtual desktops without visiting each one.
Press **Alt+Space**, type part of a title or app name, then press **Enter** to switch.
If you want the window on your current desktop instead, press **Ctrl+Enter**.

![Switcheroo in dark mode with two desktop columns, pinned Atlas notes, and Orbit selected](icons/switcheroo-desktops.png)

*Version 9.3.1.102 with sample windows. The capture session has no active Windows desktop, so the current-desktop shortcuts are unavailable in this image.*

## Get started

Check [this fork’s releases](https://github.com/bahayang2/Switcheroo-desktops/releases) for a package matching the version you want. If none is listed, [build from source](#build-from-source).

| Windows x64 package | How to run |
| --- | --- |
| Installer | Run the setup executable. The .NET runtime is included. |
| Portable ZIP | Install the [.NET 11 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/11.0), extract the entire ZIP, then run `switcheroo.exe`. |

When upgrading a portable copy, exit Switcheroo first. Extract into a clean folder and copy `switcheroo.settings` and `switcheroo.settings.bak` there if present. Keep the other files from the new package together.

Right-click the tray icon and choose **Options**. Under **Appearance**, choose English or Traditional Chinese and a light, dark or system theme. Under **Controls**, change the activation shortcut or enable **Replace the Windows Alt+Tab switcher**. By default, Windows keeps its own Alt+Tab.

With the replacement enabled, `Alt+Tab` selects the next window when Caps Lock is off and the previous window when it is on. Toggle Caps Lock while holding Alt to change direction on the next Tab press. `Alt+Shift+Tab` always selects the previous window.

## Find a window

Try `atlas agenda` with the sample windows above. This narrows the list to **Atlas — Conference agenda**. Words can appear in any order, and the search checks titles, aliases and process names.

| Query | What it finds |
| --- | --- |
| `"design review" -draft` | The exact phrase, excluding drafts |
| `app:chrome desktop:2` | Chrome windows on the second desktop |
| `desktop:"Work projects" is:pinned` | Pinned windows on a named desktop |
| `desktop:other is:minimized` | Minimized windows on other desktops |
| `monitor:2 is:restored` | Non-minimized windows on display 2, including maximized windows |
| `.report` | Windows matching “report” in the foreground app |

Press **F4** to pick a filter. **Ctrl+L** selects just the keywords, keeping the filters.
Use **Ctrl+S** to save a search, type `@` to recall one, or press **Ctrl+Shift+S** to manage them.
`desktop:current` and `desktop:other` follow the desktop where you open the panel, even in saved searches.

## Keyboard shortcuts

| Keys | Action |
| --- | --- |
| **Alt+Space** | Open the switcher with the default shortcut |
| **Left Alt + backtick** | With the panel closed, cycle through the active app’s windows. Add **Shift** to go back. |
| **F1** / **F2** / **F3** | Show help / wrap the selected title / focus search |
| **F4** / **F5** | Toggle the filter menu / refresh the window list |
| **Tab** / **Shift+Tab** | Step through matches in rank order, forward or backward |
| **Ctrl+End** | Show all matches for the current query |
| **Ctrl+1** … **Ctrl+9**, **Ctrl+0** | Switch directly to result 1–9 or 10 |
| **Alt+←** / **Alt+→** | Select the adjacent desktop column |
| **Enter** / **Ctrl+Enter** | Switch to the window / bring it to this desktop |
| **Shift+F10** / **Ctrl+W** | Open the window menu / close the selected window |
| **Ctrl+G** | Expand or collapse an app group when grouping is enabled |
| **F7** | Pause or resume previews for this panel session only |
| **F8** | Hide or restore titles. App names remain visible. |
| **Esc** | Dismiss the panel without switching |

## Organize your desktops

- **App shortcuts:** Enable Alt+Tab replacement, then assign a digit or letter under **Options → App shortcuts**. Open with Alt+Tab, hold Alt and tap the assigned key repeatedly to cycle through that app’s windows. Enable **Switch on Alt release** to confirm by releasing Alt.
- **Groups and markers:** Turn on **Group windows** to collapse each app’s windows per desktop. Search still lists individual matches. Right-click a row to pin an app or a single window, set a window alias, or mark an app with a color, emoji or text. Window-specific pins and aliases expire when the window or Switcheroo closes.
- **Move or close several windows:** Ctrl-click individual rows or Shift-click a range in one column, then right-click the selection. Moving does not switch desktops. Keep the panel open to **Undo move** within eight seconds. Check the selected windows before confirming a batch close.
- **Screen sharing:** Use **F7** to pause thumbnails without changing your preview preferences. Use **F8** to mask titles and hide aliases, saved searches and previews. App names are still visible, so check the panel before sharing.

Moving other apps’ windows depends on the Windows 11 build and the target window. If the move is unavailable, use **Win+Tab** to open Task View.

## Build from source

On Windows, install the .NET 11 SDK specified in [global.json](global.json). From the repository root, run:

```powershell
dotnet build .\Switcheroo.sln -c Release
dotnet test .\Switcheroo.sln -c Release --no-build
```

For the portable ZIP and installer, run `.\Installer\Build.ps1` in Windows PowerShell. Packages go to `Installer\Output`. See [Windows integration probes](tests/README.md) for desktop checks.

## Credits and license

This fork builds on [angeldgm/Switcheroo-desktops](https://github.com/angeldgm/Switcheroo-desktops), [Christopher Özbek’s Switcheroo++](https://github.com/coezbek/Switcheroo) and [Regin Larsen’s Switcheroo](https://github.com/kvakulo/Switcheroo), originally created by James Sulak.

Copyright © 2009–2010 James Sulak and 2014–2015 Regin Larsen. Distributed under the [GNU GPL v3 or later](LICENSE.txt), without warranty.
