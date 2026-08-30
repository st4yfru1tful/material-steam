using System.Net;
using System.Net.Http.Headers;
using MaterialSteam.Services.Artwork;
using MaterialSteam.Services.Paths;
using MaterialSteam.Services.Storage;

namespace MaterialSteam.Tests.Services;

public sealed class ArtworkCacheServiceTests
{
    [Fact]
    public async Task GetOrDownload_CachesImageAndAvoidsDuplicateRequest()
    {
        using var temporary = new TemporaryDirectory();
        var handler = new DelegateHttpMessageHandler((_, _) =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent([0xFF, 0xD8, 0xFF, 0xD9]),
            };
            response.Content.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
            response.Headers.ETag = new EntityTagHeaderValue("\"art-v1\"");
            return Task.FromResult(response);
        });
        using var httpClient = new HttpClient(handler);
        var paths = new AppDataPaths(temporary.Path);
        var database = new MaterialSteamDatabase(paths.DatabasePath);
        var service = new ArtworkCacheService(
            httpClient,
            new ArtworkCacheRepository(database),
            paths,
            new ArtworkCacheOptions
            {
                AllowedHostSuffixes = ["cdn.example.test"],
            });
        var uri = new Uri("https://cdn.example.test/apps/570/library.jpg");

        var first = await service.GetOrDownloadAsync(uri);
        var second = await service.GetOrDownloadAsync(uri);

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.False(first.IsStale);
        Assert.True(File.Exists(first.LocalPath));
        Assert.Equal(first.LocalPath, second.LocalPath);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task GetOrDownload_ReturnsStaleImageWhenRefreshFails()
    {
        using var temporary = new TemporaryDirectory();
        var calls = 0;
        var handler = new DelegateHttpMessageHandler((_, _) =>
        {
            calls++;
            if (calls == 1)
            {
                var response = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent([1, 2, 3]),
                };
                response.Content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
                return Task.FromResult(response);
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        });
        using var httpClient = new HttpClient(handler);
        var paths = new AppDataPaths(temporary.Path);
        var clock = new ManualTimeProvider(DateTimeOffset.Parse("2026-08-30T08:00:00Z"));
        var database = new MaterialSteamDatabase(paths.DatabasePath);
        var service = new ArtworkCacheService(
            httpClient,
            new ArtworkCacheRepository(database),
            paths,
            new ArtworkCacheOptions
            {
                AllowedHostSuffixes = ["cdn.example.test"],
                DefaultLifetime = TimeSpan.FromMinutes(1),
            },
            clock);
        var uri = new Uri("https://cdn.example.test/apps/570/library.png");

        var initial = await service.GetOrDownloadAsync(uri);
        clock.Advance(TimeSpan.FromMinutes(2));
        var stale = await service.GetOrDownloadAsync(uri);

        Assert.NotNull(initial);
        Assert.NotNull(stale);
        Assert.True(stale.IsStale);
        Assert.Equal(initial.LocalPath, stale.LocalPath);
        Assert.Equal(2, handler.CallCount);
    }

    [Fact]
    public async Task GetOrDownload_RejectsUnapprovedHostBeforeNetworkCall()
    {
        using var temporary = new TemporaryDirectory();
        var handler = new DelegateHttpMessageHandler((_, _) =>
            throw new InvalidOperationException("Network should not be called."));
        using var httpClient = new HttpClient(handler);
        var paths = new AppDataPaths(temporary.Path);
        var database = new MaterialSteamDatabase(paths.DatabasePath);
        var service = new ArtworkCacheService(httpClient, new ArtworkCacheRepository(database), paths);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.GetOrDownloadAsync(new Uri("https://untrusted.example/art.jpg")));
        Assert.Equal(0, handler.CallCount);
    }

    [Fact]
    public async Task GetOrDownload_LimitsConcurrentNetworkRequests()
    {
        using var temporary = new TemporaryDirectory();
        var active = 0;
        var maximumActive = 0;
        var handler = new DelegateHttpMessageHandler(async (_, cancellationToken) =>
        {
            var current = Interlocked.Increment(ref active);
            UpdateMaximum(ref maximumActive, current);
            try
            {
                await Task.Delay(75, cancellationToken);
                var response = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent([1, 2, 3]),
                };
                response.Content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
                return response;
            }
            finally
            {
                Interlocked.Decrement(ref active);
            }
        });
        using var httpClient = new HttpClient(handler);
        var paths = new AppDataPaths(temporary.Path);
        var database = new MaterialSteamDatabase(paths.DatabasePath);
        var service = new ArtworkCacheService(
            httpClient,
            new ArtworkCacheRepository(database),
            paths,
            new ArtworkCacheOptions
            {
                MaxConcurrentDownloads = 2,
                AllowedHostSuffixes = ["cdn.example.test"],
            });

        await Task.WhenAll(Enumerable.Range(1, 6).Select(index =>
            service.GetOrDownloadAsync(new Uri($"https://cdn.example.test/apps/{index}/library.png"))));

        Assert.Equal(2, maximumActive);
    }

    private static void UpdateMaximum(ref int maximum, int candidate)
    {
        while (true)
        {
            var observed = Volatile.Read(ref maximum);
            if (observed >= candidate || Interlocked.CompareExchange(ref maximum, candidate, observed) == observed)
            {
                return;
            }
        }
    }
}
