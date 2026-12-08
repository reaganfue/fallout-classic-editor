# 《異塵餘生 1、2》存檔與物品修改器・繁中整合包

一個 Windows 修改器支援兩代遊戲。在視窗上方切換 **Fallout** 與 **Fallout 2**，即可編輯對應的繁中 Community Edition 存檔、背包和自訂物品。首次安裝繁中時，請在同一個視窗選取該代專用的中文包。

## 下載與啟動

1. 登入可存取此私人專案的 GitHub 帳號，點 **Code → Download ZIP**。[下載完整專案 ZIP](https://github.com/reaganfue/fallout-classic-editor/archive/refs/heads/main.zip)
2. 在 Windows 對 ZIP 按右鍵選 **全部解壓縮**，選一個可寫入、方便保留的資料夾。
3. 進入解壓後含有本說明的資料夾，雙擊 **啟動修改器.cmd**。首次啟動會用 Windows 內建的 .NET Framework 編譯器建置修改器，之後直接開啟。兩份中文包都在下載檔裡。

## 依目前的安裝狀況開始

| 你要做的事 | 操作 |
| --- | --- |
| 已有繁中 CE，要改存檔 | 在上方選代別，核對「遊戲資料夾」，再於「存檔」選槽位。寫入前先關閉遊戲。 |
| 安裝或更新一代繁中 | 開「繁中安裝與說明」點一代，確認自動找到的 Steam 目錄。適用 App 38400、Build 300289。 |
| 安裝或更新二代繁中 | 在同一頁點二代，確認自動找到的 Steam 目錄。適用 App 38410、Build 303136。 |
| 設計或加入自訂裝備 | 在「物品設計」選模板，儲存設計後可套用到遊戲或加入指定存檔。 |

安裝腳本會讀取 Steam 登記的遊戲庫，包含其他磁碟上的遊戲。它會核對遊戲代別、Build 與安裝目錄，再顯示找到的路徑。確認安裝後，腳本會核對中文包 SHA-256、安裝並驗證檔案，再檢查 Steam 啟動設定。第一次設定可能關閉並重開 Steam。修改器讀取的繁中目錄分別是遊戲目錄下的 `Fallout_ZH_Hant` 和 `Fallout2_ZH_Hant`。

只裝中文包時，也可雙擊 `translations/fallout-1` 或 `translations/fallout-2` 裡的 **一鍵安裝繁中.cmd**。看到偵測出的遊戲目錄後輸入 `Y` 即可安裝。

以上入口共用同一支安裝腳本。在專案根目錄開啟 Windows PowerShell，執行 `.\scripts\Install-Translation.ps1 -Edition 1` 即會自動找到一代並安裝。二代將數字改為 `2`。只想查看找到的目錄時，加上 `-Action Locate`。

## 使用說明與隨附工具

- [整合使用說明](docs/整合使用說明.txt)涵蓋下載、安裝、編輯、驗證、還原及更新。也可從修改器直接開啟。
- [修改器完整操作](docs/使用說明.txt)說明背包、技能、特長、物品設計、刪除與存檔復原。
- 各代另附版本資訊、授權來源與原有的一鍵安裝步驟。[一代繁中包](translations/fallout-1/README_一鍵安裝.md) · [二代繁中包](translations/fallout-2/README_一鍵安裝.md)
- `extras/狗肉/` 收錄一代狗肉設定切換工具。`extras/物品設計範例/` 收錄兩代共五件裝備設計及使用方式。
- 兩代的繁中校訂背景可見[一代紀錄](docs/校訂/fallout-1.md)、[二代紀錄](docs/校訂/fallout-2.md)及[術語來源](docs/校訂/terminology.md)。
