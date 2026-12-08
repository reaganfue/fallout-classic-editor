# 《異塵餘生 1、2》存檔與物品修改器・繁中整合包

在視窗上方選擇 **Steam／GOG** 和 **Fallout／Fallout 2**。存檔、物品設計與繁中安裝都使用目前選定的平台和代別。

## 下載與啟動

1. 在專案首頁點 **Code → Download ZIP**，或直接[下載完整專案 ZIP](https://github.com/reaganfue/fallout-classic-editor/archive/refs/heads/main.zip)。
2. 在 Windows 對 ZIP 按右鍵選 **全部解壓縮**，選一個可寫入、方便保留的資料夾。
3. 進入解壓後含有本說明的資料夾，雙擊 **啟動修改器.cmd**。首次啟動會用 Windows 內建的 .NET Framework 編譯器建置修改器，之後直接開啟。兩份中文包都在下載檔裡。

## 安裝繁中與載入存檔

1. 選好遊戲平台和代別，開啟「繁中安裝與說明」。
2. 按「安裝繁中…」，核對找到的原版目錄。同一平台找到多份時，請先選要安裝的那一份，再確認。
3. 安裝完成後回「存檔」，核對繁中目錄並選擇存檔槽。也可以按「重新偵測」或「瀏覽」選擇該平台的繁中 CE 子資料夾。

Steam 所用的基準為一代 App 38400、Build 300289，二代 App 38410、Build 303136。GOG 版支援由 Galaxy 或離線安裝程式安裝的英文版。安裝前會驗證本機原版檔案。中文包會核對 SHA-256。Steam 啟動設定可能需要重開 Steam。

兩代的繁中子目錄是 `Fallout_ZH_Hant` 與 `Fallout2_ZH_Hant`，各自在 `data/SAVEGAME` 讀寫繁中 CE 存檔。同代的物品設計共用專案。GOG 的存檔與套用物品備份位於 `備份/GOG`。

也可用各代資料夾裡的「一鍵安裝繁中.cmd」。找到多份時先選序號，核對平台及完整路徑後輸入 `Y` 安裝，按 Enter 取消。命令列用法見整合使用說明。

## 在 GOG Galaxy 按「遊玩」啟動繁中

一代使用 `Launch_Fallout_ZH_Hant.exe`，二代使用 `Launch_Fallout2_ZH_Hant.exe`。這兩個檔案會由 GOG 繁中安裝準備到所選遊戲的根目錄。已有繁中時，可在 GOG 模式按「準備 Galaxy 啟動檔…」。

在 Galaxy 裡選擇對應遊戲，依序開啟「管理安裝 → 設定 → 功能 → 自訂執行檔／引數」，新增該代啟動檔並設為預設。兩代各設定一次。要恢復原版時，先在 Galaxy 將原版項目設回預設，再還原繁中補丁。 [GOG 官方啟動設定](https://support.gog.com/hc/en-us/articles/360013424697-How-to-set-Launch-parameters-for-game)

GOG 一、二代的安裝、驗證、還原與啟動檔已在隔離副本測試。Galaxy 內的「遊玩」仍待實際 GOG 帳戶和遊戲驗證。

## 使用說明與隨附工具

- [整合使用說明](docs/整合使用說明.txt)涵蓋下載、安裝、編輯、驗證、還原及更新。也可從修改器直接開啟。
- [修改器完整操作](docs/使用說明.txt)說明背包、技能、特長、物品設計、刪除與存檔復原。
- 各代另附版本資訊、授權來源與原有的一鍵安裝步驟。[一代繁中包](translations/fallout-1/README_一鍵安裝.md) · [二代繁中包](translations/fallout-2/README_一鍵安裝.md)
- `extras/狗肉/` 收錄一代狗肉設定切換工具。`extras/物品設計範例/` 收錄兩代共五件裝備設計及使用方式。
- 兩代的繁中校訂背景可見[一代紀錄](docs/校訂/fallout-1.md)、[二代紀錄](docs/校訂/fallout-2.md)及[術語來源](docs/校訂/terminology.md)。

## 開源授權

本專案原創的修改器與安裝工具程式碼採用 [MIT 授權](LICENSE)，涵蓋 `src/`、`scripts/`、`build.ps1` 和 `啟動修改器.cmd` 中的原創程式碼。

隨附的繁中翻譯、字型與 Community Edition 引擎各自適用原有條款及署名。來源與授權資訊見[一代繁中包說明](translations/fallout-1/README_一鍵安裝.md)與[二代繁中包說明](translations/fallout-2/README_一鍵安裝.md)。
