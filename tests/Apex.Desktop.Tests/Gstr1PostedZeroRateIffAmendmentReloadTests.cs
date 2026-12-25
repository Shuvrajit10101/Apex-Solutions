using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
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
/// <b>Wave 21 track rc — T2-248 and T2-250 (census 6.8, 6.9, 6.12, 6.21).</b>
/// (1) T2-248: a service ledger at 0% when an invoice without stock was posted, and GIVEN A RATE afterwards, files what it
/// filed before the master was edited. The posted voucher decides: beside a taxed ledger, the posted taxable value is short of
/// the ledgers rated today by exactly the legs that bore no tax; on a document that posted no tax at all, the accounting-invoice
/// flag it was posted with. (2) T2-250: the IFF lists the SEZ invoices, with and without payment, and Table 9A amends SEZ and
/// export invoices; both foot with GSTR-1 Tables 4A / 6A / 6B.
/// Every figure is read off EMITTED JSON bytes, or a screen reached by keys, of a book RELOADED through a fresh
/// <see cref="CompanyStorage"/>.
///
/// <para><b>Grounding, read by content 2026-12-25.</b> CGST Rules rule 59(5) (taxinformation.cbic.gov.in, rule59_v1.00): the
/// details furnished using the IFF "shall include the - invoice wise details of inter-State and intra-State supplies made to
/// the registered persons". FORM GSTR-1 (cbic-gst.gov.in/pdf/01062021-CGST-Rules-2017-Part-B-Forms.pdf, pp. 103-104): "9.
/// Amendments to taxable outward supply details furnished in returns for earlier tax periods in Table 4, 5 and 6", "9A. If the
/// invoice/Shipping bill details furnished earlier were incorrect". Vendor:
/// help.tallysolutions.com/tally-prime/gstr-1/uploading-to-iff-for-qrmp-dealers-tally/ (last updated November 24, 2026), "For the
/// first two months of a quarter, export only the following sections: B2B Invoices (4A, 4B, 4C, 6B, 6C)";
/// help.tallysolutions.com/gstr-1-report-in-tallyprime/ (same date), "Amended B2B Invoices – 9A", "Amended Exports Invoices –
/// 9A".</para>
/// </summary>
public sealed class Gstr1PostedZeroRateIffAmendmentReloadTests : IDisposable
{
    private const string Book = "Posted Rate Co";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ApexRc21_" + Guid.NewGuid().ToString("N"));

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

