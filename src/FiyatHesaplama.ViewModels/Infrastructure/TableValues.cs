using System.Collections;
using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using FiyatHesaplama.Core.Formatting;

namespace FiyatHesaplama.ViewModels.Infrastructure;

/// <summary>
/// Tablo satırından sütun değerini okur: "Value", "UnitPrice.Text", "Cells[2]" gibi bağlama yolları.
/// Tablo filtresi, araması, sıralaması ve panoya kopyalama ekranda olmayan (sanallaştırılmış) satırların da
/// değerine ihtiyaç duyar; bu yüzden hücreden değil doğrudan satır nesnesinden okunur.
/// </summary>
public static partial class ValuePath
{
    private readonly record struct Segment(string Name, string? Index);

    private static readonly ConcurrentDictionary<string, Segment[]> Parsed = new();
    private static readonly ConcurrentDictionary<(Type, string), PropertyInfo?> Properties = new();

    /// <summary>Yol çözülemezse (özellik yok, ara değer null, dizin dışı) null döner; istisna atmaz.</summary>
    public static object? Get(object? item, string? path)
    {
        if (item is null || string.IsNullOrEmpty(path) || path == ".") return item;
        var current = item;
        foreach (var segment in Parsed.GetOrAdd(path, Parse))
        {
            if (segment.Name.Length > 0) current = Property(current, segment.Name);
            if (current is not null && segment.Index is not null) current = Indexed(current, segment.Index);
            if (current is null) return null;
        }
        return current;
    }

    private static Segment[] Parse(string path) =>
        [.. path.Split('.', StringSplitOptions.RemoveEmptyEntries).Select(part =>
        {
            var match = SegmentPattern().Match(part.Trim());
            return match.Success
                ? new Segment(match.Groups[1].Value, match.Groups[2].Success ? match.Groups[2].Value : null)
                : new Segment(part.Trim(), null);
        })];

    private static object? Property(object target, string name)
    {
        var property = Properties.GetOrAdd((target.GetType(), name),
            static key => key.Item1.GetProperty(key.Item2, BindingFlags.Public | BindingFlags.Instance));
        try
        {
            return property?.GetValue(target);
        }
        catch (TargetInvocationException)
        {
            return null;
        }
    }

    private static object? Indexed(object target, string index)
    {
        if (int.TryParse(index, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i))
        {
            if (target is IList list) return i >= 0 && i < list.Count ? list[i] : null;
            if (target is IEnumerable sequence and not string and not IDictionary) return sequence.Cast<object?>().ElementAtOrDefault(i);
        }
        if (target is IDictionary dictionary) return dictionary.Contains(index) ? dictionary[index] : null;
        return null;
    }

    [GeneratedRegex(@"^([^\[\]]*)(?:\[([^\]]*)\])?$")]
    private static partial Regex SegmentPattern();
}

/// <summary>
/// Tablo sütunlarını "insanın beklediği" sırada karşılaştırır. Hücrelerin çoğu biçimlenmiş metindir
/// ("1.234,56", "%80,0", "13.12.2026", "10K"); düz metin sıralaması 100'ü 20'den önce, 31.01'i 05.02'den sonra koyar.
/// Sıra: boş &lt; sayı &lt; tarih &lt; metin (rakam öbekleri sayı olarak: "R2" &lt; "R10"). Türkçe harf sırası kullanılır.
/// </summary>
public sealed partial class TableValueComparer : IComparer, IComparer<object?>
{
    public static readonly TableValueComparer Instance = new();

    private static readonly CultureInfo Culture = TrFormat.Culture;

    private enum Kind { Empty, Number, Date, Text }

    private readonly record struct Key(Kind Kind, decimal Number, DateTime Date, string Text);

    public int Compare(object? x, object? y)
    {
        var a = Classify(x);
        var b = Classify(y);
        if (a.Kind != b.Kind) return a.Kind.CompareTo(b.Kind);
        return a.Kind switch
        {
            Kind.Number => a.Number.CompareTo(b.Number),
            Kind.Date => a.Date.CompareTo(b.Date),
            Kind.Text => Natural(a.Text, b.Text),
            _ => 0,
        };
    }

