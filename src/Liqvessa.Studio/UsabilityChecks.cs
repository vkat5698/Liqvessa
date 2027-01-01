using System.Diagnostics;
using System.IO.Pipes;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Windows.Input;
using Liqvessa.Core;
using Liqvessa.Runtime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Liqvessa.Studio;

internal static class UsabilityChecks
{
    private sealed record Result(string Id,string Name,bool Pass,string Evidence,string? Error,long DurationMs);
    private static readonly ThemeProfile Seed=new(){Language="ru",Scope="userWindows",WindowRadius=40,WindowGlass=new(){Enabled=false,TintColor="#123ABC",Opacity=22},Material=new(){Enabled=false},Shell=new(){Enabled=false}};
    private static object Property(StudioViewModel vm,string name)=>typeof(StudioViewModel).GetProperty(name)?.GetValue(vm)??throw new InvalidOperationException("Missing UI property: "+name);
    private static string Text(StudioViewModel vm,string name)=>(string)Property(vm,name);
    private static ICommand Command(StudioViewModel vm,string name)=>(ICommand)Property(vm,name);
    private static Task Safe(StudioViewModel vm)=>(Task)(typeof(StudioViewModel).GetMethod("EnterSafeModeAsync")?.Invoke(vm,null)??throw new InvalidOperationException("Missing safe-mode action"));
    private static void Need(bool value,string message){if(!value)throw new InvalidOperationException(message);}
    private static async Task Idle(StudioViewModel vm){var clock=Stopwatch.StartNew();while(vm.IsBusy&&clock.ElapsedMilliseconds<8000)await Task.Delay(10);Need(!vm.IsBusy,"Command gate did not settle");await Task.Delay(30);}
    private static AgentReply Reply(bool enabled=false,bool ok=true,bool? live=null,bool retry=false,bool remote=false,bool software=false,bool previous=false,bool? requestedEnabled=null,bool componentErrors=false)
    {
        if(live is null)return new(ok,"fixture",Enabled:enabled,TrayReady:true);
        return JsonSerializer.Deserialize<AgentReply>(JsonSerializer.Serialize(new{ok,message="fixture",tracked=0,enabled,trayReady=true,diagnostics=new{
            requestedEnabled=requestedEnabled??(enabled||retry),startupRetryPending=retry,requestedLive=true,effectiveLive=live.Value,remoteDesktop=remote,remoteSoftware=software,
            localConfirmed=false,recoveryPending=false,hasPreviousProfile=previous,version="test",uptimeMs=123L,componentErrors}},AgentClient.WireJson),AgentClient.WireJson)!;
    }
    private static async Task<AgentRequest> Exchange(StudioViewModel vm,Func<Task> action,AgentReply reply,Action? beforeReply=null,string? raw=null,Task? waitBeforeReply=null)
    {
        using var server=new NamedPipeServerStream(AgentClient.PipeName,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
        using var timeout=new CancellationTokenSource(8000);
        var served=Task.Run(async()=>{
            await server.WaitForConnectionAsync(timeout.Token);
            using var reader=new StreamReader(server,Encoding.UTF8,false,1024,true);
            var request=JsonSerializer.Deserialize<AgentRequest>((await reader.ReadLineAsync(timeout.Token))!,AgentClient.WireJson)!;
            beforeReply?.Invoke();
            if(waitBeforeReply is not null)await waitBeforeReply.WaitAsync(timeout.Token);
            using var writer=new StreamWriter(server,new UTF8Encoding(false),1024,true){AutoFlush=true};
            await writer.WriteLineAsync(raw??JsonSerializer.Serialize(reply,AgentClient.WireJson));return request;
        });
        try{var run=action();var request=await served;await run;await Idle(vm);return request;}
        finally{timeout.Cancel();if(!served.IsCompleted)server.Dispose();try{await served;}catch(Exception error)when(error is IOException or OperationCanceledException or ObjectDisposedException){}}
    }
    internal static async Task Run(StudioViewModel original,string output,FrameworkElement root)
    {
        if(!DeepUiScenarios.Allowed())throw new InvalidOperationException("Isolated data and disabled shell are required.");
        string suite=ProfileStore.Root;Directory.CreateDirectory(suite);
        using var owner=new FileStream(Path.Combine(suite,"usability.owner"),FileMode.CreateNew,FileAccess.Write,FileShare.None);
        var results=new List<Result>();
        async Task Case(string name,Func<StudioViewModel,Task<string>> test){
            string id="UX"+(results.Count+1).ToString("000");string path=Path.Combine(suite,id);Directory.CreateDirectory(path);
            Environment.SetEnvironmentVariable("AURELIS_DATA_DIR",path);ProfileStore.Write(Path.Combine(path,"profile.json"),Seed);
            var vm=new StudioViewModel(_=>Task.FromResult<string?>(null));root.DataContext=vm;root.UpdateLayout();
            bool pass=false;string evidence="";string? error=null;var watch=Stopwatch.StartNew();
            try{evidence=await test(vm);pass=true;}catch(Exception ex){error=ex.ToString();}
            finally{vm.StopPreview();LocalCaptureSession.End();root.DataContext=original;Environment.SetEnvironmentVariable("AURELIS_DATA_DIR",suite);}
            results.Add(new(id,name,pass,evidence,error,watch.ElapsedMilliseconds));
            File.WriteAllText(output,JsonSerializer.Serialize(new{ok=results.All(r=>r.Pass),scenarios=results},ProfileStore.Json));
        }
        await Case("Initial health does not invent an active Agent",vm=>{Need(Text(vm,"AgentHealthTitle").Contains("провер",StringComparison.OrdinalIgnoreCase),"Initial health must be unconfirmed");return Task.FromResult("Unobserved status is explicitly unconfirmed");});
        await Case("Legacy disabled Agent has explicit disabled title",async vm=>{await Exchange(vm,vm.RefreshAgentAsync,Reply());Need(Text(vm,"AgentHealthTitle").Contains("выключ",StringComparison.OrdinalIgnoreCase),"Disabled state was hidden");return "Real pipe reply Enabled=false is shown independently of startup";});
        await Case("Optical status comes from actual diagnostics",async vm=>{await Exchange(vm,vm.RefreshAgentAsync,Reply(true,live:true));Need(Text(vm,"MaterialHealthSummary").Contains("прелом",StringComparison.OrdinalIgnoreCase),"Actual optical mode not shown");return "EffectiveLive=true, not draft settings, drives mode label";});
        await Case("Remote-software restriction is explained",async vm=>{await Exchange(vm,vm.RefreshAgentAsync,Reply(true,live:false,software:true));Need(Text(vm,"CaptureHealthSummary").Contains("подтверж",StringComparison.OrdinalIgnoreCase),"Missing local-confirmation explanation");return "Running remote software plus unconfirmed lease has a visible reason";});
        await Case("Actual remote session remains distinct",async vm=>{await Exchange(vm,vm.RefreshAgentAsync,Reply(true,live:false,remote:true));Need(Text(vm,"CaptureHealthSummary").Contains("сеанс",StringComparison.OrdinalIgnoreCase),"Remote session not distinguished");return "RDP reason is not inferred solely from AnyDesk presence";});
        await Case("Startup retry has its own state",async vm=>{await Exchange(vm,vm.RefreshAgentAsync,Reply(false,false,false,true));Need(Text(vm,"AgentHealthTitle").Contains("повтор",StringComparison.OrdinalIgnoreCase),"Retry was reported as generic disabled");return "Requested enable and pending retry remain distinct from saved off";});
        await Case("Legacy active reply leaves material unknown",async vm=>{await Exchange(vm,vm.RefreshAgentAsync,Reply(true));Need(Text(vm,"MaterialHealthSummary").Contains("неизвест",StringComparison.OrdinalIgnoreCase),"Legacy missing diagnostics became guessed optics");return "Old-wire compatibility does not invent effective material";});
        await Case("Unavailable Agent refresh does not launch a daemon",async vm=>{await vm.RefreshAgentAsync();Need(Text(vm,"AgentHealthTitle").Contains("недоступ",StringComparison.OrdinalIgnoreCase)&&!AgentClient.IsRunning,"Status refresh launched an Agent or hid failure");return "Bounded start:false refresh; no owner created";});
        await Case("Common template is draft-only and preserves activation",async vm=>{
            string path=Path.Combine(ProfileStore.Root,"profile.json"),before=File.ReadAllText(path);
            Command(vm,"SyncStyleCommand").Execute(null);await Idle(vm);
            Need(!vm.HasOperationError&&File.ReadAllText(path)==before&&!File.Exists(Path.Combine(ProfileStore.Root,"active.json")),"Template wrote a profile or applied effects");
            vm.NavigateCommand.Execute("start");Need(vm.ShellTint=="#123ABC"&&Math.Abs(vm.ShellTransparency-78)<0.1&&Math.Abs(vm.ShellRadius-40)<0.1,"Template did not copy Explorer style");
            Need(!AgentClient.IsRunning,"Template started Agent");return "Color/opacity/radius copied in draft; no persistence/activation/Agent";
        });
        await Case("Failed safe recovery is never called safe",async vm=>{string path=Path.Combine(ProfileStore.Root,"profile.json"),before=File.ReadAllText(path);var request=await Exchange(vm,()=>Safe(vm),Reply(true,false));Need(request.Command=="restore"&&vm.HasOperationError&&File.ReadAllText(path)==before,"Failed safe restore lost state");return "Restore rejection preserves saved draft and displays failure";});
        await Case("Successful safe recovery explicitly restores effects",async vm=>{var request=await Exchange(vm,()=>Safe(vm),Reply(false));Need(request.Command=="restore"&&!vm.HasOperationError&&!ProfileStore.Read(Path.Combine(ProfileStore.Root,"profile.json")).WindowGlass.Enabled,"Safe restore not acknowledged");return "One restore request, confirmed disabled state, no local capture consent";});
        await Case("Rejected previous profile preserves current draft",async vm=>{string path=Path.Combine(ProfileStore.Root,"profile.json"),before=File.ReadAllText(path);var request=await Exchange(vm,()=>{Command(vm,"RestorePreviousCommand").Execute(null);return Task.CompletedTask;},Reply(false,false));Need(request.Command=="restore-previous"&&vm.HasOperationError&&File.ReadAllText(path)==before,"Previous-profile rejection changed draft");return "Explicit recovery rejection does not replace editor";});
        await Case("Acknowledged previous profile reconciles editor",async vm=>{
            var previous=Seed with{Name="previous",WindowGlass=Seed.WindowGlass with{Enabled=true,TintColor="#ABC123"}};
            var request=await Exchange(vm,()=>{Command(vm,"RestorePreviousCommand").Execute(null);return Task.CompletedTask;},Reply(true,live:false),()=>ProfileStore.AtomicWrite(Path.Combine(ProfileStore.Root,"active.json"),JsonSerializer.Serialize(new ActiveState(true,previous),ProfileStore.Json)));
            Need(request.Command=="restore-previous"&&!vm.HasOperationError&&vm.ExplorerTint=="#ABC123","Acknowledged predecessor not loaded");return "Only confirmed canonical predecessor is adopted and saved";
        });
        await Case("Visible health card is bilingual and binds actions",vm=>{
            Need(root.FindName("RuntimeStatusCard") is Border&&root.FindName("SafeModeButton") is Button&&root.FindName("SyncStyleButton") is Button,"Visible actions absent");
            string russian=Text(vm,"HealthCardTitle");vm.LanguageCommand.Execute(null);Need(Text(vm,"HealthCardTitle")!=russian,"Health title did not change language");return Task.FromResult("Actual WinUI named controls exist; RU/EN getter follows language");
        });
        await Case("Safe forwarding reaches only the isolated Studio pipe",async vm=>{
            using var cancel=new CancellationTokenSource(5000);var received=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var listener=StudioControl.ListenAsync(value=>received.TrySetResult(value),cancel.Token);
            try{Need(await StudioControl.SendAsync("safe",1000),"Safe forwarding failed");Need(await received.Task.WaitAsync(TimeSpan.FromSeconds(3))=="safe","Wrong routed command");}
            finally{cancel.Cancel();await listener;}
            return "Safe command traverses real owned settings pipe; no real user window";
        });
        await Case("Malformed status cannot escape the periodic refresh",async vm=>{
            await Exchange(vm,vm.RefreshAgentAsync,Reply(),raw:"{\"ok\":true,\"message\":\"invalid fixture\",\"unexpected\":true}");
            Need(Text(vm,"AgentHealthTitle").Contains("недоступ",StringComparison.OrdinalIgnoreCase),"Malformed reply retained a healthy status");
            return "Protocol failure is handled by refresh and clears stale health confirmation";
        });
        await Case("Capture compatibility changes canonical material without applying unrelated draft",async vm=>{
            var applied=Seed with{WindowGlass=Seed.WindowGlass with{Enabled=true},Material=Seed.Material with{Enabled=true,AllowCaptureExclusion=true}};
            ProfileStore.Write(Path.Combine(ProfileStore.Root,"profile.json"),applied);
            ProfileStore.AtomicWrite(Path.Combine(ProfileStore.Root,"active.json"),JsonSerializer.Serialize(new ActiveState(true,applied),ProfileStore.Json));
            await Exchange(vm,vm.RefreshAgentAsync,Reply(true));
            vm.ExplorerTint="#DEAD00";vm.LiveMaterial=false;
            var request=await Exchange(vm,()=>{vm.ScreenshotCommand.Execute(null);return Task.CompletedTask;},Reply(true));
            var sent=request.Profile??throw new InvalidOperationException("Capture pause request omitted its profile");
            Need(request.Command=="apply"&&!sent.Material.Enabled&&sent.WindowGlass.SystemBlur,"Canonical capture disable was not sent");
            Need(sent.WindowGlass.TintColor==applied.WindowGlass.TintColor&&vm.ExplorerTint=="#DEAD00","Unrelated draft was applied or lost");
            var saved=ProfileStore.Read(Path.Combine(ProfileStore.Root,"profile.json"));
            Need(!saved.Material.Enabled&&saved.WindowGlass.TintColor==applied.WindowGlass.TintColor,"Capture choice persisted unrelated draft edits");
            return "Applied snapshot paused safely; unsaved tint stays draft; saved capture choice is explicit";
        });
        await Case("Explicit failed health query clears all prior application confirmations",async vm=>{
            var applied=Seed with{WindowGlass=Seed.WindowGlass with{Enabled=true}};
            ProfileStore.AtomicWrite(Path.Combine(ProfileStore.Root,"active.json"),JsonSerializer.Serialize(new ActiveState(true,applied),ProfileStore.Json));
            await Exchange(vm,vm.RefreshAgentAsync,Reply(true));string master=vm.EnableAllStatus,opacity=vm.ExplorerValue;
            Command(vm,"RefreshHealthCommand").Execute(null);await Idle(vm);
            Need(Text(vm,"AgentHealthTitle").Contains("недоступ",StringComparison.OrdinalIgnoreCase)&&vm.EnableAllStatus!=master&&vm.ExplorerValue!=opacity,"Explicit failure retained stale applied state");
            Need(EditorStartupState.ReadActive(Path.Combine(ProfileStore.Root,"active.json")).Enabled,"Query failure persisted disabled styling");
            return "No Agent start or disabled persistence; both master and opacity confirmations invalidated";
        });
        await Case("Previous recovery preserves edits made while waiting for IPC",async vm=>{
            var previous=Seed with{Name="previous",WindowGlass=Seed.WindowGlass with{Enabled=true,TintColor="#ABC123"}};
            var seen=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var exchange=Exchange(vm,()=>{Command(vm,"RestorePreviousCommand").Execute(null);return Task.CompletedTask;},Reply(true),()=>{ProfileStore.AtomicWrite(Path.Combine(ProfileStore.Root,"active.json"),JsonSerializer.Serialize(new ActiveState(true,previous),ProfileStore.Json));seen.SetResult();},waitBeforeReply:release.Task);
            try{await seen.Task.WaitAsync(TimeSpan.FromSeconds(4));vm.ExplorerTint="#DCBA00";}finally{release.TrySetResult();}
            await exchange;Need(vm.ExplorerTint=="#DCBA00"&&ProfileStore.Read(Path.Combine(ProfileStore.Root,"profile.json")).WindowGlass.TintColor=="#ABC123","Recovery discarded or persisted a newer draft");
            return "Recovered canonical snapshot saved; newer tint remains pending in editor";
        });
        await Case("Unreachable settings pipe makes safe forwarding visibly fail",async vm=>{
            var type=typeof(StudioViewModel).Assembly.GetType("Liqvessa.Studio.SafeLaunchRouting")??throw new InvalidOperationException("Missing safe-delivery failure handling");
            var method=type.GetMethod("ForwardAsync",BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic)!;
            bool notified=false;Func<Task<bool>> send=()=>StudioControl.SendAsync("safe",50);Action failure=()=>notified=true;
            bool delivered=await (Task<bool>)method.Invoke(null,new object[]{send,failure})!;
            Need(!delivered&&notified,"Safe-delivery failure was silently treated as success");
            return "Actual absent isolated pipe returns failure and invokes the visible-failure hook";
        });
        await Case("Runtime-disabled status does not invent saved-disabled intent",async vm=>{
            await Exchange(vm,vm.RefreshAgentAsync,Reply());Need(Text(vm,"AgentHealthDetail").Contains("неизвест",StringComparison.OrdinalIgnoreCase),"Legacy missing intent was invented");
            await Exchange(vm,vm.RefreshAgentAsync,Reply(false,live:false));Need(Text(vm,"AgentHealthDetail").Contains("сохран",StringComparison.OrdinalIgnoreCase),"Confirmed disabled intent was hidden");
            await Exchange(vm,vm.RefreshAgentAsync,Reply(false,live:false,requestedEnabled:true));Need(Text(vm,"AgentHealthDetail").Contains("включ",StringComparison.OrdinalIgnoreCase)&&!Text(vm,"AgentHealthDetail").Contains("выключенное оформление сохраняется",StringComparison.OrdinalIgnoreCase),"Saved-enabled safe residency became a disabled-at-login promise");
            return "Legacy unknown, saved-disabled and saved-enabled/currently-disabled states stay distinct";
        });
        await Case("Known native failures are visible despite a successful command acknowledgement",async vm=>{
            await Exchange(vm,vm.RefreshAgentAsync,Reply(true,live:false,componentErrors:true));
            Need(Text(vm,"AgentHealthTitle").Contains("огранич",StringComparison.OrdinalIgnoreCase)&&Text(vm,"AgentHealthDetail").Contains("ошиб",StringComparison.OrdinalIgnoreCase),"Known component failure appeared fully healthy");
            return "Command acceptance is distinguished from known partial/native failure";
        });
        await Case("Legacy status button clears stale confirmation on protocol failure",async vm=>{
            var applied=Seed with{WindowGlass=Seed.WindowGlass with{Enabled=true}};
            ProfileStore.AtomicWrite(Path.Combine(ProfileStore.Root,"active.json"),JsonSerializer.Serialize(new ActiveState(true,applied),ProfileStore.Json));
            await Exchange(vm,vm.RefreshAgentAsync,Reply(true));string master=vm.EnableAllStatus,opacity=vm.ExplorerValue;
            await Exchange(vm,()=>{vm.StatusCommand.Execute(null);return Task.CompletedTask;},Reply(),raw:"{broken");
            Need(Text(vm,"AgentHealthTitle").Contains("недоступ",StringComparison.OrdinalIgnoreCase)&&vm.EnableAllStatus!=master&&vm.ExplorerValue!=opacity,"Legacy status button kept stale confirmation");
            return "Both status buttons invalidate runtime confirmation after a failed reply; intent retained";
        });
        await Case("Local work is selected by default without enabling effects",vm=>{
            Need(vm.LocalWorkConfirmed,"Local-work checkbox is unchecked on a fresh local profile");
            Need(root.FindName("LocalWorkConfirmation") is CheckBox{IsChecked:true},"The actual checkbox does not show the selected default");
            Need(!vm.LiveMaterial&&!File.Exists(Path.Combine(ProfileStore.Root,"active.json")),"Default checkbox applied effects");
            return Task.FromResult("Default local-work selection is separate from effects and applied state");
        });
        await Case("Local-work opt-out survives a new settings model",vm=>{
            vm.LocalWorkConfirmed=false;LocalCaptureSession.End();
            var reopened=new StudioViewModel(_=>Task.FromResult<string?>(null));
            Need(!reopened.LocalWorkConfirmed,"Explicit opt-out was lost on reopening settings");
            Need(!reopened.LiveMaterial,"Reopening an opted-out profile enabled capture");
            return Task.FromResult("Unchecked preference survives recreation without touching saved style");
        });
        await Case("Selected local work survives closing its process lease",vm=>{
            vm.LocalWorkConfirmed=true;LocalCaptureSession.End();
            var reopened=new StudioViewModel(_=>Task.FromResult<string?>(null));
            Need(reopened.LocalWorkConfirmed&&LocalCaptureSession.IsConfirmed,"Closing the lease discarded the saved local-work choice");
            Need(!reopened.LiveMaterial,"Remembered local work unexpectedly enabled effects");
            return Task.FromResult("A new settings owner renews the lease from the remembered preference");
        });
        await Case("Safe restore preserves the remembered local-work choice",async vm=>{
            vm.LocalWorkConfirmed=false;vm.LocalWorkConfirmed=true;
            await Exchange(vm,()=>Safe(vm),Reply());
            Need(LocalWorkPreference.Enabled&&vm.LocalWorkConfirmed&&!vm.LiveMaterial,"Safe restore changed the saved local choice or left effects requested");
            return "Safe recovery disables effects without silently opting the user out of local work";
        });
        await Case("The actual checkbox toggles the remembered choice in both directions",async vm=>{
            vm.NavigateCommand.Execute("all");await Task.Delay(45);root.UpdateLayout();
            var box=(CheckBox)root.FindName("LocalWorkConfirmation");
            var peer=new Microsoft.UI.Xaml.Automation.Peers.CheckBoxAutomationPeer(box);
            var toggle=(Microsoft.UI.Xaml.Automation.Provider.IToggleProvider)peer.GetPattern(Microsoft.UI.Xaml.Automation.Peers.PatternInterface.Toggle);
            toggle.Toggle();await Task.Delay(45);
            Need(!vm.LocalWorkConfirmed&&!LocalWorkPreference.Enabled,"Checkbox interaction did not persist opt-out");
            toggle.Toggle();await Task.Delay(45);
            Need(vm.LocalWorkConfirmed&&LocalWorkPreference.Enabled,"Checkbox interaction did not persist selection");
            return "The owned WinUI control's Toggle provider updates the real two-way binding and saved preference";
        });
    }
}
