using System.IO;
using Microsoft.Data.Sqlite;
using ChronoPlay.Services;

namespace ChronoPlay.Data;

public sealed class SchemaMigrationException : Exception
{
    public string? BackupPath { get; }

    public SchemaMigrationException(string message, string? backupPath, Exception innerException)
        : base(message, innerException)
    {
        BackupPath = backupPath;
    }
}

public sealed class UnsupportedDatabaseVersionException : Exception
{
    public UnsupportedDatabaseVersionException(int currentVersion, int latestVersion)
        : base("Esta base fue creada por una versión más nueva de ChronoPlay, actualiza la aplicación")
    {
        CurrentVersion = currentVersion;
        LatestVersion = latestVersion;
    }

    public int CurrentVersion { get; }

    public int LatestVersion { get; }
}

internal sealed record DatabaseBackupVerification(
    string Path,
    string JournalMode,
    IReadOnlyDictionary<string, long> RowCounts)
{
    public string Summary =>
        $"VERIFICADO; journal_mode={JournalMode}; " +
        string.Join(", ", RowCounts.Select(table => $"{table.Key}={table.Value}"));
}

public static class DatabaseSchemaMigrator
{
    private sealed record SchemaMigration(int Version, string Name, Action<SqliteConnection, SqliteTransaction> Apply);

    private static readonly IReadOnlyList<SchemaMigration> Migrations =
    [
        new(1, "AdditiveLegacyBaselineAndDateIndexes", ApplyAdditiveLegacyBaseline),
        new(2, "AddInventoryOperationReferences", ApplyInventoryOperationReferences)
    ];

    public static void EnsureSupportedSchemaVersion(string databaseFile)
    {
        if (!File.Exists(databaseFile))
        {
            return;
        }

        SqliteConnectionStringBuilder connectionString = new()
        {
            DataSource = databaseFile,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        };
        using SqliteConnection connection = new(connectionString.ToString());
        connection.Open();

        int currentVersion = GetSchemaVersion(connection);
        int latestVersion = Migrations.Count == 0 ? 0 : Migrations[^1].Version;
        if (currentVersion > latestVersion)
        {
            throw new UnsupportedDatabaseVersionException(currentVersion, latestVersion);
        }
    }

    public static void ApplyPendingMigrations(string databaseFile, bool createBackup) =>
        ApplyPendingMigrations(databaseFile, createBackup, writeMigrationLog: true);

    internal static void ApplyPendingMigrations(
        string databaseFile,
        bool createBackup,
        bool writeMigrationLog) =>
        ApplyPendingMigrations(databaseFile, createBackup, writeMigrationLog, AppDataPaths.BackupsDirectory);

    internal static void ApplyPendingMigrations(
        string databaseFile,
        bool createBackup,
        bool writeMigrationLog,
        string backupDirectory)
    {
        EnsureSupportedSchemaVersion(databaseFile);
        using SqliteConnection connection = new($"Data Source={databaseFile};Foreign Keys=True;Pooling=False");
        connection.Open();

        int currentVersion = GetSchemaVersion(connection);
        SchemaMigration[] pending = Migrations
            .Where(migration => migration.Version > currentVersion)
            .ToArray();
        if (pending.Length == 0)
        {
            return;
        }

        string? backupPath = null;
        if (createBackup)
        {
            DatabaseBackupVerification verification = CreateBackup(
                connection,
                currentVersion,
                backupDirectory);
            backupPath = verification.Path;
            if (writeMigrationLog)
            {
                StartupLog.WriteMigration(currentVersion, "Respaldo previo", verification.Summary);
            }
        }

        foreach (SchemaMigration migration in pending)
        {
            try
            {
                using SqliteTransaction transaction = connection.BeginTransaction();
                migration.Apply(connection, transaction);
                SetSchemaVersion(connection, transaction, migration.Version);
                transaction.Commit();
            }
            catch (Exception exception)
            {
                if (writeMigrationLog)
                {
                    try
                    {
                        StartupLog.WriteMigration(migration.Version, migration.Name, $"ERROR: {exception}");
                    }
                    catch (Exception loggingException)
                    {
                        exception = new AggregateException(exception, loggingException);
                    }
                }

                if (backupPath is not null)
                {
                    try
                    {
                        connection.Close();
                        SqliteConnection.ClearAllPools();
                        File.Copy(backupPath, databaseFile, overwrite: true);
                        if (writeMigrationLog)
                        {
                            StartupLog.WriteMigration(0, "Restauración de respaldo", "RESTAURADA");
                        }
                    }
                    catch (Exception restoreException)
                    {
                        exception = new AggregateException(exception, restoreException);
                    }
                }

                throw new SchemaMigrationException(
                    $"Falló la migración {migration.Version} ({migration.Name}). La aplicación se detuvo y se intentó restaurar la base original desde el respaldo verificado.",
                    backupPath,
                    exception);
            }

            if (writeMigrationLog)
            {
                StartupLog.WriteMigration(migration.Version, migration.Name, "APLICADA");
            }
        }
    }

