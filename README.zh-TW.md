# Switcheroo Desktops

[English](README.md) · **繁體中文** · Windows x64 · `main` 版本 **9.3.1.102**

想找某個視窗，卻忘了開在哪個虛擬桌面？按 **Alt+Space**，輸入部分視窗標題或應用程式名稱，再按 **Enter** 就能切換過去。想留在目前桌面，則按 **Ctrl+Enter** 把視窗移過來。

![Switcheroo 深色介面，兩欄分別顯示兩個虛擬桌面，Atlas 筆記已釘選，Orbit 設計審查視窗已選取](icons/switcheroo-desktops.png)

*9.3.1.102 版的示範視窗。擷取環境無法辨識目前的 Windows 桌面，因此圖中的「目前桌面」與「其他桌面」按鈕暫時無法使用。*

## 開始使用

先到[此分支專案的發行頁面](https://github.com/bahayang2/Switcheroo-desktops/releases)查看是否有需要的版本。若尚未提供安裝檔，可[從原始碼建置](#從原始碼建置)。

| Windows x64 版本 | 使用方式 |
| --- | --- |
| 安裝版 | 執行安裝程式，已內含 .NET 執行階段。 |
| 可攜版 ZIP | 先安裝 [.NET 11 桌面執行階段（x64）](https://dotnet.microsoft.com/download/dotnet/11.0)，完整解壓縮後執行 `switcheroo.exe`。 |

升級可攜版時，先從系統匣退出 Switcheroo，再將新版解壓縮到空資料夾。若舊版有 `switcheroo.settings` 和 `switcheroo.settings.bak`，請一併複製到新資料夾。其餘檔案與子資料夾請保留新版的完整內容。

在系統匣圖示按右鍵，開啟「**選項**」。在「**外觀**」可切換繁體中文或英文，並選擇淺色、深色或跟隨系統。預設保留 Windows 原生的 Alt+Tab；若要改用 Switcheroo，請到「**操作**」勾選「**取代 Windows Alt+Tab 視窗切換器**」，也可在這裡變更啟動快速鍵。

啟用替代功能後，`Alt+Tab` 在 Caps Lock 關閉時選取下一個視窗，開啟時選取上一個。按住 Alt 期間切換 Caps Lock，下一次按 Tab 就會改變方向。`Alt+Shift+Tab` 一律選取上一個視窗。

## 搜尋視窗

以上圖為例，輸入 `atlas agenda` 就能找到 **Atlas — Conference agenda**。關鍵字不必依照標題順序輸入，也可以比對視窗別名和處理程序名稱。

| 輸入內容 | 搜尋結果 |
| --- | --- |
| `"design review" -draft` | 包含完整片語「design review」，但不含「draft」的視窗 |
| `app:chrome desktop:2` | 第二個桌面上的 Chrome 視窗 |
| `desktop:"Work projects" is:pinned` | 名為「Work projects」的桌面上已釘選的視窗 |
| `desktop:other is:minimized` | 其他桌面上已最小化的視窗 |
| `monitor:2 is:restored` | 第 2 台螢幕上未最小化的視窗，包含已最大化的視窗 |
| `.report` | 只在前景應用程式的視窗中搜尋「report」 |

按 **F4** 選擇篩選條件。要保留條件、只替換關鍵字，按 **Ctrl+L**。
按 **Ctrl+S** 儲存搜尋，輸入 `@` 叫出已儲存的搜尋，或按 **Ctrl+Shift+S** 管理清單。
即使儲存了搜尋，`desktop:current` 和 `desktop:other` 仍會以每次開啟面板時所在的桌面為準。

## 快速鍵

| 按鍵 | 功能 |
| --- | --- |
| **Alt+Space** | 使用預設快速鍵開啟面板 |
| **左 Alt + 反引號鍵** | 面板關閉時，循環切換目前應用程式的視窗；加按 **Shift** 可反向切換 |
| **F1** / **F2** / **F3** | 顯示說明／切換雙行標題／移至搜尋框 |
| **F4** / **F5** | 開關篩選選單／重新整理視窗清單 |
| **Tab** / **Shift+Tab** | 依搜尋排名選取下一筆／上一筆 |
| **Ctrl+End** | 顯示目前搜尋的全部結果 |
| **Ctrl+1** … **Ctrl+9**、**Ctrl+0** | 直接切換到第 1 至 9 筆或第 10 筆結果 |
| **Alt+←** / **Alt+→** | 選取相鄰的桌面欄位 |
| **Enter** / **Ctrl+Enter** | 切換到選取的視窗／把視窗移到目前桌面 |
| **Shift+F10** / **Ctrl+W** | 開啟視窗操作選單／關閉選取的視窗 |
| **Ctrl+G** | 啟用群組功能後，展開或收合應用程式群組 |
| **F7** | 暫停或恢復預覽，僅限這次開啟面板期間 |
| **F8** | 隱藏或還原視窗標題，應用程式名稱仍會顯示 |
| **Esc** | 關閉面板，不切換視窗 |

## 整理桌面

- **應用程式快速鍵：** 啟用 Alt+Tab 替代功能後，在「選項 → 應用程式快速鍵」指派數字或字母。用 Alt+Tab 開啟面板，按住 Alt 並重複按指定鍵，就能輪流選取該程式的視窗。啟用「放開 Alt 時切換」後，放開 Alt 即可切換。
- **群組與標記：** 開啟「群組視窗」，讓每個桌面上的同一程式只佔一列。搜尋時仍會列出個別視窗。在視窗列按右鍵，可釘選整個程式或單一視窗、設定視窗別名，或用顏色、表情符號和文字標記程式。單一視窗的釘選與別名會在視窗或 Switcheroo 關閉後失效。
- **批次移動或關閉：** 在同一桌面欄內按住 Ctrl 逐一點選，或按住 Shift 選取範圍，再按右鍵操作。移動視窗不會切換桌面。若要「復原移動」，請保持面板開啟並在 8 秒內操作。批次關閉前請先確認清單。
- **分享畫面：** 只想暫停縮圖時按 **F7**，不會改變預覽設定。按 **F8** 可遮蔽標題，並隱藏別名、已儲存的搜尋和預覽。應用程式名稱仍會顯示，分享前請先檢查畫面。

能否移動其他應用程式的視窗，取決於 Windows 11 組建版本和目標視窗。若無法移動，請按 **Win+Tab** 開啟工作檢視。

## 從原始碼建置

在 Windows 安裝 [global.json](global.json) 指定的 .NET 11 SDK，然後在專案根目錄執行：

```powershell
dotnet build .\Switcheroo.sln -c Release
dotnet test .\Switcheroo.sln -c Release --no-build
```

若要產生可攜版 ZIP 和安裝程式，請在 Windows PowerShell 執行 `.\Installer\Build.ps1`，輸出位置為 `Installer\Output`。需要實際桌面環境的檢查，請參閱 [Windows 整合驗證說明](tests/README.md)。

## 致謝與授權

本專案衍生自 [angeldgm/Switcheroo-desktops](https://github.com/angeldgm/Switcheroo-desktops)，延續 [Christopher Özbek 的 Switcheroo++](https://github.com/coezbek/Switcheroo) 和 [Regin Larsen 的 Switcheroo](https://github.com/kvakulo/Switcheroo)。原作者為 James Sulak。

著作權 © 2009–2010 James Sulak、2014–2015 Regin Larsen。採用 [GNU GPL 第 3 版或後續版本](LICENSE.txt) 授權，不提供任何擔保。
