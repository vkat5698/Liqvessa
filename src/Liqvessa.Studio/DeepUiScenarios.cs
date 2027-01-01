using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Windows.Input;
using Liqvessa.Core;
using Liqvessa.Runtime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Liqvessa.Studio;

// Diagnostic-only suite. A real named pipe carries every controlled response; the
// owned Agent cases also run its real persistence code with native shell disabled.
internal static class DeepUiScenarios
{
    internal static bool Allowed()=>IsolatedProfile()&&!AgentClient.IsRunning;
    internal static bool IsolatedProfile()
    {
        if(Environment.GetEnvironmentVariable("AURELIS_SHELL_DISABLED")!="1" ||
            !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("AURELIS_STARTUP_TEST_TASK")))return false;
        var data=Environment.GetEnvironmentVariable("AURELIS_DATA_DIR");
        if(string.IsNullOrWhiteSpace(data)||!Path.IsPathFullyQualified(data))return false;
        string full=Path.TrimEndingDirectorySeparator(Path.GetFullPath(data));
        string actual=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"AurelisStudio");
        if(full.Equals(actual,StringComparison.OrdinalIgnoreCase)||Within(full,actual)||Within(actual,full))return false;
        for(var dir=new DirectoryInfo(full);dir is not null;dir=dir.Parent)
            if(dir.Exists&&(dir.Attributes&FileAttributes.ReparsePoint)!=0)return false;
        return true;
    }
    private static bool Within(string value,string root)=>value.StartsWith(Path.TrimEndingDirectorySeparator(root)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);
    internal static void WriteDenied(string output)=>File.WriteAllText(output,JsonSerializer.Serialize(new{suite="UI",ok=false,scenarios=Array.Empty<object>(),error="Deep UI diagnostics require disabled shell effects, a separate absolute data directory and no startup task override."},ProfileStore.Json));
    private sealed record Result(string Id,string Area,string Name,string Kind,bool Pass,string Evidence,string? Error,long DurationMs,string Steps,string Expectation);
    private sealed record Scenario(string Id,string Area,string Name,string Steps,string Expectation,Func<Fixture,Task> Body);
    private static readonly ThemeProfile Baseline=new(){Name="Deep UI fixture",Language="en",Scope="userWindows",WindowRadius=null,
        Material=new(){Enabled=false,AllowCaptureExclusion=true,Mode="regular",Refraction=29,Blur=11},
        WindowGlass=new(){Enabled=true,Explorer=true,OtherWindows=true,SystemBlur=false,Opacity=51,TintColor="#135724"},
        Shell=new(){Enabled=true,Start=new(){Enabled=true,Color="#112233",Opacity=23,Radius=19},Taskbar=new(){Enabled=true,Color="#445566",Opacity=71,Radius=53}},
        ContextMenu=new(){Enabled=true,Color="#778899",Opacity=47,Radius=31}};

    internal static async Task Run(StudioViewModel original,string output,FrameworkElement root)
    {
        if(!Allowed()){WriteDenied(output);return;}
        string data=ProfileStore.Root;
        Directory.CreateDirectory(data);
        // A unique directory is mandatory: never adopt or clean someone else's fixture.
        using var owner=new FileStream(Path.Combine(data,"deep-ui-fixture.owner"),FileMode.CreateNew,FileAccess.Write,FileShare.None);
        var results=new List<Result>();
        string? policy=Environment.GetEnvironmentVariable("AURELIS_TEST_CAPTURE_POLICY");
        var catalog=Catalog();
        if(catalog.Count!=64||catalog.Select(c=>c.Id).Distinct().Count()!=64)throw new InvalidOperationException("UI catalog must contain exactly 64 unique cases.");
        foreach(var scenario in catalog)
        {
            var watch=Stopwatch.StartNew();
            var evidence=new List<string>();
            bool pass=false;string? error=null;
            Fixture? fixture=null;
            try
            {
                LocalCaptureSession.End();
                Environment.SetEnvironmentVariable("AURELIS_TEST_CAPTURE_POLICY",null);
                string path=Path.GetFullPath(Path.Combine(data,scenario.Id));
                if(!Within(path,data)||Directory.Exists(path))throw new IOException("Scenario requires a new owned fixture directory: "+path);
                Directory.CreateDirectory(path);
                Environment.SetEnvironmentVariable("AURELIS_DATA_DIR",path);
                fixture=new(root,evidence);
                await fixture.Open();
                await scenario.Body(fixture);
                pass=true;
            }
            catch(Exception ex){error=ex.ToString();evidence.Add("Failure: "+ex.Message);}
            finally
            {
                if(fixture is not null)try{await fixture.Cleanup();}catch(Exception ex){pass=false;error=(error??"")+" Cleanup: "+ex;evidence.Add("Cleanup failed: "+ex.Message);}
                LocalCaptureSession.End();
                Environment.SetEnvironmentVariable("AURELIS_DATA_DIR",data);
                Environment.SetEnvironmentVariable("AURELIS_TEST_CAPTURE_POLICY",policy);
                root.DataContext=original;
                results.Add(new(scenario.Id,scenario.Area,scenario.Name,"isolated-ui-ipc",pass,string.Join("\n",evidence),error,watch.ElapsedMilliseconds,scenario.Steps,scenario.Expectation));
                File.WriteAllText(output,JsonSerializer.Serialize(new{suite="UI",ok=results.Count==64&&results.All(r=>r.Pass),scenarios=results,
                    limits=new[]{"Owned WinUI tree and isolated IPC only; no real Explorer, Start, taskbar or foreign-window rendering is certified.","Capture confirmation is simulated only within disposable diagnostic profiles; no confirmation is granted to the user's Studio.","No reboot, logon task, service, physical mixed-DPI displays or file-picker dialogs are exercised."}},ProfileStore.Json));
            }
        }
    }

    private sealed class Pipe : IDisposable
    {
        private readonly NamedPipeServerStream server=new(AgentClient.PipeName,PipeDirection.InOut,NamedPipeServerStream.MaxAllowedServerInstances,PipeTransmissionMode.Byte,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
        public async Task<AgentRequest> Receive()
        {
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(6));
            await server.WaitForConnectionAsync(timeout.Token);
            using var reader=new StreamReader(server,Encoding.UTF8,false,1024,true);
            return JsonSerializer.Deserialize<AgentRequest>((await reader.ReadLineAsync(timeout.Token))!,AgentClient.WireJson)??throw new IOException("Missing request");
        }
        public async Task Reply(AgentReply reply)
        {
            using var writer=new StreamWriter(server,new UTF8Encoding(false),1024,true){AutoFlush=true};
            await writer.WriteLineAsync(JsonSerializer.Serialize(reply,AgentClient.WireJson));
        }
        public async Task Raw(string value)
        {
            using var writer=new StreamWriter(server,new UTF8Encoding(false),1024,true){AutoFlush=true};await writer.WriteLineAsync(value);
        }
        public void Dispose()=>server.Dispose();
    }
    private sealed class Fixture(FrameworkElement root,List<string> evidence)
    {
        public StudioViewModel Vm=null!;
        public string? Pick;
        public TaskCompletionSource<string?>? PendingPicker;
        private readonly List<StudioViewModel> vms=[];
        private Process? agent;
        public string Saved=>Path.Combine(ProfileStore.Root,"profile.json");
        public string ActivePath=>Path.Combine(ProfileStore.Root,"active.json");
        public void Note(string text)=>evidence.Add(text);
        public void Check(bool state,string text){Note((state?"PASS ":"FAIL ")+text);if(!state)throw new InvalidOperationException(text);}
        public async Task Open(ThemeProfile? seed=null)
        {
            ProfileStore.Write(Saved,seed??Baseline);LocalWorkPreference.Set(false);
            await Reopen();
        }
        public async Task Reopen()
        {
            Vm=new(_=>PendingPicker?.Task??Task.FromResult(Pick));vms.Add(Vm);root.DataContext=Vm;await Tick();
            Note("Opened editor: "+Vm.ProfileName+"; data="+ProfileStore.Root);
        }
        public async Task Tick(){await Task.Delay(45);root.UpdateLayout();}
        public async Task Idle(){var until=DateTime.UtcNow.AddSeconds(12);while(Vm.IsBusy&&DateTime.UtcNow<until)await Task.Delay(10);if(Vm.IsBusy)throw new TimeoutException("Studio command still busy");await Tick();}
        public async Task Command(ICommand command){command.Execute(null);await Idle();}
        public async Task Nav(string target){Vm.NavigateCommand.Execute(target);await Tick();Note("Navigate "+target+" => "+Vm.PageTitle);}
        public ThemeProfile Read()=>ProfileStore.Read(Saved);
        public ActiveState Active()=>EditorStartupState.ReadActive(ActivePath);
        public void Canonical(ThemeProfile value,bool enabled=true)=>ProfileStore.AtomicWrite(ActivePath,JsonSerializer.Serialize(new ActiveState(enabled,value),ProfileStore.Json));
        public void Pending()=>Check(Vm.EditState.Contains("pending",StringComparison.OrdinalIgnoreCase),"Unsent edits remain pending: "+Vm.EditState);
        public void Error()=>Check(Vm.HasOperationError,"Action error: "+Vm.OperationError);
        public async Task<AgentRequest> Exchange(ICommand command,AgentReply? reply=null,Action<AgentRequest>? during=null,string? raw=null)
        {
            using var pipe=new Pipe();var receiving=pipe.Receive();command.Execute(null);var sent=await receiving;
            Note("IPC request "+JsonSerializer.Serialize(sent,AgentClient.WireJson));during?.Invoke(sent);
            var response=reply??new AgentReply(true,"Fixture accepted",Enabled:true);
            if(raw is null){if(response.Ok&&response.Enabled&&sent.Profile is not null)Canonical(sent.Profile);await pipe.Reply(response);Note("IPC reply "+JsonSerializer.Serialize(response,AgentClient.WireJson));}
            else {await pipe.Raw(raw);Note("IPC malformed/lost reply: "+raw);}
            await Idle();return sent;
        }
        public async Task StartAgent()
        {
            if(agent is not null)return;
            var start=new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,"Liqvessa.Agent.exe"),"--serve"){UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden};
            agent=Process.Start(start)??throw new IOException("Cannot start owned Agent");
            var until=DateTime.UtcNow.AddSeconds(8);
            while(true){try{var reply=await AgentClient.Send(new("status"),false,200);Check(reply.Ok,"Owned isolated Agent ready; PID="+agent.Id);break;}catch(TimeoutException)when(DateTime.UtcNow<until){await Task.Delay(25);}}
        }
        public async Task Real(ICommand command){await StartAgent();await Command(command);Check(!Vm.HasOperationError,"Real Agent action: "+Vm.Status);Note("Agent active.json="+File.ReadAllText(ActivePath));}
        public IEnumerable<DependencyObject> Tree(DependencyObject? node=null)
        {
            node??=root;yield return node;
            int count=VisualTreeHelper.GetChildrenCount(node);for(int i=0;i<count;i++)foreach(var child in Tree(VisualTreeHelper.GetChild(node,i)))yield return child;
        }
        public T Control<T>(Func<T,bool> match)where T:DependencyObject=>Tree().OfType<T>().FirstOrDefault(match)??throw new InvalidOperationException("Bound control not found: "+typeof(T).Name);
        private static bool Shown(DependencyObject control){for(DependencyObject? node=control;node is not null;node=VisualTreeHelper.GetParent(node))if(node is UIElement element&&element.Visibility==Visibility.Collapsed)return false;return true;}
        public T Header<T>(string text)where T:Control=>Control<T>(control=>Shown(control)&&(control switch{Slider s=>Equals(s.Header,text),TextBox t=>Equals(t.Header,text),ToggleSwitch t=>Equals(t.Header,text),ComboBox box=>Equals(box.Header,text),_=>false}));
        public T Named<T>(string name)where T:class=>root.FindName(name)as T??throw new InvalidOperationException("Named control absent: "+name);
        public void Click(Button button){var peer=new ButtonAutomationPeer(button);((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();}
        public async Task Slider(string header,double value){var slider=Header<Slider>(header);slider.Value=value;await Tick();Note("Bound slider "+header+" -> "+slider.Value);}
        public async Task Text(string header,string value){Header<TextBox>(header).Text=value;await Tick();Note("Bound textbox "+header+" -> "+value);}
        public async Task NoIpc(Action action)
        {
            using var pipe=new NamedPipeServerStream(AgentClient.PipeName,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
            using var timeout=new CancellationTokenSource(650);var connection=pipe.WaitForConnectionAsync(timeout.Token);action();
            try{await connection;Check(false,"Unexpected IPC connection");}catch(OperationCanceledException){Note("No IPC connection during 650 ms observation");}
            await Idle();
        }
        public async Task Cleanup()
        {
            // Settle awaited commands before changing the process-wide data
            // directory, including a picker cancelled by an earlier failure.
            PendingPicker?.TrySetResult(null);
            foreach(var vm in vms)vm.StopPreview();
            static IEnumerable<ICommand> Commands(StudioViewModel vm)=>new[]{vm.ApplyCommand,vm.ApplyAllCommand,vm.ApplyShellCommand,vm.DisableShellCommand,vm.ApplyWindowGlassCommand,vm.RestoreCommand,vm.SaveCommand,vm.ImportCommand,vm.ExportCommand,vm.ScreenshotCommand};
            var until=DateTime.UtcNow.AddSeconds(55);
            bool ActiveCommands()=>vms.Any(vm=>vm.IsBusy||Commands(vm).Any(command=>!command.CanExecute(null)));
            while(ActiveCommands()&&DateTime.UtcNow<until)await Task.Delay(25);
            if(ActiveCommands())throw new TimeoutException("Fixture commands did not settle before profile isolation ended.");
            LocalCaptureSession.End();
            if(agent is not null){try{if(!agent.HasExited){await AgentClient.Send(new("stop"),false,1000);await agent.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(6));}}finally{if(!agent.HasExited)agent.Kill();agent.Dispose();}}
            Note("Cleanup verified: editor commands idle; preview cancelled; diagnostic lease ended; owned Agent stopped.");
        }
    }

    private static List<Scenario> Catalog()
    {
        var cases=new List<Scenario>();
        void Add(string area,string name,string steps,string expected,Func<Fixture,Task> body)=>cases.Add(new($"UI{cases.Count+1:000}",area,name,steps,expected,body));
        Add("master","Enable all compatible through owned Agent","Disable section drafts; click master with no session permission.","Agent canonical profile enables all surfaces and compatible blur; editor saved only after confirmation.",async f=>{
            f.Vm.ExplorerGlass=false;f.Vm.OtherWindowGlass=false;await f.Nav("all");await f.Real(f.Vm.ApplyAllCommand);var p=f.Active().Profile;
            f.Check(p.Scope=="userWindows"&&p.WindowGlass is{Enabled:true,Explorer:true,OtherWindows:true,SystemBlur:true}&&p.ShellTarget(true).Enabled&&p.ShellTarget(false).Enabled&&p.ContextMenu.Enabled&&!p.Material.Enabled,"All targets enabled in Agent canonical state with compatible blur");f.Check(f.Read().WindowGlass==p.WindowGlass,"Accepted master snapshot saved");});
        Add("master","Enable all preserves independent style","Change each target tint/radius and exclusions then enable all.","All independent values survive canonical persistence.",async f=>{
            await f.Nav("start");f.Vm.ShellTint="#AA1100";f.Vm.ShellRadius=7;await f.Nav("taskbar");f.Vm.ShellTint="#00AA11";f.Vm.ShellRadius=42;f.Vm.Exclusions="fixture.exe";await f.Real(f.Vm.ApplyAllCommand);var p=f.Active().Profile;
            f.Check(p.ShellTarget(true)is{Color:"#AA1100",Radius:7,Opacity:23}&&p.ShellTarget(false)is{Color:"#00AA11",Radius:42,Opacity:71}&&p.ContextMenu is{Color:"#778899",Radius:31}&&p.Material is{Mode:"regular",Refraction:29,Blur:11}&&p.ExcludedProcesses.SequenceEqual(new[]{"fixture.exe"}),"Independent style and exclusions retained");});
        Add("master","Master respects live-off and explicit optical request","Grant an isolated local lease, apply with live off, then explicitly enable live and apply.","Permission alone leaves capture off; an explicit optical choice reaches IPC.",async f=>{
            f.Vm.LocalWorkConfirmed=true;f.Vm.LiveMaterial=false;await f.Exchange(f.Vm.ApplyAllCommand);
            f.Check(!f.Active().Profile.Material.Enabled&&f.Vm.EnableAllStatus.Contains("compatible",StringComparison.OrdinalIgnoreCase),"A local lease alone does not override live-off");
            f.Vm.LiveMaterial=true;await f.Exchange(f.Vm.ApplyAllCommand);f.Check(f.Active().Profile.Material.Enabled&&f.Vm.EnableAllStatus.Contains("optical",StringComparison.OrdinalIgnoreCase),"Explicit live-on with a diagnostic Studio lease permits optical request");});
        Add("master","Remote policy blocks optical master","Set isolated blocked-capture policy and attempt confirmation then master.","Master remains compatible and cannot confirm the lease.",async f=>{
            Environment.SetEnvironmentVariable("AURELIS_TEST_CAPTURE_POLICY","1");File.WriteAllText(Path.Combine(ProfileStore.Root,"capture-test-mode.txt"),"blocked");f.Vm.LocalWorkConfirmed=true;await f.Exchange(f.Vm.ApplyAllCommand);f.Check(!f.Vm.LocalWorkConfirmed&&!f.Active().Profile.Material.Enabled,"Blocked policy produces compatible master without local permission");});
        Add("master","Rejected master preserves editor save","Edit tint; reject apply at real pipe boundary.","Previous saved profile retained; visible error and pending draft.",async f=>{
            string before=File.ReadAllText(f.Saved);f.Vm.ExplorerTint="#CCAABB";await f.Exchange(f.Vm.ApplyAllCommand,new(false,"Injected master rejection"));f.Error();f.Pending();f.Check(File.ReadAllText(f.Saved)==before,"Rejected master did not save draft");});
        Add("master","OK disabled master is unconfirmed","Reply OK with Enabled=false.","No master success or accepted profile is claimed.",async f=>{
            await f.Exchange(f.Vm.ApplyAllCommand,new(true,"Disabled",Enabled:false));f.Error();f.Check(f.Vm.EnableAllStatus.Contains("unconfirmed",StringComparison.OrdinalIgnoreCase),"OK without Enabled cannot confirm master");});
        Add("master","Lost reply invalidates prior master confirmation","Accept master then return an empty response for second request.","Prior success cannot survive an unknown IPC result.",async f=>{
            await f.Exchange(f.Vm.ApplyAllCommand);await f.Exchange(f.Vm.ApplyAllCommand,raw:"");f.Error();f.Check(f.Vm.EnableAllStatus.Contains("unconfirmed",StringComparison.OrdinalIgnoreCase),"Empty reply clears previous master confirmation");});
        Add("master","Accepted master with editor-save failure","Lock editor JSON; acknowledge master.","Canonical Agent state retained with actionable save error.",async f=>{
            using(var locked=new FileStream(f.Saved,FileMode.Open,FileAccess.Read,FileShare.Read)){await f.Exchange(f.Vm.ApplyAllCommand);f.Error();f.Check(f.Active().Enabled,"Accepted canonical state survives editor save failure");}
            await f.Command(f.Vm.SaveCommand);f.Check(!f.Vm.HasOperationError,"Save retry succeeds after lock released");});
        Add("master","Edit while master awaits IPC","Change Explorer tint while request is outstanding; acknowledge snapshot.","New tint stays pending and older transmitted snapshot is saved.",async f=>{
            await f.Exchange(f.Vm.ApplyAllCommand,during:_=>f.Vm.ExplorerTint="#CCAABB");f.Pending();f.Check(f.Vm.ExplorerTint=="#CCAABB"&&f.Read().WindowGlass.TintColor=="#135724","Concurrent edit retained separately from sent master");});
        Add("concurrency","Queued section retains clicked target","Hold master response; queue Start apply then navigate taskbar.","Queued Start action affects Start only.",async f=>{
            using var first=new Pipe();using var second=new Pipe();var read=first.Receive();f.Vm.ApplyAllCommand.Execute(null);var all=await read;
            await f.Nav("start");f.Vm.ShellTint="#ABC123";f.Vm.ApplyShellCommand.Execute(null);await f.Nav("taskbar");var queued=second.Receive();f.Canonical(all.Profile!);await first.Reply(new(true,"Master accepted",Enabled:true));var sent=await queued;
            f.Canonical(sent.Profile!);await second.Reply(new(true,"Start accepted",Enabled:true));await f.Idle();f.Note("Queued IPC="+JsonSerializer.Serialize(sent,AgentClient.WireJson));f.Check(sent.Profile!.ShellTarget(true).Color=="#ABC123"&&sent.Profile.ShellTarget(false).Color=="#445566","Navigation during await does not retarget queued Start");});
        Add("sections","Windows apply excludes unrelated drafts","Edit taskbar and menu drafts; apply only Windows via owned Agent.","Only window edits enter canonical state.",async f=>{
            await f.StartAgent();await AgentClient.Send(new("apply",Baseline));await f.Nav("taskbar");f.Vm.ShellTint="#FF0000";await f.Nav("menus");f.Vm.ShellRadius=6;f.Vm.ExplorerTint="#224466";await f.Real(f.Vm.ApplyWindowGlassCommand);var p=f.Active().Profile;
            f.Check(p.WindowGlass.TintColor=="#224466"&&p.ShellTarget(false).Color=="#445566"&&p.ContextMenu.Radius==31,"Windows action leaves unrelated drafts inactive");f.Pending();});
        Add("sections","Start applies only its independent draft","Seed active profile; edit windows/taskbar then Start; apply Start.","Canonical Start updated; other target drafts remain pending.",async f=>{
            await f.StartAgent();await AgentClient.Send(new("apply",Baseline));f.Vm.ExplorerTint="#CCAA00";await f.Nav("taskbar");f.Vm.ShellTint="#00CCAA";await f.Nav("start");f.Vm.ShellTint="#AA00CC";await f.Real(f.Vm.ApplyShellCommand);var p=f.Active().Profile;f.Check(p.ShellTarget(true).Color=="#AA00CC"&&p.ShellTarget(false).Color=="#445566"&&p.WindowGlass.TintColor=="#135724","Start-only transaction preserves other active styles");f.Pending();});
        Add("sections","Taskbar applies only its independent draft","Seed active profile; edit Start and menu then apply taskbar.","Taskbar updated without activating unrelated draft changes.",async f=>{
            await f.StartAgent();await AgentClient.Send(new("apply",Baseline));await f.Nav("start");f.Vm.ShellTint="#AA00CC";await f.Nav("menus");f.Vm.ShellTint="#00CCAA";await f.Nav("taskbar");f.Vm.ShellTint="#CCAA00";await f.Real(f.Vm.ApplyShellCommand);var p=f.Active().Profile;f.Check(p.ShellTarget(false).Color=="#CCAA00"&&p.ShellTarget(true).Color=="#112233"&&p.ContextMenu.Color=="#778899","Taskbar-only transaction preserves Start and menus");});
        Add("sections","Menu applies independently of window radius","Seed active profile; edit window radius and menu tint; apply menu.","Menu updated while window clipping remains unchanged.",async f=>{
            await f.StartAgent();await AgentClient.Send(new("apply",Baseline));f.Vm.WindowsRadius=60;await f.Nav("menus");f.Vm.ShellTint="#AA7733";await f.Real(f.Vm.ApplyShellCommand);f.Check(f.Active().Profile.ContextMenu.Color=="#AA7733"&&f.Active().Profile.WindowRadius is null,"Menu apply excludes unsent window contour");f.Pending();});
        Add("sections","Disable Start preserves taskbar and menus","Activate baseline then disable Start.","Only canonical Start activation becomes false.",async f=>{
            await f.StartAgent();await AgentClient.Send(new("apply",Baseline));await f.Nav("start");await f.Real(f.Vm.DisableShellCommand);var p=f.Active().Profile;f.Check(!p.ShellTarget(true).Enabled&&p.ShellTarget(false).Enabled&&p.ContextMenu.Enabled&&p.WindowGlass.Enabled,"Disable Start is independent");});
        Add("sections","Disable taskbar preserves Start and windows","Activate baseline then disable taskbar.","Only canonical taskbar activation becomes false.",async f=>{
            await f.StartAgent();await AgentClient.Send(new("apply",Baseline));await f.Nav("taskbar");await f.Real(f.Vm.DisableShellCommand);var p=f.Active().Profile;f.Check(!p.ShellTarget(false).Enabled&&p.ShellTarget(true).Enabled&&p.WindowGlass.Enabled,"Disable taskbar is independent");});
        Add("sections","Disable menus preserves shell targets","Activate baseline then disable menus.","Only menu activation becomes false.",async f=>{
            await f.StartAgent();await AgentClient.Send(new("apply",Baseline));await f.Nav("menus");await f.Real(f.Vm.DisableShellCommand);var p=f.Active().Profile;f.Check(!p.ContextMenu.Enabled&&p.ShellTarget(true).Enabled&&p.ShellTarget(false).Enabled,"Disable menus is independent");});
        Add("concurrency","Queued disable retains menu target","Hold global apply; queue menu disable then navigate Start.","The menu clicked before await is disabled.",async f=>{
            f.Canonical(Baseline);using var first=new Pipe();using var second=new Pipe();var read=first.Receive();f.Vm.ApplyCommand.Execute(null);var all=await read;await f.Nav("menus");f.Vm.DisableShellCommand.Execute(null);await f.Nav("start");var queued=second.Receive();f.Canonical(all.Profile!);await first.Reply(new(true,"Applied",Enabled:true));var sent=await queued;f.Canonical(sent.Profile!);await second.Reply(new(true,"Disabled menus",Enabled:true));await f.Idle();f.Check(!sent.Profile!.ContextMenu.Enabled&&sent.Profile.ShellTarget(true).Enabled,"Queued disable uses original menu target");});
        Add("concurrency","Section edit during IPC remains pending","Apply Windows; while awaiting reply change tint and transparency.","UI keeps newer draft; accepted opacity reflects transmitted snapshot.",async f=>{
            await f.Exchange(f.Vm.ApplyWindowGlassCommand,during:_=>{f.Vm.ExplorerTint="#CCAABB";f.Vm.ExplorerTransparency=73;});f.Pending();f.Check(f.Vm.ExplorerTint=="#CCAABB"&&f.Vm.ExplorerValue.EndsWith("Applied: 49%",StringComparison.Ordinal),"Sent opacity and unsent editor opacity are distinct");});
        Add("errors","Rejected section rolls back editor persistence","Edit Start then reject section apply.","Previous editor JSON preserved and draft remains pending.",async f=>{
            string before=File.ReadAllText(f.Saved);await f.Nav("start");f.Vm.ShellTint="#FFAA00";await f.Exchange(f.Vm.ApplyShellCommand,new(false,"Section rejected"));f.Error();f.Pending();f.Check(File.ReadAllText(f.Saved)==before,"Rejected section does not replace saved editor profile");});
        Add("errors","OK disabled section cannot accept draft","Edit Windows; return OK Enabled=false.","Action error, pending draft and no applied opacity claim.",async f=>{
            f.Vm.ExplorerTint="#BBCCDD";await f.Exchange(f.Vm.ApplyWindowGlassCommand,new(true,"Not enabled",Enabled:false));f.Error();f.Pending();f.Check(!f.Vm.ExplorerValue.Contains("Applied:",StringComparison.Ordinal),"Disabled reply is not accepted styling");});
        Add("recovery","Failed restore retains saved intent","Confirm master then reject Restore.","Restore reports error without overwriting active editor flags.",async f=>{
            await f.Exchange(f.Vm.ApplyAllCommand);string before=File.ReadAllText(f.Saved);await f.Exchange(f.Vm.RestoreCommand,new(false,"Restore refused",Enabled:true));f.Error();f.Check(File.ReadAllText(f.Saved)==before&&f.Read().WindowGlass.Enabled,"Failed restore preserves editor target intent");});
        Add("recovery","Lost restore reply removes stale confirmation","Confirm master then lose restore reply.","Actual state becomes unconfirmed; requested intent remains saved.",async f=>{
            await f.Exchange(f.Vm.ApplyAllCommand);string before=File.ReadAllText(f.Saved);await f.Exchange(f.Vm.RestoreCommand,raw:"");f.Error();f.Check(f.Vm.EnableAllStatus.Contains("unconfirmed",StringComparison.OrdinalIgnoreCase)&&File.ReadAllText(f.Saved)==before,"Unknown restore result cannot retain earlier confirmed master");});
        Add("recovery","Successful restore clears all requested targets","Activate master through owned Agent then Restore.","Agent disabled; editor clears all surface flags and custom clipping.",async f=>{
            f.Vm.WindowsRadius=37;await f.Real(f.Vm.ApplyAllCommand);await f.Real(f.Vm.RestoreCommand);var p=f.Read();f.Check(!f.Active().Enabled&&!p.WindowGlass.Enabled&&!p.ShellTarget(true).Enabled&&!p.ShellTarget(false).Enabled&&!p.ContextMenu.Enabled&&!p.Material.Enabled&&p.WindowRadius is null,"Successful restore disables all target requests");});
        Add("concurrency","Late polling response cannot overwrite apply","Hold status response; accept newer Windows apply; deliver old disabled status.","Newly accepted action and opacity remain visible.",async f=>{
            using var status=new Pipe();var receiving=status.Receive();var poll=f.Vm.RefreshAgentAsync();await receiving;f.Vm.ExplorerTint="#11AACC";await f.Exchange(f.Vm.ApplyWindowGlassCommand);await status.Reply(new(true,"Stale disabled",Enabled:false));await poll;f.Check(f.Vm.Status=="Fixture accepted"&&f.Vm.ExplorerValue.EndsWith("Applied: 49%",StringComparison.Ordinal),"Stale status cannot overwrite newer accepted command");});
        Add("ipc","Disconnected agent removes applied indication","Accept Windows apply then poll after pipe disappears.","No applied opacity or connected master success is retained.",async f=>{
            await f.Exchange(f.Vm.ApplyWindowGlassCommand);await f.Vm.RefreshAgentAsync();f.Check(!f.Vm.ExplorerValue.Contains("Applied:",StringComparison.Ordinal)&&f.Vm.EnableAllStatus.Contains("unconfirmed",StringComparison.OrdinalIgnoreCase),"Disconnected pipe invalidates accepted indication");});
        Add("opacity","Debounced slider persists final value through Agent","Apply Windows through owned Agent; drag through three values quickly.","Final opacity only is persisted and shown as accepted.",async f=>{
            await f.Real(f.Vm.ApplyWindowGlassCommand);f.Vm.ExplorerTransparency=12;f.Vm.ExplorerTransparency=61;f.Vm.ExplorerTransparency=84;await Task.Delay(900);f.Check(f.Active().Profile.WindowGlass.Opacity==16&&f.Vm.ExplorerValue.EndsWith("Applied: 84%",StringComparison.Ordinal),"Final dragged opacity accepted through owned Agent");});
        Add("opacity","Rejected live opacity keeps previous accepted value","Confirm Windows; change opacity and reject window-opacity IPC.","Error visible; requested value pending; accepted value unchanged.",async f=>{
            await f.Exchange(f.Vm.ApplyWindowGlassCommand);using var pipe=new Pipe();var receiving=pipe.Receive();f.Vm.ExplorerTransparency=72;var sent=await receiving;f.Note("IPC="+JsonSerializer.Serialize(sent,AgentClient.WireJson));f.Check(sent.Command=="window-opacity"&&sent.Opacity==28,"Opacity action sends 28 percent density");await pipe.Reply(new(false,"Opacity refused",Enabled:true));await Task.Delay(100);f.Error();f.Pending();f.Check(f.Vm.ExplorerValue.EndsWith("Applied: 49%",StringComparison.Ordinal),"Failed slider leaves old accepted opacity");});
        Add("opacity","Preview scope slider never targets Explorer","Apply preview scope then drag Explorer slider.","No window-opacity IPC is emitted in preview scope.",async f=>{
            f.Vm.ScopeIndex=0;await f.Exchange(f.Vm.ApplyCommand);await f.NoIpc(()=>f.Vm.ExplorerTransparency=81);f.Check(!f.Vm.ExplorerValue.Contains("Applied:",StringComparison.Ordinal),"Preview-only scope has no Explorer applied claim");});
        Add("opacity","StopPreview cancels pending debounce","Confirm Windows; change opacity then immediately stop preview.","No delayed opacity command reaches pipe.",async f=>{
            await f.Exchange(f.Vm.ApplyWindowGlassCommand);await f.NoIpc(()=>{f.Vm.ExplorerTransparency=80;f.Vm.StopPreview();});f.Check(f.Active().Profile.WindowGlass.Opacity==51,"Cancelled debounce retains canonical opacity");});
        Add("editing","Save writes draft without applying","Edit tint and Save with a listening pipe.","JSON changes; no IPC; changes still pending application.",async f=>{
            f.Vm.ExplorerTint="#ABCDEF";await f.NoIpc(()=>f.Vm.SaveCommand.Execute(null));f.Check(f.Read().WindowGlass.TintColor=="#ABCDEF"&&!File.Exists(f.ActivePath),"Save writes editor only");f.Pending();});
        Add("import","Import valid profile remains draft","Import a real JSON using injected picker path then Save.","Imported values appear immediately and save correctly without IPC.",async f=>{
            f.Pick=Path.Combine(ProfileStore.Root,"import.json");ProfileStore.Write(f.Pick,Baseline with{Name="Imported fixture",WindowGlass=Baseline.WindowGlass with{TintColor="#FEDCBA"}});await f.NoIpc(()=>f.Vm.ImportCommand.Execute(null));f.Pending();f.Check(f.Vm.ProfileName=="Imported fixture"&&f.Vm.ExplorerTint=="#FEDCBA"&&f.Read().Name=="Deep UI fixture","Import populates editor without auto-saving or applying");await f.Command(f.Vm.SaveCommand);f.Check(f.Read().Name=="Imported fixture","Explicit save persists imported draft");});
        Add("import","Malformed import and saved-byte startup fallback","Edit tint; import malformed JSON and invalid UTF-8/UTF-16 bytes; repeat VM startup with each malformed saved profile.","Import preserves draft and reports decoding errors; subsequent startup returns safe defaults without rewriting bad bytes or granting capture consent.",async f=>{
            f.Vm.ExplorerTint="#AABBCC";f.Pick=Path.Combine(ProfileStore.Root,"invalid.json");File.WriteAllText(f.Pick,"{ broken");await f.Command(f.Vm.ImportCommand);f.Error();f.Check(f.Vm.ExplorerTint=="#AABBCC"&&f.Vm.ProfileName=="Deep UI fixture","Malformed import cannot replace current editor");
            var malformed=new[]{
                (Name:"UTF-8 invalid continuation",Bytes:Encoding.UTF8.GetBytes("{\"name\":\"").Concat(new byte[]{0xC3,0x28}).Concat(Encoding.UTF8.GetBytes("\"}")).ToArray()),
                (Name:"UTF-16 LE truncated code unit",Bytes:new byte[]{0xFF,0xFE,0x7B})
            };
            foreach(var variant in malformed){
                File.WriteAllBytes(f.Pick,variant.Bytes);
                string? decodingError=null;
                try{ProfileStore.Read(f.Pick);}catch(DecoderFallbackException error){decodingError=error.Message;f.Note("Integrated Core rejected "+variant.Name+" with "+error.GetType().FullName+": "+error.Message);}
                f.Check(decodingError is not null,"Strict integrated decoder is exercised: "+variant.Name);
                f.Vm.ExplorerTint="#AABBCC";string draftName=f.Vm.ProfileName;await f.Command(f.Vm.ImportCommand);f.Error();
                f.Check(f.Vm.ExplorerTint=="#AABBCC"&&f.Vm.ProfileName==draftName&&f.Vm.OperationError.Contains(decodingError!,StringComparison.Ordinal),"Malformed encoded import preserves draft and exposes decoder diagnostic: "+variant.Name);
                File.WriteAllBytes(f.Saved,variant.Bytes);
                await f.Reopen();
                f.Note("Next-startup StudioViewModel constructor returned without exception: "+variant.Name+"; status="+f.Vm.Status);
                f.Check(f.Vm.ProfileName=="Obsidian Gold"&&f.Vm.ExplorerTint=="#202331"&&f.Vm.Status.Contains(decodingError!,StringComparison.Ordinal),"Malformed saved bytes fall back to default editor with decoder diagnostic: "+variant.Name);
                f.Check(File.ReadAllBytes(f.Saved).SequenceEqual(variant.Bytes)&&!File.Exists(f.ActivePath)&&!f.Vm.LiveMaterial&&!f.Vm.LocalWorkConfirmed,"Startup preserves malformed original, creates no active state and grants no capture consent: "+variant.Name);
            }
        });
        Add("import","Cancelled picker retains unsaved edits","Open Import with null picker result after editing.","No profile, active file or draft is replaced.",async f=>{
            f.Vm.ExplorerTint="#ABCDEF";await f.Command(f.Vm.ImportCommand);f.Check(f.Vm.ExplorerTint=="#ABCDEF"&&!f.Vm.HasOperationError&&f.Read().WindowGlass.TintColor=="#135724","Cancelled import is nondestructive");f.Pending();});
        Add("export","Export serializes current unsaved draft","Edit excluded processes and tint; export to fixture JSON.","Export contains draft while saved profile remains unchanged.",async f=>{
            f.Pick=Path.Combine(ProfileStore.Root,"export.json");f.Vm.Exclusions="one.exe; two.exe";f.Vm.ExplorerTint="#A1B2C3";await f.NoIpc(()=>f.Vm.ExportCommand.Execute(null));var p=ProfileStore.Read(f.Pick);f.Check(p.WindowGlass.TintColor=="#A1B2C3"&&p.ExcludedProcesses.SequenceEqual(new[]{"one.exe","two.exe"})&&f.Read().WindowGlass.TintColor=="#135724","Export contains current draft independently of saved editor");});
        Add("export","Cancel export while awaiting picker","Hold picker Task; navigate away and cancel.","Busy resets, no file created, edits retained.",async f=>{
            f.PendingPicker=new(TaskCreationOptions.RunContinuationsAsynchronously);f.Vm.ExplorerTint="#123ABC";f.Vm.ExportCommand.Execute(null);f.Check(f.Vm.IsBusy,"Export awaits picker");await f.Nav("recovery");f.PendingPicker.SetResult(null);await f.Idle();f.Check(!f.Vm.HasOperationError&&f.Vm.ExplorerTint=="#123ABC"&&!File.Exists(f.ActivePath),"Cancelled asynchronous export retains editor");});
        Add("export","Export failure exposes error and retries","Lock output JSON then export; unlock and retry.","Existing output remains intact on failure; retry writes draft.",async f=>{
            f.Pick=Path.Combine(ProfileStore.Root,"export.json");ProfileStore.Write(f.Pick,Baseline);f.Vm.ExplorerTint="#123ABC";using(var locked=new FileStream(f.Pick,FileMode.Open,FileAccess.Read,FileShare.Read)){await f.Command(f.Vm.ExportCommand);f.Error();}f.Check(ProfileStore.Read(f.Pick).WindowGlass.TintColor=="#135724","Failed export preserves existing output");await f.Command(f.Vm.ExportCommand);f.Check(!f.Vm.HasOperationError&&ProfileStore.Read(f.Pick).WindowGlass.TintColor=="#123ABC","Export retry succeeds");});
        Add("save","Editor save failure retains old file and retries","Edit profile then Save under file lock; retry after release.","Old file survives; error clears on successful retry.",async f=>{
            f.Vm.ExplorerTint="#ABC123";using(var locked=new FileStream(f.Saved,FileMode.Open,FileAccess.Read,FileShare.Read)){await f.Command(f.Vm.SaveCommand);f.Error();}f.Check(f.Read().WindowGlass.TintColor=="#135724","Failed Save preserves editor file");await f.Command(f.Vm.SaveCommand);f.Check(!f.Vm.HasOperationError&&f.Read().WindowGlass.TintColor=="#ABC123","Save retry persists draft");});
        Add("editing","Profile name save does not alter active style","Accept styling; rename profile and Save.","Metadata persists without falsely adding pending Windows styling.",async f=>{
            f.Canonical(Baseline);await f.Exchange(f.Vm.ApplyWindowGlassCommand);f.Check(!f.Vm.EditState.Contains("pending",StringComparison.OrdinalIgnoreCase),"Baseline style accepted before metadata rename");f.Vm.ProfileName="Renamed fixture";await f.Command(f.Vm.SaveCommand);f.Check(f.Read().Name=="Renamed fixture"&&f.Active().Profile.Name=="Deep UI fixture"&&!f.Vm.EditState.Contains("pending",StringComparison.OrdinalIgnoreCase),"Metadata rename remains editor-only");});
        Add("language","Saved language survives editor reopening","Switch to Russian; Save; recreate VM.","Russian persisted and bound labels rendered after reopening.",async f=>{
            f.Vm.LanguageCommand.Execute(null);await f.Command(f.Vm.SaveCommand);await f.Reopen();await f.Nav("all");f.Check(f.Vm.Language=="ru"&&f.Named<Button>("EnableAllButton").Content?.ToString()=="Включить всё","Saved Russian language rendered on reopened master");});
        Add("preset","Preset retains independent activation and exclusions","Change menu radius/exclusions/material; choose Amethyst; Save.","Palette changes but per-target settings and safety opt-in survive.",async f=>{
            await f.Nav("menus");f.Vm.ShellRadius=57;f.Vm.Exclusions="fixture.exe";f.Vm.MaterialModeIndex=0;f.Vm.PresetIndex=2;await f.Command(f.Vm.SaveCommand);var p=f.Read();f.Check(p.WindowGlass is{Opacity:51,TintColor:"#29213B",Enabled:true}&&p.ContextMenu.Radius==57&&p.Material is{Mode:"clear",AllowCaptureExclusion:true}&&p.ExcludedProcesses.SequenceEqual(new[]{"fixture.exe"}),"Preset updates palette while retaining independent configuration");});
        Add("editing","Exclusion multiline edits round-trip","Edit exclusions with semicolons/newlines; Save; reopen.","Only executable tokens survive serialization and editor reload.",async f=>{
            await f.Text(f.Vm.Labels["Exclusions"],"one.exe; two.exe\r\n three.exe");await f.Command(f.Vm.SaveCommand);await f.Reopen();f.Check(f.Read().ExcludedProcesses.SequenceEqual(new[]{"one.exe","two.exe","three.exe"})&&f.Vm.Exclusions=="one.exe; two.exe; three.exe","Bound multiline exclusions round-trip");});
        Add("tree","Navigation buttons switch master and Windows cards","Invoke actual navigation buttons using automation peers.","Master card is exclusive to master; Windows returns with its controls.",async f=>{
            var master=f.Control<Button>(b=>Equals(b.CommandParameter,"all"));f.Click(master);await f.Tick();f.Check(f.Named<Border>("EnableAllCard").Visibility==Visibility.Visible&&f.Vm.WindowVisibility==Visibility.Collapsed,"Navigation button shows only master section");f.Click(f.Control<Button>(b=>Equals(b.CommandParameter,"windows")));await f.Tick();f.Check(f.Named<Border>("EnableAllCard").Visibility==Visibility.Collapsed&&f.Vm.WindowVisibility==Visibility.Visible,"Windows navigation hides master");});
        Add("tree","Recovery and demo pages keep shared draft","Edit tint; invoke Recovery then demonstration navigation.","Page-specific controls appear while the unsent draft survives.",async f=>{
            f.Vm.ExplorerTint="#FFCCAA";f.Click(f.Control<Button>(b=>Equals(b.CommandParameter,"recovery")));await f.Tick();f.Check(f.Vm.RecoveryVisibility==Visibility.Visible&&f.Vm.ShellVisibility==Visibility.Collapsed,"Recovery page is selected by bound navigation");f.Click(f.Control<Button>(b=>Equals(b.CommandParameter,"glass")));await f.Tick();f.Check(f.Vm.GlassVisibility==Visibility.Visible&&f.Vm.RecoveryVisibility==Visibility.Collapsed&&f.Vm.ExplorerTint=="#FFCCAA","Demonstration navigation preserves unsent style");});
        Add("language","Language action updates actual control tree","Switch English/Russian on master and shell pages with an error present.","Master button, shared checkbox and error title follow language without losing values.",async f=>{
            await f.Nav("all");f.Vm.ReportError("Fixture detail");f.Click(f.Control<Button>(b=>Equals(b.Content,"RU / EN")));await f.Tick();f.Check(f.Named<Button>("EnableAllButton").Content?.ToString()=="Включить всё"&&f.Named<InfoBar>("OperationErrorNotice").Title=="Не удалось завершить действие"&&f.Named<CheckBox>("LocalWorkConfirmation").Content?.ToString()==f.Vm.Labels["LocalWork"],"Russian rendered in real master and error controls");f.Vm.LanguageCommand.Execute(null);await f.Nav("start");f.Check(f.Header<TextBox>(f.Vm.SurfaceColorLabel).Text=="#112233"&&f.Named<InfoBar>("OperationErrorNotice").Title=="Action could not be completed","English shell and error labels rendered");});
        Add("errors","Actual error bar dismisses and retry clears","Create validation error from textbox; dismiss InfoBar; repair and Save.","Dismissal closes error; successful retry remains closed and persists corrected value.",async f=>{
            await f.Text(f.Vm.Labels["ExplorerTint"],"#wrong");await f.Command(f.Vm.SaveCommand);await f.Tick();var bar=f.Named<InfoBar>("OperationErrorNotice");f.Check(bar.IsOpen&&bar.Visibility==Visibility.Visible,"Validation error is visible in actual InfoBar");bar.IsOpen=false;await f.Tick();f.Check(!f.Vm.HasOperationError,"Two-way dismiss clears VM error");await f.Text(f.Vm.Labels["ExplorerTint"],"#ABCDEF");await f.Command(f.Vm.SaveCommand);f.Check(!bar.IsOpen&&bar.Visibility==Visibility.Collapsed&&f.Read().WindowGlass.TintColor=="#ABCDEF","Successful retry keeps notice closed");});
        Add("tree","Bound shell editor remains independent across pages","Edit Start, taskbar and menu color using one shared bound textbox.","Navigation restores each independent color; Save persists all three.",async f=>{
            await f.Nav("start");await f.Text(f.Vm.SurfaceColorLabel,"#AA0000");await f.Nav("taskbar");await f.Text(f.Vm.SurfaceColorLabel,"#00AA00");await f.Nav("menus");await f.Text(f.Vm.SurfaceColorLabel,"#0000AA");await f.Nav("start");f.Check(f.Header<TextBox>(f.Vm.SurfaceColorLabel).Text=="#AA0000","Start control reloads Start draft");await f.Command(f.Vm.SaveCommand);var p=f.Read();f.Check(p.ShellTarget(true).Color=="#AA0000"&&p.ShellTarget(false).Color=="#00AA00"&&p.ContextMenu.Color=="#0000AA","One real bound editor maintains three independent drafts");});
        Add("validation","Invalid bound color blocks IPC apply","Enter invalid hex in actual textbox and invoke Apply.","Validation error appears before any IPC or profile replacement.",async f=>{
            string before=File.ReadAllText(f.Saved);await f.Text(f.Vm.Labels["ExplorerTint"],"#12GG00");await f.NoIpc(()=>f.Vm.ApplyWindowGlassCommand.Execute(null));f.Error();f.Check(File.ReadAllText(f.Saved)==before&&f.Named<InfoBar>("OperationErrorNotice").IsOpen,"Invalid color never leaves editor");});
        Add("ranges","Window radius slider applies 0, 30 and 60","Enable custom radius; move actual slider to three values and apply each.","Each requested contour reaches IPC and canonical snapshot, including true zero.",async f=>{
            f.Header<ToggleSwitch>(f.Vm.Labels["CustomWindowRadius"]).IsOn=true;await f.Tick();foreach(int radius in new[]{0,30,60}){await f.Slider(f.Vm.Labels["WindowsRadius"],radius);await f.Exchange(f.Vm.ApplyWindowGlassCommand);f.Check(f.Active().Profile.WindowRadius==radius&&f.Vm.PreviewCorner.TopLeft==radius,"Bound window radius applied: "+radius);}});
        Add("ranges","Native corner selection removes custom clipping","Set custom radius then select native round in actual ComboBox and apply.","Nullable radius cleared and native round requested.",async f=>{
            f.Vm.WindowsRadius=47;f.Header<ComboBox>(f.Vm.Labels["FramedWindowCorners"]).SelectedIndex=2;await f.Tick();await f.Exchange(f.Vm.ApplyWindowGlassCommand);f.Check(f.Active().Profile.WindowRadius is null&&f.Active().Profile.Corner=="round"&&!f.Vm.CustomWindowRadius,"Native corner selection clears custom radius");});
        Add("ranges","Start radius slider preserves taskbar range","Drag Start radius 0 then 60 and apply each.","Both endpoints accepted without changing taskbar radius 53.",async f=>{
            f.Canonical(Baseline);await f.Nav("start");foreach(int radius in new[]{0,60}){await f.Slider(f.Vm.SurfaceRadiusLabel,radius);await f.Exchange(f.Vm.ApplyShellCommand);f.Check(f.Active().Profile.ShellTarget(true).Radius==radius&&f.Active().Profile.ShellTarget(false).Radius==53,"Start radius endpoint persisted independently: "+radius);}});
        Add("ranges","Taskbar radius slider supports square restoration","Drag taskbar to 60 then 0 and apply each.","Taskbar can return to square while Start remains radius 19.",async f=>{
            f.Canonical(Baseline);await f.Nav("taskbar");foreach(int radius in new[]{60,0}){await f.Slider(f.Vm.SurfaceRadiusLabel,radius);await f.Exchange(f.Vm.ApplyShellCommand);f.Check(f.Active().Profile.ShellTarget(false).Radius==radius&&f.Active().Profile.ShellTarget(true).Radius==19,"Taskbar radius endpoint persisted independently: "+radius);}});
        Add("ranges","Menu transparency slider inverts density correctly","Drag menu transparency 0 then 100; apply each.","Canonical menu density becomes 100 then 0 with shell density unchanged.",async f=>{
            f.Canonical(Baseline);await f.Nav("menus");foreach(int transparency in new[]{0,100}){await f.Slider(f.Vm.Labels["Transparency"],transparency);await f.Exchange(f.Vm.ApplyShellCommand);f.Check(f.Active().Profile.ContextMenu.Opacity==100-transparency&&f.Active().Profile.ShellTarget(true).Opacity==23,"Menu transparency applies correct inverted density: "+transparency);}});
        Add("ranges","Windows tint and transparency controls reach IPC","Edit real tint textbox and transparency slider before first Apply.","Window tint and zero density transmitted; shell tint remains canonical.",async f=>{
            f.Canonical(Baseline);await f.Text(f.Vm.Labels["ExplorerTint"],"#123ABC");await f.Slider(f.Vm.Labels["Transparency"],100);await f.Exchange(f.Vm.ApplyWindowGlassCommand);f.Check(f.Active().Profile.WindowGlass is{TintColor:"#123ABC",Opacity:0}&&f.Active().Profile.ShellTarget(true).Color=="#112233","Bound Windows controls produce requested profile");});
        Add("ranges","Material refraction sanitizes nonfinite and overflow edits","Set refraction -100, 1000 and NaN via VM actions then Save.","Values clamp to 0/48; nonfinite edit cannot poison persisted profile.",async f=>{
            f.Vm.MaterialRefraction=-100;await f.Command(f.Vm.SaveCommand);f.Check(f.Read().Material.Refraction==0,"Negative refraction clamps to zero");f.Vm.MaterialRefraction=1000;f.Vm.MaterialRefraction=double.NaN;await f.Command(f.Vm.SaveCommand);f.Check(f.Read().Material.Refraction==48&&!f.Vm.HasOperationError,"Overflow clamps to 48 and NaN is ignored");});
        Add("ranges","Material blur bound slider persists both endpoints","Expand optical settings; drag actual blur slider 0 then 30; Save.","Both optical blur endpoints persist independently of regular mode.",async f=>{
            await f.Nav("all");f.Control<Expander>(e=>Equals(e.Header,f.Vm.Labels["OpticalSettings"])).IsExpanded=true;await f.Tick();foreach(int blur in new[]{0,30}){await f.Slider(f.Vm.Labels["MaterialBlur"],blur);await f.Command(f.Vm.SaveCommand);f.Check(f.Read().Material is{Mode:"regular"}&&f.Read().Material.Blur==blur,"Material blur endpoint saved: "+blur);}});
        Add("material","Clear and Regular ComboBox survive saves","Use actual material selector for Clear then Regular and Save each.","Distinct modes reach JSON without granting live permission.",async f=>{
            await f.Nav("all");var box=f.Header<ComboBox>(f.Vm.Labels["MaterialMode"]);foreach(var item in new[]{(0,"clear"),(1,"regular")}){box.SelectedIndex=item.Item1;await f.Tick();await f.Command(f.Vm.SaveCommand);f.Check(f.Read().Material.Mode==item.Item2&&!f.Vm.LocalWorkConfirmed,"Bound material mode saved without consent: "+item.Item2);}});
        Add("demo","Demo scene selector persists without shell application","Navigate demo; select Glacier using actual ComboBox; Save and reopen.","Scene 2 persists without any Agent request.",async f=>{
            await f.Nav("glass");f.Header<ComboBox>(f.Vm.Labels["GlassScene"]).SelectedIndex=2;await f.Tick();await f.NoIpc(()=>f.Vm.SaveCommand.Execute(null));await f.Reopen();f.Check(f.Vm.GlassScene==2&&!File.Exists(f.ActivePath),"Demo scene saved independently of active shell");});
        Add("demo","Demo optical slider ranges survive serialization","Change refraction/blur/tint/shine/radius through actual sliders and Save.","Configured demo endpoint values persist in Glass settings.",async f=>{
            await f.Nav("glass");foreach(var pair in new[]{("GlassRefraction",120d),("GlassBlur",24d),("GlassTint",75d),("GlassShine",100d),("GlassRadius",16d)})await f.Slider(f.Vm.Labels[pair.Item1],pair.Item2);await f.Command(f.Vm.SaveCommand);f.Check(f.Read().Glass is{Refraction:120,Blur:24,Tint:75,Shine:100,Radius:16},"Demo optical slider actions reach persisted Glass settings");});
        Add("demo","Demo toggles never change external material flags","Toggle demo rendering/animation/acrylic using real controls and Save.","Demo controls persist while external optical request remains false.",async f=>{
            await f.Nav("glass");f.Header<ToggleSwitch>(f.Vm.Labels["GlassEnabled"]).IsOn=false;f.Header<ToggleSwitch>(f.Vm.Labels["GlassAnimation"]).IsOn=true;f.Header<ToggleSwitch>(f.Vm.Labels["DesktopAcrylic"]).IsOn=false;await f.Tick();await f.Command(f.Vm.SaveCommand);f.Check(f.Read().Glass is{Enabled:false,Animate:true,DesktopAcrylic:false}&&!f.Read().Material.Enabled,"Demo toggles do not enable external live capture");});
        Add("permission","Imported optical opt-in never grants session consent","Import a profile with Enabled and AllowCaptureExclusion true; attempt live activation.","Saved optical intent remains but current Studio is unconfirmed.",async f=>{
            f.Pick=Path.Combine(ProfileStore.Root,"optical.json");ProfileStore.Write(f.Pick,Baseline with{Material=Baseline.Material with{Enabled=true}});await f.Command(f.Vm.ImportCommand);f.Check(f.Vm.LiveMaterial&&!f.Vm.LocalWorkConfirmed&&!f.Vm.CanUseLiveCapture,"Import preserves request without granting consent");await f.Exchange(f.Vm.ApplyAllCommand);f.Check(!f.Active().Profile.Material.Enabled,"Master requires current confirmation despite imported opt-in");});
        Add("permission","Temporary capture block preserves section optical intent","Import requested optical profile; block isolated capture policy; apply Start.","UI sends original Material.Enabled intent; Runtime alone may restrict execution.",async f=>{
            await f.Open(Baseline with{Material=Baseline.Material with{Enabled=true}});Environment.SetEnvironmentVariable("AURELIS_TEST_CAPTURE_POLICY","1");File.WriteAllText(Path.Combine(ProfileStore.Root,"capture-test-mode.txt"),"blocked");await f.Nav("start");var sent=await f.Exchange(f.Vm.ApplyShellCommand);f.Check(sent.Profile!.Material.Enabled&&f.Read().Material.Enabled&&!CaptureSafety.Normalize(sent.Profile).Material.Enabled,"Transient policy does not erase requested optical intent");});
        Add("permission","Revoke diagnostic checkbox prevents later optical master","Confirm within fixture, enable optical, revoke and enable all again.","Lease ends and new profile cannot reactivate optical capture.",async f=>{
            f.Vm.LocalWorkConfirmed=true;f.Vm.LiveMaterial=true;await f.Exchange(f.Vm.ApplyAllCommand);f.Vm.LocalWorkConfirmed=false;await f.Exchange(f.Vm.ApplyAllCommand);f.Check(!LocalCaptureSession.IsConfirmed&&!f.Vm.LocalWorkConfirmed&&!f.Active().Profile.Material.Enabled,"Revocation ends only this diagnostic session's lease");});
        Add("startup","Isolated startup UI reads and toggles without Windows registration","Refresh isolated startup VM; toggle bound switch on/off.","Fake UI status updates without creating active.json or real task operations.",async f=>{
            await f.Nav("glass");await f.Vm.RefreshStartupAsync();f.Check(f.Vm.CanChangeStartup&&!f.Vm.StartupEnabled,"Isolated startup initially disabled and editable");var toggle=f.Header<ToggleSwitch>(f.Vm.Labels["StartupToggle"]);toggle.IsOn=true;await f.Tick();f.Check(f.Vm.StartupEnabled&&!f.Vm.StartupBusy,"Isolated bound startup enables");toggle.IsOn=false;await f.Tick();f.Check(!f.Vm.StartupEnabled&&!File.Exists(f.ActivePath),"Isolated bound startup disables without canonical shell changes");});
        return cases;
    }
}
