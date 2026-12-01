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
    VerifyVersion11MigrationAndInventory(root);
    VerifyFutureVersionIsReadOnly(root);
    VerifySessionClock();
    Console.WriteLine("PASS: PBKDF2 conversion, report totals, WAL backup, schema migration/second open, inventory purchase/sale reversals, history preservation, future-version guard, and session clock/dialog behavior.");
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
    Assert(versionAfterFirstOpen == 2 && ReadUserVersion(databasePath) == versionAfterFirstOpen,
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

static void VerifyVersion11MigrationAndInventory(string root)
{
    string databasePath = Path.Combine(root, "version-1.1.db");
    string backupDirectory = Path.Combine(root, "version-1.1-backups");
    DbContextOptions<ChronoPlayDbContext> options = new DbContextOptionsBuilder<ChronoPlayDbContext>()
        .UseSqlite($"Data Source={databasePath};Foreign Keys=True;Pooling=False")
        .Options;
    string legacyPassword = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
    int legacySaleId;
    int legacyPurchaseId;

    using (ChronoPlayDbContext db = new(options))
    {
        db.Database.EnsureCreated();
        db.Usuarios.Add(new Usuario
        {
            Nombre = "Version 1.1 account", UsuarioLogin = "legacy-verification",
            Password = legacyPassword, Rol = "Administrador", Activo = true, FechaCreacion = DateTime.Today
        });
        db.Productos.Add(new Producto
        {
            Nombre = "Legacy product", Categoria = "Test", Costo = 2m, PrecioVenta = 5m,
            Stock = 8, StockMinimo = 1, Proveedor = "Legacy supplier"
        });
        db.SaveChanges();
        int productId = db.Productos.Single().Id;
        Venta legacySale = new()
        {
            Fecha = DateTime.Today.AddHours(9), Tipo = "PRODUCTO", Concepto = "Legacy sale", Total = 10m,
            Usuario = "legacy-verification"
        };
        CompraProveedor legacyPurchase = new()
        {
            Fecha = DateTime.Today.AddHours(8), Proveedor = "Legacy supplier", Producto = "Legacy product",
            Cantidad = 2, CostoUnitario = 2m, Total = 4m
        };
        db.Ventas.Add(legacySale);
        db.Compras.Add(legacyPurchase);
        db.MovimientosCaja.AddRange(
            Movement(legacySale.Fecha, "PRODUCTO", legacySale.Concepto, legacySale.Total, "INGRESO"),
            Movement(legacyPurchase.Fecha, "COMPRA", "Legacy product - Legacy supplier", legacyPurchase.Total, "GASTO"),
            Movement(DateTime.Today.AddHours(10), "CONSOLA", "Orphan console charge", 5m, "INGRESO"));
        db.SaveChanges();
        legacySaleId = legacySale.Id;
        legacyPurchaseId = legacyPurchase.Id;
        Assert(productId > 0, "the 1.1 fixture did not create its product");
    }

    using (SqliteConnection connection = new($"Data Source={databasePath};Pooling=False"))
    {
        connection.Open();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "ALTER TABLE Ventas DROP COLUMN ProductoId; ALTER TABLE Ventas DROP COLUMN Cantidad; ALTER TABLE Compras DROP COLUMN ProductoId; ALTER TABLE MovimientosCaja DROP COLUMN SesionId; ALTER TABLE MovimientosCaja DROP COLUMN VentaId; ALTER TABLE MovimientosCaja DROP COLUMN CompraId; PRAGMA user_version=1;";
        command.ExecuteNonQuery();
    }

    DatabaseSchemaMigrator.ApplyPendingMigrations(databasePath, createBackup: true, writeMigrationLog: false, backupDirectory);
    string backupPath = Directory.GetFiles(backupDirectory, "*.bak").Single();
    Assert(File.Exists(backupPath), "opening a 1.1 database did not create its verified backup");
    Assert(ReadUserVersion(databasePath) == 2, "the 1.1 database did not migrate to schema version 2");
    using (SqliteConnection backup = new($"Data Source={backupPath};Mode=ReadOnly;Pooling=False"))
    {
        backup.Open();
        Assert(Convert.ToString(Scalar(backup, "PRAGMA integrity_check;")) == "ok" &&
               Convert.ToInt64(Scalar(backup, "SELECT COUNT(*) FROM Ventas;")) == 1 &&
               Convert.ToInt64(Scalar(backup, "SELECT COUNT(*) FROM Compras;")) == 1,
            "the 1.1 pre-migration backup failed integrity or data-count verification");
    }

    using (ChronoPlayDbContext db = new(options))
    {
        Assert(PasswordService.MigrateLegacyPasswords(db) == 1, "the legacy 1.1 password was not converted");
        string hashed = db.Usuarios.Single().Password;
        Assert(hashed != legacyPassword && PasswordService.Verify(legacyPassword, hashed),
            "the converted 1.1 password is not a valid PBKDF2 hash");
        Assert(db.Ventas.Single().Id == legacySaleId && db.Compras.Single().Id == legacyPurchaseId &&
               db.Productos.Single().Stock == 8,
            "the 1.1 migration did not preserve existing account, sale, purchase, or stock data");
    }

    DatabaseSchemaMigrator.ApplyPendingMigrations(databasePath, createBackup: true, writeMigrationLog: false, backupDirectory);
    Assert(ReadUserVersion(databasePath) == 2, "opening the migrated database a second time changed its schema");

    ProductoService products = new(options);
    Producto legacyProduct = products.ObtenerTodos().Single();
    VentaService sales = new(options);
    HistorialService history = new(options);
    RegistroService records = new(options);
    CajaService cash = new(options);

    HistorialRegistro legacySaleRow = history.ObtenerPorDia(DateTime.Today)
        .Single(row => row.VentaId == legacySaleId);
    Assert(legacySaleRow.RequiereAjusteManualInventario && legacySaleRow.MovimientoCajaId is not null,
        "a legacy sale without inventory references was not surfaced for manual adjustment");
    try
    {
        records.Eliminar(legacySaleRow, confirmarSinAjusteInventario: false);
        throw new InvalidOperationException("a legacy sale deletion skipped its explicit inventory warning");
    }
    catch (InventoryAdjustmentConfirmationRequiredException)
    {
    }
    records.Eliminar(legacySaleRow, confirmarSinAjusteInventario: true);
    Assert(products.ObtenerPorId(legacyProduct.Id)?.Stock == 8,
        "deleting a legacy sale changed inventory despite missing quantity/product data");

    HistorialRegistro legacyPurchaseRow = history.ObtenerPorDia(DateTime.Today)
        .Single(row => row.CompraId == legacyPurchaseId);
    records.Eliminar(legacyPurchaseRow, confirmarSinAjusteInventario: true);
    Assert(products.ObtenerPorId(legacyProduct.Id)?.Stock == 8,
        "deleting a legacy purchase changed inventory despite missing product reference");

    HistorialRegistro orphanConsole = history.ObtenerPorDia(DateTime.Today)
        .Single(row => row.Origen == HistorialRegistro.OrigenMovimiento && row.Detalle == "Orphan console charge");
    records.Eliminar(orphanConsole, confirmarSinAjusteInventario: false);
    Assert(!history.ObtenerPorDia(DateTime.Today).Any(row => row.Detalle == "Orphan console charge"),
        "an orphan console movement could not be displayed and deleted");

    DateTime activeStart = DateTime.Today.AddHours(11);
    AddActiveSession(options, activeStart);
    HistorialRegistro activeSession = history.ObtenerPorDia(DateTime.Today)
        .Single(row => row.Origen == HistorialRegistro.OrigenSesion && row.Detalle == "Active console");
    try
    {
        records.Eliminar(activeSession, confirmarSinAjusteInventario: false);
        throw new InvalidOperationException("an in-progress console session was deleted");
    }
    catch (InvalidOperationException exception) when (exception.Message.Contains("sigue en curso", StringComparison.OrdinalIgnoreCase))
    {
    }
    using (ChronoPlayDbContext db = new(options))
    {
        Assert(db.Sesiones.Any(item => item.Id == activeSession.SesionId) &&
               db.MovimientosCaja.Any(item => item.SesionId == activeSession.SesionId),
            "blocking active-session deletion removed its session or cash movement");
    }

    products.RegistrarCompra(legacyProduct.Id, 4, 6.75m);
    Assert(products.ObtenerPorId(legacyProduct.Id)?.Stock == 12 &&
           cash.ObtenerComprasInventario(DateTime.Today) == 6.75m,
        "replenishment did not atomically add stock and cash expense");
    using (ChronoPlayDbContext db = new(options))
    {
        CompraProveedor purchase = db.Compras.Single(item => item.ProductoId == legacyProduct.Id && item.Cantidad == 4);
        Assert(db.MovimientosCaja.Any(item => item.CompraId == purchase.Id && item.Monto == purchase.Total),
            "replenishment did not link its purchase row to the cash movement");
    }
    Venta sale = sales.RegistrarVenta(legacyProduct.Id, 3);
    Assert(sale.ProductoId == legacyProduct.Id && sale.Cantidad == 3 &&
           products.ObtenerPorId(legacyProduct.Id)?.Stock == 9 &&
           cash.ObtenerIngresosProductos(DateTime.Today) == sale.Total,
        "multi-unit sale did not persist its product reference, quantity, stock, and cash income");
    List<HistorialRegistro> dailyHistory = history.ObtenerPorDia(DateTime.Today);
    Assert(dailyHistory.Where(item => item.Importe > 0).Sum(item => item.Importe) == sale.Total + 5m &&
           -dailyHistory.Where(item => item.Importe < 0).Sum(item => item.Importe) == 6.75m &&
           dailyHistory.Sum(item => item.Importe) == sale.Total + 5m - 6.75m,
        "the selected-day history totals did not include source-linked income, expense, and net values exactly once");
    using (ChronoPlayDbContext db = new(options))
    {
        MovimientoCaja movement = db.MovimientosCaja.Single(item => item.VentaId == sale.Id);
        Assert(movement.Monto == sale.Total && movement.Naturaleza == "INGRESO",
            "the sale cash movement was not linked to its source row");
    }

    HistorialRegistro saleRow = history.ObtenerPorDia(DateTime.Today).Single(row => row.VentaId == sale.Id);
    records.Eliminar(saleRow, confirmarSinAjusteInventario: false);
    Assert(products.ObtenerPorId(legacyProduct.Id)?.Stock == 12 &&
           cash.ObtenerIngresosProductos(DateTime.Today) == 0m,
        "deleting a linked sale did not restore its units and remove the cash income");
    HistorialRegistro purchaseRow = history.ObtenerPorDia(DateTime.Today)
        .Single(row => row.CompraId is int id && id != legacyPurchaseId && row.Detalle.Contains("Legacy product", StringComparison.Ordinal));
    records.Eliminar(purchaseRow, confirmarSinAjusteInventario: false);
    Assert(products.ObtenerPorId(legacyProduct.Id)?.Stock == 8 &&
           cash.ObtenerComprasInventario(DateTime.Today) == 0m,
        "deleting a linked replenishment did not deduct its units and remove the expense");

    Producto initialProduct = new()
    {
        Nombre = "Initial stock product", Categoria = "Test", Costo = 2.50m,
        PrecioVenta = 6m, Stock = 2, StockMinimo = 0, Proveedor = "Test supplier"
    };
    products.Agregar(initialProduct);
    using (ChronoPlayDbContext db = new(options))
    {
        CompraProveedor initialPurchase = db.Compras.Single(item => item.ProductoId == initialProduct.Id);
        MovimientoCaja movement = db.MovimientosCaja.Single(item => item.CompraId == initialPurchase.Id);
        Assert(initialPurchase.Cantidad == 2 && initialPurchase.Total == 5m && movement.Monto == 5m &&
               cash.ObtenerComprasInventario(DateTime.Today) == 5m,
            "initial stock was not recorded once as purchase and cash expense");
    }
    HistorialRegistro initialPurchaseRow = history.ObtenerPorDia(DateTime.Today)
        .Single(row => row.CompraId is int id && row.CompraId == FindPurchaseId(options, initialProduct.Id));
    records.Eliminar(initialPurchaseRow, confirmarSinAjusteInventario: false);
    Assert(products.ObtenerPorId(initialProduct.Id)?.Stock == 0 &&
           cash.ObtenerComprasInventario(DateTime.Today) == 0m,
        "deleting the initial purchase did not reverse its stock and expense");

    products.RegistrarCompra(legacyProduct.Id, 4, 8m);
    using (ChronoPlayDbContext db = new(options))
    {
        Producto item = db.Productos.Single(product => product.Id == legacyProduct.Id);
        item.Stock = 1;
        db.SaveChanges();
    }
    HistorialRegistro blockingPurchase = history.ObtenerPorDia(DateTime.Today)
        .Single(row => row.CompraId is int id && row.Detalle.Contains("Legacy product", StringComparison.Ordinal));
    try
    {
        records.Eliminar(blockingPurchase, confirmarSinAjusteInventario: false);
        throw new InvalidOperationException("purchase deletion was allowed to make inventory negative");
    }
    catch (InvalidOperationException exception) when (exception.Message.Contains("stock actual", StringComparison.OrdinalIgnoreCase))
    {
    }
    Assert(products.ObtenerPorId(legacyProduct.Id)?.Stock == 1,
        "a blocked purchase deletion changed the stock");

    Producto archived = new()
    {
        Nombre = "Archived product", Categoria = "Test", Costo = 1m,
        PrecioVenta = 3m, Stock = 0, StockMinimo = 0, Proveedor = "Archive supplier"
    };
    products.Agregar(archived);
    products.RegistrarCompra(archived.Id, 2, 2m);
    sales.RegistrarVenta(archived.Id, 1);
    products.Eliminar(archived.Id);
    using (ChronoPlayDbContext db = new(options))
    {
        Assert(!db.Productos.Any(item => item.Id == archived.Id) &&
               db.Ventas.Any(item => item.ProductoId == null && item.Concepto == archived.Nombre) &&
               db.Compras.Any(item => item.ProductoId == null && item.Producto == archived.Nombre) &&
               db.MovimientosCaja.Any(item => item.Concepto.StartsWith(archived.Nombre)),
            "deleting a product removed or changed historical sales, purchases, or cash movements");
    }
}

static void AddActiveSession(DbContextOptions<ChronoPlayDbContext> options, DateTime start)
{
    using ChronoPlayDbContext db = new(options);
    db.Consolas.Add(new Consola
    {
        Nombre = "Active console", Tipo = "PS5", PrecioHora = 10m, Activa = true,
        Ocupada = true, HoraInicio = start
    });
    Sesion session = new()
    {
        Consola = "Active console", Inicio = start, Fin = start.AddMinutes(30),
        TiempoJugado = TimeSpan.FromMinutes(30), Total = 5m
    };
    db.Sesiones.Add(session);
    db.SaveChanges();
    db.MovimientosCaja.Add(new MovimientoCaja
    {
        Fecha = session.Fin, Tipo = "CONSOLA", Concepto = session.Consola, Monto = session.Total,
        Naturaleza = "INGRESO", SesionId = session.Id
    });
    db.SaveChanges();
}

static int FindPurchaseId(DbContextOptions<ChronoPlayDbContext> options, int productId)
{
    using ChronoPlayDbContext db = new(options);
    return db.Compras.Single(item => item.ProductoId == productId).Id;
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
