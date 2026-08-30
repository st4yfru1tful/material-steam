namespace MaterialSteam.Services.Metadata;

public sealed record SteamStoreMetadataProviderOptions
{
    public Uri Endpoint { get; init; } = new("https://store.steampowered.com/api/appdetails", UriKind.Absolute);

    public string CountryCode { get; init; } = "us";

    public string Language { get; init; } = "english";

    public TimeSpan CacheLifetime { get; init; } = TimeSpan.FromHours(24);

    public int MaxConcurrentRequests { get; init; } = 2;

    public long MaxResponseBytes { get; init; } = 5 * 1024 * 1024;

    /// <summary>Intended only for controlled local development and tests.</summary>
    public bool AllowHttp { get; init; }

    internal void Validate()
    {
        if (!Endpoint.IsAbsoluteUri)
        {
            throw new ArgumentException("Steam Store endpoint must be absolute.", nameof(Endpoint));
        }

        var validScheme = Endpoint.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            || (AllowHttp && Endpoint.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase));
        if (!validScheme)
        {
            throw new ArgumentException("Steam Store endpoint must use HTTPS.", nameof(Endpoint));
        }

        ValidateToken(CountryCode, nameof(CountryCode), minimumLength: 2, maximumLength: 3);
        ValidateToken(Language, nameof(Language), minimumLength: 2, maximumLength: 32);
        if (CacheLifetime <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(CacheLifetime));
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxConcurrentRequests);
        ArgumentOutOfRangeException.ThrowIfLessThan(MaxResponseBytes, 1024);
    }

    private static void ValidateToken(string token, string parameterName, int minimumLength, int maximumLength)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token, parameterName);
        if (token.Length < minimumLength
            || token.Length > maximumLength
            || token.Any(character => !char.IsAsciiLetter(character) && character != '-'))
        {
            throw new ArgumentException("Value contains unsupported characters.", parameterName);
        }
    }
}
