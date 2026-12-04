using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Apex.Desktop.ViewModels;
using Xunit;

namespace Apex.Desktop.Tests.Fixtures;

/// <summary>
/// Census 4.17 clause (2), wave 15 track kc — the Memorandum Register is now MONTH-WISE (vendor:
/// <c>help.tallysolutions.com/memorandum-voucher/</c>, "a month-wise view … Drill down from a particular month to
/// view the list of Memorandum Vouchers"). Tests that need the memo LIST open the register and drill the month
/// that holds <c>date</c> with the real Enter key, exactly as an operator does.
/// </summary>
internal static class MemorandumRegisterNav
{
    private static void Pump(Window window)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    /// <summary>Opens the register (month level), highlights the month containing <paramref name="date"/> and
    /// presses Enter; returns with the voucher-wise list as the live report.</summary>
    public static void OpenOnMonthList(MainWindowViewModel vm, Window window, DateOnly date)
    {
        vm.OpenReport(ReportKind.MemorandumRegister);
        Pump(window);
        var month = vm.Reports!.Rows.Single(r => r.DrillPeriod is { } p && p.From <= date && date <= p.To);
        vm.Reports!.SelectedRow = month;
        Pump(window);
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Pump(window);
        Assert.Equal(ReportKind.MemorandumRegister, vm.Reports!.Kind);
        Assert.StartsWith("Memorandum Register — ", vm.Reports!.Title);
    }
}
