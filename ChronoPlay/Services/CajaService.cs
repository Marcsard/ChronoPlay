using ChronoPlay.Data;
using ChronoPlay.Models;
using Microsoft.EntityFrameworkCore;

namespace ChronoPlay.Services;


public class CajaService
{
    private readonly DbContextOptions<ChronoPlayDbContext>? _contextOptions;

    public CajaService()
    {
    }

    internal CajaService(DbContextOptions<ChronoPlayDbContext> contextOptions)
    {
        _contextOptions = contextOptions;
    }

    private ChronoPlayDbContext CrearContexto() =>
        _contextOptions is null ? new ChronoPlayDbContext() : new ChronoPlayDbContext(_contextOptions);

    public static decimal CalcularTotalIngresos(decimal ingresosConsolas, decimal ingresosProductos) =>
        ingresosConsolas + ingresosProductos;

    public void RegistrarIngreso(
        string tipo,
        string concepto,
        decimal monto)
    {
        using ChronoPlayDbContext db = new();

        db.MovimientosCaja.Add(
            new MovimientoCaja
            {
                Fecha = DateTime.Now,
                Tipo = tipo,
                Concepto = concepto,
                Monto = monto,
                Naturaleza = "INGRESO"
            });

        db.SaveChanges();
    }

    public void RegistrarGasto(
        string tipo,
        string concepto,
        decimal monto)
    {
        using ChronoPlayDbContext db = new();

        db.MovimientosCaja.Add(
            new MovimientoCaja
            {
                Fecha = DateTime.Now,
                Tipo = tipo,
                Concepto = concepto,
                Monto = monto,
                Naturaleza = "GASTO"
            });

        db.SaveChanges();
    }

    public decimal ObtenerIngresos()
    {
        using ChronoPlayDbContext db = new();

        return db.MovimientosCaja
                 .Where(x => x.Naturaleza == "INGRESO")
                 .Sum(x => x.Monto);
    }

    public decimal ObtenerIngresos(DateTime fecha)
    {
        using ChronoPlayDbContext db = CrearContexto();

        return ObtenerMovimientosDelDia(db, fecha)
            .Where(movimiento => movimiento.Naturaleza == "INGRESO")
            .Sum(movimiento => movimiento.Monto);
    }

    public decimal ObtenerGastos()
    {
        using ChronoPlayDbContext db = new();

        return db.MovimientosCaja
                 .Where(x => x.Naturaleza == "GASTO")
                 .Sum(x => x.Monto);
    }

    public decimal ObtenerGanancia()
    {
        return ObtenerIngresos()
             - ObtenerGastos();
    }

    public List<MovimientoCaja> ObtenerMovimientos()
    {
        using ChronoPlayDbContext db = new();

        return db.MovimientosCaja
                 .OrderByDescending(x => x.Fecha)
                 .ToList();
    }
    public decimal ObtenerIngresosConsolas()
    {
        using ChronoPlayDbContext db = new();

        return db.MovimientosCaja
            .Where(x =>
                x.Tipo == "CONSOLA")
            .Sum(x => x.Monto);
    }

    public decimal ObtenerIngresosConsolas(DateTime fecha)
    {
        using ChronoPlayDbContext db = CrearContexto();

        return ObtenerMovimientosDelDia(db, fecha)
            .Where(movimiento => movimiento.Tipo == "CONSOLA")
            .Sum(movimiento => movimiento.Monto);
    }

    public decimal ObtenerIngresosProductos()
    {
        using ChronoPlayDbContext db = new();

        return db.MovimientosCaja
            .Where(x =>
                x.Tipo == "PRODUCTO")
            .Sum(x => x.Monto);
    }

    public decimal ObtenerIngresosProductos(DateTime fecha)
    {
        using ChronoPlayDbContext db = CrearContexto();

        return ObtenerMovimientosDelDia(db, fecha)
            .Where(movimiento => movimiento.Tipo == "PRODUCTO")
            .Sum(movimiento => movimiento.Monto);
    }

    public decimal ObtenerComprasInventario()
    {
        using ChronoPlayDbContext db = new();

        return db.MovimientosCaja
            .Where(x =>
                x.Tipo == "COMPRA")
            .Sum(x => x.Monto);
    }

    public decimal ObtenerComprasInventario(DateTime fecha)
    {
        using ChronoPlayDbContext db = CrearContexto();

        return ObtenerMovimientosDelDia(db, fecha)
            .Where(movimiento => movimiento.Tipo == "COMPRA")
            .Sum(movimiento => movimiento.Monto);
    }

    public decimal ObtenerGastosExtras()
    {
        using ChronoPlayDbContext db = new();

        return db.MovimientosCaja
            .Where(x =>
                x.Tipo == "GASTO_EXTRA")
            .Sum(x => x.Monto);
    }

    public decimal ObtenerGastosExtras(DateTime fecha)
    {
        using ChronoPlayDbContext db = CrearContexto();

        return ObtenerMovimientosDelDia(db, fecha)
            .Where(movimiento => movimiento.Tipo == "GASTO_EXTRA")
            .Sum(movimiento => movimiento.Monto);
    }

