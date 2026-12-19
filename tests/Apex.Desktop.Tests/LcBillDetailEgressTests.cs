using System;
using System.Linq;
using System.Text;
using Apex.Ledger.Io;
using Apex.Desktop.Services;
using Apex.Desktop.ViewModels;
using Xunit;

namespace Apex.Desktop.Tests;

/// <summary>
/// Wave 16, track lc (finish pass) — the egress half of IV-479: an expanded bill's transaction details are part of
/// what Ctrl+E writes, and any rebuild of the report collapses them. Both read off the EMITTED CSV bytes of a report
/// built on the odd-paisa <see cref="LcBillDetailBook"/> reloaded through a fresh store.
/// </summary>
public sealed class LcBillDetailEgressTests : IDisposable
{
    private readonly LcBillDetailBook _book = new();

    public void Dispose() => _book.Dispose();

    private static string Csv(ReportsViewModel r) =>
        Encoding.UTF8.GetString(CsvWriter.Write(ReportTabularProjector.Project(r)));

    [Fact]
    public void Overdue_receivables_csv_carries_the_expanded_details_and_a_rebuild_collapses_them()
    {
        var r = new ReportsViewModel(_book.Reload(), ReportKind.OverdueReceivables);
        r.SetAsOf(_book.AsOf);

        var collapsed = Csv(r);
        Assert.DoesNotContain("Agst Ref", collapsed, StringComparison.Ordinal);
        Assert.DoesNotContain("2222.21", collapsed.Replace(",", string.Empty), StringComparison.Ordinal);

        var bill = r.Rows.Single(x => x.IsBillLine && x.BillReference == "ORB-1");
        r.ToggleBillTransactions(bill);
        var expanded = Csv(r);
        var flat = expanded.Replace(",", string.Empty);
        Assert.Contains("New Ref", expanded, StringComparison.Ordinal);
        Assert.Contains("Agst Ref", expanded, StringComparison.Ordinal);
        Assert.Contains("7777.77", flat, StringComparison.Ordinal);
        Assert.Contains("2222.21", flat, StringComparison.Ordinal);
        Assert.Contains("1111.11", flat, StringComparison.Ordinal);
        Assert.DoesNotContain("999.99", flat, StringComparison.Ordinal);

        // A rebuild (the same as-of re-applied, as F2 does) collapses every bill.
        r.SetAsOf(_book.AsOf);
        Assert.DoesNotContain(r.Rows, x => x.IsBillTransaction);
        Assert.Equal(collapsed, Csv(r));
    }

    [Fact]
    public void Bills_receivable_csv_carries_the_expanded_details_of_the_matrix_row()
    {
        var r = new ReportsViewModel(_book.Reload(), ReportKind.ReceivablesOutstanding);
        r.SetAsOf(_book.AsOf);

        var collapsed = Csv(r);
        Assert.DoesNotContain("Agst Ref", collapsed, StringComparison.Ordinal);

        var bill = r.PayrollRows.Single(x => x.BillReference == "ORB-1");
        r.ToggleMatrixBillTransactions(bill);
        var expanded = Csv(r);
        var flat = expanded.Replace(",", string.Empty);
        Assert.Contains("Agst Ref", expanded, StringComparison.Ordinal);
        Assert.Contains("2222.21", flat, StringComparison.Ordinal);
        Assert.Contains("1111.11", flat, StringComparison.Ordinal);

        r.SetAsOf(_book.AsOf);
        Assert.DoesNotContain(r.PayrollRows, x => x.IsBillTransaction);
        Assert.Equal(collapsed, Csv(r));
    }
}
