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
/// 🔴 <b>CENSUS 6.12 — <c>T2-166</c> PURCHASE LIMB AND <c>T2-179</c> (wave 15, track ka, IV-439).</b> A LEGACY credit
/// note linked to a PURCHASE (the shape the screen has refused since T2-164 and the import refuses since IV-438) is
/// kept as posted, and the <see cref="CreditNotesAgainstPurchases"/> finder explains, note by note, the GSTR-9C 5R
/// figure such a note leaves: <b>−37,035 paisa</b> on the exempt fixture. The TAXED legacy twin is pinned too — it
/// posts Output tax, so the returns read it as our outward note.
///
/// <para>Odd-paisa figures (7 and 3 @ ₹123.45; the 18% tax on the note splits 33.33 / 33.33). Every figure is read
/// off a book saved and re-loaded through a <b>fresh</b> <see cref="SqliteCompanyStore"/>, and the return figures off
/// the emitted JSON bytes.</para>
/// </summary>
public sealed class CreditNotesAgainstPurchasesReloadTests
{
    private static readonly DateOnly FyFrom = new(2024, 4, 1);
    private static readonly DateOnly FyTo = new(2025, 3, 31);
    private const string GstinOwn = "27AAPFU0939F1ZV";
    private const string GstinSupplier = "27AAACR5055K1Z5";

    /// <summary>
    /// The exempt legacy note: the returns skip it (3.1(c) 0, GSTR-1 exempt 0), the books do not (Dr Sales 370.35),
    /// so GSTR-9C 5R files −37,035 paisa — and the finder's single row carries exactly that 5R effect, so the
    /// figure is explained rather than unexplained. Σ finder 5R effect == the filed 5R, paisa for paisa.
    /// </summary>
    [Fact]
    public void The_exempt_legacy_note_is_listed_with_the_5R_effect_the_filed_9C_carries()
    {
        var c = Reload(Book(taxed: false));
        Assert.NotNull(Assert.Single(c.CreditDebitNoteLinks).OriginalInvoiceVoucherId); // the legacy link survived

        using var g3b = JsonDocument.Parse(GstReturnJson.Gstr3b(c, FyFrom, FyTo));
        Assert.Equal(0L, g3b.RootElement.GetProperty("tbl3_1c_nil_exempt_nongst_paisa").GetInt64());
        Assert.Equal(0L, g3b.RootElement.GetProperty("tbl3_1a_txval_paisa").GetInt64());
        using var g9c = JsonDocument.Parse(GstReturnJson.Gstr9c(c, FyFrom, FyTo));
        var filed5R = g9c.RootElement.GetProperty("tbl5r_unreconciled_turnover_paisa").GetInt64();
        Assert.Equal(-37_035L, filed5R);

        var row = Assert.Single(CreditNotesAgainstPurchases.Build(c, FyFrom, FyTo));
        Assert.False(row.FiledAsOutwardNote);
        Assert.Equal("Supplier", row.Party);
        Assert.Equal("Purchase No. 1 dated 10-May-2024", row.Original);
        Assert.Equal(new DateOnly(2024, 6, 10), row.Date);
        Assert.Equal(0m, row.Outward31aTaxable.Amount);
        Assert.Equal(0m, row.Outward31aTax.Amount);
        Assert.Equal(0m, row.Exempt31c.Amount);
        Assert.Equal(-370.35m, row.BooksTurnover.Amount);
        Assert.Equal(-370.35m, row.Gstr9c5REffect.Amount);
        Assert.Equal(filed5R, (long)(row.Gstr9c5REffect.Amount * 100m));
    }

