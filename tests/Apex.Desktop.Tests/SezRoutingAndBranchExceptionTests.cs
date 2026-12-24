using System;
using System.Collections.Generic;
using System.Globalization;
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
using Apex.Ledger.Reports;
using Apex.Ledger.Services;
using Apex.Desktop.Services;
using Apex.Desktop.ViewModels;
using Apex.Desktop.Views;
using DomainLedger = Apex.Ledger.Domain.Ledger;
using Path = System.IO.Path;
using Xunit;

namespace Apex.Desktop.Tests;

/// <summary>
/// <b>T2-226 and T2-227 (wave 19, track pb; census 6.5, 6.8, 6.21, 6.23; IV-590, IV-591).</b> A Maharashtra (27) company
/// with a Gujarat (24) branch; every voucher keyed on the real window (Ctrl+H, F3 for the branch, Ctrl+A) and read back
/// off a book reloaded through a fresh <see cref="CompanyStorage"/>.
/// <para>T2-226 law, read by content 2026-12-22: IGST Act 2017 s.7(5) (taxinformation.cbic.gov.in, IGST Act, Chapter IV,
/// section 7): "Supply of goods or services or both,-" ... "(b) to or by a Special Economic Zone developer or a Special
/// Economic Zone unit;" ... "shall be treated to be a supply of goods or services or both in the course of inter-State
/// trade or commerce."</para>
/// </summary>
public sealed class SezRoutingAndBranchExceptionTests : IDisposable
{
    private const string Maharashtra = "27";
    private const string Gujarat = "24";
    private const string BookName = "Sez Branch Co";
    private const string BranchName = "Gujarat Registration";
    private const string ExceptionLabel = "Branch Vouchers Taxed as Inter-State";

    private static readonly string HeadGstin = GstinFor(Maharashtra, "AAPFU0939F");
    private static readonly string BranchGstin = GstinFor(Gujarat, "AAPFU0939F");

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ApexSezBranch_" + Guid.NewGuid().ToString("N"));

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

    private static void Add(Company c, string name, string group, string? partyState = null, string? pan = null,
        GstPartyType type = GstPartyType.NotApplicable)
    {
        var l = new DomainLedger(Guid.NewGuid(), name, c.FindGroupByName(group)!.Id, Money.Zero, openingIsDebit: false);
        if (partyState is not null)
            l.PartyGst = new PartyGstDetails
            {
                RegistrationType = GstRegistrationType.Regular, Gstin = GstinFor(partyState, pan!), StateCode = partyState,
                PartyType = type,
            };
        c.AddLedger(l);
    }

