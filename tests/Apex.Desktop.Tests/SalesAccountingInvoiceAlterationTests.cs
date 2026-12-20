using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Io;
using Apex.Ledger.Services;
using Apex.Desktop.Services;
using Apex.Desktop.ViewModels;
using Apex.Desktop.Views;
using Xunit;

namespace Apex.Desktop.Tests;

/// <summary>
/// T2-199, the accounting-invoice half (wave 17, track ma; census 11.13, 5.1): a SALES ACCOUNTING (service) INVOICE
/// re-opens on its Particulars grid, its party leg is re-derived from the rows, and an unchanged accept changes nothing.
/// </summary>
public sealed class SalesAccountingInvoiceAlterationTests
{
    private static void SeedServices(MaBook k)
    {
        var c = k.Book.Company;
        k.Book.Ledger("Consulting", "Sales Accounts").SalesPurchaseGst = new StockItemGstDetails
            { HsnSac = "998311", Taxability = GstTaxability.Taxable, RateBasisPoints = 1800, SupplyType = GstSupplyType.Services };
        k.Book.Ledger("School Training", "Indirect Incomes").SalesPurchaseGst = new StockItemGstDetails
            { HsnSac = "999293", Taxability = GstTaxability.Exempt, SupplyType = GstSupplyType.Services };
        k.Save();
    }

    /// <summary>Consulting 4,321.07 at 18% (CGST + SGST 777.79) and, unless <paramref name="exemptOnly"/>, an exempt
    /// 987.65. One bill, SRV-1, due on day 20; a narration on the party leg and on the first row.</summary>
    private static Guid Post(MaBook k, bool exemptOnly = false)
    {
        var entry = new VoucherEntryViewModel(k.Book.Company, k.Book.Type(VoucherBaseType.Sales), k.Book.Storage,
            onSaved: () => { }, onCancelled: () => { }, k.Book.On(5)) { Mode = VoucherEntryMode.AccountingInvoice };
        entry.SelectedParty = entry.Parties.Single(p => p.Ledger?.Id == k.CustomerId);
        void Row(string ledger, string amount, string? narration = null)
        {
            var row = entry.AccountingInvoiceLines[^1];
            row.SelectedLedger = entry.AccountingInvoiceLedgers.Single(l => l.Name == ledger);
            row.AmountText = amount;
            row.LineNarration = narration ?? "";
        }
        if (!exemptOnly) Row("Consulting", "4321.07", "April retainer");
        Row("School Training", "987.65");
        entry.PartyLineNarration = "As agreed";
        entry.ReferenceNo = "PO/19";
        var bill = entry.InvoiceBillAllocations.Single();
        bill.Name = "SRV-1";
        bill.DueDateText = ApexDate.Format(k.Book.On(20));
        return k.Accept(entry);
    }

    private static string[] Legs(Company c, Guid id) => c.FindVoucher(id)!.Lines
        .Select(l => $"{c.FindLedger(l.LedgerId)!.Name} {l.Side} {l.Amount.Amount}").ToArray();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_unchanged_accept_is_byte_identical_on_the_reloaded_book(bool exemptOnly)
    {
        using var k = new MaBook("acc" + exemptOnly);
        SeedServices(k);
        var id = Post(k, exemptOnly);
        var (before, _) = k.Reload();
        Assert.True(before.FindVoucher(id)!.IsAccountingInvoice);
        var export = CanonicalXml.Export(before);

        var (open, _) = k.Alter(id);
        Assert.False(open.IsRefused, open.Refusal);
        var screen = open.Entry!;
        Assert.True(screen.IsAccountingInvoice);
        Assert.Equal(
            exemptOnly ? new[] { "School Training 987.65 " } : new[] { "Consulting 4321.07 April retainer", "School Training 987.65 " },
            screen.AccountingInvoiceLines.Where(l => !l.IsBlank)
                .Select(l => $"{l.SelectedLedger!.Name} {l.AmountText} {l.LineNarration}").ToArray());
        Assert.Equal("As agreed", screen.PartyLineNarration);
        Assert.True(screen.AcceptAlteration(), screen.Message);

        Assert.Equal(export, CanonicalXml.Export(k.Reload().Company));
    }

