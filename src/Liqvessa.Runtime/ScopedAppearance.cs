using Liqvessa.Core;

namespace Liqvessa.Runtime;

[Flags]
public enum AppearanceRoutes
{
    None=0, Explorer=1, Windows=2, Taskbar=4, Start=8,
    WithoutStart=Explorer|Windows|Taskbar, All=WithoutStart|Start
}

// No renderer or process startup lives here; dispatch is the single route whitelist.
public static class ScopedAppearance
{
    public const string Capability="scoped-appearance/1";
    public static string? CommandTarget(string? command)=>command switch
    {
        "apply-scoped-all"=>"all",
        "apply-scoped-start"=>"start",
        "apply-scoped-windows"=>"windows",
        "apply-scoped-menus"=>"menus",
        "apply-scoped-taskbar"=>"taskbar",
        "apply-scoped-material"=>"material",
        _=>null
    };

    public static AppearanceRoutes Routes(string target)=>target switch
    {
        "all"=>AppearanceRoutes.All,
        "start"=>AppearanceRoutes.Start,
        "windows"=>AppearanceRoutes.Explorer|AppearanceRoutes.Windows,
        "menus"=>AppearanceRoutes.Explorer,
        "taskbar"=>AppearanceRoutes.Taskbar,
        "material"=>AppearanceRoutes.Explorer|AppearanceRoutes.Taskbar,
        _=>throw new InvalidDataException("Unknown scoped appearance target.")
    };

    public static AppearanceRoutes RefreshRoutes(bool scoped,bool heartbeat)=>heartbeat
        ? scoped?AppearanceRoutes.WithoutStart:AppearanceRoutes.All
        : AppearanceRoutes.Explorer|AppearanceRoutes.Windows;
    public static AppearanceRoutes RecoveryRoutes(bool scoped)=>scoped?AppearanceRoutes.WithoutStart:AppearanceRoutes.All;

    public static void Dispatch(AppearanceRoutes routes,Action explorer,Action windows,Action taskbar,Action start)
    {
        if((routes&~AppearanceRoutes.All)!=0)throw new InvalidDataException("Unexpected appearance route.");
        if((routes&AppearanceRoutes.Explorer)!=0)explorer();
        if((routes&AppearanceRoutes.Windows)!=0)windows();
        if((routes&AppearanceRoutes.Taskbar)!=0)taskbar();
        if((routes&AppearanceRoutes.Start)!=0)start();
    }

    public static ThemeProfile EnableAll(ThemeProfile draft) => draft with
    {
        Scope="userWindows",
        WindowGlass=draft.WindowGlass with {Enabled=true, Explorer=true, OtherWindows=true},
        Shell=draft.Shell with
        {
            Enabled=true,
            Start=draft.ShellTarget(true) with {Enabled=true},
            Taskbar=draft.ShellTarget(false) with {Enabled=true}
        },
        ContextMenu=draft.ContextMenu with {Enabled=true}
    };

    public static ActiveState Build(ActiveState previous,string target,ThemeProfile draft)
    {
        _=Routes(target);
        draft.Validate();
        if(target=="all")
            return new ActiveState(true,EnableAll(CapturePolicy.Normalize(draft,false))) {ManagesStart=true};
        var profile=previous.Profile;
        var start=profile.ShellTarget(true);
        if(!previous.Enabled)
        {
            if(target=="material")
                return previous with {Profile=profile with {Material=draft.Material}};
            profile=profile with
            {
                WindowGlass=profile.WindowGlass with{Enabled=false},
                ContextMenu=profile.ContextMenu with{Enabled=false},
                Shell=profile.Shell with
                {
                    Start=previous.ManagesStart?start with{Enabled=false}:profile.Shell.Start,
                    Taskbar=profile.ShellTarget(false) with{Enabled=false}
                },
                Material=draft.Material
            };
        }
        start=profile.ShellTarget(true);
        profile=target switch
        {
            "windows"=>profile with
            {
                Scope=draft.Scope, WindowGlass=draft.WindowGlass, WindowRadius=draft.WindowRadius,
                DarkTitle=draft.DarkTitle, Corner=draft.Corner, BorderColor=draft.BorderColor,
                CaptionColor=draft.CaptionColor, TextColor=draft.TextColor, ExcludedProcesses=draft.ExcludedProcesses
            },
            "start"=>profile with{Shell=profile.Shell with{Start=draft.ShellTarget(true)}},
            "menus"=>profile with{ContextMenu=draft.ContextMenu},
            "taskbar"=>profile with{Shell=profile.Shell with{Taskbar=draft.ShellTarget(false)}},
            "material"=>profile with{Material=draft.Material},
            _=>throw new InvalidDataException("Unknown scoped appearance target.")
        };
        // Changing a legacy shared caption tint must not also change Start's
        // previously inherited color. Explicit existing Start fields never move.
        if(target!="start"&&profile.ShellTarget(true)!=start)profile=profile with{Shell=profile.Shell with{Start=start}};
        profile=CapturePolicy.Normalize(profile,false);
        profile.Validate();
        return new ActiveState(true,profile) {ManagesStart=previous.ManagesStart||target=="start"};
    }

    public static void Transact(ActiveState before,ActiveState next,AppearanceRoutes routes,
        Action<ActiveState,AppearanceRoutes> apply,Action<ActiveState> commit)
    {
        if(routes==AppearanceRoutes.None||(routes&~AppearanceRoutes.All)!=0||
            (routes.HasFlag(AppearanceRoutes.Start)&&!next.ManagesStart&&!before.ManagesStart))
            throw new InvalidDataException("Unexpected appearance route.");
        try { apply(next,routes);commit(next); }
        catch(Exception error)
        {
            try { apply(before,routes); }
            catch(Exception rollback)
            {
                throw new AggregateException("Scoped appearance rollback incomplete; retry recovery.",error,rollback);
            }
            throw;
        }
    }
}
