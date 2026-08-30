using MaterialSteam.Services.Storage;

namespace MaterialSteam.Tests.Services;

public sealed class DatabaseRepositoryTests
{
    [Fact]
    public async Task Database_InitializesIdempotentlyAtLatestMigration()
    {
        using var temporary = new TemporaryDirectory();
        var database = new MaterialSteamDatabase(System.IO.Path.Combine(temporary.Path, "data", "library.db"));

        await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => database.InitializeAsync()));

        Assert.Equal(2, await database.GetSchemaVersionAsync());
        Assert.True(File.Exists(database.DatabasePath));
    }

    [Fact]
    public async Task GameCache_UpsertsAndReadsGamesInDisplayOrder()
    {
        using var temporary = new TemporaryDirectory();
        var database = new MaterialSteamDatabase(System.IO.Path.Combine(temporary.Path, "library.db"));
        var repository = new GameCacheRepository(database);
        var now = DateTimeOffset.Parse("2026-08-30T08:00:00Z");

        await repository.UpsertManyAsync(
        [
            CreateGame(20, "Zeta", now),
            CreateGame(10, "alpha", now),
        ]);
        await repository.UpsertAsync(CreateGame(20, "Beta", now.AddMinutes(1)) with { MetadataJson = "{\"genres\":[\"Action\"]}" });

        var games = await repository.GetAllAsync();

        Assert.Equal([10U, 20U], games.Select(game => game.AppId));
        Assert.Equal("Beta", games[1].Name);
        Assert.Equal("{\"genres\":[\"Action\"]}", games[1].MetadataJson);
        Assert.Equal(now.AddMinutes(1), games[1].CachedUtc);
    }

    [Fact]
    public async Task FavoritesAndCollections_PersistIndependentUserState()
    {
        using var temporary = new TemporaryDirectory();
        var clock = new ManualTimeProvider(DateTimeOffset.Parse("2026-08-30T08:00:00Z"));
        var database = new MaterialSteamDatabase(System.IO.Path.Combine(temporary.Path, "library.db"));
        var favorites = new FavoritesRepository(database, clock);
        var collections = new CollectionsRepository(database, clock);

        await favorites.SetFavoriteAsync(570, true);
        var collection = await collections.CreateAsync("Currently Playing", 0xFF6750A4);
        await collections.AddGameAsync(collection.Id, 570);
        await collections.AddGameAsync(collection.Id, 730);

        Assert.True(await favorites.IsFavoriteAsync(570));
        Assert.Equal([570U], await favorites.GetAllAsync());
        Assert.Equal([570U, 730U], await collections.GetGameIdsAsync(collection.Id));

        await collections.DeleteAsync(collection.Id);
        Assert.Empty(await collections.GetGameIdsAsync(collection.Id));
        Assert.True(await favorites.IsFavoriteAsync(570));
    }

    [Fact]
    public async Task Collections_RejectCaseInsensitiveDuplicateNames()
    {
        using var temporary = new TemporaryDirectory();
        var database = new MaterialSteamDatabase(System.IO.Path.Combine(temporary.Path, "library.db"));
        var collections = new CollectionsRepository(database);

        await collections.CreateAsync("Backlog");

        await Assert.ThrowsAsync<Microsoft.Data.Sqlite.SqliteException>(() => collections.CreateAsync("backlog"));
    }

    private static GameCacheEntry CreateGame(uint appId, string name, DateTimeOffset cachedUtc) => new(
        appId,
        name,
        $"C:\\Games\\{name}",
        "C:\\Games",
        1_000_000,
        cachedUtc.AddDays(-1),
        cachedUtc.AddDays(-2),
        120,
        IsInstalled: true,
        IsAvailable: true,
        MetadataJson: null,
        cachedUtc);
}
