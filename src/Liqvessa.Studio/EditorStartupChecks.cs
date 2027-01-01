using System.Text.Json;
using Liqvessa.Core;

namespace Liqvessa.Studio;

internal static class EditorStartupChecks
{
    public static IReadOnlyList<string> Run()
    {
        if (Environment.GetEnvironmentVariable("AURELIS_SHELL_DISABLED") != "1" || string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("AURELIS_DATA_DIR")))
            throw new InvalidOperationException("Editor checks require isolated data and disabled shell effects.");
        Directory.CreateDirectory(ProfileStore.Root);
        string savedPath=Path.Combine(ProfileStore.Root,"profile.json"),activePath=Path.Combine(ProfileStore.Root,"active.json");
        string? savedBefore=File.Exists(savedPath)?File.ReadAllText(savedPath):null,activeBefore=File.Exists(activePath)?File.ReadAllText(activePath):null;
        var passed=new List<string>();
        void Check(bool value,string label){if(!value)throw new InvalidOperationException(label);passed.Add(label);}
        void Fixture(ThemeProfile saved,ThemeProfile active,bool activeNewer,bool enabled=true){
            ProfileStore.Write(savedPath,saved);
            ProfileStore.AtomicWrite(activePath,JsonSerializer.Serialize(new ActiveState(enabled,active),ProfileStore.Json));
            var earlier=new DateTime(2020,1,1,0,0,0,DateTimeKind.Utc);var later=earlier.AddSeconds(2);
            File.SetLastWriteTimeUtc(savedPath,activeNewer?earlier:later);File.SetLastWriteTimeUtc(activePath,activeNewer?later:earlier);
        }
        StudioViewModel Open()=>new(_=>Task.FromResult<string?>(null));
        try{
            var active=new ThemeProfile{Name="Applied",Language="ru",Scope="preview",WindowRadius=40,WindowGlass=new(){Enabled=true,Explorer=true,Opacity=51,TintColor="#202331"}};
            var draft=active with{Name="Saved draft",Language="en",WindowRadius=60,WindowGlass=active.WindowGlass with{Opacity=70,TintColor="#345678"}};
            Fixture(draft,active,false);var vm=Open();
            Check(vm.Language=="en"&&vm.ProfileName=="Saved draft","Saved editor language and name survive an older active profile");
            Check(vm.WindowsRadius==60&&vm.ExplorerTint=="#345678"&&vm.ExplorerTransparency==30,"Saved draft controls survive reopening without Apply");
            Check(vm.EditState.Contains("changes",StringComparison.OrdinalIgnoreCase),"Reopened unapplied draft is marked pending");
            Check(!vm.ExplorerValue.Contains("Applied:",StringComparison.Ordinal),"Startup state file alone cannot certify applied opacity");vm.StopPreview();
            Fixture(draft,active with{WindowGlass=active.WindowGlass with{Opacity=20}},true);vm=Open();
            Check(vm.WindowsRadius==60&&vm.ExplorerTint=="#345678"&&vm.Language=="en"&&vm.ExplorerTransparency==80,"Newer live opacity merges without discarding saved draft settings");vm.StopPreview();
            Fixture(draft,active,true,false);vm=Open();
            Check(!vm.CustomWindowRadius&&!vm.LiveMaterial&&!vm.ExplorerValue.Contains("Applied:",StringComparison.Ordinal),"Newer disabled active state cannot resurrect custom clipping");vm.StopPreview();
            ProfileStore.AtomicWrite(activePath,"{\"enabled\":false,\"profile\":null}");vm=Open();
            Check(!vm.CustomWindowRadius&&!string.IsNullOrEmpty(vm.Status),"Malformed active profile keeps the editor open in a disabled state");vm.StopPreview();
            string? oldPolicy=Environment.GetEnvironmentVariable("AURELIS_TEST_CAPTURE_POLICY");
            string modePath=Path.Combine(ProfileStore.Root,"capture-test-mode.txt");
            string? oldMode=File.Exists(modePath)?File.ReadAllText(modePath):null;
            try{
                Environment.SetEnvironmentVariable("AURELIS_TEST_CAPTURE_POLICY","1");File.WriteAllText(modePath,"blocked");
                var requested=active with{Material=new(){Enabled=true,AllowCaptureExclusion=true,Mode="regular"}};
                Fixture(requested,requested,true);vm=Open();
                Check(vm.LiveMaterial,"Reopening settings preserves requested live mode during temporary capture restrictions");
                Check(EditorStartupState.ReadActive(activePath).Profile.Material.Enabled,"Reading active state preserves capture intent");
                vm.SaveCommand.Execute(null);
                Check(ProfileStore.Read(savedPath).Material.Enabled,"Saving unrelated edits while capture is paused retains live preference");
                vm.StopPreview();
            }finally{
                Environment.SetEnvironmentVariable("AURELIS_TEST_CAPTURE_POLICY",oldPolicy);
                if(oldMode is null)File.Delete(modePath);else File.WriteAllText(modePath,oldMode);
            }
            return passed;
        }finally{
            if(savedBefore is null)File.Delete(savedPath);else ProfileStore.AtomicWrite(savedPath,savedBefore);
            if(activeBefore is null)File.Delete(activePath);else ProfileStore.AtomicWrite(activePath,activeBefore);
        }
    }
}
