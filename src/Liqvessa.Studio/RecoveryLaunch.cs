using Liqvessa.Runtime;

namespace Liqvessa.Studio;

// This command is separate from changing the editable profile. No data or
// draft is saved here, and the caller uses only the existing Agent.
internal static class RecoveryLaunch
{
    internal sealed record Result(bool Confirmed, string Message);

    internal static async Task<Result> TryRestoreAsync(Func<AgentRequest, Task<AgentReply>> send)
    {
        try
        {
            var reply=await send(new("restore"));
            bool confirmed=reply.Ok&&!reply.Enabled&&reply.Tracked==0&&
                reply.Diagnostics is {RequestedEnabled:false,StartupRetryPending:false,EffectiveLive:false,RecoveryPending:false};
            return new(confirmed,reply.Message);
        }
        catch(Exception error) when(error is IOException or TimeoutException or OperationCanceledException or
            InvalidOperationException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return new(false,error.Message);
        }
    }
}
