using System.Globalization;

namespace FiyatHesaplama.Core.Models;

/// <summary>
/// Adet–fiyat tablosunun adet kademeleri (bölüm 15), ör. 5, 10, 20, 50, 100.
/// Değer eşitliği vardır: <see cref="Assumptions"/> record karşılaştırması (değişti mi?) doğru çalışsın.
/// </summary>
public sealed class QuantityTiers : IEquatable<QuantityTiers>
{
    private readonly int[] _values;

    public QuantityTiers(IEnumerable<int> values) =>
        _values = values.Where(v => v > 0).Distinct().Order().ToArray();

    public static QuantityTiers Default { get; } = new([5, 10, 20, 50, 100]);

    public IReadOnlyList<int> Values => _values;

    /// <summary>"5; 10; 20" biçimi (kayıt ve düzenleme metni).</summary>
    public override string ToString() => string.Join("; ", _values.Select(v => v.ToString(CultureInfo.InvariantCulture)));

    /// <summary>"5, 10; 20 50" gibi metni okur: noktalı virgül, virgül veya boşlukla ayrılmış pozitif tam sayılar.</summary>
    public static bool TryParse(string? text, out QuantityTiers tiers, out string? error)
    {
        tiers = Default;
        var parts = (text ?? "").Split([';', ',', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var values = new List<int>();
        foreach (var p in parts)
        {
            if (!int.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out var v) || v <= 0)
            {
                error = $"'{p}' geçerli bir adet değil (pozitif tam sayı olmalı).";
                return false;
            }
            values.Add(v);
        }
        if (values.Count == 0)
        {
            error = "En az bir adet kademesi girilmeli.";
            return false;
        }
        tiers = new QuantityTiers(values);
        error = null;
        return true;
    }

    public bool Equals(QuantityTiers? other) => other is not null && _values.SequenceEqual(other._values);

    public override bool Equals(object? obj) => Equals(obj as QuantityTiers);

    public override int GetHashCode() => _values.Aggregate(17, (h, v) => h * 31 + v);
}
