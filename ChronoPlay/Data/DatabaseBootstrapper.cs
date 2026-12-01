using System.IO;
using System.Windows;
using ChronoPlay.Models;
using ChronoPlay.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace ChronoPlay.Data;

public static class DatabaseBootstrapper
{
    public static void Initialize()
    {
        AppDataPaths.EnsureDirectories();
        bool databaseExisted = File.Exists(AppDataPaths.DatabaseFile);
        DatabaseSchemaMigrator.EnsureSupportedSchemaVersion(AppDataPaths.DatabaseFile);

        using (ChronoPlayDbContext db = new())
        {
            db.Database.EnsureCreated();
        }

        try
        {
            DatabaseSchemaMigrator.ApplyPendingMigrations(AppDataPaths.DatabaseFile, databaseExisted);
        }
        catch (SchemaMigrationException exception) when (!string.IsNullOrWhiteSpace(exception.BackupPath))
        {
            bool restoreBackup = MessageBox.Show(
                $"{exception.Message}{Environment.NewLine}{Environment.NewLine}¿Deseas restaurar la copia previa a la migración?{Environment.NewLine}{exception.BackupPath}",
                "Error al actualizar la base de datos",
                MessageBoxButton.YesNo,
                MessageBoxImage.Error) == MessageBoxResult.Yes;

            if (restoreBackup)
            {
                SqliteConnection.ClearAllPools();
                File.Copy(exception.BackupPath, AppDataPaths.DatabaseFile, overwrite: true);
                StartupLog.WriteMigration(0, "Restauración de respaldo", "RESTAURADA");
            }

            throw;
        }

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
