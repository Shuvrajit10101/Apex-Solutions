using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
using DomainLedger = Apex.Ledger.Domain.Ledger;

namespace Apex.Desktop.Tests;

/// <summary>
/// Wave 16 track la — census 6.12 O1-O4 (IV-458..IV-462): the <b>GST Annual Computation</b>. Vendor
/// (<c>help.tallysolutions.com/tally-prime/india-gst/gst-annual-computation-tally/</c>, updated 2026-04-15, opened by
/// content 2026-12-08): "You can drill down from any section to view the overall summary, monthly-summary, voucher
/// register, and vouchers"; "Drill down from Outward or Inward Supplies, and then select the required GST
/// registration."; "Press F5 to switch between Summary View and Registration Period View."; "In case a HSN/SAC has
/// multiple tax rates, each rate is shown separately."
///
/// <para><b>The book</b> (odd paisa; two registrations; every figure read off the book RELOADED through a fresh
/// <see cref="CompanyStorage"/>). Primary (Maharashtra): sale SAC 998313 @ 18% 1,234.57 (FY day 6, CGST/SGST 111.11),
/// sale SAC 998313 @ 12% 2,345.67 (day 18, 140.74), sale 998313 @ 18% 3,456.79 (day 32, May, 311.11), exempt sale SAC
/// 999293 987.65 (day 44, May), purchase SAC 998314 @ 18% 1,111.11 (day 50, May, input 100.00). Branch (Gujarat): sale
/// 998313 @ 18% 4,567.89 (day 24, April, 411.11) and 998313 @ 12% 567.81 (day 62, June, 34.07).</para>
/// </summary>
public sealed class GstAnnualComputationTests : IDisposable
{
    private const string Maharashtra = "27";
    private const string Gujarat = "24";
    private const string Sac = "998313";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ApexGac_" + Guid.NewGuid().ToString("N"));
    private readonly string _name;
    private readonly DateOnly _fyFrom;
    private readonly Guid _branchId;
    private readonly Guid _aprilSale18;

    private static string GstinFor(string stateCode, string pan)
    {
        var body = stateCode + pan + "1Z";
        return body + Gstin.ComputeCheckDigit(body + "0");
    }

