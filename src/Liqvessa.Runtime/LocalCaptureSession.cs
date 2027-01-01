using System.Diagnostics;
using System.Text.Json;
using Liqvessa.Core;

namespace Liqvessa.Runtime;

// Short native lease owned by a running Studio or Agent process. The persistent
// choice is LocalWorkPreference; this lease is not remote-session detection.
public static class LocalCaptureSession
{
    private sealed record Lease(int ProcessId,long ProcessStarted,int SessionId,long Expires,string Token);
    private static string? ownedToken;
    private static string PathName=>Path.Combine(ProfileStore.Root,"local-capture-session.json");
    public static bool IsOwned=>ownedToken is not null;
    private static Lease? Read()
    {
        try {var file=new FileInfo(PathName);if(!file.Exists||file.Length>4096)return null;return JsonSerializer.Deserialize<Lease>(File.ReadAllText(PathName),ProfileStore.Json);}
        catch(Exception error)when(error is IOException or UnauthorizedAccessException or JsonException){return null;}
    }
    public static bool IsConfirmed {
        get {
            var lease=Read();long now=DateTime.UtcNow.Ticks;
            if(lease is null||lease.Expires<=now||lease.Expires>now+TimeSpan.FromSeconds(25).Ticks)return false;
            try {using var owner=Process.GetProcessById(lease.ProcessId);using var current=Process.GetCurrentProcess();return !owner.HasExited&&owner.SessionId==current.SessionId&&owner.SessionId==lease.SessionId&&owner.StartTime.ToUniversalTime().Ticks==lease.ProcessStarted;}
            catch(Exception error)when(error is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception){return false;}
        }
    }
    public static void Begin(){ownedToken=Guid.NewGuid().ToString("N");Renew();}
    public static void Renew(){
        if(ownedToken is null)return;
        using var owner=Process.GetCurrentProcess();
        var lease=new Lease(owner.Id,owner.StartTime.ToUniversalTime().Ticks,owner.SessionId,DateTime.UtcNow.AddSeconds(20).Ticks,ownedToken);
        ProfileStore.AtomicWrite(PathName,JsonSerializer.Serialize(lease,ProfileStore.Json));
    }
    public static void End(){
        if(ownedToken is null)return;
        if(Read()?.Token==ownedToken)try{File.Delete(PathName);}catch(Exception error)when(error is IOException or UnauthorizedAccessException){ }
        ownedToken=null;
    }
}
