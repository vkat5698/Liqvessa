using System.Runtime.InteropServices;

namespace Liqvessa.Runtime;

public enum TrayAction { Settings = 1, Restore = 2, Exit = 3 }

// A lightweight Win32 tray host. The agent does not load WinUI at sign-in.
public sealed class NativeTray : IDisposable
{
    private const uint Callback = 0x8001, InvokeAction = 0x8002, Recreate = 0x8003;
    private readonly Action<TrayAction> action;
    private readonly Func<bool> english;
    private readonly ManualResetEventSlim initialized = new(false);
    private readonly Thread? thread;
    private readonly WindowProcedure procedure;
    private nint window, icon;
    private uint taskbarCreated;
    private volatile bool ready;
    private int registrations;
    private bool disposed;
    public bool Ready => ready;
    public int Registrations => Volatile.Read(ref registrations);
    public nint Handle => window;

    public NativeTray(Action<TrayAction> action, Func<bool> english, bool enabled = true)
    {
        this.action = action; this.english = english; procedure = Receive;
        if (!enabled) { initialized.Set(); return; }
        thread = new Thread(Run) { IsBackground = true, Name = "Liqvessa notification area" };
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        initialized.Wait(TimeSpan.FromSeconds(3));
    }
    public void PostAction(TrayAction value) { if (window != 0) PostMessage(window, InvokeAction, (nuint)value, 0); }
    // Also used by the bounded owned fixture; never restarts Explorer.
    public void RecreateIcon() { if (window != 0) PostMessage(window, Recreate, 0, 0); }
    private void Run()
    {
        try
        {
            string name = "Liqvessa.Agent.Tray." + Environment.ProcessId;
            var registration = new WindowClass { Size = (uint)Marshal.SizeOf<WindowClass>(), Procedure = procedure,
                Instance = GetModuleHandle(null), ClassName = name };
            if (RegisterClassEx(ref registration) == 0) return;
            window = CreateWindowEx(0, name, "Liqvessa", 0x80000000, 0, 0, 0, 0, 0, 0, registration.Instance, 0);
            if (window == 0) return;
            SetTimer(window,1,1000,0);
            taskbarCreated = RegisterWindowMessage("TaskbarCreated");
            icon = LoadImage(0, Path.Combine(AppContext.BaseDirectory, "Assets", "Liqvessa.ico"), 1, 32, 32, 0x10);
            AddIcon(); initialized.Set();
            while (GetMessage(out var message, 0, 0, 0) > 0) { TranslateMessage(ref message); DispatchMessage(ref message); }
        }
        finally
        {
            RemoveIcon(); if (icon != 0) { DestroyIcon(icon); icon = 0; }
            if (window != 0) { DestroyWindow(window); window = 0; }
            initialized.Set();
        }
    }
    private NotifyData Data() => new() { Size = (uint)Marshal.SizeOf<NotifyData>(), Window = window, Id = 1,
        Flags = 7, Callback = Callback, Icon = icon, Tip = "Liqvessa", Info = "", InfoTitle = "" };
    private void AddIcon()
    {
        if (window == 0 || icon == 0) { ready = false; return; }
        var data = Data(); ready = ShellNotifyIcon(0, ref data);
        if (ready) { Interlocked.Increment(ref registrations);data.Version = 4; ShellNotifyIcon(4, ref data); }
    }
    private void RemoveIcon() { if (window != 0) { var data = Data(); ShellNotifyIcon(2, ref data); } ready = false; }
    private void Menu()
    {
        var menu = CreatePopupMenu(); if (menu == 0) return;
        try
        {
            bool en = english(); AppendMenu(menu, 0, 1, en ? "Settings" : "Настройки");
            AppendMenu(menu, 0, 2, en ? "Restore appearance" : "Восстановить оформление");
            AppendMenu(menu, 0x800, 0, null); AppendMenu(menu, 0, 3, en ? "Exit Liqvessa" : "Выйти из Liqvessa");
            GetCursorPos(out var point); SetForegroundWindow(window);
            uint selected = TrackPopupMenu(menu, 0x100 | 2, point.X, point.Y, 0, window, 0);
            PostMessage(window, 0, 0, 0);
            if (selected is >= 1 and <= 3) action((TrayAction)selected);
        }
        finally { DestroyMenu(menu); }
    }
    private nint Receive(nint h, uint message, nuint w, nint l)
    {
        try
        {
            if (message == taskbarCreated && taskbarCreated != 0) { ready = false; AddIcon(); return 0; }
            if (message == Recreate) { RemoveIcon(); AddIcon(); return 0; }
            if (message == 0x113) { if(!ready)AddIcon();return 0; }
            if (message == InvokeAction && w is >= 1 and <= 3) { action((TrayAction)w); return 0; }
            if (message == Callback)
            {
                uint notification = (uint)((long)l & 0xffff);
                if (notification is 0x202 or 0x203 or 0x400 or 0x401) action(TrayAction.Settings);
                else if (notification is 0x205 or 0x7b) Menu();
                return 0;
            }
            if (message == 0x11) return 1; // Do not block Windows sign-out.
            if (message == 0x10) { RemoveIcon();DestroyWindow(h); return 0; }
            if (message == 2) { PostQuitMessage(0); return 0; }
        }
        catch { /* No managed exception may cross a native window procedure. */ }
        return DefWindowProc(h, message, w, l);
    }
    public void Dispose()
    {
        if (disposed) return; disposed = true;
        if (window != 0) PostMessage(window, 0x10, 0, 0);
        if (thread?.IsAlive == true) thread.Join(3000);
        // Do not dispose the readiness event if an OS call still owns the thread.
        if (thread?.IsAlive != true) initialized.Dispose();
    }
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate nint WindowProcedure(nint h, uint m, nuint w, nint l);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] private struct WindowClass
    { public uint Size, Style; public WindowProcedure Procedure; public int ClassExtra, WindowExtra; public nint Instance, Icon, Cursor, Background; public string? MenuName, ClassName; public nint SmallIcon; }
    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct Message { public nint Window; public uint Id; public nuint W; public nint L; public uint Time; public Point Point; public uint Private; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] private struct NotifyData
    {
        public uint Size; public nint Window; public uint Id, Flags, Callback; public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string InfoTitle;
        public uint InfoFlags; public Guid Guid; public nint BalloonIcon;
    }
    [DllImport("shell32.dll", EntryPoint = "Shell_NotifyIconW", CharSet = CharSet.Unicode)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool ShellNotifyIcon(uint command, ref NotifyData data);
    [DllImport("kernel32.dll", EntryPoint = "GetModuleHandleW", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandle(string? name);
    [DllImport("user32.dll", EntryPoint = "RegisterClassExW", CharSet = CharSet.Unicode)] private static extern ushort RegisterClassEx(ref WindowClass value);
    [DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode)] private static extern nint CreateWindowEx(uint ex, string cls, string title, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint data);
    [DllImport("user32.dll", EntryPoint = "DefWindowProcW")] private static extern nint DefWindowProc(nint h, uint m, nuint w, nint l);
    [DllImport("user32.dll", EntryPoint = "RegisterWindowMessageW", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string value);
    [DllImport("user32.dll", EntryPoint = "LoadImageW", CharSet = CharSet.Unicode)] private static extern nint LoadImage(nint i, string path, uint type, int x, int y, uint flags);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(nint h);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint h);
    [DllImport("user32.dll", EntryPoint = "PostMessageW")] private static extern bool PostMessage(nint h, uint m, nuint w, nint l);
    [DllImport("user32.dll", EntryPoint = "GetMessageW")] private static extern int GetMessage(out Message value, nint h, uint min, uint max);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(ref Message value);
    [DllImport("user32.dll", EntryPoint = "DispatchMessageW")] private static extern nint DispatchMessage(ref Message value);
    [DllImport("user32.dll")] private static extern void PostQuitMessage(int code);
    [DllImport("user32.dll")] private static extern nint CreatePopupMenu();
    [DllImport("user32.dll", EntryPoint = "AppendMenuW", CharSet = CharSet.Unicode)] private static extern bool AppendMenu(nint menu, uint flags, nuint id, string? text);
    [DllImport("user32.dll")] private static extern uint TrackPopupMenu(nint menu, uint flags, int x, int y, int reserved, nint window, nint rectangle);
    [DllImport("user32.dll")] private static extern bool DestroyMenu(nint menu);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint h);
    [DllImport("user32.dll")] private static extern nuint SetTimer(nint h,nuint id,uint interval,nint callback);
}
