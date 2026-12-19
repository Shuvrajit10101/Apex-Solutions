using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Services;
using Apex.Desktop.Services;
using Apex.Desktop.ViewModels;
using Apex.Desktop.Views;
using Xunit;
using DomainLedger = Apex.Ledger.Domain.Ledger;

namespace Apex.Desktop.Tests;

/// <summary>
/// <b>T2-192 (wave 16, track ld)</b> — on the <b>Accounting Invoice</b> screen a ticked "Generate self-invoice
/// (Rule 47A)" box used to be silently ignored: <c>AcceptAccountingInvoice</c> never called
/// <c>GenerateRcmDocuments</c>. The vendor's own steps for a reverse-charge purchase from an unregistered dealer use
/// exactly this mode (help.tallysolutions.com, "How to Record Inward Supply from Unregistered Dealers": "Press Ctrl+H
/// (Change Mode) to select the required voucher mode (Accounting Invoice, in this case)").
///
/// <para>Driven through the REAL window: Ctrl+H to the mode, the checkbox toggled with Space, Ctrl+A to accept.
/// Every figure is read back off a book reloaded through a FRESH <see cref="CompanyStorage"/>.</para>
/// </summary>
public sealed class AccountingInvoiceRcmSelfInvoiceKeysTests
{
    private const string GstinMaharashtra = "27AAPFU0939F1ZV";
    private static readonly DateOnly FyStart = new(2025, 4, 1);
    private static readonly DateOnly D1 = new(2025, 4, 10);

    private static void Pump(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.Measure(new Size(1280, 800));
        window.Arrange(new Rect(0, 0, 1280, 800));
        Dispatcher.UIThread.RunJobs();
    }

    private static DomainLedger AddLedger(Company c, string name, string groupName, bool openingIsDebit)
    {
        var l = new DomainLedger(Guid.NewGuid(), name, c.FindGroupByName(groupName)!.Id, Money.Zero, openingIsDebit);
        c.AddLedger(l);
        return l;
    }

    private sealed record Fixture(
        MainWindow Window, MainWindowViewModel Vm, string Dir, string Name, DomainLedger Fees, DomainLedger Advocate);

    /// <summary>A Regular-GST Maharashtra company; "Legal Fees" flagged reverse charge under the notified Legal
    /// category at 18%; an UNREGISTERED intra-state advocate (no GSTIN) — the case a self-invoice is raised for.</summary>
    private static Fixture Boot(string name)
    {
        var dir = Path.Combine(Path.GetTempPath(), "ApexAiRcmSelfInv_" + Guid.NewGuid().ToString("N"));
        var storage = new CompanyStorage(dir);
        var vm = new MainWindowViewModel(storage);
        vm.NewCompanyName = name;
        vm.CreateCompany();
        var c = vm.Company!;
        c.FinancialYearStart = FyStart;
        c.BooksBeginFrom = FyStart;
        var gst = new GstService(c);
        gst.EnableGst(new GstConfig
        {
            HomeStateCode = "27",
            Gstin = GstinMaharashtra,
            RegistrationType = GstRegistrationType.Regular,
            ApplicableFrom = FyStart,
            Periodicity = GstReturnPeriodicity.Monthly,
        });
        gst.SeedAdvancedGst();

        var fees = AddLedger(c, "Legal Fees", "Indirect Expenses", true);
        fees.SalesPurchaseGst = new StockItemGstDetails
        {
            Taxability = GstTaxability.Taxable,
            RateBasisPoints = 1800,
            SupplyType = GstSupplyType.Services,
            ReverseChargeApplicable = true,
            RcmCategoryId = c.Gst!.RcmCategories.First(x => x.SupplyNature == "Legal").Id,
        };
        var advocate = AddLedger(c, "Advocate Unregistered", "Sundry Creditors", false);
        advocate.PartyGst = new PartyGstDetails { RegistrationType = GstRegistrationType.Unregistered, StateCode = "27" };
        storage.Save(c);
        vm.ShowGateway();

        var window = new MainWindow { DataContext = vm };
        window.Show();
        Pump(window);
        return new Fixture(window, vm, dir, name, fees, advocate);
    }

    /// <summary>Opens a Purchase, reaches Accounting Invoice by Ctrl+H (bounded), keys one Particulars line.</summary>
    private static VoucherEntryViewModel OpenAccountingPurchaseByKeys(Fixture f, string amount)
    {
        f.Vm.OpenVoucher(VoucherBaseType.Purchase);
        Pump(f.Window);
        var e = f.Vm.VoucherEntry!;
        e.Date = D1;
        for (var i = 0; i < 3 && !e.IsAccountingInvoice; i++)
        {
            f.Window.KeyPressQwerty(PhysicalKey.H, RawInputModifiers.Control);
            Pump(f.Window);
        }
        Assert.True(e.IsAccountingInvoice, "three Ctrl+H presses never reached Accounting Invoice on a Purchase");

        e.SelectedParty = e.Parties.Single(p => p.Ledger?.Id == f.Advocate.Id);
        if (e.AccountingInvoiceLines.Count == 0) e.AddAccountingInvoiceLine();
        e.AccountingInvoiceLines[0].SelectedLedger = e.AccountingInvoiceLedgers.Single(l => l.Id == f.Fees.Id);
        e.AccountingInvoiceLines[0].AmountText = amount;
        e.RecalculateAccountingInvoice();
        Pump(f.Window);
        return e;
    }

