using System.ComponentModel;
using System.Diagnostics;
using System.Windows.Input;
using Liqvessa.Core;
using Liqvessa.Runtime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Liqvessa.Studio;

public sealed partial class StudioViewModel : INotifyPropertyChanged
{
    private ThemeProfile profile = new();

    private string section = "all";
    public string Section => section;
    private string status = "Liqvessa · Примените стекло к окнам / Apply window glass";
    private string operationError = "";
    public string OperationError => StudioVisibleText.Format(operationError, profile.Language);
    public bool HasOperationError { get => operationError.Length != 0; set { if (!value) { operationError = ""; Notify(); } } }
    public Visibility OperationErrorVisibility => HasOperationError ? Visibility.Visible : Visibility.Collapsed;
    public string OperationErrorTitle => profile.Language == "ru" ? "Не удалось завершить действие" : "Action could not be completed";
    public string OperationErrorHint => profile.Language == "ru" ? "Проверьте подробности и повторите действие." : "Review the details and retry the action.";
    public string OperationErrorDetails => profile.Language == "ru" ? "Подробности" : "Details";
    private int presetIndex = -1;
    private bool dirty;
    private bool localWorkSelected;
    private bool canAllowCaptureExclusion;
    private readonly SemaphoreSlim commands = new(1,1);
    private bool busy;
    public bool IsBusy => busy;
    private bool startupEnabled,startupReady,startupBusy;
    private readonly SemaphoreSlim startupGate=new(1,1);
    private bool IsolatedStartup=>StartupRegistrationContext.FakeUi;
    public bool StartupBusy=>startupBusy;
    public bool CanChangeStartup=>startupReady&&!startupBusy;
    public string StartupSummary=>!startupReady?this["StartupReading"]:this[startupEnabled?"StartupEnabled":"StartupDisabled"];
    public bool StartupEnabled{get=>startupEnabled;set{if(!CanChangeStartup||!startupReady||startupBusy||value==startupEnabled)return;_=ChangeStartupAsync(value);}}
    public async Task RefreshStartupAsync(){
        if(!await startupGate.WaitAsync(0))return;
        try{if(!IsolatedStartup)startupEnabled=(await StartupRegistrationContext.Create().ReadAsync()).Enabled;startupReady=true;Notify();}
        catch(Exception error){startupReady=false;ReportError(error.Message);}
        finally{startupGate.Release();}
    }
    private async Task ChangeStartupAsync(bool enabled){
        startupBusy=true;Notify();await startupGate.WaitAsync();
        try{if(!IsolatedStartup){var registration=StartupRegistrationContext.Create();await registration.SetAsync(enabled);startupEnabled=(await registration.ReadAsync()).Enabled;}else startupEnabled=enabled;}
        catch(Exception error){ReportError(error.Message);}
        finally{startupBusy=false;startupGate.Release();Notify();}
    }
    private bool engineEnabled;
    private long commandRevision;
    private bool managesStart;
    private ThemeProfile? acceptedProfile;
    private int? appliedWindowOpacity;
    // Sliders edit a local draft; no implicit Agent write is issued.
    public void StopPreview() { }
    public event Action? SectionChanged;
    private void Changed() { dirty = true; Notify(); }
    public string EditState => busy ? this["Applying"] : dirty ? this["PendingChanges"] : this["AppliedHint"];
    private void DisableProfileTargets() {
        StopPreview();appliedWindowOpacity=null;
        profile=profile with { Material=profile.Material with {Enabled=false},WindowRadius=null,ContextMenu=profile.ContextMenu with { Enabled=false }, WindowGlass=profile.WindowGlass with { Enabled=false },
            Shell=profile.Shell with { Start=profile.ShellTarget(true) with { Enabled=false }, Taskbar=profile.ShellTarget(false) with { Enabled=false } } };
    }
    private static bool HasExplorerTarget(ThemeProfile value)=>value.Scope=="userWindows"&&value.WindowGlass is{Enabled:true,Explorer:true};
    private ThemeProfile TargetProfile(string target)
    {
        if(target=="all")return ScopedAppearance.EnableAll(profile);
        var path=EditorStartupState.FindActivePath(ProfileStore.Root);
        var active=File.Exists(path)?EditorStartupState.ReadActive(path):null;
        var applied=active is{Enabled:true}?active.Profile:null;
        var basis=applied??new ThemeProfile();
        // An unrelated section edit must not replace the current shared material.
        var material=target=="material"?profile.Material:applied?.Material??profile.Material;
        basis=basis with{Name=profile.Name,Language=profile.Language,Glass=profile.Glass,Material=material};
        return target switch{
            "material"=>basis,
            "start"=>basis with{Shell=basis.Shell with{Start=profile.ShellTarget(true)}},
            "taskbar"=>basis with{Shell=basis.Shell with{Taskbar=profile.ShellTarget(false)}},
            "menus"=>basis with{ContextMenu=profile.ContextMenu},
            "windows"=>basis with{Scope=profile.Scope,WindowGlass=profile.WindowGlass,WindowRadius=profile.WindowRadius,
                DarkTitle=profile.DarkTitle,Corner=profile.Corner,BorderColor=profile.BorderColor,CaptionColor=profile.CaptionColor,
                TextColor=profile.TextColor,ExcludedProcesses=profile.ExcludedProcesses},
            _=>throw new InvalidOperationException("Unknown apply target.")};
    }
    private async Task ApplyProfile(string target)
    {
        profile=CapturePolicy.Normalize(profile,false);
        profile.Validate();
        var draft=profile;
        var sent=CapturePolicy.Normalize(TargetProfile(target),false);
        sent.Validate();
        var reply=await SendApply(sent,target);
        // An acknowledgement without the authoritative scoped state cannot confirm
        // what was applied. Do not copy the synthetic complete request to the draft.
        var active=EditorStartupState.ReadActive(Path.Combine(ProfileStore.Root,EditorStartupState.ScopedActiveFile));
        if(active.Enabled!=reply.Enabled || (target=="all"&&(!active.ManagesStart||!EditorStartupState.SameStyle(sent,active.Profile))))
            throw new IOException(this["ApplyUnconfirmed"]);
        if(target=="all"&&ReferenceEquals(profile,draft))profile=sent;
        AcceptAgentStatus(reply);
        dirty=!EditorStartupState.SameStyle(profile,active.Profile);
        Status=target=="material"&&!active.Enabled?this["MaterialSaved"]:reply.Message;
        try { ExistingAgentEditor.SaveDraft(target=="all"?sent:draft); }
        catch(Exception error) { throw new IOException(this["EnableAllSaveFailed"]+" "+error.Message,error); }
    }

    private Task<AgentReply> SendApply(ThemeProfile sent,string target)
    {
        StopPreview();
        engineEnabled=false;acceptedProfile=null;appliedWindowOpacity=null;
        return SendApplyObserved(sent,target);
    }
    private string exclusions = "chrome.exe; msedge.exe; firefox.exe";
    public event PropertyChangedEventHandler? PropertyChanged;
    private void Notify() => PropertyChanged?.Invoke(this, new(null));

