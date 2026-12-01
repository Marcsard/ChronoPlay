using ChronoPlay.Data;
using ChronoPlay.Models;
using Microsoft.EntityFrameworkCore;

namespace ChronoPlay.Services;

public class VentaService
{
    private readonly DbContextOptions<ChronoPlayDbContext>? _options;

    public VentaService()
    {
    }

    internal VentaService(DbContextOptions<ChronoPlayDbContext> options)
    {
        _options = options;
    }

    private ChronoPlayDbContext CrearContexto() =>
        _options is null ? new ChronoPlayDbContext() : new ChronoPlayDbContext(_options);

    public Venta RegistrarVenta(
        int productoId,
        int cantidad)
    {
        if (cantidad <= 0)
        {
            throw new InvalidOperationException(
                "La cantidad a vender debe ser mayor que cero.");
        }

        using ChronoPlayDbContext db = CrearContexto();
        using var transaction = db.Database.BeginTransaction(System.Data.IsolationLevel.Serializable);

        Producto? producto = db.Productos
            .FirstOrDefault(item => item.Id == productoId);

        if (producto == null)
        {
            throw new InvalidOperationException(
                "El producto seleccionado ya no existe.");
        }

        if (producto.PrecioVenta < 0)
        {
            throw new InvalidOperationException(
                "El precio de venta del producto no puede ser negativo.");
        }

        if (producto.Stock < cantidad)
        {
            throw new InvalidOperationException(
                $"Stock insuficiente para {producto.Nombre}. Disponible: {producto.Stock}.");
        }

        decimal total;
        try
        {
            total = Math.Round(producto.PrecioVenta * cantidad, 2);
        }
        catch (OverflowException exception)
        {
            throw new InvalidOperationException("El total de la venta excede el importe permitido.", exception);
        }

        producto.Stock -= cantidad;
        db.SaveChanges();

        DateTime fecha = DateTime.Now;
        Venta venta = new()
        {
            Fecha = fecha,
            Tipo = "PRODUCTO",
            Concepto = producto.Nombre,
            Total = total,
            ProductoId = producto.Id,
            Cantidad = cantidad
        };

        db.Ventas.Add(venta);
        db.SaveChanges();
        db.MovimientosCaja.Add(new MovimientoCaja
        {
            Fecha = fecha,
            Tipo = venta.Tipo,
            Concepto = venta.Concepto,
            Monto = venta.Total,
            Naturaleza = "INGRESO",
            VentaId = venta.Id
        });

        db.SaveChanges();
        transaction.Commit();
        HistorialChangeNotifier.Notify(fecha);

        return venta;
    }

    public List<Venta> ObtenerVentas()
    {
        using ChronoPlayDbContext db = CrearContexto();

        return db.Ventas
                 .OrderByDescending(v => v.Fecha)
                 .ToList();
    }
}