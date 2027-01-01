# Switcheroo Desktops：建置、交付與驗證

## 程式版本

每次修改程式碼時，主動在同一組變更中遞增 `Switcheroo/Switcheroo.csproj` 的 `<Version>`；一般修改遞增最後一段。主視窗從組件讀取版本，不另維護顯示字串。

## 固定本機建置目錄

本機建置一律使用專案工作樹以外的 `C:\Users\baha\AppData\Local\SwitcherooDesktopsBuild`。每次重複使用同一個根目錄及固定子目錄：`portable\build` 放可攜版編譯產物、`portable\publish` 放可攜版發佈檔、`tests\build` 放測試編譯產物、`tests\probes` 放整合探針、`tests\results` 放測試結果、`tests\captures` 放測試截圖。使用 `--artifacts-path` 指定編譯產物目錄，避免在工作樹內產生 `bin`、`obj`；新版原地覆蓋舊產物，不依版本、分支、日期、時間戳、GUID 或測試次數建立目錄。乾淨建置也只清理對應的固定子目錄並在原處重建。

同一固定子目錄的建置、發佈與驗證應依序執行。發佈前只清空該次使用的固定發佈子目錄，避免把上次留下的檔案交付出去；重用編譯子目錄，加快增量建置。使用者設定、交付檔案及回復備份不放在可清空的建置目錄內。

## 在 Windows 建置可攜版

在 Windows PowerShell 使用 `global.json` 指定的 .NET 11 SDK。日常交付使用 Windows x64 Release 可攜版；它依賴目標電腦預裝的 .NET 11 Desktop Runtime（x64），不包含 .NET 執行階段。

```powershell
Set-Location -LiteralPath 'N:\MySource\project_github\Switcheroo-desktops-src'
$ErrorActionPreference = 'Stop'
$buildRoot = 'C:\Users\baha\AppData\Local\SwitcherooDesktopsBuild'
$publish = Join-Path $buildRoot 'portable\publish'
if (Test-Path -LiteralPath $publish) {
    Remove-Item -LiteralPath $publish -Recurse -Force
}

dotnet publish .\Switcheroo\Switcheroo.csproj -c Release -r win-x64 `
    --self-contained false -p:PortableBuild=true -p:UseAppHost=true `
    --artifacts-path (Join-Path $buildRoot 'portable\build') `
    '-p:DefaultItemExcludesInProjectFolder=bin/**%3Bobj/**' -o $publish
if ($LASTEXITCODE -ne 0) { throw "Switcheroo publish failed: $LASTEXITCODE" }
Copy-Item -LiteralPath .\LICENSE.txt -Destination $publish
```

`Installer\Build.ps1` 目前會建立 GUID 暫存目錄。需要在本機同時製作正式安裝程式與可攜 ZIP 時，先將腳本的暫存及封裝輸出改到固定根目錄下的 `installer\stage` 和 `installer\output`，再執行。腳本尚未調整時，日常本機交付使用上面的 `dotnet publish`。從封裝流程交付到 Dropbox 時，來源是 `switcheroo-portable.zip` 解壓後的完整內容，不是安裝版或 ZIP 本身。

## 每次成功建置後複製到 Dropbox

1. 每次成功建置 Switcheroo 可攜版後，將**本次**發佈資料夾的所有可攜程式檔案（含子目錄）複製到 `D:\Dropbox\switcheroo.net11`，讓 `switcheroo.exe` 直接位於該目錄。測試探針與中間產物不是交付檔案。建置失敗時保留現有版本。
2. 替換前確認目標版本已退出。若仍在執行，請使用者先從系統匣退出；不要強制中止程序或覆寫使用中的檔案。備份即將替換的程式檔，保留目標中的 `switcheroo.settings`、`switcheroo.settings.bak` 和其他使用者檔案；不要清空或鏡像整個目錄。
3. 複製後比對發佈與交付檔案的 SHA-256，並確認原有設定及備份未改變。若複製或比對失敗，恢復替換前的程式檔並回報；完成比對後才能回報已交付。編譯及發佈產物不納入 Git。

## 只驗證本次修改相關的案例

- 依本次差異選擇能覆蓋變更行為及直接受影響功能的案例。有測試篩選器就使用篩選器；不預設跑全套，也不跑無關案例。
- 需要 Windows 整合驗證時，在目前這台 Windows 桌面從專案根目錄建置探針。沿用上方的 `$buildRoot`，再依 [`tests/README.md`](tests/README.md) 只執行與變更相關的子命令；產物路徑以本節為準。使用探針的隔離設定，不修改使用中的設定。

  ```powershell
  $probeOutput = Join-Path $buildRoot 'tests\probes'
  dotnet build .\tests\Switcheroo.Probes.csproj -c Release `
      --artifacts-path (Join-Path $buildRoot 'tests\build') `
      '-p:DefaultItemExcludesInProjectFolder=bin/**%3Bobj/**' -o $probeOutput
  if ($LASTEXITCODE -ne 0) { throw "Switcheroo probe build failed: $LASTEXITCODE" }
  $probe = Join-Path $probeOutput 'Switcheroo.Probes.exe'
  ```

- 純文件變更只檢查文件，不觸發程式建置或 Dropbox 複製。回報本次執行的檢查、結果及未驗證的相關項目。
