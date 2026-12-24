@echo off
setlocal
cd /d "%~dp0"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /win32manifest:app.manifest /win32icon:Messenger.ico /out:MessengerWindow.exe /resource:ui\app.html,app.html /resource:ui\bridge.js,bridge.js /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Security.dll /reference:System.Web.Extensions.dll /reference:Microsoft.Web.WebView2.Core.dll /reference:Microsoft.Web.WebView2.WinForms.dll MessengerWindow.cs MessageActions.cs ChatStore.cs
if errorlevel 1 exit /b 1
echo Build completed: MessengerWindow.exe