    /// <summary>🔴 The party leg follows the rows: 4,321.07 becomes 5,000.03, so tax is 900.01 and the party owes
    /// 5,000.03 + 987.65 + 900.01 = 6,887.69, on the bill as well. It cannot be moved by itself.</summary>
    [Fact]
    public void A_changed_row_re_derives_the_tax_the_party_leg_and_its_bill()
    {
        using var k = new MaBook("accedit");
        SeedServices(k);
        var id = Post(k);
        Assert.Contains("Orbit Traders Debit 6086.51", Legs(k.Book.Company, id));

        var (open, _) = k.Alter(id);
        open.Entry!.AccountingInvoiceLines[0].AmountText = "5000.03";
        Assert.True(open.Entry.AcceptAlteration(), open.Entry.Message);

        var after = k.Reload().Company;
        var legs = Legs(after, id);
        Assert.Contains("Orbit Traders Debit 6887.69", legs);
        Assert.Contains("Consulting Credit 5000.03", legs);
        var v = after.FindVoucher(id)!;
        Assert.Equal(900.01m, v.Lines.Where(l => l.HasGst).Sum(l => l.Amount.Amount));
        Assert.True(v.IsAccountingInvoice);
        Assert.Equal("PO/19", v.ReferenceNo);
        Assert.Equal(("SRV-1", 6_887.69m), v.Lines.Single(l => l.Side == DrCr.Debit).BillAllocations
            .Select(b => (b.Name, b.Amount.Amount)).Single());
    }

    /// <summary>A GST rate that moved after posting is refused by name, and the book keeps its figures.</summary>
    [Fact]
    public void A_moved_service_rate_is_refused_at_accept_by_name()
    {
        using var k = new MaBook("accrate");
        SeedServices(k);
        var id = Post(k);
        k.Book.Company.FindLedgerByName("Consulting")!.SalesPurchaseGst!.RateBasisPoints = 1200;
        k.Save();
        var export = CanonicalXml.Export(k.Reload().Company);

        var (open, _) = k.Alter(id);
        open.Entry!.Narration = "Second";
        Assert.False(open.Entry.AcceptAlteration());
        Assert.Contains("not the shape it was posted with", open.Entry.Message!, StringComparison.Ordinal);
        Assert.Equal(export, CanonicalXml.Export(k.Reload().Company));
    }

    /// <summary>Ctrl+H to another grid cannot accept it: the rows are not there.</summary>
    [Fact]
    public void It_is_not_accepted_from_another_grid()
    {
        using var k = new MaBook("accmode");
        SeedServices(k);
        var id = Post(k);
        var (open, _) = k.Alter(id);
        open.Entry!.Mode = VoucherEntryMode.AsVoucher;
        Assert.False(open.Entry.AcceptAlteration());
        Assert.Contains("ACCOUNTING INVOICE", open.Entry.Message!, StringComparison.Ordinal);
    }

