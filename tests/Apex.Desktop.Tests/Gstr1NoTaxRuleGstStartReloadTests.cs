using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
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
/// <b>Wave 21 track rc, review fix (T2-248; IV-679).</b> The rule that reads a document which posted no tax by its
/// accounting-invoice flag rests on one premise: the invoice screen prices every rated ledger. That holds only while GST
/// is on (and the dealer is Regular). The reviewed head guarded the other case on <c>GstConfig.ApplicableFrom</c>, which
/// only an imported book records: the GST screen has no field for it. So a company that keyed accounting invoices before
/// turning GST on had every one of them filed as a nil-rated supply once its ledger was rated. Where no start is
/// recorded the rule now takes the date of the earliest document that posted a forward tax row.
/// <para>Every book here leaves <c>ApplicableFrom</c> unrecorded, as the product does. Every invoice is keyed on the real
/// window (Ctrl+H to the Accounting Invoice, Ctrl+A), and every figure is read off the emitted JSON of a book reloaded
/// through a fresh <see cref="CompanyStorage"/>. The one reverse-charge bill (the third test) is posted through
/// <c>RcmService</c> and <c>LedgerService</c>, not keyed.</para>
/// </summary>
public sealed class Gstr1NoTaxRuleGstStartReloadTests : IDisposable
{
    private const string Book = "Gst Start Co";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ApexRcRev21_" + Guid.NewGuid().ToString("N"));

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

    private static StockItemGstDetails Service(string sac, int rate) =>
        new() { HsnSac = sac, Taxability = GstTaxability.Taxable, RateBasisPoints = rate, SupplyType = GstSupplyType.Services };

    /// <summary>GST turned on exactly as the GST screen leaves it: no applicable-from date.</summary>
    private static void TurnGstOn(Company c) => new GstService(c).EnableGst(new GstConfig
    {
        HomeStateCode = "29", Gstin = GstinFor("29", "AAPFU0939F"), RegistrationType = GstRegistrationType.Regular,
    });

    private static PartyGstDetails Registered() => new()
    {
        RegistrationType = GstRegistrationType.Regular, Gstin = GstinFor("29", "AAACR5055K"), StateCode = "29",
    };

    private MainWindowViewModel NewBook(Action<Company> masters)
    {
        var storage = new CompanyStorage(_dir);
        var vm = new MainWindowViewModel(storage) { NewCompanyName = Book };
        vm.CreateCompany();
        var c = vm.Company!;
        c.FinancialYearStart = c.BooksBeginFrom = new DateOnly(2025, 4, 1);
        masters(c);
        storage.Save(c);
        return vm;
    }

    private static void AddLedger(Company c, string name, string group, StockItemGstDetails? block = null, PartyGstDetails? party = null) =>
        c.AddLedger(new DomainLedger(Guid.NewGuid(), name, c.FindGroupByName(group)!.Id, Money.Zero, false)
        { SalesPurchaseGst = block, PartyGst = party });