    private static void TickWithSpace(Window window, string caption)
    {
        var box = window.GetVisualDescendants().OfType<CheckBox>()
            .FirstOrDefault(cb => cb.IsEffectivelyVisible && cb.Content as string == caption);
        Assert.True(box is not null, $"no visible checkbox '{caption}' on the Accounting Invoice screen");
        box!.Focus();
        window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
        Pump(window);
    }

    private static Company Reload(Fixture f)
    {
        var fresh = new CompanyStorage(f.Dir);
        return fresh.Load(fresh.ListCompanies().Single(x => x.Name == f.Name));
    }

    private static void Cleanup(Fixture f)
    {
        f.Window.Close();
        try { if (Directory.Exists(f.Dir)) Directory.Delete(f.Dir, recursive: true); }
        catch { /* best-effort */ }
    }

    /// <summary>
    /// The ticked box raises the Rule-47A self-invoice on the Accounting Invoice path. Read back off the reloaded
    /// book: ONE self-invoice, series No. 1, dated the voucher date, linked to the posted purchase and to the
    /// advocate — and that purchase carries the self-accounted reverse-charge tax (₹4,321.07 @ 18% intra-state =
    /// ₹777.79 across CGST and SGST).
    /// </summary>
    [AvaloniaFact]
    public void Ticked_self_invoice_box_on_accounting_invoice_raises_the_rule_47a_document_on_the_reloaded_book()
    {
        var f = Boot("AI RCM SelfInv Co");
        try
        {
            var e = OpenAccountingPurchaseByKeys(f, "4321.07");
            Assert.True(e.ShowRcmPanel);
            TickWithSpace(f.Window, "Generate self-invoice (Rule 47A)");
            Assert.True(e.GenerateRcmSelfInvoice);

            f.Window.KeyPressQwerty(PhysicalKey.A, RawInputModifiers.Control);
            Pump(f.Window);

            var book = Reload(f);
            var purchase = Assert.Single(book.Vouchers);
            var doc = Assert.Single(book.RcmDocuments);
            Assert.Equal(RcmDocumentKind.SelfInvoice, doc.Kind);
            Assert.Equal(1, doc.SeriesNumber);
            Assert.Equal(D1, doc.DocDate);
            Assert.Equal(purchase.Id, doc.SourceVoucherId);
            Assert.Equal(f.Advocate.Id, doc.SupplierLedgerId);

            var gst = new GstService(book);
            var rcmCgst = gst.FindRcmOutputLedger(GstTaxHead.Central)!;
            var rcmSgst = gst.FindRcmOutputLedger(GstTaxHead.State)!;
            var cgst = purchase.Lines.Where(l => l.LedgerId == rcmCgst.Id).Sum(l => l.Amount.Amount);
            var sgst = purchase.Lines.Where(l => l.LedgerId == rcmSgst.Id).Sum(l => l.Amount.Amount);
            // 9% of 4,321.07 = 388.8963 per head; the engine's split rounds the 18% total (777.79) into 388.89 + 388.90.
            Assert.Equal(777.79m, cgst + sgst);
            Assert.Equal(new[] { 388.89m, 388.90m }, new[] { cgst, sgst }.OrderBy(x => x).ToArray());
            Assert.Equal(4321.07m,
                purchase.Lines.Where(l => l.LedgerId == f.Advocate.Id).Sum(l => l.Amount.Amount));
        }
        finally { Cleanup(f); }
    }

    /// <summary>The control: with the box left unticked the same purchase raises NO document — so the test above
    /// is measuring the box, not a document every RCM purchase gets.</summary>
    [AvaloniaFact]
    public void Unticked_box_on_accounting_invoice_raises_no_rcm_document()
    {
        var f = Boot("AI RCM NoSelfInv Co");
        try
        {
            var e = OpenAccountingPurchaseByKeys(f, "4321.07");
            Assert.True(e.ShowRcmPanel);
            Assert.False(e.GenerateRcmSelfInvoice);

            f.Window.KeyPressQwerty(PhysicalKey.A, RawInputModifiers.Control);
            Pump(f.Window);

            var book = Reload(f);
            Assert.Single(book.Vouchers);
            Assert.Empty(book.RcmDocuments);
        }
        finally { Cleanup(f); }
    }

    /// <summary>The Rule-52 payment-voucher box on the same path — also previously ignored — raises its document.</summary>
    [AvaloniaFact]
    public void Ticked_payment_voucher_box_on_accounting_invoice_raises_the_rule_52_document_on_the_reloaded_book()
    {
        var f = Boot("AI RCM PayVch Co");
        try
        {
            OpenAccountingPurchaseByKeys(f, "4321.07");
            TickWithSpace(f.Window, "Generate payment voucher (Rule 52)");

            f.Window.KeyPressQwerty(PhysicalKey.A, RawInputModifiers.Control);
            Pump(f.Window);

            var book = Reload(f);
            var purchase = Assert.Single(book.Vouchers);
            var doc = Assert.Single(book.RcmDocuments);
            Assert.Equal(RcmDocumentKind.PaymentVoucher, doc.Kind);
            Assert.Equal(purchase.Id, doc.SourceVoucherId);
            Assert.Equal(1, doc.SeriesNumber);
        }
        finally { Cleanup(f); }
    }
}
