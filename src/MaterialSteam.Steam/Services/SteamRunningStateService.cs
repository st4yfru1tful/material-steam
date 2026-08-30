using MaterialSteam.Core;
using MaterialSteam.Models;
using MaterialSteam.Steam.Infrastructure;

namespace MaterialSteam.Steam.Services;

public sealed class SteamRunningStateService(ISteamProcessProvider? processProvider = null) : ISteamRunningStateService
{
    private readonly ISteamProcessProvider _processProvider = processProvider ?? new WindowsSteamProcessProvider();

    public Task<SteamRunningState> GetStateAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var process = _processProvider.GetSteamProcesses().FirstOrDefault();
        return Task.FromResult(process is null
            ? SteamRunningState.Stopped
            : new SteamRunningState(true, process.ProcessId, process.ExecutablePath));
    }
}
