using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Media.Effects;
using System.Windows.Data;
using System.Windows.Shapes;
using ChronoPlay.Controls;
using ChronoPlay.Models;
using ChronoPlay.Services;
using Microsoft.EntityFrameworkCore;
using System.Linq;

namespace ChronoPlay.Views;

public partial class DashboardWindow : Window
{
    private Usuario _usuario;


    private readonly ConfiguracionService
      _configuracionService = new();

    private List<Consola> _consolas = new();
    private List<Sesion> _sesiones = new();
    private readonly HashSet<int> _sesionesConErrorAlFinalizar = new();
    private readonly Dictionary<int, SessionChargeState> _sessionCharges = new();
    private readonly Queue<Sesion> _resumenesSesionesPendientes = new();
    private bool _resumenSesionActivo;

    private DispatcherTimer _timer = new();

    private readonly CajaService _cajaService = new();




    public DashboardWindow(Usuario usuario)
    {
        InitializeComponent();
        HistorialChangeNotifier.Changed += HistorialChangeNotifier_Changed;
        Closed += (_, _) => HistorialChangeNotifier.Changed -= HistorialChangeNotifier_Changed;
        UpdateResponsiveLayout(Width);

        CargarNombreNegocio();

        _usuario = usuario;
        string nombreUsuario = _usuario.Nombre.Trim();
        avatarUsuario.UserName = nombreUsuario;
        avatarUsuario.Role = _usuario.Rol;
        txtUsuarioSesion.Text = string.IsNullOrWhiteSpace(nombreUsuario)
            ? _usuario.UsuarioLogin
            : nombreUsuario;
        txtRolUsuario.Text = $"Rol: {_usuario.Rol}";

        _timer.Interval = TimeSpan.FromSeconds(1);
        _timer.Tick += Timer_Tick;
        _timer.Start();

        InicializarConsolas();
        CargarHistorialSesiones();

        AplicarPermisos();
    }


    private void HistorialChangeNotifier_Changed(DateTime fecha)
    {
        if (Dispatcher.CheckAccess())
        {
            CargarHistorialSesiones();
            if (fecha.Date == DateTime.Today) ActualizarDashboard();
        }
        else
        {
            Dispatcher.Invoke(() =>
            {
                CargarHistorialSesiones();
                if (fecha.Date == DateTime.Today) ActualizarDashboard();
            });
        }
    }

    private void DashboardWindow_SizeChanged(
        object sender,
        SizeChangedEventArgs e)
    {
        UpdateResponsiveLayout(e.NewSize.Width);
    }

    private void UpdateResponsiveLayout(double windowWidth)
    {
        bool compact = windowWidth < 1000;
        SidebarColumn.Width = new GridLength(compact ? 72 : 268);
        SidebarContent.Margin = compact ? new Thickness(8) : new Thickness(18);
        BrandLabel.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        MenuLabel.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;

        SetNavigationButton(btnAdministrarConsolas, compact);
        SetNavigationButton(btnInventario, compact);
        SetNavigationButton(btnCaja, compact);
        SetNavigationButton(btnReportes, compact);
        SetNavigationButton(btnHistorial, compact);
        SetNavigationButton(btnUsuarios, compact);
        SetNavigationButton(btnConfiguracion, compact);
        SetNavigationButton(btnGastos, compact);
        SetNavigationButton(btnSalir, compact);

        double contentWidth = Math.Max(0, windowWidth - SidebarColumn.Width.Value - 56);
        bool stackCards = contentWidth < 700;
        HudCardsGrid.ColumnDefinitions[0].Width = new GridLength(1, GridUnitType.Star);
        HudCardsGrid.ColumnDefinitions[1].Width = stackCards ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        HudCardsGrid.ColumnDefinitions[2].Width = stackCards ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        for (int index = 0; index < HudCardsGrid.Children.Count; index++)
        {
            var card = HudCardsGrid.Children[index];
            Grid.SetRow(card, stackCards ? index : 0);
            Grid.SetColumn(card, stackCards ? 0 : index);

            if (card is FrameworkElement element)
            {
                element.Margin = stackCards
                    ? new Thickness(0, 0, 0, 10)
                    : new Thickness(index == 0 ? 0 : 10, 0, index == 2 ? 0 : 10, 10);
            }
        }
    }

