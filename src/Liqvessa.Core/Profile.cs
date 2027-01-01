using System.Text.RegularExpressions;

namespace Liqvessa.Core;

public sealed record ThemeProfile
{
    public int SchemaVersion { get; init; } = 1;
    public string Name { get; init; } = "Obsidian Gold";
    public string Language { get; init; } = "ru";
    public string Scope { get; init; } = "preview";
    public bool DarkTitle { get; init; } = true;
    public string Corner { get; init; } = "round";
    public int? WindowRadius { get; init; }
    public MaterialSettings Material { get; init; } = new();
    public string BorderColor { get; init; } = "#C8AA70";
    public string CaptionColor { get; init; } = "#202331";
    public string TextColor { get; init; } = "#F1EFEA";
    public string[] ExcludedProcesses { get; init; } = ["chrome.exe", "msedge.exe", "firefox.exe"];
    public ShellConcept Shell { get; init; } = new();
    public GlassSettings Glass { get; init; } = new();
    public WindowGlassSettings WindowGlass { get; init; } = new();
    public ShellSurfaceSettings ContextMenu { get; init; } = new() { Radius = 8 };

    public void Validate()
    {
        if (SchemaVersion != 1) throw new InvalidDataException("Unsupported profile schema / Неподдерживаемая версия профиля.");
        if (string.IsNullOrWhiteSpace(Name) || Name.Length > 80) throw new InvalidDataException("Profile name: 1–80 characters.");
        if (Language is not ("ru" or "en")) throw new InvalidDataException("Language: ru / en.");
        if (Scope is not ("preview" or "userWindows")) throw new InvalidDataException("Unknown window scope.");
        if (Corner is not ("default" or "square" or "round" or "small")) throw new InvalidDataException("Unknown corner mode.");
        if(WindowRadius is < 0 or > 60)throw new InvalidDataException("Window radius: 0..60.");
        if(Material is null||Material.Mode is not ("clear" or "regular")||Material.Refraction is < 0 or > 48||Material.Blur is < 0 or > 30)throw new InvalidDataException("Invalid live material settings.");
        foreach (string? color in new[] { BorderColor, CaptionColor, TextColor })
            if (color is null || !Regex.IsMatch(color, "^#[0-9a-fA-F]{6}\\z")) throw new InvalidDataException("Color must be #RRGGBB.");
        if (ExcludedProcesses is null || ExcludedProcesses.Length > 64 || ExcludedProcesses.Any(name =>
            string.IsNullOrWhiteSpace(name) || name.Length > 100 || !Regex.IsMatch(name, "^[a-zA-Z0-9_. -]+\\.exe\\z", RegexOptions.IgnoreCase)))
            throw new InvalidDataException("Exclusions: up to 64 executable file names (example: chrome.exe).");
        if (Shell is null || Shell.StartWidth is < 320 or > 960 || Shell.TaskbarOpacity is < 20 or > 100)
            throw new InvalidDataException("Shell concept range is invalid.");
        if (Glass is null) throw new InvalidDataException("Missing glass settings.");
        Glass.Validate();
        if (WindowGlass is null) throw new InvalidDataException("Missing window glass settings.");
        if (WindowGlass.Opacity is < 0 or > 100 || !Regex.IsMatch(WindowGlass.TintColor ?? "", "^#[0-9a-fA-F]{6}\\z")) throw new InvalidDataException("Invalid Explorer background.");
        Shell.Start?.Validate(); Shell.Taskbar?.Validate();
        if(ContextMenu is null)throw new InvalidDataException("Missing context menu settings.");
        ContextMenu.Validate();
    }

    public ShellSurfaceSettings ShellTarget(bool start) => (start ? Shell.Start : Shell.Taskbar)
        ?? new() { Enabled = Shell.Enabled, Color = CaptionColor, Opacity = Shell.TaskbarOpacity, Radius = 8 };

    private static ThemeProfile Collection(string name,string color,string accent,int radius,int opacity,int blur,int lens) => new() {
        Name=name, BorderColor=accent, CaptionColor=color, WindowRadius=radius,
        Material=new(){Blur=blur,Refraction=lens,Mode=blur>15?"regular":"clear"},
        WindowGlass=new(){TintColor=color,Opacity=opacity},
        ContextMenu=new(){Color=color,Radius=radius,Opacity=opacity+12},
        Shell=new(){Start=new(){Color=color,Radius=radius,Opacity=opacity+6},Taskbar=new(){Color=color,Radius=radius/2,Opacity=opacity}}
    };

