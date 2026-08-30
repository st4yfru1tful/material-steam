using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace MaterialSteam.Services.Storage;

/// <summary>
/// Owns the local SQLite schema and applies forward-only, transactional migrations.
/// Callers may safely invoke <see cref="InitializeAsync"/> more than once.
/// </summary>
public sealed class MaterialSteamDatabase
{
    private const string CreateMigrationsTableSql = """
        CREATE TABLE IF NOT EXISTS schema_migrations (
            version INTEGER NOT NULL PRIMARY KEY,
            applied_utc TEXT NOT NULL
        );
        """;

    private static readonly Migration[] Migrations =
    [
        new(1, """
            CREATE TABLE game_cache (
                app_id INTEGER NOT NULL PRIMARY KEY,
                name TEXT NOT NULL,
                install_directory TEXT NULL,
                library_path TEXT NULL,
                size_on_disk_bytes INTEGER NULL,
                last_updated_utc TEXT NULL,
                last_played_utc TEXT NULL,
                playtime_minutes INTEGER NULL,
                is_installed INTEGER NOT NULL,
                is_available INTEGER NOT NULL,
                metadata_json TEXT NULL,
                cached_utc TEXT NOT NULL,
                CHECK (app_id > 0 AND app_id <= 4294967295),
                CHECK (size_on_disk_bytes IS NULL OR size_on_disk_bytes >= 0),
                CHECK (playtime_minutes IS NULL OR playtime_minutes >= 0),
                CHECK (is_installed IN (0, 1)),
                CHECK (is_available IN (0, 1))
            );

            CREATE INDEX ix_game_cache_name ON game_cache(name COLLATE NOCASE);
            CREATE INDEX ix_game_cache_last_played ON game_cache(last_played_utc DESC);

            CREATE TABLE favorites (
                app_id INTEGER NOT NULL PRIMARY KEY,
                created_utc TEXT NOT NULL,
                CHECK (app_id > 0 AND app_id <= 4294967295)
            );

            CREATE TABLE collections (
                id TEXT NOT NULL PRIMARY KEY,
                name TEXT NOT NULL COLLATE NOCASE UNIQUE,
                color_argb INTEGER NULL,
                created_utc TEXT NOT NULL,
                updated_utc TEXT NOT NULL,
                CHECK (length(trim(name)) > 0 AND length(name) <= 120)
            );

            CREATE TABLE collection_games (
                collection_id TEXT NOT NULL,
                app_id INTEGER NOT NULL,
                added_utc TEXT NOT NULL,
                PRIMARY KEY (collection_id, app_id),
                FOREIGN KEY (collection_id) REFERENCES collections(id) ON DELETE CASCADE,
                CHECK (app_id > 0 AND app_id <= 4294967295)
            );

            CREATE INDEX ix_collection_games_app_id ON collection_games(app_id);
            """),
        new(2, """
            CREATE TABLE metadata_cache (
                app_id INTEGER NOT NULL PRIMARY KEY,
                payload_json TEXT NOT NULL,
                fetched_utc TEXT NOT NULL,
                expires_utc TEXT NOT NULL,
                CHECK (app_id > 0 AND app_id <= 4294967295)
            );

            CREATE INDEX ix_metadata_cache_expires ON metadata_cache(expires_utc);

            CREATE TABLE artwork_cache (
                cache_key TEXT NOT NULL PRIMARY KEY,
                source_uri TEXT NOT NULL,
                local_path TEXT NOT NULL,
                content_type TEXT NULL,
                etag TEXT NULL,
                last_modified_utc TEXT NULL,
                cached_utc TEXT NOT NULL,
                expires_utc TEXT NOT NULL,
                last_accessed_utc TEXT NOT NULL
            );

            CREATE INDEX ix_artwork_cache_expires ON artwork_cache(expires_utc);
            CREATE INDEX ix_artwork_cache_last_accessed ON artwork_cache(last_accessed_utc);
            """),
    ];

    private readonly string _connectionString;
    private readonly string _databasePath;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _initializationGate = new(1, 1);
    private volatile bool _initialized;

    public MaterialSteamDatabase(string databasePath, ILogger<MaterialSteamDatabase>? logger = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);

        _databasePath = Path.GetFullPath(databasePath);
        _logger = logger ?? NullLogger<MaterialSteamDatabase>.Instance;
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = _databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
            Pooling = true,
            ForeignKeys = true,
        }.ToString();
    }

    public string DatabasePath => _databasePath;

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (_initialized)
        {
            return;
        }

        await _initializationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_initialized)
            {
                return;
            }

            var parent = Path.GetDirectoryName(_databasePath)
                ?? throw new InvalidOperationException("Database path has no parent directory.");
            Directory.CreateDirectory(parent);

            await using var connection = await OpenRawConnectionAsync(cancellationToken).ConfigureAwait(false);

            await using (var command = connection.CreateCommand())
            {
                command.CommandText = CreateMigrationsTableSql;
                await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            var currentVersion = await ReadSchemaVersionAsync(connection, cancellationToken).ConfigureAwait(false);
            foreach (var migration in Migrations.Where(item => item.Version > currentVersion))
            {
                await ApplyMigrationAsync(connection, migration, cancellationToken).ConfigureAwait(false);
                currentVersion = migration.Version;
            }

            _initialized = true;
            _logger.LogInformation("Material Steam database initialized at schema version {SchemaVersion}", currentVersion);
        }
        finally
        {
            _initializationGate.Release();
        }
    }

    public async Task<SqliteConnection> OpenConnectionAsync(CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken).ConfigureAwait(false);
        return await OpenRawConnectionAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<int> GetSchemaVersionAsync(CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = await OpenRawConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await ReadSchemaVersionAsync(connection, cancellationToken).ConfigureAwait(false);
    }

    private async Task<SqliteConnection> OpenRawConnectionAsync(CancellationToken cancellationToken)
    {
        var connection = new SqliteConnection(_connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL; PRAGMA busy_timeout=5000; PRAGMA foreign_keys=ON;";
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private async Task ApplyMigrationAsync(
        SqliteConnection connection,
        Migration migration,
        CancellationToken cancellationToken)
    {
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using (var migrationCommand = connection.CreateCommand())
            {
                migrationCommand.Transaction = (SqliteTransaction)transaction;
                migrationCommand.CommandText = migration.Sql;
                await migrationCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await using (var versionCommand = connection.CreateCommand())
            {
                versionCommand.Transaction = (SqliteTransaction)transaction;
                versionCommand.CommandText = "INSERT INTO schema_migrations(version, applied_utc) VALUES ($version, $appliedUtc);";
                versionCommand.Parameters.AddWithValue("$version", migration.Version);
                versionCommand.Parameters.AddWithValue("$appliedUtc", StorageConversions.ToDatabaseText(DateTimeOffset.UtcNow));
                await versionCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            _logger.LogInformation("Applied database migration {MigrationVersion}", migration.Version);
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }

    private static async Task<int> ReadSchemaVersionAsync(
        SqliteConnection connection,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COALESCE(MAX(version), 0) FROM schema_migrations;";
        var result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return Convert.ToInt32(result, System.Globalization.CultureInfo.InvariantCulture);
    }

    private sealed record Migration(int Version, string Sql);
}
