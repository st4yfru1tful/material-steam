namespace MaterialSteam.Services.Metadata;

public sealed record SteamStorePrice(
    string Currency,
    long InitialMinorUnits,
    long FinalMinorUnits,
    int DiscountPercent,
    string? InitialFormatted,
    string? FinalFormatted);

public sealed record SteamPlatformSupport(bool Windows, bool Mac, bool Linux);

public sealed record SteamStoreMetadata(
    uint AppId,
    string Name,
    string? Type,
    string? ShortDescription,
    Uri? HeaderImage,
    Uri? CapsuleImage,
    Uri? BackgroundImage,
    Uri StoreUri,
    bool IsFree,
    SteamStorePrice? Price,
    SteamPlatformSupport Platforms,
    string? ReleaseDateText,
    bool IsComingSoon,
    IReadOnlyList<string> Developers,
    IReadOnlyList<string> Publishers,
    IReadOnlyList<string> Genres,
    IReadOnlyList<string> Categories);

public sealed record SteamStoreMetadataResult(
    SteamStoreMetadata Metadata,
    bool IsFromCache,
    bool IsStale,
    DateTimeOffset FetchedUtc);

public interface ISteamStoreMetadataProvider
{
    Task<SteamStoreMetadataResult?> GetAsync(
        uint appId,
        bool allowNetwork = true,
        CancellationToken cancellationToken = default);
}