    /// <summary>
    /// 🔴 THE TAXED LEGACY TWIN (T2-179: "no test pins the taxed twin"). It posted Output tax on the DEBIT side, so
    /// the returns read it as our outward note: 3.1(a) moves by −37,035 taxable and −3,333 / −3,333 CGST / SGST, it
    /// files one GSTR-1 cdnr row against the purchase's number, and 9C 5R is 0 because the books moved by the same
    /// value. This is the AS-POSTED reading IV-439 decides to keep — not a vendor behaviour (the vendor's screen
    /// cannot key this shape) — and the finder lists it with "filed as an outward note" so the operator can see it.
    /// </summary>
    [Fact]
    public void The_taxed_legacy_twin_files_as_an_outward_note_and_the_finder_says_so()
    {
        var c = Reload(Book(taxed: true));

        using var g3b = JsonDocument.Parse(GstReturnJson.Gstr3b(c, FyFrom, FyTo));
        Assert.Equal(-37_035L, g3b.RootElement.GetProperty("tbl3_1a_txval_paisa").GetInt64());
        Assert.Equal(-3_333L, g3b.RootElement.GetProperty("tbl3_1a_camt_paisa").GetInt64());
        Assert.Equal(-3_333L, g3b.RootElement.GetProperty("tbl3_1a_samt_paisa").GetInt64());
        using var g1 = JsonDocument.Parse(GstReturnJson.Gstr1(c, FyFrom, FyTo));
        var cdnr = Assert.Single(g1.RootElement.GetProperty("cdnr").EnumerateArray());
        Assert.Equal("1", cdnr.GetProperty("orig_inum").GetString());
        using var g9c = JsonDocument.Parse(GstReturnJson.Gstr9c(c, FyFrom, FyTo));
        Assert.Equal(0L, g9c.RootElement.GetProperty("tbl5r_unreconciled_turnover_paisa").GetInt64());

        var row = Assert.Single(CreditNotesAgainstPurchases.Build(c, FyFrom, FyTo));
        Assert.True(row.FiledAsOutwardNote);
        Assert.Equal(-370.35m, row.Outward31aTaxable.Amount);
        Assert.Equal(-66.66m, row.Outward31aTax.Amount);
        Assert.Equal(0m, row.Exempt31c.Amount);
        Assert.Equal(-370.35m, row.BooksTurnover.Amount);
        Assert.Equal(0m, row.Gstr9c5REffect.Amount);
        // The finder's 3.1(a) columns ARE the filed 3.1(a) (the purchase contributes nothing outward).
        Assert.Equal(g3b.RootElement.GetProperty("tbl3_1a_txval_paisa").GetInt64(), (long)(row.Outward31aTaxable.Amount * 100m));
        Assert.Equal(g3b.RootElement.GetProperty("tbl3_1a_camt_paisa").GetInt64() + g3b.RootElement.GetProperty("tbl3_1a_samt_paisa").GetInt64(),
            (long)(row.Outward31aTax.Amount * 100m));
    }

    /// <summary>A cancelled legacy note counts nowhere: no finder row, and 9C 5R is 0 (the books do not move).</summary>
    [Fact]
    public void A_cancelled_legacy_note_is_not_listed_and_leaves_5R_at_zero()
    {
        var book = Book(taxed: false);
        var note = book.Vouchers.Single(v => book.FindVoucherType(v.TypeId)!.BaseType == VoucherBaseType.CreditNote);
        new LedgerService(book).Cancel(note.Id);
        var c = Reload(book);

        Assert.Empty(CreditNotesAgainstPurchases.Build(c, FyFrom, FyTo));
        using var g9c = JsonDocument.Parse(GstReturnJson.Gstr9c(c, FyFrom, FyTo));
        Assert.Equal(0L, g9c.RootElement.GetProperty("tbl5r_unreconciled_turnover_paisa").GetInt64());
    }

