using Liqvessa.Core;
using Liqvessa.Runtime;

namespace Liqvessa.Studio;

internal static class ExistingAgentEditor
{
    public static string DataRoot => DeepUiScenarios.IsolatedProfile() ? Path.Combine(ProfileStore.Root,"editor") : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "Настройки-редактора"));
    public static string DraftPath => Path.Combine(DataRoot, "profile.json");
    public static string OpenDraftPath => File.Exists(DraftPath) ? DraftPath : Path.Combine(ProfileStore.Root, "profile.json");

    public static void SaveDraft(ThemeProfile profile) => ProfileStore.Write(DraftPath, profile);

    // Polling is passive. Only an explicit user command may start the bundled agent.
    public static async Task<AgentReply> Send(AgentRequest request, bool start = false, int connectTimeout = 1200, bool safeStart = false)
    {
        var canonical = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AurelisStudio");
        if ((!string.Equals(canonical, ProfileStore.Root, StringComparison.OrdinalIgnoreCase) ||
            Environment.GetEnvironmentVariable("AURELIS_SHELL_DISABLED") == "1") && !DeepUiScenarios.IsolatedProfile())
            throw new InvalidOperationException("Откройте Liqvessa через ярлык этой сборки. / Open Liqvessa using this build's launcher.");

        AgentReply status;
        try
        {
            bool launch=start||safeStart||request.Command=="scope-capabilities";
            status = await AgentClient.Send(new("status"), start:launch, connectTimeout:launch?20000:connectTimeout,
                safeStart:safeStart, studio:true);
        }
        catch (Exception error) when(error is TimeoutException or OperationCanceledException)
        {
            throw new IOException("Агент Liqvessa не отвечает. Откройте настройки и нажмите «Запустить агент». / Agent unavailable. Open Settings and click Start agent.", error);
        }
        var version = status.Diagnostics?.Version;
        var expected=typeof(AgentClient).Assembly.GetName().Version!.ToString(3);
        if(version?.Split('+')[0]!=expected)
            throw new InvalidOperationException($"Работает другая версия агента ({version}). Завершите её через трей и повторите действие. / Exit the other agent ({version}) from the tray and retry.");
        if (request.Command == "status") return status;
        return await AgentClient.Send(request, start:false, connectTimeout:10000);
    }
}
