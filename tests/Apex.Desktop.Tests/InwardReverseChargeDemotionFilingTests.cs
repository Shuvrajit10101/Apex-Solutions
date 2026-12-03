using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Io;
using Apex.Ledger.Services;
using Apex.Desktop.Services;
using Apex.Desktop.ViewModels;
using Xunit;
using DomainLedger = Apex.Ledger.Domain.Ledger;

namespace Apex.Desktop.Tests;

/// <summary>
/// 🔴 <b>T2-191 — THE PROBE OWED BY IV-399, PINNED (wave 15, track ka, IV-441).</b> IV-399 demotes a service document
/// whose taxable leg declares a rate (or, since wave 14, a rate-less block or an unresolved walk) but posted no
/// forward tax. An INWARD reverse-charge purchase posts no forward tax by design — its whole tax movement is the
/// reverse-charge pair — so the question was whether the demotion reaches the RETURN. It does not: on a reverse-charge
/// Legal Fees purchase of ₹4,321.07 (18% → 777.79, split 388.90 / 388.89) from an unregistered intra-state advocate,
/// keyed on the real Purchase screen in BOTH modes (Accounting Invoice and As Voucher) and on all three ledger shapes
/// (explicit 18% block, rate-less block under a group declaring 18%, rate-less block with an unresolved walk), the
/// reloaded book files GSTR-3B 3.1(d) and 4(A)(3) at 38,890 / 38,889 paisa every time. The domestic reverse-charge
/// rate comes from the notified category (RcmService.Resolve), not the walk, so an unresolved walk still self-accounts.
///
/// <para>What these tests deliberately do NOT pin (measured, reported, not asserted): the reloaded voucher prints as
/// the plain voucher, not the recorded service invoice, on ALL three shapes — the explicit-18% control included, so
/// IV-399 changed nothing here (the demotion predates it); and on the Accounting Invoice screen the Rule 47A
/// self-invoice box is ignored (no document, no message) on every shape, because AcceptAccountingInvoice never calls
/// GenerateRcmDocuments. The second is a defect reported for filing; pinning it would pin a wrong answer.</para>
/// </summary>
public sealed class InwardReverseChargeDemotionFilingTests : IDisposable
{
    private const string Gstin = "27AAPFU0939F1ZV";
    private static readonly DateOnly FyStart = new(2025, 4, 1);
    private static readonly DateOnly D1 = new(2025, 4, 10);
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "ApexRcmProbe_" + Guid.NewGuid().ToString("N"));

    [Theory]
    [InlineData("explicit18", true)]
    [InlineData("explicit18", false)]
    [InlineData("rateLessBlock", true)]
    [InlineData("rateLessBlock", false)]
    [InlineData("unresolved", true)]
    [InlineData("unresolved", false)]
    public void An_inward_reverse_charge_purchase_files_3_1_d_and_4_A_3_on_every_shape_and_mode_after_a_fresh_reload(
        string shape, bool accountingInvoice)
    {
        var (vm, c, fees, advocate) = Book(shape, accountingInvoice);
        Assert.Equal(shape == "unresolved", GstService.IsUnresolved(new GstService(c).ResolveRate(null, fees, D1)));
        var co = vm.Company!;
        vm.OpenVoucher(VoucherBaseType.Purchase);
        var e = vm.VoucherEntry!;
        e.Date = D1;
        if (accountingInvoice)
        {
            e.Mode = VoucherEntryMode.AccountingInvoice;
            e.SelectedParty = e.Parties.Single(p => p.Ledger?.Id == advocate);
            while (e.AccountingInvoiceLines.Count < 1) e.AddAccountingInvoiceLine();
            e.AccountingInvoiceLines[0].SelectedLedger = e.AccountingInvoiceLedgers.Single(l => l.Id == fees.Id);
            e.AccountingInvoiceLines[0].AmountText = "4321.07";
            e.RecalculateAccountingInvoice();
        }
        else
        {
            e.Lines[0].SelectedLedger = co.FindLedger(fees.Id); e.Lines[0].Side = DrCr.Debit; e.Lines[0].AmountText = "4321.07";
            e.Lines[1].SelectedLedger = co.FindLedger(advocate); e.Lines[1].Side = DrCr.Credit; e.Lines[1].AmountText = "4321.07";
            e.Recalculate();
        }
        e.GenerateRcmSelfInvoice = true;
        Assert.True(e.ShowRcmPanel);
        Assert.Equal("777.79", e.RcmTaxText);
        Assert.True(e.Accept(), e.Message);

        var fresh = new CompanyStorage(_tempDir);
        var r = fresh.Load(fresh.ListCompanies().Single(x => x.Name == c.Name));
        var v = Assert.Single(r.Vouchers, x => r.FindVoucherType(x.TypeId)!.BaseType == VoucherBaseType.Purchase);
        Assert.Equal(accountingInvoice, v.IsAccountingInvoice);
        Assert.Equal(4321.07m, v.Lines.Where(l => l.LedgerId == advocate && l.Side == DrCr.Credit).Sum(l => l.Amount.Amount));
        Assert.DoesNotContain(v.Lines, l => l.Gst is { IsReverseCharge: false }); // no forward tax anywhere

        using var j = JsonDocument.Parse(GstReturnJson.Gstr3b(r, FyStart, new DateOnly(2026, 3, 31)));
        long P(string n) => j.RootElement.GetProperty(n).GetInt64();
        Assert.Equal(38_890L, P("tbl3_1d_rcm_camt_paisa"));
        Assert.Equal(38_889L, P("tbl3_1d_rcm_samt_paisa"));
        Assert.Equal(0L, P("tbl3_1d_rcm_iamt_paisa"));
        Assert.Equal(38_890L, P("tbl4a3_rcm_other_camt_paisa"));
        Assert.Equal(38_889L, P("tbl4a3_rcm_other_samt_paisa"));
        Assert.Equal(0L, P("tbl4a3_rcm_other_iamt_paisa"));

        // The Rule 47A self-invoice forms on the As Voucher screen on every shape (the unresolved walk included).
        if (!accountingInvoice)
            Assert.Single(r.RcmDocuments, d => d.Kind == RcmDocumentKind.SelfInvoice && d.SourceVoucherId == v.Id);
    }

    // ================================================================ fixture

    private (MainWindowViewModel Vm, Company Company, DomainLedger Fees, Guid Advocate) Book(string shape, bool ai)
    {
        var storage = new CompanyStorage(_tempDir);
        var vm = new MainWindowViewModel(storage);
        vm.NewCompanyName = $"RCM Probe {shape} {(ai ? "AI" : "AV")} Co";
        vm.CreateCompany();
        var c = vm.Company!;
        c.FinancialYearStart = FyStart;
        c.BooksBeginFrom = FyStart;
        var gst = new GstService(c);
        gst.EnableGst(new GstConfig
        {
            HomeStateCode = "27", Gstin = Gstin, RegistrationType = GstRegistrationType.Regular,
            ApplicableFrom = FyStart, Periodicity = GstReturnPeriodicity.Monthly,
        });
        gst.SeedAdvancedGst();

        var fees = new DomainLedger(Guid.NewGuid(), "Legal Fees", c.FindGroupByName("Indirect Expenses")!.Id, Money.Zero, true);
        c.AddLedger(fees);
        fees.SalesPurchaseGst = new StockItemGstDetails
        {
            HsnSac = "998213",
            Taxability = GstTaxability.Taxable,
            RateBasisPoints = shape == "explicit18" ? 1800 : null,
            SupplyType = GstSupplyType.Services,
            ReverseChargeApplicable = true,
            RcmCategoryId = c.Gst!.RcmCategories.First(x => x.SupplyNature == "Legal").Id,
        };
        if (shape == "rateLessBlock")
            c.FindGroupByName("Indirect Expenses")!.Gst = new MasterGstDetails
            { HsnSac = "998213", Taxability = GstTaxability.Taxable, RateBasisPoints = 1800, SupplyType = GstSupplyType.Services };
        var advocate = new DomainLedger(Guid.NewGuid(), "Advocate", c.FindGroupByName("Sundry Creditors")!.Id, Money.Zero, false);
        c.AddLedger(advocate);
        advocate.PartyGst = new PartyGstDetails { RegistrationType = GstRegistrationType.Unregistered, StateCode = "27" };
        storage.Save(c);
        return (vm, c, fees, advocate.Id);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true); }
        catch { /* best-effort temp cleanup */ }
    }
}
