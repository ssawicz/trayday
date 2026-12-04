@echo off
setlocal
cd /d "%~dp0"

where dotnet >nul 2>&1
if errorlevel 1 (
    echo Brak .NET SDK. Zainstaluj poleceniem:
    echo     winget install Microsoft.DotNet.SDK.8
    exit /b 1
)

set "ISCC="
for %%P in ("%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe" "%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe" "%ProgramFiles%\Inno Setup 6\ISCC.exe") do (
    if exist %%P set "ISCC=%%~P"
)
if not defined ISCC (
    echo Brak Inno Setup 6. Zainstaluj poleceniem:
    echo     winget install JRSoftware.InnoSetup --scope user
    exit /b 1
)

echo Buduje program z wbudowanym .NET...
if exist dist-installer rmdir /s /q dist-installer
dotnet publish src\CalendarFlyout\CalendarFlyout.csproj -c Release -r win-x64 --self-contained true ^
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true ^
    -p:DebugType=none -o dist-installer
if errorlevel 1 goto :fail

echo.
echo Buduje instalator...
"%ISCC%" /Qp installer\CalendarFlyout.iss
if errorlevel 1 goto :fail

echo.
echo Gotowe: %~dp0dist\CalendarFlyout-Setup-1.0.0.exe
endlocal
exit /b 0

:fail
echo.
echo BLAD BUDOWANIA - skopiuj komunikaty powyzej.
exit /b 1