    /// <summary>Details this grid has no panel for (an import can carry them) are refused by name, not dropped.</summary>
    [Theory]
    [InlineData("cost on the service leg", "its leg on 'School Training'")]
    [InlineData("cost on the party leg", "its party leg on 'Orbit Traders'")]
    [InlineData("a second debit", "debits its party once and nothing else")]
    public void A_shape_this_grid_cannot_re_key_is_refused_by_name(string shape, string named)
    {
        using var k = new MaBook("accshape" + shape.Length);
        SeedServices(k);
        var c = k.Book.Company;
        var customer = c.FindLedger(k.CustomerId)!;
        customer.MaintainBillByBill = false;
        customer.CostCentresApplicable = true;
        var training = c.FindLedgerByName("School Training")!;
        training.CostCentresApplicable = true;
        var discount = k.Book.Ledger("Discount Given", "Indirect Expenses");
        var (category, centre) = k.Book.CostAxis("Primary X", "Desk 1");
        var amount = Money.FromRupees(987.65m);
        CostAllocation[] Cost() => new[] { new CostAllocation(category.Id, centre.Id, amount) };
        var second = shape == "a second debit";
        var lines = new System.Collections.Generic.List<EntryLine>
        {
            new(customer.Id, second ? Money.FromRupees(980m) : amount, DrCr.Debit,
                costAllocations: shape == "cost on the party leg" ? Cost() : null),
            new(training.Id, amount, DrCr.Credit, costAllocations: shape == "cost on the service leg" ? Cost() : null),
        };
        if (second) lines.Insert(1, new EntryLine(discount.Id, Money.FromRupees(7.65m), DrCr.Debit));
        var v = new LedgerService(c).Post(new Voucher(Guid.NewGuid(), k.Book.Type(VoucherBaseType.Sales).Id, k.Book.On(5),
            lines, partyId: customer.Id, isAccountingInvoice: true));
        Assert.Contains(named, k.Book.ForAlter(v.Id).Refusal!, StringComparison.Ordinal);
    }

    /// <summary>🔴 The vendor's route by real keys: Alt+G &gt; Overdue Receivables, Enter on the bill, Enter on its
    /// transaction, and the service invoice is in alteration on its Particulars grid; Ctrl+A saves it.</summary>
    [AvaloniaFact]
    public void Enter_on_an_overdue_bills_detail_alters_the_accounting_invoice()
    {
        using var k = new MaBook("acckeys");
        SeedServices(k);
        var id = Post(k);
        k.Book.PostPlainPair(VoucherBaseType.Journal, 10.01m);
        k.Book.Post(VoucherBaseType.Journal, k.Book.On(90), new[]
        {
            (k.Book.Company.FindLedgerByName("Dr Leg Journal")!, DrCr.Debit, "10.01"),
            (k.Book.Company.FindLedgerByName("Cr Leg Journal")!, DrCr.Credit, "10.01"),
        });
        var (before, storage) = k.Reload();
        var vm = new MainWindowViewModel(storage);
        var w = new MainWindow { DataContext = vm, Width = 1920, Height = 1080 };
        w.Show();
        try
        {
            vm.ShowCompanySelect();
            LcKeys.Pump(w);
            for (var i = 0; i < vm.Menu.Count + 2 && vm.Menu[vm.SelectedIndex].Label != before.Name; i++)
                LcKeys.Press(w, PhysicalKey.ArrowDown);
            LcKeys.Press(w, PhysicalKey.Enter);
            LcKeys.GoTo(w, vm, "Overdue Receivables");
            LcKeys.DownToRow(w, vm, x => x.IsBillLine && x.BillReference == "SRV-1", "SRV-1");
            LcKeys.Press(w, PhysicalKey.Enter);
            LcKeys.DownToRow(w, vm, x => x.IsBillTransaction && x.DrillVoucherId == id, "the invoice under SRV-1");
            LcKeys.Press(w, PhysicalKey.Enter);
            Assert.Equal(Screen.VoucherEntry, vm.CurrentScreen);
            Assert.True(vm.VoucherEntry!.IsAltering, vm.Notice);
            Assert.Contains(w.GetVisualDescendants().OfType<TextBox>(), b => b.Text == "4321.07" && b.IsEffectivelyVisible);
            vm.VoucherEntry.Narration = "Second";
            LcKeys.Press(w, PhysicalKey.A, RawInputModifiers.Control);
        }
        finally { w.Close(); }

        var after = k.Reload().Company;
        Assert.Equal("Second", after.FindVoucher(id)!.Narration);
        Assert.Equal(Legs(before, id), Legs(after, id));
    }
}