    private void SetNavigationButton(Button button, bool compact)
    {
        Geometry iconGeometry = (Geometry)button.Tag;
        Path icon = new()
        {
            Data = iconGeometry,
            Width = 19,
            Height = 19,
            Fill = Brushes.Transparent,
            StrokeThickness = 1.7,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            Stretch = Stretch.Uniform,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        icon.SetBinding(Shape.StrokeProperty, new Binding(nameof(Button.Foreground))
        {
            RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Button), 1)
        });

        if (compact)
        {
            button.Content = icon;
        }
        else
        {
            StackPanel content = new()
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            content.Children.Add(icon);
            TextBlock label = new()
            {
                Text = button.ToolTip?.ToString() ?? string.Empty,
                FontFamily = (FontFamily)FindResource("ChakraPetchFont"),
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(12, 0, 0, 0)
            };
            label.SetBinding(TextBlock.ForegroundProperty, new Binding(nameof(Button.Foreground))
            {
                RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Button), 1)
            });
            content.Children.Add(label);
            button.Content = content;
        }

        button.HorizontalContentAlignment = compact
            ? HorizontalAlignment.Center
            : HorizontalAlignment.Stretch;
        button.Padding = new Thickness(8, 5, 8, 5);
    }

    private void CargarConsolas()
    {
        PanelConsolas.Children.Clear();

        foreach (var consola in _consolas)
        {
            CrearTarjeta(consola);
        }

        ActualizarDashboard();
    }

    private void CrearTarjeta(Consola consola)
    {
        bool enUso = consola.Ocupada;
        Brush colorEstado = (Brush)FindResource(enUso ? "InUse" : "Free");

        ChamferBorder tarjeta = new()
        {
            Width = 320,
            MinWidth = 290,
            MaxWidth = 340,
            MinHeight = 282,
            Margin = new Thickness(12),
            DataContext = consola,
            Style = (Style)FindResource("ConsoleCardStyle")
        };

        StackPanel contenido = new();
        contenido.Children.Add(new TextBlock
        {
            Text = consola.Tipo.ToUpperInvariant(),
            FontFamily = (FontFamily)FindResource("OrbitronFont"),
            FontSize = 11,
            FontWeight = FontWeights.Bold,
            Foreground = (Brush)FindResource("SectionLabel"),
            HorizontalAlignment = HorizontalAlignment.Left
        });

        contenido.Children.Add(new TextBlock
        {
            Text = consola.Nombre,
            FontFamily = (FontFamily)FindResource("OrbitronFont"),
            FontSize = 19,
            FontWeight = FontWeights.Bold,
            Foreground = (Brush)FindResource("TextPrimary"),
            Margin = new Thickness(0, 7, 0, 10)
        });

        Border estado = new()
        {
            Style = (Style)FindResource("ConsoleStatusPillStyle"),
            Child = new TextBlock
            {
                Style = (Style)FindResource("ConsoleStatusTextStyle"),
                Tag = $"estado_{consola.Id}"
            }
        };
        contenido.Children.Add(estado);

        TimeSpan tiempoMostrado = consola.TiempoJugado;
        if (consola.Ocupada && _sessionCharges.GetValueOrDefault(consola.Id)?.TieneTransferencias != true && !consola.TiempoLibre)
        {
            tiempoMostrado = consola.TiempoObjetivo - consola.TiempoJugado;
            if (tiempoMostrado < TimeSpan.Zero)
            {
                tiempoMostrado = TimeSpan.Zero;
            }
        }

        contenido.Children.Add(new TextBlock
        {
            Text = tiempoMostrado.ToString(@"hh\:mm\:ss"),
            Foreground = enUso ? colorEstado : (Brush)FindResource("TextPrimary"),
            FontFamily = (FontFamily)FindResource("ShareTechMonoFont"),
            FontSize = 28,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 14, 0, 6),
            HorizontalAlignment = HorizontalAlignment.Left,
            Tag = $"tiempo_{consola.Id}"
        });

        double progreso = consola.TiempoObjetivo > TimeSpan.Zero
            ? consola.TiempoJugado.TotalSeconds / consola.TiempoObjetivo.TotalSeconds
            : 0;
        contenido.Children.Add(new SegmentBar
        {
            Height = 12,
            Margin = new Thickness(0, 0, 0, 14),
            SegmentCount = 12,
            Progress = progreso
        });

        SessionChargeState? chargeState = _sessionCharges.GetValueOrDefault(consola.Id);
        decimal acumulado = chargeState?.CalcularTotal(consola.TiempoJugado, consola.PrecioHora)
            ?? CalcularMonto(consola.TiempoJugado, consola.PrecioHora);
        Grid tarifa = new();
        tarifa.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        tarifa.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        TextBlock precio = new()
        {
            Text = $"${consola.PrecioHora:F2}/H",
            Foreground = (Brush)FindResource("Price"),
            FontFamily = (FontFamily)FindResource("ShareTechMonoFont"),
            FontSize = 13
        };
        TextBlock total = new()
        {
            Text = $"ACUMULADO  ${acumulado:F2}",
            Foreground = (Brush)FindResource("TextMuted"),
            FontFamily = (FontFamily)FindResource("ShareTechMonoFont"),
            FontSize = 11,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        Grid.SetColumn(total, 1);
        tarifa.Children.Add(precio);
        tarifa.Children.Add(total);
        contenido.Children.Add(tarifa);

        if (chargeState?.DebeMostrarDesglose == true)
        {
            contenido.Children.Add(new TextBlock
            {
                Text = chargeState.ObtenerDesglose(consola.Nombre, consola.TiempoJugado, consola.PrecioHora),
                Foreground = (Brush)FindResource("Cyan"),
                FontFamily = (FontFamily)FindResource("ShareTechMonoFont"),
                FontSize = 9,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 5, 0, 0),
                Tag = $"transferBreakdown_{consola.Id}"
            });
        }

        if (enUso)
        {
            Grid buttons = new()
            {
                Margin = new Thickness(0, 16, 0, 0)
            };
            buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            Button transferButton = new()
            {
                Content = "TRANSFERIR",
                Height = 40,
                FontSize = 11,
                Padding = new Thickness(5, 8, 5, 8),
                Margin = new Thickness(0, 0, 4, 0),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Tag = consola,
                Style = (Style)FindResource("TransferButtonStyle")
            };
            transferButton.Click += BtnTransferir_Click;
            buttons.Children.Add(transferButton);

            Button stopButton = new()
            {
                Content = "DETENER Y COBRAR",
                Height = 40,
                FontSize = 11,
                Padding = new Thickness(5, 8, 5, 8),
                Margin = new Thickness(4, 0, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Tag = consola,
                Style = (Style)FindResource("StopButtonStyle")
            };
            Grid.SetColumn(stopButton, 1);
            stopButton.Click += BtnConsola_Click;
            buttons.Children.Add(stopButton);
            contenido.Children.Add(buttons);
        }
        else
        {
            Button startButton = new()
            {
                Content = "INICIAR",
                Height = 40,
                Margin = new Thickness(0, 16, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Tag = consola,
                Style = (Style)FindResource("PrimaryButtonStyle")
            };
            startButton.Click += BtnConsola_Click;
            contenido.Children.Add(startButton);
        }

        tarjeta.Child = contenido;
        PanelConsolas.Children.Add(tarjeta);
    }

    private void BtnTransferir_Click(object sender, RoutedEventArgs e)
    {
        Consola origen = (Consola)((Button)sender).Tag;
        if (!origen.Ocupada || _sesionesConErrorAlFinalizar.Contains(origen.Id))
        {
            AppDialog.Show(
                this,
                AppDialogType.Warning,
                "// TRANSFERENCIA",
                "SESIÓN NO DISPONIBLE",
                "Solo se puede transferir una sesión activa que no esté pendiente de cobro.");
            return;
        }

        List<Consola> destinos = _consolas
            .Where(consola => consola.Activa && !consola.Ocupada && consola.Id != origen.Id)
            .ToList();
        if (destinos.Count == 0)
        {
            AppDialog.Show(
                this,
                AppDialogType.Information,
                "// TRANSFERENCIA",
                "NO HAY ESTACIONES LIBRES",
                "Libera otra estación para transferir esta sesión.");
            return;
        }

        SessionChargeState chargeState = _sessionCharges.GetValueOrDefault(origen.Id)
            ?? new SessionChargeState(
                origen.HoraInicio,
                0,
                _configuracionService.ObtenerPrecioControlExtra());
        TransferirSesionWindow dialog = new(
            origen,
            destinos,
            chargeState.PrecioControlExtra,
            chargeState.ControlesExtraSeleccionados)
        {
            Owner = this
        };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        if (!origen.Ocupada || _sesionesConErrorAlFinalizar.Contains(origen.Id))
        {
            AppDialog.Show(
                this,
                AppDialogType.Warning,
                "// TRANSFERENCIA",
                "SESIÓN YA FINALIZADA",
                "La sesión de origen terminó mientras el diálogo estaba abierto y no se transfirió.");
            CargarConsolas();
            return;
        }

        origen.TiempoJugado = SessionClock.ElapsedSince(chargeState.InicioSesion, DateTime.Now);
        Consola? destino = dialog.ConsolaDestino;
        if (destino is null || !destinos.Contains(destino) || destino.Ocupada || destino.Id == origen.Id)
        {
            AppDialog.Show(
                this,
                AppDialogType.Warning,
                "// TRANSFERENCIA",
                "DESTINO NO DISPONIBLE",
                "La estación seleccionada ya no está libre. Elige otra estación.");
            return;
        }

        bool tiempoLibre = dialog.TiempoLibre || (dialog.ConservarTiempo && origen.TiempoLibre);
        TimeSpan tiempoObjetivo = tiempoLibre
            ? TimeSpan.Zero
            : dialog.ConservarTiempo
                ? origen.TiempoObjetivo
                : dialog.TiempoSeleccionado;
        if (!tiempoLibre && tiempoObjetivo <= origen.TiempoJugado)
        {
            AppDialog.Show(
                this,
                AppDialogType.Warning,
                "// DURACIÓN NO VÁLIDA",
                "EL TIEMPO YA SE CUMPLIÓ",
                "El tiempo seleccionado debe ser mayor al tiempo ya jugado. La estación no se transfirió.");
            return;
        }

        chargeState.CerrarTramo(origen.Nombre, origen.TiempoJugado, origen.PrecioHora);
        chargeState.ActualizarControlesExtra(dialog.ControlesExtraSeleccionados);
        _sessionCharges.Remove(origen.Id);

        origen.Ocupada = false;
        origen.HoraInicio = DateTime.MinValue;
        origen.TiempoJugado = TimeSpan.Zero;
        origen.TiempoObjetivo = TimeSpan.Zero;
        origen.TiempoLibre = false;

        destino.Ocupada = true;
        destino.HoraInicio = chargeState.InicioSesion;
        destino.TiempoJugado = chargeState.TiempoAcumulado;
        destino.TiempoObjetivo = tiempoObjetivo;
        destino.TiempoLibre = tiempoLibre;
        _sessionCharges[destino.Id] = chargeState;

        CargarConsolas();
        ActualizarDashboard();
    }

    private void BtnConsola_Click(
    object sender,
    RoutedEventArgs e)
    {
        Button btn = (Button)sender;

        Consola consola =
            (Consola)btn.Tag;

        if (!consola.Ocupada)
        {
            decimal precioControlExtra = _configuracionService.ObtenerPrecioControlExtra();
            SeleccionarTiempoWindow ventana = new(precioControlExtra)
            {
                Owner = this
            };

            if (ventana.ShowDialog() != true)
                return;

            consola.Ocupada = true;

            consola.HoraInicio =
                DateTime.Now;

            consola.TiempoJugado =
                TimeSpan.Zero;

            consola.TiempoLibre =
                ventana.TiempoLibre;

            consola.TiempoObjetivo =
                ventana.TiempoSeleccionado;
            _sessionCharges[consola.Id] = new SessionChargeState(
                consola.HoraInicio,
                ventana.ControlesExtraSeleccionados,
                precioControlExtra);
        }
        else
        {
            Sesion sesion;
            try
            {
                sesion = FinalizarSesion(consola);
            }
            catch (DbUpdateException ex)
            {
                ProgramarErrorAlFinalizarSesion(ex.GetBaseException().Message);
                return;
            }
            catch (System.Data.Common.DbException ex)
            {
                ProgramarErrorAlFinalizarSesion(ex.Message);
                return;
            }
            catch (InvalidOperationException ex)
            {
                ProgramarErrorAlFinalizarSesion(ex.Message);
                return;
            }

            ActualizarDashboard();
            EncolarResumenSesion(sesion);
            CargarConsolas();
            return;
        }

        CargarConsolas();
    }
    private void Timer_Tick(
       object? sender,
       EventArgs e)
    {
        DateTime ahora = DateTime.Now;
        foreach (Consola consola in _consolas)
        {
            if (!consola.Ocupada || _sesionesConErrorAlFinalizar.Contains(consola.Id))
            {
                continue;
            }

            SessionChargeState? chargeState = _sessionCharges.GetValueOrDefault(consola.Id);
            DateTime inicioSesion = chargeState?.InicioSesion ?? consola.HoraInicio;
            consola.TiempoJugado = SessionClock.ElapsedSince(inicioSesion, ahora);

            if (SessionClock.ShouldFinish(consola.TiempoLibre, consola.TiempoJugado, consola.TiempoObjetivo))
            {
                consola.TiempoJugado = consola.TiempoObjetivo;
                if (_configuracionService.Obtener().SonidoAlarma)
                {
                    System.Media.SystemSounds.Exclamation.Play();
                }

                Sesion sesion;
                try
                {
                    sesion = FinalizarSesion(consola, consola.TiempoObjetivo);
                }
                catch (DbUpdateException ex)
                {
                    _sesionesConErrorAlFinalizar.Add(consola.Id);
                    ProgramarErrorAlFinalizarSesion(ex.GetBaseException().Message);
                    continue;
                }
                catch (System.Data.Common.DbException ex)
                {
                    _sesionesConErrorAlFinalizar.Add(consola.Id);
                    ProgramarErrorAlFinalizarSesion(ex.Message);
                    continue;
                }
                catch (InvalidOperationException ex)
                {
                    _sesionesConErrorAlFinalizar.Add(consola.Id);
                    ProgramarErrorAlFinalizarSesion(ex.Message);
                    continue;
                }

                ActualizarDashboard();
                EncolarResumenSesion(sesion);
            }
        }

        ActualizarDashboard();
        CargarConsolas();
    }

    private Sesion FinalizarSesion(Consola consola, TimeSpan? tiempoFinalizado = null)
    {
        DateTime fin = DateTime.Now;
        SessionChargeState? chargeState = _sessionCharges.GetValueOrDefault(consola.Id);
        DateTime inicioSesion = chargeState?.InicioSesion ?? consola.HoraInicio;
        TimeSpan transcurrido = SessionClock.ElapsedSince(inicioSesion, fin);
        TimeSpan jugado = tiempoFinalizado ??
            (SessionClock.ShouldFinish(consola.TiempoLibre, transcurrido, consola.TiempoObjetivo)
                ? consola.TiempoObjetivo
                : transcurrido);
        decimal total = chargeState?.CalcularTotal(jugado, consola.PrecioHora)
            ?? CalcularMonto(jugado, consola.PrecioHora);
        string detalle = chargeState is { ControlesExtraSeleccionados: > 0 }
            ? $"{consola.Nombre} · {chargeState.ControlesExtraSeleccionados} control{(chargeState.ControlesExtraSeleccionados == 1 ? string.Empty : "es")} extra"
            : consola.Nombre;

        Sesion sesion = new()
        {
            Consola = consola.Nombre,
            Inicio = inicioSesion,
            Fin = fin,
            TiempoJugado = jugado,
            Total = total
        };

        SesionService sesionService = new();
        sesionService.RegistrarSesionConIngreso(sesion, detalle);

        consola.Ocupada = false;
        consola.HoraInicio = DateTime.MinValue;
        consola.TiempoJugado = TimeSpan.Zero;
        consola.TiempoObjetivo = TimeSpan.Zero;
        consola.TiempoLibre = false;
        _sessionCharges.Remove(consola.Id);
        _sesionesConErrorAlFinalizar.Remove(consola.Id);
        _sesiones.RemoveAll(item => item.Fin < DateTime.Now.AddDays(-30));
        _sesiones.Insert(0, sesion);
        ActualizarHistorial();

        return sesion;
    }

    private void EncolarResumenSesion(Sesion sesion)
    {
        _resumenesSesionesPendientes.Enqueue(sesion);
        if (_resumenSesionActivo)
        {
            return;
        }

        _resumenSesionActivo = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(MostrarSiguienteResumenSesion));
    }

    private void MostrarSiguienteResumenSesion()
    {
        if (_resumenesSesionesPendientes.Count == 0)
        {
            _resumenSesionActivo = false;
            return;
        }

        Sesion sesion = _resumenesSesionesPendientes.Dequeue();
        Window dialog = AppDialog.ShowNonModal(
            this,
            AppDialogType.Success,
            "// SESIÓN FINALIZADA",
            "RESUMEN DE LA SESIÓN",
            new[]
            {
                ("CONSOLA", sesion.Consola),
                ("TIEMPO JUGADO", sesion.TiempoJugado.ToString(@"hh\:mm\:ss"))
            },
            "TOTAL A COBRAR",
            sesion.Total.ToString("C"));
        dialog.Closed += (_, _) =>
        {
            _resumenSesionActivo = false;
            if (_resumenesSesionesPendientes.Count > 0)
            {
                _resumenSesionActivo = true;
                Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(MostrarSiguienteResumenSesion));
            }
        };
    }

    private void ProgramarErrorAlFinalizarSesion(string mensaje)
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            AppDialog.ShowNonModal(
                this,
                AppDialogType.Error,
                "// ERROR AL CERRAR SESIÓN",
                "NO SE PUDO GUARDAR LA SESIÓN",
                message: $"La consola sigue activa. Intenta detenerla manualmente para volver a guardar.\n{mensaje}")));
    }

    private void InicializarConsolas()
    {
        ConsolaService service = new();

        _consolas = service.ObtenerConsolas();

        CargarConsolas();
    }
    private void CargarNombreNegocio()
    {
        var configuracion = _configuracionService.Obtener();
        BrandLabel.Text = configuracion.NombreNegocio;
        txtNombreNegocio.Text = configuracion.NombreNegocio;
    }

    private void ActualizarDashboard()
    {
        int ocupadas =
            _consolas.Count(c => c.Ocupada);

        int libres =
            _consolas.Count(c => !c.Ocupada);

        txtOcupadas.Text =
            ocupadas.ToString();

        txtLibres.Text =
            libres.ToString();

        txtVentas.Text =
            $"${ObtenerVentasDelDia():F2}";

    }
    private void CargarHistorialSesiones()
    {
        SesionService sesionService = new();
        _sesiones = sesionService.ObtenerUltimos30Dias();
        ActualizarHistorial();
    }

    private void ActualizarHistorial()
    {
        dgHistorial.ItemsSource = null;

        dgHistorial.ItemsSource = _sesiones;
    }
    private void MostrarResumen()
    {
        string resumen = "";

        foreach (var sesion in _sesiones)
        {
            resumen +=
                $"{sesion.Consola}  " +
                $"{sesion.Total:C}\n";
        }

        if (resumen == "")
        {
            resumen = "Sin sesiones aún";
        }

        AppDialog.Show(
            this,
            AppDialogType.Information,
            "// HISTORIAL DE HOY",
            "RESUMEN DE SESIONES",
            resumen);
    }
    private decimal ObtenerVentasDelDia()
    {
        return _cajaService.ObtenerIngresos(DateTime.Today);
    }

    private decimal ObtenerIngresos()
    {
        return _cajaService.ObtenerIngresos();
    }

    private decimal ObtenerGastos()
    {
        return _cajaService.ObtenerGastos();
    }

    private decimal ObtenerGanancia()
    {
        return ObtenerIngresos()
             - ObtenerGastos();
    }

    private void RegistrarGastoPrueba()
    {
        _cajaService.RegistrarGasto(
            "PROVEEDOR",
            "Compra Coca-Cola",
            150);
    }

    private void VenderProducto(
    Producto producto,
    int cantidad)
    {
        if (producto.Stock < cantidad)
        {
            AppDialog.Show(
                this,
                AppDialogType.Warning,
                "// INVENTARIO",
                "STOCK INSUFICIENTE",
                "No hay suficiente stock.");

            return;
        }

        producto.Stock -= cantidad;

        decimal total =
            producto.PrecioVenta * cantidad;

        _cajaService.RegistrarIngreso(
    "PRODUCTO",
    producto.Nombre,
    total);

    }
    private void AbrirInventario()
    {
        InventarioWindow ventana = new();

        ventana.ShowDialog();
    }
    private void btnInventario_Click(
    object sender,
    RoutedEventArgs e)
    {
        AbrirInventario();
    }

    

    private void btnRegistrarVenta_Click(
        object sender,
        RoutedEventArgs e)
    {
        RegistrarVentaWindow ventana = new();
        ventana.Owner = this;

        if (ventana.ShowDialog() == true && ventana.VentaRegistrada is VentaProducto venta)
        {
            ActualizarDashboard();

            AppDialog.Show(
                this,
                AppDialogType.Success,
                "// VENTA REGISTRADA",
                "VENTA COMPLETADA",
                new[]
                {
                    ("PRODUCTO", venta.Producto.Nombre),
                    ("PROVEEDOR", venta.Producto.Proveedor),
                    ("CANTIDAD", venta.Cantidad.ToString()),
                    ("PRECIO UNITARIO", venta.Producto.PrecioVenta.ToString("C"))
                },
                "TOTAL",
                venta.Total.ToString("C"));
        }
    }

    private void AplicarPermisos()
    {
        if (_usuario.Rol == "Empleado")
        {
            btnUsuarios.Visibility =
                Visibility.Collapsed;

            btnReportes.Visibility =
                Visibility.Collapsed;

            btnConfiguracion.Visibility =
                Visibility.Collapsed;
        }
    }
    private void btnUsuarios_Click(
    object sender,
    RoutedEventArgs e)
    {
        UsuariosWindow ventana = new();

        ventana.ShowDialog();
    }

    private void btnConfiguracion_Click(
        object sender,
        RoutedEventArgs e)
    {
        ConfiguracionWindow ventana = new()
        {
            Owner = this
        };

        if (ventana.ShowDialog() == true)
        {
            CargarNombreNegocio();
        }
    }
