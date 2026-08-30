namespace MaterialSteam.Services.Storage;

public sealed class ArtworkCacheRepository(MaterialSteamDatabase database)
{
    private readonly MaterialSteamDatabase _database = database ?? throw new ArgumentNullException(nameof(database));

    public async Task<ArtworkCacheEntry?> GetAsync(string cacheKey, CancellationToken cancellationToken = default)
    {
        ValidateCacheKey(cacheKey);

        await using var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT source_uri, local_path, content_type, etag, last_modified_utc,
                   cached_utc, expires_utc, last_accessed_utc
            FROM artwork_cache
            WHERE cache_key = $cacheKey;
            """;
        command.Parameters.AddWithValue("$cacheKey", cacheKey);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return new ArtworkCacheEntry(
            cacheKey,
            new Uri(reader.GetString(0), UriKind.Absolute),
            reader.GetString(1),
            reader.IsDBNull(2) ? null : reader.GetString(2),
            reader.IsDBNull(3) ? null : reader.GetString(3),
            reader.IsDBNull(4) ? null : StorageConversions.FromDatabaseText(reader.GetString(4)),
            StorageConversions.FromDatabaseText(reader.GetString(5)),
            StorageConversions.FromDatabaseText(reader.GetString(6)),
            StorageConversions.FromDatabaseText(reader.GetString(7)));
    }

    public async Task UpsertAsync(ArtworkCacheEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ValidateCacheKey(entry.CacheKey);
        if (!entry.SourceUri.IsAbsoluteUri)
        {
            throw new ArgumentException("Artwork source URI must be absolute.", nameof(entry));
        }

        if (entry.ExpiresUtc <= entry.CachedUtc)
        {
            throw new ArgumentException("Artwork expiry must be later than its cache time.", nameof(entry));
        }

        await using var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO artwork_cache(
                cache_key, source_uri, local_path, content_type, etag, last_modified_utc,
                cached_utc, expires_utc, last_accessed_utc)
            VALUES (
                $cacheKey, $sourceUri, $localPath, $contentType, $etag, $lastModifiedUtc,
                $cachedUtc, $expiresUtc, $lastAccessedUtc)
            ON CONFLICT(cache_key) DO UPDATE SET
                source_uri = excluded.source_uri,
                local_path = excluded.local_path,
                content_type = excluded.content_type,
                etag = excluded.etag,
                last_modified_utc = excluded.last_modified_utc,
                cached_utc = excluded.cached_utc,
                expires_utc = excluded.expires_utc,
                last_accessed_utc = excluded.last_accessed_utc;
            """;
        command.Parameters.AddWithValue("$cacheKey", entry.CacheKey);
        command.Parameters.AddWithValue("$sourceUri", entry.SourceUri.AbsoluteUri);
        command.Parameters.AddWithValue("$localPath", Path.GetFullPath(entry.LocalPath));
        command.Parameters.AddWithValue("$contentType", entry.ContentType is null ? DBNull.Value : entry.ContentType);
        command.Parameters.AddWithValue("$etag", entry.ETag is null ? DBNull.Value : entry.ETag);
        command.Parameters.AddWithValue("$lastModifiedUtc", StorageConversions.ToDatabaseValue(entry.LastModifiedUtc));
        command.Parameters.AddWithValue("$cachedUtc", StorageConversions.ToDatabaseText(entry.CachedUtc));
        command.Parameters.AddWithValue("$expiresUtc", StorageConversions.ToDatabaseText(entry.ExpiresUtc));
        command.Parameters.AddWithValue("$lastAccessedUtc", StorageConversions.ToDatabaseText(entry.LastAccessedUtc));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task TouchAsync(
        string cacheKey,
        DateTimeOffset lastAccessedUtc,
        CancellationToken cancellationToken = default)
    {
        ValidateCacheKey(cacheKey);

        await using var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE artwork_cache SET last_accessed_utc = $lastAccessedUtc WHERE cache_key = $cacheKey;";
        command.Parameters.AddWithValue("$cacheKey", cacheKey);
        command.Parameters.AddWithValue("$lastAccessedUtc", StorageConversions.ToDatabaseText(lastAccessedUtc));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ArtworkCacheEntry>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT cache_key, source_uri, local_path, content_type, etag, last_modified_utc,
                   cached_utc, expires_utc, last_accessed_utc
            FROM artwork_cache
            ORDER BY last_accessed_utc;
            """;

        var results = new List<ArtworkCacheEntry>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(new ArtworkCacheEntry(
                reader.GetString(0),
                new Uri(reader.GetString(1), UriKind.Absolute),
                reader.GetString(2),
                reader.IsDBNull(3) ? null : reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.IsDBNull(5) ? null : StorageConversions.FromDatabaseText(reader.GetString(5)),
                StorageConversions.FromDatabaseText(reader.GetString(6)),
                StorageConversions.FromDatabaseText(reader.GetString(7)),
                StorageConversions.FromDatabaseText(reader.GetString(8))));
        }

        return results;
    }

    public async Task DeleteAsync(string cacheKey, CancellationToken cancellationToken = default)
    {
        ValidateCacheKey(cacheKey);
        await using var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM artwork_cache WHERE cache_key = $cacheKey;";
        command.Parameters.AddWithValue("$cacheKey", cacheKey);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task ClearAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM artwork_cache;";
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static void ValidateCacheKey(string cacheKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cacheKey);
        if (cacheKey.Length > 128)
        {
            throw new ArgumentOutOfRangeException(nameof(cacheKey), "Artwork cache keys cannot exceed 128 characters.");
        }
    }
}
