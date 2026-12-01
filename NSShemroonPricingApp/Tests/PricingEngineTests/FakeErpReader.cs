using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Interfaces;

namespace PricingEngineTests;

/// <summary>خواننده‌ی جعلی ERP: داده‌ها در حافظه، با امکان شبیه‌سازی خطا.</summary>
public sealed class FakeErpReader : IErpReader
{
    public List<ErpProduct> Products { get; } = new();
    public List<ErpPfa> Pfas { get; } = new();
    public List<ErpBom> Boms { get; } = new();
    public List<ErpFinancialPeriod> Periods { get; } = new();
    public List<ErpFacility> Facilities { get; } = new();
    public Dictionary<int, decimal?> LastPrices { get; } = new();
    public Dictionary<int, List<ErpKardexItem>> Kardex { get; } = new();
    public Dictionary<(int, int), decimal> Conversions { get; } = new();

    /// <summary>اگر تنظیم شود، این خطا از متد مربوطه پرتاب می‌شود.</summary>
    public Exception? ProductsError { get; set; }
    public Exception? BomsError { get; set; }
    public Exception? LastPriceError { get; set; }
    /// <summary>اگر تنظیم شود، GetProductsAsync تا کامل شدن آن منتظر می‌ماند (اجرای «در جریان» در تست‌ها).</summary>
    public Task? ProductsGate { get; set; }

    public int LastPriceCalls;
    public int MaxInFlight;
    private int _inFlight;

    public FakeErpReader WithDefaultPeriod()
    {
        Periods.Add(new ErpFinancialPeriod { Id = 2, Title = "سال مالی ۱۴۰۵", StartDate = "2026-03-21T00:00:00", EndDate = "2027-03-20T23:59:59", Status = 1 });
        return this;
    }

    public FakeErpReader Product(int id, int type, string code, string title, int unitId, string unitTitle, decimal unitFactor = 1, params int[] extraPfaIds)
    {
        Products.Add(new ErpProduct { Id = id, Type = type, Code = code, Title = title, UnitId = unitId, UnitTitle = unitTitle });
        Pfas.Add(new ErpPfa { Id = id * 10, ProductId = id, Title = title, Code = code, UnitId = unitId, UnitFactor = unitFactor, UnitTitle = unitTitle });
        foreach (var extra in extraPfaIds)
            Pfas.Add(new ErpPfa { Id = extra, ProductId = id, Title = title + " " + extra, Code = code + "-" + extra, UnitId = unitId, UnitFactor = 1, UnitTitle = unitTitle });
        return this;
    }

    public FakeErpReader Bom(int pfaId, params ErpIngredient[] ingredients)
    {
        Boms.Add(new ErpBom { Id = pfaId, ProductFeatureApplicabilityId = pfaId, ApplyingDate = "2026-01-01T00:00:00", Version = 1, Ingredients = ingredients.ToList() });
        return this;
    }

    public static ErpIngredient Ing(int productId, decimal qty, int unitId, params int[] pfaIds)
        => new() { ProductId = productId, Qty = qty, UnitId = unitId, ProductFeatureApplicabilities = pfaIds.Length > 0 ? pfaIds.ToList() : new List<int> { productId * 10 } };

    /// <summary>کاردکس ساده: یک ورود که موجودی و مبلغ پایانی مشخصی می‌سازد.</summary>
    public FakeErpReader SimpleKardex(int productId, decimal qty, decimal amount)
    {
        Kardex[productId] = new List<ErpKardexItem>
        {
            new() { Id = 1, OccuredOn = "2026-03-21T00:00:00", ProductQtyIn = qty, Fee = amount / qty, RunningQtyBalance = qty, RunningAmountBalance = amount }
        };
        return this;
    }

    private async Task<T> Track<T>(Func<T> f)
    {
        var n = Interlocked.Increment(ref _inFlight);
        int seen;
        while ((seen = Volatile.Read(ref MaxInFlight)) < n && Interlocked.CompareExchange(ref MaxInFlight, n, seen) != seen) { }
        try
        {
            await Task.Delay(2);
            return f();
        }
        finally
        {
            Interlocked.Decrement(ref _inFlight);
        }
    }

