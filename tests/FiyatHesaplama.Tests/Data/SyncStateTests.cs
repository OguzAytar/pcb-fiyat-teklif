using FiyatHesaplama.Composition;
using FiyatHesaplama.Core.Abstractions;
using FiyatHesaplama.Core.Bom;
using FiyatHesaplama.Data;
using FiyatHesaplama.ViewModels.Infrastructure;
using FiyatHesaplama.ViewModels.Services;

namespace FiyatHesaplama.Tests.Data;

/// <summary>Migration 12: masaüstü ve MCP aynı dosyaya yazar; her biri diğerinin değişikliğini sayaçtan anlar.</summary>
public sealed class SyncStateTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"fiyat-sync-{Guid.NewGuid():N}.db");
    private readonly SqliteDatabase _desktop;
    private readonly SqliteDatabase _ai;

    public SyncStateTests()
    {
        _desktop = new SqliteDatabase(_path, SqliteDatabase.DesktopWriter);
        _desktop.Migrate();
        _ai = new SqliteDatabase(_path, SqliteDatabase.AiWriter);
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        File.Delete(_path);
    }

    [Fact]
    public void KendiYazmasiDisSayaciDegistirmez_DigerininkiDegistirir()
    {
        var before = _desktop.ExternalRevision();

        new SqliteWorkspaceStore(_desktop).SavePart(new Part { Value = "10K", Package = "R_0805", UnitPrice = 0.5m });
        Assert.Equal(before, _desktop.ExternalRevision());

        new SqliteWorkspaceStore(_ai).SavePart(new Part { Value = "1K", Package = "R_0805", UnitPrice = 0.4m });
        Assert.NotEqual(before, _desktop.ExternalRevision());
        Assert.Equal(1, _ai.ExternalRevision());   // yapay zeka da masaüstünün tek yazmasını görür
    }

    [Fact]
    public void AiLog_EklenirVeSiraylaOkunur()
    {
        var log = new SqliteAiLog(_ai);
        Assert.Equal(0, log.LastId());

        log.Add(new AiLogEntry(0, new DateTime(2026, 12, 15, 10, 0, 0), "create_quote", "{}", "TKL-2026-0001 oluşturuldu", true));
        log.Add(new AiLogEntry(0, new DateTime(2026, 12, 15, 10, 1, 0), "delete_part", "{\"part\":\"X\"}", "Silinemedi", false));

        var recent = log.Recent(10);
        Assert.Equal(["delete_part", "create_quote"], recent.Select(e => e.Tool));
        Assert.False(recent[0].Ok);
        Assert.Equal("{\"part\":\"X\"}", recent[0].Arguments);
        Assert.Single(log.Since(recent[1].Id));
        Assert.Equal(recent[0].Id, log.LastId());
    }

    [Fact]
    public void Izleyici_DisYazmadaYenidenYukler_KendiYazmasindaYuklemez()
    {
        var persistence = new ImmediatePersistence();
        var workspace = new Workspace(new SqliteWorkspaceStore(_desktop), persistence);
        var inventory = new InventoryBook(new SqliteStockStore(_desktop), persistence);
        var quotes = new QuoteBook(new SqliteQuoteStore(_desktop), persistence, workspace, inventory, TimeProvider.System);
        workspace.Load();
        inventory.Load();
        quotes.Load();

        var log = new SqliteAiLog(_desktop);
        using var watcher = new ExternalChangeWatcher(new SqliteExternalChangeSource(_desktop), log, workspace, inventory,
            quotes, persistence, new InlineDispatcher());
        var notices = new List<string>();
        watcher.Reloaded += (_, text) => notices.Add(text);
        watcher.Baseline();

        workspace.SavePart(new Part { Value = "10K", Package = "R_0805", UnitPrice = 0.5m });   // masaüstünün kendi yazması
        Assert.False(watcher.Check());

        new SqliteWorkspaceStore(_ai).SavePart(new Part { Value = "1K", Package = "R_0805", UnitPrice = 0.4m });
        new SqliteAiLog(_ai).Add(new AiLogEntry(0, DateTime.Now, "upsert_part", "{}", "1K | R_0805 eklendi", true));

        Assert.True(watcher.Check());
        Assert.Contains(workspace.Parts, p => p.Value == "1K");
        Assert.Equal(["Yapay zeka değişiklik yaptı, ekran yenilendi: 1K | R_0805 eklendi"], notices);
        Assert.False(watcher.Check());   // aynı değişiklik ikinci kez yüklenmez
    }

    [Fact]
    public void Ozet_SonUcIslemVeKalanSayisi()
    {
        var entries = Enumerable.Range(1, 5)
            .Select(i => new AiLogEntry(i, DateTime.Now, "t", "{}", $"işlem {i}", true))
            .Append(new AiLogEntry(6, DateTime.Now, "t", "{}", "hata", false))
            .ToList();
        Assert.Equal("Yapay zeka değişiklik yaptı, ekran yenilendi: işlem 3 · işlem 4 · işlem 5 (+2 işlem daha)",
            ExternalChangeWatcher.Describe(entries));
        Assert.Equal("Veriler başka bir programda değişti; ekran yenilendi.", ExternalChangeWatcher.Describe([]));
    }

    [Fact]
    public void AppPaths_OrtamDegiskeniVarsayilaniGecersizKilar()
    {
        var old = Environment.GetEnvironmentVariable(AppPaths.DatabaseVariable);
        try
        {
            Environment.SetEnvironmentVariable(AppPaths.DatabaseVariable, _path);
            Assert.Equal(Path.GetFullPath(_path), AppPaths.DatabasePath);
            Environment.SetEnvironmentVariable(AppPaths.DatabaseVariable, null);
            Assert.Equal(AppPaths.DefaultDatabasePath, AppPaths.DatabasePath);
        }
        finally
        {
            Environment.SetEnvironmentVariable(AppPaths.DatabaseVariable, old);
        }
    }

    private sealed class InlineDispatcher : IUiDispatcher
    {
        public void Post(Action action) => action();
    }
}
