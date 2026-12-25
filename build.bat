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

set "SCRCPY_RES="
set "SCRCPY_DIR=C:\Users\Admin\Downloads\scrcpy-win64-v5.1\scrcpy-win64-v5.1"
if exist "%SCRCPY_DIR%\scrcpy.exe" (
    set "SCRCPY_STAGE=%TEMP%\ZestADB_ScrcpyStage"
    set "SCRCPY_ZIP=%TEMP%\scrcpy.zip"
    if exist "%TEMP%\ZestADB_ScrcpyStage" rmdir /s /q "%TEMP%\ZestADB_ScrcpyStage"
    powershell -NoProfile -Command "$s='%TEMP%\ZestADB_ScrcpyStage'; $z='%TEMP%\scrcpy.zip'; if(Test-Path $s){Remove-Item $s -Recurse -Force}; New-Item -ItemType Directory -Path $s | Out-Null; Get-ChildItem '%SCRCPY_DIR%' | Where-Object { $_.Name -notin @('adb.exe','AdbWinApi.dll','AdbWinUsbApi.dll') } | Copy-Item -Destination $s; if(Test-Path $z){Remove-Item $z -Force}; Add-Type -AssemblyName System.IO.Compression.FileSystem; [System.IO.Compression.ZipFile]::CreateFromDirectory($s, $z, 'Optimal', $false)"
    if exist "%TEMP%\scrcpy.zip" (
        set "SCRCPY_RES=/resource:%TEMP%\scrcpy.zip,scrcpy.zip"
    )
)

set "PNG_RES="
if exist "%~dp0assets\app_icon.png" (
    set "PNG_RES=/resource:"%~dp0assets\app_icon.png",app_icon.png"
)

"%CSC%" /nologo /target:winexe /optimize+ /win32icon:"%~dp0assets\app_icon.ico" ^
    %PT_RES% %SCRCPY_RES% %PNG_RES% ^
    /out:"%~dp0dist\ADBFileTransfer.exe" ^
    /reference:System.dll ^
    /reference:System.Core.dll ^
    /reference:System.Drawing.dll ^
    /reference:System.Windows.Forms.dll ^
    /reference:System.IO.Compression.dll ^
    /reference:System.IO.Compression.FileSystem.dll ^
    "%~dp0src\Program.cs" "%~dp0src\AdbClient.cs" "%~dp0src\ToolsDialogs.cs" "%~dp0src\MainForm.cs"

if errorlevel 1 (
    echo Build failed!
    exit /b 1
)

echo Built: %~dp0dist\ADBFileTransfer.exe