    public GstAnnualComputationTests()
    {
        var storage = new CompanyStorage(_dir);
        var vm = new MainWindowViewModel(storage);
        vm.NewCompanyName = "Gac " + Guid.NewGuid().ToString("N")[..6];
        vm.CreateCompany();
        var c = vm.Company!;
        _name = c.Name;
        _fyFrom = c.FinancialYearStart;
        c.BooksBeginFrom = _fyFrom;

        var gst = new GstService(c);
        gst.EnableGst(new GstConfig
        {
            HomeStateCode = Maharashtra,
            Gstin = GstinFor(Maharashtra, "AAPFU0939F"),
            RegistrationType = GstRegistrationType.Regular,
            ApplicableFrom = _fyFrom,
            Periodicity = GstReturnPeriodicity.Monthly,
        });
        var branch = new GstRegistration(Guid.NewGuid(), "Gujarat Registration", Gujarat,
            GstinFor(Gujarat, "AABCC1206D"), GstRegistrationType.Regular, _fyFrom);
        c.Gst!.AddRegistration(branch);
        c.Gst!.EnsureValid();
        _branchId = branch.Id;

        DomainLedger Add(string name, string group, bool dr)
        {
            var l = new DomainLedger(Guid.NewGuid(), name, c.FindGroupByName(group)!.Id, Money.Zero, dr);
            c.AddLedger(l);
            return l;
        }
        var s18 = Add("Consulting 18", "Sales Accounts", false);
        s18.SalesPurchaseGst = new StockItemGstDetails
        { HsnSac = Sac, Taxability = GstTaxability.Taxable, RateBasisPoints = 1800, SupplyType = GstSupplyType.Services };
        var s12 = Add("Consulting 12", "Sales Accounts", false);
        s12.SalesPurchaseGst = new StockItemGstDetails
        { HsnSac = Sac, Taxability = GstTaxability.Taxable, RateBasisPoints = 1200, SupplyType = GstSupplyType.Services };
        var exempt = Add("Training Exempt", "Sales Accounts", false);
        exempt.SalesPurchaseGst = new StockItemGstDetails
        { HsnSac = "999293", Taxability = GstTaxability.Exempt, SupplyType = GstSupplyType.Services };
        var p18 = Add("Inward Services 18", "Purchase Accounts", true);
        p18.SalesPurchaseGst = new StockItemGstDetails
        { HsnSac = "998314", Taxability = GstTaxability.Taxable, RateBasisPoints = 1800, SupplyType = GstSupplyType.Services };

        var debtorMh = Add("Mumbai Client", "Sundry Debtors", true);
        debtorMh.PartyGst = new PartyGstDetails
        { RegistrationType = GstRegistrationType.Regular, Gstin = GstinFor(Maharashtra, "AAACS1206D"), StateCode = Maharashtra };
        var debtorGj = Add("Surat Client", "Sundry Debtors", true);
        debtorGj.PartyGst = new PartyGstDetails
        { RegistrationType = GstRegistrationType.Regular, Gstin = GstinFor(Gujarat, "AADCS1206D"), StateCode = Gujarat };
        var creditor = Add("Pune Vendor", "Sundry Creditors", false);
        creditor.PartyGst = new PartyGstDetails
        { RegistrationType = GstRegistrationType.Regular, Gstin = GstinFor(Maharashtra, "AAECS1206D"), StateCode = Maharashtra };

        var ledgers = new LedgerService(c);
        var salesType = c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Sales).Id;
        var purchaseType = c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Purchase).Id;
        var number = 0;

        Guid Sale(DomainLedger income, DomainLedger party, decimal value, int rate, int day, Guid? reg)
        {
            var lines = new List<EntryLine>();
            var total = value;
            if (rate > 0)
            {
                var tax = gst.ComputeInvoiceTax(
                    new[] { new GstService.TaxableLine(Money.FromRupees(value), rate) }, false, GstTaxDirection.Output);
                lines.AddRange(tax.TaxLines);
                total += tax.TotalTax.Amount;
            }
            lines.Insert(0, new EntryLine(income.Id, Money.FromRupees(value), DrCr.Credit));
            lines.Insert(0, new EntryLine(party.Id, Money.FromRupees(total), DrCr.Debit));
            var v = new Voucher(Guid.NewGuid(), salesType, _fyFrom.AddDays(day), lines, number: ++number, partyId: party.Id);
            if (reg is { } r) v.GstRegistrationId = r;
            ledgers.Post(v);
            return v.Id;
        }

        _aprilSale18 = Sale(s18, debtorMh, 1_234.57m, 1800, 6, null);
        Sale(s12, debtorMh, 2_345.67m, 1200, 18, null);
        Sale(s18, debtorMh, 3_456.79m, 1800, 32, null);
        Sale(exempt, debtorMh, 987.65m, 0, 44, null);
        Sale(s18, debtorGj, 4_567.89m, 1800, 24, branch.Id);
        Sale(s12, debtorGj, 567.81m, 1200, 62, branch.Id);

        var ptax = gst.ComputeInvoiceTax(
            new[] { new GstService.TaxableLine(Money.FromRupees(1_111.11m), 1800) }, false, GstTaxDirection.Input);
        var plines = new List<EntryLine>
        {
            new(p18.Id, Money.FromRupees(1_111.11m), DrCr.Debit),
            new(creditor.Id, Money.FromRupees(1_111.11m + ptax.TotalTax.Amount), DrCr.Credit),
        };
        plines.AddRange(ptax.TaxLines);
        ledgers.Post(new Voucher(Guid.NewGuid(), purchaseType, _fyFrom.AddDays(50), plines, number: 1, partyId: creditor.Id));

        storage.Save(c);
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

    private Company Reload()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var fresh = new CompanyStorage(_dir);
        return fresh.Load(fresh.ListCompanies().Single(e => e.Name == _name));
    }

    private DateOnly FyTo => _fyFrom.AddYears(1).AddDays(-1);

    private static string Amt(Money m) => IndianFormat.Amount(m);

    // ======================================================================== engine, on the reloaded book

    /// <summary>O1 footing: for every drillable section and both registrations, the twelve months sum to the GSTR-9
    /// table, and each month's voucher register sums to that month with nothing unattributed.</summary>
    [Fact]
    public void Every_level_of_every_section_foots_to_gstr9_on_the_reloaded_book_for_both_registrations()
    {
        var c = Reload();
        foreach (var reg in new[] { c.Gst!.PrimaryRegistration!.Id, _branchId })
        {
            var ret = Gstr9.Build(c, _fyFrom, FyTo, reg);
            foreach (var section in Enum.GetValues<GstAnnualSection>())
            {
                var annual = GstAnnualComputation.AnnualFigures(ret, section);
                var months = GstAnnualComputation.MonthlySummary(c, _fyFrom, reg, section);
                Assert.Equal(annual, months.Aggregate(GstAnnualFigures.Zero, (s, m) => s.Plus(m.Figures)));
                var registers = GstAnnualFigures.Zero;
                foreach (var m in months)
                {
                    var register = GstAnnualComputation.Register(c, m.From, m.To, reg, section);
                    Assert.True(register.Unattributed.IsZero, $"{section} {m.From}: unattributed {register.Unattributed}");
                    Assert.Equal(m.Figures, register.MonthFigure);
                    registers = register.Rows.Aggregate(registers, (s, r) => s.Plus(r.Figures));
                }
                Assert.Equal(annual, registers);
            }
        }

        var primary = Gstr9.Build(c, _fyFrom, FyTo, c.Gst!.PrimaryRegistration!.Id);
        Assert.Equal(7_037.03m, primary.Table4TaxableValue.Amount);
        Assert.Equal(562.96m, primary.Table4Cgst.Amount);
        Assert.Equal(987.65m, primary.Table5ExemptNilNonGst.Amount);
        Assert.Equal(100.00m, primary.Table6Cgst.Amount);
    }

    /// <summary>O4: SAC 998313 carries two rates, so it is two rows; per HSN the rate rows sum to GSTR-9 Table 17's
    /// row exactly, and each rate row's vouchers sum to it. Inward likewise against Table 18.</summary>
    [Fact]
    public void Each_rate_of_an_hsn_is_its_own_row_and_the_rate_rows_foot_to_tables_17_and_18()
    {
        var c = Reload();
        foreach (var reg in new[] { c.Gst!.PrimaryRegistration!.Id, _branchId })
        {
            var ret = Gstr9.Build(c, _fyFrom, FyTo, reg);
            foreach (var inward in new[] { false, true })
            {
                var table = inward ? ret.Table18InwardHsn : ret.Table17Hsn;
                var rows = GstAnnualComputation.HsnSummary(c, _fyFrom, FyTo, reg, inward);
                foreach (var h in table)
                {
                    var byRate = rows.Where(r => r.HsnSac == h.HsnSac).ToList();
                    Assert.NotEmpty(byRate);
                    Assert.Equal(new GstAnnualFigures(h.TaxableValue, h.Igst, h.Cgst, h.Sgst, h.Cess),
                        byRate.Aggregate(GstAnnualFigures.Zero, (s, r) => s.Plus(r.Figures)));
                }
                Assert.Equal(table.Count, rows.Select(r => r.HsnSac).Distinct().Count());
                foreach (var r in rows)
                {
                    var tx = GstAnnualComputation.HsnTransactions(c, _fyFrom, FyTo, reg, inward, r.HsnSac, r.RateBasisPoints);
                    Assert.Equal(r.Figures, tx.Aggregate(GstAnnualFigures.Zero, (s, t) => s.Plus(t.Figures)));
                }
                var periods = GstAnnualComputation.HsnPeriods(c, _fyFrom, reg, inward);
                Assert.Equal(rows.Aggregate(GstAnnualFigures.Zero, (s, r) => s.Plus(r.Figures)),
                    periods.Aggregate(GstAnnualFigures.Zero, (s, m) => s.Plus(m.Figures)));
            }
        }

        var primaryRows = GstAnnualComputation.HsnSummary(c, _fyFrom, FyTo, c.Gst!.PrimaryRegistration!.Id, inward: false);
        Assert.Equal(
            new[] { $"{Sac}@1200=2345.67/140.74", $"{Sac}@1800=4691.36/422.22", "999293@0=987.65/0.00" },
            primaryRows.Select(r => $"{r.HsnSac}@{r.RateBasisPoints}={r.Figures.Taxable.Amount:0.00}/{r.Figures.Cgst.Amount:0.00}")
                .ToArray());
    }

    // ======================================================================== real keys, fresh store

    private (MainWindowViewModel Vm, MainWindow W) OpenShell()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var vm = new MainWindowViewModel(new CompanyStorage(_dir));
        vm.ShowCompanySelect();
        var bound = vm.Menu.Count + 2;
        for (var i = 0; i < bound && vm.Company is null; i++)
        {
            if (vm.Menu[vm.SelectedIndex].Label == _name) vm.Menu[vm.SelectedIndex].Activate();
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

    /// <summary>Presses the real Down key until the highlighted row matches, bounded by the row count.</summary>
    private static void DownTo(MainWindow w, ReportsViewModel r, Func<ReportRow, bool> match)
    {
        for (var i = 0; i <= r.Rows.Count; i++)
        {
            if (r.SelectedRow is { } sel && match(sel)) return;
            KdKeys.Press(w, PhysicalKey.ArrowDown);
        }
        Assert.Fail("No row matching the predicate was reachable with the Down key.");
    }

    private static ListBox RealisedList(MainWindow w, ReportsViewModel r) =>
        w.GetVisualDescendants().OfType<ListBox>().First(lb => Equals(lb.Tag, "drill") && ReferenceEquals(lb.ItemsSource, r.Rows));

    /// <summary>O1 by keys: section 4 → April → the voucher register → the voucher, each level's figures equal to the
    /// GSTR-9 / GSTR-3B figure of the reloaded book, read off the realised grid.</summary>
    [AvaloniaFact]
    public void Section_to_month_to_register_to_voucher_by_keys_foots_to_gstr9_table_4_on_a_fresh_store()
    {
        var (vm, w) = OpenShell();
        try
        {
            var c = vm.Company!;
            var ret = Gstr9.Build(c, _fyFrom, FyTo, c.Gst!.PrimaryRegistration!.Id);
            var summary = vm.Reports!;
            var t4 = summary.Rows.Single(r => r.Col1.StartsWith("4  ", StringComparison.Ordinal));
            Assert.Equal(Amt(ret.Table4TaxableValue), t4.Col2);
            Assert.Equal("7,037.03", t4.Col2);
            Assert.Equal(Amt(ret.Table4Cgst), t4.Col4);
            Assert.Equal(Amt(ret.Table5ExemptNilNonGst),
                summary.Rows.Single(r => r.Col1.StartsWith("5  ", StringComparison.Ordinal)).Col2);
            Assert.Contains(t4, RealisedList(w, summary).Items.Cast<ReportRow>());

            DownTo(w, summary, r => ReferenceEquals(r, t4));
            KdKeys.Press(w, PhysicalKey.Enter);
            var months = vm.Reports!;
            Assert.NotSame(summary, months);
            Assert.Equal(GstAnnualComputationLevel.SectionMonths, months.GstAnnualComputationLevel);
            var april = months.Rows.First(r => r.CanDrill);
            Assert.Equal("251.85", april.Col4);                       // 111.11 + 140.74
            Assert.Equal(Amt(ret.Table4Cgst), months.Rows.Single(r => r.IsTotal).Col4);
            Assert.DoesNotContain(months.Rows, r => r.Col1.StartsWith("Difference", StringComparison.Ordinal));

            DownTo(w, months, r => ReferenceEquals(r, april));
            KdKeys.Press(w, PhysicalKey.Enter);
            var register = vm.Reports!;
            Assert.Equal(GstAnnualComputationLevel.SectionRegister, register.GstAnnualComputationLevel);
            Assert.Equal(new[] { "1,234.57|111.11", "2,345.67|140.74" },
                register.Rows.Where(r => r.DrillVoucherId != Guid.Empty).Select(r => $"{r.Col2}|{r.Col4}").ToArray());
            Assert.Equal("251.85", register.Rows.Single(r => r.IsTotal).Col4);
            Assert.DoesNotContain(register.Rows, r => r.Col1.StartsWith("Not attributed", StringComparison.Ordinal));

            DownTo(w, register, r => r.DrillVoucherId == _aprilSale18);
            KdKeys.Press(w, PhysicalKey.Enter);
            Assert.Equal(Screen.VoucherDetail, vm.CurrentScreen);
            Assert.Equal(_aprilSale18, vm.VoucherDetail!.VoucherId);

            KdKeys.Press(w, PhysicalKey.Escape);
            Assert.Same(register, vm.Reports);
        }
        finally { w.Close(); }
    }

    /// <summary>O2/O3/O4 by keys: 17 → choose the Gujarat registration → Summary View with one row per rate → F5 →
    /// Registration Period View → June → the 12% row → its voucher. Figures foot to the branch's GSTR-9 Table 17.</summary>
    [AvaloniaFact]
    public void Hsn_summary_choose_registration_then_F5_period_view_then_rate_row_to_voucher_by_keys_on_a_fresh_store()
    {
        var (vm, w) = OpenShell();
        try
        {
            var c = vm.Company!;
            var branchRet = Gstr9.Build(c, _fyFrom, FyTo, _branchId);
            var summary = vm.Reports!;
            DownTo(w, summary, r => r.Col1.StartsWith("17  ", StringComparison.Ordinal));
            KdKeys.Press(w, PhysicalKey.Enter);

            var regs = vm.Reports!;
            Assert.Equal(GstAnnualComputationLevel.HsnRegistrations, regs.GstAnnualComputationLevel);
            Assert.Equal(2, regs.Rows.Count(r => r.CanDrill));
            DownTo(w, regs, r => r.Col1.StartsWith("Gujarat Registration", StringComparison.Ordinal));
            KdKeys.Press(w, PhysicalKey.Enter);

            var view = vm.Reports!;
            Assert.Equal(GstAnnualComputationLevel.HsnSummaryView, view.GstAnnualComputationLevel);
            var rateRows = view.Rows.Where(r => r.CanDrill).Select(r => $"{r.Col1}|{r.Col2}|{r.Col3}").ToArray();
            Assert.Equal(new[] { $"{Sac}  Consulting 12  @ 12%|567.81|", $"{Sac}  Consulting 18  @ 18%|4,567.89|" },
                rateRows);
            var t17 = Assert.Single(branchRet.Table17Hsn);
            Assert.Equal(IndianFormat.AmountAlways(t17.TaxableValue), view.Rows.Single(r => r.IsTotal).Col2);
            Assert.Equal(IndianFormat.AmountAlways(t17.TotalTax), view.Rows.Single(r => r.IsTotal).Col7);

            KdKeys.Press(w, PhysicalKey.F5);
            Assert.Same(view, vm.Reports);
            Assert.Equal(GstAnnualComputationLevel.HsnPeriodView, view.GstAnnualComputationLevel);
            Assert.Equal(Screen.Report, vm.CurrentScreen);   // F5 did not open a Payment voucher
            Assert.Equal(IndianFormat.AmountAlways(t17.TaxableValue), view.Rows.Single(r => r.IsTotal).Col2);
            var june = view.Rows.Single(r => r.CanDrill && r.Col1.StartsWith("June", StringComparison.Ordinal));
            Assert.Equal("567.81", june.Col2);

            DownTo(w, view, r => ReferenceEquals(r, june));
            KdKeys.Press(w, PhysicalKey.Enter);
            var period = vm.Reports!;
            Assert.Equal(GstAnnualComputationLevel.HsnPeriod, period.GstAnnualComputationLevel);
            DownTo(w, period, r => r.Col1.Contains("@ 12%", StringComparison.Ordinal));
            KdKeys.Press(w, PhysicalKey.Enter);

            var tx = vm.Reports!;
            Assert.Equal(GstAnnualComputationLevel.HsnTransactions, tx.GstAnnualComputationLevel);
            var only = Assert.Single(tx.Rows, r => r.DrillVoucherId != Guid.Empty);
            Assert.Equal("567.81|34.07|34.07", $"{only.Col2}|{only.Col4}|{only.Col5}");
            DownTo(w, tx, r => ReferenceEquals(r, only));
            KdKeys.Press(w, PhysicalKey.Enter);
            Assert.Equal(Screen.VoucherDetail, vm.CurrentScreen);
            Assert.Equal(only.DrillVoucherId, vm.VoucherDetail!.VoucherId);
        }
        finally { w.Close(); }
    }

    /// <summary>The exported CSV of the Summary View carries its captions and a row per rate. Wave 17 mc (T2-201): the
    /// Type of Supply, UQC and Quantity columns stand between the label and the figures, blank units for a service.</summary>
    [Fact]
    public void The_summary_view_csv_carries_one_row_per_rate_under_its_captions()
    {
        var c = Reload();
        var r = new ReportsViewModel(c, ReportKind.GstAnnualComputation);
        r.ShowGstAnnualComputationLevel(new GstAnnualComputationDrill(GstAnnualComputationLevel.HsnSummaryView,
            _fyFrom, FyTo, c.Gst!.PrimaryRegistration!.Id));
        var csv = Encoding.UTF8.GetString(CsvWriter.Write(ReportTabularProjector.Project(r)));
        Assert.Contains("Particulars,Type of Supply,UQC,Quantity,Taxable Value,IGST,CGST,SGST/UTGST,Cess,Total Tax", csv);
        Assert.Contains($"{Sac}  Consulting 12  @ 12%,Services,,,2345.67,,140.74,140.74,,281.48", csv);
        Assert.Contains($"{Sac}  Consulting 18  @ 18%,Services,,,4691.36,,422.22,422.22,,844.44", csv);
    }
}
