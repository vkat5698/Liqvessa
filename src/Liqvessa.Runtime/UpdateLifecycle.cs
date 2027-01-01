using System.Diagnostics;
using System.Text.Json;
using Liqvessa.Core;

namespace Liqvessa.Runtime;

// Updating is temporary suspension; ordinary Exit/Restore remains a saved disable.
public static class UpdateLifecycle
{
    public static async Task<AgentReply> PrepareAsync()
    {
        if (!await ResidentApplication.CloseSettingsAsync())
            return new(false, "Settings did not close; update was not prepared.");
        if (AgentClient.IsRunning)
        {
            var reply = await AgentClient.Send(new("suspend-for-update"), start: false);
            if (reply.Ok) return await WaitForExit(reply);
            if (reply.Message != "Unknown command.") return reply;
        }

        // Migration from old agents which only implement a disabling shutdown.
        // Keep the latest applied profile, never a draft from profile.json.
        var before = ReadActive();
        if (before is { Enabled: true } && !AgentClient.IsRunning)
        {
            var recovery = await AgentClient.Send(new("status"));
            if (!recovery.Ok) return recovery;
        }
        var stopped = await ResidentApplication.ShutdownAsync();
        if (!stopped.Ok) return stopped;
        var after = ReadActive();
        if (before is not null)
        {
            if (after is null || after.Enabled ||
                JsonSerializer.Serialize(before.Profile, ProfileStore.Json) !=
                JsonSerializer.Serialize(after.Profile, ProfileStore.Json))
                return new(false, "Applied state changed during legacy update; original data was not replaced.");
            if (before.Enabled)
                ProfileStore.AtomicWrite(ActivePath,
                    JsonSerializer.Serialize(after with { Enabled = true }, ProfileStore.Json));
        }
        return stopped;
    }

    public static async Task<AgentReply> ResumeAsync()
    {
        // Validate the saved state without turning disabled styling into lost residency.
        // The Agent alone bootstraps enabled intent; status never enables a disabled profile.
        _ = ReadActive();
        return await AgentClient.Send(new("status"));
    }

    private static async Task<AgentReply> WaitForExit(AgentReply reply)
    {
        var clock = Stopwatch.StartNew();
        while (AgentClient.IsRunning && clock.Elapsed < TimeSpan.FromSeconds(5))
            await Task.Delay(25);
        return AgentClient.IsRunning ? new(false, "Agent has not stopped; update cannot continue.") : reply;
    }

    private static string ActivePath => ScopedActiveState.AuthoritativePath();
    private static ActiveState? ReadActive()
    {
        if (Directory.Exists(ActivePath)) throw new InvalidDataException("Active state is not a file.");
        if (!File.Exists(ActivePath)) return null;
        using var snapshot = new FileStream(ActivePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (snapshot.Length > 131072) throw new InvalidDataException("Active state exceeds 128 KB.");
        using var reader = new StreamReader(snapshot, detectEncodingFromByteOrderMarks: true);
        var state = JsonSerializer.Deserialize<ActiveState>(reader.ReadToEnd(), ProfileStore.Json)
            ?? throw new InvalidDataException("Empty active state.");
        if (state.Profile is null) throw new InvalidDataException("Missing active profile.");
        state.Profile.Validate();
        return state;
    }
}
