using System.Data;
using ChronoPlay.Data;
using ChronoPlay.Models;
using Microsoft.EntityFrameworkCore;

namespace ChronoPlay.Services;

public class ProductoService
{
    private readonly DbContextOptions<ChronoPlayDbContext>? _options;

    public ProductoService()
    {
    }

    internal ProductoService(DbContextOptions<ChronoPlayDbContext> options)
    {
        _options = options;
    }

    private ChronoPlayDbContext CrearContexto() =>
        _options is null ? new ChronoPlayDbContext() : new ChronoPlayDbContext(_options);

    public List<Producto> ObtenerTodos()
    {
        using ChronoPlayDbContext db = CrearContexto();

        return db.Productos
                 .OrderBy(p => p.Nombre)
                 .ToList();
    }

    public void Agregar(Producto producto)
    {
        if (producto.Stock < 0 || producto.Costo < 0)
        {
            throw new InvalidOperationException("El stock y el costo inicial no pueden ser negativos.");
        }

        using ChronoPlayDbContext db = CrearContexto();
        using var transaction = db.Database.BeginTransaction(IsolationLevel.Serializable);
        DateTime? fechaCompraInicial = null;
        producto.Id = 0;
        db.Productos.Add(producto);
        db.SaveChanges();

        if (producto.Stock > 0)
        {
            DateTime fecha = DateTime.Now;
            fechaCompraInicial = fecha;
            decimal total;
            try
            {
                total = Math.Round(producto.Costo * producto.Stock, 2);
            }
            catch (OverflowException exception)
            {
                throw new InvalidOperationException("El costo total de la compra inicial excede el importe permitido.", exception);
            }
            CompraProveedor compra = new()
            {
                Fecha = fecha, Proveedor = producto.Proveedor, Producto = producto.Nombre,
                Cantidad = producto.Stock, CostoUnitario = producto.Costo, Total = total,
                ProductoId = producto.Id
            };
            db.Compras.Add(compra);
            db.SaveChanges();
            db.MovimientosCaja.Add(new MovimientoCaja
            {
                Fecha = fecha, Tipo = "COMPRA", Concepto = $"{producto.Nombre} - {producto.Proveedor}",
                Monto = total, Naturaleza = "GASTO", CompraId = compra.Id
            });
            db.SaveChanges();
        }

        transaction.Commit();
        if (fechaCompraInicial is DateTime fechaRegistrada) HistorialChangeNotifier.Notify(fechaRegistrada);
    }

    public void RegistrarCompra(int productoId, int cantidad, decimal costoTotal)
    {
        if (cantidad <= 0)
        {
            throw new InvalidOperationException("La cantidad debe ser un entero mayor que cero.");
        }

        if (costoTotal < 0)
        {
            throw new InvalidOperationException("El costo total no puede ser negativo.");
        }

        using ChronoPlayDbContext db = CrearContexto();
        using var transaction = db.Database.BeginTransaction(IsolationLevel.Serializable);
        Producto? producto = db.Productos.FirstOrDefault(item => item.Id == productoId);
        if (producto is null)
        {
            throw new InvalidOperationException("El producto seleccionado ya no existe.");
        }

        if (producto.Stock > int.MaxValue - cantidad)
        {
            throw new InvalidOperationException("La cantidad de reposición excede el stock máximo permitido.");
        }

        producto.Stock += cantidad;
        DateTime fecha = DateTime.Now;
        CompraProveedor compra = new()
        {
            Fecha = fecha, Proveedor = producto.Proveedor, Producto = producto.Nombre,
            Cantidad = cantidad, CostoUnitario = costoTotal / cantidad,
            Total = costoTotal, ProductoId = producto.Id
        };
        db.Compras.Add(compra);
        db.SaveChanges();
        db.MovimientosCaja.Add(new MovimientoCaja
        {
            Fecha = fecha, Tipo = "COMPRA", Concepto = $"{producto.Nombre} - {producto.Proveedor}",
            Monto = costoTotal, Naturaleza = "GASTO", CompraId = compra.Id
        });
        db.SaveChanges();
        transaction.Commit();
        HistorialChangeNotifier.Notify(fecha);
    }

