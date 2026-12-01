using System.IO;
using ChronoPlay.Models;
using ChronoPlay.Services;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace ChronoPlay.Data;

public static class DatabaseBootstrapper
{
    public static void InitializeDevelopment()
    {
        AppDataPaths.EnsureDirectories();
        using ChronoPlayDbContext db = new();
        string connectionString = db.Database.GetDbConnection().ConnectionString;
        bool databaseExists = SqlServerDatabaseExists(connectionString);
        string[] migrations = db.Database.GetMigrations().ToArray();
        string[] pendingMigrations = databaseExists
            ? db.Database.GetPendingMigrations().ToArray()
            : migrations;
        if (pendingMigrations.Length == 0)
        {
            return;
        }

        bool adoptEnsureCreatedDatabase = databaseExists && HasLegacySchemaWithoutMigrationHistory(connectionString);
        if (adoptEnsureCreatedDatabase)
        {
            VerifyEnsureCreatedSchema(connectionString);
        }

        string? backupPath = databaseExists
            ? CreateAndVerifySqlServerBackup(connectionString)
            : null;

        try
        {
            if (adoptEnsureCreatedDatabase)
            {
                AdoptEnsureCreatedDatabase(connectionString, migrations);
                StartupLog.WriteMigration(0, "Compatibilidad de esquema LocalDB 1.1", "ADOPTADO; columnas opcionales agregadas");
            }
            else
            {
                db.Database.Migrate();
            }
        }
        catch (Exception migrationException) when (backupPath is not null)
        {
            try
            {
                RestoreSqlServerBackup(connectionString, backupPath);
                StartupLog.WriteMigration(0, "Restauración de respaldo LocalDB", "RESTAURADA");
            }
            catch (Exception restoreException)
            {
                throw new AggregateException(
                    "Falló la migración de LocalDB y también la restauración del respaldo verificado. La aplicación se detuvo.",
                    migrationException,
                    restoreException);
            }

            throw new InvalidOperationException(
                $"Falló la migración de LocalDB. Se restauró la base original desde {backupPath}; la aplicación se detuvo.",
                migrationException);
        }
    }

    private static bool HasLegacySchemaWithoutMigrationHistory(string connectionString)
    {
        using SqlConnection connection = new(connectionString);
        connection.Open();
        using SqlCommand historyTable = connection.CreateCommand();
        historyTable.CommandText = "SELECT CASE WHEN OBJECT_ID(N'dbo.__EFMigrationsHistory', N'U') IS NULL THEN 0 ELSE 1 END;";
        bool hasHistoryTable = Convert.ToInt32(historyTable.ExecuteScalar()) == 1;
        if (hasHistoryTable)
        {
            using SqlCommand historyRows = connection.CreateCommand();
            historyRows.CommandText = "SELECT COUNT(*) FROM dbo.__EFMigrationsHistory;";
            if (Convert.ToInt32(historyRows.ExecuteScalar()) > 0)
            {
                return false;
            }
        }

        using SqlCommand appTables = connection.CreateCommand();
        appTables.CommandText = "SELECT CASE WHEN " +
            "OBJECT_ID(N'dbo.Usuarios', N'U') IS NOT NULL OR " +
            "OBJECT_ID(N'dbo.Consolas', N'U') IS NOT NULL OR " +
            "OBJECT_ID(N'dbo.Configuraciones', N'U') IS NOT NULL OR " +
            "OBJECT_ID(N'dbo.Sesiones', N'U') IS NOT NULL OR " +
            "OBJECT_ID(N'dbo.Ventas', N'U') IS NOT NULL OR " +
            "OBJECT_ID(N'dbo.Productos', N'U') IS NOT NULL OR " +
            "OBJECT_ID(N'dbo.Proveedores', N'U') IS NOT NULL OR " +
            "OBJECT_ID(N'dbo.Compras', N'U') IS NOT NULL OR " +
            "OBJECT_ID(N'dbo.MovimientosCaja', N'U') IS NOT NULL THEN 1 ELSE 0 END;";
        return Convert.ToInt32(appTables.ExecuteScalar()) == 1;
    }

