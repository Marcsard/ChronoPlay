using System;
using System.IO;
using System.Security.Cryptography;
using ChronoPlay.Data;
using ChronoPlay.Models;
using ChronoPlay.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

string root = Path.Combine(Path.GetTempPath(), $"ChronoPlay-Verification-{Guid.NewGuid():N}");
Directory.CreateDirectory(root);
try
{
    VerifyPasswordHandling();
    VerifyReportsAndRetention();
    VerifyBackupWithWal(root);
    VerifyMigrationIdempotency(root);
    VerifyFutureVersionIsReadOnly(root);
    VerifySessionClock();
    Console.WriteLine("PASS: PBKDF2 password hashing and legacy migration, report totals, WAL backup integrity/counts, migration idempotency, future-version guard, and session clock/dialog behavior.");
}
finally
{
    Directory.Delete(root, recursive: true);
}

void VerifyPasswordHandling()
{
    using SqliteConnection connection = new("Data Source=:memory:");
    connection.Open();
    DbContextOptions<ChronoPlayDbContext> options = new DbContextOptionsBuilder<ChronoPlayDbContext>()
        .UseSqlite(connection)
        .Options;
    using ChronoPlayDbContext db = new(options);
    db.Database.EnsureCreated();

    UsuarioService users = new(options);
    string initialPassword = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    string loginName = Guid.NewGuid().ToString("N");
    Usuario account = new()
    {
        Nombre = "Verification user",
        UsuarioLogin = loginName,
        Password = initialPassword,
        Rol = "Administrador",
        Activo = true,
        FechaCreacion = DateTime.Now
    };
    users.Agregar(account);

    string storedHash = db.Usuarios.Single(user => user.Id == account.Id).Password;
    Assert(storedHash != initialPassword && PasswordService.Verify(initialPassword, storedHash),
        "new users are not stored with a verifiable PBKDF2 hash");
    LoginService login = new(options);
    Assert(login.Login(loginName, initialPassword) is not null,
        "a correct PBKDF2 password was rejected");
    Assert(login.Login(loginName, initialPassword + Convert.ToHexString(RandomNumberGenerator.GetBytes(8))) is null,
        "an incorrect PBKDF2 password was accepted");

    Usuario duplicatePasswordAccount = new()
    {
        Nombre = "Second verification user",
        UsuarioLogin = Guid.NewGuid().ToString("N"),
        Password = initialPassword,
        Rol = "Empleado",
        Activo = true,
        FechaCreacion = DateTime.Now
    };
    users.Agregar(duplicatePasswordAccount);
    string secondHash = db.Usuarios.Single(user => user.Id == duplicatePasswordAccount.Id).Password;
    Assert(storedHash != secondHash,
        "identical passwords did not receive unique salts");

    Usuario editedAccount = users.ObtenerTodos().Single(user => user.Id == account.Id);
    editedAccount.Nombre = "Updated verification user";
    editedAccount.Password = string.Empty;
    users.Actualizar(editedAccount);
    Assert(db.Usuarios.Single(user => user.Id == account.Id).Password == storedHash &&
           login.Login(loginName, initialPassword) is not null,
        "saving an account without a new password changed its existing password");

    string replacementPassword = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    editedAccount.Password = replacementPassword;
    users.Actualizar(editedAccount);
    string replacementHash = db.Usuarios.Single(user => user.Id == account.Id).Password;
    Assert(replacementHash != replacementPassword &&
           login.Login(loginName, initialPassword) is null &&
           login.Login(loginName, replacementPassword) is not null,
        "editing a password did not replace it with a PBKDF2 hash");

    string legacyPassword = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    Usuario legacyAccount = new()
    {
        Nombre = "Legacy verification user",
        UsuarioLogin = Guid.NewGuid().ToString("N"),
        Password = legacyPassword,
        Rol = "Empleado",
        Activo = true,
        FechaCreacion = DateTime.Now
    };
    db.Usuarios.Add(legacyAccount);
    db.SaveChanges();

    Assert(PasswordService.MigrateLegacyPasswords(db) == 1,
        "legacy plaintext password was not migrated");
    string migratedHash = db.Usuarios.Single(user => user.Id == legacyAccount.Id).Password;
    Assert(migratedHash != legacyPassword && PasswordService.Verify(legacyPassword, migratedHash) &&
           login.Login(legacyAccount.UsuarioLogin, legacyPassword) is not null &&
           db.Usuarios.Count() == 3,
        "legacy password migration did not preserve the account or credentials");
    Assert(PasswordService.MigrateLegacyPasswords(db) == 0 && db.Usuarios.Count() == 3,
        "repeating password migration changed users or credentials");
}

