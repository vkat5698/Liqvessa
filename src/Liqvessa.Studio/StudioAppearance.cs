
using System;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using Liqvessa.Core;

namespace Liqvessa.Studio;

internal enum StudioThemeChoice { Light, Dark, System }
internal enum StudioResolvedTheme { Light, Dark, Contrast }

internal readonly record struct WindowsAppearance(bool Dark, bool HighContrast)
{
    // Windows desktop guidance infers its color mode from the system text color.
    public static WindowsAppearance FromForeground(byte red, byte green, byte blue, bool contrast)
        => new((5 * green + 2 * red + blue) > 8 * 128, contrast);
}

internal sealed class StudioAppearanceController
{
    internal const string PreferenceFile = "studio-appearance.json";
    private const int MaxPreferenceBytes = 1024;
    private readonly string path;
    private WindowsAppearance windows;
    public StudioThemeChoice Choice { get; private set; }
    public StudioResolvedTheme Current { get; private set; }
    public event Action<StudioResolvedTheme>? Changed;

    public StudioAppearanceController(string folder)
    {
        path = Path.Combine(Path.GetFullPath(folder), PreferenceFile);
        Choice = ReadChoice(path);
        Current = Resolve();
    }

    public void SetWindowsAppearance(WindowsAppearance appearance)
    {
        windows = appearance;
        Invalidate();
    }

    public void Choose(StudioThemeChoice choice)
    {
        if (choice == Choice) return;
        string token = choice switch
        {
            StudioThemeChoice.Light => "light",
            StudioThemeChoice.Dark => "dark",
            StudioThemeChoice.System => "system",
            _ => throw new ArgumentOutOfRangeException(nameof(choice))
        };
        // Persistence precedes selection so a failed write cannot misreport the choice.
        ProfileStore.AtomicWrite(path, JsonSerializer.Serialize(new { version = 1, theme = token }));
        Choice = choice;
        Invalidate();
    }

    private StudioResolvedTheme Resolve()
    {
        if (windows.HighContrast) return StudioResolvedTheme.Contrast;
        return Choice switch
        {
            StudioThemeChoice.Light => StudioResolvedTheme.Light,
            StudioThemeChoice.Dark => StudioResolvedTheme.Dark,
            _ => windows.Dark ? StudioResolvedTheme.Dark : StudioResolvedTheme.Light
        };
    }

    private void Invalidate()
    {
        var next = Resolve();
        if (next == Current) return;
        Current = next;
        Changed?.Invoke(next);
    }

    private static StudioThemeChoice ReadChoice(string source)
    {
        try
        {
            using var stream = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            long length = stream.Length;
            if (length is < 2 or > MaxPreferenceBytes) return StudioThemeChoice.System;
            byte[] data = new byte[(int)length];
            stream.ReadExactly(data);
            using var document = JsonDocument.Parse(data);
            var obj = document.RootElement;
            if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty("version", out var version)
                || version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out int schema) || schema != 1
                || !obj.TryGetProperty("theme", out var theme) || theme.ValueKind != JsonValueKind.String)
                return StudioThemeChoice.System;
            return theme.GetString() switch
            {
                "light" => StudioThemeChoice.Light,
                "dark" => StudioThemeChoice.Dark,
                _ => StudioThemeChoice.System
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return StudioThemeChoice.System;
        }
    }
}

internal static class StudioVisibleText
{
    // Presentation only; the raw agent response, logs, remote indicator and policy stay intact.
    private static readonly Regex DisplayBrand =
        new(@"\bAnyDesk(?:\.exe)?\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static string Format(string message, string language) => DisplayBrand.Replace(
        message, language == "ru" ? "ПО удалённого управления" : "remote-control software");
}
