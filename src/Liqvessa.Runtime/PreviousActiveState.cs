using System.Text;
using System.Text.Json;
using Liqvessa.Core;

namespace Liqvessa.Runtime;

// Explicit recovery only. This file must never participate in Agent bootstrap.
public static class PreviousActiveState
{
    public const int MaximumBytes = 131072;
    public static string PathName => Path.Combine(ProfileStore.Root, "previous-active.json");

    public static ActiveState Read()
    {
        if ((File.GetAttributes(PathName) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
            throw new InvalidDataException("Previous applied state is not a regular file.");
        // The size check and read share one pinned snapshot; no in-place growth is allowed.
        using var snapshot = new FileStream(PathName, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (snapshot.Length > MaximumBytes) throw new InvalidDataException("Previous applied state exceeds 128 KB.");
        byte[] bytes = new byte[(int)snapshot.Length];
        snapshot.ReadExactly(bytes);
        using var document = JsonDocument.Parse(Decode(bytes));
        RequireUniqueMembers(document.RootElement);
        var state = document.RootElement.Deserialize<ActiveState>(ProfileStore.Json)
            ?? throw new InvalidDataException("Empty previous applied state.");
        if (!state.Enabled || state.Profile is null)
            throw new InvalidDataException("Previous applied state must contain an enabled profile.");
        state.Profile.Validate();
        return state;
    }

    private static string Decode(byte[] bytes)
    {
        // StreamReader's automatic BOM switch installs replacement fallbacks.
        // Retain every previously supported encoding, but reject malformed bytes in all of them.
        // UTF-32 LE must be checked before its shared UTF-16 LE prefix.
        foreach (var encoding in new Encoding[] {
            new UTF32Encoding(false, true, true), new UTF32Encoding(true, true, true),
            new UTF8Encoding(true, true), new UnicodeEncoding(false, true, true), new UnicodeEncoding(true, true, true) })
        {
            byte[] preamble = encoding.GetPreamble();
            if (bytes.AsSpan().StartsWith(preamble))
                return encoding.GetString(bytes, preamble.Length, bytes.Length - preamble.Length);
        }
        return new UTF8Encoding(false, true).GetString(bytes);
    }

    public static bool IsAvailable
    {
        get
        {
            try { Read(); return true; }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or DecoderFallbackException) { return false; }
        }
    }

    // Called only for a predecessor confirmed by a full successful apply in this Agent.
    public static void Write(ActiveState confirmed)
    {
        if (!confirmed.Enabled || confirmed.Profile is null) throw new InvalidDataException("Cannot save a disabled predecessor.");
        confirmed.Profile.Validate();
        string json = JsonSerializer.Serialize(confirmed, ProfileStore.Json);
        if (Encoding.UTF8.GetByteCount(json) > MaximumBytes) throw new InvalidDataException("Previous applied state exceeds 128 KB.");
        // Never overwrite unknown/corrupt recovery material. Explicit recovery reports its error.
        if (File.Exists(PathName) || Directory.Exists(PathName)) Read();
        ProfileStore.AtomicWrite(PathName, json);
    }

    private static void RequireUniqueMembers(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var member in element.EnumerateObject())
            {
                if (!names.Add(member.Name)) throw new JsonException("Duplicate previous-state member: " + member.Name);
                RequireUniqueMembers(member.Value);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
            foreach (var child in element.EnumerateArray()) RequireUniqueMembers(child);
    }
}
