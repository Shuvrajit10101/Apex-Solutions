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
/// <b>T2-223 (wave 19, track pb; census 6.5, 6.8; IV-588)</b> — GST on a voucher class's additional ledger. Vendor,
/// <c>help.tallysolutions.com/tcs-transactions-tally/</c> (last updated November 18, 2026, opened by content 2026-12-22):
/// "Use additional ledgers when you need to record items such as discounts or freight charges and calculate GST and TCS
/// on them." Each invoice here is keyed on the real window (Ctrl+H, the class picker by Down, Ctrl+A), and every figure
/// is read back off a book reloaded through a fresh <see cref="CompanyStorage"/>: the posted legs, GSTR-1 Table 12,
/// GSTR-3B 3.1(a) and the printed invoice.
/// </summary>
public sealed class VoucherClassLedgerGstTests : IDisposable
{
    private const string BookName = "Class Freight Co";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ApexClassGst_" + Guid.NewGuid().ToString("N"));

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

    /// <summary>A book with Pump (18%), a Sales ledger with no GST block, Freight (SAC 996511, 18%), Packing (SAC 998540, 5%),
    /// an untaxed Cartage ledger (no GST block), a Surat (24) and a Pune (27) buyer, and three classes on the Sales type.</summary>
    private MainWindowViewModel Seed()
    {
        var storage = new CompanyStorage(_dir);
        var vm = new MainWindowViewModel(storage) { NewCompanyName = BookName };
        vm.CreateCompany();
        var c = vm.Company!;
        var gst = new GstService(c);
        gst.EnableGst(new GstConfig
        {
            HomeStateCode = "27", Gstin = GstinFor("27", "AAPFU0939F"), RegistrationType = GstRegistrationType.Regular,
            ApplicableFrom = c.FinancialYearStart, Periodicity = GstReturnPeriodicity.Monthly,
        });
        var masters = new InventoryService(c);
        var nos = masters.CreateSimpleUnit("Nos", "Numbers", unitQuantityCode: "NOS");
        var goods = masters.CreateStockGroup("Goods");
        var pump = masters.CreateStockItem("Pump", goods.Id, nos.Id);
        pump.Gst = Block("841370", 1800);
        masters.AddOpeningBalance(pump.Id, c.MainLocation!.Id, 1000m, Money.FromRupees(20m));

        DomainLedger Add(string name, string group, StockItemGstDetails? block = null, string? state = null)
        {
            var l = new DomainLedger(Guid.NewGuid(), name, c.FindGroupByName(group)!.Id, Money.Zero, false) { SalesPurchaseGst = block };
            if (state is not null)
                l.PartyGst = new PartyGstDetails
                { RegistrationType = GstRegistrationType.Regular, Gstin = GstinFor(state, "AAACC1206D"), StateCode = state };
            c.AddLedger(l);
            return l;
        }
        Add("Sales", "Sales Accounts");
        var freight = Add("Freight", "Indirect Incomes", Block("996511", 1800, type: GstSupplyType.Services));
        var packing = Add("Packing", "Indirect Incomes", Block("998540", 500, type: GstSupplyType.Services));
        var cartage = Add("Cartage", "Indirect Incomes");
        Add("Surat Buyer", "Sundry Debtors", state: "24");
        Add("Pune Buyer", "Sundry Debtors", state: "27");
        var roundOff = c.FindLedgerByName(GstService.RoundOffLedgerName)
                       ?? Add(GstService.RoundOffLedgerName, "Indirect Expenses");

        var sales = c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Sales && t.IsActive);
        var types = new VoucherTypeService(c);
        var a = types.AddClass(sales.Id, "A Freight", useClassForInterGodownTransfers: false);
        types.AddClassAdditionalEntry(sales.Id, a.Id, freight.Id, VoucherClassCalculationType.BasedOnQuantity,
            new Money(12.35m), VoucherClassRoundingMethod.NotApplicable, Money.Zero, removeIfZero: false);
        var b = types.AddClass(sales.Id, "B Packing Rounded", useClassForInterGodownTransfers: false);
        types.AddClassAdditionalEntry(sales.Id, b.Id, packing.Id, VoucherClassCalculationType.BasedOnQuantity,
            new Money(7.07m), VoucherClassRoundingMethod.NotApplicable, Money.Zero, removeIfZero: false);
        types.AddClassAdditionalEntry(sales.Id, b.Id, roundOff.Id, VoucherClassCalculationType.AsTotalAmountRounding,
            Money.Zero, VoucherClassRoundingMethod.Normal, new Money(1m), removeIfZero: true);
        var cc = types.AddClass(sales.Id, "C Cartage", useClassForInterGodownTransfers: false);
        types.AddClassAdditionalEntry(sales.Id, cc.Id, cartage.Id, VoucherClassCalculationType.BasedOnQuantity,
            new Money(5.05m), VoucherClassRoundingMethod.NotApplicable, Money.Zero, removeIfZero: false);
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

