using System.Runtime.InteropServices;
using System.Text;

namespace Liqvessa.Runtime;

// A product event source, not UI automation. The callback only wakes the agent;
// all profile changes remain serialized on its normal command loop.
public sealed class DesktopEvents : IDisposable
{
    private readonly SemaphoreSlim changed = new(0, 1);
    private readonly ManualResetEventSlim ready = new();
    private readonly WinEvent callback;
    private readonly Thread thread;
    private uint threadId;
    private volatile bool disposed;
    public bool Available { get; private set; }
    public DesktopEvents()
    {
        callback = OnEvent;
        thread = new Thread(Pump) { IsBackground = true, Name = "Liqvessa desktop events" };
        thread.Start();
        ready.Wait(TimeSpan.FromSeconds(3));
    }
    public Task WaitAsync() => changed.WaitAsync();
    private void OnEvent(nint hook, uint code, nint window, int objectId, int child, uint eventThread, uint time)
    {
        if(WindowsCompatibility.Windows10 && !disposed && window!=0 && objectId==0 && child==0){
            var cls=new StringBuilder(80);
            GetClassName(window,cls,cls.Capacity);
            if(cls.ToString() is "#32768" or "Windows.UI.Core.CoreWindow"){
                try { if(changed.CurrentCount==0)changed.Release(); } catch(SemaphoreFullException){}
                return;
            }
        }
        if (disposed || window == 0 || objectId != 0 || child != 0 || GetAncestor(window, 2) != window || GetWindow(window, 4) != 0) return;
        if ((GetWindowLongPtr(window, -20).ToInt64() & 0x08000080) != 0) return; // tools and no-activate popups
        var name = new StringBuilder(100);
        GetClassName(window, name, name.Capacity);
        if (name.ToString().StartsWith("Liqvessa.", StringComparison.Ordinal) || name.ToString() is "ConsoleWindowClass" or "tooltips_class32") return;
        try { if (changed.CurrentCount == 0) changed.Release(); }
        catch (SemaphoreFullException) { }
    }
    private void Pump()
    {
        threadId = GetCurrentThreadId();
        PeekMessage(out _, 0, 0, 0, 0); // create this thread's message queue before signalling ready
        nint hook = SetWinEventHook(0x8000, WindowsCompatibility.Windows10?0x8003u:0x8002u, 0, callback, 0, 0, 0);
        Available = hook != 0;
        ready.Set();
        try { while (GetMessage(out var message, 0, 0, 0) > 0) { TranslateMessage(ref message); DispatchMessage(ref message); } }
        finally { if (hook != 0) UnhookWinEvent(hook); }
    }
    public void Dispose()
    {
        disposed = true;
        if (threadId != 0) PostThreadMessage(threadId, 0x12, 0, 0);
        thread.Join(2000);
        // The semaphore may still have an outstanding asynchronous waiter.
    }
    private delegate void WinEvent(nint hook, uint code, nint window, int objectId, int child, uint eventThread, uint time);
    [StructLayout(LayoutKind.Sequential)] private struct Message { public nint window; public uint code; public nuint word; public nint parameter; public uint time; public int x, y; public uint extra; }
    [DllImport("user32.dll")] private static extern nint SetWinEventHook(uint min, uint max, nint module, WinEvent callback, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(nint hook);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint window, uint mode);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint window, uint mode);
    [DllImport("user32.dll", EntryPoint="GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint window, StringBuilder name, int count);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern bool PeekMessage(out Message message, nint window, uint min, uint max, uint remove);
    [DllImport("user32.dll")] private static extern int GetMessage(out Message message, nint window, uint min, uint max);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(ref Message message);
    [DllImport("user32.dll")] private static extern nint DispatchMessage(ref Message message);
    [DllImport("user32.dll")] private static extern bool PostThreadMessage(uint thread, uint code, nuint word, nint parameter);
}
