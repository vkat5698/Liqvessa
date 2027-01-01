using System.Security.Cryptography;
using System.Text.Json;
using Liqvessa.Core;

namespace Liqvessa.Runtime;

public sealed class WindowSession
{
    private readonly string journal = Path.Combine(ProfileStore.Root, $"recovery-{System.Diagnostics.Process.GetCurrentProcess().SessionId}.json");
    private List<NativeSnapshot> snapshots = [];
    private string? journalError;
    private readonly HashSet<ulong> attempted = [];
    private readonly HashSet<ulong> failedApply = [];
    public string LastReport { get; private set; } = "Ready / Готово";
    public int Tracked => snapshots.Count;
    // Explicit native errors only; no targets and unsupported optional attributes retain their semantics.
    public bool ApplySucceeded { get; private set; } = true;

    public WindowSession()
    {
        LoadJournal();
    }

    private bool LoadJournal()
    {
        try
        {
            // Once a journal was unreadable, its disappearance is not proof of recovery.
            if (journalError is not null && !File.Exists(journal)) throw new InvalidDataException("Recovery journal is missing.");
            var loaded = File.Exists(journal)
                ? JsonSerializer.Deserialize<List<NativeSnapshot>>(File.ReadAllText(journal), ProfileStore.Json)
                    ?? throw new InvalidDataException("Recovery journal is empty.")
                : [];
            if (loaded.Count > 4096 || loaded.Any(item => item.Window == 0 || item.ProcessId == 0 ||
                item.ProcessStarted == 0 || item.Marker == 0 || (item.Style.Mask & ~127u) != 0))
                throw new InvalidDataException("Invalid recovery journal.");
            snapshots = loaded;
            journalError = null;
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            journalError = $"Recovery journal unknown/unrestored; original preserved at {journal}: {error.Message}";
            LastReport = journalError;
            return false;
        }
    }

    private void Persist()
    {
        if (journalError is not null) throw new InvalidDataException(journalError);
        try { ProfileStore.AtomicWrite(journal, JsonSerializer.Serialize(snapshots, ProfileStore.Json)); }
        catch
        {
            LastReport = $"Recovery journal save pending / Журнал восстановления не сохранён: {journal}";
            throw;
        }
    }

    public bool Restore()
    {
        ApplySucceeded = false;
        if (journalError is not null && !LoadJournal()) return false;
        foreach (var snapshot in snapshots.ToArray())
        {
            int result = NativeEngine.LiqvessaRestore(snapshot);
            if (result >= 0) snapshots.Remove(snapshot);
        }
        attempted.Clear();
        if (snapshots.Count == 0) failedApply.Clear();
        Persist();
        LastReport = snapshots.Count == 0 ? "Restored / Восстановлено" : $"Recovery pending / Не восстановлено: {snapshots.Count}";
        return snapshots.Count == 0;
    }

    public void ApplyNew(ThemeProfile profile)
    {
        ApplySucceeded = false;
        if (journalError is not null) throw new InvalidDataException(journalError);
        profile.Validate();
        var windows = new NativeWindow[1024];
        int count = NativeEngine.LiqvessaEnumerate(windows, windows.Length);
        if (count < 0) throw new InvalidOperationException("Window enumeration failed.");
        int changed = 0, skipped = 0, partial = 0, radiusUnsupported=0;
        bool nativeFailure = false;
        bool pruned = false;
        foreach (var saved in snapshots.ToArray())
            if (NativeEngine.LiqvessaCheck(saved) == 1) { snapshots.Remove(saved); pruned = true; }
        if (pruned) Persist();
        foreach(var saved in snapshots)
        {
            if(profile.WindowRadius.HasValue&&(saved.Style.Mask&64u)==0)++radiusUnsupported;
            if((saved.Style.Mask&64u)!=0 && NativeEngine.LiqvessaRound(saved,profile.WindowRadius??61)<0) { ++skipped; nativeFailure = true; }
        }
        foreach (var window in windows.Take(count))
        {
            string executable = Path.GetFileName(window.Executable);
            bool isPreview = window.ClassName == "LiqvessaPreviewWindow";
            if(!isPreview && Environment.GetEnvironmentVariable("AURELIS_SHELL_DISABLED")=="1")continue;
            var style = NativeStyle.From(profile,isPreview);
            if (profile.Scope == "preview" && !isPreview) continue;
            if (!isPreview && (window.ClassName is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Progman" or "WorkerW"
                || executable.StartsWith("Liqvessa.", StringComparison.OrdinalIgnoreCase)
                || new[] { "explorer.exe", "StartMenuExperienceHost.exe", "ShellExperienceHost.exe", "SearchHost.exe", "LockApp.exe", "Taskmgr.exe" }.Contains(executable, StringComparer.OrdinalIgnoreCase)
                || profile.ExcludedProcesses.Contains(executable, StringComparer.OrdinalIgnoreCase))) continue;
            if (snapshots.Any(saved => saved.Window == window.Window) || !attempted.Add(window.Window)) continue;
            ulong marker = (ulong)RandomNumberGenerator.GetInt32(1, int.MaxValue);
            if (NativeEngine.LiqvessaCapture(window.Window, marker, out var snapshot) != 0)
            {
                ++skipped; nativeFailure = true; failedApply.Add(window.Window); continue;
            }
            if(WindowsCompatibility.Windows10 && (snapshot.Style.Mask & style.Mask)==0){
                NativeEngine.LiqvessaRestore(snapshot);
                ++skipped;
                continue;
            }
            snapshots.Add(snapshot);
            if(profile.WindowRadius.HasValue&&(snapshot.Style.Mask&64u)==0)++radiusUnsupported;
            try { Persist(); }
            catch
            {
                // Capture only established identity/original values. No style has been applied.
                // Do not round or skip this tentative entry on the next refresh.
                snapshots.Remove(snapshot);
                attempted.Remove(window.Window);
                throw;
            }
            var supportedStyle = style;
            supportedStyle.Mask &= snapshot.Style.Mask;
            int result = NativeEngine.LiqvessaApply(snapshot, supportedStyle);
            if (result == 0) { ++changed; failedApply.Remove(window.Window); if (supportedStyle.Mask != style.Mask) ++partial; }
            else
            {
                nativeFailure = true;
                failedApply.Add(window.Window);
                if (NativeEngine.LiqvessaRestore(snapshot) >= 0) { snapshots.Remove(snapshot); Persist(); }
                // Preserve attempted-target suppression, but keep the failed outcome across refreshes.
                ++skipped;
            }
        }
        var currentHandles = windows.Take(count).Select(window => window.Window).ToHashSet();
        attempted.RemoveWhere(handle => !currentHandles.Contains(handle));
        failedApply.RemoveWhere(handle => !currentHandles.Contains(handle));
        ApplySucceeded = !nativeFailure && failedApply.Count == 0;
        string scope = profile.Scope == "preview" ? "ТЕСТОВЫЕ ОКНА / TEST WINDOWS" : "ОКНА DWM / DWM WINDOWS";
        if (changed > 0 || skipped > 0) LastReport = $"{scope}: изменено / changed {changed}; частично / partial {partial}; skipped {skipped}; tracked {Tracked}";
        else if (Tracked == 0) LastReport = scope + ": целей нет / no targets";
        else LastReport = $"{scope}: в журнале / tracked {Tracked}";
        if(radiusUnsupported>0)LastReport+=$" | Радиус не применён к {radiusUnsupported} окнам: сохранены кнопки DWM / Custom radius not applied to {radiusUnsupported} windows to preserve DWM captions";
    }
}
