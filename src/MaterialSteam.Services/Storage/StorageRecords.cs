namespace MaterialSteam.Services.Storage;

public sealed record GameCacheEntry(
    uint AppId,
    string Name,
    string? InstallDirectory,
    string? LibraryPath,
    long? SizeOnDiskBytes,
    DateTimeOffset? LastUpdatedUtc,
    DateTimeOffset? LastPlayedUtc,
    int? PlaytimeMinutes,
    bool IsInstalled,
    bool IsAvailable,
    string? MetadataJson,
    DateTimeOffset CachedUtc);

public sealed record LocalCollection(
    Guid Id,
    string Name,
    uint? ColorArgb,
    DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc);

public sealed record MetadataCacheEntry(
    uint AppId,
    string PayloadJson,
    DateTimeOffset FetchedUtc,
    DateTimeOffset ExpiresUtc);

public sealed record ArtworkCacheEntry(
    string CacheKey,
    Uri SourceUri,
    string LocalPath,
    string? ContentType,
    string? ETag,
    DateTimeOffset? LastModifiedUtc,
    DateTimeOffset CachedUtc,
    DateTimeOffset ExpiresUtc,
    DateTimeOffset LastAccessedUtc);