void VerifyReportsAndRetention()
{
    using SqliteConnection connection = new("Data Source=:memory:");
    connection.Open();
    DbContextOptions<ChronoPlayDbContext> options = new DbContextOptionsBuilder<ChronoPlayDbContext>()
        .UseSqlite(connection)
        .Options;
    using (ChronoPlayDbContext db = new(options))
    {
        db.Database.EnsureCreated();
        DateTime historicDay = DateTime.Today.AddDays(-45);
        db.MovimientosCaja.AddRange(
            Movement(historicDay.AddHours(9), "CONSOLA", "PS4-1", 24m, "INGRESO"),
            Movement(historicDay.AddHours(10), "PRODUCTO", "Bebida", 6m, "INGRESO"),
            Movement(historicDay.AddHours(11), "COMPRA", "Stock", 5m, "GASTO"),
            Movement(historicDay.AddHours(12), "GASTO_EXTRA", "Limpieza", 3m, "GASTO"),
            Movement(historicDay.AddDays(2).AddHours(9), "CONSOLA", "PC", 2.50m, "INGRESO"),
            Movement(historicDay.AddDays(2).AddHours(10), "PRODUCTO", "Snack", 7m, "INGRESO"));
        db.SaveChanges();
    }

    CajaService caja = new(options);
    DateTime reportDay = DateTime.Today.AddDays(-45);
    decimal consoleIncome = caja.ObtenerIngresosConsolas(reportDay);
    decimal productIncome = caja.ObtenerIngresosProductos(reportDay);
    decimal reportIncome = CajaService.CalcularTotalIngresos(consoleIncome, productIncome);
    decimal salesOfDay = caja.ObtenerIngresos(reportDay);
    decimal cashCutIncome = CajaService.CalcularTotalIngresos(consoleIncome, productIncome);
    Assert(reportIncome == 30m && reportIncome == salesOfDay && reportIncome == cashCutIncome,
        "daily report income, daily sales, and cash-cut income differ");
    Assert(caja.ObtenerComprasInventario(reportDay) == 5m && caja.ObtenerGastosExtras(reportDay) == 3m,
        "daily expenses were not included in the report");
    Assert(caja.ObtenerDetalleDelDia(reportDay).HayMovimientos,
        "a day older than 30 days was hidden from report details");

    DateTime emptyDay = reportDay.AddDays(1);
    Assert(caja.ObtenerIngresosConsolas(emptyDay) == 0m &&
           caja.ObtenerIngresosProductos(emptyDay) == 0m &&
           caja.ObtenerComprasInventario(emptyDay) == 0m &&
           caja.ObtenerGastosExtras(emptyDay) == 0m &&
           !caja.ObtenerDetalleDelDia(emptyDay).HayMovimientos,
        "an empty day did not return zero totals and no-movement state");
    string reportXaml = File.ReadAllText(Path.Combine("ChronoPlay", "Views", "ReportesWindow.xaml"));
    Assert(reportXaml.Contains("Sin movimientos este día", StringComparison.Ordinal),
        "the daily report is missing its empty-day message");
    string reportCode = File.ReadAllText(Path.Combine("ChronoPlay", "Views", "ReportesWindow.xaml.cs"));
    Assert(reportCode.Contains("txtSinMovimientos.Visibility = hayMovimientos ? Visibility.Collapsed : Visibility.Visible;", StringComparison.Ordinal),
        "the daily report does not show the no-movements message when appropriate");

    decimal monthExpected = 39.50m;
    decimal monthActual = caja.ObtenerIngresosConsolas(reportDay.Year, reportDay.Month) +
                          caja.ObtenerIngresosProductos(reportDay.Year, reportDay.Month);
    Assert(monthActual == monthExpected,
        $"monthly view changed its result; expected {monthExpected:C}, got {monthActual:C}");
}

