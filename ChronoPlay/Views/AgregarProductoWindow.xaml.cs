using System.Globalization;
using System.Windows;
using ChronoPlay.Models;
using ChronoPlay.Services;

namespace ChronoPlay.Views;

public partial class AgregarProductoWindow : Window
{
    public Producto? ProductoCreado { get; private set; }

    public AgregarProductoWindow()
    {
        InitializeComponent();
    }

    private void Guardar_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(txtNombre.Text) ||
            !decimal.TryParse(txtCosto.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out decimal costo) || costo < 0 ||
            !decimal.TryParse(txtVenta.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out decimal precioVenta) || precioVenta < 0 ||
            !int.TryParse(txtStock.Text, out int stock) || stock < 0)
        {
            AppDialog.Show(this, AppDialogType.Warning, "// VALIDACIÓN", "DATOS NO VÁLIDOS",
                "Ingrese un nombre, costos no negativos y un stock entero no negativo.");
            return;
        }

        Producto producto = new()
        {
            Nombre = txtNombre.Text.Trim(), Categoria = txtCategoria.Text.Trim(),
            Costo = costo, PrecioVenta = precioVenta, Stock = stock, Proveedor = txtProveedor.Text.Trim()
        };
        decimal totalInicial = Math.Round(costo * stock, 2);
        if (stock > 0 && !AppDialog.Confirm(this, "// CONFIRMAR COMPRA INICIAL", "REGISTRAR PRODUCTO Y COMPRA",
                $"Producto: {producto.Nombre}\nCantidad inicial: {stock}\nCosto total: {totalInicial:C}\n\nLa compra, el stock y el movimiento de caja se registrarán una sola vez.",
                "Registrar"))
        {
            return;
        }

        try
        {
            new ProductoService().Agregar(producto);
            ProductoCreado = producto;
            DialogResult = true;
            Close();
        }
        catch (Exception ex) when (ex is InvalidOperationException or Microsoft.EntityFrameworkCore.DbUpdateException)
        {
            AppDialog.Show(this, AppDialogType.Error, "// NO SE PUDO GUARDAR", "ERROR AL REGISTRAR PRODUCTO",
                $"Verifique los datos capturados.\n{ex.GetBaseException().Message}");
        }
    }
}