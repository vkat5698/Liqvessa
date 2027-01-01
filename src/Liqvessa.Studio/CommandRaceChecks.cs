using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using Liqvessa.Core;
using Liqvessa.Runtime;

namespace Liqvessa.Studio;

// Called only inside SectionApplyChecks' isolated data/shell guard and restoration boundary.
internal static class CommandRaceChecks
{
    private static async Task<NamedPipeServerStream> Server()
    {
        var until=DateTime.UtcNow.AddSeconds(3);
        while(true)try{return new(AgentClient.PipeName,PipeDirection.InOut,NamedPipeServerStream.MaxAllowedServerInstances,
            PipeTransmissionMode.Byte,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);}
        catch(IOException)when(DateTime.UtcNow<until){await Task.Delay(20);}
    }
    private static async Task<AgentRequest> Receive(NamedPipeServerStream pipe)
    {
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await pipe.WaitForConnectionAsync(timeout.Token);
        using var reader=new StreamReader(pipe,Encoding.UTF8,false,1024,true);
        return JsonSerializer.Deserialize<AgentRequest>((await reader.ReadLineAsync(timeout.Token))!,AgentClient.WireJson)!;
    }
    private static async Task Reply(NamedPipeServerStream pipe,AgentReply reply)
    {
        using var writer=new StreamWriter(pipe,new UTF8Encoding(false),1024,true){AutoFlush=true};
        await writer.WriteLineAsync(JsonSerializer.Serialize(reply,AgentClient.WireJson));
    }
    private static async Task Idle(StudioViewModel vm)
    {
        var end=DateTime.UtcNow.AddSeconds(5);
        while(vm.IsBusy&&DateTime.UtcNow<end)await Task.Delay(10);
        if(vm.IsBusy)throw new TimeoutException("Queued command did not finish.");
    }
    internal static async Task Run(ThemeProfile baseline,Action<bool,string> check)
    {
        void Seed(){ProfileStore.Write(Path.Combine(ProfileStore.Root,"profile.json"),baseline);Active(baseline);}
        void Active(ThemeProfile value)=>ProfileStore.AtomicWrite(Path.Combine(ProfileStore.Root,"active.json"),JsonSerializer.Serialize(new ActiveState(true,value),ProfileStore.Json));
        Seed();var vm=new StudioViewModel(_=>Task.FromResult<string?>(null));
        using(var first=await Server())using(var second=await Server()){
            var receiving=Receive(first);vm.ApplyCommand.Execute(null);var request=await receiving;
            vm.NavigateCommand.Execute("start");vm.ShellTint="#AABBCC";vm.ApplyShellCommand.Execute(null);
            vm.NavigateCommand.Execute("taskbar");
            var queued=Receive(second);Active(request.Profile!);await Reply(first,new(true,"Applied",Enabled:true));
            var sent=await queued;Active(sent.Profile!);await Reply(second,new(true,"Applied queued target",Enabled:true));await Idle(vm);
            check(sent.Profile!.ShellTarget(true).Color=="#AABBCC"&&sent.Profile.ShellTarget(false)==baseline.ShellTarget(false),
                "Queued section apply keeps the target clicked before navigation");vm.StopPreview();
        }
        Seed();vm=new(_=>Task.FromResult<string?>(null));
        using(var polling=await Server())using(var applying=await Server()){
            var readStatus=Receive(polling);var poll=vm.RefreshAgentAsync();var status=await readStatus;
            if(status.Command!="status")throw new InvalidOperationException("Expected a polling request.");
            vm.ExplorerTint="#11AACC";var readApply=Receive(applying);vm.ApplyWindowGlassCommand.Execute(null);var sent=await readApply;
            Active(sent.Profile!);await Reply(applying,new(true,"New apply accepted",Enabled:true));await Idle(vm);
            await Reply(polling,new(true,"Stale disabled status",Enabled:false));await poll;
            check(vm.ExplorerValue.EndsWith("Applied: 49%",StringComparison.Ordinal)&&vm.Status=="New apply accepted",
                "Late status response cannot overwrite a newer successful command");vm.StopPreview();
        }
        var preview=baseline with{Scope="preview"};ProfileStore.Write(Path.Combine(ProfileStore.Root,"profile.json"),preview);
        var response=await AgentClient.Send(new("apply",preview));if(!response.Ok)throw new InvalidOperationException(response.Message);
        vm=new(_=>Task.FromResult<string?>(null));await vm.RefreshAgentAsync();
        check(!vm.ExplorerValue.Contains("Applied:",StringComparison.Ordinal),"Preview scope never reports Explorer opacity as applied");
        vm.ExplorerTransparency=72;await Task.Delay(650);
        var active=EditorStartupState.ReadActive(Path.Combine(ProfileStore.Root,"active.json"));
        check(active.Profile.WindowGlass.Opacity==baseline.WindowGlass.Opacity&&!vm.Status.Contains("not active",StringComparison.OrdinalIgnoreCase),
            "Preview-only slider does not send Explorer opacity commands");vm.StopPreview();
        await AgentClient.Send(new("stop"),false);
    }
}
