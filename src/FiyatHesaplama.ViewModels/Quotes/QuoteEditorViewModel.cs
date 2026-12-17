using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FiyatHesaplama.Core.Formatting;
using FiyatHesaplama.Core.Pricing;
using FiyatHesaplama.Core.Quotes;
using FiyatHesaplama.ViewModels.Infrastructure;
using FiyatHesaplama.ViewModels.Services;
using FiyatHesaplama.ViewModels.Shared;

namespace FiyatHesaplama.ViewModels.Quotes;

/// <summary>
/// Tek bir teklifin editörü (prompt.md bölüm 11): başlık, satırlar, sepet iskontosu, toplamlar ve durum akışı.
/// <para>
/// Veri akışı tek yönlüdür: kullanıcı değişikliği → <see cref="QuoteBook.Update"/> → Changed olayı → <see cref="Refresh"/>.
/// Editör kendi yaptığı değişiklikte (Source == this) girdileri yeniden yüklemez, yalnızca sonuçları yeniler;
/// böylece kullanıcı yazarken kutuların metni değişmez.
/// </para>
/// </summary>
public sealed partial class QuoteEditorViewModel : ObservableObject, IDisposable
{
    private readonly QuoteBook _book;
    private readonly Workspace _workspace;
    private readonly IDialogService _dialogs;
    private readonly DocumentExports? _exports;
    private readonly MaterialPlanner? _planner;
    private bool _isLoading;

    /// <param name="exports">Dışa aktarma (PDF/Excel). null ise düğmeler pasif (testler).</param>
    public QuoteEditorViewModel(Guid quoteId, QuoteBook book, Workspace workspace, IDialogService dialogs,
        DocumentExports? exports = null, MaterialPlanner? planner = null)
    {
        _exports = exports;
        _planner = planner;
        QuoteId = quoteId;
        _book = book;
        _workspace = workspace;
        _dialogs = dialogs;

        BasketDiscount = new DiscountEditorViewModel("İskonto tutarı (TL)", "Hedef genel toplam (KDV dahil)");
        BasketDiscount.SettingChanged += (_, _) => Save(q => q with { BasketDiscount = BasketDiscount.Setting });
        AddQuantity = new NumericInput(NumericKind.Integer, 1);

        _book.Changed += OnBookChanged;
        RebuildProductOptions();
        if (_planner is not null) _planner.Changed += OnPlannerChanged;
        Reload();
    }

    public Guid QuoteId { get; }

    public ObservableCollection<QuoteLineViewModel> Lines { get; } = [];

    public ObservableCollection<ProductOption> ProductOptions { get; } = [];

    public DiscountEditorViewModel BasketDiscount { get; }

    /// <summary>Yeni satır eklerken kullanılacak adet.</summary>
    public NumericInput AddQuantity { get; }

    private Quote Quote => _book.Find(QuoteId) ?? throw new InvalidOperationException("Teklif bulunamadı.");

    // ------------------------------------------------------------ teklife özel alternatif parçalar

    /// <summary>Seçili teklif satırı: alttaki alternatif paneli onun ürününü gösterir.</summary>
    [ObservableProperty] private QuoteLineViewModel? _selectedLine;

    partial void OnSelectedLineChanged(QuoteLineViewModel? value) => RefreshSubstitutions();

    /// <summary>Seçili satırın ürününde alternatifi olan parçalar.</summary>
    public ObservableCollection<QuoteSubstitutionRow> SubstitutionRows { get; } = [];

    [ObservableProperty] private string _substitutionTitle = "";
    [ObservableProperty] private string _substitutionHint = "";

    /// <summary>İç bilgi: onaylı alternatiflerle birim maliyet farkı (müşteri fiyatı değişmez).</summary>
    [ObservableProperty] private string? _substitutionCostText;

    /// <summary>Bu durumda alternatif değiştirilebilir mi (taslak, gönderildi, onaylandı)?</summary>
    [ObservableProperty] private bool _canSubstitute;

