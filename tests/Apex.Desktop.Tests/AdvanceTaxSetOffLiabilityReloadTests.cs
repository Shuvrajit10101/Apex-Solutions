using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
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
using Xunit;

namespace Apex.Desktop.Tests;

/// <summary>
/// <b>Wave 20 track qc — T2-237 (census 6.9): one output-tax liability on GSTR-3B, both set-off screens and QRMP.</b>
/// GSTR-3B 3.1(a) carries the net tax on advances since wave 19; Run Set-Off, ITC Set-Off and the QRMP self-assessment read
/// the outward supplies alone, so they understated the tax payable and left it standing on the Output ledgers. The figures
/// are read off the emitted GSTR-3B JSON, the posted journals and the page of the book RELOADED through a fresh
/// <see cref="CompanyStorage"/> (<see cref="AdvanceSetOffBook"/>).
///
/// <para><b>Grounds for a head below zero</b> (opened by content 2026-12-24): CBIC Circular 26/26/2017-GST para 4, "The
/// amount remaining for adjustment, if any, may be adjusted in the return(s) in FORM GSTR-3B of subsequent month(s)";
/// Notification 12/2024-Central Tax para 32, Table 6.1 column 3, "Adjustment of negative liability of previous tax
/// period".</para>
/// </summary>
public sealed class AdvanceTaxSetOffLiabilityReloadTests : IDisposable
{
    private const string Name = "Advance Set-Off Co";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ApexAdvSetOff_" + Guid.NewGuid().ToString("N"));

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

    private void Create(GstReturnPeriodicity periodicity = GstReturnPeriodicity.Monthly)
    {
        var c = CompanyFactory.CreateSeeded(Name, AdvanceSetOffBook.FyFrom);
        AdvanceSetOffBook.Fill(c, periodicity: periodicity);
        new CompanyStorage(_dir).Save(c);
    }

