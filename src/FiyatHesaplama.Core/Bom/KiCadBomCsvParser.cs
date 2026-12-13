using System.Text;

namespace FiyatHesaplama.Core.Bom;

public sealed record KiCadBomParseResult(IReadOnlyList<BomLine> Lines, IReadOnlyList<string> Warnings);

/// <summary>
/// KiCad PCB düzenleyicisinin "BOM dışa aktar" CSV çıktısını okur (bölüm 3, İçe/Dışa Aktar).
/// Türkçe ("Id";"Tasarımcı";"Ayak izi";"Miktar";"Tasarım") ve İngilizce
/// ("Id";"Designator";"Footprint";"Quantity";"Designation") başlıkları tanır.
/// Ayraç (; veya ,) başlık satırından otomatik bulunur. Tırnak içindeki ayraçlar ("R1, R2") korunur.
/// </summary>
public static class KiCadBomCsvParser
{
    private static readonly string[] NumberHeaders = ["Id", "#", "Item"];
    private static readonly string[] RefHeaders = ["Tasarımcı", "Designator", "Reference", "References", "Refs", "Ref"];
    private static readonly string[] FootprintHeaders = ["Ayak izi", "Footprint"];
    private static readonly string[] QuantityHeaders = ["Miktar", "Quantity", "Qty"];
    private static readonly string[] ValueHeaders = ["Tasarım", "Designation", "Value"];

    public static KiCadBomParseResult Parse(string text)
    {
        var warnings = new List<string>();
        var rows = ReadRows(text.TrimStart('﻿'));
        if (rows.Count == 0)
            return new([], ["Dosya boş."]);

        var header = rows[0];
        int Find(string[] names) => header.FindIndex(h => names.Any(n => string.Equals(h.Trim(), n, StringComparison.OrdinalIgnoreCase)));

        int numberCol = Find(NumberHeaders), refCol = Find(RefHeaders), footprintCol = Find(FootprintHeaders),
            qtyCol = Find(QuantityHeaders), valueCol = Find(ValueHeaders);

        if (refCol < 0 || valueCol < 0)
            return new([], ["Başlık satırında Ref (Tasarımcı/Designator) ve Value (Tasarım/Designation) sütunları bulunamadı."]);
        if (footprintCol < 0) warnings.Add("Ayak izi sütunu bulunamadı; kılıflar boş kalacak.");

        var lines = new List<BomLine>();
        for (var i = 1; i < rows.Count; i++)
        {
            var row = rows[i];
            string Cell(int col) => col >= 0 && col < row.Count ? row[col].Trim() : "";

            var reference = Cell(refCol);
            var value = Cell(valueCol);
            if (reference.Length == 0 && value.Length == 0) continue;

            var refCount = reference.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Length;
            int quantity;
            if (qtyCol < 0 || Cell(qtyCol).Length == 0)
                quantity = Math.Max(1, refCount);
            else if (!int.TryParse(Cell(qtyCol), out quantity) || quantity < 0)
            {
                warnings.Add($"Satır {i + 1}: adet okunamadı ('{Cell(qtyCol)}'); Ref sayısı ({refCount}) kullanıldı.");
                quantity = Math.Max(1, refCount);
            }

            lines.Add(new BomLine
            {
                Number = numberCol >= 0 ? Cell(numberCol) : lines.Count + 1 + "",
                Ref = reference,
                Value = value,
                Footprint = Cell(footprintCol),
                QuantityPerBoard = quantity,
            });
        }

        if (lines.Count == 0) warnings.Add("Hiç BOM satırı bulunamadı.");
        return new(lines, warnings);
    }

    /// <summary>RFC 4180 benzeri okuma: tırnaklı alan, "" kaçışı, alan içinde satır sonu.</summary>
    private static List<List<string>> ReadRows(string text)
    {
        var firstLineEnd = text.IndexOfAny(['\r', '\n']);
        var firstLine = firstLineEnd < 0 ? text : text[..firstLineEnd];
        var delimiter = firstLine.Count(c => c == ';') >= firstLine.Count(c => c == ',') ? ';' : ',';

        var rows = new List<List<string>>();
        var row = new List<string>();
        var field = new StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (inQuotes)
            {
                if (c == '"' && i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                else if (c == '"') inQuotes = false;
                else field.Append(c);
            }
            else if (c == '"') inQuotes = true;
            else if (c == delimiter) { row.Add(field.ToString()); field.Clear(); }
            else if (c is '\r' or '\n')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                row.Add(field.ToString()); field.Clear();
                if (row.Any(f => f.Length > 0)) rows.Add(row);
                row = [];
            }
            else field.Append(c);
        }

        row.Add(field.ToString());
        if (row.Any(f => f.Length > 0)) rows.Add(row);
        return rows;
    }
}
