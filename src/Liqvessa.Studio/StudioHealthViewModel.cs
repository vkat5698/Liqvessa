using System.Windows.Input;
using Liqvessa.Core;
using Liqvessa.Runtime;

namespace Liqvessa.Studio;

public sealed partial class StudioViewModel
{
    private AgentReply? healthReply;
    private bool healthUnavailable;
    private DateTime? healthUpdated;
    private string HealthText(string ru,string en)=>profile.Language=="ru"?ru:en;
    public string HealthCardTitle=>HealthText("Состояние Liqvessa","Liqvessa status");
    public string AgentHealthTitle=>healthUnavailable?HealthText("Агент недоступен","Agent unavailable"):
        healthReply is null?HealthText("Статус ещё не проверен","Status not checked yet"):
        healthReply.Diagnostics?.StartupRetryPending==true?HealthText("Повтор автоприменения","Retrying startup styling"):
        healthReply.Diagnostics?.RecoveryPending==true?HealthText("Восстановление не завершено","Recovery incomplete"):
        !healthReply.Ok?HealthText("Требуется восстановление","Recovery required"):
        healthReply.Enabled&&healthReply.Diagnostics?.ComponentErrors==true?HealthText("Оформление включено с ограничениями","Styling enabled with limitations"):
        healthReply.Enabled?HealthText("Оформление включено","Styling enabled"):HealthText("Оформление выключено","Styling disabled");
    public string AgentHealthDetail=>healthReply is null?HealthText("Проверка статуса не включает оформление.","Checking status does not enable styling."):
        healthReply.Diagnostics?.StartupRetryPending==true?HealthText("Запрос включения сохранён. Агент повторит восстановление и применение.","The enable request is saved. The Agent will retry recovery and application."):
        healthReply.Diagnostics?.RecoveryPending==true?HealthText("Сначала нужно завершить восстановление. Сохранённый запрос не означает успешное оформление.","Recovery must finish first. A saved request does not confirm successful styling."):
        !healthReply.Ok?HealthText("Агент сообщил об ошибке. Успешное применение не подтверждено; подробности — в диагностике.","The Agent reported an error. Application is not confirmed; see diagnostics for details."):
        healthReply.Enabled&&healthReply.Diagnostics?.ComponentErrors==true?HealthText("Агент сообщил об ошибках компонентов. Оформление может быть частичным; подробности — в диагностике.","The Agent reported component errors. Styling may be partial; see diagnostics for details."):
        healthReply.Enabled?HealthText("Агент отвечает. Отдельные элементы могут ожидать открытия или иметь ограничения.","The Agent responds. Individual surfaces may await opening or have limitations."):
        healthReply.Diagnostics is null?HealthText("Агент отвечает, но сохранённый запрос неизвестен. Проверьте состояние новой версией агента.","The Agent responds, but saved intent is unknown. Check with an updated Agent."):
        healthReply.Diagnostics.RequestedEnabled?HealthText("Запрос включения сохранён, но сейчас оформление не активно. Автоприменение не подтверждено.","Enabled intent is saved, but styling is currently inactive. Startup application is not confirmed."):
        HealthText("Сохранено выключенное оформление. Автозагрузка запускает агент без включения эффектов.","Disabled styling is saved. Sign-in starts the Agent without enabling effects.");
    public string MaterialHealthSummary=>healthReply is null?HealthText("Материал: нет данных","Material: not observed"):
        !healthReply.Enabled?HealthText("Материал не включён","Material is off"):
        healthReply.Diagnostics is null?HealthText("Материал неизвестен: агент без подробной диагностики","Material unknown: legacy Agent diagnostics"):
        healthReply.Diagnostics.EffectiveLive?HealthText("Агент: живой режим включён","Agent: live mode active"):
        HealthText("Совместимый режим · без живого захвата","Compatible mode · no live capture");
    public string CaptureHealthSummary {
        get{
            var value=healthReply?.Diagnostics;
            if(value is null)return HealthText("Условия захвата не подтверждены.","Capture conditions have not been confirmed.");
            if(value.RemoteDesktop)return HealthText("Удалённый сеанс: живой захват недоступен.","Remote session: live capture is unavailable.");
            if(CaptureSafety.AnyDeskPresent&&!value.EffectiveLive)return this["AnyDeskAuto"];
            if(value.RemoteSoftware&&!value.LocalConfirmed)return value.EffectiveLive
                ?HealthText("Обнаружено ПО удалённого управления. Проверьте состояние живого стекла.","Remote-control software was detected. Check the live-glass status.")
                :HealthText("Обнаружено ПО удалённого управления. Живой захват недоступен без подтверждения локальной работы.","Remote-control software was detected. Live capture is unavailable without confirmed local presence.");
            if(value.EffectiveLive)return HealthText("Оформленные окна могут отсутствовать в записи экрана.","Styled windows may be absent from screen recordings.");
            return value.RequestedLive?HealthText("Живой материал запрошен, но сейчас приостановлен. Подробности — в диагностике.","Live material was requested but is currently paused. See diagnostics for details."):
                HealthText("Живой захват выключен. Главное окно настроек доступно для записи.","Live capture is off. The settings window remains capturable.");
        }
    }
    public string HealthCheckedSummary=>healthUpdated is DateTime time?HealthText("Проверено ","Checked ")+time.ToLocalTime().ToString("HH:mm:ss"):HealthText("Ожидает проверки","Awaiting check");
    public string RefreshHealthLabel=>HealthText("Проверить статус","Check status");
    public string StartAgentLabel=>HealthText("Запустить агент","Start agent");
    public string SafeModeLabel=>HealthText("Отключить и восстановить всё","Disable and restore all");
    public string PreviousProfileLabel=>HealthText("Вернуть предыдущий профиль","Restore previous profile");
    public string PreviousProfileHint=>HealthText("Копия появляется после смены применённого профиля. Это не гарантия совместимости; запрос живого захвата проверяется заново.","A predecessor is saved after replacing an applied profile. Compatibility is not guaranteed; live-capture eligibility is checked again.");
    public string SyncStyleLabel=>HealthText("Скопировать стиль Проводника во все разделы","Copy Explorer style to all sections");
    public string SyncStyleHint=>HealthText("Цвет, прозрачность и радиус станут общим шаблоном черновика. Затем можно изменить каждый раздел отдельно. Нажмите «Включить всё», чтобы применить шаблон.","Color, transparency and radius become a common draft template. Select Enable all to apply the template.");
    public string CaptureCompatibleLabel=>HealthText("Вернуть окна в скриншоты","Return windows to screenshots");
    public bool CanRestorePrevious=>healthReply?.Diagnostics?.HasPreviousProfile==true&&!busy;
    public ICommand RefreshHealthCommand {get;private set;}=null!;
    public ICommand StartAgentCommand {get;private set;}=null!;
    public ICommand SyncStyleCommand {get;private set;}=null!;
    public ICommand SafeModeCommand {get;private set;}=null!;
    public ICommand RestorePreviousCommand {get;private set;}=null!;
    private void ObserveAgentReply(AgentReply reply){healthReply=reply;healthUnavailable=false;healthUpdated=DateTime.UtcNow;}
    private void MarkAgentUnavailable(){healthReply=null;healthUnavailable=true;healthUpdated=DateTime.UtcNow;}
    private void InvalidateHealthConfirmation(){healthReply=null;healthUnavailable=false;healthUpdated=null;Notify();}
    private void InitializeHealthCommands(){
        RefreshHealthCommand=Command(async()=>{await RefreshStartupAsync();await QueryHealthAsync(false);});
        StartAgentCommand=Command(()=>QueryHealthAsync(true));
        SyncStyleCommand=Command(()=>{StopPreview();profile=CommonSurfaceStyle.FromExplorer(profile);presetIndex=-1;Changed();Status=HealthText("Общий шаблон подготовлен; изменения ещё не применены.","Common draft template prepared; changes are not applied yet.");return Task.CompletedTask;});
        SafeModeCommand=Command(async()=>{LocalCaptureSession.End();await RestoreEffectsAsync();});
        RestorePreviousCommand=Command(RestorePreviousAsync);
    }
    private async Task<AgentReply> QueryHealthAsync(bool start){
        try{var reply=await ExistingAgentEditor.Send(new("status"),start,500);AcceptAgentStatus(reply);Status=reply.Message;if(!reply.Ok)ReportError(reply.Message);return reply;}
        catch{StopPreview();engineEnabled=false;acceptedProfile=null;appliedWindowOpacity=null;MarkAgentUnavailable();throw;}
    }
    private async Task<AgentReply> SendApplyObserved(ThemeProfile sent,string target){InvalidateHealthConfirmation();return await ScopedAppearanceEditor.SendAsync(target,sent,request=>ExistingAgentEditor.Send(request));}
    private async Task<bool> RestoreEffectsAsync(){
        StopPreview();engineEnabled=false;acceptedProfile=null;appliedWindowOpacity=null;
        InvalidateHealthConfirmation();
        var reply=await ExistingAgentEditor.Send(new("restore"),safeStart:true);ObserveAgentReply(reply);
        if(!reply.Ok||reply.Enabled){ReportError(this["RestoreUnconfirmed"]+" "+reply.Message);return false;}
        DisableProfileTargets();dirty=false;ExistingAgentEditor.SaveDraft(profile);Status=reply.Message;return true;
    }
    public Task EnterSafeModeAsync()=>RunCommand(async()=>{LocalCaptureSession.End();await RestoreEffectsAsync();});
    public Task StartOrRefreshAgentAsync()=>RunCommand(()=>QueryHealthAsync(true));
    private async Task RestorePreviousAsync(){
        var draft=profile;
        StopPreview();engineEnabled=false;acceptedProfile=null;appliedWindowOpacity=null;
        InvalidateHealthConfirmation();
        var reply=await ExistingAgentEditor.Send(new("restore-previous"),safeStart:true);ObserveAgentReply(reply);
        if(!reply.Ok||!reply.Enabled){ReportError(HealthText("Предыдущий профиль не подтверждён: ","Previous profile was not confirmed: ")+reply.Message);return;}
        var active=EditorStartupState.ReadActive(EditorStartupState.FindActivePath(ProfileStore.Root));
        if(!active.Enabled)throw new IOException("Agent acknowledgement conflicts with saved applied state.");
        if(ReferenceEquals(profile,draft)){profile=active.Profile;exclusions=string.Join("; ",profile.ExcludedProcesses);presetIndex=-1;}
        managesStart=active.ManagesStart||!ScopedActiveState.Exists();acceptedProfile=active.Profile;engineEnabled=true;appliedWindowOpacity=HasExplorerTarget(active.Profile)?active.Profile.WindowGlass.Opacity:null;dirty=!EditorStartupState.SameStyle(profile,active.Profile);Status=reply.Message;
        try{ExistingAgentEditor.SaveDraft(active.Profile);}catch(Exception error){throw new IOException(this["EnableAllSaveFailed"]+" "+error.Message,error);}
    }
    private async Task PauseLiveCaptureAsync(){
        var applied=acceptedProfile;
        if(!engineEnabled||applied is null){Status=this["ScreenshotInactive"];return;}
        if(!applied.Material.Enabled){Status=this["CaptureAlreadySafe"];return;}
        var sent=applied with{Material=applied.Material with{Enabled=false}};
        var reply=await SendApply(sent,"material");
        var active=EditorStartupState.ReadActive(Path.Combine(ProfileStore.Root,EditorStartupState.ScopedActiveFile));
        if(active.Enabled!=reply.Enabled||active.Profile.Material.Enabled)
            throw new IOException(this["ApplyUnconfirmed"]);
        AcceptAgentStatus(reply);
        dirty=!EditorStartupState.SameStyle(profile,active.Profile);
        Status=HealthText("Живой режим выключен.",
            "Live mode is off.");
    }
}
