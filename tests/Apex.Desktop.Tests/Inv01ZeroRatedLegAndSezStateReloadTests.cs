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
/// <b>Wave 21 track rb — T2-244 and T2-247 (census 6.14, 6.21): the INV-01 file of an accounting invoice that carries a
/// service taxable at 0%, and of a supply to an SEZ unit.</b> Every figure is read off the bytes of the file Ctrl+A writes
/// on Generate e-Invoice, or off <see cref="EInvoiceJson.BuildInv01"/>, over a book RELOADED through a fresh
/// <see cref="CompanyStorage"/>.
///
/// <para><b>T2-244.</b> Consulting 1,000.01 at 18% with freight 77.77 declared 0%, to a Surat buyer. Before, the file gave
/// the freight <c>GstRt</c> 18 and IGST 12.99 out of the consulting's 180.00, stated the two lines at 927.85 and 72.16, and
/// <c>TotInvVal</c> 1,180.01 against a party debit of 1,257.78. NIC, einv-apisandbox.nic.in/version1.03/generate-irn.html
/// (read by content 2026-12-25): "IGST Value of Item = Taxable Value of Item X GST Rate, if inter-state", "Total Taxable
/// Value = Taxable Value of all Items", "Total Invoice Value = Sum of All Total Value of Items - Invoice Discount + Invoice
/// Other charges + Round-off amount".</para>
///
/// <para><b>T2-247.</b> The same page: "First two digits of the Supplier / Recipient GSTIN should match with the state code
/// passed in the Supplier / Recipient details accordingly except if supply type is exports wherein Recipient state code will
/// be 96." and "In case of Exports and SEZ, the supply is always Interstate". <c>Pos</c> is described "State code of Place of
/// supply. If POS lies outside the country, the code shall be 96." Vendor, help.tallysolutions.com/e-invoice-faq/ (last
/// updated December 23, 2026), the field table: <c>BuyerDtls.Pos</c> is "Code of state selected in Place of Supply field in
/// the Supplimentary subform" and <c>BuyerDtls.Stcd</c> "Code of the state selected for the buyer". Before, an SEZ buyer's
/// file stated 96 for both beside its own GSTIN.</para>
/// </summary>
public sealed class Inv01ZeroRatedLegAndSezStateReloadTests : IDisposable
{
    private const string Book = "Zero Leg Invoice Co";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ApexInvZero_" + Guid.NewGuid().ToString("N"));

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
            EInvoicingEnabled = true, EInvoiceApplicableFrom = c.FinancialYearStart,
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
        void Add(string name, string group, StockItemGstDetails? block = null, PartyGstDetails? party = null) =>
            c.AddLedger(new DomainLedger(Guid.NewGuid(), name, c.FindGroupByName(group)!.Id, Money.Zero, false)
            { SalesPurchaseGst = block, PartyGst = party });
        Add("Sales", "Sales Accounts");
        Add("Plain Sales", "Sales Accounts");
        Add("Consulting", "Sales Accounts", Block("998313", 1800));
        Add("Repairs", "Sales Accounts", Block("998719", 1200));
        Add("Export Freight", "Sales Accounts", Block("996511", 0));
        Add("Courier", "Sales Accounts", Block("996812", 0));
        Add("Fitting", "Indirect Incomes", Block("995461", 1800));
        Add("Tuition", "Sales Accounts", Block("999293", null, GstTaxability.Exempt));
        Add("Pune Buyer", "Sundry Debtors", party: Regular("27", "AAACR5055K"));
        Add("Surat Buyer", "Sundry Debtors", party: Regular("24", "AAACC1206D"));
        Add("Chennai Sez Unit", "Sundry Debtors", party: Regular("33", "AABCS1429B", GstPartyType.Sez));
        Add("Pune Sez Unit", "Sundry Debtors", party: Regular("27", "AAACP1234K", GstPartyType.Sez));
        Add("Delhi Deemed Buyer", "Sundry Debtors", party: Regular("07", "AAACD4321K", GstPartyType.DeemedExport));
        Add("Dubai Buyer", "Sundry Debtors",
            party: new PartyGstDetails { RegistrationType = GstRegistrationType.Unregistered, StateCode = "96" });
        storage.Save(c);
        return vm;
    }

    private Company SaveAndReload(Company c)
    {
        new CompanyStorage(_dir).Save(c);
        return Reload(out _);
    }

    private Company Reload(out CompanyStorage storage)
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        storage = new CompanyStorage(_dir);
        return storage.Load(storage.ListCompanies().Single(e => e.Name == Book));
    }

    /// <summary>Posts one outward document. A name in <paramref name="taxedAs"/> is taxed at that rate; every other bears none.
    /// <paramref name="inter"/> is the routing the tax is computed by; left out, it is the application's own routing of the
    /// party.</summary>
    private static Voucher Post(
        Company c, VoucherBaseType type, string party, (string Name, decimal Value)[] services,
        (string Name, int Rate)[] taxedAs, int day, (string Item, decimal Qty, decimal Rate)[]? items = null, bool? inter = null)
    {
        items ??= [];
        var buyer = c.FindLedgerByName(party)!;
        var plus = type is VoucherBaseType.Sales or VoucherBaseType.DebitNote ? DrCr.Credit : DrCr.Debit;
        var minus = plus == DrCr.Credit ? DrCr.Debit : DrCr.Credit;
        var values = items.Select(i => (Name: i.Item, Value: i.Qty * i.Rate)).Concat(services).ToList();
        var tax = new GstService(c).ComputeInvoiceTax(
            taxedAs.Select(t => new GstService.TaxableLine(new Money(values.Single(v => v.Name == t.Name).Value), t.Rate)).ToArray(),
            inter ?? GstReportSupport.RoutingOf(c, buyer.PartyGst, null) ?? false, GstTaxDirection.Output,
            reverseSides: VoucherEffects.IsReturnNote(type));
        var lines = new List<EntryLine> { new(buyer.Id, new Money(values.Sum(v => v.Value) + tax.TotalTax.Amount), minus) };
        if (items.Length > 0) lines.Add(new(c.FindLedgerByName("Sales")!.Id, new Money(items.Sum(i => i.Qty * i.Rate)), plus));
        lines.AddRange(services.Select(s => new EntryLine(c.FindLedgerByName(s.Name)!.Id, new Money(s.Value), plus)));
        lines.AddRange(tax.TaxLines);
        return new LedgerService(c).Post(new Voucher(Guid.NewGuid(), c.VoucherTypes.First(t => t.BaseType == type).Id,
            c.FinancialYearStart.AddDays(day), lines, number: c.Vouchers.Count + 1, partyId: buyer.Id,
            inventoryLines: items.Length == 0 ? null : items.Select(i => new VoucherInventoryLine(
                c.StockItems.Single(s => s.Name == i.Item).Id, c.MainLocation!.Id, i.Qty, new Money(i.Rate),
                direction: StockDirection.Outward)).ToArray(),
            // As the Accounting Invoice screen stamps it: no stock, and every value ledger declares a GST block.
            isAccountingInvoice: items.Length == 0 && services.All(s => c.FindLedgerByName(s.Name)!.SalesPurchaseGst is not null)));
    }

    // ---------------------------------------------------------------------------------------------- reading the file

    private static string M(decimal d) => d.ToString("0.00", CultureInfo.InvariantCulture);

    private static string Text(byte[] bytes) => Encoding.UTF8.GetString(bytes).Replace("\r\n", "\n");

    /// <summary>The item lines of an INV-01: "sl hsn Y|N ass @rate i c s tot".</summary>
    private static string[] Lines(JsonElement inv) => inv.GetProperty("ItemList").EnumerateArray().Select(i =>
        $"{i.GetProperty("SlNo").GetString()} {i.GetProperty("HsnCd").GetString()} {i.GetProperty("IsServc").GetString()}"
        + $" {M(i.GetProperty("AssAmt").GetDecimal())} @{i.GetProperty("GstRt").GetDecimal().ToString("0.##", CultureInfo.InvariantCulture)}"
        + $" i{M(i.GetProperty("IgstAmt").GetDecimal())} c{M(i.GetProperty("CgstAmt").GetDecimal())}"
        + $" s{M(i.GetProperty("SgstAmt").GetDecimal())} tot {M(i.GetProperty("TotItemVal").GetDecimal())}").ToArray();

    /// <summary>"AssVal i c s TotInvVal".</summary>
    private static string Totals(JsonElement inv)
    {
        var v = inv.GetProperty("ValDtls");
        return $"{M(v.GetProperty("AssVal").GetDecimal())} i{M(v.GetProperty("IgstVal").GetDecimal())}"
            + $" c{M(v.GetProperty("CgstVal").GetDecimal())} s{M(v.GetProperty("SgstVal").GetDecimal())}"
            + $" tot {M(v.GetProperty("TotInvVal").GetDecimal())}";
    }

    /// <summary>"SupTyp gstin pos stcd".</summary>
    private static string Buyer(JsonElement inv)
    {
        var b = inv.GetProperty("BuyerDtls");
        return $"{inv.GetProperty("TranDtls").GetProperty("SupTyp").GetString()} {b.GetProperty("Gstin").GetString()}"
            + $" {b.GetProperty("Pos").GetString()} {b.GetProperty("Stcd").GetString()}";
    }

    private static JsonElement Inv(Company c, Voucher v) => JsonDocument.Parse(EInvoiceJson.BuildInv01(c, v)).RootElement;

    /// <summary>The INV-01 lines as GSTR-1 Table 12 states a row: "hsn value igst cgst sgst", summed by code and rate.</summary>
    private static string[] AsTable12(JsonElement inv) => inv.GetProperty("ItemList").EnumerateArray()
        .GroupBy(i => (Hsn: i.GetProperty("HsnCd").GetString(), Rate: i.GetProperty("GstRt").GetDecimal()))
        .OrderBy(g => g.Key.Hsn, StringComparer.Ordinal).ThenBy(g => g.Key.Rate)
        .Select(g => $"{g.Key.Hsn} {M(g.Sum(i => i.GetProperty("AssAmt").GetDecimal()))} {M(g.Sum(i => i.GetProperty("IgstAmt").GetDecimal()))}"
            + $" {M(g.Sum(i => i.GetProperty("CgstAmt").GetDecimal()))} {M(g.Sum(i => i.GetProperty("SgstAmt").GetDecimal()))}")
        .ToArray();

    /// <summary>GSTR-1 Table 12 of the whole book, off the emitted return: "hsn value igst cgst sgst".</summary>
    private static string[] Table12(Company c)
    {
        var g1 = JsonDocument.Parse(GstReturnJson.Gstr1(c, c.FinancialYearStart, c.FinancialYearStart.AddYears(1).AddDays(-1))).RootElement;
        static decimal P(JsonElement e, string key) => e.TryGetProperty(key, out var p) ? p.GetInt64() / 100m : 0m;
        return g1.GetProperty("hsn").EnumerateArray()
            .OrderBy(h => h.GetProperty("hsn_sac").GetString(), StringComparer.Ordinal).ThenBy(h => P(h, "iamt_paisa") + P(h, "camt_paisa"))
            .Select(h => $"{h.GetProperty("hsn_sac").GetString()} {M(P(h, "txval_paisa"))} {M(P(h, "iamt_paisa"))} {M(P(h, "camt_paisa"))} {M(P(h, "samt_paisa"))}")
            .ToArray();
    }

    private static decimal PartyDebit(Voucher v) => v.Lines.Where(l => l.LedgerId == v.PartyId).Sum(l => l.Amount.Amount);

    // ---------------------------------------------------------------------------------------------- by real keys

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

    /// <summary>Opens the RELOADED book on the real window, arrows to each listed document on Generate e-Invoice and presses
    /// Ctrl+A. Returns the page's message and the bytes of the file written for each document number.</summary>
    private Dictionary<string, (string Message, byte[]? File)> GenerateByKeys(params string[] documents)
    {
        var output = Path.Combine(_dir, "out");
        Directory.CreateDirectory(output);
        Reload(out var storage);
        var vm = new MainWindowViewModel(storage);
        vm.ShowCompanySelect();
        vm.Menu.Single(m => m.Label == Book).Activate();
        var w = new MainWindow { DataContext = vm, Width = 1440, Height = 900 };
        w.Show();
        try
        {
            vm.OpenGenerateEInvoice();
            KdKeys.Pump(w);
            var page = vm.GenerateEInvoice!;
            page.Folder = output;
            var result = new Dictionary<string, (string, byte[]?)>();
            foreach (var document in documents)
            {
                for (var i = 0; i < page.Rows.Count + 1 && page.HighlightedRow?.DocNo != document; i++)
                    KdKeys.Press(w, PhysicalKey.ArrowDown);
                Assert.Equal(document, page.HighlightedRow?.DocNo);
                KdKeys.Press(w, PhysicalKey.A, RawInputModifiers.Control);
                var path = Path.Combine(output, $"INV01_{document}.json");
                result[document] = (page.Message ?? string.Empty, File.Exists(path) ? File.ReadAllBytes(path) : null);
            }
            return result;
        }
        finally { w.Close(); }
    }

    // ================================================================================ T2-244

    /// <summary>Keyed on the real window (Ctrl+H to the Accounting Invoice, Ctrl+A), reloaded, and written by Ctrl+A on
    /// Generate e-Invoice: the whole file, byte for byte. Each line's <c>AssAmt</c> is the value posted to its ledger, the
    /// freight is at rate 0 with no tax, and <c>TotInvVal</c> is the party's debit.</summary>
    [AvaloniaFact]
    public void A_zero_percent_ledger_beside_a_taxed_one_is_written_at_rate_0_and_the_file_foots_to_the_party_debit()
    {
        var vm = Seed();
        var w = new MainWindow { DataContext = vm, Width = 1440, Height = 900 };
        try
        {
            w.Show();
            vm.ShowGateway();
            KdKeys.Pump(w);
            KeyAccountingInvoice(w, vm, "Surat Buyer", ("Consulting", "1000.01"), ("Export Freight", "77.77"));
        }
        finally { w.Close(); }

        var (message, file) = GenerateByKeys("1")["1"];
        Assert.True(file is not null, "no file: " + message);

        var c = Reload(out _);
        var v = Assert.Single(c.Vouchers);
        Assert.Equal(1_257.78m, PartyDebit(v));
        var expected = """
            {
              "Version": "1.1",
              "TranDtls": {
                "TaxSch": "GST",
                "SupTyp": "B2B",
                "RegRev": "N"
              },
              "DocDtls": {
                "Typ": "INV",
                "No": "1",
                "Dt": "<date>"
              },
              "SellerDtls": {
                "Gstin": "<seller>",
                "Stcd": "27"
              },
              "BuyerDtls": {
                "Gstin": "<buyer>",
                "Pos": "24",
                "Stcd": "24"
              },
              "ItemList": [
                {
                  "SlNo": "1",
                  "IsServc": "Y",
                  "HsnCd": "998313",
                  "UnitPrice": 1000.01,
                  "TotAmt": 1000.01,
                  "AssAmt": 1000.01,
                  "GstRt": 18,
                  "IgstAmt": 180,
                  "CgstAmt": 0,
                  "SgstAmt": 0,
                  "CesRt": 0,
                  "CesAmt": 0,
                  "CesNonAdvlAmt": 0,
                  "TotItemVal": 1180.01
                },
                {
                  "SlNo": "2",
                  "IsServc": "Y",
                  "HsnCd": "996511",
                  "UnitPrice": 77.77,
                  "TotAmt": 77.77,
                  "AssAmt": 77.77,
                  "GstRt": 0,
                  "IgstAmt": 0,
                  "CgstAmt": 0,
                  "SgstAmt": 0,
                  "CesRt": 0,
                  "CesAmt": 0,
                  "CesNonAdvlAmt": 0,
                  "TotItemVal": 77.77
                }
              ],
              "ValDtls": {
                "AssVal": 1077.78,
                "CgstVal": 0,
                "SgstVal": 0,
                "IgstVal": 180,
                "CesVal": 0,
                "TotInvVal": 1257.78
              }
            }
            """.Replace("\r\n", "\n")
            .Replace("<date>", v.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture))
            .Replace("<seller>", GstinFor("27", "AAPFU0939F")).Replace("<buyer>", GstinFor("24", "AAACC1206D"));
        Assert.Equal(expected, Text(file!));

        // The registered invoice and the return state one tax one way.
        using var j = JsonDocument.Parse(file!);
        Assert.Equal(Table12(c), AsTable12(j.RootElement));
        Assert.Equal(["996511 77.77 0.00 0.00 0.00", "998313 1000.01 180.00 0.00 0.00"], Table12(c));
    }

    /// <summary>The other shapes of the same rule, each read off the file bytes of the reloaded book and each equal to GSTR-1
    /// Table 12 of a book holding that one invoice: within the State; beside two rates and an exempt service; two 0% ledgers;
    /// a credit note.</summary>
    [Theory]
    [InlineData("intra")]
    [InlineData("two rates")]
    [InlineData("two zero")]
    [InlineData("credit note")]
    public void The_zero_percent_ledger_takes_no_tax_in_every_shape_and_the_lines_are_table_12(string shape)
    {
        var c = Seed().Company!;
        string[] lines;
        string totals;
        switch (shape)
        {
            case "intra":
                Post(c, VoucherBaseType.Sales, "Pune Buyer", [("Consulting", 1_000.01m), ("Export Freight", 77.77m)], [("Consulting", 1800)], 5);
                lines = ["1 998313 Y 1000.01 @18 i0.00 c90.00 s90.00 tot 1180.01", "2 996511 Y 77.77 @0 i0.00 c0.00 s0.00 tot 77.77"];
                totals = "1077.78 i0.00 c90.00 s90.00 tot 1257.78";
                break;
            case "two rates":
                // Voucher order: consulting, freight, repairs, tuition. The posted groups come first, by rate; then the lines
                // that bore no tax, in voucher order.
                Post(c, VoucherBaseType.Sales, "Surat Buyer",
                    [("Consulting", 1_000.01m), ("Export Freight", 77.77m), ("Repairs", 500.05m), ("Tuition", 11.11m)],
                    [("Consulting", 1800), ("Repairs", 1200)], 5);
                lines =
                [
                    "1 998719 Y 500.05 @12 i60.01 c0.00 s0.00 tot 560.06", "2 998313 Y 1000.01 @18 i180.00 c0.00 s0.00 tot 1180.01",
                    "3 996511 Y 77.77 @0 i0.00 c0.00 s0.00 tot 77.77", "4 999293 Y 11.11 @0 i0.00 c0.00 s0.00 tot 11.11",
                ];
                totals = "1588.94 i240.01 c0.00 s0.00 tot 1828.95";
                break;
            case "two zero":
                Post(c, VoucherBaseType.Sales, "Surat Buyer",
                    [("Courier", 33.33m), ("Consulting", 1_000.01m), ("Export Freight", 77.77m)], [("Consulting", 1800)], 5);
                lines =
                [
                    "1 998313 Y 1000.01 @18 i180.00 c0.00 s0.00 tot 1180.01", "2 996812 Y 33.33 @0 i0.00 c0.00 s0.00 tot 33.33",
                    "3 996511 Y 77.77 @0 i0.00 c0.00 s0.00 tot 77.77",
                ];
                totals = "1111.11 i180.00 c0.00 s0.00 tot 1291.11";
                break;
            default:
                Post(c, VoucherBaseType.CreditNote, "Surat Buyer", [("Consulting", 1_000.01m), ("Export Freight", 77.77m)], [("Consulting", 1800)], 5);
                lines = ["1 998313 Y 1000.01 @18 i180.00 c0.00 s0.00 tot 1180.01", "2 996511 Y 77.77 @0 i0.00 c0.00 s0.00 tot 77.77"];
                totals = "1077.78 i180.00 c0.00 s0.00 tot 1257.78";
                break;
        }

        c = SaveAndReload(c);
        var v = Assert.Single(c.Vouchers);
        var inv = Inv(c, v);
        Assert.Equal(lines, Lines(inv));
        Assert.Equal(totals, Totals(inv));
        Assert.Equal(M(PartyDebit(v)), M(inv.GetProperty("ValDtls").GetProperty("TotInvVal").GetDecimal()));
        // A credit note nets Table 12 down, so its rows are the lines with the sign turned.
        var table12 = Table12(c).Select(r => r.Replace("-", string.Empty)).ToArray();
        Assert.Equal(table12, AsTable12(inv));
    }

    /// <summary>A ledger SET to 0% after it was taxed keeps the tax it bore (the posted taxable value, 1,500.06, says so);
    /// the ledger at 0% all along takes none.</summary>
    [Fact]
    public void A_ledger_set_to_zero_after_posting_keeps_its_tax_on_the_file()
    {
        var c = Seed().Company!;
        Post(c, VoucherBaseType.Sales, "Pune Buyer", [("Consulting", 1_000.01m), ("Export Freight", 77.77m), ("Repairs", 500.05m)],
            [("Consulting", 1800), ("Repairs", 1800)], 5);
        c.FindLedgerByName("Repairs")!.SalesPurchaseGst = Block("998719", 0);
        c = SaveAndReload(c);

        var inv = Inv(c, c.Vouchers.Single());
        Assert.Equal(
            [
                "1 998313 Y 1000.01 @18 i0.00 c90.00 s90.00 tot 1180.01", "2 998719 Y 500.05 @18 i0.00 c45.01 s45.00 tot 590.06",
                "3 996511 Y 77.77 @0 i0.00 c0.00 s0.00 tot 77.77",
            ],
            Lines(inv));
        Assert.Equal("1577.83 i0.00 c135.01 s135.00 tot 1847.84", Totals(inv));
        Assert.Equal(1_847.84m, PartyDebit(c.Vouchers.Single()));
        Assert.Equal(Table12(c), AsTable12(inv));
    }

    /// <summary>The same rule where no tax was posted at all: a service taxable at 0% billed alone to an overseas or an SEZ
    /// buyer. The file used to carry an empty <c>ItemList</c> and <c>TotInvVal</c> 0 against the 77.77 the buyer owes.</summary>
    [Theory]
    [InlineData("Dubai Buyer", "EXPWOP")]
    [InlineData("Chennai Sez Unit", "SEZWOP")]
    public void A_zero_percent_service_billed_alone_to_an_overseas_or_SEZ_buyer_is_a_line_of_the_file(string party, string supply)
    {
        var c = Seed().Company!;
        Post(c, VoucherBaseType.Sales, party, [("Export Freight", 77.77m)], [], 5);
        c = SaveAndReload(c);

        var v = c.Vouchers.Single();
        var inv = Inv(c, v);
        Assert.Equal(supply, inv.GetProperty("TranDtls").GetProperty("SupTyp").GetString());
        Assert.Equal(["1 996511 Y 77.77 @0 i0.00 c0.00 s0.00 tot 77.77"], Lines(inv));
        Assert.Equal("77.77 i0.00 c0.00 s0.00 tot 77.77", Totals(inv));
        Assert.Equal(77.77m, PartyDebit(v));
    }

    // ================================================================================ T2-247

    /// <summary>Two SEZ sales keyed on the real window, one to a unit in another State and one to a unit in the supplier's
    /// own, both charged IGST by the application; reloaded; each file written by Ctrl+A. The buyer's State and place of
    /// supply are the State of its own GSTIN.</summary>
    [AvaloniaFact]
    public void An_SEZ_buyers_file_states_the_state_of_its_own_gstin_and_not_96()
    {
        var vm = Seed();
        var w = new MainWindow { DataContext = vm, Width = 1440, Height = 900 };
        try
        {
            w.Show();
            vm.ShowGateway();
            KdKeys.Pump(w);
            KeyAccountingInvoice(w, vm, "Chennai Sez Unit", ("Consulting", "1000.01"));
            KeyAccountingInvoice(w, vm, "Pune Sez Unit", ("Consulting", "333.33"));
        }
        finally { w.Close(); }

        var files = GenerateByKeys("1", "2");
        Assert.True(files["1"].File is not null, "no file for 1: " + files["1"].Message);
        Assert.True(files["2"].File is not null, "no file for 2: " + files["2"].Message);

        using var chennai = JsonDocument.Parse(files["1"].File!);
        Assert.Equal($"SEZWP {GstinFor("33", "AABCS1429B")} 33 33", Buyer(chennai.RootElement));
        Assert.Equal("1000.01 i180.00 c0.00 s0.00 tot 1180.01", Totals(chennai.RootElement));
        using var pune = JsonDocument.Parse(files["2"].File!);
        Assert.Equal($"SEZWP {GstinFor("27", "AAACP1234K")} 27 27", Buyer(pune.RootElement));
        Assert.Equal("333.33 i60.00 c0.00 s0.00 tot 393.33", Totals(pune.RootElement));

        // The whole buyer block of the first file, as written.
        Assert.Contains(
            "  \"BuyerDtls\": {\n    \"Gstin\": \"" + GstinFor("33", "AABCS1429B") + "\",\n    \"Pos\": \"33\",\n    \"Stcd\": \"33\"\n  },\n",
            Text(files["1"].File!));
    }

    /// <summary>Without payment of tax (LUT), and with no State on record: the State is still the GSTIN's. An export keeps
    /// URP and 96, and a deemed export its own State.</summary>
    [Fact]
    public void An_SEZ_supply_without_payment_and_one_with_no_state_on_record_state_the_gstins_state()
    {
        var c = Seed().Company!;
        Post(c, VoucherBaseType.Sales, "Chennai Sez Unit", [("Plain Sales", 1_234.57m)], [], 5);
        Post(c, VoucherBaseType.Sales, "Chennai Sez Unit", [("Consulting", 1_000.01m)], [("Consulting", 1800)], 6);
        Post(c, VoucherBaseType.Sales, "Dubai Buyer", [("Consulting", 1_000.01m)], [("Consulting", 1800)], 7, inter: true);
        Post(c, VoucherBaseType.Sales, "Delhi Deemed Buyer", [("Consulting", 1_000.01m)], [("Consulting", 1800)], 8);
        c.FindLedgerByName("Chennai Sez Unit")!.PartyGst!.StateCode = null;
        c = SaveAndReload(c);

        var sez = GstinFor("33", "AABCS1429B");
        Assert.Equal(
            [$"SEZWOP {sez} 33 33", $"SEZWP {sez} 33 33", "EXPWP URP 96 96", $"DEXP {GstinFor("07", "AAACD4321K")} 07 07"],
            c.Vouchers.OrderBy(v => v.Number).Select(v => Buyer(Inv(c, v))).ToArray());
    }

    /// <summary>NIC refuses a recipient State that is not its GSTIN's for every supply but an export, so an SEZ unit recorded
    /// in another State than its GSTIN's is refused by name, on the page, and leaves no e-invoice record.</summary>
    [AvaloniaFact]
    public void An_SEZ_buyer_recorded_in_another_state_than_its_gstins_is_refused_by_name_and_leaves_no_record()
    {
        var c = Seed().Company!;
        Post(c, VoucherBaseType.Sales, "Chennai Sez Unit", [("Consulting", 1_000.01m)], [("Consulting", 1800)], 5);
        c.FindLedgerByName("Chennai Sez Unit")!.PartyGst!.StateCode = "29";
        new CompanyStorage(_dir).Save(c);

        var (message, file) = GenerateByKeys("1")["1"];
        Assert.Null(file);
        Assert.Contains($"'Chennai Sez Unit' is recorded in Karnataka (29), but its GSTIN {GstinFor("33", "AABCS1429B")} belongs to Tamil Nadu (33)", message);
        Assert.Empty(Reload(out _).EInvoiceRecords);
    }

    // ================================================================================ the printed invoice (measured)

    private static string Printed(Company c, Voucher v)
    {
        var p = VoucherPrintProjector.ProjectInvoice(c, v);
        return $"{p.DocumentTitle} | buyer {p.Buyer.Gstin} {p.Buyer.StateText} | pos {p.PlaceOfSupply} | "
            + string.Join("; ", p.Items.Select(i => $"{i.Description} {i.HsnSac} {M(i.TaxableValue.Amount)}"))
            + " | " + string.Join("; ", p.TaxRows.Select(t => $"{t.RateLabel} on {M(t.TaxableValue.Amount)} i{M(t.Igst.Amount)} c{M(t.Cgst.Amount)} s{M(t.Sgst.Amount)}"))
            + $" | taxable {M(p.TotalTaxable.Amount)} i{M(p.TotalIgst.Amount)} c{M(p.TotalCgst.Amount)} s{M(p.TotalSgst.Amount)} total {M(p.GrandTotal.Amount)}";
    }

    /// <summary>The printed invoice was measured, not changed (it is another track's file): it already states each ledger at
    /// its posted value, the tax once on the taxed value, and the SEZ buyer's own State. The file now says the same.</summary>
    [Fact]
    public void The_printed_invoice_and_the_file_state_the_same_lines_total_and_buyer_state()
    {
        var c = Seed().Company!;
        Post(c, VoucherBaseType.Sales, "Surat Buyer", [("Consulting", 1_000.01m), ("Export Freight", 77.77m)], [("Consulting", 1800)], 5);
        Post(c, VoucherBaseType.Sales, "Chennai Sez Unit", [("Consulting", 1_000.01m)], [("Consulting", 1800)], 6);
        Post(c, VoucherBaseType.Sales, "Pune Sez Unit", [("Consulting", 333.33m)], [("Consulting", 1800)], 7);
        c = SaveAndReload(c);
        var vouchers = c.Vouchers.OrderBy(v => v.Number).ToList();

        Assert.Equal(
            [
                $"TAX INVOICE | buyer {GstinFor("24", "AAACC1206D")} Gujarat (24) | pos Gujarat (24) | Consulting 998313 1000.01; Export Freight 996511 77.77"
                + " | 18% on 1000.01 i180.00 c0.00 s0.00 | taxable 1077.78 i180.00 c0.00 s0.00 total 1257.78",
                $"TAX INVOICE | buyer {GstinFor("33", "AABCS1429B")} Tamil Nadu (33) | pos Tamil Nadu (33) | Consulting 998313 1000.01"
                + " | 18% on 1000.01 i180.00 c0.00 s0.00 | taxable 1000.01 i180.00 c0.00 s0.00 total 1180.01",
                $"TAX INVOICE | buyer {GstinFor("27", "AAACP1234K")} Maharashtra (27) | pos Maharashtra (27) | Consulting 998313 333.33"
                + " | 18% on 333.33 i60.00 c0.00 s0.00 | taxable 333.33 i60.00 c0.00 s0.00 total 393.33",
            ],
            vouchers.Select(v => Printed(c, v)).ToArray());

        foreach (var v in vouchers)
        {
            var print = VoucherPrintProjector.ProjectInvoice(c, v);
            var inv = Inv(c, v);
            Assert.Equal(
                print.Items.Select(i => $"{i.HsnSac} {M(i.TaxableValue.Amount)}").OrderBy(x => x, StringComparer.Ordinal).ToArray(),
                inv.GetProperty("ItemList").EnumerateArray()
                    .Select(i => $"{i.GetProperty("HsnCd").GetString()} {M(i.GetProperty("AssAmt").GetDecimal())}")
                    .OrderBy(x => x, StringComparer.Ordinal).ToArray());
            Assert.Equal(M(print.GrandTotal.Amount), M(inv.GetProperty("ValDtls").GetProperty("TotInvVal").GetDecimal()));
            Assert.Equal(M(print.TotalIgst.Amount), M(inv.GetProperty("ValDtls").GetProperty("IgstVal").GetDecimal()));
            var state = inv.GetProperty("BuyerDtls").GetProperty("Stcd").GetString();
            Assert.EndsWith($"({state})", print.Buyer.StateText);
            Assert.EndsWith($"({inv.GetProperty("BuyerDtls").GetProperty("Pos").GetString()})", print.PlaceOfSupply);
        }
    }

    // ================================================================================ every other invoice

    /// <summary>A book with no 0% service ledger on an invoice without stock and no SEZ buyer writes the INV-01 bytes the
    /// base commit 12ac94f0 writes. The hashes were taken by running this test on that commit's src.</summary>
    [Fact]
    public void Every_other_invoice_is_written_byte_for_byte_as_on_the_base_commit()
    {
        var c = Seed().Company!;
        Post(c, VoucherBaseType.Sales, "Surat Buyer", [("Plain Sales", 4_321.09m)], [("Plain Sales", 1800)], 1);
        Post(c, VoucherBaseType.Sales, "Pune Buyer", [("Consulting", 1_000.01m), ("Tuition", 77.77m)], [("Consulting", 1800)], 2);
        Post(c, VoucherBaseType.Sales, "Surat Buyer", [("Consulting", 5_555.55m), ("Repairs", 333.33m)], [("Consulting", 1800), ("Repairs", 1200)], 3);
        Post(c, VoucherBaseType.Sales, "Surat Buyer", [("Fitting", 50.05m)], [("Pump", 1800), ("Fitting", 1800)], 4, [("Pump", 3m, 411.37m)]);
        Post(c, VoucherBaseType.Sales, "Pune Buyer", [], [("Pump", 1800)], 5, [("Pump", 2m, 411.37m), ("Salt", 3m, 111.11m)]);
        Post(c, VoucherBaseType.CreditNote, "Pune Buyer", [("Consulting", 100.01m)], [("Consulting", 1800)], 6);
        Post(c, VoucherBaseType.CreditNote, "Surat Buyer", [("Consulting", 200.03m), ("Tuition", 5.55m)], [("Consulting", 1800)], 7);
        Post(c, VoucherBaseType.Sales, "Dubai Buyer", [("Consulting", 1_000.01m)], [("Consulting", 1800)], 8, inter: true);
        Post(c, VoucherBaseType.Sales, "Dubai Buyer", [], [], 9, [("Pump", 4m, 411.37m)]);
        Post(c, VoucherBaseType.Sales, "Delhi Deemed Buyer", [("Consulting", 1_000.01m)], [("Consulting", 1800)], 10);
        c = SaveAndReload(c);

        var service = new EInvoiceService(c);
        var now = string.Join(" ", c.Vouchers.OrderBy(v => v.Number).Select(v =>
            service.CoverageOf(v) != EInvoiceCoverage.Covered ? $"{v.Number}:-"
            : $"{v.Number}:{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Text(EInvoiceJson.BuildInv01(c, v)))))[..12]}"));
        Assert.True(
            "1:CEFE6AD9B106 2:31ED6447462E 3:8745DA6E27D3 4:8067806F74F3 5:49BACC05FA97 6:89AD9FCB9787 7:7873DC8E8498"
            + " 8:E5E84F3A5628 9:2325243A5087 10:6BD3B0BE9D92" == now, now);
    }
}