    private static int GetSchemaVersion(SqliteConnection connection)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        return Convert.ToInt32(command.ExecuteScalar());
    }

    private static void SetSchemaVersion(
        SqliteConnection connection,
        SqliteTransaction transaction,
        int version)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"PRAGMA user_version = {version};";
        command.ExecuteNonQuery();
    }

    internal static DatabaseBackupVerification CreateBackup(
        SqliteConnection source,
        int currentVersion,
        string backupDirectory)
    {
        Directory.CreateDirectory(backupDirectory);
        string timestamp = DateTime.Now.ToString("yyyy-MM-dd_HHmmss_fff");
        string backupPath = Path.Combine(
            backupDirectory,
            $"chronoplay_v{currentVersion}_{timestamp}.bak");
        string journalMode = GetJournalMode(source);
        Dictionary<string, long> sourceCounts = GetPrincipalTableCounts(source);

        using (SqliteConnection backup = new($"Data Source={backupPath};Pooling=False"))
        {
            backup.Open();
            source.BackupDatabase(backup);
            VerifyBackup(backup, sourceCounts);
        }

        FileInfo[] oldBackups = new DirectoryInfo(backupDirectory)
            .GetFiles("chronoplay_v*_*.bak")
            .OrderByDescending(file => file.LastWriteTimeUtc)
            .Skip(5)
            .ToArray();
        foreach (FileInfo oldBackup in oldBackups)
        {
            oldBackup.Delete();
        }

        return new DatabaseBackupVerification(backupPath, journalMode, sourceCounts);
    }

    private static string GetJournalMode(SqliteConnection connection)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "PRAGMA journal_mode;";
        return Convert.ToString(command.ExecuteScalar()) ?? "unknown";
    }

    private static Dictionary<string, long> GetPrincipalTableCounts(SqliteConnection connection)
    {
        string[] tables = [
            "Usuarios", "Consolas", "Configuraciones", "Sesiones", "Ventas",
            "Productos", "Proveedores", "Compras", "MovimientosCaja"
        ];
        Dictionary<string, long> counts = new(StringComparer.OrdinalIgnoreCase);

        foreach (string table in tables)
        {
            using SqliteCommand exists = connection.CreateCommand();
            exists.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = $table LIMIT 1;";
            exists.Parameters.AddWithValue("$table", table);
            if (exists.ExecuteScalar() is null)
            {
                continue;
            }

            using SqliteCommand count = connection.CreateCommand();
            count.CommandText = $"SELECT COUNT(*) FROM \"{table}\";";
            counts.Add(table, Convert.ToInt64(count.ExecuteScalar()));
        }

        return counts;
    }

    private static void VerifyBackup(SqliteConnection backup, IReadOnlyDictionary<string, long> sourceCounts)
    {
        using SqliteCommand integrity = backup.CreateCommand();
        integrity.CommandText = "PRAGMA integrity_check;";
        string? integrityResult = Convert.ToString(integrity.ExecuteScalar());
        if (!string.Equals(integrityResult, "ok", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"El respaldo SQLite no pasó integrity_check: {integrityResult}");
        }

        Dictionary<string, long> backupCounts = GetPrincipalTableCounts(backup);
        if (sourceCounts.Count != backupCounts.Count ||
            sourceCounts.Any(sourceTable => !backupCounts.TryGetValue(sourceTable.Key, out long count) || count != sourceTable.Value))
        {
            throw new InvalidDataException("El respaldo SQLite no contiene el mismo conjunto de filas que la base original.");
        }
    }

    private static void ApplyAdditiveLegacyBaseline(SqliteConnection connection, SqliteTransaction transaction)
    {
        EnsureTable(connection, transaction, "Consolas",
            "CREATE TABLE IF NOT EXISTS \"Consolas\" (\"Id\" INTEGER NOT NULL CONSTRAINT \"PK_Consolas\" PRIMARY KEY AUTOINCREMENT, \"Nombre\" TEXT NOT NULL DEFAULT '', \"Tipo\" TEXT NOT NULL DEFAULT '', \"PrecioHora\" TEXT NOT NULL DEFAULT '0', \"Activa\" INTEGER NOT NULL DEFAULT 1, \"Ocupada\" INTEGER NOT NULL DEFAULT 0, \"HoraInicio\" TEXT NOT NULL DEFAULT '0001-01-01 00:00:00', \"TiempoJugado\" TEXT NOT NULL DEFAULT '00:00:00', \"TiempoObjetivo\" TEXT NOT NULL DEFAULT '00:00:00', \"TiempoLibre\" INTEGER NOT NULL DEFAULT 0);");
        EnsureColumn(connection, transaction, "Consolas", "Nombre", "TEXT NOT NULL DEFAULT ''");
        EnsureColumn(connection, transaction, "Consolas", "Tipo", "TEXT NOT NULL DEFAULT ''");
        EnsureColumn(connection, transaction, "Consolas", "PrecioHora", "TEXT NOT NULL DEFAULT '0'");
        EnsureColumn(connection, transaction, "Consolas", "Activa", "INTEGER NOT NULL DEFAULT 1");
        EnsureColumn(connection, transaction, "Consolas", "Ocupada", "INTEGER NOT NULL DEFAULT 0");
        EnsureColumn(connection, transaction, "Consolas", "HoraInicio", "TEXT NOT NULL DEFAULT '0001-01-01 00:00:00'");
        EnsureColumn(connection, transaction, "Consolas", "TiempoJugado", "TEXT NOT NULL DEFAULT '00:00:00'");
        EnsureColumn(connection, transaction, "Consolas", "TiempoObjetivo", "TEXT NOT NULL DEFAULT '00:00:00'");
        EnsureColumn(connection, transaction, "Consolas", "TiempoLibre", "INTEGER NOT NULL DEFAULT 0");

        EnsureTable(connection, transaction, "Configuraciones",
            "CREATE TABLE IF NOT EXISTS \"Configuraciones\" (\"Id\" INTEGER NOT NULL CONSTRAINT \"PK_Configuraciones\" PRIMARY KEY AUTOINCREMENT, \"NombreNegocio\" TEXT NOT NULL DEFAULT '', \"TiempoPredeterminado\" TEXT NOT NULL DEFAULT '', \"ModoCobro\" TEXT NOT NULL DEFAULT '', \"SonidoAlarma\" INTEGER NOT NULL DEFAULT 0, \"RetencionHistorial\" TEXT NOT NULL DEFAULT '30 días', \"RespaldosAutomaticos\" INTEGER NOT NULL DEFAULT 0);");
        EnsureColumn(connection, transaction, "Configuraciones", "NombreNegocio", "TEXT NOT NULL DEFAULT ''");
        EnsureColumn(connection, transaction, "Configuraciones", "TiempoPredeterminado", "TEXT NOT NULL DEFAULT ''");
        EnsureColumn(connection, transaction, "Configuraciones", "ModoCobro", "TEXT NOT NULL DEFAULT ''");
        EnsureColumn(connection, transaction, "Configuraciones", "SonidoAlarma", "INTEGER NOT NULL DEFAULT 0");
        EnsureColumn(connection, transaction, "Configuraciones", "RetencionHistorial", "TEXT NOT NULL DEFAULT '30 días'");
        EnsureColumn(connection, transaction, "Configuraciones", "RespaldosAutomaticos", "INTEGER NOT NULL DEFAULT 0");

        EnsureTable(connection, transaction, "Sesiones",
            "CREATE TABLE IF NOT EXISTS \"Sesiones\" (\"Id\" INTEGER NOT NULL CONSTRAINT \"PK_Sesiones\" PRIMARY KEY AUTOINCREMENT, \"Consola\" TEXT NOT NULL DEFAULT '', \"Inicio\" TEXT NOT NULL DEFAULT '0001-01-01 00:00:00', \"Fin\" TEXT NOT NULL DEFAULT '0001-01-01 00:00:00', \"TiempoJugado\" TEXT NOT NULL DEFAULT '00:00:00', \"Total\" TEXT NOT NULL DEFAULT '0');");
        EnsureColumn(connection, transaction, "Sesiones", "Consola", "TEXT NOT NULL DEFAULT ''");
        EnsureColumn(connection, transaction, "Sesiones", "Inicio", "TEXT NOT NULL DEFAULT '0001-01-01 00:00:00'");
        EnsureColumn(connection, transaction, "Sesiones", "Fin", "TEXT NOT NULL DEFAULT '0001-01-01 00:00:00'");
        EnsureColumn(connection, transaction, "Sesiones", "TiempoJugado", "TEXT NOT NULL DEFAULT '00:00:00'");
        EnsureColumn(connection, transaction, "Sesiones", "Total", "TEXT NOT NULL DEFAULT '0'");

        EnsureTable(connection, transaction, "Ventas",
            "CREATE TABLE IF NOT EXISTS \"Ventas\" (\"Id\" INTEGER NOT NULL CONSTRAINT \"PK_Ventas\" PRIMARY KEY AUTOINCREMENT, \"Fecha\" TEXT NOT NULL DEFAULT '0001-01-01 00:00:00', \"Tipo\" TEXT NOT NULL DEFAULT '', \"Concepto\" TEXT NOT NULL DEFAULT '', \"Total\" TEXT NOT NULL DEFAULT '0', \"Usuario\" TEXT NOT NULL DEFAULT '');");
        EnsureColumn(connection, transaction, "Ventas", "Fecha", "TEXT NOT NULL DEFAULT '0001-01-01 00:00:00'");
        EnsureColumn(connection, transaction, "Ventas", "Tipo", "TEXT NOT NULL DEFAULT ''");
        EnsureColumn(connection, transaction, "Ventas", "Concepto", "TEXT NOT NULL DEFAULT ''");
        EnsureColumn(connection, transaction, "Ventas", "Total", "TEXT NOT NULL DEFAULT '0'");
        EnsureColumn(connection, transaction, "Ventas", "Usuario", "TEXT NOT NULL DEFAULT ''");

        EnsureColumn(connection, transaction, "Usuarios", "FechaCreacion", "TEXT NOT NULL DEFAULT '0001-01-01 00:00:00'");

        CreateIndexIfColumnExists(connection, transaction, "Sesiones", "Fin", "IX_Sesiones_Fin");
        CreateIndexIfColumnExists(connection, transaction, "Ventas", "Fecha", "IX_Ventas_Fecha");
        CreateIndexIfColumnExists(connection, transaction, "MovimientosCaja", "Fecha", "IX_MovimientosCaja_Fecha");
    }

    private static void ApplyInventoryOperationReferences(SqliteConnection connection, SqliteTransaction transaction)
    {
        EnsureColumn(connection, transaction, "Ventas", "ProductoId", "INTEGER NULL");
        EnsureColumn(connection, transaction, "Ventas", "Cantidad", "INTEGER NULL");
        EnsureColumn(connection, transaction, "Compras", "ProductoId", "INTEGER NULL");
        EnsureColumn(connection, transaction, "MovimientosCaja", "SesionId", "INTEGER NULL");
        EnsureColumn(connection, transaction, "MovimientosCaja", "VentaId", "INTEGER NULL");
        EnsureColumn(connection, transaction, "MovimientosCaja", "CompraId", "INTEGER NULL");
    }

    private static void EnsureTable(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string table,
        string createSql)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = createSql;
        command.ExecuteNonQuery();

        using SqliteCommand verifyCommand = connection.CreateCommand();
        verifyCommand.Transaction = transaction;
        verifyCommand.CommandText = "SELECT 1 FROM pragma_table_info($table) WHERE name = 'Id' LIMIT 1;";
        verifyCommand.Parameters.AddWithValue("$table", table);
        if (verifyCommand.ExecuteScalar() is null)
        {
            throw new InvalidOperationException($"La tabla {table} no contiene la columna Id requerida. Se canceló la migración sin eliminar datos.");
        }
    }

    private static void EnsureColumn(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string table,
        string column,
        string definition)
    {
        if (!TableExists(connection, transaction, table))
        {
            return;
        }

        using (SqliteCommand command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = $"PRAGMA table_info(\"{table}\");";
            using SqliteDataReader reader = command.ExecuteReader();
            while (reader.Read())
            {
                if (string.Equals(reader.GetString(1), column, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
            }
        }

        using SqliteCommand addColumn = connection.CreateCommand();
        addColumn.Transaction = transaction;
        addColumn.CommandText = $"ALTER TABLE \"{table}\" ADD COLUMN \"{column}\" {definition};";
        addColumn.ExecuteNonQuery();
    }

    private static bool TableExists(SqliteConnection connection, SqliteTransaction transaction, string table)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = $table LIMIT 1;";
        command.Parameters.AddWithValue("$table", table);
        return command.ExecuteScalar() is not null;
    }

    private static void CreateIndexIfColumnExists(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string table,
        string column,
        string index)
    {
        using (SqliteCommand tableCommand = connection.CreateCommand())
        {
            tableCommand.Transaction = transaction;
            tableCommand.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = $table LIMIT 1;";
            tableCommand.Parameters.AddWithValue("$table", table);
            if (tableCommand.ExecuteScalar() is null)
            {
                return;
            }
        }

        bool columnExists = false;
        using (SqliteCommand columnCommand = connection.CreateCommand())
        {
            columnCommand.Transaction = transaction;
            columnCommand.CommandText = $"PRAGMA table_info(\"{table}\");";
            using SqliteDataReader reader = columnCommand.ExecuteReader();
            while (reader.Read())
            {
                if (string.Equals(reader.GetString(1), column, StringComparison.OrdinalIgnoreCase))
                {
                    columnExists = true;
                    break;
                }
            }
        }

        if (!columnExists)
        {
            return;
        }

        using SqliteCommand indexCommand = connection.CreateCommand();
        indexCommand.Transaction = transaction;
        indexCommand.CommandText = $"CREATE INDEX IF NOT EXISTS \"{index}\" ON \"{table}\" (\"{column}\");";
        indexCommand.ExecuteNonQuery();
    }
}
