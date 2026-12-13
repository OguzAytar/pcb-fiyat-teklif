using System.Text.RegularExpressions;

namespace FiyatHesaplama.Core.Domain;

/// <summary>Revizyon adı önerisi (bölüm 19): sondaki sayı bir artırılır, basamak sayısı korunur.</summary>
public static partial class RevisionName
{
    /// <summary>"V03" → "V04", "rev9" → "rev10", "A" → "A2", "" → "V01".</summary>
    public static string Next(string? current)
    {
        var text = (current ?? "").Trim();
        if (text.Length == 0) return "V01";

        var match = TrailingNumber().Match(text);
        if (!match.Success) return text + "2";

        var digits = match.Groups[1].Value;
        var next = (long.Parse(digits, System.Globalization.CultureInfo.InvariantCulture) + 1)
            .ToString(System.Globalization.CultureInfo.InvariantCulture).PadLeft(digits.Length, '0');
        return text[..match.Index] + next;
    }

    [GeneratedRegex(@"(\d+)$")]
    private static partial Regex TrailingNumber();
}
