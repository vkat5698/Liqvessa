using System.IO.Pipes;
using System.Text.Json;
using System.Windows.Input;
using Liqvessa.Core;
using Liqvessa.Runtime;

namespace Liqvessa.Studio;

internal static class SectionApplyChecks
{
    public static async Task<IReadOnlyList<string>> Run()
    {
        if(Environment.GetEnvironmentVariable("AURELIS_SHELL_DISABLED")!="1"||string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("AURELIS_DATA_DIR")))
            throw new InvalidOperationException("Section checks require isolated data and disabled shell effects.");
        Directory.CreateDirectory(ProfileStore.Root);
        var paths=new[]{Path.Combine(ProfileStore.Root,"profile.json"),Path.Combine(ProfileStore.Root,"active.json")};
        var originals=paths.Select(path=>File.Exists(path)?File.ReadAllText(path):null).ToArray();
        var passed=new List<string>();var failures=new List<string>();
        void Check(bool value,string name){if(value)passed.Add(name);else failures.Add(name);}
        async Task Command(StudioViewModel vm,ICommand command){command.Execute(null);var end=DateTime.UtcNow.AddSeconds(40);while(vm.IsBusy&&DateTime.UtcNow<end)await Task.Delay(10);if(vm.IsBusy)throw new TimeoutException("Section command timed out");}
        ActiveState Active()=>EditorStartupState.ReadActive(paths[1]);
        var baseline=new ThemeProfile{Language="en",Scope="userWindows",WindowRadius=20,WindowGlass=new(){Enabled=true,Opacity=51,TintColor="#202331"},
            Shell=new(){Start=new(){Enabled=true,Color="#112233",Radius=10},Taskbar=new(){Enabled=true,Color="#445566",Radius=12}},ContextMenu=new(){Enabled=true,Color="#778899",Radius=8}};
        async Task<StudioViewModel> Begin(){ProfileStore.Write(paths[0],baseline);var reply=await AgentClient.Send(new("apply",baseline));if(!reply.Ok)throw new InvalidOperationException(reply.Message);var vm=new StudioViewModel(_=>Task.FromResult<string?>(null));await vm.RefreshAgentAsync();return vm;}
        try{
            var vm=await Begin();vm.ExplorerTint="#AA1122";vm.WindowsRadius=55;
            vm.NavigateCommand.Execute("taskbar");vm.ShellTint="#1133AA";vm.ShellRadius=57;
            vm.NavigateCommand.Execute("menus");vm.ShellTint="#331122";vm.ShellRadius=59;
            vm.NavigateCommand.Execute("start");vm.ShellTint="#AAFF00";vm.ShellRadius=45;
            await Command(vm,vm.ApplyShellCommand);var actual=Active().Profile;
            Check(actual.ShellTarget(true) is{Enabled:true,Color:"#AAFF00",Radius:45},"Start applies its requested settings");
            Check(actual.WindowGlass.TintColor==baseline.WindowGlass.TintColor&&actual.WindowRadius==20,"Start-only apply leaves unapplied window draft out of active state");
            Check(actual.ShellTarget(false)==baseline.ShellTarget(false)&&actual.ContextMenu==baseline.ContextMenu,"Start-only apply leaves other section drafts out of active state");
            Check(vm.ExplorerTint=="#AA1122"&&vm.WindowsRadius==55&&vm.EditState.Contains("pending",StringComparison.OrdinalIgnoreCase),"Section apply retains unrelated pending editor changes");vm.StopPreview();

            vm=await Begin();vm.NavigateCommand.Execute("taskbar");vm.ShellTint="#BB7788";vm.NavigateCommand.Execute("windows");vm.ExplorerTint="#224466";
            await Command(vm,vm.ApplyWindowGlassCommand);actual=Active().Profile;
            Check(actual.WindowGlass.TintColor=="#224466"&&actual.ShellTarget(false)==baseline.ShellTarget(false),"Window-only apply leaves taskbar draft pending");vm.StopPreview();

            vm=await Begin();vm.ExplorerTint="#992233";vm.NavigateCommand.Execute("taskbar");await Command(vm,vm.DisableShellCommand);actual=Active().Profile;
            Check(!actual.ShellTarget(false).Enabled&&actual.WindowGlass.TintColor==baseline.WindowGlass.TintColor&&actual.ShellTarget(true)==baseline.ShellTarget(true),"Disable target changes only that target");vm.StopPreview();
            await AgentClient.Send(new("stop"),false);

            // Hold the real IPC boundary so editing during an outstanding Apply is deterministic.
            ProfileStore.Write(paths[0],baseline);ProfileStore.AtomicWrite(paths[1],JsonSerializer.Serialize(new ActiveState(false,baseline),ProfileStore.Json));
            vm=new(_=>Task.FromResult<string?>(null));
            var received=new TaskCompletionSource<AgentRequest>(TaskCreationOptions.RunContinuationsAsynchronously);
            var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            NamedPipeServerStream? server=null;
            var until=DateTime.UtcNow.AddSeconds(3);
            while(server is null){try{server=new(AgentClient.PipeName,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);}catch(IOException)when(DateTime.UtcNow<until){await Task.Delay(20);}}
            using(server){
                var serving=Task.Run(async()=>{
                    await server.WaitForConnectionAsync();using var reader=new StreamReader(server);using var writer=new StreamWriter(server){AutoFlush=true};
                    var request=JsonSerializer.Deserialize<AgentRequest>((await reader.ReadLineAsync())!,AgentClient.WireJson)!;received.SetResult(request);
                    await release.Task;ProfileStore.AtomicWrite(paths[1],JsonSerializer.Serialize(new ActiveState(true,request.Profile!),ProfileStore.Json));
                    await writer.WriteLineAsync(JsonSerializer.Serialize(new AgentReply(true,"Accepted",Enabled:true),AgentClient.WireJson));
                });
                vm.ApplyCommand.Execute(null);var request=await received.Task.WaitAsync(TimeSpan.FromSeconds(5));
                vm.ExplorerTransparency=73;vm.ExplorerTint="#CCAABB";release.SetResult();await serving;var end=DateTime.UtcNow.AddSeconds(5);while(vm.IsBusy&&DateTime.UtcNow<end)await Task.Delay(10);
                Check(vm.EditState.Contains("pending",StringComparison.OrdinalIgnoreCase),"Edits made during IPC Apply remain pending");
                Check(vm.ExplorerValue.EndsWith("Applied: 49%",StringComparison.Ordinal),"Applied opacity refers to the sent snapshot, not a newer unsent value");vm.StopPreview();
            }
            await CommandRaceChecks.Run(baseline,Check);
            if(failures.Count>0)throw new InvalidOperationException("Section regressions: "+string.Join(" | ",failures));
            return passed;
        }finally{
            try{await AgentClient.Send(new("stop"),false,300);}catch(TimeoutException){ }
            for(int i=0;i<paths.Length;i++){if(originals[i] is null)File.Delete(paths[i]);else ProfileStore.AtomicWrite(paths[i],originals[i]!);}
        }
    }
}
