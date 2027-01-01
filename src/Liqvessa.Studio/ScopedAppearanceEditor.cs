using Liqvessa.Core;
using Liqvessa.Runtime;

namespace Liqvessa.Studio;

// A new command is required: old Agents must reject it rather than interpret it
// as their global apply. Negotiation and acknowledgement use exact v1 tokens.
internal static class ScopedAppearanceEditor
{
    internal const string Protocol="scoped-appearance/1";

    internal static async Task<AgentReply> SendAsync(
        string target,ThemeProfile profile,Func<AgentRequest,Task<AgentReply>> send)
    {
        bool ru=profile.Language=="ru";
        string Text(string russian,string english)=>ru?russian:english;
        if(target is not ("all" or "start" or "windows" or "menus" or "taskbar" or "material"))
            throw new InvalidOperationException(Text("Неизвестный раздел.", "Unknown section."));
        var capability=await send(new("scope-capabilities"));
        if(!capability.Ok||!string.Equals(capability.Message,Protocol,StringComparison.Ordinal))
            throw new InvalidOperationException(Text("Обновите агент Liqvessa и повторите применение.",
                "Update the Liqvessa agent and retry."));

        var reply=await send(new("apply-scoped-"+target,profile));
        if(!reply.Ok)throw new InvalidOperationException(reply.Message);
        if((!reply.Enabled&&target!="material")||!string.Equals(reply.Message,Protocol+":"+target,StringComparison.Ordinal))
            throw new InvalidOperationException(Text("Применение не подтверждено.","The agent did not confirm the change."));
        return reply with{Message=Text("Агент подтвердил применение выбранного раздела.",
            "The Agent acknowledged the requested section.")};
    }
}
