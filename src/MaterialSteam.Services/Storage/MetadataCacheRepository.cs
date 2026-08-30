namespace MaterialSteam.Services.Storage;

public sealed class MetadataCacheRepository(MaterialSteamDatabase database)
{
    private readonly MaterialSteamDatabase _database = database ?? throw new ArgumentNullException(nameof(database));

    public async Task<MetadataCacheEntry?> GetAsync(uint appId, CancellationToken cancellationToken = default)
    {
        StorageConversions.ValidateAppId(appId);

        await using var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT payload_json, fetched_utc, expires_utc
            FROM metadata_cache
            WHERE app_id = $appId;
            """;
        command.Parameters.AddWithValue("$appId", (long)appId);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return new MetadataCacheEntry(
            appId,
            reader.GetString(0),
            StorageConversions.FromDatabaseText(reader.GetString(1)),
            StorageConversions.FromDatabaseText(reader.GetString(2)));
    }

    public async Task UpsertAsync(MetadataCacheEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        StorageConversions.ValidateAppId(entry.AppId);
        ArgumentException.ThrowIfNullOrWhiteSpace(entry.PayloadJson);
        if (entry.ExpiresUtc <= entry.FetchedUtc)
        {
            throw new ArgumentException("Metadata expiry must be later than its fetch time.", nameof(entry));
        }

        await using var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO metadata_cache(app_id, payload_json, fetched_utc, expires_utc)
            VALUES ($appId, $payloadJson, $fetchedUtc, $expiresUtc)
            ON CONFLICT(app_id) DO UPDATE SET
                payload_json = excluded.payload_json,
                fetched_utc = excluded.fetched_utc,
                expires_utc = excluded.expires_utc;
            """;
        command.Parameters.AddWithValue("$appId", (long)entry.AppId);
        command.Parameters.AddWithValue("$payloadJson", entry.PayloadJson);
        command.Parameters.AddWithValue("$fetchedUtc", StorageConversions.ToDatabaseText(entry.FetchedUtc));
        command.Parameters.AddWithValue("$expiresUtc", StorageConversions.ToDatabaseText(entry.ExpiresUtc));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<int> DeleteExpiredAsync(
        DateTimeOffset olderThanUtc,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM metadata_cache WHERE expires_utc < $olderThanUtc;";
        command.Parameters.AddWithValue("$olderThanUtc", StorageConversions.ToDatabaseText(olderThanUtc));
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
