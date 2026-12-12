# Switcheroo Desktops: interaction and appearance

The switcher is a short-lived keyboard surface, not a dashboard. The next
window should be identifiable without reading instructions; instructions and
infrequent actions belong next to the task they explain.

| Surface | Primary task | Information order |
| --- | --- | --- |
| Switcher | Activate a window | Selected title, app and desktop, optional markers or shortcut |
| Search | Narrow the candidates | Query, matches, recovery when there are no matches |
| Window actions | Change the chosen window or app | Action, current assignment, confirmation if replacing an occupant |
| Options | Save a preference | Task category, labelled choice and consequence, Save or Cancel |
| App shortcuts | Assign an app to a key | Key, assigned app, reassignment or clear |
| Process highlights | Recognize windows from one process | Rule, process, marker and color |
| Tray and About | Reach preferences or product information | Common command first; diagnostics and credits remain available |

**Layout.** Keep the switcher compact and its result rows stable when selection
changes. Group settings by task. Scroll the long content instead of moving the
dialog actions out of reach. Use the existing native file and confirmation
dialogs so overwrite, cancel, and keyboard behavior stay familiar.

**Appearance.** Use Segoe UI and a small spacing scale (4, 8, 12, 16, and 24
DIP). Paper and white surfaces in light mode become navy and slate in dark
mode. Teal denotes the current choice or primary action; blue denotes keyboard
focus. Window highlights are user data and must not stand in for selection.
Avoid animation on the switch path. `Themes/Light.xaml` and `Themes/Dark.xaml`
own color roles; `Themes/Controls.xaml` owns shared control states.

**States to keep distinct.** A hovered row is not a selected window; a selected
window is not necessarily the focused input. A filtered-out window differs
from a closed app, and clearing a query differs from dismissing the switcher.
An assigned key may point to an app that isn't open. Draft settings can be
discarded; blocked changes and failed saves must not look successful.

**Design reference.** The *UI UX Pro Max* workflow prioritizes choosing a
direction for the task, applying it consistently, and checking interaction and
accessibility before delivery. Here that translates to keyboard-first desktop
navigation, not web-style cards or a new UI framework.

Layout: Search and results - keep the query and rank visible above the existing
desktop columns (MainWindow.xaml); each list owns its scroll. Keep secondary
actions in the row menu and place a non-activating preview beside the panel.
Avoid resizing rows or moving the search field when the selection changes.

| State | Show and allow | Avoid |
| --- | --- | --- |
| Query edited | Best global match, rank and total; Tab cycles | Stale column selection |
| Filter in progress | Matching choices with counts, removable applied terms | Rewriting unrelated text |
| No matches | Clear search or remove a filter | Actions on hidden rows |
| Window identified | Pin, alias or shortcut for this window | Inheriting data after close |
| Batch moved | Counts, retry failed selections, time-limited undo | Switching the current desktop |
| Stable selection or hover | Delayed preview or title and app if unavailable | Updating while cycling |
| Privacy mode | Anonymized titles | Thumbnails or aliases |
