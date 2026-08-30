using System.Net;
using MaterialSteam.Services.Metadata;
using MaterialSteam.Services.Storage;

namespace MaterialSteam.Tests.Services;

public sealed class SteamStoreMetadataProviderTests
{
    [Fact]
    public async Task GetAsync_ParsesAndCachesSuccessfulStoreResponse()
    {
        using var temporary = new TemporaryDirectory();
        var handler = new DelegateHttpMessageHandler((request, _) =>
        {
            Assert.Contains("appids=570", request.RequestUri!.Query, StringComparison.Ordinal);
            return Task.FromResult(DelegateHttpMessageHandler.Json(StoreResponse));
        });
        using var httpClient = new HttpClient(handler);
        var database = new MaterialSteamDatabase(System.IO.Path.Combine(temporary.Path, "metadata.db"));
        var provider = new SteamStoreMetadataProvider(
            httpClient,
            new MetadataCacheRepository(database));

        var first = await provider.GetAsync(570);
        var second = await provider.GetAsync(570);

        Assert.NotNull(first);
        Assert.False(first.IsFromCache);
        Assert.Equal("Dota 2", first.Metadata.Name);
        Assert.Equal(570U, first.Metadata.AppId);
        Assert.True(first.Metadata.IsFree);
        Assert.True(first.Metadata.Platforms.Windows);
        Assert.Equal(["Valve"], first.Metadata.Developers);
        Assert.Equal(["Action", "Strategy"], first.Metadata.Genres);
        Assert.NotNull(second);
        Assert.True(second.IsFromCache);
        Assert.False(second.IsStale);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task GetAsync_ReturnsStaleCacheWhenStoreIsUnavailable()
    {
        using var temporary = new TemporaryDirectory();
        var clock = new ManualTimeProvider(DateTimeOffset.Parse("2026-08-30T08:00:00Z"));
        var database = new MaterialSteamDatabase(System.IO.Path.Combine(temporary.Path, "metadata.db"));
        var cache = new MetadataCacheRepository(database);
        await cache.UpsertAsync(new MetadataCacheEntry(
            570,
            ExtractDataPayload(StoreResponse),
            clock.GetUtcNow().AddDays(-2),
            clock.GetUtcNow().AddDays(-1)));
        var handler = new DelegateHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.TooManyRequests)));
        using var httpClient = new HttpClient(handler);
        var provider = new SteamStoreMetadataProvider(httpClient, cache, timeProvider: clock);

        var result = await provider.GetAsync(570);

        Assert.NotNull(result);
        Assert.True(result.IsFromCache);
        Assert.True(result.IsStale);
        Assert.Equal("Dota 2", result.Metadata.Name);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task GetAsync_CachedOnlyNeverContactsNetwork()
    {
        using var temporary = new TemporaryDirectory();
        var handler = new DelegateHttpMessageHandler((_, _) =>
            throw new InvalidOperationException("Network should not be called."));
        using var httpClient = new HttpClient(handler);
        var database = new MaterialSteamDatabase(System.IO.Path.Combine(temporary.Path, "metadata.db"));
        var provider = new SteamStoreMetadataProvider(httpClient, new MetadataCacheRepository(database));

        var result = await provider.GetAsync(570, allowNetwork: false);

        Assert.Null(result);
        Assert.Equal(0, handler.CallCount);
    }

    private static string ExtractDataPayload(string response)
    {
        using var document = System.Text.Json.JsonDocument.Parse(response);
        return document.RootElement.GetProperty("570").GetProperty("data").GetRawText();
    }

    private const string StoreResponse = """
        {
          "570": {
            "success": true,
            "data": {
              "type": "game",
              "name": "Dota 2",
              "steam_appid": 570,
              "is_free": true,
              "short_description": "A competitive game.",
              "header_image": "https://cdn.cloudflare.steamstatic.com/steam/apps/570/header.jpg",
              "capsule_image": "https://cdn.cloudflare.steamstatic.com/steam/apps/570/capsule_616x353.jpg",
              "developers": ["Valve"],
              "publishers": ["Valve"],
              "platforms": { "windows": true, "mac": true, "linux": true },
              "categories": [
                { "id": 1, "description": "Multi-player" }
              ],
              "genres": [
                { "id": "1", "description": "Action" },
                { "id": "2", "description": "Strategy" }
              ],
              "release_date": { "coming_soon": false, "date": "Jul 9, 2013" }
            }
          }
        }
        """;
}
