using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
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
/// <b>Wave 20 track qa — T2-233 and T2-239 (census 6.8, 6.9, 6.12, 6.21).</b> (1) A service ledger declared taxable at 0% on
/// an invoice WITHOUT stock is a nil-rated supply: Table 12 at rate 0 with no tax, GSTR-1's nil figure, GSTR-3B 3.1(c) and
/// GSTR-9 Table 5, beside a taxed ledger or alone. (2) GSTR-1 files exports in Table 6A and SEZ supplies in 6B, its nil figure
/// is GSTR-3B's 3.1(c), and an advance for either is in 3.1(b). Every figure is read off EMITTED JSON bytes, or a screen
/// reached by keys, of a book RELOADED through a fresh <see cref="CompanyStorage"/>.
///
/// <para><b>Grounding, read by content 2026-12-24.</b> FORM GSTR-1, CBIC "CGST Rules 2017 Part B forms"
/// (cbic-gst.gov.in/pdf/01062021-CGST-Rules-2017-Part-B-Forms.pdf, pp. 101-108): "6A. Exports", "6B. Supplies made to SEZ unit
/// or SEZ Developer"; Table 4 is "other than supplies covered by Table 6"; Instruction 11: exports under LUT "needs to be
/// reported under 0 tax amount heading in Table 6A and 6B". FORM GSTR-3B (same document, p. 146) rows 3.1(b) and 3.1(c).
/// Vendor: help.tallysolutions.com/gstr-1-report-in-tallyprime/ (last updated November 24, 2026), "Exports Invoices - 6A";
/// help.tallysolutions.com/tally-prime/india-gst/gstr-3b-report-tally/ (last updated November 22, 2026), 3.1(b): "Advance
/// Receipts for Exports/SEZ sales".</para>
/// </summary>
public sealed class Gstr1ZeroRatedTablesReloadTests : IDisposable
{
    private const string Book = "Table Six Co";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ApexG1T6_" + Guid.NewGuid().ToString("N"));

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

    // ---------------------------------------------------------------------------------------------- the book

    private static string GstinFor(string state, string pan)
    {
        var body = state + pan + "1Z";
        return body + Gstin.ComputeCheckDigit(body + "0");
    }

    private static StockItemGstDetails Block(
        string code, int? rate, GstTaxability taxability = GstTaxability.Taxable, GstSupplyType type = GstSupplyType.Services) =>
        new() { HsnSac = code, Taxability = taxability, RateBasisPoints = rate, SupplyType = type };

    private static PartyGstDetails Regular(string state, string pan, GstPartyType type = GstPartyType.NotApplicable) =>
        new() { RegistrationType = GstRegistrationType.Regular, Gstin = GstinFor(state, pan), StateCode = state, PartyType = type };

    private MainWindowViewModel Seed()
    {
        var storage = new CompanyStorage(_dir);
        var vm = new MainWindowViewModel(storage) { NewCompanyName = Book };
        vm.CreateCompany();
        var c = vm.Company!;
        c.FinancialYearStart = c.BooksBeginFrom = new DateOnly(2025, 4, 1);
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
        Item("Pump", Block("841370", 1800, type: GstSupplyType.Goods));
        Item("Salt", Block("250100", 0, type: GstSupplyType.Goods));
        var nilGroup = new Group(Guid.NewGuid(), "Nil Rated Services", GroupNature.Income, c.FindGroupByName("Sales Accounts")!.Id)
        { Gst = new MasterGstDetails { HsnSac = "996511", Taxability = GstTaxability.Taxable, RateBasisPoints = 0 } };
        c.AddGroup(nilGroup);
        void Add(string name, string group, StockItemGstDetails? block = null, PartyGstDetails? party = null) =>
            c.AddLedger(new DomainLedger(Guid.NewGuid(), name, c.FindGroupByName(group)!.Id, Money.Zero, false)
            { SalesPurchaseGst = block, PartyGst = party });
        Add("Sales", "Sales Accounts");
        Add("Consulting", "Sales Accounts", Block("998313", 1800));
        Add("Repairs", "Sales Accounts", Block("998719", 1200));
        Add("Export Freight", "Sales Accounts", Block("996511", 0));
        Add("Walked Freight", "Nil Rated Services", Block("996511", null));
        Add("Carriage", "Indirect Incomes", Block("996511", 0));
        Add("Fitting", "Indirect Incomes", Block("995461", 1800));
        Add("Tuition", "Sales Accounts", Block("999293", null, GstTaxability.Exempt));
        Add("Hired Consulting", "Purchase Accounts", Block("998313", 1800));
        Add("Inward Freight", "Purchase Accounts", Block("996511", 0));
        Add("Pune Buyer", "Sundry Debtors", party: Regular("27", "AAACR5055K"));
        Add("Surat Buyer", "Sundry Debtors", party: Regular("24", "AAACC1206D"));
        Add("Chennai Sez Unit", "Sundry Debtors", party: Regular("33", "AABCS1429B", GstPartyType.Sez));
        Add("Dubai Buyer", "Sundry Debtors",
            party: new PartyGstDetails { RegistrationType = GstRegistrationType.Unregistered, StateCode = "96" });
        Add("Nashik Vendor", "Sundry Creditors", party: Regular("27", "AAECS1206D"));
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
        return fresh.Load(fresh.ListCompanies().Single(e => e.Name == Book));
    }

