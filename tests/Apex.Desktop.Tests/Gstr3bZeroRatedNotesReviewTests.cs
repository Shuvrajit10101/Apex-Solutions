using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using Avalonia.Headless.XUnit;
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
/// <b>Wave 19 track pa — REVIEWER'S PINS (census 6.9, 6.12, 6.21; T2-222, T2-225).</b> Three branches of the builder's fix
/// that no test reddened when reverted (reviewer mutations RM1, RM2, RM3, RM4 — every one survived the Desktop GST suite):
/// a section 34 note linked to a zero-rated supply, taxed and untaxed, and a service ledger taxable at 0% beside a taxed item.
/// Every figure is read off the EMITTED GSTR-3B / GSTR-1 / GSTR-9 / GSTR-9C JSON of a book RELOADED through a fresh
/// <see cref="CompanyStorage"/>.
///
/// <para><b>Grounding.</b> FORM GSTR-3B, CBIC "CGST Rules 2017 Part B forms" (pp. 146-148): Table 3.1 "(b) Outward taxable
/// supplies (zero rated )", "(c) Other outward supplies (Nil rated, exempted)"; Instruction 1 nets credit notes into the
/// value of the same supplies. The builder's vendor reading (help.tallysolutions.com/tally-prime/india-gst/gstr-3b-report-tally/)
/// lists "Exports Taxable", "Sales to SEZ – LUT/Bond" under 3.1(b).</para>
/// </summary>
public sealed class Gstr3bZeroRatedNotesReviewTests : IDisposable
{
    private const string Book = "Zero Rated Notes Co";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ApexG3bZrNotes_" + Guid.NewGuid().ToString("N"));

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

    private Company Seed()
    {
        var storage = new CompanyStorage(_dir);
        var vm = new MainWindowViewModel(storage) { NewCompanyName = Book };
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
        Item("Milk", Block("040110", null, GstTaxability.Exempt));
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
        Add("Installation", "Indirect Incomes", Block("995461", 1800, type: GstSupplyType.Services));
        Add("Export Freight", "Indirect Incomes", Block("996511", 0, type: GstSupplyType.Services));
        Add("Tuition", "Sales Accounts", Block("999293", null, GstTaxability.Exempt, GstSupplyType.Services));
        Add("Pune Buyer", "Sundry Debtors", party: Regular("27", "AAACR5055K"));
        Add("Chennai Sez Unit", "Sundry Debtors", party: Regular("33", "AABCS1429B", GstPartyType.Sez));
        Add("Dubai Buyer", "Sundry Debtors",
            party: new PartyGstDetails { RegistrationType = GstRegistrationType.Unregistered, StateCode = "96" });
        storage.Save(c);
        return c;
    }

    private Company SaveAndReload(Company c)
    {
        new CompanyStorage(_dir).Save(c);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var fresh = new CompanyStorage(_dir);
        return fresh.Load(fresh.ListCompanies().Single(e => e.Name == Book));
    }

    private static Voucher Post(
        Company c, VoucherBaseType type, string party, (string Item, decimal Qty, decimal Rate)[] items,
        (string Ledger, decimal Value)[] services, (string Name, int Rate)[] taxedAs, int day)
    {
        var buyer = c.FindLedgerByName(party)!;
        var values = items.Select(i => (Name: i.Item, Value: i.Qty * i.Rate)).Concat(services.Select(s => (Name: s.Ledger, s.Value))).ToList();
        var reverse = type == VoucherBaseType.CreditNote;
        var tax = new GstService(c).ComputeInvoiceTax(
            taxedAs.Select(t => new GstService.TaxableLine(new Money(values.Where(v => v.Name == t.Name).Sum(v => v.Value)), t.Rate)).ToArray(),
            buyer.PartyGst!.StateCode != "27", GstTaxDirection.Output, reverseSides: reverse);
        var (plus, minus) = reverse ? (DrCr.Debit, DrCr.Credit) : (DrCr.Credit, DrCr.Debit);
        var lines = new List<EntryLine> { new(buyer.Id, new Money(values.Sum(v => v.Value) + tax.TotalTax.Amount), minus) };
        if (items.Length > 0)
            lines.Add(new(c.FindLedgerByName("Sales")!.Id, new Money(items.Sum(i => i.Qty * i.Rate)), plus));
        lines.AddRange(services.Select(s => new EntryLine(c.FindLedgerByName(s.Ledger)!.Id, new Money(s.Value), plus)));
        lines.AddRange(tax.TaxLines);
        return new LedgerService(c).Post(new Voucher(Guid.NewGuid(), c.VoucherTypes.First(t => t.BaseType == type).Id,
            c.FinancialYearStart.AddDays(day), lines, number: c.Vouchers.Count + 1, partyId: buyer.Id,
            inventoryLines: items.Length == 0 ? null : items.Select(i => new VoucherInventoryLine(
                c.StockItems.Single(s => s.Name == i.Item).Id, c.MainLocation!.Id, i.Qty, new Money(i.Rate),
                direction: reverse ? StockDirection.Inward : StockDirection.Outward)).ToArray()));
    }

