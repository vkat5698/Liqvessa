using System.Diagnostics;
using System.Text.Json;
using Liqvessa.Core;

namespace Liqvessa.Runtime;

public static class ResidentApplication
{
    private static readonly SemaphoreSlim SettingsGate = new(1,1);
    private static Process? pendingSettings;
    private static int exitGeneration;
    public static async Task OpenSettingsAsync()
    {
        int generation=Volatile.Read(ref exitGeneration);
        await SettingsGate.WaitAsync();
        try {
            if(generation!=Volatile.Read(ref exitGeneration))return;
            if(await StudioControl.SendAsync("show"))return;
            if(generation!=Volatile.Read(ref exitGeneration))return;
            string path = Path.Combine(AppContext.BaseDirectory, "Liqvessa.Studio.exe");
            if (!File.Exists(path)) throw new FileNotFoundException("Settings application is missing.", path);
            pendingSettings?.Dispose();
            pendingSettings=Process.Start(new ProcessStartInfo(path) { UseShellExecute = false, CreateNoWindow = true });
        } finally {SettingsGate.Release();}
    }
    public static async Task<bool> CloseSettingsAsync()
    {
        Interlocked.Increment(ref exitGeneration);
        await SettingsGate.WaitAsync();
        try {
            var deadline=Stopwatch.StartNew();
            while(deadline.Elapsed<TimeSpan.FromSeconds(15)){
                bool childAlive=pendingSettings is not null&&!pendingSettings.HasExited;
                if(!childAlive&&!StudioControl.IsRunning){pendingSettings?.Dispose();pendingSettings=null;return true;}
                await StudioControl.SendAsync("exit",300);
                await Task.Delay(50);
            }
            return false;
        } finally {SettingsGate.Release();}
    }
    public static async Task<AgentReply> ShutdownAsync()
    {
        var deadline=Stopwatch.StartNew();
        while(deadline.Elapsed<TimeSpan.FromSeconds(30)){
            if(!AgentClient.IsRunning)return await CloseSettingsAsync()?StoppedReply():new(false,"Settings have not exited; retry Exit.");
            try{
                var reply=await AgentClient.Send(new("shutdown"),start:false,connectTimeout:1500);
                if(!reply.Ok&&reply.Message=="Unknown command."){
                    if(!await CloseSettingsAsync())return new(false,"Settings have not exited; retry Exit.");
                    reply=await AgentClient.Send(new("stop"),start:false,connectTimeout:1500);
                }
                // An older disabled agent may still read a stale Explorer
                // aggregate after the last folder closed. Retry recovery using
                // this installation's controller, then ask its owner again.
                if(!reply.Ok&&!reply.Enabled&&new ExplorerSession().Restore())
                    reply=await AgentClient.Send(new("shutdown"),start:false,connectTimeout:1500);
                if(!reply.Ok)return reply;
                var exit=Stopwatch.StartNew();
                while(AgentClient.IsRunning&&exit.Elapsed<TimeSpan.FromSeconds(5))await Task.Delay(25);
                return AgentClient.IsRunning?new(false,"The styling agent has not exited yet. Retry Exit."):reply;
            }
            catch(Exception error) when(error is TimeoutException or IOException){
                // A busy single-client server is not evidence of process exit.
                if(!AgentClient.IsRunning)return await CloseSettingsAsync()?StoppedReply():new(false,"Settings have not exited; retry Exit.");
                await Task.Delay(100);
            }
        }
        return new(false,"The styling agent is busy. Recovery was not confirmed; retry Exit.");
    }
    private static AgentReply StoppedReply(){
        try{
            string active=ScopedActiveState.AuthoritativePath();
            if(Directory.Exists(active))throw new InvalidDataException("Active state is not a file.");
            if(File.Exists(active)){
                var state=JsonSerializer.Deserialize<ActiveState>(File.ReadAllText(active),ProfileStore.Json)??throw new InvalidDataException("Unknown active state.");
                if(state.Profile is null)throw new InvalidDataException("Unknown active profile.");state.Profile.Validate();
                if(state.Enabled)return new(false,"Recovery is pending. Open Liqvessa and restore appearance before removing files.");
            }
            if(Directory.Exists(ProfileStore.Root)&&Directory.EnumerateDirectories(ProfileStore.Root,"recovery-*.json").Any())throw new InvalidDataException("Recovery checkpoint is not a file.");
            if(Directory.Exists(ProfileStore.Root))foreach(var file in Directory.EnumerateFiles(ProfileStore.Root,"recovery-*.json")){
                if(new FileInfo(file).Length>1024*1024)throw new InvalidDataException("Unknown recovery journal.");
                using var journal=JsonDocument.Parse(File.ReadAllText(file));
                if(journal.RootElement.ValueKind!=JsonValueKind.Array||journal.RootElement.GetArrayLength()!=0)
                    return new(false,"Recovery is pending. Open Liqvessa and restore appearance before removing files.");
            }
            return new(true,"Liqvessa is stopped; no pending recovery was found.");
        }catch(Exception error)when(error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or ArgumentException or InvalidOperationException){
            return new(false,"Recovery could not be confirmed. Open Liqvessa and restore appearance before removing files. "+error.Message);
        }
    }
}
