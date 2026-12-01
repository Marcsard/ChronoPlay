using ChronoPlay.Data;
using ChronoPlay.Models;
using Microsoft.EntityFrameworkCore;

namespace ChronoPlay.Services;

public class LoginService
{
    private readonly DbContextOptions<ChronoPlayDbContext>? _options;

    internal LoginService(DbContextOptions<ChronoPlayDbContext> options)
    {
        _options = options;
    }

    public LoginService()
    {
    }

    public Usuario? Login(
        string usuario,
        string password)
    {
        using ChronoPlayDbContext db = _options is null
            ? new ChronoPlayDbContext()
            : new ChronoPlayDbContext(_options);

        Usuario? account = db.Usuarios.FirstOrDefault(user =>
            user.UsuarioLogin == usuario && user.Activo);

        return account is not null && PasswordService.Verify(password, account.Password)
            ? account
            : null;
    }
}