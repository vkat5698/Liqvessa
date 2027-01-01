$ErrorActionPreference='Stop'
$src=Get-Content "$PSScriptRoot/../src/Liqvessa.Runtime/WindowsCompatibility.cs" -Raw
$src=$src.Replace('using Liqvessa.Core;','using System; using System.Linq; using System.Collections.Generic;').Replace('internal sealed class ClassicAccent','public record ShellSurfaceSettings(bool Enabled,string Color,int Opacity); public sealed partial class ClassicAccent')
$src=$src -replace '(?s)\[DllImport\([^\]]+\)\]\s*private static extern [^;]+;', ''
if($src.Contains('DllImport')){throw 'Native imports present'}
$src=$src -replace '(?s)private static HashSet<nint> StartWindows\(\).*?(?=internal static bool Blocked)', 'private static HashSet<nint> StartWindows()=>new(){1}; '
$mock=@"
public sealed partial class ClassicAccent {
    static bool readable=true,contrast=false;
    static int resets;
    static readonly Accent original=new(3,0,50,0);
    static readonly Accent[] values={original,original,original};
    static nint GetShellWindow()=>1;
    static uint GetWindowThreadProcessId(nint hwnd,out uint pid)=>pid=99;
    static nint FindWindowEx(nint root,nint after,string cls,string? title)=>after!=0?0:cls.Contains("Secondary")?2:1;
    static bool SystemParametersInfoW(uint a,uint size,ref Contrast c,uint flags){c.Flags=contrast?1u:0u;return true;}
    static bool GetWindowCompositionAttribute(nint w,ref Attribute data){Marshal.StructureToPtr(values[(int)w],data.Pointer,false);return readable;}
    static bool SetWindowCompositionAttribute(nint w,ref Attribute data){values[(int)w]=Marshal.PtrToStructure<Accent>(data.Pointer);return true;}
    static nint SendTimeout(nint w,uint msg,nuint wp,nint lp,uint flags,uint timeout,out nuint result){resets++;result=1;values[(int)w]=original;return 1;}
    public static void Check(){
        var start=new ClassicAccent(true);
        if(!start.Update(new(true,"#123456",50),out _)||values[1].State!=2||values[2]!=original)throw new Exception("Start");
        if(!start.Update(null,out _)||values[1]!=original)throw new Exception("Start restore");
        var taskbar=new ClassicAccent();
        foreach(bool read in new[]{true,false}){
            readable=read;
            foreach(int opacity in new[]{100,50,0}){
                if(!taskbar.Update(new(true,"#123456",opacity),out _))throw new Exception("update");
                if(values[1]!=values[2]||values[1].Color!=(0x563412u|((uint)opacity*255/100<<24)))throw new Exception("color");
            }
            if(!taskbar.Update(null,out _)||values[1]!=original||values[2]!=original)throw new Exception("restore");
        }
        if(resets!=2)throw new Exception("fallback");
        readable=true;
        if(!taskbar.Update(new(true,"#123456",50),out _,true)||values[1].State!=4)throw new Exception("regular");
        if(!taskbar.Update(null,out _)||values[1]!=original)throw new Exception("regular restore");
        taskbar.Update(new(true,"#123456",20),out _);
        values[2]=new(1,1,1,1);
        contrast=true;
        taskbar.Update(new(true,"#123456",30),out _);
        if(values[1]!=original||values[2].Color!=1)throw new Exception("ownership");
    }
}
"@
Add-Type -TypeDefinition ("#nullable enable"+[Environment]::NewLine+$src+$mock)
[Liqvessa.Runtime.ClassicAccent]::Check()
'PASS simulated Start, Clear, Regular, primary/secondary, 0/50/100, restore, reset, owner change, high contrast'
