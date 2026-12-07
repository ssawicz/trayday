@echo off
setlocal
cd /d "%~dp0"

where dotnet >nul 2>&1
if errorlevel 1 (
    echo Brak .NET SDK. Zainstaluj poleceniem:
    echo     winget install Microsoft.DotNet.SDK.10
    echo i uruchom build.cmd ponownie w nowym oknie terminala.
    exit /b 1
)

rem Tryb selfcontained: natywne DLL WPF zostaja obok exe w dist, nie sa wypakowywane do TEMP - SEC-24.
rem Przenosi sie caly folder dist, nie sam exe.
set MODE=%1
if /i "%MODE%"=="selfcontained" (
    echo Buduje wersje samodzielna ^(bez wymaganego .NET na komputerze, ok. 70 MB^)...
    dotnet publish src\CalendarFlyout\CalendarFlyout.csproj -c Release -r win-x64 --self-contained true ^
        -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true ^
        -o dist
) else (
    echo Buduje wersje lekka ^(wymaga .NET 10 Desktop Runtime, ktory instaluje sie razem z SDK^)...
    dotnet publish src\CalendarFlyout\CalendarFlyout.csproj -c Release -r win-x64 --self-contained false ^
        -p:PublishSingleFile=true -o dist
)
if errorlevel 1 (
    echo.
    echo BLAD BUDOWANIA - skopiuj komunikaty powyzej i wklej Klaudii.
    exit /b 1
)

echo.
echo Gotowe: %~dp0dist\CalendarFlyout.exe
endlocal
