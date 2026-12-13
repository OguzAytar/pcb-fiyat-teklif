using FiyatHesaplama.Core.Abstractions;
using FiyatHesaplama.Core.Formatting;
using FiyatHesaplama.Core.Models;
using FiyatHesaplama.Core.Quotes;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace FiyatHesaplama.Interop.Pdf;

/// <summary>
/// Müşteri teklif PDF'i (prompt.md bölüm 11, 15) ve ürün fiyat özeti (bölüm 9), QuestPDF ile.
/// Yalnızca <see cref="QuoteDocument"/> okur; o modelde maliyet/kâr olmadığı için PDF'e sızamaz.
/// <para>Lisans: QuestPDF Community (yıllık geliri 1 milyon USD altındaki şirketler için ücretsiz).</para>
/// </summary>
public sealed class QuestPdfQuoteWriter : IQuotePdfWriter
{
    private static readonly string Accent = Colors.Blue.Darken3;
    private static readonly string Muted = Colors.Grey.Darken1;
    private static readonly string Rule = Colors.Grey.Lighten2;
    private const int MaxFixedTierColumns = 7;

    static QuestPdfQuoteWriter() => QuestPDF.Settings.License = LicenseType.Community;

    public void Write(QuoteDocument document, CompanyProfile company, string path) =>
        Build(document, company).GeneratePdf(path);

    /// <summary>PDF baytları (testler ve önizleme için).</summary>
    public byte[] Render(QuoteDocument document, CompanyProfile company) => Build(document, company).GeneratePdf();

