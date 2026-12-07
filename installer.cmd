@echo off
setlocal
cd /d "%~dp0"

where dotnet >nul 2>&1
if errorlevel 1 (
    echo Brak .NET SDK. Zainstaluj poleceniem:
    echo     winget install Microsoft.DotNet.SDK.10
    exit /b 1
)

set "ISCC="
for %%P in ("%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe" "%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe" "%ProgramFiles%\Inno Setup 6\ISCC.exe") do (
    if exist %%P set "ISCC=%%~P"
)
if not defined ISCC (
    echo Brak Inno Setup 6. Zainstaluj poleceniem:
    echo     winget install JRSoftware.InnoSetup --version 6.7.1 --scope user
    exit /b 1
)

rem Wersja tylko z pola Version w CalendarFlyout.csproj: program, instalator i wydanie maja ten sam numer.
rem (Bez polskich znakow w tym pliku: cmd czyta go w kodowaniu konsoli.)
set "VERSION="
for /f "delims=" %%V in ('dotnet msbuild src\CalendarFlyout\CalendarFlyout.csproj -nologo -getProperty:Version') do set "VERSION=%%V"
if not defined VERSION (
    echo Nie udalo sie odczytac wersji z CalendarFlyout.csproj.
    goto :fail
)

echo Buduje TrayDay %VERSION% z wbudowanym .NET...
if exist dist-installer rmdir /s /q dist-installer
dotnet publish src\CalendarFlyout\CalendarFlyout.csproj -c Release -r win-x64 --self-contained true ^
    -p:PublishSingleFile=true -p:DebugType=none -o dist-installer
rem Natywne DLL WPF zostaja obok exe (bez IncludeNativeLibrariesForSelfExtract): inaczej host .NET
rem wypakowuje je do %%TEMP%%\.net i laduje stamtad bez sprawdzania (SEC-24).
if errorlevel 1 goto :fail

echo.
echo Buduje instalator...
"%ISCC%" /Qp /DAppVersion=%VERSION% installer\CalendarFlyout.iss
if errorlevel 1 goto :fail

echo.
echo Gotowe: %~dp0dist\TrayDay-Setup-%VERSION%.exe
endlocal
exit /b 0

:fail
echo.
echo BLAD BUDOWANIA - skopiuj komunikaty powyzej.
exit /b 1
