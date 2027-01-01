using System.Runtime.InteropServices;
using Liqvessa.Core;

namespace Liqvessa.Runtime;

[StructLayout(LayoutKind.Sequential)]
public struct NativeStyle
{
    public uint Mask;
    public uint Dark;
    public uint Corner;
    public uint Border;
    public uint Caption;
    public uint Text;
    public uint Backdrop;
    public uint Radius;

    public static NativeStyle From(ThemeProfile profile, bool cooperative = true) => new()
    {
        Mask = WindowsCompatibility.Windows10 ? (profile.WindowRadius.HasValue?65u:1u) : (cooperative && profile.WindowGlass.Enabled && profile.WindowGlass.OtherWindows ? 63u : 31u) | (profile.WindowRadius.HasValue?64u:0u),
        Radius = (uint)(profile.WindowRadius ?? 0),
        Backdrop = 3,
        Dark = profile.DarkTitle ? 1u : 0u,
        Corner = profile.Corner switch { "square" => 1u, "round" => 2u, "small" => 3u, _ => 0u },
        Border = Color(profile.BorderColor), Caption = Color(profile.CaptionColor), Text = Color(profile.TextColor)
    };

    private static uint Color(string color)
    {
        uint rgb = Convert.ToUInt32(color[1..], 16);
        return ((rgb & 255) << 16) | (rgb & 0xFF00) | (rgb >> 16);
    }
}

[StructLayout(LayoutKind.Sequential)]
public struct NativeSnapshot
{
    public ulong Window;
    public ulong ProcessStarted;
    public ulong Marker;
    public uint ProcessId;
    public NativeStyle Style;
}

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
public struct NativeWindow
{
    public ulong Window;
    public uint ProcessId;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Title;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Executable;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string ClassName;
}

public static class NativeEngine
{
    [DllImport("Liqvessa.Engine.dll", CallingConvention = CallingConvention.Cdecl)]
    public static extern int LiqvessaRound(in NativeSnapshot snapshot, int radius);
    [DllImport("Liqvessa.Engine.dll", CallingConvention = CallingConvention.Cdecl)]
    public static extern int LiqvessaEnumerate([Out] NativeWindow[] windows, int capacity);
    [DllImport("Liqvessa.Engine.dll", CallingConvention = CallingConvention.Cdecl)]
    public static extern int LiqvessaCapture(ulong window, ulong marker, out NativeSnapshot snapshot);
    [DllImport("Liqvessa.Engine.dll", CallingConvention = CallingConvention.Cdecl)]
    public static extern int LiqvessaApply(in NativeSnapshot snapshot, in NativeStyle style);
    [DllImport("Liqvessa.Engine.dll", CallingConvention = CallingConvention.Cdecl)]
    public static extern int LiqvessaRestore(in NativeSnapshot snapshot);
    [DllImport("Liqvessa.Engine.dll", CallingConvention = CallingConvention.Cdecl)]
    public static extern int LiqvessaCheck(in NativeSnapshot snapshot);
}