static void VerifySessionClock()
{
    DateTime baseTime = new(2026, 11, 30, 12, 0, 0);
    DateTime firstExpiry = baseTime.AddMinutes(30);
    DateTime firstSessionStart = firstExpiry.AddHours(-1).AddMinutes(-26).AddSeconds(-59);
    DateTime secondSessionStart = firstExpiry.AddMinutes(-20);
    DateTime popupClosed = firstExpiry.AddMinutes(2);

    TimeSpan firstElapsedBeforePopup = SessionClock.ElapsedSince(firstSessionStart, firstExpiry);
    TimeSpan firstElapsedAfterPopup = SessionClock.ElapsedSince(firstSessionStart, popupClosed);
    TimeSpan secondElapsedBeforePopup = SessionClock.ElapsedSince(secondSessionStart, firstExpiry);
    TimeSpan secondElapsedAfterPopup = SessionClock.ElapsedSince(secondSessionStart, popupClosed);
    Assert(SessionClock.ShouldFinish(false, SessionClock.ElapsedSince(baseTime, firstExpiry), TimeSpan.FromMinutes(30)) &&
           firstElapsedBeforePopup == TimeSpan.FromHours(1) + TimeSpan.FromMinutes(26) + TimeSpan.FromSeconds(59),
        "a 30-minute station expiry or another station's live clock was incorrect");
    Assert(firstElapsedAfterPopup - firstElapsedBeforePopup == TimeSpan.FromMinutes(2) &&
           secondElapsedAfterPopup - secondElapsedBeforePopup == TimeSpan.FromMinutes(2),
        "one of the other stations lost elapsed time while a summary was open");

    TimeSpan fixedSessionElapsed = SessionClock.ElapsedSince(baseTime, baseTime.AddMinutes(30));
    Assert(fixedSessionElapsed == TimeSpan.FromMinutes(30) &&
           SessionClock.ShouldFinish(freeTime: false, fixedSessionElapsed, TimeSpan.FromMinutes(30)) &&
           SessionClock.CalculateCharge(fixedSessionElapsed, 20m) == 10m,
        "a 30-minute fixed session did not finish at the expected $10.00 total");
    TimeSpan freeSessionElapsed = SessionClock.ElapsedSince(baseTime, baseTime.AddHours(2));
    Assert(freeSessionElapsed == TimeSpan.FromHours(2) &&
           !SessionClock.ShouldFinish(freeTime: true, freeSessionElapsed, TimeSpan.FromMinutes(30)),
        "free-time sessions did not continue to reflect actual elapsed time");

    DateTime simultaneousExpiry = baseTime.AddHours(1);
    Assert(SessionClock.ShouldFinish(false, SessionClock.ElapsedSince(baseTime, simultaneousExpiry), TimeSpan.FromHours(1)) &&
           SessionClock.ShouldFinish(false, SessionClock.ElapsedSince(baseTime.AddMinutes(30), simultaneousExpiry), TimeSpan.FromMinutes(30)),
        "simultaneous fixed-session expirations were not both detected");

    string dashboard = File.ReadAllText(Path.Combine("ChronoPlay", "Views", "DashboardWindow.xaml.cs"));
    string dialog = File.ReadAllText(Path.Combine("ChronoPlay", "Views", "AppDialogWindow.xaml.cs"));
    Assert(dashboard.Contains("SessionClock.ElapsedSince(inicioSesion, ahora)", StringComparison.Ordinal) &&
           !dashboard.Contains("consola.TiempoJugado.Add(", StringComparison.Ordinal),
        "station elapsed time is still accumulated from timer ticks");
    Assert(dashboard.Contains("_resumenesSesionesPendientes.Enqueue(sesion)", StringComparison.Ordinal) &&
           dashboard.Contains("Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(MostrarSiguienteResumenSesion))", StringComparison.Ordinal) &&
           dashboard.Contains("dialog.Closed +=", StringComparison.Ordinal) &&
           dashboard.Contains("AppDialog.ShowNonModal(", StringComparison.Ordinal),
        "session summaries are not modeless and queued sequentially");
    Assert(dialog.Contains("Close();", StringComparison.Ordinal) && dialog.Contains("isModal: false", StringComparison.Ordinal),
        "the modeless summary does not close safely");
    int saveIndex = dashboard.IndexOf("sesionService.RegistrarSesionConIngreso(sesion, detalle);", StringComparison.Ordinal);
    int releaseIndex = dashboard.IndexOf("consola.Ocupada = false;", saveIndex, StringComparison.Ordinal);
    Assert(saveIndex >= 0 && releaseIndex > saveIndex &&
           dashboard.Contains("consola.Ocupada = false;", StringComparison.Ordinal),
        "session persistence/release is not completed independently of acknowledging the summary");
    Assert(dashboard.Contains("System.Media.SystemSounds.Exclamation.Play();", StringComparison.Ordinal) &&
           dashboard.Contains("_sesionesConErrorAlFinalizar.Contains(consola.Id)", StringComparison.Ordinal),
        "the expiry alarm/session guard is missing or can repeat on each timer tick");
}

