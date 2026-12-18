using System.Collections.Generic;

namespace Switcheroo
{
    internal static partial class UiStrings
    {
        private static readonly Dictionary<string, string> MainChinese = new()
        {
            ["Cycle windows of the active app"] = "循環切換目前程式的視窗",
            ["Hold left Alt to cycle. Add Shift to go back."] = "按住左 Alt 循環切換，加按 Shift 反向選取。",
            ["The same-app shortcut and its Shift variant must differ from the activation shortcut."] = "同程式切換快速鍵及其加按 Shift 的組合都不能與啟動快速鍵相同。",
            ["Another program uses the same-app shortcut or its Shift variant. Choose another key or disable it."] = "其他程式已使用同程式切換快速鍵或其加按 Shift 的組合。請選擇其他按鍵或停用此功能。",
            ["Move {0} windows"] = "移動 {0} 個視窗",
            ["Close {0} windows"] = "關閉 {0} 個視窗",
            ["Clear selection"] = "清除選取",
            ["Undo move"] = "復原移動",
            ["Bring here"] = "移到目前桌面",
            ["Bring {0} windows here"] = "將 {0} 個視窗移到目前桌面",
            ["Already here: {0} · Failed: {1}"] = "已在目前桌面：{0} · 失敗：{1}",
            ["Desktop unavailable. Moved: {0} · Failed: {1}"] = "無法確認桌面。已移動：{0} · 失敗：{1}",
            ["Moved: {0} · Failed: {1}"] = "已移動：{0} · 失敗：{1}",
            ["Restored: {0} · Failed: {1}"] = "已復原：{0} · 失敗：{1}",
            ["Closed: {0} · Failed: {1}"] = "已關閉：{0} · 失敗：{1}",
            ["No adjacent desktop. Moved: {0} · Failed: {1}"] = "沒有相鄰的桌面。已移動：{0} · 失敗：{1}",
            ["Could not save highlight rules"] = "無法儲存醒目提示規則",
            ["Switcheroo settings recovery"] = "Switcheroo 設定復原",
            ["Open Options for recovery actions."] = "請開啟「選項」進行復原。",
            ["The current hotkey for activating Switcheroo is in use by another program."] = "目前用來啟動 Switcheroo 的快速鍵已被其他程式使用。",
            ["You can change the hotkey by right-clicking the Switcheroo icon in the system tray and choosing 'Options'."] =
                "若要變更快速鍵，請在系統匣的 Switcheroo 圖示上按右鍵，然後選擇「選項」。",
            ["Hotkey already in use"] = "快速鍵已被使用",
            ["Failed to start Windows Explorer: {0}"] = "無法啟動 Windows 檔案總管：{0}",
            ["Unable to find executable path for {0}"] = "找不到 {0} 的執行檔路徑",
            ["Failed to start new instance of {0}: {1}"] = "無法啟動 {0} 的新執行個體：{1}",
            ["Switcheroo++ Started"] = "Switcheroo++ 已啟動",
            ["Switcheroo Started"] = "Switcheroo 已啟動",
            ["No activation shortcuts configured. Use Options to configure."] = "尚未設定啟動快速鍵，請在「選項」中設定。",
            ["Press {0} to activate"] = "按 {0} 啟動",
            [" or "] = " 或 ",
            ["Could not change pinned applications"] = "無法變更已釘選的應用程式",
            ["Failed to copy to clipboard: {0}"] = "無法複製到剪貼簿：{0}",
            ["Unable to determine the executable path for this window."] = "無法判斷此視窗的執行檔路徑。",
            ["Failed to open file location: {0}"] = "無法開啟檔案位置：{0}",
        };
    }
}
