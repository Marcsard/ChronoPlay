using ChronoPlay.Data;
using ChronoPlay.Models;
using Microsoft.EntityFrameworkCore;

namespace ChronoPlay.Services;

public sealed class InventoryAdjustmentConfirmationRequiredException : InvalidOperationException
{
    public InventoryAdjustmentConfirmationRequiredException()
        : base("Se actualizará la caja, pero el inventario NO se ajustará; revísalo manualmente.")
    {
    }
}

public sealed class RegistroService
{
    private readonly DbContextOptions<ChronoPlayDbContext>? _options;

    public RegistroService()
    {
    }

    internal RegistroService(DbContextOptions<ChronoPlayDbContext> options)
    {
        _options = options;
    }

    public void Eliminar(HistorialRegistro registro, bool confirmarSinAjusteInventario)
    {
        using ChronoPlayDbContext db = _options is null
            ? new ChronoPlayDbContext()
            : new ChronoPlayDbContext(_options);
        using var transaction = db.Database.BeginTransaction(System.Data.IsolationLevel.Serializable);

        switch (registro.Origen)
        {
            case HistorialRegistro.OrigenSesion:
                EliminarSesion(db, registro);
                break;
            case HistorialRegistro.OrigenVenta:
                EliminarVenta(db, registro, confirmarSinAjusteInventario);
                break;
            case HistorialRegistro.OrigenCompra:
                EliminarCompra(db, registro, confirmarSinAjusteInventario);
                break;
            case HistorialRegistro.OrigenMovimiento:
                EliminarMovimiento(db, registro, confirmarSinAjusteInventario);
                break;
            default:
                throw new InvalidOperationException("El tipo de registro seleccionado no se reconoce.");
        }

        db.SaveChanges();
        transaction.Commit();
        HistorialChangeNotifier.Notify(registro.FechaOrden);
    }

    private static void EliminarSesion(ChronoPlayDbContext db, HistorialRegistro registro)
    {
        Sesion? sesion = db.Sesiones.FirstOrDefault(item => item.Id == registro.SesionId);
        if (sesion is null)
        {
            throw new InvalidOperationException("La sesión seleccionada ya no existe.");
        }

        bool activa = db.Consolas.Any(consola => consola.Ocupada &&
            consola.Nombre == sesion.Consola && consola.HoraInicio == sesion.Inicio);
        if (activa)
        {
            throw new InvalidOperationException("No se puede eliminar una sesión de consola que sigue en curso.");
        }

        EliminarMovimientoAsociado(db, registro, sesionId: sesion.Id);
        db.Sesiones.Remove(sesion);
    }

    private static void EliminarVenta(
        ChronoPlayDbContext db,
        HistorialRegistro registro,
        bool confirmarSinAjusteInventario)
    {
        Venta? venta = db.Ventas.FirstOrDefault(item => item.Id == registro.VentaId);
        if (venta is null)
        {
            throw new InvalidOperationException("La venta seleccionada ya no existe.");
        }

        Producto? producto = venta.ProductoId is int productoId
            ? db.Productos.FirstOrDefault(item => item.Id == productoId)
            : null;
        bool puedeAjustar = producto is not null && venta.Cantidad is > 0;
        if (!puedeAjustar && !confirmarSinAjusteInventario)
        {
            throw new InventoryAdjustmentConfirmationRequiredException();
        }

        if (puedeAjustar)
        {
            producto!.Stock = checked(producto.Stock + venta.Cantidad!.Value);
        }

        EliminarMovimientoAsociado(db, registro, ventaId: venta.Id);
        db.Ventas.Remove(venta);
    }

    private static void EliminarCompra(
        ChronoPlayDbContext db,
        HistorialRegistro registro,
        bool confirmarSinAjusteInventario)
    {
        CompraProveedor? compra = db.Compras.FirstOrDefault(item => item.Id == registro.CompraId);
        if (compra is null)
        {
            throw new InvalidOperationException("La compra seleccionada ya no existe.");
        }

        Producto? producto = compra.ProductoId is int productoId
            ? db.Productos.FirstOrDefault(item => item.Id == productoId)
            : null;
        bool puedeAjustar = producto is not null && compra.Cantidad > 0;
        if (!puedeAjustar && !confirmarSinAjusteInventario)
        {
            throw new InventoryAdjustmentConfirmationRequiredException();
        }

        if (puedeAjustar)
        {
            int stockResultante = producto!.Stock - compra.Cantidad;
            if (stockResultante < 0)
            {
                throw new InvalidOperationException(
                    $"No se puede eliminar la compra: el stock actual es {producto.Stock} y descontar {compra.Cantidad} unidades lo dejaría en {stockResultante}. Ajusta o revisa el inventario antes de continuar.");
            }

            producto.Stock = stockResultante;
        }

        EliminarMovimientoAsociado(db, registro, compraId: compra.Id);
        db.Compras.Remove(compra);
    }

    private static void EliminarMovimiento(
        ChronoPlayDbContext db,
        HistorialRegistro registro,
        bool confirmarSinAjusteInventario)
    {
        MovimientoCaja? movimiento = db.MovimientosCaja
            .FirstOrDefault(item => item.Id == registro.MovimientoCajaId);
        if (movimiento is null)
        {
            throw new InvalidOperationException("El movimiento seleccionado ya no existe.");
        }

        bool requiereAjusteManual = movimiento.Tipo is "PRODUCTO" or "COMPRA";
        if (requiereAjusteManual && !confirmarSinAjusteInventario)
        {
            throw new InventoryAdjustmentConfirmationRequiredException();
        }

        db.MovimientosCaja.Remove(movimiento);
    }

    private static void EliminarMovimientoAsociado(
        ChronoPlayDbContext db,
        HistorialRegistro registro,
        int? sesionId = null,
        int? ventaId = null,
        int? compraId = null)
    {
        IQueryable<MovimientoCaja> query = db.MovimientosCaja;
        if (registro.MovimientoCajaId is int movementId)
        {
            query = query.Where(item => item.Id == movementId);
        }
        else if (sesionId is int sessionKey)
        {
            query = query.Where(item => item.SesionId == sessionKey);
        }
        else if (ventaId is int saleKey)
        {
            query = query.Where(item => item.VentaId == saleKey);
        }
        else if (compraId is int purchaseKey)
        {
            query = query.Where(item => item.CompraId == purchaseKey);
        }
        else
        {
            return;
        }

        foreach (MovimientoCaja movimiento in query.ToList())
        {
            db.MovimientosCaja.Remove(movimiento);
        }
    }
}
