; Supply all paths explicitly through build.ps1 -Installer.
#ifndef AppDirectory
  #error AppDirectory must name the complete published application payload
#endif
#ifndef OutputDirectory
  #error OutputDirectory must name the installer output directory
#endif
#ifndef AppVersion
  #define AppVersion "0.8.52"
#endif
#ifndef PayloadVersion
  #define PayloadVersion "0.8.52"
#endif
#define PayloadDir "app-" + PayloadVersion
#if !FileExists(AppDirectory + "\Liqvessa.UninstallCleanup.exe")
  #error AppDirectory must include the x64 Liqvessa.UninstallCleanup.exe sidecar
#endif

[Setup]
AppId={{8DD760AE-7E76-427A-BA37-DC689B8BCA10}
AppName=Liqvessa
AppVersion={#AppVersion}
VersionInfoVersion={#PayloadVersion}.0
AppPublisher=Liqvessa
DefaultDirName={localappdata}\Programs\Liqvessa
DefaultGroupName=Liqvessa
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
DisableDirPage=no
DisableProgramGroupPage=yes
UsePreviousAppDir=yes
UsePreviousTasks=yes
UsePreviousGroup=no
AllowNoIcons=yes
OutputDir={#OutputDirectory}
OutputBaseFilename=Liqvessa-{#AppVersion}-x64-Setup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
DisableWelcomePage=no
WizardImageFile=Liqvessa.bmp
WizardSmallImageFile=LiqvessaSmall.bmp
WizardImageStretch=yes
SetupIconFile={#AppDirectory}\Assets\Liqvessa.ico
UninstallDisplayIcon={app}\{#PayloadDir}\Liqvessa.Studio.exe
UninstallDisplayName=Liqvessa {#AppVersion}
UninstallLogMode=append
CloseApplications=no
RestartApplications=no
RestartIfNeededByRun=no
SetupLogging=yes
UninstallLogging=yes
SetupMutex=AurelisStudioPerUserSetup

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"

[CustomMessages]
english.StartAtSignIn=Start Liqvessa at Windows sign-in
russian.StartAtSignIn=Запускать Liqvessa при входе в Windows
english.LaunchStudio=Launch Liqvessa
russian.LaunchStudio=Запустить Liqvessa
english.ExistingPayload=The selected folder already contains {#PayloadDir}. Its shell DLLs may still be loaded. Choose another writable installation folder, or uninstall this version and remove its remaining version folder after signing out of Windows.
russian.ExistingPayload=В выбранной папке уже есть {#PayloadDir}. DLL оболочки могут быть загружены. Выберите другую доступную для записи папку либо удалите эту версию и после выхода из Windows удалите оставшуюся папку версии.
english.AgentActionFailed=Liqvessa could not complete recovery or the selected sign-in setting. The application files and user profiles are retained. See the setup log and the Liqvessa agent.log in your local application data. Retry the Agent command before removing files.
russian.AgentActionFailed=Не удалось завершить восстановление Liqvessa или применить выбранную настройку автозапуска. Файлы приложения и профили сохранены. См. журнал установки и agent.log в локальных данных Liqvessa. Повторите команду Agent перед удалением файлов.
english.CleanupFailed=Uninstall is incomplete. Liqvessa could not safely validate ownership, paths, recovery state or data removal. Recovery files are retained. See the uninstall log; resolve the reported problem and retry. No automatic retry was scheduled for this error.
russian.CleanupFailed=Удаление не завершено: не удалось безопасно проверить владельца, пути, восстановление или удаление данных. Файлы восстановления сохранены. См. журнал удаления, устраните причину и повторите попытку. Для этой ошибки автоматический повтор не назначен.
english.CleanupDeferred=Uninstall is incomplete because application files are still in use. Styling was restored and owned startup was disabled. Liqvessa retained its files and settings and registered ONE uninstall retry at your next Windows sign-in. Save your work and sign out or restart when convenient. Explorer will not be restarted automatically.
russian.CleanupDeferred=Удаление не завершено: файлы приложения заняты. Оформление восстановлено, принадлежащий этой версии автозапуск отключён. Файлы и настройки сохранены. Назначена ОДНА попытка удаления при следующем входе в Windows. Сохраните работу и выйдите из системы или перезагрузите компьютер в удобное время. Автоматического перезапуска Проводника не будет.
english.CleanupRetryFailed=The single deferred uninstall attempt is incomplete because files are still in use. No further automatic retry was registered. Files and recovery data remain available; close Liqvessa and retry uninstall manually. See the uninstall log.
russian.CleanupRetryFailed=Единственная отложенная попытка удаления не завершена: файлы по-прежнему заняты. Новый автоматический повтор не назначен. Файлы и данные восстановления сохранены. Закройте Liqvessa и повторите удаление вручную. См. журнал удаления.
english.CleanupLongPath=Uninstall is incomplete because files are in use. The custom installation path exceeds the Windows RunOnce command limit, so no automatic retry was scheduled. Files and settings are retained. Save your work, sign out or restart when convenient, then run this uninstaller manually.
russian.CleanupLongPath=Удаление не завершено: файлы заняты. Путь установки превышает допустимую длину команды Windows RunOnce, поэтому автоматический повтор не назначен. Файлы и настройки сохранены. Сохраните работу, выйдите из системы или перезагрузите компьютер в удобное время, затем запустите это удаление вручную.
english.CleanupForeignData=Known Liqvessa settings and logs were removed. Unrecognized files in the application data directory were preserved; review that directory manually if desired. Exported documents are never removed by this cleanup.
russian.CleanupForeignData=Известные настройки и журналы Liqvessa удалены. Неизвестные файлы в папке данных сохранены; при необходимости проверьте её вручную. Экспортированные документы не удаляются этой процедурой.
english.CleanupStaleInstall=Uninstall was stopped before shutting down Liqvessa or removing files. This uninstaller does not match the currently registered Liqvessa installation, or its registration cannot be verified. Use the current installation's uninstaller. Shared settings and uninstall registration were not removed.
russian.CleanupStaleInstall=Удаление остановлено до завершения работы Liqvessa и удаления файлов. Эта программа удаления не соответствует зарегистрированной установке Liqvessa либо её регистрацию невозможно проверить. Используйте программу удаления текущей установки. Общие настройки и запись установленного приложения не удалены.

[Tasks]
; Inno persists this choice for the same per-user AppId. /TASKS overrides it.
Name: "startup"; Description: "{cm:StartAtSignIn}"; Flags: unchecked

[Files]
; No deletion of prior versions, shared/system files, registration or restartreplace.
Source: "{#AppDirectory}\*"; DestDir: "{app}\{#PayloadDir}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
; Match Register-Shortcut.ps1's existing product launcher rather than duplicating it.
; Explicit Check also honors /NOICONS for this root Programs entry (outside {group}).
Name: "{autoprograms}\Liqvessa"; Filename: "{app}\{#PayloadDir}\Liqvessa.Studio.exe"; WorkingDir: "{app}\{#PayloadDir}"; Check: not WizardNoIcons


[Run]
Filename: "{app}\{#PayloadDir}\Liqvessa.Studio.exe"; WorkingDir: "{app}\{#PayloadDir}"; Description: "{cm:LaunchStudio}"; Flags: postinstall nowait skipifsilent unchecked; Check: AgentActionsSucceeded

[Code]
var
  AgentConfigurationOK: Boolean;

function AgentActionsSucceeded: Boolean;
begin
  Result := AgentConfigurationOK;
end;

function RunAgent(const Parameters: String): Boolean;
var
  AgentPath: String;
  ExitCode: Integer;
begin
  AgentPath := ExpandConstant('{app}\{#PayloadDir}\Liqvessa.Agent.exe');
  Result := False;
  if not FileExists(AgentPath) then
  begin
    Log('Recovery executable is missing: ' + AgentPath);
    Exit;
  end;
  Log('Running Liqvessa Agent ' + Parameters);
  if not Exec(AgentPath, Parameters, ExtractFileDir(AgentPath), SW_HIDE,
    ewWaitUntilTerminated, ExitCode) then
  begin
    Log('Cannot execute Agent: ' + SysErrorMessage(ExitCode));
    Exit;
  end;
  Log('Agent exit code: ' + IntToStr(ExitCode));
  Result := ExitCode = 0;
end;

#include "UninstallCleanup.iss"

procedure RemoveOwnedLegacyLink(const LinkPath, ExpectedLeaf: String);
var
  Shell, Link: Variant;
  Target, Directory, Parent: String;
begin
  if not FileExists(LinkPath) then Exit;
  try
    Shell := CreateOleObject('WScript.Shell');
    Link := Shell.CreateShortcut(LinkPath);
    Target := Link.TargetPath;
    if CompareText(ExtractFileName(Target), ExpectedLeaf) <> 0 then Exit;
    Directory := ExtractFileDir(Target);
    Parent := ExtractFileDir(Directory);
    if not SameInstallPath(Directory, ExpandConstant('{app}')) and
       not SameInstallPath(Parent, ExpandConstant('{app}')) and
       not SameInstallPath(Directory, PreviousInstallRoot) and
       not SameInstallPath(Parent, PreviousInstallRoot) then Exit;
    if DeleteFile(LinkPath) then Log('Removed owned legacy shortcut: ' + LinkPath);
  except
    Log('Legacy shortcut retained: ' + LinkPath + ': ' + GetExceptionMessage);
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if DirExists(ExpandConstant('{app}\{#PayloadDir}')) or
     FileExists(ExpandConstant('{app}\{#PayloadDir}')) then
    Result := CustomMessage('ExistingPayload');
  if Result = '' then
    CapturePreviousInstall;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  StartupCommand: String;
begin
  if CurStep = ssPostInstall then
  begin
    { Run the NEW Agent, whose CLI must handle both absent and older instances.
      The old payload is never overwritten or deleted during an update. }
    AgentConfigurationOK := RunAgent('--prepare-update');
    if AgentConfigurationOK then
    begin
      if WizardIsTaskSelected('startup') then
        StartupCommand := '--startup-enable'
      else
        StartupCommand := '--startup-disable';
      AgentConfigurationOK := RunAgent(StartupCommand);
    end;
    if AgentConfigurationOK then
      AgentConfigurationOK := RunAgent('--resume-update');
    if AgentConfigurationOK then
    begin
      { Only successful setup cancels the exact current/prior-root commands.
        Prior identity was captured before Inno replaced the AppId registration. }
      CancelPendingUninstall;
      CancelPreviousPendingUninstall;
      RemoveOwnedLegacyLink(ExpandConstant('{autoprograms}\AURELIS Studio.lnk'), 'Aurelis.Studio.exe');
      RemoveOwnedLegacyLink(ExpandConstant('{autoprograms}\AURELIS Studio\AURELIS documentation.lnk'), 'README.md');
      { RemoveDir succeeds only for an empty old group; unrelated contents remain. }
      RemoveDir(ExpandConstant('{autoprograms}\AURELIS Studio'));
    end;
    if not AgentConfigurationOK then
      SuppressibleMsgBox(CustomMessage('AgentActionFailed'), mbError, MB_OK, IDOK);
  end;
end;

function GetCustomSetupExitCode: Integer;
begin
  Result := 0;
  if not AgentConfigurationOK then
    Result := 10;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
  begin
    { Fatal failures here precede Inno's log-based payload removal. }
    PrepareOwnedUninstall;
  end;
end;
