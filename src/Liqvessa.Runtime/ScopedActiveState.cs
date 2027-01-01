using System.Text;
using System.Text.Json;
using Liqvessa.Core;

namespace Liqvessa.Runtime;

// A strict legacy reader cannot consume new JSON properties. Keep the legacy
// file untouched and choose this protected snapshot solely by its presence.
public static class ScopedActiveState
{
    public static string PathName=>Path.Combine(ProfileStore.Root,"active-scoped-v1.json");
    public static string PreviousPath=>Path.Combine(ProfileStore.Root,"previous-scoped-v1.json");
    public static bool Exists()=>Exists(PathName);
    private static bool Exists(string path)
    {
        try { _=File.GetAttributes(path);return true; }
        catch(FileNotFoundException) { return false; }
        catch(DirectoryNotFoundException) { return false; }
    }

    public static string AuthoritativePath()=>Exists()?PathName:Path.Combine(ProfileStore.Root,"active.json");
    public static ActiveState Read()=>ReadFile(AuthoritativePath());
    public static void Write(ActiveState state)=>WriteFile(PathName,state);
    // Call while holding the existing product mutex, before constructing any
    // renderer. No fallback on a malformed protected file, and no overwrite.
    public static ActiveState PreparePreservedStart(Func<bool> competingAgent)
    {
        ArgumentNullException.ThrowIfNull(competingAgent);
        RequireNoCompetitor();
        if(Exists())return ReadFile(PathName);
        var legacy=Path.Combine(ProfileStore.Root,"active.json");
        // Pin an existing legacy file through the atomic publish.
        using var snapshot=Exists(legacy)?OpenLegacy():null;
        var baseline=new ActiveState(false,new ThemeProfile());
        var original=snapshot is null
            ? Encoding.UTF8.GetBytes(JsonSerializer.Serialize(baseline,ProfileStore.Json))
            : ReadSnapshot(snapshot);
        if(snapshot is not null)baseline=Parse(original);
        Directory.CreateDirectory(ProfileStore.Root);
        RequireNoCompetitor();
        var temporary=Path.Combine(ProfileStore.Root,$".scope-seed-{Guid.NewGuid():N}.tmp");
        try
        {
            using(var output=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {output.Write(original);output.Flush(flushToDisk:true);}
            File.Move(temporary,PathName,overwrite:false);
            return baseline;
        }
        finally { if(File.Exists(temporary))File.Delete(temporary); }

        FileStream OpenLegacy()
        {
            RequireRegularFile(legacy);
            return new FileStream(legacy,FileMode.Open,FileAccess.Read,FileShare.Read);
        }

        void RequireNoCompetitor()
        {
            if(competingAgent())throw new InvalidOperationException("Another Liqvessa Agent is running; nothing was migrated.");
        }
    }

    public static ActiveState ReadPrevious()
    {
        var state=ReadFile(PreviousPath);
        return state.Enabled?state:throw new InvalidDataException("Scoped previous state is not enabled.");
    }
    public static bool HasPrevious()
    {
        try{_=ReadPrevious();return true;}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or DecoderFallbackException){return false;}
    }
    public static void WritePrevious(ActiveState state)
    {
        if(!state.Enabled)throw new InvalidDataException("Previous scoped state not enabled.");
        if(Exists(PreviousPath))_=ReadPrevious();
        WriteFile(PreviousPath,state);
    }

    public static ActiveState ReadFile(string path)
    {
        RequireRegularFile(path);
        using var snapshot=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
        return Parse(ReadSnapshot(snapshot));
    }

    private static void RequireRegularFile(string path)
    {
        if((File.GetAttributes(path)&(FileAttributes.Directory|FileAttributes.ReparsePoint))!=0)
            throw new InvalidDataException("Scoped snapshot must be a regular file.");
    }

    private static byte[] ReadSnapshot(FileStream snapshot)
    {
        if(snapshot.Length>131072)throw new InvalidDataException("Active state exceeds 128 KB.");
        var bytes=new byte[(int)snapshot.Length];
        snapshot.ReadExactly(bytes);
        return bytes;
    }

    private static ActiveState Parse(byte[] bytes)
    {
        using var doc=JsonDocument.Parse(Decode(bytes));
        Unique(doc.RootElement);
        if(doc.RootElement.ValueKind!=JsonValueKind.Object||!doc.RootElement.TryGetProperty("enabled",out _))
            throw new InvalidDataException("Missing scoped state fields.");
        var state=doc.RootElement.Deserialize<ActiveState>(ProfileStore.Json)??throw new InvalidDataException("Empty scoped state.");
        if(state.Profile is null)throw new InvalidDataException("Missing scoped profile.");
        state.Profile.Validate();
        return state;
    }

    private static string Decode(byte[] bytes)
    {
        // For old user profiles accept the previous BOMs, but never use
        // replacement fallbacks to turn invalid bytes into valid JSON strings.
        foreach(var encoding in new Encoding[]{
            new UTF32Encoding(false,true,true),new UTF32Encoding(true,true,true),
            new UTF8Encoding(true,true),new UnicodeEncoding(false,true,true),new UnicodeEncoding(true,true,true)})
        {
            var preamble=encoding.GetPreamble();
            if(bytes.AsSpan().StartsWith(preamble))return encoding.GetString(bytes,preamble.Length,bytes.Length-preamble.Length);
        }
        return new UTF8Encoding(false,true).GetString(bytes);
    }

    private static void Unique(JsonElement element)
    {
        if(element.ValueKind==JsonValueKind.Object)
        {
            var names=new HashSet<string>(StringComparer.Ordinal);
            foreach(var p in element.EnumerateObject())
            {
                if(!names.Add(p.Name))throw new JsonException("Duplicate scoped-state member.");
                Unique(p.Value);
            }
        }
        else if(element.ValueKind==JsonValueKind.Array)
            foreach(var item in element.EnumerateArray())Unique(item);
    }
    private static void WriteFile(string path,ActiveState state)
    {
        state.Profile.Validate();
        var payload=JsonSerializer.Serialize(state with{Profile=CapturePolicy.Normalize(state.Profile,false)},ProfileStore.Json);
        if(Encoding.UTF8.GetByteCount(payload)>131072)throw new InvalidDataException("Scoped state exceeds 128 KB.");
        ProfileStore.AtomicWrite(path,payload);
    }
}
