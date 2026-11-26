@echo off
setlocal
cd /d "%~dp0"

rem dotnet.exe can exist with only a runtime installed, so check for a real SDK (8 or newer).
set "HAVE_SDK="
for /f "tokens=1 delims=." %%v in ('dotnet --list-sdks 2^>nul') do (
  if %%v GEQ 8 set "HAVE_SDK=1"
)
if not defined HAVE_SDK (
  echo.
  echo  No .NET SDK 8 or newer found. A runtime alone cannot build apps.
  echo  Install it with:   winget install Microsoft.DotNet.SDK.8
  echo  or download from:  https://dotnet.microsoft.com/download/dotnet/8.0
  echo  Then close this window, open a new one and run build.bat again.
  echo.
  pause
  exit /b 1
)

set "OUT=%~dp0dist"
set "MODE=--self-contained false"
if /i "%~1"=="standalone" set "MODE=--self-contained true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true"

echo.
echo  Stopping a running island (if any)...
taskkill /im WinIsland.exe /f >nul 2>nul
taskkill /im WinIsland.Settings.exe /f >nul 2>nul

echo  Building WinIsland...
dotnet publish "src\WinIsland\WinIsland.csproj" -c Release -r win-x64 %MODE% -p:PublishSingleFile=true -o "%OUT%"
if errorlevel 1 goto :fail

echo  Building WinIsland Settings...
dotnet publish "src\WinIsland.Settings\WinIsland.Settings.csproj" -c Release -r win-x64 %MODE% -p:PublishSingleFile=true -o "%OUT%"
if errorlevel 1 goto :fail

if not exist "%OUT%\WinIsland.exe" goto :fail
if not exist "%OUT%\WinIsland.Settings.exe" goto :fail

echo.
echo  Done. Apps are in "%OUT%"
start "" "%OUT%\WinIsland.exe"
start "" "%OUT%\WinIsland.Settings.exe"
exit /b 0

:fail
echo.
echo  Build failed. Scroll up for the first error.
pause
exit /b 1
