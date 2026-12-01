using ChronoPlay.Data;
using ChronoPlay.Models;

namespace ChronoPlay.Services;

public class SesionService
{
    public List<Sesion> ObtenerUltimos30Dias()
    {
        using ChronoPlayDbContext db = new();

        DateTime fecha =
            DateTime.Now.AddDays(-30);

        return db.Sesiones
            .Where(x => x.Fin >= fecha)
            .OrderByDescending(x => x.Fin)
            .ToList();
    }

    public void RegistrarSesion(
        Sesion sesion)
    {
        using ChronoPlayDbContext db = new();

        db.Sesiones.Add(sesion);

        db.SaveChanges();
    }

    public void RegistrarSesionConIngreso(Sesion sesion, string? detalle = null)
    {
        using ChronoPlayDbContext db = new();
        using var transaction = db.Database.BeginTransaction();

        db.Sesiones.Add(sesion);
        db.SaveChanges();
        db.MovimientosCaja.Add(new MovimientoCaja
        {
            Fecha = sesion.Fin,
            Tipo = "CONSOLA",
            Concepto = detalle ?? sesion.Consola,
            Monto = sesion.Total,
            Naturaleza = "INGRESO",
            SesionId = sesion.Id
        });

        db.SaveChanges();
        transaction.Commit();
        HistorialChangeNotifier.Notify(sesion.Fin);
    }

    public void Eliminar(int id)
    {
        using ChronoPlayDbContext db = new();

        var sesion =
            db.Sesiones
              .FirstOrDefault(
                x => x.Id == id);

        if (sesion != null)
        {
            db.Sesiones.Remove(sesion);

            db.SaveChanges();
        }
    }

}