using System.IO.Pipes;
using System.Text;

namespace Liqvessa.Runtime;

// One settings window per user session/profile, including while hidden.
public static class StudioControl
{
    public static string PipeName => AgentClient.PipeName + "-settings";
    public static bool IsRunning {
        get {if(!Mutex.TryOpenExisting(PipeName+"-owner",out var owner))return false;using(owner)return true;}
    }
    public static async Task<bool> SendAsync(string command, int timeout = 800)
    {
        if (command is not ("show" or "exit" or "safe")) throw new ArgumentException(nameof(command));
        try
        {
            using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.Out, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await pipe.ConnectAsync(timeout);
            using var writer = new StreamWriter(pipe, new UTF8Encoding(false)) { AutoFlush = true };
            await writer.WriteLineAsync(command);
            return true;
        }
        catch (Exception e) when (e is TimeoutException or IOException or OperationCanceledException) { return false; }
    }

    public static async Task ListenAsync(Action<string> receive, CancellationToken cancellation)
    {
        while (!cancellation.IsCancellationRequested)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(PipeName, PipeDirection.In, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(cancellation);
                using var reader = new StreamReader(pipe, Encoding.UTF8);
                var command = (await AgentClient.ReadBounded(reader, 3)).TrimEnd('\r');
                if (command is "show" or "exit" or "safe") receive(command);
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { break; }
            catch (Exception e) when (e is IOException or TimeoutException or OperationCanceledException) { }
        }
    }
}
