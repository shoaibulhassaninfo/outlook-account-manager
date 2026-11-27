REM Outlook Account Manager - Windows build launcher (v1.0.0)
REM Double-click on Windows. Requires .NET 8 SDK. Inno Setup is optional (installer step only).
@echo off
setlocal
for /f "tokens=*" %%v in ('dotnet --version 2^>nul') do set DOTNET_VER=%%v
echo %DOTNET_VER% | findstr /R "^[0-9][0-9]*\.[0-9][0-9]*\.[0-9][0-9]*" >nul
if errorlevel 1 (
  echo No real .NET SDK found. Install .NET 8 SDK from https://dotnet.microsoft.com/download - the Microsoft Store stub does not count.
  pause
  exit /b 1
)
echo .NET SDK %DOTNET_VER% found. Building...
powershell -ExecutionPolicy Bypass -File "%~dp0build.ps1"
if errorlevel 1 ( echo Build failed. & pause & exit /b 1 )
if exist "C:\Program Files (x86)\Inno Setup 6\ISCC.exe" (
  "C:\Program Files (x86)\Inno Setup 6\ISCC.exe" "%~dp0..\installer\OutlookAccountManager.iss"
  echo Installer built in out\OutlookAccountManager-Setup-1.0.0.exe
) else (
  echo Inno Setup not found - app built, installer skipped. Install Inno Setup 6 to build the installer.
)
pause