    public (List<ReporteDetalleItem> Ventas, List<ReporteDetalleItem> Gastos, bool HayMovimientos) ObtenerDetalleDelDia(DateTime fecha)
    {
        using ChronoPlayDbContext db = CrearContexto();
        DateTime inicio = fecha.Date;
        DateTime fin = inicio.AddDays(1);
        List<MovimientoCaja> movimientos = db.MovimientosCaja
            .AsNoTracking()
            .Where(movimiento => movimiento.Fecha >= inicio && movimiento.Fecha < fin)
            .OrderBy(movimiento => movimiento.Fecha)
            .ToList();
        List<Sesion> sesiones = db.Sesiones
            .AsNoTracking()
            .Where(sesion => sesion.Fin >= inicio && sesion.Fin < fin)
            .OrderBy(sesion => sesion.Fin)
            .ToList();

        List<ReporteDetalleItem> ventas = new();
        HashSet<int> movimientosConsolaAsociados = new();
        foreach (Sesion sesion in sesiones)
        {
            MovimientoCaja? movimiento = movimientos.FirstOrDefault(item =>
                item.Tipo == "CONSOLA" &&
                item.Fecha == sesion.Fin &&
                item.Monto == sesion.Total &&
                (item.Concepto == sesion.Consola || item.Concepto.StartsWith($"{sesion.Consola} · ")));
            if (movimiento is not null)
            {
                movimientosConsolaAsociados.Add(movimiento.Id);
            }

            ventas.Add(new ReporteDetalleItem
            {
                Hora = sesion.Fin.ToString("HH:mm"),
                Concepto = movimiento?.Concepto ?? sesion.Consola,
                Tiempo = sesion.TiempoJugado.ToString(@"hh\:mm\:ss"),
                Total = sesion.Total.ToString("C")
            });
        }

        ventas.AddRange(movimientos
            .Where(movimiento => movimiento.Tipo == "CONSOLA" &&
                                 movimiento.Naturaleza == "INGRESO" &&
                                 !movimientosConsolaAsociados.Contains(movimiento.Id))
            .Select(movimiento => new ReporteDetalleItem
            {
                Hora = movimiento.Fecha.ToString("HH:mm"),
                Concepto = movimiento.Concepto,
                Tiempo = "—",
                Total = movimiento.Monto.ToString("C")
            }));
        ventas.AddRange(movimientos
            .Where(movimiento => movimiento.Tipo == "PRODUCTO" && movimiento.Naturaleza == "INGRESO")
            .Select(movimiento => new ReporteDetalleItem
            {
                Hora = movimiento.Fecha.ToString("HH:mm"),
                Concepto = movimiento.Concepto,
                Tiempo = "—",
                Total = movimiento.Monto.ToString("C")
            }));

        List<ReporteDetalleItem> gastos = movimientos
            .Where(movimiento => movimiento.Tipo is "COMPRA" or "GASTO_EXTRA")
            .Select(movimiento => new ReporteDetalleItem
            {
                Hora = movimiento.Fecha.ToString("HH:mm"),
                Concepto = movimiento.Concepto,
                Tiempo = movimiento.Tipo == "COMPRA" ? "Inventario" : "Gasto extra",
                Total = movimiento.Monto.ToString("C")
            })
            .ToList();

        return (ventas.OrderBy(item => item.Hora).ToList(), gastos, movimientos.Count > 0 || sesiones.Count > 0);
    }

    public decimal ObtenerIngresosConsolas(
    int anio,
    int mes)
    {
        using ChronoPlayDbContext db = CrearContexto();

        return db.MovimientosCaja
            .Where(x =>
                x.Tipo == "CONSOLA" &&
                x.Fecha.Year == anio &&
                x.Fecha.Month == mes)
            .Sum(x => x.Monto);
    }
    public decimal ObtenerIngresosProductos(
    int anio,
    int mes)
    {
        using ChronoPlayDbContext db = CrearContexto();

        return db.MovimientosCaja
            .Where(x =>
                x.Tipo == "PRODUCTO" &&
                x.Fecha.Year == anio &&
                x.Fecha.Month == mes)
            .Sum(x => x.Monto);
    }
    public decimal ObtenerComprasInventario(
    int anio,
    int mes)
    {
        using ChronoPlayDbContext db = CrearContexto();

        return db.MovimientosCaja
            .Where(x =>
                x.Tipo == "COMPRA" &&
                x.Fecha.Year == anio &&
                x.Fecha.Month == mes)
            .Sum(x => x.Monto);
    }
    public decimal ObtenerGastosExtras(
    int anio,
    int mes)
    {
        using ChronoPlayDbContext db = CrearContexto();

        return db.MovimientosCaja
            .Where(x =>
                x.Tipo == "GASTO_EXTRA" &&
                x.Fecha.Year == anio &&
                x.Fecha.Month == mes)
            .Sum(x => x.Monto);
    }

    private static IQueryable<MovimientoCaja> ObtenerMovimientosDelDia(
        ChronoPlayDbContext db,
        DateTime fecha)
    {
        DateTime inicio = fecha.Date;
        DateTime fin = inicio.AddDays(1);

        return db.MovimientosCaja
            .Where(movimiento => movimiento.Fecha >= inicio &&
                                 movimiento.Fecha < fin);
    }
}