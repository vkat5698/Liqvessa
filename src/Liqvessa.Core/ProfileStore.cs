using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Liqvessa.Core;

public static class ProfileStore
{
    private static readonly object SaveGate = new();
    public static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        IncludeFields = true
    };

    public static string Root => Environment.GetEnvironmentVariable("AURELIS_DATA_DIR") is { Length: > 0 } custom
        ? Path.GetFullPath(custom) : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AurelisStudio");

    public static ThemeProfile Read(string path)
    {
        // Inspect and read the same snapshot. Atomic replacements may proceed, in-place writes may not.
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        long length = stream.Length;
        if (length > 65536) throw new InvalidDataException("Profile exceeds 64 KB.");
        byte[] bytes = new byte[(int)length];
        stream.ReadExactly(bytes);
        using var document = JsonDocument.Parse(DecodeProfile(bytes));
        RequireUniqueMembers(document.RootElement);
        var profile = document.RootElement.Deserialize<ThemeProfile>(Json) ?? throw new InvalidDataException("Empty profile.");
        profile.Validate();
        return profile;
    }

    private static string DecodeProfile(byte[] bytes)
    {
        // Keep the BOM formats previously supported by ReadAllText, but never replace bad bytes.
        // UTF-32 must precede UTF-16 because their little-endian BOMs share a prefix.
        foreach (var encoding in new Encoding[]
        {
            new UTF32Encoding(false, true, true), new UTF32Encoding(true, true, true),
            new UTF8Encoding(true, true), new UnicodeEncoding(false, true, true), new UnicodeEncoding(true, true, true)
        })
        {
            byte[] preamble = encoding.GetPreamble();
            if (bytes.AsSpan().StartsWith(preamble))
                return encoding.GetString(bytes, preamble.Length, bytes.Length - preamble.Length);
        }
        return new UTF8Encoding(false, true).GetString(bytes);
    }

    private static void RequireUniqueMembers(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
            {
                if (!names.Add(property.Name)) throw new JsonException($"Duplicate profile member: {property.Name}.");
                RequireUniqueMembers(property.Value);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
            foreach (var value in element.EnumerateArray()) RequireUniqueMembers(value);
    }

    public static void Write(string path, ThemeProfile profile)
    {
        profile.Validate();
        AtomicWrite(path, JsonSerializer.Serialize(profile, Json));
    }

    public static void AtomicWrite(string path, string content)
    {
        string fullPath = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        string temporary = fullPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream, new System.Text.UTF8Encoding(false)))
            {
                writer.Write(content);
                writer.Flush();
                stream.Flush(true);
            }
            for (int attempt = 0; ; attempt++)
            {
                try { File.Move(temporary, fullPath, true); break; }
                catch (Exception error) when (attempt < 7 && error is IOException or UnauthorizedAccessException)
                {
                    // Readers/indexers may briefly omit FILE_SHARE_DELETE. Keep the old file intact.
                    Thread.Sleep(Math.Min(20 << attempt, 200));
                }
            }
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    public static void SaveWithBackup(ThemeProfile profile)
    {
        profile.Validate();
        // Backup and replacement form one transaction for concurrent callers in this process.
        lock (SaveGate) SaveWithBackupCore(profile);
    }

    private static void SaveWithBackupCore(ThemeProfile profile)
    {
        string root = Root;
        string path = Path.Combine(root, "profile.json");
        string history = Path.Combine(root, "history");
        string? backup = null;
        if (File.Exists(path))
        {
            Directory.CreateDirectory(history);
            string candidate = Path.Combine(history, $"{DateTime.UtcNow:yyyyMMdd-HHmmss-fffffff}.json");
            File.Copy(path, candidate);
            backup = candidate;
        }
        try { Write(path, profile); }
        catch
        {
            // Only undo the copy made by this failed save. Never prune earlier recovery data.
            if (backup is not null)
                try { File.Delete(backup); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            throw;
        }
        // The current profile is committed. A locked obsolete backup must not report a failed save.
        // Defer inaccessible cleanup until a later save, retaining extra recovery data meanwhile.
        try
        {
            if (Directory.Exists(history))
                foreach (string old in Directory.GetFiles(history, "*.json")
                    .Where(path => Regex.IsMatch(Path.GetFileName(path), @"^[0-9]{8}-[0-9]{6}-[0-9]{7}\.json\z", RegexOptions.CultureInvariant))
                    .OrderDescending().Skip(20))
                    try { File.Delete(old); }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }
}
