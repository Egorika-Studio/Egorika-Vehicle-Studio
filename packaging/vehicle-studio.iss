#ifndef AppVersion
  #error Pass /DAppVersion from package-release.ps1
#endif
#ifndef OfflinePackageDirectory
#ifndef OnlinePackageHash
  #error Build with package-online-setup.ps1 or define OfflinePackageDirectory
#endif

#endif

#ifdef BetaInstall
  #define ClientName "Egorika Vehicle Studio Beta"
  #define ClientFolder "Egorika Vehicle Studio Beta"
#else
  #define ClientName "Egorika Vehicle Studio"
  #define ClientFolder "Egorika Vehicle Studio"
#endif

[Setup]
#ifdef VerificationInstall
#ifdef BetaInstall
AppId={{5278C22E-8373-454E-94EC-5755A55B121E}
#else
AppId={{E4AA6041-0466-4E23-96E7-DAD962416689}
#endif
AppName={#ClientName} Verification
#else
#ifdef BetaInstall
AppId={{48D76978-73A8-4F35-AC84-758AC3B6C24A}
#else
AppId={{5CE9BB33-9DE7-480D-9DA3-147BF8114533}
#endif
AppName={#ClientName}
#endif
AppPublisher=Egorika Studio
AppPublisherURL=https://github.com/Egorika-Studio/Egorika-Vehicle-Studio
AppVersion={#AppVersion}
DefaultDirName={localappdata}\Programs\{#ClientFolder}
#ifdef VerificationInstall
DefaultGroupName={#ClientName} Verification
#else
DefaultGroupName={#ClientName}
#endif
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
#ifdef OfflinePackageDirectory
OutputBaseFilename=VehicleStudioInstallEngine
#define FileSource OfflinePackageDirectory
#define FileFlags "ignoreversion"
#define LaunchFlags "unchecked"
#else
OutputBaseFilename=VehicleStudioInstallEngine
ArchiveExtraction=full
#define FileSource "{tmp}\vehicle-studio-package"
#define FileFlags "external ignoreversion"
#define LaunchFlags ""
#endif
SetupIconFile=..\Egorika.ico
UninstallDisplayIcon={app}\EgorikaVehicleStudio.exe
WizardStyle=modern
Compression=lzma2
SolidCompression=yes
CloseApplications=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"
Name: "spanish"; MessagesFile: "compiler:Languages\Spanish.isl"
Name: "french"; MessagesFile: "compiler:Languages\French.isl"
Name: "brazilianportuguese"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"
Name: "german"; MessagesFile: "compiler:Languages\German.isl"
Name: "ukrainian"; MessagesFile: "compiler:Languages\Ukrainian.isl"

[CustomMessages]
english.NeedFramework=.NET Framework 4.8 or later is required. Install it from Microsoft and run Setup again.
russian.NeedFramework=Требуется .NET Framework 4.8 или новее. Установите его с сайта Microsoft и запустите установщик снова.
spanish.NeedFramework=Se requiere .NET Framework 4.8 o posterior. Instálalo desde Microsoft y ejecuta de nuevo el instalador.
french.NeedFramework=.NET Framework 4.8 ou ultérieur est requis. Installez-le depuis Microsoft et relancez l’installation.
brazilianportuguese.NeedFramework=É necessário o .NET Framework 4.8 ou posterior. Instale-o pelo site da Microsoft e execute o instalador novamente.

[Dirs]
Name: "{app}\runtime"; Attribs: hidden

[Files]
#include PackageFilesInclude

[InstallDelete]
Type: files; Name: "{app}\runtime\licenses\Egorika-MIT.txt"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Icons]
#ifndef VerificationInstall
Name: "{group}\{#ClientName}"; Filename: "{app}\EgorikaVehicleStudio.exe"
Name: "{group}\{cm:UninstallProgram,{#ClientName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#ClientName}"; Filename: "{app}\EgorikaVehicleStudio.exe"; Tasks: desktopicon
#endif

[Run]
Filename: "{app}\EgorikaVehicleStudio.exe"; Description: "{cm:LaunchProgram,{#ClientName}}"; Flags: nowait postinstall skipifsilent {#LaunchFlags}

[UninstallDelete]
Type: files; Name: "{app}\runtime\CodeWalker.Core.dll"
Type: filesandordirs; Name: "{app}\runtime\.egorika-update-*"
Type: dirifempty; Name: "{app}\runtime"

[Code]
function ClientDestinationError(): String;
var ExistingChannel: AnsiString;
    TargetFile: String;
    VersionMS, VersionLS: Cardinal;
    ExistingBeta: Boolean;
begin
  Result := '';
  if LoadStringFromFile(ExpandConstant('{app}\runtime\client-channel.txt'), ExistingChannel) then begin
    if (Trim(ExistingChannel) <> 'beta') and (Trim(ExistingChannel) <> 'stable') then begin
      Result := 'The existing client channel is damaged. Choose a separate folder.';
      Exit;
    end;
    ExistingBeta := Trim(ExistingChannel) = 'beta';
  end
  else begin
    TargetFile := ExpandConstant('{app}\EgorikaVehicleStudio.exe');
    if not FileExists(TargetFile) then Exit;
    if not GetVersionNumbers(TargetFile, VersionMS, VersionLS) then begin
      Result := 'Cannot verify the existing client. Choose a separate installation folder.';
      Exit;
    end;
    ExistingBeta := (VersionLS and $FFFF) <> 0;
  end;
#ifdef ClientVersionMS
  if GetVersionNumbers(ExpandConstant('{app}\EgorikaVehicleStudio.exe'), VersionMS, VersionLS) then
    if (VersionMS > {#ClientVersionMS}) or ((VersionMS = {#ClientVersionMS}) and (VersionLS > {#ClientVersionLS})) then begin
      Result := 'A newer client version is already installed. Downgrade was not performed.';
      Exit;
    end;
#endif
#ifdef BetaInstall
  if not ExistingBeta then
#else
  if ExistingBeta then
#endif
    Result := 'Stable and beta clients require separate installation folders. Choose another folder.';
end;

#ifdef OfflinePackageDirectory
function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := ClientDestinationError();
end;
#endif

#ifndef OfflinePackageDirectory
var
  DownloadPage: TDownloadWizardPage;

procedure InitializeWizard();
begin
  DownloadPage := CreateDownloadPage(SetupMessage(msgWizardPreparing),
    SetupMessage(msgPreparingDesc), nil);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := ClientDestinationError();
  if Result <> '' then Exit;
  DownloadPage.Clear;
  DownloadPage.Add('{#OnlinePackageUrl}', 'vehicle-studio.zip', '{#OnlinePackageHash}');
  DownloadPage.Show;
  try
    try
      DownloadPage.Download;
    except
      Result := GetExceptionMessage;
    end;
  finally
    DownloadPage.Hide;
  end;
  if Result = '' then
  begin
    try
      ExtractArchive(ExpandConstant('{tmp}\vehicle-studio.zip'),
        ExpandConstant('{tmp}\vehicle-studio-package'), '', True, nil);
    except
      Result := GetExceptionMessage;
    end;
  end;
end;

#endif

function SetFileAttributes(FileName: string; Attributes: Cardinal): Boolean;
  external 'SetFileAttributesW@kernel32.dll stdcall';

function InitializeSetup(): Boolean;
var Release: Cardinal;
begin
  Result := RegQueryDWordValue(HKLM, 'SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full', 'Release', Release) and (Release >= 528040);
  if not Result then
    MsgBox(CustomMessage('NeedFramework'), mbError, MB_OK);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssDone then
    SetFileAttributes(ChangeFileExt(ExpandConstant('{uninstallexe}'), '.dat'), 2);
end;