    private Company Reload()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var fresh = new CompanyStorage(_dir);
        return fresh.Load(fresh.ListCompanies().Single(e => e.Name == Book));
    }

    private Company SaveAndReload(Company c)
    {
        new CompanyStorage(_dir).Save(c);
        return Reload();
    }

    /// <summary>Opens the saved book in a fresh shell (bounded walk of the company list).</summary>
    private MainWindowViewModel Open()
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
        return vm;
    }

    /// <summary>Keys one Sales accounting invoice on the real window: Ctrl+H to the mode, Ctrl+A to accept.</summary>
    private static void KeyAccountingInvoice(
        MainWindowViewModel vm, DateOnly date, string party, params (string Ledger, string Amount)[] legs)
    {
        var w = new MainWindow { DataContext = vm, Width = 1440, Height = 900 };
        try
        {
            w.Show();
            vm.ShowGateway();
            KdKeys.Pump(w);
            vm.OpenVoucher(vm.Company!.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Sales && t.IsActive));
            KdKeys.Pump(w);
            var e = vm.VoucherEntry!;
            for (var i = 0; i < 3 && !e.IsAccountingInvoice; i++) KdKeys.Press(w, PhysicalKey.H, RawInputModifiers.Control);
            Assert.True(e.IsAccountingInvoice);
            e.Date = date;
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
        }
        finally { w.Close(); }
    }

    private static (DateOnly From, DateOnly To) Year(Company c) =>
        (c.FinancialYearStart, c.FinancialYearStart.AddYears(1).AddDays(-1));

    private static string R(long paisa) => (paisa / 100m).ToString("0.00", CultureInfo.InvariantCulture);

    private static long P(JsonElement e, string key) => e.TryGetProperty(key, out var p) ? p.GetInt64() : 0L;

    /// <summary>GSTR-1 Table 12 as emitted ("sac value cgst sgst"), the nil figure, and GSTR-3B 3.1(a) and 3.1(c).</summary>
    private static string[] Filed(Company c)
    {
        var (from, to) = Year(c);
        var g1 = JsonDocument.Parse(GstReturnJson.Gstr1(c, from, to)).RootElement;
        var b = JsonDocument.Parse(GstReturnJson.Gstr3b(c, from, to)).RootElement;
        return g1.GetProperty("hsn").EnumerateArray().Select(h =>
                $"T12 {h.GetProperty("hsn_sac").GetString()} {R(P(h, "txval_paisa"))} {R(P(h, "camt_paisa"))} {R(P(h, "samt_paisa"))}")
            .Append($"nil {R(P(g1, "nil_exempt_nongst_paisa"))}")
            .Append($"3.1(a) {R(P(b, "tbl3_1a_txval_paisa"))}")
            .Append($"3.1(c) {R(P(b, "tbl3_1c_nil_exempt_nongst_paisa"))}")
            .ToArray();
    }

    private static string[] FiledBytes(Company c)
    {
        var (from, to) = Year(c);
        return new[]
        {
            GstReturnJson.Gstr1(c, from, to), GstReturnJson.Gstr3b(c, from, to), GstReturnJson.Gstr9(c, from, to),
            GstReturnJson.Gstr9c(c, from, to),
        }.Select(System.Text.Encoding.UTF8.GetString).ToArray();
    }

    /// <summary>
    /// A company with GST off keys an accounting invoice of Advisory Fees 4,321.09 on 5 April. GST is then turned on, the
    /// ledger is given SAC 998311 at 18%, and an invoice of 1,000.01 is keyed on 20 April, which the screen now taxes. The
    /// April 5 invoice was supplied before the book charged GST: it is in no GST table. On the reviewed head it was filed
    /// as a nil-rated supply (Table 12 at rate 0, nil 4,321.09, 3.1(c) 4,321.09).
    /// </summary>
    [AvaloniaFact]
    public void An_accounting_invoice_keyed_before_gst_was_turned_on_is_not_a_nil_rated_supply()
    {
        var vm = NewBook(c =>
        {
            AddLedger(c, "Advisory Fees", "Sales Accounts");
            AddLedger(c, "Mysuru Buyer", "Sundry Debtors");
        });
        KeyAccountingInvoice(vm, new DateOnly(2025, 4, 5), "Mysuru Buyer", ("Advisory Fees", "4321.09"));

        var c = Reload();
        var early = Assert.Single(c.Vouchers);
        Assert.True(early.IsAccountingInvoice);
        Assert.DoesNotContain(early.Lines, l => l.Gst is not null);   // GST was off: the screen priced nothing
        TurnGstOn(c);
        c.FindLedgerByName("Advisory Fees")!.SalesPurchaseGst = Service("998311", 1800);
        c.FindLedgerByName("Mysuru Buyer")!.PartyGst = Registered();
        new CompanyStorage(_dir).Save(c);

        KeyAccountingInvoice(Open(), new DateOnly(2025, 4, 20), "Mysuru Buyer", ("Advisory Fees", "1000.01"));

        c = Reload();
        Assert.Null(c.Gst!.ApplicableFrom);   // the premise: nothing in the product records this date
        Assert.Equal(2, c.Vouchers.Count);
        Assert.Equal(["T12 998311 1000.01 90.00 90.00", "nil 0.00", "3.1(a) 1000.01", "3.1(c) 0.00"], Filed(c));
    }

    /// <summary>
    /// The fix still reaches a book made in the product, whose GST start is never recorded. Audit Fees 2,345.67 at 18% with
    /// Courier Recovered 123.45 at 0%, and an invoice of the courier ledger alone for 66.66, both keyed on the same day; the
    /// courier ledger is then given 18%. The taxed invoice is the posted proof that GST was being charged that day, so the
    /// 66.66 is still a nil-rated supply and no byte of GSTR-1, GSTR-3B, GSTR-9 or GSTR-9C moves. A second taxed invoice is
    /// keyed on a later day, so it is the EARLIEST taxed document that is read, not any one of them.
    /// </summary>
    [AvaloniaFact]
    public void A_zero_percent_invoice_keeps_its_place_in_a_book_whose_gst_start_was_never_recorded()
    {
        var vm = NewBook(c =>
        {
            TurnGstOn(c);
            AddLedger(c, "Audit Fees", "Sales Accounts", Service("998221", 1800));
            AddLedger(c, "Courier Recovered", "Sales Accounts", Service("996812", 0));
            AddLedger(c, "Mysuru Buyer", "Sundry Debtors", party: Registered());
        });
        var day = new DateOnly(2025, 4, 7);
        KeyAccountingInvoice(vm, day, "Mysuru Buyer", ("Audit Fees", "2345.67"), ("Courier Recovered", "123.45"));
        KeyAccountingInvoice(Open(), day, "Mysuru Buyer", ("Courier Recovered", "66.66"));
        KeyAccountingInvoice(Open(), day.AddDays(13), "Mysuru Buyer", ("Audit Fees", "100.00"));

        var c = Reload();
        Assert.Null(c.Gst!.ApplicableFrom);
        Assert.Equal(3, c.Vouchers.Count);
        Assert.All(c.Vouchers, v => Assert.True(v.IsAccountingInvoice));
        Assert.Equal([day, day, day.AddDays(13)], c.Vouchers.Select(v => v.Date).OrderBy(d => d));
        string[] expected =
            ["T12 996812 190.11 0.00 0.00", "T12 998221 2445.67 220.11 220.11", "nil 190.11", "3.1(a) 2445.67", "3.1(c) 190.11"];
        Assert.Equal(expected, Filed(c));
        var before = FiledBytes(c);

        c.FindLedgerByName("Courier Recovered")!.SalesPurchaseGst = Service("996812", 1800);
        c = SaveAndReload(c);
        Assert.Equal(1800, c.FindLedgerByName("Courier Recovered")!.SalesPurchaseGst!.RateBasisPoints);

        Assert.Equal(expected, Filed(c));
        Assert.Equal(before, FiledBytes(c));
    }

    /// <summary>
    /// Wave 21 verifier: the proof is a FORWARD tax row, not any GST row. A Composition dealer posts no forward row, but it
    /// does post its own liability under reverse charge. An advocate's bill of 10,000.00 is booked on 2 April with that
    /// pair; an accounting invoice of Audit Fees 5,000.05 is keyed on 5 April, which the screen does not price for a
    /// Composition dealer; the dealer is then made Regular. The reverse-charge pair does not show the invoice screen
    /// pricing, so the 5 April invoice is in no GST table, as before this track. Reading any GST row as the proof left
    /// the two tests above green and filed it as a nil-rated supply of 5,000.05.
    /// </summary>
    [AvaloniaFact]
    public void A_reverse_charge_pair_is_no_proof_that_the_invoice_screen_was_pricing()
    {
        var billed = new DateOnly(2025, 4, 2);
        var vm = NewBook(c =>
        {
            var gst = new GstService(c);
            gst.EnableGst(new GstConfig
            {
                HomeStateCode = "29", Gstin = GstinFor("29", "AAPFU0939F"), RegistrationType = GstRegistrationType.Composition,
                CompositionSubType = CompositionSubType.ServiceProvider,
            });
            gst.SeedAdvancedGst();
            AddLedger(c, "Audit Fees", "Sales Accounts", Service("998221", 1800));
            AddLedger(c, "Mysuru Buyer", "Sundry Debtors", party: Registered());
            AddLedger(c, "Legal Fees", "Indirect Expenses", new StockItemGstDetails
            {
                HsnSac = "998212", Taxability = GstTaxability.Taxable, RateBasisPoints = 1800, SupplyType = GstSupplyType.Services,
                ReverseChargeApplicable = true, RcmCategoryId = c.Gst!.RcmCategories.First(x => x.SupplyNature == "Legal").Id,
            });
            AddLedger(c, "Hubli Advocate", "Sundry Creditors", party: new PartyGstDetails
            {
                RegistrationType = GstRegistrationType.Regular, Gstin = GstinFor("29", "AAECS1206D"), StateCode = "29",
                IsBodyCorporate = true,
            });
            var fees = c.FindLedgerByName("Legal Fees")!;
            var advocate = c.FindLedgerByName("Hubli Advocate")!;
            var value = new Money(10_000.00m);
            var pair = new RcmService(c).BuildReverseCharge(value, null, fees, advocate.PartyGst, billed, RcmService.SupplyKind.Domestic);
            Assert.True(pair.Applies);
            new LedgerService(c).Post(new Voucher(
                Guid.NewGuid(), c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Purchase).Id, billed,
                new[] { new EntryLine(fees.Id, value, DrCr.Debit), new EntryLine(advocate.Id, value, DrCr.Credit) }
                    .Concat(pair.Lines).ToArray(),
                number: 1, partyId: advocate.Id));
        });
        KeyAccountingInvoice(vm, new DateOnly(2025, 4, 5), "Mysuru Buyer", ("Audit Fees", "5000.05"));

        var c = Reload();
        Assert.Null(c.Gst!.ApplicableFrom);
        Assert.Equal(2, c.Vouchers.Count);
        var bill = c.Vouchers.Single(v => v.Date == billed);
        Assert.Contains(bill.Lines, l => l.Gst is { IsReverseCharge: true });        // the dealer's own liability is posted
        Assert.DoesNotContain(bill.Lines, l => l.Gst is { IsReverseCharge: false });   // and no forward row with it
        var invoice = c.Vouchers.Single(v => v.Date != billed);
        Assert.True(invoice.IsAccountingInvoice);
        Assert.DoesNotContain(invoice.Lines, l => l.Gst is not null);                 // Composition: the screen priced nothing

        c.Gst.RegistrationType = GstRegistrationType.Regular;
        c.Gst.CompositionSubType = null;
        new GstService(c).EnableGst(c.Gst);   // what accepting the GST screen runs: the six tax ledgers now exist
        c = SaveAndReload(c);
        Assert.Equal(GstRegistrationType.Regular, c.Gst!.RegistrationType);

        Assert.Equal(["nil 0.00", "3.1(a) 0.00", "3.1(c) 0.00"], Filed(c));
    }
}