    private void RefreshSubstitutions()
    {
        foreach (var row in SubstitutionRows) row.Chosen -= OnSubstituteChosen;
        SubstitutionRows.Clear();
        SubstitutionCostText = null;

        var quote = _book.Find(QuoteId);
        var line = SelectedLine is null ? null : quote?.Lines.FirstOrDefault(l => l.Id == SelectedLine.Id);
        var product = line is null ? null : _workspace.FindProduct(line.ProductId);
        if (quote is null || line is null || product is null)
        {
            SubstitutionTitle = "";
            SubstitutionHint = "Stokta olmayan bir parça yerine alternatif kullanmak için yukarıdan bir satır seçin.";
            CanSubstitute = false;
            return;
        }

        CanSubstitute = quote.AllowsSubstitution;
        SubstitutionTitle = $"{product.Name} × {line.Quantity}";
        var catalog = _workspace.Catalog;
        var available = AvailableFor(quote);

        // Ürünün kullandığı parça (ürün düzeyindeki onay dahil) başına bir satır; yalnızca alternatifi olanlar.
        var groups = product.Bom
            .Select(b => (Bom: b, Part: catalog.Resolve(b).Effective))
            .Where(x => x.Part is not null && catalog.Alternatives(x.Part).Count > 0)
            .GroupBy(x => x.Part!.Id);
        foreach (var g in groups)
        {
            var basePart = g.First().Part!;
            var needed = g.Sum(x => x.Bom.QuantityPerBoard) * line.Quantity;
            var current = line.Substitutions.TryGetValue(basePart.Id, out var s) && catalog.AreAlternatives(basePart.Id, s) ? s : basePart.Id;
            var row = new QuoteSubstitutionRow(basePart.Id, string.Join(", ", g.Select(x => x.Bom.Ref)), needed,
                SubstituteChoice.For(basePart, current, catalog, needed, available, baseLabel: "Üründeki"));
            row.Chosen += OnSubstituteChosen;
            SubstitutionRows.Add(row);
        }

        SubstitutionHint = SubstitutionRows.Count == 0
            ? "Bu ürünün parçalarında tanımlı alternatif yok (Parça Veritabanı'nda tanımlanır)."
            : !quote.AllowsSubstitution
                ? "Üretilmiş ya da iptal edilmiş teklifte alternatif değiştirilemez."
                : "Seçim yalnızca bu teklif içindir: müşteri fiyatı değişmez; rezervasyon, malzeme ihtiyacı ve üretimde stok düşümü seçilen parçayla yapılır.";

        if (line.Substitutions.Count > 0)
        {
            var assumptions = _workspace.Assumptions;
            var normal = Core.Pricing.ProductPricingService.Price(product, catalog, assumptions, line.Quantity).Cost?.TotalCost;
            var withSubs = Core.Pricing.ProductPricingService.Price(product, catalog, assumptions, line.Quantity, null, line.Substitutions).Cost?.TotalCost;
            if (normal is { } n && withSubs is { } w)
                SubstitutionCostText = w == n
                    ? "Alternatiflerle birim maliyet değişmiyor."
                    : $"Alternatiflerle birim maliyet {(w > n ? "+" : "−")}{TrFormat.Money(Math.Abs(w - n))} TL/kart (iç bilgi; müşteri fiyatı değişmez).";
        }
    }

    /// <summary>
    /// Kullanılabilir stok. Onaylı teklifin kendi rezervasyonu geri eklenir: yoksa kendi ihtiyacı kendi önünü keserdi.
    /// </summary>
    private IReadOnlyDictionary<Guid, int>? AvailableFor(Quote quote)
    {
        if (_planner is null) return null;
        var own = _planner.Reservations().GetValueOrDefault(quote.Id);
        return _planner.StockStatus().ToDictionary(p => p.Key, p => p.Value.Available + (own?.GetValueOrDefault(p.Key) ?? 0));
    }

    private void OnSubstituteChosen(object? sender, SubstituteChoice choice)
    {
        var row = (QuoteSubstitutionRow)sender!;
        if (SelectedLine is not { } line || !CanSubstitute) { RefreshSubstitutions(); return; }

        if (!choice.IsBase && row.Current is { } current)
        {
            var diff = SubstituteChoice.Differences(current, choice);
            var message = $"{Number} teklifinde {SubstitutionTitle} satırının {row.Refs} referanslarında {current.Title} yerine {choice.Title} kullanılsın mı?\n\n" +
                          (diff.Length > 0 ? diff + "\n\n" : "") +
                          "Yalnızca bu teklif için geçerlidir; müşteri fiyatı değişmez. Rezervasyon, malzeme ihtiyacı ve üretimde stok düşümü bu parçayla yapılır.";
            if (!_dialogs.Confirm("Alternatif parça onayı (bu teklif)", message)) { RefreshSubstitutions(); return; }
        }

        if (!_book.SetSubstitution(QuoteId, line.Id, row.BasePartId, choice.IsBase ? null : choice.PartId))
            RefreshSubstitutions();      // değişmedi (ör. durum izin vermiyor): seçimi geri al
    }

