using System.Text.Json;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Io;
using Apex.Ledger.Reports;
using Apex.Ledger.Services;
using Apex.Persistence.Sqlite;
using Xunit;
using Domain = Apex.Ledger.Domain;

namespace Apex.Persistence.Sqlite.Tests;

/// <summary>
/// <b>CENSUS 6.12 — T2-179 finder, the 3.1(c) column (wave 15, track ka, IV-439).</b> The finder's two existing
/// fixtures (<see cref="CreditNotesAgainstPurchasesReloadTests"/>) both carry a ZERO 3.1(c) effect, so its exempt
/// column and its use in the 5R formula (books − (3.1(a) taxable + 3.1(c))) were unpinned: dropping the 3.1(c) term
/// from the 5R effect survived every test (mutation K4-M1). This is the MIXED legacy note — one taxed line and one
/// exempt line, so it posts Output tax and the returns read it as our outward note, netting BOTH 3.1(a) and 3.1(c).
///
/// <para>Odd paisa: 3 @ ₹123.45 taxed (18%, 33.33 / 33.33) plus 3 @ ₹123.45 exempt. Every figure is read off a book
/// saved and re-loaded through a <b>fresh</b> <see cref="SqliteCompanyStore"/>, and the return figures off the emitted
/// JSON bytes.</para>
/// </summary>
public sealed class CreditNotesAgainstPurchasesMixedNoteTests
{
    private static readonly DateOnly FyFrom = new(2024, 4, 1);
    private static readonly DateOnly FyTo = new(2025, 3, 31);

    [Fact]
    public void A_mixed_legacy_note_carries_its_exempt_leg_in_the_3_1_c_column_and_its_5R_effect_matches_the_filed_9C()
    {
        var c = Reload(MixedBook());

        using var g3b = JsonDocument.Parse(GstReturnJson.Gstr3b(c, FyFrom, FyTo));
        var filed31aTxval = g3b.RootElement.GetProperty("tbl3_1a_txval_paisa").GetInt64();
        var filed31c = g3b.RootElement.GetProperty("tbl3_1c_nil_exempt_nongst_paisa").GetInt64();
        Assert.Equal(-37_035L, filed31aTxval);
        Assert.Equal(-37_035L, filed31c);
        using var g9c = JsonDocument.Parse(GstReturnJson.Gstr9c(c, FyFrom, FyTo));
        var filed5R = g9c.RootElement.GetProperty("tbl5r_unreconciled_turnover_paisa").GetInt64();
        Assert.Equal(0L, filed5R);

        var row = Assert.Single(CreditNotesAgainstPurchases.Build(c, FyFrom, FyTo));
        Assert.True(row.FiledAsOutwardNote);
        Assert.Equal(-370.35m, row.Outward31aTaxable.Amount);
        Assert.Equal(-66.66m, row.Outward31aTax.Amount);
        Assert.Equal(-370.35m, row.Exempt31c.Amount);
        Assert.Equal(-740.70m, row.BooksTurnover.Amount);
        Assert.Equal(0m, row.Gstr9c5REffect.Amount);
        // The finder's columns are the filed figures, paisa for paisa.
        Assert.Equal(filed31c, (long)(row.Exempt31c.Amount * 100m));
        Assert.Equal(filed31aTxval, (long)(row.Outward31aTaxable.Amount * 100m));
        Assert.Equal(filed5R, (long)(row.Gstr9c5REffect.Amount * 100m));
    }

