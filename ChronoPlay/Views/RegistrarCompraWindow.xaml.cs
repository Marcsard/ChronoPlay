using System.Globalization;
using System.Windows;
using System.Windows.Input;
using ChronoPlay.Models;
using ChronoPlay.Services;

namespace ChronoPlay.Views;

public partial class RegistrarCompraWindow : Window
{
    private readonly ProductoService _productoService = new();

    public RegistrarCompraWindow()
    {
        InitializeComponent();
        cmbProducto.ItemsSource = _productoService.ObtenerTodos();
        DataObject.AddPastingHandler(txtCantidad, Cantidad_Pasting);
    }

    private void Cantidad_PreviewTextInput(object sender, TextCompositionEventArgs e) =>
        e.Handled = !e.Text.All(char.IsAsciiDigit);

    private void Cantidad_Pasting(object sender, DataObjectPastingEventArgs e)
    {
        object? contenido = e.DataObject.GetDataPresent(DataFormats.UnicodeText, true)
            ? e.DataObject.GetData(DataFormats.UnicodeText)
            : e.DataObject.GetData(DataFormats.Text);
        if (contenido is not string texto || !texto.All(char.IsAsciiDigit)) e.CancelCommand();
    }

    private void Registrar_Click(object sender, RoutedEventArgs e)
    {
        if (cmbProducto.SelectedItem is not Producto producto)
        {
            AppDialog.Show(this, AppDialogType.Warning, "// VALIDACIÓN", "PRODUCTO REQUERIDO", "Seleccione un producto.");
            return;
        }

        if (!int.TryParse(txtCantidad.Text, out int cantidad) || cantidad <= 0)
        {
            AppDialog.Show(this, AppDialogType.Warning, "// VALIDACIÓN", "CANTIDAD NO VÁLIDA", "La cantidad debe ser un entero mayor que cero.");
            return;
        }

        if (!decimal.TryParse(txtCostoTotal.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out decimal costoTotal) || costoTotal < 0)
        {
            AppDialog.Show(this, AppDialogType.Warning, "// VALIDACIÓN", "COSTO NO VÁLIDO", "El costo total debe ser un importe válido no negativo.");
            return;
        }

        bool confirmar = AppDialog.Confirm(this, "// CONFIRMAR COMPRA", "REGISTRAR COMPRA",
            $"Producto: {producto.Nombre}\nCantidad: {cantidad}\nCosto total: {costoTotal:C}\n\nSe actualizará el stock y el movimiento de caja en una sola operación.",
            "Registrar");
        if (!confirmar) return;

        try
        {
            _productoService.RegistrarCompra(producto.Id, cantidad, costoTotal);
            DialogResult = true;
            Close();
        }
        catch (Exception ex) when (ex is InvalidOperationException or Microsoft.EntityFrameworkCore.DbUpdateException)
        {
            AppDialog.Show(this, AppDialogType.Error, "// ERROR DE REGISTRO", "COMPRA NO GUARDADA", ex.GetBaseException().Message);
        }
    }
}
