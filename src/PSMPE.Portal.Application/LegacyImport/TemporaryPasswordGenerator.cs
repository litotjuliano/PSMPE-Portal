using System.Security.Cryptography;

namespace PSMPE.Portal.Application.LegacyImport;

/// <summary>One-time passwords staff read to a member over the phone, e.g. "Kmt4-7Rqa-x9Pd".
/// No look-alike characters (0/O, 1/l/I, o). Always has an upper, a lower and a digit, so it meets
/// Identity's default policy (8+ chars, digit, upper, lower; non-alphanumeric not required).</summary>
public static class TemporaryPasswordGenerator
{
    private const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZabcdefghjkmnpqrstuvwxyz23456789";

    public static string Generate()
    {
        while (true)
        {
            var chars = new char[12];
            for (var i = 0; i < chars.Length; i++)
            {
                chars[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
            }

            var s = new string(chars);
            if (s.Any(char.IsUpper) && s.Any(char.IsLower) && s.Any(char.IsDigit))
            {
                return $"{s[..4]}-{s[4..8]}-{s[8..]}";
            }
        }
    }
}
