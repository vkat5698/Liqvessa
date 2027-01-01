using System.Diagnostics;
using System.Text.Json;
using Liqvessa.Core;

namespace Liqvessa.Runtime;

public sealed record ExplorerResult(bool Ok, int Windows, int Targets, int Hooks, int Error, int XamlTargets = 0, int XamlChanged = 0, int XamlError = 0, int XamlNodes = 0, int XamlMicros = 0, int XamlMaxMicros = 0, int MenuChanged = 0, int MenuError = 0, int PreShow = 0,int MaterialStatus=0,int XamlOptical=0,int XamlOpticalReady=0,ulong TreeGlassPaints=0,ulong TreeGlassMisses=0,ulong GpuFrames=0,ulong NativePaints=0,ulong MoveGpuFrames=0,ulong MoveNativePaints=0,int SystemBlurred=0,int NativeFallback=0,bool RestartRequired=false,uint RestartProcessId=0,int MenuOptical=0,int MenuOpticalReady=0,int MenuOpticalFallback=0);

public sealed class ExplorerSession
{
    public bool Ok { get; private set; } = true;
    public string Report { get; private set; } = "Проводник: выключено / Explorer: off";
    private bool applied;
    private readonly ClassicExplorer classic=new();
    private bool Classic(ThemeProfile? profile)
    {
        if(Environment.GetEnvironmentVariable("AURELIS_SHELL_DISABLED")=="1"){Report="Windows 10 · isolated";return Ok=true;}
        Ok=classic.Update(profile,out var report);Report=report;return Ok;
    }

