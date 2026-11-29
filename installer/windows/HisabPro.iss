#ifndef PublishDir
  #error PublishDir must point to the Windows desktop publish folder.
#endif
#ifndef HelperDir
  #error HelperDir must point to the Windows activation helper publish folder.
#endif
#ifndef SetupOutputDir
  #error SetupOutputDir must be supplied.
#endif
#ifndef AppVersion
  #define AppVersion "1.0.3"
#endif
#ifndef ActivationId
  #error ActivationId must be supplied from the customer activation manifest.
#endif

[Setup]
AppId={{99D932E2-D23E-48B9-83D0-BA8F3819EB71}
AppName=HisabPro
AppVersion={#AppVersion}
AppPublisher=EngineerSquare
DefaultDirName={localappdata}\Programs\HisabPro
DefaultGroupName=HisabPro
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir={#SetupOutputDir}
OutputBaseFilename=HisabPro-Setup-{#ActivationId}
SetupIconFile=..\..\src\HisabPro.Desktop\Assets\hisabpro-app.ico
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
DisableProgramGroupPage=yes
UninstallDisplayIcon={app}\HisabPro.Desktop.exe
CloseApplications=yes

[Files]
; Extract the helper first; it is used before normal application files are installed.
Source: "{#HelperDir}\*"; DestDir: "{tmp}\activation-helper"; Flags: dontcopy recursesubdirs
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\HisabPro"; Filename: "{app}\HisabPro.Desktop.exe"

[Run]
Filename: "{app}\HisabPro.Desktop.exe"; Description: "Open HisabPro"; Flags: nowait postinstall skipifsilent

[Code]
var
  ActivationPage: TInputQueryWizardPage;
  AlreadyActivated: Boolean;

function RunActivationHelper(const Parameters: String): Integer;
var
  ExitCode: Integer;
begin
  Result := -1;
  if Exec(ExpandConstant('{tmp}\activation-helper\HisabPro.Activate.exe'),
    Parameters, ExpandConstant('{tmp}\activation-helper'), SW_HIDE,
    ewWaitUntilTerminated, ExitCode) then
    Result := ExitCode;
end;

procedure InitializeWizard;
begin
  ExtractTemporaryFiles('{tmp}\activation-helper\*');
  AlreadyActivated := RunActivationHelper('--check') = 0;
  ActivationPage := CreateInputQueryPage(wpSelectDir, 'Activate this computer',
    'Enter the five-digit code supplied with this installer.',
    'Connect to the internet once to activate. The code can activate one computer. Later use is offline.');
  ActivationPage.Add('Five-digit activation code:', False);
  ActivationPage.Edits[0].MaxLength := 5;
end;

function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result := (PageID = ActivationPage.ID) and AlreadyActivated;
end;

function ValidCode(const Code: String): Boolean;
var
  I: Integer;
begin
  Result := False;
  if Length(Code) <> 5 then Exit;
  if (Code[1] < '1') or (Code[1] > '9') then Exit;
  for I := 2 to 5 do
    if (Code[I] < '0') or (Code[I] > '9') then Exit;
  Result := True;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if (CurPageID = ActivationPage.ID) and not AlreadyActivated then begin
    Result := ValidCode(ActivationPage.Values[0]);
    if not Result then MsgBox('Enter the five-digit activation code supplied with this installer.', mbError, MB_OK);
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  InputFile, OutputFile: String;
  MessageText: AnsiString;
  ExitCode: Integer;
begin
  Result := '';
  if AlreadyActivated then Exit;
  if not ValidCode(ActivationPage.Values[0]) then begin
    Result := 'A valid five-digit activation code is required before installation.';
    Exit;
  end;
  InputFile := ExpandConstant('{tmp}\activation-input.txt');
  OutputFile := ExpandConstant('{tmp}\activation-result.txt');
  if not SaveStringToFile(InputFile, ActivationPage.Values[0], False) then begin
    Result := 'Setup could not prepare activation. Check temporary-folder permissions.';
    Exit;
  end;
  DeleteFile(OutputFile);
  try
    ExitCode := RunActivationHelper('--activate-file "' + InputFile + '" --result-file "' + OutputFile + '"');
  finally
    DeleteFile(InputFile);
  end;
  if ExitCode <> 0 then begin
    if LoadStringFromFile(OutputFile, MessageText) then Result := String(MessageText)
    else Result := 'Activation could not complete. Connect to the internet and try again, or contact HisabPro support.';
    DeleteFile(OutputFile);
    Exit;
  end;
  DeleteFile(OutputFile);
  AlreadyActivated := RunActivationHelper('--check') = 0;
  if not AlreadyActivated then Result := 'The saved activation could not be verified. Contact HisabPro support.';
  ActivationPage.Values[0] := '';
end;
