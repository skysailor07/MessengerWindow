@echo off
setlocal
set "MessengerWindowDir=%~dp0"
powershell.exe -NoProfile -Command "$taskExe=Join-Path $env:MessengerWindowDir 'MessengerWindow.exe'; $taskShell=New-Object -ComObject WScript.Shell; $taskLink=$taskShell.CreateShortcut((Join-Path ([Environment]::GetFolderPath('Desktop')) 'Messenger Window.lnk')); $taskLink.TargetPath=$taskExe; $taskLink.WorkingDirectory=$env:MessengerWindowDir; $taskLink.IconLocation=$taskExe+',0'; $taskLink.Save()"
if errorlevel 1 pause
