using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Io;
using Apex.Ledger.Services;
using Apex.Desktop.Services;
using Apex.Desktop.ViewModels;
using Apex.Desktop.Views;
using DomainLedger = Apex.Ledger.Domain.Ledger;
using Path = System.IO.Path;
using Xunit;

namespace Apex.Desktop.Tests;

/// <summary>
/// <b>T2-209, the three fix sites the track's own tests left unpinned</b> (wave 18 review of track na; IV-538). Each test
/// here reddens when its site is put back to the company's first registration, which the track's mutation run did not
/// show: (1) the re-derivation an ALTERATION of a branch's accounting invoice compares its stamped tax with, (2) the
/// walk-in fallback of <c>GstReportSupport.PlaceOfSupply</c> that the e-Way record's ship-to State reads, and (3) the
/// "posted intra, master now inter" limb of <c>IssuedBuyerStateCode</c> that GSTR-1 and the printed invoice read.
/// A Karnataka (29) company with a West Bengal (19) branch; every voucher keyed on the real window (F3 picks the
/// registration, Ctrl+A accepts), every assertion on a book reloaded through a fresh <see cref="CompanyStorage"/>.
/// </summary>
public sealed class BranchRegistrationRoutingReviewTests : IDisposable
{
    private const string BookName = "Two State Review Co";
    private const string BranchName = "Bengal Unit";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ApexBranchReview_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static string GstinFor(string state, string pan)
    {
        var body = state + pan + "1Z";
        return body + Gstin.ComputeCheckDigit(body + "0");
    }

    private static void Pump(MainWindow w)
    {
        w.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        w.UpdateLayout();
    }

    private static void Press(MainWindow w, PhysicalKey key, RawInputModifiers mods = RawInputModifiers.None)
    {
        w.KeyPressQwerty(key, mods);
        Pump(w);
    }

    private (MainWindow W, MainWindowViewModel Vm, Guid Branch) Open()
    {
        var storage = new CompanyStorage(_dir);
        var vm = new MainWindowViewModel(storage) { NewCompanyName = BookName };
        vm.CreateCompany();
        var c = vm.Company!;
        new GstService(c).EnableGst(new GstConfig
        {
            HomeStateCode = "29", Gstin = GstinFor("29", "AABCR1234K"), RegistrationType = GstRegistrationType.Regular,
            ApplicableFrom = c.FinancialYearStart, Periodicity = GstReturnPeriodicity.Monthly,
            EInvoicingEnabled = true, EInvoiceApplicableFrom = c.FinancialYearStart,
            EWayBillEnabled = true, EWayApplicableFrom = c.FinancialYearStart, EWayThreshold = new Money(100m),
        });
        var branch = Guid.NewGuid();
        c.Gst!.AddRegistration(new GstRegistration(
            branch, BranchName, "19", GstinFor("19", "AABCR1234K"), GstRegistrationType.Regular, c.FinancialYearStart));
        c.Gst!.EnsureValid();
        new GstService(c).SeedAdvancedGst();

        var masters = new InventoryService(c);
        var pcs = masters.CreateSimpleUnit("Pcs", "Pieces", unitQuantityCode: "PCS");
        var motor = masters.CreateStockItem("Motor", masters.CreateStockGroup("Stock").Id, pcs.Id);
        motor.Gst = new StockItemGstDetails { HsnSac = "850110", Taxability = GstTaxability.Taxable, RateBasisPoints = 1800 };
        masters.AddOpeningBalance(motor.Id, c.MainLocation!.Id, 500m, Money.FromRupees(11m));

        void Add(string name, string group, string? state = null, StockItemGstDetails? block = null)
        {
            var l = new DomainLedger(Guid.NewGuid(), name, c.FindGroupByName(group)!.Id, Money.Zero, openingIsDebit: false)
            {
                SalesPurchaseGst = block,
            };
            if (state is not null)
                l.PartyGst = new PartyGstDetails
                { RegistrationType = GstRegistrationType.Regular, Gstin = GstinFor(state, "AAFCK7777Q"), StateCode = state };
            c.AddLedger(l);
        }
        Add("Sales", "Sales Accounts");
        Add("Kolkata Buyer", "Sundry Debtors", "19");
        Add("Walk In", "Sundry Debtors");
        Add("Repairs", "Sales Accounts", block: new StockItemGstDetails
        { HsnSac = "998719", Taxability = GstTaxability.Taxable, RateBasisPoints = 1800, SupplyType = GstSupplyType.Services });
        storage.Save(c);

        var w = new MainWindow { DataContext = vm, Width = 1440, Height = 900 };
        w.Show();
        vm.ShowGateway();
        Pump(w);
        return (w, vm, branch);
    }

