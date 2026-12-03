# Fallout 存檔與物品編輯器

這是 Windows 上的獨立存檔與物品編輯器，支援《Fallout》和《Fallout 2》的繁體中文 Community Edition。可切換兩代遊戲、修改存檔與背包，並設計、套用和移除自訂武器、防具及彈藥。移除已套用項目時會檢查存檔和地圖引用並保留已發出的 PID。

## 建置與還原

在 Windows PowerShell 開啟專案目錄並執行 `.\build.ps1`。工具會使用 Windows 的 .NET Framework C# 編譯器，並在 `dist` 產生「Fallout存檔與物品編輯器-刪除功能版.exe」。編譯輸出可攜，不需外部啟動器。

遊戲、繁中 CE、個人物品專案 JSON 和遊戲存檔由本機安裝或備份提供。還原時先備妥相配的 CE、MOD 和專案 JSON，再依使用說明套用。

- [繁體中文使用與重灌說明](docs/使用說明.txt)
