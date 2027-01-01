using System.Text.Json;
using System.Runtime.InteropServices;
using Liqvessa.Core;

namespace Liqvessa.Runtime;

// Device/user preference, deliberately separate from portable styling profiles.
// A selected preference is not detection of an unattended AnyDesk connection.
public static class LocalWorkPreference
{
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    private static extern uint GetFileAttributesW(string path);
    private static string PathName=>Path.Combine(ProfileStore.Root,"local-work.json");
    public static bool Enabled {
        get {
            try {
                // Missing is the normal fresh-install case; avoid throwing from UI property reads.
                uint attributes=GetFileAttributesW(PathName);
                if(attributes==uint.MaxValue)return Marshal.GetLastWin32Error() is 2 or 3;
                if((attributes&0x410)!=0)return false; // directory or reparse point
                using var file=new FileStream(PathName,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
                if(file.Length>4096)return false;
                using var document=JsonDocument.Parse(file);
                if(document.RootElement.ValueKind!=JsonValueKind.Object)return false;
                var fields=document.RootElement.EnumerateObject().ToArray();
                return fields.Length==1&&fields[0].Name=="enabled"&&fields[0].Value.ValueKind==JsonValueKind.True;
            }catch(FileNotFoundException){return true;}
            catch(DirectoryNotFoundException){return true;}
            catch(Exception error)when(error is IOException or UnauthorizedAccessException or JsonException){return false;}
        }
    }
    public static void Set(bool enabled)=>ProfileStore.AtomicWrite(PathName,JsonSerializer.Serialize(new{enabled},ProfileStore.Json));
    public static void RefreshLease(bool requested=true)
    {
        if(requested&&Enabled&&!CaptureSafety.RequiresCompatibility){
            if(LocalCaptureSession.IsOwned)LocalCaptureSession.Renew();else LocalCaptureSession.Begin();
        }else LocalCaptureSession.End();
    }
}
