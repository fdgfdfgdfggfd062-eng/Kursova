using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;

public static class AppHelpers
{
    private static readonly Regex UsernameRegex = new("^[a-zA-Z0-9_.]{3,24}$", RegexOptions.Compiled);

    public static string NormalizePhone(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            throw new ArgumentException("Телефон не вказаний.");
        }

        var digits = new string(input.Where(char.IsDigit).ToArray());

        if (digits.Length == 9)
        {
            digits = "380" + digits;
        }
        else if (digits.Length == 10 && digits.StartsWith("0"))
        {
            digits = "38" + digits;
        }
        else if (digits.Length == 12 && digits.StartsWith("380"))
        {
            // already normalized digits
        }
        else
        {
            throw new ArgumentException("Телефон повинен бути у форматі +380XXXXXXXXX.");
        }

        return "+" + digits;
    }

    public static string MaskPhone(string phone)
    {
        var digits = new string(phone.Where(char.IsDigit).ToArray());
        if (digits.Length < 4)
        {
            return phone;
        }

        var tail = digits[^2..];
        return $"+{digits[..3]}•••••••{tail}";
    }

    public static bool IsValidPassword(string value) =>
        !string.IsNullOrWhiteSpace(value) && value.Length >= 8;

    public static bool IsValidUsername(string value) =>
        !string.IsNullOrWhiteSpace(value) &&
        UsernameRegex.IsMatch(value);

    public static string ComputeSha256(string value) =>
        Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    public static (string Hash, string Salt) HashPassword(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, 100_000, HashAlgorithmName.SHA256, 32);

        return (Convert.ToBase64String(hash), Convert.ToBase64String(salt));
    }

    public static bool VerifyPassword(string password, string storedHash, string storedSalt)
    {
        var saltBytes = Convert.FromBase64String(storedSalt);
        var actualHash = Rfc2898DeriveBytes.Pbkdf2(password, saltBytes, 100_000, HashAlgorithmName.SHA256, 32);
        var expectedHash = Convert.FromBase64String(storedHash);

        return CryptographicOperations.FixedTimeEquals(actualHash, expectedHash);
    }

    public static async Task<string> GenerateUniqueUsernameAsync(AppDbContext db)
    {
        for (var i = 0; i < 50; i++)
        {
            var candidate = "user" + RandomNumberGenerator.GetInt32(100000, 999999);
            var exists = await db.Users.AnyAsync(u => u.Username == candidate);
            if (!exists)
            {
                return candidate;
            }
        }

        return "user" + Guid.NewGuid().ToString("N")[..8];
    }
}
