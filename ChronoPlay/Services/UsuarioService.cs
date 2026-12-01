using ChronoPlay.Data;
using ChronoPlay.Models;
using Microsoft.EntityFrameworkCore;

namespace ChronoPlay.Services;

public class UsuarioService
{
    private readonly DbContextOptions<ChronoPlayDbContext>? _options;

    public UsuarioService()
    {
    }

    internal UsuarioService(DbContextOptions<ChronoPlayDbContext> options)
    {
        _options = options;
    }

    public List<Usuario> ObtenerTodos()
    {
        using ChronoPlayDbContext db = CrearContexto();

        return db.Usuarios.ToList();
    }

    public void Agregar(Usuario usuario)
    {
        using ChronoPlayDbContext db = CrearContexto();

        usuario.Password = PasswordService.Hash(usuario.Password);
        db.Usuarios.Add(usuario);
        db.SaveChanges();
    }

    public void Actualizar(Usuario usuario)
    {
        using ChronoPlayDbContext db = CrearContexto();
        Usuario? storedUser = db.Usuarios.FirstOrDefault(existing => existing.Id == usuario.Id);
        if (storedUser is null)
        {
            throw new InvalidOperationException("No se encontró el usuario que se intentó actualizar.");
        }

        storedUser.Nombre = usuario.Nombre;
        storedUser.UsuarioLogin = usuario.UsuarioLogin;
        storedUser.Rol = usuario.Rol;
        storedUser.Activo = usuario.Activo;
        storedUser.FechaCreacion = usuario.FechaCreacion;
        if (!string.IsNullOrEmpty(usuario.Password))
        {
            storedUser.Password = PasswordService.Hash(usuario.Password);
        }

        db.SaveChanges();
    }

    public void Activar(int id)
    {
        using ChronoPlayDbContext db = CrearContexto();

        var usuario = db.Usuarios.FirstOrDefault(user => user.Id == id);
        if (usuario != null)
        {
            usuario.Activo = true;
            db.SaveChanges();
        }
    }

    public void Desactivar(int id)
    {
        using ChronoPlayDbContext db = CrearContexto();

        var usuario = db.Usuarios.FirstOrDefault(user => user.Id == id);
        if (usuario != null)
        {
            usuario.Activo = false;
            db.SaveChanges();
        }
    }

    private ChronoPlayDbContext CrearContexto() =>
        _options is null ? new ChronoPlayDbContext() : new ChronoPlayDbContext(_options);
}