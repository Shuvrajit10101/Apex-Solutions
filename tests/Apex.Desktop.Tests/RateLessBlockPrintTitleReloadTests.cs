using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
/// 🔴 <b>Wave 14, track ja — <c>T2-185</c> (2)(3) on the PRINTED document, read off a book re-opened through a FRESH
/// <see cref="CompanyStorage"/>.</b> An accounting invoice is keyed on the real entry screen while GST is OFF (no tax is
/// posted), the company then registers for GST and its Sales Accounts group declares a SAC. On <c>origin/main</c>
/// 40098c2 the already-issued voucher re-opened as a <b>"Tax Invoice"</b> at NIL GST when the income ledger carried a
/// RATE-LESS block (V6) or no block with a rate-less walk (V7). It now prints as the plain voucher it was posted as,
/// and the e-invoice writer refuses it. The zero-rated control stays a tax invoice.
/// </summary>
public sealed class RateLessBlockPrintTitleReloadTests : IDisposable
{
    private const string Gstin = "27AAPFU0939F1ZV";
    private static readonly DateOnly FyStart = new(2024, 4, 1);
    private readonly string _tempDir =
        Path.Combine(Path.GetTempPath(), "ApexRateLessTitle_" + Guid.NewGuid().ToString("N"));

    [Theory]
    [InlineData("v6", true, 1800)]   // rate-less block under a group declaring 18%
    [InlineData("v7", false, null)]  // no block, group declares a SAC and no rate anywhere
    public void An_untaxed_invoice_keyed_before_gst_reopens_as_a_plain_voucher_not_a_tax_invoice(
        string tag, bool rateLessBlock, int? groupRate)
    {
        var (company, voucherId) = KeyThenClassify($"RateLess Title {tag} Co", rateLessBlock, groupRate);

        var c = ReopenFresh(company.Name);
        var v = c.FindVoucher(voucherId)!;
        Assert.All(v.Lines, l => Assert.Null(l.Gst));
        Assert.False(VoucherPrintProjector.IsServiceAccountingInvoice(c, v));   // main: True
        var detail = new VoucherDetailViewModel(c, v);
        Assert.Equal(string.Empty, detail.DocumentLabel);                       // main: "Tax Invoice"
        Assert.Equal(PrintPreviewViewModel.PrintKind.Voucher, detail.BuildPrintPreview().Kind);
        var plain = VoucherPrintProjector.ProjectVoucher(c, v);
        Assert.Single(plain.Lines, l => !l.IsDebit && l.Amount.Amount == 5_432.19m);

        Assert.Throws<InvalidOperationException>(() => EInvoiceJson.BuildInv01(c, v));
    }

    [Fact]
    public void The_zero_rated_control_still_reopens_as_a_tax_invoice()
    {
        var (company, voucherId) = KeyThenClassify("RateLess Title Zero Co", rateLessBlock: true, groupRate: 0);
        var c = ReopenFresh(company.Name);
        var v = c.FindVoucher(voucherId)!;
        Assert.True(VoucherPrintProjector.IsServiceAccountingInvoice(c, v));
        Assert.NotEqual(string.Empty, new VoucherDetailViewModel(c, v).DocumentLabel);
    }

    // ================================================================ fixture

    private (Company Company, Guid VoucherId) KeyThenClassify(string name, bool rateLessBlock, int? groupRate)
    {
        var storage = new CompanyStorage(_tempDir);
        var vm = new MainWindowViewModel(storage);
        vm.NewCompanyName = name;
        vm.CreateCompany();
        var c = vm.Company!;
        c.FinancialYearStart = FyStart;
        c.BooksBeginFrom = FyStart;
        var income = AddLedger(c, "Advisory Income", "Sales Accounts");
        var customer = AddLedger(c, "Local Customer", "Sundry Debtors");
        storage.Save(c);
        Assert.False(c.GstEnabled);

        vm.OpenVoucher(VoucherBaseType.Sales);
        var entry = vm.VoucherEntry!;
        entry.ChangeMode();  // As Voucher -> Item Invoice
        entry.ChangeMode();  // Item Invoice -> Accounting Invoice
        Assert.True(entry.IsAccountingInvoice);
        entry.SelectedParty = entry.Parties.Single(p => p.Ledger?.Id == customer.Id);
        while (entry.AccountingInvoiceLines.Count < 1) entry.AddAccountingInvoiceLine();
        entry.AccountingInvoiceLines[0].SelectedLedger = entry.AccountingInvoiceLedgers.Single(l => l.Id == income.Id);
        entry.AccountingInvoiceLines[0].AmountText = "5432.19";
        Assert.True(entry.Accept());
        var voucherId = c.Vouchers.Single(x => c.FindVoucherType(x.TypeId)!.BaseType == VoucherBaseType.Sales).Id;

        new GstService(c).EnableGst(new GstConfig
        {
            HomeStateCode = "27", Gstin = Gstin, RegistrationType = GstRegistrationType.Regular,
            ApplicableFrom = FyStart, Periodicity = GstReturnPeriodicity.Monthly,
        });
        c.FindGroupByName("Sales Accounts")!.Gst = new MasterGstDetails
        { HsnSac = "998311", Taxability = GstTaxability.Taxable, RateBasisPoints = groupRate };
        if (rateLessBlock)
            income.SalesPurchaseGst = new StockItemGstDetails
            { Taxability = GstTaxability.Taxable, SupplyType = GstSupplyType.Services };
        customer.PartyGst = new PartyGstDetails
        { RegistrationType = GstRegistrationType.Regular, Gstin = "27AAACR5055K1Z5", StateCode = "27" };
        storage.Save(c);
        return (c, voucherId);
    }

    private Company ReopenFresh(string name)
    {
        var fresh = new CompanyStorage(_tempDir);
        return fresh.Load(fresh.ListCompanies().Single(e => e.Name == name));
    }

    private static DomainLedger AddLedger(Company c, string name, string groupName)
    {
        var ledger = new DomainLedger(Guid.NewGuid(), name, c.FindGroupByName(groupName)!.Id, Money.Zero, openingIsDebit: false);
        c.AddLedger(ledger);
        return ledger;
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true); }
        catch { /* best-effort temp cleanup */ }
    }
}
