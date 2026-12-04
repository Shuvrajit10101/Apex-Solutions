using System;
using System.Linq;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Desktop.ViewModels;
using Xunit;
using DomainLedger = Apex.Ledger.Domain.Ledger;

namespace Apex.Desktop.Tests;

/// <summary>
/// Census 11.9 (wave 15, track kd, finish pass). Ledger and Group Outstandings run under the same kind of guard as
/// Receivables / Payables: a malformed book (here a bill-by-bill party ledger whose group no longer exists, which
/// makes the bill engine throw) must not take the report down with an exception. The failure is written as a row of
/// the report itself, naming the cause, so it can never be read as "nothing outstanding".
/// </summary>
public sealed class ScopedOutstandingsGuardTests : IDisposable
{
    private readonly KdOutstandingsBook _book = new("Kd Guard");

    public void Dispose() => _book.Dispose();

    private static Company WithOrphanParty(Company c)
    {
        c.AddLedger(new DomainLedger(Guid.NewGuid(), "Orphan Party", Guid.NewGuid(), Money.Zero, true,
            maintainBillByBill: true));
        return c;
    }

    [Fact]
    public void Ledger_outstandings_of_a_ledger_whose_group_is_gone_reports_the_cause_instead_of_throwing()
    {
        var c = WithOrphanParty(_book.Reload());
        var r = new ReportsViewModel(c, ReportKind.LedgerOutstandings,
            scopeMasterId: c.FindLedgerByName("Orphan Party")!.Id);

        var note = Assert.Single(r.Rows, x => x.Particulars.StartsWith("This report could not be built: ", StringComparison.Ordinal));
        Assert.True(note.IsHeader);
        Assert.Contains("Orphan Party", note.Particulars, StringComparison.Ordinal);
        Assert.Contains("unknown group", note.Particulars, StringComparison.Ordinal);
        Assert.DoesNotContain(r.Rows, x => x.Particulars.StartsWith("Nothing outstanding", StringComparison.Ordinal));
    }

    [Fact]
    public void Group_outstandings_over_a_book_holding_an_orphan_party_reports_the_cause_instead_of_throwing()
    {
        var c = WithOrphanParty(_book.Reload());
        var r = new ReportsViewModel(c, ReportKind.GroupOutstandings,
            scopeMasterId: c.FindGroupByName("Sundry Debtors")!.Id);

        var note = Assert.Single(r.Rows, x => x.Particulars.StartsWith("This report could not be built: ", StringComparison.Ordinal));
        Assert.Contains("unknown group", note.Particulars, StringComparison.Ordinal);
    }
}
