using System;
using System.Linq;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Reports;
using Apex.Ledger.Services;
using Apex.Desktop.Services;
using Apex.Desktop.ViewModels;
using Xunit;

namespace Apex.Desktop.Tests;

/// <summary>
/// Wave 18, track nc — a book for purchase ACCOUNTING (service) invoices: GST on, TDS 194J(b) on "Professional Fees"
/// (GST 18%, forward charge), and a reverse-charge "Legal Fees". Parties: a deductee firm with a PAN and an
/// unregistered advocate, both bill-wise. Odd-paisa throughout; every figure is read off a fresh store.
/// </summary>
internal sealed class NcBook : IDisposable
{
    public MaBook K { get; }
    public AlterationBook Book => K.Book;
    public Company Company => K.Book.Company;
    public Guid ConsultantId { get; }
    public Guid AdvocateId { get; }

    public NcBook(string tag)
    {
        K = new MaBook("nc" + tag);
        var (fees, consultant) = Book.EnableTds();
        consultant.MaintainBillByBill = true;
        ConsultantId = consultant.Id;
        fees.SalesPurchaseGst = Service(1800);
        Book.Ledger("Office Rates", "Indirect Expenses").SalesPurchaseGst = new StockItemGstDetails
            { HsnSac = "999799", Taxability = GstTaxability.Exempt, SupplyType = GstSupplyType.Services };
        Book.Ledger("Courier", "Indirect Expenses").SalesPurchaseGst = Service(1200);

        new GstService(Company).SeedAdvancedGst();
        var legal = Service(1800);
        legal.ReverseChargeApplicable = true;
        legal.RcmCategoryId = Company.Gst!.RcmCategories.First(x => x.SupplyNature == "Legal").Id;
        Book.Ledger("Legal Fees", "Indirect Expenses").SalesPurchaseGst = legal;
        var advocate = Book.Ledger("Advocate Rao", "Sundry Creditors", billWise: true);
        advocate.PartyGst = new PartyGstDetails { RegistrationType = GstRegistrationType.Unregistered, StateCode = "27" };
        AdvocateId = advocate.Id;
        K.Save();
    }

    public static StockItemGstDetails Service(int bp) => new()
        { HsnSac = "998311", Taxability = GstTaxability.Taxable, RateBasisPoints = bp, SupplyType = GstSupplyType.Services };

    /// <summary>Links "Legal Fees" to a copy of its notified category with another rate or recipient qualifier.</summary>
    public void RelinkLegalFees(int rateBasisPoints, RcmParty recipient)
    {
        var legal = Company.FindLedgerByName("Legal Fees")!.SalesPurchaseGst!;
        var old = Company.Gst!.RcmCategories.First(x => x.Id == legal.RcmCategoryId);
        var copy = new RcmCategory(Guid.NewGuid(), old.Notification, old.Stream, "Legal copy", old.SupplyType, old.HsnSac,
            rateBasisPoints, old.SupplierQualifier, recipient, old.EffectiveFrom, old.EffectiveTo, "Legal copy");
        Company.Gst.AddRcmCategory(copy);
        legal.RcmCategoryId = copy.Id;
    }

    /// <summary>A purchase accounting invoice keyed on the Particulars grid, with one bill due on day 20.</summary>
    public VoucherEntryViewModel Screen(Guid partyId, string bill, int day, params (string Ledger, string Amount)[] rows)
    {
        var entry = new VoucherEntryViewModel(Company, Book.Type(VoucherBaseType.Purchase), Book.Storage,
            onSaved: () => { }, onCancelled: () => { }, Book.On(day)) { Mode = VoucherEntryMode.AccountingInvoice };
        entry.SelectedParty = entry.Parties.Single(p => p.Ledger?.Id == partyId);
        foreach (var (ledger, amount) in rows)
        {
            var row = entry.AccountingInvoiceLines[^1];
            row.SelectedLedger = entry.AccountingInvoiceLedgers.Single(l => l.Name == ledger);
            row.AmountText = amount;
        }
        entry.ReferenceNo = "SUP/" + bill;
        if (entry.InvoiceBillAllocations.FirstOrDefault() is { } allocation)
        {
            allocation.Name = bill;
            allocation.DueDateText = ApexDate.Format(Book.On(20));
        }
        return entry;
    }

    public Guid Post(Guid partyId, string bill, int day, params (string Ledger, string Amount)[] rows) =>
        K.Accept(Screen(partyId, bill, day, rows));

    public Company Reload() => K.Reload().Company;

    public Form26Q Q1(Company c) => Form26Q.Build(c, c.FinancialYearStart.Year, 1);

    public Gstr3b ThreeB(Company c) => Gstr3b.Build(c, c.FinancialYearStart, c.FinancialYearStart.AddDays(29));

    public static string[] Legs(Company c, Guid id) => c.FindVoucher(id)!.Lines
        .Select(l => $"{c.FindLedger(l.LedgerId)!.Name} {l.Side} {l.Amount.Amount}").ToArray();

