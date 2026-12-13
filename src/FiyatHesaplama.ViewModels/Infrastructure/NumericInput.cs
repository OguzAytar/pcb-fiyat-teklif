using CommunityToolkit.Mvvm.ComponentModel;
using FiyatHesaplama.Core.Formatting;

namespace FiyatHesaplama.ViewModels.Infrastructure;

public enum NumericKind
{
    /// <summary>Para, 2 ondalık gösterim (1.500,00).</summary>
    Money,

    /// <summary>Yüzde: kullanıcı 80 yazar, değer 0,80 olur. "%80" de kabul edilir.</summary>
    Percent,

    /// <summary>Kur / hassas sayı, 3 ondalık. Binlik ayracı kabul edilmez ("51.097" hata verir).</summary>
    Rate,

    /// <summary>Tam sayı (adet).</summary>
    Integer,

    /// <summary>Genel ondalık (ör. USD fiyat), gereksiz sıfırlar gösterilmez.</summary>
    Number,
}

/// <summary>
/// Bir sayısal giriş alanı: metin ↔ değer dönüşümü, tr-TR ayrıştırma ve hata durumu (prompt.md bölüm 9).
/// <para>
/// Kullanıcı yazarken metin yeniden biçimlendirilmez (imleç kaymasın diye); değer anında ayrıştırılır.
/// <see cref="Edited"/> yalnızca kullanıcı metni değiştirdiğinde tetiklenir, <see cref="Show"/> ile
/// programdan yapılan güncellemeler tetiklemez. Böylece "hesapla → göster → tekrar hesapla" döngüsü oluşmaz.
/// </para>
/// Arayüz bağımsızdır: View yalnızca <see cref="Text"/>, <see cref="Error"/> ve <see cref="IsReadOnly"/>'ye bağlanır.
/// </summary>
public sealed partial class NumericInput : ObservableObject
{
    private bool _isUpdatingFromCode;
    private string? _parseError;
    private string? _domainError;

    public NumericInput(NumericKind kind, decimal? initial = null, bool allowEmpty = false)
    {
        Kind = kind;
        AllowEmpty = allowEmpty;
        Show(initial);
    }

    public NumericKind Kind { get; }

    /// <summary>Boş bırakılabilir mi (ör. "Malzeme kargosu (elle)": boş = kural uygulanır).</summary>
    public bool AllowEmpty { get; }

    /// <summary>Kullanıcı yazdığında tetiklenir (program güncellemelerinde tetiklenmez).</summary>
    public event EventHandler? Edited;

    [ObservableProperty]
    private string _text = "";

    /// <summary>Son geçerli değer. Metin geçersizse son geçerli değer korunur; boşsa null.</summary>
    [ObservableProperty]
    private decimal? _value;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _error;

    [ObservableProperty]
    private bool _isReadOnly;

    public bool HasError => Error is not null;

    /// <summary>Metin geçerli bir sayı mı (veya izinli boşluk)?</summary>
    public bool IsValid => _parseError is null;

    /// <summary>Değeri programdan gösterir; <see cref="Edited"/> tetiklenmez, ayrıştırma hatası temizlenir.</summary>
    public void Show(decimal? value)
    {
        _isUpdatingFromCode = true;
        try
        {
            Value = value;
            Text = Format(value);
            _parseError = null;
            UpdateError();
        }
        finally
        {
            _isUpdatingFromCode = false;
        }
    }

    /// <summary>Alan odaktan çıkınca çağrılır: geçerli değeri düzgün biçimde yeniden yazar ("1500" → "1.500,00").</summary>
    public void Normalize()
    {
        if (IsValid) Show(Value);
    }

    /// <summary>Hesap katmanından gelen hata/uyarı (ör. "Adet 0'dan büyük olmalı."). null = temizle.</summary>
    public void SetDomainError(string? message)
    {
        _domainError = message;
        UpdateError();
    }

    partial void OnTextChanged(string value)
    {
        if (_isUpdatingFromCode) return;

        if (TryParse(value, out var parsed, out var error))
        {
            _parseError = null;
            Value = parsed;
        }
        else
        {
            _parseError = error;
        }

        UpdateError();
        Edited?.Invoke(this, EventArgs.Empty);
    }

    private void UpdateError() => Error = _parseError ?? _domainError;

    private bool TryParse(string text, out decimal? value, out string? error)
    {
        value = null;
        error = null;

        if (string.IsNullOrWhiteSpace(text))
        {
            if (AllowEmpty) return true;
            error = "Değer girilmeli.";
            return false;
        }

        if (!TrFormat.TryParseDecimal(text, out var number, allowThousands: Kind != NumericKind.Rate))
        {
            error = Kind == NumericKind.Rate && text.Contains('.')
                ? "Ondalık ayracı virgül olmalı (ör. 51,097)."
                : "Geçerli bir sayı değil.";
            return false;
        }

        switch (Kind)
        {
            case NumericKind.Percent:
                // "80" → 0,80;  "%80" → TrFormat zaten 0,80 döndürür.
                value = text.Contains('%') ? number : number / 100m;
                return true;
            case NumericKind.Integer when number != decimal.Truncate(number):
                error = "Tam sayı olmalı.";
                return false;
            default:
                value = number;
                return true;
        }
    }

    private string Format(decimal? value)
    {
        if (value is not { } v) return "";
        var c = TrFormat.Culture;
        return Kind switch
        {
            NumericKind.Money => TrFormat.Round(v).ToString("#,##0.00", c),
            NumericKind.Percent => (v * 100m).ToString("0.####", c),
            NumericKind.Rate => v.ToString("0.000####", c),
            NumericKind.Integer => v.ToString("0", c),
            _ => v.ToString("0.########", c),
        };
    }
}
