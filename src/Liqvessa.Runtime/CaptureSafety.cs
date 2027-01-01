using System.Diagnostics;
using System.Runtime.InteropServices;
using Liqvessa.Core;

namespace Liqvessa.Runtime;

public static class CaptureSafety
{
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    private static readonly string[] remoteProcesses=["AnyDesk","TeamViewer","TeamViewer_Service","rustdesk","remoting_host","ScreenConnect.ClientService","winvnc","tvnserver"];
    private static DateTime checkedAt;
    private static bool software,remoteDesktop,anyDesk;
    private static readonly int sessionId=CurrentSession();
    private static int CurrentSession(){using var self=Process.GetCurrentProcess();return self.SessionId;}
    private static void Check(){
            // Isolated diagnostics cannot apply to the real shell.
            if(Environment.GetEnvironmentVariable("AURELIS_SHELL_DISABLED")=="1"&&!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("AURELIS_DATA_DIR"))){
                software=remoteDesktop=anyDesk=false;
                // Explicit isolated integration fixture: no native shell operation is possible.
                if(Environment.GetEnvironmentVariable("AURELIS_TEST_CAPTURE_POLICY")=="1"){
                    try{
                        var mode=File.ReadAllText(Path.Combine(ProfileStore.Root,"capture-test-mode.txt")).Trim();
                        remoteDesktop=mode=="blocked";
                        software=anyDesk=mode=="anydesk";
                    }
                    catch(IOException){remoteDesktop=true;}
                }
                return;
            }
            if(DateTime.UtcNow-checkedAt<TimeSpan.FromSeconds(1))return;
            checkedAt=DateTime.UtcNow;remoteDesktop=GetSystemMetrics(0x1000)!=0;software=anyDesk=false;
            foreach(string name in remoteProcesses){
                Process[] processes=[];
                try {
                    processes=Process.GetProcessesByName(name);
                    if(processes.Length>0)software=true;
                    // The service in session zero can stay running after the user client exits.
                    if(name=="AnyDesk")anyDesk=processes.Any(p=>p.SessionId==sessionId);
                }
                catch(InvalidOperationException){software=true;if(name=="AnyDesk")anyDesk=true;}
                catch(System.ComponentModel.Win32Exception){software=true;if(name=="AnyDesk")anyDesk=true;}
                finally {foreach(var process in processes)process.Dispose();}
            }
    }
    public static bool RemoteDesktopSession {get{Check();return remoteDesktop;}}
    public static bool RemoteSoftwarePresent {get{Check();return software;}}
    public static bool AnyDeskPresent {get{Check();return anyDesk;}}
    public static bool RequiresCompatibility=>RemoteDesktopSession||AnyDeskPresent;
    public static bool RemoteAccessDetected=>RequiresCompatibility||CapturePolicy.Blocked(false,RemoteSoftwarePresent,LocalCaptureSession.IsConfirmed);
    public static ThemeProfile Normalize(ThemeProfile profile)
    {
        if(WindowsCompatibility.Windows10)return profile with {Material=profile.Material with {Enabled=false}};
        var effective=CapturePolicy.Normalize(profile,RemoteAccessDetected||!LocalWorkPreference.Enabled);
        if(RequiresCompatibility&&profile.Material.Enabled&&profile.WindowGlass.Enabled)
            effective=effective with {WindowGlass=effective.WindowGlass with {SystemBlur=true}};
        return effective;
    }
}
