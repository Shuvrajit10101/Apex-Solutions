using System;
using System.Collections.Generic;
using System.Globalization;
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
/// <b>T2-238 (wave 20, track qb; census 6.5; IV-629..IV-632)</b>: the charges on a Sales item invoice. Vendor,
/// <c>help.tallysolutions.com/tcs-transactions-tally/</c> (last updated November 18, 2026, opened by content 2026-12-24): "Use
/// additional ledgers when you need to record items such as discounts or freight charges and calculate GST and TCS on them",
/// by a voucher class or by selecting the ledgers under the items. The mode, the class, each additional ledger with its
/// amount, and Ctrl+A are keyed on the realised window; the party and the item line are set on the view model, as
/// <see cref="VoucherClassLedgerGstTests"/> does. Every figure is read back off a book reloaded through a fresh store: the
/// posted legs, Form 27EQ, GSTR-1 Table 12, GSTR-3B 3.1(a) and the printed invoice.
/// </summary>
public sealed class ItemInvoiceAdditionalLedgerTests : IDisposable
{
    private const string BookName = "Additional Ledger Co";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ApexItemLedger_" + Guid.NewGuid().ToString("N"));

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

    private static StockItemGstDetails Block(
        string code, int? rate, GstTaxability taxability = GstTaxability.Taxable, GstSupplyType type = GstSupplyType.Goods) =>
        new() { HsnSac = code, Taxability = taxability, RateBasisPoints = rate, SupplyType = type };