    private static (DateOnly From, DateOnly To) Year(Company c) =>
        (c.FinancialYearStart, c.FinancialYearStart.AddYears(1).AddDays(-1));

    private static string R(long paisa) => (paisa / 100m).ToString("0.00", CultureInfo.InvariantCulture);

    /// <summary>Posts a section 34 note linked to <paramref name="original"/> for one service ledger at one rate.</summary>
    private static void LinkedNote(Company c, Voucher original, string party, string ledger, decimal value, int rate, int day)
    {
        var buyer = c.FindLedgerByName(party)!;
        var id = Guid.NewGuid();
        var date = c.FinancialYearStart.AddDays(day);
        var posting = new CreditDebitNoteService(c).BuildCreditDebitNote(
            CdnType.Credit, [new GstService.TaxableLine(new Money(value), rate)], buyer.PartyGst!.StateCode != "27", id,
            original.Id, null, original.Date, date, reasonCode: "01 sales return");
        var lines = new List<EntryLine>
        {
            new(c.FindLedgerByName(ledger)!.Id, new Money(value), DrCr.Debit),
            new(buyer.Id, new Money(value + posting.TotalTax.Amount), DrCr.Credit),
        };
        lines.AddRange(posting.TaxLines);
        new LedgerService(c).Post(new Voucher(id, c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.CreditNote).Id,
            date, lines, number: c.Vouchers.Count + 1, partyId: buyer.Id));
    }

    /// <summary>The year's emitted Table 3.1 (absent keys "-"), GSTR-1's nil figure, GSTR-9 Table 17 against Tables 4 + 5,
    /// and GSTR-9C 5R.</summary>
    private static string[] Filed(Company c)
    {
        var (from, to) = Year(c);
        using var b = JsonDocument.Parse(GstReturnJson.Gstr3b(c, from, to));
        string K(string key) => b.RootElement.TryGetProperty(key, out var p) ? R(p.GetInt64()) : "-";
        using var g1 = JsonDocument.Parse(GstReturnJson.Gstr1(c, from, to));
        using var g9 = JsonDocument.Parse(GstReturnJson.Gstr9(c, from, to));
        var e = g9.RootElement;
        long Sum(params string[] names) => e.GetProperty("tbl17_hsn").EnumerateArray().Sum(h => names.Sum(n => h.GetProperty(n).GetInt64()));
        using var c9 = JsonDocument.Parse(GstReturnJson.Gstr9c(c, from, to));
        return
        [
            $"3.1(a) {K("tbl3_1a_txval_paisa")} i{K("tbl3_1a_iamt_paisa")} c{K("tbl3_1a_camt_paisa")} s{K("tbl3_1a_samt_paisa")}",
            $"3.1(b) {K("tbl3_1b_txval_paisa")} i{K("tbl3_1b_iamt_paisa")}",
            $"3.1(c) {K("tbl3_1c_nil_exempt_nongst_paisa")}",
            $"GSTR-1 nil {R(g1.RootElement.GetProperty("nil_exempt_nongst_paisa").GetInt64())}",
            $"T17 {R(Sum("taxable_value_paisa"))} / {R(Sum("igst_paisa", "cgst_paisa", "sgst_paisa"))}"
            + $" T4+T5 {R(e.GetProperty("tbl4n_taxable_value_paisa").GetInt64() + e.GetProperty("tbl5_exempt_paisa").GetInt64())}"
            + $" / {R(e.GetProperty("tbl4_total_tax_paisa").GetInt64())}",
            $"9C 5R {R(c9.RootElement.GetProperty("tbl5r_unreconciled_turnover_paisa").GetInt64())}",
        ];
    }

    /// <summary>RM1: an export of consulting on payment of IGST (5,555.55, IGST 1,000.00) and a section 34 credit note linked
    /// to it (1,111.11, IGST 200.00). The note nets 3.1(b), the box its supply is in; 3.1(a) holds only the Pune sale.</summary>
    [Fact]
    public void A_linked_credit_note_against_an_export_on_payment_nets_3_1b_not_3_1a()
    {
        var c = Seed();
        var export = Post(c, VoucherBaseType.Sales, "Dubai Buyer", [], [("Consulting", 5_555.55m)], [("Consulting", 1800)], 5);
        Post(c, VoucherBaseType.Sales, "Pune Buyer", [], [("Consulting", 1_000.01m)], [("Consulting", 1800)], 6);
        LinkedNote(c, export, "Dubai Buyer", "Consulting", 1_111.11m, 1800, 9);
        c = SaveAndReload(c);
        Assert.Equal(
            [
                "3.1(a) 1000.01 i0.00 c90.00 s90.00", "3.1(b) 4444.44 i800.00", "3.1(c) 0.00", "GSTR-1 nil 0.00",
                "T17 5444.45 / 980.00 T4+T5 5444.45 / 980.00", "9C 5R 0.00",
            ],
            Filed(c));
    }

    /// <summary>RM2: consulting of 4,444.44 to an SEZ unit under LUT (no tax) and an untaxed section 34 credit note of
    /// 1,111.11 linked to it, beside exempt tuition of 300.03 to Pune. The note nets 3.1(b); 3.1(c) is the tuition alone.</summary>
    [Fact]
    public void An_untaxed_linked_credit_note_against_an_SEZ_supply_under_LUT_nets_3_1b_not_3_1c()
    {
        var c = Seed();
        var sez = Post(c, VoucherBaseType.Sales, "Chennai Sez Unit", [], [("Consulting", 4_444.44m)], [], 5);
        Post(c, VoucherBaseType.Sales, "Pune Buyer", [], [("Tuition", 300.03m)], [], 6);
        LinkedNote(c, sez, "Chennai Sez Unit", "Consulting", 1_111.11m, 0, 9);
        c = SaveAndReload(c);
        Assert.Equal(
            [
                "3.1(a) 0.00 i0.00 c0.00 s0.00", "3.1(b) 3333.33 i-", "3.1(c) 300.03",
                "T17 3633.36 / 0.00 T4+T5 3633.36 / 0.00", "9C 5R 0.00",
            ],
            // GSTR-1's nil figure is left out on purpose: with no Table 6A / 6B it still holds a zero-rated supply without
            // payment (IV-580, a recorded divergence), and a test must not pin that.
            Filed(c).Where(l => !l.StartsWith("GSTR-1", StringComparison.Ordinal)));
    }

    /// <summary>RM3 / RM4: a service ledger taxable at 0% (export freight 77.77) beside a taxed Pump of 1,000.01 on one item
    /// invoice. It is a nil-rated supply: 3.1(c) and GSTR-1's nil figure both carry it, and the annual return foots.</summary>
    [Fact]
    public void A_zero_rated_service_ledger_beside_a_taxed_item_is_filed_in_3_1c_and_gstr1_nil()
    {
        var c = Seed();
        Post(c, VoucherBaseType.Sales, "Pune Buyer", [("Pump", 1m, 1_000.01m)], [("Export Freight", 77.77m)], [("Pump", 1800)], 5);
        c = SaveAndReload(c);
        Assert.Equal(
            [
                "3.1(a) 1000.01 i0.00 c90.00 s90.00", "3.1(b) - i-", "3.1(c) 77.77", "GSTR-1 nil 77.77",
                "T17 1077.78 / 180.00 T4+T5 1077.78 / 180.00", "9C 5R 0.00",
            ],
            Filed(c));
    }

    /// <summary>RM6 / RM7: on the GSTR-3B screen, reached by keys (Gateway &gt; GST Reports &gt; GSTR-3B), the two total rows
    /// carry the 3.1(b) IGST. The export's 800.00 of net IGST moved from 3.1(a) to 3.1(b); it is still tax payable, so
    /// "Total tax payable" and "Payable other than reverse charge" both read IGST 800.00 beside CGST / SGST 90.00.</summary>
    [AvaloniaFact]
    public void The_screen_totals_keep_the_zero_rated_IGST_payable()
    {
        var c = Seed();
        var export = Post(c, VoucherBaseType.Sales, "Dubai Buyer", [], [("Consulting", 5_555.55m)], [("Consulting", 1800)], 5);
        Post(c, VoucherBaseType.Sales, "Pune Buyer", [], [("Consulting", 1_000.01m)], [("Consulting", 1800)], 6);
        LinkedNote(c, export, "Dubai Buyer", "Consulting", 1_111.11m, 1800, 9);
        new CompanyStorage(_dir).Save(c);

        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var vm = new MainWindowViewModel(new CompanyStorage(_dir));
        vm.ShowCompanySelect();
        var bound = vm.Menu.Count + 2;
        for (var i = 0; i < bound && vm.Company is null; i++)
        {
            if (vm.Menu[vm.SelectedIndex].Label == Book) vm.Menu[vm.SelectedIndex].Activate();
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
            var rows = vm.Reports.Rows
                .Where(r => r.Col1.StartsWith("(a) Outward", StringComparison.Ordinal)
                    || r.Col1.StartsWith("(b) Outward", StringComparison.Ordinal)
                    || r.Col1.StartsWith("Total tax payable", StringComparison.Ordinal)
                    || r.Col1.StartsWith("Payable other than reverse charge", StringComparison.Ordinal))
                .Select(r => $"{r.Col1.Split("  ")[0]}|{r.Col2}|{r.Col3}|{r.Col4}|{r.Col5}").ToArray();
            Assert.Equal(
                [
                    "(a) Outward taxable supplies (other than zero rated, nil rated and exempted)|1,000.01|90.00|90.00|",
                    "(b) Outward taxable supplies (zero rated)|4,444.44|||800.00",
                    "Total tax payable||90.00|90.00|800.00",
                    "Payable other than reverse charge||90.00|90.00|800.00",
                ],
                rows);
        }
        finally { w.Close(); }
    }
}
