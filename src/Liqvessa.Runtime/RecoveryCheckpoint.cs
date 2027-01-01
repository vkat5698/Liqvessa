using System.Diagnostics;
using System.Text.Json;
using Liqvessa.Core;

namespace Liqvessa.Runtime;

// Presence means a complete restoration has not yet been durably confirmed.
public static class RecoveryCheckpoint
{
    public static string PathName => Path.Combine(ProfileStore.Root,
        $"recovery-pending-{Process.GetCurrentProcess().SessionId}.json");

    public static void Begin() => ProfileStore.AtomicWrite(PathName,
        JsonSerializer.Serialize(new { pending = true, sessionId = Process.GetCurrentProcess().SessionId }, ProfileStore.Json));

    public static void Complete() => File.Delete(PathName);
}
