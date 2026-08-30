using System.IO;
using Microsoft.Win32;

namespace MaterialSteam.App.Lifecycle;

public sealed class StartupRegistrationService : IStartupRegistrationService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "MaterialSteam";

    private readonly string _startupCommand;

    public StartupRegistrationService()
        : this(GetCurrentExecutablePath())
    {
    }

    internal StartupRegistrationService(string executablePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executablePath);

        if (!Path.IsPathFullyQualified(executablePath))
        {
            throw new ArgumentException("The startup executable path must be fully qualified.", nameof(executablePath));
        }

        if (executablePath.Contains('"', StringComparison.Ordinal))
        {
            throw new ArgumentException("The startup executable path cannot contain a quote.", nameof(executablePath));
        }

        var normalizedPath = Path.GetFullPath(executablePath);
        _startupCommand = $"\"{normalizedPath}\"";
    }

    public bool IsEnabled => GetStatus() == StartupRegistrationStatus.Registered;

    public StartupRegistrationStatus GetStatus()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
        var registeredCommand = key?.GetValue(
            ValueName,
            defaultValue: null,
            RegistryValueOptions.DoNotExpandEnvironmentNames) as string;

        if (string.IsNullOrWhiteSpace(registeredCommand))
        {
            return StartupRegistrationStatus.NotRegistered;
        }

        return string.Equals(registeredCommand, _startupCommand, StringComparison.OrdinalIgnoreCase)
            ? StartupRegistrationStatus.Registered
            : StartupRegistrationStatus.RegisteredWithDifferentCommand;
    }

    public void SetEnabled(bool enabled)
    {
        if (enabled)
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true)
                ?? throw new InvalidOperationException("The current-user startup registry key could not be opened.");
            key.SetValue(ValueName, _startupCommand, RegistryValueKind.String);
            return;
        }

        using var existingKey = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
        existingKey?.DeleteValue(ValueName, throwOnMissingValue: false);
    }

    private static string GetCurrentExecutablePath()
    {
        return Environment.ProcessPath
            ?? throw new InvalidOperationException("The current executable path is unavailable.");
    }
}