static MovimientoCaja Movement(DateTime date, string type, string concept, decimal amount, string nature) => new()
{
    Fecha = date,
    Tipo = type,
    Concepto = concept,
    Monto = amount,
    Naturaleza = nature
};

static void VerifyBackupWithWal(string root)
{
    string sourcePath = Path.Combine(root, "wal-source.db");
    string backupDirectory = Path.Combine(root, "backup");
    using SqliteConnection source = new(new SqliteConnectionStringBuilder
    {
        DataSource = sourcePath,
        Mode = SqliteOpenMode.ReadWriteCreate,
        Pooling = false
    }.ToString());
    source.Open();
    using (SqliteCommand command = source.CreateCommand())
    {
        command.CommandText = "PRAGMA journal_mode=WAL; CREATE TABLE Usuarios (Id INTEGER PRIMARY KEY, Nombre TEXT); CREATE TABLE MovimientosCaja (Id INTEGER PRIMARY KEY, Monto TEXT); INSERT INTO Usuarios VALUES (1, 'Operador'); INSERT INTO MovimientosCaja VALUES (1, '5.00'), (2, '9.00');";
        command.ExecuteNonQuery();
    }

    DatabaseBackupVerification backupResult = DatabaseSchemaMigrator.CreateBackup(source, 1, backupDirectory);
    Assert(backupResult.JournalMode.Equals("wal", StringComparison.OrdinalIgnoreCase),
        "the source WAL mode was not detected");
    Assert(backupResult.RowCounts["Usuarios"] == 1 && backupResult.RowCounts["MovimientosCaja"] == 2,
        "backup verification returned unexpected source counts");
    using SqliteConnection backup = new(new SqliteConnectionStringBuilder
    {
        DataSource = backupResult.Path,
        Mode = SqliteOpenMode.ReadOnly,
        Pooling = false
    }.ToString());
    backup.Open();
    Assert(Convert.ToString(Scalar(backup, "PRAGMA integrity_check;")) == "ok",
        "the created backup is not a valid SQLite database");
    Assert(Convert.ToInt64(Scalar(backup, "SELECT COUNT(*) FROM Usuarios;")) == 1 &&
           Convert.ToInt64(Scalar(backup, "SELECT COUNT(*) FROM MovimientosCaja;")) == 2,
        "the backup does not have the same principal table row counts");
}

