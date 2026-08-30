using System.Globalization;
using MaterialSteam.Core;
using MaterialSteam.Models;
using MaterialSteam.Steam.Infrastructure;
using MaterialSteam.Steam.ValveKeyValues;

namespace MaterialSteam.Steam.Services;

public sealed class SteamAccountService(ValveKeyValuesParser? parser = null) : ISteamAccountService
{
    private const ulong IndividualAccountBase = 76561197960265728UL;
    private readonly ValveKeyValuesParser _parser = parser ?? new ValveKeyValuesParser();

    public async Task<IReadOnlyList<SteamAccount>> DiscoverAccountsAsync(
        SteamInstallation installation,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(installation);
        var accounts = new Dictionary<uint, SteamAccount>();
        var loginUsersPath = Path.Combine(installation.ConfigurationDirectory, "loginusers.vdf");

        if (File.Exists(loginUsersPath))
        {
            try
            {
                var text = await SteamFileReader.ReadAllTextAsync(loginUsersPath, cancellationToken).ConfigureAwait(false);
                var document = _parser.Parse(text);
                var users = document.GetObject("users");
                if (users is not null)
                {
                    foreach (var entry in users)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (entry.Value is not ValveKeyValueObject user ||
                            !TryGetAccountId(entry.Key, out var accountId))
                        {
                            continue;
                        }

                        var userDataDirectory = GetUserDataDirectory(installation, accountId);
                        accounts[accountId] = new SteamAccount(
                            entry.Key,
                            accountId,
                            NullIfEmpty(user.GetString("AccountName")),
                            NullIfEmpty(user.GetString("PersonaName")),
                            IsTrue(user.GetString("MostRecent")),
                            ParseUnixTime(user.GetString("Timestamp")),
                            Directory.Exists(userDataDirectory) ? userDataDirectory : null);
                        // Authentication-adjacent fields such as RememberPassword and
                        // AllowAutoLogin are deliberately neither modeled nor returned.
                    }
                }
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException or ValveKeyValuesParseException)
            {
                // Numeric userdata folders still provide a safe, offline fallback.
            }
        }

        if (Directory.Exists(installation.UserDataDirectory))
        {
            try
            {
                foreach (var directory in Directory.EnumerateDirectories(installation.UserDataDirectory))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!uint.TryParse(Path.GetFileName(directory), NumberStyles.None, CultureInfo.InvariantCulture, out var accountId) ||
                        accountId == 0 ||
                        accounts.ContainsKey(accountId))
                    {
                        continue;
                    }

                    accounts[accountId] = new SteamAccount(
                        (IndividualAccountBase + accountId).ToString(CultureInfo.InvariantCulture),
                        accountId,
                        null,
                        null,
                        false,
                        null,
                        directory);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // An inaccessible userdata folder should not prevent the app from starting.
            }
        }

        return accounts.Values
            .OrderByDescending(account => account.IsMostRecent)
            .ThenByDescending(account => account.LastLoginAt)
            .ThenBy(account => account.PersonaName ?? account.AccountName ?? account.SteamId64, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
    }

    private static bool TryGetAccountId(string steamId64Text, out uint accountId)
    {
        accountId = 0;
        if (!ulong.TryParse(steamId64Text, NumberStyles.None, CultureInfo.InvariantCulture, out var steamId64) ||
            steamId64 < IndividualAccountBase)
        {
            return false;
        }

        var candidate = steamId64 - IndividualAccountBase;
        if (candidate > uint.MaxValue)
        {
            return false;
        }

        accountId = (uint)candidate;
        return accountId != 0;
    }

    private static string GetUserDataDirectory(SteamInstallation installation, uint accountId) =>
        Path.Combine(installation.UserDataDirectory, accountId.ToString(CultureInfo.InvariantCulture));

    private static bool IsTrue(string? value) => value is "1" ||
                                                  string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);

    private static DateTimeOffset? ParseUnixTime(string? value)
    {
        if (!long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) || seconds <= 0)
        {
            return null;
        }

        try
        {
            return DateTimeOffset.FromUnixTimeSeconds(seconds);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
