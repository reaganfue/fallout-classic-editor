# 《異塵餘生 2》Steam 繁中補丁・第二次全量複核

在本整合包裡，雙擊此資料夾的「一鍵安裝繁中.cmd」即可。它與修改器共用同一支腳本，自動找到 Steam 安裝位置。核對顯示的路徑後輸入 Y 才會安裝。下方也保留單獨攜帶本代中文包時的用法。

適用於 Steam 版《Fallout 2》1.02d，App ID `38410`、Build `303136`。補丁以 Fallout 2 Community Edition 載入繁中文字型和文字，供本機私用。

## 直接在本資料夾安裝

關閉《Fallout 2》，登入 Steam，再雙擊「從此資料夾一鍵安裝繁中.cmd」。請讓同一版 ZIP、CMD 和 `install_from_backup.ps1` 放在一起。安裝器會從 Steam 遊戲庫尋找遊戲位置，安裝或更新後可回 Steam 按「開始遊戲」。

## 一鍵安裝與更新

1. 關閉遊戲。在 Steam 遊戲庫右鍵點選《Fallout 2》，選「管理」→「瀏覽本機檔案」，找到有 `fallout2.exe` 的遊戲根目錄。
2. 把 `一鍵安裝繁中.cmd` 和 `Fallout_2_ZH-Hant_Steam-303136.zip` 一起放進該目錄。若已將新版 ZIP 完整解壓至根目錄，也可以直接使用解壓後的同名入口。
3. 雙擊根目錄的 `一鍵安裝繁中.cmd`。安裝器會核對 SHA-256、安裝或升級補丁，然後設定 Steam App `38410` 的繁中啟動路由。Windows 如果顯示 UAC，依畫面確認檔案與目的地後繼續。
4. 安裝完成後，回 Steam 收藏庫按「開始遊戲」。安裝器同時選定「執行 Fallout 2」為預設模式。也能從遊戲根目錄執行 `Launch_Fallout2_ZH_Hant.cmd`。

第一次設定啟動路由前，請登入要遊玩的 Steam 帳戶，並結束其他 Steam 遊戲。需要寫入啟動選項時，安裝器會先正常關閉 Steam，寫完後再重新開啟。同版重跑會驗證現有檔案，已正確設定的啟動路由可直接沿用。

繁中版的存檔位於 `Fallout2_ZH_Hant/data/SAVEGAME`，設定檔位於同一繁中目錄下的 `fallout2.cfg` 與 `f2_res.ini`。首次執行繁中版時會建立缺少的設定檔。更新和還原都會保留現有的存檔和設定。

繁中版預設為無邊框全螢幕視窗，並將 4:3 畫面置中。若沿用舊的 `f2_res.ini`，在 `[MAIN]` 加上 `WINDOWED_FULLSCREEN=1`，同時保留 `WINDOWED=1`。將 `WINDOWED_FULLSCREEN` 改回 `0`，下次啟動即使用一般視窗。

## 驗證、舊版升級與還原

在解壓後的 `Fallout_2_ZH-Hant` 子資料夾中執行 `驗證漢化安裝.cmd`，可核對已登記補丁、Steam 原版和種子檔案，以及目前帳戶的繁中啟動路由。舊版有安裝紀錄時，可以直接執行新版安裝器升級。

升級會保留可用舊版 SHA-256 核對的附加自訂物品紀錄。自訂訊息 ID 與新版相撞，或本機直接改動既有物品譯文時，安裝器會停止並指出檔案，原檔可供備份和人工合併。

還原前請關閉遊戲，再執行 `還原安裝前備份.cmd`。工具會恢復先前的 Steam 啟動選項，移除雜湊相符的受管理補丁檔，並將有自訂物品的完整 `pro_item.msg` 另存於遊戲根目錄。若 Windows 通知寫入權限不足，請以系統管理員身分執行還原入口。

根目錄的英文字母安裝入口為 `Install_Fallout2_ZH-Hant.cmd`。若補丁解壓在遊戲目錄外，可用 `-GameDir` 指定 Steam 顯示的遊戲根目錄。驗證和還原的 PowerShell 腳本也接受這個參數。

```powershell
powershell.exe -NoProfile -File .\install.ps1 -GameDir 'D:\SteamLibrary\steamapps\common\Fallout 2'
```

## 文字與引擎來源

本版逐筆核對 Steam 原文、現行譯文與實際顯示用途，涵蓋對話、玩家選項、任務與日誌、世界地圖、道具、角色介面、戰鬥訊息、字幕、署名及語錄。能可靠辨識的介面圖像、導航牌和場景招牌也有繁中圖檔。原版配音沿用 Steam 版。

過場畫面中的可辨識字卡另有繁中畫面字幕。製作群影片啟用字幕時，職銜和場景標語放在畫面上方，旁白位於下方。此雙區字幕只適用於核對過的 Steam 原版製作群影片。

舊譯基礎來自英特衛繁中版及 NovaRain 的補修。 [NovaRain 的繁中語言包](https://github.com/NovaRain/FO2_UPU_TChinese)

執行檔以 Sonilyan 的 Fallout 2 Community Edition TrueType 分支為基礎，自行編譯 Windows x64 版，整合 UTF-8 換行、字幕、角色介面行高與內嵌提示的繁中修訂。CE 與依賴授權在 `licenses/`。開場宣傳片與油輪過場的時間碼及英文對照採用 RPU v2.4.34。 [引擎原始碼](https://github.com/sonilyan/fallout2-ce/tree/83a61188c42a8fc4a5f25e8a75830c520f0f23c1) · [開場字幕](https://github.com/BGforgeNet/Fallout2_Restoration_Project/blob/2c5aff7c413271236e030d302c44cf006637e034/data/text/english/cuts/intro.sve) · [油輪字幕](https://github.com/BGforgeNet/Fallout2_Restoration_Project/blob/2c5aff7c413271236e030d302c44cf006637e034/data/text/english/cuts/tanker.sve)

## 2026-12-05 再次全量複核

以同日維基術語校訂版為基線，再次對照原版英文與腳本，修正玩家選項串錯、任務條件與數量漏譯、混入遊戲畫面的校稿註記，以及戰鬥提示。招牌上的奴隸販子公會、大瓦那明球礦坑與對話用名同步。吉茲莫旋轉招牌依各角度改繪，保留遊戲原始動畫。
