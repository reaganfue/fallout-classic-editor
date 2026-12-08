# Fallout 1 Steam 繁體中文補丁

在本整合包裡，雙擊此資料夾的「一鍵安裝繁中.cmd」即可。它與修改器共用同一支腳本，自動找到 Steam 安裝位置。核對顯示的路徑後輸入 Y 才會安裝。下方也保留單獨攜帶本代中文包時的用法。

適用於 Steam 版《Fallout》1.2，App ID `38400`，Steam build `300289`。此補丁使用 Fallout Community Edition，供本機私用。

## 一鍵安裝與更新

1. 在 Steam 遊戲庫右鍵點選《Fallout》，依序開啟「管理」和「瀏覽本機檔案」，找到有 `FALLOUTW.EXE` 的遊戲根目錄。
2. 把下載的 `一鍵安裝繁中.cmd` 和 `Fallout_1_ZH-Hant_Steam-300289.zip` 一起放在該目錄。也可直接將 ZIP 完整解壓到遊戲根目錄，使用解壓後在根目錄看到的同名入口。
3. 雙擊根目錄的 `一鍵安裝繁中.cmd`。它會解壓、安裝或升級遊戲文字，核對雜湊，並將 Steam App 38400 設為使用同一個繁中入口。Windows 檔案夾需要寫入權限時會顯示 UAC，請依畫面核可。
4. 看見安裝驗證完成後，回 Steam 收藏庫點「開始遊戲」，若有啟動模式選單，可選一般的 Fallout。

若 Steam 尚未登入過，請先登入要遊玩的帳戶。安裝器只設定當前帳戶或最近使用的 Steam 帳戶。需要首次設定 Steam 啟動選項時，安裝器會等 Steam 正常關閉，更新該遊戲的選項後重新開啟 Steam。已有正確路由時，Steam 會繼續運作。請在其他 Steam 遊戲結束後執行安裝。

繁中版的設定檔位於 `Fallout_ZH_Hant/fallout.cfg` 和 `Fallout_ZH_Hant/f1_res.ini`，存檔位於 `Fallout_ZH_Hant/data/SAVEGAME`。預設採用無邊框全螢幕視窗及 4:3 畫面。想改為一般視窗，可在 `f1_res.ini` 的 `[MAIN]` 將 `WINDOWED_FULLSCREEN` 改成 `0`。

此包包含已做全篇英中對照與語境校訂的繁中版。內容涵蓋主選單、角色介面、傳記、對話、物品與字幕。戰鬥記錄、檢視、對話回顧與人物欄使用繁中顯示名稱。

本版另校訂游標指向物件、角色和遺骸時的提示，並檢查角色與場景腳本各自顯示的描述。技能快捷選單和狀態提示採用「潛行」，技能快捷選單的開鎖名稱採用「開鎖」。

## 2026-12-05 專有名詞校訂

這版依 Fallout 中文維基的一代資料核對地名、派系和角色，並用英特衛 1999 年《異塵餘生 2》繁中修正檔對照兩代共用術語。
地圖沿用「大汗幫」和「大汗幫營地」。統一「坦蒂」、「墨菲斯」、「天啟追隨者」、「利刃幫」及藥品用名。三筆把淨水晶片誤當飲水的選項已修正，15 號避難所插圖同步採用「避難所科技公司」。

[Fallout 中文維基一代資料](https://fallout.fandom.com/zh/wiki/異塵餘生?variant=zh-tw) · [英特衛修正檔原始說明封存](https://github.com/NovaRain/FO2_UPU_TChinese/blob/870bcaa58c0d6a4ad46a0dd2da57540425e60ad2/Resources/patch_orig/p-read.txt#L17-L23)

可用此版一鍵安裝器升級原繁中版。隔離升級測試使用安裝器本身，玩家存檔與設定沿用既有安裝流程。

## 2026-12-05 台灣口語全量複核

系統提示、角色對話、頭頂文字與戰鬥播報均按遊戲中的實際用途逐筆校訂。角色對話依說話者、人物關係與選項的後續反應整理。系統文字交代動作有沒有成功，戰鬥旁白保留角色指涉、傷勢、戰鬥效果及原作的黑色幽默。

| 文字類型 | 已逐筆複核欄位 | 修訂 |
| --- | ---: | ---: |
| 系統文字 | 10,029 | 1,544 |
| 角色對話 | 21,367 | 5,861 |
| 頭頂文字 | 6,346 | 2,553 |
| 戰鬥播報 | 632 | 186 |

五處門鎖狀態提示統一為「門鎖已經打開了。」世界地圖和確實指涉該幫派的劇情均採用「大汗幫」。

## 狗肉免傷

入隊且存活的狗肉具有 999 點生命值、20 點回合行動點、全部傷害抗性與毒素及輻射抗性 100%，同時啟用免傷與防止致死效果。咬擊採原版的 1–11 點基礎傷害，每口 3 AP。傷害加成及對手防禦依原版規則計算。

此功能預設開啟，現有存檔中的活狗肉可直接套用。若要切回原版數值，先關閉遊戲，在 `Fallout_ZH_Hant/fallout.cfg` 的 `[system]` 區段將 `dogmeat_super` 設為 `0`，再從 Steam 重新啟動。重新啟用時設回 `1`。免傷時顯示的 999 HP 由引擎在執行中提供，存檔仍使用狗肉原有的生命值。

## 驗證與還原

如需另行驗證或還原，將 ZIP 解壓後，從其中的 `Fallout_1_ZH-Hant` 子資料夾執行 `驗證漢化安裝.cmd` 或 `還原安裝前備份.cmd`。還原前請關閉遊戲。還原工具會恢復 Steam 的先前路由，移除已登記的補丁檔案並保留存檔與設定。安裝器會保存已確認的附加物品文字，遇到無法安全合併的自訂檔案會顯示路徑供核對。

ASCII 安裝入口為 `Install_Fallout1_ZH-Hant.cmd`。若補丁置於其他資料夾，可以用 `-GameDir` 指定含 `FALLOUTW.EXE` 的正式遊戲目錄。

```powershell
powershell.exe -NoProfile -File .\install.ps1 -GameDir 'D:\SteamLibrary\steamapps\common\Fallout'
```

## 來源

此執行檔由 MyuriRose 的 Fallout Community Edition 中文版原始碼自行建置，並修改 GBK 訊息解析、項目符號及中英文混排。原始碼版本為 `fa93c441126934d86c4b6516b3d6d64ce6d282e7`，授權聲明在 `licenses/`。補丁搭配你本機的 Steam 遊戲資料執行。 [引擎原始碼](https://github.com/MyuriRose/fallout1-ce-chs/tree/fa93c441126934d86c4b6516b3d6d64ce6d282e7)

舊版譯文之一由 freanocank 彙整，本次保留來源署名供對照。中文字型使用 Noto Sans TC，OFL 授權隨字型附上。 [社群中文底稿](https://github.com/freanocank/fallout1-ce-chs-localized/tree/8305b78024395988e6d0e62437448c3ed76b9e7e)
