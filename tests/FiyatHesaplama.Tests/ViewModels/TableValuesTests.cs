using FiyatHesaplama.ViewModels.Infrastructure;

namespace FiyatHesaplama.Tests.ViewModels;

/// <summary>Tabloların sıralama karşılaştırıcısı ve hücre değeri okuyucusu (DataGridPlus bunlara dayanır).</summary>
public class TableValuesTests
{
    private static string[] Sorted(params string[] values) =>
        [.. values.OrderBy(v => (object?)v, TableValueComparer.Instance)];

    [Fact]
    public void BicimlenmisSayilarSayiOlarakSiralanir() =>
        Assert.Equal(["(1.234,56)", "0,07365", "20", "100", "1.234,56"], Sorted("100", "1.234,56", "20", "(1.234,56)", "0,07365"));

    [Fact]
    public void YuzdeVeParaBirimiSayiSayilir() =>
        Assert.Equal(["%5,0", "%80,0", "150,00 TL", "1.000,00 TL"], Sorted("1.000,00 TL", "%80,0", "150,00 TL", "%5,0"));

    [Fact]
    public void TarihlerTakvimSirasindadir() =>
        Assert.Equal(["31.01.2026", "05.02.2026", "13.12.2026"], Sorted("13.12.2026", "31.01.2026", "05.02.2026"));

    [Fact]
    public void MetindekiRakamlarDogalSiradadir() =>
        Assert.Equal(["R2", "R10", "R100"], Sorted("R100", "R10", "R2"));

    [Fact]
    public void BosSayiTarihMetinSirasi() =>
        Assert.Equal(["", "5", "13.12.2026", "kod yok"], Sorted("kod yok", "13.12.2026", "5", ""));

    [Fact]
    public void TurkceHarfSirasi() =>
        Assert.Equal(["Cam", "Çam", "Dam"], Sorted("Dam", "Çam", "Cam"));

    [Fact]
    public void HamDegerlerDeKarsilastirilir()
    {
        var comparer = TableValueComparer.Instance;
        Assert.True(comparer.Compare(2m, 10) < 0);
        Assert.True(comparer.Compare(false, true) < 0);
        Assert.True(comparer.Compare(new DateTime(2026, 1, 31), new DateTime(2026, 2, 5)) < 0);
        Assert.True(comparer.Compare(null, 0) < 0);
        Assert.Equal(0, comparer.Compare(null, ""));
        Assert.Equal(0, comparer.Compare(3, "3"));
    }

    private sealed record Inner(string Text, int[] Numbers);

    private sealed record Outer(string Name, Inner? Child);

    [Fact]
    public void DegerYoluIcIceOzellikVeDiziOkur()
    {
        var item = new Outer("kart", new Inner("5", [7, 8, 9]));
        Assert.Equal("kart", ValuePath.Get(item, "Name"));
        Assert.Equal("5", ValuePath.Get(item, "Child.Text"));
        Assert.Equal(9, ValuePath.Get(item, "Child.Numbers[2]"));
    }

    [Fact]
    public void DegerYoluEksikteNullDoner()
    {
        var item = new Outer("kart", null);
        Assert.Null(ValuePath.Get(item, "Child.Text"));
        Assert.Null(ValuePath.Get(item, "Yok"));
        Assert.Null(ValuePath.Get(null, "Name"));
        Assert.Same(item, ValuePath.Get(item, ""));
    }
}
