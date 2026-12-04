using System;
using System.IO;
using System.Linq;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Reports;
using Apex.Ledger.Services;
using Apex.Desktop.Services;
using Apex.Desktop.ViewModels;
using Xunit;
using DomainLedger = Apex.Ledger.Domain.Ledger;

namespace Apex.Desktop.Tests;

/// <summary>
/// Census 11.9 (wave 15, track kd) — the reviewer's pins on three claims the builder's own fixture could not falsify:
/// Group Outstandings reaches ledgers under a SUB-group (IV-455 "at any depth"), its closing pass drops a Memorandum
/// voucher exactly as <see cref="LedgerBalances.SignedClosing(Company, Domain.Ledger, DateOnly)"/> does, and Enter on
/// the Ledger Outstandings <b>On Account</b> row opens that ledger's vouchers from books-begin to the report date.
/// Every figure is read off the book reloaded through a fresh <see cref="CompanyStorage"/>.
/// </summary>
public sealed class KdReviewerOutstandingsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ApexKdRev_" + Guid.NewGuid().ToString("N"));
    private readonly string _name;
    private readonly DateOnly _begin;

    public KdReviewerOutstandingsTests()
    {
        var storage = new CompanyStorage(_dir);
        var vm = new MainWindowViewModel(storage);
        vm.NewCompanyName = "Kd Rev " + Guid.NewGuid().ToString("N")[..6];
        vm.CreateCompany();
        var c = vm.Company!;
        _name = c.Name;
        _begin = c.BooksBeginFrom;
        var svc = new LedgerService(c);
        var journal = c.FindVoucherTypeByName("Journal")!;
        var memo = c.FindVoucherTypeByName("Memorandum")!;
        var debtors = c.FindGroupByName("Sundry Debtors")!;
        var north = new Group(Guid.NewGuid(), "North Debtors", debtors.Nature, debtors.Id);
        c.AddGroup(north);
        var delta = new DomainLedger(Guid.NewGuid(), "Delta Co", debtors.Id, Money.Zero, true, maintainBillByBill: true);
        var echo = new DomainLedger(Guid.NewGuid(), "Echo Co", north.Id, Money.Zero, true, maintainBillByBill: true);
        var sales = new DomainLedger(Guid.NewGuid(), "Sales Rev", c.FindGroupByName("Sales Accounts")!.Id, Money.Zero, false);
        var cash = new DomainLedger(Guid.NewGuid(), "Cash Rev", c.FindGroupByName("Cash-in-Hand")!.Id, Money.Zero, true);
        foreach (var l in new[] { delta, echo, sales, cash }) c.AddLedger(l);

        void Post(Guid type, int day, params EntryLine[] lines) =>
            svc.Post(new Voucher(Guid.NewGuid(), type, _begin.AddDays(day), lines));
        BillAllocation New(string reference, decimal amount) =>
            new(BillRefType.NewRef, reference, Money.FromRupees(amount), dueDate: _begin.AddDays(40));

        Post(journal.Id, 10,
            new EntryLine(delta.Id, Money.FromRupees(5_000.55m), DrCr.Debit, billAllocations: new[] { New("D-1", 5_000.55m) }),
            new EntryLine(sales.Id, Money.FromRupees(5_000.55m), DrCr.Credit));
        // An On Account receipt, so the Ledger Outstandings has an On Account row to press Enter on.
        Post(journal.Id, 15,
            new EntryLine(cash.Id, Money.FromRupees(123.45m), DrCr.Debit),
            new EntryLine(delta.Id, Money.FromRupees(123.45m), DrCr.Credit, billAllocations: new[]
                { new BillAllocation(BillRefType.OnAccount, string.Empty, Money.FromRupees(123.45m)) }));
        // A MEMORANDUM debit on the same party — non-posting, so neither the closing nor the bills may see it.
        Post(memo.Id, 20,
            new EntryLine(delta.Id, Money.FromRupees(50_000.01m), DrCr.Debit, billAllocations: new[] { New("MEMO-1", 50_000.01m) }),
            new EntryLine(sales.Id, Money.FromRupees(50_000.01m), DrCr.Credit));
        // A party under the SUB-group North Debtors.
        Post(journal.Id, 30,
            new EntryLine(echo.Id, Money.FromRupees(300.03m), DrCr.Debit, billAllocations: new[] { New("E-1", 300.03m) }),
            new EntryLine(sales.Id, Money.FromRupees(300.03m), DrCr.Credit));
        Post(journal.Id, 90,
            new EntryLine(cash.Id, Money.FromRupees(1.01m), DrCr.Debit),
            new EntryLine(sales.Id, Money.FromRupees(1.01m), DrCr.Credit));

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

    [Fact]
    public void Group_outstandings_reaches_a_sub_group_party_and_drops_a_memorandum_from_the_closing()
    {
        var c = Reload();
        var g = new ReportsViewModel(c, ReportKind.GroupOutstandings, scopeMasterId: c.FindGroupByName("Sundry Debtors")!.Id);

        // 5,000.55 - 123.45 = 4,877.10 Dr; the memorandum 50,000.01 is NOT in it.
        Assert.Equal("4,877.10", g.Rows.Single(x => x.Particulars == "Delta Co").Debit);
        Assert.Equal(4_877.10m, LedgerBalances.SignedClosing(c, c.FindLedgerByName("Delta Co")!, g.AsOf));
        // Echo Co sits under North Debtors, a sub-group of Sundry Debtors.
        Assert.Equal("300.03", g.Rows.Single(x => x.Particulars == "Echo Co").Debit);
        Assert.Equal("5,177.13", g.Rows.Single(x => x.IsTotal).Debit);
    }

    [Fact]
    public void Enter_on_the_on_account_row_opens_the_ledger_vouchers_from_books_begin_to_the_report_date()
    {
        var c = Reload();
        var delta = c.FindLedgerByName("Delta Co")!;
        var r = new ReportsViewModel(c, ReportKind.LedgerOutstandings, scopeMasterId: delta.Id);
        Assert.DoesNotContain(r.Rows, x => x.Particulars.EndsWith("  MEMO-1", StringComparison.Ordinal));
        var onAccount = r.Rows.Single(x => x.Particulars == "On Account");
        Assert.Equal("123.45", onAccount.Credit);

        (Guid Ledger, DateOnly From, DateOnly To)? raised = null;
        r.DrillToLedgerRequested += (id, from, to, _) => raised = (id, from, to);
        r.Drill(onAccount);

        Assert.Equal((delta.Id, c.BooksBeginFrom, r.AsOf), raised);
    }
}