    /// <summary>Keys a Sales item invoice: Ctrl+H, the party and the Sales ledger, the class picked on its realised
    /// picker by Down presses (bounded), one Pump line, Ctrl+A. Returns the posted id, or fails with the screen's message.</summary>
    private Guid KeyInvoice(MainWindowViewModel vm, string party, string className, string qty, string rate)
    {
        var w = new MainWindow { DataContext = vm, Width = 1440, Height = 900 };
        try
        {
            w.Show();
            vm.OpenVoucher(vm.Company!.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Sales && t.IsActive));
            Pump(w);
            var e = vm.VoucherEntry!;
            w.KeyPressQwerty(PhysicalKey.H, RawInputModifiers.Control);
            Pump(w);
            Assert.True(e.IsItemInvoice);
            e.SelectedParty = e.Parties.Single(p => p.Ledger?.Name == party);
            e.SelectedStockLedger = e.StockLedgers.Single(l => l.Name == "Sales");
            Pump(w);

            var picker = w.GetVisualDescendants().OfType<ComboBox>().Single(cb =>
                cb.IsEffectivelyVisible && string.Equals(cb.PlaceholderText, "Voucher class…", StringComparison.Ordinal));
            Assert.True(picker.Focus(), "the class picker took no focus");
            Pump(w);
            var downs = e.VoucherClassOptions.ToList().FindIndex(o => o.Class?.Name == className);
            Assert.True(downs is > 0 and < 8, $"class '{className}' is not offered");
            w.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);   // open the list
            Pump(w);
            for (var i = 0; i < downs; i++)
            {
                w.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
                Pump(w);
            }
            w.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);   // take the highlighted class
            Pump(w);
            Assert.True(e.SelectedVoucherClass?.Class?.Name == className,
                $"the keys did not choose class '{className}' (at '{e.SelectedVoucherClass?.Display}')");

            var line = e.InventoryLines.First(l => l.SelectedItem is null);
            line.SelectedItem = e.StockItems.Single(i => i.Name == "Pump");
            line.SelectedGodown = e.Godowns.First();
            line.QuantityText = qty;
            line.RateText = rate;
            Pump(w);
            var before = vm.Company!.Vouchers.Count;
            w.KeyPressQwerty(PhysicalKey.A, RawInputModifiers.Control);
            Pump(w);
            Assert.True(vm.Company.Vouchers.Count == before + 1, "not accepted: " + e.Message);
            return vm.Company.Vouchers[^1].Id;
        }
        finally { w.Close(); }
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

    /// <summary>3 Pumps at 411.37 to a Surat buyer under the freight class: freight 3 x 12.35 = 37.05 is taxed at its own
    /// 18% with the pump, IGST (1,234.11 + 37.05) x 18% = 228.81, and the party owes 1,499.97. Before: freight bore no tax,
    /// the party owed 1,493.30 and the IGST was 222.14.</summary>
    [AvaloniaFact]
    public void A_class_freight_ledger_that_declares_a_rate_is_taxed_and_filed_and_printed()
    {
        var id = KeyInvoice(Seed(), "Surat Buyer", "A Freight", "3", "411.37");

        var c = Reload();
        Assert.Equal(["Sales Cr 1234.11", "Surat Buyer Dr 1499.97", "Output IGST Cr 228.81", "Freight Cr 37.05"], Legs(c, id));
        Assert.Equal(["841370 1234.11 222.14 0.00 0.00", "996511 37.05 6.67 0.00 0.00"], Table12(c));
        Assert.Equal("1271.16 228.81 0.00 0.00", Gstr3b31a(c));
        Assert.Equal(["Pump 841370 1234.11", "Freight 996511 37.05", "Grand 1499.97"], Printed(c, id));
    }

    /// <summary>2 Pumps at 500.05 to a Pune buyer under the packing class that also rounds: packing 14.14 at its own 5%
    /// (0.71, split CGST 0.36 / SGST 0.35 by the engine's own rule), the pumps at 18% (90.01 each), and the round-off is
    /// taken LAST, on the invoice with that tax in it: 1,000.10 + 14.14 + 180.02 + 0.71 = 1,194.97, rounded to 1,195.00
    /// with 0.03 on Round Off. Before: the packing bore no tax and the invoice rounded 1,194.26 down to 1,194.00.</summary>
    [AvaloniaFact]
    public void A_class_packing_ledger_at_another_rate_is_taxed_in_its_own_group_and_the_round_off_stays_last()
    {
        var id = KeyInvoice(Seed(), "Pune Buyer", "B Packing Rounded", "2", "500.05");

        var c = Reload();
        Assert.Equal(
            [
                "Sales Cr 1000.10", "Pune Buyer Dr 1195.00", "Output CGST Cr 90.01", "Output SGST Cr 90.01",
                "Output CGST Cr 0.36", "Output SGST Cr 0.35", "Packing Cr 14.14", "Round Off Cr 0.03",
            ],
            Legs(c, id));
        Assert.Equal(["841370 1000.10 0.00 90.01 90.01", "998540 14.14 0.00 0.36 0.35"], Table12(c));
        Assert.Equal("1014.24 0.00 90.37 90.36", Gstr3b31a(c));
        Assert.Equal(["Pump 841370 1000.10", "Packing 998540 14.14", "Grand 1195.00"], Printed(c, id));
    }

    /// <summary>A class ledger with no GST block is not taxed (the vendor's step is "Ensure that these ledgers are enabled
    /// for GST"), exactly as before: Cartage 3 x 5.05 = 15.15 posts bare and the tax is the pump's alone.</summary>
    [AvaloniaFact]
    public void A_class_ledger_with_no_gst_block_stays_untaxed()
    {
        var id = KeyInvoice(Seed(), "Surat Buyer", "C Cartage", "3", "411.37");

        var c = Reload();
        Assert.Equal(["Sales Cr 1234.11", "Surat Buyer Dr 1471.40", "Output IGST Cr 222.14", "Cartage Cr 15.15"], Legs(c, id));
        Assert.Equal(["841370 1234.11 222.14 0.00 0.00"], Table12(c));
    }
}