    /// <summary>Scrap (18%, TCS 6CE at 1% with PAN, no threshold) and Pump (18%, no TCS); Freight (SAC 996511, 18%, TCS 6CE);
    /// Packing (SAC 998540, 5%, no TCS); Handling with no GST block under a group declaring SAC 996719 at 12%; Cartage with
    /// no GST block and no SAC anywhere; Paise Adjusted, the round-off ledger of class C; "Scrap Sales" enabled for TCS. The
    /// Surat (24) buyer is a collectee with a PAN; the Pune (27) buyer is not a collectee.</summary>
    private MainWindowViewModel Seed()
    {
        var storage = new CompanyStorage(_dir);
        var vm = new MainWindowViewModel(storage) { NewCompanyName = BookName };
        vm.CreateCompany();
        var c = vm.Company!;
        new GstService(c).EnableGst(new GstConfig
        {
            HomeStateCode = "27", Gstin = GstinFor("27", "AAPFU0939F"), RegistrationType = GstRegistrationType.Regular,
            ApplicableFrom = c.FinancialYearStart, Periodicity = GstReturnPeriodicity.Monthly,
        });
        new TdsTcsService(c).EnableTcs(new TcsConfig { Tan = "MUMA12345B" });
        var scrapNature = c.FindNatureOfGoodsByCode("6CE")!.Id;

        var masters = new InventoryService(c);
        var nos = masters.CreateSimpleUnit("Nos", "Numbers", unitQuantityCode: "NOS");
        var goods = masters.CreateStockGroup("Goods");
        foreach (var (name, hsn) in new[] { ("Scrap", "720449"), ("Pump", "841370") })
        {
            var item = masters.CreateStockItem(name, goods.Id, nos.Id);
            item.Gst = Block(hsn, 1800);
            if (name == "Scrap") item.TcsNatureOfGoodsId = scrapNature;
            masters.AddOpeningBalance(item.Id, c.MainLocation!.Id, 5000m, Money.FromRupees(20m));
        }

        var services = new Group(Guid.NewGuid(), "Service Charges", GroupNature.Income, c.FindGroupByName("Indirect Incomes")!.Id)
        { Gst = new MasterGstDetails { HsnSac = "996719", RateBasisPoints = 1200 } };
        c.AddGroup(services);
        DomainLedger Add(string name, string group, StockItemGstDetails? block = null, string? state = null, Guid? tcs = null)
        {
            var l = new DomainLedger(Guid.NewGuid(), name, c.FindGroupByName(group)!.Id, Money.Zero, false)
            { SalesPurchaseGst = block, TcsApplicable = tcs is not null, TcsNatureOfGoodsId = tcs };
            if (state is not null)
                l.PartyGst = new PartyGstDetails
                { RegistrationType = GstRegistrationType.Regular, Gstin = GstinFor(state, "AAACC1206D"), StateCode = state };
            c.AddLedger(l);
            return l;
        }
        Add("Sales", "Sales Accounts");
        var scrapSales = Add("Scrap Sales", "Sales Accounts", tcs: scrapNature);
        var freight = Add("Freight", "Indirect Incomes", Block("996511", 1800, type: GstSupplyType.Services), tcs: scrapNature);
        Add("Packing", "Indirect Incomes", Block("998540", 500, type: GstSupplyType.Services));
        var handling = Add("Handling", "Service Charges");
        var cartage = Add("Cartage", "Indirect Incomes");
        var paise = Add("Paise Adjusted", "Indirect Expenses");
        var surat = Add("Surat Buyer", "Sundry Debtors", state: "24");
        (surat.CollecteeType, surat.PartyPan) = (CollecteeType.Company, "AAACC1206D");
        Add("Pune Buyer", "Sundry Debtors", state: "27");

        var sales = c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Sales && t.IsActive);
        var types = new VoucherTypeService(c);
        void PerUnit(VoucherClass k, DomainLedger ledger, decimal rate) =>
            types.AddClassAdditionalEntry(sales.Id, k.Id, ledger.Id, VoucherClassCalculationType.BasedOnQuantity,
                new Money(rate), VoucherClassRoundingMethod.NotApplicable, Money.Zero, removeIfZero: false);
        PerUnit(types.AddClass(sales.Id, "A Freight", useClassForInterGodownTransfers: false), freight, 12.35m);
        PerUnit(types.AddClass(sales.Id, "B Handling", useClassForInterGodownTransfers: false), handling, 5.07m);
        var rounded = types.AddClass(sales.Id, "C Cartage Rounded", useClassForInterGodownTransfers: false);
        PerUnit(rounded, cartage, 5.05m);
        types.AddClassAdditionalEntry(sales.Id, rounded.Id, paise.Id, VoucherClassCalculationType.AsTotalAmountRounding,
            Money.Zero, VoucherClassRoundingMethod.Normal, new Money(1m), removeIfZero: true);
        var premap = types.AddClass(sales.Id, "D Scrap Sales", useClassForInterGodownTransfers: false);
        types.AddClassAllocation(sales.Id, premap.Id, scrapSales.Id, 10_000);
        storage.Save(c);
        return vm;
    }

    private Company Reload()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var fresh = new CompanyStorage(_dir);
        return fresh.Load(fresh.ListCompanies().Single(e => e.Name == BookName));
    }

    private static void Pump(Avalonia.Controls.Window w)
    {
        w.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        w.UpdateLayout();
    }

    private static void Key(Avalonia.Controls.Window w, PhysicalKey k, RawInputModifiers m = RawInputModifiers.None)
    {
        w.KeyPressQwerty(k, m);
        Pump(w);
    }

    /// <summary>Picks an item of a realised picker by Enter, arrow presses and Enter.</summary>
    private static void PickByKeys(Avalonia.Controls.Window w, ComboBox picker, int index)
    {
        Assert.InRange(index, 0, 60);
        picker.BringIntoView();
        Assert.True(picker.Focus(), "the picker took no focus");
        Pump(w);
        Key(w, PhysicalKey.Enter);
        var steps = index - picker.SelectedIndex;
        for (var i = 0; i < Math.Abs(steps); i++) Key(w, steps > 0 ? PhysicalKey.ArrowDown : PhysicalKey.ArrowUp);
        Key(w, PhysicalKey.Enter);
        Assert.Equal(index, picker.SelectedIndex);
    }

    private static void TypeInto(Avalonia.Controls.Window w, TextBox box, string text)
    {
        Assert.True(box.Focus());
        Pump(w);
        box.SelectAll();
        foreach (var ch in text) { w.KeyTextInput(ch.ToString()); Pump(w); }
    }

    /// <summary>Keys the last (blank) additional-ledger row: the ledger on its picker, Tab, the amount.</summary>
    private static void KeyLedger(Avalonia.Controls.Window w, VoucherEntryViewModel e, string ledger, string amount)
    {
        var row = e.ItemLedgers[^1];
        Assert.True(row.IsBlank);
        var picker = w.GetVisualDescendants().OfType<ComboBox>().Single(b => b.IsEffectivelyVisible && ReferenceEquals(b.DataContext, row));
        PickByKeys(w, picker, e.ItemLedgerChoices.ToList().FindIndex(l => l.Name == ledger));
        Key(w, PhysicalKey.Tab);
        var box = Assert.IsType<TextBox>(TopLevel.GetTopLevel(picker)!.FocusManager!.GetFocusedElement());
        Assert.Equal("ItemLedgerAmountBox", box.Name);
        TypeInto(w, box, amount);
        Assert.Equal((ledger, amount), (row.SelectedLedger?.Name, row.AmountText));
    }

    /// <summary>Opens a Sales entry, Ctrl+H to the item invoice, the party, the class by keys when named, one item line, then
    /// the additional ledgers by keys. Runs <paramref name="then"/> on the open screen.</summary>
    private static void OnInvoice(MainWindowViewModel vm, string party, string? className, string item, string qty, string rate,
        (string Ledger, string Amount)[] ledgers, Action<MainWindow, VoucherEntryViewModel> then)
    {
        var w = new MainWindow { DataContext = vm, Width = 1440, Height = 1200 };
        try
        {
            w.Show();
            vm.OpenVoucher(vm.Company!.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Sales && t.IsActive));
            Pump(w);
            var e = vm.VoucherEntry!;
            Key(w, PhysicalKey.H, RawInputModifiers.Control);
            Assert.True(e.IsItemInvoice);
            e.SelectedParty = e.Parties.Single(p => p.Ledger?.Name == party);
            e.SelectedStockLedger = e.StockLedgers.Single(l => l.Name == "Sales");
            Pump(w);
            if (className is not null)
                PickByKeys(w, w.GetVisualDescendants().OfType<ComboBox>().Single(b => b.IsEffectivelyVisible
                    && b.PlaceholderText == "Voucher class…"), e.VoucherClassOptions.ToList().FindIndex(o => o.Class?.Name == className));

            var line = e.InventoryLines.First(l => l.SelectedItem is null);
            line.SelectedItem = e.StockItems.Single(i => i.Name == item);
            line.SelectedGodown = e.Godowns.First();
            line.QuantityText = qty;
            line.RateText = rate;
            Pump(w);
            foreach (var (ledger, amount) in ledgers) KeyLedger(w, e, ledger, amount);
            then(w, e);
        }
        finally { w.Close(); }
    }

    /// <summary>The same, accepted with Ctrl+A. Returns the posted id; the screen's party total must be the posted one.</summary>
    private Guid KeyInvoice(MainWindowViewModel vm, string party, string? className, string item, string qty, string rate,
        params (string Ledger, string Amount)[] ledgers)
    {
        var id = Guid.Empty;
        OnInvoice(vm, party, className, item, qty, rate, ledgers, (w, e) =>
        {
            var shown = e.PartyTotalText.Replace(",", string.Empty, StringComparison.Ordinal);
            var before = vm.Company!.Vouchers.Count;
            Key(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.True(vm.Company.Vouchers.Count == before + 1, "not accepted: " + e.Message);
            var posted = vm.Company.Vouchers[^1];
            Assert.Equal(M(posted.Lines.Single(l => l.LedgerId == posted.PartyId).Amount.Amount), shown);
            id = posted.Id;
        });
        return id;
    }

    private static string R(long paisa) => (paisa / 100m).ToString("0.00", CultureInfo.InvariantCulture);
    private static string M(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);

    /// <summary>The posted legs, "ledger side amount", in posted order.</summary>
    private static string[] Legs(Company c, Guid id) =>
        c.FindVoucher(id)!.Lines.Select(l => $"{c.FindLedger(l.LedgerId)!.Name} {(l.Side == DrCr.Debit ? "Dr" : "Cr")} {M(l.Amount.Amount)}")
            .ToArray();

    private static (DateOnly From, DateOnly To) Year(Company c) =>
        (c.FinancialYearStart, c.FinancialYearStart.AddYears(1).AddDays(-1));

    private static string[] Table12(Company c)
    {
        var (from, to) = Year(c);
        using var j = JsonDocument.Parse(GstReturnJson.Gstr1(c, from, to));
        return j.RootElement.GetProperty("hsn").EnumerateArray().Select(h =>
            $"{h.GetProperty("hsn_sac").GetString()} {R(h.GetProperty("txval_paisa").GetInt64())} "
            + $"{R(h.GetProperty("iamt_paisa").GetInt64())} {R(h.GetProperty("camt_paisa").GetInt64())} "
            + R(h.GetProperty("samt_paisa").GetInt64())).OrderBy(x => x, StringComparer.Ordinal).ToArray();
    }

    private static string Gstr3b31a(Company c)
    {
        var (from, to) = Year(c);
        using var j = JsonDocument.Parse(GstReturnJson.Gstr3b(c, from, to));
        var e = j.RootElement;
        return $"{R(e.GetProperty("tbl3_1a_txval_paisa").GetInt64())} {R(e.GetProperty("tbl3_1a_iamt_paisa").GetInt64())} "
               + $"{R(e.GetProperty("tbl3_1a_camt_paisa").GetInt64())} {R(e.GetProperty("tbl3_1a_samt_paisa").GetInt64())}";
    }

    /// <summary>The printed invoice: its rows "description hsn value", then the Grand Total.</summary>
    private static string[] Printed(Company c, Guid id)
    {
        var v = c.FindVoucher(id)!;
        Assert.True(GstReportSupport.ClassifyPrintedDocument(c, v).RendersItemDetail);
        var data = VoucherPrintProjector.ProjectInvoice(c, v);
        return data.Items.Select(i => $"{i.Description} {i.HsnSac} {M(i.TaxableValue.Amount)}")
            .Append($"Grand {M(data.GrandTotal.Amount)}").ToArray();
    }

    private static string[] Charges(Company c, Guid id) =>
        VoucherPrintProjector.ProjectInvoice(c, c.FindVoucher(id)!).OtherCharges.Select(r => $"{r.Caption} {M(r.Amount.Amount)}").ToArray();

    private static string[] Form27Eq(Company c) => Enumerable.Range(1, 4)
        .SelectMany(q => Form27EQ.Build(c, c.FinancialYearStart.Year, q).Collectees)
        .Select(r => $"{r.CollecteeName} {r.CollectionCode} {M(r.AmountReceived.Amount)} {M(r.TcsAmount.Amount)}").ToArray();

    // ================================================================ (1) TCS on a class charge

    /// <summary>301 Scrap at 41.39 (12,458.39) under the freight class: freight 301 x 12.35 = 3,717.35, IGST 18% of 16,175.74 =
    /// 2,911.63, so the TCS base is 19,087.37 and the TCS 191. Before: the freight was out of the base, TCS 147.</summary>
    [AvaloniaFact]
    public void A_class_charge_enabled_for_tcs_is_in_the_collection_and_in_form_27eq()
    {
        var id = KeyInvoice(Seed(), "Surat Buyer", "A Freight", "Scrap", "301", "41.39");

        var c = Reload();
        Assert.Equal(
            ["Sales Cr 12458.39", "Surat Buyer Dr 19278.37", "Output IGST Cr 2911.63", "TCS Payable Cr 191.00", "Freight Cr 3717.35"],
            Legs(c, id));
        Assert.Equal(["Surat Buyer 6CE 19087.37 191.00"], Form27Eq(c));
        Assert.Equal(["Scrap 720449 12458.39", "Freight 996511 3717.35", "Grand 19278.37"], Printed(c, id));
        Assert.Equal(["TCS Payable 191.00"], Charges(c, id));
    }

    /// <summary>The charge alone carries the nature: 7 Pumps (no TCS) at 411.37 with class freight 86.45 collect on the freight
    /// and its own GST only, 86.45 + 15.56 = 102.01, TCS 1.</summary>
    [AvaloniaFact]
    public void A_class_charge_collects_on_itself_when_the_goods_carry_no_nature()
    {
        KeyInvoice(Seed(), "Surat Buyer", "A Freight", "Pump", "7", "411.37");
        Assert.Equal(["Surat Buyer 6CE 102.01 1.00"], Form27Eq(Reload()));
    }

    /// <summary>A class that pre-maps the value ledger takes the picker off the screen, so the nature comes from the class's
    /// ledger: 301 Pumps at 41.39 through "Scrap Sales" (TCS 6CE) collect 1% of 14,700.90 = 147. Before: the hidden picker's
    /// ledger was read, and nothing was collected.</summary>
    [AvaloniaFact]
    public void A_class_that_maps_the_sales_ledger_collects_by_that_ledgers_nature()
    {
        var id = KeyInvoice(Seed(), "Surat Buyer", "D Scrap Sales", "Pump", "301", "41.39");
        var c = Reload();
        Assert.Equal(["Surat Buyer 6CE 14700.90 147.00"], Form27Eq(c));
        Assert.Contains("Scrap Sales Cr 12458.39", Legs(c, id));
    }

    /// <summary>A class that splits the value 60 / 40 across two sales ledgers: 301 Pumps at 41.39 is 7,475.03 on "Scrap Sales"
    /// (TCS 6CE) and 4,983.36 on the second. When only the first is enabled the base is its share with its IGST, 7,475.03 +
    /// 1,345.51 = 8,820.54, TCS 88; when both are, the whole invoice, 14,700.90, TCS 147. With no single ledger to ask, the
    /// split collected nothing.</summary>
    [AvaloniaTheory]
    [InlineData(false, "Surat Buyer 6CE 8820.54 88.00")]
    [InlineData(true, "Surat Buyer 6CE 14700.90 147.00")]
    public void A_class_that_splits_the_value_collects_on_the_share_of_each_ledger_enabled_for_tcs(bool both, string filed)
    {
        var vm = Seed();
        var c = vm.Company!;
        var first = c.FindLedgerByName("Scrap Sales")!;
        var second = new DomainLedger(Guid.NewGuid(), "Other Sales", first.GroupId, Money.Zero, false)
        { TcsApplicable = both, TcsNatureOfGoodsId = both ? first.TcsNatureOfGoodsId : null };
        c.AddLedger(second);
        var types = new VoucherTypeService(c);
        var sales = c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Sales && t.IsActive);
        var split = types.AddClass(sales.Id, "E Split", useClassForInterGodownTransfers: false);
        types.AddClassAllocation(sales.Id, split.Id, first.Id, 6_000);
        types.AddClassAllocation(sales.Id, split.Id, second.Id, 4_000);

        var id = KeyInvoice(vm, "Surat Buyer", "E Split", "Pump", "301", "41.39");
        var book = Reload();
        Assert.Equal([filed], Form27Eq(book));
        Assert.Contains("Scrap Sales Cr 7475.03", Legs(book, id));
        Assert.Contains("Other Sales Cr 4983.36", Legs(book, id));
    }

    /// <summary>Several item lines under a split class: the base is the leg that posted, not each line's share rounded on its
    /// own. 13 Pumps at 411.37 and 9 at 41.39 are 5,720.32, of which 60 % posts as 3,432.19; with IGST 617.79 the base is
    /// 4,049.98, TCS 40. Two shares rounded apart (3,208.69 + 223.51) are a paisa over, 4,050.00, TCS 41. A third line of Scrap
    /// (7 at 13.13 = 91.91, its own nature) is in whole: 3,487.34 posts, and the base is 3,432.19 + 91.91 + IGST 634.34.</summary>
    [AvaloniaTheory]
    [InlineData(false, "3432.19", "Surat Buyer 6CE 4049.98 40.00")]
    [InlineData(true, "3487.34", "Surat Buyer 6CE 4158.44 42.00")]
    public void A_split_over_several_lines_collects_on_the_leg_that_posts(bool scrapToo, string leg, string filed)
    {
        var vm = Seed();
        var c = vm.Company!;
        var types = new VoucherTypeService(c);
        var sales = c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Sales && t.IsActive);
        var split = types.AddClass(sales.Id, "E Split", useClassForInterGodownTransfers: false);
        types.AddClassAllocation(sales.Id, split.Id, c.FindLedgerByName("Scrap Sales")!.Id, 6_000);
        types.AddClassAllocation(sales.Id, split.Id, c.FindLedgerByName("Sales")!.Id, 4_000);

        var id = Guid.Empty;
        OnInvoice(vm, "Surat Buyer", "E Split", "Pump", "13", "411.37", [], (w, e) =>
        {
            foreach (var (item, qty, rate) in new[] { ("Pump", "9", "41.39"), ("Scrap", "7", "13.13") }.Take(scrapToo ? 2 : 1))
            {
                var line = e.AddInventoryLine();
                line.SelectedItem = e.StockItems.Single(i => i.Name == item);
                line.SelectedGodown = e.Godowns.First();
                (line.QuantityText, line.RateText) = (qty, rate);
            }
            Key(w, PhysicalKey.A, RawInputModifiers.Control);
            id = Assert.Single(vm.Company!.Vouchers).Id;
        });
        var book = Reload();
        Assert.Contains("Scrap Sales Cr " + leg, Legs(book, id));
        Assert.Equal([filed], Form27Eq(book));
    }

    /// <summary>A charge whose TCS rounds to nil still posts, with no TCS leg: 2 Pumps at 411.37 with class freight 24.70 (or a
    /// keyed 24.70) have a base of 24.70 + 4.45 = 29.15, 1% of which is nil to the rupee. The nil assessment stays on the
    /// customer's leg, as a below-threshold one does. A nil TCS leg would refuse the whole invoice.</summary>
    [AvaloniaTheory]
    [InlineData("A Freight")]
    [InlineData(null)]
    public void A_charge_whose_tcs_rounds_to_nil_does_not_stop_the_invoice(string? className)
    {
        var id = KeyInvoice(Seed(), "Surat Buyer", className, "Pump", "2", "411.37", className is null ? [("Freight", "24.70")] : []);
        var c = Reload();
        Assert.Equal(["Sales Cr 822.74", "Surat Buyer Dr 999.98", "Output IGST Cr 152.54", "Freight Cr 24.70"], Legs(c, id));
        var nil = Assert.Single(c.FindVoucher(id)!.Lines, l => l.HasTcs);
        Assert.Equal(("Surat Buyer", "29.15", "0.00"), (c.FindLedger(nil.LedgerId)!.Name, M(nil.Tcs!.AssessableValue.Amount), M(nil.Tcs.TcsAmount.Amount)));
        Assert.Empty(Form27Eq(c));
    }

    /// <summary>A token line under a three-way split can take a paisa off the last ledger's share: 1,000.01 splits 333.30 /
    /// 333.30 / 333.41 and 1,000.02 splits 333.31 / 333.31 / 333.40. A last ledger of another nature then has nothing to
    /// collect on; it must not stop the entry. The Scrap collects as usual: 1,000.01 + 180.00, TCS 12.</summary>
    [AvaloniaFact]
    public void A_one_paisa_line_under_a_three_way_split_does_not_stop_the_invoice()
    {
        var vm = Seed();
        var c = vm.Company!;
        var sales = c.FindLedgerByName("Sales")!;
        var other = c.NaturesOfGoods.First(n => n.CollectionCode != "6CE" && n.IsSelectableOn(c.FinancialYearStart)).Id;
        var second = new DomainLedger(Guid.NewGuid(), "Second Sales", sales.GroupId, Money.Zero, false);
        var third = new DomainLedger(Guid.NewGuid(), "Third Sales", sales.GroupId, Money.Zero, false)
        { TcsApplicable = true, TcsNatureOfGoodsId = other };
        c.AddLedger(second);
        c.AddLedger(third);
        var types = new VoucherTypeService(c);
        var type = c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Sales && t.IsActive);
        var split = types.AddClass(type.Id, "F Three", useClassForInterGodownTransfers: false);
        types.AddClassAllocation(type.Id, split.Id, sales.Id, 3_333);
        types.AddClassAllocation(type.Id, split.Id, second.Id, 3_333);
        types.AddClassAllocation(type.Id, split.Id, third.Id, 3_334);

        OnInvoice(vm, "Surat Buyer", "F Three", "Scrap", "1", "1000.01", [], (w, e) =>
        {
            var line = e.AddInventoryLine();
            line.SelectedItem = e.StockItems.Single(i => i.Name == "Pump");
            line.SelectedGodown = e.Godowns.First();
            (line.QuantityText, line.RateText) = ("1", "0.01");
            Key(w, PhysicalKey.A, RawInputModifiers.Control);
        });
        var book = Reload();
        Assert.Contains("Third Sales Cr 333.40", Legs(book, Assert.Single(book.Vouchers).Id));
        Assert.Equal(["Surat Buyer 6CE 1180.01 12.00"], Form27Eq(book));
    }

    // ================================================================ (3) a class ledger with no GST block

    /// <summary>Handling has no GST block; its group declares SAC 996719 at 12%. 3 x 5.07 = 15.21 bears IGST 1.83 (12%), files in
    /// Table 12 and prints, and it is the tax the accounting invoice charges on the same ledger and amount. Before: 0.</summary>
    [AvaloniaFact]
    public void A_no_block_class_ledger_takes_its_groups_rate_as_the_accounting_invoice_does()
    {
        var vm = Seed();
        var id = KeyInvoice(vm, "Surat Buyer", "B Handling", "Pump", "3", "411.37");

        var w = new MainWindow { DataContext = vm, Width = 1440, Height = 900 };
        w.Show();
        vm.OpenVoucher(vm.Company!.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Sales && t.IsActive));
        Pump(w);
        Key(w, PhysicalKey.H, RawInputModifiers.Control);
        Key(w, PhysicalKey.H, RawInputModifiers.Control);
        var e = vm.VoucherEntry!;
        Assert.True(e.IsAccountingInvoice);
        e.SelectedParty = e.Parties.Single(p => p.Ledger?.Name == "Surat Buyer");
        e.AccountingInvoiceLines[0].SelectedLedger = e.AccountingInvoiceLedgers.Single(l => l.Name == "Handling");
        e.AccountingInvoiceLines[0].AmountText = "15.21";
        Key(w, PhysicalKey.A, RawInputModifiers.Control);
        w.Close();
        var service = vm.Company!.Vouchers[^1].Id;
        Assert.NotEqual(id, service);

        var c = Reload();
        Assert.Equal(["Sales Cr 1234.11", "Surat Buyer Dr 1473.29", "Output IGST Cr 222.14", "Output IGST Cr 1.83", "Handling Cr 15.21"],
            Legs(c, id));
        Assert.Contains("Output IGST Cr 1.83", Legs(c, service));
        Assert.Contains("996719 30.42 3.66 0.00 0.00", Table12(c));
        Assert.Equal(["Pump 841370 1234.11", "Handling 996719 15.21", "Grand 1473.29"], Printed(c, id));
    }

    // ================================================================ (4) the round-off and an untaxed charge, printed

    /// <summary>3 Pumps at 411.37, untaxed Cartage 15.15, IGST 222.14: 1,471.40 rounds down to 1,471.00 on "Paise Adjusted". The
    /// invoice prints: the cartage under its own name, the round-off -0.40, Grand Total the party leg. Before: refused by the
    /// footing check and printed as a plain voucher.</summary>
    [AvaloniaFact]
    public void A_class_round_off_on_any_ledger_and_an_untaxed_charge_print_on_the_invoice()
    {
        var id = KeyInvoice(Seed(), "Pune Buyer", "C Cartage Rounded", "Pump", "3", "411.37");

        var c = Reload();
        Assert.Contains("Paise Adjusted Dr 0.40", Legs(c, id));
        Assert.Equal(["Pump 841370 1234.11", "Grand 1471.00"], Printed(c, id));
        Assert.Equal(["Cartage 15.15"], Charges(c, id));
        Assert.Equal(-0.40m, VoucherPrintProjector.ProjectInvoice(c, c.FindVoucher(id)!).RoundOff.Amount);
        Assert.Equal(["841370 1234.11 0.00 111.07 111.07"], Table12(c));
    }

    /// <summary>The round-off ledger sits under a group that declares a service SAC, and the invoice rounds up: 4 Pumps
    /// 1,645.48, Cartage 20.20, CGST 148.10, SGST 148.09, 1,961.87 to 1,962.00. The 0.13 is the round-off, never a service
    /// row as well, or the Grand Total misses the party leg.</summary>
    [AvaloniaFact]
    public void A_round_off_ledger_under_a_service_sac_is_not_printed_as_a_service_row_too()
    {
        var vm = Seed();
        vm.Company!.FindGroupByName("Indirect Expenses")!.Gst = new MasterGstDetails { HsnSac = "998599", RateBasisPoints = 1800 };
        var id = KeyInvoice(vm, "Pune Buyer", "C Cartage Rounded", "Pump", "4", "411.37");

        var c = Reload();
        Assert.Contains("Paise Adjusted Cr 0.13", Legs(c, id));
        Assert.Equal(["Pump 841370 1645.48", "Grand 1962.00"], Printed(c, id));
        Assert.Equal(["Cartage 20.20"], Charges(c, id));
        Assert.Equal(0.13m, VoucherPrintProjector.ProjectInvoice(c, c.FindVoucher(id)!).RoundOff.Amount);
    }

    // ================================================================ (2) additional ledgers keyed under the items

    /// <summary>301 Scrap at 41.39 with Freight 1,000.01 (18%, TCS), Packing 77.77 (5%, no TCS) and Cartage 55.55 (untaxed) keyed
    /// under the item. IGST 18% of 13,458.40 = 2,422.51 and 5% of 77.77 = 3.89; TCS base 13,458.40 + 2,422.51 = 15,880.91, TCS
    /// 159; the party owes 16,177.12. Every return and the printed invoice carry the charges.</summary>
    [AvaloniaFact]
    public void Ledgers_keyed_under_the_items_bear_their_own_gst_and_tcs_and_are_filed_and_printed()
    {
        var id = KeyInvoice(Seed(), "Surat Buyer", null, "Scrap", "301", "41.39",
            ("Freight", "1000.01"), ("Packing", "77.77"), ("Cartage", "55.55"));

        var c = Reload();
        Assert.Equal(
            [
                "Sales Cr 12458.39", "Surat Buyer Dr 16177.12", "Output IGST Cr 2422.51", "Output IGST Cr 3.89",
                "TCS Payable Cr 159.00", "Freight Cr 1000.01", "Packing Cr 77.77", "Cartage Cr 55.55",
            ],
            Legs(c, id));
        Assert.Equal(["Surat Buyer 6CE 15880.91 159.00"], Form27Eq(c));
        Assert.Equal(["720449 12458.39 2242.51 0.00 0.00", "996511 1000.01 180.00 0.00 0.00", "998540 77.77 3.89 0.00 0.00"], Table12(c));
        Assert.Equal("13536.17 2426.40 0.00 0.00", Gstr3b31a(c));
        Assert.Equal(["Scrap 720449 12458.39", "Freight 996511 1000.01", "Packing 998540 77.77", "Grand 16177.12"], Printed(c, id));
        Assert.Equal(["TCS Payable 159.00", "Cartage 55.55"], Charges(c, id));
    }

    /// <summary>A keyed ledger beside a rounding class: the round-off is still last, on the invoice with the ledger and its tax.
    /// 1,234.11 + Cartage 15.15 (class) + Packing 77.77 + IGST-free CGST/SGST 222.14 + 3.89 = 1,553.06, rounded to 1,553.00.</summary>
    [AvaloniaFact]
    public void A_keyed_ledger_is_in_the_total_a_class_rounds()
    {
        var id = KeyInvoice(Seed(), "Pune Buyer", "C Cartage Rounded", "Pump", "3", "411.37", ("Packing", "77.77"));
        var legs = Legs(Reload(), id);
        Assert.Contains("Pune Buyer Dr 1553.00", legs);
        Assert.Contains("Paise Adjusted Dr 0.06", legs);
    }

    /// <summary>A negative amount and a row with no amount are refused by name and post nothing; the picker offers no Sales, tax
    /// or round-off ledger; and a Purchase offers no such rows.</summary>
    [AvaloniaFact]
    public void A_row_that_is_no_charge_is_refused_by_name()
    {
        var vm = Seed();
        OnInvoice(vm, "Surat Buyer", null, "Pump", "3", "411.37", [("Freight", "-10")], (w, e) =>
        {
            Key(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.Contains("'Freight' has a negative amount", e.Message);
            e.ItemLedgers[0].AmountText = string.Empty;
            Key(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.Contains("Every additional-ledger line needs a ledger", e.Message);
            Assert.Empty(vm.Company!.Vouchers);
            var offered = e.ItemLedgerChoices.Select(l => l.Name).ToList();
            Assert.Contains("Cartage", offered);
            foreach (var kept in new[] { "Sales", "Output IGST", "TCS Payable", "Round Off", "Paise Adjusted", "Surat Buyer" })
                Assert.DoesNotContain(kept, offered);
        });
    }

    /// <summary>A keyed row alone is unsaved work, and a ledger created with Alt+C from a row's picker comes back picked on
    /// that row with the row above it untouched.</summary>
    [AvaloniaFact]
    public void A_ledger_created_from_a_row_is_picked_on_it_and_a_keyed_row_is_unsaved_work()
    {
        var vm = Seed();
        var w = new MainWindow { DataContext = vm, Width = 1440, Height = 1200 };
        try
        {
            w.Show();
            vm.OpenVoucher(vm.Company!.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Sales && t.IsActive));
            Pump(w);
            Key(w, PhysicalKey.H, RawInputModifiers.Control);
            var e = vm.VoucherEntry!;
            Assert.False(e.HasUnsavedWork);
            KeyLedger(w, e, "Packing", "77.77");
            Assert.True(e.HasUnsavedWork);

            var picker = w.GetVisualDescendants().OfType<ComboBox>()
                .Single(b => b.IsEffectivelyVisible && ReferenceEquals(b.DataContext, e.ItemLedgers[1]));
            Assert.True(picker.Focus());
            Pump(w);
            Key(w, PhysicalKey.C, RawInputModifiers.Alt);
            vm.LedgerMaster!.Name = "Transit Insurance";
            vm.LedgerMaster.SelectedGroup = vm.LedgerMaster.Groups.Single(g => g.Name == "Indirect Incomes");
            Key(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.Same(e, vm.VoucherEntry);
            Assert.Equal(["Packing 77.77", "Transit Insurance ", " "],
                e.ItemLedgers.Select(r => $"{r.SelectedLedger?.Name} {r.AmountText}"));
            Assert.Contains(e.ItemLedgerChoices, l => l.Name == "Transit Insurance");
        }
        finally { w.Close(); }
    }

    /// <summary>Re-opened from the Day Book, an unchanged accept leaves the book byte-identical; the freight re-keyed to 1,100.01
    /// restates its tax, the TCS, the party leg and Form 27EQ.</summary>
    [AvaloniaFact]
    public void An_invoice_with_keyed_ledgers_is_altered_from_the_same_rows()
    {
        var vm = Seed();
        OnInvoice(vm, "Surat Buyer", null, "Scrap", "301", "41.39", [("Packing", "77.77"), ("Handling", "15.21")], (screen, entry) =>
        {
            entry.ItemLedgers[0].LineNarration = "Two crates";
            Key(screen, PhysicalKey.A, RawInputModifiers.Control);
            Assert.True(vm.Company!.Vouchers.Count == 1, "not accepted: " + entry.Message);
        });
        var id = vm.Company!.Vouchers[0].Id;
        var before = CanonicalXml.Export(Reload());

        var w = new MainWindow { DataContext = vm, Width = 1440, Height = 1200 };
        try
        {
            w.Show();
            void Open()
            {
                vm.OpenReport(ReportKind.DayBook);
                Pump(w);
                for (var i = 0; i < 10 && vm.Reports!.SelectedRow?.DrillVoucherId != id; i++) Key(w, PhysicalKey.ArrowDown);
                Key(w, PhysicalKey.Enter, RawInputModifiers.Control);
                Assert.True(vm.VoucherEntry is not null, vm.Notice);
                Assert.Equal(["Packing 77.77", "Handling 15.21", " "],
                    vm.VoucherEntry!.ItemLedgers.Select(r => $"{r.SelectedLedger?.Name} {r.AmountText}"));
            }
            Open();
            Key(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.Equal(before, CanonicalXml.Export(Reload()));

            Open();
            var e = vm.VoucherEntry!;
            var box = w.GetVisualDescendants().OfType<TextBox>().Single(b => b.Name == "ItemLedgerAmountBox"
                && ReferenceEquals(b.DataContext, e.ItemLedgers[0]));
            TypeInto(w, box, "177.77");
            Key(w, PhysicalKey.A, RawInputModifiers.Control);
        }
        finally { w.Close(); }

        var c = Reload();
        Assert.Contains("Packing Cr 177.77", Legs(c, id));
        Assert.Contains("998540 177.77 8.89 0.00 0.00", Table12(c));
        Assert.Equal("Two crates", c.FindVoucher(id)!.Lines.Single(l => l.LedgerId == c.FindLedgerByName("Packing")!.Id).Narration);
    }

    /// <summary>A class's own charge is still refused in alteration, naming the class: it follows the quantity, and a row here
    /// would not. (The keyed Handling row above opens, though class B names the same ledger: its amount is not the class's.)</summary>
    [AvaloniaFact]
    public void A_class_charge_is_not_reopened_as_a_keyed_row()
    {
        var vm = Seed();
        var id = KeyInvoice(vm, "Surat Buyer", "B Handling", "Pump", "3", "411.37");
        var w = new MainWindow { DataContext = vm, Width = 1440, Height = 900 };
        try
        {
            w.Show();
            vm.OpenReport(ReportKind.DayBook);
            Pump(w);
            for (var i = 0; i < 10 && vm.Reports!.SelectedRow?.DrillVoucherId != id; i++) Key(w, PhysicalKey.ArrowDown);
            Key(w, PhysicalKey.Enter, RawInputModifiers.Control);
            Assert.Null(vm.VoucherEntry);
            Assert.Contains("the shape a voucher class's additional entry posts", vm.Notice);
        }
        finally { w.Close(); }
    }

    /// <summary>Handling's group declares a service SAC but no rate: the ledger is refused by name, as the accounting invoice
    /// refuses it, and nothing posts.</summary>
    [AvaloniaFact]
    public void A_ledger_with_a_sac_and_no_rate_at_any_level_is_refused_by_name()
    {
        var vm = Seed();
        vm.Company!.FindGroupByName("Service Charges")!.Gst!.RateBasisPoints = null;
        OnInvoice(vm, "Surat Buyer", null, "Pump", "3", "411.37", [("Handling", "15.21")], (w, e) =>
        {
            Key(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.Contains("Ledger 'Handling'", e.Message);
            Assert.Contains("no GST rate is set", e.Message);
            Assert.Empty(vm.Company.Vouchers);
        });
    }
}
