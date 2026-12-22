using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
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
/// <b>T2-208 and T2-210 (wave 18, track na; census 6.8, 6.12, 6.14, 6.15; IV-540, IV-541)</b> — what an item invoice that
/// mixes an 18% item with a 0% one, or stock with a service ledger, files. Every assertion reads emitted JSON bytes
/// (GSTR-1, GSTR-3B, GSTR-9, INV-01, EWB-01) off a book reloaded through a fresh <see cref="CompanyStorage"/>.
/// </summary>
public sealed class MixedItemInvoiceFiledFiguresTests : IDisposable
{
    private const string BookName = "Mixed Invoice Co";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ApexMixedInv_" + Guid.NewGuid().ToString("N"));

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
            EInvoicingEnabled = true, EInvoiceApplicableFrom = c.FinancialYearStart,
            EWayBillEnabled = true, EWayApplicableFrom = c.FinancialYearStart, EWayThreshold = new Money(100m),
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
        Item("Book", Block("490110", 500));
        void Add(string name, string group, StockItemGstDetails? block = null, string? state = null)
        {
            var l = new DomainLedger(Guid.NewGuid(), name, c.FindGroupByName(group)!.Id, Money.Zero, false) { SalesPurchaseGst = block };
            if (state is not null)
                l.PartyGst = new PartyGstDetails
                { RegistrationType = GstRegistrationType.Regular, Gstin = GstinFor(state, "AAACC1206D"), StateCode = state };
            c.AddLedger(l);
        }
        Add("Sales", "Sales Accounts");
        Add("Freight", "Indirect Incomes", Block("996511", 1800, type: GstSupplyType.Services));
        Add("Packing", "Indirect Incomes", Block("998540", 500, type: GstSupplyType.Services));
        Add("Training", "Indirect Incomes", Block("999293", null, GstTaxability.Exempt, GstSupplyType.Services));
        Add("Surat Buyer", "Sundry Debtors", state: "24");
        Add("Pune Buyer", "Sundry Debtors", state: "27");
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

    /// <summary>Posts a sale: item lines and service ledgers, taxed at the rates <paramref name="taxedAs"/> names (a name not
    /// listed bears no tax).</summary>
    private static Voucher Sale(
        Company c, string party, (string Item, decimal Qty, decimal Rate)[] items, (string Ledger, decimal Value)[] services,
        (string Name, int Rate)[] taxedAs, VoucherBaseType type = VoucherBaseType.Sales)
    {
        var buyer = c.FindLedgerByName(party)!;
        var values = items.Select(i => (Name: i.Item, Value: i.Qty * i.Rate)).Concat(services.Select(s => (Name: s.Ledger, s.Value))).ToList();
        var reverse = type == VoucherBaseType.CreditNote;
        var tax = new GstService(c).ComputeInvoiceTax(
            taxedAs.Select(t => new GstService.TaxableLine(new Money(values.Single(v => v.Name == t.Name).Value), t.Rate)).ToArray(),
            buyer.PartyGst!.StateCode != "27", GstTaxDirection.Output, reverseSides: reverse);
        var (plus, minus) = reverse ? (DrCr.Debit, DrCr.Credit) : (DrCr.Credit, DrCr.Debit);
        var lines = new List<EntryLine>
        {
            new(buyer.Id, new Money(values.Sum(v => v.Value) + tax.TotalTax.Amount), minus),
            new(c.FindLedgerByName("Sales")!.Id, new Money(items.Sum(i => i.Qty * i.Rate)), plus),
        };
        lines.AddRange(services.Select(s => new EntryLine(c.FindLedgerByName(s.Ledger)!.Id, new Money(s.Value), plus)));
        lines.AddRange(tax.TaxLines);
        return new LedgerService(c).Post(new Voucher(Guid.NewGuid(), c.VoucherTypes.First(t => t.BaseType == type).Id,
            c.FinancialYearStart.AddDays(9), lines, number: c.Vouchers.Count + 1, partyId: buyer.Id,
            inventoryLines: items.Select(i => new VoucherInventoryLine(
                c.StockItems.Single(s => s.Name == i.Item).Id, c.MainLocation!.Id, i.Qty, new Money(i.Rate),
                direction: reverse ? StockDirection.Inward : StockDirection.Outward)).ToArray()));
    }

    private static (DateOnly From, DateOnly To) Year(Company c) =>
        (c.FinancialYearStart, c.FinancialYearStart.AddYears(1).AddDays(-1));