    public Task<List<ErpProduct>> GetProductsAsync(CancellationToken ct = default)
    {
        return ProductsGate != null ? Gated(ProductsGate) : Load();

        Task<List<ErpProduct>> Load() => ProductsError != null ? Task.FromException<List<ErpProduct>>(ProductsError) : Task.FromResult(Products.ToList());
        async Task<List<ErpProduct>> Gated(Task gate) { await gate; return await Load(); }
    }

    public Task<List<ErpPfa>> GetPfasAsync(CancellationToken ct = default) => Task.FromResult(Pfas.ToList());

    public Task<List<ErpBom>> GetBomsAsync(DateOnly date, CancellationToken ct = default)
    {
        BomsCalls.Add(date);
        if (BomsError != null) return Task.FromException<List<ErpBom>>(BomsError);
        // BOMهای تاریخ‌دار (افزودنی): اگر برای این روز تعریف شده‌اند همان‌ها، وگرنه فهرست ثابت قبلی
        if (BomsByDate.TryGetValue(date, out var dated)) return Task.FromResult(dated.Select(b => new ErpBom
        {
            Id = b.Id, ProductFeatureApplicabilityId = b.ProductFeatureApplicabilityId, ApplyingDate = b.ApplyingDate, Version = b.Version, Type = b.Type,
            Title = b.Title, Ingredients = b.Ingredients?.ToList()
        }).ToList());
        return Task.FromResult(Boms.ToList());
    }

    // ------------------------------------------------------------------ BOMهای تاریخ‌دار (مدل دوم فودکاست)

    /// <summary>فهرست BOM هر روز (boms/{date})؛ روزی که اینجا نیست = فهرست ثابت <see cref="Boms"/>.</summary>
    public Dictionary<DateOnly, List<ErpBom>> BomsByDate { get; } = new();
    /// <summary>اجزای BOM به ازای (PFA، روز)؛ مقدم بر <see cref="BomIngredients"/></summary>
    public Dictionary<(int PfaId, DateOnly Date), List<ErpIngredient>?> BomIngredientsByDate { get; } = new();
    public System.Collections.Concurrent.ConcurrentBag<DateOnly> BomsCalls { get; } = new();
    public System.Collections.Concurrent.ConcurrentBag<(int PfaId, DateOnly Date)> BomIngredientDateCalls { get; } = new();

    /// <summary>یک BOM (مثل ERP واقعی: ingredients = null در فهرست) که در روزهای from..to معتبر است.</summary>
    public FakeErpReader DatedBom(DateOnly from, DateOnly to, int bomId, int pfaId, string applyingDate, int version, params ErpIngredient[] ingredients)
    {
        for (var d = from; d <= to; d = d.AddDays(1))
        {
            if (!BomsByDate.TryGetValue(d, out var list)) BomsByDate[d] = list = new List<ErpBom>();
            list.Add(new ErpBom { Id = bomId, ProductFeatureApplicabilityId = pfaId, ApplyingDate = applyingDate + "T00:00:00", Version = version, Ingredients = null });
            BomIngredientsByDate[(pfaId, d)] = ingredients.ToList();
        }
        return this;
    }

    /// <summary>روزهایی که ERP برایشان فهرست BOM خالی می‌دهد.</summary>
    public FakeErpReader NoBomsOn(params DateOnly[] days)
    {
        foreach (var d in days) BomsByDate[d] = new List<ErpBom>();
        return this;
    }

    public Task<List<ErpFacility>> GetFacilitiesAsync(CancellationToken ct = default) => Task.FromResult(Facilities.ToList());

    public Task<List<ErpFinancialPeriod>> GetFinancialPeriodsAsync(CancellationToken ct = default) => Task.FromResult(Periods.ToList());

