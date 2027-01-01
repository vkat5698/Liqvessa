using System.Diagnostics;
using System.Text.Json;
using Liqvessa.Core;

namespace Liqvessa.Runtime;

public sealed record ShellTargetResult(bool Ok, int Targets, int Changed, int Errors, uint AttachHresult, int ProcessId, string? Error = null, int Color = 0, int Opacity = 0, int Radius = 0, int Rounded = 0,int Optical=0,int OpticalReady=0,int FrameClips=0,int OpticalFallback=0,bool Pending=false,bool StylingSupported=true);

public sealed class ShellSession
{
    public bool Ok { get; private set; } = true;
    public string Report { get; private set; } = "Пуск и панель: не применялись / Start and taskbar: not applied";

    private readonly ClassicAccent classic = new(), classicStart = new(true);
    private bool UseClassic(ShellSurfaceSettings? settings,bool start=false,bool regular=false)
    {
        if(Environment.GetEnvironmentVariable("AURELIS_SHELL_DISABLED")=="1"){Ok=true;Report="Windows 10 · isolated";return true;}
        Ok=(start?classicStart:classic).Update(settings,out var report,regular);Report=report;return Ok;
    }
    private static ShellTargetResult Run(string target, string action, ShellSurfaceSettings? settings = null,MaterialSettings? material=null)
    {
        if (Environment.GetEnvironmentVariable("AURELIS_SHELL_DISABLED") == "1") return new(true, 0, 0, 0, 0, 0);
        string executable = Path.Combine(AppContext.BaseDirectory, "Liqvessa.ShellControl.exe");
        if (!File.Exists(executable)) return new(false, 0, 0, 1, 0, 0, "Shell engine missing");
        var info = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        info.ArgumentList.Add(target);
        info.ArgumentList.Add(action);
        if (settings is not null)
        {
            info.ArgumentList.Add(settings.Color.TrimStart('#'));
            info.ArgumentList.Add(settings.Opacity.ToString(System.Globalization.CultureInfo.InvariantCulture));
            info.ArgumentList.Add(settings.Radius.ToString(System.Globalization.CultureInfo.InvariantCulture));
            info.ArgumentList.Add(material?.Enabled==true?(material.Mode=="regular"?"2":"1"):"0");info.ArgumentList.Add((material?.Refraction??24).ToString());info.ArgumentList.Add((material?.Blur??6).ToString());
        }
        using var process = Process.Start(info) ?? throw new IOException("Cannot start shell engine.");
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(7000))
        {
            process.Kill();
            return new(false, 0, 0, 1, 0, 0, "Shell engine timed out");
        }
        try { return JsonSerializer.Deserialize<ShellTargetResult>(output.GetAwaiter().GetResult(), AgentClient.WireJson) ?? new(false, 0, 0, 1, 0, 0, "No response"); }
        catch (JsonException) { return new(false, 0, 0, 1, 0, 0, errors.GetAwaiter().GetResult()); }
    }

    public void Apply(ThemeProfile profile)
    {
        if(WindowsCompatibility.Windows10){ApplyTaskbar(profile);var ok=Ok;var report=Report;ApplyStart(profile);Ok&=ok;Report=report+" | "+Report;return;}
        var taskbarSettings = profile.ShellTarget(false);
        var startSettings = profile.ShellTarget(true);
        var taskbar = Run("taskbar", taskbarSettings.Enabled ? "apply" : TaskbarOff(profile), taskbarSettings,profile.Material);
        var start = Run("start", startSettings.Enabled ? "apply" : "restore", startSettings,profile.Material);
        Ok = taskbar.Ok && start.Ok;
        Report = (taskbarSettings.Enabled ? Describe("Панель задач / Taskbar", taskbar) : "Панель задач: выключена / Taskbar: off") + " | "
            + (startSettings.Enabled ? Describe("Пуск / Start", start)+" | Поиск Windows: оформление пока не поддерживается / Windows Search: styling not yet supported" : "Пуск: выключен / Start: off");
    }

    public void ApplyStart(ThemeProfile profile)
    {
        if(WindowsCompatibility.Windows10){UseClassic(profile.ShellTarget(true),true,profile.Material.Mode=="regular");return;}
        var settings=profile.ShellTarget(true);
        var result=Run("start",settings.Enabled?"apply":"restore",settings,profile.Material);
        Ok=result.Ok;
        Report=settings.Enabled||!result.Ok?Describe("Пуск / Start",result):"Пуск выключен / Start off";
    }

    public bool RestoreStart()
    {
        if(WindowsCompatibility.Windows10)return UseClassic(null,true);
        var result=Run("start","restore");
        Ok=result.Ok;
        Report=Ok?"Пуск восстановлен / Start restored":Describe("Пуск / Start",result);
        return Ok;
    }

    private static string TaskbarOff(ThemeProfile profile) =>
        profile.ContextMenu.Enabled && !profile.ExcludedProcesses.Contains("explorer.exe", StringComparer.OrdinalIgnoreCase)
            ? "menuonly" : "restore";

    public void ApplyTaskbar(ThemeProfile profile)
    {
        var settings=profile.ShellTarget(false);
        if(WindowsCompatibility.Windows10){UseClassic(settings,false,profile.Material.Mode=="regular");return;}
        var taskbar=Run("taskbar",settings.Enabled?"apply":TaskbarOff(profile),settings,profile.Material);
        Ok=taskbar.Ok;
        Report=settings.Enabled?Describe("Панель задач / Taskbar",taskbar):
            taskbar.Ok?"Панель задач: выключена / Taskbar: off":Describe("Панель задач / Taskbar",taskbar);
    }

    public bool RestoreTaskbar()
    {
        if(WindowsCompatibility.Windows10)return UseClassic(null);
        var taskbar=Run("taskbar","restore");
        Ok=taskbar.Ok;
        Report=Ok?"Панель задач восстановлена / Taskbar restored":Describe("Панель задач / Taskbar",taskbar);
        return Ok;
    }

    public bool Restore()
    {
        if(WindowsCompatibility.Windows10)return RestoreTaskbar() & RestoreStart();
        var taskbar=Run("taskbar","restore");
        var start = Run("start", "restore");
        Ok = taskbar.Ok && start.Ok;
        Report = Ok ? "Пуск и панель восстановлены / Start and taskbar restored" : "Shell recovery incomplete: " + Describe("Taskbar", taskbar) + " | " + Describe("Start", start);
        return Ok;
    }

    private static string Describe(string name, ShellTargetResult result) => result.Ok
        ? $"{name}: {result.Changed}/{result.Targets} системных кистей / system brushes; прозрачность / transparency {100-result.Opacity}%; радиус / radius {result.Radius} px"+(result.Optical>0?$"; GPU {result.OpticalReady}/{result.Optical}":"")+(result.Pending?$"; ожидается кадр, штатный фон: {result.OpticalFallback} / waiting for frame, native background: {result.OpticalFallback}":"")
        : $"{name}: НЕ ПРИМЕНЕНО / NOT APPLIED ({result.Error ?? $"HRESULT 0x{result.AttachHresult:X8}; errors={result.Errors}; targets={result.Targets}"})";
}