    /// <summary>Posts one document. A name in <paramref name="taxedAs"/> is taxed at that rate; every other bears none.</summary>
    private static Voucher Post(
        Company c, VoucherBaseType type, string party, (string Name, decimal Value)[] services,
        (string Name, int Rate)[] taxedAs, int day, (string Item, decimal Qty, decimal Rate)[]? items = null, Guid? registration = null)
    {
        items ??= [];
        var buyer = c.FindLedgerByName(party)!;
        var outward = type is VoucherBaseType.Sales or VoucherBaseType.CreditNote;
        var plus = type is VoucherBaseType.Sales or VoucherBaseType.DebitNote ? DrCr.Credit : DrCr.Debit;
        var minus = plus == DrCr.Credit ? DrCr.Debit : DrCr.Credit;
        var values = items.Select(i => (Name: i.Item, Value: i.Qty * i.Rate)).Concat(services).ToList();
        var tax = new GstService(c).ComputeInvoiceTax(
            taxedAs.Select(t => new GstService.TaxableLine(new Money(values.Single(v => v.Name == t.Name).Value), t.Rate)).ToArray(),
            buyer.PartyGst!.StateCode != "27", outward ? GstTaxDirection.Output : GstTaxDirection.Input,
            reverseSides: VoucherEffects.IsReturnNote(type));
        var lines = new List<EntryLine> { new(buyer.Id, new Money(values.Sum(v => v.Value) + tax.TotalTax.Amount), minus) };
        if (items.Length > 0) lines.Add(new(c.FindLedgerByName("Sales")!.Id, new Money(items.Sum(i => i.Qty * i.Rate)), plus));
        lines.AddRange(services.Select(s => new EntryLine(c.FindLedgerByName(s.Name)!.Id, new Money(s.Value), plus)));
        lines.AddRange(tax.TaxLines);
        var v = new Voucher(Guid.NewGuid(), c.VoucherTypes.First(t => t.BaseType == type).Id, c.FinancialYearStart.AddDays(day),
            lines, number: c.Vouchers.Count + 1, partyId: buyer.Id,
            inventoryLines: items.Length == 0 ? null : items.Select(i => new VoucherInventoryLine(
                c.StockItems.Single(s => s.Name == i.Item).Id, c.MainLocation!.Id, i.Qty, new Money(i.Rate),
                direction: StockDirection.Outward)).ToArray());
        if (registration is { } r) v.GstRegistrationId = r;
        return new LedgerService(c).Post(v);
    }

