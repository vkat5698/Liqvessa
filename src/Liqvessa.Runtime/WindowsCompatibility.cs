using System.Runtime.InteropServices;
using Liqvessa.Core;

namespace Liqvessa.Runtime;

public static class WindowsCompatibility
{
    public static bool Windows10 { get; } = !OperatingSystem.IsWindowsVersionAtLeast(10,0,22000)
#if LIQVESSA_TEST_WIN10
        || Environment.GetEnvironmentVariable("AURELIS_SHELL_DISABLED")=="1"
#endif
        ;
}

// Classic taskbars may accept an accent without supporting readback.
// Ask Explorer to recompute its own appearance when no snapshot is available.
internal sealed class ClassicAccent(bool start=false)
{
    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Accent(int State,int Flags,uint Color,int Animation);
    [StructLayout(LayoutKind.Sequential)]
    private struct Attribute { public int Id; public nint Pointer; public nuint Size; }

    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    private static extern nint FindWindowEx(nint parent,nint after,string cls,string? title);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd,out uint pid);
    [DllImport("user32.dll")] private static extern bool GetWindowCompositionAttribute(nint hwnd,ref Attribute data);
    [DllImport("user32.dll")] private static extern bool SetWindowCompositionAttribute(nint hwnd,ref Attribute data);
    [DllImport("user32.dll")] private static extern nint GetShellWindow();
    [DllImport("user32.dll")] private static extern bool SystemParametersInfoW(uint action,uint size,ref Contrast data,uint flags);
    [StructLayout(LayoutKind.Sequential)]
    private struct Contrast { public uint Size,Flags; public nint Scheme; }

    private static bool Access(nint hwnd,ref Accent value,bool write)
    {
        int size=Marshal.SizeOf<Accent>();
        var data=new Attribute{Id=19,Pointer=Marshal.AllocHGlobal(size),Size=(nuint)size};
        try {
            Marshal.StructureToPtr(value,data.Pointer,false);
            if(write)return SetWindowCompositionAttribute(hwnd,ref data);
            if(!GetWindowCompositionAttribute(hwnd,ref data))return false;
            value=Marshal.PtrToStructure<Accent>(data.Pointer);
            return value.State is >=0 and <=5;
        }
        catch(EntryPointNotFoundException){return false;}
        finally { Marshal.FreeHGlobal(data.Pointer); }
    }

    [DllImport("user32.dll",EntryPoint="SendMessageTimeoutW")]
    private static extern nint SendTimeout(nint hwnd,uint msg,nuint wp,nint lp,uint flags,uint timeout,out nuint result);
    private static bool Reset(nint hwnd) =>
        SendTimeout(hwnd,0x031E,1,0,2,500,out _)!=0; // WM_DWMCOMPOSITIONCHANGED
    private readonly Dictionary<nint,(uint Pid,Accent? Original,Accent Applied)> saved=new();

    private static HashSet<nint> StartWindows()
    {
        var ids=new HashSet<uint>();
        foreach(var process in System.Diagnostics.Process.GetProcessesByName("StartMenuExperienceHost"))
            using(process)ids.Add((uint)process.Id);
        var result=new HashSet<nint>();
        const string cls="Windows.UI.Core.CoreWindow";
        for(nint w=FindWindowEx(0,0,cls,null);w!=0;w=FindWindowEx(0,w,cls,null)){
            GetWindowThreadProcessId(w,out uint pid);
            if(ids.Contains(pid))result.Add(w);
        }
        return result;
    }

    internal static bool Blocked()
    {
        var hc=new Contrast{Size=(uint)Marshal.SizeOf<Contrast>()};
        return !SystemParametersInfoW(0x42,hc.Size,ref hc,0)||(hc.Flags&1)!=0;
    }

    internal bool Update(ShellSurfaceSettings? settings,out string report,bool regular=false)
    {
        bool blocked=Blocked();
        bool enable=settings is {Enabled:true}&&!blocked;
        GetWindowThreadProcessId(GetShellWindow(),out var shell);
        var windows=start&&enable?StartWindows():new HashSet<nint>();
        if(!start&&enable)foreach(string cls in new[]{"Shell_TrayWnd","Shell_SecondaryTrayWnd"})
            for(nint w=FindWindowEx(0,0,cls,null);w!=0;w=FindWindowEx(0,w,cls,null)){
                GetWindowThreadProcessId(w,out uint pid);
                if(pid==shell&&pid!=0)windows.Add(w);
            }
        bool ok=true;
        foreach(var w in saved.Keys.ToArray()){
            var old=saved[w];
            GetWindowThreadProcessId(w,out uint pid);
            if(pid!=old.Pid){saved.Remove(w);continue;}
            if(enable&&windows.Contains(w))continue;
            Accent current=default;
            bool readable=Access(w,ref current,false);
            if(!readable||current==old.Applied){
                bool restored=old.Original is Accent original && Access(w,ref original,true);
                if(!restored&&!Reset(w)){ok=false;continue;}
            }
            saved.Remove(w);
        }
        int count=0;
        if(enable){
            uint rgb=Convert.ToUInt32(settings!.Color[1..],16);
            uint abgr=((uint)settings.Opacity*255/100<<24)|((rgb&255)<<16)|(rgb&0xff00)|(rgb>>16);
            var next=new Accent(regular&&settings.Opacity>0?4:2,2,abgr,0);
            foreach(var w in windows){
                Accent current=default;
                GetWindowThreadProcessId(w,out uint owner);
                bool readable=Access(w,ref current,false);
                Accent? original=saved.TryGetValue(w,out var old)&&old.Pid==owner&&(!readable||current==old.Applied)
                    ?old.Original:readable?current:null;
                if((!readable||current!=next)&&!Access(w,ref next,true)){ok=false;continue;}
                saved[w]=(owner,original,next);
                count++;
            }
        }
        if(start){
            report=!ok?"Windows 10 · Ошибка оформления Пуска / Start update failed":
                blocked?"Windows 10 · Высокая контрастность / High contrast":
                !enable?"Windows 10 · Системный Пуск / Native Start":
                count==0?"Windows 10 · Ожидание Пуска / Waiting for Start":
                $"Windows 10 · Пуск / Start {count}/{windows.Count}";
            return ok;
        }
        ok &= !enable||count>0;
        report=!ok?"Windows 10 · Не удалось изменить или восстановить панель / Taskbar update or restore failed":
            blocked?"Windows 10 · Контрастный режим / High contrast":
            enable?$"Windows 10 · Панель задач / Taskbar {count}/{windows.Count}":"Windows 10 · Панель задач восстановлена / Taskbar restored";
        return ok;
    }
}
