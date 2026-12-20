using System;
using System.IO;
using System.Linq;
using System.Text;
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
using DomainLedger = Apex.Ledger.Domain.Ledger;

namespace Apex.Desktop.Tests;

/// <summary>
/// Wave 17 track mb, the reviewer's own book (T2-206, IV-508 / IV-510): lakh-sized figures, post-dated money on both
/// sides, a long currency name, a bill settled in two currencies, and post-dated vouchers that must never count.
/// Saved, and read back through a fresh store. As-of is books-begin + 50.
/// </summary>
public sealed class MbReviewOutstandingsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ApexMbRev_" + Guid.NewGuid().ToString("N"));
    private readonly string _name;
    private readonly DateOnly _s;
    private DateOnly AsOf => _s.AddDays(50);

    public MbReviewOutstandingsTests()
    {
        var storage = new CompanyStorage(_dir);
        var vm = new MainWindowViewModel(storage) { NewCompanyName = "Mb Review " + Guid.NewGuid().ToString("N")[..6] };
        vm.CreateCompany();
        var c = vm.Company!;
        _name = c.Name;
        _s = c.BooksBeginFrom;
        var svc = new LedgerService(c);
        var journal = c.FindVoucherTypeByName("Journal")!.Id;

        DomainLedger Add(string name, string group, bool debit, bool bills = false)
        {
            var l = new DomainLedger(Guid.NewGuid(), name, c.FindGroupByName(group)!.Id, Money.Zero, debit, maintainBillByBill: bills);
            c.AddLedger(l);
            return l;
        }
        var big = Add("Bharat Heavy Traders", "Sundry Debtors", true, true);
        var quiet = Add("Quiet Party", "Sundry Debtors", true, true);
        var export = Add("Export House", "Sundry Debtors", true, true);
        var sales = Add("Sales Rv", "Sales Accounts", false);
        var cash = Add("Cash Rv", "Cash-in-Hand", true);
        var usd = new Currency(Guid.NewGuid(), "$", "United States Dollar", decimalPlaces: 2);
        c.AddCurrency(usd);
        export.CurrencyId = usd.Id;

        void Post(int day, DomainLedger party, decimal signed, DomainLedger other, BillRefType type, string bill,
            bool postDated = false, bool cancelled = false, bool optional = false, decimal? dollars = null)
        {
            var amount = Money.FromRupees(Math.Abs(signed));
            svc.Post(new Voucher(Guid.NewGuid(), journal, _s.AddDays(day), new[]
            {
                new EntryLine(party.Id, amount, signed > 0 ? DrCr.Debit : DrCr.Credit,
                    billAllocations: new[] { new BillAllocation(type, bill, amount, dueDate: type == BillRefType.NewRef ? _s.AddDays(day + 10) : null) },
                    forex: dollars is { } d ? new ForexInfo(usd.Id, new Money(d), amount.Amount / d) : null),
                new EntryLine(other.Id, amount, signed > 0 ? DrCr.Credit : DrCr.Debit),
            }, postDated: postDated, cancelled: cancelled, optional: optional));
        }
        Post(1, big, 40_00_000.00m, sales, BillRefType.NewRef, "B/1");
        Post(2, big, 5_67_891.23m, sales, BillRefType.NewRef, "B/2");
        Post(9, big, -10_00_000.50m, cash, BillRefType.AgstRef, "b/1");                    // same bill, other case
        Post(3, export, 24_00_000m, sales, BillRefType.NewRef, "E-1", dollars: 30_000m);
        Post(4, export, 8_00_000m, sales, BillRefType.NewRef, "E-2", dollars: 10_000m);
        Post(6, export, -1_00_000m, cash, BillRefType.AgstRef, "E-2");                     // settled in rupees
        Post(60, big, -12_34_567.89m, cash, BillRefType.AgstRef, "b/1", postDated: true);
        Post(61, big, 2_22_222.22m, sales, BillRefType.AgstRef, "B/2", postDated: true);
        Post(62, quiet, 999.99m, sales, BillRefType.NewRef, "Q-1", postDated: true);
        Post(63, big, -11.11m, cash, BillRefType.AgstRef, "B/1", postDated: true, cancelled: true);
        Post(64, big, -22.22m, cash, BillRefType.AgstRef, "B/1", postDated: true, optional: true);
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

    private static string Csv(ReportsViewModel r) => Encoding.UTF8.GetString(CsvWriter.Write(ReportTabularProjector.Project(r)));

    private static string[] Page(ReportsViewModel r) =>
        OverdueExceptionReportsTests.DrawnStrings(ReportPdf.Render(ReportPrintProjector.Project(r),
            new PageConfig { Size = PageSize.A4, Orientation = PageOrientation.Portrait })).ToArray();

    private static readonly OutstandingsConfiguration PostDatedAndForeign =
        new() { IncludePostDated = true, ShowForeignExchange = true };

    private ReportsViewModel Receivables()
    {
        var r = new ReportsViewModel(Reload(), ReportKind.ReceivablesOutstanding);
        r.SetAsOf(AsOf);
        r.SetBillConfiguration(PostDatedAndForeign, TypeOfBills.AllBills);
        return r;
    }

    private static PayrollMatrixCellVm Cell(ReportsViewModel r, string reference, string header)
    {
        var at = r.PayrollColumns.Select(x => x.Header).ToList().IndexOf(header);
        return r.PayrollRows.Single(x => x.Cells[0].Text == reference || x.Cells[1].Text == reference).Cells[at];
    }

    [Fact]
    public void The_post_dated_and_foreign_columns_are_wide_enough_for_the_figure_at_their_right_hand_end()
    {
        var r = Receivables();
        var total = Cell(r, "Total Receivable", "Post-Dated Amount");
        Assert.Equal("2,22,222.22 Dr, 12,34,567.89 Cr", total.Text);
        var dollars = Cell(r, "E-1", "Foreign Currency");
        Assert.Equal("United States Dollar 30,000.00 Dr", dollars.Text);
        // The cell trims from the right at 12.5pt; 7.5px a character is above the average of either text.
        foreach (var cell in new[] { total, dollars })
            Assert.True(cell.Width >= cell.Text.Length * 7.5 + 16, $"'{cell.Text}' in {cell.Width}px");
        // Header and body stay one grid.
        foreach (var row in r.PayrollRows)
            Assert.Equal(r.PayrollColumns.Select(x => x.Width), row.Cells.Select(x => x.Width));
    }

    [Fact]
    public void A_bill_with_a_rupee_transaction_shows_no_foreign_figure_and_cancelled_or_optional_cheques_never_count()
    {
        var r = Receivables();
        Assert.Equal(string.Empty, Cell(r, "E-2", "Foreign Currency").Text);
        Assert.Equal("7,00,000.00", Cell(r, "E-2", "Pending").Text);
        Assert.Equal("12,34,567.89 Cr", Cell(r, "B/1", "Post-Dated Amount").Text);
        Assert.Equal("29,99,999.50", Cell(r, "B/1", "Pending").Text);
    }

    [Theory]
    [InlineData(BillSorting.BillDate, "Z-1,A-1,D-1,Z-2")]
    [InlineData(BillSorting.DueDate, "A-1,Z-1,D-1,Z-2")]
    [InlineData(BillSorting.AlphabeticalIncreasing, "A-1,D-1,Z-1,Z-2")]
    [InlineData(BillSorting.AlphabeticalDecreasing, "Z-2,Z-1,D-1,A-1")]
    [InlineData(BillSorting.AmountIncreasing, "A-1,Z-2,Z-1,D-1")]
    public void Each_sorting_method_orders_the_receivables_by_its_own_key(BillSorting sorting, string expected)
    {
        using var book = new MbOutstandingsBook();
        var r = new ReportsViewModel(book.Reload(), ReportKind.ReceivablesOutstanding);
        r.SetAsOf(book.AsOf);
        r.SetBillConfiguration(new OutstandingsConfiguration { Sorting = sorting }, TypeOfBills.AllBills);
        Assert.Equal(expected, string.Join(',', r.PayrollRows.Where(x => !x.IsTotal).Select(x => x.Cells[1].Text)));
    }

    [Fact]
    public void The_printed_page_carries_the_whole_post_dated_note_with_its_figure()
    {
        var page = Page(Receivables());
        Assert.Contains("Post-dated, not on a bill listed above: 999.99 Dr", page);
        Assert.Contains("2,22,222.22 Dr, 12,34,567.89 Cr", page);
    }

    [Fact]
    public void A_printed_note_longer_than_the_page_is_wide_is_wrapped_and_not_cut()
    {
        var r = Receivables();
        var note = ReportPrintProjector.Ascii(r.PayrollFootnotes[0]);
        Assert.StartsWith("Ageing is measured from each bill's DUE date", note);
        Assert.EndsWith("Press F6 for Ageing by Bill Date.", note);
        Assert.Contains(note, string.Join(' ', Page(r)), StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void A_ledger_wise_group_with_nothing_outstanding_still_gives_its_post_dated_money()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var vm = new MainWindowViewModel(new CompanyStorage(_dir));
        var w = new MainWindow { DataContext = vm, Width = 1440, Height = 900 };
        w.Show();
        try
        {
            vm.ShowCompanySelect();
            KdKeys.Pump(w);
            KdKeys.ArrowToAndEnter(w, vm, _name);
            vm.ShowGateway();
            KdKeys.Pump(w);
            foreach (var step in new[] { "Statements of Accounts", "Outstandings", "Group", "Sundry Debtors" })
                KdKeys.ArrowToAndEnter(w, vm, step);
            KdKeys.Press(w, PhysicalKey.F12);
            vm.ReportConfig!.AsOfText = ApexDate.Format(_s);               // before the first bill
            vm.ReportConfig.IncludePostDated = true;
            KdKeys.Press(w, PhysicalKey.A, RawInputModifiers.Control);
            KdKeys.Press(w, PhysicalKey.Escape);
            const string money = "2,23,222.21 Dr, 12,34,567.89 Cr";
            Assert.Contains("Nothing outstanding under this group", Csv(vm.Reports!), StringComparison.Ordinal);
            Assert.Contains("Post-dated, on ledgers not listed above: " + money, Csv(vm.Reports!), StringComparison.Ordinal);
            // Under the F12 panel Ctrl+F8 neither opens a Sales Order nor changes the level behind the panel.
            KdKeys.Press(w, PhysicalKey.F12);
            KdKeys.Press(w, PhysicalKey.F8, RawInputModifiers.Control);
            Assert.Equal(Screen.ReportConfig, vm.CurrentScreen);
            Assert.False(vm.Reports!.IsGroupBillWise);
            KdKeys.Press(w, PhysicalKey.Escape);
            KdKeys.Press(w, PhysicalKey.F8, RawInputModifiers.Control);
            Assert.Contains("Post-dated, not on a bill listed above: " + money, Csv(vm.Reports!), StringComparison.Ordinal);
        }
        finally { w.Close(); }
    }
}