    public static IReadOnlyList<ThemeProfile> Presets { get; } =
    [
        new(),
        new() { Name = "Arctic Silver", BorderColor = "#A9C9E7", CaptionColor = "#DCE6F0", TextColor = "#17283B", DarkTitle = false, Glass = new() { Scene = 2, Blur = 5, Tint = 20, Radius = 40 } },
        new() { Name = "Amethyst Night", BorderColor = "#BBA0ED", CaptionColor = "#29213B", TextColor = "#F1EAFB", Glass = new() { Scene = 1, Refraction = 80, Shine = 90 } },
        Collection("Midnight Tide","#081D38","#69CAFF",18,22,14,32),
        Collection("Jade Mist","#123B37","#89E6BC",26,35,20,19),
        Collection("Ember Silk","#401E2B","#FFAF89",12,41,9,25)
    ];
}

public sealed record ShellConcept
{
    public bool Enabled { get; init; }
    public ShellSurfaceSettings? Start { get; init; }
    public ShellSurfaceSettings? Taskbar { get; init; }
    public int StartWidth { get; init; } = 560;
    public int TaskbarOpacity { get; init; } = 85;
}

public sealed record ShellSurfaceSettings
{
    public bool Enabled { get; init; }
    public string Color { get; init; } = "#29213B";
    public int Opacity { get; init; } = 30;
    public int Radius { get; init; } = 24;
    public void Validate()
    {
        if (Opacity is < 0 or > 100 || Radius is < 0 or > 64 || !Regex.IsMatch(Color ?? "", "^#[0-9a-fA-F]{6}\\z"))
            throw new InvalidDataException("Invalid shell surface settings.");
    }
}

public sealed record ActiveState(bool Enabled, ThemeProfile Profile)
{
    // Older scoped profiles can contain an enabled Start style that was never applied.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool ManagesStart { get; init; }
}
public sealed record MaterialSettings
{
    public bool Enabled { get; init; }
    public bool AllowCaptureExclusion { get; init; }
    public string Mode { get; init; } = "clear";
    public int Refraction { get; init; } = 24;
    public int Blur { get; init; } = 6;
}

public static class CapturePolicy
{
    public static bool Blocked(bool remoteDesktop,bool remoteSoftware,bool localConfirmed)=>remoteDesktop||(remoteSoftware&&!localConfirmed);
    public static ThemeProfile Normalize(ThemeProfile profile,bool remoteAccess) =>
        profile.Material is {Enabled:true} material&&(!material.AllowCaptureExclusion||remoteAccess)
            ? profile with {Material=profile.Material with {Enabled=false}} : profile;
}

public sealed record WindowGlassSettings
{
    public bool SystemBlur { get; init; } = true;
    public bool Enabled { get; init; }
    public int Opacity { get; init; } = 15;
    public string TintColor { get; init; } = "#202331";
    public bool Explorer { get; init; } = true;
    public bool OtherWindows { get; init; } = true;
}

public sealed record GlassSettings
{
    public bool Enabled { get; init; } = true;
    public bool DesktopAcrylic { get; init; } = true;
    public double Blur { get; init; } = 3;
    public double Refraction { get; init; } = 64;
    public double Tint { get; init; } = 12;
    public double Shine { get; init; } = 75;
    public double Radius { get; init; } = 44;
    public int Scene { get; init; }
    public bool Animate { get; init; }

    public void Validate()
    {
        if (!double.IsFinite(Blur) || Blur is < 0 or > 24 || !double.IsFinite(Refraction) || Refraction is < 0 or > 120
            || !double.IsFinite(Tint) || Tint is < 0 or > 75 || !double.IsFinite(Shine) || Shine is < 0 or > 100
            || !double.IsFinite(Radius) || Radius is < 16 or > 64 || Scene is < 0 or > 2)
            throw new InvalidDataException("Glass settings are outside supported ranges / Параметры стекла вне допустимого диапазона.");
    }
}
