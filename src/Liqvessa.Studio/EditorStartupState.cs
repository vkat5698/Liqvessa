using System.Text.Json;
using Liqvessa.Core;
using Liqvessa.Runtime;

namespace Liqvessa.Studio;

internal static class EditorStartupState
{
    internal const string ScopedActiveFile="active-scoped-v1.json";

    internal static string FindActivePath(string root)
    {
        var scoped=Path.Combine(root,ScopedActiveFile);
        try {
            if((File.GetAttributes(scoped)&FileAttributes.Directory)!=0)
                throw new InvalidDataException("Scoped active state is not a file.");
            return scoped;
        }
        catch(FileNotFoundException){ }
        catch(DirectoryNotFoundException){ }
        return Path.Combine(root,"active.json");
    }

    internal static ActiveState ReadActive(string path)
    {
        ActiveState active;
        try { active=ScopedActiveState.ReadFile(path); }
        catch(System.Text.DecoderFallbackException e) { throw new InvalidDataException("Invalid profile encoding.",e); }
        return active with{Profile=CapturePolicy.Normalize(active.Profile,false)};
    }

    internal static bool SameStyle(ThemeProfile desired,ThemeProfile active)
    {
        // These are editor metadata and the independent demonstration scene.
        var normalized=desired with{Name=active.Name,Language=active.Language,Glass=active.Glass};
        return JsonSerializer.Serialize(normalized,ProfileStore.Json)==JsonSerializer.Serialize(active,ProfileStore.Json);
    }

    // Section Apply only changes shared optical values explicitly edited since
    // opening/successfully applying this editor draft. Import may still edit them.
    internal static MaterialSettings MaterialForScope(MaterialSettings draft,MaterialSettings baseline,MaterialSettings active)=>active with
    {
        Enabled=draft.Enabled!=baseline.Enabled?draft.Enabled:active.Enabled,
        AllowCaptureExclusion=draft.AllowCaptureExclusion!=baseline.AllowCaptureExclusion?draft.AllowCaptureExclusion:active.AllowCaptureExclusion,
        Mode=draft.Mode!=baseline.Mode?draft.Mode:active.Mode,
        Refraction=draft.Refraction!=baseline.Refraction?draft.Refraction:active.Refraction,
        Blur=draft.Blur!=baseline.Blur?draft.Blur:active.Blur
    };

    internal static ThemeProfile Merge(ThemeProfile? saved,ActiveState active,bool activeNewer,bool hasEditorDraft=true,bool scoped=false)
    {
        var desired=saved??active.Profile;
        if(scoped&&activeNewer&&active.Enabled&&!hasEditorDraft)
            return active.Profile with {Language=desired.Language,Glass=desired.Glass};
        if(!hasEditorDraft&&active.Enabled)desired=desired with{Material=active.Profile.Material};
        if(activeNewer&&active.Enabled&&desired.WindowGlass.Enabled&&active.Profile.WindowGlass.Enabled)
            desired=desired with{WindowGlass=desired.WindowGlass with{Opacity=active.Profile.WindowGlass.Opacity}};
        return desired;
    }
}