    private static void LinkedNote(Company c, Voucher original, string party, (string Name, decimal Value, int Rate)[] legs, int day)
    {
        var buyer = c.FindLedgerByName(party)!;
        var id = Guid.NewGuid();
        var date = c.FinancialYearStart.AddDays(day);
        var posting = new CreditDebitNoteService(c).BuildCreditDebitNote(
            CdnType.Credit, legs.Select(l => new GstService.TaxableLine(new Money(l.Value), l.Rate)).ToArray(),
            buyer.PartyGst!.StateCode != "27", id, original.Id, null, original.Date, date, reasonCode: "01 sales return");
        var lines = legs.Select(l => new EntryLine(c.FindLedgerByName(l.Name)!.Id, new Money(l.Value), DrCr.Debit)).ToList();
        lines.Add(new(buyer.Id, new Money(legs.Sum(l => l.Value) + posting.TotalTax.Amount), DrCr.Credit));
        lines.AddRange(posting.TaxLines);
        new LedgerService(c).Post(new Voucher(id, c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.CreditNote).Id,
            date, lines, number: c.Vouchers.Count + 1, partyId: buyer.Id));
    }

    // ---------------------------------------------------------------------------------------------- the emitted files

    private static (DateOnly From, DateOnly To) Year(Company c) =>
        (c.FinancialYearStart, c.FinancialYearStart.AddYears(1).AddDays(-1));

    private static string R(long paisa) => (paisa / 100m).ToString("0.00", CultureInfo.InvariantCulture);

    private static JsonElement G1(Company c, Guid? registration = null)
    {
        var (from, to) = Year(c);
        return JsonDocument.Parse(GstReturnJson.Gstr1(c, from, to, registration)).RootElement;
    }

    private static JsonElement G3B(Company c, Guid? registration = null, (DateOnly From, DateOnly To)? window = null)
    {
        var (from, to) = window ?? Year(c);
        return JsonDocument.Parse(GstReturnJson.Gstr3b(c, from, to, registration)).RootElement;
    }

    private static long P(JsonElement e, string key) => e.TryGetProperty(key, out var p) ? p.GetInt64() : 0L;

    /// <summary>GSTR-1 Table 12: "hsn value igst cgst sgst", in the emitted order.</summary>
    private static string[] Table12(JsonElement g1) => g1.GetProperty("hsn").EnumerateArray().Select(h =>
        $"{h.GetProperty("hsn_sac").GetString()} {R(P(h, "txval_paisa"))} {R(P(h, "iamt_paisa"))} {R(P(h, "camt_paisa"))} {R(P(h, "samt_paisa"))}")
        .ToArray();

    /// <summary>A Table 6 section, "-" when its key is absent.</summary>
    private static string[] Table6(JsonElement g1, string key) => !g1.TryGetProperty(key, out var rows) ? ["-"]
        : rows.EnumerateArray().Select(z =>
            $"{z.GetProperty("party_name").GetString()} {z.GetProperty("ctin").GetString() ?? "(blank)"} no {z.GetProperty("inum").GetString()}"
            + $" {z.GetProperty("idt").GetString()} val {R(P(z, "val_paisa"))} pos {z.GetProperty("pos").GetString()}"
            + $" {(z.GetProperty("with_payment").GetBoolean() ? "WP" : "WOP")} @{z.GetProperty("rt_bp").GetInt32()}"
            + $" {R(P(z, "txval_paisa"))} i{R(P(z, "iamt_paisa"))}").ToArray();

    /// <summary>The figures that must agree across the returns: GSTR-1 nil, Table 3.1(a)/(b)/(c), GSTR-9 Table 17 against
    /// Tables 4 + 5 (value / tax), and GSTR-9C 5R.</summary>
    private static string[] Filed(Company c)
    {
        var (from, to) = Year(c);
        var b = G3B(c);
        using var g9 = JsonDocument.Parse(GstReturnJson.Gstr9(c, from, to));
        var e = g9.RootElement;
        long Sum(params string[] names) => e.GetProperty("tbl17_hsn").EnumerateArray().Sum(h => names.Sum(n => P(h, n)));
        using var c9 = JsonDocument.Parse(GstReturnJson.Gstr9c(c, from, to));
        return
        [
            $"nil {R(P(G1(c), "nil_exempt_nongst_paisa"))}",
            $"3.1(a) {R(P(b, "tbl3_1a_txval_paisa"))} i{R(P(b, "tbl3_1a_iamt_paisa"))} c{R(P(b, "tbl3_1a_camt_paisa"))} s{R(P(b, "tbl3_1a_samt_paisa"))}",
            $"3.1(b) {R(P(b, "tbl3_1b_txval_paisa"))} i{R(P(b, "tbl3_1b_iamt_paisa"))}",
            $"3.1(c) {R(P(b, "tbl3_1c_nil_exempt_nongst_paisa"))}",
            $"T17 {R(Sum("taxable_value_paisa"))} / {R(Sum("igst_paisa", "cgst_paisa", "sgst_paisa"))}"
            + $" T4+T5 {R(P(e, "tbl4n_taxable_value_paisa") + P(e, "tbl5_exempt_paisa"))} / {R(P(e, "tbl4_total_tax_paisa"))}",
            $"5R {R(P(c9.RootElement, "tbl5r_unreconciled_turnover_paisa"))}",
        ];
    }

    // ================================================================================ T2-233, by real keys

    private static void KeyAccountingInvoice(MainWindow w, MainWindowViewModel vm, string party, params (string Ledger, string Amount)[] legs)
    {
        vm.OpenVoucher(vm.Company!.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Sales && t.IsActive));
        KdKeys.Pump(w);
        var e = vm.VoucherEntry!;
        for (var i = 0; i < 3 && !e.IsAccountingInvoice; i++) KdKeys.Press(w, PhysicalKey.H, RawInputModifiers.Control);
        Assert.True(e.IsAccountingInvoice);
        e.SelectedParty = e.Parties.Single(p => p.Ledger?.Name == party);
        for (var i = 0; i < legs.Length; i++)
        {
            while (e.AccountingInvoiceLines.Count <= i) e.AddAccountingInvoiceLine();
            e.AccountingInvoiceLines[i].SelectedLedger = e.AccountingInvoiceLedgers.Single(l => l.Name == legs[i].Ledger);
            e.AccountingInvoiceLines[i].AmountText = legs[i].Amount;
        }
        KdKeys.Pump(w);
        var before = vm.Company!.Vouchers.Count;
        KdKeys.Press(w, PhysicalKey.A, RawInputModifiers.Control);
        Assert.True(vm.Company!.Vouchers.Count == before + 1, "not accepted: " + e.Message);
        for (var i = 0; i < 4 && vm.VoucherEntry is not null; i++) vm.Back();
        KdKeys.Pump(w);
    }

    /// <summary>The T2-233 book keyed on the real window (Ctrl+H to the Accounting Invoice, Ctrl+A): consulting 1,000.01 at 18%
    /// with 77.77 of 0% freight, then an invoice of 0% freight 33.33 alone. On main the freight filed CGST / SGST 6.49 each,
    /// consulting 83.51, 3.1(c) and the nil figure 0.00, and the 33.33 was in no return.</summary>
    [AvaloniaFact]
    public void A_zero_percent_service_keyed_on_an_accounting_invoice_is_nil_rated_beside_a_taxed_one_and_alone()
    {
        var vm = Seed();
        var w = new MainWindow { DataContext = vm, Width = 1440, Height = 900 };
        try
        {
            w.Show();
            vm.ShowGateway();
            KdKeys.Pump(w);
            KeyAccountingInvoice(w, vm, "Pune Buyer", ("Consulting", "1000.01"), ("Export Freight", "77.77"));
            KeyAccountingInvoice(w, vm, "Pune Buyer", ("Export Freight", "33.33"));
        }
        finally { w.Close(); }

        var c = Reload();
        Assert.Equal(["996511 111.10 0.00 0.00 0.00", "998313 1000.01 0.00 90.00 90.00"], Table12(G1(c)));
        Assert.Equal(
            [
                "nil 111.10", "3.1(a) 1000.01 i0.00 c90.00 s90.00", "3.1(b) 0.00 i0.00", "3.1(c) 111.10",
                "T17 1111.11 / 180.00 T4+T5 1111.11 / 180.00", "5R 0.00",
            ],
            Filed(c));
        // The annual computation names it for what it is (it said "Other supplies with no tax charged (not declared exempt)").
        var (from, to) = Year(c);
        var nil = Assert.Single(GstAnnualComputation.Contributions(c, from, to, null, GstAnnualSection.OutwardNotTaxable)
            .GroupBy(x => x.Category));
        Assert.Equal((GstAnnualCategory.NilRated, 111.10m), (nil.Key, nil.Sum(x => x.Figures.Taxable.Amount)));
    }

    // ================================================================================ T2-233, the other shapes

    /// <summary>Two taxed rates and a 0% ledger: the freight belongs to neither posted group. On main it had no row at all.</summary>
    [Fact]
    public void Beside_two_taxed_rates_the_zero_percent_service_has_its_own_row_and_no_tax()
    {
        var c = Seed().Company!;
        Post(c, VoucherBaseType.Sales, "Surat Buyer", [("Consulting", 1_000.01m), ("Export Freight", 77.77m), ("Repairs", 500.05m), ("Tuition", 11.11m)],
            [("Consulting", 1800), ("Repairs", 1200)], 5);
        c = SaveAndReload(c);
        Assert.Equal(
            [
                "996511 77.77 0.00 0.00 0.00", "998313 1000.01 180.00 0.00 0.00", "998719 500.05 60.01 0.00 0.00",
                "999293 11.11 0.00 0.00 0.00",
            ],
            Table12(G1(c)));
        Assert.Equal(
            [
                "nil 88.88", "3.1(a) 1500.06 i240.01 c0.00 s0.00", "3.1(b) 0.00 i0.00", "3.1(c) 88.88",
                "T17 1588.94 / 240.01 T4+T5 1588.94 / 240.01", "5R 0.00",
            ],
            Filed(c));
    }

    /// <summary>A ledger whose own rate is blank under a group declared at 0% is declared at 0% by the group.</summary>
    [Fact]
    public void A_rate_declared_at_zero_by_the_group_counts_as_declared()
    {
        var c = Seed().Company!;
        Post(c, VoucherBaseType.Sales, "Pune Buyer", [("Consulting", 1_000.01m), ("Walked Freight", 77.77m)], [("Consulting", 1800)], 5);
        Post(c, VoucherBaseType.Sales, "Pune Buyer", [("Walked Freight", 33.33m)], [], 6);
        c = SaveAndReload(c);
        Assert.Equal(["996511 111.10 0.00 0.00 0.00", "998313 1000.01 0.00 90.00 90.00"], Table12(G1(c)));
        Assert.Equal(["nil 111.10", "3.1(c) 111.10"], Filed(c).Where(l => l.StartsWith("nil") || l.StartsWith("3.1(c)")));
    }

    /// <summary>🔴 An 18% ledger posted with no tax is NOT a nil-rated supply: no Table 12 row, no nil figure, no 3.1(c), whether
    /// it is alone or beside a 0% one. "No tax was posted" is not the test.</summary>
    [Fact]
    public void An_eighteen_percent_ledger_posted_untaxed_is_not_admitted()
    {
        var c = Seed().Company!;
        Post(c, VoucherBaseType.Sales, "Pune Buyer", [("Consulting", 2_222.23m)], [], 5);
        Post(c, VoucherBaseType.Sales, "Pune Buyer", [("Consulting", 444.44m), ("Export Freight", 33.33m)], [], 6);
        c = SaveAndReload(c);
        Assert.Equal(["996511 33.33 0.00 0.00 0.00"], Table12(G1(c)));
        Assert.Equal(["nil 33.33", "3.1(a) 0.00 i0.00 c0.00 s0.00", "3.1(b) 0.00 i0.00", "3.1(c) 33.33"], Filed(c).Take(4));
    }

    /// <summary>A ledger SET to 0% after it was taxed keeps its posted tax; the ledger that was at 0% all along does not take
    /// any. The posted taxable value (1,500.06) says which is which.</summary>
    [Fact]
    public void A_ledger_set_to_zero_after_posting_keeps_the_tax_it_bore()
    {
        var c = Seed().Company!;
        Post(c, VoucherBaseType.Sales, "Pune Buyer", [("Consulting", 1_000.01m), ("Export Freight", 77.77m), ("Repairs", 500.05m)],
            [("Consulting", 1800), ("Repairs", 1800)], 5);
        c.FindLedgerByName("Repairs")!.SalesPurchaseGst = Block("998719", 0);
        c = SaveAndReload(c);
        Assert.Equal(["996511 77.77 0.00 0.00 0.00", "998313 1000.01 0.00 90.00 90.00", "998719 500.05 0.00 45.01 45.00"], Table12(G1(c)));
        Assert.Equal(["nil 77.77", "3.1(a) 1500.06 i0.00 c135.01 s135.00", "3.1(b) 0.00 i0.00", "3.1(c) 77.77",
            "T17 1577.83 / 270.01 T4+T5 1577.83 / 270.01", "5R 0.00"], Filed(c));
    }

    /// <summary>A 0% ledger DEBITED on a sale is a deduction, not a supply: it takes no share of the tax and its amount is not added
    /// to Table 12, the nil figure or 3.1(c).</summary>
    [Fact]
    public void A_zero_percent_ledger_debited_on_a_sale_is_never_added()
    {
        var c = Seed().Company!;
        var buyer = c.FindLedgerByName("Pune Buyer")!;
        var tax = new GstService(c).ComputeInvoiceTax([new GstService.TaxableLine(new Money(1_000.01m), 1800)], false, GstTaxDirection.Output);
        foreach (var (taxLines, taxTotal, day) in new[] { (tax.TaxLines, tax.TotalTax.Amount, 5), ([], 0m, 6) })
            new LedgerService(c).Post(new Voucher(Guid.NewGuid(), c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Sales).Id,
                c.FinancialYearStart.AddDays(day), new List<EntryLine>
                {
                    new(buyer.Id, new Money(992.24m + taxTotal), DrCr.Debit),
                    new(c.FindLedgerByName("Export Freight")!.Id, new Money(7.77m), DrCr.Debit),
                    new(c.FindLedgerByName(day == 5 ? "Consulting" : "Tuition")!.Id, new Money(1_000.01m), DrCr.Credit),
                }.Concat(taxLines).ToList(), number: day, partyId: buyer.Id));
        c = SaveAndReload(c);
        Assert.Equal(["998313 1000.01 0.00 90.00 90.00", "999293 1000.01 0.00 0.00 0.00"], Table12(G1(c)));
        Assert.Equal(["nil 1000.01", "3.1(a) 1000.01 i0.00 c90.00 s90.00", "3.1(b) 0.00 i0.00", "3.1(c) 1000.01"], Filed(c).Take(4));
    }

    /// <summary>Credit notes, linked under section 34 and not, net the 0% service out of the same places.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_credit_note_nets_the_zero_percent_service_down(bool linked)
    {
        var c = Seed().Company!;
        var sale = Post(c, VoucherBaseType.Sales, "Pune Buyer", [("Consulting", 1_000.01m), ("Export Freight", 77.77m)], [("Consulting", 1800)], 5);
        if (linked) LinkedNote(c, sale, "Pune Buyer", [("Consulting", 100.01m, 1800), ("Export Freight", 7.77m, 0)], 9);
        else Post(c, VoucherBaseType.CreditNote, "Pune Buyer", [("Consulting", 100.01m), ("Export Freight", 7.77m)], [("Consulting", 1800)], 9);
        c = SaveAndReload(c);
        Assert.Equal(["996511 70.00 0.00 0.00 0.00", "998313 900.00 0.00 81.00 81.00"], Table12(G1(c)));
        Assert.Equal(["nil 70.00", "3.1(a) 900.00 i0.00 c81.00 s81.00", "3.1(b) 0.00 i0.00", "3.1(c) 70.00",
            "T17 970.00 / 162.00 T4+T5 970.00 / 162.00", "5R 0.00"], Filed(c));
    }

    /// <summary>A 0% service beside 0% goods, on an item invoice that posted no tax: the service was in no return either.</summary>
    [Fact]
    public void A_zero_percent_service_beside_zero_percent_goods_is_filed_too()
    {
        var c = Seed().Company!;
        Post(c, VoucherBaseType.Sales, "Pune Buyer", [("Carriage", 77.77m)], [], 5, [("Salt", 3m, 111.11m)]);
        c = SaveAndReload(c);
        Assert.Equal(["250100 333.33 0.00 0.00 0.00", "996511 77.77 0.00 0.00 0.00"], Table12(G1(c)));
        Assert.Equal(["nil 411.10", "3.1(c) 411.10", "T17 411.10 / 0.00 T4+T5 411.10 / 0.00", "5R 0.00"],
            Filed(c).Where(l => !l.StartsWith("3.1(a)") && !l.StartsWith("3.1(b)")));
    }

    /// <summary>The inward side is the same accumulation: a 0% service bought beside a taxed one takes none of its tax in GSTR-9
    /// Table 18.</summary>
    [Fact]
    public void A_zero_percent_service_bought_takes_no_tax_in_table_18()
    {
        var c = Seed().Company!;
        Post(c, VoucherBaseType.Purchase, "Nashik Vendor", [("Hired Consulting", 1_000.01m), ("Inward Freight", 77.77m)], [("Hired Consulting", 1800)], 5);
        c = SaveAndReload(c);
        var (from, to) = Year(c);
        using var g9 = JsonDocument.Parse(GstReturnJson.Gstr9(c, from, to));
        Assert.Equal(["996511 77.77 0.00", "998313 1000.01 90.00"], g9.RootElement.GetProperty("tbl18_hsn").EnumerateArray()
            .Select(h => $"{h.GetProperty("hsn_sac").GetString()} {R(P(h, "taxable_value_paisa"))} {R(P(h, "cgst_paisa"))}"));
    }

    // ================================================================================ T2-239, Tables 6A and 6B

    /// <summary>Every shape of a zero-rated supply beside ordinary ones, for one year.</summary>
    private static void FillZeroRated(Company c)
    {
        Post(c, VoucherBaseType.Sales, "Dubai Buyer", [("Consulting", 5_555.55m), ("Tuition", 11.11m)], [("Consulting", 1800)], 2);   // 1
        Post(c, VoucherBaseType.Sales, "Dubai Buyer", [], [], 3, [("Pump", 1m, 2_222.23m)]);                                            // 2
        Post(c, VoucherBaseType.Sales, "Chennai Sez Unit", [("Consulting", 1_000.01m), ("Repairs", 500.05m)],
            [("Consulting", 1800), ("Repairs", 1200)], 4);                                                                              // 3
        var lut = Post(c, VoucherBaseType.Sales, "Chennai Sez Unit", [("Consulting", 4_444.44m)], [], 5);                               // 4
        Post(c, VoucherBaseType.Sales, "Pune Buyer", [("Consulting", 1_000.01m)], [("Consulting", 1800)], 6);                           // 5
        Post(c, VoucherBaseType.Sales, "Pune Buyer", [("Tuition", 300.03m)], [], 7);                                                    // 6
        LinkedNote(c, lut, "Chennai Sez Unit", [("Consulting", 1_111.11m, 0)], 8);                                                      // 7
        Post(c, VoucherBaseType.CreditNote, "Dubai Buyer", [("Consulting", 222.23m)], [], 9);                                           // 8
    }

    /// <summary>
    /// 6A and 6B carry each invoice once, a row per rate; b2b and b2cs carry none of them; the notes are in the 9B section with
    /// their value; and the nil figure is 3.1(c). On main: b2b held the SEZ invoice, b2cs the export, the nil figure read
    /// 5,644.47 against 3.1(c) 300.03, the LUT credit note read 0.00 and the unlinked one was not listed.
    /// </summary>
    [Fact]
    public void Exports_are_filed_in_6A_and_SEZ_supplies_in_6B_and_the_nil_figure_is_3_1c()
    {
        var c = Seed().Company!;
        FillZeroRated(c);
        var y = c.FinancialYearStart.Year;
        var sez = c.FindLedgerByName("Chennai Sez Unit")!.PartyGst!.Gstin;
        c = SaveAndReload(c);
        var g1 = G1(c);
        Assert.Equal(
            [
                $"Dubai Buyer (blank) no 1 {y}-04-03 val 6566.66 pos 96 WP @0 11.11 i0.00",
                $"Dubai Buyer (blank) no 1 {y}-04-03 val 6566.66 pos 96 WP @1800 5555.55 i1000.00",
                $"Dubai Buyer (blank) no 2 {y}-04-04 val 2222.23 pos 96 WOP @0 2222.23 i0.00",
            ],
            Table6(g1, "tbl6a_exports").OrderBy(x => x, StringComparer.Ordinal));
        Assert.Equal(
            [
                $"Chennai Sez Unit {sez} no 3 {y}-04-05 val 1740.07 pos 33 WP @1200 500.05 i60.01",
                $"Chennai Sez Unit {sez} no 3 {y}-04-05 val 1740.07 pos 33 WP @1800 1000.01 i180.00",
                $"Chennai Sez Unit {sez} no 4 {y}-04-06 val 4444.44 pos 33 WOP @0 4444.44 i0.00",
            ],
            Table6(g1, "tbl6b_sez").OrderBy(x => x, StringComparer.Ordinal));
        Assert.Equal(["Pune Buyer"], g1.GetProperty("b2b").EnumerateArray().Select(b => b.GetProperty("party_name").GetString()));
        Assert.Empty(g1.GetProperty("b2cs").EnumerateArray());
        Assert.Equal(["-1111.11 i0.00", "-222.23 i0.00"], g1.GetProperty("cdnr").EnumerateArray()
            .Select(n => $"{R(P(n, "txval_paisa"))} i{R(P(n, "iamt_paisa"))}"));
        Assert.Equal(
            [
                "nil 300.03", "3.1(a) 1000.01 i0.00 c90.00 s90.00", "3.1(b) 12400.05 i1240.01", "3.1(c) 300.03",
                "T17 13700.09 / 1420.01 T4+T5 13700.09 / 1420.01", "5R 0.00",
            ],
            Filed(c));

        // Σ of the detail sections == the header, and Table 6 less its notes == 3.1(b).
        long Section(string key, string field) =>
            g1.TryGetProperty(key, out var rows) ? rows.EnumerateArray().Sum(r => P(r, field)) : 0L;
        Assert.Equal(P(g1, "total_igst_paisa"),
            new[] { "b2b", "b2cs", "tbl6a_exports", "tbl6b_sez", "cdnr" }.Sum(k => Section(k, "iamt_paisa")));
        Assert.Equal(P(G3B(c), "tbl3_1b_txval_paisa"),
            new[] { "tbl6a_exports", "tbl6b_sez", "cdnr" }.Sum(k => Section(k, "txval_paisa")));
    }

    /// <summary>An SEZ sale charged CGST / SGST is a mis-posting, not a zero-rated supply on payment: it stays in b2b.</summary>
    [Fact]
    public void An_SEZ_sale_charged_CGST_and_SGST_stays_in_4A()
    {
        var c = Seed().Company!;
        c.FindLedgerByName("Chennai Sez Unit")!.PartyGst = Regular("27", "AABCS1429B", GstPartyType.Sez);
        Post(c, VoucherBaseType.Sales, "Chennai Sez Unit", [("Consulting", 3_333.33m)], [("Consulting", 1800)], 2);
        c = SaveAndReload(c);
        Assert.Equal("Chennai Sez Unit", Assert.Single(G1(c).GetProperty("b2b").EnumerateArray()).GetProperty("party_name").GetString());
        Assert.Equal(["-"], Table6(G1(c), "tbl6b_sez"));
    }

    /// <summary>Each registration files its own: a Gujarat branch's SEZ invoice and 0% service are in the branch's GSTR-1 and
    /// GSTR-3B and in nothing of the first registration's.</summary>
    [Fact]
    public void Table_6B_and_the_nil_figure_are_scoped_to_the_registration()
    {
        var c = Seed().Company!;
        var branch = new GstRegistration(Guid.NewGuid(), "Gujarat Registration", "24", GstinFor("24", "AABCC1206D"),
            GstRegistrationType.Regular, c.FinancialYearStart);
        c.Gst!.AddRegistration(branch);
        Post(c, VoucherBaseType.Sales, "Chennai Sez Unit", [("Consulting", 1_000.01m), ("Tuition", 11.11m)], [("Consulting", 1800)], 2, registration: branch.Id);
        Post(c, VoucherBaseType.Sales, "Surat Buyer", [("Export Freight", 77.77m)], [], 3, registration: branch.Id);
        Post(c, VoucherBaseType.Sales, "Pune Buyer", [("Export Freight", 33.33m)], [], 4);
        c = SaveAndReload(c);
        string Of(Guid id)
        {
            var g1 = G1(c, id);
            var b = G3B(c, id);
            return $"6B {string.Join(", ", Table6(g1, "tbl6b_sez").Select(r => r.Split('@')[^1]))}; nil {R(P(g1, "nil_exempt_nongst_paisa"))}"
                + $"; 3.1(b) {R(P(b, "tbl3_1b_txval_paisa"))}; 3.1(c) {R(P(b, "tbl3_1c_nil_exempt_nongst_paisa"))}";
        }
        Assert.Equal("6B 1800 1000.01 i180.00, 0 11.11 i0.00; nil 77.77; 3.1(b) 1011.12; 3.1(c) 77.77", Of(branch.Id));
        Assert.Equal("6B -; nil 33.33; 3.1(b) 0.00; 3.1(c) 33.33", Of(GstRegistration.PrimaryId));
    }

    /// <summary>The offline returns page previews what the file carries: Table 6 apart from B2B, and the same 3.1(b).</summary>
    [Fact]
    public void The_offline_preview_states_table_6()
    {
        var c = Seed().Company!;
        FillZeroRated(c);
        c = SaveAndReload(c);
        string[] Figures(GstOfflineReturnKind kind, params string[] labels)
        {
            var page = new GstOfflineReturnsViewModel(c, kind);
            return labels.Select(l => page.Figures.Single(f => f.Label == l).Value).ToArray();
        }
        Assert.Equal(["1", "7,788.89", "1,000.00", "5,944.50", "240.01", "300.03"], Figures(GstOfflineReturnKind.Gstr1,
            "B2B invoices", "Exports (6A) taxable value", "Exports (6A) IGST", "SEZ supplies (6B) taxable value",
            "SEZ supplies (6B) IGST", "Exempt / nil / non-GST value"));
        Assert.Equal(["12,400.05", "1,240.01", "300.03"], Figures(GstOfflineReturnKind.Gstr3b,
            "3.1(b) Zero-rated taxable value", "3.1(b) IGST", "3.1(c) Nil / exempt / non-GST"));
    }

    /// <summary>The GSTR-1 screen, reached by keys (Gateway &gt; GST Reports &gt; GSTR-1), shows both tables, and its B2B section
    /// no longer lists the SEZ invoice.</summary>
    [AvaloniaFact]
    public void The_GSTR1_screen_shows_6A_and_6B()
    {
        var c = Seed().Company!;
        FillZeroRated(c);
        new CompanyStorage(_dir).Save(c);
        var rows = ReportRowsByKeys("GSTR-1");
        string[] Section(string heading) => rows.SkipWhile(r => r.Col1 != heading).Skip(1).TakeWhile(r => !r.IsHeader)
            .Select(r => $"{r.Col1}|{r.Col4}|{r.Col5}|{r.Col8}").ToArray();
        Assert.Equal(["Pune Buyer|27|1,000.01|"], Section("B2B — Registered (party-wise invoices)"));
        Assert.Equal(["18%  Dubai Buyer|96|5,555.55|1,000.00", "0%  Dubai Buyer|96|11.11|"], Section("Exports — 6A (with payment of tax)"));
        Assert.Equal(["0%  Dubai Buyer|96|2,222.23|"], Section("Exports — 6A (without payment of tax)"));
        Assert.Equal(["12%  Chennai Sez Unit|33|500.05|60.01", "18%  Chennai Sez Unit|33|1,000.01|180.00"],
            Section("Supplies to SEZ units or developers — 6B (with payment of tax)"));
        Assert.Equal(["0%  Chennai Sez Unit|33|4,444.44|"], Section("Supplies to SEZ units or developers — 6B (without payment of tax)"));
        Assert.Equal("300.03", rows.Single(r => r.Col1 == "Exempt / Nil-rated / Non-GST outward").Col5);
    }

    /// <summary>Review of wave 20 qa: Table 6A states the cess on the rate that bore it, in the file and on the screen, and an export
    /// leaves the GSTIN blank even when the overseas party's master holds one (form Instruction 10).</summary>
    [AvaloniaFact]
    public void Table_6A_states_the_cess_and_leaves_the_GSTIN_of_an_export_blank()
    {
        var c = Seed().Company!;
        var dubai = c.FindLedgerByName("Dubai Buyer")!;
        dubai.PartyGst = new PartyGstDetails
            { RegistrationType = GstRegistrationType.Regular, Gstin = GstinFor("33", "AABCS1431B"), StateCode = "96" };
        var tax = new GstService(c).ComputeInvoiceTax(
            [
                new GstService.TaxableLine(new Money(1_000.01m), 1800,
                    new GstService.CessCharge(CessValuationMode.AdValorem, 1200, Money.Zero, 0, Money.Zero, 1m)),
                new GstService.TaxableLine(new Money(500.05m), 1200),
            ],
            interState: true, GstTaxDirection.Output);
        new LedgerService(c).Post(new Voucher(Guid.NewGuid(), c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Sales).Id,
            c.FinancialYearStart.AddDays(3), new List<EntryLine>
            {
                new(dubai.Id, new Money(1_500.06m + tax.TaxLines.Sum(l => l.Amount.Amount)), DrCr.Debit),
                new(c.FindLedgerByName("Consulting")!.Id, new Money(1_000.01m), DrCr.Credit),
                new(c.FindLedgerByName("Repairs")!.Id, new Money(500.05m), DrCr.Credit),
            }.Concat(tax.TaxLines).ToList(), number: 1, partyId: dubai.Id));
        c = SaveAndReload(c);
        var g1 = G1(c);
        Assert.Equal(["(blank) @1200 500.05 i60.01 cess 0.00", "(blank) @1800 1000.01 i180.00 cess 120.00"],
            g1.GetProperty("tbl6a_exports").EnumerateArray().Select(z =>
                $"{z.GetProperty("ctin").GetString() ?? "(blank)"} @{z.GetProperty("rt_bp").GetInt32()} {R(P(z, "txval_paisa"))}"
                + $" i{R(P(z, "iamt_paisa"))} cess {R(P(z, "csamt_paisa"))}"));
        Assert.Empty(g1.GetProperty("b2b").EnumerateArray());
        Assert.Equal(["12%  Dubai Buyer||", "18%  Dubai Buyer||120.00"],
            ReportRowsByKeys("GSTR-1").Where(r => r.Col1.EndsWith("  Dubai Buyer", StringComparison.Ordinal))
                .Select(r => $"{r.Col1}|{r.Col2}|{r.Col9}"));
    }

    private List<ReportRow> ReportRowsByKeys(string report)
    {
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
            KdKeys.ArrowToAndEnter(w, vm, report);
            return vm.Reports!.Rows.ToList();
        }
        finally { w.Close(); }
    }

    // ================================================================================ T2-239, advances

    private static void KeyAdvance(MainWindow w, MainWindowViewModel vm, string creditTo, string net, string gross, string pos, int month, bool inter = true)
    {
        vm.OpenVoucher(VoucherBaseType.Receipt);
        KdKeys.Pump(w);
        var e = vm.VoucherEntry!;
        if (e.IsSingleEntry) KdKeys.Press(w, PhysicalKey.H, RawInputModifiers.Control);
        Assert.False(e.IsSingleEntry);
        e.Date = new DateOnly(vm.Company!.FinancialYearStart.Year, month, 10);
        foreach (var (i, ledger, side) in new[] { (0, "Cash", DrCr.Debit), (1, creditTo, DrCr.Credit) })
        {
            e.Lines[i].SelectedLedger = vm.Company!.FindLedgerByName(ledger)!;
            e.Lines[i].Side = side;
            e.Lines[i].AmountText = gross;
        }
        e.IsAdvanceReceipt = true;
        e.AdvanceAmountText = net;
        e.AdvanceInterState = inter;
        e.AdvancePlaceOfSupplyStateCode = pos;
        KdKeys.Pump(w);
        var before = vm.Company!.Vouchers.Count;
        KdKeys.Press(w, PhysicalKey.A, RawInputModifiers.Control);
        Assert.True(vm.Company!.Vouchers.Count == before + 1, "not accepted: " + e.Message);
        for (var i = 0; i < 4 && vm.VoucherEntry is not null; i++) vm.Back();
        KdKeys.Pump(w);
    }

    private static string AandB(Company c, int month)
    {
        var from = new DateOnly(c.FinancialYearStart.Year, month, 1);
        var b = G3B(c, window: (from, from.AddMonths(1).AddDays(-1)));
        return $"a {R(P(b, "tbl3_1a_txval_paisa"))} i{R(P(b, "tbl3_1a_iamt_paisa"))} b {R(P(b, "tbl3_1b_txval_paisa"))} i{R(P(b, "tbl3_1b_iamt_paisa"))}";
    }

    /// <summary>
    /// Advances keyed on the plain Receipt (which records no party on the voucher): April from the SEZ unit, 1,111.11 + IGST
    /// 200.00; May from the Dubai buyer, place of supply left blank, 555.55 + 100.00; June an export advance credited to a
    /// general liability ledger with place of supply 96, 333.33 + 60.00; July from the ordinary Surat buyer, 777.77 + 140.00;
    /// August from the SEZ unit but keyed CGST / SGST. Only July and August are in 3.1(a). Then the April advance is adjusted
    /// against the SEZ invoice in September: it leaves 3.1(b), the box it was reported in.
    /// </summary>
    [AvaloniaFact]
    public void An_advance_for_an_export_or_SEZ_supply_is_filed_in_3_1b()
    {
        var vm = Seed();
        var c = vm.Company!;
        c.AddLedger(new DomainLedger(Guid.NewGuid(), "Advance from customers", c.FindGroupByName("Current Liabilities")!.Id, Money.Zero, false));
        new CompanyStorage(_dir).Save(c);
        var w = new MainWindow { DataContext = vm, Width = 1440, Height = 900 };
        try
        {
            w.Show();
            vm.ShowGateway();
            KdKeys.Pump(w);
            KeyAdvance(w, vm, "Chennai Sez Unit", "1111.11", "1311.11", "33", 4);
            KeyAdvance(w, vm, "Dubai Buyer", "555.55", "655.55", "", 5);
            KeyAdvance(w, vm, "Advance from customers", "333.33", "393.33", "96", 6);
            KeyAdvance(w, vm, "Surat Buyer", "777.77", "917.77", "24", 7);
            KeyAdvance(w, vm, "Chennai Sez Unit", "100.00", "118.00", "33", 8, inter: false);
        }
        finally { w.Close(); }

        c = Reload();
        Assert.All(c.Vouchers, v => Assert.Null(v.PartyId));   // the premise: the plain grid keys no party
        var september = new DateOnly(c.FinancialYearStart.Year, 9, 10).DayNumber - c.FinancialYearStart.DayNumber;
        var invoice = Post(c, VoucherBaseType.Sales, "Chennai Sez Unit", [("Consulting", 1_111.11m)], [("Consulting", 1800)], september);
        var april = c.AdvanceReceipts.Single(a => a.AdvanceAmount.Amount == 1_111.11m);
        new LedgerService(c).Post(new Voucher(Guid.NewGuid(), c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Journal).Id,
            invoice.Date, new AdvanceReceiptService(c).AdjustAgainstInvoice(april, invoice.Id).ToList(), number: 99));
        c = SaveAndReload(c);
        Assert.Equal(
            [
                "a 0.00 i0.00 b 1111.11 i200.00", "a 0.00 i0.00 b 555.55 i100.00", "a 0.00 i0.00 b 333.33 i60.00",
                "a 777.77 i140.00 b 0.00 i0.00", "a 100.00 i0.00 b 0.00 i0.00", "a 0.00 i0.00 b 0.00 i0.00",
            ],
            Enumerable.Range(4, 6).Select(m => AandB(c, m)));

        // The tax Table 3.1 charges did not move: 3.1(a) + 3.1(b) IGST for the year is still GSTR-9's Table 4 IGST with 4F.
        var (from, to) = Year(c);
        using var g9 = JsonDocument.Parse(GstReturnJson.Gstr9(c, from, to));
        var b = G3B(c);
        Assert.Equal(P(g9.RootElement, "tbl4_total_tax_paisa"),
            P(b, "tbl3_1a_iamt_paisa") + P(b, "tbl3_1b_iamt_paisa") + P(b, "tbl3_1a_camt_paisa") + P(b, "tbl3_1a_samt_paisa"));

        // And on the GSTR-3B screen, by keys: row (b) carries the advances, the totals still hold their IGST.
        var screen = ReportRowsByKeys("GSTR-3B");
        string Row(string start) { var r = screen.Single(x => x.Col1.StartsWith(start, StringComparison.Ordinal)); return $"{r.Col2}|{r.Col5}"; }
        Assert.Equal("1,999.99|360.00", Row("(b) Outward"));
        Assert.Equal("|500.00", Row("Total tax payable"));
        Assert.Equal("|500.00", Row("Payable other than reverse charge"));
        // The offline preview opens on the first month of the year, April: the SEZ unit's advance.
        Assert.Equal("200.00", new GstOfflineReturnsViewModel(c, GstOfflineReturnKind.Gstr3b).Figures.Single(f => f.Label == "3.1(b) IGST").Value);
    }

    /// <summary>Review of wave 20 qa: whose advance it is. April's receipt names the SEZ unit as its party and credits a general
    /// ledger: 3.1(b). May's credits the SEZ unit and an ordinary customer together: not every payer is zero-rated, so 3.1(a).</summary>
    [Fact]
    public void An_advance_takes_its_customer_from_the_receipt_party_or_from_every_credited_party()
    {
        var c = Seed().Company!;
        c.AddLedger(new DomainLedger(Guid.NewGuid(), "Advance from customers", c.FindGroupByName("Current Liabilities")!.Id, Money.Zero, false));
        void Receive(int day, string? party, params (string Ledger, decimal Amount)[] credits)
        {
            var id = Guid.NewGuid();
            var advance = new AdvanceReceiptService(c).BuildAdvanceReceipt(id, true, new Money(1_111.11m), 1800, true, "33");
            var lines = new List<EntryLine> { new(c.FindLedgerByName("Cash")!.Id, new Money(credits.Sum(x => x.Amount)), DrCr.Debit) };
            lines.AddRange(credits.Select(x => new EntryLine(c.FindLedgerByName(x.Ledger)!.Id, new Money(x.Amount), DrCr.Credit)));
            new LedgerService(c).Post(new Voucher(id, c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Receipt).Id,
                c.FinancialYearStart.AddDays(day), lines.Concat(advance.TaxLines).ToList(), number: day,
                partyId: party is null ? null : c.FindLedgerByName(party)!.Id));
        }
        Receive(9, "Chennai Sez Unit", ("Advance from customers", 1_311.11m));
        Receive(39, null, ("Chennai Sez Unit", 1_000.00m), ("Surat Buyer", 311.11m));
        c = SaveAndReload(c);
        Assert.Equal(["a 0.00 i0.00 b 1111.11 i200.00", "a 1111.11 i200.00 b 0.00 i0.00"], new[] { AandB(c, 4), AandB(c, 5) });
    }

    // ================================================================================ books without the shapes

    /// <summary>A book with no 0% service, no export and no SEZ party emits the bytes the base commit 8fe8dc6e emits. The hashes
    /// were taken by running this test on that commit's src.</summary>
    [Fact]
    public void A_book_without_the_shapes_emits_the_same_bytes_as_the_base_commit()
    {
        var c = Seed().Company!;
        Post(c, VoucherBaseType.Sales, "Pune Buyer", [("Consulting", 1_000.01m), ("Tuition", 77.77m)], [("Consulting", 1800)], 2);
        Post(c, VoucherBaseType.Sales, "Surat Buyer", [("Consulting", 5_555.55m), ("Repairs", 333.33m)], [("Consulting", 1800), ("Repairs", 1200)], 3);
        Post(c, VoucherBaseType.Sales, "Surat Buyer", [("Fitting", 50.05m)], [("Pump", 1800), ("Fitting", 1800)], 4, [("Pump", 3m, 411.37m)]);
        Post(c, VoucherBaseType.Sales, "Pune Buyer", [("Consulting", 2_222.23m)], [], 5);
        var sale = Post(c, VoucherBaseType.Sales, "Pune Buyer", [("Tuition", 300.03m)], [], 6);
        LinkedNote(c, sale, "Pune Buyer", [("Tuition", 11.11m, 0)], 8);
        Post(c, VoucherBaseType.CreditNote, "Pune Buyer", [("Consulting", 100.01m)], [("Consulting", 1800)], 9);
        Post(c, VoucherBaseType.Purchase, "Nashik Vendor", [("Hired Consulting", 1_000.01m)], [("Hired Consulting", 1800)], 10);
        var id = Guid.NewGuid();
        var advance = new AdvanceReceiptService(c).BuildAdvanceReceipt(id, true, new Money(777.77m), 1800, true, "24");
        var buyer = c.FindLedgerByName("Surat Buyer")!;
        new LedgerService(c).Post(new Voucher(id, c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Receipt).Id,
            c.FinancialYearStart.AddDays(11), new List<EntryLine>
            {
                new(c.FindLedgerByName("Cash")!.Id, new Money(917.77m), DrCr.Debit), new(buyer.Id, new Money(917.77m), DrCr.Credit),
            }.Concat(advance.TaxLines).ToList(), number: 50));
        c = SaveAndReload(c);
        var (from, to) = Year(c);
        static string Hash(byte[] b) =>
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(b).Replace("\r\n", "\n"))))[..16];
        var now = $"GSTR-1 {Hash(GstReturnJson.Gstr1(c, from, to))} | GSTR-3B {Hash(GstReturnJson.Gstr3b(c, from, to))}"
            + $" | GSTR-9 {Hash(GstReturnJson.Gstr9(c, from, to))}";
        Assert.True("GSTR-1 9B7C059A895BE405 | GSTR-3B 8AF679CFBBCC704E | GSTR-9 7C50CDE5F8D7AE5B" == now, now);
    }
}