    public Task<decimal?> GetLastPurchasePriceAsync(int pfaId, CancellationToken ct = default)
    {
        Interlocked.Increment(ref LastPriceCalls);
        if (LastPriceError != null) return Task.FromException<decimal?>(LastPriceError);
        return Track(() => LastPrices.TryGetValue(pfaId, out var v) ? v : null);
    }

    /// <summary>هر فراخوانی کاردکس: (دوره، انبار، کالا)</summary>
    public System.Collections.Concurrent.ConcurrentBag<(int PeriodId, int FacilityId, int ProductId)> KardexCalls { get; } = new();

    public Task<List<ErpKardexItem>> GetKardexAsync(int periodId, int facilityId, int productId, CancellationToken ct = default)
    {
        KardexCalls.Add((periodId, facilityId, productId));
        return Track(() => Kardex.TryGetValue(productId, out var k) ? k.ToList() : new List<ErpKardexItem>());
    }

    /// <summary>خلاصه‌ی کاردکس دوره (initialQty هر کالا). null = ERP خطای غیرکلی داد (نامعلوم).</summary>
    public List<ErpKardexSummary>? KardexSummary { get; set; } = new();
    public Exception? KardexSummaryError { get; set; }
    public System.Collections.Concurrent.ConcurrentBag<(int PeriodId, int FacilityId)> KardexSummaryCalls { get; } = new();

    /// <summary>کالایی که در ERP موجودی اول دوره دارد.</summary>
    public FakeErpReader ErpOpening(int productId, decimal initialQty, decimal initialFee, int facilityId = 1)
    {
        KardexSummary ??= new();
        KardexSummary.Add(new ErpKardexSummary { ProductId = productId, FacilityId = facilityId, InitialQty = initialQty, InitialFee = initialFee });
        return this;
    }

    public Task<List<ErpKardexSummary>?> GetKardexSummaryAsync(int periodId, int facilityId, CancellationToken ct = default)
    {
        KardexSummaryCalls.Add((periodId, facilityId));
        if (KardexSummaryError != null) return Task.FromException<List<ErpKardexSummary>?>(KardexSummaryError);
        return Track(() => KardexSummary?.ToList());
    }

    public Task<decimal?> GetConversionRateAsync(int fromUnitId, int toUnitId, CancellationToken ct = default)
        => Track(() => Conversions.TryGetValue((fromUnitId, toUnitId), out var r) ? (decimal?)r : null);

    /// <summary>موجودی انبار (inventory-items). null = ERP خطای غیرکلی داد (نامعلوم).</summary>
    public List<ErpInventoryItem>? Inventory { get; set; } = new();
    public Exception? InventoryError { get; set; }
    public System.Collections.Concurrent.ConcurrentBag<(int FacilityId, DateOnly Date)> InventoryCalls { get; } = new();

    /// <summary>یک ردیف موجودی برای PFA (پیش‌فرض PFA = productId × 10).</summary>
    public FakeErpReader Stock(int productId, decimal onHand, int? pfaId = null, decimal unitFactor = 1, int facilityId = 1)
    {
        Inventory ??= new();
        var pfa = pfaId ?? productId * 10;
        var title = Products.FirstOrDefault(p => p.Id == productId)?.Title ?? ("#" + productId);
        Inventory.Add(new ErpInventoryItem { Id = Inventory.Count + 1, FacilityId = facilityId, PfaId = pfa, ProductId = productId, PfaTitle = title, OnHandQty = onHand, UnitFactor = unitFactor, UnitTitle = "واحد", IsActive = true });
        return this;
    }

    public Task<List<ErpInventoryItem>?> GetInventoryItemsAsync(int facilityId, DateOnly date, CancellationToken ct = default)
    {
        InventoryCalls.Add((facilityId, date));
        if (InventoryError != null) return Task.FromException<List<ErpInventoryItem>?>(InventoryError);
        return Task.FromResult(Inventory?.ToList());
    }
    // ------------------------------------------------------------------ BOM ingredients per PFA

