using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Apex.Desktop.Services;
using Apex.Desktop.ViewModels;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Io;
using Apex.Ledger.Services;
using Xunit;
using DomainLedger = Apex.Ledger.Domain.Ledger;

namespace Apex.Desktop.Tests;

/// <summary>
/// Wave 16 track lb — T2-194 (census 12.7, IV-470). The Confirmation of Accounts (and the Reminder Letter, checked
/// for the same shape) must list items that ADD UP TO the balance the document states: every open bill on its own
/// side — a named Advance included — plus the On Account remainder.
///
/// <para>The book is the census measurement's own (T2-194): <b>Delta Co</b>, a bill-wise debtor, opening 876.66 Dr
/// (On Account money: no bill carries it), NewRef D-1 5,000.55 Dr, NewRef D-2 1,111.14 Dr, Advance ADV-9 777.77 Cr.
/// Closing 6,210.58 Dr. <b>Foxtrot Co</b>, a bill-wise creditor: NewRef F-1 1,111.11 Cr, Advance paid AP-3 222.23 Dr;
/// closing 888.88 Cr. Every assertion reads the Tj operands of the PDF bytes <see cref="ReportPdf"/> emits for a
/// document projected off the book RELOADED through a fresh <see cref="CompanyStorage"/>.</para>
/// </summary>
public sealed class ConfirmationOfAccountsItemisedBalanceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ApexLbConf_" + Guid.NewGuid().ToString("N"));
    private readonly string _name = "Lb Conf " + Guid.NewGuid().ToString("N")[..6];
    private readonly DateOnly _from;
    private readonly DateOnly _asOf;

    public ConfirmationOfAccountsItemisedBalanceTests()
    {
        var storage = new CompanyStorage(_dir);
        var vm = new MainWindowViewModel(storage) { NewCompanyName = _name };
        vm.CreateCompany();
        var c = vm.Company!;
        var s = c.BooksBeginFrom;
        _from = s;
        _asOf = s.AddDays(90);
        var svc = new LedgerService(c);
        var journal = c.FindVoucherTypeByName("Journal")!;
        var delta = new DomainLedger(Guid.NewGuid(), "Delta Co", c.FindGroupByName("Sundry Debtors")!.Id,
            Money.FromRupees(876.66m), true, maintainBillByBill: true);
        var fox = new DomainLedger(Guid.NewGuid(), "Foxtrot Co", c.FindGroupByName("Sundry Creditors")!.Id, Money.Zero,
            false, maintainBillByBill: true);
        var sales = new DomainLedger(Guid.NewGuid(), "Sales Conf", c.FindGroupByName("Sales Accounts")!.Id, Money.Zero, false);
        var purch = new DomainLedger(Guid.NewGuid(), "Purch Conf", c.FindGroupByName("Purchase Accounts")!.Id, Money.Zero, true);
        var cash = new DomainLedger(Guid.NewGuid(), "Cash Conf", c.FindGroupByName("Cash-in-Hand")!.Id, Money.Zero, true);
        foreach (var l in new[] { delta, fox, sales, purch, cash }) c.AddLedger(l);

        void Post(int day, params EntryLine[] lines) =>
            svc.Post(new Voucher(Guid.NewGuid(), journal.Id, s.AddDays(day), lines));
        BillAllocation A(BillRefType t, string n, decimal amt, int? due = null) => due is { } d
            ? new BillAllocation(t, n, Money.FromRupees(amt), dueDate: s.AddDays(d))
            : new BillAllocation(t, n, Money.FromRupees(amt));
        EntryLine L(DomainLedger l, decimal amt, DrCr side, params BillAllocation[] bills) => bills.Length == 0
            ? new EntryLine(l.Id, Money.FromRupees(amt), side)
            : new EntryLine(l.Id, Money.FromRupees(amt), side, billAllocations: bills);

        Post(10, L(delta, 5_000.55m, DrCr.Debit, A(BillRefType.NewRef, "D-1", 5_000.55m, 40)), L(sales, 5_000.55m, DrCr.Credit));
        Post(15, L(delta, 1_111.14m, DrCr.Debit, A(BillRefType.NewRef, "D-2", 1_111.14m, 45)), L(sales, 1_111.14m, DrCr.Credit));
        Post(20, L(cash, 777.77m, DrCr.Debit), L(delta, 777.77m, DrCr.Credit, A(BillRefType.Advance, "ADV-9", 777.77m)));
        Post(40, L(purch, 1_111.11m, DrCr.Debit), L(fox, 1_111.11m, DrCr.Credit, A(BillRefType.NewRef, "F-1", 1_111.11m, 70)));
        Post(45, L(fox, 222.23m, DrCr.Debit, A(BillRefType.Advance, "AP-3", 222.23m)), L(cash, 222.23m, DrCr.Credit));

        storage.Save(c);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private Company Reload()
    {
        var st = new CompanyStorage(_dir);
        return st.Load(st.ListCompanies().Single(e => e.Name == _name));
    }

    /// <summary>The emitted PDF of one document for one party, off the reloaded book, as Latin-1 text.</summary>
    private string Page(MultiAccountDocumentKind kind, string party)
    {
        var c = Reload();
        var id = c.Ledgers.Single(l => l.Name == party).Id;
        var doc = Assert.Single(MultiAccountPrintProjector.Project(c, new[] { id }, kind, _from, _asOf));
        return Encoding.Latin1.GetString(ReportPdf.Render(doc, new PageConfig()));
    }

    private static readonly Regex Signed = new(@"\(([0-9,]+\.[0-9]{2}) (Dr|Cr)\) Tj", RegexOptions.CultureInvariant);

    /// <summary>Every "n,nnn.nn Dr|Cr" Tj operand on the page, signed Dr = + / Cr = −, in page order.</summary>
    private static decimal[] SignedFigures(string page) => Signed.Matches(page)
        .Select(m => decimal.Parse(m.Groups[1].Value.Replace(",", string.Empty), CultureInfo.InvariantCulture)
                     * (m.Groups[2].Value == "Dr" ? 1m : -1m))
        .ToArray();

    [Fact]
    public void The_debtor_confirmation_lists_the_advance_and_on_account_and_its_items_sum_to_the_stated_balance()
    {
        var page = Page(MultiAccountDocumentKind.ConfirmationOfAccounts, "Delta Co");

        Assert.Contains("(D-1) Tj", page, StringComparison.Ordinal);
        Assert.Contains("(5,000.55 Dr) Tj", page, StringComparison.Ordinal);
        Assert.Contains("(D-2) Tj", page, StringComparison.Ordinal);
        Assert.Contains("(1,111.14 Dr) Tj", page, StringComparison.Ordinal);
        // The two the census measured MISSING before the fix:
        Assert.Contains("(ADV-9) Tj", page, StringComparison.Ordinal);
        Assert.Contains("(777.77 Cr) Tj", page, StringComparison.Ordinal);
        Assert.Contains("(On Account) Tj", page, StringComparison.Ordinal);
        Assert.Contains("(876.66 Dr) Tj", page, StringComparison.Ordinal);

        // Balance per our books, the four items, then the Total — and the items add up to it.
        var f = SignedFigures(page);
        Assert.Equal(new[] { 6_210.58m, 5_000.55m, 1_111.14m, -777.77m, 876.66m, 6_210.58m }, f);
        Assert.Equal(f[0], f.Skip(1).Take(4).Sum());
    }

    [Fact]
    public void The_creditor_confirmation_lists_the_advance_paid_on_the_debit_side_and_sums_to_its_credit_balance()
    {
        var page = Page(MultiAccountDocumentKind.ConfirmationOfAccounts, "Foxtrot Co");

        Assert.Contains("(F-1) Tj", page, StringComparison.Ordinal);
        Assert.Contains("(AP-3) Tj", page, StringComparison.Ordinal);
        var f = SignedFigures(page);
        Assert.Equal(new[] { -888.88m, -1_111.11m, 222.23m, -888.88m }, f);
        Assert.DoesNotContain("(On Account) Tj", page, StringComparison.Ordinal);   // nothing is unallocated
    }

    /// <summary>The reminder letter, checked for the same shape: its lines add up to its "Total outstanding", which is
    /// the ledger's own closing — not the natural-side bills alone (which overstated it by the advance received).</summary>
    [Fact]
    public void The_reminder_letter_lists_the_same_items_and_its_total_is_the_ledgers_closing()
    {
        var page = Page(MultiAccountDocumentKind.ReminderLetter, "Delta Co");

        Assert.Contains("(ADV-9) Tj", page, StringComparison.Ordinal);
        Assert.Contains("(On Account) Tj", page, StringComparison.Ordinal);
        var f = SignedFigures(page);
        Assert.Equal(new[] { 5_000.55m, 1_111.14m, -777.77m, 876.66m, 6_210.58m }, f);
        Assert.Equal(f[^1], f.Take(4).Sum());
        // The old total (natural-side bills only) must be gone.
        Assert.DoesNotContain("(6,111.69) Tj", page, StringComparison.Ordinal);
    }
}
