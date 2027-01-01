using System.IO.Pipes;
using System.Text.Json;
using System.Windows.Input;
using Liqvessa.Core;
using Liqvessa.Runtime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Liqvessa.Studio;

// Runs inside the existing isolated Studio/IPC fixture; never applies to the real shell.
internal static class EnableAllChecks
{
    public static async Task<IReadOnlyList<string>> Run(StudioViewModel ui, FrameworkElement? root)
    {
        if (Environment.GetEnvironmentVariable("AURELIS_SHELL_DISABLED") != "1" ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("AURELIS_DATA_DIR")))
            throw new InvalidOperationException("Enable-all checks require isolated data and disabled shell effects.");
        var passed = new List<string>();
        void Check(bool value, string name) { if (!value) throw new InvalidOperationException(name); passed.Add(name); }
        ICommand Apply(StudioViewModel vm) => (ICommand)typeof(StudioViewModel).GetProperty("ApplyAllCommand")!.GetValue(vm)!;
        string Summary(StudioViewModel vm) => (string)typeof(StudioViewModel).GetProperty("EnableAllStatus")!.GetValue(vm)!;
        async Task Idle(StudioViewModel vm) { var end=DateTime.UtcNow.AddSeconds(50);while(vm.IsBusy&&DateTime.UtcNow<end)await Task.Delay(10);if(vm.IsBusy)throw new TimeoutException("Enable all timed out."); }
        var paths = new[] { "profile.json", "active.json", "capture-test-mode.txt", "local-work.json" }.Select(name => Path.Combine(ProfileStore.Root,name)).ToArray();
        Directory.CreateDirectory(ProfileStore.Root);
        var originals = paths.Select(path => File.Exists(path) ? File.ReadAllText(path) : null).ToArray();
        string? policy = Environment.GetEnvironmentVariable("AURELIS_TEST_CAPTURE_POLICY");
        var baseline = new ThemeProfile { Language="en", Scope="preview", WindowRadius=37, Material=new(){AllowCaptureExclusion=true,Enabled=true,Mode="regular",Blur=11,Refraction=29},
            WindowGlass=new(){Enabled=false,Explorer=false,OtherWindows=false,SystemBlur=false,Opacity=43,TintColor="#135724"},
            Shell=new(){Start=new(){Color="#123456",Opacity=23,Radius=19},Taskbar=new(){Color="#654321",Opacity=71,Radius=53}},
            ContextMenu=new(){Color="#ABCDEF",Opacity=47,Radius=31} };
        bool All(ThemeProfile p) => p.Scope=="userWindows"&&p.WindowGlass is {Enabled:true,Explorer:true,OtherWindows:true}&&p.Shell.Enabled&&p.ShellTarget(true).Enabled&&p.ShellTarget(false).Enabled&&p.ContextMenu.Enabled;
        void Seed(){ProfileStore.Write(paths[0],baseline);File.Delete(paths[1]);LocalWorkPreference.Set(false);}
        StudioViewModel Open()=>new(_=>Task.FromResult<string?>(null));
        async Task Stop(){try{await AgentClient.Send(new("stop"),false,300);}catch(TimeoutException){} }
        try
        {
            Check(typeof(StudioViewModel).GetProperty("ApplyAllCommand") is not null,"Master command exists before enabling every surface");
            ui.NavigateCommand.Execute("all");
            await Task.Delay(50); // Let WinUI process the binding transaction before inspecting controls.
            Check(ui.PageTitle=="Включить всё","Russian master page title");
            var sharedHints=new[]{"MaterialCaptureInfo","RemoteCaptureInfo","CaptureOptInInfo","ShellLimits","StartLimits","LocalWorkInfo"};
            Check(sharedHints.All(key=>ui.Labels[key].Contains("второй вкладке «Включить всё»",StringComparison.Ordinal)),"Russian section guidance directs shared capture controls to the second tab");
            Check(root?.FindName("EnableAllCard") is Border {Visibility:Visibility.Visible},"Master card is visible on the master tab");
            Check(root?.FindName("LocalWorkConfirmation") is CheckBox,"Single shared local-work checkbox lives on master card");
            ui.LanguageCommand.Execute(null);Check(ui.PageTitle=="Enable all","English master page title");
            Check(sharedHints.All(key=>ui.Labels[key].Contains("second tab, Enable all",StringComparison.Ordinal)),"English section guidance directs shared capture controls to the second tab");
            Check(ui.Labels["EnableAllCompatible"].Contains("does not confirm support",StringComparison.Ordinal),"Master status distinguishes accepted request from actual foreign-window support");
            ui.NavigateCommand.Execute("windows");
            await Task.Delay(50);
            Check(root?.FindName("EnableAllCard") is Border {Visibility:Visibility.Collapsed},"Master card is hidden on individual sections");
            ui.LanguageCommand.Execute(null);
            await Stop();LocalCaptureSession.End();Seed();
            var vm=Open();
            Check(!vm.LocalWorkConfirmed,"Explicit saved local-work opt-out is respected despite material preferences");
            Environment.SetEnvironmentVariable("AURELIS_TEST_CAPTURE_POLICY","1");File.WriteAllText(paths[2],"blocked");
            vm.NavigateCommand.Execute("start");vm.ApplyShellCommand.Execute(null);await Idle(vm);
            var requested=EditorStartupState.ReadActive(paths[1]).Profile;
            Check(requested.Material.Enabled&&!CaptureSafety.Normalize(requested).Material.Enabled,"Section apply preserves saved optical intent while the runtime enforces the temporary capture block");
            Environment.SetEnvironmentVariable("AURELIS_TEST_CAPTURE_POLICY",policy);File.Delete(paths[2]);
            vm.StopPreview();await Stop();Seed();vm=Open();
            vm.LiveMaterial=false;vm.AllowCaptureExclusion=true;vm.LiveMaterial=true;
            Check(!vm.LiveMaterial&&!vm.CanUseLiveCapture,"A profile opt-in setting alone cannot grant live permission");
            Apply(vm).Execute(null);await Idle(vm);
            var active=EditorStartupState.ReadActive(paths[1]);var saved=ProfileStore.Read(paths[0]);
            Check(active.Enabled&&All(active.Profile)&&All(saved),"Enable all activates every required flag through real Agent IPC and persists success");
            Check(active.Profile.WindowGlass is {SystemBlur:true,Opacity:43,TintColor:"#135724"}&&!active.Profile.Material.Enabled,"Without session permission enable all uses actual compatible material");
            Check(active.Profile.WindowRadius==37&&active.Profile.ShellTarget(true)==baseline.ShellTarget(true) with{Enabled=true}&&active.Profile.ShellTarget(false)==baseline.ShellTarget(false) with{Enabled=true}&&active.Profile.ContextMenu==baseline.ContextMenu with{Enabled=true},"Enable all preserves independent colors opacity and radii");
            Check(active.Profile.Material is {Mode:"regular",Blur:11,Refraction:29},"Enable all preserves the material mode and optical settings");
            Check(!active.Profile.Material.Enabled&&active.Profile.WindowGlass.SystemBlur,"Canonical Agent startup state contains the compatible all-target request");
            Check(Summary(vm).Contains("compatible",StringComparison.OrdinalIgnoreCase),"Master status identifies compatible mode");
            vm.LocalWorkConfirmed=true;vm.LiveMaterial=false;Apply(vm).Execute(null);await Idle(vm);
            active=EditorStartupState.ReadActive(paths[1]);
            Check(!active.Profile.Material.Enabled&&!ProfileStore.Read(paths[0]).Material.Enabled&&active.Profile.WindowGlass.SystemBlur,
                "Enable all respects an explicit live-off choice even with local permission and persists screenshot-compatible styling");
            vm.LiveMaterial=true;Apply(vm).Execute(null);await Idle(vm);
            active=EditorStartupState.ReadActive(paths[1]);
            Check(active.Profile.Material.Enabled&&vm.LocalWorkConfirmed&&Summary(vm).Contains("optical",StringComparison.OrdinalIgnoreCase),"Current explicit lease permits optical enable all");
            // End the lease without a VM setter, as when another safety boundary revokes it.
            LocalCaptureSession.End();
            Check(vm.LocalWorkConfirmed&&Summary(vm).Contains("optical",StringComparison.OrdinalIgnoreCase),"Ending one process lease does not erase the selected local preference or accepted optical request");
            vm.LocalWorkConfirmed=false;Apply(vm).Execute(null);await Idle(vm);
            Check(!EditorStartupState.ReadActive(paths[1]).Profile.Material.Enabled,"Revoking the shared checkbox prevents optical reactivation");
            Environment.SetEnvironmentVariable("AURELIS_TEST_CAPTURE_POLICY","1");File.WriteAllText(paths[2],"blocked");
            vm.LocalWorkConfirmed=true;Apply(vm).Execute(null);await Idle(vm);
            Check(!vm.LocalWorkConfirmed&&!EditorStartupState.ReadActive(paths[1]).Profile.Material.Enabled,"Remote desktop blocks live even when saved opt-in is true");
            Environment.SetEnvironmentVariable("AURELIS_TEST_CAPTURE_POLICY",policy);File.Delete(paths[2]);vm.StopPreview();await Stop();

            // Exercise actual IPC rejection and editing during an outstanding Apply.
            var goodSaved=File.ReadAllText(paths[0]);
            async Task Request(bool ok, bool enabled, Action<StudioViewModel>? edit=null, bool reuse=false, bool emptyReply=false)
            {
                using var server=new NamedPipeServerStream(AgentClient.PipeName,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
                if(!reuse)vm=Open();var connected=server.WaitForConnectionAsync();Apply(vm).Execute(null);await connected.WaitAsync(TimeSpan.FromSeconds(5));
                if(root is not null)root.DataContext=vm;
                using var reader=new StreamReader(server);using var writer=new StreamWriter(server){AutoFlush=true};
                var request=JsonSerializer.Deserialize<AgentRequest>((await reader.ReadLineAsync())!,AgentClient.WireJson)!;
                Check(request.Command=="apply"&&All(request.Profile!),"Master uses the existing apply IPC contract");
                if(emptyReply){await writer.WriteLineAsync("");await Idle(vm);return;}
                edit?.Invoke(vm);
                if(ok&&enabled)ProfileStore.AtomicWrite(paths[1],JsonSerializer.Serialize(new ActiveState(true,request.Profile!),ProfileStore.Json));
                await writer.WriteLineAsync(JsonSerializer.Serialize(new AgentReply(ok,"Fixture response",Enabled:enabled),AgentClient.WireJson));await Idle(vm);
            }
            await Request(false,false);
            Check(vm.HasOperationError&&File.ReadAllText(paths[0])==goodSaved,"Rejected master apply exposes error and preserves previous saved editor profile");
            await Task.Delay(50);
            Check(root?.FindName("OperationErrorNotice") is InfoBar {IsOpen:true,Visibility:Visibility.Visible},"Master IPC error is visible in the actual Studio InfoBar");
            await Request(true,false);
            Check(vm.HasOperationError,"OK without enabled confirmation is not a master success");
            using(var locked=new FileStream(paths[0],FileMode.Open,FileAccess.Read,FileShare.Read))
            {
                await Request(true,true);
                Check(vm.HasOperationError,"Editor-save failure is visible while the Agent retains canonical startup intent");
            }
            await Request(true,true,current=>current.ExplorerTint="#CCAABB");
            Check(vm.ExplorerTint=="#CCAABB"&&vm.EditState.Contains("pending",StringComparison.OrdinalIgnoreCase)&&ProfileStore.Read(paths[0]).WindowGlass.TintColor!="#CCAABB","New edits during master IPC remain pending while the sent snapshot is saved");
            await Request(false,true,reuse:true);
            Check(Summary(vm).Contains("unconfirmed",StringComparison.OrdinalIgnoreCase),"Partial IPC with EngineEnabled true must invalidate the previous all confirmation");
            await Request(true,true);
            await Request(false,false,reuse:true,emptyReply:true);
            Check(vm.HasOperationError&&Summary(vm).Contains("unconfirmed",StringComparison.OrdinalIgnoreCase),"A lost IPC reply after success cannot retain a stale all confirmation");
            vm.StopPreview();
            var beforeInvalid=File.ReadAllText(paths[0]);vm.ExplorerTint="#invalid";Apply(vm).Execute(null);await Idle(vm);
            Check(vm.HasOperationError&&File.ReadAllText(paths[0])==beforeInvalid,"Invalid draft is rejected before IPC and cannot replace the saved editor profile");
            return passed;
        }
        finally
        {
            LocalCaptureSession.End();Environment.SetEnvironmentVariable("AURELIS_TEST_CAPTURE_POLICY",policy);await Stop();
            for(int i=0;i<paths.Length;i++){if(originals[i] is null)File.Delete(paths[i]);else ProfileStore.AtomicWrite(paths[i],originals[i]!);}
            ui.NavigateCommand.Execute("windows");
            if(root is not null)root.DataContext=ui;
        }
    }
}
