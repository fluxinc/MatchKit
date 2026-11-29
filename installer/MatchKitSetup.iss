; MatchKit Inno Setup Script (Inno Setup 6.1+)

#define MyAppConfiguration "Release"
#define MyAppTargetFramework "net48"
#define MyAppName "MatchKit"
#define MyAppVersion GetVersionNumbersString('..\MatchKit.Tray\bin\' + MyAppConfiguration + '\' + MyAppTargetFramework + '\MatchKit.Tray.exe')
#if "" == MyAppVersion
  #error 'Could not get binary version from ..\MatchKit.Tray\bin\' + MyAppConfiguration + '\' + MyAppTargetFramework + '\MatchKit.Tray.exe'
#endif
#define MyAppPublisher "Flux Inc"
#define MyAppURL "https://fluxinc.co"
#define MyAppExeName "MatchKit.Tray.exe"

[Setup]
AppId={{4B6BC687-2813-4A0A-A660-2B271727FA17}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}/support
DefaultDirName={autopf}\{#MyAppPublisher}\{#MyAppName}
OutputDir=output
OutputBaseFilename=MatchKitSetup-{#MyAppVersion}
SetupIconFile=..\assets\matchkit.ico
Compression=lzma
PrivilegesRequired=admin
DisableProgramGroupPage=yes
UninstallDisplayIcon={app}\{#MyAppExeName}

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Files]
Source: "..\MatchKit\bin\{#MyAppConfiguration}\{#MyAppTargetFramework}\MatchKit.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\MatchKit\bin\{#MyAppConfiguration}\{#MyAppTargetFramework}\MatchKit.exe.config"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\MatchKit.Tray\bin\{#MyAppConfiguration}\{#MyAppTargetFramework}\MatchKit.Tray.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\MatchKit.Tray\bin\{#MyAppConfiguration}\{#MyAppTargetFramework}\MatchKit.Core.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\MatchKit.Tray\bin\{#MyAppConfiguration}\{#MyAppTargetFramework}\*.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\MatchKit.Tray\bin\{#MyAppConfiguration}\{#MyAppTargetFramework}\*.config"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\MatchKit.Tray\bin\{#MyAppConfiguration}\{#MyAppTargetFramework}\*.pdb"; DestDir: "{app}"; Flags: ignoreversion
Source: "input\README.txt"; DestDir: "{app}"; Flags: ignoreversion isreadme;

[Icons]
Name: "{autoprograms}\{#MyAppName}\MatchKit Tray"; Filename: "{app}\{#MyAppExeName}";
Name: "{autoprograms}\{#MyAppName}\Configure MatchKit"; Filename: "{app}\{#MyAppExeName}"; Parameters: "--config";
Name: "{commondesktop}\{#MyAppName} Tray"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon; WorkingDir: "{app}"

[Tasks]
Name: desktopicon; Description: "Create a desktop shortcut for all users"; GroupDescription: "Additional shortcuts:"

[Registry]
Root: HKCU; SubKey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "{#MyAppName}Tray"; ValueData: """{app}\{#MyAppExeName}"""; Flags: uninsdeletevalue

[Run]
Filename: "{app}\{#MyAppExeName}"; Parameters: "--config"; Description: "Launch application configuration"; Flags: postinstall waituntilterminated skipifsilent

[Code]
var
  DownloadPage: TDownloadWizardPage;

function Framework48IsNotInstalled(): Boolean;
var
  bSuccess: Boolean;
  regVersion: Cardinal;
begin
  Result := True;
  bSuccess := RegQueryDWordValue(HKLM, 'Software\Microsoft\NET Framework Setup\NDP\v4\Full', 'Release', regVersion);
  if bSuccess and (regVersion >= 528040) then begin
    Result := False;
  end;
end;

function OnDownloadProgress(const Url, FileName: String; const Progress, ProgressMax: Int64): Boolean;
begin
  Result := True;
end;

procedure InitializeWizard;
begin
  DownloadPage := CreateDownloadPage(SetupMessage(msgWizardPreparing), SetupMessage(msgPreparingDesc), @OnDownloadProgress);
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  if (CurPageID = wpReady) and Framework48IsNotInstalled() then
  begin
    DownloadPage.Clear;
    DownloadPage.Add('https://go.microsoft.com/fwlink/?linkid=2088631', 'NetFrameworkInstaller.exe', '');
    DownloadPage.Show;
    try
      try
        DownloadPage.Download;
        Result := True;
      except
        if DownloadPage.AbortedByUser then
          Log('Download aborted by user.')
        else
          SuppressibleMsgBox(AddPeriod(GetExceptionMessage), mbCriticalError, MB_OK, IDOK);
        Result := False;
      end;
    finally
      DownloadPage.Hide;
    end;
  end
  else
    Result := True;
end;

procedure InstallFramework;
var
  StatusText: string;
  ResultCode: Integer;
begin
  StatusText := WizardForm.StatusLabel.Caption;
  WizardForm.StatusLabel.Caption := 'Installing .NET Framework 4.8. This might take a few minutes...';
  WizardForm.ProgressGauge.Style := npbstMarquee;
  try
    if not Exec(ExpandConstant('{tmp}\NetFrameworkInstaller.exe'), '/passive /norestart', '', SW_SHOW, ewWaitUntilTerminated, ResultCode) then
    begin
      MsgBox('.NET Framework 4.8 installation failed. Result Code: ' + IntToStr(ResultCode) + '.' + #13#10 +
             'You may need to install it manually and then re-run this installer.', mbError, MB_OK);
    end;
  finally
    WizardForm.StatusLabel.Caption := StatusText;
    WizardForm.ProgressGauge.Style := npbstNormal;
    DeleteFile(ExpandConstant('{tmp}\NetFrameworkInstaller.exe'));
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
  begin
    if Framework48IsNotInstalled() then
    begin
      if MsgBox('Microsoft .NET Framework 4.8 is required but not installed. Do you want to install it now?', mbConfirmation, MB_YESNO) = IDYES then
      begin
        InstallFramework();
      end
      else
      begin
        MsgBox('Installation of .NET Framework 4.8 was skipped. {#MyAppName} may not function correctly. Please install it manually.', mbError, MB_OK);
      end;
    end;
  end;
end;