    /// <summary>The controls: a credit note linked to a SALE, and a DEBIT note linked to the purchase (the vendor's
    /// purchase-return shape), are not legacy residue and are never listed.</summary>
    [Fact]
    public void A_purchase_linked_debit_note_and_a_sales_linked_credit_note_are_not_listed()
    {
        var c = Book(taxed: false);
        var link = Assert.Single(c.CreditDebitNoteLinks);
        c.RemoveCreditDebitNoteLink(link);
        c.AddCreditDebitNoteLink(new GstCreditDebitNoteLink(Guid.NewGuid(), link.CdnVoucherId, CdnType.Debit,
            link.OriginalInvoiceVoucherId, "1", link.OriginalInvoiceDate, "01 Sales return"));
        Assert.Empty(CreditNotesAgainstPurchases.Build(Reload(c), FyFrom, FyTo));

        // The same CREDIT note re-linked to a SALE of ours: the shape the screen offers, not legacy residue.
        var debitLink = Assert.Single(c.CreditDebitNoteLinks);
        c.RemoveCreditDebitNoteLink(debitLink);
        var debtor = Add(c, "Buyer", "Sundry Debtors", true);
        var sale = new LedgerService(c).Post(new Voucher(Guid.NewGuid(),
            c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Sales).Id, new DateOnly(2024, 5, 20),
            new List<EntryLine>
            {
                new(debtor.Id, new Money(500m), DrCr.Debit),
                new(c.Ledgers.Single(l => l.Name == "Sales").Id, new Money(500m), DrCr.Credit),
            },
            number: 1, partyId: debtor.Id));
        c.AddCreditDebitNoteLink(new GstCreditDebitNoteLink(Guid.NewGuid(), link.CdnVoucherId, CdnType.Credit,
            sale.Id, "1", sale.Date, "01 Sales return"));
        Assert.Empty(CreditNotesAgainstPurchases.Build(Reload(c), FyFrom, FyTo));
    }

    // ================================================================ fixture

    /// <summary>A purchase of 7 @ 123.45 from a registered supplier, then the LEGACY shape: a Credit Note returning 3 @
    /// 123.45 against a SALES ledger, linked to that purchase (as the screen allowed before T2-164). Taxed: 18% intra-state,
    /// Output legs on the DEBIT side as the engine posts a sales return.</summary>
    internal static Company Book(bool taxed)
    {
        var c = CompanyFactory.CreateSeeded("Legacy Note Co", FyFrom);
        var gst = new GstService(c);
        gst.EnableGst(new GstConfig
        {
            HomeStateCode = "27", Gstin = GstinOwn, RegistrationType = GstRegistrationType.Regular,
            ApplicableFrom = FyFrom, Periodicity = GstReturnPeriodicity.Monthly,
        });
        var inv = new InventoryService(c);
        var grp = inv.CreateStockGroup("Goods");
        var nos = inv.CreateSimpleUnit("Nos", "Numbers", unitQuantityCode: "NOS");
        var item = inv.CreateStockItem(taxed ? "Widget" : "Fresh Milk", grp.Id, nos.Id);
        item.Gst = taxed
            ? new StockItemGstDetails { HsnSac = "847130", Taxability = GstTaxability.Taxable, RateBasisPoints = 1800 }
            : new StockItemGstDetails { HsnSac = "040110", Taxability = GstTaxability.Exempt };

        var ledgers = new LedgerService(c);
        var purchase = Add(c, "Purchase", "Purchase Accounts", true);
        var sales = Add(c, "Sales", "Sales Accounts", false);
        var supplier = Add(c, "Supplier", "Sundry Creditors", false);
        supplier.PartyGst = new PartyGstDetails
        { RegistrationType = GstRegistrationType.Regular, Gstin = GstinSupplier, StateCode = "27" };
        Guid TypeOf(VoucherBaseType b) => c.VoucherTypes.First(t => t.BaseType == b).Id;

        const decimal purchaseValue = 864.15m;
        var pTax = taxed
            ? gst.ComputeInvoiceTax(new[] { new GstService.TaxableLine(new Money(purchaseValue), 1800) }, false, GstTaxDirection.Input)
            : null;
        var pTaxTotal = pTax?.TotalTax.Amount ?? 0m;
        var pLines = new List<EntryLine>
        {
            new(purchase.Id, new Money(purchaseValue), DrCr.Debit),
            new(supplier.Id, new Money(purchaseValue + pTaxTotal), DrCr.Credit),
        };
        if (pTax is not null) pLines.AddRange(pTax.TaxLines);
        var pDate = new DateOnly(2024, 5, 10);
        var p = ledgers.Post(new Voucher(Guid.NewGuid(), TypeOf(VoucherBaseType.Purchase), pDate, pLines,
            number: 1, partyId: supplier.Id,
            inventoryLines: new[] { new VoucherInventoryLine(item.Id, c.MainLocation!.Id, 7m, new Money(123.45m)) }));

        const decimal noteValue = 370.35m;
        var nTax = taxed
            ? gst.ComputeInvoiceTax(new[] { new GstService.TaxableLine(new Money(noteValue), 1800) }, false,
                GstTaxDirection.Output, reverseSides: true)
            : null;
        var nTaxTotal = nTax?.TotalTax.Amount ?? 0m;
        if (taxed) Assert.Equal(66.66m, nTaxTotal);
        var nLines = new List<EntryLine>
        {
            new(sales.Id, new Money(noteValue), DrCr.Debit),
            new(supplier.Id, new Money(noteValue + nTaxTotal), DrCr.Credit),
        };
        if (nTax is not null) nLines.AddRange(nTax.TaxLines);
        var noteId = Guid.NewGuid();
        c.AddCreditDebitNoteLink(new GstCreditDebitNoteLink(Guid.NewGuid(), noteId, CdnType.Credit, p.Id, "1", pDate, "01 Sales return"));
        ledgers.Post(new Voucher(noteId, TypeOf(VoucherBaseType.CreditNote), new DateOnly(2024, 6, 10), nLines,
            number: 1, partyId: supplier.Id,
            inventoryLines: new[] { new VoucherInventoryLine(item.Id, c.MainLocation!.Id, 3m, new Money(123.45m)) }));
        return c;
    }

    private static Company Reload(Company original)
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"apex-cn-on-purchase-{Guid.NewGuid():N}.db");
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