    /// <summary>اجزای BOM به ازای PFA (مثل ERP واقعی). مقدار null = ERP خطای غیرکلی داد.</summary>
    public Dictionary<int, List<ErpIngredient>?> BomIngredients { get; } = new();
    public System.Collections.Concurrent.ConcurrentBag<int> BomIngredientCalls { get; } = new();
    public Exception? BomIngredientsError { get; set; }

    /// <summary>مثل ERP واقعی: BOM در boms/{date} با ingredients = null، اجزا فقط از مسیر به ازای PFA.</summary>
    public FakeErpReader RealBom(int pfaId, params ErpIngredient[] ingredients)
    {
        Boms.Add(new ErpBom { Id = pfaId, ProductFeatureApplicabilityId = pfaId, ApplyingDate = "2026-01-01T00:00:00", Version = 1, Ingredients = null });
        BomIngredients[pfaId] = ingredients.ToList();
        return this;
    }

    public Task<List<ErpIngredient>?> GetBomIngredientsAsync(int pfaId, DateOnly date, CancellationToken ct = default)
    {
        BomIngredientCalls.Add(pfaId);
        BomIngredientDateCalls.Add((pfaId, date));
        if (BomIngredientsError != null) return Task.FromException<List<ErpIngredient>?>(BomIngredientsError);
        return Track(() =>
        {
            if (BomIngredientsByDate.TryGetValue((pfaId, date), out var dated)) return dated?.ToList();
            if (BomIngredients.TryGetValue(pfaId, out var list)) return list?.ToList();
            var bom = Boms.FirstOrDefault(b => b.ProductFeatureApplicabilityId == pfaId);
            return bom?.Ingredients?.ToList() ?? new List<ErpIngredient>();
        });
    }

    // ------------------------------------------------------------------ purchase invoices

    public List<ErpPurchaseInvoiceHeader> InvoiceHeaders { get; } = new();
    /// <summary>جزئیات به ازای شناسه؛ null = خطای غیرکلی</summary>
    public Dictionary<int, ErpPurchaseInvoice?> InvoiceDetails { get; } = new();
    public int InvoiceListCalls;
    public System.Collections.Concurrent.ConcurrentBag<int> InvoiceDetailCalls { get; } = new();

    /// <summary>یک فاکتور با یک سطر (و رسیدهای متصل).</summary>
    public FakeErpReader Invoice(int id, string date, int pfaId, decimal fee, int unitId = 1, decimal qty = 1, int status = 2, params string[] referenceNos)
    {
        var iso = date + "T00:00:00";
        InvoiceHeaders.Add(new ErpPurchaseInvoiceHeader { Id = id, Date = iso, Status = status, Total = fee * qty, CreationDate = iso });
        InvoiceDetails[id] = new ErpPurchaseInvoice
        {
            Id = id, Date = iso, Status = status, Total = fee * qty, CreationDate = iso,
            Items = new List<ErpPurchaseInvoiceItem> { new() { Id = id * 10, ProductFeatureApplicabilityId = pfaId, Qty = qty, UnitId = unitId, Fee = fee } },
            InventoryTransactions = referenceNos.Select((r, i) => new ErpInvoiceInventoryTransaction { InventoryTransactionId = id * 100 + i, ReferenceNo = r }).ToList()
        };
        return this;
    }

    public Exception? InvoiceListError { get; set; }

    public Task<List<ErpPurchaseInvoiceHeader>> GetPurchaseInvoicesAsync(CancellationToken ct = default)
    {
        Interlocked.Increment(ref InvoiceListCalls);
        if (InvoiceListError != null) return Task.FromException<List<ErpPurchaseInvoiceHeader>>(InvoiceListError);
        return Task.FromResult(InvoiceHeaders.Select(h => new ErpPurchaseInvoiceHeader
        {
            Id = h.Id, Date = h.Date, Status = h.Status, Total = h.Total, CreationDate = h.CreationDate, LastModifiedOn = h.LastModifiedOn
        }).ToList());
    }

