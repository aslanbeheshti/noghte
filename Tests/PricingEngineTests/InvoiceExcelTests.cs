using ClosedXML.Excel;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Domain.Entities;

namespace PricingEngineTests;

/// <summary>اکسل تک‌فاکتور برای شعبه: همان محتوای چاپ A5، بدون روش/مبنای قیمت، «ناقص»، ٪ افزایش و «سند سپیدار».</summary>
public class InvoiceExcelTests
{
    [Theory]
    [InlineData("حواله انتقال — درخواست شعبه فرش باکس باغ فردوس — سند سپیدار 1957", "حواله انتقال — درخواست شعبه فرش باکس باغ فردوس")]
    [InlineData("سند سپیدار ۱۹۵۷ — ارسال صبح", "— ارسال صبح")]
    [InlineData("بدون شماره سند", "بدون شماره سند")]
    [InlineData(null, "")]
    public void BranchNote_RemovesSepidarReference(string? note, string expected)
        => Assert.Equal(expected, ExcelExportService.BranchNote(note));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InvoicesExport_FirstSheetShowsEachInvoiceWithItsLines(bool showMarkup)
    {
        var v = new Invoice
        {
            Number = "050715-002", IssueDate = new DateOnly(2026, 10, 7), SendDate = new DateOnly(2026, 10, 6), PriceDate = new DateOnly(2026, 10, 6),
            BranchTitle = "انبار شعبه باغ فردوس", Source = InvoiceSources.Transfer, ErpReferenceNo = "1405-01-02-0000325", Total = 2500,
            Lines =
            {
                new InvoiceLine { RowNo = 1, Code = "2119015", Title = "سس کچاپ", Unit = "عدد", Qty = 10, UnitPrice = 200, BaseUnitPrice = 180, MarkupPct = 11.11m, LineTotal = 2000 },
                new InvoiceLine { RowNo = 2, Code = "2119016", Title = "سس لمون", Unit = "عدد", Qty = 1, UnitPrice = 500, BaseUnitPrice = 500, LineTotal = 500 }
            }
        };

        using var ms = new MemoryStream(ExcelExportService.BuildInvoices(new[] { v }, "ریال", showMarkup));
        using var wb = new XLWorkbook(ms);
        var ws = wb.Worksheet(1);
        Assert.Equal("ریز فاکتورها", ws.Name);
        Assert.Contains("050715-002", ws.Cell(2, 1).GetString());
        Assert.Contains("انبار شعبه باغ فردوس", ws.Cell(2, 1).GetString());
        Assert.Equal(2500, ws.Cell(2, 7).GetValue<decimal>());
        Assert.Equal("سس کچاپ", ws.Cell(3, 3).GetString());
        Assert.Equal(2000, ws.Cell(3, 7).GetValue<decimal>());
        Assert.Equal("سس لمون", ws.Cell(4, 3).GetString());
        Assert.Equal(showMarkup, ws.Row(1).CellsUsed().Any(c => c.GetString().Contains("افزایش")));
        Assert.NotNull(wb.Worksheet("خلاصه فاکتورها"));
        Assert.NotNull(wb.Worksheet("اقلام"));
    }

    [Fact]
    public void InvoiceSheet_HasLinesAndTotal_WithoutInternalFields()
    {
        var v = new Invoice
        {
            Number = "050715-002", IssueDate = new DateOnly(2026, 10, 7), SendDate = new DateOnly(2026, 10, 6),
            BranchTitle = "انبار شعبه باغ فردوس", Source = InvoiceSources.Transfer, ErpReferenceNo = "1405-01-02-0000325",
            Method = InvoiceMethods.Avg, PriceDate = new DateOnly(2026, 10, 6), PriceWarning = "هشدار داخلی",
            Note = "حواله انتقال — سند سپیدار 1957", Total = 2500,
            Lines =
            {
                new InvoiceLine { RowNo = 1, Code = "2119015", Title = "سس کچاپ", Unit = "عدد", Qty = 10, UnitPrice = 200, BaseUnitPrice = 180, MarkupPct = 11.11m, LineTotal = 2000, Incomplete = true },
                new InvoiceLine { RowNo = 2, Code = "2119016", Title = "سس لمون", Unit = "عدد", Qty = 1, UnitPrice = 500, BaseUnitPrice = 500, LineTotal = 500 }
            }
        };

        using var ms = new MemoryStream(ExcelExportService.BuildInvoiceSheet(v, "ریال", "نگین سلامت شمرون"));
        using var wb = new XLWorkbook(ms);
        var ws = wb.Worksheet(1);
        var text = string.Join("|", ws.CellsUsed().Select(c => c.GetFormattedString()));

        Assert.True(ws.RightToLeft);
        Assert.Contains("050715-002", text);
        Assert.Contains("انبار شعبه باغ فردوس", text);
        Assert.Contains("1405-01-02-0000325", text);
        Assert.Contains("سس کچاپ", text);
        Assert.Contains("2,500", text);
        Assert.Contains("توضیحات: حواله انتقال", text);

        foreach (var hidden in new[] { "سپیدار", "میانگین متحرک", "مبنای قیمت", "روش", "ناقص", "هشدار داخلی", "افزایش", "پایه", "180", "11.11" })
            Assert.DoesNotContain(hidden, text);
    }
}
