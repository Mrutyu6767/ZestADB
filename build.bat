@echo off
setlocal
set "CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" (
    echo ERROR: .NET Framework C# compiler not found at %CSC%
    exit /b 1
)

if not exist "%~dp0dist" mkdir "%~dp0dist"

set "PT_RES="
if exist "C:\platform-tools\adb.exe" (
    set "PT_RES=/resource:C:\platform-tools\adb.exe,adb.exe /resource:C:\platform-tools\AdbWinApi.dll,AdbWinApi.dll /resource:C:\platform-tools\AdbWinUsbApi.dll,AdbWinUsbApi.dll"
)

"%CSC%" /nologo /target:winexe /optimize+ /win32icon:"%~dp0assets\app_icon.ico" ^
    %PT_RES% ^
    /out:"%~dp0dist\ADBFileTransfer.exe" ^
    /reference:System.dll ^
    /reference:System.Core.dll ^
    /reference:System.Drawing.dll ^
    /reference:System.Windows.Forms.dll ^
    "%~dp0src\Program.cs" "%~dp0src\AdbClient.cs" "%~dp0src\MainForm.cs"

if errorlevel 1 (
    echo Build failed!
    exit /b 1
)

echo Built: %~dp0dist\ADBFileTransfer.exe
