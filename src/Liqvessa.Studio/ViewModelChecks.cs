using System.Text.Json;
using System.Windows.Input;
using Liqvessa.Core;
using Liqvessa.Runtime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Liqvessa.Studio;

// Diagnostic entry point. Requires an isolated data directory and disables real shell effects.
internal static class ViewModelChecks
{
    public static async Task Run(StudioViewModel vm, string output, FrameworkElement? root = null)
    {
        var passed = new List<string>();
        if (Environment.GetEnvironmentVariable("AURELIS_SHELL_DISABLED") != "1" ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("AURELIS_DATA_DIR")))
            throw new InvalidOperationException("View-model checks require isolated AURELIS_DATA_DIR and AURELIS_SHELL_DISABLED=1.");
        void Check(bool okay, string name) { if (!okay) throw new InvalidOperationException(name); passed.Add(name); }
        async Task RunCommand(ICommand command)
        {
            command.Execute(null);
            var timeout = DateTime.UtcNow.AddSeconds(50);
            while (vm.IsBusy && DateTime.UtcNow < timeout) await Task.Delay(25);
            if (vm.IsBusy) throw new TimeoutException("Command did not complete.");
        }
        ThemeProfile Read() => ProfileStore.Read(Path.Combine(ProfileStore.Root, "profile.json"));
        try
        {
            passed.AddRange(await EnableAllChecks.Run(vm, root));
            passed.AddRange(EditorStartupChecks.Run());
            passed.AddRange(await SectionApplyChecks.Run());
            vm.LocalWorkConfirmed=true;Check(vm.LocalWorkConfirmed&&vm.CanUseLiveCapture,"Explicit local use unlocks live material for this Studio process");
            int localNotifications=0;System.ComponentModel.PropertyChangedEventHandler localObserver=(_,_)=>localNotifications++;
            vm.PropertyChanged+=localObserver;vm.LocalWorkConfirmed=true;vm.PropertyChanged-=localObserver;
            Check(localNotifications==0,"A repeated local-confirmation binding value is idempotent");
            vm.LocalWorkConfirmed=false;vm.AllowCaptureExclusion=false;Check(!LocalCaptureSession.IsConfirmed&&!vm.LocalWorkConfirmed,"Local confirmation is revoked independently of saved profiles");
            vm.NavigateCommand.Execute("start");
            vm.LiveMaterial=true;Check(!vm.LiveMaterial,"Live capture is off until exclusion permission is explicitly enabled");
            vm.AllowCaptureExclusion=true;
            vm.LocalWorkConfirmed=true;
            vm.LiveMaterial=true;vm.MaterialModeIndex=0;await RunCommand(vm.SaveCommand);Check(Read().Material is {Enabled:true,Mode:"clear"},"Clear live material persists");
            vm.MaterialModeIndex=1;vm.MaterialRefraction=24;vm.MaterialBlur=6;await RunCommand(vm.SaveCommand);Check(Read().Material is {Enabled:true,Mode:"regular",Refraction:24,Blur:6},"Regular remains a separate selectable mode");
            vm.LiveMaterial=false;
            vm.SystemBlur=false;await RunCommand(vm.SaveCommand);Check(!Read().WindowGlass.SystemBlur&&!Read().Material.Enabled,"System blur can be disabled independently without enabling desktop capture");vm.SystemBlur=true;
            vm.ShellTint = "#FF0000"; vm.ShellTransparency = 0; vm.ShellRadius = 48;
            await RunCommand(vm.SaveCommand);
            Check(Read().ShellTarget(true) is { Color: "#FF0000", Opacity: 100, Radius: 48 }, "Start properties reach saved JSON");
            Check(Read().ShellTarget(false).Color != "#FF0000", "Start editor preserves taskbar color");
            vm.NavigateCommand.Execute("taskbar");
            vm.ShellTint = "#0000FF"; vm.ShellTransparency = 100; vm.ShellRadius = 0;
            await RunCommand(vm.SaveCommand);
            Check(Read().ShellTarget(false) is { Color: "#0000FF", Opacity: 0, Radius: 0 }, "Taskbar editor supports both transparency and radius extremes");
            Check(Read().ShellTarget(true).Opacity == 100, "Taskbar editor preserves Start opacity");
            vm.NavigateCommand.Execute("start"); await RunCommand(vm.ApplyShellCommand);
            Check(Read().ShellTarget(true).Enabled && !Read().ShellTarget(false).Enabled, "Start button enables only Start");
            var state = JsonSerializer.Deserialize<ActiveState>(File.ReadAllText(Path.Combine(ProfileStore.Root, "active.json")), ProfileStore.Json)!;
            Check(state.Enabled && state.Profile.ShellTarget(true).Color == "#FF0000" && !state.Profile.ShellTarget(false).Enabled, "Agent receives independent Start profile through real IPC");
            vm.NavigateCommand.Execute("taskbar"); await RunCommand(vm.ApplyShellCommand);
            Check(Read().ShellTarget(true).Enabled && Read().ShellTarget(false).Enabled, "Taskbar button preserves active Start");
            vm.LiveMaterial=true;await RunCommand(vm.ScreenshotCommand);
            Check(!Read().Material.Enabled&&Read().ShellTarget(true).Enabled&&Read().ShellTarget(false).Enabled,"Screenshot mode disables live capture without disabling styled surfaces");
            await RunCommand(vm.ScreenshotCommand);
            Check(!Read().Material.Enabled&&Read().Material.Mode=="regular","Screenshot command cannot re-enable capture exclusion");
            vm.LiveMaterial=false;
            vm.NavigateCommand.Execute("start"); await RunCommand(vm.DisableShellCommand);
            Check(!Read().ShellTarget(true).Enabled && Read().ShellTarget(false).Enabled, "Disable Start preserves active taskbar");
            vm.NavigateCommand.Execute("menus");vm.ShellTint="#123456";vm.ShellTransparency=100;vm.ShellRadius=32;
            await RunCommand(vm.ApplyShellCommand);
            Check(Read().ContextMenu is {Enabled:true,Color:"#123456",Opacity:0,Radius:32},"Menu settings and activation reach agent through real IPC");
            Check(!Read().ShellTarget(true).Enabled&&Read().ShellTarget(false).Enabled&&!Read().WindowGlass.Enabled,"Menu apply preserves Start/taskbar/window activation independently");
            vm.LiveMaterial=true;
            await RunCommand(vm.RestoreCommand);
            Check(!Read().ShellTarget(true).Enabled && !Read().ShellTarget(false).Enabled && !Read().WindowGlass.Enabled&&!Read().ContextMenu.Enabled, "Global restore clears all activation flags");
            Check(!Read().Material.Enabled&&Read().WindowRadius is null,"Global restore also disables live capture and custom clipping");
            vm.NavigateCommand.Execute("taskbar"); await RunCommand(vm.ApplyShellCommand);
            Check(!Read().ShellTarget(true).Enabled && Read().ShellTarget(false).Enabled && !Read().WindowGlass.Enabled, "Applying taskbar after restore does not revive other targets");
            await RunCommand(vm.RestoreCommand);
            vm.ExplorerTransparency = 0; vm.ExplorerTint = "#123456"; vm.CornerIndex = 1;
            await RunCommand(vm.SaveCommand);
            Check(Read().WindowGlass is { Opacity: 100, TintColor: "#123456" } && Read().Corner == "square", "Explorer controls reach background and DWM profile");
            vm.WindowsRadius=30;await RunCommand(vm.SaveCommand);Check(Read().WindowRadius==30,"Windows radius slider retains a genuine 30 px value");
            vm.WindowsRadius=60;await RunCommand(vm.SaveCommand);Check(Read().WindowRadius==60,"Windows radius supports 60 px without mapping to 8 px");
            vm.WindowsRadius=40;
            Check(vm.WindowsCornerStatus.Contains("40")&&vm.WindowsCornerStatus.Contains("Применить"),"Requested 40 px requires Apply instead of falsely claiming it was already applied");
            Check(vm.PreviewCorner.TopLeft==40,"Explorer sketch depicts the requested real contour");
            vm.LanguageCommand.Execute(null);
            Check(vm.WindowsCornerStatus.Contains("40")&&vm.WindowsCornerStatus.Contains("Apply"),"English editor also distinguishes requested from applied radius");
            vm.LanguageCommand.Execute(null);
            vm.CornerIndex=2;
            Check(!vm.CustomWindowRadius&&vm.PreviewCorner.TopLeft==8,"Selecting native round clears custom clipping and updates framed sketch");
            vm.CustomWindowRadius=false;await RunCommand(vm.SaveCommand);Check(Read().WindowRadius is null,"Native Windows corners can be restored independently");
            vm.NavigateCommand.Execute("start");vm.ShellRadius=60;await RunCommand(vm.SaveCommand);Check(Read().ShellTarget(true).Radius==60,"Start radius 60 survives saving");
            vm.NavigateCommand.Execute("taskbar");vm.ShellRadius=30;await RunCommand(vm.SaveCommand);Check(Read().ShellTarget(false).Radius==30&&Read().ShellTarget(true).Radius==60,"Taskbar radius is independent of Start");
            vm.NavigateCommand.Execute("windows");
            vm.Exclusions = "explorer.exe; example.exe"; vm.PresetIndex = 2;
            await RunCommand(vm.SaveCommand);
            Check(Read().WindowGlass.TintColor == "#29213B" && Read().WindowGlass.Opacity == 100 && Read().ExcludedProcesses.Contains("explorer.exe"), "Preset updates material palette while preserving opacity and exclusions");
            vm.Exclusions="";await RunCommand(vm.ApplyWindowGlassCommand);
            vm.ExplorerTransparency=50;await Task.Delay(1200);
            var live50=JsonSerializer.Deserialize<ActiveState>(File.ReadAllText(Path.Combine(ProfileStore.Root,"active.json")),ProfileStore.Json)!;
            Check(live50.Profile.WindowGlass.Opacity==50 && vm.ExplorerValue.Contains("50%"),"Window slider applies 50 percent through IPC without an Apply click");
            var reloaded=new StudioViewModel(_=>Task.FromResult<string?>(null));Check(reloaded.ExplorerTransparency==50&&reloaded.ExplorerValue.Contains("50%"),"Reopened editor shows active opacity instead of stale saved opacity");reloaded.StopPreview();
            vm.ExplorerTransparency=100;await Task.Delay(1200);
            var live100=JsonSerializer.Deserialize<ActiveState>(File.ReadAllText(Path.Combine(ProfileStore.Root,"active.json")),ProfileStore.Json)!;
            Check(live100.Profile.WindowGlass.Opacity==0 && !live100.Profile.ShellTarget(true).Enabled && !live100.Profile.ContextMenu.Enabled,"Window slider applies 100 percent without enabling other surfaces");
            await AgentClient.Send(new("stop"));await vm.RefreshAgentAsync();
            Check(!vm.ExplorerValue.Contains(vm.Labels["OpacityActual"],StringComparison.Ordinal),"Disconnected agent clears the applied opacity indication");
            await RunCommand(vm.RestoreCommand);
            Check(vm.Labels["LiquidGlass"].Contains("Демонстрация"), "Demo is explicitly labelled in Russian");
            vm.LanguageCommand.Execute(null);
            Check(vm.Labels["LiquidGlass"].Contains("demo") && vm.ShellApplyLabel.Contains("taskbar"), "English labels follow selected target");
            await RunCommand(vm.SaveCommand);
            Check(Read().Language == "en", "Language persists in JSON");
            // Removing the technical status footer must not also hide errors.
            var validTint=vm.ExplorerTint;
            vm.ExplorerTint="#invalid";await RunCommand(vm.SaveCommand);
            var notice=root?.FindName("OperationErrorNotice") as InfoBar;
            Check(notice is {IsOpen:true,Visibility:Visibility.Visible}, "Failed action is visible even with the diagnostic footer hidden");
            vm.ExplorerTint=validTint;await RunCommand(vm.SaveCommand);
            Check(notice is {IsOpen:false,Visibility:Visibility.Collapsed}, "A successful retry clears the visible action error");
            File.WriteAllText(output, JsonSerializer.Serialize(new { ok = true, passed }, ProfileStore.Json));
        }
        catch (Exception error)
        {
            File.WriteAllText(output, JsonSerializer.Serialize(new { ok = false, passed, error = error.ToString() }, ProfileStore.Json));
        }
        finally { await AgentClient.Send(new("stop")); }
    }
}
