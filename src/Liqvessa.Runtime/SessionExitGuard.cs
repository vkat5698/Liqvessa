using System.Runtime.InteropServices;

namespace Liqvessa.Runtime;

// Closing to tray must never veto Windows sign-out/shutdown.
public sealed class SessionExitGuard : IDisposable
{
    private nint window;
    private readonly Procedure procedure;
    private readonly Action<bool> changed;
    public SessionExitGuard(nint window,Action<bool> changed)
    {
        this.window=window;this.changed=changed;procedure=Receive;
        if(!SetWindowSubclass(window,procedure,0x41555253,0))throw new InvalidOperationException("Cannot observe the settings window session lifecycle.");
    }
    private nint Receive(nint h,uint message,nuint w,nint l,nuint id,nuint data)
    {
        try{if(message==0x11)changed(true);if(message==0x16)changed(w!=0);}
        catch{ }
        if(message==0x82){RemoveWindowSubclass(h,procedure,id);window=0;}
        return DefSubclassProc(h,message,w,l);
    }
    public void Dispose(){if(window!=0){RemoveWindowSubclass(window,procedure,0x41555253);window=0;}}
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]private delegate nint Procedure(nint h,uint m,nuint w,nint l,nuint id,nuint data);
    [DllImport("comctl32.dll")]private static extern bool SetWindowSubclass(nint h,Procedure p,nuint id,nuint data);
    [DllImport("comctl32.dll")]private static extern bool RemoveWindowSubclass(nint h,Procedure p,nuint id);
    [DllImport("comctl32.dll")]private static extern nint DefSubclassProc(nint h,uint m,nuint w,nint l);
}
