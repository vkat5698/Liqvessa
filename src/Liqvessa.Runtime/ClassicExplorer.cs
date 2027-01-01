using System.Runtime.InteropServices;
using Liqvessa.Core;

namespace Liqvessa.Runtime;

// Classic shell controls draw text and background into the same surface.
public static class ClassicTransparency
{
    public static int Percent(int opacity,string mode) =>
        (int)Math.Round((100-Math.Clamp(opacity,0,100))*(mode=="regular"?.15:.25));
}

internal sealed class ClassicExplorer
{
    private const int ExStyle=-20,Layered=0x80000;
    private const uint Alpha=2;
    [DllImport("user32.dll")] private static extern nint GetShellWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint w,out uint pid);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern nint FindWindowEx(nint root,nint after,string cls,string? title);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint w);
    [DllImport("user32.dll")] private static extern nint GetWindowLongPtrW(nint w,int index);
    [DllImport("user32.dll",SetLastError=true)] private static extern nint SetWindowLongPtrW(nint w,int index,nint value);
    [DllImport("user32.dll")] private static extern nuint GetClassLongPtrW(nint w,int index);
    [DllImport("user32.dll")] private static extern bool GetLayeredWindowAttributes(nint w,out uint key,out byte alpha,out uint flags);
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(nint w,uint key,byte alpha,uint flags);
    [DllImport("user32.dll")] private static extern bool RedrawWindow(nint w,nint rect,nint region,uint flags);

    private readonly record struct Layer(uint Owner,uint Thread,bool Menu,bool Added,byte Before,byte Applied);
    private readonly Dictionary<nint,Layer> saved=new();

    private static bool Toggle(nint w,bool enabled)
    {
        nint style=GetWindowLongPtrW(w,ExStyle);
        nint next=enabled?style|Layered:style&~Layered;
        if(next==style)return true;
        if(SetWindowLongPtrW(w,ExStyle,next)==0 && Marshal.GetLastPInvokeError()!=0)return false;
        if(!enabled)RedrawWindow(w,0,0,0x485);
        return true;
    }

    private bool Release(nint w,Layer old)
    {
        uint thread=GetWindowThreadProcessId(w,out uint pid);
        if(thread==old.Thread&&pid==old.Owner&&(GetWindowLongPtrW(w,ExStyle)&Layered)!=0){
            if(GetLayeredWindowAttributes(w,out _,out byte a,out uint flags)&&flags==Alpha&&a==old.Applied){
                if(!(old.Added?Toggle(w,false):SetLayeredWindowAttributes(w,0,old.Before,Alpha)))return false;
            }
        }
        saved.Remove(w);
        return true;
    }

    public bool Update(ThemeProfile? p,out string report)
    {
        bool enabled=p!=null&&!ClassicAccent.Blocked()&&!p.ExcludedProcesses.Contains("explorer.exe",StringComparer.OrdinalIgnoreCase);
        int folders=enabled&&p!.Scope=="userWindows"&&p.WindowGlass is {Enabled:true,Explorer:true}
            ? ClassicTransparency.Percent(p.WindowGlass.Opacity,p.Material.Mode):0;
        int menus=enabled&&p!.ContextMenu.Enabled?ClassicTransparency.Percent(p.ContextMenu.Opacity,p.Material.Mode):0;
        GetWindowThreadProcessId(GetShellWindow(),out uint shell);
        var keep=new HashSet<nint>();
        int skipped=0;
        bool ok=true;
        void Apply(string cls,bool menu,int percent){
            if(percent==0||shell==0)return;
            byte alpha=(byte)(255-(percent*255+50)/100);
            for(nint w=FindWindowEx(0,0,cls,null);w!=0;w=FindWindowEx(0,w,cls,null)){
                uint thread=GetWindowThreadProcessId(w,out uint pid);
                if(pid!=shell||thread==0||!IsWindowVisible(w))continue;
                // Private/class DCs and DirectComposition hosts cannot be layered safely.
                if((GetClassLongPtrW(w,-26)&0x60)!=0||(GetWindowLongPtrW(w,ExStyle)&0x200000)!=0){skipped++;continue;}
                bool added=(GetWindowLongPtrW(w,ExStyle)&Layered)==0;
                byte before=255;
                if(!added&&(!GetLayeredWindowAttributes(w,out _,out before,out uint flags)||flags!=Alpha)){skipped++;continue;}
                if(!added&&saved.TryGetValue(w,out var old)&&old.Owner==pid&&old.Thread==thread&&old.Menu==menu&&before==old.Applied){
                    if(alpha==before){keep.Add(w);continue;}
                    added=old.Added;before=old.Before;
                }else if(!added&&before!=255){skipped++;continue;}
                if(added&&!Toggle(w,true)){skipped++;continue;}
                if(!SetLayeredWindowAttributes(w,0,alpha,Alpha)){
                    if(added&&!Toggle(w,false))ok=false;
                    skipped++;continue;
                }
                saved[w]=new(pid,thread,menu,added,before,alpha);
                keep.Add(w);
            }
        }
        Apply("CabinetWClass",false,folders);
        Apply("#32768",true,menus);
        foreach(var entry in saved.ToArray())if(!keep.Contains(entry.Key))ok&=Release(entry.Key,entry.Value);
        report=$"Windows 10 · Проводник / Explorer {saved.Values.Count(x=>!x.Menu)} ({folders}%) · Меню / Menus {saved.Values.Count(x=>x.Menu)} ({menus}%) · Пропущено / Skipped {skipped}";
        return ok;
    }
}