    private static string R(long paisa) => (paisa / 100m).ToString("0.00", CultureInfo.InvariantCulture);

    /// <summary>GSTR-1 Table 12 off the emitted bytes: "code value igst cgst sgst" per row.</summary>
    private static string[] Table12(Company c)
    {
        var (from, to) = Year(c);
        using var j = JsonDocument.Parse(GstReturnJson.Gstr1(c, from, to));
        return j.RootElement.GetProperty("hsn").EnumerateArray().Select(h =>
            $"{h.GetProperty("hsn_sac").GetString()} {R(h.GetProperty("txval_paisa").GetInt64())} "
            + $"{R(h.GetProperty("iamt_paisa").GetInt64())} {R(h.GetProperty("camt_paisa").GetInt64())} "
            + R(h.GetProperty("samt_paisa").GetInt64())).OrderBy(x => x, StringComparer.Ordinal).ToArray();
    }

    /// <summary>INV-01 off the emitted bytes: "code rate assessable igst cgst sgst" per item, then AssVal and TotInvVal.</summary>
    private static string[] Inv01(Company c, Guid id)
    {
        using var j = JsonDocument.Parse(EInvoiceJson.BuildInv01(c, c.FindVoucher(id)!));
        static string D(JsonElement e, string name) => e.GetProperty(name).GetDecimal().ToString("0.00", CultureInfo.InvariantCulture);
        var val = j.RootElement.GetProperty("ValDtls");
        return j.RootElement.GetProperty("ItemList").EnumerateArray().Select(i =>
                $"{i.GetProperty("HsnCd").GetString()} {i.GetProperty("IsServc").GetString()} {D(i, "GstRt")} {D(i, "AssAmt")} "
                + $"{D(i, "IgstAmt")} {D(i, "CgstAmt")} {D(i, "SgstAmt")}")
            .Append($"AssVal {D(val, "AssVal")} TotInvVal {D(val, "TotInvVal")}").ToArray();
    }

    private static decimal PartyDebit(Company c, Guid id)
    {
        var v = c.FindVoucher(id)!;
        return v.Lines.Single(l => l.LedgerId == v.PartyId).Amount.Amount;
    }

    /// <summary>GSTR-9 off the emitted bytes: Σ Table 17 value and tax against Table 4 + Table 5.</summary>
    private static (string Table17, string Tables4And5) Annual(Company c)
    {
        var (from, to) = Year(c);
        using var j = JsonDocument.Parse(GstReturnJson.Gstr9(c, from, to));
        var e = j.RootElement;
        long Sum(params string[] names) => e.GetProperty("tbl17_hsn").EnumerateArray().Sum(h => names.Sum(n => h.GetProperty(n).GetInt64()));
        return ($"{R(Sum("taxable_value_paisa"))} {R(Sum("igst_paisa", "cgst_paisa", "sgst_paisa"))}",
            $"{R(e.GetProperty("tbl4n_taxable_value_paisa").GetInt64() + e.GetProperty("tbl5_exempt_paisa").GetInt64())} "
            + R(e.GetProperty("tbl4_total_tax_paisa").GetInt64()));
    }

    // ================================================================================ T2-208

    /// <summary>Keyed on the real window: 3 Pumps at 16,667.01 (18%) and 7 Salt at 2,857.15 (0%) to a Surat buyer. The whole
    /// IGST of 9,000.19 is Pump's in Table 12, in INV-01 and on the e-Way Bill; Salt states its value at rate 0 with no tax.
    /// Before: Salt was filed with a share of it.</summary>
    [AvaloniaFact]
    public void A_zero_rated_item_takes_no_share_of_another_items_tax_in_any_filed_document()
    {
        var vm = Seed();
        var w = new MainWindow { DataContext = vm, Width = 1440, Height = 900 };
        Guid id;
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
            id = vm.Company.Vouchers[0].Id;
        }
        finally { w.Close(); }

        var c = Reload();
        Assert.Equal(["250100 20000.05 0.00 0.00 0.00", "841370 50001.03 9000.19 0.00 0.00"], Table12(c));
        Assert.Equal(
            [
                "841370 N 18.00 50001.03 9000.19 0.00 0.00", "250100 N 0.00 20000.05 0.00 0.00 0.00",
                "AssVal 70001.08 TotInvVal 79001.27",
            ],
            Inv01(c, id));
        Assert.Equal(79_001.27m, PartyDebit(c, id));

