using System;
using System.IO;
using System.Linq;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Reports;
using Apex.Ledger.Services;
using Apex.Desktop.Services;
using Apex.Desktop.ViewModels;
using Apex.Desktop.Views;
using Xunit;
using DomainLedger = Apex.Ledger.Domain.Ledger;

namespace Apex.Desktop.Tests;

/// <summary>
/// Census 11.9 (wave 15, track kd) — review finding F1 (IV-454): Ledger Outstandings lists EVERY open bill, the ones
/// pending on the side OPPOSITE the ledger's natural side included (a named Advance, an over-settled bill), each on its
/// own Dr / Cr side; On Account is the closing less the signed sum of ALL listed bills, so it carries only money no bill
/// carries; Group Outstandings counts every such bill. Before the fix the projection dropped those bills and their money
/// was silently netted into On Account.
///
/// <para>Vendor (TallyPrime), help.tallysolutions.com/tally-prime/analysis-verification/outstandings-tally/ (opened by
/// content 2026-12-04, last updated 2022-12-14): the Ledger Outstandings report <i>"displays the details of the
/// Bill-wise and On Account transactions"</i>. An Advance carries a bill reference, so it is a bill-wise transaction.</para>
///
/// <para>The book (odd paisa), as-of = books-begin + 90 (the last voucher): <b>Delta Co</b> (debtor, bill-wise) opening
/// 1,000.11 Dr; NewRef D-1 5,000.55 Dr (day 10, due 40); Advance ADV-9 777.77 Cr (day 20, no due date). Closing
/// 5,222.89 Dr. <b>Omega Co</b> (debtor, bill-wise): NewRef OS-1 2,000.37 Dr (day 30, due 60) settled by AgstRef OS-1
/// 2,345.69 Cr (day 50) — over-settled, 345.32 Cr pending; closing 345.32 Cr. <b>Foxtrot Co</b> (creditor, bill-wise):
/// NewRef F-1 1,111.11 Cr (day 40, due 70); Advance paid AP-3 222.23 Dr (day 45). Closing 888.88 Cr. Every figure is read
/// off the book reloaded through a FRESH <see cref="CompanyStorage"/>.</para>
/// </summary>
public sealed class KdAdvanceOutstandingsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ApexKdAdv_" + Guid.NewGuid().ToString("N"));
    private readonly string _name;
    private readonly DateOnly _asOf;
    private readonly Guid _advanceVoucher;

    public KdAdvanceOutstandingsTests()
    {
        var storage = new CompanyStorage(_dir);
        var vm = new MainWindowViewModel(storage);
        vm.NewCompanyName = "Kd Adv " + Guid.NewGuid().ToString("N")[..6];
        vm.CreateCompany();
        var c = vm.Company!;
        _name = c.Name;
        var s = c.BooksBeginFrom;
        _asOf = s.AddDays(90);
        var svc = new LedgerService(c);
        var journal = c.FindVoucherTypeByName("Journal")!;
        var debtors = c.FindGroupByName("Sundry Debtors")!.Id;
        var delta = new DomainLedger(Guid.NewGuid(), "Delta Co", debtors, Money.FromRupees(1_000.11m), true,
            maintainBillByBill: true);
        var omega = new DomainLedger(Guid.NewGuid(), "Omega Co", debtors, Money.Zero, true, maintainBillByBill: true);
        var fox = new DomainLedger(Guid.NewGuid(), "Foxtrot Co", c.FindGroupByName("Sundry Creditors")!.Id, Money.Zero,
            false, maintainBillByBill: true);
        var sales = new DomainLedger(Guid.NewGuid(), "Sales Adv", c.FindGroupByName("Sales Accounts")!.Id, Money.Zero, false);
        var purch = new DomainLedger(Guid.NewGuid(), "Purch Adv", c.FindGroupByName("Purchase Accounts")!.Id, Money.Zero, true);
        var cash = new DomainLedger(Guid.NewGuid(), "Cash Adv", c.FindGroupByName("Cash-in-Hand")!.Id, Money.Zero, true);
        foreach (var l in new[] { delta, omega, fox, sales, purch, cash }) c.AddLedger(l);

        Guid Post(int day, params EntryLine[] lines)
        {
            var v = new Voucher(Guid.NewGuid(), journal.Id, s.AddDays(day), lines);
            svc.Post(v);
            return v.Id;
        }
        BillAllocation A(BillRefType t, string n, decimal amt, int? due = null) => due is { } d
            ? new BillAllocation(t, n, Money.FromRupees(amt), dueDate: s.AddDays(d))
            : new BillAllocation(t, n, Money.FromRupees(amt));
        EntryLine L(DomainLedger l, decimal amt, DrCr side, params BillAllocation[] bills) => bills.Length == 0
            ? new EntryLine(l.Id, Money.FromRupees(amt), side)
            : new EntryLine(l.Id, Money.FromRupees(amt), side, billAllocations: bills);

        Post(10, L(delta, 5_000.55m, DrCr.Debit, A(BillRefType.NewRef, "D-1", 5_000.55m, 40)), L(sales, 5_000.55m, DrCr.Credit));
        _advanceVoucher = Post(20, L(cash, 777.77m, DrCr.Debit),
            L(delta, 777.77m, DrCr.Credit, A(BillRefType.Advance, "ADV-9", 777.77m)));
        Post(30, L(omega, 2_000.37m, DrCr.Debit, A(BillRefType.NewRef, "OS-1", 2_000.37m, 60)), L(sales, 2_000.37m, DrCr.Credit));
        Post(50, L(cash, 2_345.69m, DrCr.Debit), L(omega, 2_345.69m, DrCr.Credit, A(BillRefType.AgstRef, "OS-1", 2_345.69m)));
        Post(40, L(purch, 1_111.11m, DrCr.Debit), L(fox, 1_111.11m, DrCr.Credit, A(BillRefType.NewRef, "F-1", 1_111.11m, 70)));
        Post(45, L(fox, 222.23m, DrCr.Debit, A(BillRefType.Advance, "AP-3", 222.23m)), L(cash, 222.23m, DrCr.Credit));
        Post(90, L(cash, 1.01m, DrCr.Debit), L(sales, 1.01m, DrCr.Credit));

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

    private static ReportsViewModel Ledger(Company c, string name) =>
        new(c, ReportKind.LedgerOutstandings, scopeMasterId: c.FindLedgerByName(name)!.Id);

    private static ReportRow Bill(ReportsViewModel r, string reference) =>
        r.Rows.Single(x => !x.IsHeader && !x.IsTotal && x.Particulars.EndsWith("  " + reference, StringComparison.Ordinal));

    private static string[] BillRows(ReportsViewModel r) => r.Rows
        .Where(x => !x.IsHeader && !x.IsTotal && x.Indent == 18 && x.Secondary.Length > 0)
        .Select(x => $"{x.Particulars.Split("  ").Last()}={x.Debit}|{x.Credit}")
        .ToArray();

    [Fact]
    public void A_named_advance_is_its_own_credit_row_and_on_account_carries_only_the_opening()
    {
        var c = Reload();
        var r = Ledger(c, "Delta Co");
        Assert.Equal(_asOf, r.AsOf);

        Assert.Equal(new[] { "D-1=5,000.55|", "ADV-9=|777.77", "On Account=1,000.11|" }, BillRows(r));
        Assert.Equal(_advanceVoucher, Bill(r, "ADV-9").DrillVoucherId);
        Assert.Contains("Opening 777.77", Bill(r, "ADV-9").Secondary, StringComparison.Ordinal);

        var total = r.Rows.Single(x => x.IsTotal);
        Assert.Equal("5,222.89", total.Debit);
        Assert.Equal("0.00", total.Credit);
        // The total is still the ledger's own closing, computed independently through the balance primitive.
        Assert.Equal(5_222.89m, LedgerBalances.SignedClosing(c, c.FindLedgerByName("Delta Co")!, _asOf));

        // The advance ages by its own date (day 20, no due date -> 70 days) in the opposite column.
        Assert.Equal(new[]
            {
                "Not due=0.00|0.00", "0-30 days=0.00|0.00", "31-60 days=5,000.55|0.00", "61-90 days=0.00|777.77",
                "90+ days=0.00|0.00",
            },
            KdKeys.TwoColumnAgeing(r));
    }

    [Fact]
    public void An_over_settled_bill_is_listed_on_the_credit_side_and_leaves_no_on_account_money()
    {
        var r = Ledger(Reload(), "Omega Co");
        Assert.Equal(new[] { "OS-1=|345.32" }, BillRows(r));
        Assert.Contains("Opening 2,000.37", Bill(r, "OS-1").Secondary, StringComparison.Ordinal);
        Assert.DoesNotContain(r.Rows, x => x.Particulars == "On Account");
        var total = r.Rows.Single(x => x.IsTotal);
        Assert.Equal("0.00", total.Debit);
        Assert.Equal("345.32", total.Credit);
    }

    [Fact]
    public void A_creditors_advance_paid_is_a_debit_row_beside_its_credit_bills()
    {
        var r = Ledger(Reload(), "Foxtrot Co");
        Assert.Equal(new[] { "F-1=|1,111.11", "AP-3=222.23|" }, BillRows(r));
        Assert.DoesNotContain(r.Rows, x => x.Particulars == "On Account");
        Assert.Equal("888.88", r.Rows.Single(x => x.IsTotal).Credit);
    }

    [Fact]
    public void Group_outstandings_counts_every_open_bill_and_ages_an_advance_on_its_own_side()
    {
        var c = Reload();
        var g = new ReportsViewModel(c, ReportKind.GroupOutstandings, scopeMasterId: c.FindGroupByName("Sundry Debtors")!.Id);
        var delta = g.Rows.Single(x => x.Particulars == "Delta Co");
        Assert.StartsWith("2 pending bills", delta.Secondary, StringComparison.Ordinal);
        // The overdue part is money owed: D-1 only, never the advance.
        Assert.Contains("5,000.55 overdue", delta.Secondary, StringComparison.Ordinal);
        Assert.Equal("5,222.89", delta.Debit);
        var omega = g.Rows.Single(x => x.Particulars == "Omega Co");
        Assert.Equal("1 pending bill", omega.Secondary);
        Assert.Equal("345.32", omega.Credit);

        // Debit column: debit-side bills; Credit column: the debtor's advance (70 days) and the over-settled bill
        // (due 60 -> 30 days).
        Assert.Equal(new[]
            {
                "Not due=0.00|0.00", "0-30 days=0.00|345.32", "31-60 days=5,000.55|0.00", "61-90 days=0.00|777.77",
                "90+ days=0.00|0.00",
            },
            KdKeys.TwoColumnAgeing(g));
    }

    /// <summary>
    /// The change is SCOPED to the Ledger / Group Outstandings views: Bills Receivable / Payable, Overdue, interest and
    /// reminder letters read <see cref="Outstandings.OpenBillsFor"/> / <see cref="Outstandings.Build"/> as money OWED,
    /// and those still drop an advance and an over-settled bill.
    /// </summary>
    [Fact]
    public void The_shared_bill_projection_still_drops_opposite_side_bills()
    {
        var c = Reload();
        Assert.Equal(new[] { "D-1" },
            Outstandings.OpenBillsFor(c, c.FindLedgerByName("Delta Co")!, _asOf).Select(b => b.Reference).ToArray());
        Assert.Empty(Outstandings.OpenBillsFor(c, c.FindLedgerByName("Omega Co")!, _asOf));
        var report = Outstandings.Build(c, _asOf);
        Assert.Equal(new[] { "D-1" }, report.Receivables.Select(b => b.Reference).ToArray());
        Assert.Equal(new[] { "F-1" }, report.Payables.Select(b => b.Reference).ToArray());
        Assert.All(report.Receivables.Concat(report.Payables), b => Assert.False(b.OppositeSide));
    }

    /// <summary>Reach: Outstandings &gt; Group &gt; Sundry Debtors, Enter on Delta Co, by the real keys in a second shell
    /// over a fresh store — the advance row is on the screen the operator lands on.</summary>
    [AvaloniaFact]
    public void Group_then_Enter_on_the_party_shows_the_advance_row_by_keyboard_on_a_fresh_store()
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
        try
        {
            vm.ShowGateway();
            KdKeys.Pump(w);
            KdKeys.ArrowToAndEnter(w, vm, "Statements of Accounts");
            KdKeys.ArrowToAndEnter(w, vm, "Outstandings");
            KdKeys.ArrowToAndEnter(w, vm, "Group");
            KdKeys.ArrowToAndEnter(w, vm, "Sundry Debtors");
            Assert.Equal(ReportKind.GroupOutstandings, vm.Reports!.Kind);

            KdKeys.HighlightRowAndEnter(w, vm.Reports, x => x.Particulars == "Delta Co");
            Assert.Equal(ReportKind.LedgerOutstandings, vm.Reports!.Kind);
            Assert.Equal(new[] { "D-1=5,000.55|", "ADV-9=|777.77", "On Account=1,000.11|" }, BillRows(vm.Reports));
            Assert.Equal("5,222.89", vm.Reports.Rows.Single(x => x.IsTotal).Debit);
        }
        finally { w.Close(); }
    }
}
