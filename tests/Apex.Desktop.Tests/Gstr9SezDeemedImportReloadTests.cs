using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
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
using Xunit;
using DomainLedger = Apex.Ledger.Domain.Ledger;

namespace Apex.Desktop.Tests;

/// <summary>
/// Wave 18 track nd — census 6.12, <c>T2-212</c> (1)-(3), schema v75: a party typed SEZ or deemed export, and a purchase
/// flagged as an import of goods, each get the GSTR-9 row and the annual-computation row the vendor names, and the
/// e-invoice its supply type. Every figure is read off the book RELOADED through a fresh <see cref="CompanyStorage"/>.
///
/// <para><b>Grounding.</b> Vendor (<c>help.tallysolutions.com/tally-prime/india-gst/gst-annual-computation-tally/</c>, last
/// updated 2026-04-15, opened by content 2026-12-21): rows <i>"SEZ supplies with payment of tax"</i>, <i>"SEZ supplies
/// without payment of tax"</i> (nature "Sales to SEZ – LUT/Bond"), <i>"Deemed exports"</i> and <i>"Import of goods
/// (including supplies from SEZs)"</i>, drawn for a registration type "with party type set to Deemed Export, Embassy/UN
/// Body or SEZ". Official form (CBIC, CGST Rules Part B forms, 01-06-2021): GSTR-9 4D <i>"Supply to SEZs on payment of
/// tax"</i>, 4E <i>"Deemed Exports"</i>, 5B <i>"Supply to SEZs without payment of tax"</i>, 6E <i>"Import of goods
/// (including supplies from SEZs)"</i>. IGST Act s.7(5): a supply to an SEZ is inter-State.</para>
/// </summary>
public sealed class Gstr9SezDeemedImportReloadTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ApexG9Sez_" + Guid.NewGuid().ToString("N"));
    private const string Name = "Sez Deemed Import Co";
    private static readonly DateOnly FyFrom = new(2025, 4, 1);
    private static readonly DateOnly FyTo = new(2026, 3, 31);
    private readonly Dictionary<string, Guid> _ids = new();

    public Gstr9SezDeemedImportReloadTests()
    {
        var c = CompanyFactory.CreateSeeded(Name, FyFrom);
        Fill(c);
        new CompanyStorage(_dir).Save(c);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
    }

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

    private static string GstinFor(string stateCode, string pan)
    {
        var body = stateCode + pan + "1Z";
        return body + Gstin.ComputeCheckDigit(body + "0");
    }

    /// <summary>Maharashtra book. S1 05-May SEZ 10,000.01 with IGST; S2 06-Jun SEZ one Widget (goods) 2,222.23 with no tax
    /// (LUT); S3 07-Jul
    /// SEZ 3,333.33 on which CGST / SGST was (wrongly) charged; S4 08-Aug deemed export 4,444.44 with CGST / SGST; P1
    /// 09-Sep import of goods 5,555.55 with IGST, flagged; P2 10-Sep local purchase 1,111.11, not flagged.</summary>
    private void Fill(Company c)
    {
        var gst = new GstService(c);
        gst.EnableGst(new GstConfig
        {
            HomeStateCode = "27", Gstin = GstinFor("27", "AAPFU0939F"), RegistrationType = GstRegistrationType.Regular,
            ApplicableFrom = FyFrom, Periodicity = GstReturnPeriodicity.Monthly,
        });
        DomainLedger Add(string name, string group, bool dr)
        {
            var l = new DomainLedger(Guid.NewGuid(), name, c.FindGroupByName(group)!.Id, Money.Zero, dr);
            c.AddLedger(l);
            return l;
        }
        DomainLedger Party(string name, bool debtor, string state, string? pan, GstPartyType type)
        {
            var l = Add(name, debtor ? "Sundry Debtors" : "Sundry Creditors", debtor);
            l.PartyGst = new PartyGstDetails
            {
                RegistrationType = pan is null ? GstRegistrationType.Unregistered : GstRegistrationType.Regular,
                Gstin = pan is null ? null : GstinFor(state, pan), StateCode = state, PartyType = type,
            };
            return l;
        }
        var consulting = Add("Consulting", "Sales Accounts", false);
        consulting.SalesPurchaseGst = new StockItemGstDetails
        { HsnSac = "998313", Taxability = GstTaxability.Taxable, RateBasisPoints = 1800, SupplyType = GstSupplyType.Services };
        var purchases = Add("Machinery Purchases", "Purchase Accounts", true);
        purchases.SalesPurchaseGst = new StockItemGstDetails
        { HsnSac = "847130", Taxability = GstTaxability.Taxable, RateBasisPoints = 1800, SupplyType = GstSupplyType.Goods };
        var goodsSales = Add("Goods Sales", "Sales Accounts", false);
        var inv = new InventoryService(c);
        var widget = inv.CreateStockItem("Widget", inv.CreateStockGroup("Goods").Id,
            inv.CreateSimpleUnit("Nos", "Numbers", unitQuantityCode: "NOS").Id);
        widget.Gst = new StockItemGstDetails
        { HsnSac = "847130", Taxability = GstTaxability.Taxable, RateBasisPoints = 1800, SupplyType = GstSupplyType.Goods };
        inv.AddOpeningBalance(widget.Id, c.MainLocation!.Id, 100m, Money.FromRupees(5_000m));
        var sez = Party("Pune Sez Unit", true, "27", "AAACR5055K", GstPartyType.Sez);
        var deemed = Party("Nagpur Exporter", true, "27", "AAACC1206D", GstPartyType.DeemedExport);
        var foreign = Party("Hamburg Supplier", false, "96", null, GstPartyType.NotApplicable);
        var local = Party("Nashik Vendor", false, "27", "AAECS1206D", GstPartyType.NotApplicable);
        var ledgers = new LedgerService(c);
        var number = 0;

        Guid Post(string key, VoucherBaseType type, DateOnly date, DomainLedger party, DomainLedger value, decimal amount,
            bool? inter, bool import = false, VoucherInventoryLine[]? stock = null)
        {
            var outward = type == VoucherBaseType.Sales;
            var lines = new List<EntryLine>();
            var tax = 0m;
            if (inter is { } i)
            {
                var t = gst.ComputeInvoiceTax([new GstService.TaxableLine(new Money(amount), 1800)], i,
                    outward ? GstTaxDirection.Output : GstTaxDirection.Input);
                lines.AddRange(t.TaxLines);
                tax = t.TotalTax.Amount;
            }
            lines.Insert(0, new EntryLine(value.Id, new Money(amount), outward ? DrCr.Credit : DrCr.Debit));
            lines.Insert(0, new EntryLine(party.Id, new Money(amount + tax), outward ? DrCr.Debit : DrCr.Credit));
            var v = new Voucher(Guid.NewGuid(), c.VoucherTypes.First(t => t.BaseType == type).Id, date, lines,
                number: ++number, partyId: party.Id, inventoryLines: stock);
            v.IsImportOfGoods = import;
            _ids[key] = ledgers.Post(v).Id;
            return v.Id;
        }

        Post("S1", VoucherBaseType.Sales, new(2025, 5, 5), sez, consulting, 10_000.01m, inter: true);
        // S2 is GOODS under LUT (one Widget, no tax posted): a zero-tax SERVICE supply reaches no GSTR-3B bucket at all.
        Post("S2", VoucherBaseType.Sales, new(2025, 6, 6), sez, goodsSales, 2_222.23m, inter: null,
            stock: [new VoucherInventoryLine(widget.Id, c.MainLocation!.Id, 1m, new Money(2_222.23m))]);
        Post("S3", VoucherBaseType.Sales, new(2025, 7, 7), sez, consulting, 3_333.33m, inter: false);
        Post("S4", VoucherBaseType.Sales, new(2025, 8, 8), deemed, consulting, 4_444.44m, inter: false);
        Post("P1", VoucherBaseType.Purchase, new(2025, 9, 9), foreign, purchases, 5_555.55m, inter: true, import: true);
        Post("P2", VoucherBaseType.Purchase, new(2025, 9, 10), local, purchases, 1_111.11m, inter: false);
    }

    private Company Reload()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var fresh = new CompanyStorage(_dir);
        return fresh.Load(fresh.ListCompanies().Single(e => e.Name == Name));
    }

    private static string F(GstAnnualFigures f) => string.Join("|", new[] { f.Taxable, f.Igst, f.Cgst, f.Sgst, f.Cess }
        .Select(m => m.Amount.ToString("0.00", CultureInfo.InvariantCulture)));

    /// <summary>4D, 4E, 5B and 6E on the record: each the year's share of a figure GSTR-9 already carried, with the SEZ
    /// supply that was charged CGST / SGST left out of 4D.</summary>
    [Fact]
    public void Gstr9_states_4D_4E_5B_and_6E_and_never_files_CGST_SGST_as_4D()
    {
        var g9 = Gstr9.Build(Reload(), FyFrom, FyTo);
        Assert.Equal(10_000.01m, g9.Table4DSezValue.Amount);
        Assert.Equal(1_800.00m, g9.Table4DSezIgst.Amount);
        Assert.Equal(4_444.44m, g9.Table4EDeemedExportValue.Amount);
        Assert.Equal(400.00m, g9.Table4EDeemedExportCgst.Amount);
        Assert.Equal(400.00m, g9.Table4EDeemedExportSgst.Amount);
        Assert.Equal(0m, g9.Table4EDeemedExportIgst.Amount);
        Assert.Equal(2_222.23m, g9.Table5BSezValue.Amount);
        Assert.Equal(1_000.00m, g9.Table6EImportOfGoodsIgst.Amount);

        // They are parts, never additions: Table 4 still holds all three taxed sales, Table 6 both purchases.
        Assert.Equal(10_000.01m + 3_333.33m + 4_444.44m, g9.Table4TaxableValue.Amount);
        Assert.Equal(1_800.00m, g9.Table4Igst.Amount);
        Assert.Equal(1_000.00m, g9.Table6Igst.Amount);
    }

    /// <summary>A book with an SEZ party and no import-of-goods purchase still states 4D, 4E and 5B: the party type alone
    /// is enough to have them computed.</summary>
    [Fact]
    public void The_party_type_alone_brings_the_SEZ_rows()
    {
        var c = Reload();
        c.RemoveVoucher(c.FindVoucher(_ids["P1"])!);
        Assert.DoesNotContain(c.Vouchers, v => v.IsImportOfGoods);
        var g9 = Gstr9.Build(c, FyFrom, FyTo);
        Assert.Equal(10_000.01m, g9.Table4DSezValue.Amount);
        Assert.Equal(4_444.44m, g9.Table4EDeemedExportValue.Amount);
        Assert.Equal(2_222.23m, g9.Table5BSezValue.Amount);
        Assert.Equal(0m, g9.Table6EImportOfGoodsIgst.Amount);
    }

    /// <summary>The annual computation: the SEZ, deemed-export and import rows hold their vouchers; the SEZ sale charged
    /// CGST / SGST is B2B, so 4D carries IGST only.</summary>
    [Fact]
    public void The_annual_computation_has_the_SEZ_deemed_export_and_import_rows()
    {
        var c = Reload();
        Dictionary<GstAnnualCategory, string> Rows(GstAnnualSection s) => GstAnnualComputation
            .CategoryRows(s, GstAnnualComputation.Contributions(c, FyFrom, FyTo, null, s))
            .Where(r => r.Kind is null).ToDictionary(r => r.Category, r => F(r.Figures));
        var outward = Rows(GstAnnualSection.OutwardTaxable);
        Assert.Equal("10000.01|1800.00|0.00|0.00|0.00", outward[GstAnnualCategory.SezWithPayment]);
        Assert.Equal("4444.44|0.00|400.00|400.00|0.00", outward[GstAnnualCategory.DeemedExport]);
        Assert.Equal("3333.33|0.00|300.00|300.00|0.00", outward[GstAnnualCategory.B2B]);
        Assert.Equal("2222.23|0.00|0.00|0.00|0.00", Rows(GstAnnualSection.OutwardNotTaxable)[GstAnnualCategory.SezWithoutPayment]);
        var itc = Rows(GstAnnualSection.ItcAvailed);
        Assert.Equal("0.00|1000.00|0.00|0.00|0.00", itc[GstAnnualCategory.ImportOfGoods]);
        Assert.Equal("0.00|0.00|100.00|100.00|0.00", itc[GstAnnualCategory.AllOtherItc]);
        Assert.Equal("SEZ supplies with payment of tax", GstAnnualComputation.CaptionOf(GstAnnualCategory.SezWithPayment, null)
            .Replace(" including credit/debit note", "", StringComparison.Ordinal));
    }

    /// <summary>The emitted GSTR-9 bytes carry the four parts in paisa.</summary>
    [Fact]
    public void The_emitted_GSTR9_JSON_carries_4D_4E_5B_and_6E()
    {
        var json = Encoding.UTF8.GetString(GstReturnJson.Gstr9(Reload(), FyFrom, FyTo));
        Assert.Contains("\"tbl4d_sez_value_paisa\": 1000001", json);
        Assert.Contains("\"tbl4d_sez_igst_paisa\": 180000", json);
        Assert.Contains("\"tbl4e_dexp_value_paisa\": 444444", json);
        Assert.Contains("\"tbl4e_dexp_cgst_paisa\": 40000", json);
        Assert.Contains("\"tbl5b_sez_value_paisa\": 222223", json);
        Assert.Contains("\"tbl6e_impg_igst_paisa\": 100000", json);
        Assert.DoesNotContain("tbl4e_dexp_igst_paisa", json);   // zero, not written
    }

    /// <summary>The e-invoice supply type: SEZWP with IGST, SEZWOP with no tax, DEXP for a deemed export, and B2B — never
    /// SEZWP — for the SEZ sale on which CGST / SGST was charged. Read off the INV-01 bytes.</summary>
    [Fact]
    public void The_INV01_supply_type_follows_the_party_type_and_the_posted_tax()
    {
        var c = Reload();
        var svc = new EInvoiceService(c);
        Assert.Equal(EInvoiceSupplyCategory.SezWithPayment, svc.ResolveSupplyCategory(c.FindVoucher(_ids["S1"])!));
        Assert.Equal(EInvoiceSupplyCategory.SezWithoutPayment, svc.ResolveSupplyCategory(c.FindVoucher(_ids["S2"])!));
        Assert.Equal(EInvoiceSupplyCategory.Regular, svc.ResolveSupplyCategory(c.FindVoucher(_ids["S3"])!));
        Assert.Equal(EInvoiceSupplyCategory.DeemedExport, svc.ResolveSupplyCategory(c.FindVoucher(_ids["S4"])!));
        string SupTyp(string key) => Encoding.UTF8.GetString(EInvoiceJson.BuildInv01(c, c.FindVoucher(_ids[key])!));
        Assert.Contains("\"SupTyp\": \"SEZWP\"", SupTyp("S1"));
        Assert.Contains("\"SupTyp\": \"SEZWOP\"", SupTyp("S2"));
        Assert.Contains("\"SupTyp\": \"B2B\"", SupTyp("S3"));
        Assert.Contains("\"SupTyp\": \"DEXP\"", SupTyp("S4"));
    }

    /// <summary>By keys: Annual Returns → GSTR-9 draws the 4D, 4E, 5B and 6E lines, and the GST Annual Computation shows
    /// the SEZ and import rows under their sections.</summary>
    [AvaloniaFact]
    public void The_GSTR9_form_and_annual_computation_show_the_rows_by_keys()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var vm = new MainWindowViewModel(new CompanyStorage(_dir));
        vm.ShowCompanySelect();
        var bound = vm.Menu.Count + 2;
        for (var i = 0; i < bound && vm.Company is null; i++)
        {
            if (vm.Menu[vm.SelectedIndex].Label == Name) vm.Menu[vm.SelectedIndex].Activate();
            else vm.MoveDown();
        }
        var w = new MainWindow { DataContext = vm, Width = 1440, Height = 900 };
        w.Show();
        try
        {
            vm.ShowGateway();
            KdKeys.Pump(w);
            KdKeys.ArrowToAndEnter(w, vm, "Statutory Reports");
            KdKeys.ArrowToAndEnter(w, vm, "Annual Returns");
            KdKeys.ArrowToAndEnter(w, vm, "GSTR-9");
            var lines = vm.Reports!.PayrollRows.Select(r => $"{r.Cells[0].Text}={r.Cells[1].Text}").ToList();
            Assert.Contains("4D  of which supplies to SEZ on payment of tax — taxable value=10,000.01", lines);
            Assert.Contains("4D  of which supplies to SEZ on payment of tax — IGST=1,800.00", lines);
            Assert.Contains("4E  of which deemed exports — taxable value=4,444.44", lines);
            Assert.Contains("5B  of which supplies to SEZ without payment of tax=2,222.23", lines);
            Assert.Contains("6E  of which import of goods — IGST=1,000.00", lines);

            KdKeys.Press(w, PhysicalKey.Escape);
            KdKeys.ArrowToAndEnter(w, vm, "GST Annual Computation");
            var rows = vm.Reports!.Rows.Select(r => $"{r.Col1.Trim()}={r.Col2}|{r.Col3}").ToList();
            Assert.Contains("SEZ supplies with payment of tax including credit/debit note=10,000.01|1,800.00", rows);
            Assert.Contains("Deemed exports including credit/debit note=4,444.44|", rows);
            Assert.Contains("SEZ supplies without payment of tax including credit/debit note=2,222.23|", rows);
            Assert.Contains("Import of goods (including supplies from SEZs)=|1,000.00", rows);
        }
        finally { w.Close(); }
    }

    /// <summary>The purchase screen offers the import-of-goods box on its realised GST summary band; ticking it there
    /// and accepting with the real Ctrl+A stores the flag on the posted purchase, read back off a fresh store.</summary>
    [AvaloniaFact]
    public void The_import_of_goods_box_is_ticked_on_the_purchase_screen_and_stored()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var vm = new MainWindowViewModel(new CompanyStorage(_dir));
        vm.ShowCompanySelect();
        var bound = vm.Menu.Count + 2;
        for (var i = 0; i < bound && vm.Company is null; i++)
        {
            if (vm.Menu[vm.SelectedIndex].Label == Name) vm.Menu[vm.SelectedIndex].Activate();
            else vm.MoveDown();
        }
        var w = new MainWindow { DataContext = vm, Width = 1440, Height = 900 };
        w.Show();
        try
        {
            vm.OpenVoucher(VoucherBaseType.Purchase);
            KdKeys.Pump(w);
            var entry = vm.VoucherEntry!;
            if (!entry.IsItemInvoice) { entry.ChangeMode(); KdKeys.Pump(w); }
            Assert.True(entry.ShowGstTotals, "Fixture guard: the GST summary band carries the box.");
            var box = w.GetVisualDescendants().OfType<CheckBox>().Single(b => b.Name == "ImportOfGoodsBox");
            Assert.True(box.IsEffectivelyVisible);
            box.IsChecked = true;
            KdKeys.Pump(w);
            Assert.True(entry.IsImportOfGoods);

            // Post it as a plain voucher (the flag is the screen's, whatever the grid): purchase Dr, supplier Cr.
            for (var i = 0; i < 4 && (entry.IsItemInvoice || entry.IsAccountingInvoice); i++) { entry.ChangeMode(); KdKeys.Pump(w); }
            Assert.False(entry.IsItemInvoice || entry.IsAccountingInvoice, "Fixture guard: the plain voucher grid.");
            var company = vm.Company!;
            entry.Lines[0].SelectedLedger = company.FindLedgerByName("Machinery Purchases");
            entry.Lines[0].Side = DrCr.Debit;
            entry.Lines[0].AmountText = "321.09";
            entry.Lines[1].SelectedLedger = company.FindLedgerByName("Hamburg Supplier");
            entry.Lines[1].Side = DrCr.Credit;
            entry.Lines[1].AmountText = "321.09";
            entry.Narration = "Import of goods by keys";
            KdKeys.Press(w, PhysicalKey.A, RawInputModifiers.Control);
            if (company.Vouchers.All(v => v.Narration != "Import of goods by keys")) KdKeys.Press(w, PhysicalKey.Y);
            Assert.True(company.Vouchers.Any(v => v.Narration == "Import of goods by keys"),
                $"not posted: screen={vm.CurrentScreen} message={entry.Message} mode={entry.Mode}");
        }
        finally { w.Close(); }

        var c = Reload();
        Assert.True(c.Vouchers.Single(v => v.Narration == "Import of goods by keys").IsImportOfGoods);
    }

    /// <summary>The ledger master offers the party type on its realised GST block; picking SEZ there and accepting with
    /// the real Ctrl+A stores it, and the master re-opens with it.</summary>
    [AvaloniaFact]
    public void The_party_type_is_picked_on_the_ledger_master_and_stored()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var vm = new MainWindowViewModel(new CompanyStorage(_dir));
        vm.ShowCompanySelect();
        var bound = vm.Menu.Count + 2;
        for (var i = 0; i < bound && vm.Company is null; i++)
        {
            if (vm.Menu[vm.SelectedIndex].Label == Name) vm.Menu[vm.SelectedIndex].Activate();
            else vm.MoveDown();
        }
        var w = new MainWindow { DataContext = vm, Width = 1440, Height = 900 };
        w.Show();
        try
        {
            vm.ShowLedgerMaster();
            KdKeys.Pump(w);
            var master = vm.LedgerMaster!;
            master.Name = "Goa Sez Developer";
            master.SelectedGroup = vm.Company!.FindGroupByName("Sundry Debtors");
            KdKeys.Pump(w);
            master.PartyGstin = GstinFor("30", "AAACR5055K");
            master.PartyRegistrationType = master.PartyRegistrationTypes.First(t => t.Value == GstRegistrationType.Regular);
            master.PartyState = master.PartyStates.First(s => s.Code == "30");
            var box = w.GetVisualDescendants().OfType<ComboBox>().Single(b => b.Name == "PartyGstPartyTypeBox");
            Assert.True(box.IsEffectivelyVisible);
            box.SelectedItem = master.PartyTypes.Single(t => t.Value == GstPartyType.Sez);
            KdKeys.Pump(w);
            Assert.Equal(GstPartyType.Sez, master.PartyType!.Value);
            KdKeys.Press(w, PhysicalKey.A, RawInputModifiers.Control);
            if (vm.Company.Ledgers.All(l => l.Name != "Goa Sez Developer")) KdKeys.Press(w, PhysicalKey.Y);
        }
        finally { w.Close(); }

        var c = Reload();
        Assert.Equal(GstPartyType.Sez, c.Ledgers.Single(l => l.Name == "Goa Sez Developer").PartyGst!.PartyType);
    }
}
