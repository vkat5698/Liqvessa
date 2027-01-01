{ Included in [Code]. The sidecar only validates files/tasks and removes known
  app data. Inno's uninstall log remains the sole payload deletion manifest. }
const
  UninstallTaskName = '';
  UninstallRunOnceKey = 'Software\Microsoft\Windows\CurrentVersion\RunOnce';

var
  PreviousInstallRoot, PreviousUninstallExe: String;

function ProductUninstallKey: String;
begin
  { SetupSetting reads the final [Setup] directive, including a fixture's
    rewritten AppId. ExpandConstant resolves AppId's escaped opening brace. }
  Result := ExpandConstant('Software\Microsoft\Windows\CurrentVersion\Uninstall\{#SetupSetting("AppId")}_is1');
end;

function SameInstallPath(const Left, Right: String): Boolean;
begin
  Result := False;
  if (Length(Left) < 4) or (Length(Right) < 4) then Exit;
  if (Left[2] <> ':') or (Left[3] <> '\') or
     (Right[2] <> ':') or (Right[3] <> '\') then Exit;
  try
    Result := CompareText(RemoveBackslashUnlessRoot(ExpandFileName(Left)),
      RemoveBackslashUnlessRoot(ExpandFileName(Right))) = 0;
  except
    Result := False;
  end;
end;

function ReadRegisteredInstall(var Root, Uninstaller: String): Boolean;
var
  Location, Command, Tail, Leaf: String;
  ClosingQuote: Integer;
begin
  Result := False;
  Root := '';
  Uninstaller := '';
  { This product is non-admin and x64. Never fall back to another registry view,
    user, hive or an installation discovered by scanning unrelated keys. }
  if not RegQueryStringValue(HKCU64, ProductUninstallKey,
    'Inno Setup: App Path', Root) then Exit;
  if not RegQueryStringValue(HKCU64, ProductUninstallKey,
    'InstallLocation', Location) then Exit;
  if not SameInstallPath(Root, Location) then Exit;
  if not RegQueryStringValue(HKCU64, ProductUninstallKey,
    'UninstallString', Command) then Exit;
  if Copy(Command, 1, 1) <> '"' then Exit;
  ClosingQuote := Pos('"', Copy(Command, 2, Length(Command))) + 1;
  if ClosingQuote <= 1 then Exit;
  Uninstaller := Copy(Command, 2, ClosingQuote - 2);
  Tail := Copy(Command, ClosingQuote + 1, Length(Command));
  { UninstallLogging=yes adds /LOG. No arbitrary executable/arguments accepted. }
  if (Tail <> '') and (CompareText(Tail, ' /LOG') <> 0) then Exit;
  if not SameInstallPath(ExtractFileDir(Uninstaller), Root) then Exit;
  Leaf := Lowercase(ExtractFileName(Uninstaller));
  if (Length(Leaf) <> 12) or (Copy(Leaf, 1, 5) <> 'unins') or
     (Copy(Leaf, 9, 4) <> '.exe') then Exit;
  if (Leaf[6] < '0') or (Leaf[6] > '9') or
     (Leaf[7] < '0') or (Leaf[7] > '9') or
     (Leaf[8] < '0') or (Leaf[8] > '9') then Exit;
  Result := FileExists(Uninstaller);
end;

procedure RequireCurrentInstall;
var
  Root, Uninstaller: String;
begin
  if not ReadRegisteredInstall(Root, Uninstaller) then
    RaiseException(CustomMessage('CleanupStaleInstall'));
  if not SameInstallPath(Root, ExpandConstant('{app}')) or
     not SameInstallPath(Uninstaller, ExpandConstant('{uninstallexe}')) then
    RaiseException(CustomMessage('CleanupStaleInstall'));
end;

procedure CapturePreviousInstall;
begin
  { PrepareToInstall runs before Inno writes this installation's registration. }
  PreviousInstallRoot := '';
  PreviousUninstallExe := '';
  if not ReadRegisteredInstall(PreviousInstallRoot, PreviousUninstallExe) then
  begin
    PreviousInstallRoot := '';
    PreviousUninstallExe := '';
  end;
end;

function CleanupDataRoot: String;
begin
  Result := ExpandFileName(ExpandConstant('{localappdata}\AurelisStudio'));
end;

function UninstallRetryNameFor(const Uninstaller: String): String;
begin
  Result := 'AurelisStudio-Uninstall-' + Copy(GetSHA256OfString(
    Lowercase(Uninstaller)), 1, 24);
end;

function UninstallRetryCommandFor(const Uninstaller: String): String;
begin
  Result := '"' + Uninstaller +
    '" /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /LOG /AURELISDEFERRED=1';
end;

function UninstallRetryName: String;
begin
  Result := UninstallRetryNameFor(ExpandConstant('{uninstallexe}'));
end;

function UninstallRetryCommand: String;
begin
  Result := UninstallRetryCommandFor(ExpandConstant('{uninstallexe}'));
end;

procedure CancelPendingUninstallFor(const Uninstaller: String);
var
  Existing: String;
begin
  if RegQueryStringValue(HKCU, UninstallRunOnceKey, UninstallRetryNameFor(Uninstaller), Existing) then
    if Existing = UninstallRetryCommandFor(Uninstaller) then
      if not RegDeleteValue(HKCU, UninstallRunOnceKey, UninstallRetryNameFor(Uninstaller)) then
        RaiseException(CustomMessage('CleanupFailed'));
end;

procedure CancelPendingUninstall;
begin
  CancelPendingUninstallFor(ExpandConstant('{uninstallexe}'));
end;

procedure CancelPreviousPendingUninstall;
begin
  RequireCurrentInstall;
  if (PreviousUninstallExe <> '') and (PreviousInstallRoot <> '') then
    CancelPendingUninstallFor(PreviousUninstallExe);
end;

function RunCleanup(const Parameters: String): Integer;
var
  ExitCode: Integer;
begin
  Result := 3;
  if ExecAndLogOutput(ExpandConstant('{tmp}\Liqvessa.UninstallCleanup.exe'), Parameters,
    ExpandConstant('{tmp}'), SW_HIDE, ewWaitUntilTerminated, ExitCode, nil) then
    Result := ExitCode;
  Log('Uninstall sidecar ' + Parameters + ': exit ' + IntToStr(Result));
end;

procedure PrepareOwnedUninstall;
var
  Arguments, Existing: String;
  Code: Integer;
begin
  { Must precede Agent --shutdown and any shared data/RunOnce modification.
    An old-root uninstaller is not entitled to remove the current AppId key. }
  RequireCurrentInstall;
  { Refuse environment redirection: the Agent would otherwise restore a different
    session/data root. Custom portable data is never guessed or traversed. }
  if (GetEnv('AURELIS_DATA_DIR') <> '') or
     (GetEnv('AURELIS_SHELL_DISABLED') <> '') or
     (GetEnv('AURELIS_STARTUP_TEST_TASK') <> '') then
    RaiseException(CustomMessage('CleanupFailed'));
  if not CopyFile(ExpandConstant('{app}\{#PayloadDir}\Liqvessa.UninstallCleanup.exe'),
    ExpandConstant('{tmp}\Liqvessa.UninstallCleanup.exe'), False) then
    RaiseException(CustomMessage('CleanupFailed'));
  Arguments := ' "' + ExpandConstant('{app}') + '" "' + CleanupDataRoot + '"';
  if RunCleanup('--validate' + Arguments) <> 0 then
    RaiseException(CustomMessage('CleanupFailed'));
  if RunCleanup('--startup-check "' + ExpandConstant('{app}\{#PayloadDir}\Liqvessa.Agent.exe') +
    '" "' + UninstallTaskName + '"') <> 0 then
    RaiseException(CustomMessage('CleanupFailed'));
  if not RunAgent('--shutdown') then
    RaiseException(CustomMessage('AgentActionFailed'));
  if not RunAgent('--startup-disable-owned') then
    RaiseException(CustomMessage('AgentActionFailed'));
  if RunCleanup('--startup-absent "' + ExpandConstant('{app}\{#PayloadDir}\Liqvessa.Agent.exe') +
    '" "' + UninstallTaskName + '"') <> 0 then
    RaiseException(CustomMessage('CleanupFailed'));

  Code := RunCleanup('--check' + Arguments);
  { Recheck before either scheduling a retry or deleting shared data. }
  RequireCurrentInstall;
  if Code = 1 then
  begin
    if ExpandConstant('{param:AURELISDEFERRED|0}') <> '1' then
    begin
      if Length(UninstallRetryCommand) > 260 then
        RaiseException(CustomMessage('CleanupLongPath'));
      { Never overwrite another owner's value. Normal RunOnce consumes this
        value before execution; the deferred invocation never registers again. }
      if RegQueryStringValue(HKCU, UninstallRunOnceKey, UninstallRetryName, Existing) then
        if Existing <> UninstallRetryCommand then
          RaiseException(CustomMessage('CleanupFailed'));
      if not RegWriteStringValue(HKCU, UninstallRunOnceKey, UninstallRetryName,
        UninstallRetryCommand) then
        RaiseException(CustomMessage('CleanupFailed'));
      RaiseException(CustomMessage('CleanupDeferred'));
    end;
    RaiseException(CustomMessage('CleanupRetryFailed'));
  end;
  if Code <> 0 then
    RaiseException(CustomMessage('CleanupFailed'));
  Code := RunCleanup('--clean-data "' + CleanupDataRoot + '"');
  if (Code <> 0) and (Code <> 4) then
    RaiseException(CustomMessage('CleanupFailed'));
  if Code = 4 then
  begin
    Log(CustomMessage('CleanupForeignData'));
    SuppressibleMsgBox(CustomMessage('CleanupForeignData'), mbInformation, MB_OK, IDOK);
  end;
  CancelPendingUninstall;
end;
