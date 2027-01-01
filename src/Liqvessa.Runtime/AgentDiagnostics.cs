namespace Liqvessa.Runtime;

// Requested/effective policy describes this Agent; it does not certify every visual surface.
public sealed record AgentDiagnostics(
    bool RequestedEnabled,
    bool StartupRetryPending,
    bool RequestedLive,
    bool EffectiveLive,
    bool RemoteDesktop,
    bool RemoteSoftware,
    bool LocalConfirmed,
    bool RecoveryPending,
    bool HasPreviousProfile,
    string Version,
    long UptimeMs,
    bool ComponentErrors = false);