    private MainWindowViewModel Seed(GstReturnPeriodicity periodicity = GstReturnPeriodicity.Monthly)
    {
        var storage = new CompanyStorage(_dir);
        var vm = new MainWindowViewModel(storage) { NewCompanyName = Book };
        vm.CreateCompany();
        var c = vm.Company!;
        c.FinancialYearStart = c.BooksBeginFrom = new DateOnly(2025, 4, 1);
        new GstService(c).EnableGst(new GstConfig
        {
            HomeStateCode = "27", Gstin = GstinFor("27", "AAPFU0939F"), RegistrationType = GstRegistrationType.Regular,
            ApplicableFrom = c.FinancialYearStart, Periodicity = periodicity,
        });
        var masters = new InventoryService(c);
        var nos = masters.CreateSimpleUnit("Nos", "Numbers", unitQuantityCode: "NOS");
        var goods = masters.CreateStockGroup("Goods");
        var pump = masters.CreateStockItem("Pump", goods.Id, nos.Id);
        pump.Gst = Block("841370", 1800, type: GstSupplyType.Goods);
        masters.AddOpeningBalance(pump.Id, c.MainLocation!.Id, 1000m, Money.FromRupees(20m));
        void Add(string name, string group, StockItemGstDetails? block = null, PartyGstDetails? party = null) =>
            c.AddLedger(new DomainLedger(Guid.NewGuid(), name, c.FindGroupByName(group)!.Id, Money.Zero, false)
            { SalesPurchaseGst = block, PartyGst = party });
        Add("Sales", "Sales Accounts");
        Add("Consulting", "Sales Accounts", Block("998313", 1800));
        Add("Repairs", "Sales Accounts", Block("998719", 1200));
        Add("Export Freight", "Sales Accounts", Block("996511", 0));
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

    /// <summary>Gives a ledger that was at 0% a rate, on the master, then reloads the book through a fresh store.</summary>
    private Company GiveRate(Company c, string ledger, int rate)
    {
        var block = c.FindLedgerByName(ledger)!.SalesPurchaseGst!;
        Assert.Equal(0, block.RateBasisPoints);   // it WAS declared at 0%
        c.FindLedgerByName(ledger)!.SalesPurchaseGst = Block(block.HsnSac!, rate);
        c = SaveAndReload(c);
        Assert.Equal(rate, c.FindLedgerByName(ledger)!.SalesPurchaseGst!.RateBasisPoints);   // and the reloaded master is rated
        return c;
    }

    /// <summary>Posts one document. A name in <paramref name="taxedAs"/> is taxed at that rate; every other bears none.</summary>
    private static Voucher Post(
        Company c, VoucherBaseType type, string party, (string Name, decimal Value)[] services, (string Name, int Rate)[] taxedAs,
        int day, (string Item, decimal Qty, decimal Rate)[]? items = null, int? number = null, bool accountingInvoice = false)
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
        return new LedgerService(c).Post(new Voucher(
            Guid.NewGuid(), c.VoucherTypes.First(t => t.BaseType == type).Id, c.FinancialYearStart.AddDays(day),
            lines, number: number ?? c.Vouchers.Count + 1, partyId: buyer.Id,
            inventoryLines: items.Length == 0 ? null : items.Select(i => new VoucherInventoryLine(
                c.StockItems.Single(s => s.Name == i.Item).Id, c.MainLocation!.Id, i.Qty, new Money(i.Rate),
                direction: StockDirection.Outward)).ToArray(),
            isAccountingInvoice: accountingInvoice));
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

    private static JsonElement G1(Company c, (DateOnly From, DateOnly To)? window = null)
    {
        var (from, to) = window ?? Year(c);
        return JsonDocument.Parse(GstReturnJson.Gstr1(c, from, to)).RootElement;
    }

    private static long P(JsonElement e, string key) => e.TryGetProperty(key, out var p) ? p.GetInt64() : 0L;

    /// <summary>GSTR-1 Table 12: "hsn value igst cgst sgst", in the emitted order.</summary>
    private static string[] Table12(JsonElement g1) => g1.GetProperty("hsn").EnumerateArray().Select(h =>
        $"{h.GetProperty("hsn_sac").GetString()} {R(P(h, "txval_paisa"))} {R(P(h, "iamt_paisa"))} {R(P(h, "camt_paisa"))} {R(P(h, "samt_paisa"))}")
        .ToArray();

    /// <summary>GSTR-9 Table 18: "hsn value cgst", in the emitted order; empty when the key is absent.</summary>
    private static string[] Table18(Company c)
    {
        var (from, to) = Year(c);
        using var g9 = JsonDocument.Parse(GstReturnJson.Gstr9(c, from, to));
        return !g9.RootElement.TryGetProperty("tbl18_hsn", out var rows) ? []
            : rows.EnumerateArray().Select(h =>
                $"{h.GetProperty("hsn_sac").GetString()} {R(P(h, "taxable_value_paisa"))} {R(P(h, "cgst_paisa"))}").ToArray();
    }

    /// <summary>A Table 6 section, "-" when its key is absent.</summary>
    private static string[] Table6(JsonElement g1, string key) => !g1.TryGetProperty(key, out var rows) ? ["-"]
        : rows.EnumerateArray().Select(z =>
            $"{z.GetProperty("party_name").GetString()} no {z.GetProperty("inum").GetString()}"
            + $" {(z.GetProperty("with_payment").GetBoolean() ? "WP" : "WOP")} @{z.GetProperty("rt_bp").GetInt32()}"
            + $" {R(P(z, "txval_paisa"))} i{R(P(z, "iamt_paisa"))}").ToArray();

    /// <summary>The figures that must agree across the returns: GSTR-1 nil, Table 3.1(a)/(b)/(c), GSTR-9 Table 17 against
    /// Tables 4 + 5 (value / tax), and GSTR-9C 5R.</summary>
    private static string[] Filed(Company c)
    {
        var (from, to) = Year(c);
        var b = JsonDocument.Parse(GstReturnJson.Gstr3b(c, from, to)).RootElement;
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

    /// <summary>The four filed documents of the year, the emitted bytes as text: GSTR-1, GSTR-3B, GSTR-9, GSTR-9C.</summary>
    private static string[] FiledBytes(Company c)
    {
        var (from, to) = Year(c);
        return new[]
        {
            GstReturnJson.Gstr1(c, from, to), GstReturnJson.Gstr3b(c, from, to), GstReturnJson.Gstr9(c, from, to),
            GstReturnJson.Gstr9c(c, from, to),
        }.Select(System.Text.Encoding.UTF8.GetString).ToArray();
    }

    // ---------------------------------------------------------------------------------------------- keys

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

    /// <summary>Opens the saved book in a fresh shell and window, goes to <paramref name="label"/> with Alt+G and Enter, and
    /// hands the open window to <paramref name="read"/>.</summary>
    private T OnScreenByKeys<T>(string label, Func<MainWindow, MainWindowViewModel, T> read)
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
            KdKeys.Press(w, PhysicalKey.G, RawInputModifiers.Alt);
            var box = w.GetVisualDescendants().OfType<TextBox>().First(t => t.Name == "GoToSearchBox");
            box.Text = label;
            KdKeys.Pump(w);
            Assert.Equal(label, vm.GoTo!.Selected!.Label);
            KdKeys.Press(w, PhysicalKey.Enter);
            return read(w, vm);
        }
        finally { w.Close(); }
    }