    private static ExplorerResult Run(string action, ThemeProfile? profile = null)
    {
        if (Environment.GetEnvironmentVariable("AURELIS_SHELL_DISABLED") == "1") return new(true, 0, 0, 0, 0);
        string executable = Path.Combine(AppContext.BaseDirectory, "Liqvessa.ExplorerControl.exe");
        if (!File.Exists(executable)) return new(false, 0, 0, 0, 126);
        var info = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        info.ArgumentList.Add(action);
        if (profile is not null) {
            info.ArgumentList.Add("--opacity"); info.ArgumentList.Add(profile.WindowGlass.Opacity.ToString());
            info.ArgumentList.Add("--color"); info.ArgumentList.Add(profile.WindowGlass.TintColor.TrimStart('#'));
            info.ArgumentList.Add("--corner"); info.ArgumentList.Add(NativeStyle.From(profile).Corner.ToString());
            info.ArgumentList.Add("--window-radius");info.ArgumentList.Add((profile.WindowRadius??61).ToString());
            info.ArgumentList.Add("--system-blur");info.ArgumentList.Add(profile.WindowGlass.SystemBlur?(profile.Material.Mode=="regular"?"2":"1"):"0");
            info.ArgumentList.Add("--material-mode");info.ArgumentList.Add(profile.Material.Enabled?(profile.Material.Mode=="regular"?"2":"1"):"0");
            info.ArgumentList.Add("--refraction");info.ArgumentList.Add(profile.Material.Refraction.ToString());info.ArgumentList.Add("--blur");info.ArgumentList.Add(profile.Material.Blur.ToString());
            info.ArgumentList.Add("--dark"); info.ArgumentList.Add(profile.DarkTitle ? "1" : "0");
            bool windows=profile.WindowGlass.Enabled&&profile.WindowGlass.Explorer&&profile.Scope=="userWindows";
            info.ArgumentList.Add("--windows");info.ArgumentList.Add(windows?"1":"0");
            info.ArgumentList.Add("--menus");info.ArgumentList.Add(profile.ContextMenu.Enabled?"1":"0");
            info.ArgumentList.Add("--menu-opacity");info.ArgumentList.Add(profile.ContextMenu.Opacity.ToString());
            info.ArgumentList.Add("--menu-color");info.ArgumentList.Add(profile.ContextMenu.Color.TrimStart('#'));
            info.ArgumentList.Add("--menu-radius");info.ArgumentList.Add(profile.ContextMenu.Radius.ToString());
        }
        using var process = Process.Start(info) ?? throw new IOException("Cannot start Explorer glass engine.");
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(7000)) { process.Kill(); return new(false, 0, 0, 0, 1460); }
        try { return JsonSerializer.Deserialize<ExplorerResult>(output.GetAwaiter().GetResult(), AgentClient.WireJson) ?? new(false, 0, 0, 0, 13); }
        catch (JsonException) { return new(false, 0, 0, 0, 13); }
    }

    public void Apply(ThemeProfile profile)
    {
        if(WindowsCompatibility.Windows10){Classic(profile);return;}
        if ((!profile.ContextMenu.Enabled&&(!profile.WindowGlass.Enabled || !profile.WindowGlass.Explorer || profile.Scope != "userWindows"))
            || profile.ExcludedProcesses.Contains("explorer.exe", StringComparer.OrdinalIgnoreCase))
        {
            if (applied) Restore();
            return;
        }
        applied = true;
        var result = Run("apply", profile);
        bool waitingForWindow=result.Targets==0&&result.XamlTargets==0&&result.XamlError==50;
        Ok = result.Ok && (result.XamlError == 0||waitingForWindow) && result.MenuError == 0&&result.MaterialStatus>=0;
        Report = result.Ok
            ? $"Проводник / Explorer: {result.Windows}/{result.Targets} окон / windows; панель / command bar: " + (waitingForWindow?"ожидается окно / waiting for a window":result.XamlError != 0 ? $"ошибка / error {result.XamlError}" : result.XamlTargets == 0 ? "подключается / connecting" : $"{result.XamlChanged}/{result.XamlTargets}")
            : result.Error==1306
                ? "В Проводнике остался движок предыдущей версии. Перезапустите Проводник или выйдите из Windows, затем примените оформление снова / Explorer still has an older engine loaded. Restart Explorer or sign out, then apply again."
                : $"Проводник / Explorer: НЕ ПРИМЕНЕНО / NOT APPLIED (error {result.Error})";
        if(result.NativeFallback>0)Report+=$" | Классические окна: штатное оформление / Classic shell: native appearance ({result.NativeFallback})";
        if(profile.WindowRadius is int radius&&result.Ok&&result.Windows>0)Report+=$" | Радиус Проводника / Explorer radius: {radius} px; собственные кнопки / custom captions; развёрнутое окно — прямые углы / maximized — square";
        if(profile.ContextMenu.Enabled)Report += result.MenuError!=0?$" | Меню / Menus: ошибка / error 0x{result.MenuError:X8}":$" | Меню / Menus: {(result.MenuOpticalFallback>0?$"ожидается кадр, штатный фон: {result.MenuOpticalFallback} / waiting for frame, native background: {result.MenuOpticalFallback}":result.MenuChanged==0?"ожидает открытия / waiting for a menu":$"{result.MenuChanged} объектов / objects")}";
        if(profile.WindowGlass.Enabled&&profile.WindowGlass.SystemBlur&&!profile.Material.Enabled)Report+=$" | Системное размытие / System blur: {result.SystemBlurred}/{result.Windows}";
        if(profile.Material.Enabled)Report+=$" | GPU: {(result.Windows==0?"no windows":result.MaterialStatus==0?"live":result.MaterialStatus>0?"connecting":"error "+result.MaterialStatus)}; XAML {result.XamlOpticalReady}/{result.XamlOptical}";
    }

    public bool Restore()
    {
        if(WindowsCompatibility.Windows10)return Classic(null);
        var result = Run("restore");
        Ok = result.Ok && result.Windows == 0 && result.XamlChanged == 0 && result.MenuChanged == 0;
        if (Ok) applied = false;
        Report = Ok ? "Проводник: восстановлен / Explorer: restored" : $"Проводник: восстановление не завершено / recovery pending ({result.Error})";
        return Ok;
    }
}
