using Microsoft.Data.Sqlite;

namespace MaterialSteam.Services.Storage;

public sealed class GameCacheRepository(MaterialSteamDatabase database)
{
    private readonly MaterialSteamDatabase _database = database ?? throw new ArgumentNullException(nameof(database));

    public async Task UpsertAsync(GameCacheEntry game, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(game);
        Validate(game);

        await using var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = CreateUpsertCommand(connection);
        Bind(command, game);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task UpsertManyAsync(
        IEnumerable<GameCacheEntry> games,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(games);

        var materialized = games.ToArray();
        foreach (var game in materialized)
        {
            Validate(game);
        }

        await using var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = CreateUpsertCommand(connection);
        command.Transaction = (SqliteTransaction)transaction;

        foreach (var game in materialized)
        {
            Bind(command, game);
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<GameCacheEntry?> GetAsync(uint appId, CancellationToken cancellationToken = default)
    {
        StorageConversions.ValidateAppId(appId);

        await using var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {Columns} FROM game_cache WHERE app_id = $appId;";
        command.Parameters.AddWithValue("$appId", (long)appId);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? Read(reader) : null;
    }

    public async Task<IReadOnlyList<GameCacheEntry>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {Columns} FROM game_cache ORDER BY name COLLATE NOCASE, app_id;";

        var results = new List<GameCacheEntry>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(Read(reader));
        }

        return results;
    }

    public async Task SetAvailabilityAsync(
        uint appId,
        bool isAvailable,
        DateTimeOffset cachedUtc,
        CancellationToken cancellationToken = default)
    {
        StorageConversions.ValidateAppId(appId);

        await using var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE game_cache
            SET is_available = $isAvailable, cached_utc = $cachedUtc
            WHERE app_id = $appId;
            """;
        command.Parameters.AddWithValue("$appId", (long)appId);
        command.Parameters.AddWithValue("$isAvailable", isAvailable ? 1 : 0);
        command.Parameters.AddWithValue("$cachedUtc", StorageConversions.ToDatabaseText(cachedUtc));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private const string Columns = """
        app_id, name, install_directory, library_path, size_on_disk_bytes,
        last_updated_utc, last_played_utc, playtime_minutes, is_installed,
        is_available, metadata_json, cached_utc
        """;

    private static SqliteCommand CreateUpsertCommand(SqliteConnection connection)
    {
        var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO game_cache (
                app_id, name, install_directory, library_path, size_on_disk_bytes,
                last_updated_utc, last_played_utc, playtime_minutes, is_installed,
                is_available, metadata_json, cached_utc)
            VALUES (
                $appId, $name, $installDirectory, $libraryPath, $sizeOnDiskBytes,
                $lastUpdatedUtc, $lastPlayedUtc, $playtimeMinutes, $isInstalled,
                $isAvailable, $metadataJson, $cachedUtc)
            ON CONFLICT(app_id) DO UPDATE SET
                name = excluded.name,
                install_directory = excluded.install_directory,
                library_path = excluded.library_path,
                size_on_disk_bytes = excluded.size_on_disk_bytes,
                last_updated_utc = excluded.last_updated_utc,
                last_played_utc = excluded.last_played_utc,
                playtime_minutes = excluded.playtime_minutes,
                is_installed = excluded.is_installed,
                is_available = excluded.is_available,
                metadata_json = COALESCE(excluded.metadata_json, game_cache.metadata_json),
                cached_utc = excluded.cached_utc;
            """;

        command.Parameters.Add("$appId", SqliteType.Integer);
        command.Parameters.Add("$name", SqliteType.Text);
        command.Parameters.Add("$installDirectory", SqliteType.Text);
        command.Parameters.Add("$libraryPath", SqliteType.Text);
        command.Parameters.Add("$sizeOnDiskBytes", SqliteType.Integer);
        command.Parameters.Add("$lastUpdatedUtc", SqliteType.Text);
        command.Parameters.Add("$lastPlayedUtc", SqliteType.Text);
        command.Parameters.Add("$playtimeMinutes", SqliteType.Integer);
        command.Parameters.Add("$isInstalled", SqliteType.Integer);
        command.Parameters.Add("$isAvailable", SqliteType.Integer);
        command.Parameters.Add("$metadataJson", SqliteType.Text);
        command.Parameters.Add("$cachedUtc", SqliteType.Text);
        return command;
    }

    private static void Bind(SqliteCommand command, GameCacheEntry game)
    {
        command.Parameters["$appId"].Value = (long)game.AppId;
        command.Parameters["$name"].Value = game.Name.Trim();
        command.Parameters["$installDirectory"].Value = game.InstallDirectory is null ? DBNull.Value : game.InstallDirectory;
        command.Parameters["$libraryPath"].Value = game.LibraryPath is null ? DBNull.Value : game.LibraryPath;
        command.Parameters["$sizeOnDiskBytes"].Value = game.SizeOnDiskBytes is null ? DBNull.Value : game.SizeOnDiskBytes.Value;
        command.Parameters["$lastUpdatedUtc"].Value = StorageConversions.ToDatabaseValue(game.LastUpdatedUtc);
        command.Parameters["$lastPlayedUtc"].Value = StorageConversions.ToDatabaseValue(game.LastPlayedUtc);
        command.Parameters["$playtimeMinutes"].Value = game.PlaytimeMinutes is null ? DBNull.Value : game.PlaytimeMinutes.Value;
        command.Parameters["$isInstalled"].Value = game.IsInstalled ? 1 : 0;
        command.Parameters["$isAvailable"].Value = game.IsAvailable ? 1 : 0;
        command.Parameters["$metadataJson"].Value = game.MetadataJson is null ? DBNull.Value : game.MetadataJson;
        command.Parameters["$cachedUtc"].Value = StorageConversions.ToDatabaseText(game.CachedUtc);
    }

    private static GameCacheEntry Read(SqliteDataReader reader) => new(
        AppId: StorageConversions.ReadAppId(reader.GetInt64(0)),
        Name: reader.GetString(1),
        InstallDirectory: reader.IsDBNull(2) ? null : reader.GetString(2),
        LibraryPath: reader.IsDBNull(3) ? null : reader.GetString(3),
        SizeOnDiskBytes: reader.IsDBNull(4) ? null : reader.GetInt64(4),
        LastUpdatedUtc: reader.IsDBNull(5) ? null : StorageConversions.FromDatabaseText(reader.GetString(5)),
        LastPlayedUtc: reader.IsDBNull(6) ? null : StorageConversions.FromDatabaseText(reader.GetString(6)),
        PlaytimeMinutes: reader.IsDBNull(7) ? null : reader.GetInt32(7),
        IsInstalled: reader.GetInt64(8) != 0,
        IsAvailable: reader.GetInt64(9) != 0,
        MetadataJson: reader.IsDBNull(10) ? null : reader.GetString(10),
        CachedUtc: StorageConversions.FromDatabaseText(reader.GetString(11)));

    private static void Validate(GameCacheEntry game)
    {
        StorageConversions.ValidateAppId(game.AppId);
        ArgumentException.ThrowIfNullOrWhiteSpace(game.Name);
        ArgumentOutOfRangeException.ThrowIfNegative(game.SizeOnDiskBytes ?? 0);
        ArgumentOutOfRangeException.ThrowIfNegative(game.PlaytimeMinutes ?? 0);
    }
}