    public StudioViewModel(Func<bool, Task<string?>> picker)
    {
        string saved = ExistingAgentEditor.OpenDraftPath;
        ThemeProfile? savedProfile=null;
        if (File.Exists(saved))
        {
            try { profile = savedProfile = CapturePolicy.Normalize(ProfileStore.Read(saved),false); }
            catch (Exception error) { status = error.Message; }
        }
        try {
            string activePath=EditorStartupState.FindActivePath(ProfileStore.Root);
            if(File.Exists(activePath)) {
                var active=EditorStartupState.ReadActive(activePath);
                bool activeNewer=savedProfile is null||File.GetLastWriteTimeUtc(activePath)>File.GetLastWriteTimeUtc(saved);
                profile=EditorStartupState.Merge(savedProfile,active,activeNewer,hasEditorDraft:string.Equals(saved,ExistingAgentEditor.DraftPath,StringComparison.OrdinalIgnoreCase),scoped:activePath==ScopedActiveState.PathName);
                if(!active.Enabled&&activeNewer)DisableProfileTargets();
                dirty=active.Enabled&&!EditorStartupState.SameStyle(profile,active.Profile);
                // A file records the last command, not a running agent or current Windows state.
            }
        } catch(Exception error) when(error is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException) { DisableProfileTargets();status=error.Message; }
        profile=CapturePolicy.Normalize(profile,false);
        exclusions = string.Join("; ", profile.ExcludedProcesses);
        presetIndex = ThemeProfile.Presets.ToList().FindIndex(item => item.Name == profile.Name);
        NavigateCommand = new RelayCommand(parameter => { section = parameter?.ToString() ?? "windows"; Notify(); SectionChanged?.Invoke(); });
        LanguageCommand = new RelayCommand(_ => { profile = profile with { Language = profile.Language == "ru" ? "en" : "ru" }; Notify(); });
        SaveCommand = Command(() => { profile=CapturePolicy.Normalize(profile,false);ExistingAgentEditor.SaveDraft(profile); Status = this["Saved"]; return Task.CompletedTask; });
        ImportCommand = Command(async () => { string? path = await picker(false); if (path is not null) { profile = CapturePolicy.Normalize(ProfileStore.Read(path),false); exclusions = string.Join("; ", profile.ExcludedProcesses); presetIndex = -1; Changed(); Status = this["Imported"]; } });
        ExportCommand = Command(async () => { profile.Validate(); string? path = await picker(true); if (path is not null) { ProfileStore.Write(path, profile); Status = this["Exported"]; } });
        PreviewCommand = Command(() => { Launch("Liqvessa.Preview.exe", ""); Status = this["PreviewOpened"]; return Task.CompletedTask; });
        MaterialLabCommand = Command(() => { Launch("Liqvessa.MaterialLab.exe", $"{(CanUseLiveCapture?"--allow-live-capture":"")} --mode {profile.Material.Mode} --refraction {profile.Material.Refraction} --blur {profile.Material.Blur}"); Status = this["MaterialLabDescription"]; return Task.CompletedTask; });
        ApplyMaterialCommand = Command(()=>ApplyProfile("material"));
        ApplyAllCommand = Command(()=>ApplyProfile("all"));
        InitializeHealthCommands();
        ApplyShellCommand = TargetCommand(async target => {
            if(target is not ("start" or "taskbar" or "menus")){ReportError(this["UnknownSection"]);return;}
            SetShell(target,Surface(target) with { Enabled = true }); await ApplyProfile(target);
        });
        DisableShellCommand = TargetCommand(async target => {
            if(target is not ("start" or "taskbar" or "menus")){ReportError(this["UnknownSection"]);return;}
            SetShell(target,Surface(target) with { Enabled = false }); await ApplyProfile(target);
        });
        ApplyWindowGlassCommand = Command(async () => { profile = profile with { Scope = "userWindows", WindowGlass = profile.WindowGlass with { Enabled = true } }; Notify(); await ApplyProfile("windows"); });
        ApplyCommand = ApplyWindowGlassCommand;
        RestoreCommand = Command(async () => { await RestoreEffectsAsync(); });
        ScreenshotCommand = Command(PauseLiveCaptureAsync);
        StatusCommand = RefreshHealthCommand;
        DataCommand = Command(() => { Directory.CreateDirectory(ExistingAgentEditor.DataRoot); Process.Start(new ProcessStartInfo(ExistingAgentEditor.DataRoot) { UseShellExecute = true }); return Task.CompletedTask; });
        SettingsCommand = Command(() => { Process.Start(new ProcessStartInfo(section == "start" ? "ms-settings:personalization-start" : "ms-settings:taskbar") { UseShellExecute = true }); return Task.CompletedTask; });
        try {
            localWorkSelected=LocalWorkPreference.Enabled;
            RenewLocalWork();
            if(LocalWorkConfirmed)profile=profile with{Material=profile.Material with{AllowCaptureExclusion=true}};
        }catch(Exception error){LocalCaptureSession.End();ReportError(error.Message);}

    }

    private ICommand TargetCommand(Func<string,Task> action)=>new AsyncCommand(()=>{var target=section;return RunCommand(()=>action(target));});
    private ICommand Command(Func<Task> action) => new AsyncCommand(()=>RunCommand(action));
    private async Task RunCommand(Func<Task> action) {
        commandRevision++;
        await commands.WaitAsync(); busy=true; operationError="";Notify();
        try { await action(); } catch (Exception error) { ReportError(error.Message); }
        finally { busy=false; commands.Release(); Notify(); }
    }
    private static void Launch(string file, string arguments)
    {
        string path = Path.Combine(AppContext.BaseDirectory, file);
        if (!File.Exists(path)) throw new FileNotFoundException("Build output is incomplete / Не найден компонент", path);
        Process.Start(new ProcessStartInfo(path, arguments) { UseShellExecute = false });
    }