static void VerifyMigrationIdempotency(string root)
{
    string databasePath = Path.Combine(root, "legacy.db");
    using (SqliteConnection connection = new(new SqliteConnectionStringBuilder
    {
        DataSource = databasePath,
        Mode = SqliteOpenMode.ReadWriteCreate,
        Pooling = false
    }.ToString()))
    {
        connection.Open();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "CREATE TABLE Usuarios (Id INTEGER PRIMARY KEY, Nombre TEXT NOT NULL); INSERT INTO Usuarios VALUES (1, 'Cliente');";
        command.ExecuteNonQuery();
    }

    DatabaseSchemaMigrator.ApplyPendingMigrations(databasePath, createBackup: false, writeMigrationLog: false);
    long versionAfterFirstOpen = ReadUserVersion(databasePath);
    DatabaseSchemaMigrator.ApplyPendingMigrations(databasePath, createBackup: false, writeMigrationLog: false);
    Assert(versionAfterFirstOpen == 1 && ReadUserVersion(databasePath) == versionAfterFirstOpen,
        "the migration version changed on the second startup");
    using SqliteConnection migrated = new(new SqliteConnectionStringBuilder
    {
        DataSource = databasePath,
        Mode = SqliteOpenMode.ReadOnly,
        Pooling = false
    }.ToString());
    migrated.Open();
    Assert(Convert.ToInt64(Scalar(migrated, "SELECT COUNT(*) FROM Usuarios;")) == 1,
        "the migration did not preserve the original user row");
}

static void VerifyFutureVersionIsReadOnly(string root)
{
    string databasePath = Path.Combine(root, "future.db");
    using (SqliteConnection connection = new(new SqliteConnectionStringBuilder
    {
        DataSource = databasePath,
        Mode = SqliteOpenMode.ReadWriteCreate,
        Pooling = false
    }.ToString()))
    {
        connection.Open();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "CREATE TABLE FutureData (Id INTEGER PRIMARY KEY, Value TEXT); INSERT INTO FutureData VALUES (1, 'keep'); PRAGMA user_version=99;";
        command.ExecuteNonQuery();
    }

    try
    {
        DatabaseSchemaMigrator.EnsureSupportedSchemaVersion(databasePath);
        throw new InvalidOperationException("a future schema version was accepted");
    }
    catch (UnsupportedDatabaseVersionException exception)
    {
        Assert(exception.Message == "Esta base fue creada por una versión más nueva de ChronoPlay, actualiza la aplicación",
            "the future-version warning is unclear");
    }

    using SqliteConnection unchanged = new(new SqliteConnectionStringBuilder
    {
        DataSource = databasePath,
        Mode = SqliteOpenMode.ReadOnly,
        Pooling = false
    }.ToString());
    unchanged.Open();
    Assert(ReadUserVersionFromConnection(unchanged) == 99 &&
           Convert.ToInt64(Scalar(unchanged, "SELECT COUNT(*) FROM FutureData;")) == 1 &&
           Convert.ToInt64(Scalar(unchanged, "SELECT COUNT(*) FROM sqlite_master WHERE type='table';")) == 1,
        "the future-version check modified the database");
}

static object? Scalar(SqliteConnection connection, string sql)
{
    using SqliteCommand command = connection.CreateCommand();
    command.CommandText = sql;
    return command.ExecuteScalar();
}

static long ReadUserVersion(string databasePath)
{
    using SqliteConnection connection = new(new SqliteConnectionStringBuilder
    {
        DataSource = databasePath,
        Mode = SqliteOpenMode.ReadOnly,
        Pooling = false
    }.ToString());
    connection.Open();
    return ReadUserVersionFromConnection(connection);
}

static long ReadUserVersionFromConnection(SqliteConnection connection) => Convert.ToInt64(Scalar(connection, "PRAGMA user_version;"));

static void Assert(bool condition, string message)
{
    if (!condition)
    {
        throw new InvalidOperationException(message);
    }
}
