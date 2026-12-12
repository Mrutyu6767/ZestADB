@echo off
setlocal
set "CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
for %%I in ("%~dp0..") do set "ROOT=%%~fI"
set "STAGE=%TEMP%\ADBFileTransfer_Stage"
set "PAYLOAD=%TEMP%\payload.zip"
set "OUT=%ROOT%\dist\ADBFileTransfer_Setup.exe"

if not exist "%ROOT%\dist\ADBFileTransfer.exe" (
    call "%ROOT%\build.bat"
    if errorlevel 1 exit /b 1
)

if exist "%STAGE%" rmdir /s /q "%STAGE%"
mkdir "%STAGE%"

copy /y "%ROOT%\dist\ADBFileTransfer.exe" "%STAGE%\" >nul
copy /y "%~dp0uninstall.bat" "%STAGE%\" >nul

if exist "C:\platform-tools\adb.exe" (
    copy /y "C:\platform-tools\adb.exe" "%STAGE%\" >nul
    copy /y "C:\platform-tools\AdbWinApi.dll" "%STAGE%\" >nul
    copy /y "C:\platform-tools\AdbWinUsbApi.dll" "%STAGE%\" >nul
) else (
    echo ERROR: C:\platform-tools\adb.exe not found!
    exit /b 1
)

if exist "%PAYLOAD%" del /q "%PAYLOAD%"
powershell -NoProfile -Command "Add-Type -AssemblyName System.IO.Compression.FileSystem; [System.IO.Compression.ZipFile]::CreateFromDirectory('%STAGE%', '%PAYLOAD%', 'Optimal', $false)"
if errorlevel 1 exit /b 1

"%CSC%" /nologo /target:winexe /optimize+ /win32icon:"%ROOT%\assets\app_icon.ico" /out:"%OUT%" ^
    /resource:"%PAYLOAD%",payload.zip ^
    /reference:System.dll ^
    /reference:System.Core.dll ^
    /reference:System.Drawing.dll ^
    /reference:System.Windows.Forms.dll ^
    /reference:System.IO.Compression.dll ^
    /reference:System.IO.Compression.FileSystem.dll ^
    /reference:Microsoft.CSharp.dll ^
    "%~dp0SetupForm.cs"

if errorlevel 1 (
    echo Setup build failed!
    exit /b 1
)

echo Built Windows installer: %OUT%