    public static string[] TdsStamps(Company c, Guid id) => c.FindVoucher(id)!.Lines.Where(l => l.HasTds)
        .Select(l => $"{c.FindLedger(l.LedgerId)!.Name}: {l.Tds!.SectionCode} {l.Tds.AssessableValue.Amount} @ {l.Tds.RateBasisPoints} = {l.Tds.TdsAmount.Amount}")
        .ToArray();

    public void Dispose() => K.Dispose();
}

/// <summary>
/// 🔴 Wave 18, track nc — <b>a withheld purchase accounting invoice was counted TWICE on Form 26Q.</b> The screen
/// stamped the withholding on the party leg as well as on the TDS Payable leg, and every reader walks the lines, so the
/// return, the challan reconciliation and the year's threshold aggregate all doubled it.
/// </summary>
public sealed class AccountingInvoiceTdsCountedOnceTests
{
    /// <summary>61,234.57 of fees plus 18% GST 11,022.22. TDS 10% of the GST-exclusive value is 6,123.</summary>
    [Fact]
    public void A_withheld_service_invoice_is_one_deduction_on_the_return_and_the_reconciliations()
    {
        using var k = new NcBook("once");
        var id = k.Post(k.ConsultantId, "ACM-1", 5, ("Professional Fees", "61234.57"));

        var c = k.Reload();
        Assert.Equal(new[] { "TDS Payable: 194J(b) 61234.57 @ 1000 = 6123" }, NcBook.TdsStamps(c, id));
        Assert.Contains("Acme Consultants Credit 66133.79", NcBook.Legs(c, id));
        AssertOnce(k, c);
    }

    /// <summary>A book written before this fix holds the stamp on both legs. Its readers count it once too.</summary>
    [Fact]
    public void A_voucher_stamped_on_both_legs_by_an_earlier_build_is_still_counted_once()
    {
        using var k = new NcBook("twice");
        var id = k.Post(k.ConsultantId, "ACM-1", 5, ("Professional Fees", "61234.57"));
        StampPartyLegToo(k, id);
        var c = k.Reload();
        Assert.Equal(2, NcBook.TdsStamps(c, id).Length);
        AssertOnce(k, c);

        // The year's aggregate: a second, below-threshold-by-itself fee sees 61,234.57 before it, not 122,469.14.
        Assert.Equal(61_234.57m, new TdsService(c).ProjectPriorCumulative(
            k.ConsultantId, c.FindNatureOfPaymentByCode("194J(b)")!.Id, k.Book.On(20)).Amount);
    }

    /// <summary>The deductee has no PAN, so §206AA's 20% applies: 12,247 on 61,234.57. Stamped on both legs by an earlier
    /// build, the Ledgers without PAN report still shows that tax once.</summary>
    [Fact]
    public void A_no_pan_deduction_stamped_on_both_legs_is_one_figure_on_ledgers_without_pan()
    {
        using var k = new NcBook("nopan");
        k.Company.FindLedger(k.ConsultantId)!.PartyPan = null;
        k.K.Save();
        var id = k.Post(k.ConsultantId, "ACM-1", 5, ("Professional Fees", "61234.57"));
        StampPartyLegToo(k, id);
        var c = k.Reload();
        Assert.Equal(2, NcBook.TdsStamps(c, id).Length);
        Assert.Contains("TDS Payable Credit 12247", NcBook.Legs(c, id));

        var row = LedgersWithoutPanReport.Build(c, k.Book.On(80)).Rows.Single(r => r.LedgerId == k.ConsultantId);
        Assert.Equal(12_247m, row.TaxAtNoPanRate.Amount);
    }

    /// <summary>Puts the shape the earlier build posted back into the book: the same detail on the party leg as well.</summary>
    internal static void StampPartyLegToo(NcBook k, Guid id)
    {
        var v = k.Company.FindVoucher(id)!;
        var tds = v.Lines.Single(l => l.HasTds).Tds!;
        var lines = v.Lines.Select(l => l.LedgerId != tds.DeducteeLedgerId ? l
            : new EntryLine(l.LedgerId, l.Amount, l.Side, l.BillAllocations, tds: tds, narration: l.Narration)).ToList();
        new LedgerService(k.Company).Replace(id, new Voucher(v.Id, v.TypeId, v.Date, lines, number: v.Number,
            partyId: v.PartyId, referenceNo: v.ReferenceNo, referenceDate: v.ReferenceDate, isAccountingInvoice: true));
        k.K.Save();
    }

    private static void AssertOnce(NcBook k, Company c)
    {
        var form = k.Q1(c);
        Assert.Equal((61_234.57m, 6_123m), form.Deductees.Select(d => (d.AmountPaid.Amount, d.TdsAmount.Amount)).Single());
        Assert.Equal(6_123m, ChallanReconciliation.Build(c, c.FinancialYearStart, k.Book.On(80)).TotalDeducted.Amount);
        Assert.Equal(6_123m, TdsOutstandingReport.Build(c, k.Book.On(80)).TotalOutstanding.Amount);
    }
}