    /// <summary>خطای جزئیات یک صورتحساب (مثلاً JsonException برای پاسخ ناخوانا)</summary>
    public Dictionary<int, Exception> InvoiceDetailErrors { get; } = new();

    public Task<ErpPurchaseInvoice?> GetPurchaseInvoiceAsync(int invoiceId, CancellationToken ct = default)
    {
        InvoiceDetailCalls.Add(invoiceId);
        if (InvoiceDetailErrors.TryGetValue(invoiceId, out var detailError)) return Task.FromException<ErpPurchaseInvoice?>(detailError);
        return Track(() => InvoiceDetails.TryGetValue(invoiceId, out var d) ? d : null);
    }

    // ------------------------------------------------------------------ inventory item transactions

    /// <summary>قلم موجودی به ازای (انبار، PFA)</summary>
    public Dictionary<(int FacilityId, int PfaId), int> InventoryItemIds { get; } = new();
    /// <summary>گردش‌ها به ازای شناسه‌ی قلم؛ null = خطای غیرکلی</summary>
    public Dictionary<int, List<ErpInventoryTransaction>?> Transactions { get; } = new();
    public System.Collections.Concurrent.ConcurrentBag<int> TransactionCalls { get; } = new();
    public System.Collections.Concurrent.ConcurrentBag<(int, int)> InventoryItemIdCalls { get; } = new();

    /// <summary>گردش‌های یک PFA در انبار (قلم = 20000 + PFA).</summary>
    public FakeErpReader Moves(int pfaId, params ErpInventoryTransaction[] txs) => MovesAt(1, pfaId, txs);

    public FakeErpReader MovesAt(int facilityId, int pfaId, params ErpInventoryTransaction[] txs)
    {
        var itemId = 20000 + pfaId;
        InventoryItemIds[(facilityId, pfaId)] = itemId;
        Transactions[itemId] = txs.ToList();
        return this;
    }

    private static int _txSeq;

    /// <summary>یک گردش: sign +1 ورود، −1 خروج؛ date = yyyy-MM-dd.</summary>
    public static ErpInventoryTransaction Tx(int sign, string purpose, decimal qty, string date, string? referenceNo = null)
    {
        var n = Interlocked.Increment(ref _txSeq);
        return new ErpInventoryTransaction
        {
            InventoryItemTransactionType = sign,
            Purpose = purpose,
            Qty = qty,
            OccuredOn = date + "T00:00:00",
            CreationDate = date + "T08:00:00." + n.ToString("D7"),
            ReferenceNo = referenceNo ?? ("REF-" + n)
        };
    }

    public Task<int?> GetInventoryItemIdAsync(int facilityId, int pfaId, CancellationToken ct = default)
    {
        InventoryItemIdCalls.Add((facilityId, pfaId));
        return Track(() => InventoryItemIds.TryGetValue((facilityId, pfaId), out var id) ? (int?)id : null);
    }

    public Task<List<ErpInventoryTransaction>?> GetInventoryItemTransactionsAsync(int inventoryItemId, CancellationToken ct = default)
    {
        TransactionCalls.Add(inventoryItemId);
        return Track(() => Transactions.TryGetValue(inventoryItemId, out var t) ? t?.ToList() : new List<ErpInventoryTransaction>());
    }

    // ------------------------------------------------------------------ issuances (حواله)

    /// <summary>حواله‌ها به ازای انبار مبدأ (فیلتر FacilityId ERP)؛ جزئیات به ازای شناسه (null = خطای غیرکلی).</summary>
    public Dictionary<int, List<ErpIssuance>> Issuances { get; } = new();
    public Dictionary<int, ErpIssuance?> IssuanceDetails { get; } = new();
    public Exception? IssuancesError { get; set; }
    public System.Collections.Concurrent.ConcurrentBag<int> IssuanceListCalls { get; } = new();
    public System.Collections.Concurrent.ConcurrentBag<int> IssuanceDetailCalls { get; } = new();

