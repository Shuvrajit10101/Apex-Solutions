using System;
using System.Linq;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Reports;
using Apex.Ledger.Services;
using Apex.Desktop.Services;
using Xunit;

namespace Apex.Desktop.Tests;

/// <summary>
/// T2-246 (3) (wave 21, review of track ra; census 6.5; IV-661): the year's-receipts arm of
/// <see cref="TcsNotCollectedReport.RoundedToNil"/>. A s.206C(1H) sale that takes the year's receipts over 50,00,000 by so
/// little that 0.1% of the excess is under half a rupee crossed its threshold: its row is a tax that rounds to nil, and
/// the Nature of Goods Summary does not count it as below threshold. The test that came with the fix has only a 6CR sale
/// below the threshold and a scrap line with no threshold, so reading the sale's own value instead of the year's left
/// every test green (review mutation R7).
/// <para>Financial year 2024-25. Nut is 6CR at GST 12%. S-1 is 300 at 9,999.99: 33,59,996.64 with GST. S-2 is 1 at
/// 14,64,500: 16,40,240.00, so the year stands at 50,00,236.64, which is 236.64 over, and 0.1% of that is 0.24. S-3 is 250
/// at 9,999.99: 27,99,997.20, all of it over, and collects 2,800. Every figure is read off a book loaded by a fresh
/// store.</para>
/// </summary>
public sealed class TcsYearThresholdCrossedRoundsToNilTests
{
    [Fact]
    public void A_sale_that_crosses_the_years_threshold_by_a_tax_under_half_a_rupee_reads_rounds_to_nil()
    {
        using var n = new NcBook("ranil");
        var c = n.Company;
        var start = new DateOnly(2024, 4, 1);
        (c.FinancialYearStart, c.BooksBeginFrom, c.Gst!.ApplicableFrom) = (start, start, start);
        new TdsTcsService(c).EnableTcs(new TcsConfig { Tan = "MUMA12345B" });
        c.FindStockItem(n.K.NutId)!.TcsNatureOfGoodsId = c.FindNatureOfGoodsByCode("6CR")!.Id;
        var buyer = c.FindLedger(n.K.CustomerId)!;
        (buyer.TcsApplicable, buyer.CollecteeType, buyer.PartyPan) = (true, CollecteeType.Individual, "AAPFU0939F");
        n.K.Save();

        Guid Post(string bill, int day, string qty, string rate)
        {
            var entry = n.K.NewInvoice(VoucherBaseType.Sales, day);
            MaBook.Key(entry, 0, n.K.NutId, qty, rate);
            var allocation = entry.InvoiceBillAllocations.Single();
            (allocation.Name, allocation.DueDateText) = (bill, ApexDate.Format(n.Book.On(20)));
            return n.K.Accept(entry);
        }

        var first = Post("S-1", 5, "300", "9999.99");
        var second = Post("S-2", 6, "1", "1464500");
        var third = Post("S-3", 7, "250", "9999.99");

        var book = n.Reload();
        (string Ledger, decimal Assessable, decimal Tcs) Stamp(Guid id)
        {
            var line = book.FindVoucher(id)!.Lines.Single(l => l.HasTcs);
            return (book.FindLedger(line.LedgerId)!.Name, line.Tcs!.AssessableValue.Amount, line.Tcs.TcsAmount.Amount);
        }
        Assert.Equal(("Orbit Traders", 3_359_996.64m, 0m), Stamp(first));
        Assert.Equal(("Orbit Traders", 1_640_240.00m, 0m), Stamp(second));   // crossed, and nil to the rupee
        Assert.Equal(("TCS Payable", 2_799_997.20m, 2_800m), Stamp(third));

        var asOf = start.AddDays(300);
        var rows = Report.BuildTcsNotCollected(book, asOf).Rows;
        Assert.Equal(2, rows.Count);
        var below = rows.Single(r => r.Assessable.Amount == 3_359_996.64m);
        Assert.False(below.RoundsToNil);
        Assert.Equal(1_640_003.36m, below.Shortfall.Amount);
        var nil = rows.Single(r => r.Assessable.Amount == 1_640_240.00m);
        Assert.True(nil.RoundsToNil, "the sale took the year's receipts to 50,00,236.64, over the 50,00,000 threshold");
        Assert.Equal(5_000_236.64m, nil.CumulativeInFy.Amount);

        var summary = Report.BuildTcsNatureSummary(book, asOf).Rows.Single(r => r.Code == "6CR");
        Assert.Equal(1, summary.BelowThresholdCount);   // S-1 only
        Assert.Equal(2_800m, summary.Collected.Amount);
    }
}