    public string Status { get => StudioVisibleText.Format(status, profile.Language); private set { status = value; Notify(); } }
    public string PageTitle => this[section switch { "all" => "Overview", "material" => "Material", "glass" => "LiquidGlass", "start" => "Start", "taskbar" => "Taskbar", "menus" => "ContextMenu", "recovery" => "Recovery", "settings" => "StudioSettings", _ => "Windows" }];
    public string PageDescription => this[section == "settings" ? "StudioSettingsDescription" : section == "all"?"EnableAllInfo":section=="material"?"MaterialInfo":section=="recovery"?"RecoveryInfo":section == "menus"?"MenuDescription":section == "glass" ? "GlassDescription" : section is "start" or "taskbar" ? "SystemShellDescription" : "Subtitle"];
    public Visibility StudioSettingsVisibility => section == "settings" ? Visibility.Visible : Visibility.Collapsed;
    public Visibility StudioWorkspaceVisibility => section == "settings" ? Visibility.Collapsed : Visibility.Visible;
    public Visibility EnableAllVisibility => section=="all"?Visibility.Visible:Visibility.Collapsed;
    public Visibility DescriptionVisibility => section is "all" or "recovery"?Visibility.Collapsed:Visibility.Visible;
    public Visibility MaterialSavedVisibility => status==this["MaterialSaved"]?Visibility.Visible:Visibility.Collapsed;
    public Visibility MaterialVisibility => section=="material"?Visibility.Visible:Visibility.Collapsed;
    public string EnableAllStatus => busy?this["Applying"]:healthUnavailable||healthReply is null?this["AgentOnDemand"]:engineEnabled&&CaptureSafety.AnyDeskPresent?HealthText("AnyDesk · Совместимый режим","AnyDesk · Compatibility mode"):AgentHealthTitle;
    private static string SurfaceSummary(int opacity,int radius)=>$"{100-opacity}%   ·   {radius} px";
    private string ClassicValue(int opacity) => $"{ClassicTransparency.Percent(opacity,profile.Material.Mode)}%";
    public string WindowSummary => WindowsCompatibility.Windows10 ? ClassicValue(profile.WindowGlass.Opacity) : SurfaceSummary(profile.WindowGlass.Opacity,(int)WindowsRadius);
    public string StartSummary => WindowsCompatibility.Windows10 ? $"{100-profile.ShellTarget(true).Opacity}%" : SurfaceSummary(profile.ShellTarget(true).Opacity,profile.ShellTarget(true).Radius);
    public string TaskbarSummary => WindowsCompatibility.Windows10 ? $"{100-profile.ShellTarget(false).Opacity}%" : SurfaceSummary(profile.ShellTarget(false).Opacity,profile.ShellTarget(false).Radius);
    public string MenuSummary => WindowsCompatibility.Windows10 ? ClassicValue(profile.ContextMenu.Opacity) : SurfaceSummary(profile.ContextMenu.Opacity,profile.ContextMenu.Radius);
    public Visibility GlassVisibility => section == "glass" ? Visibility.Visible : Visibility.Collapsed;
    public GlassSettings GlassConfiguration => profile.Glass;
    public string Language => profile.Language;
    public MaterialSettings MaterialConfiguration=>profile.Material;
    public string AppliedLiveStatus=>healthReply is not{Ok:true,Diagnostics:{ } details}?HealthText("Сейчас в Windows: режим не подтверждён","In Windows now: mode not confirmed"):
        healthReply.Enabled&&details.EffectiveLive?HealthText("Сейчас в Windows: живое преломление включено","In Windows now: live refraction is active"):
        details.RequestedLive?HealthText("Сейчас в Windows: живое преломление приостановлено","In Windows now: live refraction is paused"):
        healthReply.Enabled?HealthText("Сейчас в Windows: совместимый режим без преломления","In Windows now: compatible mode without refraction"):
        HealthText("Сейчас в Windows: оформление выключено","In Windows now: styling is off");
    public bool CanPauseAppliedLive=>engineEnabled&&acceptedProfile?.Material.Enabled==true;
    public string ScreenshotLabel=>this[CanPauseAppliedLive?"ScreenshotPrepare":"CaptureAlreadySafe"];
    public ICommand ScreenshotCommand {get;}
    public string WindowGlassScopeText=>WindowsCompatibility.Windows10 ? this["ClassicScope"] : this[LiveMaterial?"OpticalWindowScope":SystemBlur?"SystemBlurScope":"WindowGlassScope"];
    public bool LiveMaterial {get=>profile.Material.Enabled;set {if(value&&!CanUseLiveCapture){Status=this["CaptureBlocked"];Notify();return;}if(value==LiveMaterial)return;profile=profile with {Material=profile.Material with {Enabled=value}};Changed();}}
    public bool CanAllowCaptureExclusion=>canAllowCaptureExclusion;
    public bool CanConfirmLocalWork=>!WindowsCompatibility.Windows10 && !CaptureSafety.RequiresCompatibility;
    public bool LocalWorkConfirmed {get=>localWorkSelected&&CanConfirmLocalWork;set{
        // Two-way CheckBox bindings may write the current value back while a
        // general PropertyChanged notification is being processed.
        if(value==LocalWorkConfirmed)return;
        try{
            if(value&&!CanConfirmLocalWork){Status=this["CaptureBlocked"];return;}
            LocalWorkPreference.Set(value);localWorkSelected=value;
            LocalWorkPreference.RefreshLease(value);
            canAllowCaptureExclusion=!CaptureSafety.RemoteAccessDetected;
            if(value)profile=profile with{Material=profile.Material with{AllowCaptureExclusion=true}};
            else profile=profile with {Material=profile.Material with {Enabled=false}};
            Changed();
        }catch(Exception error){LocalCaptureSession.End();ReportError(error.Message);}
    }}
    public void RenewLocalWork(){
        bool selected=LocalWorkPreference.Enabled,changed=selected!=localWorkSelected;
        localWorkSelected=selected;LocalWorkPreference.RefreshLease(selected);
        bool available=!CaptureSafety.RemoteAccessDetected;
        changed|=available!=canAllowCaptureExclusion;canAllowCaptureExclusion=available;
        if(changed)Notify();
    }
    public async Task EnableLocalLiveAsync(){LocalWorkConfirmed=true;if(!LocalWorkConfirmed)throw new InvalidOperationException(this["CaptureBlocked"]);LiveMaterial=true;await RunCommand(()=>ApplyProfile("material"));}
    public bool CanUseLiveCapture=>LocalWorkConfirmed&&CanAllowCaptureExclusion&&profile.Material.AllowCaptureExclusion;
    public bool AllowCaptureExclusion {get=>profile.Material.AllowCaptureExclusion;set {if(value&&!CanAllowCaptureExclusion){Status=this["CaptureBlocked"];return;}profile=profile with {Material=profile.Material with {AllowCaptureExclusion=value,Enabled=value&&profile.Material.Enabled}};Changed();}}
    public string CaptureCompatibility=>CaptureSafety.AnyDeskPresent?this["AnyDeskAuto"]:this[LocalWorkConfirmed?"LocalWorkInfo":!canAllowCaptureExclusion?"RemoteCaptureInfo":"CaptureOptInInfo"];
    public string[] MaterialModes=>["Clear","Regular"];
    public int MaterialModeIndex {get=>profile.Material.Mode=="regular"?1:0;set {if(value is not(0 or 1)||value==MaterialModeIndex)return;profile=profile with {Material=profile.Material with {Mode=value==0?"clear":"regular"}};Changed();}}
    public double MaterialRefraction {get=>profile.Material.Refraction;set {if(!double.IsFinite(value))return;int v=(int)Math.Round(Math.Clamp(value,0,48));if(v==MaterialRefraction)return;profile=profile with {Material=profile.Material with {Refraction=v}};Changed();}}
    public double MaterialBlur {get=>profile.Material.Blur;set {if(!double.IsFinite(value))return;int v=(int)Math.Round(Math.Clamp(value,0,30));if(v==MaterialBlur)return;profile=profile with {Material=profile.Material with {Blur=v}};Changed();}}
    public void Report(string message) => Status = message;
    public void ReportError(string message) { operationError=message;Status=message; }
    public bool GlassEnabled { get => profile.Glass.Enabled; set { if (value == GlassEnabled) return; profile = profile with { Glass = profile.Glass with { Enabled = value } }; Notify(); } }
    public bool DesktopAcrylic { get => profile.Glass.DesktopAcrylic; set { if (value == DesktopAcrylic) return; profile = profile with { Glass = profile.Glass with { DesktopAcrylic = value } }; Notify(); } }
    public bool GlassAnimation { get => profile.Glass.Animate; set { if (value == GlassAnimation) return; profile = profile with { Glass = profile.Glass with { Animate = value } }; Notify(); } }
    public double GlassBlur { get => profile.Glass.Blur; set { if (value == GlassBlur) return; profile = profile with { Glass = profile.Glass with { Blur = value } }; Notify(); } }
    public double GlassRefraction { get => profile.Glass.Refraction; set { if (value == GlassRefraction) return; profile = profile with { Glass = profile.Glass with { Refraction = value } }; Notify(); } }
    public double GlassTint { get => profile.Glass.Tint; set { if (value == GlassTint) return; profile = profile with { Glass = profile.Glass with { Tint = value } }; Notify(); } }
    public double GlassShine { get => profile.Glass.Shine; set { if (value == GlassShine) return; profile = profile with { Glass = profile.Glass with { Shine = value } }; Notify(); } }
    public double GlassRadius { get => profile.Glass.Radius; set { if (value == GlassRadius) return; profile = profile with { Glass = profile.Glass with { Radius = value } }; Notify(); } }
    public int GlassScene { get => profile.Glass.Scene; set { if (value is < 0 or > 2 || value == GlassScene) return; profile = profile with { Glass = profile.Glass with { Scene = value } }; Notify(); } }
    public string[] GlassScenes => ["Aurora", "Sunset", "Glacier"];
    public Visibility WindowVisibility => section == "windows" ? Visibility.Visible : Visibility.Collapsed;
    public Visibility ShellVisibility => section is "start" or "taskbar" or "menus" ? Visibility.Visible : Visibility.Collapsed;
    public string SurfaceRadiusLabel => this[section=="menus"?"MenuRadius":section=="start"?"StartRadius":"TaskbarRadius"];
    public Visibility ShellSettingsVisibility => section=="menus"?Visibility.Collapsed:Visibility.Visible;
    public string SurfaceLimits => this[section=="menus"?"MenuLimits":section=="start"?"StartLimits":"ShellLimits"];
    public string SurfaceColorLabel => this[section=="menus"?"MenuColor":section=="start"?"StartTint":"SystemTint"];
    public Visibility RecoveryVisibility => section == "recovery" ? Visibility.Visible : Visibility.Collapsed;
    public string[] PresetNames {get;} = ThemeProfile.Presets.Select(item => item.Name).ToArray();
    public int PresetIndex {
        get=>presetIndex;
        set{
            if(value==presetIndex||value<0||value>=ThemeProfile.Presets.Count)return;
            var style=ThemeProfile.Presets[value];
            bool collection=style.WindowRadius.HasValue;
            ShellSurfaceSettings Surface(bool start){
                var old=profile.ShellTarget(start);
                return collection?style.ShellTarget(start) with{Enabled=old.Enabled}:old with{Color=style.CaptionColor};
            }
            profile=profile with{
                Name=style.Name,CaptionColor=style.CaptionColor,BorderColor=style.BorderColor,TextColor=style.TextColor,
                DarkTitle=style.DarkTitle, Glass=style.Glass, WindowRadius=style.WindowRadius??profile.WindowRadius,
                Material=collection?style.Material with{Enabled=profile.Material.Enabled,AllowCaptureExclusion=profile.Material.AllowCaptureExclusion}:profile.Material,
                ContextMenu=collection?style.ContextMenu with{Enabled=profile.ContextMenu.Enabled}:profile.ContextMenu with{Color=style.CaptionColor},
                WindowGlass=profile.WindowGlass with{TintColor=style.CaptionColor,Opacity=collection?style.WindowGlass.Opacity:profile.WindowGlass.Opacity},
                Shell=profile.Shell with{Start=Surface(true),Taskbar=Surface(false)}
            };
            presetIndex=value;
            Changed();
        }
    }
    public bool MonitorAgent => true;
    private void AcceptAgentStatus(AgentReply reply)
    {
        ObserveAgentReply(reply);
        engineEnabled=reply.Ok&&reply.Enabled;
        acceptedProfile=null;
        appliedWindowOpacity=null;
        if(engineEnabled)try{
            var active=EditorStartupState.ReadActive(EditorStartupState.FindActivePath(ProfileStore.Root));
            if(active.Enabled){managesStart=active.ManagesStart||!ScopedActiveState.Exists();acceptedProfile=active.Profile;if(HasExplorerTarget(active.Profile))appliedWindowOpacity=active.Profile.WindowGlass.Opacity;}
        }catch(Exception error) when(error is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException){ }
        Notify();
    }
    private long nextRecovery;
    private async Task<bool> RecoverAgentAsync(long revision)
    {
        if(!engineEnabled||Environment.TickCount64<nextRecovery||AgentClient.IsRunning)return false;
        try{
            var path=EditorStartupState.FindActivePath(ProfileStore.Root);
            if(!File.Exists(path)||!EditorStartupState.ReadActive(path).Enabled)return false;
            nextRecovery=Environment.TickCount64+60000;
            var reply=await ExistingAgentEditor.Send(new("status"),start:true);
            if(busy||revision!=commandRevision)return true;
            AcceptAgentStatus(reply);
            if(!reply.Ok)ReportError(reply.Message);
            else Status=HealthText("Связь с агентом восстановлена.","Agent connection restored.");
            return true;
        }catch(Exception e)when(e is IOException or InvalidOperationException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException or TimeoutException or OperationCanceledException){
            ReportError(e.Message);
            return false;
        }
    }
    public async Task RefreshAgentAsync()
    {
        if(busy)return;
        var revision=commandRevision;
        profile=CapturePolicy.Normalize(profile,false);Notify();
        try { var reply = await ExistingAgentEditor.Send(new("status"), false, 300); if(busy||revision!=commandRevision)return;AcceptAgentStatus(reply); if (!dirty && reply.Message != status) Status = reply.Message; }
        catch (Exception error) when (error is TimeoutException or IOException or OperationCanceledException or System.Text.Json.JsonException or InvalidOperationException or UnauthorizedAccessException or InvalidDataException) { if(busy||revision!=commandRevision)return;
            if(error is IOException or TimeoutException or OperationCanceledException && await RecoverAgentAsync(revision))return;
            MarkAgentUnavailable();engineEnabled=false;acceptedProfile=null;appliedWindowOpacity=null;if(!dirty)Status=this["AgentUnavailable"];else Notify(); }
    }
    public bool ExplorerGlass { get => profile.WindowGlass.Explorer; set { if (value == ExplorerGlass) return; profile = profile with { WindowGlass = profile.WindowGlass with { Explorer = value } }; Changed(); } }
    public bool SystemBlur { get=>profile.WindowGlass.SystemBlur;set {if(value==SystemBlur)return;profile=profile with {WindowGlass=profile.WindowGlass with {SystemBlur=value}};Changed();} }
    public bool OtherWindowGlass { get => profile.WindowGlass.OtherWindows; set { if (value == OtherWindowGlass) return; profile = profile with { WindowGlass = profile.WindowGlass with { OtherWindows = value } }; Changed(); } }
    public string ProfileName { get => profile.Name; set { if (value == profile.Name) return; profile = profile with { Name = value }; Notify(); } }
    public bool DarkTitle { get => profile.DarkTitle; set { if (value == profile.DarkTitle) return; profile = profile with { DarkTitle = value }; Changed(); } }
    public string BorderColor { get => profile.BorderColor; set { if (value == profile.BorderColor) return; profile = profile with { BorderColor = value }; Changed(); } }
    public string CaptionColor { get => profile.CaptionColor; set { if (value == profile.CaptionColor) return; profile = profile with { CaptionColor = value }; Changed(); } }
    public string TextColor { get => profile.TextColor; set { if (value == profile.TextColor) return; profile = profile with { TextColor = value }; Changed(); } }
    public string[] CornerNames => profile.Language == "ru" ? ["По умолчанию", "Прямые", "Скруглённые", "Малое скругление"] : ["Default", "Square", "Round", "Small round"];
    private static readonly string[] CornerValues = ["default", "square", "round", "small"];
    public int CornerIndex { get => Array.IndexOf(CornerValues, profile.Corner); set { if (value < 0 || value >= CornerValues.Length || (CornerValues[value] == profile.Corner&&!profile.WindowRadius.HasValue)) return; profile = profile with { Corner = CornerValues[value],WindowRadius=null }; Changed(); } }
    // Custom clipping is a separate choice. Leaving a native mode selected
    // would prevent selecting that same mode to return from a custom radius.
    public int NativeCornerIndex { get=>CustomWindowRadius?-1:CornerIndex;set=>CornerIndex=value; }
    public string[] ScopeNames => profile.Language == "ru" ? ["Только тестовое окно", "Окна текущего пользователя (частично)"] : ["Native preview only", "Current-user windows (partial)"];
    public int ScopeIndex { get => profile.Scope == "preview" ? 0 : 1; set { if (value is not (0 or 1) || value == ScopeIndex) return; profile = profile with { Scope = value == 0 ? "preview" : "userWindows" }; Changed(); } }
    public string Exclusions { get => exclusions; set { if (value == exclusions) return; exclusions = value; profile = profile with { ExcludedProcesses = value.Split([';', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) }; Changed(); } }
    private ShellSurfaceSettings Surface(string target)=>target=="menus"?profile.ContextMenu:profile.ShellTarget(target=="start");
    private ShellSurfaceSettings ShellSurface => Surface(section);
    private void SetShell(ShellSurfaceSettings value)=>SetShell(section,value);
    private void SetShell(string target,ShellSurfaceSettings value)
    {
        if(target=="menus"){profile=profile with {ContextMenu=value};Changed();return;}
        // Materialize both legacy targets before editing one, keeping the other unchanged.
        var start = profile.ShellTarget(true); var taskbar = profile.ShellTarget(false);
        profile = profile with { Shell = profile.Shell with { Start = target == "start" ? value : start, Taskbar = target == "start" ? taskbar : value } };
        Changed();
    }
    public string ShellTint { get => ShellSurface.Color; set { if(value != ShellTint) SetShell(ShellSurface with { Color = value }); } }
    public double ShellTransparency { get => 100-ShellSurface.Opacity; set { if((int)value != (int)ShellTransparency) SetShell(ShellSurface with { Opacity = 100-(int)Math.Round(value) }); } }
    public double ShellRadius { get => ShellSurface.Radius; set { if(!double.IsFinite(value))return;int radius=(int)Math.Round(Math.Clamp(value,0,60));if(radius != ShellSurface.Radius) SetShell(ShellSurface with { Radius = radius }); } }
    public string ShellRadiusValue => $"{ShellRadius:0} px";
    private bool ClassicMenu => WindowsCompatibility.Windows10 && section=="menus";
    public Visibility SurfaceColorVisibility => ClassicMenu ? Visibility.Collapsed : Visibility.Visible;
    public string SurfaceTransparencyLabel => ClassicMenu ? this["ClassicStrength"] : this["Transparency"];
    public string WindowTransparencyLabel => WindowsCompatibility.Windows10 ? this["ClassicStrength"] : this["Transparency"];
    public string ShellValue => ClassicMenu ? MenuSummary : $"{ShellTransparency:0}%";
    public string ShellApplyLabel => this[section=="menus"?"ApplyMenus":section == "start" ? "ApplyStart" : "ApplyTaskbar"];
    public double WindowsRadius { get => profile.WindowRadius??(profile.Corner=="square"?0:profile.Corner=="small"?4:8); set {if(!double.IsFinite(value))return;int radius=(int)Math.Round(Math.Clamp(value,0,60));if(radius==WindowsRadius)return;profile=profile with {WindowRadius=radius};Changed();} }
    public bool CustomWindowRadius { get=>profile.WindowRadius.HasValue;set {if(value==CustomWindowRadius)return;profile=profile with {WindowRadius=value?(int)WindowsRadius:null};Changed();} }
    public string WindowsRadiusValue => $"{WindowsRadius:0} px · {this[CustomWindowRadius?"CustomRadiusOn":"NativeRadiusOn"]}";
    public string WindowsCornerStatus => CustomWindowRadius
        ? string.Format(this["UnsupportedExplorerRadius"],WindowsRadius,CornerNames[CornerIndex])
        : string.Format(this["NativeExplorerCorners"],CornerNames[CornerIndex]);
    public string ShellState {
        get {
            if (!engineEnabled || acceptedProfile is null || (section=="start" && !managesStart)) return this["TargetOff"];
            var applied = section=="menus" ? acceptedProfile.ContextMenu : acceptedProfile.ShellTarget(section=="start");
            if (!applied.Enabled) return this["TargetOff"];
            return this[applied == (ShellSurface with {Enabled=true}) ? "TargetOn" : "TargetPending"];
        }
    }
    public double ExplorerTransparency { get => 100-profile.WindowGlass.Opacity; set { if((int)value == (int)ExplorerTransparency)return; profile = profile with { WindowGlass = profile.WindowGlass with { Opacity = 100-(int)Math.Round(value) } }; Changed(); } }
    public string ExplorerTint { get => profile.WindowGlass.TintColor; set { if(value==ExplorerTint)return; profile=profile with { WindowGlass=profile.WindowGlass with { TintColor=value } }; Changed(); } }
    public string ExplorerValue => WindowsCompatibility.Windows10 ? WindowSummary : $"{ExplorerTransparency:0}% · " + (appliedWindowOpacity is int applied?$"{this["OpacityActual"]} {100-applied}%":this["OpacityNotApplied"]);
    public double StartWidth { get => profile.Shell.StartWidth; set { int width = (int)Math.Round(value); if (width == profile.Shell.StartWidth) return; profile = profile with { Shell = profile.Shell with { StartWidth = width } }; Notify(); } }
    public double TaskbarOpacity { get => profile.Shell.TaskbarOpacity; set { int opacity = (int)Math.Round(value); if (opacity == profile.Shell.TaskbarOpacity) return; profile = profile with { Shell = profile.Shell with { TaskbarOpacity = opacity } }; Notify(); } }
    public double ShellPreviewWidth => profile.Shell.StartWidth * 0.6;
    public double ShellPreviewOpacity => profile.Shell.TaskbarOpacity / 100.0;
    private static SolidColorBrush Sample(string color,int opacity){
        var brush=Brush(color);
        brush.Opacity=.32+.68*opacity/100;
        return brush;
    }
    public SolidColorBrush SampleWindow=>Sample(profile.WindowGlass.TintColor,profile.WindowGlass.Opacity);
    public SolidColorBrush SampleStart=>Sample(profile.ShellTarget(true).Color,profile.ShellTarget(true).Opacity);
    public SolidColorBrush SampleBar=>Sample(profile.ShellTarget(false).Color,profile.ShellTarget(false).Opacity);
    public SolidColorBrush SampleMenu=>Sample(profile.ContextMenu.Color,profile.ContextMenu.Opacity);
    public CornerRadius SampleStartRadius=>new(profile.ShellTarget(true).Radius*.65);
    public CornerRadius SampleMenuRadius=>new(profile.ContextMenu.Radius*.65);
    public CornerRadius SampleBarRadius=>new(profile.ShellTarget(false).Radius*.65);
    public CornerRadius PreviewCorner => new(WindowsRadius);
    public CornerRadius PreviewTopCorner => new(PreviewCorner.TopLeft, PreviewCorner.TopRight, 0, 0);
    public SolidColorBrush PreviewBorder => Brush(profile.BorderColor);
    public SolidColorBrush PreviewCaption => Brush(profile.CaptionColor);
    public SolidColorBrush PreviewText => Brush(profile.TextColor);
    private static SolidColorBrush Brush(string color)
    {
        try { uint rgb = Convert.ToUInt32(color.TrimStart('#'), 16); return new(Windows.UI.Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb)); }
        catch { return new(Microsoft.UI.Colors.Gray); }
    }

