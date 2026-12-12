using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace Switcheroo
{
    internal static partial class UiStrings
    {
        private const string ResourcePrefix = "Ui.";
        private static readonly (string Key, string English, string Chinese)[] Strings =
        {
            ("SwitchWindows", "Switch windows", "切換視窗"),
            ("SwitchOnAltRelease", "Switch on Alt release", "放開 Alt 時切換"),
            ("AltReleaseTip", "Switch to the selected window when you release Alt after Alt+Tab.", "按下 Alt+Tab 後，放開 Alt 即切換到選取的視窗。"),
            ("AltReleaseDisabledTip", "Enable the Alt+Tab replacement in Options → Controls to use this setting.", "請在「選項 → 操作」啟用 Alt+Tab 替代功能，即可使用此設定。"),
            ("GroupWindows", "Group windows", "群組視窗"),
            ("GroupWindowsTip", "Group windows from the same app on each desktop.", "在各個桌面，將相同應用程式的視窗歸為一組。"),
            ("Help", "Help", "說明"),
            ("KeyboardSearchHelpTip", "Keyboard and search help (F1)", "鍵盤操作與搜尋說明（F1）"),
            ("KeyboardSearchHelp", "Keyboard and search help", "鍵盤操作與搜尋說明"),
            ("ToggleThemeTip", "Toggle light or dark mode", "切換淺色與深色模式"),
            ("KeyboardAndSearch", "Keyboard & search", "鍵盤操作與搜尋"),
            ("MoveBetweenWindows", "Move between windows", "在視窗間移動"),
            ("SelectAndSwitchHelp", "↑ / ↓ or Tab · select     Enter · switch", "↑ / ↓ 或 Tab · 選取     Enter · 切換"),
            ("ChangeDesktopHelp", "Alt+← / Alt+→ · change desktop", "Alt+← / Alt+→ · 切換桌面"),
            ("SearchAndActions", "Search and actions", "搜尋與視窗操作"),
            ("SearchAndActionsHelp", "F3 · search     Shift+F10 · window actions", "F3 · 搜尋     Shift+F10 · 視窗操作"),
            ("CloseAndDismissHelp", "Ctrl+W · close window     Esc · dismiss", "Ctrl+W · 關閉視窗     Esc · 關閉切換器"),
            ("NarrowResults", "Narrow your results", "縮小搜尋範圍"),
            ("SearchSyntaxHelp", "Search by window title or app. Try app:chrome, desktop:2, or is:pinned. Quote names with spaces.", "可依視窗標題或應用程式搜尋。試試 app:chrome、desktop:2 或 is:pinned。名稱含空格時請加上引號。"),
            ("SearchWindows", "Search windows", "搜尋視窗"),
            ("SearchWindowsTip", "Search window titles and apps. Press F1 for search filters.", "搜尋視窗標題和應用程式。按 F1 查看搜尋篩選條件。"),
            ("ClearSearch", "Clear search", "清除搜尋"),
            ("WindowActionsTip", "Window actions (Shift+F10)", "視窗操作（Shift+F10）"),
            ("WindowActions", "Window actions", "視窗操作"),
            ("SwitchToWindow", "Switch to window", "切換到此視窗"),
            ("CloseWindow", "Close window", "關閉視窗"),
            ("Pin", "Pin", "釘選"),
            ("SetAppShortcut", "Set app shortcut", "設定應用程式快速鍵"),
            ("MoveToDesktop", "Move to desktop", "移至桌面"),
            ("ExpandAppWindows", "Expand app windows", "展開應用程式視窗"),
            ("AppHighlight", "App highlight", "應用程式醒目提示"),
            ("ConfigureHighlights", "Configure Highlights…", "設定醒目提示…"),
            ("CopyWindowTitle", "Copy Window Title", "複製視窗標題"),
            ("OpenFileLocation", "Open File Location", "開啟檔案位置"),
            ("PinnedApplication", "Pinned application", "已釘選的應用程式"),
            ("ExpandCollapseAppWindows", "Expand or collapse app windows", "展開或收合應用程式視窗"),
            ("ExpandCollapseAppWindowsTip", "Expand or collapse windows from this app", "展開或收合這個應用程式的視窗"),
            ("NoMatchingWindows", "No matching windows", "沒有符合條件的視窗"),
            ("NoMatchingWindowsHelp", "Try another title or app, or remove a filter.", "請試試其他視窗標題或應用程式，或移除篩選條件。"),
            ("OptionsTitle", "Switcheroo Options", "Switcheroo 選項"),
            ("Preferences", "Preferences", "偏好設定"),
            ("PreferenceCategories", "Preference categories", "偏好設定類別"),
            ("ControlsTab", "_Controls", "操作（_C）"),
            ("OpenSwitcher", "Open the switcher", "開啟視窗切換器"),
            ("UseCustomActivationShortcut", "Use a custom activation shortcut", "使用自訂啟動快速鍵"),
            ("CustomActivationShortcut", "Custom activation shortcut", "自訂啟動快速鍵"),
            ("CustomActivationShortcutHelp", "Press the shortcut here. Backspace or Delete clears it. Tab moves to the next setting.", "在此按下快速鍵。按 Backspace 或 Delete 清除，按 Tab 移至下一個設定。"),
            ("PressShortcutInBox", "Press the shortcut in the box. Backspace or Delete clears it.", "在欄位內按下快速鍵。按 Backspace 或 Delete 即可清除。"),
            ("ReplaceAltTab", "Replace the Windows Alt+Tab switcher", "取代 Windows Alt+Tab 視窗切換器"),
            ("AutoSwitchOnAltRelease", "Switch to the selected window when Alt is released", "放開 Alt 時切換到選取的視窗"),
            ("MouseActions", "Mouse actions", "滑鼠操作"),
            ("SwitchOnSingleClick", "Switch windows with a single click", "按一下即可切換視窗"),
            ("SwitchOnSingleClickHelp", "When off, double-click a window to switch to it.", "關閉此設定後，按兩下即可切換到該視窗。"),
            ("MiddleClickAction", "Middle-click action", "滑鼠中鍵操作"),
            ("DoNothing", "Do nothing", "不執行任何動作"),
            ("CloseWindowUnderPointer", "Close the window under the pointer", "關閉滑鼠指標下方的視窗"),
            ("CloseHighlightedWindow", "Close the highlighted window", "關閉目前標示的視窗"),
            ("AppShortcutsTab", "App _shortcuts", "應用程式快速鍵（_S）"),
            ("AppAssignments", "App assignments", "應用程式快速鍵指派"),
            ("AppShortcutsActive", "Active when you open the switcher with Alt+Tab.", "以 Alt+Tab 開啟切換器時生效。"),
            ("AppShortcutsInactive", "Inactive. You can edit assignments now; enable the Alt+Tab replacement in Controls to use them.", "目前未啟用。你仍可編輯快速鍵；請在「操作」啟用 Alt+Tab 替代功能，即可使用。"),
            ("JumpToKey", "Jump to a _key", "跳至指定按鍵（_K）"),
            ("ShortcutKeyHelp", "Type a letter or digit, or choose it from the list. Press Enter to edit the key.", "輸入字母或數字，或從清單選取。按 Enter 編輯該按鍵。"),
            ("EditKey", "_Edit key", "編輯按鍵（_E）"),
            ("RefreshOpenApps", "_Refresh open apps", "重新整理已開啟的應用程式（_R）"),
            ("AppShortcutAssignments", "App shortcut assignments", "應用程式快速鍵指派清單"),
            ("NotAssigned", "Not assigned", "未指派"),
            ("AppearanceTab", "_Appearance", "外觀（_A）"),
            ("WindowLayout", "Window layout", "視窗配置"),
            ("TwoColumnLayout", "Show two columns of windows per desktop", "每個桌面以兩欄顯示視窗"),
            ("GroupAppWindows", "Group windows from the same app", "將同一應用程式的視窗歸為一組"),
            ("BaseColumnWidth", "Base column width (px)", "基本欄寬（px）"),
            ("PanelWidth", "Panel width (%)", "面板寬度（%）"),
            ("PanelWidthHelp", "Panel width uses 20–100% of the monitor’s usable width (default: two-thirds). Enter 0 to use base column width instead.", "面板寬度可設為螢幕可用寬度的 20–100%（預設為三分之二）。輸入 0 則使用基本欄寬。"),
            ("WindowMarkers", "Window markers", "視窗標記"),
            ("ShowMarkersBeforeIcon", "Show window markers before the app icon", "在應用程式圖示前顯示視窗標記"),
            ("MarkerIconGap", "Marker-to-icon gap (px)", "標記與圖示的間距（px）"),
            ("Language", "Language", "語言"),
            ("English", "English", "English"),
            ("TraditionalChinese", "繁體中文", "繁體中文"),
            ("Theme", "Theme", "主題"),
            ("Light", "Light", "淺色"),
            ("Dark", "Dark", "深色"),
            ("System", "System", "系統預設"),
            ("SystemThemeHelp", "System follows your Windows app theme.", "「系統預設」會跟隨 Windows 的應用程式主題。"),
            ("AdvancedTab", "A_dvanced", "進階（_D）"),
            ("WindowPreview", "Show a live preview when selecting or hovering over a window", "選取視窗或將滑鼠停在視窗項目上時顯示即時預覽"),
            ("PreviewDelay", "Delay (ms)", "延遲（毫秒）"),
            ("PreviewWidth", "Max width (DIP)", "寬度上限（DIP）"),
            ("SearchAndRanking", "Search and ranking", "搜尋與排序"),
            ("LimitSearchResults", "Limit the number of search results", "限制搜尋結果數量"),
            ("MaximumSearchResults", "Maximum number of search results", "搜尋結果數量上限"),
            ("LimitSearchResultsHelp", "Showing fewer results can improve performance.", "減少顯示的結果數量可以提升效能。"),
            ("FrequentAppColumns", "Columns for frequently used apps", "常用應用程式欄數"),
            ("Permissions", "Permissions", "權限"),
            ("RunAsAdministrator", "Run as administrator", "以系統管理員身分執行"),
            ("RunAsAdministratorHelp", "Allows the Alt+Tab replacement to work when an elevated app is in focus. Restart Switcheroo after changing this setting.", "讓 Alt+Tab 替代功能在以系統管理員身分執行的應用程式取得焦點時也能使用。變更後請重新啟動 Switcheroo。"),
            ("Updates", "Updates", "更新"),
            ("UpdatesHelp", "This local build has no compatible update source, so it does not check for updates automatically.", "這個本機建置版本沒有相容的更新來源，因此不會自動檢查更新。"),
            ("BackupTab", "_Backup", "備份（_B）"),
            ("SettingsFiles", "Settings files", "設定檔"),
            ("Export", "Export", "匯出"),
            ("ExportHelp", "Create a new copy of saved settings, including pins, highlighting, and hotkeys. Unsaved changes are not included.", "複製已儲存的設定，包括釘選項目、醒目提示和快速鍵。未儲存的變更不會匯出。"),
            ("ExportButton", "Export…", "匯出…"),
            ("ReplaceSavedSettings", "Replace saved settings", "取代已儲存的設定"),
            ("ReplaceSavedSettingsHelp", "Import a settings file or restore the last good backup. Both take effect after you restart Switcheroo and keep this computer’s Run as Administrator setting.", "匯入設定檔或還原最近一份有效的備份。兩者都會在重新啟動 Switcheroo 後生效，並保留這部電腦的「以系統管理員身分執行」設定。"),
            ("ImportButton", "Import…", "匯入…"),
            ("RestoreBackup", "Restore last good backup", "還原最近一份有效的備份"),
            ("NoBackup", "There is no valid backup to restore.", "沒有可還原的有效備份。"),
            ("OK", "OK", "確定"),
            ("Cancel", "Cancel", "取消"),
            ("PinApplication", "Pin application", "釘選應用程式"),
            ("UnpinApplication", "Unpin application", "取消釘選應用程式"),
            ("PinWindow", "Pin this window", "釘選此視窗"),
            ("UnpinWindow", "Unpin this window", "取消釘選此視窗"),
            ("WindowAlias", "Edit window alias…", "編輯視窗別名…"),
            ("AliasPrompt", "Window alias (leave blank to clear)", "視窗別名（留空可清除）"),
            ("WindowShortcut", "Set window shortcut", "設定視窗快捷鍵"),
            ("ClearWindowShortcut", "Clear window shortcut", "清除視窗快捷鍵"),
            ("WindowInUse", "Assigned to a window", "已指派給視窗"),
            ("WindowEditFailed", "Could not update this window", "無法更新此視窗"),
            ("WindowEditDenied", "The window closed or access was denied.", "視窗已關閉或存取遭拒。"),
            ("AddFilter", "+ Filter", "+ 篩選"),
            ("FilterByApp", "Filter by application", "依應用程式篩選"),
            ("FilterByDesktop", "Filter by desktop", "依桌面篩選"),
            ("RemoveFilter", "Remove filter", "移除篩選條件"),
            ("FilterChoices", "Filter suggestions", "篩選建議"),
            ("ReadOnlySeeBackup", "Read-only · See Backup", "唯讀 · 請查看「備份」"),
            ("HighlightRed", "Highlight process with Red", "以紅色標示此處理程序"),
            ("HighlightOrange", "Highlight process with Orange", "以橙色標示此處理程序"),
            ("HighlightGreen", "Highlight process with Green", "以綠色標示此處理程序"),
            ("HighlightBlue", "Highlight process with Blue", "以藍色標示此處理程序"),
            ("HighlightPurple", "Highlight process with Purple", "以紫色標示此處理程序"),
            ("HighlightGold", "Highlight process with Gold", "以金色標示此處理程序"),
            ("HighlightCyan", "Highlight process with Cyan", "以青色標示此處理程序"),
            ("HighlightHotPink", "Highlight process with HotPink", "以亮粉紅色標示此處理程序"),
            ("HighlightTeal", "Highlight process with Teal", "以藍綠色標示此處理程序"),
            ("HighlightSilver", "Highlight process with Silver", "以銀色標示此處理程序"),
            ("RequiresAltTabReplacement", "Requires the Alt+Tab replacement. Open with search using ", "須啟用 Alt+Tab 替代功能。按 "),
            ("OrPressInSwitcher", ", or press ", " 可在開啟時直接搜尋，或按 "),
            ("InSwitcher", " in the switcher.", " 即可在切換器中搜尋。"),
            ("OpenSwitcherWith", "Open the switcher with ", "按住 "),
            ("HoldAltAppShortcutHelp", " and keep holding Alt. Tap an assigned letter or top-row digit to select or cycle through its windows; release Alt to switch.", " 開啟切換器，並繼續按住 Alt。按下已指派的字母或鍵盤上排數字鍵，可選取或循環瀏覽該應用程式的視窗；放開 Alt 即可切換。"),
            ("ChooseBeforeNotAssigned", "Choose ", "選取「"),
            ("ClearAssignmentHelp", " to clear a key. Assigning an app to another key moves it. Apps marked “not open” stay assigned and work once they open.", "」可清除按鍵指派。將應用程式指派至另一個按鍵時，原指派會一併移除。標示為「未開啟」的應用程式會保留指派，開啟後即可使用。"),
            ("AboutTitle", "About Switcheroo", "關於 Switcheroo"),
            ("AboutSummary", "A column-based Alt+Tab replacement for Windows.", "以欄位呈現視窗的 Windows Alt+Tab 替代工具。"),
            ("VersionPrefix", "Version ", "版本 "),
            ("ProjectOnGitHub", "View project on GitHub", "在 GitHub 檢視專案"),
            ("LicenseAndCredits", "License and credits", "授權與致謝"),
            ("License", "License", "授權條款"),
            ("GplTerms", "Switcheroo is free software: you can redistribute it and/or modify it under the terms of the GNU General Public License as published by the Free Software Foundation, either version 3 of the License, or (at your option) any later version.", "Switcheroo 是自由軟體；您可依自由軟體基金會發布的 GNU 通用公共授權條款第 3 版，或（由您選擇）任何更新版本，再散布及／或修改本軟體。"),
            ("GplWarranty", "Switcheroo is distributed in the hope that it will be useful, but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the GNU General Public License for more details.", "散布 Switcheroo 是希望它能發揮用途，但不提供任何保證，亦不包含適售性或特定用途適用性的默示保證。詳情請參閱 GNU 通用公共授權條款。"),
            ("GplCopy", "You should have received a copy of the GNU General Public License along with Switcheroo. If not, see ", "您應已隨 Switcheroo 收到一份 GNU 通用公共授權條款。若未收到，請參閱"),
            ("GnuLicenses", "GNU licenses", "GNU 授權條款"),
            ("GnuLicenseSentenceEnd", ".", "。"),
            ("OpenSourceCredits", "Open-source credits", "開放原始碼致謝"),
            ("ManagedWindowsApiCopyright", "Copyright © 2006 Michael Schier", "版權所有 © 2006 Michael Schier"),
            ("LgplLicense", "GNU Lesser General Public License (LGPL)", "GNU 較寬鬆通用公共授權條款（LGPL）"),
            ("PortableSettingsProviderCopyright", "Copyright © crdx", "版權所有 © crdx"),
            ("MitLicense", "The MIT License (MIT)", "MIT 授權條款（MIT）"),
            ("AboutClose", "_Close", "關閉（_C）"),
            ("ProcessHighlights", "Process highlights", "處理程序醒目提示"),
            ("HighlightIntro", "Give every window from the same app a color, a marker, or both.", "為同一應用程式的所有視窗套用顏色、標記，或兩者皆用。"),
            ("Rules", "Rules", "規則"),
            ("FirstRuleWins", "First matching rule wins.", "套用第一條符合的規則。"),
            ("HighlightPriority", "Highlight rules, highest priority first", "醒目提示規則，優先順序由高至低"),
            ("NeedsProcessName", "Needs process name", "需要處理程序名稱"),
            ("NoSavedRules", "No saved rules", "沒有已儲存的規則"),
            ("AddRuleButton", "_Add", "新增（_A）"),
            ("AddRule", "Add rule", "新增規則"),
            ("RemoveRuleButton", "_Remove", "移除（_R）"),
            ("RemoveSelectedRule", "Remove selected rule", "移除選取的規則"),
            ("MoveRuleUpButton", "_Up", "上移（_U）"),
            ("MoveSelectedRuleUp", "Move selected rule up", "上移選取的規則"),
            ("MoveRuleDownButton", "_Down", "下移（_D）"),
            ("MoveSelectedRuleDown", "Move selected rule down", "下移選取的規則"),
            ("RuleDetails", "Rule details", "規則詳細資料"),
            ("ProcessName", "_Process name", "處理程序名稱（_P）"),
            ("ProcessNameHelp", "Enter the exact process name without .exe. Case does not matter.", "輸入完整的處理程序名稱，不含 .exe，不區分大小寫。"),
            ("ProcessNameExample", "Exact name without .exe, such as explorer. Case does not matter.", "輸入完整名稱，不含 .exe，例如 explorer。不區分大小寫。"),
            ("OptionalRuleName", "_Name (optional)", "名稱（選填，_N）"),
            ("OptionalRuleNameHelp", "If left blank, the rule uses the process name.", "留空時，此規則會使用處理程序名稱。"),
            ("RuleColor", "_Color", "顏色（_C）"),
            ("RuleMarker", "_Marker", "標記（_M）"),
            ("Marker", "Marker", "標記"),
            ("MarkerHelp", "Type a short marker or choose one of the presets.", "輸入簡短標記，或選用其中一個預設標記。"),
            ("ClearMarker", "C_lear marker", "清除標記（_L）"),
            ("MarkerPresets", "Marker presets", "預設標記"),
            ("ChooseRule", "Choose a rule to edit", "選取要編輯的規則"),
            ("ChooseRuleHelp", "Select a saved rule or choose Add to start a new one.", "選取已儲存的規則，或選擇「新增」來建立規則。"),
            ("HighlightsClose", "Cl_ose", "關閉（_O）"),
            ("SaveChanges", "Save Changes", "儲存變更"),
            ("ImmediateRuleChanges", "Removing or reordering rules takes effect immediately.", "移除規則或調整順序會立即生效。"),
        };

        private static readonly Dictionary<string, string> StaticChinese =
            Strings.ToDictionary(entry => entry.English, entry => entry.Chinese, StringComparer.Ordinal);

        private static ResourceDictionary _appliedResources;
        private static string _language = "en";

        internal static event EventHandler Changed;

        // Call on the WPF dispatcher, after creating Application and before loading any windows.
        internal static void Apply(string language)
        {
            var normalized = string.Equals(language, "zh-TW", StringComparison.OrdinalIgnoreCase) ? "zh-TW" : "en";
            var resources = Application.Current?.Resources;
            bool languageChanged = _language != normalized;
            if (!languageChanged && ReferenceEquals(_appliedResources, resources))
                return;

            _language = normalized;
            if (resources != null)
            {
                bool chinese = _language == "zh-TW";
                // App-level entries survive Theme.Apply clearing MergedDictionaries.
                foreach (var (key, english, translation) in Strings)
                    resources[ResourcePrefix + key] = chinese ? translation : english;
            }

            _appliedResources = resources;
            if (languageChanged)
                Changed?.Invoke(null, EventArgs.Empty);
        }

        internal static string Get(string english)
        {
            if (_language != "zh-TW" || string.IsNullOrEmpty(english))
                return english;

            return RuntimeChinese.TryGetValue(english, out var translated)
                || MainChinese.TryGetValue(english, out translated)
                || StaticChinese.TryGetValue(english, out translated) ? translated : english;
        }
    }
}
