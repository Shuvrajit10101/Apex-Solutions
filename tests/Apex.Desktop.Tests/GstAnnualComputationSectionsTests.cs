using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Avalonia.Controls;
using Avalonia.Headless;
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
using static Apex.Desktop.Tests.GstAnnualSectionsBook;

namespace Apex.Desktop.Tests;

/// <summary>
/// Wave 17 track mc — census 6.12, T2-200 and T2-201 (IV-518..IV-524), on <see cref="GstAnnualSectionsBook"/> RELOADED
/// through a fresh <see cref="CompanyStorage"/>. Vendor
/// (<c>help.tallysolutions.com/tally-prime/india-gst/gst-annual-computation-tally/</c>, updated 2026-04-15, opened by
/// content 2026-12-19): the Total Vouchers lines, the category rows, "You can drill down from any category to view:" the
/// month-wise summary, the place of supply or supply-type breakup and the vouchers, the ITC reversal rows by rule, and for
/// each HSN/SAC the "Type of Supply", UQC and quantity.
/// </summary>
public sealed class GstAnnualComputationSectionsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ApexGacS_" + Guid.NewGuid().ToString("N"));
    private const string Name = "Annual Sections Co";
    private readonly Guid _branch;

    public GstAnnualComputationSectionsTests()
    {
        var c = CompanyFactory.CreateSeeded(Name, FyFrom);
        _branch = Fill(c);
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

    private Company Reload(string name = Name)
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var fresh = new CompanyStorage(_dir);
        return fresh.Load(fresh.ListCompanies().Single(e => e.Name == name));
    }

    private static string F(GstAnnualFigures f) => string.Join("|", new[] { f.Taxable, f.Igst, f.Cgst, f.Sgst, f.Cess }
        .Select(m => m.Amount.ToString("0.00", CultureInfo.InvariantCulture)));

    // ======================================================================== engine, on the reloaded book

    /// <summary>Every section of both registrations: the year on GSTR-9 = Σ months = Σ month registers = Σ categories =
    /// Σ breakup rows, and a category's supply / credit-note / debit-note rows sum to the category.</summary>
    [Fact]
    public void Every_grouping_of_every_section_foots_to_gstr9_for_both_registrations()
    {
        var c = Reload();
        foreach (var reg in new[] { GstRegistration.PrimaryId, _branch })
        {
            var ret = Gstr9.Build(c, FyFrom, FyTo, reg);
            foreach (var section in Enum.GetValues<GstAnnualSection>())
            {
                var annual = GstAnnualComputation.AnnualFigures(ret, section);
                var months = GstAnnualComputation.MonthlySummary(c, FyFrom, reg, section);
                Assert.Equal(F(annual), F(months.Aggregate(GstAnnualFigures.Zero, (s, m) => s.Plus(m.Figures))));
                foreach (var m in months)
                    Assert.True(GstAnnualComputation.Register(c, m.From, m.To, reg, section).Unattributed.IsZero, $"{section} {m.From}");

                var contributions = GstAnnualComputation.Contributions(c, FyFrom, FyTo, reg, section);
                var categories = GstAnnualComputation.CategoryRows(section, contributions);
                Assert.Equal(F(annual), F(categories.Where(r => r.Kind is null).Aggregate(GstAnnualFigures.Zero, (s, r) => s.Plus(r.Figures))));
                foreach (var net in categories.Where(r => r.Kind is null))
                {
                    var parts = categories.Where(r => r.Category == net.Category && r.Kind is not null).ToList();
                    if (parts.Count > 0)
                        Assert.Equal(F(net.Figures), F(parts.Aggregate(GstAnnualFigures.Zero, (s, r) => s.Plus(r.Figures))));
                }
                if (GstAnnualComputation.HasBreakup(section))
                    Assert.Equal(F(annual), F(GstAnnualComputation.Breakup(section, contributions)
                        .Aggregate(GstAnnualFigures.Zero, (s, r) => s.Plus(r.Figures))));
            }
        }
    }

    /// <summary>The category rows of the primary registration at hand-computed figures (taxable|IGST|CGST|SGST|cess).</summary>
    [Fact]
    public void Category_rows_carry_the_hand_computed_figures()
    {
        var c = Reload();
        string[] Rows(GstAnnualSection s, Guid? reg = null) => GstAnnualComputation
            .CategoryRows(s, GstAnnualComputation.Contributions(c, FyFrom, FyTo, reg ?? GstRegistration.PrimaryId, s))
            .Select(r => $"{r.Caption}={F(r.Figures)}").ToArray();

        Assert.Equal(
            [
                "B2C supplies to unregistered persons=1234.57|0.00|111.11|111.11|0.00",
                // 999.99 + 777.77 + 913.56 + 1000.01 + 321.09 supplied, less 456.78 + 222.22, plus 100.03.
                "B2B supplies to registered persons including credit/debit note=3433.45|100.23|242.23|242.23|0.00",
                "B2B supplies to registered persons=4012.42|164.44|255.57|255.56|0.00",
                "Credit notes issued to registered persons=-679.00|-82.22|-13.34|-13.33|0.00",
                "Debit notes issued to registered persons=100.03|18.01|0.00|0.00|0.00",
                "Exports with payment of tax including credit/debit note=2222.23|400.00|0.00|0.00|0.00",
                // Wave 18 nd (T2-212, v75): the vendor's SEZ and deemed-export rows, nil on a book with no such party.
                "SEZ supplies with payment of tax including credit/debit note=0.00|0.00|0.00|0.00|0.00",
                "Deemed exports including credit/debit note=0.00|0.00|0.00|0.00|0.00",
            ],
            Rows(GstAnnualSection.OutwardTaxable));
        Assert.Equal(
            [
                "Exports without payment of tax including credit/debit note=1000.10|0.00|0.00|0.00|0.00",
                "SEZ supplies without payment of tax including credit/debit note=0.00|0.00|0.00|0.00|0.00",   // T2-212
                "Exempted supplies including credit/debit note=217.28|0.00|0.00|0.00|0.00",
                "Exempted supplies=271.60|0.00|0.00|0.00|0.00",
                "Credit notes issued for exempted supplies=-54.32|0.00|0.00|0.00|0.00",
                "Nil rated supplies including credit/debit note=345.67|0.00|0.00|0.00|0.00",
                "Non-GST supplies including credit/debit note=456.79|0.00|0.00|0.00|0.00",
            ],
            Rows(GstAnnualSection.OutwardNotTaxable));
        Assert.Equal(
            [
                "Import of goods (including supplies from SEZs)=0.00|0.00|0.00|0.00|0.00",   // T2-212
                "Import of services=0.00|0.00|0.00|0.00|0.00",
                "Inward supplies liable to reverse charge=0.00|0.00|900.00|900.00|0.00",
                "Inward supplies from ISD=0.00|0.00|1500.01|1500.01|50.05",
                "All other ITC=0.00|0.00|202.54|202.54|0.00",
            ],
            Rows(GstAnnualSection.ItcAvailed));
        Assert.Equal(["Amount of ITC reclaimed=0.00|0.00|10.01|10.00|0.00"], Rows(GstAnnualSection.ItcReclaimed));
        Assert.Equal(
            [
                "Non-payment of consideration to supplier (Rule 37)=0.00|0.00|12.34|12.33|0.00",
                "ISD credit note received (Rule 39)=0.00|0.00|0.00|0.00|0.00",
                "Excess ITC claimed, exempt & non-business supplies (Rule 42)=0.00|0.00|101.01|101.02|0.00",
                "Capital goods being used for exempted supplies (Rule 43)=0.00|0.00|3.33|3.34|0.00",
                "Ineligible credit (Section 17(5))=0.00|45.67|0.00|0.00|1.11",
                "Other reversals=0.00|8.08|7.07|7.07|0.00",
            ],
            Rows(GstAnnualSection.ItcReversed));
        Assert.Contains("Excess ITC claimed, exempt & non-business supplies (Rule 42)=0.00|0.00|55.55|55.56|0.00",
            Rows(GstAnnualSection.ItcReversed, _branch));

        // Each rule row's three heads are GSTR-9's own figure for that rule.
        var ret = Gstr9.Build(c, FyFrom, FyTo, GstRegistration.PrimaryId);
        var byRule = GstAnnualComputation.CategoryRows(GstAnnualSection.ItcReversed,
                GstAnnualComputation.Contributions(c, FyFrom, FyTo, GstRegistration.PrimaryId, GstAnnualSection.ItcReversed))
            .ToDictionary(r => r.Category, r => r.Figures.TotalTax.Amount);
        Assert.Equal(ret.Table7Rule37.Amount, byRule[GstAnnualCategory.ReversalRule37]);
        Assert.Equal(ret.Table7Rule42.Amount, byRule[GstAnnualCategory.ReversalRule42]);
        Assert.Equal(ret.Table7Rule43.Amount, byRule[GstAnnualCategory.ReversalRule43]);
        Assert.Equal(ret.Table7Section17_5.Amount, byRule[GstAnnualCategory.ReversalSection17_5]);
        Assert.Equal(ret.Table7Other.Amount, byRule[GstAnnualCategory.ReversalOther]);
    }

    /// <summary>The breakup rows. A branch's LOCAL sale is placed in the branch's own State, not the head office's.</summary>
    [Fact]
    public void Breakup_rows_name_the_place_of_supply_from_the_issuing_registrations_state()
    {
        var c = Reload();
        string[] Rows(GstAnnualSection s, Guid reg) => GstAnnualComputation
            .Breakup(s, GstAnnualComputation.Contributions(c, FyFrom, FyTo, reg, s))
            .Select(r => $"{r.Caption}={r.Figures.Taxable.Amount.ToString("0.00", CultureInfo.InvariantCulture)}").ToArray();
        Assert.Equal(["24-Gujarat=556.81", "27-Maharashtra=4111.21", "96-Other Countries=2222.23"],
            Rows(GstAnnualSection.OutwardTaxable, GstRegistration.PrimaryId));
        Assert.Equal(["27-Maharashtra=1019.74", "96-Other Countries=1000.10"],
            Rows(GstAnnualSection.OutwardNotTaxable, GstRegistration.PrimaryId));
        Assert.Equal(["24-Gujarat=5135.70"], Rows(GstAnnualSection.OutwardTaxable, _branch));
        var rcm = Assert.Single(GstAnnualComputation.Breakup(GstAnnualSection.InwardReverseCharge,
            GstAnnualComputation.Contributions(c, FyFrom, FyTo, GstRegistration.PrimaryId, GstAnnualSection.InwardReverseCharge)));
        Assert.Equal("Intra-State=0.00|0.00|900.00|900.00|0.00", $"{rcm.Caption}={F(rcm.Figures)}");
    }

    /// <summary>T2-200 (1): the lines partition every voucher in the book, and each odd voucher stands where it should.</summary>
    [Fact]
    public void Total_vouchers_lines_partition_every_voucher_in_the_book()
    {
        var c = Reload();
        var seen = new List<Guid>();
        foreach (var reg in new[] { GstRegistration.PrimaryId, _branch })
        {
            var all = GstAnnualComputation.Vouchers(c, FyFrom, FyTo, reg);
            List<Guid> Of(GstAnnualVoucherLine line) =>
                GstAnnualComputation.VouchersOf(all, line).Select(e => e.VoucherId).OrderBy(x => x).ToList();
            List<Guid> Union(params GstAnnualVoucherLine[] lines) => lines.SelectMany(Of).OrderBy(x => x).ToList();

            Assert.Equal(Of(GstAnnualVoucherLine.Total),
                Union(GstAnnualVoucherLine.IncludedInReturn, GstAnnualVoucherLine.NotRelevant, GstAnnualVoucherLine.Uncertain));
            Assert.Equal(Of(GstAnnualVoucherLine.IncludedInReturn),
                Union(GstAnnualVoucherLine.IncludedInHsn, GstAnnualVoucherLine.IncompleteHsn, GstAnnualVoucherLine.HsnNotApplicable));
            seen.AddRange(Of(GstAnnualVoucherLine.Total));

            // Included in Return is exactly the vouchers behind the figures.
            var behind = Enum.GetValues<GstAnnualSection>()
                .SelectMany(s => GstAnnualComputation.Contributions(c, FyFrom, FyTo, reg, s)).Select(x => x.VoucherId)
                .Distinct().OrderBy(x => x).ToList();
            Assert.Equal(behind, Of(GstAnnualVoucherLine.IncludedInReturn));
        }
        Assert.Equal(c.Vouchers.Select(v => v.Id).Concat(c.InventoryVouchers.Select(v => v.Id)).OrderBy(x => x),
            seen.OrderBy(x => x));

        var primary = GstAnnualComputation.Vouchers(c, FyFrom, FyTo, GstRegistration.PrimaryId);
        string[] Reasons(GstAnnualVoucherLine line) => GstAnnualComputation.VouchersOf(primary, line)
            .Select(e => $"{e.Date.ToString("dd-MMM", CultureInfo.InvariantCulture)} {e.VoucherType}: {e.Reason}").ToArray();
        Assert.Equal(["01-Sep Sales: HSN/SAC not specified"], Reasons(GstAnnualVoucherLine.IncompleteHsn));
        Assert.Equal(
            ["02-Sep Sales: No GST details: not carried to this return", "03-Sep Journal: Posts to a GST ledger without GST details"],
            Reasons(GstAnnualVoucherLine.Uncertain));
        Assert.Equal(
            ["04-Sep Sales: Cancelled", "05-Sep Sales: Optional", "06-Sep Payment: No GST in this voucher", "07-Sep Delivery Note: Stock or order voucher"],
            Reasons(GstAnnualVoucherLine.NotRelevant));
        Assert.Equal(8, Reasons(GstAnnualVoucherLine.HsnNotApplicable).Length);   // the ISD receipt, six reversals, the reclaim
    }

    /// <summary>The shapes the main book does not hold, on their own reloaded book: an import of services and an inter-State
    /// reverse charge (the two ITC rows and the Inter-State supply type), an outward reverse-charge supply and a taxed
    /// advance, and an invoice whose freight ledger declares no SAC (incomplete).
    /// <para>🟡 Wave 18 nd (T2-211): the outward reverse-charge supply and the taxed advance were listed here as
    /// UNCERTAIN, because GSTR-9 carried neither. They are now read by Tables 5C and 4F, so both are INCLUDED. The
    /// reverse-charge supply is still not on the GSTR-1 HSN/SAC summary, which is Table 12's own scope (reported, not
    /// changed here); the advance receipt supplies nothing, so it has no HSN/SAC standing.</para></summary>
    [Fact]
    public void Import_of_services_inter_state_reverse_charge_advance_and_part_taxed_hsn_stand_where_they_should()
    {
        const string other = "Annual Shapes Co";
        var c = CompanyFactory.CreateSeeded(other, FyFrom);
        Fill(c);
        var ledgers = new LedgerService(c);
        Ledger.Domain.Ledger L(string name) => c.Ledgers.Single(l => l.Name == name);
        Ledger.Domain.Ledger Add(string name, string group, bool dr, StockItemGstDetails? block = null)
        {
            var l = new Ledger.Domain.Ledger(Guid.NewGuid(), name, c.FindGroupByName(group)!.Id, Money.Zero, dr) { SalesPurchaseGst = block };
            c.AddLedger(l);
            return l;
        }
        static StockItemGstDetails Sac(string code, int rate, bool reverseCharge = false) => new()
        {
            HsnSac = code, Taxability = GstTaxability.Taxable, RateBasisPoints = rate, SupplyType = GstSupplyType.Services,
            ReverseChargeApplicable = reverseCharge,
        };
        void Post(VoucherBaseType type, DateOnly date, Ledger.Domain.Ledger party, IEnumerable<EntryLine> lines,
            VoucherInventoryLine[]? stock = null, Guid? id = null) =>
            ledgers.Post(new Voucher(id ?? Guid.NewGuid(), c.VoucherTypes.First(t => t.BaseType == type).Id, date, lines.ToList(),
                number: 900 + date.Day, partyId: party.Id, inventoryLines: stock ?? []));
        void Inward(DateOnly date, Ledger.Domain.Ledger expense, Ledger.Domain.Ledger supplier, decimal value, RcmService.SupplyKind kind)
        {
            var rcm = new RcmService(c).BuildReverseCharge(new Money(value), null, expense, supplier.PartyGst, date, kind);
            Post(VoucherBaseType.Purchase, date, supplier, new EntryLine[]
            { new(expense.Id, new Money(value), DrCr.Debit), new(supplier.Id, new Money(value), DrCr.Credit) }.Concat(rcm.Lines));
        }

        Inward(new DateOnly(2025, 11, 1), Add("Software Import", "Indirect Expenses", true, Sac("998314", 1800)), L("Dubai Buyer"),
            1_000.01m, RcmService.SupplyKind.ImportOfServices);
        Inward(new DateOnly(2025, 11, 2), L("Legal Fees"), L("Surat Vendor"), 2_000.02m, RcmService.SupplyKind.Domestic);
        var pune = L("Pune Buyer");
        Post(VoucherBaseType.Sales, new DateOnly(2025, 11, 3), pune, new EntryLine[]
        {
            new(pune.Id, new Money(700.07m), DrCr.Debit),
            new(Add("Haulage", "Sales Accounts", false, Sac("996791", 500, reverseCharge: true)).Id, new Money(700.07m), DrCr.Credit),
        });
        var receipt = Guid.NewGuid();
        var advance = new AdvanceReceiptService(c).BuildAdvanceReceipt(receipt, true, new Money(100.05m), 1800, false, Maharashtra);
        Post(VoucherBaseType.Receipt, new DateOnly(2025, 11, 4), pune, new EntryLine[]
        { new(L("Bank").Id, new Money(118.06m), DrCr.Debit), new(pune.Id, new Money(118.06m), DrCr.Credit) }.Concat(advance.TaxLines), id: receipt);
        var tax = new GstService(c).ComputeInvoiceTax([new(new Money(400.04m), 1800), new(new Money(50.05m), 500)], false, GstTaxDirection.Output);
        Post(VoucherBaseType.Sales, new DateOnly(2025, 11, 5), pune, new EntryLine[]
        {
            new(pune.Id, new Money(450.09m + tax.TotalTax.Amount), DrCr.Debit), new(L("Goods Sales").Id, new Money(400.04m), DrCr.Credit),
            // No GST block on the ledger: one that declares a SAC has its own row since wave 18 (T2-210).
            new(Add("Freight Out", "Indirect Incomes", false).Id, new Money(50.05m), DrCr.Credit),
        }.Concat(tax.TaxLines), [new(c.StockItems.Single(i => i.Name == "Widget Std").Id, c.MainLocation!.Id, 1m, new Money(400.04m))]);
        new CompanyStorage(_dir).Save(c);

        c = Reload(other);
        IReadOnlyList<GstAnnualContribution> Of(GstAnnualSection s) =>
            GstAnnualComputation.Contributions(c, FyFrom, FyTo, GstRegistration.PrimaryId, s);
        var credit = GstAnnualComputation.CategoryRows(GstAnnualSection.ItcAvailed, Of(GstAnnualSection.ItcAvailed));
        Assert.Equal("0.00|180.00|0.00|0.00|0.00", F(credit.Single(r => r.Category == GstAnnualCategory.ImportOfServices).Figures));
        Assert.Equal("0.00|360.00|900.00|900.00|0.00", F(credit.Single(r => r.Category == GstAnnualCategory.ReverseChargeItc).Figures));
        Assert.Equal(["Inter-State=0.00|540.00|0.00|0.00|0.00", "Intra-State=0.00|0.00|900.00|900.00|0.00"],
            GstAnnualComputation.Breakup(GstAnnualSection.InwardReverseCharge, Of(GstAnnualSection.InwardReverseCharge))
                .Select(r => $"{r.Caption}={F(r.Figures)}").ToArray());
        var ret = Gstr9.Build(c, FyFrom, FyTo, GstRegistration.PrimaryId);
        foreach (var s in Enum.GetValues<GstAnnualSection>())
            Assert.Equal(F(GstAnnualComputation.AnnualFigures(ret, s)), F(GstAnnualComputation.Sum(Of(s))));
        Assert.Equal(
            [
                "01-Nov Included Included ", "02-Nov Included Included ",
                "03-Nov Included Incomplete Not on the HSN/SAC summary",
                "04-Nov Included NotApplicable ",
                "05-Nov Included Incomplete Part of the tax is not on the HSN/SAC summary",
            ],
            GstAnnualComputation.Vouchers(c, new DateOnly(2025, 11, 1), new DateOnly(2025, 11, 30), GstRegistration.PrimaryId)
                .Where(e => e.VoucherType != "GST Stat Adjustment")
                .Select(e => $"{e.Date.ToString("dd-MMM", CultureInfo.InvariantCulture)} {e.Status} {e.HsnStatus} {e.Reason}").ToArray());
    }

    /// <summary>The filed GSTR-9 JSON for both registrations is the one the base commit ea200f4d writes for this same book.
    /// The two hashes were taken by running <see cref="GstAnnualSectionsBook"/> in a copy of that commit (line ends
    /// normalised, since the writer indents with the platform's).</summary>
    [Fact]
    public void Filed_gstr9_json_is_byte_identical_to_the_base_commit()
    {
        var c = Reload();
        string Hash(Guid reg) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            Encoding.UTF8.GetString(GstReturnJson.Gstr9(c, FyFrom, FyTo, reg)).Replace("\r\n", "\n"))));
        Assert.Equal("BA64AC654EB5E1114A1E96FB46A4477BC0BA457A43BA36D526142BCD95C8FCC3", Hash(GstRegistration.PrimaryId));
        Assert.Equal("1A4065312DA30C534C0B3E99F07E2EB88BBD408476FB6F28D0740AF5D747455D", Hash(_branch));
    }

    // ======================================================================== real keys, fresh store

    private (MainWindowViewModel Vm, MainWindow W) OpenReport()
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
        Assert.NotNull(vm.Company);
        var w = new MainWindow { DataContext = vm, Width = 1440, Height = 900 };
        w.Show();
        vm.ShowGateway();
        KdKeys.Pump(w);
        KdKeys.ArrowToAndEnter(w, vm, "Statutory Reports");
        KdKeys.ArrowToAndEnter(w, vm, "Annual Returns");
        KdKeys.ArrowToAndEnter(w, vm, "GST Annual Computation");
        Assert.Equal(ReportKind.GstAnnualComputation, vm.Reports!.Kind);
        return (vm, w);
    }

    /// <summary>Walks the real Down / Up keys to the row whose label is <paramref name="label"/> (bounded by the row count),
    /// presses Enter, returns the new level.</summary>
    private static ReportsViewModel Open(MainWindow w, MainWindowViewModel vm, string label)
    {
        var r = vm.Reports!;
        for (var i = 0; i <= r.Rows.Count; i++)
        {
            if (r.SelectedRow is { } sel && sel.Col1.Trim() == label)
            {
                KdKeys.Press(w, PhysicalKey.Enter);
                return vm.Reports!;
            }
            var target = r.Rows.ToList().FindIndex(x => x.Col1.Trim() == label && x.CanDrill);
            var at = r.SelectedRow is { } current ? r.Rows.IndexOf(current) : -1;
            KdKeys.Press(w, target < at ? PhysicalKey.ArrowUp : PhysicalKey.ArrowDown);
        }
        Assert.Fail($"'{label}' was not reachable with the Down key. Rows: {string.Join(" / ", r.Rows.Select(x => x.Col1))}");
        return r;
    }

    private static ReportRow Row(ReportsViewModel r, string label) => r.Rows.Single(x => x.Col1.Trim() == label);

    private static string Cells(ReportRow r) => $"{r.Col2}|{r.Col3}|{r.Col4}|{r.Col5}|{r.Col6}|{r.Col7}";

    private static ReportRow[] Vouchers(ReportsViewModel r) =>
        r.Rows.Where(x => x.DrillVoucherId != Guid.Empty || x.DrillInventoryVoucherId != Guid.Empty).ToArray();

    /// <summary>The text the window is actually drawing in the column of <paramref name="r"/>.</summary>
    private static string[] Drawn(MainWindow w, ReportsViewModel r) => w.GetVisualDescendants().OfType<Grid>()
        .Where(g => g.Name == "GstAnnualComputationPane" && ReferenceEquals(g.DataContext, r))
        .SelectMany(g => g.GetVisualDescendants().OfType<TextBlock>())
        .Where(t => t.IsEffectivelyVisible && t.Bounds.Width > 0).Select(t => t.Text ?? string.Empty).ToArray();

    private static string Csv(ReportsViewModel r) => Encoding.UTF8.GetString(CsvWriter.Write(ReportTabularProjector.Project(r)));

    /// <summary>T2-200 (1) by keys: the counts on screen and in the CSV, then Total → voucher types → vouchers → a voucher,
    /// the uncertain list → its voucher, and the not-relevant list → a stock voucher.</summary>
    [AvaloniaFact]
    public void Total_vouchers_drills_by_type_to_its_vouchers_by_keys()
    {
        var (vm, w) = OpenReport();
        try
        {
            var summary = vm.Reports!;
            Assert.Equal(
                [
                    "Total Vouchers=30", "Included in Return=24", "Included in HSN/SAC Summary=15", "Incomplete HSN/SAC information=1",
                    "HSN/SAC not applicable (stat adjustments)=8", "Not relevant for this Report=4",
                    "Uncertain Transactions (Corrections needed)=2",
                ],
                summary.Rows.Where(r => r.Col8.Length > 0).Select(r => $"{r.Col1.Trim()}={r.Col8}").ToArray());
            Assert.Contains("Vouchers", Drawn(w, summary));
            Assert.Contains("30", Drawn(w, summary));
            Assert.Contains("Particulars,Vouchers,Taxable Value,IGST,CGST,SGST/UTGST,Cess,Total Tax", Csv(summary));
            Assert.Contains("Uncertain Transactions (Corrections needed),2,", Csv(summary));

            var types = Open(w, vm, "Total Vouchers");
            Assert.Equal(GstAnnualComputationLevel.VoucherTypes, types.GstAnnualComputationLevel);
            var counts = types.Rows.Where(r => r.CanDrill).ToDictionary(r => r.Col1, r => int.Parse(r.Col8, CultureInfo.InvariantCulture));
            Assert.Equal(12, counts["Sales"]);
            Assert.Equal(1, counts["Delivery Note"]);
            Assert.Equal(30, counts.Values.Sum());
            Assert.Equal("30", types.Rows.Single(r => r.IsTotal).Col8);

            var notes = Open(w, vm, "Credit Note");
            Assert.Equal(GstAnnualComputationLevel.VoucherList, notes.GstAnnualComputationLevel);
            Assert.Equal(counts["Credit Note"], Vouchers(notes).Length);
            KdKeys.Press(w, PhysicalKey.Enter);   // the first note is highlighted
            if (vm.CurrentScreen != Screen.VoucherDetail) { KdKeys.Press(w, PhysicalKey.ArrowDown); KdKeys.Press(w, PhysicalKey.Enter); }
            Assert.Equal(Screen.VoucherDetail, vm.CurrentScreen);
            Assert.Equal(Vouchers(notes)[0].DrillVoucherId, vm.VoucherDetail!.VoucherId);
            for (var i = 0; i < 3; i++) KdKeys.Press(w, PhysicalKey.Escape);
            Assert.Same(summary, vm.Reports);

            var uncertain = Open(w, vm, "Uncertain Transactions (Corrections needed)");
            Assert.Equal(2, Vouchers(uncertain).Length);
            Assert.All(Vouchers(uncertain), r => Assert.Contains("—", r.Col1));
            KdKeys.Press(w, PhysicalKey.Escape);

            var other = Open(w, vm, "Not relevant for this Report");
            var stock = Vouchers(other).Single(r => r.DrillInventoryVoucherId != Guid.Empty);
            Open(w, vm, stock.Col1);
            Assert.Equal(Screen.InventoryVoucherDetail, vm.CurrentScreen);
        }
        finally { w.Close(); }
    }

    /// <summary>T2-200 (2)/(3) by keys: a category → its months and its place-of-supply rows → the vouchers of one place →
    /// a voucher; and a category's month → its vouchers. Every level equals the category row it came from.</summary>
    [AvaloniaFact]
    public void A_category_drills_to_months_place_of_supply_and_vouchers_by_keys()
    {
        var (vm, w) = OpenReport();
        try
        {
            var ret = Gstr9.Build(vm.Company!, FyFrom, FyTo, GstRegistration.PrimaryId);
            const string b2b = "B2B supplies to registered persons including credit/debit note";
            var summary = vm.Reports!;
            Assert.Equal("3,433.45|100.23|242.23|242.23||584.69", Cells(Row(summary, b2b)));
            Assert.Equal(IndianFormat.Amount(ret.Table4TaxableValue),
                summary.Rows.Single(r => r.Col1.StartsWith("4  ", StringComparison.Ordinal)).Col2);

            var months = Open(w, vm, b2b);
            Assert.Equal(GstAnnualComputationLevel.SectionMonths, months.GstAnnualComputationLevel);
            Assert.Equal("3,433.45", months.Rows.Single(r => r.IsTotal).Col2);
            Assert.Equal("2,691.32", Row(months, "April 2025").Col2);       // 999.99 + 777.77 + 913.56
            Assert.Contains(months.Rows, r => r.IsHeader && r.Col1 == "Place of supply");
            Assert.Equal("556.81|100.23||||100.23", Cells(Row(months, "24-Gujarat")));
            Assert.Equal("2,876.64||242.23|242.23||484.46", Cells(Row(months, "27-Maharashtra")));

            var gujarat = Open(w, vm, "24-Gujarat");
            Assert.Equal(new[] { "913.56|164.44", "-456.78|-82.22", "100.03|18.01" },
                Vouchers(gujarat).Select(r => $"{r.Col2}|{r.Col3}").ToArray());
            Assert.Equal("556.81", gujarat.Rows.Single(r => r.IsTotal).Col2);
            Open(w, vm, Vouchers(gujarat)[2].Col1);
            Assert.Equal(Screen.VoucherDetail, vm.CurrentScreen);
            Assert.Equal(Vouchers(gujarat)[2].DrillVoucherId, vm.VoucherDetail!.VoucherId);
            for (var i = 0; i < 2; i++) KdKeys.Press(w, PhysicalKey.Escape);
            Assert.Same(months, vm.Reports);

            var may = Open(w, vm, "May 2025");   // the mixed invoice's taxed line only; the B2C sale of May is not B2B
            Assert.Equal("1,000.01", Assert.Single(Vouchers(may)).Col2);
            for (var i = 0; i < 2; i++) KdKeys.Press(w, PhysicalKey.Escape);

            var notes = Open(w, vm, "Credit notes issued to registered persons");
            Assert.Equal("-679.00", notes.Rows.Single(r => r.IsTotal).Col2);
        }
        finally { w.Close(); }
    }

    /// <summary>T2-200 (4) by keys: Table 7 shows its three heads, one row per rule, and a rule drills to its vouchers.</summary>
    [AvaloniaFact]
    public void Itc_reversal_shows_its_heads_and_drills_by_rule_to_the_voucher_by_keys()
    {
        var (vm, w) = OpenReport();
        try
        {
            var ret = Gstr9.Build(vm.Company!, FyFrom, FyTo, GstRegistration.PrimaryId);
            var summary = vm.Reports!;
            var seven = Row(summary, "7  ITC reversed and ineligible ITC declared");
            Assert.Equal("|53.75|123.75|123.76|1.11|301.26", Cells(seven));
            Assert.Equal(IndianFormat.Amount(ret.Table7ItcReversed), seven.Col7);
            Assert.Contains(summary.Rows, r => r.Col1.Trim() == "ISD credit note received (Rule 39)");

            var months = Open(w, vm, "Excess ITC claimed, exempt & non-business supplies (Rule 42)");
            Assert.Equal("||101.01|101.02||202.03", Cells(Row(months, "September 2025")));
            Assert.DoesNotContain(months.Rows, r => r.Col1 == "Place of supply");
            var register = Open(w, vm, "September 2025");
            var only = Assert.Single(Vouchers(register));
            Assert.Equal("||101.01|101.02||202.03", Cells(only));
            Open(w, vm, only.Col1);
            Assert.Equal(Screen.VoucherDetail, vm.CurrentScreen);
            for (var i = 0; i < 3; i++) KdKeys.Press(w, PhysicalKey.Escape);
            Assert.Same(summary, vm.Reports);

            var section = Open(w, vm, "7  ITC reversed and ineligible ITC declared");
            Assert.Equal(IndianFormat.Amount(ret.Table7ItcReversed), section.Rows.Single(r => r.IsTotal).Col7);
        }
        finally { w.Close(); }
    }

    /// <summary>IV-461's gap closed by keys: the branch's own summary, its section drill and its Table 7 foot to ITS GSTR-9.</summary>
    [AvaloniaFact]
    public void A_branch_registrations_sections_are_reached_and_foot_to_its_own_gstr9_by_keys()
    {
        var (vm, w) = OpenReport();
        try
        {
            var ret = Gstr9.Build(vm.Company!, FyFrom, FyTo, _branch);
            var summary = vm.Reports!;
            var link = summary.Rows.Single(r => r.CanDrill && r.Col1.StartsWith("Gujarat Registration", StringComparison.Ordinal));
            var branch = Open(w, vm, link.Col1);
            Assert.NotSame(summary, branch);
            Assert.Contains(GstinFor(Gujarat, "AABCC1206D"), branch.Subtitle);
            Assert.Equal("5,135.70", IndianFormat.Amount(ret.Table4TaxableValue));
            Assert.Equal("5,135.70", branch.Rows.Single(r => r.Col1.StartsWith("4  ", StringComparison.Ordinal)).Col2);
            Assert.Equal(IndianFormat.Amount(ret.Table6ItcAvailed),
                branch.Rows.Single(r => r.Col1.StartsWith("6  ", StringComparison.Ordinal)).Col7);
            Assert.Equal("||55.55|55.56||111.11", Cells(Row(branch, "7  ITC reversed and ineligible ITC declared")));

            var months = Open(w, vm, "4  Outward supplies on which tax is payable");
            Assert.Equal("5,135.70", months.Rows.Single(r => r.IsTotal).Col2);
            Assert.Equal("5,135.70", Row(months, "24-Gujarat").Col2);
            var april = Open(w, vm, "April 2025");
            Assert.Equal("4,567.89", Assert.Single(Vouchers(april)).Col2);
        }
        finally { w.Close(); }
    }

    /// <summary>T2-201 by keys: both HSN/SAC summaries draw Type of Supply, UQC and Quantity in their own columns, and the
    /// CSV and the printed page carry them.</summary>
    [AvaloniaFact]
    public void Both_hsn_summaries_carry_type_of_supply_uqc_and_quantity_on_screen_print_and_export()
    {
        var (vm, w) = OpenReport();
        try
        {
            var primary = vm.Company!.Gst!.PrimaryRegistration!;
            var ret = Gstr9.Build(vm.Company!, FyFrom, FyTo, primary.Id);
            var registration = $"{primary.Name}  ·  GSTIN {primary.Gstin}";

            Open(w, vm, "17  HSN/SAC summary of outward supplies");
            var outward = Open(w, vm, registration);
            Assert.Equal(
                [
                    "(none)  Odd Part  @ 18%|Goods|NOS|3|321.09",
                    "0401  Milk  @ 0%|Goods|NOS|4|217.28",
                    "847130  Widget Std  @ 0%|Goods|NOS|2|1,000.10",
                    "847130  Widget Lite  @ 12%|Goods|NOS|5|555.55",
                    "847130  Widget Std  @ 18%|Goods|NOS|6|2,556.81",
                    "998313  Consulting  @ 18%|Services|||3,456.80",
                    "999112  Nil Rated Services  @ 0%|Services|||345.67",
                    "999299  Non GST Services  @ 0%|Services|||456.79",
                ],
                outward.Rows.Where(r => r.CanDrill).Select(r => $"{r.Col1}|{r.Secondary}|{r.Col8}|{r.Amount}|{r.Col2}").ToArray());
            Assert.Equal(IndianFormat.AmountAlways(ret.Table17TaxableValue), outward.Rows.Single(r => r.IsTotal).Col2);

            var drawn = Drawn(w, outward);
            foreach (var text in new[] { "Type of Supply", "UQC", "Quantity", "Goods", "Services", "NOS" })
                Assert.Contains(text, drawn);
            Assert.DoesNotContain("Vouchers", drawn);   // the other grid is not showing under this one

            const string band = "Particulars,Type of Supply,UQC,Quantity,Taxable Value,IGST,CGST,SGST/UTGST,Cess,Total Tax";
            var csv = Csv(outward);
            Assert.Contains(band, csv);
            Assert.Contains("847130  Widget Lite  @ 12%,Goods,NOS,5,555.55,,33.33,33.33,,66.66", csv);
            Assert.Contains("998313  Consulting  @ 18%,Services,,,3456.80,", csv);
            var page = ReportPrintProjector.Project(outward);
            Assert.Equal(band.Split(','), page.Columns.Select(x => x.Header).ToArray());

            var tx = Open(w, vm, "847130  Widget Lite  @ 12%");
            Assert.Equal(["7|777.77", "-2|-222.22"], Vouchers(tx).Select(r => $"{r.Amount}|{r.Col2}").ToArray());
            Assert.All(Vouchers(tx), r => Assert.Equal("Goods|NOS", $"{r.Secondary}|{r.Col8}"));
            for (var i = 0; i < 3; i++) KdKeys.Press(w, PhysicalKey.Escape);

            Open(w, vm, "18  HSN/SAC summary of inward supplies");
            var inward = Open(w, vm, registration);
            Assert.Equal(["847130  Widget Std  @ 18%|Goods|NOS|9|2,250.45", "998211  Legal Fees  @ 18%|Services|||10,000.01"],
                inward.Rows.Where(r => r.CanDrill).Select(r => $"{r.Col1}|{r.Secondary}|{r.Col8}|{r.Amount}|{r.Col2}").ToArray());
            Assert.Equal(IndianFormat.AmountAlways(ret.Table18TaxableValue), inward.Rows.Single(r => r.IsTotal).Col2);
            Assert.Contains("847130  Widget Std  @ 18%,Goods,NOS,9,2250.45,,202.54,202.54,,405.08", Csv(inward));
        }
        finally { w.Close(); }
    }

    /// <summary>T2-200 (5) by keys: Ctrl+J lists the uncertain vouchers; Alt+J opens the reversal screen beside the report, a
    /// reversal posted there is on the report's Table 7 when Esc returns, and is in the book on disk.</summary>
    [AvaloniaFact]
    public void Ctrl_J_lists_exceptions_and_Alt_J_posts_a_reversal_the_report_then_shows()
    {
        var (vm, w) = OpenReport();
        try
        {
            var summary = vm.Reports!;
            KdKeys.Press(w, PhysicalKey.J, RawInputModifiers.Control);
            Assert.Equal(Screen.GstAnnualComputationMenu, vm.CurrentScreen);
            KdKeys.Press(w, PhysicalKey.J, RawInputModifiers.Control);   // a second press stacks nothing
            KdKeys.ArrowToAndEnter(w, vm, "Uncertain Transactions (Corrections needed)");
            Assert.Equal(Screen.Report, vm.CurrentScreen);
            Assert.Equal(2, Vouchers(vm.Reports!).Length);
            KdKeys.Press(w, PhysicalKey.Escape);
            Assert.Same(summary, vm.Reports);

            KdKeys.Press(w, PhysicalKey.J, RawInputModifiers.Alt);
            KdKeys.ArrowToAndEnter(w, vm, "Post ITC Reversal");
            Assert.Equal(Screen.PostItcReversal, vm.CurrentScreen);
            Assert.False(vm.IsReportContext);   // the report's own keys are off while the posting screen is up
            var form = vm.PostItcReversal!;
            form.Kind = ItcReversalPostKind.Rule42;
            form.Period = "2026-01";
            form.CgstText = "20.02";
            form.SgstText = "20.02";
            form.ExemptTurnoverText = "0";
            form.TotalTurnoverText = "100";
            KdKeys.Press(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.True(form.LastActionSucceeded, form.Message);
            KdKeys.Press(w, PhysicalKey.Escape);

            Assert.Same(summary, vm.Reports);
            Assert.Equal(Screen.Report, vm.CurrentScreen);
            // Rule 42: D1 = 0 and D2 = 5% of 20.02 = 1.00 a head, on top of 101.01 and 101.02.
            Assert.Equal("||102.01|102.02||204.03",
                Cells(Row(summary, "Excess ITC claimed, exempt & non-business supplies (Rule 42)")));
            Assert.Equal("303.26", Row(summary, "7  ITC reversed and ineligible ITC declared").Col7);
            Assert.Equal("31", Row(summary, "Total Vouchers").Col8);
            Assert.Equal(303.26m, Gstr9.Build(Reload(), FyFrom, FyTo, GstRegistration.PrimaryId).Table7ItcReversed.Amount);
        }
        finally { w.Close(); }
    }

    /// <summary>The posting screens Alt+J opens are drawn ONCE, in their own column: the report's column still shows the
    /// report and nothing over it. A column opened over one and closed again leaves it working, and an ISD credit recorded
    /// there is on the report's Table 6 when Esc returns.</summary>
    [AvaloniaFact]
    public void Alt_J_screens_are_drawn_in_their_own_column_and_not_over_the_report()
    {
        var (vm, w) = OpenReport();
        try
        {
            var summary = vm.Reports!;
            foreach (var (label, screen) in new[]
                     { ("Post ITC Reversal", Screen.PostItcReversal), ("Record ISD Credit", Screen.RecordIsdCredit) })
            {
                KdKeys.Press(w, PhysicalKey.J, RawInputModifiers.Alt);
                KdKeys.ArrowToAndEnter(w, vm, label);
                Assert.Equal(screen, vm.CurrentScreen);
                string[] HostColumns() => w.GetVisualDescendants().OfType<ContentControl>()
                    .Where(c => c.Content is PostItcReversalViewModel or RecordIsdCreditViewModel && c.IsEffectivelyVisible)
                    .Select(c => (c.DataContext as GatewayColumn)?.Title ?? "?").ToArray();
                Assert.Equal([label], HostColumns());
                Assert.Contains("Total Vouchers", Drawn(w, summary).Select(x => x.Trim()));

                KdKeys.Press(w, PhysicalKey.G, RawInputModifiers.Control);   // Switch To, over the posting screen
                Assert.Equal(Screen.SwitchTo, vm.CurrentScreen);
                KdKeys.Press(w, PhysicalKey.Escape);
                Assert.Equal(screen, vm.CurrentScreen);
                Assert.Equal([label], HostColumns());
                if (screen != Screen.PostItcReversal) continue;
                var reversal = vm.Columns[^1].PostItcReversal!;   // the form still drawn answers Ctrl+A: an empty period is refused
                Assert.True(string.IsNullOrEmpty(reversal.Message));
                reversal.Period = string.Empty;
                KdKeys.Press(w, PhysicalKey.A, RawInputModifiers.Control);
                Assert.Equal("Enter the return period (yyyy-MM).", reversal.Message);
                KdKeys.Press(w, PhysicalKey.Escape);
            }

            var form = vm.RecordIsdCredit!;
            form.DocumentNumberText = "ISD/2";
            form.CgstText = "7.07";
            form.SgstText = "7.08";
            form.SelectedCounterpart = form.CounterpartOptions.Single(l => l.Name == "Head Office Account");
            KdKeys.Press(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.True(form.LastActionSucceeded, form.Message);
            KdKeys.Press(w, PhysicalKey.Escape);
            Assert.Same(summary, vm.Reports);
            Assert.Equal("||1,507.08|1,507.09|50.05|3,014.17", Cells(Row(summary, "Inward supplies from ISD")));
        }
        finally { w.Close(); }
    }
}