    private (MainWindow W, MainWindowViewModel Vm, Guid Branch) Open()
    {
        var storage = new CompanyStorage(_dir);
        var vm = new MainWindowViewModel(storage) { NewCompanyName = BookName };
        vm.CreateCompany();
        var c = vm.Company!;
        new GstService(c).EnableGst(new GstConfig
        {
            HomeStateCode = Maharashtra, Gstin = HeadGstin, RegistrationType = GstRegistrationType.Regular,
            ApplicableFrom = c.FinancialYearStart, Periodicity = GstReturnPeriodicity.Monthly,
            EInvoicingEnabled = true, EInvoiceApplicableFrom = c.FinancialYearStart,
        });
        var branch = Guid.NewGuid();
        c.Gst!.AddRegistration(new GstRegistration(
            branch, BranchName, Gujarat, BranchGstin, GstRegistrationType.Regular, c.FinancialYearStart));
        c.Gst!.EnsureValid();

        var masters = new InventoryService(c);
        var nos = masters.CreateSimpleUnit("Nos", "Numbers", unitQuantityCode: "NOS");
        var pump = masters.CreateStockItem("Pump", masters.CreateStockGroup("Goods").Id, nos.Id);
        pump.Gst = new StockItemGstDetails { HsnSac = "841370", Taxability = GstTaxability.Taxable, RateBasisPoints = 1800 };
        masters.AddOpeningBalance(pump.Id, c.MainLocation!.Id, 1000m, Money.FromRupees(20m));

        Add(c, "Sales", "Sales Accounts");
        Add(c, "Purchases", "Purchase Accounts");
        Add(c, "Pune SEZ Unit", "Sundry Debtors", Maharashtra, "AAACS1206D", GstPartyType.Sez);
        Add(c, "Pune Buyer", "Sundry Debtors", Maharashtra, "AAACC1206D");
        Add(c, "Surat Buyer", "Sundry Debtors", Gujarat, "AAACC1206D");
        Add(c, "Pune SEZ Vendor", "Sundry Creditors", Maharashtra, "AAACV1206D", GstPartyType.Sez);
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

    /// <summary>F3, then ArrowDown (bounded by the column's length) onto the Gujarat row, then Enter.</summary>
    private static void PickBranchByKeys(MainWindow w, MainWindowViewModel vm)
    {
        Press(w, PhysicalKey.F3);
        Assert.Equal(Screen.GstRegistrationPicker, vm.CurrentScreen);
        var column = vm.Columns[vm.ActiveColumnIndex];
        var bound = column.Items.Count + 1;
        for (var i = 0; i < bound && column.Selected?.Label.Contains(BranchName, StringComparison.Ordinal) != true; i++)
            Press(w, PhysicalKey.ArrowDown);
        Assert.Contains(BranchName, column.Selected!.Label, StringComparison.Ordinal);
        Press(w, PhysicalKey.Enter);
        Assert.Equal(Screen.VoucherEntry, vm.CurrentScreen);
    }

    /// <summary>Keys one item invoice (Ctrl+H, optionally F3 for the branch, Ctrl+A).</summary>
    private static Guid KeyItemInvoice(
        MainWindow w, MainWindowViewModel vm, VoucherBaseType nature, string party, string value, string qty, string rate,
        bool branch = false)
    {
        var c = vm.Company!;
        vm.OpenVoucher(c.VoucherTypes.First(t => t.BaseType == nature && t.IsActive));
        Pump(w);
        var e = vm.VoucherEntry!;
        Press(w, PhysicalKey.H, RawInputModifiers.Control);
        Assert.True(e.IsItemInvoice);
        if (branch) PickBranchByKeys(w, vm);
        e.SelectedParty = e.Parties.Single(p => p.Ledger?.Name == party);
        e.SelectedStockLedger = e.StockLedgers.Single(l => l.Name == value);
        var line = e.InventoryLines[0];
        line.SelectedItem = e.StockItems.Single(i => i.Name == "Pump");
        line.SelectedGodown = e.Godowns.First();
        line.QuantityText = qty;
        line.RateText = rate;
        Pump(w);
        if (e.ShowReferenceCapture && nature == VoucherBaseType.Purchase) e.ReferenceNo = "SV-1";
        var before = c.Vouchers.Count;
        Press(w, PhysicalKey.A, RawInputModifiers.Control);
        Assert.True(c.Vouchers.Count == before + 1, "not accepted: " + e.Message);
        var id = c.Vouchers[^1].Id;
        for (var i = 0; i < 4 && vm.VoucherEntry is not null; i++) vm.Back();
        Pump(w);
        return id;
    }

    /// <summary>The posted GST legs as "Head=amount", in head order.</summary>
    private static string Heads(Company c, Guid id) => string.Join(" ", c.FindVoucher(id)!.Lines
        .Where(l => l.Gst is not null).OrderBy(l => l.Gst!.TaxHead)
        .Select(l => FormattableString.Invariant($"{l.Gst!.TaxHead}={l.Amount.Amount:0.00}")));

    private static string R(long paisa) => (paisa / 100m).ToString("0.00", CultureInfo.InvariantCulture);

    private static (DateOnly From, DateOnly To) Year(Company c) =>
        (c.FinancialYearStart, c.FinancialYearStart.AddYears(1).AddDays(-1));

    // ================================================================================ T2-226

    /// <summary>3 Pumps at 411.37 = 1,234.11 from Maharashtra to a Maharashtra party typed SEZ: IGST 222.14 (s.7(5)(b)),
    /// where the same sale to an ordinary Maharashtra buyer is CGST + SGST 111.07 each; and 2 Pumps at 100.05 bought from a
    /// Maharashtra SEZ unit ("by" an SEZ unit) take IGST 36.02 of input. GSTR-1 files the SEZ sale with IGST under place of
    /// supply 27, GSTR-9 states it in 4D, and INV-01 is SEZWP. Before: CGST / SGST 111.07 each, B2B on INV-01, 4D nil.</summary>
    [AvaloniaFact]
    public void A_same_State_supply_to_or_by_an_SEZ_unit_is_taxed_as_inter_State_and_files_as_SEZ_with_payment()
    {
        var (w, vm, _) = Open();
        Guid sez, ordinary, bought;
        try
        {
            sez = KeyItemInvoice(w, vm, VoucherBaseType.Sales, "Pune SEZ Unit", "Sales", "3", "411.37");
            ordinary = KeyItemInvoice(w, vm, VoucherBaseType.Sales, "Pune Buyer", "Sales", "3", "411.37");
            bought = KeyItemInvoice(w, vm, VoucherBaseType.Purchase, "Pune SEZ Vendor", "Purchases", "2", "100.05");
        }
        finally { w.Close(); }

        var c = Reload();
        Assert.Equal("Integrated=222.14", Heads(c, sez));
        Assert.Equal("Central=111.07 State=111.07", Heads(c, ordinary));
        Assert.Equal("Integrated=36.02", Heads(c, bought));

        var (from, to) = Year(c);
        // Wave 20 qa (T2-239): the SEZ invoice is in Table 6B now, not in b2b (4A), which the form keeps "other than supplies
        // covered by Table 6".
        using (var g1 = JsonDocument.Parse(GstReturnJson.Gstr1(c, from, to, GstRegistration.PrimaryId)))
        {
            Assert.Equal(
                ["Pune Buyer 27 0.00 111.07"],
                g1.RootElement.GetProperty("b2b").EnumerateArray()
                    .Select(r => $"{r.GetProperty("party_name").GetString()} {r.GetProperty("pos").GetString()} "
                                 + $"{R(r.GetProperty("iamt_paisa").GetInt64())} {R(r.GetProperty("camt_paisa").GetInt64())}")
                    .ToArray());
            Assert.Equal(
                ["Pune SEZ Unit 27 1234.11 222.14"],
                g1.RootElement.GetProperty("tbl6b_sez").EnumerateArray()
                    .Select(r => $"{r.GetProperty("party_name").GetString()} {r.GetProperty("pos").GetString()} "
                                 + $"{R(r.GetProperty("txval_paisa").GetInt64())} {R(r.GetProperty("iamt_paisa").GetInt64())}")
                    .ToArray());
        }
        using (var g9 = JsonDocument.Parse(GstReturnJson.Gstr9(c, from, to, GstRegistration.PrimaryId)))
            Assert.Equal("1234.11 222.14",
                $"{R(g9.RootElement.GetProperty("tbl4d_sez_value_paisa").GetInt64())} "
                + R(g9.RootElement.GetProperty("tbl4d_sez_igst_paisa").GetInt64()));
        using (var inv = JsonDocument.Parse(EInvoiceJson.BuildInv01(c, c.FindVoucher(sez)!)))
            Assert.Equal("SEZWP", inv.RootElement.GetProperty("TranDtls").GetProperty("SupTyp").GetString());
    }

    // ================================================================================ T2-227

    /// <summary>A Gujarat branch sale to a Gujarat buyer keyed today (CGST / SGST) beside one an earlier build posted with
    /// IGST 222.14 under the same branch. Only the older one is listed — reached from the Gateway by the arrow and Enter
    /// keys, Enter on its row opening it — and altering it, narration only, is refused by a sentence that names the
    /// branch registration and its GSTIN. Before: no list, and the refusal named "a GST rate, an HSN or the party's
    /// State".</summary>
    [AvaloniaFact]
    public void An_older_branch_sale_taxed_by_the_first_registration_is_listed_and_its_refusal_names_the_branch()
    {
        var (w, vm, branch) = Open();
        Guid today;
        try { today = KeyItemInvoice(w, vm, VoucherBaseType.Sales, "Surat Buyer", "Sales", "3", "411.37", branch: true); }
        finally { w.Close(); }

        // The older build's shape, posted on the live book behind the window (no screen can post it any more).
        var c = vm.Company!;
        var posted = c.FindVoucher(today)!;
        var igst = new GstService(c).ComputeInvoiceTax(
            [new GstService.TaxableLine(new Money(1_234.11m), 1800)], interState: true, GstTaxDirection.Output);
        var old = new LedgerService(c).Post(new Voucher(Guid.NewGuid(), posted.TypeId, posted.Date,
            posted.Lines.Where(l => l.Gst is null).Select(l => new EntryLine(l.LedgerId, l.Amount, l.Side)).Concat(igst.TaxLines).ToList(),
            number: posted.Number + 1, partyId: posted.PartyId, inventoryLines: posted.InventoryLines)
            { GstRegistrationId = branch }).Id;
        new CompanyStorage(_dir).Save(c);

        c = Reload();
        Assert.Equal("Central=111.07 State=111.07", Heads(c, today));
        Assert.Equal("Integrated=222.14", Heads(c, old));
        var row = Assert.Single(BranchIgstExceptions.Build(c, DateOnly.MinValue, DateOnly.MaxValue));
        Assert.Equal((old, "Surat Buyer", Gujarat, $"{BranchName} ({BranchGstin})", 222.14m),
            (row.VoucherId, row.Party, row.PartyState, row.Registration, row.Igst.Amount));

        var open = VoucherEntryViewModel.ForAlter(c, old, new CompanyStorage(_dir), onSaved: () => { }, onCancelled: () => { });
        Assert.True(open.Entry is not null, open.Refusal);
        open.Entry!.Narration = "checked";
        Assert.False(open.Entry.AcceptAlteration());
        Assert.Contains($"recorded under the registration {BranchName} ({BranchGstin})", open.Entry.Message, StringComparison.Ordinal);
        Assert.Contains("earlier build taxed it with IGST", open.Entry.Message, StringComparison.Ordinal);
        Assert.Contains("Raise a credit note against it and a fresh invoice under that registration", open.Entry.Message,
            StringComparison.Ordinal);

        // The same list, reached on the real window: Gateway > Exception Reports > the row, by arrows and Enter.
        var vm2 = vm;
        var w2 = new MainWindow { DataContext = vm2, Width = 1440, Height = 900 };
        try
        {
            w2.Show();
            vm2.ShowGateway();
            Pump(w2);
            ArrowToAndEnter(w2, vm2, "Exception Reports");
            ArrowToAndEnter(w2, vm2, ExceptionLabel);
            Assert.Equal(Screen.Report, vm2.CurrentScreen);
            Assert.Equal(ReportKind.BranchIgstExceptions, vm2.Reports!.Kind);
            var first = vm2.Reports.PayrollRows[0];
            Assert.Equal(old, first.DrillVoucherId);
            Assert.Contains($"{BranchName} ({BranchGstin})", first.Cells.Select(x => x.Text));
            Assert.Contains("222.14", first.Cells.Select(x => x.Text.Replace(",", "", StringComparison.Ordinal)));
        }
        finally { w2.Close(); }
    }

    // ================================================================================ wave 19 pb REVIEW additions
    //
    // The two tests above pin the item-invoice POSTING site and the item-invoice alteration refusal. The reviewer
    // reverted, one at a time, the other T2-226 / T2-227 sites this branch changed, and nothing above reddened:
    // the Accounting Invoice posting (a same-State service sale to an SEZ unit went back to CGST / SGST), the item and
    // Accounting Invoice alteration re-derivations (altering a same-State SEZ invoice was refused as "a master moved
    // after posting"), and the Accounting Invoice's T2-227 refusal (the generic sentence came back). These two cases
    // redden on each of those four mutations.

    /// <summary>A GST service ledger (SAC 998311, 18%) under Indirect Incomes, saved to the book.</summary>
    private DomainLedger AddConsultancy(Company c)
    {
        var l = new DomainLedger(Guid.NewGuid(), "Consultancy", c.FindGroupByName("Indirect Incomes")!.Id, Money.Zero, openingIsDebit: false)
        {
            SalesPurchaseGst = new StockItemGstDetails
            {
                HsnSac = "998311", Taxability = GstTaxability.Taxable, RateBasisPoints = 1800, SupplyType = GstSupplyType.Services,
            },
        };
        c.AddLedger(l);
        new CompanyStorage(_dir).Save(c);
        return l;
    }

    /// <summary>Keys one Accounting Invoice on the Sales type (Ctrl+H until the mode is reached, bounded; optionally F3 for
    /// the branch; Ctrl+A).</summary>
    private static Guid KeyServiceInvoice(
        MainWindow w, MainWindowViewModel vm, string party, string ledger, string amount, bool branch = false)
    {
        var c = vm.Company!;
        vm.OpenVoucher(c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Sales && t.IsActive));
        Pump(w);
        var e = vm.VoucherEntry!;
        for (var i = 0; i < 3 && !e.IsAccountingInvoice; i++) Press(w, PhysicalKey.H, RawInputModifiers.Control);
        Assert.True(e.IsAccountingInvoice, "three Ctrl+H presses never reached the Accounting Invoice");
        if (branch) PickBranchByKeys(w, vm);
        e.SelectedParty = e.Parties.Single(p => p.Ledger?.Name == party);
        if (e.AccountingInvoiceLines.Count == 0) e.AddAccountingInvoiceLine();
        e.AccountingInvoiceLines[0].SelectedLedger = e.AccountingInvoiceLedgers.Single(l => l.Name == ledger);
        e.AccountingInvoiceLines[0].AmountText = amount;
        e.RecalculateAccountingInvoice();
        Pump(w);
        var before = c.Vouchers.Count;
        Press(w, PhysicalKey.A, RawInputModifiers.Control);
        Assert.True(c.Vouchers.Count == before + 1, "not accepted: " + e.Message);
        var id = c.Vouchers[^1].Id;
        for (var i = 0; i < 4 && vm.VoucherEntry is not null; i++) vm.Back();
        Pump(w);
        return id;
    }