    private Company Reload()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var fresh = new CompanyStorage(_dir);
        return fresh.Load(fresh.ListCompanies().Single(e => e.Name == BookName));
    }

    /// <summary>F3, then ArrowDown (bounded by the column's length) onto the branch row, then Enter.</summary>
    private static void PickBranch(MainWindow w, MainWindowViewModel vm)
    {
        Press(w, PhysicalKey.F3);
        Assert.Equal(Screen.GstRegistrationPicker, vm.CurrentScreen);
        var column = vm.Columns[vm.ActiveColumnIndex];
        for (var i = 0; i < column.Items.Count + 1 && column.Selected?.Label.Contains(BranchName, StringComparison.Ordinal) != true; i++)
            Press(w, PhysicalKey.ArrowDown);
        Assert.Contains(BranchName, column.Selected!.Label, StringComparison.Ordinal);
        Press(w, PhysicalKey.Enter);
        Assert.Equal(Screen.VoucherEntry, vm.CurrentScreen);
    }

    private static Guid Accept(MainWindow w, MainWindowViewModel vm, VoucherEntryViewModel e)
    {
        var c = vm.Company!;
        var before = c.Vouchers.Count;
        Press(w, PhysicalKey.A, RawInputModifiers.Control);
        Assert.True(c.Vouchers.Count == before + 1, "not accepted: " + e.Message);
        var id = c.Vouchers[^1].Id;
        for (var i = 0; i < 4 && vm.VoucherEntry is not null; i++) vm.Back();
        Pump(w);
        return id;
    }

    private static Guid KeyMotorSale(MainWindow w, MainWindowViewModel vm, string party, string qty, string rate)
    {
        var c = vm.Company!;
        vm.OpenVoucher(c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Sales && t.IsActive));
        Pump(w);
        var e = vm.VoucherEntry!;
        Press(w, PhysicalKey.H, RawInputModifiers.Control);
        Assert.True(e.IsItemInvoice);
        PickBranch(w, vm);
        e.SelectedParty = e.Parties.Single(p => p.Ledger?.Name == party);
        e.SelectedStockLedger = e.StockLedgers.Single(l => l.Name == "Sales");
        var line = e.InventoryLines[0];
        line.SelectedItem = e.StockItems.Single(i => i.Name == "Motor");
        line.SelectedGodown = e.Godowns.First();
        line.QuantityText = qty;
        line.RateText = rate;
        Pump(w);
        return Accept(w, vm, e);
    }

    private static string Heads(Company c, Guid id) => string.Join(" ", c.FindVoucher(id)!.Lines
        .Where(l => l.Gst is not null).OrderBy(l => l.Gst!.TaxHead)
        .Select(l => FormattableString.Invariant($"{l.Gst!.TaxHead}={l.Amount.Amount:0.00}")));

    /// <summary>(1) Repairs of 4,321.09 billed from the branch to a Kolkata buyer as an accounting invoice post CGST 388.90 +
    /// SGST 388.90. Altering it (only the narration) must accept and keep those heads: the alteration re-derives the tax
    /// on the posted legs and compares it with the stamped one, so a re-derivation from the first registration's State
    /// (IGST 777.80) would refuse every edit to a correct branch invoice.</summary>
    [AvaloniaFact]
    public void A_branch_accounting_invoice_can_be_altered_and_keeps_its_heads()
    {
        var (w, vm, _) = Open();
        Guid id;
        try
        {
            var c = vm.Company!;
            vm.OpenVoucher(c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Sales && t.IsActive));
            Pump(w);
            var e = vm.VoucherEntry!;
            for (var i = 0; i < 4 && !e.IsAccountingInvoice; i++) Press(w, PhysicalKey.H, RawInputModifiers.Control);
            Assert.True(e.IsAccountingInvoice);
            e.SelectedParty = e.Parties.Single(p => p.Ledger?.Name == "Kolkata Buyer");
            e.AccountingInvoiceLines[0].SelectedLedger = c.FindLedgerByName("Repairs");
            e.AccountingInvoiceLines[0].AmountText = "4321.09";
            Pump(w);
            PickBranch(w, vm);
            id = Accept(w, vm, e);
        }
        finally { w.Close(); }

        var book = Reload();
        Assert.Equal("Central=388.90 State=388.90", Heads(book, id));
        var open = VoucherEntryViewModel.ForAlter(book, id, new CompanyStorage(_dir), onSaved: () => { }, onCancelled: () => { });
        Assert.True(open.Entry is not null, open.Refusal);
        open.Entry!.Narration = "checked";
        Assert.True(open.Entry.AcceptAlteration(), open.Entry.Message);

        book = Reload();
        Assert.Equal("Central=388.90 State=388.90", Heads(book, id));
        Assert.Equal("checked", book.FindVoucher(id)!.Narration);
    }

    /// <summary>(2) A walk-in sale (no recorded buyer State) from the branch: the supply is the branch's own State's, so
    /// the e-Way record goes from 19 to 19 and the printed place of supply is West Bengal, not Karnataka.</summary>
    [AvaloniaFact]
    public void A_branch_walk_in_sale_moves_within_the_branch_state()
    {
        var (w, vm, _) = Open();
        Guid id;
        try { id = KeyMotorSale(w, vm, "Walk In", "1", "999.99"); }
        finally { w.Close(); }

        var c = Reload();
        var v = c.FindVoucher(id)!;
        Assert.Equal("Central=90.00 State=90.00", Heads(c, id));
        var record = new EWayBillService(c).PrepareRecord(v, v.Date, shipToGstin: null);
        Assert.Equal(("19", "19"), (record.ShipFromStateCode, record.ShipToStateCode));
        Assert.Equal("West Bengal (19)", VoucherPrintProjector.ProjectInvoice(c, v).PlaceOfSupply);
    }

    /// <summary>(3) A branch's local sale (CGST + SGST to a Kolkata buyer), after which the buyer's master is moved to
    /// Karnataka. The posted heads say the supply was within the branch's State, so GSTR-1 and the printed invoice keep
    /// place of supply 19; the first registration's State (29) would contradict the CGST + SGST the invoice carries.</summary>
    [AvaloniaFact]
    public void A_branch_sale_whose_buyer_later_moved_keeps_the_branch_state_as_place_of_supply()
    {
        var (w, vm, branch) = Open();
        Guid id;
        try { id = KeyMotorSale(w, vm, "Kolkata Buyer", "7", "1234.57"); }
        finally { w.Close(); }

        var c = Reload();
        Assert.Equal("Central=777.78 State=777.78", Heads(c, id));
        c.FindLedgerByName("Kolkata Buyer")!.PartyGst = new PartyGstDetails
        { RegistrationType = GstRegistrationType.Regular, Gstin = GstinFor("29", "AAFCK7777Q"), StateCode = "29" };
        new CompanyStorage(_dir).Save(c);

        c = Reload();
        using (var g1 = JsonDocument.Parse(GstReturnJson.Gstr1(
            c, c.FinancialYearStart, c.FinancialYearStart.AddYears(1).AddDays(-1), branch)))
            Assert.Equal(["19"], g1.RootElement.GetProperty("b2b").EnumerateArray()
                .Select(r => r.GetProperty("pos").GetString() ?? "(none)").ToArray());
        Assert.Equal("West Bengal (19)", VoucherPrintProjector.ProjectInvoice(c, c.FindVoucher(id)!).PlaceOfSupply);
    }
}
