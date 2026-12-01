using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using ChronoPlay.Data;

namespace ChronoPlay.Services;

public static class PasswordService
{
    private const int Iterations = 600_000;
    private const int SaltSize = 16;
    private const int HashSize = 32;
    private const string FormatPrefix = "PBKDF2-SHA256$";

    public static string Hash(string password)
    {
        ArgumentNullException.ThrowIfNull(password);

        byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
        byte[] derivedKey = Rfc2898DeriveBytes.Pbkdf2(
            password,
            salt,
            Iterations,
            HashAlgorithmName.SHA256,
            HashSize);

        try
        {
            return string.Join(
                '$',
                "PBKDF2-SHA256",
                Iterations.ToString(CultureInfo.InvariantCulture),
                Convert.ToBase64String(salt),
                Convert.ToBase64String(derivedKey));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(derivedKey);
        }
    }

    public static bool Verify(string password, string storedValue)
    {
        ArgumentNullException.ThrowIfNull(password);

        if (!TryParse(storedValue, out byte[]? salt, out byte[]? expectedHash))
        {
            return false;
        }

        byte[] actualHash = Rfc2898DeriveBytes.Pbkdf2(
            password,
            salt,
            Iterations,
            HashAlgorithmName.SHA256,
            HashSize);

        try
        {
            return CryptographicOperations.FixedTimeEquals(actualHash, expectedHash);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(actualHash);
            CryptographicOperations.ZeroMemory(expectedHash);
        }
    }

    public static int MigrateLegacyPasswords(ChronoPlayDbContext db)
    {
        ArgumentNullException.ThrowIfNull(db);

        List<Models.Usuario> users = db.Usuarios.ToList();
        int migratedCount = 0;

        foreach (Models.Usuario user in users)
        {
            if (user.Password.StartsWith(FormatPrefix, StringComparison.Ordinal))
            {
                if (!TryParse(user.Password, out _, out _))
                {
                    throw new InvalidDataException("Se encontró un hash de contraseña inválido; no se modificaron los usuarios.");
                }

                continue;
            }

            user.Password = Hash(user.Password);
            migratedCount++;
        }

        if (migratedCount > 0)
        {
            db.SaveChanges();
        }

        return migratedCount;
    }

    private static bool TryParse(
        string? storedValue,
        out byte[] salt,
        out byte[] expectedHash)
    {
        salt = [];
        expectedHash = [];

        if (storedValue is null)
        {
            return false;
        }

        string[] parts = storedValue.Split('$');
        if (parts.Length != 4 ||
            !string.Equals(parts[0], "PBKDF2-SHA256", StringComparison.Ordinal) ||
            !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int iterations) ||
            iterations != Iterations)
        {
            return false;
        }

        try
        {
            salt = Convert.FromBase64String(parts[2]);
            expectedHash = Convert.FromBase64String(parts[3]);
        }
        catch (FormatException)
        {
            return false;
        }

        return salt.Length == SaltSize && expectedHash.Length == HashSize;
    }
}
