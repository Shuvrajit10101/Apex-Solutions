using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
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
/// 🔴 <b>T2-176 (wave 16, track ld) — a VALUE-ONLY §34 debit note for an increase in sale value.</b>
///
/// <para><b>Vendor ground</b> (help.tallysolutions.com/increase-in-sale-value/, Debit Note, opened by content
/// 2026-12-08): "Press Ctrl+H (Change Mode) and select Item Invoice mode." … "Select the Sales ledger." … "Under
/// Name of Item, select the stock item sold originally. Do not specify Quantity and Rate." … "In Amount, enter the
/// additional sale value." On main the item grid had no Amount and every line needed a quantity, so a price-only
/// revision moved stock.</para>
///
/// <para>Driven through the real window (Alt+F5, Ctrl+H, the Amount typed into the realised box, Ctrl+A). Every
/// figure is read off the book reloaded through a fresh <see cref="CompanyStorage"/>: the note carries the item
/// with NO quantity, stock is UNCHANGED, the Sales ledger and Output tax carry the revision, and the GSTR-1 cdnr
/// row, GSTR-3B 3.1(a) and GSTR-9C 5R are read off their JSON bytes. Hand-worked: a sale of 6 Widgets at ₹41.67 =
/// ₹250.02 (CGST 22.50 + SGST 22.50); then a value-only revision of ₹125.01 at 18% = ₹22.50 tax (11.25 + 11.25),
/// customer Dr ₹147.51. 3.1(a) = 250.02 + 125.01 = ₹375.03; CGST 22.50 + 11.25 = ₹33.75.</para>
/// </summary>
public sealed class ValueOnlyPriceRevisionDebitNoteTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ApexValOnlyDn_" + Guid.NewGuid().ToString("N"));

    private const string GstinHome = "27AAPFU0939F1ZV";
    private const string GstinParty = "27AAACR5055K1Z5";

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

    private static void Pump(MainWindow w)
    {
        w.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        w.UpdateLayout();
    }

    private sealed record Kit(MainWindowViewModel Vm, Guid WidgetId, Guid GodownId, Guid SalesId, Guid CustomerId,
        Guid SupplierId, Guid PurchaseReturnsId);

    private static DomainLedger AddLedger(Company c, string name, string group, string? gstin = null)
    {
        var l = new DomainLedger(Guid.NewGuid(), name, c.FindGroupByName(group)!.Id, Money.Zero, openingIsDebit: false);
        if (gstin is not null)
            l.PartyGst = new PartyGstDetails { RegistrationType = GstRegistrationType.Regular, Gstin = gstin, StateCode = "27" };
        c.AddLedger(l);
        return l;
    }

    private Kit Seed(string name)
    {
        var storage = new CompanyStorage(_dir);
        var vm = new MainWindowViewModel(storage);
        vm.NewCompanyName = name;
        vm.CreateCompany();
        var c = vm.Company!;
        new GstService(c).EnableGst(new GstConfig
        {
            HomeStateCode = "27", Gstin = GstinHome, RegistrationType = GstRegistrationType.Regular,
            ApplicableFrom = c.FinancialYearStart, Periodicity = GstReturnPeriodicity.Monthly,
        });
        var masters = new InventoryService(c);
        var nos = masters.CreateSimpleUnit("Nos", "Numbers");
        var widget = masters.CreateStockItem("Widget", masters.CreateStockGroup("Goods").Id, nos.Id);
        widget.Gst = new StockItemGstDetails { HsnSac = "847130", Taxability = GstTaxability.Taxable, RateBasisPoints = 1800 };
        masters.AddOpeningBalance(widget.Id, c.MainLocation!.Id, 100m, Money.FromRupees(20m));
        AddLedger(c, "Purchases", "Purchase Accounts");
        var pr = AddLedger(c, "Purchase Returns", "Purchase Accounts");
        var sales = AddLedger(c, "Sales", "Sales Accounts");
        var customer = AddLedger(c, "Beta Buyers", "Sundry Debtors", GstinParty);
        var supplier = AddLedger(c, "Acme Supplies", "Sundry Creditors", "27AABCU9603R1ZM");
        storage.Save(c);
        return new Kit(vm, widget.Id, c.MainLocation!.Id, sales.Id, customer.Id, supplier.Id, pr.Id);
    }

    private Company Reload(string name)
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var fresh = new CompanyStorage(_dir);
        return fresh.Load(fresh.ListCompanies().Single(e => e.Name == name));
    }

    /// <summary>Posts the original sale (6 Widgets at ₹41.67) by Ctrl+H / Ctrl+A.</summary>
    private static Voucher PostSale(MainWindow w, Kit k)
    {
        var c = k.Vm.Company!;
        var type = c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Sales && t.IsActive);
        k.Vm.OpenVoucher(type);
        Pump(w);
        var e = k.Vm.VoucherEntry!;
        w.KeyPressQwerty(PhysicalKey.H, RawInputModifiers.Control);
        Pump(w);
        Assert.True(e.IsItemInvoice);
        e.SelectedParty = e.Parties.Single(p => p.Ledger?.Id == k.CustomerId);
        e.SelectedStockLedger = e.StockLedgers.Single(l => l.Id == k.SalesId);
        var line = e.InventoryLines[0];
        line.SelectedItem = e.StockItems.Single(i => i.Id == k.WidgetId);
        line.SelectedGodown = e.Godowns.Single(g => g.Id == k.GodownId);
        line.QuantityText = "6";
        line.RateText = "41.67";
        Pump(w);
        var before = c.Vouchers.Count;
        w.KeyPressQwerty(PhysicalKey.A, RawInputModifiers.Control);
        Pump(w);
        Assert.True(c.Vouchers.Count == before + 1, "sale not accepted: " + e.Message);
        var posted = c.Vouchers.Last(v => v.TypeId == type.Id);
        if (k.Vm.VoucherEntry is not null) { k.Vm.Back(); Pump(w); }
        return posted;
    }

    /// <summary>Alt+F5, Ctrl+H, the party, §34 on (linked to <paramref name="sale"/>), the Sales ledger, the item
    /// named with NO quantity and NO rate. Returns the screen, Amount not yet typed.</summary>
    private static VoucherEntryViewModel OpenValueNote(MainWindow w, Kit k, Guid partyId, Voucher? sale)
    {
        w.KeyPressQwerty(PhysicalKey.F5, RawInputModifiers.Alt);
        Pump(w);
        var e = k.Vm.VoucherEntry!;
        Assert.Equal(VoucherBaseType.DebitNote, e.Type.BaseType);
        w.KeyPressQwerty(PhysicalKey.H, RawInputModifiers.Control);
        Pump(w);
        Assert.True(e.IsItemInvoice);
        e.SelectedParty = e.Parties.Single(p => p.Ledger?.Id == partyId);
        e.IsSection34Note = true;
        if (sale is not null)
            e.SelectedCdnOriginalInvoice = e.CdnOriginalInvoices.Single(o => o.Invoice?.Id == sale.Id);
        else
        {
            e.SelectedCdnOriginalInvoice = e.CdnOriginalInvoices.Single(o => o.IsConsolidated);
            e.CdnOriginalInvoiceNumber = "INV-77";
        }
        e.SelectedCdnReasonCode = "04 Correction in invoice";
        if (e.StockLedgers.FirstOrDefault(l => l.Id == k.SalesId) is { } salesLedger) e.SelectedStockLedger = salesLedger;
        else e.SelectedStockLedger = e.StockLedgers.Single(l => l.Id == k.PurchaseReturnsId);
        var line = e.InventoryLines[0];
        line.SelectedItem = e.StockItems.Single(i => i.Id == k.WidgetId);
        line.SelectedGodown = e.Godowns.Single(g => g.Id == k.GodownId);
        Pump(w);
        return e;
    }

    /// <summary>The realised value-only Amount box on the first item row, or null when none is shown.</summary>
    private static TextBox? AmountBox(MainWindow w) =>
        w.GetVisualDescendants().OfType<TextBox>()
            .FirstOrDefault(t => t.Name == "ItemValueOnlyAmount" && t.IsEffectivelyVisible);

    private static void TypeAmount(MainWindow w, string amount)
    {
        var box = AmountBox(w);
        Assert.True(box is not null, "no visible value-only Amount box on the outward section 34 debit note");
        box!.Focus();
        w.KeyTextInput(amount);
        Pump(w);
    }

    private static (DateOnly From, DateOnly To) Fy(Company c) =>
        (c.FinancialYearStart, c.FinancialYearStart.AddYears(1).AddDays(-1));

    /// <summary>
    /// 🔴 <b>THE CAPABILITY, ON THE RELOADED BOOK.</b> The note carries the Widget with NO quantity and a value of
    /// ₹125.01, stock stays at 94 (100 opening − 6 sold), the Sales ledger is credited ₹125.01 and Output CGST/SGST
    /// ₹11.25 each, the customer is debited ₹147.51; GSTR-1 files one Debit cdnr row of ₹125.01 / CGST ₹11.25,
    /// GSTR-3B 3.1(a) carries ₹375.03 / CGST ₹33.75, and GSTR-9C 5R is 0.
    /// </summary>
    [AvaloniaFact]
    public void Value_only_debit_note_moves_no_stock_and_files_the_revision_on_the_reloaded_book()
    {
        const string name = "Value Only DN Co";
        var k = Seed(name);
        var w = new MainWindow { DataContext = k.Vm, Width = 1440, Height = 900 };
        Guid noteId;
        try
        {
            w.Show();
            Pump(w);
            var sale = PostSale(w, k);
            var e = OpenValueNote(w, k, k.CustomerId, sale);
            TypeAmount(w, "125.01");
            Assert.True(e.InventoryLines[0].IsValueOnlyEntry);
            var before = k.Vm.Company!.Vouchers.Count;
            w.KeyPressQwerty(PhysicalKey.A, RawInputModifiers.Control);
            Pump(w);
            Assert.True(k.Vm.Company!.Vouchers.Count == before + 1, "value-only note not accepted: " + e.Message);
            noteId = k.Vm.Company!.Vouchers.Last(v => v.TypeId == e.Type.Id).Id;
        }
        finally { w.Close(); }

        var c = Reload(name);
        var note = c.FindVoucher(noteId)!;

        // The item is on the note — with NO quantity — and its value is the amount.
        var il = Assert.Single(note.InventoryLines);
        Assert.Equal(k.WidgetId, il.StockItemId);
        Assert.True(il.IsValueOnly);
        Assert.Equal(0m, il.Quantity);
        Assert.Equal(0m, il.BilledQuantity);
        Assert.Equal(125.01m, il.Value.Amount);

        // Stock is UNCHANGED by the note: 100 opening − 6 sold.
        var asOf = c.FinancialYearStart.AddYears(1).AddDays(-1);
        Assert.Equal(94m, new InventoryLedger(c).OnHand(k.WidgetId, asOf));

        var value = Assert.Single(note.Lines, l => l.LedgerId == k.SalesId);
        Assert.Equal((DrCr.Credit, 125.01m), (value.Side, value.Amount.Amount));
        var outCgst = c.FindLedgerByName(GstService.TaxLedgerName(GstTaxHead.Central, GstTaxDirection.Output))!.Id;
        var outSgst = c.FindLedgerByName(GstService.TaxLedgerName(GstTaxHead.State, GstTaxDirection.Output))!.Id;
        Assert.Equal((DrCr.Credit, 11.25m), Pair(Assert.Single(note.Lines, l => l.LedgerId == outCgst)));
        Assert.Equal((DrCr.Credit, 11.25m), Pair(Assert.Single(note.Lines, l => l.LedgerId == outSgst)));
        Assert.Equal((DrCr.Debit, 147.51m), Pair(Assert.Single(note.Lines, l => l.LedgerId == k.CustomerId)));

        var (from, to) = Fy(c);
        using (var g1 = JsonDocument.Parse(GstReturnJson.Gstr1(c, from, to)))
        {
            var row = Assert.Single(g1.RootElement.GetProperty("cdnr").EnumerateArray());
            Assert.Equal("Debit", row.GetProperty("ntty").GetString());
            Assert.Equal(12_501L, row.GetProperty("txval_paisa").GetInt64());
            Assert.Equal(1_125L, row.GetProperty("camt_paisa").GetInt64());
        }
        using (var g3b = JsonDocument.Parse(GstReturnJson.Gstr3b(c, from, to)))
        {
            Assert.Equal(37_503L, g3b.RootElement.GetProperty("tbl3_1a_txval_paisa").GetInt64());
            Assert.Equal(3_375L, g3b.RootElement.GetProperty("tbl3_1a_camt_paisa").GetInt64());
        }
        using (var g9c = JsonDocument.Parse(GstReturnJson.Gstr9c(c, from, to)))
            Assert.Equal(0L, g9c.RootElement.GetProperty("tbl5r_unreconciled_turnover_paisa").GetInt64());
    }

    /// <summary>
    /// The HSN is still carried: GSTR-1's HSN summary files 847130 at the sale's 6 units and the combined taxable
    /// value ₹375.03 — the note adds value, and NO quantity.
    /// </summary>
    [AvaloniaFact]
    public void Value_only_debit_note_carries_the_item_hsn_into_the_gstr1_hsn_summary_with_no_quantity()
    {
        const string name = "Value Only DN HSN Co";
        var k = Seed(name);
        var w = new MainWindow { DataContext = k.Vm, Width = 1440, Height = 900 };
        try
        {
            w.Show();
            Pump(w);
            var sale = PostSale(w, k);
            var e = OpenValueNote(w, k, k.CustomerId, sale);
            TypeAmount(w, "125.01");
            w.KeyPressQwerty(PhysicalKey.A, RawInputModifiers.Control);
            Pump(w);
            Assert.Equal(2, k.Vm.Company!.Vouchers.Count);
        }
        finally { w.Close(); }

        var c = Reload(name);
        var (from, to) = Fy(c);
        var hsn = Apex.Ledger.Reports.Gstr1.Build(c, from, to).HsnSummary;
        var row = Assert.Single(hsn, h => h.HsnSac == "847130");
        Assert.Equal(6m, row.Quantity);
        Assert.Equal(375.03m, row.TaxableValue.Amount);
    }

    /// <summary>
    /// The Amount is offered on the outward note only: a §34 debit note to a SUPPLIER (a purchase return) shows no
    /// Amount box, so a goods return can never be keyed as a stockless value.
    /// </summary>
    [AvaloniaFact]
    public void Debit_note_to_a_supplier_offers_no_value_only_amount()
    {
        const string name = "Value Only DN Supplier Co";
        var k = Seed(name);
        var w = new MainWindow { DataContext = k.Vm, Width = 1440, Height = 900 };
        try
        {
            w.Show();
            Pump(w);
            var e = OpenValueNote(w, k, k.SupplierId, sale: null);
            Assert.Null(AmountBox(w));
            Assert.False(e.InventoryLines[0].AllowsValueOnly);
        }
        finally { w.Close(); }
    }

    /// <summary>
    /// The note re-opens for ALTERATION on the reloaded book as it was keyed — the Amount alone, no Quantity, no
    /// Rate — and an amended amount re-posts value-only: ₹130.00 on the Sales ledger, stock still 94.
    /// </summary>
    [AvaloniaFact]
    public void Value_only_debit_note_reopens_for_alteration_with_its_amount_and_reposts_value_only()
    {
        const string name = "Value Only DN Alter Co";
        var k = Seed(name);
        var w = new MainWindow { DataContext = k.Vm, Width = 1440, Height = 900 };
        Guid noteId;
        try
        {
            w.Show();
            Pump(w);
            var sale = PostSale(w, k);
            var e = OpenValueNote(w, k, k.CustomerId, sale);
            TypeAmount(w, "125.01");
            w.KeyPressQwerty(PhysicalKey.A, RawInputModifiers.Control);
            Pump(w);
            noteId = k.Vm.Company!.Vouchers.Last(v => v.TypeId == e.Type.Id).Id;
        }
        finally { w.Close(); }

        var book = Reload(name);
        var open = VoucherEntryViewModel.ForAlter(book, noteId, new CompanyStorage(_dir), () => { }, () => { });
        Assert.True(open.Refusal is null, "the value-only note did not re-open: " + open.Refusal);
        var alter = open.Entry!;
        var row = alter.InventoryLines.First(l => !l.IsBlank);
        Assert.True(row.IsValueOnlyEntry);
        Assert.Equal(string.Empty, row.QuantityText);
        Assert.Equal(string.Empty, row.RateText);
        Assert.Equal(125.01m, row.ParsedValueOnlyAmount);

        row.ValueOnlyAmountText = "130.00";
        alter.RecalculateItemInvoice();
        Assert.True(alter.AcceptAlteration(), "alteration not accepted: " + alter.Message);

        var c = Reload(name);
        var note = c.FindVoucher(noteId)!;
        var il = Assert.Single(note.InventoryLines);
        Assert.True(il.IsValueOnly);
        Assert.Equal(130.00m, il.Value.Amount);
        Assert.Equal((DrCr.Credit, 130.00m), Pair(Assert.Single(note.Lines, l => l.LedgerId == k.SalesId)));
        Assert.Equal(94m, new InventoryLedger(c).OnHand(k.WidgetId, c.FinancialYearStart.AddYears(1).AddDays(-1)));
    }

    private static TextBox RowBox(MainWindow w, object row, Func<TextBox, bool> which) =>
        w.GetVisualDescendants().OfType<TextBox>()
            .Single(t => ReferenceEquals(t.DataContext, row) && t.IsEffectivelyVisible && which(t));

    private static void TypeInto(MainWindow w, TextBox box, string text)
    {
        box.Focus();
        box.SelectAll();
        w.KeyTextInput(text);
        Pump(w);
    }

    /// <summary>
    /// IV-496 / IV-497 — ONE NOTE, GOODS AND A PRICE REVISION, keyed through the real window and read off the reloaded
    /// book. Row 1: 3 Widgets at ₹20,123.45 (₹60,370.35; CGST and SGST ₹5,433.33 each). Row 2: a ₹7,001.11 revision on cost lot
    /// LOT/1. The batch first typed on row 2 is refused by name and nothing posts; with it cleared the note is accepted,
    /// the lot's number is on the stored line and its revenue is in Item Cost Analysis, and the e-Way Bill screen lists
    /// and writes the goods alone (₹71,237.01, one item, quantity 3), not the ₹79,498.32 note.
    /// </summary>
    [AvaloniaFact]
    public void Goods_with_a_price_revision_key_post_and_e_way_bill_the_goods_alone()
    {
        const string name = "Mixed DN Co";
        var k = Seed(name);
        k.Vm.Company!.EnableCostTracking = true;
        k.Vm.Company!.Gst!.EWayBillEnabled = true;
        k.Vm.Company!.Gst!.EWayIntraStateApplicable = true;
        k.Vm.Company!.Gst!.EWayApplicableFrom = k.Vm.Company!.FinancialYearStart;
        var w = new MainWindow { DataContext = k.Vm, Width = 1440, Height = 900 };
        Guid noteId;
        try
        {
            w.Show();
            Pump(w);
            var sale = PostSale(w, k);
            var e = OpenValueNote(w, k, k.CustomerId, sale);
            e.InventoryLines[0].QuantityText = "3";
            e.InventoryLines[0].RateText = "20123.45";
            Pump(w);
            if (e.InventoryLines.Count < 2) { e.AddInventoryLine(); Pump(w); }
            var row = e.InventoryLines[1];
            row.SelectedItem = e.StockItems.Single(i => i.Id == k.WidgetId);
            row.SelectedGodown = e.Godowns.Single(g => g.Id == k.GodownId);
            Pump(w);
            TypeInto(w, RowBox(w, row, t => t.Name == "ItemValueOnlyAmount"), "7001.11");
            TypeInto(w, RowBox(w, row, t => ToolTip.GetTip(t) is string s && s.Contains("Item Cost Analysis")), "LOT/1");
            TypeInto(w, RowBox(w, row, t => Grid.GetColumn(t) == 5 && t.PlaceholderText == "—"), "B-7");
            Assert.Equal("B-7", row.BatchLabel);

            var before = k.Vm.Company!.Vouchers.Count;
            w.KeyPressQwerty(PhysicalKey.A, RawInputModifiers.Control);
            Pump(w);
            Assert.Equal(before, k.Vm.Company!.Vouchers.Count);
            Assert.Contains("batch 'B-7' cannot be recorded on it", e.Message);

            row.BatchLabel = string.Empty;
            Pump(w);
            w.KeyPressQwerty(PhysicalKey.A, RawInputModifiers.Control);
            Pump(w);
            Assert.True(k.Vm.Company!.Vouchers.Count == before + 1, "mixed note not accepted: " + e.Message);
            noteId = k.Vm.Company!.Vouchers.Last(v => v.TypeId == e.Type.Id).Id;
        }
        finally { w.Close(); }

        var c = Reload(name);
        var note = c.FindVoucher(noteId)!;
        var revision = Assert.Single(note.InventoryLines, l => l.IsValueOnly);
        Assert.Equal((7_001.11m, "LOT/1"), (revision.Value.Amount, revision.CostTrackingNumber));
        var asOf = Fy(c).To;
        var lot = Assert.Single(Apex.Ledger.Reports.ItemCostAnalysis.BuildBreakup(c, asOf));
        Assert.Equal((7_001.11m, 0m), (lot.Revenue.Amount, lot.OutwardQuantity));

        byte[]? written = null;
        var screen = new GenerateEWayBillViewModel(c, new CompanyStorage(_dir), onChanged: null,
            folder: "C:/nowhere", today: note.Date, now: () => new DateTimeOffset(note.Date.ToDateTime(TimeOnly.MinValue)),
            writeBytes: (_, b) => written = b);
        var listed = screen.Rows.Single(r => r.VoucherId == noteId);
        Assert.Equal("71,237.01", listed.ConsignmentValue);
        screen.HighlightedIndex = screen.Rows.IndexOf(listed);
        screen.VehicleNumber = "MH12AB1234";
        screen.DistanceKmText = "250";
        screen.ShipToGstin = GstinParty;
        Assert.True(screen.PrepareAndWriteJson(), screen.Message);
        using var json = JsonDocument.Parse(written!);
        Assert.Equal(71_237.01m, json.RootElement.GetProperty("totInvValue").GetDecimal());
        Assert.Equal(3m, Assert.Single(json.RootElement.GetProperty("itemList").EnumerateArray().ToList())
            .GetProperty("quantity").GetDecimal());

        // Re-opened for alteration, the lot's number is still on the revision row, so re-accepting keeps it.
        var open = VoucherEntryViewModel.ForAlter(c, noteId, new CompanyStorage(_dir), () => { }, () => { });
        Assert.True(open.Refusal is null, "the mixed note did not re-open: " + open.Refusal);
        Assert.Equal("LOT/1", open.Entry!.InventoryLines.Single(l => l.IsValueOnlyEntry).CostTracking);
    }

    private static (DrCr, decimal) Pair(EntryLine l) => (l.Side, l.Amount.Amount);

    /// <summary>
    /// T2-202 L4 (N6). A price revision that carries a batch (this screen never writes one; an import can) is refused by
    /// name when it is opened for alteration, because the screen has nowhere to show the batch and would drop it.
    /// Ctrl+Enter on the note's Day Book row, on the book reloaded through a fresh store.
    /// </summary>
    [AvaloniaFact]
    public void A_value_only_line_carrying_a_batch_is_refused_by_name_on_re_open()
    {
        const string name = "Value Only DN Batch Co";
        var k = Seed(name);
        var w = new MainWindow { DataContext = k.Vm, Width = 1440, Height = 900 };
        Guid noteId;
        try
        {
            w.Show();
            Pump(w);
            var sale = PostSale(w, k);
            var e = OpenValueNote(w, k, k.CustomerId, sale);
            TypeAmount(w, "125.01");
            w.KeyPressQwerty(PhysicalKey.A, RawInputModifiers.Control);
            Pump(w);
            noteId = k.Vm.Company!.Vouchers.Last(v => v.TypeId == e.Type.Id).Id;
        }
        finally { w.Close(); }

        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var entry = new CompanyStorage(_dir).ListCompanies().Single(x => x.Name == name);
        using (var db = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={entry.DatabasePath};Pooling=False"))
        {
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "UPDATE voucher_inventory_lines SET batch_label = 'LOT-9' WHERE quantity_micro = 0";
            Assert.Equal(1, cmd.ExecuteNonQuery());
        }

        var vm = new MainWindowViewModel(new CompanyStorage(_dir));
        w = new MainWindow { DataContext = vm, Width = 1440, Height = 900 };
        try
        {
            w.Show();
            vm.ShowCompanySelect();
            vm.Menu.Single(m => m.Label == name).Activate();
            Pump(w);
            Assert.Equal("LOT-9", Assert.Single(vm.Company!.FindVoucher(noteId)!.InventoryLines).BatchLabel);
            vm.OpenReport(ReportKind.DayBook);
            Pump(w);
            for (var i = 0; i < 10 && vm.Reports!.SelectedRow?.DrillVoucherId != noteId; i++)
            {
                w.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
                Pump(w);
            }
            Assert.Equal(noteId, vm.Reports!.SelectedRow?.DrillVoucherId);
            w.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.Control);
            Pump(w);

            Assert.Null(vm.VoucherEntry);
            Assert.Contains("the value-only 'Widget' line carries a batch", vm.Notice);
        }
        finally { w.Close(); }
    }
}
