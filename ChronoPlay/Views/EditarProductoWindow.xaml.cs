using System.Globalization;
using System.Windows;
using ChronoPlay.Models;
using ChronoPlay.Services;

namespace ChronoPlay.Views;

public partial class EditarProductoWindow : Window
{
    private readonly Producto _producto;

    public EditarProductoWindow(
        Producto producto)
    {
        InitializeComponent();

        _producto = producto;

        txtNombre.Text = producto.Nombre;
        txtCategoria.Text = producto.Categoria;
        txtCosto.Text = producto.Costo.ToString();
        txtVenta.Text = producto.PrecioVenta.ToString();
        txtStock.Text = producto.Stock.ToString();
        txtProveedor.Text = producto.Proveedor;
    }

    private void Guardar_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (!decimal.TryParse(txtCosto.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out decimal costo) ||
            !decimal.TryParse(txtVenta.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out decimal precioVenta))
        {
            AppDialog.Show(this, AppDialogType.Warning, "// VALIDACIÓN", "PRECIO NO VÁLIDO",
                "Ingrese costos y precios válidos.");
            return;
        }

        if (!int.TryParse(txtStock.Text, out int stock) || stock < 0)
        {
            AppDialog.Show(this, AppDialogType.Warning, "// VALIDACIÓN", "STOCK NO VÁLIDO",
                "El stock debe ser un entero no negativo.");
            return;
        }

        if (stock != _producto.Stock && !AppDialog.Confirm(this, "// AJUSTE MANUAL", "CONFIRMAR STOCK",
                "Editar el stock directamente es un ajuste manual y no registra gasto en caja.", "Continuar"))
        {
            return;
        }

        _producto.Nombre = txtNombre.Text;
        _producto.Categoria = txtCategoria.Text;
        _producto.Costo = costo;
        _producto.PrecioVenta = precioVenta;
        _producto.Stock = stock;
        _producto.Proveedor = txtProveedor.Text;

        ProductoService service = new();

        service.Actualizar(_producto);

        DialogResult = true;

        Close();
    }
}