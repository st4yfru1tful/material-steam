using System.Diagnostics;

namespace MaterialSteam.Steam.Infrastructure;

public sealed record SteamProcessInfo(int ProcessId, string? ExecutablePath);

public interface ISteamProcessProvider
{
    IReadOnlyList<SteamProcessInfo> GetSteamProcesses();
}

public sealed class WindowsSteamProcessProvider : ISteamProcessProvider
{
    public IReadOnlyList<SteamProcessInfo> GetSteamProcesses()
    {
        if (!OperatingSystem.IsWindows())
        {
            return [];
        }

        Process[] processes;
        try
        {
            processes = Process.GetProcessesByName("steam");
        }
        catch (Exception exception) when (
            exception is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            return [];
        }

        var results = new List<SteamProcessInfo>();
        foreach (var process in processes)
        {
            using (process)
            {
                string? path = null;
                try
                {
                    path = process.MainModule?.FileName;
                }
                catch (Exception exception) when (
                    exception is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
                {
                    // Process identity still establishes that Steam is running; its executable
                    // path is optional when Windows denies access to MainModule.
                }

                try
                {
                    results.Add(new SteamProcessInfo(process.Id, path));
                }
                catch (InvalidOperationException)
                {
                    // The process exited between enumeration and inspection.
                }
            }
        }

        return results;
    }
}
