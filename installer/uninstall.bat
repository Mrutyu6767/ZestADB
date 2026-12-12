@echo off
setlocal
taskkill /F /IM ADBFileTransfer.exe >nul 2>&1
taskkill /F /IM adb.exe >nul 2>&1
del /Q "%USERPROFILE%\Desktop\ADB File Transfer.lnk" >nul 2>&1
del /Q "%APPDATA%\Microsoft\Windows\Start Menu\Programs\ADB File Transfer.lnk" >nul 2>&1
reg delete "HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\ADBFileTransfer" /f >nul 2>&1
echo ADB File Transfer has been uninstalled.
start "" /b cmd /c "timeout /t 1 /nobreak >nul & rmdir /s /q ""%LOCALAPPDATA%\Programs\ADBFileTransfer"""
