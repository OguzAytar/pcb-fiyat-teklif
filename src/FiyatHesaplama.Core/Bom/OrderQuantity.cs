namespace FiyatHesaplama.Core.Bom;

/// <summary>MOQ ve paket katına göre alınacak adet (prompt.md bölüm 13). Kademe seçimi (bölüm 17) de bunu kullanır.</summary>
public static class OrderQuantity
{
    /// <summary>
    /// Alınacak = Tavan( Maks(İhtiyaç, MOQ) / Kat ) × Kat;  İhtiyaç ≤ 0 ise 0.
    /// Örnek: ihtiyaç 3, MOQ 10, kat 4 → Maks(3,10)=10 → Tavan(10/4)=3 → 12.
    /// </summary>
    public static int RoundUp(int need, int minimumOrderQuantity, int orderMultiple)
    {
        if (need <= 0) return 0;
        var moq = Math.Max(1, minimumOrderQuantity);
        var multiple = Math.Max(1, orderMultiple);
        var target = Math.Max(need, moq);
        return (target + multiple - 1) / multiple * multiple;
    }
}
