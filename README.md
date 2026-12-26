# MessengerWindow

非官方的 Windows Messenger 聊天視窗。使用 Microsoft Edge WebView2 載入官方 Facebook 訊息網頁，並提供自製的聊天介面。隱藏後會暫停網頁，一段時間後卸載以釋放記憶體。

**本專案與 Meta 無隸屬、合作或背書關係。**

## 下載與使用

1. 在本儲存庫的 Releases 下載 `MessengerWindow-OriginalIcon.zip`。
   Release 目前是 v0.6.0，功能比原始碼舊。要使用最新版，請依下方說明自行建置。
2. 完整解壓縮，執行 `MessengerWindow.exe`。
3. 在官方 Facebook 頁面登入，依提示完成驗證。

Windows x64、.NET Framework 4.8、Microsoft Edge WebView2 Runtime 為必要執行環境。

## 功能

- 繁體中文／英文介面切換，記住語言選擇。
- 深色／淺色模式切換，記住主題選擇。
- 靜音、置頂、訊息首頁及重新整理。
- 自製聊天介面，支援附件、貼圖、GIF、錄音、回覆、編輯和收回。
- 顯示對方是否已讀，群組會列出讀過的人。
- 快速開啟：先顯示上次的對話，同時在後方更新。保存的內容由 Windows 加密，也可以關閉。
- 隱藏後預設保留網頁 30 分鐘，可改成一直保留或立即釋放。背景不收訊、不通知。
- 高 DPI 顯示，以及視窗大小、位置和最大化狀態記憶。

## 注意事項

- 使用聊天介面可能違反 Meta 對自動化存取的限制，導致帳號受限，請自行評估風險。
- 結束程式前，請先送出草稿、等待附件傳完，並結束通話。
- 聊天功能由官方網頁提供；通話、附件及加密歷史的可用性受 Meta、WebView2 及使用者權限影響。
- 開窗時仍執行完整官方網頁，不保證固定記憶體用量。
- 介面語言切換不會翻譯訊息或更改 Facebook 帳號的網頁語言。
- 登入及本機網頁資料位於 `%LOCALAPPDATA%\MessengerWindow\Profile`。保存的對話位於同一層的 `saved.bin`。**切勿上傳或分享這些資料。**
- 詳細操作請見 [`使用說明.txt`](使用說明.txt)。

## 原始碼與建置

原始碼及建置所需的 WebView2 DLL 位於儲存庫根目錄。在 Windows 上執行 `Build.cmd`，使用系統的 .NET Framework C# 編譯器產生程式。

## 第三方元件與圖示

WebView2 的條款見 [`WebView2-LICENSE.txt`](WebView2-LICENSE.txt)。圖示來源與生成提示隨附於儲存庫根目錄。

Facebook、Messenger 及 Meta 的名稱與商標屬於各自權利人。本專案對服務名稱的引用用於說明相容用途，不表示取得官方授權或背書。

## 授權

本專案採用 [MIT 授權](LICENSE)。第三方元件與圖示依各自條款適用。
