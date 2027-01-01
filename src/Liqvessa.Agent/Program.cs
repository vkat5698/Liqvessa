using System.IO.Pipes;
using System.Text.Json;
using Liqvessa.Core;
using Liqvessa.Runtime;

if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041)) return 2;
if (args.Length == 1 && args[0] is "--startup-enable" or "--startup-disable" or "--startup-disable-owned" or "--startup-status" or "--shutdown" or "--prepare-update" or "--resume-update")
{
    try
    {
        if(args[0]=="--shutdown") return (await ResidentApplication.ShutdownAsync()).Ok ? 0 : 1;
        if(args[0]=="--prepare-update") return (await UpdateLifecycle.PrepareAsync()).Ok ? 0 : 1;
        if(args[0]=="--resume-update") return (await UpdateLifecycle.ResumeAsync()).Ok ? 0 : 1;
        var registration=StartupRegistrationContext.Create();
        if(args[0]=="--startup-disable-owned"){
            var old=await registration.ReadAsync();
            if(string.Equals(old.Executable,Path.Combine(AppContext.BaseDirectory,"Liqvessa.Agent.exe"),StringComparison.OrdinalIgnoreCase))await registration.SetAsync(false);
        }
        else if(args[0]!="--startup-status")await registration.SetAsync(args[0]=="--startup-enable");
        var current=await registration.ReadAsync();
        ProfileStore.AtomicWrite(Path.Combine(ProfileStore.Root,"startup-result.json"),JsonSerializer.Serialize(current,ProfileStore.Json));
        return 0;
    }
    catch(Exception error){Log(error);return 1;}
}
if (args.Length == 1 && args[0] is "--restore" or "--restore-previous" or "--status" or "--stop")
{
    try
    {
        var reply = await AgentClient.Send(new(args[0][2..]), safeStart: args[0] != "--status");
        ProfileStore.AtomicWrite(Path.Combine(ProfileStore.Root, "last-cli-result.json"), JsonSerializer.Serialize(reply, ProfileStore.Json));
        return reply.Ok ? 0 : 1;
    }
    catch (Exception error) { Log(error); return 1; }
}
if (args.Length != 1 || args[0] is not ("--serve" or "--serve-safe" or "--bootstrap" or "--preserve-start" or "--studio" or "--studio-safe")) return 2;
bool protectedSession=args[0]=="--preserve-start";
bool preserveStartOnBoot=protectedSession||args[0] is "--studio" or "--studio-safe";
using var mutex = new Mutex(true, "Local\\" + AgentClient.PipeName, out bool created);
if (!created) return preserveStartOnBoot?3:0;
try
{
    if(preserveStartOnBoot)
    {
        ScopedActiveState.PreparePreservedStart(()=>protectedSession&&AnotherAgentRunning());
        if(protectedSession&&AnotherAgentRunning())return 3;
    }
    bool isolated=Environment.GetEnvironmentVariable("AURELIS_SHELL_DISABLED")=="1";
    bool safeStartup = args[0] is "--serve-safe" or "--studio-safe";
    bool safeRequestedEnabled = false;
    var uptime = System.Diagnostics.Stopwatch.StartNew();
    int exiting=0;
    using var tray=new NativeTray(value=>{
        if(value==TrayAction.Exit){if(Interlocked.CompareExchange(ref exiting,1,0)!=0)return;}
        else if(Volatile.Read(ref exiting)!=0)return;
        _=Task.Run(async()=>{
            try{
                if(value!=TrayAction.Exit&&Volatile.Read(ref exiting)!=0)return;
                if(value==TrayAction.Settings)await ResidentApplication.OpenSettingsAsync();
                else if(value==TrayAction.Restore)await AgentClient.Send(new("restore"),start:false);
                else if(value==TrayAction.Exit){
                    var result=await ResidentApplication.ShutdownAsync();
                    if(!result.Ok){Interlocked.Exchange(ref exiting,0);Log(new IOException(result.Message));}
                }
            }catch(Exception error){if(value==TrayAction.Exit)Interlocked.Exchange(ref exiting,0);Log(error);}
        });
    },()=>{try{return ProfileStore.Read(Path.Combine(ProfileStore.Root,"profile.json")).Language=="en";}catch{return false;}},
        enabled:!isolated||Environment.GetEnvironmentVariable("AURELIS_TRAY_TEST")=="1");
    var session = new WindowSession();
    var shell = new ShellSession();
    var startShell = new ShellSession();
    var explorer = new ExplorerSession();
    string? recoveryFailure = null;
    string? activeFailure = null;
    // Establish the protected state before any automatic recovery/controller call.
    // Unknown scoped intent is never interpreted as legacy/global.
    bool scopedMode=true;
    string legacyActivePath=Path.Combine(ProfileStore.Root,"active.json");
    string activePath=ScopedActiveState.PathName;
    ActiveState state=new(false,new());
    ActiveState? confirmedState=null;
    ActiveState? loadedAtStart=null;
    bool startupRecoveryPending=false;
    try
    {
        scopedMode=preserveStartOnBoot||ScopedActiveState.Exists();
        activePath=scopedMode?ScopedActiveState.PathName:legacyActivePath;
        if(scopedMode||File.Exists(activePath)||Directory.Exists(activePath))
            loadedAtStart=ReadActiveState();
    }
    catch(Exception error) when(error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or System.Text.DecoderFallbackException)
    {
        activeFailure=$"Active state unknown/unrestored; original preserved at {activePath}: {error.Message}";
        Log(error);
    }
    if(loadedAtStart is not null)state=loadedAtStart with {Enabled=false};
    bool recovered=(activeFailure is null||!scopedMode)&&RestoreAll();
    if(loadedAtStart is { } loaded)
    {
        safeRequestedEnabled=safeStartup&&loaded.Enabled;
        startupRecoveryPending=loaded.Enabled&&!recovered&&!safeStartup;
        state=loaded with{Enabled=recovered&&loaded.Enabled&&!safeStartup};
    }
    // Keep saved intent intact. A temporary capture restriction is evaluated
    // for each refresh and must not survive as a permanently disabled setting.
    Task<NamedPipeServerStream>? pending = null;
    using var desktop = new DesktopEvents();
    Task? windowChanged = null;
    bool stopRequested = false;
    if (state.Enabled)
    {
        try { Refresh(true); }
        catch (Exception error) { PauseForRecovery(error); }
    }
    LogStartup("initial");
    Task heartbeat = Task.Delay(2000);
    while (!stopRequested)
    {
        pending ??= Accept();
        windowChanged ??= desktop.WaitAsync();
        var trigger = await Task.WhenAny(pending, heartbeat, windowChanged);
        bool receivedWindowEvent = trigger == windowChanged;
        if (receivedWindowEvent) windowChanged = null;
        if (trigger == pending)
        {
            using var pipe = await pending;
            pending = null;
            try
            {
                using var reader = new StreamReader(pipe, System.Text.Encoding.UTF8, false, 1024, true);
                using var writer = new StreamWriter(pipe, new System.Text.UTF8Encoding(false), 1024, true) { AutoFlush = true };
                var request = JsonSerializer.Deserialize<AgentRequest>(await AgentClient.ReadBounded(reader), AgentClient.WireJson)
                    ?? throw new InvalidDataException("Invalid request.");
                AgentReply reply;
                try
                {
                    string? scopedTarget=ScopedAppearance.CommandTarget(request.Command);
                    bool routeAcknowledged=false;
                    switch (request.Command)
                    {
                        case "status": break;
                        case "scope-capabilities":
                            routeAcknowledged=true;
                            break;
                        case "apply-scoped-start":
                        case "apply-scoped-all":
                            if(protectedSession)throw new InvalidOperationException("This agent was launched with Start protection.");
                            goto case "apply-scoped-windows";
                        case "apply-scoped-windows":
                        case "apply-scoped-menus":
                        case "apply-scoped-taskbar":
                        case "apply-scoped-material":
                            ApplyScoped(scopedTarget??throw new InvalidDataException("Unknown scoped target."),
                                request.Profile??throw new InvalidDataException("Missing scoped profile."));
                            routeAcknowledged=true;
                            break;
                        case "window-opacity":
                            if(request.Opacity is not int opacity || opacity is < 0 or > 100)
                                throw new InvalidDataException("Opacity must be 0..100.");
                            if(!state.Enabled||!state.Profile.WindowGlass.Enabled||!state.Profile.WindowGlass.Explorer||state.Profile.Scope!="userWindows")
                                throw new InvalidOperationException("Сначала включите стекло Проводника кнопкой применения / Apply Explorer glass first.");
                            var opacityProfile=state.Profile with { WindowGlass=state.Profile.WindowGlass with { Opacity=opacity } };
                            if(scopedMode)
                                CommitScoped(state with{Profile=opacityProfile},AppearanceRoutes.Explorer,backUp:false);
                            else
                            {
                                SaveState(state with{Profile=opacityProfile});
                                explorer.Apply(CaptureSafety.Normalize(state.Profile));
                                if(confirmedState is not null)
                                    confirmedState=ShellOkay()&&explorer.Ok&&session.ApplySucceeded?state:null;
                            }
                            break;
                        case "apply":
                            if(scopedMode)throw new InvalidOperationException("Global apply is disabled while Start is excluded; use the scoped editor.");
                            ApplyProfile(request.Profile ?? throw new InvalidDataException("Missing profile."));
                            break;
                        case "restore-previous":
                            // Read/validate before touching active intent or any surface.
                            if(scopedMode)
                            {
                                var prior=ScopedActiveState.ReadPrevious();
                                var before=state.Profile.ShellTarget(true);
                                var redo=prior.Profile;
                                bool restoreStart=!protectedSession&&(state.ManagesStart||prior.ManagesStart);
                                if(!restoreStart&&(redo.Shell.Start!=state.Profile.Shell.Start||redo.ShellTarget(true)!=before))
                                    redo=redo with{Shell=redo.Shell with{Start=state.Profile.Shell.Start??before}};
                                CommitScoped(prior with {Profile=redo,ManagesStart=restoreStart&&prior.ManagesStart},
                                    restoreStart?AppearanceRoutes.All:AppearanceRoutes.WithoutStart,backUp:true);
                                routeAcknowledged=true;
                                break;
                            }
                            var previous = PreviousActiveState.Read();
                            if (activeFailure is not null) throw new InvalidOperationException(Report());
                            if (!RestoreAll()) throw new IOException(Report());
                            ApplyProfile(previous.Profile);
                            break;
                        case "suspend-for-update":
                        case "shutdown":
                            Interlocked.Exchange(ref exiting,1);
                            if(!await ResidentApplication.CloseSettingsAsync())
                                throw new IOException("Settings did not close. Recovery and shutdown were not started; retry Exit.");
                            goto case "stop";
                        case "stop":
                        case "restore":
                            bool resumeAfterUpdate = request.Command == "suspend-for-update" && (state.Enabled || startupRecoveryPending || safeRequestedEnabled);
                            // An explicit user stop always cancels automatic startup recovery.
                            startupRecoveryPending = false;
                            confirmedState = null;
                            state = state with { Enabled = false };
                            Exception? persistenceError = null;
                            if (activeFailure is not null)
                            {
                                try
                                {
                                    // Retry only an actual, validated original. Missing/unreadable
                                    // data must never turn the fallback into a replacement profile.
                                    state = ReadActiveState() with { Enabled = false };
                                    activeFailure = null;
                                }
                                catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
                                {
                                    activeFailure = $"Active state unknown/unrestored; original preserved at {activePath}: {error.Message}";
                                    Log(error);
                                }
                            }
                            // Record pending recovery before persisting disabled state, too.
                            // Never replace an unreadable active original with the fallback profile.
                            bool restored = RestoreAll(() => {
                                if (activeFailure is null)
                                    try { SaveState(state); } catch (Exception error) { persistenceError = error; throw; }
                            });
                            if (persistenceError is not null)
                                recoveryFailure = (recoveryFailure is null ? "" : recoveryFailure + " | ") + "Styling disabled; could not persist recovery. Retry Restore: " + persistenceError.Message;
                            if (request.Command == "suspend-for-update" && restored && activeFailure is null && persistenceError is null && resumeAfterUpdate)
                                PersistState(state with{Enabled=true});
                            stopRequested = (request.Command is "stop" or "shutdown" or "suspend-for-update") && restored && activeFailure is null && persistenceError is null;
                            break;
                        default: throw new InvalidDataException("Unknown command.");
                    }
                    bool okay = routeAcknowledged || (activeFailure is null && recoveryFailure is null &&
                        (request.Command=="window-opacity" ? explorer.Ok : request.Command is not ("restore" or "stop" or "shutdown" or "suspend-for-update") ? ShellOkay() && explorer.Ok && (!state.Enabled || !state.Profile.WindowGlass.Enabled || session.ApplySucceeded) : session.Tracked == 0 && ShellOkay() && explorer.Ok));
                    if(request.Command is "shutdown" or "suspend-for-update" && !okay)Interlocked.Exchange(ref exiting,0);
                    string captureNotice=CaptureSafety.RemoteAccessDetected?" | Совместимый режим удалённого доступа: живой захват отключён / Remote compatibility: live capture disabled":"";
                    if(request.Profile?.Material is {Enabled:true,AllowCaptureExclusion:false})captureNotice+=" | Живой захват требует отдельного разрешения / Live capture requires explicit permission";
                    string response=request.Command=="scope-capabilities"?ScopedAppearance.Capability:
                        scopedTarget is not null&&routeAcknowledged?ScopedAppearance.Capability+":"+scopedTarget:Report()+captureNotice;
                    reply = new(okay, response, session.Tracked, state.Enabled);
                }
                catch (Exception error) { if(request.Command is "shutdown" or "suspend-for-update")Interlocked.Exchange(ref exiting,0);Log(error); reply = new(false, error.Message, session.Tracked, state.Enabled); }
                reply=reply with{TrayReady=tray.Ready, Diagnostics=Diagnostics()};
                await writer.WriteLineAsync(JsonSerializer.Serialize(reply, AgentClient.WireJson));
            }
            catch (Exception error) when (error is IOException or OperationCanceledException or JsonException or InvalidDataException) { Log(error); }
        }
        bool heartbeatDue=heartbeat.IsCompleted;
        bool startupRecoveredThisTick = false;
        if (startupRecoveryPending && heartbeatDue)
        {
            try
            {
                // Re-read durable intent. A newer explicit disable must win over
                // an earlier failed startup; never manufacture a default profile.
                var saved = ReadActiveState();
                if (!saved.Enabled) { startupRecoveryPending = false; state = saved; }
                else if (RestoreAll())
                {
                    state = saved;
                    Refresh(true);
                    startupRecoveryPending = false;
                    startupRecoveredThisTick = true;
                    LogStartup("recovered");
                }
            }
            catch (Exception error)
            {
                state = state with { Enabled = false };
                Log(error);
                RestoreAll();
                recoveryFailure = "Startup retry pending / Автоприменение ожидает восстановления: " + error.Message;
            }
        }
        if (!startupRecoveredThisTick && state.Enabled && (heartbeatDue || receivedWindowEvent))
        {
            try { Refresh(heartbeatDue); }
            catch (Exception error)
            {
                PauseForRecovery(error);
            }
        }
        if (heartbeatDue) heartbeat = Task.Delay(2000);
    }
    return 0;
    ActiveState ReadActiveState()
    {
        if(scopedMode)return ScopedActiveState.ReadFile(activePath);
        return ReadLegacyState();
    }

    ActiveState ReadLegacyState()
    {
        // Validate and read the same snapshot; a concurrent writer must not grow it after the size check.
        using var snapshot = new FileStream(activePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (snapshot.Length > 131072) throw new InvalidDataException("Active state exceeds 128 KB.");
        using var reader = new StreamReader(snapshot, detectEncodingFromByteOrderMarks: true);
        var loaded = JsonSerializer.Deserialize<ActiveState>(reader.ReadToEnd(), ProfileStore.Json)
            ?? throw new InvalidDataException("Empty active state.");
        if (loaded.Profile is null) throw new InvalidDataException("Missing active profile.");
        loaded.Profile.Validate();
        return loaded;
    }
    string Report() => explorer.Report + " | " + session.LastReport + " | " + shell.Report +
        (scopedMode&&state.ManagesStart&&!protectedSession?" | "+startShell.Report:"") +
        (startupRecoveryPending ? " | Startup retry pending / Автоприменение будет повторено автоматически" : "") +
        (recoveryFailure is null ? "" : " | " + recoveryFailure) + (activeFailure is null ? "" : " | " + activeFailure);
    bool RestoreAll(Action? persistDisabledState = null)
    {
        LocalCaptureSession.End();
        var errors = new List<string>();
        Attempt("Recovery checkpoint", () => { RecoveryCheckpoint.Begin(); return true; });
        if (errors.Count == 0 && persistDisabledState is not null)
            Attempt("Active state", () => { persistDisabledState(); return true; });
        Attempt("DWM journal", session.Restore);
        Attempt("Explorer", explorer.Restore);
        if(scopedMode&&state.ManagesStart&&!protectedSession)
            Attempt("Start",startShell.RestoreStart);
        if((ScopedAppearance.RecoveryRoutes(scopedMode)&AppearanceRoutes.Start)==0)
            Attempt("Taskbar",shell.RestoreTaskbar);
        else
            Attempt("Shell",shell.Restore);
        if (errors.Count == 0)
            Attempt("Recovery checkpoint completion", () => { RecoveryCheckpoint.Complete(); return true; });
        recoveryFailure = errors.Count == 0 ? null : "Recovery incomplete / Восстановление не завершено: " + string.Join(" | ", errors);
        return errors.Count == 0;
        void Attempt(string target, Func<bool> restore)
        {
            try { if (!restore()) errors.Add(target + ": unrestored"); }
            catch (Exception error) { errors.Add(target + ": " + error.Message); Log(error); }
        }
    }
    void Refresh(bool includeShell)
    {
        if(includeShell)LocalWorkPreference.RefreshLease(state.Enabled&&state.Profile.Material is{Enabled:true,AllowCaptureExclusion:true});
        var effective=CaptureSafety.Normalize(state.Profile);
        var routes=ScopedAppearance.RefreshRoutes(scopedMode,includeShell);
        if(scopedMode&&state.ManagesStart&&!protectedSession&&(includeShell||WindowsCompatibility.Windows10))routes|=AppearanceRoutes.Start;
        if(scopedMode)
            ScopedAppearance.Dispatch(routes,()=>explorer.Apply(effective),
                ()=>{if(effective.WindowGlass.Enabled)session.ApplyNew(effective);},
                ()=>shell.ApplyTaskbar(effective),()=>startShell.ApplyStart(effective));
        else
        {
            explorer.Apply(effective);
            if(effective.WindowGlass.Enabled)session.ApplyNew(effective);
            if(includeShell)shell.Apply(effective);
        }
        bool windowsOkay = !effective.WindowGlass.Enabled || session.ApplySucceeded;
        if (!windowsOkay) confirmedState = null;
        if (includeShell)
            confirmedState = state.Enabled && ShellOkay() && explorer.Ok && windowsOkay ? state : null;
    }
    bool ShellOkay()=>shell.Ok&&(!state.ManagesStart||protectedSession||startShell.Ok);

    void ApplyScoped(string target,ThemeProfile requested)
    {
        if(activeFailure is not null||recoveryFailure is not null||startupRecoveryPending)
            throw new InvalidOperationException(Report());
        var next=ScopedAppearance.Build(state,target,requested);
        if(!scopedMode)
        {
            // Commit the barrier before any renderer action. A crash or failed
            // renderer must never cause the next startup to include Start.
            ScopedActiveState.Write(state);
            scopedMode=true;
            activePath=ScopedActiveState.PathName;
        }
        if(target=="material"&&!next.Enabled)
        {
            SaveState(next);
            return;
        }
        var routes=ScopedAppearance.Routes(target);
        if(target=="material"&&state.ManagesStart&&!protectedSession)routes|=AppearanceRoutes.Start;
        CommitScoped(next,routes,backUp:true);
    }

    void CommitScoped(ActiveState next,AppearanceRoutes routes,bool backUp)
    {
        if(!scopedMode||activeFailure is not null||recoveryFailure is not null||startupRecoveryPending)
            throw new InvalidOperationException(Report());
        next=next with{Profile=CapturePolicy.Normalize(next.Profile,false)};
        next.Profile.Validate();
        var before=state;
        var predecessor=confirmedState;
        try { ScopedAppearance.Transact(before,next,routes,ApplyScopedRoute,SaveState); }
        catch(AggregateException error)
        {
            confirmedState=null;
            recoveryFailure=error.Message;
            Log(error);
            throw;
        }
        confirmedState=state.Enabled&&ShellOkay()&&explorer.Ok&&(!state.Profile.WindowGlass.Enabled||session.ApplySucceeded)?state:null;
        if(backUp&&predecessor is {Enabled:true}&&confirmedState is not null&&
           JsonSerializer.Serialize(predecessor,ProfileStore.Json)!=JsonSerializer.Serialize(state,ProfileStore.Json))
        {
            try { ScopedActiveState.WritePrevious(predecessor); }
            catch(Exception error) { throw new IOException("Scope applied; previous state backup could not be saved.",error); }
        }
        void ApplyScopedRoute(ActiveState candidate,AppearanceRoutes selected)
        {
            if(selected!=AppearanceRoutes.Explorer)
                LocalWorkPreference.RefreshLease(candidate.Enabled&&candidate.Profile.Material is{Enabled:true,AllowCaptureExclusion:true});
            var effective=CaptureSafety.Normalize(candidate.Profile);
            ScopedAppearance.Dispatch(selected,
                ()=>{if(candidate.Enabled){explorer.Apply(effective);if(!explorer.Ok)throw new IOException(explorer.Report);}
                     else if(!explorer.Restore())throw new IOException(explorer.Report);},
                ()=>{if(!session.Restore())throw new IOException("Previous DWM styling could not be restored.");
                     if(candidate.Enabled&&effective.WindowGlass.Enabled){session.ApplyNew(effective);if(!session.ApplySucceeded)throw new IOException(session.LastReport);}},
                ()=>{if(candidate.Enabled){shell.ApplyTaskbar(effective);if(!shell.Ok)throw new IOException(shell.Report);}
                     else if(!shell.RestoreTaskbar())throw new IOException(shell.Report);},
                ()=>{
                    if(protectedSession)throw new InvalidOperationException("Start is protected.");
                    if(candidate.Enabled&&candidate.ManagesStart)startShell.ApplyStart(effective);
                    else startShell.RestoreStart();
                    if(!startShell.Ok)throw new IOException(startShell.Report);
                });
        }
    }

    void ApplyProfile(ThemeProfile requested)
    {
        if (activeFailure is not null || recoveryFailure is not null)
            throw new InvalidOperationException(Report());
        var profile = CapturePolicy.Normalize(requested, false);
        profile.Validate();
        var predecessor = state.Enabled && !startupRecoveryPending ? confirmedState : null;
        if (WindowStyleChanged(state.Profile, profile) && !session.Restore())
            throw new IOException("Restore previous windows before applying another profile.");
        SaveState(new(true, profile));
        // An explicit successful request supersedes a stale startup retry.
        startupRecoveryPending = false;
        try { Refresh(true); }
        catch (Exception error) { PauseForRecovery(error); throw; }
        if (confirmedState is not null && predecessor is not null &&
            JsonSerializer.Serialize(predecessor.Profile, ProfileStore.Json) != JsonSerializer.Serialize(profile, ProfileStore.Json))
        {
            try { PreviousActiveState.Write(predecessor); }
            catch (Exception error) { throw new IOException("Profile applied; previous applied backup could not be saved: " + error.Message, error); }
        }
    }
    AgentDiagnostics Diagnostics()
    {
        bool remoteDesktop = CaptureSafety.RemoteDesktopSession;
        bool remoteSoftware = CaptureSafety.RemoteSoftwarePresent;
        bool localConfirmed = !CaptureSafety.RequiresCompatibility&&LocalCaptureSession.IsConfirmed;
        var effective = CaptureSafety.Normalize(state.Profile);
        return new(state.Enabled || startupRecoveryPending || safeRequestedEnabled, startupRecoveryPending, state.Profile.Material.Enabled,
            state.Enabled && effective.Material.Enabled, remoteDesktop, remoteSoftware, localConfirmed,
            recoveryFailure is not null || activeFailure is not null || File.Exists(RecoveryCheckpoint.PathName) || Directory.Exists(RecoveryCheckpoint.PathName),
            scopedMode?ScopedActiveState.HasPrevious():PreviousActiveState.IsAvailable,
            typeof(AgentClient).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
                .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion
                ?? typeof(AgentClient).Assembly.GetName().Version?.ToString() ?? "unknown",
            uptime.ElapsedMilliseconds,
            state.Enabled && (!explorer.Ok || !ShellOkay() || (effective.WindowGlass.Enabled && !session.ApplySucceeded)));
    }
    void SaveState(ActiveState next)
    {
        // Consent is persistent; remote availability is not.
        next=next with {Profile=CapturePolicy.Normalize(next.Profile,false)};
        PersistState(next);
        state = next;
        safeRequestedEnabled = false;
    }
    void PersistState(ActiveState next)
    {
        if(scopedMode)ScopedActiveState.Write(next);
        else ProfileStore.AtomicWrite(activePath,JsonSerializer.Serialize(next,ProfileStore.Json));
    }

    void PauseForRecovery(Exception error)
    {
        // Keep the durable request enabled while a missing/busy component is
        // recovered. The command endpoint must survive even the first apply.
        state = state with { Enabled = false };
        confirmedState = null;
        startupRecoveryPending = true;
        Log(error);
        RestoreAll();
        recoveryFailure = (recoveryFailure is null ? "" : recoveryFailure + " | ") +
            "Application retry pending / Применение будет повторено: " + error.Message;
    }
    void LogStartup(string phase)
    {
        var effective = CaptureSafety.Normalize(state.Profile);
        LogEntry("STARTUP " + JsonSerializer.Serialize(new {
            phase, session = System.Diagnostics.Process.GetCurrentProcess().SessionId,
            requestedEnabled = state.Enabled || startupRecoveryPending || safeRequestedEnabled,
            enabled = state.Enabled, retryPending = startupRecoveryPending,
            requestedLive = state.Profile.Material.Enabled, effectiveLive = state.Enabled && effective.Material.Enabled,
            remoteDesktop = CaptureSafety.RemoteDesktopSession,
            remoteSoftware = CaptureSafety.RemoteSoftwarePresent,
            localConfirmed = !CaptureSafety.RequiresCompatibility&&LocalCaptureSession.IsConfirmed,
            windows = effective.WindowGlass.Enabled && effective.WindowGlass.Explorer && effective.Scope == "userWindows",
            start = effective.ShellTarget(true).Enabled, taskbar = effective.ShellTarget(false).Enabled,
            menus = effective.ContextMenu.Enabled, report = Report()
        }, AgentClient.WireJson));
    }
}
catch (Exception error) { Log(error); return 1; }
finally {LocalCaptureSession.End();}

static async Task<NamedPipeServerStream> Accept()
{
    var pipe = new NamedPipeServerStream(AgentClient.PipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
        PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
    try { await pipe.WaitForConnectionAsync(); return pipe; }
    catch { pipe.Dispose(); throw; }
}

static bool AnotherAgentRunning()
{
    var instances=System.Diagnostics.Process.GetProcessesByName("Liqvessa.Agent");
    try{return instances.Any(instance=>instance.Id!=Environment.ProcessId);}
    finally{foreach(var instance in instances)instance.Dispose();}
}

static bool WindowStyleChanged(ThemeProfile previous, ThemeProfile next) =>
    previous.WindowGlass.Enabled != next.WindowGlass.Enabled ||
    previous.WindowGlass.OtherWindows != next.WindowGlass.OtherWindows ||
    previous.Scope != next.Scope ||
    previous.DarkTitle != next.DarkTitle ||
    previous.Corner != next.Corner ||
    previous.WindowRadius != next.WindowRadius ||
    previous.BorderColor != next.BorderColor ||
    previous.CaptionColor != next.CaptionColor ||
    previous.TextColor != next.TextColor ||
    !previous.ExcludedProcesses.SequenceEqual(next.ExcludedProcesses, StringComparer.OrdinalIgnoreCase);

static void Log(Exception error)
    => LogEntry(error.ToString());

static void LogEntry(string message)
{
    try
    {
        Directory.CreateDirectory(ProfileStore.Root);
        string path = Path.Combine(ProfileStore.Root, "agent.log");
        if (File.Exists(path) && new FileInfo(path).Length > 1048576) File.Move(path, path + ".previous", true);
        File.AppendAllText(path, $"{DateTimeOffset.Now:O} {message}\n");
    }
    catch { /* Diagnostics must never prevent recovery or a failure reply. */ }
}
