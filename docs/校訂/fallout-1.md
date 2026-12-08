# 《異塵餘生 1》繁體中文校訂

校訂版以 Windows 的 Steam《異塵餘生》1.2 為基線，App ID 為 `38400`，核對的 Build ID 為 `300289`。本頁記錄譯名、相容版本和驗證方式。校訂版的一鍵安裝封包供原作者本機使用。 [Steam 遊戲頁面](https://store.steampowered.com/app/38400/Fallout/)

## 校訂內容

- 以一代原文和 Fallout 中文維基核對地名、派系和任務。用詞涉及兩代時，參照英特衛 1999 年的《異塵餘生 2》繁體中文修正資料。 [Fallout 中文維基](https://fallout.fandom.com/zh/wiki/異塵餘生?variant=zh-tw) · [英特衛修正資料封存](https://github.com/NovaRain/FO2_UPU_TChinese/tree/870bcaa58c0d6a4ad46a0dd2da57540425e60ad2/Resources/patch_orig)
- 地圖區分「大汗幫」與「大汗幫營地」。校訂涵蓋人物、藥品與道具等用詞，也修正把淨水晶片誤當飲水的選項，並更新 15 號避難所插圖的公司名稱。詞語在派系名稱、泛稱和對話裡有不同指涉時，按場景選用。

## 核對版本與顯示

1. 從 Steam 遊戲庫的「管理 → 瀏覽本機檔案」開啟遊戲根目錄。Windows Steam 版的遊戲執行檔為 `FALLOUTW.EXE`。
2. 如已有本機繁中安裝，遊戲設定與存檔分別可在 `Fallout_ZH_Hant/fallout.cfg`、`Fallout_ZH_Hant/f1_res.ini` 和 `Fallout_ZH_Hant/data/SAVEGAME` 找到。測試前先用獨立資料夾保留存檔及設定。
3. 在本機校訂版檢查世界地圖的派系與地點稱呼，以及尋找淨水晶片的對話選項。回報時附上角色、場景、分支與畫面文字，並指出畫面是主選單、地圖、字幕或對話。

校訂版的封包校驗、隔離安裝、升級、重跑和還原已有離線紀錄，共核對 883 個受管理安裝檔案，並確認測試存檔、設定與 4 筆自訂物品保留。實際 Steam 啟動路徑與遊戲畫面仍需用實機確認。

## 引擎與舊譯來源

本機校訂版的相容引擎以 MyuriRose 的 Fallout Community Edition 分支為基礎，舊譯參考 freanocank 彙整的譯文。上游引擎及文字來源分別查看各版本的授權條件。 [引擎基線](https://github.com/MyuriRose/fallout1-ce-chs/tree/fa93c441126934d86c4b6516b3d6d64ce6d282e7) · [引擎授權](https://github.com/MyuriRose/fallout1-ce-chs/blob/fa93c441126934d86c4b6516b3d6d64ce6d282e7/LICENSE.md) · [社群中文底稿](https://github.com/freanocank/fallout1-ce-chs-localized/tree/8305b78024395988e6d0e62437448c3ed76b9e7e)

[回專案首頁](../../README.md)