    /// <summary>
    /// یک حواله از انبار مبدأ facilityId به destinationFacilityId (پیش‌فرض: انتقال تأییدشده، مثل ERP واقعی)؛
    /// date = yyyy-MM-dd (روز تهران)، lines = (PFA، مقدار، واحد).
    /// </summary>
    public FakeErpReader Transfer(int id, string date, int destinationFacilityId, string destinationTitle, int facilityId = 1,
        int status = 2, int purpose = 7, params (int PfaId, decimal Qty, int UnitId)[] lines)
    {
        var issuance = new ErpIssuance
        {
            Id = id, ReferenceNo = "1405-REF-" + id.ToString("D5"), OccuredOn = date + "T10:30:00", Status = status,
            StatusName = status == 2 ? "تایید شده" : status == 3 ? "رد شده" : "موقت", Purpose = purpose,
            PurposeTitle = purpose == 7 ? "انتقال" : "مصرف", DestinationFacilityId = destinationFacilityId,
            DestinationFacilityTitle = destinationTitle, Description = "",
            Items = lines.Select((l, i) => new ErpIssuanceItem
            {
                ProductFeatureApplicabilityId = l.PfaId, ProductFeatureApplicabilityTitle = "#" + l.PfaId, Qty = l.Qty, UnitId = l.UnitId,
                UnitTitle = "u" + l.UnitId, RowNo = i + 1
            }).ToList()
        };
        if (!Issuances.TryGetValue(facilityId, out var list)) Issuances[facilityId] = list = new List<ErpIssuance>();
        list.Add(issuance);
        IssuanceDetails[id] = issuance;
        return this;
    }

    public Task<List<ErpIssuanceHeader>> GetIssuancesAsync(int facilityId, CancellationToken ct = default)
    {
        IssuanceListCalls.Add(facilityId);
        if (IssuancesError != null) return Task.FromException<List<ErpIssuanceHeader>>(IssuancesError);
        // سرحواله بدون سطرها (مثل فهرست ERP)
        return Task.FromResult((Issuances.TryGetValue(facilityId, out var l) ? l : new List<ErpIssuance>())
            .Select(i => new ErpIssuanceHeader
            {
                Id = i.Id, ReferenceNo = i.ReferenceNo, OccuredOn = i.OccuredOn, Status = i.Status, StatusName = i.StatusName,
                Purpose = i.Purpose, PurposeTitle = i.PurposeTitle, DestinationFacilityId = i.DestinationFacilityId,
                DestinationFacilityTitle = i.DestinationFacilityTitle, Description = i.Description
            }).ToList());
    }

    public Task<ErpIssuance?> GetIssuanceAsync(int issuanceId, CancellationToken ct = default)
    {
        IssuanceDetailCalls.Add(issuanceId);
        return Track(() => IssuanceDetails.TryGetValue(issuanceId, out var d) ? d : null);
    }

    // ------------------------------------------------------------------ «گزارش وضعیت ERP» (فقط خواندن)

    /// <summary>سرسندهای هر نوع (بدون فیلتر؛ فیلتر بازه مثل ErpReader روی تاریخ سند در همین جعلی اعمال می‌شود)</summary>
    public Dictionary<ErpDocKind, List<ErpDocHeader>> Docs { get; } = new();
    /// <summary>خطای یک نوع سند (مثلاً خطای غیرکلی سفارش خرید)</summary>
    public Dictionary<ErpDocKind, Exception> DocErrors { get; } = new();
    /// <summary>اگر تنظیم شود همه‌ی فراخوانی‌های گزارش وضعیت این خطا را می‌دهند (ERP قطع)</summary>
    public Exception? StatusReportError { get; set; }
    /// <summary>اگر تنظیم شود GetDocumentsAsync تا کامل شدن آن منتظر می‌ماند (اجرای «در جریان»)</summary>
    public Task? DocsGate { get; set; }
    public Dictionary<string, List<ErpEnumOption>> Enums { get; } = new();
    public List<ErpBomInfo> BomInfos { get; } = new();
    public List<ErpParty> Parties { get; } = new();
    public Dictionary<ErpMasterKind, List<ErpNamedItem>> MasterLists { get; } = new();
    public List<ErpInventoryItem> AllInventory { get; } = new();
    public int StatusReportCalls;
    public List<string> Truncated { get; } = new();
    public IReadOnlyCollection<string> TruncatedLists => Truncated;