    private static Document Build(QuoteDocument doc, CompanyProfile company) => Document.Create(container =>
        container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(1.6f, Unit.Centimetre);
            page.DefaultTextStyle(t => t.FontSize(9).FontColor(Colors.Grey.Darken4));

            page.Header().Element(c => Header(c, doc, company));
            page.Content().PaddingVertical(12).Element(c => Content(c, doc, company));
            page.Footer().AlignCenter().Text(t =>
            {
                t.DefaultTextStyle(s => s.FontSize(8).FontColor(Muted));
                if (doc.Number.Length > 0) t.Span($"{doc.Number} · ");
                t.Span("Sayfa ");
                t.CurrentPageNumber();
                t.Span(" / ");
                t.TotalPages();
            });
        }));

    // ------------------------------------------------------------ başlık

    private static void Header(IContainer container, QuoteDocument doc, CompanyProfile company) =>
        container.BorderBottom(1.5f).BorderColor(Accent).PaddingBottom(8).Row(row =>
        {
            row.RelativeItem().Column(col =>
            {
                if (company.Name.Length > 0) col.Item().Text(company.Name).FontSize(14).Bold();
                foreach (var line in Lines(company.Address, company.Contact, company.TaxInfo))
                    col.Item().Text(line).FontSize(8).FontColor(Muted);
            });

            row.ConstantItem(190).AlignRight().Column(col =>
            {
                col.Item().AlignRight().Text(doc.Title).FontSize(20).Bold().FontColor(Accent);
                if (doc.Number.Length > 0) Field(col, "Teklif no", doc.Number);
                Field(col, "Tarih", Date(doc.Date));
                if (doc.ValidUntil is { } valid) Field(col, "Geçerlilik", Date(valid));
            });
        });

    private static void Field(ColumnDescriptor col, string label, string value) =>
        col.Item().AlignRight().Text(t =>
        {
            t.Span(label + ": ").FontColor(Muted);
            t.Span(value).SemiBold();
        });

    // ------------------------------------------------------------ gövde

    private static void Content(IContainer container, QuoteDocument doc, CompanyProfile company) =>
        container.Column(col =>
        {
            col.Spacing(10);

            if (doc.Customer.Length > 0)
                col.Item().Text(t =>
                {
                    t.Span("Sayın ").FontColor(Muted);
                    t.Span(doc.Customer).FontSize(11).SemiBold();
                });

            col.Item().Element(c => LinesTable(c, doc));
            col.Item().AlignRight().Width(250).Element(c => Totals(c, doc));

            if (doc.Note.Trim().Length > 0)
                col.Item().PaddingTop(6).Column(n =>
                {
                    n.Item().Text("Not").SemiBold();
                    n.Item().Text(doc.Note.Trim());
                });

            if (company.QuoteFooter.Trim().Length > 0)
                col.Item().PaddingTop(6).BorderTop(0.5f).BorderColor(Rule).PaddingTop(6)
                    .Text(company.QuoteFooter.Trim()).FontSize(8).FontColor(Muted);

            col.Item().Text("Fiyatlar Türk lirasıdır.").FontSize(8).FontColor(Muted);
        });

    private static void LinesTable(IContainer container, QuoteDocument doc)
    {
        var discountColumns = doc.HasLineDiscount;
        var columnCount = discountColumns ? 7 : 5;

        container.Table(table =>
        {
            table.ColumnsDefinition(c =>
            {
                c.ConstantColumn(22);
                c.RelativeColumn(5);
                c.ConstantColumn(42);
                c.RelativeColumn(2);
                if (discountColumns)
                {
                    c.RelativeColumn(1.3f);
                    c.RelativeColumn(2);
                }
                c.RelativeColumn(2.2f);
            });

            table.Header(h =>
            {
                HeaderCell(h.Cell(), "#");
                HeaderCell(h.Cell(), "Ürün");
                HeaderCell(h.Cell(), "Adet", right: true);
                HeaderCell(h.Cell(), "Birim fiyat\n(KDV dahil)", right: true);
                if (discountColumns)
                {
                    HeaderCell(h.Cell(), "İskonto", right: true);
                    HeaderCell(h.Cell(), "İskontolu\nbirim fiyat", right: true);
                }
                HeaderCell(h.Cell(), "Tutar\n(KDV dahil)", right: true);
            });

            foreach (var line in doc.Lines)
            {
                var hasTiers = line.Tiers.Count > 0;
                BodyCell(table.Cell(), hasTiers).Text(line.No.ToString(TrFormat.Culture)).FontColor(Muted);
                BodyCell(table.Cell(), hasTiers).Column(c =>
                {
                    c.Item().Text(line.ProductName).SemiBold();
                    if (line.Note.Trim().Length > 0) c.Item().Text(line.Note.Trim()).FontSize(8).FontColor(Muted);
                });
                BodyCell(table.Cell(), hasTiers).AlignRight().Text(line.Quantity.ToString("#,##0", TrFormat.Culture));
                BodyCell(table.Cell(), hasTiers).AlignRight().Text(TrFormat.Money(line.UnitPriceInclVat));
                if (discountColumns)
                {
                    BodyCell(table.Cell(), hasTiers).AlignRight().Text(line.HasDiscount ? TrFormat.Percent(line.DiscountPercent) : "—");
                    BodyCell(table.Cell(), hasTiers).AlignRight().Text(TrFormat.Money(line.DiscountedUnitPrice));
                }
                BodyCell(table.Cell(), hasTiers).AlignRight().Text(TrFormat.Money(line.LineTotalInclVat)).SemiBold();

                if (hasTiers)
                    table.Cell().ColumnSpan((uint)columnCount).BorderBottom(0.5f).BorderColor(Rule)
                        .PaddingLeft(22).PaddingBottom(6).Element(c => TierTable(c, line.Tiers));
            }
        });
    }

    /// <summary>Bölüm 15: ürünün altında küçük "Adet / Birim fiyat (KDV dahil)" tablosu (yatay, kademeler sütun).</summary>
    private static void TierTable(IContainer container, IReadOnlyList<TierPrice> tiers) =>
        container.Column(col =>
        {
            col.Item().PaddingBottom(2).Text("Farklı adetlerde birim fiyat (KDV dahil, iskontosuz)").FontSize(7).FontColor(Muted);
            col.Item().Table(table =>
            {
                table.ColumnsDefinition(c =>
                {
                    c.ConstantColumn(60);
                    // Sabit genişlik sığdığı sürece (7 kademe); daha çoksa sayfa genişliğine paylaştırılır, taşma olmaz.
                    foreach (var _ in tiers)
                        if (tiers.Count <= MaxFixedTierColumns) c.ConstantColumn(58); else c.RelativeColumn();
                });

                SmallCell(table.Cell(), true).Text("Adet");
                foreach (var t in tiers) SmallCell(table.Cell(), true).AlignRight().Text(t.Quantity.ToString("#,##0", TrFormat.Culture));
                SmallCell(table.Cell(), false).Text("Birim fiyat");
                foreach (var t in tiers) SmallCell(table.Cell(), false).AlignRight().Text(TrFormat.Money(t.UnitPriceInclVat));
            });
        });

    private static void Totals(IContainer container, QuoteDocument doc) =>
        container.Column(col =>
        {
            if (doc.HasBasketDiscount)
            {
                TotalRow(col, "Ara toplam (KDV dahil)", TrFormat.Money(doc.SubtotalInclVat));
                TotalRow(col, $"İskonto ({TrFormat.Percent(doc.BasketDiscountPercent)})", "−" + TrFormat.Money(doc.BasketDiscountAmount));
            }
            TotalRow(col, "Toplam (KDV hariç)", TrFormat.Money(doc.GrandTotalExclVat));
            TotalRow(col, $"KDV ({TrFormat.Percent(doc.VatRate)})", TrFormat.Money(doc.Vat));
            col.Item().PaddingTop(3).BorderTop(1).BorderColor(Accent).PaddingTop(4).Row(r =>
            {
                r.RelativeItem().Text("Genel toplam (KDV dahil)").Bold();
                r.AutoItem().Text(TrFormat.Money(doc.GrandTotalInclVat) + " TL").Bold().FontSize(11).FontColor(Accent);
            });
        });

    private static void TotalRow(ColumnDescriptor col, string label, string value) =>
        col.Item().PaddingVertical(1.5f).Row(r =>
        {
            r.RelativeItem().Text(label).FontColor(Muted);
            r.AutoItem().Text(value + " TL");
        });

    // ------------------------------------------------------------ hücre stilleri

    private static void HeaderCell(IContainer cell, string text, bool right = false)
    {
        var c = cell.Background(Colors.Grey.Lighten4).BorderBottom(1).BorderColor(Accent).PaddingVertical(4).PaddingHorizontal(3);
        (right ? c.AlignRight() : c).Text(text).FontSize(8).SemiBold();
    }

    /// <summary>Altında kademe tablosu olan satırda çizgi kademe tablosunun altına çekilir.</summary>
    private static IContainer BodyCell(IContainer cell, bool hasTiersBelow) =>
        (hasTiersBelow ? cell : cell.BorderBottom(0.5f).BorderColor(Rule)).PaddingVertical(4).PaddingHorizontal(3);

    private static IContainer SmallCell(IContainer cell, bool header) =>
        cell.Background(header ? Colors.Grey.Lighten4 : Colors.White).Border(0.5f).BorderColor(Rule)
            .PaddingVertical(1.5f).PaddingHorizontal(3).DefaultTextStyle(t => t.FontSize(7.5f));

    // ------------------------------------------------------------ yardımcılar

    private static string Date(DateOnly date) => date.ToString("dd.MM.yyyy", TrFormat.Culture);

    private static IEnumerable<string> Lines(params string[] blocks) =>
        blocks.SelectMany(b => b.Split('\n')).Select(l => l.Trim()).Where(l => l.Length > 0);
}
