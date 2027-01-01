namespace Liqvessa.Studio;

internal static class SafeLaunchRouting
{
    // Delivery only; the owning settings window still verifies the Agent's restore reply.
    internal static async Task<bool> ForwardAsync(Func<Task<bool>> send,Action failure)
    {
        if(await send())return true;
        failure();return false;
    }
}
