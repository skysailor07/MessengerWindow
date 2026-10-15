# MessengerWindow

非官方的 Windows Messenger 聊天視窗。使用 Microsoft Edge WebView2 載入官方 Facebook 訊息網頁，開窗時連線同步，關閉或最小化時卸載網頁以減少待命資源。

**本專案與 Meta 無隸屬、合作或背書關係。應用程式使用 AI 生成的原創圖示，並非 Messenger 官方圖示。**

## 下載與使用

1. 在本儲存庫的 Releases 下載 `MessengerWindow-OriginalIcon.zip`。
2. 完整解壓縮，執行 `MessengerWindow.exe`。
3. 在官方 Facebook 頁面登入，依提示完成驗證。

Windows x64、.NET Framework 4.8、Microsoft Edge WebView2 Runtime 為必要執行環境。

## 功能

- 繁體中文／英文介面切換，記住語言選擇。
- 深色／淺色模式切換，記住主題選擇。
- 靜音、置頂、訊息首頁及重新整理。
- 系統匣待命；叫出視窗時重新載入並同步訊息。
- 隱藏或最小化時卸載網頁，背景不收訊、不通知。
- 高 DPI 顯示，以及視窗大小、位置和最大化狀態記憶。

## 注意事項

- 隱藏、重整或退出前，請先送出草稿、等待附件傳完，並結束通話。卸載可能使草稿遺失或中斷操作。
- 聊天功能由官方網頁提供；通話、附件及加密歷史的可用性受 Meta、WebView2 及使用者權限影響。
- 開窗時仍執行完整官方網頁，不保證固定記憶體用量。
- 介面語言切換不會翻譯訊息或更改 Facebook 帳號的網頁語言。
- 登入及本機網頁資料位於 `%LOCALAPPDATA%\MessengerWindow\Profile`。**切勿將此資料夾上傳或分享。**
- 詳細操作請見 [`使用說明.txt`](使用說明.txt)。

## 原始碼與建置

原始碼及建置所需的 WebView2 DLL 位於儲存庫根目錄。在 Windows 上執行 `Build.cmd`，使用系統的 .NET Framework C# 編譯器產生程式。

## 第三方元件與圖示

WebView2 的條款見 [`WebView2-LICENSE.txt`](WebView2-LICENSE.txt)。圖示來源與生成提示隨附於儲存庫根目錄。

Facebook、Messenger 及 Meta 的名稱與商標屬於各自權利人。本專案對服務名稱的引用用於說明相容用途，不表示取得官方授權或背書。

本儲存庫目前未指定本專案原始碼的開源授權；第三方元件仍依各自條款適用。
