using System.Globalization;
using ChronoPlay.Data;
using ChronoPlay.Models;

namespace ChronoPlay.Services;

public class ConfiguracionService
{
    public const decimal PrecioControlExtraPredeterminado = 5m;

    public Configuracion Obtener()
    {
        using ChronoPlayDbContext db = new();

        Configuracion? config =
            db.Configuraciones.FirstOrDefault();

        if (config == null)
        {
            config = new Configuracion
            {
                NombreNegocio = string.Empty,
                RetencionHistorial = "30 días",
                SonidoAlarma = false
            };

            db.Configuraciones.Add(config);

            db.SaveChanges();
        }

        return config;
    }

    public decimal ObtenerPrecioControlExtra() =>
        LeerPrecioControlExtra(Obtener());

    public static decimal LeerPrecioControlExtra(Configuracion configuracion)
    {
        return decimal.TryParse(
            configuracion.ModoCobro,
            NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture,
            out decimal precio) && precio >= 0 && decimal.Round(precio, 2) == precio
                ? precio
                : PrecioControlExtraPredeterminado;
    }

    public void Guardar(
        Configuracion configuracion)
    {
        using ChronoPlayDbContext db = new();

        db.Configuraciones.Update(
            configuracion);

        db.SaveChanges();
    }
}