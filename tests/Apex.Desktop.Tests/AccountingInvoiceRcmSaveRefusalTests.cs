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
/// <b>T2-192 (wave 16, track ld, finish pass) — the refused-save unwind IV-488 recorded as "Not pinned".</b> On the
/// Accounting Invoice path the Rule-47A self-invoice and the Rule-52 payment voucher are added to the company AFTER
/// the post and BEFORE the save. If the save is then refused, the voucher is removed — and each document must go with
/// it, or the in-memory book holds documents pointing at a voucher that does not exist, and the NEXT successful save on
/// any screen persists them. The save failure is provoked as <c>ProvisionalFlagRollbackTests</c> provokes it: a bad PIN,
/// which <c>CompanyStorage.Save</c> throws on out of <c>Company.EnsureValid()</c>.
/// </summary>
public sealed class AccountingInvoiceRcmSaveRefusalTests
{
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

    /// <summary>
    /// Both boxes ticked, Ctrl+A with a save that throws: the accept is refused by name, and the in-memory book holds
    /// NO voucher and NO RCM document. The PIN is then repaired and the book saved — so anything the unwind missed
    /// WOULD now reach the .db — and a fresh store handle reads back no voucher and no document.
    /// </summary>
    [AvaloniaFact]
    public void A_refused_save_on_accounting_invoice_unwinds_the_self_invoice_and_payment_voucher_with_the_purchase()
    {
        const string name = "AI RCM SaveFail Co";
        var dir = Path.Combine(Path.GetTempPath(), "ApexAiRcmSaveFail_" + Guid.NewGuid().ToString("N"));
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
            HomeStateCode = "27", Gstin = "27AAPFU0939F1ZV", RegistrationType = GstRegistrationType.Regular,
            ApplicableFrom = FyStart, Periodicity = GstReturnPeriodicity.Monthly,
        });
        gst.SeedAdvancedGst();
        var fees = AddLedger(c, "Legal Fees", "Indirect Expenses", true);
        fees.SalesPurchaseGst = new StockItemGstDetails
        {
            Taxability = GstTaxability.Taxable, RateBasisPoints = 1800, SupplyType = GstSupplyType.Services,
            ReverseChargeApplicable = true,
            RcmCategoryId = c.Gst!.RcmCategories.First(x => x.SupplyNature == "Legal").Id,
        };
        var advocate = AddLedger(c, "Advocate Unregistered", "Sundry Creditors", false);
        advocate.PartyGst = new PartyGstDetails { RegistrationType = GstRegistrationType.Unregistered, StateCode = "27" };
        storage.Save(c);
        vm.ShowGateway();

        var window = new MainWindow { DataContext = vm };
        try
        {
            window.Show();
            Pump(window);
            vm.OpenVoucher(VoucherBaseType.Purchase);
            Pump(window);
            var e = vm.VoucherEntry!;
            e.Date = D1;
            for (var i = 0; i < 3 && !e.IsAccountingInvoice; i++)
            {
                window.KeyPressQwerty(PhysicalKey.H, RawInputModifiers.Control);
                Pump(window);
            }
            Assert.True(e.IsAccountingInvoice, "three Ctrl+H presses never reached Accounting Invoice on a Purchase");
            e.SelectedParty = e.Parties.Single(p => p.Ledger?.Id == advocate.Id);
            if (e.AccountingInvoiceLines.Count == 0) e.AddAccountingInvoiceLine();
            e.AccountingInvoiceLines[0].SelectedLedger = e.AccountingInvoiceLedgers.Single(l => l.Id == fees.Id);
            e.AccountingInvoiceLines[0].AmountText = "4321.07";
            e.RecalculateAccountingInvoice();
            Pump(window);
            TickWithSpace(window, "Generate self-invoice (Rule 47A)");
            TickWithSpace(window, "Generate payment voucher (Rule 52)");
            Assert.True(e.GenerateRcmSelfInvoice && e.GenerateRcmPaymentVoucher);

            c.Pin = "NOT-A-PIN";                         // the next Save throws out of EnsureValid
            window.KeyPressQwerty(PhysicalKey.A, RawInputModifiers.Control);
            Pump(window);
            Assert.Contains("Could not save the company", e.Message ?? string.Empty, StringComparison.Ordinal);

            Assert.Empty(c.Vouchers);
            Assert.Empty(c.RcmDocuments);

            c.Pin = null;
            storage.Save(c);                             // anything the unwind left behind would persist here
        }
        finally { window.Close(); }

        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var fresh = new CompanyStorage(dir);
        var book = fresh.Load(fresh.ListCompanies().Single(x => x.Name == name));
        Assert.Empty(book.Vouchers);
        Assert.Empty(book.RcmDocuments);
        try { Directory.Delete(dir, recursive: true); } catch { /* best-effort */ }
    }
}