    /// <summary>A purchase of 7 Widgets @ 123.45, then a legacy Credit Note (against a SALES ledger, linked to that
    /// purchase) returning 3 Widgets (18%) and 3 Fresh Milk (exempt), each @ 123.45.</summary>
    private static Company MixedBook()
    {
        var c = CompanyFactory.CreateSeeded("Mixed Legacy Note Co", FyFrom);
        var gst = new GstService(c);
        gst.EnableGst(new GstConfig
        {
            HomeStateCode = "27", Gstin = "27AAPFU0939F1ZV", RegistrationType = GstRegistrationType.Regular,
            ApplicableFrom = FyFrom, Periodicity = GstReturnPeriodicity.Monthly,
        });
        var inv = new InventoryService(c);
        var grp = inv.CreateStockGroup("Goods");
        var nos = inv.CreateSimpleUnit("Nos", "Numbers", unitQuantityCode: "NOS");
        var widget = inv.CreateStockItem("Widget", grp.Id, nos.Id);
        widget.Gst = new StockItemGstDetails { HsnSac = "847130", Taxability = GstTaxability.Taxable, RateBasisPoints = 1800 };
        var milk = inv.CreateStockItem("Fresh Milk", grp.Id, nos.Id);
        milk.Gst = new StockItemGstDetails { HsnSac = "040110", Taxability = GstTaxability.Exempt };

        var ledgers = new LedgerService(c);
        var purchase = Add(c, "Purchase", "Purchase Accounts", true);
        var sales = Add(c, "Sales", "Sales Accounts", false);
        var supplier = Add(c, "Supplier", "Sundry Creditors", false);
        supplier.PartyGst = new PartyGstDetails
        { RegistrationType = GstRegistrationType.Regular, Gstin = "27AAACR5055K1Z5", StateCode = "27" };
        Guid TypeOf(VoucherBaseType b) => c.VoucherTypes.First(t => t.BaseType == b).Id;

        const decimal purchaseValue = 864.15m;
        var pTax = gst.ComputeInvoiceTax(new[] { new GstService.TaxableLine(new Money(purchaseValue), 1800) }, false, GstTaxDirection.Input);
        var pLines = new List<EntryLine>
        {
            new(purchase.Id, new Money(purchaseValue), DrCr.Debit),
            new(supplier.Id, new Money(purchaseValue + pTax.TotalTax.Amount), DrCr.Credit),
        };
        pLines.AddRange(pTax.TaxLines);
        var pDate = new DateOnly(2024, 5, 10);
        var p = ledgers.Post(new Voucher(Guid.NewGuid(), TypeOf(VoucherBaseType.Purchase), pDate, pLines,
            number: 1, partyId: supplier.Id,
            inventoryLines: new[] { new VoucherInventoryLine(widget.Id, c.MainLocation!.Id, 7m, new Money(123.45m)) }));

        const decimal taxedValue = 370.35m, exemptValue = 370.35m;
        var nTax = gst.ComputeInvoiceTax(new[] { new GstService.TaxableLine(new Money(taxedValue), 1800) }, false,
            GstTaxDirection.Output, reverseSides: true);
        Assert.Equal(66.66m, nTax.TotalTax.Amount);
        var nLines = new List<EntryLine>
        {
            new(sales.Id, new Money(taxedValue + exemptValue), DrCr.Debit),
            new(supplier.Id, new Money(taxedValue + exemptValue + nTax.TotalTax.Amount), DrCr.Credit),
        };
        nLines.AddRange(nTax.TaxLines);
        var noteId = Guid.NewGuid();
        c.AddCreditDebitNoteLink(new GstCreditDebitNoteLink(Guid.NewGuid(), noteId, CdnType.Credit, p.Id, "1", pDate, "01 Sales return"));
        ledgers.Post(new Voucher(noteId, TypeOf(VoucherBaseType.CreditNote), new DateOnly(2024, 6, 10), nLines,
            number: 1, partyId: supplier.Id,
            inventoryLines: new[]
            {
                new VoucherInventoryLine(widget.Id, c.MainLocation!.Id, 3m, new Money(123.45m)),
                new VoucherInventoryLine(milk.Id, c.MainLocation!.Id, 3m, new Money(123.45m)),
            }));
        return c;
    }

    private static Company Reload(Company original)
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"apex-cn-mixed-{Guid.NewGuid():N}.db");
        try
        {
            using (var write = new SqliteCompanyStore(dbPath))
                write.Save(original);
            using var read = new SqliteCompanyStore(dbPath);
            return read.Load(original.Id)!;
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { File.Delete(dbPath); } catch (IOException) { }
        }
    }

    private static Domain.Ledger Add(Company c, string name, string groupName, bool openingIsDebit)
    {
        var l = new Domain.Ledger(Guid.NewGuid(), name, c.FindGroupByName(groupName)!.Id, Money.Zero, openingIsDebit);
        c.AddLedger(l);
        return l;
    }
}
