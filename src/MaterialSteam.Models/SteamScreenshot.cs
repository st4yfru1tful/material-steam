namespace MaterialSteam.Models;

public sealed record SteamScreenshot(
    uint AccountId,
    uint AppId,
    string ImagePath,
    string? ThumbnailPath,
    DateTimeOffset? CapturedAt,
    int? Width,
    int? Height,
    bool IsImported,
    int? Permissions);
