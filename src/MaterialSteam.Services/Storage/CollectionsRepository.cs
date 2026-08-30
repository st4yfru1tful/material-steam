using Microsoft.Data.Sqlite;

namespace MaterialSteam.Services.Storage;

public sealed class CollectionsRepository(MaterialSteamDatabase database, TimeProvider? timeProvider = null)
{
    private readonly MaterialSteamDatabase _database = database ?? throw new ArgumentNullException(nameof(database));
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public async Task<LocalCollection> CreateAsync(
        string name,
        uint? colorArgb = null,
        CancellationToken cancellationToken = default)
    {
        var normalizedName = ValidateName(name);
        var now = _timeProvider.GetUtcNow();
        var collection = new LocalCollection(Guid.NewGuid(), normalizedName, colorArgb, now, now);
        await SaveAsync(collection, cancellationToken).ConfigureAwait(false);
        return collection;
    }

    public async Task SaveAsync(LocalCollection collection, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(collection);
        if (collection.Id == Guid.Empty)
        {
            throw new ArgumentException("Collection ID cannot be empty.", nameof(collection));
        }

        var name = ValidateName(collection.Name);
        await using var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO collections(id, name, color_argb, created_utc, updated_utc)
            VALUES ($id, $name, $colorArgb, $createdUtc, $updatedUtc)
            ON CONFLICT(id) DO UPDATE SET
                name = excluded.name,
                color_argb = excluded.color_argb,
                updated_utc = excluded.updated_utc;
            """;
        command.Parameters.AddWithValue("$id", collection.Id.ToString("N"));
        command.Parameters.AddWithValue("$name", name);
        command.Parameters.AddWithValue("$colorArgb", collection.ColorArgb is null ? DBNull.Value : (long)collection.ColorArgb.Value);
        command.Parameters.AddWithValue("$createdUtc", StorageConversions.ToDatabaseText(collection.CreatedUtc));
        command.Parameters.AddWithValue("$updatedUtc", StorageConversions.ToDatabaseText(collection.UpdatedUtc));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<LocalCollection>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, name, color_argb, created_utc, updated_utc
            FROM collections
            ORDER BY name COLLATE NOCASE, id;
            """;

        var results = new List<LocalCollection>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(new LocalCollection(
                Guid.ParseExact(reader.GetString(0), "N"),
                reader.GetString(1),
                reader.IsDBNull(2) ? null : checked((uint)reader.GetInt64(2)),
                StorageConversions.FromDatabaseText(reader.GetString(3)),
                StorageConversions.FromDatabaseText(reader.GetString(4))));
        }

        return results;
    }

    public async Task DeleteAsync(Guid collectionId, CancellationToken cancellationToken = default)
    {
        ValidateId(collectionId);
        await using var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM collections WHERE id = $id;";
        command.Parameters.AddWithValue("$id", collectionId.ToString("N"));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public Task AddGameAsync(Guid collectionId, uint appId, CancellationToken cancellationToken = default) =>
        SetMembershipAsync(collectionId, appId, isMember: true, cancellationToken);

    public Task RemoveGameAsync(Guid collectionId, uint appId, CancellationToken cancellationToken = default) =>
        SetMembershipAsync(collectionId, appId, isMember: false, cancellationToken);

    public async Task<IReadOnlyList<uint>> GetGameIdsAsync(
        Guid collectionId,
        CancellationToken cancellationToken = default)
    {
        ValidateId(collectionId);

        await using var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT app_id FROM collection_games WHERE collection_id = $id ORDER BY added_utc, app_id;";
        command.Parameters.AddWithValue("$id", collectionId.ToString("N"));

        var results = new List<uint>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(StorageConversions.ReadAppId(reader.GetInt64(0)));
        }

        return results;
    }

    private async Task SetMembershipAsync(
        Guid collectionId,
        uint appId,
        bool isMember,
        CancellationToken cancellationToken)
    {
        ValidateId(collectionId);
        StorageConversions.ValidateAppId(appId);

        var now = StorageConversions.ToDatabaseText(_timeProvider.GetUtcNow());
        await using var connection = await _database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        await using (var membershipCommand = connection.CreateCommand())
        {
            membershipCommand.Transaction = (SqliteTransaction)transaction;
            membershipCommand.CommandText = isMember
                ? "INSERT INTO collection_games(collection_id, app_id, added_utc) VALUES ($id, $appId, $now) ON CONFLICT(collection_id, app_id) DO NOTHING;"
                : "DELETE FROM collection_games WHERE collection_id = $id AND app_id = $appId;";
            membershipCommand.Parameters.AddWithValue("$id", collectionId.ToString("N"));
            membershipCommand.Parameters.AddWithValue("$appId", (long)appId);
            membershipCommand.Parameters.AddWithValue("$now", now);
            await membershipCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await using (var updateCommand = connection.CreateCommand())
        {
            updateCommand.Transaction = (SqliteTransaction)transaction;
            updateCommand.CommandText = "UPDATE collections SET updated_utc = $now WHERE id = $id;";
            updateCommand.Parameters.AddWithValue("$id", collectionId.ToString("N"));
            updateCommand.Parameters.AddWithValue("$now", now);
            await updateCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    private static string ValidateName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var normalized = name.Trim();
        if (normalized.Length > 120)
        {
            throw new ArgumentOutOfRangeException(nameof(name), "Collection names cannot exceed 120 characters.");
        }

        return normalized;
    }

    private static void ValidateId(Guid id)
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException("Collection ID cannot be empty.", nameof(id));
        }
    }
}
