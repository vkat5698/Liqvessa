namespace Liqvessa.Core;

public static class CommonSurfaceStyle
{
    /// <summary>Copies Explorer styling once into a new draft, preserving each surface's activation.</summary>
    public static ThemeProfile FromExplorer(ThemeProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        profile.Validate();

        int radius = profile.WindowRadius ?? (profile.Corner switch
        {
            "square" => 0,
            "small" => 4,
            _ => 8
        });

        ShellSurfaceSettings CopyStyle(ShellSurfaceSettings surface) => surface with
        {
            Color = profile.WindowGlass.TintColor,
            Opacity = profile.WindowGlass.Opacity,
            Radius = radius
        };

        var result = profile with
        {
            Shell = profile.Shell with
            {
                Start = CopyStyle(profile.ShellTarget(true)),
                Taskbar = CopyStyle(profile.ShellTarget(false))
            },
            ContextMenu = CopyStyle(profile.ContextMenu)
        };
        result.Validate();
        return result;
    }
}