    private static void VerifyEnsureCreatedSchema(string connectionString)
    {
        Dictionary<string, string[]> requiredColumns = new(StringComparer.Ordinal)
        {
            ["Usuarios"] = ["Id", "Nombre", "UsuarioLogin", "Password", "Rol", "Activo", "FechaCreacion"],
            ["Consolas"] = ["Id", "Nombre", "Tipo", "PrecioHora", "Activa", "Ocupada", "HoraInicio", "TiempoJugado", "TiempoObjetivo", "TiempoLibre"],
            ["Configuraciones"] = ["Id", "NombreNegocio", "TiempoPredeterminado", "ModoCobro", "SonidoAlarma", "RetencionHistorial", "RespaldosAutomaticos"],
            ["Sesiones"] = ["Id", "Consola", "Inicio", "Fin", "TiempoJugado", "Total"],
            ["Ventas"] = ["Id", "Fecha", "Tipo", "Concepto", "Total", "Usuario"],
            ["Productos"] = ["Id", "Nombre", "Categoria", "Costo", "PrecioVenta", "Stock", "StockMinimo", "Proveedor"],
            ["Proveedores"] = ["Id", "Nombre", "Telefono", "Observaciones"],
            ["Compras"] = ["Id", "Fecha", "Proveedor", "Producto", "Cantidad", "CostoUnitario", "Total"],
            ["MovimientosCaja"] = ["Id", "Fecha", "Tipo", "Concepto", "Monto", "Naturaleza"]
        };

        using SqlConnection connection = new(connectionString);
        connection.Open();
        foreach ((string table, string[] columns) in requiredColumns)
        {
            foreach (string column in columns)
            {
                using SqlCommand verify = connection.CreateCommand();
                verify.CommandText = "SELECT CASE WHEN COL_LENGTH(@qualifiedColumn, @column) IS NULL THEN 0 ELSE 1 END;";
                verify.Parameters.AddWithValue("@qualifiedColumn", $"dbo.{table}");
                verify.Parameters.AddWithValue("@column", column);
                if (Convert.ToInt32(verify.ExecuteScalar()) != 1)
                {
                    throw new InvalidOperationException(
                        $"La base LocalDB existente no coincide con el esquema 1.1 esperado (falta {table}.{column}). No se modificó.");
                }
            }
        }
    }

    private static void AdoptEnsureCreatedDatabase(string connectionString, IReadOnlyList<string> migrationIds)
    {
        using SqlConnection connection = new(connectionString);
        connection.Open();
        using SqlTransaction transaction = connection.BeginTransaction();

        using (SqlCommand createHistory = connection.CreateCommand())
        {
            createHistory.Transaction = transaction;
            createHistory.CommandText = "IF OBJECT_ID(N'dbo.__EFMigrationsHistory', N'U') IS NULL " +
                "CREATE TABLE dbo.__EFMigrationsHistory (MigrationId nvarchar(150) NOT NULL CONSTRAINT PK___EFMigrationsHistory PRIMARY KEY, ProductVersion nvarchar(32) NOT NULL);";
            createHistory.ExecuteNonQuery();
        }

        AddNullableSqlServerColumn(connection, transaction, "Ventas", "ProductoId");
        AddNullableSqlServerColumn(connection, transaction, "Ventas", "Cantidad");
        AddNullableSqlServerColumn(connection, transaction, "Compras", "ProductoId");
        AddNullableSqlServerColumn(connection, transaction, "MovimientosCaja", "SesionId");
        AddNullableSqlServerColumn(connection, transaction, "MovimientosCaja", "VentaId");
        AddNullableSqlServerColumn(connection, transaction, "MovimientosCaja", "CompraId");

        string productVersion = typeof(DbContext).Assembly.GetName().Version?.ToString(3) ?? "10.0.14";
        foreach (string migrationId in migrationIds)
        {
            using SqlCommand recordMigration = connection.CreateCommand();
            recordMigration.Transaction = transaction;
            recordMigration.CommandText = "IF NOT EXISTS (SELECT 1 FROM dbo.__EFMigrationsHistory WHERE MigrationId = @migrationId) " +
                "INSERT INTO dbo.__EFMigrationsHistory (MigrationId, ProductVersion) VALUES (@migrationId, @productVersion);";
            recordMigration.Parameters.AddWithValue("@migrationId", migrationId);
            recordMigration.Parameters.AddWithValue("@productVersion", productVersion);
            recordMigration.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    private static void AddNullableSqlServerColumn(
        SqlConnection connection,
        SqlTransaction transaction,
        string table,
        string column)
    {
        using SqlCommand addColumn = connection.CreateCommand();
        addColumn.Transaction = transaction;
        addColumn.CommandText = $"IF COL_LENGTH(N'dbo.{table}', N'{column}') IS NULL ALTER TABLE dbo.[{table}] ADD [{column}] int NULL;";
        addColumn.ExecuteNonQuery();
    }

    private static bool SqlServerDatabaseExists(string connectionString)
    {
        SqlConnectionStringBuilder builder = new(connectionString)
        {
            InitialCatalog = "master"
        };
        using SqlConnection connection = new(builder.ConnectionString);
        connection.Open();
        using SqlCommand command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sys.databases WHERE name = @database;";
        command.Parameters.AddWithValue("@database", new SqlConnectionStringBuilder(connectionString).InitialCatalog);
        return Convert.ToInt32(command.ExecuteScalar()) > 0;
    }

    private static string CreateAndVerifySqlServerBackup(string connectionString)
    {
        string backupPath = Path.Combine(
            AppDataPaths.BackupsDirectory,
            $"ChronoPlayDB-pre-1.1.1-{DateTime.Now:yyyyMMdd_HHmmss_fff}.bak");
        SqlConnectionStringBuilder builder = new(connectionString)
        {
            InitialCatalog = "master"
        };
        using SqlConnection connection = new(builder.ConnectionString);
        connection.Open();
        string database = new SqlConnectionStringBuilder(connectionString).InitialCatalog;
        string quotedDatabase = $"[{database.Replace("]", "]]", StringComparison.Ordinal)}]";