    // ================================================================================ T2-248, by real keys

    /// <summary>
    /// The T2-248 book keyed on the real window (Ctrl+H to the Accounting Invoice, Ctrl+A): consulting 1,000.01 at 18% with
    /// 77.77 of 0% freight, then an invoice of 0% freight 33.33 alone. The freight ledger is then given 18% on its master. On
    /// main the freight again filed CGST / SGST 6.49 each and consulting 83.51, the 33.33 left every return, and GSTR-9C 5R read
    /// 111.10. Not one byte of the four filed documents may move.
    /// </summary>
    [AvaloniaFact]
    public void A_zero_percent_ledger_given_a_rate_after_posting_moves_no_byte_of_the_returns()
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
        Assert.All(c.Vouchers, v => Assert.True(v.IsAccountingInvoice));   // the posted fact the no-tax invoice is read by
        var before = FiledBytes(c);

        c = GiveRate(c, "Export Freight", 1800);

        Assert.Equal(["996511 111.10 0.00 0.00 0.00", "998313 1000.01 0.00 90.00 90.00"], Table12(G1(c)));
        Assert.Equal(
            [
                "nil 111.10", "3.1(a) 1000.01 i0.00 c90.00 s90.00", "3.1(b) 0.00 i0.00", "3.1(c) 111.10",
                "T17 1111.11 / 180.00 T4+T5 1111.11 / 180.00", "5R 0.00",
            ],
            Filed(c));
        Assert.Equal(before, FiledBytes(c));
        var (from, to) = Year(c);
        var nil = Assert.Single(GstAnnualComputation.Contributions(c, from, to, null, GstAnnualSection.OutwardNotTaxable)
            .GroupBy(x => x.Category));
        Assert.Equal((GstAnnualCategory.NilRated, 111.10m), (nil.Key, nil.Sum(x => x.Figures.Taxable.Amount)));
    }

    // ================================================================================ T2-248, the posted taxable value

    /// <summary>Beside a taxed ledger the posted rows decide, however the voucher was keyed: an intra-State sale, and an
    /// inter-State one with two taxed rates and an exempt ledger. The freight is given the rate of a posted group each time.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_posted_taxable_value_names_the_leg_that_bore_no_tax(bool twoRates)
    {
        var c = Seed().Company!;
        if (twoRates)
            Post(c, VoucherBaseType.Sales, "Surat Buyer",
                [("Consulting", 1_000.01m), ("Export Freight", 77.77m), ("Repairs", 500.05m), ("Tuition", 11.11m)],
                [("Consulting", 1800), ("Repairs", 1200)], 5);
        else
            Post(c, VoucherBaseType.Sales, "Pune Buyer", [("Consulting", 1_000.01m), ("Export Freight", 77.77m)], [("Consulting", 1800)], 5);
        c = SaveAndReload(c);
        var before = FiledBytes(c);

        c = GiveRate(c, "Export Freight", twoRates ? 1200 : 1800);

        if (twoRates)
        {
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
        else
        {
            Assert.Equal(["996511 77.77 0.00 0.00 0.00", "998313 1000.01 0.00 90.00 90.00"], Table12(G1(c)));
            Assert.Equal(
                [
                    "nil 77.77", "3.1(a) 1000.01 i0.00 c90.00 s90.00", "3.1(b) 0.00 i0.00", "3.1(c) 77.77",
                    "T17 1077.78 / 180.00 T4+T5 1077.78 / 180.00", "5R 0.00",
                ],
                Filed(c));
        }
        Assert.Equal(before, FiledBytes(c));
    }

    /// <summary>A credit note, linked under section 34 or not, still nets the freight out of the nil figure and takes none of
    /// the note's tax.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_credit_note_still_nets_the_service_that_bore_no_tax(bool linked)
    {
        var c = Seed().Company!;
        var sale = Post(c, VoucherBaseType.Sales, "Pune Buyer", [("Consulting", 1_000.01m), ("Export Freight", 77.77m)], [("Consulting", 1800)], 5);
        if (linked) LinkedNote(c, sale, "Pune Buyer", [("Consulting", 100.01m, 1800), ("Export Freight", 7.77m, 0)], 9);
        else Post(c, VoucherBaseType.CreditNote, "Pune Buyer", [("Consulting", 100.01m), ("Export Freight", 7.77m)], [("Consulting", 1800)], 9);
        c = SaveAndReload(c);
        var before = FiledBytes(c);

        c = GiveRate(c, "Export Freight", 1800);

        Assert.Equal(["996511 70.00 0.00 0.00 0.00", "998313 900.00 0.00 81.00 81.00"], Table12(G1(c)));
        Assert.Equal(["nil 70.00", "3.1(a) 900.00 i0.00 c81.00 s81.00", "3.1(b) 0.00 i0.00", "3.1(c) 70.00",
            "T17 970.00 / 162.00 T4+T5 970.00 / 162.00", "5R 0.00"], Filed(c));
        Assert.Equal(before, FiledBytes(c));
    }

    /// <summary>The inward side is the same accumulation: a service bought at 0% beside a taxed one, its ledger rated since,
    /// still takes none of the tax in GSTR-9 Table 18; and a purchase keyed on the invoice screen with that ledger alone is
    /// still in the table.</summary>
    [Fact]
    public void A_service_bought_at_zero_percent_and_rated_since_takes_no_tax_in_table_18()
    {
        var c = Seed().Company!;
        Post(c, VoucherBaseType.Purchase, "Nashik Vendor", [("Hired Consulting", 1_000.01m), ("Inward Freight", 77.77m)], [("Hired Consulting", 1800)], 5);
        Post(c, VoucherBaseType.Purchase, "Nashik Vendor", [("Inward Freight", 33.33m)], [], 6, accountingInvoice: true);
        c = SaveAndReload(c);
        Assert.Equal(["996511 111.10 0.00", "998313 1000.01 90.00"], Table18(c));

        c = GiveRate(c, "Inward Freight", 1800);

        Assert.Equal(["996511 111.10 0.00", "998313 1000.01 90.00"], Table18(c));
    }

    /// <summary>
    /// Two ledgers of the same value, one taxed and one not. Given a rate that is in no posted group (5% beside a posted 18%),
    /// the freight is the one that bore no tax. Given the posted rate itself, the posted rows cannot say which of the two it
    /// was: nothing is decided, and neither ledger is singled out (the limit IV-678 records).
    /// </summary>
    [Fact]
    public void Where_two_ledgers_could_each_be_the_untaxed_one_the_posted_rate_decides_or_nothing_does()
    {
        var c = Seed().Company!;
        Post(c, VoucherBaseType.Sales, "Pune Buyer", [("Consulting", 77.77m), ("Export Freight", 77.77m)], [("Consulting", 1800)], 5);
        c = SaveAndReload(c);
        Assert.Equal(["996511 77.77 0.00 0.00 0.00", "998313 77.77 0.00 7.00 7.00"], Table12(G1(c)));

        c = GiveRate(c, "Export Freight", 500);
        Assert.Equal(["996511 77.77 0.00 0.00 0.00", "998313 77.77 0.00 7.00 7.00"], Table12(G1(c)));

        c.FindLedgerByName("Export Freight")!.SalesPurchaseGst = Block("996511", 1800);
        c = SaveAndReload(c);
        var rows = G1(c).GetProperty("hsn").EnumerateArray().ToList();
        Assert.Equal(2, rows.Count);
        Assert.Equal(P(rows[0], "camt_paisa"), P(rows[1], "camt_paisa"));
        Assert.Equal(1400, rows.Sum(r => P(r, "camt_paisa") + P(r, "samt_paisa")));   // the posted tax, whole
    }

    // ================================================================================ T2-248, what the rule must not touch

    /// <summary>The mirror rule is narrow. Each document below is short of its rated ledgers by exactly one ledger, and in none
    /// of them is that ledger named: a reverse-charge tax row on the voucher, a ledger under reverse charge, a rated ledger on
    /// the side that reduces the document, a ledger with no rate anywhere (silence is not an exemption), and a document that
    /// posted no tax (that one is the other rule's). The first document is the control: the same shape with none of those,
    /// and its ledger IS named.</summary>
    [Fact]
    public void The_shortfall_rule_names_no_ledger_on_a_reverse_charge_document_or_the_reducing_side()
    {
        var c = Seed().Company!;
        c.AddLedger(new DomainLedger(Guid.NewGuid(), "Goods Transport", c.FindGroupByName("Sales Accounts")!.Id, Money.Zero, false)
        {
            SalesPurchaseGst = new StockItemGstDetails
            {
                HsnSac = "996791", Taxability = GstTaxability.Taxable, RateBasisPoints = 500, SupplyType = GstSupplyType.Services,
                ReverseChargeApplicable = true,
            },
        });
        var control = Post(c, VoucherBaseType.Sales, "Pune Buyer", [("Consulting", 1_000.01m), ("Repairs", 500.05m)], [("Consulting", 1800)], 2);
        var underReverseCharge = Post(c, VoucherBaseType.Sales, "Pune Buyer", [("Consulting", 1_000.01m), ("Goods Transport", 500.05m)],
            [("Consulting", 1800)], 3);
        var noTax = Post(c, VoucherBaseType.Sales, "Pune Buyer", [("Consulting", 2_222.23m)], [], 4);
        // Exactly what the Ledger master writes for GST Applicable + Services with the rate left blank, under a group and a
        // company that declare none: the walk is unresolved.
        c.AddLedger(new DomainLedger(Guid.NewGuid(), "Unrated Service", c.FindGroupByName("Sales Accounts")!.Id, Money.Zero, false)
        { SalesPurchaseGst = new StockItemGstDetails { HsnSac = "998399", Taxability = GstTaxability.Taxable, SupplyType = GstSupplyType.Services } });
        var noRateAnywhere = Post(c, VoucherBaseType.Sales, "Pune Buyer", [("Consulting", 1_000.01m), ("Unrated Service", 500.05m)],
            [("Consulting", 1800)], 7, number: 7);

        // A purchase with forward tax on one ledger and a reverse-charge pair for the other.
        var vendor = c.FindLedgerByName("Nashik Vendor")!;
        var gst = new GstService(c);
        var forward = gst.ComputeInvoiceTax([new GstService.TaxableLine(new Money(1_000.01m), 1800)], false, GstTaxDirection.Input);
        EntryLine ReverseCharge(EntryLine l) => new(l.LedgerId, l.Amount, l.Side,
            gst: new GstLineTax(l.Gst!.TaxHead, l.Gst.RateBasisPoints, l.Gst.TaxableValue, isReverseCharge: true));
        var pair = gst.ComputeInvoiceTax([new GstService.TaxableLine(new Money(500.05m), 1200)], false, GstTaxDirection.Input).TaxLines
            .Concat(gst.ComputeInvoiceTax([new GstService.TaxableLine(new Money(500.05m), 1200)], false, GstTaxDirection.Output).TaxLines)
            .Select(ReverseCharge);
        c.FindLedgerByName("Inward Freight")!.SalesPurchaseGst = Block("996511", 1200);
        var reverseChargeRow = new LedgerService(c).Post(new Voucher(
            Guid.NewGuid(), c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Purchase).Id, c.FinancialYearStart.AddDays(5),
            new List<EntryLine>
            {
                new(vendor.Id, new Money(1_500.06m + forward.TotalTax.Amount), DrCr.Credit),
                new(c.FindLedgerByName("Hired Consulting")!.Id, new Money(1_000.01m), DrCr.Debit),
                new(c.FindLedgerByName("Inward Freight")!.Id, new Money(500.05m), DrCr.Debit),
            }.Concat(forward.TaxLines).Concat(pair).ToList(), number: 5, partyId: vendor.Id));

        // A sale whose posted taxable value is short of its rated credit by exactly a rated DEBIT (consulting less twice it).
        var buyer = c.FindLedgerByName("Pune Buyer")!;
        var reduced = gst.ComputeInvoiceTax([new GstService.TaxableLine(new Money(984.47m), 1800)], false, GstTaxDirection.Output);
        var reducingSide = new LedgerService(c).Post(new Voucher(
            Guid.NewGuid(), c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Sales).Id, c.FinancialYearStart.AddDays(6),
            new List<EntryLine>
            {
                new(buyer.Id, new Money(992.24m + reduced.TotalTax.Amount), DrCr.Debit),
                new(c.FindLedgerByName("Fitting")!.Id, new Money(7.77m), DrCr.Debit),
                new(c.FindLedgerByName("Consulting")!.Id, new Money(1_000.01m), DrCr.Credit),
            }.Concat(reduced.TaxLines).ToList(), number: 6, partyId: buyer.Id));

        c = SaveAndReload(c);
        string[] Named(Voucher posted, decimal postedTaxable) => ItemInvoiceTaxSplit
            .ZeroRatedLegsWithoutStock(c, c.FindVoucher(posted.Id)!, postedTaxable).Select(l => l.Ledger.Name).ToArray();

        Assert.Equal(["Repairs"], Named(control, 1_000.01m));
        Assert.Empty(Named(underReverseCharge, 1_000.01m));
        Assert.Empty(Named(reverseChargeRow, 1_000.01m));
        Assert.Empty(Named(reducingSide, 984.47m));
        Assert.Empty(Named(noRateAnywhere, 1_000.01m));
        Assert.Empty(Named(noTax, 0m));
    }

    /// <summary>
    /// A document that posted NO tax is read by the flag it was posted with, and by nothing else. Keyed on the plain grid (no
    /// flag) an 18% ledger posted untaxed is in no table, as before. Posted from the invoice screen before the company's GST
    /// start, or with a ledger under reverse charge, the flag says nothing; and a ledger with no rate anywhere is in no table
    /// whatever screen posted it (silence is not an exemption). Only the invoice posted from that screen, under GST, is a
    /// nil-rated supply once its ledger is rated.
    /// </summary>
    [Fact]
    public void A_document_that_posted_no_tax_is_read_by_the_flag_it_was_posted_with()
    {
        var c = Seed().Company!;
        c.Gst!.ApplicableFrom = c.FinancialYearStart.AddDays(30);
        c.AddLedger(new DomainLedger(Guid.NewGuid(), "Goods Transport", c.FindGroupByName("Sales Accounts")!.Id, Money.Zero, false)
        {
            SalesPurchaseGst = new StockItemGstDetails
            {
                HsnSac = "996791", Taxability = GstTaxability.Taxable, RateBasisPoints = 500, SupplyType = GstSupplyType.Services,
                ReverseChargeApplicable = true,
            },
        });
        Post(c, VoucherBaseType.Sales, "Pune Buyer", [("Export Freight", 11.11m)], [], 5, accountingInvoice: true);    // before the GST start
        Post(c, VoucherBaseType.Sales, "Pune Buyer", [("Export Freight", 22.22m)], [], 40);                            // the plain grid
        Post(c, VoucherBaseType.Sales, "Pune Buyer", [("Export Freight", 33.33m)], [], 41, accountingInvoice: true);   // the invoice screen
        var reverse = Post(c, VoucherBaseType.Sales, "Pune Buyer", [("Export Freight", 44.44m), ("Goods Transport", 55.55m)], [], 42,
            accountingInvoice: true);
        c.AddLedger(new DomainLedger(Guid.NewGuid(), "Unrated Service", c.FindGroupByName("Sales Accounts")!.Id, Money.Zero, false)
        { SalesPurchaseGst = new StockItemGstDetails { HsnSac = "998399", Taxability = GstTaxability.Taxable, SupplyType = GstSupplyType.Services } });
        Post(c, VoucherBaseType.Sales, "Pune Buyer", [("Unrated Service", 66.67m)], [], 43, accountingInvoice: true);   // no rate anywhere
        c = SaveAndReload(c);
        Assert.Equal(["996511 66.66 0.00 0.00 0.00"], Table12(G1(c)));   // declared at 0%: all three plain ones are filed

        c = GiveRate(c, "Export Freight", 1800);

        Assert.Equal(["996511 33.33 0.00 0.00 0.00"], Table12(G1(c)));
        Assert.Equal(["nil 33.33", "3.1(a) 0.00 i0.00 c0.00 s0.00", "3.1(b) 0.00 i0.00", "3.1(c) 33.33"], Filed(c).Take(4));
        Assert.False(ItemInvoiceTaxSplit.BoreNoTaxWhenPosted(c, c.FindVoucher(reverse.Id)!, c.FindLedgerByName("Export Freight")!));
    }

    // ================================================================================ T2-250 (1), the IFF

    /// <summary>
    /// A quarterly filer's first quarter: an ordinary B2B invoice, an SEZ invoice on payment of IGST at two rates with an exempt
    /// part, an SEZ invoice under LUT and an export in April; an SEZ invoice under LUT in May and another in June. The IFF of
    /// each month is that month's GSTR-1 Table 4A and Table 6B, row for row, and the export is not on it. On main the IFF read
    /// the invoices that posted tax alone: April 2 invoices / 2,500.07, May none.
    /// </summary>
    [AvaloniaFact]
    public void The_IFF_lists_SEZ_invoices_with_and_without_payment_and_foots_with_tables_4A_and_6B()
    {
        var c = Seed(GstReturnPeriodicity.Quarterly).Company!;
        Post(c, VoucherBaseType.Sales, "Pune Buyer", [("Consulting", 1_000.01m)], [("Consulting", 1800)], 2);                     // 1
        Post(c, VoucherBaseType.Sales, "Chennai Sez Unit", [("Consulting", 1_000.01m), ("Repairs", 500.05m), ("Tuition", 11.11m)],
            [("Consulting", 1800), ("Repairs", 1200)], 3);                                                                        // 2
        Post(c, VoucherBaseType.Sales, "Chennai Sez Unit", [("Consulting", 4_444.44m)], [], 4);                                   // 3
        Post(c, VoucherBaseType.Sales, "Dubai Buyer", [("Consulting", 5_555.55m)], [("Consulting", 1800)], 5);                    // 4
        Post(c, VoucherBaseType.Sales, "Chennai Sez Unit", [("Repairs", 333.33m)], [], 35);                                       // 5, May
        Post(c, VoucherBaseType.Sales, "Chennai Sez Unit", [("Consulting", 222.22m)], [], 65);                                    // 6, June
        c = SaveAndReload(c);

        var quarter = GstQrmp.Build(c, Year(c).From, Year(c).To).Quarters[0];
        static string Sez(Gstr1ZeroRatedRow z) =>
            $"{z.PartyName} no {z.InvoiceNumber} {(z.WithPayment ? "WP" : "WOP")} @{z.RateBasisPoints}"
            + $" {z.TaxableValue.Amount.ToString("0.00", CultureInfo.InvariantCulture)} i{z.Igst.Amount.ToString("0.00", CultureInfo.InvariantCulture)}";
        foreach (var (iff, invoices, taxablePaisa) in new[] { (quarter.Month1Iff, 3, 695_562L), (quarter.Month2Iff, 1, 33_333L) })
        {
            var g1 = G1(c, (iff.From, iff.To));   // the month's own GSTR-1, as emitted
            Assert.Equal(Table6(g1, "tbl6b_sez").OrderBy(x => x, StringComparer.Ordinal),
                iff.Sez.Select(Sez).OrderBy(x => x, StringComparer.Ordinal));
            Assert.Equal(g1.GetProperty("b2b").EnumerateArray().Select(b => b.GetProperty("inum").GetString()),
                iff.B2B.Select(b => b.InvoiceNumber));
            Assert.Equal(invoices, iff.InvoiceCount);
            Assert.Equal(taxablePaisa, (long)(iff.TaxableValue.Amount * 100m));
            Assert.Equal(taxablePaisa,
                g1.GetProperty("b2b").EnumerateArray().Sum(b => P(b, "txval_paisa"))
                + g1.GetProperty("tbl6b_sez").EnumerateArray().Sum(z => P(z, "txval_paisa")));
        }
        Assert.Equal(
            [
                "Chennai Sez Unit no 2 WP @0 11.11 i0.00", "Chennai Sez Unit no 2 WP @1200 500.05 i60.01",
                "Chennai Sez Unit no 2 WP @1800 1000.01 i180.00", "Chennai Sez Unit no 3 WOP @0 4444.44 i0.00",
            ],
            quarter.Month1Iff.Sez.Select(Sez).OrderBy(x => x, StringComparer.Ordinal));
        Assert.DoesNotContain(quarter.Month1Iff.Sez, z => z.PartyName == "Dubai Buyer");
        // The third month is the residual: no invoice of the quarter is on two lists or on none.
        Assert.Empty(quarter.QuarterlyResidualB2B);
        Assert.Equal(["Chennai Sez Unit no 6 WOP @0 222.22 i0.00"], quarter.QuarterlyResidualSez.Select(Sez));

        // The screen, reached by keys (Alt+G, QRMP / IFF, Enter): the month, its invoices and its taxable value.
        var months = OnScreenByKeys("QRMP / IFF", (_, vm) =>
        {
            Assert.Equal(ReportKind.QrmpIffCadence, vm.Reports!.Kind);
            return vm.Reports.PayrollRows.Select(r => r.Cells.Select(x => x.Text).ToArray())
                .Where(cells => cells.Length > 4 && cells[1] is "Apr 2025" or "May 2025" && cells[4] == "Within cap")
                .Select(cells => $"{cells[1]}|{cells[2]}|{cells[3]}").ToArray();
        });
        Assert.Equal(["Apr 2025|3|6,955.62", "May 2025|1|333.33"], months);
    }

    // ================================================================================ T2-250 (2), Table 9A

    /// <summary>
    /// Five invoices filed in April 2025 and restated in April 2026 under the same numbers: an SEZ invoice under LUT, an export
    /// on payment with an exempt part, an export of goods without payment, an SEZ invoice on payment, and an ordinary B2B
    /// invoice. All five are in the Table 9A of 2026-27, the two exports as EXPA, and each revised figure is what that year's
    /// GSTR-1 files for the invoice in Table 4A, 6A or 6B. On main only the two that posted tax to a GSTIN were listed (9 and
    /// 505), and the screen offered no year after the first, so it could show no row at all. The SEZ invoices are numbered 10
    /// and 9 in date order, so the table's order by number is read too.
    /// </summary>
    [AvaloniaFact]
    public void Table_9A_amends_SEZ_and_export_invoices_and_foots_with_tables_6A_and_6B()
    {
        var c = Seed().Company!;
        foreach (var (day, sez, consulting, export, pump, sezPaid, b2b) in new[]
                 {
                     (5, 4_444.44m, 5_555.55m, 11.11m, 2_222.23m, 1_000.01m, 1_000.01m),
                     (370, 4_555.55m, 5_666.66m, 11.11m, 2_333.34m, 1_100.01m, 1_200.01m),
                 })
        {
            Post(c, VoucherBaseType.Sales, "Chennai Sez Unit", [("Consulting", sez)], [], day, number: 10);
            Post(c, VoucherBaseType.Sales, "Dubai Buyer", [("Consulting", consulting), ("Tuition", export)], [("Consulting", 1800)], day + 1, number: 502);
            Post(c, VoucherBaseType.Sales, "Dubai Buyer", [], [], day + 2, [("Pump", 1m, pump)], number: 503);
            Post(c, VoucherBaseType.Sales, "Chennai Sez Unit", [("Consulting", sezPaid)], [("Consulting", 1800)], day + 3, number: 9);
            Post(c, VoucherBaseType.Sales, "Pune Buyer", [("Consulting", b2b)], [("Consulting", 1800)], day + 4, number: 505);
        }
        var sezGstin = c.FindLedgerByName("Chennai Sez Unit")!.PartyGst!.Gstin;
        var puneGstin = c.FindLedgerByName("Pune Buyer")!.PartyGst!.Gstin;
        c = SaveAndReload(c);
        var (from, to) = (Year(c).From.AddYears(1), Year(c).To.AddYears(1));   // 2026-27, the year of the restatements

        var amendments = Gstr1Amendments.Build(c, from, to);
        static string M(Money m) => m.Amount.ToString("0.00", CultureInfo.InvariantCulture);
        Assert.Equal(
            [
                $"B2BA {puneGstin} 505: 1000.01 / 180.00 -> 1200.01 / i0.00 c108.00 s108.00",
                $"B2BA {sezGstin} 9: 1000.01 / 180.00 -> 1100.01 / i198.00 c0.00 s0.00",
                $"B2BA {sezGstin} 10: 4444.44 / 0.00 -> 4555.55 / i0.00 c0.00 s0.00",
                "EXPA Dubai Buyer 502: 5566.66 / 1000.00 -> 5677.77 / i1020.00 c0.00 s0.00",
                "EXPA Dubai Buyer 503: 2222.23 / 0.00 -> 2333.34 / i0.00 c0.00 s0.00",
            ],
            amendments.Table9A.Select(r =>
                $"{r.SectionCode} {r.OriginalPartyGstin ?? r.PartyName} {r.OriginalDocNumber}: {M(r.OriginalTaxableValue)} / {M(r.OriginalTax)}"
                + $" -> {M(r.RevisedTaxableValue)} / i{M(r.RevisedIgst)} c{M(r.RevisedCgst)} s{M(r.RevisedSgst)}"));
        Assert.All(amendments.Table9A, r => Assert.Equal("9A", r.FormTable));

        // Each revised figure is the year's GSTR-1 for that invoice, read off the emitted file.
        var g1 = G1(c, (from, to));
        foreach (var row in amendments.Table9A)
        {
            var sections = row.SectionCode == "EXPA" ? new[] { "tbl6a_exports" } : ["b2b", "tbl6b_sez"];
            var filed = sections.SelectMany(k => g1.GetProperty(k).EnumerateArray())
                .Where(r => r.GetProperty("inum").GetString() == row.OriginalDocNumber).ToList();
            Assert.NotEmpty(filed);
            Assert.Equal(filed.Sum(r => P(r, "txval_paisa")), (long)(row.RevisedTaxableValue.Amount * 100m));
            Assert.Equal(filed.Sum(r => P(r, "iamt_paisa")), (long)(row.RevisedIgst.Amount * 100m));
        }
        var advisory = Gstr3bCorrectionAdvisory.Build(c, from, to);
        Assert.Equal((5, 74.00m, 633.33m),
            (advisory.CorrectionCount, advisory.PriorPeriodCorrectionTax.Amount, advisory.PriorPeriodCorrectionTaxable.Amount));

        // The screen, reached by keys (Alt+G, GST Amendments, Enter), on the year 2026-27 of its Financial Year box: the
        // realised rows of the Table 9A grid, and its export.
        var (grid, exported, status) = OnScreenByKeys("GST Amendments", (w, vm) =>
        {
            var page = vm.GstAmendmentsReport!;
            Assert.Equal(["2026-27", "2025-26", "2024-25", "2023-24"], page.FinancialYears.Select(y => y.Label));
            Assert.Equal("2025-26", page.SelectedYear!.Label);   // it opens where it always did
            Assert.Empty(page.Table9A);
            var years = w.GetVisualDescendants().OfType<ComboBox>().Single(b => ReferenceEquals(b.ItemsSource, page.FinancialYears));
            years.SelectedItem = page.FinancialYears[0];
            KdKeys.Pump(w);
            Assert.Equal("2026-27", page.SelectedYear!.Label);
            var cells = w.GetVisualDescendants().OfType<TextBlock>().Where(t => t.DataContext is Gstr1Amend9ARowVm)
                .GroupBy(t => (Gstr1Amend9ARowVm)t.DataContext!)
                .Select(g => string.Join("|", g.Select(t => t.Text).Where((_, i) => i != 2))).ToArray();
            var sheet = page.ToMasterListSnapshot().Rows.Where(r => r[0].StartsWith("9A", StringComparison.Ordinal))
                .Select(r => $"{r[0]}|{r[1]}|{r[2]}|{r[6]}").ToArray();
            return (cells, sheet, page.StatusText);
        });
        Assert.Equal(
            [
                $"{puneGstin}|505|1,000.01|1,200.01|200.00|36.00",
                $"{sezGstin}|9|1,000.01|1,100.01|100.00|18.00",
                $"{sezGstin}|10|4,444.44|4,555.55|111.11|0.00",
                "Dubai Buyer|502|5,566.66|5,677.77|111.11|20.00",
                "Dubai Buyer|503|2,222.23|2,333.34|111.11|0.00",
            ],
            grid);
        Assert.Equal(
            [
                $"9A|{puneGstin}|505|1,200.01", $"9A|{sezGstin}|9|1,100.01", $"9A|{sezGstin}|10|4,555.55",
                "9A (EXPA)|Dubai Buyer|502|5,677.77", "9A (EXPA)|Dubai Buyer|503|2,333.34",
            ],
            exported);
        Assert.StartsWith("Table 9A: 3 amended B2B, 2 amended exports (advisory)", status);
    }
}