    private (CompanyStorage Storage, Company Company) Reload()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var fresh = new CompanyStorage(_dir);
        return (fresh, fresh.Load(fresh.ListCompanies().Single(e => e.Name == Name)));
    }

    private static string A(decimal rupees) => rupees.ToString("#,##0.00", CultureInfo.InvariantCulture);

    /// <summary>One month's filed tax off the emitted GSTR-3B JSON, 3.1(a) + 3.1(b): "cgst sgst igst".</summary>
    private static string Filed(Company c, DateOnly month)
    {
        using var j = JsonDocument.Parse(GstReturnJson.Gstr3b(c, month, month.AddMonths(1).AddDays(-1)));
        decimal R(string key) => j.RootElement.TryGetProperty(key, out var p) ? p.GetInt64() / 100m : 0m;
        return $"{A(R("tbl3_1a_camt_paisa"))} {A(R("tbl3_1a_samt_paisa"))} {A(R("tbl3_1a_iamt_paisa") + R("tbl3_1b_iamt_paisa"))}";
    }

    /// <summary>The Output CGST / SGST / IGST ledgers' signed closing balances at the month end (credit negative).</summary>
    private static string OutputBalances(Company c, DateOnly month)
    {
        var gst = new GstService(c);
        return string.Join(" ", new[] { GstTaxHead.Central, GstTaxHead.State, GstTaxHead.Integrated }.Select(h =>
            A(LedgerBalances.SignedClosing(c, gst.FindTaxLedger(h, GstTaxDirection.Output)!, month.AddMonths(1).AddDays(-1)))));
    }

    private static RunSetOffViewModel OpenPeriod(CompanyStorage storage, Company c, DateOnly month)
    {
        var page = new RunSetOffViewModel(c, storage);
        page.SelectedPeriod = page.Periods.Single(p => p.MonthStart == month);
        return page;
    }

    private static string Liability(RunSetOffViewModel p) => $"{p.LiabCgstText} {p.LiabSgstText} {p.LiabIgstText}";

    /// <summary>
    /// The year, month by month, each on a freshly reloaded book: the liability Run Set-Off states is the one the month's
    /// GSTR-3B files, and once run (and, in April, the cash discharged) the Output ledgers stand at 0.00. September files
    /// −66.67 / −66.66: nothing is payable, nothing is posted, the text says what is carried, and October is reduced by it.
    /// December's IGST −1,000.00 does not touch December's CGST / SGST; it reduces January's IGST.
    /// </summary>
    [Fact]
    public void Run_set_off_discharges_the_filed_liability_and_clears_the_output_ledgers_to_the_paisa()
    {
        Create();
        void Run(int year, int month, string filed, string payable, string balancesAfter, string? note = null)
        {
            var at = new DateOnly(year, month, 1);
            var (storage, c) = Reload();
            Assert.Equal(filed, Filed(c, at));
            var page = OpenPeriod(storage, c, at);
            Assert.Equal(payable, Liability(page));
            if (note is null) Assert.DoesNotContain("forward to the next period", page.StatusText);
            else Assert.Contains(note, page.StatusText);
            if (page.Allocation.TotalCash > 0)
            {
                foreach (var (head, paisa) in new[] { (GstTaxHead.Central, page.Allocation.CashCgst), (GstTaxHead.State, page.Allocation.CashSgst) })
                {
                    page.ChallanHead = head;
                    page.ChallanAmountText = (paisa / 100m).ToString("0.00", CultureInfo.InvariantCulture);
                    page.Cpin = "25CPIN00000000001";
                    page.Cin = "CIN" + head;
                    Assert.True(page.DepositChallan(), page.Message);
                }
            }
            if (payable == "0.00 0.00 0.00")
            {
                Assert.False(page.PostSetOff());
                Assert.Contains("No output tax is payable", page.Message);
            }
            else
            {
                var cash = page.Allocation.TotalCash;
                Assert.True(page.PostSetOff(), page.Message);
                if (cash > 0) Assert.True(page.PayResidualCash(), page.Message);
            }
            Assert.Equal(balancesAfter, OutputBalances(Reload().Company, at));
        }

        const string zero = "0.00 0.00 0.00";
        Run(2025, 4, "900.00 900.00 0.00", "900.00 900.00 0.00", zero);
        Run(2025, 6, "211.11 211.11 0.00", "211.11 211.11 0.00", zero);
        Run(2025, 7, "0.00 0.00 1,000.00", "0.00 0.00 1,000.00", zero);
        Run(2025, 8, "66.67 66.66 0.00", "66.67 66.66 0.00", zero);
        Run(2025, 9, "-66.67 -66.66 0.00", zero, "66.67 66.66 0.00",
            "carried forward to the next period: CGST ₹66.67, SGST/UTGST ₹66.66.");
        Run(2025, 10, "90.09 90.09 0.00", "23.42 23.43 0.00", zero);
        Run(2025, 12, "180.01 180.00 -1,000.00", "180.01 180.00 0.00", "0.00 0.00 1,000.00",
            "carried forward to the next period: IGST ₹1,000.00.");
        Run(2026, 1, "0.00 0.00 1,400.00", "0.00 0.00 400.00", zero);

        // The April journal, off the reloaded book: the whole ITC against 900.00 a head, the rest paid from the cash ledger.
        var (_, after) = Reload();
        Assert.Equal(
            ["2025-04 Central 45001", "2025-04 State 45000", "2025-06 Central 21111", "2025-06 State 21111"],
            after.GstSetoffLines.Where(l => string.CompareOrdinal(l.Period, "2025-07") < 0)
                .OrderBy(l => l.Period).ThenBy(l => l.LiabilityHead).Select(l => $"{l.Period} {l.LiabilityHead} {l.AmountPaisa}"));
    }

    /// <summary>The operator's own path on the real window: open Run Set-Off (April is the first active month) and press
    /// Ctrl+A. The journal read back off the reloaded book uses the April ITC against the advance's tax. Before, the
    /// period showed no liability at all and Ctrl+A was refused.</summary>
    [AvaloniaFact]
    public void Ctrl_A_on_run_set_off_posts_the_journal_against_the_advance_tax()
    {
        Create();
        var (storage, _) = Reload();
        var vm = new MainWindowViewModel(storage);
        vm.ShowCompanySelect();
        vm.Menu.Single(m => m.Label == Name).Activate();
        var w = new MainWindow { DataContext = vm, Width = 1440, Height = 900 };
        w.Show();
        try
        {
            vm.OpenRunSetOff();
            Assert.Equal("2025-04", vm.RunSetOff!.SelectedPeriod!.Period);
            KdKeys.Press(w, PhysicalKey.A, RawInputModifiers.Control);
        }
        finally { w.Close(); }

        var c = Reload().Company;
        var journal = c.FindVoucher(c.GstSetoffLines.Select(l => l.VoucherId).Distinct().Single())!;
        Assert.Equal(new DateOnly(2025, 4, 30), journal.Date);
        Assert.Equal(
            ["Output CGST Debit 450.01", "Input CGST Credit 450.01", "Output SGST Debit 450.00", "Input SGST Credit 450.00"],
            journal.Lines.Select(l => $"{c.FindLedger(l.LedgerId)!.Name} {l.Side} {A(l.Amount.Amount)}"));
    }

    /// <summary>
    /// The yearly ITC Set-Off report, by its own rows: each head is the sum of the twelve months Run Set-Off states (March's
    /// refund does not undo February's 300.00), and what is left below zero is shown carried forward. The next year brings
    /// it in.
    /// </summary>
    [Fact]
    public void The_yearly_itc_set_off_report_states_the_sum_of_the_months()
    {
        Create();
        var (storage, c) = Reload();
        var page = new ItcSetOffReportViewModel(c);
        var months = Enumerable.Range(0, 12).Select(i => OpenPeriod(storage, c, AdvanceSetOffBook.FyFrom.AddMonths(i)).Demand).ToList();
        Assert.Equal(168_121, months.Sum(d => d.LiabCgst));
        Assert.Equal(168_120, months.Sum(d => d.LiabSgst));
        Assert.Equal(140_000, months.Sum(d => d.LiabIgst));

        var rows = page.ToMasterListSnapshot().Rows.Select(r => string.Join("|", r)).ToList();
        Assert.Equal(["CGST||1,681.21", "SGST||1,681.20", "IGST||1,400.00"], rows.SkipWhile(r => r != "Liability||").Skip(1).Take(3));
        Assert.Equal(["CGST||300.00", "SGST||300.00", "IGST||0.00"],
            rows.SkipWhile(r => r != "Negative output tax carried forward (not payable)||").Skip(1).Take(3));
        Assert.DoesNotContain(rows, r => r.StartsWith("Negative output tax brought forward", StringComparison.Ordinal));

        var next = GstOutputLiability.Build(c, new DateOnly(2026, 4, 1), new DateOnly(2026, 4, 30));
        Assert.Equal(new GstHeadAmounts(300m, 300m, 0m), next.BroughtForward);
        Assert.Equal(default, next.Payable);
        Assert.Equal(new GstHeadAmounts(300m, 300m, 0m), next.CarriedForward);

        // The next year's page, once the company's financial year has moved on, exports what it brought in.
        c.FinancialYearStart = c.BooksBeginFrom = new DateOnly(2026, 4, 1);
        Assert.Equal(["CGST||300.00", "SGST||300.00", "IGST||0.00"],
            new ItcSetOffReportViewModel(c).ToMasterListSnapshot().Rows.Select(r => string.Join("|", r))
                .SkipWhile(r => r != "Negative output tax brought forward (already deducted above)||").Skip(1).Take(3));
    }

    /// <summary>
    /// The QRMP page's self-assessed PMT-06 deposit per M1 / M2 month, on a quarterly filer's reloaded book: the filed tax
    /// less the month's ITC. April 1,800.00 − 900.01; July 1,000.00; August 133.33; October the whole 180.18, because the
    /// refund of September fell inside a quarter that nets to zero; January 1,400.00 less the 1,000.00 the December quarter
    /// closed below zero on IGST; February 600.00.
    /// </summary>
    [Fact]
    public void The_qrmp_self_assessment_deposits_the_filed_liability()
    {
        Create(GstReturnPeriodicity.Quarterly);
        var page = new QrmpReportViewModel(Reload().Company);
        Assert.Equal(
            ["Apr 2025 899.99", "May 2025 0.00", "Jul 2025 1,000.00", "Aug 2025 133.33", "Oct 2025 180.18", "Nov 2025 0.00",
             "Jan 2026 400.00", "Feb 2026 600.00"],
            page.Pmt06Rows.Select(r => $"{r.Month} {r.SelfAssessment}"));
    }

    /// <summary>
    /// The same rule without any advance: a May credit note of 2,000.05 with no May sale leaves May's output tax
    /// at −180.01 / −180.00. The page used to fail to open on such a month. Nothing is payable in May, and June's 1,111.11 a
    /// head is reduced by it.
    /// </summary>
    [Fact]
    public void A_month_a_credit_note_takes_below_zero_is_carried_to_the_next_month()
    {
        var c = CompanyFactory.CreateSeeded(Name, AdvanceSetOffBook.FyFrom);
        AdvanceSetOffBook.Fill(c, withAdvances: false);
        var gst = new GstService(c);
        var pune = c.Ledgers.Single(l => l.Name == "Pune Buyer");
        var tax = gst.ComputeInvoiceTax([new GstService.TaxableLine(new Money(2_000.05m), 1800)], false, GstTaxDirection.Output, reverseSides: true);
        new LedgerService(c).Post(new Voucher(Guid.NewGuid(), c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.CreditNote).Id,
            new DateOnly(2025, 5, 20), new List<EntryLine>
            {
                new(c.Ledgers.Single(l => l.Name == "Consulting").Id, new Money(2_000.05m), DrCr.Debit),
                new(pune.Id, new Money(2_000.05m + tax.TotalTax.Amount), DrCr.Credit),
            }.Concat(tax.TaxLines).ToList(), number: 99, partyId: pune.Id));
        new CompanyStorage(_dir).Save(c);

        var (storage, book) = Reload();
        var may = OpenPeriod(storage, book, new DateOnly(2025, 5, 1));
        Assert.Equal("0.00 0.00 0.00", Liability(may));
        Assert.Contains("carried forward to the next period: CGST ₹180.01, SGST/UTGST ₹180.00.", may.StatusText);
        var june = OpenPeriod(storage, book, new DateOnly(2025, 6, 1));
        Assert.Equal("931.10 931.11 0.00", Liability(june));
        Assert.Contains("after negative output tax brought forward: CGST ₹180.01, SGST/UTGST ₹180.00.", june.StatusText);
        Assert.True(june.PostSetOff(), june.Message);
        Assert.Equal("0.00 0.00 0.00", OutputBalances(Reload().Company, new DateOnly(2025, 6, 1)));
    }

    /// <summary>A company with two registrations: the screen states GSTR-3B's refusal instead of failing to open, and
    /// nothing can be posted from it.</summary>
    [Fact]
    public void A_multi_registration_company_is_told_why_and_can_post_nothing()
    {
        Create();
        var (storage, c) = Reload();
        c.Gst!.AddRegistration(new GstRegistration(Guid.NewGuid(), "Gujarat Registration", "24",
            Gstr9AdvanceRcmBook.GstinFor("24", "AABCC1206D"), GstRegistrationType.Regular, AdvanceSetOffBook.FyFrom));
        var expected = Assert.Throws<InvalidOperationException>(
            () => Gstr3b.Build(c, AdvanceSetOffBook.FyFrom, AdvanceSetOffBook.FyTo)).Message;

        var page = new RunSetOffViewModel(c, storage);
        Assert.Equal(expected, page.StatusText);
        Assert.False(page.PostSetOff());
        Assert.False(page.PayResidualCash());
        Assert.Empty(c.GstSetoffLines);
    }
}