    private static Key Classify(object? value)
    {
        switch (value)
        {
            case null:
                return default;
            case string s:
                return ClassifyText(s);
            case bool flag:
                return new Key(Kind.Number, flag ? 1 : 0, default, "");
            case DateTime date:
                return new Key(Kind.Date, 0, date, "");
            case DateOnly date:
                return new Key(Kind.Date, 0, date.ToDateTime(TimeOnly.MinValue), "");
            case DateTimeOffset date:
                return new Key(Kind.Date, 0, date.UtcDateTime, "");
            case Enum e:
                return new Key(Kind.Number, Convert.ToDecimal(Convert.ToInt64(e, CultureInfo.InvariantCulture)), default, "");
            case sbyte or byte or short or ushort or int or uint or long or ulong or float or double or decimal:
                try
                {
                    return new Key(Kind.Number, Convert.ToDecimal(value, CultureInfo.InvariantCulture), default, "");
                }
                catch (OverflowException)
                {
                    return ClassifyText(Convert.ToString(value, Culture) ?? "");
                }
            default:
                return ClassifyText(Convert.ToString(value, Culture) ?? "");
        }
    }

    private static Key ClassifyText(string text)
    {
        var s = text.Trim();
        if (s.Length == 0) return default;
        if (TryNumber(s, out var number)) return new Key(Kind.Number, number, default, "");
        if (DatePattern().IsMatch(s) && DateTime.TryParse(s, Culture, DateTimeStyles.None, out var date))
            return new Key(Kind.Date, 0, date, "");
        return new Key(Kind.Text, 0, default, s);
    }

    /// <summary>
    /// Uygulamanın yazdığı sayı biçimleri: "1.234,56", "0,0123", "(1.234,56)" (eksi), "%80,0", "12,5 TL", "3 adet" değil.
    /// "1.5" gibi nokta ondalıklı metinler (parça değeri olabilir) sayı sayılmaz.
    /// </summary>
    private static bool TryNumber(string s, out decimal number)
    {
        number = 0;
        var negative = false;
        if (s.Length > 2 && s[0] == '(' && s[^1] == ')')
        {
            negative = true;
            s = s[1..^1];
        }
        s = s.Replace("%", "").Replace("₺", "").Replace("$", "").Trim();
        if (s.EndsWith("TL", StringComparison.Ordinal)) s = s[..^2].TrimEnd();
        if (!NumberPattern().IsMatch(s)) return false;
        if (!decimal.TryParse(s, NumberStyles.Number, Culture, out number)) return false;
        if (negative) number = -number;
        return true;
    }

    /// <summary>Rakam öbeklerini sayı olarak karşılaştıran metin sırası: "R2" &lt; "R10", "4.7K" &lt; "10K".</summary>
    private static int Natural(string a, string b)
    {
        int i = 0, j = 0;
        while (i < a.Length && j < b.Length)
        {
            if (char.IsDigit(a[i]) && char.IsDigit(b[j]))
            {
                var startA = i;
                var startB = j;
                while (i < a.Length && char.IsDigit(a[i])) i++;
                while (j < b.Length && char.IsDigit(b[j])) j++;
                var digitsA = a.AsSpan(startA, i - startA).TrimStart('0');
                var digitsB = b.AsSpan(startB, j - startB).TrimStart('0');
                if (digitsA.Length != digitsB.Length) return digitsA.Length.CompareTo(digitsB.Length);
                var byDigits = digitsA.SequenceCompareTo(digitsB);
                if (byDigits != 0) return byDigits;
                continue;
            }
            var endA = i;
            var endB = j;
            while (endA < a.Length && !char.IsDigit(a[endA])) endA++;
            while (endB < b.Length && !char.IsDigit(b[endB])) endB++;
            // Bir taraf rakam, diğeri metinle başlıyorsa öbeklerden biri boştur: boş öbek (rakam) önce gelir.
            var byText = Culture.CompareInfo.Compare(a, i, endA - i, b, j, endB - j, CompareOptions.IgnoreCase);
            if (byText != 0) return byText;
            i = endA;
            j = endB;
        }
        var byLength = (a.Length - i).CompareTo(b.Length - j);
        return byLength != 0 ? byLength : Culture.CompareInfo.Compare(a, b, CompareOptions.None);
    }

    [GeneratedRegex(@"^[+-]?(\d{1,3}(\.\d{3})+|\d+)(,\d+)?$")]
    private static partial Regex NumberPattern();

    [GeneratedRegex(@"^\d{1,2}\.\d{1,2}\.\d{4}( \d{1,2}:\d{2}(:\d{2})?)?$")]
    private static partial Regex DatePattern();
}
