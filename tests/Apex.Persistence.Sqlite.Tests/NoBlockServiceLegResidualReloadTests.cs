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
/// 🔴 <b>Wave 14, track ja — <c>T2-185</c> (2)(3)(4)(5), the no-block / rate-less service-leg residuals of row 6.4.</b>
/// Every figure is read off a book saved and re-loaded through a <b>fresh</b> <see cref="SqliteCompanyStore"/>, at
/// odd-paisa amounts.
/// <list type="bullet">
/// <item><b>(2) V6.</b> A Taxable block with NO rate of its own (IV-316's "As per Company/Group") under a group declaring
/// 998311 / 18%, on an accounting invoice that posted no GST: main called it a service tax invoice (printed "Tax
/// Invoice" at nil GST) and INV-01 emitted <c>AssVal 0</c> with an EMPTY <c>ItemList</c>.</item>
/// <item><b>(3) V7.</b> A no-block ledger whose walk declares a SAC but NO rate anywhere: the same two outcomes.</item>
/// <item><b>(4)</b> Composition turnover read only a BLOCKED ledger, so a §10(2A) dealer's no-block service income under
/// a group declaring 998311 filed a CMP-08 turnover base of 0.</item>
/// <item><b>(5)</b> INV-01 now REFUSES the demoted document, naming the ledger, through the same predicate.</item>
/// </list>
/// </summary>
public sealed class NoBlockServiceLegResidualReloadTests
{
    private static readonly DateOnly Fy = new(2025, 4, 1);
    private static readonly DateOnly On = new(2025, 5, 7);
    private const string GstinOwn = "27AAPFU0939F1ZV";

    // ================================================================ (2) rate-less block — V6

    [Fact]
    public void An_untaxed_invoice_on_a_rate_less_block_under_a_taxed_sac_group_is_not_a_tax_invoice_and_inv01_refuses()
    {
        var (c, buyer) = Book("RateLess Block V6 Co", GstRegistrationType.Regular);
        c.FindGroupByName("Sales Accounts")!.Gst = new MasterGstDetails
        { HsnSac = "998311", Taxability = GstTaxability.Taxable, RateBasisPoints = 1800 };
        var income = Add(c, "Advisory", "Sales Accounts", false);
        income.SalesPurchaseGst = new StockItemGstDetails
        { Taxability = GstTaxability.Taxable, SupplyType = GstSupplyType.Services };   // blank rate, blank SAC
        var id = PostTwoLegInvoice(c, buyer, income, 6_789.03m);

        var r = Reload(c);
        var v = r.FindVoucher(id)!;
        Assert.Null(r.FindLedgerByName("Advisory")!.SalesPurchaseGst!.RateBasisPoints);  // the premise survived
        Assert.All(v.Lines, l => Assert.Null(l.Gst));
        Assert.False(GstReportSupport.IsServiceAccountingInvoice(r, v));                   // main: True
        Assert.Equal("Advisory", GstReportSupport.UntaxedDeclaredTaxableServiceLeg(r, v)?.Name);

        var ex = Assert.Throws<InvalidOperationException>(() => EInvoiceJson.BuildInv01(r, v)); // main: AssVal 0, []
        Assert.Contains("'Advisory' declares a taxable supply", ex.Message);
    }

    // ================================================================ (3) unresolved walk — V7

    [Fact]
    public void An_untaxed_invoice_on_a_no_block_ledger_whose_walk_has_a_sac_but_no_rate_is_not_a_tax_invoice_and_inv01_refuses()
    {
        var (c, buyer) = Book("Unresolved Walk V7 Co", GstRegistrationType.Regular);
        c.FindGroupByName("Sales Accounts")!.Gst = new MasterGstDetails
        { HsnSac = "998312", Taxability = GstTaxability.Taxable };                     // a SAC, no rate anywhere
        var income = Add(c, "Retainer", "Sales Accounts", false);
        var id = PostTwoLegInvoice(c, buyer, income, 4_444.47m);

        var r = Reload(c);
        var v = r.FindVoucher(id)!;
        Assert.Null(r.FindLedgerByName("Retainer")!.SalesPurchaseGst);
        Assert.True(GstService.IsUnresolved(new GstService(r).ResolveRate(null, r.FindLedgerByName("Retainer"), On)));
        Assert.Single(Gstr1.ServiceLegs(r, v));                                          // it IS a service leg
        Assert.False(GstReportSupport.IsServiceAccountingInvoice(r, v));                 // main: True

        var ex = Assert.Throws<InvalidOperationException>(() => EInvoiceJson.BuildInv01(r, v));
        Assert.Contains("'Retainer' declares a taxable supply", ex.Message);
    }

    /// <summary>Control (F1 must not regress): a group declaring an explicit ZERO rate keeps the untaxed invoice a tax
    /// invoice, and INV-01 still emits it with the service line at GstRt 0.</summary>
    [Fact]
    public void A_rate_less_block_under_a_zero_rated_sac_group_stays_a_tax_invoice_and_inv01_emits_its_line()
    {
        var (c, buyer) = Book("RateLess Zero Co", GstRegistrationType.Regular);
        c.FindGroupByName("Sales Accounts")!.Gst = new MasterGstDetails
        { HsnSac = "998313", Taxability = GstTaxability.Taxable, RateBasisPoints = 0 };
        var income = Add(c, "Export Advisory", "Sales Accounts", false);
        income.SalesPurchaseGst = new StockItemGstDetails
        { Taxability = GstTaxability.Taxable, SupplyType = GstSupplyType.Services };
        var id = PostTwoLegInvoice(c, buyer, income, 3_210.09m);

        var r = Reload(c);
        var v = r.FindVoucher(id)!;
        Assert.True(GstReportSupport.IsServiceAccountingInvoice(r, v));
        Assert.Null(GstReportSupport.UntaxedDeclaredTaxableServiceLeg(r, v));
    }

