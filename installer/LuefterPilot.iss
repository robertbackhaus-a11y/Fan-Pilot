; Inno-Setup-Skript für LuefterPilot-<Version>-Setup.exe. Aufruf über release.cmd (scripts\release.ps1).
; Leistet dasselbe wie install.ps1: beenden, Ordnerrechte, kopieren, Startmenü, Autostart, starten.
#ifndef AppVersion
  #error AppVersion fehlt, bitte über release.cmd bauen
#endif
; Offizieller, unveränderter PawnIO-Installer; release.ps1 lädt ihn und prüft die Prüfsumme.
#ifndef PawnIoSetup
  #error PawnIoSetup fehlt, bitte über release.cmd bauen
#endif
#define AppGuid "{7B0E3C52-5D0B-4E0B-9C1D-3E5B0C6A1F48}"

[Setup]
AppId={{#AppGuid}
AppName=LüfterPilot
AppVersion={#AppVersion}
AppVerName=LüfterPilot {#AppVersion}
AppPublisher=Robert Backhaus
AppCopyright=Copyright 2026 Robert Backhaus
AppPublisherURL=https://github.com/robertbackhaus-a11y/Fan-Pilot
VersionInfoVersion={#AppVersion}
DefaultDirName={code:Zielordner}
UsePreviousAppDir=no
DisableDirPage=no
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0
; Nie über den Restart Manager schließen: LüfterPilot wird mit --beenden sauber beendet.
CloseApplications=no
RestartApplications=no
UninstallDisplayIcon={app}\LuefterPilot.exe
SetupIconFile=..\src\LuefterPilot\Assets\LuefterPilot.ico
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes
OutputDir=..\release
OutputBaseFilename=LuefterPilot-{#AppVersion}-Setup

[Languages]
Name: "de"; MessagesFile: "compiler:Languages\German.isl"

[Tasks]
Name: "autostart"; Description: "Mit Windows starten (Aufgabenplanung, ohne UAC-Abfrage)"

[InstallDelete]
; Reste einer Installation mit install.cmd: Dateiliste und Verknüpfung im Benutzer-Startmenü
Type: files; Name: "{app}\LuefterPilot.dateien.txt"
Type: files; Name: "{userprograms}\LüfterPilot.lnk"

[Files]
Source: "..\publish\LuefterPilot.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\publish\*.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\NOTICE"; DestDir: "{app}"; Flags: ignoreversion
Source: "pawnio\COPYING.txt"; DestDir: "{app}"; DestName: "PawnIO-COPYING.txt"; Flags: ignoreversion
Source: "pawnio\HINWEIS.txt"; DestDir: "{app}"; DestName: "PawnIO-HINWEIS.txt"; Flags: ignoreversion
; Im Programmordner statt in {tmp}: dort dürfen nur Administratoren schreiben. Wird nach dem Setup gelöscht.
Source: "{#PawnIoSetup}"; DestDir: "{app}"; DestName: "PawnIO_setup.exe"; Flags: ignoreversion deleteafterinstall; Check: PawnIoFehlt

[Icons]
Name: "{commonprograms}\LüfterPilot"; Filename: "{app}\LuefterPilot.exe"; WorkingDir: "{app}"; Comment: "Lüftersteuerung"

[UninstallDelete]
Type: dirifempty; Name: "{app}"

[Code]
const
  UninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{#AppGuid}_is1';
  PawnIoKey = 'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO';
  SYNCHRONIZE = $00100000;
  EVENT_MODIFY_STATE = $0002;
  DACL_SECURITY_INFORMATION = $0004;
  { nicht vererbt; Administratoren und SYSTEM Vollzugriff, Benutzer lesen und ausführen }
  OrdnerSddl = 'D:P(A;OICI;FA;;;BA)(A;OICI;FA;;;SY)(A;OICI;0x1200a9;;;BU)';

function OpenMutex(Zugriff: DWORD; Erben: BOOL; Name: String): THandle;
  external 'OpenMutexW@kernel32.dll stdcall';
function OpenEvent(Zugriff: DWORD; Erben: BOOL; Name: String): THandle;
  external 'OpenEventW@kernel32.dll stdcall';
function SetEvent(Handle: THandle): BOOL;
  external 'SetEvent@kernel32.dll stdcall';
function CloseHandle(Handle: THandle): BOOL;
  external 'CloseHandle@kernel32.dll stdcall';
function StringToSd(Sddl: String; Revision: DWORD; var Sd: Cardinal; Groesse: Cardinal): Integer;
  external 'ConvertStringSecurityDescriptorToSecurityDescriptorW@advapi32.dll stdcall';
function SetFileSecurity(Datei: String; Info: DWORD; Sd: Cardinal): Integer;
  external 'SetFileSecurityW@advapi32.dll stdcall';
function LocalFree(Zeiger: Cardinal): Cardinal;
  external 'LocalFree@kernel32.dll stdcall';

function Laeuft(MutexName: String): Boolean;
var
  H: THandle;
begin
  H := OpenMutex(SYNCHRONIZE, False, MutexName);
  Result := H <> 0;
  if Result then CloseHandle(H);
end;

{ Wie „LuefterPilot.exe --beenden“ (siehe CommandLine.cs): Signal setzen und bis zu 15 s warten.
  Direkt über die Windows-API, damit keine EXE aus dem Temp-Ordner mit Adminrechten startet. }
function Beenden(MutexName, SignalName: String): Boolean;
var
  H: THandle;
  I: Integer;
begin
  Result := not Laeuft(MutexName);
  if Result then exit;
  H := OpenEvent(EVENT_MODIFY_STATE, False, SignalName);
  if H = 0 then exit;
  SetEvent(H);
  CloseHandle(H);
  for I := 1 to 60 do
  begin
    Sleep(250);
    Result := not Laeuft(MutexName);
    if Result then
    begin
      Sleep(500); { bis Windows die EXE freigibt }
      exit;
    end;
  end;
end;

function LuefterPilotBeenden: Boolean;
begin
  Result := Beenden('Global\LuefterPilot.SingleInstance', 'Global\LuefterPilot.Beenden')
    and Beenden('LuefterPilot.SingleInstance', 'LuefterPilot.Beenden');
  Log(Format('LüfterPilot beendet: %d', [Ord(Result)]));
end;

{ Ordner der EXE, auf die die Autostart-Aufgabe zeigt, oder '' }
function AufgabenOrdner: String;
var
  Service, Action: Variant;
  Pfad: String;
begin
  Result := '';
  try
    Service := CreateOleObject('Schedule.Service');
    Service.Connect;
    Action := Service.GetFolder('\').GetTask('LuefterPilot').Definition.Actions.Item(1);
    Pfad := Action.Path;
    Pfad := RemoveQuotes(Trim(Pfad));
    if (Pfad <> '') and FileExists(Pfad) then
      Result := ExtractFileDir(Pfad);
  except
    Log('Keine Autostart-Aufgabe: ' + GetExceptionMessage);
  end;
end;

function BestehenderOrdner: String;
begin
  Result := AufgabenOrdner;
  if Result = '' then
    if RegQueryStringValue(HKLM, UninstallKey, 'InstallLocation', Result) then
      Result := RemoveBackslashUnlessRoot(Result);
end;

function Zielordner(Param: String): String;
begin
  Result := BestehenderOrdner;
  if Result = '' then
    Result := ExpandConstant('{autopf}\LuefterPilot');
end;

{ Ein Update bleibt am bisherigen Ort }
function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result := (PageID = wpSelectDir) and (BestehenderOrdner <> '');
end;

function InProgramFiles(Ordner: String): Boolean;
begin
  Ordner := Lowercase(AddBackslash(Ordner));
  Result := (Pos(Lowercase(AddBackslash(ExpandConstant('{commonpf64}'))), Ordner) = 1)
         or (Pos(Lowercase(AddBackslash(ExpandConstant('{commonpf32}'))), Ordner) = 1);
end;

function OrdnerLeer(Ordner: String): Boolean;
var
  F: TFindRec;
begin
  Result := True;
  if FindFirst(AddBackslash(Ordner) + '*', F) then
  try
    repeat
      if (F.Name <> '.') and (F.Name <> '..') then
        Result := False;
    until not Result or not FindNext(F);
  finally
    FindClose(F);
  end;
end;

{ Die Rechte werden rekursiv gesetzt. Darum nie auf einen fremden Ordner mit anderem Inhalt. }
function OrdnerErlaubt(Ordner: String): Boolean;
begin
  Result := InProgramFiles(Ordner) or not DirExists(Ordner)
    or FileExists(AddBackslash(Ordner) + 'LuefterPilot.exe') or OrdnerLeer(Ordner);
end;

function Icacls(Argumente: String): Boolean;
var
  Code: Integer;
begin
  Result := Exec(ExpandConstant('{sys}\icacls.exe'), Argumente, '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0);
  Log(Format('icacls %s: Exitcode %d', [Argumente, Code]));
end;

{ Wie Protect-Ordner in scripts\gemeinsam.ps1: Besitzer Administratoren, Vollzugriff nur
  Administratoren und SYSTEM, Benutzer lesen und ausführen; Inhalt erbt diese Rechte. }
function OrdnerSchuetzen(Ordner: String): Boolean;
var
  Sd: Cardinal;
begin
  Result := Icacls('"' + Ordner + '" /setowner *S-1-5-32-544') and (StringToSd(OrdnerSddl, 1, Sd, 0) <> 0);
  if not Result then exit;
  { in einem Schritt ersetzen: der Ordner ist dabei nie kurz für alle beschreibbar }
  Result := SetFileSecurity(Ordner, DACL_SECURITY_INFORMATION, Sd) <> 0;
  LocalFree(Sd);
  Log(Format('Ordnerrechte gesetzt: %d', [Ord(Result)]));
  if Result and not OrdnerLeer(Ordner) then
    Result := Icacls('"' + Ordner + '\*" /setowner *S-1-5-32-544 /T /C /Q')
      and Icacls('"' + Ordner + '\*" /reset /T /C /Q');
end;

function Ausfuehren(Exe, Argument: String): Boolean;
var
  Code: Integer;
begin
  Result := Exec(Exe, Argument, ExtractFileDir(Exe), SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0);
  Log(Format('%s %s: Exitcode %d', [Exe, Argument, Code]));
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Ziel: String;
begin
  Result := '';
  Ziel := RemoveBackslashUnlessRoot(ExpandConstant('{app}'));

  if not OrdnerErlaubt(Ziel) then
  begin
    Result := 'Der Ordner ' + Ziel + ' enthält andere Dateien. Bitte einen leeren oder neuen Ordner wählen.';
    exit;
  end;

  { Vor dem Kopieren: außerhalb von Program Files dürfen nur Administratoren schreiben }
  if not InProgramFiles(Ziel) then
    if not ForceDirectories(Ziel) or not OrdnerSchuetzen(Ziel) then
    begin
      Result := 'Die Rechte von ' + Ziel + ' ließen sich nicht einschränken. Es wurde nichts installiert.';
      exit;
    end;

  { Laufende Instanz sauber beenden, die Lüfter gehen an das BIOS zurück. Nie hart beenden. }
  if not LuefterPilotBeenden then
    Result := 'LüfterPilot läuft noch. Bitte über das Tray-Menü (Rechtsklick auf das Lüfter-Symbol) ' +
      'mit „Beenden“ schließen und das Setup erneut starten.';
end;

{ Installierte PawnIO-Version; dieselben Registry-Orte wie LibreHardwareMonitor }
function PawnIoVersion: String;
begin
  if not RegQueryStringValue(HKLM64, PawnIoKey, 'DisplayVersion', Result) then
    if not RegQueryStringValue(HKLM32, PawnIoKey, 'DisplayVersion', Result) then
      Result := '';
end;

{ Nur installieren, wenn PawnIO fehlt oder älter als 2.0 ist. Eine neuere Version bleibt unangetastet. }
function PawnIoFehlt: Boolean;
var
  Version: Int64;
begin
  Result := not StrToVersion(PawnIoVersion, Version)
    or (ComparePackedVersion(Version, PackVersionComponents(2, 0, 0, 0)) < 0);
end;

procedure PawnIoInstallieren;
begin
  if not PawnIoFehlt then
  begin
    Log('PawnIO ist vorhanden: ' + PawnIoVersion);
    exit;
  end;
  WizardForm.StatusLabel.Caption := 'PawnIO-Treiber wird installiert ...';
  Ausfuehren(ExpandConstant('{app}\PawnIO_setup.exe'), '-install -silent');
  if PawnIoFehlt then
    SuppressibleMsgBox('Der PawnIO-Treiber ließ sich nicht installieren. Ohne ihn fehlen Mainboard-Sensoren und ' +
      'Lüfter. Bitte von https://pawnio.eu installieren und LüfterPilot danach neu starten.', mbError, MB_OK, IDOK);
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Exe, Argument: String;
  Code: Integer;
begin
  if CurStep <> ssPostInstall then exit;
  PawnIoInstallieren; { vor dem Start, LüfterPilot sucht die Sensoren nur beim Start }
  Exe := ExpandConstant('{app}\LuefterPilot.exe');
  if WizardIsTaskSelected('autostart') then Argument := '--autostart-ein' else Argument := '--autostart-aus';
  if not Ausfuehren(Exe, Argument) then
    SuppressibleMsgBox('Der Autostart ließ sich nicht einstellen. Bitte in LüfterPilot unter „Einstellungen“ prüfen.',
      mbError, MB_OK, IDOK);
  { Sofort starten, damit die Lüfter nicht bis zum Klick auf „Fertigstellen“ beim BIOS bleiben }
  if not Exec(Exe, '--minimized', ExpandConstant('{app}'), SW_SHOWNORMAL, ewNoWait, Code) then
    SuppressibleMsgBox('LüfterPilot ließ sich nicht starten: ' + SysErrorMessage(Code), mbError, MB_OK, IDOK);
end;

{ Deinstallation: Konfiguration in %AppData%\LuefterPilot bleibt erhalten }
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Exe: String;
begin
  if CurUninstallStep <> usUninstall then exit;
  Exe := ExpandConstant('{app}\LuefterPilot.exe');
  if not FileExists(Exe) then exit;
  if not LuefterPilotBeenden then
  begin
    SuppressibleMsgBox('LüfterPilot läuft noch. Bitte über das Tray-Menü mit „Beenden“ schließen und die ' +
      'Deinstallation erneut starten.', mbError, MB_OK, IDOK);
    Abort;
  end;
  Ausfuehren(Exe, '--autostart-aus');
end;