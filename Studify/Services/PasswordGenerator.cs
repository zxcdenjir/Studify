using System.Security.Cryptography;

namespace Studify.Services;

/// <summary>Генерация временных паролей, удовлетворяющих требованиям Identity по умолчанию.</summary>
public static class PasswordGenerator
{
    private const string Upper = "ABCDEFGHJKLMNPQRSTUVWXYZ";
    private const string Lower = "abcdefghijkmnopqrstuvwxyz";
    private const string Digits = "23456789";
    private const string Special = "!@#$%^&*";

    public static string Generate(int length = 14)
    {
        length = Math.Max(8, length);
        var all = Upper + Lower + Digits + Special;
        var chars = new char[length];
        chars[0] = Upper[RandomNumberGenerator.GetInt32(Upper.Length)];
        chars[1] = Lower[RandomNumberGenerator.GetInt32(Lower.Length)];
        chars[2] = Digits[RandomNumberGenerator.GetInt32(Digits.Length)];
        chars[3] = Special[RandomNumberGenerator.GetInt32(Special.Length)];
        for (var index = 4; index < chars.Length; index++)
        {
            chars[index] = all[RandomNumberGenerator.GetInt32(all.Length)];
        }

        for (var index = chars.Length - 1; index > 0; index--)
        {
            var swap = RandomNumberGenerator.GetInt32(index + 1);
            (chars[index], chars[swap]) = (chars[swap], chars[index]);
        }

        return new string(chars);
    }
}
