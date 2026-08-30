using Microsoft.Win32;
using MaterialSteam.Core;
using MaterialSteam.Models;
using MaterialSteam.Steam.Infrastructure;
using System.Runtime.Versioning;

namespace MaterialSteam.Steam.Services;

public interface ISteamInstallPathSource
{
    IEnumerable<string> GetCandidateInstallDirectories();
}

public sealed class WindowsSteamInstallPathSource : ISteamInstallPathSource
{
    public IEnumerable<string> GetCandidateInstallDirectories()
    {
        if (!OperatingSystem.IsWindows())
        {
            return [];
        }

        var candidates = new List<string>();
        ReadRegistryCandidates(candidates);
        AddCommonPath(candidates, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
        AddCommonPath(candidates, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
        AddCommonPath(candidates, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
        return candidates;
    }

    [SupportedOSPlatform("windows")]
    private static void ReadRegistryCandidates(ICollection<string> candidates)
    {
        TryReadRegistry(candidates, RegistryHive.CurrentUser, RegistryView.Default, @"Software\Valve\Steam", "SteamPath");
        TryReadRegistry(candidates, RegistryHive.CurrentUser, RegistryView.Default, @"Software\Valve\Steam", "SteamExe", isExecutable: true);

        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            TryReadRegistry(candidates, RegistryHive.LocalMachine, view, @"SOFTWARE\Valve\Steam", "InstallPath");
            TryReadRegistry(
                candidates,
                RegistryHive.LocalMachine,
                view,
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Steam",
                "InstallLocation");
        }
    }

    [SupportedOSPlatform("windows")]
    private static void TryReadRegistry(
        ICollection<string> candidates,
        RegistryHive hive,
        RegistryView view,
        string keyPath,
        string valueName,
        bool isExecutable = false)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            using var key = baseKey.OpenSubKey(keyPath, writable: false);
            if (key?.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is not string value ||
                string.IsNullOrWhiteSpace(value))
            {
                return;
            }

            candidates.Add(isExecutable ? Path.GetDirectoryName(value) ?? value : value);
        }
        catch (Exception exception) when (
            exception is UnauthorizedAccessException or IOException or System.Security.SecurityException or ArgumentException)
        {
            // Registry access is a discovery hint, not a startup requirement.
        }
    }

    private static void AddCommonPath(ICollection<string> candidates, string parent)
    {
        if (!string.IsNullOrWhiteSpace(parent))
        {
            candidates.Add(Path.Combine(parent, "Steam"));
        }
    }
}

public sealed class SteamInstallationService : ISteamInstallationService
{
    private readonly ISteamInstallPathSource _pathSource;
    private readonly ISteamProcessProvider _processProvider;

    public SteamInstallationService(
        ISteamInstallPathSource? pathSource = null,
        ISteamProcessProvider? processProvider = null)
    {
        _pathSource = pathSource ?? new WindowsSteamInstallPathSource();
        _processProvider = processProvider ?? new WindowsSteamProcessProvider();
    }

    public Task<SteamInstallation?> DetectAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var candidates = _processProvider.GetSteamProcesses()
            .Select(process => Path.GetDirectoryName(process.ExecutablePath))
            .Concat(_pathSource.GetCandidateInstallDirectories())
            .Select(path => PathSafety.NormalizeAbsolutePath(path))
            .Where(path => path is not null)
            .Cast<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase);

        foreach (var candidate in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var executable = Path.Combine(candidate, "steam.exe");
            if (File.Exists(executable))
            {
                return Task.FromResult<SteamInstallation?>(new SteamInstallation(candidate, executable));
            }
        }

        return Task.FromResult<SteamInstallation?>(null);
    }
}
