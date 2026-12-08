# 《異塵餘生 2》繁體中文校訂

校訂版以 Windows 的 Steam《異塵餘生 2》1.02d 為基線，App ID 為 `38410`，核對的 Build ID 為 `303136`。本頁記錄文字範圍、來源與核對方式。校訂版的一鍵安裝封包供原作者本機使用。 [Steam 遊戲頁面](https://store.steampowered.com/app/38410/Fallout_2/)

## 校訂內容

- 以 Steam 英文原文、遊戲腳本及畫面用途核對繁中對話、玩家選項、任務、日誌、戰鬥提示、地圖、物品和介面。再次複核包含任務條件、數量、選項對應與校稿註記的修正。
- 對照場景招牌和對話裡的奴隸販子公會、大瓦那明球礦坑等譯名；吉茲莫的旋轉招牌分別核對各角度。原版製作群影片啟用字幕時，上方顯示職銜或場景標語，下方顯示旁白。此版的開場及油輪過場時間碼也有來源紀錄。 [開場時間碼](https://github.com/BGforgeNet/Fallout2_Restoration_Project/blob/2c5aff7c413271236e030d302c44cf006637e034/data/text/english/cuts/intro.sve) · [油輪過場時間碼](https://github.com/BGforgeNet/Fallout2_Restoration_Project/blob/2c5aff7c413271236e030d302c44cf006637e034/data/text/english/cuts/tanker.sve)

## 核對版本與顯示

1. 從 Steam 遊戲庫的「管理 → 瀏覽本機檔案」開啟遊戲根目錄。Windows Steam 版的遊戲執行檔為 `fallout2.exe`。
2. 如已有本機繁中安裝，存檔位於 `Fallout2_ZH_Hant/data/SAVEGAME`。`fallout2.cfg` 和 `f2_res.ini` 位於同一繁中目錄。升級測試前可將這些檔案另存至獨立資料夾。
3. 核對時先確認遊戲版本、字幕是否啟用，以及進入場景的分支。遇到選項串錯、任務數量或招牌用詞有出入，可記下角色、地點與畫面文字，讓校訂能對應到正確資源。

本機版本的說明涵蓋安裝、驗證與還原流程。遊戲內文字、字幕和動態招牌可按前述場景重現，並分別記錄所測版本及結果。

## 引擎與舊譯來源

舊譯基於英特衛繁中版及 NovaRain 補修。NovaRain 的語言包有自己的安裝條件，請以該上游文件為準。本機校訂版採用 Sonilyan 的 Fallout 2 Community Edition TrueType 分支作為引擎基礎。 [NovaRain 繁中語言包](https://github.com/NovaRain/FO2_UPU_TChinese) · [引擎基線](https://github.com/sonilyan/fallout2-ce/tree/83a61188c42a8fc4a5f25e8a75830c520f0f23c1) · [引擎授權](https://github.com/sonilyan/fallout2-ce/blob/83a61188c42a8fc4a5f25e8a75830c520f0f23c1/LICENSE.md)

[回專案首頁](../../README.md)
