using System.Windows;
using System.Windows.Controls;
using ChronoPlay.Models;

namespace ChronoPlay.Views;

public partial class TransferirSesionWindow : Window
{
    private bool _actualizandoControles;

    public Consola? ConsolaDestino => (cmbDestino.SelectedItem as ConsolaOpcionTransferencia)?.Consola;
    public int ControlesExtraSeleccionados { get; private set; }
    public bool ConservarTiempo => rbConservar.IsChecked == true;
    public bool TiempoLibre => rbLibre.IsChecked == true;

    public TimeSpan TiempoSeleccionado => rb30.IsChecked == true
        ? TimeSpan.FromMinutes(30)
        : rb60.IsChecked == true
            ? TimeSpan.FromHours(1)
            : TimeSpan.FromHours(2);

    public TransferirSesionWindow(
        Consola origen,
        IEnumerable<Consola> destinos,
        decimal precioControlExtra,
        int controlesExtraSeleccionados)
    {
        InitializeComponent();
        txtControl1Precio.Text = $"+${precioControlExtra:F2}";
        txtControl2Precio.Text = $"+${precioControlExtra * 2:F2}";
        txtControl3Precio.Text = $"+${precioControlExtra * 3:F2}";
        ControlesExtraSeleccionados = controlesExtraSeleccionados;
        if (controlesExtraSeleccionados is >= 1 and <= 3)
        {
            new[] { cbControl1, cbControl2, cbControl3 }[controlesExtraSeleccionados - 1].IsChecked = true;
        }

        string duracion = origen.TiempoLibre
            ? "Tiempo libre"
            : origen.TiempoObjetivo.ToString(@"hh\:mm\:ss");
        txtOrigen.Text = $"Origen: {origen.Nombre} · Transcurrido {origen.TiempoJugado:hh\\:mm\\:ss} · Duración {duracion}";
        cmbDestino.ItemsSource = destinos
            .OrderBy(consola => consola.Nombre)
            .Select(consola => new ConsolaOpcionTransferencia(
                consola,
                $"{consola.Nombre} - ${consola.PrecioHora:F2}/H"))
            .ToList();
        cmbDestino.SelectedIndex = 0;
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

    private void Confirmar_Click(object sender, RoutedEventArgs e)
    {
        if (ConsolaDestino is null)
        {
            AppDialog.Show(
                this,
                AppDialogType.Warning,
                "// TRANSFERENCIA",
                "SELECCIONA UN DESTINO",
                "Elige una estación libre para continuar la sesión.");
            return;
        }

        DialogResult = true;
    }

    private void Cancelar_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }

    private sealed record ConsolaOpcionTransferencia(Consola Consola, string Etiqueta);
}
