namespace MaterialSteam.Models;

public sealed record SteamAccount(
    string SteamId64,
    uint AccountId,
    string? AccountName,
    string? PersonaName,
    bool IsMostRecent,
    DateTimeOffset? LastLoginAt,
    string? UserDataDirectory);
