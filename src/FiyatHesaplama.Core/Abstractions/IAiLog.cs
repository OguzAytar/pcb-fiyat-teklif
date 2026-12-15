namespace FiyatHesaplama.Core.Abstractions;

/// <summary>Yapay zekanın (MCP) yaptığı bir yazma işlemi: ne zaman, hangi araç, ne değişti.</summary>
/// <param name="Id">Sıra numarası (artan); yeni kayıt 0 ile verilir.</param>
/// <param name="Arguments">Araç girdileri (JSON).</param>
/// <param name="Summary">İnsan için kısa açıklama ("TKL-2026-0012 oluşturuldu: ABC Otomasyon, 1 satır").</param>
/// <param name="Ok">false: araç hata verdi, değişiklik yapılmadı.</param>
public sealed record AiLogEntry(long Id, DateTime At, string Tool, string Arguments, string Summary, bool Ok);

/// <summary>Yapay zeka işlem geçmişi. Uygulama: FiyatHesaplama.Data (SQLite, <c>ai_log</c> tablosu).</summary>
public interface IAiLog
{
    void Add(AiLogEntry entry);

    /// <summary>Yeniden eskiye, en çok <paramref name="limit"/> kayıt.</summary>
    IReadOnlyList<AiLogEntry> Recent(int limit);

    /// <summary>Kimliği <paramref name="afterId"/>'den büyük kayıtlar, eskiden yeniye.</summary>
    IReadOnlyList<AiLogEntry> Since(long afterId);

    /// <summary>En son kaydın kimliği (yoksa 0).</summary>
    long LastId();
}
