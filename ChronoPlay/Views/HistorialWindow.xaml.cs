using System.Windows;
using System.Windows.Input;
using ChronoPlay.Models;
using ChronoPlay.Services;

namespace ChronoPlay.Views;

public partial class HistorialWindow : Window
{
    private readonly HistorialService _historialService = new();
    private readonly RegistroService _registroService = new();
    private bool _inicializando = true;

    public HistorialWindow()
    {
        InitializeComponent();
        dpFecha.DisplayDateEnd = DateTime.Today;
        dpFecha.SelectedDate = DateTime.Today;
        _inicializando = false;
        HistorialChangeNotifier.Changed += HistorialChangeNotifier_Changed;
        Closed += (_, _) => HistorialChangeNotifier.Changed -= HistorialChangeNotifier_Changed;
        CargarHistorial();
    }

    private void HistorialChangeNotifier_Changed(DateTime fecha)
    {
        if (Dispatcher.CheckAccess())
        {
            if (dpFecha.SelectedDate?.Date == fecha.Date) CargarHistorial();
        }
        else
        {
            Dispatcher.Invoke(() =>
            {
                if (dpFecha.SelectedDate?.Date == fecha.Date) CargarHistorial();
            });
        }
    }

    private void CargarHistorial()
    {
        DateTime fecha = (dpFecha.SelectedDate ?? DateTime.Today).Date;
        txtTituloDia.Text = fecha == DateTime.Today
            ? "HISTORIAL DE HOY"
            : $"HISTORIAL DEL {fecha.ToString("dd 'DE' MMMM 'DE' yyyy", System.Globalization.CultureInfo.CurrentCulture).ToUpperInvariant()}";
        btnDiaSiguiente.IsEnabled = fecha < DateTime.Today;

        List<HistorialRegistro> todos = _historialService.ObtenerPorDia(fecha);
        txtIngresos.Text = todos.Where(item => item.Importe > 0).Sum(item => item.Importe).ToString("C");
        decimal gastos = -todos.Where(item => item.Importe < 0).Sum(item => item.Importe);
        txtGastos.Text = gastos.ToString("C");
        txtGanancia.Text = (todos.Sum(item => item.Importe)).ToString("C");

        string filtro = cmbFiltro.SelectedItem is System.Windows.Controls.ComboBoxItem item
            ? item.Content?.ToString() ?? "Todos"
            : "Todos";
        dgHistorial.ItemsSource = _historialService.ObtenerPorDia(fecha, filtro);
        txtSinRegistros.Visibility = dgHistorial.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        btnEliminarRegistro.IsEnabled = dgHistorial.SelectedItem is HistorialRegistro;
    }

    private void dgHistorial_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        btnEliminarRegistro.IsEnabled = dgHistorial.SelectedItem is HistorialRegistro;
    }

    private void Fecha_SelectedDateChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_inicializando || dpFecha.SelectedDate is not DateTime fecha) return;
        if (fecha.Date > DateTime.Today)
        {
            dpFecha.SelectedDate = DateTime.Today;
            return;
        }
        CargarHistorial();
    }

    private void Filtro_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (!_inicializando && IsLoaded) CargarHistorial();
    }

    private void DiaAnterior_Click(object sender, RoutedEventArgs e) =>
        dpFecha.SelectedDate = (dpFecha.SelectedDate ?? DateTime.Today).AddDays(-1);

    private void Hoy_Click(object sender, RoutedEventArgs e) => dpFecha.SelectedDate = DateTime.Today;

    private void DiaSiguiente_Click(object sender, RoutedEventArgs e)
    {
        DateTime fecha = dpFecha.SelectedDate ?? DateTime.Today;
        if (fecha.Date < DateTime.Today) dpFecha.SelectedDate = fecha.AddDays(1);
    }

    private void btnEliminar_Click(object sender, RoutedEventArgs e) => EliminarRegistroSeleccionado();

    private void HistorialWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Delete && btnEliminarRegistro.IsEnabled && dgHistorial.IsKeyboardFocusWithin)
        {
            e.Handled = true;
            EliminarRegistroSeleccionado();
        }
    }

    private void EliminarRegistroSeleccionado()
    {
        if (dgHistorial.SelectedItem is not HistorialRegistro registro) return;
        string advertenciaInventario = registro.RequiereAjusteManualInventario
            ? "\n\nSe actualizará la caja, pero el inventario NO se ajustará; revísalo manualmente."
            : registro.Origen == HistorialRegistro.OrigenCompra
                ? "\n\nSe descontarán las unidades de esa compra del stock; la acción se bloqueará si el stock quedaría negativo."
                : registro.Origen == HistorialRegistro.OrigenVenta
                    ? "\n\nLas unidades vendidas se devolverán al inventario."
                    : string.Empty;
        string mensaje = $"Tipo: {registro.Tipo}\nDetalle: {registro.Detalle}\nFecha: {registro.Fecha}\nImporte: {registro.Total}{advertenciaInventario}";
        bool confirmar = AppDialog.Confirm(this, "// CONFIRMAR ACCIÓN", "ELIMINAR REGISTRO", mensaje, "Eliminar");
        if (!confirmar) return;

        try
        {
            _registroService.Eliminar(registro, registro.RequiereAjusteManualInventario);
            CargarHistorial();
        }
        catch (Exception ex) when (ex is InvalidOperationException or Microsoft.EntityFrameworkCore.DbUpdateException)
        {
            AppDialog.Show(this, AppDialogType.Warning, "// NO SE PUDO ELIMINAR", "ACCIÓN BLOQUEADA", ex.GetBaseException().Message);
        }
    }
}