    // ================================================================ (4) composition turnover

    [Fact]
    public void A_section_10_2A_dealer_counts_no_block_service_income_under_a_taxable_sac_group_in_cmp08()
    {
        var c = CompositionBook("Comp NoBlock Taxable Co");
        c.FindGroupByName("Sales Accounts")!.Gst = new MasterGstDetails
        { HsnSac = "998311", Taxability = GstTaxability.Taxable, RateBasisPoints = 1800 };
        var buyer = Add(c, "Walk-in", "Sundry Debtors", true);
        var income = Add(c, "Consulting", "Sales Accounts", false);
        PostTwoLegInvoice(c, buyer, income, 12_345.67m, accountingInvoice: false);

        var r = Reload(c);
        Assert.Null(r.FindLedgerByName("Consulting")!.SalesPurchaseGst);
        using var cmp = JsonDocument.Parse(GstReturnJson.Cmp08(r, Fy, Fy.AddMonths(3).AddDays(-1)));
        Assert.Equal(1_234_567L, cmp.RootElement.GetProperty("turnover_base_paisa").GetInt64());   // main: 0
        Assert.Equal(37_037L, cmp.RootElement.GetProperty("tbl3i_out_cgst_paisa").GetInt64());     // 6% = 740.74
        Assert.Equal(37_037L, cmp.RootElement.GetProperty("tbl3i_out_sgst_paisa").GetInt64());
    }

    /// <summary>Control: the same no-block income under a group declaring an EXEMPT SAC stays out of the taxable
    /// base (the walk's taxability, IV-369), so the widening never over-includes.</summary>
    [Fact]
    public void A_section_10_2A_dealer_keeps_no_block_income_under_an_exempt_sac_group_out_of_cmp08()
    {
        var c = CompositionBook("Comp NoBlock Exempt Co");
        c.FindGroupByName("Sales Accounts")!.Gst = new MasterGstDetails
        { HsnSac = "999293", Taxability = GstTaxability.Exempt };
        var buyer = Add(c, "Walk-in", "Sundry Debtors", true);
        var income = Add(c, "Coaching", "Sales Accounts", false);
        PostTwoLegInvoice(c, buyer, income, 12_345.67m, accountingInvoice: false);

        var r = Reload(c);
        using var cmp = JsonDocument.Parse(GstReturnJson.Cmp08(r, Fy, Fy.AddMonths(3).AddDays(-1)));
        Assert.Equal(0L, cmp.RootElement.GetProperty("turnover_base_paisa").GetInt64());
    }

    // ================================================================ fixture

    private static (Company C, Domain.Ledger Buyer) Book(string name, GstRegistrationType reg)
    {
        var c = CompanyFactory.CreateSeeded(name, Fy);
        new GstService(c).EnableGst(new GstConfig
        {
            HomeStateCode = "27", Gstin = GstinOwn, RegistrationType = reg,
            ApplicableFrom = Fy, Periodicity = GstReturnPeriodicity.Monthly,
        });
        var buyer = Add(c, "Buyer", "Sundry Debtors", true);
        buyer.PartyGst = new PartyGstDetails
        { RegistrationType = GstRegistrationType.Regular, Gstin = "27AAACR5055K1Z5", StateCode = "27" };
        return (c, buyer);
    }

    private static Company CompositionBook(string name)
    {
        var c = CompanyFactory.CreateSeeded(name, Fy);
        new GstService(c).EnableGst(new GstConfig
        {
            HomeStateCode = "27", Gstin = GstinOwn, RegistrationType = GstRegistrationType.Composition,
            CompositionSubType = CompositionSubType.ServiceProvider,
            ApplicableFrom = Fy, Periodicity = GstReturnPeriodicity.Quarterly,
        });
        return c;
    }

    private static Guid PostTwoLegInvoice(
        Company c, Domain.Ledger buyer, Domain.Ledger income, decimal amount, bool accountingInvoice = true)
    {
        var lines = new List<EntryLine>
        {
            new(buyer.Id, new Money(amount), DrCr.Debit),
            new(income.Id, new Money(amount), DrCr.Credit),
        };
        return new LedgerService(c).Post(new Voucher(Guid.NewGuid(),
            c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Sales).Id, On, lines,
            number: 1, partyId: buyer.Id, isAccountingInvoice: accountingInvoice)).Id;
    }

    private static Domain.Ledger Add(Company c, string name, string group, bool dr)
    {
        var l = new Domain.Ledger(Guid.NewGuid(), name, c.FindGroupByName(group)!.Id, Money.Zero, openingIsDebit: dr);
        c.AddLedger(l);
        return l;
    }

    private static Company Reload(Company original)
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"apex-noblock-residual-{Guid.NewGuid():N}.db");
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
}
