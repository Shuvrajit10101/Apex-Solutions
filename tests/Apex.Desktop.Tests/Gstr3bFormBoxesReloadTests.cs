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
/// <b>Wave 19 track pa — the GSTR-3B form's own boxes (census 6.9, 6.12, 6.21; T2-222, T2-225).</b> A 0% item beside a
/// taxed one is a nil-rated supply and is filed in 3.1(c); every zero-rated supply — an export or a supply to an SEZ, with
/// or without payment of IGST, goods or services — is filed in 3.1(b); and GSTR-9 Tables 4 + 5 foot to Table 17 and
/// GSTR-9C 5R reads 0. Every figure is read off EMITTED JSON bytes, or the realised GSTR-3B screen reached by keys, of a
/// book RELOADED through a fresh <see cref="CompanyStorage"/>.
///
/// <para><b>Grounding, read by content.</b> FORM GSTR-3B [See rule 61(5)], CBIC "CGST Rules 2017 Part B forms"
/// (cbic-gst.gov.in/pdf/01062021-CGST-Rules-2017-Part-B-Forms.pdf, pp. 146-148), Table 3.1: "(a) Outward taxable
/// supplies (other than zero rated, nil rated and exempted)", "(b) Outward taxable supplies (zero rated )", "(c) Other
/// outward supplies (Nil rated, exempted)". Vendor, help.tallysolutions.com/tally-prime/india-gst/gstr-3b-report-tally/
/// (last updated November 22, 2026): 3.1(b) lists "Exports LUT/Bond", "Sales to SEZ – LUT/Bond", "Sales to SEZ –
/// Taxable"; 3.1(c) lists "Sales Nil Rated".</para>
/// </summary>
public sealed class Gstr3bFormBoxesReloadTests : IDisposable
{
    private const string BookName = "Form Boxes Co";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ApexG3bBoxes_" + Guid.NewGuid().ToString("N"));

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
        var masters = new InventoryService(c);
        var nos = masters.CreateSimpleUnit("Nos", "Numbers", unitQuantityCode: "NOS");
        var goods = masters.CreateStockGroup("Goods");
        void Item(string name, StockItemGstDetails block)
        {
            var i = masters.CreateStockItem(name, goods.Id, nos.Id);
            i.Gst = block;
            masters.AddOpeningBalance(i.Id, c.MainLocation!.Id, 1000m, Money.FromRupees(20m));
        }
        Item("Pump", Block("841370", 1800));
        Item("Salt", Block("250100", 0));
        void Add(string name, string group, StockItemGstDetails? block = null, PartyGstDetails? party = null)
        {
            var l = new DomainLedger(Guid.NewGuid(), name, c.FindGroupByName(group)!.Id, Money.Zero, false)
            { SalesPurchaseGst = block, PartyGst = party };
            c.AddLedger(l);
        }
        PartyGstDetails Regular(string state, string pan, GstPartyType type = GstPartyType.NotApplicable) =>
            new() { RegistrationType = GstRegistrationType.Regular, Gstin = GstinFor(state, pan), StateCode = state, PartyType = type };
        Add("Sales", "Sales Accounts");
        Add("Consulting", "Sales Accounts", Block("998313", 1800, type: GstSupplyType.Services));
        Add("Training", "Sales Accounts", Block("999293", null, GstTaxability.Exempt, GstSupplyType.Services));
        Add("Surat Buyer", "Sundry Debtors", party: Regular("24", "AAACC1206D"));
        Add("Pune Buyer", "Sundry Debtors", party: Regular("27", "AAACR5055K"));
        Add("Bengaluru Sez Unit", "Sundry Debtors", party: Regular("29", "AABCS1429B", GstPartyType.Sez));
        Add("Hamburg Buyer", "Sundry Debtors",
            party: new PartyGstDetails { RegistrationType = GstRegistrationType.Unregistered, StateCode = "96" });
        storage.Save(c);
        return vm;
    }

    private Company SaveAndReload(Company c)
    {
        new CompanyStorage(_dir).Save(c);
        return Reload();
    }

    private Company Reload()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var fresh = new CompanyStorage(_dir);
        return fresh.Load(fresh.ListCompanies().Single(e => e.Name == BookName));
    }

    /// <summary>Posts a sale of item lines (through "Sales") and ledger legs, taxed at the rates <paramref name="taxedAs"/>
    /// names; a name not listed bears no tax.</summary>
    private static Voucher Sale(
        Company c, string party, (string Item, decimal Qty, decimal Rate)[] items, (string Ledger, decimal Value)[] services,
        (string Name, int Rate)[] taxedAs, int day = 9)
    {
        var buyer = c.FindLedgerByName(party)!;
        var values = items.Select(i => (Name: i.Item, Value: i.Qty * i.Rate)).Concat(services.Select(s => (Name: s.Ledger, s.Value))).ToList();
        var tax = new GstService(c).ComputeInvoiceTax(
            taxedAs.Select(t => new GstService.TaxableLine(new Money(values.Single(v => v.Name == t.Name).Value), t.Rate)).ToArray(),
            buyer.PartyGst!.StateCode != "27", GstTaxDirection.Output);
        var lines = new List<EntryLine> { new(buyer.Id, new Money(values.Sum(v => v.Value) + tax.TotalTax.Amount), DrCr.Debit) };
        if (items.Length > 0)
            lines.Add(new(c.FindLedgerByName("Sales")!.Id, new Money(items.Sum(i => i.Qty * i.Rate)), DrCr.Credit));
        lines.AddRange(services.Select(s => new EntryLine(c.FindLedgerByName(s.Ledger)!.Id, new Money(s.Value), DrCr.Credit)));
        lines.AddRange(tax.TaxLines);
        return new LedgerService(c).Post(new Voucher(Guid.NewGuid(), c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Sales).Id,
            c.FinancialYearStart.AddDays(day), lines, number: c.Vouchers.Count + 1, partyId: buyer.Id,
            inventoryLines: items.Length == 0 ? null : items.Select(i => new VoucherInventoryLine(
                c.StockItems.Single(s => s.Name == i.Item).Id, c.MainLocation!.Id, i.Qty, new Money(i.Rate),
                direction: StockDirection.Outward)).ToArray()));
    }

    private static (DateOnly From, DateOnly To) Year(Company c) =>
        (c.FinancialYearStart, c.FinancialYearStart.AddYears(1).AddDays(-1));

    private static string R(long paisa) => (paisa / 100m).ToString("0.00", CultureInfo.InvariantCulture);

    /// <summary>The emitted GSTR-3B for the year: every Table 3.1 key, absent ones as "-".</summary>
    private static string[] Table31(Company c)
    {
        var (from, to) = Year(c);
        using var j = JsonDocument.Parse(GstReturnJson.Gstr3b(c, from, to));
        string K(string key) => j.RootElement.TryGetProperty(key, out var p) ? R(p.GetInt64()) : "-";
        return
        [
            $"3.1(a) {K("tbl3_1a_txval_paisa")} i{K("tbl3_1a_iamt_paisa")} c{K("tbl3_1a_camt_paisa")} s{K("tbl3_1a_samt_paisa")}",
            $"3.1(b) {K("tbl3_1b_txval_paisa")} i{K("tbl3_1b_iamt_paisa")}",
            $"3.1(c) {K("tbl3_1c_nil_exempt_nongst_paisa")}",
        ];
    }

    private static long Gstr1Nil(Company c)
    {
        var (from, to) = Year(c);
        using var j = JsonDocument.Parse(GstReturnJson.Gstr1(c, from, to));
        return j.RootElement.GetProperty("nil_exempt_nongst_paisa").GetInt64();
    }

    /// <summary>GSTR-9 off the emitted bytes: Σ Table 17 value and tax against Table 4 + Table 5, then 5B and Table 5.</summary>
    private static (string Table17, string Tables4And5, string Table5) Annual(Company c)
    {
        var (from, to) = Year(c);
        using var j = JsonDocument.Parse(GstReturnJson.Gstr9(c, from, to));
        var e = j.RootElement;
        long Sum(params string[] names) => e.GetProperty("tbl17_hsn").EnumerateArray().Sum(h => names.Sum(n => h.GetProperty(n).GetInt64()));
        var b5 = e.TryGetProperty("tbl5b_sez_value_paisa", out var p) ? R(p.GetInt64()) : "-";
        return ($"{R(Sum("taxable_value_paisa"))} {R(Sum("igst_paisa", "cgst_paisa", "sgst_paisa"))}",
            $"{R(e.GetProperty("tbl4n_taxable_value_paisa").GetInt64() + e.GetProperty("tbl5_exempt_paisa").GetInt64())} "
            + R(e.GetProperty("tbl4_total_tax_paisa").GetInt64()),
            $"5 {R(e.GetProperty("tbl5_exempt_paisa").GetInt64())} 5B {b5}");
    }

    private static string Gstr9c5R(Company c)
    {
        var (from, to) = Year(c);
        using var j = JsonDocument.Parse(GstReturnJson.Gstr9c(c, from, to));
        return R(j.RootElement.GetProperty("tbl5r_unreconciled_turnover_paisa").GetInt64());
    }

    /// <summary>Opens the company and the GSTR-3B report by the real keys (Gateway &gt; GST Reports &gt; GSTR-3B) and returns
    /// the (a), (b) and (c) rows as "caption|taxable|igst".</summary>
    private string[] ScreenRows()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var vm = new MainWindowViewModel(new CompanyStorage(_dir));
        vm.ShowCompanySelect();
        var bound = vm.Menu.Count + 2;
        for (var i = 0; i < bound && vm.Company is null; i++)
        {
            if (vm.Menu[vm.SelectedIndex].Label == BookName) vm.Menu[vm.SelectedIndex].Activate();
            else vm.MoveDown();
        }
        Assert.NotNull(vm.Company);
        var w = new MainWindow { DataContext = vm, Width = 1440, Height = 900 };
        try
        {
            w.Show();
            vm.ShowGateway();
            KdKeys.Pump(w);
            KdKeys.ArrowToAndEnter(w, vm, "GST Reports");
            KdKeys.ArrowToAndEnter(w, vm, "GSTR-3B");
            Assert.Equal(ReportKind.Gstr3b, vm.Reports!.Kind);
            return vm.Reports.Rows
                .Where(r => r.Col1.StartsWith("(a) Outward", StringComparison.Ordinal)
                    || r.Col1.StartsWith("(b) Outward", StringComparison.Ordinal)
                    || r.Col1.StartsWith("(c) Other", StringComparison.Ordinal))
                .Select(r => $"{r.Col1[..3]}|{r.Col2}|{r.Col5}").ToArray();
        }
        finally { w.Close(); }
    }

    // ================================================================================ T2-222

    /// <summary>The book of T2-222 / IV-542 (1), keyed on the real window: 3 Pumps at 16,667.01 (18%) and 7 Salt at 2,857.15
    /// (0%) to a Surat buyer. Salt's 20,000.05 was in neither 3.1(a) nor 3.1(c), Table 17 exceeded Tables 4 + 5 by it and
    /// GSTR-9C 5R read 20,000.05. It is a nil-rated supply, so 3.1(c), GSTR-1's nil figure and GSTR-9 Table 5 now carry it.</summary>
    [AvaloniaFact]
    public void A_zero_rated_item_beside_a_taxed_one_is_filed_in_3_1c_and_the_annual_return_foots()
    {
        var vm = Seed();
        var w = new MainWindow { DataContext = vm, Width = 1440, Height = 900 };
        try
        {
            void Pump() { w.UpdateLayout(); Dispatcher.UIThread.RunJobs(); w.UpdateLayout(); }
            w.Show();
            vm.OpenVoucher(vm.Company!.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Sales && t.IsActive));
            Pump();
            var e = vm.VoucherEntry!;
            w.KeyPressQwerty(PhysicalKey.H, RawInputModifiers.Control);
            Pump();
            Assert.True(e.IsItemInvoice);
            e.SelectedParty = e.Parties.Single(p => p.Ledger?.Name == "Surat Buyer");
            e.SelectedStockLedger = e.StockLedgers.Single(l => l.Name == "Sales");
            foreach (var (item, qty, rate) in new[] { ("Pump", "3", "16667.01"), ("Salt", "7", "2857.15") })
            {
                var line = e.InventoryLines.FirstOrDefault(l => l.SelectedItem is null) ?? e.AddInventoryLine();
                line.SelectedItem = e.StockItems.Single(i => i.Name == item);
                line.SelectedGodown = e.Godowns.First();
                line.QuantityText = qty;
                line.RateText = rate;
            }
            Pump();
            w.KeyPressQwerty(PhysicalKey.A, RawInputModifiers.Control);
            Pump();
            Assert.True(vm.Company!.Vouchers.Count == 1, "not accepted: " + e.Message);
        }
        finally { w.Close(); }

        var c = Reload();
        Assert.Equal(["3.1(a) 50001.03 i9000.19 c0.00 s0.00", "3.1(b) - i-", "3.1(c) 20000.05"], Table31(c));
        Assert.Equal(2_000_005, Gstr1Nil(c));
        var (t17, t45, t5) = Annual(c);
        Assert.Equal("70001.08 9000.19", t17);
        Assert.Equal(t17, t45);
        Assert.Equal("5 20000.05 5B -", t5);
        Assert.Equal("0.00", Gstr9c5R(c));
        Assert.Equal(["(a)|50,001.03|9,000.19", "(b)||", "(c)|20,000.05|"], ScreenRows());
    }

    /// <summary>A master edited after posting: Salt was sold at 18% and set to 0% later, so the posted taxable value still holds
    /// it — it is NOT also put in 3.1(c) (the split that GSTR-1 Table 12 uses keeps it in the posted group).</summary>
    [Fact]
    public void An_item_set_to_zero_after_posting_is_not_counted_again_in_3_1c()
    {
        var c = Seed().Company!;
        c.StockItems.Single(i => i.Name == "Salt").Gst!.RateBasisPoints = 1800;
        Sale(c, "Surat Buyer", [("Pump", 1m, 1_000.01m), ("Salt", 1m, 500.05m)], [], [("Pump", 1800), ("Salt", 1800)]);
        c.StockItems.Single(i => i.Name == "Salt").Gst!.RateBasisPoints = 0;
        c = SaveAndReload(c);
        Assert.Equal(["3.1(a) 1500.06 i270.01 c0.00 s0.00", "3.1(b) - i-", "3.1(c) 0.00"], Table31(c));
        var (t17, t45, _) = Annual(c);
        Assert.Equal(t17, t45);
    }

    // ================================================================================ T2-225

    /// <summary>
    /// One registration, one month: S1 consulting 10,000.01 to an SEZ unit with IGST 1,800.00; S2 one Pump of 2,222.23 to
    /// it under LUT (no tax); S3 consulting 4,444.44 to it under LUT (no tax — the shape of T2-225); S4 consulting 3,333.33
    /// exported to Hamburg under LUT; and, domestic, a Pump of 1,000.01 at 18% to Pune and training of 300.03 (exempt).
    /// Measured on main before this change: 3.1(a) 11,000.02 with IGST 1,800.00, 3.1(c) 2,522.26, no 3.1(b); the two LUT
    /// services were in no box, so GSTR-9 Table 5 read 2,522.26, 5B 2,222.23 and GSTR-9C 5R 7,777.77.
    /// </summary>
    [AvaloniaFact]
    public void Every_zero_rated_supply_is_filed_in_3_1b_and_an_SEZ_service_under_LUT_reaches_5B()
    {
        var c = Seed().Company!;
        Sale(c, "Bengaluru Sez Unit", [], [("Consulting", 10_000.01m)], [("Consulting", 1800)]);
        Sale(c, "Bengaluru Sez Unit", [("Pump", 1m, 2_222.23m)], [], []);
        Sale(c, "Bengaluru Sez Unit", [], [("Consulting", 4_444.44m)], []);
        Sale(c, "Hamburg Buyer", [], [("Consulting", 3_333.33m)], []);
        Sale(c, "Pune Buyer", [("Pump", 1m, 1_000.01m)], [], [("Pump", 1800)]);
        Sale(c, "Pune Buyer", [], [("Training", 300.03m)], []);
        c = SaveAndReload(c);

        Assert.Equal(["3.1(a) 1000.01 i0.00 c90.00 s90.00", "3.1(b) 20000.01 i1800.00", "3.1(c) 300.03"], Table31(c));
        var (t17, t45, t5) = Annual(c);
        Assert.Equal("21300.05 1980.00", t17);
        Assert.Equal(t17, t45);
        Assert.Equal("5 10300.03 5B 6666.67", t5);
        Assert.Equal("0.00", Gstr9c5R(c));
        Assert.Equal(["(a)|1,000.01|", "(b)|20,000.01|1,800.00", "(c)|300.03|"], ScreenRows());
    }

    /// <summary>A supply to a party typed SEZ that was (wrongly) charged CGST / SGST is not a zero-rated supply on payment of
    /// IGST: it stays in 3.1(a), where GSTR-1 files it as B2B and the annual computation as B2B (IGST Act s.7(5)).</summary>
    [Fact]
    public void An_SEZ_sale_charged_CGST_and_SGST_stays_in_3_1a()
    {
        var c = Seed().Company!;
        var sez = c.FindLedgerByName("Bengaluru Sez Unit")!;
        sez.PartyGst = new PartyGstDetails
        {
            RegistrationType = GstRegistrationType.Regular, Gstin = GstinFor("27", "AABCS1429B"), StateCode = "27",
            PartyType = GstPartyType.Sez,
        };
        Sale(c, "Bengaluru Sez Unit", [], [("Consulting", 3_333.33m)], [("Consulting", 1800)]);
        c = SaveAndReload(c);
        Assert.Equal(["3.1(a) 3333.33 i0.00 c300.00 s300.00", "3.1(b) - i-", "3.1(c) 0.00"], Table31(c));
    }

    // ================================================================================ T2-230 (1)

    /// <summary>A purchase flagged as an import of goods (v75) files its IGST in 4(A)(1), not 4(A)(5): 5,555.55 from a
    /// Hamburg supplier with IGST 1,000.00, beside a local purchase of 1,111.11 (CGST / SGST 100.00 each). Before, 4(A)(5)
    /// read IGST 1,000.00 and 4(A)(1) did not exist. 4(C) is unchanged by the move.</summary>
    [Fact]
    public void A_purchase_flagged_as_an_import_of_goods_is_filed_in_4A1()
    {
        var c = Seed().Company!;
        var purchases = new DomainLedger(Guid.NewGuid(), "Machinery Purchases", c.FindGroupByName("Purchase Accounts")!.Id, Money.Zero, true)
        { SalesPurchaseGst = Block("847130", 1800) };
        c.AddLedger(purchases);
        DomainLedger Creditor(string name, PartyGstDetails gst)
        {
            var l = new DomainLedger(Guid.NewGuid(), name, c.FindGroupByName("Sundry Creditors")!.Id, Money.Zero, false) { PartyGst = gst };
            c.AddLedger(l);
            return l;
        }
        var hamburg = Creditor("Hamburg Supplier", new PartyGstDetails { RegistrationType = GstRegistrationType.Unregistered, StateCode = "96" });
        var nashik = Creditor("Nashik Vendor", new PartyGstDetails
        { RegistrationType = GstRegistrationType.Regular, Gstin = GstinFor("27", "AAECS1206D"), StateCode = "27" });
        var gst = new GstService(c);
        void Buy(DomainLedger party, decimal amount, bool inter, bool import)
        {
            var t = gst.ComputeInvoiceTax([new GstService.TaxableLine(new Money(amount), 1800)], inter, GstTaxDirection.Input);
            var lines = new List<EntryLine>
            {
                new(purchases.Id, new Money(amount), DrCr.Debit), new(party.Id, new Money(amount + t.TotalTax.Amount), DrCr.Credit),
            };
            lines.AddRange(t.TaxLines);
            var v = new Voucher(Guid.NewGuid(), c.VoucherTypes.First(x => x.BaseType == VoucherBaseType.Purchase).Id,
                c.FinancialYearStart.AddDays(12), lines, number: c.Vouchers.Count + 1, partyId: party.Id) { IsImportOfGoods = import };
            new LedgerService(c).Post(v);
        }
        Buy(hamburg, 5_555.55m, inter: true, import: true);
        Buy(nashik, 1_111.11m, inter: false, import: false);
        c = SaveAndReload(c);

        var (from, to) = Year(c);
        using var j = JsonDocument.Parse(GstReturnJson.Gstr3b(c, from, to));
        var e = j.RootElement;
        string K(string key) => e.TryGetProperty(key, out var p) ? R(p.GetInt64()) : "-";
        Assert.Equal("4A1 1000.00 | 4A5 i0.00 c100.00 s100.00 | 4C i1000.00 c100.00 s100.00",
            $"4A1 {K("tbl4a1_import_goods_iamt_paisa")} | 4A5 i{K("tbl4a5_iamt_paisa")} c{K("tbl4a5_camt_paisa")} s{K("tbl4a5_samt_paisa")}"
            + $" | 4C i{K("tbl4c_net_itc_iamt_paisa")} c{K("tbl4c_net_itc_camt_paisa")} s{K("tbl4c_net_itc_samt_paisa")}");
    }
}