        using (SqlCommand backup = connection.CreateCommand())
        {
            backup.CommandText = $"BACKUP DATABASE {quotedDatabase} TO DISK = @path WITH COPY_ONLY, CHECKSUM;";
            backup.Parameters.AddWithValue("@path", backupPath);
            backup.ExecuteNonQuery();
        }

        using (SqlCommand verify = connection.CreateCommand())
        {
            verify.CommandText = "RESTORE VERIFYONLY FROM DISK = @path WITH CHECKSUM;";
            verify.Parameters.AddWithValue("@path", backupPath);
            verify.ExecuteNonQuery();
        }

        return backupPath;
    }

    private static void RestoreSqlServerBackup(string connectionString, string backupPath)
    {
        SqlConnectionStringBuilder builder = new(connectionString)
        {
            InitialCatalog = "master"
        };
        using SqlConnection connection = new(builder.ConnectionString);
        connection.Open();
        string database = new SqlConnectionStringBuilder(connectionString).InitialCatalog;
        string quotedDatabase = $"[{database.Replace("]", "]]", StringComparison.Ordinal)}]";
        using SqlCommand restore = connection.CreateCommand();
        restore.CommandText = $"ALTER DATABASE {quotedDatabase} SET SINGLE_USER WITH ROLLBACK IMMEDIATE; RESTORE DATABASE {quotedDatabase} FROM DISK = @path WITH REPLACE, CHECKSUM; ALTER DATABASE {quotedDatabase} SET MULTI_USER;";
        restore.Parameters.AddWithValue("@path", backupPath);
        restore.ExecuteNonQuery();
    }

    public static void Initialize()
    {
        AppDataPaths.EnsureDirectories();
        bool databaseExisted = File.Exists(AppDataPaths.DatabaseFile);
        DatabaseSchemaMigrator.EnsureSupportedSchemaVersion(AppDataPaths.DatabaseFile);

        using (ChronoPlayDbContext db = new())
        {
            db.Database.EnsureCreated();
        }

        DatabaseSchemaMigrator.ApplyPendingMigrations(AppDataPaths.DatabaseFile, databaseExisted);

        using ChronoPlayDbContext initializedDb = new();
        if (!initializedDb.Configuraciones.Any())
        {
            initializedDb.Configuraciones.Add(new Configuracion
            {
                NombreNegocio = string.Empty,
                RetencionHistorial = "30 días",
                SonidoAlarma = false
            });
            initializedDb.SaveChanges();
        }
    }
}
