using System.Windows;
using System.Windows.Controls;

namespace ChronoPlay.Views;

public partial class SeleccionarTiempoWindow : Window
{
    private bool _actualizandoControles;

    public int ControlesExtraSeleccionados { get; private set; }
    public TimeSpan TiempoSeleccionado
    {
        get;
        private set;
    }

    public bool TiempoLibre
    {
        get;
        private set;
    }

    public SeleccionarTiempoWindow(decimal precioControlExtra)
    {
        InitializeComponent();
        txtControl1Precio.Text = $"+${precioControlExtra:F2}";
        txtControl2Precio.Text = $"+${precioControlExtra * 2:F2}";
        txtControl3Precio.Text = $"+${precioControlExtra * 3:F2}";
    }

    private void ExtraControl_Checked(object sender, RoutedEventArgs e)
    {
        if (_actualizandoControles || sender is not CheckBox seleccionado)
        {
            return;
        }

        _actualizandoControles = true;
        foreach (CheckBox opcion in new[] { cbControl1, cbControl2, cbControl3 })
        {
            if (!ReferenceEquals(opcion, seleccionado))
            {
                opcion.IsChecked = false;
            }
        }

        ControlesExtraSeleccionados = int.TryParse(
            seleccionado.Tag?.ToString(),
            out int controlesExtra)
            ? controlesExtra
            : 0;
        _actualizandoControles = false;
    }

    private void ExtraControl_Unchecked(object sender, RoutedEventArgs e)
    {
        if (!_actualizandoControles)
        {
            ControlesExtraSeleccionados = 0;
        }
    }

    private void Aceptar_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (rb30.IsChecked == true)
        {
            TiempoSeleccionado =
                TimeSpan.FromMinutes(30);
        }
        else if (rb60.IsChecked == true)
        {
            TiempoSeleccionado =
                TimeSpan.FromHours(1);
        }
        else if (rb120.IsChecked == true)
        {
            TiempoSeleccionado =
                TimeSpan.FromHours(2);
        }
        else
        {
            TiempoLibre = true;
        }

        DialogResult = true;

        Close();
    }
}