    public ICommand NavigateCommand { get; }
    public ICommand LanguageCommand { get; }
    public ICommand SaveCommand { get; }
    public ICommand ImportCommand { get; }
    public ICommand ExportCommand { get; }
    public ICommand PreviewCommand { get; }
    public ICommand MaterialLabCommand { get; }
    public ICommand ApplyCommand { get; }
    public ICommand ApplyAllCommand { get; }
    public ICommand ApplyMaterialCommand { get; }
    public bool CanApplyShellSection => section is "start" or "menus" or "taskbar";
    public ICommand ApplyShellCommand { get; }
    public ICommand DisableShellCommand { get; }
    public ICommand ApplyWindowGlassCommand { get; }
    public ICommand RestoreCommand { get; }
    public ICommand StatusCommand { get; }
    public ICommand DataCommand { get; }
    public ICommand SettingsCommand { get; }

    public Visibility ModernVisibility => WindowsCompatibility.Windows10?Visibility.Collapsed:Visibility.Visible;
    public string this[string key] => WindowsCompatibility.Windows10 ? key switch {
        "EnableAllInfo" => HealthText("Windows 10 · Проводник, окна, «Пуск», панель задач и классические меню.","Windows 10 · File Explorer, windows, Start, taskbar and classic menus."),
        "MaterialInfo" => HealthText("Clear даёт более прозрачный фон. Regular использует системное размытие для «Пуска» и панели задач при наличии тонировки. Прозрачность папок и меню ограничена 25% в Clear и 15% в Regular.","Clear gives a lighter tint. Regular requests system blur on tinted Start and taskbar surfaces. Folder and menu transparency is capped at 25% in Clear and 15% in Regular."),
        "MenuDescription" => HealthText("Классические меню Проводника и рабочего стола Windows 10.","Classic File Explorer and desktop menus on Windows 10."),
        "ClassicStrength" => HealthText("Сила эффекта прозрачности","Transparency strength"),
        "ClassicScope" or "MenuLimits" => HealthText("Прозрачность применяется ко всему окну, включая текст. Под ползунком указана итоговая прозрачность. Предел для читаемости — 25% в Clear и 15% в Regular.","Transparency affects the whole window, including text. The value below shows effective transparency, capped at 25% in Clear and 15% in Regular for readability."),
        "StartLimits" => HealthText("Откройте «Пуск» после применения. Видимость тонировки зависит от системного фона меню.","Open Start after applying. Tint visibility depends on the system menu background."),
        "SystemShellDescription" => HealthText("Windows 10 · Системная тонировка и прозрачность.","Windows 10 · System tint and transparency."),
        "Subtitle" or "CornerLimits" => HealthText("Тёмная тема заголовка доступна только в совместимых окнах. Скругление применяется к окнам без системной рамки.","Dark titles require compatible windows. Rounding applies to frameless windows only."),
        "ShellLimits" => HealthText("Windows 10 · Цвет и прозрачность классической панели задач. При высокой контрастности используется системный фон.","Windows 10 · Classic taskbar color and transparency. High contrast keeps the system background."),
        "ApplyWindowGlass" => HealthText("Применить к окнам","Apply to windows"),
        _ => Lookup(key)
    } : Lookup(key);
    private string Lookup(string key) => Copy.TryGetValue(key, out var pair) ? pair[profile.Language == "ru" ? 0 : 1] : key;
    public Dictionary<string, string> Labels => Copy.ToDictionary(entry => entry.Key, entry => this[entry.Key]);
    private static readonly Dictionary<string, string[]> Copy = new()
    {
        ["StudioSettings"] = ["Настройки","Settings"],
        ["StudioSettingsDescription"] = ["Настройки самого приложения. Оформление Windows здесь не меняется.","Settings for Liqvessa itself. Windows styling is not changed here."],
        ["AppearanceHeading"] = ["Внешний вид","Appearance"],
        ["AppearanceTheme"] = ["Тема интерфейса","App theme"],
        ["AppearanceLight"] = ["Светлая","Light"],
        ["AppearanceDark"] = ["Тёмная","Dark"],
        ["AppearanceSystem"] = ["Как в Windows","As in Windows"],
        ["AppearanceHint"] = ["Выбор действует только в Liqvessa. «Как в Windows» повторяет системную тему. Контрастная тема Windows имеет приоритет.","This changes Liqvessa only. As in Windows follows your system theme. Windows contrast themes always take priority."],
        ["AppearanceContrastPreview"] = ["Предпросмотр линзы скрыт, пока включена контрастная тема Windows. Настройки оформления остаются доступны.","The lens preview is hidden while a Windows contrast theme is active. Styling controls remain available."],
        ["AppearanceSaveFailed"] = ["Не удалось сохранить тему. Прежний выбор сохранён.","Could not save the theme. The previous choice was kept."],
        ["StylePreview"]=["Предпросмотр оформления","Style preview"],
        ["DraftOnly"]=["Макет профиля. Выбор меняет только черновик. Для применения нажмите «Включить всё».","Profile mockup. Selections change the draft only. Choose Enable all to apply."],
        ["PrismSpeed"]=["Скорость движения · %","Motion speed · %"],
        ["PrismIntensity"]=["Интенсивность фона · %","Background intensity · %"],
        ["PrismAuto"]=["Автоматически снижать нагрузку фона","Automatically reduce background workload"],
        ["PrismTitle"]=["Живой фон","Live background"],
        ["EnableAll"]=["Включить всё","Enable all"],
        ["DisableAll"]=["Отключить всё","Disable all"],
        ["AnyDeskAuto"]=["AnyDesk · Совместимый режим включается автоматически. После закрытия клиента вернётся выбранный режим стекла.","AnyDesk · Compatibility mode is automatic. Closing the client restores the selected glass mode."],
        ["Overview"]=["Оформление Windows","Windows appearance"],
        ["AgentOnDemand"]=["Агент запустится при применении","Agent starts on apply"],
        ["Surfaces"]=["Разделы","Surfaces"],
        ["SurfaceValues"]=["Прозрачность и радиус","Transparency and radius"],
        ["Material"]=["Материал","Material"],
        ["MaterialSaved"]=["Материал сохранён. Выберите раздел или нажмите «Включить всё».","Material saved. Select a surface or choose Enable all."],
        ["MaterialInfo"]=["Общий режим стекла для включённых разделов. Для первого запуска используйте «Включить всё».","Adjust the glass for enabled surfaces. Use Enable all to get started."],
        ["EnableAllInfo"]=["Окна, Проводник, «Пуск», панель задач и контекстные меню.","Windows, Explorer, Start, the taskbar and context menus."],
        ["ApplyScopedMaterial"]=["Применить материал","Apply material"],
        ["UnknownSection"]=["Выберите раздел оформления.","Select an appearance section."],
        ["EnableAllStatusTitle"]=["Общий статус","Overall status"],
        ["EnableAllUnconfirmed"]=["Применение не подтверждено подключённым агентом. Нажмите «Включить всё».","Application is unconfirmed by a connected agent. Click Enable all."],
        ["EnableAllPartial"]=["В активном профиле включены отдельные разделы. «Включить всё» включит остальные с их текущими настройками.","Some sections are enabled in the active profile. Enable all will enable the others with their current settings."],
        ["EnableAllCompatible"]=["Агент принял профиль с запросом всех разделов и совместимого материала без optical capture. Это не подтверждает поддержку всех чужих окон; фактические цели и ограничения указаны в отчёте ниже.","The agent accepted a profile requesting all sections with compatible material and no optical capture. This does not confirm support for every other app window; actual targets and limitations are listed in the report below."],
        ["EnableAllOptical"]=["Агент принял профиль с запросом всех разделов и optical live. Сохранённая настройка локальной работы действует для всех разделов; ограничения захвата продолжают проверяться. Поддержка всех чужих окон не гарантируется — смотрите отчёт ниже.","The agent accepted a profile requesting all sections and optical live. The saved local-work preference applies to every section; capture restrictions continue to be checked. Support for every other app window is not guaranteed; see the report below."],
        ["EnableAllCapturePaused"]=["Запрос живого стекла сохранён, но локальная работа выключена либо ограничена сеансом. Проверьте общую галочку; фактический режим и ограничения указаны в подробностях.","The live-glass request is saved, but local work is off or restricted by the session. Check the shared checkbox; see details for the actual mode and limitations."],
        ["EnableAllBootInfo"]=["После отдельного применения агент сохраняет состояние. Ограничения захвата остаются в силе.","The Agent saves each applied scope. Capture safeguards still apply."],
        ["EnableAllFailed"]=["Включение всех разделов не подтверждено. Проверьте подробности и повторите действие.","Enabling all sections was not confirmed. Review the details and retry."],
        ["ApplyUnconfirmed"]=["Применение не подтверждено агентом. Проверьте подробности и повторите действие.","Application was not confirmed by the agent. Review the details and retry."],
        ["RestoreUnconfirmed"]=["Восстановление не подтверждено агентом. Сохранённые настройки оставлены без изменений.","Restore was not confirmed by the agent. Saved settings were preserved."],
        ["EnableAllSaveFailed"]=["Агент принял оформление, но сохранить копию настроек редактора не удалось. Проверьте подробности и повторите сохранение.","The agent accepted styling, but the editor settings copy could not be saved. Review the details and retry saving."],
        ["StartupTitle"]=["ЗАПУСК И ФОНОВАЯ РАБОТА","STARTUP AND BACKGROUND"],
        ["StartupToggle"]=["Запускать Liqvessa при входе в Windows","Start Liqvessa at Windows sign-in"],
        ["StartupReading"]=["Проверяем настройку Windows…","Reading Windows startup setting…"],
        ["StartupEnabled"]=["Автозапуск включён. Изменение уже сохранено в Windows.","Startup is enabled. This setting is already saved in Windows."],
        ["StartupDisabled"]=["Автозапуск выключен. Приложение можно открыть вручную.","Startup is disabled. You can open the application manually."],
        ["ResidentInfo"]=["Закрытие редактора сохраняет работу запущенного агента. Настройки и полный выход доступны через значок Liqvessa возле часов. При входе запускается фоновый агент без главного окна. При автозапуске используется сохранённый выбор локальной работы; в RDP и при снятой галочке живой захват отключён.","Closing the editor keeps a running agent active. Open settings or fully exit using the Liqvessa icon near the clock. Sign-in starts the background agent without the main window. Startup uses the saved local-work choice; live capture is disabled in RDP and when the option is unchecked."],
        ["TrayUnavailable"]=["Значок в трее недоступен. Настройки оставлены открытыми, чтобы вы не потеряли доступ.","The notification icon is unavailable. Settings remain open so access is not lost."],
        ["Applying"] = ["Выполняю действие… При первом подключении к оболочке это может занять несколько секунд.", "Working… Initial shell attachment can take a few seconds."],
        ["PendingChanges"] = ["Есть изменения. Нажмите «Применить» в этом разделе; «Сохранить» сохраняет только JSON.", "Changes pending. Click Apply in this section; Save writes JSON only."],
        ["AppliedHint"] = ["Параметры отправляются в Windows кнопкой «Применить».", "Use Apply to send settings to Windows."],
        ["ApplyStart"] = ["Применить только к Пуску", "Apply to Start only"],
        ["ApplyTaskbar"] = ["Применить только к панели задач", "Apply to taskbar only"],
        ["DisableTarget"] = ["Отключить этот раздел", "Disable this target"],
        ["TargetPending"] = ["Раздел включён. Нажмите «Применить», чтобы обновить оформление.", "Enabled. Select Apply to update the appearance."],
        ["TargetOn"] = ["Раздел включён в активном профиле", "Target enabled in active profile"],
        ["TargetOff"] = ["Раздел выключен. Кнопка применения включит его.", "Target disabled. Apply enables it."],
        ["Transparency"] = ["Прозрачность тонировки · 0% сплошная / 100% без заливки", "Tint transparency · 0% solid / 100% no tint"],
        ["ShellRadius"] = ["Закругление поверхности · px", "Surface corner radius · px"],
        ["SystemBlur"] = ["Системное размытие · без живого захвата","System blur · no live capture"],
        ["SystemBlurScope"]=["В совместимом режиме общий размытый фон находится под навигацией, папками и верхней панелью. Тонировка накладывается один раз на всё окно; текст и значки сохраняются. Clear и Regular здесь используют одну системную подложку без скрытой добавки заливки. Захват рабочего стола и исключение из снимков не используются. Преломление по кромке доступно в живом GPU-режиме.","In compatible mode, one blurred backdrop sits behind navigation, folders and the top bar. Tint is applied once to the whole window; text and icons are preserved. Clear and Regular use the same system backdrop here, without hidden extra tint. No desktop capture or screenshot exclusion is used. Edge refraction is available in live GPU mode."],
        ["ExplorerTint"] = ["Тонировка фона Проводника #RRGGBB", "Explorer backdrop tint #RRGGBB"],
        ["CornerLimits"] = ["Проводник: настоящий контур 0–60 px и подложка одного радиуса. В этом режиме используются собственные кнопки свернуть, развернуть и закрыть. В развёрнутом окне углы прямые; при возврате размер восстанавливается. Выключение возвращает исходную рамку Windows. Другие приложения с рамкой DWM сохраняют штатные углы; универсальное скругление для них не реализовано.", "Explorer: a real 0–60 px contour and a matching backdrop. This mode uses custom minimize, maximize and close buttons. Maximized windows are square; restoring the window restores the radius. Turning it off restores the original Windows frame. Other DWM-framed apps keep native corners; arbitrary rounding is not implemented for them."],
        ["ApplyWindowGlass"] = ["Применить стекло к окнам", "Apply glass to windows"],
        ["OpacityActual"]=["Применено:","Applied:"],
        ["AgentUnavailable"]=["Агент недоступен. Применение параметров сейчас не подтверждено.","Agent unavailable. Applied settings are currently unconfirmed."],
        ["OpacityNotApplied"]=["ещё не применено","not applied yet"],
        ["OpacityApplying"]=["применяю…","applying…"],
        ["OpacityApplied"]=["Прозрачность Проводника применена. Остальные параметры профиля не изменены.","Explorer transparency applied. Other profile settings are unchanged."],
        ["OpacityLiveHint"]=["Когда стекло Проводника включено, прозрачность применяется автоматически после отпускания ползунка. Остальные параметры — кнопкой применения. Рядом показано последнее успешно применённое значение.","When Explorer glass is enabled, transparency applies automatically after moving the slider. Use Apply for other settings. The last successfully applied value is shown beside the slider."],
        ["ExplorerGlass"] = ["Проводник: папки и страница «Главная»", "Explorer: folders and Home"],
        ["OtherWindowGlass"] = ["Материал DWM только в тестовом окне", "DWM material in native preview only"],
        ["WindowGlassScope"] = ["Сейчас включена обычная прозрачность без живого преломления. Ползунок меняет тонировку фона Проводника, сохраняя текст и значки. При удалённом доступе Clear / Regular доступны только на тестовой GPU-панели; преломление настоящего рабочего стола отключено. Другие приложения получают доступные атрибуты рамки; их клиентский фон не заменяется.", "Standard transparency is active, without live refraction. The slider changes Explorer background tint while preserving text and icons. During remote access, Clear / Regular are available only in the GPU test panel; live desktop refraction is disabled. Other apps receive available frame attributes; their client backgrounds are not replaced."],
        ["SystemShellDescription"] = ["Отдельные настройки настоящего системного элемента. Изменение Пуска не меняет панель задач, и наоборот.", "Independent settings for the actual system target. Editing Start leaves taskbar settings unchanged and vice versa."],
        ["SystemTint"] = ["Цвет системного акрила #RRGGBB", "System acrylic tint #RRGGBB"],
        ["ApplySystemShell"] = ["Применить к Пуску и панели Windows", "Apply to Windows Start and taskbar"],
        ["LiquidGlass"] = ["Демонстрация", "Demo"],
        ["GlassDescription"] = ["Прозрачность, глубина и свет. Перетаскивайте панель: фон за ней преломляется, а блики следуют за курсором.", "Transparency, depth and light. Drag the panel: the background refracts behind it and highlights follow your pointer."],
        ["GlassMaterial"] = ["Живой материал", "Living material"],
        ["GlassScope"] = ["Это встроенная тестовая сцена Win2D. Отдельная GPU-панель доступна в этой же вкладке. Живое оформление Проводника, Пуска и панели задач включается во вкладке «Материал». Поиск Windows и клиентские области остальных приложений этим движком пока не оформляются.", "Below is the built-in Win2D test scene. The button above opens a separate GPU panel for comparing the material. Enable live styling for Explorer, Start and the taskbar in the Enable all tab. Windows Search and other applications' client areas are not yet styled by this engine."],
        ["OpenMaterialLab"] = ["Открыть панель Clear / Regular · GPU", "Open Clear / Regular panel · GPU"],
        ["MaterialLabDescription"] = ["GPU-панель открывается с тестовой сценой. Clear / Regular, преломление и размытие работают внутри панели; для живого режима нужен подтверждённый локальный сеанс. Живое оформление может отсутствовать в записи экрана.","The GPU panel opens with a test scene. Clear / Regular, refraction and blur work in the panel. Live mode requires a confirmed local session. Live styling may be absent from screen recordings."],
        ["GlassEnabled"] = ["Преломляющее стекло", "Refractive glass"],
        ["DesktopAcrylic"] = ["Прозрачный фон окна", "Transparent window backdrop"],
        ["GlassBlur"] = ["Размытие", "Blur"], ["GlassRefraction"] = ["Преломление", "Refraction"],
        ["GlassTint"] = ["Молочный оттенок", "Milky tint"], ["GlassShine"] = ["Блики", "Highlights"],
        ["GlassRadius"] = ["Закругление демонстрации", "Demo corner radius"], ["GlassScene"] = ["Палитра фона", "Backdrop palette"],
        ["GlassAnimation"] = ["Движение фона", "Animate backdrop"], ["CenterGlass"] = ["Вернуть панель в центр", "Center the glass"],
        ["GlassImmediate"] = ["Изменения видны сразу. Сохраните профиль, чтобы оставить их.", "Changes appear immediately. Save the profile to keep them."],
        ["On"] = ["Вкл.", "On"], ["Off"] = ["Выкл.", "Off"],
        ["Windows"] = ["Оформление окон", "Window appearance"], ["Start"] = ["Меню «Пуск»", "Start menu"],
        ["LiveMaterial"]=["Живое преломление · черновик","Live refraction · draft"],
        ["LocalWork"]=["Я работаю за этим компьютером","I am working at this computer"],
        ["LocalWorkWarning"] = ["Общая сохраняемая настройка всех разделов: живой захват может исключить оформленные окна из снимков и записи. Studio остаётся видимой. Перед удалённым подключением выключите живое стекло режимом снимков. Выбор сохраняется после закрытия и обновления программы.","A remembered setting for all sections. Live capture may exclude styled windows from screenshots and recordings. Studio stays visible. Before a remote connection, turn live glass off using screenshot mode. The choice survives closing and updating the app."],
        ["LocalWorkInfo"] = ["Локальная работа сохраняется после закрытия программы. Общие параметры материала находятся во вкладке «Материал». В удалённом сеансе Windows живой захват отключён; запущенная программа удалённого управления сама по себе не доказывает активного подключения.","The local-work choice is remembered after closing the app. Shared material settings are in Material. Live capture is disabled in Windows remote sessions. Running remote-control software does not by itself prove an active connection."],
        ["MaterialMode"]=["Режим стекла","Glass mode"],
        ["OpticalWindowScope"] = ["Проводник использует общий GPU-материал панели-референса, включая навигацию, верх и список файлов. В обоих режимах 100% убирает пользовательскую тонировку. Regular сильнее размывает детали и не добавляет скрытую заливку. Преломление и размытие регулируются отдельно. Текст и действия остаются нативными. Классическая Панель управления сохраняет штатное оформление. Клиентские области других приложений этим движком не оформляются.", "Explorer uses the reference panel GPU material for navigation, header and file view. In both modes, 100% removes user tint. Regular blurs detail more strongly without adding hidden tint. Refraction and blur are independent. Text and actions remain native. Classic Control Panel keeps its native appearance. Other applications do not receive client-area optical styling from this engine."],
        ["OpticalSettings"]=["Преломление и размытие","Refraction and blur"],
        ["GlassFinishSettings"]=["Тонировка и блик","Tint and highlight"],
        ["MaterialRefraction"]=["Преломление · px","Refraction · px"],
        ["MaterialBlur"]=["Размытие · px","Blur · px"],
        ["MaterialCaptureInfo"]=["Главное окно Liqvessa остаётся видимым в записи и удалённом доступе. Живое оформление других окон требует исключения из захвата. Общий сохраняемый выбор задаётся галочкой во вкладке «Материал». Для удалённого подключения используйте совместимый режим.","The Liqvessa control window remains visible to recording and remote access. Live styling of other windows requires capture exclusion. The remembered shared choice is in the Material tab. Use compatible mode for remote connections."],
        ["Taskbar"] = ["Панель задач", "Taskbar"], ["Recovery"] = ["Восстановление", "Recovery"],
        ["ContextMenu"]=["Контекстные меню","Context menus"],
        ["MenuDescription"]=["Современное меню Windows в папках, на рабочем столе и панели задач.","Modern Windows menus in folders, on the desktop and on the taskbar."],
        ["MenuColor"]=["Цвет фона меню #RRGGBB","Menu background #RRGGBB"],
        ["MenuLimits"]=["Нажмите «Применить» и заново откройте меню правой кнопкой. При 100% прозрачности цветовая заливка исчезает. В режиме совместимости фон под меню виден без размытия. Классическое меню и меню приложений сохраняют своё оформление.","Select Apply, then right-click to reopen the menu. At 100% transparency the tint disappears. Compatibility mode shows the background without blur. Classic and app-specific menus retain their own styling."],
        ["ApplyMenus"]=["Применить к контекстным меню","Apply to context menus"],
        ["MenuRadius"]=["Скругление фона меню · px","Menu background radius · px"],
        ["WindowsRadius"]=["Радиус Проводника · 0–60 px","Explorer radius · 0–60 px"],
        ["FramedWindowCorners"]=["Углы Проводника и окон с рамкой","Explorer and framed window corners"],
        ["BorderlessRadiusExperiment"]=["Эксперимент · радиус только окон без рамки","Experimental · borderless window radius only"],
        ["UnsupportedExplorerRadius"]=["Проводник: запрошен радиус {0:0} px. Нажмите «Применить». Контур и стеклянная подложка меняются вместе; управление окном выполняют собственные кнопки.","Explorer: requested radius {0:0} px. Apply the profile. The contour and glass backdrop change together; custom buttons handle window commands."],
        ["NativeExplorerCorners"]=["Проводник: штатные углы «{0}». Для собственного радиуса включите переключатель ниже и примените профиль.","Explorer: native corners {0}. Enable the custom-radius switch below and apply the profile to use an arbitrary radius."],
        ["CustomWindowRadius"]=["Собственный радиус Проводника","Custom Explorer radius"],
        ["CustomRadiusOn"]=["запрошено для Проводника и поддержанных окон без рамки","requested for Explorer and eligible borderless windows"],
        ["ScreenshotPrepare"]=["Выключить живой режим","Turn off live mode"],
        ["ScreenshotResume"]=["Вернуть живое преломление","Resume live refraction"],
        ["ScreenshotInactive"]=["Сначала примените оформление. Режим снимков переключает только живой материал активного профиля.","Apply styling first. Screenshot mode changes only the active profile's live material."],
        ["ScreenshotReady"]=["Окна возвращены в захват. Живое преломление выключено; цвета и прозрачность сохранены. Автоматического возврата живого захвата нет.","Windows returned to capture. Live refraction is off; colors and transparency are preserved. Live capture will not resume automatically."],
        ["CaptureAlreadySafe"]=["Нет подтверждённого живого режима для выключения","No confirmed live mode to turn off"],
        ["CaptureBlocked"] = ["Живой захват сейчас недоступен. Можно выбрать совместимый режим или открыть тестовую сцену GPU-панели.","Live capture is currently unavailable. You can select compatible mode or open the test scene in the GPU panel."],
        ["CaptureOptIn"]=["Разрешить исключение окон из захвата · только локально","Allow capture exclusion · local use only"],
        ["RemoteCaptureInfo"] = ["Обнаружен удалённый сеанс или ПО удалённого управления. Живой захват недоступен. Запущенная программа сама по себе не доказывает активного подключения; для удалённой работы можно выбрать совместимый режим.","A remote session or remote-control software was detected. Live capture is unavailable. A running process alone does not prove an active connection. You can select compatible mode for remote use."],
        ["CaptureOptInInfo"]=["Главное окно Liqvessa всегда доступно в снимках. Экспериментальное живое оформление других окон исключает их из записи и требует явного разрешения во вкладке «Материал». По умолчанию используется совместимый режим.","The Liqvessa control window always remains capturable. Experimental live styling excludes other windows from recording and requires explicit permission in the Material tab. Compatible mode is the default."],
        ["NativeRadiusOn"]=["штатные углы Windows","native Windows corners"],
        ["StartRadius"]=["Радиус фона «Пуска» · 0–60 px","Start background radius · 0–60 px"],
        ["TaskbarRadius"]=["Радиус фона панели задач · 0–60 px","Taskbar background radius · 0–60 px"],
        ["SurfaceRadiusLimits"]=["Радиус относится к фону поверхности. Геометрия пунктов и кнопок сохраняется. Видимое скругление ограничено половиной высоты/ширины; внешний системный контур и тень могут ограничивать углы. Применяется кнопкой ниже.","Radius changes the surface background while retaining item/button layout. Visible rounding is limited to half the smaller dimension; the outer system outline/shadow can constrain corners. Use Apply below."],
        ["LocalOnly"] = ["Локальные профили. Без учётной записи и телеметрии.", "Local profiles. No account or telemetry."],
        ["Eyebrow"] = ["ВАШ РИТМ. ВАШЕ ПРОСТРАНСТВО.", "YOUR RHYTHM. YOUR SPACE."],
        ["Subtitle"] = ["Настройки фона Проводника и оформления новых окон. Охват и ограничения показаны ниже.", "Explorer background and newly opened window appearance settings. Coverage and limits are shown below."],
        ["Profiles"] = ["КОЛЛЕКЦИЯ ПРОФИЛЕЙ", "PROFILE COLLECTION"], ["Import"] = ["Импорт", "Import"],
        ["Export"] = ["Экспорт", "Export"], ["Save"] = ["Сохранить", "Save"], ["RealControls"] = ["Параметры движка", "Engine controls"],
        ["Name"] = ["Название профиля", "Profile name"], ["DarkTitle"] = ["Тёмный заголовок", "Dark title bar"],
        ["Corners"] = ["Предпочтение углов", "Corner preference"], ["Border"] = ["Рамка тестового окна #RRGGBB", "Test window border #RRGGBB"],
        ["Caption"] = ["Заголовок тестового окна #RRGGBB", "Test window title #RRGGBB"], ["TextColor"] = ["Текст тестового заголовка #RRGGBB", "Test window title text #RRGGBB"],
        ["Scope"] = ["Область применения", "Apply to"], ["Exclusions"] = ["Исключения: имена .exe через ;", "Exclusions: .exe names separated by ;"],
        ["Preview"] = ["ВИЗУАЛЬНЫЙ ЭСКИЗ", "VISUAL SKETCH"], ["PreviewNote"] = ["Эскиз иллюстрирует палитру. Для проверки DWM откройте настоящее тестовое окно.", "This sketch illustrates the palette. Open the native test window to check DWM."],
        ["OpenNative"] = ["Открыть тестовое окно", "Open native test window"], ["Capability"] = ["Работающая функция · DWM", "Implemented · DWM"],
        ["WindowLimits"] = ["Цвета чужих заголовков DWM не возвращает, поэтому MVP их не меняет. В тестовом окне исходная палитра известна. Поднятые и системные процессы пропускаются. Углы зависят от окна.", "DWM does not return foreign title colors, so this MVP leaves them unchanged. The native preview has a known original palette. Elevated and shell processes are skipped. Corner behavior depends on the window."],
        ["Apply"] = ["Применить профиль", "Apply profile"], ["ConceptBadge"] = ["НАСТОЯЩИЙ ЭЛЕМЕНТ WINDOWS", "ACTUAL WINDOWS SURFACE"],
        ["ShellLimits"] = ["Цвет, прозрачность и радиус относятся к настоящему фону панели задач. Общие настройки живого Clear / Regular и галочка локального разрешения находятся во вкладке «Материал». Без разрешения используется совместимый системный материал. Видимый радиус ограничен высотой панели и системным контуром. Размер и положение панели не меняются. После изменения нажмите кнопку применения.", "Color, transparency and radius affect the actual taskbar background. Shared live Clear / Regular settings and the local-permission checkbox are in the Material tab. Without permission, compatible system material is used. Panel height and system clipping limit the visible radius. Size and position stay unchanged. Use Apply after editing."],
        ["StartLimits"] = ["Настройки меняют фон Пуска и его всплывающих меню. Поиск Windows пока не оформляется этим движком. Общие настройки живого Clear / Regular и галочка локального разрешения находятся во вкладке «Материал»; без разрешения используется совместимый материал. Радиус применяется к фону и общей маске Пуска, чтобы вложенные слои не оставляли второй прямоугольный угол. Команды питания и пункты меню сохраняются. Системная тень может отличаться от контура материала.", "Settings affect Start and its flyouts. Windows Search is not yet styled by this engine. Shared live Clear / Regular settings and the local-permission checkbox are in the Material tab; without permission, compatible material is used. Radius applies to the background and whole Start frame mask so inner layers do not leave a second rectangular corner. Power commands and menu items are preserved. System shadows can differ from the material outline."],
        ["StartTint"] = ["Тонировка Пуска и его меню #RRGGBB", "Start and flyout tint #RRGGBB"],
        ["StartWidth"] = ["Системная ширина Пуска пока недоступна", "System Start width is not supported yet"], ["TaskbarOpacity"] = ["Непрозрачность системного акрила", "System acrylic tint opacity"],
        ["ConceptOnly"] = ["Только предпросмотр концепции", "Concept preview only"], ["OpenSystemSettings"] = ["Открыть настройки Windows", "Open Windows settings"],
        ["RecoveryInfo"] = ["Перед каждым изменением агент записывает исходные DWM-атрибуты на диск. Восстановление отключает применение и возвращает сохранённые значения доступных окон. После сбоя агент повторяет восстановление при следующем запуске. Закрытые или заменённые окна пропускаются.", "Before each change the agent writes original DWM attributes to disk. Restore disables styling and restores accessible windows. After a crash, recovery runs on the next agent start. Closed or replaced windows are skipped."],
        ["Restore"] = ["Отключить и восстановить всё", "Disable and restore all"], ["Refresh"] = ["Проверить агент", "Check agent"],
        ["OpenData"] = ["Папка редактора", "Editor folder"],
        ["Diagnostics"] = ["Служебные сведения", "Diagnostics"],
        ["StartupInfo"] = ["Автозапуск включается в настройках или галочкой в установщике. При входе запускается фоновый агент со значком в трее, настройки открываются по запросу. Служба не устанавливается автоматически и не оформляет сеанс 0. Порядок относительно Проводника и отсутствие краткого штатного кадра не гарантируются.", "Enable sign-in startup in Settings or the installer checkbox. A background agent with a tray icon starts at sign-in; settings open on demand. A service is not installed automatically and cannot style session zero. Explorer ordering and absence of a brief native frame are not guaranteed."],
        ["Saved"] = ["Профиль сохранён.", "Profile saved."],
        ["Imported"] = ["Профиль импортирован. Применение запускается отдельно.", "Profile imported. Apply separately."],
        ["Exported"] = ["Профиль экспортирован.", "Profile exported."],
        ["PreviewOpened"] = ["Тестовое окно открыто. Нажмите «Применить профиль».", "Native preview opened. Click Apply profile."]
    };
}

public sealed class RelayCommand(Action<object?> action) : ICommand
{
    public event EventHandler? CanExecuteChanged { add { } remove { } }
    public bool CanExecute(object? parameter) => true;
    public void Execute(object? parameter) => action(parameter);
}

public sealed class AsyncCommand(Func<Task> action) : ICommand
{
    private bool busy;
    public event EventHandler? CanExecuteChanged;
    public bool CanExecute(object? parameter) => !busy;
    public async void Execute(object? parameter)
    {
        if (busy) return;
        busy = true;
        CanExecuteChanged?.Invoke(this, EventArgs.Empty);
        try { await action(); }
        finally { busy = false; CanExecuteChanged?.Invoke(this, EventArgs.Empty); }
    }
}
