using System;
using System.Linq;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Apex.Ledger.Reports;
using Apex.Desktop.ViewModels;
using Apex.Desktop.Views;
using Xunit;

namespace Apex.Desktop.Tests;

/// <summary>
/// Census <b>11.13</b> regrade proof (wave 15, track kd; IV-473) — the row's only open clause, <i>operator-set ageing
/// windows on F6</i>, re-proved end to end: a book saved by one shell, opened in a SECOND shell over a FRESH store,
/// the report reached through the menu by the real arrow and Enter keys, then F6 &gt; basis &gt; criteria &gt; windows
/// typed into the boxes, and the figures read off the realised report.
///
/// <para>Vendor (TallyPrime), help.tallysolutions.com/manage-receivables-outstanding-tally/ (re-opened by content
/// 2026-12-03, last updated 2026-11-23): the Receivables, Payables, Ledger and Group sections each tell the operator
/// to configure the report view <i>"as per ageing by bill dates or by due dates and set the ageing windows"</i>.</para>
/// </summary>
public sealed class OutstandingsAgeingWindowsRegradeTests : IDisposable
{
    private readonly KdOutstandingsBook _book = new("Kd Regrade");

    public void Dispose() => _book.Dispose();

    private (MainWindow W, MainWindowViewModel Vm) Shell()
    {
        var vm = _book.OpenInFreshShell();
        var w = new MainWindow { DataContext = vm, Width = 1440, Height = 900 };
        w.Show();
        vm.ShowGateway();
        KdKeys.Pump(w);
        return (w, vm);
    }

    private static string[] SecondBand(ReportsViewModel r) =>
        r.PayrollRows2.Select(row => $"{row.Cells[0].Text}={row.Cells[1].Text}").ToArray();

    private static string[] OverdueBand(ReportsViewModel r)
    {
        var rows = r.Rows.ToList();
        var total = rows.FindIndex(x => x.IsTotal);
        return rows.Skip(total + 2).Select(x => $"{x.Particulars}={x.Amount}").ToArray();
    }

    [AvaloniaFact]
    public void Bills_receivable_F6_due_date_windows_typed_by_keyboard_re_age_the_reloaded_book()
    {
        var (w, vm) = Shell();
        try
        {
            KdKeys.ArrowToAndEnter(w, vm, "Statements of Accounts");
            KdKeys.ArrowToAndEnter(w, vm, "Outstandings");
            KdKeys.ArrowToAndEnter(w, vm, "Receivables");
            Assert.Equal(ReportKind.ReceivablesOutstanding, vm.Reports!.Kind);
            // The default as-of is the last voucher's date (day 120) — nothing set by hand.
            Assert.Equal(_book.AsOf, vm.Reports.AsOf);
            Assert.Equal(new[] { "Not due=2,500.01", "0-30 days=999.99", "31-60 days=1,234.57", "61-90 days=6,667.04", "90+ days=0.00" },
                SecondBand(vm.Reports));

            KdKeys.Press(w, PhysicalKey.F6);
            Assert.Equal(Screen.AgeingMethodPicker, vm.CurrentScreen);
            KdKeys.Press(w, PhysicalKey.Enter);                  // Ageing by Due Date
            Assert.Equal(Screen.AgeingCriteria, vm.CurrentScreen);
            KdKeys.Press(w, PhysicalKey.Tab);                    // period 1 To
            KdKeys.Retype(w, "15");
            KdKeys.Press(w, PhysicalKey.Tab);                    // period 2 From
            KdKeys.Retype(w, "16");
            KdKeys.Press(w, PhysicalKey.Enter);

            Assert.Equal(Screen.Report, vm.CurrentScreen);
            Assert.Equal(new[] { "Not due=2,500.01", "1-15 days=999.99", "16-60 days=1,234.57", "61-90 days=6,667.04", "91+ days=0.00" },
                SecondBand(vm.Reports!));
            Assert.Equal("11,401.61", vm.Reports!.PayrollRows.Single(x => x.IsTotal).Cells[5].Text);
        }
        finally { w.Close(); }
    }

    [AvaloniaFact]
    public void Overdue_payables_F6_bill_date_windows_typed_by_keyboard_put_a_bill_on_its_edge()
    {
        var (w, vm) = Shell();
        try
        {
            KdKeys.ArrowToAndEnter(w, vm, "Exception Reports");
            KdKeys.ArrowToAndEnter(w, vm, "Overdue Payables");
            Assert.Equal(ReportKind.OverduePayables, vm.Reports!.Kind);
            Assert.Equal(new[] { "Not due=0.00", "0-30 days=7,777.77", "31-60 days=444.43", "61-90 days=0.00", "90+ days=0.00" },
                OverdueBand(vm.Reports));   // due-date basis: PB-9 20 overdue, PB-8 60 overdue

            KdKeys.Press(w, PhysicalKey.F6);
            KdKeys.Press(w, PhysicalKey.ArrowDown);              // Ageing by Bill Date
            KdKeys.Press(w, PhysicalKey.Enter);
            Assert.Equal(Screen.AgeingCriteria, vm.CurrentScreen);
            Assert.Equal(AgeingMethod.ByBillDate, vm.AgeingCriteria!.Method);
            KdKeys.Press(w, PhysicalKey.Tab);                    // period 1 To
            KdKeys.Retype(w, "25");
            KdKeys.Press(w, PhysicalKey.Tab);                    // period 2 From
            KdKeys.Retype(w, "26");
            KdKeys.Press(w, PhysicalKey.Tab);                    // period 2 To
            KdKeys.Retype(w, "70");
            KdKeys.Press(w, PhysicalKey.Tab);                    // period 3 From
            KdKeys.Retype(w, "71");
            KdKeys.Press(w, PhysicalKey.Enter);

            Assert.Equal(Screen.Report, vm.CurrentScreen);
            // PB-9 is 70 days old — ON the 26-70 edge; PB-8 is 90 days old — the 71-90 window.
            Assert.Equal(new[] { "Ageing by Bill Date", "0-25 days=0.00", "26-70 days=7,777.77", "71-90 days=444.43", "91+ days=0.00" },
                new[] { vm.Reports!.Rows.Single(x => x.IsHeader && x.Particulars.StartsWith("Ageing by", StringComparison.Ordinal)).Particulars }
                    .Concat(OverdueBand(vm.Reports!)).ToArray());
            Assert.Equal("8,222.20", vm.Reports!.Rows.Single(x => x.IsTotal).Amount);
        }
        finally { w.Close(); }
    }
}