    public void Actualizar(Producto producto)
    {
        using ChronoPlayDbContext db = CrearContexto();

        db.Productos.Update(producto);

        db.SaveChanges();
    }

    public Dictionary<int, int> DescontarStock(
        IReadOnlyCollection<VentaProducto> venta)
    {
        var cantidades = venta
            .GroupBy(item => item.Producto.Id)
            .Select(grupo => new
            {
                ProductoId = grupo.Key,
                Cantidad = grupo.Sum(item => item.Cantidad)
            })
            .ToList();

        if (cantidades.Any(item => item.Cantidad <= 0))
        {
            throw new InvalidOperationException(
                "La cantidad a descontar debe ser mayor que cero.");
        }

        using ChronoPlayDbContext db = CrearContexto();
        using var transaction = db.Database.BeginTransaction();

        foreach (var item in cantidades)
        {
            int filasActualizadas = db.Productos
                .Where(producto => producto.Id == item.ProductoId &&
                                   producto.Stock >= item.Cantidad)
                .ExecuteUpdate(operacion => operacion.SetProperty(
                    producto => producto.Stock,
                    producto => producto.Stock - item.Cantidad));

            if (filasActualizadas == 0)
            {
                Producto? producto = db.Productos
                    .AsNoTracking()
                    .FirstOrDefault(p => p.Id == item.ProductoId);

                string mensaje = producto == null
                    ? "Uno de los productos ya no existe."
                    : $"Stock insuficiente para {producto.Nombre}. " +
                      $"Disponible: {producto.Stock}.";

                throw new InvalidOperationException(mensaje);
            }
        }

        int[] ids = cantidades.Select(item => item.ProductoId).ToArray();
        Dictionary<int, int> stockActualizado = db.Productos
            .AsNoTracking()
            .Where(producto => ids.Contains(producto.Id))
            .ToDictionary(producto => producto.Id, producto => producto.Stock);

        transaction.Commit();
        return stockActualizado;
    }

    public int DescontarStock(int productoId, int cantidad)
    {
        if (cantidad <= 0)
        {
            throw new InvalidOperationException(
                "La cantidad a descontar debe ser mayor que cero.");
        }

        using ChronoPlayDbContext db = CrearContexto();

        int filasActualizadas = db.Productos
            .Where(producto => producto.Id == productoId &&
                               producto.Stock >= cantidad)
            .ExecuteUpdate(operacion => operacion.SetProperty(
                producto => producto.Stock,
                producto => producto.Stock - cantidad));

        if (filasActualizadas == 0)
        {
            Producto? producto = db.Productos
                .AsNoTracking()
                .FirstOrDefault(p => p.Id == productoId);

            string mensaje = producto == null
                ? "El producto seleccionado ya no existe."
                : $"Stock insuficiente para {producto.Nombre}. " +
                  $"Disponible: {producto.Stock}.";

            throw new InvalidOperationException(mensaje);
        }

        return db.Productos
            .AsNoTracking()
            .Where(producto => producto.Id == productoId)
            .Select(producto => producto.Stock)
            .Single();
    }

    public void Eliminar(int id)
    {
        using ChronoPlayDbContext db = CrearContexto();
        using var transaction = db.Database.BeginTransaction(IsolationLevel.Serializable);
        Producto? producto = db.Productos.FirstOrDefault(item => item.Id == id);
        if (producto is null)
        {
            return;
        }

        foreach (Venta venta in db.Ventas.Where(item => item.ProductoId == id).ToList())
        {
            venta.ProductoId = null;
        }

        foreach (CompraProveedor compra in db.Compras.Where(item => item.ProductoId == id).ToList())
        {
            compra.ProductoId = null;
        }

        db.Productos.Remove(producto);
        db.SaveChanges();
        transaction.Commit();
    }

    public Producto? ObtenerPorId(int id)
    {
        using ChronoPlayDbContext db = CrearContexto();

        return db.Productos
                 .FirstOrDefault(
                     p => p.Id == id);
    }
}