    private void OnPlannerChanged(object? sender, EventArgs e) => RefreshSubstitutions();

    // ------------------------------------------------------------ başlık

    [ObservableProperty] private string _number = "";
    [ObservableProperty] private string _customer = "";
    [ObservableProperty] private DateTime _date;
    [ObservableProperty] private DateTime? _validUntil;
    [ObservableProperty] private string _note = "";

    partial void OnCustomerChanged(string value) => Save(q => q with { Customer = value });
    partial void OnDateChanged(DateTime value) => Save(q => q with { Date = DateOnly.FromDateTime(value) });
    partial void OnValidUntilChanged(DateTime? value) =>
        Save(q => q with { ValidUntil = value is { } v ? DateOnly.FromDateTime(v) : null });
    partial void OnNoteChanged(string value) => Save(q => q with { Note = value });

    // ------------------------------------------------------------ durum

    [ObservableProperty] private QuoteStatus _status;
    [ObservableProperty] private string _statusText = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReadOnly))]
    private bool _isEditable;

    /// <summary>View için: başlık alanları kilitli mi?</summary>
    public bool IsReadOnly => !IsEditable;

    /// <summary>"Fiyatlar 13.12.2026 10:30'da donduruldu (kur 51,097)" ya da null.</summary>
    [ObservableProperty] private string? _frozenInfo;

    /// <summary>İleri adım düğmesinin metni (ör. "Gönderildi olarak işaretle"); son aşamada null.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AdvanceCommand))]
    private string? _nextStepText;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CancelQuoteCommand))]
    private bool _canCancel;

    // ------------------------------------------------------------ satır ekleme

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddLineCommand))]
    private ProductOption? _productToAdd;

    /// <summary>
    /// Ürün seçilince adet kutusu ürünün hesap adediyle dolar (değiştirilebilir). Ürün sayfasındaki adet yalnızca
    /// bu başlangıç değeridir; satırın fiyatı her zaman satırın kendi adediyle hesaplanır.
    /// </summary>
    partial void OnProductToAddChanged(ProductOption? value)
    {
        if (value is not null && _workspace.FindProduct(value.Id) is { } product)
        {
            AddQuantity.Show(product.Inputs.Quantity);
            AddQuantity.SetDomainError(null);
        }
    }

    // ------------------------------------------------------------ toplamlar

    [ObservableProperty] private string _subtotalText = "";
    [ObservableProperty] private string _grandTotalInclVatText = "";
    [ObservableProperty] private string _grandTotalExclVatText = "";
    [ObservableProperty] private string _vatText = "";
    [ObservableProperty] private string _totalCostText = "";
    [ObservableProperty] private string _profitText = "";
    [ObservableProperty] private string _profitRateText = "";
    [ObservableProperty] private MarginLevel _totalsLevel;

    /// <summary>Genel toplam kırmızı mı (kâr negatif ya da en düşük satır marjının altında)?</summary>
    [ObservableProperty] private bool _isTotalCritical;

    /// <summary>Sepet uyarısı (eksik toplam, zarar, düşük marj). Boşsa gösterilmez.</summary>
    [ObservableProperty] private string? _warning;

    public bool IsEmpty => Lines.Count == 0;

    // ------------------------------------------------------------ komutlar

    private bool CanAddLine() => IsEditable && ProductToAdd is not null;

    [RelayCommand(CanExecute = nameof(CanAddLine))]
    private void AddLine()
    {
        if (AddQuantity.Value is not { } q || q <= 0)
        {
            AddQuantity.SetDomainError("Adet 0'dan büyük olmalı.");
            return;
        }
        AddQuantity.SetDomainError(null);

        // İskonto üründen başlar (ürün sayfasındaki ayar); satırda değiştirilebilir.
        var discount = _workspace.FindProduct(ProductToAdd!.Id)?.Discount ?? Core.Domain.DiscountSetting.None;
        var line = new QuoteLine { ProductId = ProductToAdd.Id, Quantity = (int)q, Discount = discount };
        _book.Update(QuoteId, quote => quote with { Lines = [.. quote.Lines, line] });   // Source yok: satırlar yeniden kurulur
    }

    [RelayCommand]
    private void RemoveLine(QuoteLineViewModel? line)
    {
        if (line is null || !IsEditable) return;
        _book.Update(QuoteId, q => q with { Lines = q.Lines.Where(l => l.Id != line.Id).ToList() });
    }

    private bool CanAdvance() => NextStepText is not null;

    /// <summary>
    /// Dondurmadan önce: fiyatsız BOM satırı olan ürünler. Bu satırlar maliyete 0 girer; teklif gönderilince fiyat bu eksik
    /// hâliyle donar ve sonradan parça fiyatı girmek o teklifi düzeltmez. Engellemez, açıkça uyarır.
    /// </summary>
    private string UnpricedWarning()
    {
        if (Quote.IsFrozen) return "";
        var lines = _book.Price(Quote).Lines.Where(l => l.UnpricedBomLines > 0).ToList();
        if (lines.Count == 0) return "";
        var list = string.Join("\n", lines.Select(l =>
            $"• {l.Values?.ProductName ?? _workspace.FindProduct(l.Line.ProductId)?.Name ?? "(ürün)"}: {l.UnpricedBomLines} fiyatsız BOM satırı"));
        return "⚠ DİKKAT: Bazı ürünlerde fiyatı olmayan parçalar var. Bu parçalar maliyete 0 olarak giriyor; teklif fiyatı olması " +
               "gerekenden düşük olabilir ve gönderildikten sonra düzeltilemez (yalnızca 'Kopyala → yeni taslak').\n" +
               list + "\n\n";
    }

    [RelayCommand(CanExecute = nameof(CanAdvance))]
    private void Advance()
    {
        if (QuoteWorkflow.NextStep(Status) is not { } next) return;

        var message = next switch
        {
            QuoteStatus.Sent => UnpricedWarning() +
              "Teklif 'Gönderildi' olarak işaretlenecek. Fiyatlar ve varsayımlar bu anki değerleriyle dondurulacak; " +
              "sonraki ürün/kur değişiklikleri bu teklifi etkilemeyecek. Devam edilsin mi?",
            QuoteStatus.Approved =>
                "Teklif 'Onaylandı' olarak işaretlenecek. Malzeme ihtiyacı stoktan rezerve edilecek. Devam edilsin mi?",
            QuoteStatus.Produced => ProductionMessage(),
            _ => $"Teklif '{QuoteWorkflow.DisplayName(next)}' durumuna geçirilsin mi?",
        };
        if (!_dialogs.Confirm("Teklif durumu", message)) return;

        ChangeStatus(next);
    }

    [RelayCommand(CanExecute = nameof(CanCancel))]
    private void CancelQuote()
    {
        var extra = Status == QuoteStatus.Produced
            ? " Üretim tüketimi ters kayıtla geri alınacak (parçalar stoğa geri döner)."
            : Status == QuoteStatus.Approved ? " Rezervasyon kalkacak." : "";
        if (!_dialogs.Confirm("Teklifi iptal et", $"{Number} iptal edilsin mi? İptal edilen teklif yeniden açılamaz (kopyalanabilir).{extra}")) return;
        ChangeStatus(QuoteStatus.Cancelled);
    }

    /// <summary>"Üretildi" onayı: tüketilecek stok ve eksik parçalar (stok yetmese de devam edilebilir, stok eksiye düşer).</summary>
    private string ProductionMessage()
    {
        var shortages = _book.ProductionShortages(QuoteId);
        var text = "Teklif 'Üretildi' olarak işaretlenecek. Her parça için ihtiyaç kadar 'Üretim tüketimi' hareketi yazılacak.";
        if (shortages.Count == 0) return text + "\n\nKullanılabilir stok yeterli. Devam edilsin mi?";

        var list = string.Join("\n", shortages.Take(15).Select(s =>
            $"• {s.Part.Value} ({s.Part.Package}): ihtiyaç {s.Gross}, kullanılabilir {s.Available}, eksik {s.Net}"));
        if (shortages.Count > 15) list += $"\n… ve {shortages.Count - 15} parça daha";
        return $"{text}\n\n⚠ {shortages.Count} parçada kullanılabilir stok yetmiyor:\n{list}\n\n" +
               "Devam edilirse bu parçaların stoğu eksiye düşer. Devam edilsin mi?";
    }

    private void ChangeStatus(QuoteStatus to)
    {
        try
        {
            _book.ChangeStatus(QuoteId, to);
        }
        catch (InvalidOperationException ex)
        {
            _dialogs.ShowError("Durum değiştirilemedi", ex.Message);
        }
    }

    // ------------------------------------------------------------ dışa aktarma (bölüm 11)

    private bool CanExport() => _exports is not null && !IsEmpty;

    /// <summary>Müşteri PDF'i: maliyet ve kâr içermez; gönderilmişse donmuş fiyatlarla.</summary>
    [RelayCommand(CanExecute = nameof(CanExport))]
    private void ExportPdf() => _exports!.QuotePdf(_book.Price(Quote));

    /// <summary>İç kullanım Excel'i: maliyet, kâr ve marj sütunlarıyla.</summary>
    [RelayCommand(CanExecute = nameof(CanExport))]
    private void ExportExcel() => _exports!.QuoteExcel(_book.Price(Quote));

    // ------------------------------------------------------------ yükleme ve yenileme

    private void OnBookChanged(object? sender, QuoteChangedEventArgs e)
    {
        if (_book.Find(QuoteId) is null) return;   // silindi; sayfa editörü kapatır

        switch (e.Kind)
        {
            case QuoteChangeKind.Quote when e.QuoteId != QuoteId:
                return;
            case QuoteChangeKind.Quote when ReferenceEquals(e.Source, this):
                Refresh();
                break;
            case QuoteChangeKind.Prices:
                RebuildProductOptions();
                Refresh();
                break;
            default:
                Reload();
                break;
        }
    }

    /// <summary>Tüm alanları kayıttan yükler (açılış, durum değişikliği, satır ekleme/silme).</summary>
    private void Reload()
    {
        var quote = Quote;
        _isLoading = true;
        try
        {
            Number = quote.Number;
            Customer = quote.Customer;
            Date = quote.Date.ToDateTime(TimeOnly.MinValue);
            ValidUntil = quote.ValidUntil?.ToDateTime(TimeOnly.MinValue);
            Note = quote.Note;
            BasketDiscount.Load(quote.BasketDiscount);
            SyncLines(quote);
        }
        finally
        {
            _isLoading = false;
        }
        Refresh();
    }

    /// <summary>Satır listesini teklifle eşitler; satır kümesi aynıysa mevcut satır nesneleri korunur.</summary>
    private void SyncLines(Quote quote)
    {
        if (Lines.Select(l => l.Id).SequenceEqual(quote.Lines.Select(l => l.Id)))
        {
            for (var i = 0; i < Lines.Count; i++) Lines[i].Load(quote.Lines[i]);
            return;
        }

        foreach (var old in Lines) old.Changed -= OnLineChanged;
        Lines.Clear();
        foreach (var line in quote.Lines)
        {
            var vm = new QuoteLineViewModel(line);
            vm.Changed += OnLineChanged;
            Lines.Add(vm);
        }
        OnPropertyChanged(nameof(IsEmpty));
        ExportPdfCommand.NotifyCanExecuteChanged();
        ExportExcelCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Hesap sonuçlarını, durum bilgisini ve toplamları yeniler (girdi kutularına dokunmaz).</summary>
    private void Refresh()
    {
        var quote = Quote;
        var pricing = _book.Price(quote);

        Status = quote.Status;
        StatusText = QuoteWorkflow.DisplayName(quote.Status);
        IsEditable = quote.IsEditable;
        BasketDiscount.IsReadOnly = !quote.IsEditable;
        NextStepText = QuoteWorkflow.NextStep(quote.Status) is { } next ? $"{QuoteWorkflow.DisplayName(next)} olarak işaretle" : null;
        CanCancel = QuoteWorkflow.CanTransition(quote.Status, QuoteStatus.Cancelled);
        FrozenInfo = quote.Snapshot is { } s
            ? $"Fiyatlar {s.TakenAt.ToString("dd.MM.yyyy HH:mm", TrFormat.Culture)} tarihinde donduruldu " +
              $"(kur {TrFormat.Rate(s.Assumptions.UsdTry)}, KDV {TrFormat.Percent(s.Assumptions.VatRate)}). " +
              "Güncel fiyatlarla yeniden açmak için 'Kopyala → yeni taslak'."
            : null;
        AddLineCommand.NotifyCanExecuteChanged();

        for (var i = 0; i < Lines.Count && i < pricing.Lines.Count; i++)
        {
            Lines[i].Apply(pricing.Lines[i], isReadOnly: !quote.IsEditable);
            if (!pricing.Lines[i].IsPriced)
                Lines[i].SetFallbackName(_workspace.FindProduct(pricing.Lines[i].Line.ProductId)?.Name ?? "(silinmiş ürün)");
        }

        ShowTotals(pricing.Totals);
        RefreshSubstitutions();
    }

    /// <summary>Taslak teklifin ürünlerinde fiyatı eski farklı parça sayısı.</summary>
    private int StalePriceCount() =>
        Quote.Lines.Select(l => _workspace.FindProduct(l.ProductId)).OfType<Core.Domain.Product>()
            .SelectMany(_workspace.StalePartsOf).DistinctBy(p => p.Id).Count();

    /// <summary>Genel toplamın (KDV hariç) maliyet ve kâr olarak bölünüşü: Toplamlar kartındaki oran çubuğu.</summary>
    public System.Collections.ObjectModel.ObservableCollection<Presentation.ChartSegment> ProfitSplit { get; } = [];

    private void ShowTotals(QuoteTotals t)
    {
        BasketDiscount.UpdatePrice(t.SubtotalInclVat);
        SubtotalText = TrFormat.Money(t.SubtotalInclVat);
        GrandTotalInclVatText = TrFormat.Money(t.GrandTotalInclVat);
        GrandTotalExclVatText = TrFormat.Money(t.GrandTotalExclVat);
        VatText = TrFormat.Money(t.Vat);
        TotalCostText = TrFormat.Money(t.TotalCost);
        ProfitText = TrFormat.Money(t.Profit);
        ProfitRateText = t.ProfitRate is { } r ? TrFormat.Percent(r) : "—";
        TotalsLevel = t.Level;
        IsTotalCritical = t.IsCritical;

        ProfitSplit.Clear();
        foreach (var segment in Presentation.ChartSegment.Build(
                 [("Maliyet", t.TotalCost, "hidden"), ("Kâr", t.Profit, "profit")], TrFormat.Money))
            ProfitSplit.Add(segment);

        var warnings = new List<string>();
        if (!t.IsComplete) warnings.Add("Hesaplanamayan satırlar toplamlara dahil değil; toplamlar eksik.");
        if (t.Level == MarginLevel.Loss) warnings.Add("ZARAR: sepet kârı negatif.");
        else if (t.BelowLowestLineMargin) warnings.Add("Sepet iskontosu, kâr oranını en düşük satırın marjının altına indiriyor.");
        else if (t.Level == MarginLevel.BelowMinimum) warnings.Add("Sepet marjı minimum marj eşiğinin altında.");
        if (IsEditable && StalePriceCount() is > 0 and var stale)   // gönderilmiş teklifte fiyatlar donmuştur (bölüm 18)
            warnings.Add($"Satırlardaki ürünlerde fiyatı {_workspace.Assumptions.PriceAgeWarningDays} günden eski {stale} parça var.");
        Warning = warnings.Count == 0 ? null : string.Join(" ", warnings);
    }

    private void RebuildProductOptions()
    {
        var selectedId = ProductToAdd?.Id;
        ProductOptions.Clear();
        foreach (var p in _workspace.ActiveProducts) ProductOptions.Add(new ProductOption(p.Id, p.Name));
        ProductToAdd = ProductOptions.FirstOrDefault(o => o.Id == selectedId) ?? ProductOptions.FirstOrDefault();
    }

    // ------------------------------------------------------------ kayıt

    private void OnLineChanged(object? sender, EventArgs e)
    {
        var lines = Lines.Select(l => l.ToLine()).ToList();
        Save(q => q with { Lines = lines });
    }

    private void Save(Func<Quote, Quote> update)
    {
        if (_isLoading) return;
        _book.Update(QuoteId, update, source: this);
    }

    public void Dispose()
    {
        _book.Changed -= OnBookChanged;
        if (_planner is not null) _planner.Changed -= OnPlannerChanged;
        foreach (var line in Lines) line.Changed -= OnLineChanged;
    }
}
