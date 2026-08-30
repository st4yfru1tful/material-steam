namespace MaterialSteam.Services.Storage;

public sealed class FavoritesRepository(MaterialSteamDatabase database, TimeProvider? timeProvider = null)
{
    private readonly MaterialSteamDatabase _database = database ?? throw new ArgumentNullException(nameof(database));
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public async Task SetFavoriteAsync(
        uint appId,
        bool isFavorite,
        CancellationToken cancellationToken = default)
    {
        StorageConversions.ValidateAppId(appId);

        await using var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();

        if (isFavorite)
        {
            command.CommandText = """
                INSERT INTO favorites(app_id, created_utc)
                VALUES ($appId, $createdUtc)
                ON CONFLICT(app_id) DO NOTHING;
                """;
            command.Parameters.AddWithValue("$createdUtc", StorageConversions.ToDatabaseText(_timeProvider.GetUtcNow()));
        }
        else
        {
            command.CommandText = "DELETE FROM favorites WHERE app_id = $appId;";
        }

        command.Parameters.AddWithValue("$appId", (long)appId);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> IsFavoriteAsync(uint appId, CancellationToken cancellationToken = default)
    {
        StorageConversions.ValidateAppId(appId);

        await using var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT EXISTS(SELECT 1 FROM favorites WHERE app_id = $appId);";
        command.Parameters.AddWithValue("$appId", (long)appId);
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false),
            System.Globalization.CultureInfo.InvariantCulture) != 0;
    }

    public async Task<IReadOnlyList<uint>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT app_id FROM favorites ORDER BY created_utc DESC, app_id;";

        var results = new List<uint>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(StorageConversions.ReadAppId(reader.GetInt64(0)));
        }

        return results;
    }
}
