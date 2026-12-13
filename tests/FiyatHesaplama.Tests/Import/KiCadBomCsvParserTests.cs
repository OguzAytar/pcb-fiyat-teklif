using FiyatHesaplama.Core.Bom;

namespace FiyatHesaplama.Tests.Import;

public class KiCadBomCsvParserTests
{
    /// <summary>Gerçek KiCad (Türkçe arayüz) çıktısından kesit: noktalı virgül, tırnak, satır sonunda fazladan ';'.</summary>
    private const string TurkishCsv =
        "﻿\"Id\";\"Tasarımcı\";\"Ayak izi\";\"Miktar\";\"Tasarım\";\"Tedarikçi ve hakem\";\r\n" +
        "1;\"BZ1\";\"MagneticBuzzer_StarMicronics_TMB\";1;\"Buzzer\";;;\r\n" +
        "2;\"C1, C3\";\"CP_Elec_5x5.4\";2;\"10uF\";;;\r\n" +
        "3;\"C2\";\"C_1206_3216Metric_Pad1.33x1.80mm_HandSolder\";1;\"0.33uF\";;;\r\n";

    [Fact]
    public void TurkceBaslik_Okunur()
    {
        var r = KiCadBomCsvParser.Parse(TurkishCsv);

        Assert.Empty(r.Warnings);
        Assert.Equal(3, r.Lines.Count);
        var c = r.Lines[1];
        Assert.Equal(("2", "C1, C3", "10uF", "CP_Elec_5x5.4", 2), (c.Number, c.Ref, c.Value, c.Footprint, c.QuantityPerBoard));
        Assert.Equal("C_1206", PartKey.PackageFromFootprint(r.Lines[2].Footprint));
    }

    [Fact]
    public void IngilizceBaslik_VirgulAyrac_KacisliTirnak()
    {
        const string csv =
            "\"Id\",\"Designator\",\"Footprint\",\"Quantity\",\"Designation\"\n" +
            "1,\"R1, R2, R3\",\"R_0805_2012Metric\",3,\"10K\"\n" +
            "2,\"J1\",\"Conn\",1,\"Header \"\"2x5\"\"\"\n";

        var r = KiCadBomCsvParser.Parse(csv);

        Assert.Equal(2, r.Lines.Count);
        Assert.Equal("R1, R2, R3", r.Lines[0].Ref);
        Assert.Equal("Header \"2x5\"", r.Lines[1].Value);
    }

    [Fact]
    public void AdetYoksa_RefSayisiKullanilir()
    {
        var r = KiCadBomCsvParser.Parse("Ref;Value;Footprint\n\"C1, C2, C3\";100nF;C_0805_2012Metric\n");
        Assert.Equal(3, Assert.Single(r.Lines).QuantityPerBoard);
    }

    [Fact]
    public void GecersizAdet_UyariVeRefSayisi()
    {
        var r = KiCadBomCsvParser.Parse("Ref;Value;Qty\n\"R1, R2\";1k;iki\n");
        Assert.Equal(2, Assert.Single(r.Lines).QuantityPerBoard);
        Assert.Contains(r.Warnings, w => w.Contains("adet okunamadı"));
        Assert.Contains(r.Warnings, w => w.Contains("Ayak izi"));   // bu örnekte ayak izi sütunu yok
    }

    [Fact]
    public void BaslikTanınmazsa_Uyari()
    {
        var r = KiCadBomCsvParser.Parse("a;b;c\n1;2;3\n");
        Assert.Empty(r.Lines);
        Assert.NotEmpty(r.Warnings);
    }
}
