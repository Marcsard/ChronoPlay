using System.Windows;
using ChronoPlay.Models;
using ChronoPlay.Services;

namespace ChronoPlay.Views;

public partial class ReportesWindow : Window
{
    private readonly CajaService _cajaService = new();
    private bool _inicializando = true;
    private bool _vistaDia = true;

    public ReportesWindow()
    {
        InitializeComponent();
        HistorialChangeNotifier.Changed += HistorialChangeNotifier_Changed;
        Closed += (_, _) => HistorialChangeNotifier.Changed -= HistorialChangeNotifier_Changed;
        dpFecha.DisplayDateEnd = DateTime.Today;
        dpFecha.SelectedDate = DateTime.Today;
        CargarAnios();
        CargarMeses();
        _inicializando = false;
        ActualizarVista();
        ConsultarReporte();
    }

    private void HistorialChangeNotifier_Changed(DateTime fecha)
    {
        bool corresponde = _vistaDia
            ? dpFecha.SelectedDate?.Date == fecha.Date
            : cmbAnio.SelectedItem is int anio && anio == fecha.Year && cmbMes.SelectedIndex == fecha.Month - 1;
        if (!corresponde) return;
        if (Dispatcher.CheckAccess()) ConsultarReporte();
        else Dispatcher.Invoke(ConsultarReporte);
    }

    private void CargarAnios()
    {
        for (int anio = 2025; anio <= DateTime.Today.Year; anio++)
        {
            cmbAnio.Items.Add(anio);
        }

        cmbAnio.SelectedItem = DateTime.Today.Year;
    }

    private void CargarMeses()
    {
        cmbMes.Items.Add("Enero");
        cmbMes.Items.Add("Febrero");
        cmbMes.Items.Add("Marzo");
        cmbMes.Items.Add("Abril");
        cmbMes.Items.Add("Mayo");
        cmbMes.Items.Add("Junio");
        cmbMes.Items.Add("Julio");
        cmbMes.Items.Add("Agosto");
        cmbMes.Items.Add("Septiembre");
        cmbMes.Items.Add("Octubre");
        cmbMes.Items.Add("Noviembre");
        cmbMes.Items.Add("Diciembre");
        cmbMes.SelectedIndex = DateTime.Today.Month - 1;
    }

    private void VistaDia_Click(object sender, RoutedEventArgs e)
    {
        _vistaDia = true;
        ActualizarVista();
        ConsultarReporte();
    }

    private void VistaMes_Click(object sender, RoutedEventArgs e)
    {
        _vistaDia = false;
        ActualizarVista();
        ConsultarReporte();
    }

    private void ActualizarVista()
    {
        pnlDia.Visibility = _vistaDia ? Visibility.Visible : Visibility.Collapsed;
        pnlMes.Visibility = _vistaDia ? Visibility.Collapsed : Visibility.Visible;
        borderDetalleDia.Visibility = _vistaDia ? Visibility.Visible : Visibility.Collapsed;
        txtTituloResumen.Text = _vistaDia ? "REPORTE DEL DÍA" : "REPORTE DEL MES";
        btnVistaDia.Style = (Style)FindResource(_vistaDia ? "PrimaryButtonStyle" : "GhostButtonStyle");
        btnVistaMes.Style = (Style)FindResource(_vistaDia ? "GhostButtonStyle" : "PrimaryButtonStyle");
        btnDiaSiguiente.IsEnabled = dpFecha.SelectedDate?.Date < DateTime.Today;
    }

    private void Fecha_SelectedDateChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_inicializando || dpFecha.SelectedDate is not DateTime fecha)
        {
            return;
        }

        if (fecha.Date > DateTime.Today)
        {
            dpFecha.SelectedDate = DateTime.Today;
            return;
        }

        btnDiaSiguiente.IsEnabled = fecha.Date < DateTime.Today;
        if (_vistaDia)
        {
            ConsultarReporte();
        }
    }

    private void DiaAnterior_Click(object sender, RoutedEventArgs e)
    {
        dpFecha.SelectedDate = (dpFecha.SelectedDate ?? DateTime.Today).AddDays(-1);
    }

    private void Hoy_Click(object sender, RoutedEventArgs e)
    {
        dpFecha.SelectedDate = DateTime.Today;
    }

    private void DiaSiguiente_Click(object sender, RoutedEventArgs e)
    {
        DateTime fecha = dpFecha.SelectedDate ?? DateTime.Today;
        if (fecha.Date < DateTime.Today)
        {
            dpFecha.SelectedDate = fecha.AddDays(1);
        }
    }

    private void PeriodoMes_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (!_inicializando && !_vistaDia && cmbAnio.SelectedItem is int && cmbMes.SelectedIndex >= 0)
        {
            ConsultarReporte();
        }
    }

    private void Consultar_Click(object sender, RoutedEventArgs e) => ConsultarReporte();

    private void ConsultarReporte()
    {
        decimal consolas;
        decimal productos;
        decimal inventario;
        decimal extras;

        if (_vistaDia)
        {
            DateTime fecha = (dpFecha.SelectedDate ?? DateTime.Today).Date;
            consolas = _cajaService.ObtenerIngresosConsolas(fecha);
            productos = _cajaService.ObtenerIngresosProductos(fecha);
            inventario = _cajaService.ObtenerComprasInventario(fecha);
            extras = _cajaService.ObtenerGastosExtras(fecha);

            (List<ReporteDetalleItem> ventas, List<ReporteDetalleItem> gastos, bool hayMovimientos) =
                _cajaService.ObtenerDetalleDelDia(fecha);
            lstVentasDia.ItemsSource = ventas;
            lstGastosDia.ItemsSource = gastos;
            txtSinMovimientos.Visibility = hayMovimientos ? Visibility.Collapsed : Visibility.Visible;
            txtTituloResumen.Text = $"REPORTE DEL {fecha.ToString("dd 'DE' MMMM 'DE' yyyy", System.Globalization.CultureInfo.CurrentCulture).ToUpperInvariant()}";
        }
        else
        {
            if (cmbAnio.SelectedItem is not int anio || cmbMes.SelectedIndex < 0)
            {
                return;
            }

            int mes = cmbMes.SelectedIndex + 1;
            consolas = _cajaService.ObtenerIngresosConsolas(anio, mes);
            productos = _cajaService.ObtenerIngresosProductos(anio, mes);
            inventario = _cajaService.ObtenerComprasInventario(anio, mes);
            extras = _cajaService.ObtenerGastosExtras(anio, mes);
            txtSinMovimientos.Visibility = Visibility.Collapsed;
            txtTituloResumen.Text = $"REPORTE DE {cmbMes.SelectedItem?.ToString()?.ToUpperInvariant()} {anio}";
        }

        decimal ingresos = CajaService.CalcularTotalIngresos(consolas, productos);
        decimal gastosTotales = inventario + extras;
        decimal ganancia = ingresos - gastosTotales;

        txtConsolas.Text = $"🎮 Consolas: {consolas:C}";
        txtProductos.Text = $"🛒 Productos: {productos:C}";
        txtCompras.Text = $"📦 Inventario: {inventario:C}";
        txtExtras.Text = $"💡 Gastos Extras: {extras:C}";
        txtGanancia.Text = $"Ganancia: {ganancia:C}";
    }
}
