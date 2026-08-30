namespace MaterialSteam.Services.Artwork;

public sealed record ArtworkCacheOptions
{
    public static readonly IReadOnlyList<string> DefaultAllowedHostSuffixes =
    [
        "steamstatic.com",
        "steamusercontent.com",
        "steamcdn-a.akamaihd.net",
    ];

    public int MaxConcurrentDownloads { get; init; } = 4;

    public long MaxDownloadBytes { get; init; } = 12 * 1024 * 1024;

    public TimeSpan DefaultLifetime { get; init; } = TimeSpan.FromDays(30);

    public IReadOnlyCollection<string> AllowedHostSuffixes { get; init; } = DefaultAllowedHostSuffixes;

    /// <summary>Intended only for controlled local development and tests.</summary>
    public bool AllowHttp { get; init; }

    internal void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxConcurrentDownloads);
        ArgumentOutOfRangeException.ThrowIfLessThan(MaxDownloadBytes, 1024);
        if (DefaultLifetime <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(DefaultLifetime));
        }

        if (AllowedHostSuffixes.Count == 0 || AllowedHostSuffixes.Any(string.IsNullOrWhiteSpace))
        {
            throw new ArgumentException("At least one valid artwork host suffix is required.", nameof(AllowedHostSuffixes));
        }
    }
}
