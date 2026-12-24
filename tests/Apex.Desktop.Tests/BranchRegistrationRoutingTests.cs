using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Avalonia.Controls;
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
/// <b>T2-209 (wave 18, track na; census 6.8, 6.23; IV-538, IV-539)</b> — a document recorded under a branch
/// registration is routed, filed and printed from the State of that registration, not from the company's first one.
/// A Maharashtra (27) company with a Gujarat (24) branch, every voucher keyed on the real window (F3 picks the
/// registration, Ctrl+A accepts), every assertion on a book reloaded through a fresh <see cref="CompanyStorage"/>.
/// <para>Vendor, opened by content 2026-12-20 (help.tallysolutions.com/tally-prime/gst-regular-sales/gst-sales-tally/):
/// "if you have multiple registrations, press F3 (Company/Tax Registration) and select the registration under which you
/// want to create the voucher."</para>
/// </summary>
public sealed class BranchRegistrationRoutingTests : IDisposable
{
    private const string Maharashtra = "27";
    private const string Gujarat = "24";
    private const string BookName = "Two State Co";
    private const string BranchName = "Gujarat Registration";

    private static readonly string HeadGstin = GstinFor(Maharashtra, "AAPFU0939F");
    private static readonly string BranchGstin = GstinFor(Gujarat, "AAPFU0939F");

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ApexBranchRoute_" + Guid.NewGuid().ToString("N"));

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

