using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MaterialSteam.Models;
using MaterialSteam.Services.Paths;
using Color = System.Windows.Media.Color;

namespace MaterialSteam.App.Artwork;

public sealed record GameArtwork(string? CoverPath, string? HeroPath, string? LogoPath);

public sealed class GameArtworkService : IDisposable
{
    private readonly AppDataPaths _paths;
    private readonly HttpClient _httpClient;
    private readonly SemaphoreSlim _downloadGate = new(4, 4);
    private readonly bool _ownsHttpClient;

    public GameArtworkService(AppDataPaths paths, HttpClient? httpClient = null)
    {
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _paths.EnsureCreated();
        _ownsHttpClient = httpClient is null;
        _httpClient = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        _httpClient.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("MaterialSteam", "1.0"));
    }

    public GameArtwork FindLocal(SteamInstallation? installation, uint appId)
    {
        var steamDirectory = installation is null ? null : Path.Combine(installation.ArtworkCacheDirectory, appId.ToString());
        var appCache = Path.Combine(_paths.ArtworkCacheDirectory, appId.ToString());
        return new GameArtwork(
            FindFirst(steamDirectory, appCache, "library_600x900.jpg", "library_600x900_2x.jpg", "header.jpg", "cover.jpg"),
            FindFirst(steamDirectory, appCache, "library_hero.jpg", "library_hero_blur.jpg", "header.jpg", "hero.jpg"),
            FindFirst(steamDirectory, appCache, "logo.png", "logo_2x.png"));
    }

    public async Task<GameArtwork> EnsureAsync(SteamInstallation? installation, uint appId, CancellationToken cancellationToken)
    {
        var current = FindLocal(installation, appId);
        var targetDirectory = Path.Combine(_paths.ArtworkCacheDirectory, appId.ToString());
        Directory.CreateDirectory(targetDirectory);

        var cover = current.CoverPath;
        var hero = current.HeroPath;
        if (cover is null)
        {
            cover = await DownloadFirstAsync(appId, "library_600x900.jpg", Path.Combine(targetDirectory, "cover.jpg"), cancellationToken)
                .ConfigureAwait(false);
        }
        if (hero is null)
        {
            hero = await DownloadFirstAsync(appId, "library_hero.jpg", Path.Combine(targetDirectory, "hero.jpg"), cancellationToken)
                .ConfigureAwait(false);
        }
        return new GameArtwork(cover, hero, current.LogoPath);
    }

    public static Task<Color?> ExtractSeedAsync(string? imagePath, CancellationToken cancellationToken = default) =>
        Task.Run(() => ExtractSeed(imagePath, cancellationToken), cancellationToken);

    private static Color? ExtractSeed(string? imagePath, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(imagePath) || !File.Exists(imagePath)) return null;
        try
        {
            using var stream = new FileStream(imagePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            BitmapSource source = decoder.Frames[0];
            if (source.Format != PixelFormats.Bgra32)
                source = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
            var scale = Math.Min(1d, 72d / Math.Max(source.PixelWidth, source.PixelHeight));
            if (scale < 1) source = new TransformedBitmap(source, new ScaleTransform(scale, scale));

            var stride = source.PixelWidth * 4;
            var pixels = new byte[stride * source.PixelHeight];
            source.CopyPixels(pixels, stride, 0);
            double red = 0, green = 0, blue = 0, weightTotal = 0;
            for (var i = 0; i < pixels.Length; i += 4)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var b = pixels[i]; var g = pixels[i + 1]; var r = pixels[i + 2]; var alpha = pixels[i + 3] / 255d;
                var max = Math.Max(r, Math.Max(g, b)); var min = Math.Min(r, Math.Min(g, b));
                var saturation = max == 0 ? 0 : (max - min) / (double)max;
                var luminance = (.2126 * r + .7152 * g + .0722 * b) / 255d;
                var usable = luminance is > .08 and < .92 ? 1d : .18;
                var weight = alpha * usable * (.4 + saturation * 1.8);
                red += r * weight; green += g * weight; blue += b * weight; weightTotal += weight;
            }
            return weightTotal <= 0 ? null : Color.FromRgb((byte)(red / weightTotal), (byte)(green / weightTotal), (byte)(blue / weightTotal));
        }
        catch (Exception) { return null; }
    }

    private async Task<string?> DownloadFirstAsync(uint appId, string asset, string destination, CancellationToken cancellationToken)
    {
        if (File.Exists(destination) && new FileInfo(destination).Length > 1024) return destination;
        var sources = new[]
        {
            new Uri($"https://shared.cloudflare.steamstatic.com/store_item_assets/steam/apps/{appId}/{asset}"),
            new Uri($"https://cdn.cloudflare.steamstatic.com/steam/apps/{appId}/{asset}")
        };
        await _downloadGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            foreach (var source in sources)
            {
                try
                {
                    using var response = await _httpClient.GetAsync(source, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
                    if (response.StatusCode == HttpStatusCode.NotFound || !response.IsSuccessStatusCode) continue;
                    var mediaType = response.Content.Headers.ContentType?.MediaType;
                    if (mediaType is not null && !mediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)) continue;
                    var temporary = destination + ".partial";
                    await using (var output = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None, 65536, true))
                        await response.Content.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
                    if (new FileInfo(temporary).Length < 1024) { File.Delete(temporary); continue; }
                    File.Move(temporary, destination, true);
                    return destination;
                }
                catch (HttpRequestException) { }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return null;
        }
        finally { _downloadGate.Release(); }
    }

    private static string? FindFirst(string? primaryDirectory, string cacheDirectory, params string[] names)
    {
        foreach (var directory in new[] { primaryDirectory, cacheDirectory })
        {
            if (string.IsNullOrWhiteSpace(directory)) continue;
            foreach (var name in names)
            {
                var path = Path.Combine(directory, name);
                if (File.Exists(path) && new FileInfo(path).Length > 0) return path;
            }
        }
        return null;
    }

    public void Dispose()
    {
        _downloadGate.Dispose();
        if (_ownsHttpClient) _httpClient.Dispose();
    }
}