    public FakeErpReader Doc(ErpDocKind kind, ErpDocHeader d)
    {
        if (!Docs.TryGetValue(kind, out var list)) Docs[kind] = list = new List<ErpDocHeader>();
        list.Add(d);
        return this;
    }

    private Task<T> Status<T>(Func<T> f)
    {
        Interlocked.Increment(ref StatusReportCalls);
        if (StatusReportError != null) return Task.FromException<T>(StatusReportError);
        return Task.FromResult(f());
    }

    public async Task<ErpDocList> GetDocumentsAsync(ErpDocKind kind, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        if (DocsGate != null) await DocsGate;
        if (DocErrors.TryGetValue(kind, out var err)) { Interlocked.Increment(ref StatusReportCalls); throw err; }
        return await Status(() =>
        {
            var all = Docs.TryGetValue(kind, out var l) ? l : new List<ErpDocHeader>();
            var r = new ErpDocList(all.Where(d => TehranTime.DayOf(NSShemroonPricingApp.Infrastructure.ErpClient.ErpReader.DocDate(kind, d)) is { } day && day >= from && day <= to));
            r.Undated = all.Count(d => TehranTime.DayOf(NSShemroonPricingApp.Infrastructure.ErpClient.ErpReader.DocDate(kind, d)) == null);
            return r;
        });
    }

    public Task<List<ErpEnumOption>?> GetEnumAsync(string enumType, CancellationToken ct = default)
        => Status(() => Enums.TryGetValue(enumType, out var l) ? l.ToList() : null);

    public Task<List<ErpBomInfo>> GetBomInfosAsync(DateOnly date, CancellationToken ct = default) => Status(() => BomInfos.ToList());

    public Task<List<ErpParty>> GetPartiesAsync(CancellationToken ct = default) => Status(() => Parties.ToList());

    public Task<List<ErpNamedItem>> GetMasterListAsync(ErpMasterKind kind, CancellationToken ct = default)
        => Status(() => MasterLists.TryGetValue(kind, out var l) ? l.ToList() : new List<ErpNamedItem>());

    public Task<List<ErpInventoryItem>> GetAllInventoryItemsAsync(CancellationToken ct = default) => Status(() => AllInventory.ToList());

    /// <summary>فاز ۲: شمار فراخوانی‌های receipts?NotInvoiced=true</summary>
    public int NotInvoicedCalls;

    /// <summary>مثل فیلتر NotInvoiced ERP: رسیدهای خرید بازه که در inventoryTransactions هیچ جزئیات صورتحسابی نیامده‌اند.</summary>
    public async Task<ErpDocList?> GetNotInvoicedReceiptsAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        Interlocked.Increment(ref NotInvoicedCalls);
        // ERP: هر صورتحسابی که رسید را دارد (جزئیات یا خود فهرست)
        var linked = InvoiceDetails.Values.Where(d => d != null).SelectMany(d => d!.InventoryTransactions ?? new())
            .Concat((Docs.TryGetValue(ErpDocKind.PurchaseInvoices, out var invs) ? invs : new()).SelectMany(i => i.InventoryTransactions ?? new()))
            .Select(t => t.InventoryTransactionId).ToHashSet();
        var list = await GetDocumentsAsync(ErpDocKind.Receipts, from, to, ct);
        return new ErpDocList(list.Where(r => r.Purpose == 1 && !linked.Contains(r.Id)));
    }
}
