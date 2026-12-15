using FiyatHesaplama.Data;
using FiyatHesaplama.ViewModels.Services;

namespace FiyatHesaplama.Composition;

/// <summary>Dış değişiklik sayacı: bu süreç dışındaki yazıcıların <c>sync_state</c> toplamı.</summary>
public sealed class SqliteExternalChangeSource(SqliteDatabase database) : IExternalChangeSource
{
    public long ExternalRevision() => database.ExternalRevision();
}
