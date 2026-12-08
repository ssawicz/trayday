; Instalator TrayDay (Inno Setup 6).
; Budowa: installer.cmd w głównym folderze projektu.
; Instalacja tylko dla bieżącego użytkownika, bez uprawnień administratora:
; program trafia do %LOCALAPPDATA%\Programs\TrayDay.

#define AppName "TrayDay"
#define AppExe "CalendarFlyout.exe"
#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\dist-installer"
#endif

[Setup]
AppId={{6B1F3C2E-8F4D-4C7A-9B1E-2D5A7C9E4F10}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
VersionInfoVersion={#AppVersion}
VersionInfoDescription=Instalator {#AppName}
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
; Tylko %LOCALAPPDATA%\Programs: katalog wybrany ręcznie (np. C:\TrayDay) mógłby być zapisywalny dla innych kont,
; a exe startuje z autostartu (SEC-22).
DisableDirPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir=..\dist
OutputBaseFilename=TrayDay-Setup-{#AppVersion}
SetupIconFile=..\src\CalendarFlyout\app.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
Compression=lzma2/ultra64
SolidCompression=yes
; Wygląd jak program: styl Windows 11, jasny albo ciemny zależnie od ustawienia systemu.
WizardStyle=modern dynamic windows11
; Ikona TrayDay w prawym górnym rogu w rozmiarach dla skal 100–250%, zamiast domyślnego pudełka z płytą,
; które przy skali 150% było przycięte przez krawędź okna. Bez rozciągania: Inno wybiera najbliższy rozmiar.
WizardSmallImageFile=img\small-55.png,img\small-64.png,img\small-83.png,img\small-92.png,img\small-110.png,img\small-119.png,img\small-138.png
; w trybie ciemnym Inno bierze osobny obrazek, więc podajemy ten sam (ikona ma przezroczyste tło)
WizardSmallImageFileDynamicDark=img\small-55.png,img\small-64.png,img\small-83.png,img\small-92.png,img\small-110.png,img\small-119.png,img\small-138.png
WizardImageStretch=no
; Duży obrazek z ostatniej strony kreatora (też domyślny z Inno) pomijamy.
WizardImageFile=
WizardImageFileDynamicDark=
CloseApplications=no
ShowLanguageDialog=no
; Eksplorator odświeża listę „Otwórz za pomocą” po dodaniu i usunięciu wpisów .ics niżej.
ChangesAssociations=yes

[Languages]
Name: "pl"; MessagesFile: "compiler:Languages\Polish.isl"

[CustomMessages]
pl.AutoStartTask=Uruchamiaj razem z Windows
pl.LaunchApp=Uruchom {#AppName}
pl.RemoveData=Usunąć także ustawienia programu?%n%nTokeny kont Google i Microsoft, tajne adresy kalendarzy i pobrane wydarzenia zostały już usunięte (dostęp w Google unieważniony). Zostały nazwy i kolory kalendarzy oraz preferencje.%nSamo usunięcie plików nie odbiera dostępu w Microsoft: zrób to na stronie konta Microsoft.%nWybierz „Nie”, jeśli zamierzasz zainstalować program ponownie.

pl.AdminWarning=Instalator działa jako administrator. TrayDay instaluje się tylko dla bieżącego konta i nie potrzebuje tych uprawnień.%n%nZalecane: zamknij instalator i uruchom go zwykłym dwuklikiem. Kontynuować?
pl.WrongDir=TrayDay instaluje się tylko w folderze %1\Programs. Odinstaluj starszą wersję w Ustawieniach Windows (Aplikacje) i zainstaluj program ponownie.

[Tasks]
Name: "autostart"; Description: "{cm:AutoStartTask}"
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
; Exe i natywne biblioteki WPF obok niego. Bez IncludeNativeLibrariesForSelfExtract, które wypakowywało je do
; %TEMP%\.net i ładowało stamtąd bez sprawdzania (SEC-24).
Source: "{#SourceDir}\*"; Excludes: "*.pdb"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
; Ten sam wpis, który ustawia program w Ustawieniach (AutoStart w Win\Native.cs).
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "CalendarFlyout"; ValueData: """{app}\{#AppExe}"""; Tasks: autostart

; Pliki .ics: TrayDay jako jedna z opcji „Otwórz za pomocą”, tylko dla bieżącego konta. Domyślny program dla .ics
; (np. Outlook) się nie zmienia: bez wartości domyślnej klucza .ics, tylko OpenWithProgids.
Root: HKCU; Subkey: "Software\Classes\.ics\OpenWithProgids"; ValueType: string; ValueName: "TrayDay.ics"; ValueData: ""; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\TrayDay.ics"; ValueType: string; ValueName: ""; ValueData: "Kalendarz iCal"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\TrayDay.ics\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"",0"
Root: HKCU; Subkey: "Software\Classes\TrayDay.ics\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"" --open ""%1"""
Root: HKCU; Subkey: "Software\Classes\Applications\{#AppExe}"; ValueType: string; ValueName: "FriendlyAppName"; ValueData: "{#AppName}"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Applications\{#AppExe}\SupportedTypes"; ValueType: string; ValueName: ".ics"; ValueData: ""
Root: HKCU; Subkey: "Software\Classes\Applications\{#AppExe}\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"" --open ""%1"""

[Run]
; Nie uruchamiamy programu z instalatora działającego jako administrator: dostałby pełny token (SEC-23).
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchApp}"; Flags: nowait postinstall skipifsilent runasoriginaluser; Check: not IsAdmin

[Code]
procedure StopRunningApp();
var
  Code: Integer;
begin
  { Program siedzi w zasobniku bez okna, więc zamykamy go wprost. Tylko procesy bieżącego konta:
    instalator uruchomiony jako administrator nie może zamykać TrayDay innych zalogowanych osób (SEC-38). }
  Exec(ExpandConstant('{sys}\taskkill.exe'),
    '/F /IM {#AppExe} /FI "USERNAME eq ' + GetUserNameString + '"', '', SW_HIDE, ewWaitUntilTerminated, Code);
  Sleep(300);
end;

function InitializeSetup(): Boolean;
begin
  Result := True;
  if IsAdmin and not WizardSilent then
    Result := MsgBox(CustomMessage('AdminWarning'), mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES;
end;

function IsUnderLocalAppData(Dir: String): Boolean;
var
  Base: String;
begin
  Base := Lowercase(AddBackslash(ExpandConstant('{localappdata}')));
  Result := Pos(Base, Lowercase(AddBackslash(Dir))) = 1;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  { Także przy aktualizacji starszej instalacji z innego katalogu i w trybie cichym (SEC-22). }
  if not IsUnderLocalAppData(ExpandConstant('{app}')) then
  begin
    Result := FmtMessage(CustomMessage('WrongDir'), [ExpandConstant('{localappdata}')]);
    exit;
  end;
  StopRunningApp();
  Result := '';
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  { Odznaczony autostart przy aktualizacji = usuń stary wpis. }
  if (CurStep = ssPostInstall) and not WizardIsTaskSelected('autostart') then
    RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'CalendarFlyout');
end;

function InitializeUninstall(): Boolean;
begin
  StopRunningApp();
  Result := True;
end;

{ Usunięcie katalogów z danymi: /PURGE w wierszu poleceń (także przy cichej deinstalacji) albo „Tak” w pytaniu. }
function ShouldPurge(): Boolean;
begin
  Result := (Pos('/PURGE', Uppercase(GetCmdTail)) > 0) or
    ((not UninstallSilent) and (MsgBox(CustomMessage('RemoveData'), mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES));
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  ResultCode: Integer;
begin
  if CurUninstallStep = usUninstall then
  begin
    { Exe jeszcze istnieje: unieważnij token Google i usuń sekrety niezależnie od odpowiedzi na pytanie
      o ustawienia, także przy cichej deinstalacji. Program zatrzymał już InitializeUninstall. }
    Exec(ExpandConstant('{app}\{#AppExe}'), '--purge-secrets', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  end;
  if CurUninstallStep = usPostUninstall then
  begin
    { Wpis autostartu mógł też ustawić sam program. }
    RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'CalendarFlyout');
    if ShouldPurge() then
    begin
      DelTree(ExpandConstant('{userappdata}\CalendarFlyout'), True, True, True);
      DelTree(ExpandConstant('{localappdata}\CalendarFlyout'), True, True, True);
    end;
  end;
end;