    private static DomainLedger Add(
        Company c, string name, string group, string? partyState = null, string? pan = null, StockItemGstDetails? block = null)
    {
        var l = new DomainLedger(Guid.NewGuid(), name, c.FindGroupByName(group)!.Id, Money.Zero, openingIsDebit: false)
        {
            SalesPurchaseGst = block,
        };
        if (partyState is not null)
            l.PartyGst = new PartyGstDetails
            {
                RegistrationType = GstRegistrationType.Regular, Gstin = GstinFor(partyState, pan!), StateCode = partyState,
            };
        c.AddLedger(l);
        return l;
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
            EInvoicingEnabled = true, EInvoiceApplicableFrom = c.FinancialYearStart, EWayBillEnabled = true, EWayApplicableFrom = c.FinancialYearStart,
        });
        var branch = Guid.NewGuid();
        c.Gst!.AddRegistration(new GstRegistration(
            branch, BranchName, Gujarat, BranchGstin, GstRegistrationType.Regular, c.FinancialYearStart));
        c.Gst!.EnsureValid();
        new GstService(c).SeedAdvancedGst();

        var masters = new InventoryService(c);
        var nos = masters.CreateSimpleUnit("Nos", "Numbers");
        var pump = masters.CreateStockItem("Pump", masters.CreateStockGroup("Goods").Id, nos.Id);
        pump.Gst = new StockItemGstDetails { HsnSac = "841370", Taxability = GstTaxability.Taxable, RateBasisPoints = 1800 };
        masters.AddOpeningBalance(pump.Id, c.MainLocation!.Id, 1000m, Money.FromRupees(20m));

        Add(c, "Sales", "Sales Accounts");
        Add(c, "Purchases", "Purchase Accounts");
        Add(c, "Surat Buyer", "Sundry Debtors", Gujarat, "AAACC1206D");
        Add(c, "Pune Buyer", "Sundry Debtors", Maharashtra, "AAACC1206D");
        Add(c, "Surat Vendor", "Sundry Creditors", Gujarat, "AAACT1206D");
        Add(c, "Legal Fees", "Indirect Expenses", block: new StockItemGstDetails
        {
            HsnSac = "998211", Taxability = GstTaxability.Taxable, RateBasisPoints = 1800, SupplyType = GstSupplyType.Services,
            ReverseChargeApplicable = true, RcmCategoryId = c.Gst!.RcmCategories.First(x => x.SupplyNature == "Legal").Id,
        });
        Add(c, "Consulting", "Sales Accounts", block: new StockItemGstDetails
        { HsnSac = "998313", Taxability = GstTaxability.Taxable, RateBasisPoints = 1800, SupplyType = GstSupplyType.Services });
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

    /// <summary>Keys one item invoice and accepts it with Ctrl+A; the registration is picked before or after the lines.</summary>
    private static Guid KeyItemInvoice(
        MainWindow w, MainWindowViewModel vm, VoucherBaseType nature, string party, string value, string qty, string rate,
        bool branch, bool pickLast = false)
    {
        var c = vm.Company!;
        vm.OpenVoucher(c.VoucherTypes.First(t => t.BaseType == nature && t.IsActive));
        Pump(w);
        var e = vm.VoucherEntry!;
        Press(w, PhysicalKey.H, RawInputModifiers.Control);
        Assert.True(e.IsItemInvoice);
        if (branch && !pickLast) PickBranchByKeys(w, vm);
        e.SelectedParty = e.Parties.Single(p => p.Ledger?.Name == party);
        e.SelectedStockLedger = e.StockLedgers.Single(l => l.Name == value);
        var line = e.InventoryLines[0];
        line.SelectedItem = e.StockItems.Single(i => i.Name == "Pump");
        line.SelectedGodown = e.Godowns.First();
        line.QuantityText = qty;
        line.RateText = rate;
        Pump(w);
        if (branch && pickLast)
        {
            // Keyed under the head office the local Gujarat sale shows IGST; the F3 pick alone turns it into CGST + SGST.
            Assert.Equal(("0.00", "222.14"), (e.GstCgstText, e.GstIgstText));
            PickBranchByKeys(w, vm);
            Assert.Equal(("111.07", "0.00"), (e.GstCgstText, e.GstIgstText));
        }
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

    /// <summary>The posting half: 3 Pumps at 411.37 = 1,234.11 taxable from the branch. Local buyer: CGST 111.07 + SGST
    /// 111.07. Maharashtra buyer: IGST 222.14. The same two buyers from the head office get the opposite.</summary>
    [AvaloniaFact]
    public void A_branch_sale_keyed_after_F3_posts_the_heads_of_the_branch_state()
    {
        var (w, vm, _) = Open();
        Guid local, inter, headLocal, headInter, pickedLast;
        try
        {
            local = KeyItemInvoice(w, vm, VoucherBaseType.Sales, "Surat Buyer", "Sales", "3", "411.37", branch: true);
            inter = KeyItemInvoice(w, vm, VoucherBaseType.Sales, "Pune Buyer", "Sales", "3", "411.37", branch: true);
            pickedLast = KeyItemInvoice(w, vm, VoucherBaseType.Sales, "Surat Buyer", "Sales", "3", "411.37", branch: true, pickLast: true);
            headLocal = KeyItemInvoice(w, vm, VoucherBaseType.Sales, "Pune Buyer", "Sales", "3", "411.37", branch: false);
            headInter = KeyItemInvoice(w, vm, VoucherBaseType.Sales, "Surat Buyer", "Sales", "3", "411.37", branch: false);
        }
        finally { w.Close(); }

        var c = Reload();
        Assert.Equal(
            [
                "Central=111.07 State=111.07", "Integrated=222.14", "Central=111.07 State=111.07",
                "Central=111.07 State=111.07", "Integrated=222.14",
            ],
            new[] { local, inter, pickedLast, headLocal, headInter }.Select(id => Heads(c, id)).ToArray());
    }

    /// <summary>The other two posting routes under F3: a reverse-charge purchase keyed on the plain grid (legal fees
    /// 1,000.01 from a Surat advocate posts CGST 90.00 + SGST 90.00 each way, not IGST) and a service sale keyed as an
    /// accounting invoice.</summary>
    [AvaloniaFact]
    public void Reverse_charge_and_service_invoices_keyed_under_the_branch_use_its_state()
    {
        var (w, vm, _) = Open();
        Guid rcm, service;
        try
        {
            var c = vm.Company!;
            vm.OpenVoucher(c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Purchase && t.IsActive));
            Pump(w);
            var e = vm.VoucherEntry!;
            e.Lines[0].SelectedLedger = c.FindLedgerByName("Legal Fees");
            e.Lines[0].Side = DrCr.Debit;
            e.Lines[0].AmountText = "1000.01";
            e.Lines[1].SelectedLedger = c.FindLedgerByName("Surat Vendor");
            e.Lines[1].Side = DrCr.Credit;
            e.Lines[1].AmountText = "1000.01";
            Pump(w);
            Assert.Equal("Inter-State (IGST)", e.RcmPosText);
            PickBranchByKeys(w, vm);
            Assert.Equal("Intra-State (CGST+SGST)", e.RcmPosText);
            Press(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.True(c.Vouchers.Count == 1, "not accepted: " + e.Message);
            rcm = c.Vouchers[^1].Id;
            for (var i = 0; i < 4 && vm.VoucherEntry is not null; i++) vm.Back();

            vm.OpenVoucher(c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Sales && t.IsActive));
            Pump(w);
            e = vm.VoucherEntry!;
            for (var i = 0; i < 4 && !e.IsAccountingInvoice; i++) Press(w, PhysicalKey.H, RawInputModifiers.Control);
            Assert.True(e.IsAccountingInvoice);
            e.SelectedParty = e.Parties.Single(p => p.Ledger?.Name == "Surat Buyer");
            e.AccountingInvoiceLines[0].SelectedLedger = c.FindLedgerByName("Consulting");
            e.AccountingInvoiceLines[0].AmountText = "777.77";
            Pump(w);
            PickBranchByKeys(w, vm);
            Press(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.True(c.Vouchers.Count == 2, "not accepted: " + e.Message);
            service = c.Vouchers[^1].Id;
        }
        finally { w.Close(); }

        var book = Reload();
        Assert.Equal("Central=90.00 Central=90.00 State=90.00 State=90.00", Heads(book, rcm));
        Assert.Equal("Central=70.00 State=70.00", Heads(book, service));
    }

    /// <summary>The reading half, on the reloaded book: the branch's local sale is filed with place of supply 24 in its own
    /// GSTR-1 (the JSON bytes), the invoice prints Gujarat and the branch's GSTIN, INV-01 names the branch as seller, the
    /// e-Way Bill leaves from Gujarat, and the branch's GSTR-3B JSON carries the branch's GSTIN. The inter-State sale from
    /// the same branch is filed with 27.</summary>
    [AvaloniaFact]
    public void A_branch_document_is_filed_and_printed_from_the_branch_state()
    {
        var (w, vm, branch) = Open();
        Guid local, inter, head;
        try
        {
            local = KeyItemInvoice(w, vm, VoucherBaseType.Sales, "Surat Buyer", "Sales", "3", "23411.37", branch: true);
            inter = KeyItemInvoice(w, vm, VoucherBaseType.Sales, "Pune Buyer", "Sales", "3", "411.37", branch: true);
            head = KeyItemInvoice(w, vm, VoucherBaseType.Sales, "Pune Buyer", "Sales", "3", "411.37", branch: false);
        }
        finally { w.Close(); }

        var c = Reload();
        var (from, to) = (c.FinancialYearStart, c.FinancialYearStart.AddYears(1).AddDays(-1));
        Voucher V(Guid id) => c.FindVoucher(id)!;

        using (var g1 = JsonDocument.Parse(GstReturnJson.Gstr1(c, from, to, branch)))
        {
            Assert.Equal(BranchGstin, g1.RootElement.GetProperty("gstin").GetString());
            Assert.Equal(["24", "27"], g1.RootElement.GetProperty("b2b").EnumerateArray()
                .Select(r => r.GetProperty("pos").GetString()!).OrderBy(x => x).ToArray());
        }
        using (var g3b = JsonDocument.Parse(GstReturnJson.Gstr3b(c, from, to, branch)))
            Assert.Equal(BranchGstin, g3b.RootElement.GetProperty("gstin").GetString());
        using (var g3b = JsonDocument.Parse(GstReturnJson.Gstr3b(c, from, to, GstRegistration.PrimaryId)))
            Assert.Equal(HeadGstin, g3b.RootElement.GetProperty("gstin").GetString());

        string Printed(Guid id)
        {
            var p = VoucherPrintProjector.ProjectInvoice(c, V(id));
            return $"{p.PlaceOfSupply} / {p.Seller.Gstin} {p.Seller.StateText} / {(p.IsInterState == true ? "IGST" : "CGST+SGST")}";
        }
        Assert.Equal($"Gujarat (24) / {BranchGstin} Gujarat (24) / CGST+SGST", Printed(local));
        Assert.Equal($"Maharashtra (27) / {BranchGstin} Gujarat (24) / IGST", Printed(inter));
        Assert.Equal($"Maharashtra (27) / {HeadGstin} Maharashtra (27) / CGST+SGST", Printed(head));

        string Irp(Guid id)
        {
            using var j = JsonDocument.Parse(EInvoiceJson.BuildInv01(c, V(id)));
            var (s, b) = (j.RootElement.GetProperty("SellerDtls"), j.RootElement.GetProperty("BuyerDtls"));
            return $"{s.GetProperty("Gstin").GetString()} {s.GetProperty("Stcd").GetString()} -> {b.GetProperty("Pos").GetString()}";
        }
        Assert.Equal($"{BranchGstin} 24 -> 24", Irp(local));
        Assert.Equal($"{BranchGstin} 24 -> 27", Irp(inter));
        Assert.Equal($"{HeadGstin} 27 -> 27", Irp(head));

        var eway = new EWayBillService(c);
        var record = eway.PrepareRecord(V(local), V(local).Date, shipToGstin: GstinFor(Gujarat, "AAACC1206D"));
        Assert.Equal(("24", "24"), (record.ShipFromStateCode, record.ShipToStateCode));
        using var ewb = JsonDocument.Parse(EWayBillJson.BuildEwb01(c, V(local), record));
        Assert.Equal((BranchGstin, 24, 24), (ewb.RootElement.GetProperty("fromGstin").GetString(),
            ewb.RootElement.GetProperty("fromStateCode").GetInt32(), ewb.RootElement.GetProperty("actFromStateCode").GetInt32()));
    }

    /// <summary>Altering a branch's local sale re-derives CGST + SGST. A branch sale an earlier build posted with IGST to a
    /// local buyer is not rewritten behind the operator: the alteration is refused, naming the credit note and fresh
    /// invoice, and GSTR-1 states no place of supply for it, because IGST in the branch's own State has none.</summary>
    [AvaloniaFact]
    public void Altering_a_branch_sale_keeps_its_heads_and_a_wrongly_taxed_older_one_is_refused()
    {
        var (w, vm, branch) = Open();
        Guid local;
        try { local = KeyItemInvoice(w, vm, VoucherBaseType.Sales, "Surat Buyer", "Sales", "3", "411.37", branch: true); }
        finally { w.Close(); }

        var c = Reload();
        var posted = c.FindVoucher(local)!;
        var igst = new GstService(c).ComputeInvoiceTax(
            [new GstService.TaxableLine(new Money(1_234.11m), 1800)], interState: true, GstTaxDirection.Output);
        var old = new LedgerService(c).Post(new Voucher(Guid.NewGuid(), posted.TypeId, posted.Date,
            posted.Lines.Where(l => l.Gst is null).Select(l => new EntryLine(l.LedgerId, l.Amount, l.Side)).Concat(igst.TaxLines).ToList(),
            number: posted.Number + 1, partyId: posted.PartyId, inventoryLines: posted.InventoryLines)
            { GstRegistrationId = branch }).Id;
        new CompanyStorage(_dir).Save(c);

        VoucherEntryViewModel Alter(Guid id)
        {
            var open = VoucherEntryViewModel.ForAlter(c, id, new CompanyStorage(_dir), onSaved: () => { }, onCancelled: () => { });
            Assert.True(open.Entry is not null, open.Refusal);
            return open.Entry!;
        }
        var e = Alter(local);
        e.InventoryLines[0].QuantityText = "4";
        Assert.True(e.AcceptAlteration(), e.Message);
        e = Alter(old);
        e.Narration = "checked";
        Assert.False(e.AcceptAlteration());
        // T2-227 (wave 19, pb): the refusal now names the branch registration rather than "a master moved".
        Assert.Contains($"recorded under the registration {BranchName} ({BranchGstin})", e.Message, StringComparison.Ordinal);
        Assert.Contains("Raise a credit note against it and a fresh invoice", e.Message, StringComparison.Ordinal);

        c = Reload();
        Assert.Equal("Central=148.10 State=148.09", Heads(c, local));
        Assert.Equal("Integrated=222.14", Heads(c, old));
        using var g1 = JsonDocument.Parse(GstReturnJson.Gstr1(
            c, c.FinancialYearStart, c.FinancialYearStart.AddYears(1).AddDays(-1), branch));
        Assert.Equal(["(none)", "24"], g1.RootElement.GetProperty("b2b").EnumerateArray()
            .Select(r => r.GetProperty("pos").GetString() ?? "(none)").OrderBy(x => x, StringComparer.Ordinal).ToArray());
    }
}
