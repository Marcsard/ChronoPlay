using ChronoPlay.Data;
using ChronoPlay.Models;
using Microsoft.EntityFrameworkCore;

namespace ChronoPlay.Services;

public sealed class HistorialService
{
    private readonly DbContextOptions<ChronoPlayDbContext>? _options;

    public HistorialService()
    {
    }

    internal HistorialService(DbContextOptions<ChronoPlayDbContext> options)
    {
        _options = options;
    }

    public List<HistorialRegistro> ObtenerPorDia(DateTime fecha, string filtro = "Todos")
    {
        using ChronoPlayDbContext db = _options is null ? new ChronoPlayDbContext() : new ChronoPlayDbContext(_options);
        DateTime inicio = fecha.Date;
        DateTime fin = inicio.AddDays(1);
        List<Sesion> sesiones = db.Sesiones.AsNoTracking()
            .Where(item => item.Fin >= inicio && item.Fin < fin).ToList();
        List<Venta> ventas = db.Ventas.AsNoTracking()
            .Where(item => item.Fecha >= inicio && item.Fecha < fin).ToList();
        List<CompraProveedor> compras = db.Compras.AsNoTracking()
            .Where(item => item.Fecha >= inicio && item.Fecha < fin).ToList();
        List<MovimientoCaja> movimientos = db.MovimientosCaja.AsNoTracking()
            .Where(item => item.Fecha >= inicio && item.Fecha < fin).ToList();

        HashSet<int> movimientosUsados = new();
        List<HistorialRegistro> registros = new();

        foreach (Sesion sesion in sesiones)
        {
            MovimientoCaja? movimiento = BuscarMovimiento(movimientos, movimientosUsados,
                item => item.SesionId == sesion.Id,
                item => item.Tipo == "CONSOLA" && item.Fecha == sesion.Fin && item.Monto == sesion.Total &&
                    (item.Concepto == sesion.Consola || item.Concepto.StartsWith($"{sesion.Consola} · ", StringComparison.Ordinal)));
            if (movimiento is not null)
            {
                movimientosUsados.Add(movimiento.Id);
            }

            registros.Add(new HistorialRegistro
            {
                Id = $"SES-{sesion.Id}", Origen = HistorialRegistro.OrigenSesion,
                Categoria = HistorialRegistro.CategoriaSesion, Tipo = "SESIÓN DE CONSOLA",
                Detalle = movimiento?.Concepto ?? sesion.Consola,
                Fecha = sesion.Fin.ToString("dd/MM/yyyy HH:mm"),
                Inicio = sesion.Inicio.ToString("dd/MM/yyyy HH:mm"), Fin = sesion.Fin.ToString("dd/MM/yyyy HH:mm"),
                TiempoJugado = sesion.TiempoJugado.ToString(@"hh\:mm\:ss"),
                Importe = sesion.Total, Total = sesion.Total.ToString("C"), FechaOrden = sesion.Fin,
                SesionId = sesion.Id, MovimientoCajaId = movimiento?.Id
            });
        }

        foreach (Venta venta in ventas)
        {
            MovimientoCaja? movimiento = BuscarMovimiento(movimientos, movimientosUsados,
                item => item.VentaId == venta.Id,
                item => item.Naturaleza == "INGRESO" && item.Tipo == venta.Tipo &&
                    item.Concepto == venta.Concepto && item.Monto == venta.Total && item.Fecha == venta.Fecha);
            if (movimiento is not null)
            {
                movimientosUsados.Add(movimiento.Id);
            }

            registros.Add(new HistorialRegistro
            {
                Id = $"VEN-{venta.Id}", Origen = HistorialRegistro.OrigenVenta,
                Categoria = HistorialRegistro.CategoriaVenta, Tipo = "VENTA",
                Detalle = venta.Cantidad is > 0 ? $"{venta.Concepto} · {venta.Cantidad} unidades" : venta.Concepto,
                Fecha = venta.Fecha.ToString("dd/MM/yyyy HH:mm"), Importe = venta.Total,
                Total = venta.Total.ToString("C"), FechaOrden = venta.Fecha, VentaId = venta.Id,
                MovimientoCajaId = movimiento?.Id,
                RequiereAjusteManualInventario = venta.ProductoId is null || venta.Cantidad is null or <= 0
            });
        }

        foreach (CompraProveedor compra in compras)
        {
            string concepto = $"{compra.Producto} - {compra.Proveedor}";
            MovimientoCaja? movimiento = BuscarMovimiento(movimientos, movimientosUsados,
                item => item.CompraId == compra.Id,
                item => item.Tipo == "COMPRA" && item.Naturaleza == "GASTO" &&
                    item.Fecha == compra.Fecha && item.Monto == compra.Total && item.Concepto == concepto);
            if (movimiento is not null)
            {
                movimientosUsados.Add(movimiento.Id);
            }

            registros.Add(new HistorialRegistro
            {
                Id = $"CMP-{compra.Id}", Origen = HistorialRegistro.OrigenCompra,
                Categoria = HistorialRegistro.CategoriaCompra, Tipo = "COMPRA DE INVENTARIO",
                Detalle = $"{concepto} · {compra.Cantidad} unidades",
                Fecha = compra.Fecha.ToString("dd/MM/yyyy HH:mm"), Importe = -compra.Total,
                Total = (-compra.Total).ToString("C"), FechaOrden = compra.Fecha, CompraId = compra.Id,
                MovimientoCajaId = movimiento?.Id,
                RequiereAjusteManualInventario = compra.ProductoId is null || compra.Cantidad <= 0
            });
        }

        foreach (MovimientoCaja movimiento in movimientos.Where(item => !movimientosUsados.Contains(item.Id)))
        {
            bool ingreso = movimiento.Naturaleza == "INGRESO";
            string categoria = movimiento.Tipo switch
            {
                "CONSOLA" => HistorialRegistro.CategoriaSesion,
                "PRODUCTO" => HistorialRegistro.CategoriaVenta,
                "COMPRA" => HistorialRegistro.CategoriaCompra,
                _ when !ingreso => HistorialRegistro.CategoriaGasto,
                _ => HistorialRegistro.CategoriaVenta
            };
            string tipo = movimiento.Tipo switch
            {
                "CONSOLA" => "SESIÓN DE CONSOLA (MOVIMIENTO SIN SESIÓN)",
                "PRODUCTO" => "VENTA (MOVIMIENTO SIN VENTA)",
                "COMPRA" => "COMPRA (MOVIMIENTO SIN COMPRA)",
                "GASTO_EXTRA" => "GASTO EXTRA",
                _ => ingreso ? "INGRESO" : "GASTO"
            };

            registros.Add(new HistorialRegistro
            {
                Id = $"MOV-{movimiento.Id}", Origen = HistorialRegistro.OrigenMovimiento,
                Categoria = categoria, Tipo = tipo, Detalle = movimiento.Concepto,
                Fecha = movimiento.Fecha.ToString("dd/MM/yyyy HH:mm"),
                Importe = ingreso ? movimiento.Monto : -movimiento.Monto,
                Total = (ingreso ? movimiento.Monto : -movimiento.Monto).ToString("C"),
                FechaOrden = movimiento.Fecha, MovimientoCajaId = movimiento.Id,
                RequiereAjusteManualInventario = movimiento.Tipo is "PRODUCTO" or "COMPRA"
            });
        }

        return registros
            .Where(item => filtro == "Todos" || item.Categoria == filtro)
            .OrderByDescending(item => item.FechaOrden)
            .ToList();
    }

    private static MovimientoCaja? BuscarMovimiento(
        IReadOnlyCollection<MovimientoCaja> movimientos,
        ISet<int> movimientosUsados,
        Func<MovimientoCaja, bool> vinculo,
        Func<MovimientoCaja, bool> coincidencia)
    {
        MovimientoCaja? linked = movimientos.FirstOrDefault(vinculo);
        if (linked is not null)
        {
            return linked;
        }

        return movimientos.FirstOrDefault(item =>
            !movimientosUsados.Contains(item.Id) && item.SesionId is null &&
            item.VentaId is null && item.CompraId is null && coincidencia(item));
    }
}