/*
    private void btnGastos_Click(
        object sender,
        RoutedEventArgs e)
    {
        GastoExtraWindow ventana = new();
        ventana.Owner = this;

        if (ventana.ShowDialog() == true)
        {
            ActualizarDashboard();
        }
    }
*/
    private void dgHistorial_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {

    }
    private void btnAdministrarConsolas_Click(
    object sender,
    RoutedEventArgs e)
    {
        AdministrarConsolasWindow ventana =
            new();

        ventana.ShowDialog();

        InicializarConsolas();
    }
    private void btnGastos_Click(
        object sender,
        RoutedEventArgs e)
    {
        GastoExtraWindow ventana =
            new();

        ventana.ShowDialog();
    }

    private void btnReportes_Click(
      object sender,
      RoutedEventArgs e)
    {
        ReportesWindow ventana =
            new();

        ventana.ShowDialog();
    }

    private void btnHistorial_Click(
     object sender,
     RoutedEventArgs e)
    {
        HistorialWindow ventana =
            new();

        ventana.ShowDialog();
    }
    private void btnSalir_Click(
    object sender,
    RoutedEventArgs e)
    {
        bool confirmar = AppDialog.Confirm(
            this,
            "// CONFIRMAR ACCIÓN",
            "SALIR DE CHRONOPLAY",
            "¿Desea salir de ChronoPlay?",
            "Salir");

        if (confirmar)
        {
            Application.Current.Shutdown();
        }
    }
    private void btnCaja_Click(
    object sender,
    RoutedEventArgs e)
    {
        CorteCajaWindow ventana = new();

        ventana.ShowDialog();
    }

    private static decimal CalcularMonto(TimeSpan tiempo, decimal precioHora) =>
        SessionClock.CalculateCharge(tiempo, precioHora);

    private sealed class SessionChargeState
    {
        private readonly List<string> _tramos = new();
        private decimal _montoPrevio;
        private TimeSpan _inicioTramo;

        public DateTime InicioSesion { get; }
        public TimeSpan TiempoAcumulado { get; private set; }
        public decimal PrecioControlExtra { get; }
        public int ControlesExtraSeleccionados { get; private set; }
        public bool TieneTransferencias => _tramos.Count > 0;
        public bool DebeMostrarDesglose => TieneTransferencias || ControlesExtraSeleccionados > 0;

        public SessionChargeState(DateTime inicioSesion, int controlesExtra, decimal precioControlExtra)
        {
            InicioSesion = inicioSesion;
            ControlesExtraSeleccionados = controlesExtra;
            PrecioControlExtra = precioControlExtra;
        }

        public void ActualizarControlesExtra(int cantidad)
        {
            if (cantidad is < 0 or > 3)
            {
                throw new ArgumentOutOfRangeException(nameof(cantidad));
            }

            ControlesExtraSeleccionados = cantidad;
        }

        public void CerrarTramo(string nombreConsola, TimeSpan tiempoAcumulado, decimal precioHora)
        {
            TimeSpan tiempoTramo = tiempoAcumulado - _inicioTramo;
            if (tiempoTramo < TimeSpan.Zero)
            {
                throw new InvalidOperationException("El tiempo acumulado de la sesión no puede retroceder.");
            }

            decimal montoTramo = CalcularMonto(tiempoTramo, precioHora);
            _montoPrevio = Math.Round(_montoPrevio + montoTramo, 2);
            _tramos.Add($"{nombreConsola}: {montoTramo:C2}");
            _inicioTramo = tiempoAcumulado;
            TiempoAcumulado = tiempoAcumulado;
        }

        public decimal CalcularTotal(TimeSpan tiempoAcumulado, decimal precioHora)
        {
            TimeSpan tiempoTramo = tiempoAcumulado - _inicioTramo;
            if (tiempoTramo < TimeSpan.Zero)
            {
                throw new InvalidOperationException("El tiempo acumulado de la sesión no puede retroceder.");
            }

            decimal montoControles = ControlesExtraSeleccionados * PrecioControlExtra;
            return Math.Round(_montoPrevio + CalcularMonto(tiempoTramo, precioHora) + montoControles, 2);
        }

        public string ObtenerDesglose(string nombreConsola, TimeSpan tiempoAcumulado, decimal precioHora)
        {
            TimeSpan tiempoTramo = tiempoAcumulado - _inicioTramo;
            if (tiempoTramo < TimeSpan.Zero)
            {
                throw new InvalidOperationException("El tiempo acumulado de la sesión no puede retroceder.");
            }

            string tiempo = _tramos.Count > 0
                ? string.Join(" + ", _tramos.Append($"{nombreConsola}: {CalcularMonto(tiempoTramo, precioHora):C2}"))
                : $"Tiempo: {CalcularMonto(tiempoTramo, precioHora):C2}";
            return ControlesExtraSeleccionados > 0
                ? $"{tiempo} + Controles: {ControlesExtraSeleccionados * PrecioControlExtra:C2}"
                : tiempo;
        }
    }
}