        var eway = new EWayBillService(c);
        var v = c.FindVoucher(id)!;
        using var ewb = JsonDocument.Parse(EWayBillJson.BuildEwb01(
            c, v, eway.PrepareRecord(v, v.Date, shipToGstin: GstinFor("24", "AAACC1206D"))));
        Assert.Equal(["841370=18", "250100=0"], ewb.RootElement.GetProperty("itemList").EnumerateArray()
            .Select(i => $"{i.GetProperty("hsnCode").GetInt64()}={i.GetProperty("igstRate").GetDecimal():0}").ToArray());
    }

    /// <summary>Two posted rates beside the 0% line: its value was left out of Table 12 altogether. A return note nets the 0%
    /// row down with the rest.</summary>
    [Fact]
    public void A_zero_rated_item_keeps_its_row_beside_two_posted_rates_and_on_a_return()
    {
        var c = Seed().Company!;
        Sale(c, "Pune Buyer", [("Pump", 1m, 1_000.01m), ("Book", 1m, 500.05m), ("Salt", 3m, 70.07m)], [], [("Pump", 1800), ("Book", 500)]);
        c = SaveAndReload(c);
        Assert.Equal(
            ["250100 210.21 0.00 0.00 0.00", "490110 500.05 0.00 12.50 12.50", "841370 1000.01 0.00 90.00 90.00"], Table12(c));

        Sale(c, "Pune Buyer", [("Pump", 1m, 100.01m), ("Salt", 1m, 70.07m)], [], [("Pump", 1800)], VoucherBaseType.CreditNote);
        c = SaveAndReload(c);
        Assert.Equal(
            ["250100 140.14 0.00 0.00 0.00", "490110 500.05 0.00 12.50 12.50", "841370 900.00 0.00 81.00 81.00"], Table12(c));
    }

    /// <summary>A master edited after posting does not move the filed tax: Salt was sold at 18% and set to 0% later, so the
    /// posted taxable value still holds it; and an invoice whose only item now reads 0% keeps its tax on that item.</summary>
    [Fact]
    public void An_item_set_to_zero_after_posting_keeps_the_tax_it_was_posted_with()
    {
        var c = Seed().Company!;
        c.StockItems.Single(i => i.Name == "Salt").Gst!.RateBasisPoints = 1800;
        var both = Sale(c, "Surat Buyer", [("Pump", 1m, 1_000.01m), ("Salt", 1m, 500.05m)], [], [("Pump", 1800), ("Salt", 1800)]).Id;
        var alone = Sale(c, "Surat Buyer", [("Salt", 1m, 33.33m)], [], [("Salt", 1800)]).Id;
        c.StockItems.Single(i => i.Name == "Salt").Gst!.RateBasisPoints = 0;
        c = SaveAndReload(c);
        Assert.Equal(["250100 533.38 96.01 0.00 0.00", "841370 1000.01 180.00 0.00 0.00"], Table12(c));
        Assert.Equal(
            [
                "841370 N 18.00 1000.01 180.00 0.00 0.00", "250100 N 18.00 500.05 90.01 0.00 0.00",
                "AssVal 1500.06 TotInvVal 1770.07",
            ],
            Inv01(c, both));
        Assert.Equal(["250100 N 18.00 33.33 6.00 0.00 0.00", "AssVal 33.33 TotInvVal 39.33"], Inv01(c, alone));
    }

    // ================================================================================ T2-210

    /// <summary>Freight of 50.05 at the goods' own 18%, and on a second invoice packing of 70.07 at 5%: each has its own SAC
    /// row with its own value and tax, the goods keep their own HSN (the sales ledger has no GST block, so the freight's SAC
    /// used to be read for them), Table 17 foots to Tables 4 and 5, and INV-01 states what the party owes.</summary>
    [Fact]
    public void A_service_ledger_on_an_item_invoice_has_its_own_sac_row_and_table_17_foots()
    {
        var c = Seed().Company!;
        var same = Sale(c, "Surat Buyer", [("Pump", 3m, 411.37m)], [("Freight", 50.05m)], [("Pump", 1800), ("Freight", 1800)]).Id;
        var other = Sale(c, "Pune Buyer", [("Pump", 1m, 1_000.01m)], [("Packing", 70.07m)], [("Pump", 1800), ("Packing", 500)]).Id;
        c = SaveAndReload(c);

        Assert.Equal(
            [
                "841370 2234.12 222.14 90.00 90.00", "996511 50.05 9.01 0.00 0.00", "998540 70.07 0.00 1.75 1.75",
            ],
            Table12(c));
        Assert.Equal(("2354.24 414.65", "2354.24 414.65"), Annual(c));
        Assert.Equal(
            [
                "841370 N 18.00 1234.11 222.14 0.00 0.00", "996511 Y 18.00 50.05 9.01 0.00 0.00",
                "AssVal 1284.16 TotInvVal 1515.31",
            ],
            Inv01(c, same));
        Assert.Equal(1_515.31m, PartyDebit(c, same));
        Assert.Equal(
            [
                "841370 N 18.00 1000.01 0.00 90.00 90.00", "998540 Y 5.00 70.07 0.00 1.75 1.75",
                "AssVal 1070.08 TotInvVal 1253.58",
            ],
            Inv01(c, other));
        Assert.Equal(["Included ", "Included "], HsnStanding(c));
    }

    private static string[] HsnStanding(Company c)
    {
        var (from, to) = Year(c);
        return GstAnnualComputation.Vouchers(c, from, to, GstRegistration.PrimaryId)
            .Select(e => $"{e.HsnStatus} {e.Reason}").ToArray();
    }

    /// <summary>An exempt service ledger beside taxed goods: its value is in GSTR-1's exempt figure, GSTR-3B 3.1(c) and
    /// GSTR-9 Table 5, with a SAC row at no tax. It used to be on no return at all.</summary>
    [Fact]
    public void An_exempt_service_ledger_on_an_item_invoice_reaches_every_exempt_figure()
    {
        var c = Seed().Company!;
        var id = Sale(c, "Pune Buyer", [("Pump", 1m, 1_000.01m)], [("Training", 300.03m)], [("Pump", 1800)]).Id;
        c = SaveAndReload(c);
        var (from, to) = Year(c);
        Assert.Equal(["841370 1000.01 0.00 90.00 90.00", "999293 300.03 0.00 0.00 0.00"], Table12(c));
        using (var g1 = JsonDocument.Parse(GstReturnJson.Gstr1(c, from, to)))
            Assert.Equal(30_003, g1.RootElement.GetProperty("nil_exempt_nongst_paisa").GetInt64());
        using (var g3b = JsonDocument.Parse(GstReturnJson.Gstr3b(c, from, to)))
            Assert.Equal(30_003, g3b.RootElement.GetProperty("tbl3_1c_nil_exempt_nongst_paisa").GetInt64());
        Assert.Equal(("1300.04 180.00", "1300.04 180.00"), Annual(c));
        Assert.Equal(["Exempted supplies including credit/debit note=300.03"], GstAnnualComputation
            .CategoryRows(GstAnnualSection.OutwardNotTaxable, GstAnnualComputation.Contributions(
                c, from, to, GstRegistration.PrimaryId, GstAnnualSection.OutwardNotTaxable))
            .Where(r => r.Figures.Taxable.Amount != 0m)
            .Select(r => $"{r.Caption}={r.Figures.Taxable.Amount.ToString("0.00", CultureInfo.InvariantCulture)}").ToArray());
        Assert.Equal(PartyDebit(c, id).ToString("0.00", CultureInfo.InvariantCulture), Inv01(c, id)[^1].Split(' ')[^1]);
    }

    /// <summary>A taxable service ledger that bore no tax (what a voucher class's automatic freight posts today) is in no
    /// taxable figure, so it has no Table 12 row either and Table 17 still foots. The annual computation no longer counts the
    /// voucher as fully on the summary; it says what is missing.</summary>
    [Fact]
    public void An_untaxed_service_ledger_stays_off_table_12_and_is_listed_as_incomplete()
    {
        var c = Seed().Company!;
        Sale(c, "Pune Buyer", [("Pump", 1m, 1_000.01m)], [("Freight", 50.05m)], [("Pump", 1800)]);
        c = SaveAndReload(c);
        Assert.Equal(["841370 1000.01 0.00 90.00 90.00"], Table12(c));
        Assert.Equal(("1000.01 180.00", "1000.01 180.00"), Annual(c));
        Assert.Equal(["Incomplete Part of the value is not on the HSN/SAC summary"], HsnStanding(c));
    }
}