    /// <summary>Opens <paramref name="id"/> for alteration on a freshly reloaded book, changes only the narration and
    /// accepts. Returns "altered", or the refusal sentence.</summary>
    private string AlterNarration(Guid id)
    {
        var open = VoucherEntryViewModel.ForAlter(Reload(), id, new CompanyStorage(_dir), onSaved: () => { }, onCancelled: () => { });
        Assert.True(open.Entry is not null, open.Refusal);
        open.Entry!.Narration = "reviewed";
        return open.Entry.AcceptAlteration() ? "altered" : open.Entry.Message ?? string.Empty;
    }

    /// <summary>1,000.03 of consultancy to a Maharashtra SEZ unit from Maharashtra posts IGST 180.01 (s.7(5)(b)); 3 Pumps at
    /// 211.11 = 633.33 to it post IGST 114.00. Each is then altered (narration only) on a reloaded book and accepted, its
    /// tax unchanged. Before the party form reached them: the service posted CGST 90.01 / SGST 90.00, and both alterations
    /// were refused as "a master moved after posting".</summary>
    [AvaloniaFact]
    public void A_same_State_service_sale_to_an_SEZ_unit_posts_IGST_and_both_SEZ_invoices_can_be_altered()
    {
        var (w, vm, _) = Open();
        AddConsultancy(vm.Company!);
        Guid service, goods;
        try
        {
            service = KeyServiceInvoice(w, vm, "Pune SEZ Unit", "Consultancy", "1000.03");
            goods = KeyItemInvoice(w, vm, VoucherBaseType.Sales, "Pune SEZ Unit", "Sales", "3", "211.11");
        }
        finally { w.Close(); }

        var c = Reload();
        Assert.Equal("Integrated=180.01", Heads(c, service));
        Assert.Equal("Integrated=114.00", Heads(c, goods));

        Assert.Equal("altered", AlterNarration(service));
        Assert.Equal("altered", AlterNarration(goods));
        c = Reload();
        Assert.Equal("Integrated=180.01", Heads(c, service));
        Assert.Equal("Integrated=114.00", Heads(c, goods));
        Assert.Equal(["reviewed", "reviewed"], new[] { service, goods }.Select(id => c.FindVoucher(id)!.Narration ?? "").ToArray());
    }

