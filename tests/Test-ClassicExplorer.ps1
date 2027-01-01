$ErrorActionPreference='Stop'
$source=Get-Content "$PSScriptRoot/../src/Liqvessa.Runtime/ClassicExplorer.cs" -Raw
$source=$source.Replace('using Liqvessa.Core;','using System; using System.Collections.Generic; using System.Linq;')
$source=$source -replace '(?m)^    \[DllImport.* extern nint (GetShellWindow|FindWindowEx)\(.*;\r?$',''
$source=$source.Replace('internal sealed class ClassicExplorer','public sealed partial class ClassicExplorer')
if($source -match 'extern nint (GetShellWindow|FindWindowEx)'){throw 'Unisolated discovery'}
$test=@"
public record Glass(bool Enabled,bool Explorer,int Opacity);
public record Material(string Mode);
public record ThemeProfile(Glass WindowGlass,Glass ContextMenu,Material Material){
    public string Scope=>"userWindows";
    public string[] ExcludedProcesses=>Array.Empty<string>();
}
public static class ClassicAccent{public static bool Contrast;public static bool Blocked()=>Contrast;}
public sealed partial class ClassicExplorer{
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern nint CreateWindowExW(uint ex,string cls,string name,uint style,int x,int y,int width,int height,nint parent,nint menu,nint instance,nint param);
    [DllImport("user32.dll")] static extern bool DestroyWindow(nint w);
    static nint folder,menu;
    static nint GetShellWindow()=>folder;
    static nint FindWindowEx(nint root,nint after,string cls,string? title)=>after!=0?0:cls=="CabinetWClass"?folder:cls=="#32768"?menu:0;
    static byte Read(nint w) {
        if(!GetLayeredWindowAttributes(w,out _,out byte a,out _))throw new Exception("No alpha");
        return a;
    }
    public static void Check(){
        folder=CreateWindowExW(0x08000080,"Static","Liqvessa test",0x90000000,-30000,-30000,10,10,0,0,0,0);
        menu=CreateWindowExW(0x08080080,"Static","Liqvessa test",0x90000000,-30000,-30000,10,10,0,0,0,0);
        try{
            if(folder==0||menu==0||!SetLayeredWindowAttributes(menu,0,255,Alpha))throw new Exception("fixture");
            var classic=new ClassicExplorer();
            var profile=new ThemeProfile(new(true,true,0),new(true,true,0),new("clear"));
            if(!classic.Update(profile,out var report)||Read(folder)!=191||Read(menu)!=191)throw new Exception(report);
            if(!classic.Update(profile with {Material=new("regular")},out report)||Read(folder)!=217||Read(menu)!=217)throw new Exception(report);
            if(!classic.Update(profile with {ContextMenu=new(false,true,0)},out report)||Read(menu)!=255||Read(folder)!=191)throw new Exception(report);
            ClassicAccent.Contrast=true;
            if(!classic.Update(profile,out report)||(GetWindowLongPtrW(folder,ExStyle)&Layered)!=0||Read(menu)!=255)throw new Exception("contrast");
            ClassicAccent.Contrast=false;
            classic.Update(profile,out report);
            SetLayeredWindowAttributes(menu,0,201,Alpha);
            if(!classic.Update(null,out report)||Read(menu)!=201||(GetWindowLongPtrW(folder,ExStyle)&Layered)!=0)throw new Exception("restore");
        }finally{DestroyWindow(folder);DestroyWindow(menu);}
    }
}
"@
Add-Type -TypeDefinition ("#nullable enable"+[Environment]::NewLine+$source+$test)
[Liqvessa.Runtime.ClassicExplorer]::Check()
'PASS owned Win32 windows, Clear 25%, Regular 15%, independent disable, high contrast, restore, ownership'
