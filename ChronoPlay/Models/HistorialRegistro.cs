namespace ChronoPlay.Models;

public sealed class HistorialRegistro
{
    public const string OrigenSesion = "SESION";
    public const string OrigenVenta = "VENTA";
    public const string OrigenCompra = "COMPRA";
    public const string OrigenMovimiento = "MOVIMIENTO";
    public const string CategoriaSesion = "Sesiones";
    public const string CategoriaVenta = "Ventas";
    public const string CategoriaCompra = "Compras";
    public const string CategoriaGasto = "Gastos";

    public string Id { get; init; } = string.Empty;
    public string Origen { get; init; } = string.Empty;
    public string Categoria { get; init; } = string.Empty;
    public string Tipo { get; init; } = string.Empty;
    public string Detalle { get; init; } = string.Empty;
    public string Fecha { get; init; } = string.Empty;
    public string Inicio { get; init; } = "—";
    public string Fin { get; init; } = "—";
    public string TiempoJugado { get; init; } = "—";
    public string Total { get; init; } = string.Empty;
    public decimal Importe { get; init; }
    public bool EsIngreso => Importe > 0;
    public bool EsGasto => Importe < 0;
    public DateTime FechaOrden { get; init; }
    public int? SesionId { get; init; }
    public int? VentaId { get; init; }
    public int? CompraId { get; init; }
    public int? MovimientoCajaId { get; init; }
    public bool RequiereAjusteManualInventario { get; init; }
}
