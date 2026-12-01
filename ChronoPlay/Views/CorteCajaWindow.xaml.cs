using System.Windows;
using ChronoPlay.Services;

namespace ChronoPlay.Views;

public partial class CorteCajaWindow : Window
{
    public CorteCajaWindow()
    {
        InitializeComponent();
        HistorialChangeNotifier.Changed += HistorialChangeNotifier_Changed;
        Closed += (_, _) => HistorialChangeNotifier.Changed -= HistorialChangeNotifier_Changed;
        CargarCorte();
    }

    private void HistorialChangeNotifier_Changed(DateTime fecha)
    {
        if (fecha.Date != DateTime.Today) return;
        if (Dispatcher.CheckAccess()) CargarCorte();
        else Dispatcher.Invoke(CargarCorte);
    }

    private void CargarCorte()
    {
        CajaService caja = new();
        DateTime hoy = DateTime.Today;

        decimal ingresosConsolas =
            caja.ObtenerIngresosConsolas(hoy);

        decimal ingresosProductos =
            caja.ObtenerIngresosProductos(hoy);

        decimal comprasInventario =
            caja.ObtenerComprasInventario(hoy);

        decimal gastosExtras =
            caja.ObtenerGastosExtras(hoy);

        decimal totalIngresos =
            CajaService.CalcularTotalIngresos(ingresosConsolas, ingresosProductos);

        decimal totalGastos =
            comprasInventario +
            gastosExtras;

        decimal ganancia =
            totalIngresos -
            totalGastos;

        txtConsolas.Text =
            ingresosConsolas.ToString("C");

        txtProductos.Text =
            ingresosProductos.ToString("C");

        txtInventario.Text =
            comprasInventario.ToString("C");

        txtExtras.Text =
            gastosExtras.ToString("C");

        txtTotalIngresos.Text =
            totalIngresos.ToString("C");

        txtTotalGastos.Text =
            totalGastos.ToString("C");

        txtGanancia.Text =
            ganancia.ToString("C");
    }
}