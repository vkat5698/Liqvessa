using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text.Json;
using Liqvessa.Core;

namespace Liqvessa.Runtime;

public sealed record AgentRequest(string Command, ThemeProfile? Profile = null, int? Opacity = null);
public sealed record AgentReply(bool Ok, string Message, int Tracked = 0, bool Enabled = false, bool TrayReady = false, AgentDiagnostics? Diagnostics = null);

public static class AgentClient
{
    public static bool IsRunning
    {
        get{
            if(!Mutex.TryOpenExisting("Local\\"+PipeName,out var mutex))return false;
            using(mutex){
                try{if(!mutex.WaitOne(0))return true;mutex.ReleaseMutex();return false;}
                catch(AbandonedMutexException){mutex.ReleaseMutex();return false;}
            }
        }
    }
    public static string PipeName => $"AurelisStudio-{WindowsIdentity.GetCurrent().User!.Value}-{Process.GetCurrentProcess().SessionId}-" +
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Path.TrimEndingDirectorySeparator(ProfileStore.Root).ToUpperInvariant())))[..12];

    public static async Task<AgentReply> Send(AgentRequest request, bool start = true, int connectTimeout = 5000, bool safeStart = false, bool studio = false)
    {
        using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        if (start)
        {
            try { await pipe.ConnectAsync(150); }
            catch (TimeoutException)
            {
                string path = Path.Combine(AppContext.BaseDirectory, "Liqvessa.Agent.exe");
                if (!File.Exists(path)) throw new FileNotFoundException("Agent executable is missing.", path);
                string mode = studio ? (safeStart ? "--studio-safe" : "--studio") : (safeStart ? "--serve-safe" : "--serve");
                if (!IsRunning)
                {
                    using var child = Process.Start(new ProcessStartInfo(path, mode)
                    {
                        WorkingDirectory = AppContext.BaseDirectory, UseShellExecute = false, CreateNoWindow = true
                    }) ?? throw new IOException("Cannot launch Liqvessa Agent.");
                    if(studio)
                    {
                        using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(connectTimeout));
                        var connection = pipe.ConnectAsync(timeout.Token);
                        var exited = child.WaitForExitAsync(timeout.Token);
                        if(await Task.WhenAny(connection,exited)==exited && child.HasExited && !IsRunning)
                        {
                            timeout.Cancel();
                            throw new IOException($"Агент Liqvessa завершился с кодом {child.ExitCode}. Проверьте agent.log. / Agent exited with code {child.ExitCode}. Check agent.log.");
                        }
                        await connection;
                        timeout.Cancel();
                    }
                }
            }
        }
        if (!pipe.IsConnected) await pipe.ConnectAsync(connectTimeout);
        using var writer = new StreamWriter(pipe, new System.Text.UTF8Encoding(false), 1024, true) { AutoFlush = true };
        using var reader = new StreamReader(pipe, System.Text.Encoding.UTF8, false, 1024, true);
        await writer.WriteLineAsync(JsonSerializer.Serialize(request, WireJson));
        string response = await ReadBounded(reader, 45);
        var reply = JsonSerializer.Deserialize<AgentReply>(response, WireJson) ?? throw new IOException("Empty agent response.");
        if (reply.Message is null || reply.Tracked < 0) throw new InvalidDataException("Invalid agent response.");
        if (reply.Diagnostics is { } diagnostics && (diagnostics.Version is null || diagnostics.UptimeMs < 0))
            throw new InvalidDataException("Invalid agent diagnostics.");
        return reply;
    }

    public static JsonSerializerOptions WireJson { get; } = new(ProfileStore.Json) { WriteIndented = false };

    public static async Task<string> ReadBounded(StreamReader reader, int timeoutSeconds = 10)
    {
        var buffer = new System.Text.StringBuilder();
        var character = new char[1];
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
        while (await reader.ReadAsync(character.AsMemory(), timeout.Token) > 0)
        {
            if (character[0] == '\n') return buffer.ToString();
            buffer.Append(character[0]);
            if (buffer.Length > 65536) throw new InvalidDataException("Request exceeds 64 KB.");
        }
        if (buffer.Length == 0) throw new EndOfStreamException();
        return buffer.ToString();
    }
}