    /// <summary>An Accounting Invoice of 500.05 under the Gujarat branch to a Gujarat buyer keyed today (CGST 45.01 / SGST
    /// 45.00), beside one an earlier build posted with IGST 90.01 under the same branch. Altering the older one is refused by
    /// the sentence naming the branch registration; the one keyed today alters.</summary>
    [AvaloniaFact]
    public void An_older_branch_service_invoice_taxed_by_the_first_registration_is_refused_naming_the_branch()
    {
        var (w, vm, branch) = Open();
        var c = vm.Company!;
        var consultancy = AddConsultancy(c);
        Guid today;
        try { today = KeyServiceInvoice(w, vm, "Surat Buyer", "Consultancy", "500.05", branch: true); }
        finally { w.Close(); }

        var posted = c.FindVoucher(today)!;
        var value = posted.Lines.Single(l => l.LedgerId == consultancy.Id).Amount;
        var igst = new GstService(c).ComputeInvoiceTax(
            [new GstService.TaxableLine(value, 1800)], interState: true, GstTaxDirection.Output);
        var lines = new List<EntryLine>
        {
            new(consultancy.Id, value, DrCr.Credit),
            new(posted.PartyId!.Value, new Money(value.Amount + igst.TotalTax.Amount), DrCr.Debit),
        };
        lines.AddRange(igst.TaxLines);
        var old = new LedgerService(c).Post(new Voucher(Guid.NewGuid(), posted.TypeId, posted.Date, lines,
            number: posted.Number + 1, partyId: posted.PartyId, isAccountingInvoice: true) { GstRegistrationId = branch }).Id;
        new CompanyStorage(_dir).Save(c);

        var r = Reload();
        Assert.Equal("Central=45.01 State=45.00", Heads(r, today));
        Assert.Equal("Integrated=90.01", Heads(r, old));

        var refusal = AlterNarration(old);
        Assert.Contains($"recorded under the registration {BranchName} ({BranchGstin})", refusal, StringComparison.Ordinal);
        Assert.Contains("earlier build taxed it with IGST", refusal, StringComparison.Ordinal);
        Assert.Equal("altered", AlterNarration(today));
    }

    /// <summary>Arrow down the active column (bounded by its own item count) to <paramref name="label"/> and press Enter.</summary>
    private static void ArrowToAndEnter(MainWindow window, MainWindowViewModel vm, string label)
    {
        for (var i = 0; i < vm.Menu.Count + 2; i++)
        {
            if (vm.Menu[vm.SelectedIndex].Label == label)
            {
                Press(window, PhysicalKey.Enter);
                return;
            }
            Press(window, PhysicalKey.ArrowDown);
        }
        Assert.Fail($"'{label}' was not reachable by arrow keys in the active column.");
    }
}
