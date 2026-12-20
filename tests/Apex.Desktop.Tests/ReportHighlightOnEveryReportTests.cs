using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Apex.Desktop.Services;
using Apex.Desktop.Tests.Fixtures;
using Apex.Desktop.ViewModels;
using Apex.Desktop.Views;
using Apex.Ledger.Services;
using Xunit;

namespace Apex.Desktop.Tests;

/// <summary>
/// T2-195 (wave 17, track md, IV-530) — on every report the arrows move a highlight the operator can SEE: the line is
/// painted on a realised control, and it stays on screen however long the report is. Real keys on a shown window, over
/// the populated fixture company reloaded through a fresh <see cref="CompanyStorage"/>; the window is short so the
/// reports overflow it.
/// </summary>
public sealed class ReportHighlightOnEveryReportTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ApexMdHighlight_" + Guid.NewGuid().ToString("N"));
    private readonly MainWindow _w;
    private readonly MainWindowViewModel _vm;

    public ReportHighlightOnEveryReportTests()
    {
        var company = PopulatedCompanyFixture.BuildRegular();
        new VatService(company).EnableVat(tin: "29123456789");
        new CompanyStorage(_dir).Save(company);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

        _vm = new MainWindowViewModel(new CompanyStorage(_dir));
        _w = new MainWindow { DataContext = _vm, Width = 1440, Height = 620 };
        _w.Show();
        _vm.ShowCompanySelect();
        _vm.Menu.First(m => m.Label == PopulatedCompanyFixture.RegularCompanyName).Activate();
        Pump();
    }

    public void Dispose()
    {
        _w.Close();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private void Pump() { _w.UpdateLayout(); Dispatcher.UIThread.RunJobs(); _w.UpdateLayout(); }

    private void Key(PhysicalKey k, RawInputModifiers m = RawInputModifiers.None) { _w.KeyPressQwerty(k, m); Pump(); }

    /// <summary>The lines drawn as highlighted: the amber the cascade menus use, or a selected list item.</summary>
    private List<Control> Painted() => _w.GetVisualDescendants().OfType<Control>()
        .Where(c => c.IsEffectivelyVisible && c.DataContext is HighlightableRow
            && (c is ListBoxItem { IsSelected: true }
                || Fill(c) is ISolidColorBrush { Color: var color } && color == Color.Parse("#FFD54F")))
        .ToList();

    private static IBrush? Fill(Control c) => c switch { Border b => b.Background, Panel p => p.Background, _ => null };

    /// <summary>Null when the one painted line is <paramref name="expected"/> and lies inside every scroller around it.</summary>
    private string? Fault(HighlightableRow expected)
    {
        var painted = Painted();
        if (painted.Count != 1 || !ReferenceEquals(painted[0].DataContext, expected))
            return $"{painted.Count} painted line(s), not the one highlighted";
        foreach (var s in painted[0].GetVisualAncestors().OfType<ScrollViewer>())
        {
            var y = painted[0].TranslatePoint(default, s)!.Value.Y;
            if (y < -0.5 || y + painted[0].Bounds.Height > s.Viewport.Height + 0.5)
                return $"off screen: y {y:0} in a {s.Viewport.Height:0}px viewport";
        }
        return null;
    }

    private static bool HasALine(ReportsViewModel r) =>
        r.Rows.Any(x => !x.IsHeader && !x.IsTotal) || r.PayrollRows.Any(x => !x.IsTotal) || r.PayslipEarnings.Count > 0;

    [AvaloniaFact]
    public void Down_to_the_last_line_of_every_report_keeps_a_painted_highlight_on_screen()
    {
        var faults = new List<string>();
        var plain = new List<ReportKind>();
        var scrolled = 0;
        foreach (var kind in Enum.GetValues<ReportKind>())
        {
            _vm.OpenReport(kind);
            Pump();
            if (_vm.Reports is not { } r || !_vm.IsLiveReportPage) continue;
            if (!HasALine(r)) { Assert.Null(r.HighlightedLine); continue; }

            Key(PhysicalKey.ArrowDown);
            if (r.HighlightedLine is not { } first) { faults.Add($"{kind}: Down highlights nothing"); continue; }
            if (Fault(first) is { } f1) { faults.Add($"{kind}, first line: {f1}"); continue; }

            HighlightableRow last = first;
            for (var i = 0; i < 400; i++)
            {
                Key(PhysicalKey.ArrowDown);
                if (ReferenceEquals(r.HighlightedLine, last)) break;
                last = r.HighlightedLine!;
            }
            if (Fault(last) is { } f2) { faults.Add($"{kind}, last line: {f2}"); continue; }
            if (Painted()[0] is not ListBoxItem)
            {
                plain.Add(kind);
                if (Painted()[0].GetVisualAncestors().OfType<ScrollViewer>().Any(s => s.Offset.Y > 0)) scrolled++;
            }
        }

        Assert.True(faults.Count == 0, string.Join(Environment.NewLine, faults));
        // Anti-vacuity: the kinds T2-195 names, drawn without a ListBox, were reached, and some had to scroll.
        Assert.Superset(new HashSet<ReportKind> { ReportKind.GodownSummary, ReportKind.VatComputation,
            ReportKind.CstFormsReceivable, ReportKind.ReceivablesOutstanding, ReportKind.Payslip }, plain.ToHashSet());
        Assert.True(scrolled >= 5, $"only {scrolled} plain reports overflowed the window");
    }

    [AvaloniaFact]
    public void The_highlight_crosses_into_the_matrix_second_section_and_back()
    {
        _vm.OpenReport(ReportKind.PfForm6A);
        Pump();
        var r = _vm.Reports!;
        var second = r.PayrollRows2.Where(x => !x.IsTotal).ToList();
        Assert.NotEmpty(second);

        Key(PhysicalKey.ArrowUp);                  // from no highlight: the last line
        Assert.Same(second[^1], Painted().Single().DataContext);
        Assert.Null(Fault(second[^1]));
        for (var i = 0; i < second.Count; i++) Key(PhysicalKey.ArrowUp);
        Assert.Same(r.PayrollRows.Last(x => !x.IsTotal), Painted().Single().DataContext);
    }

    [AvaloniaFact]
    public void A_comparative_report_moves_its_own_lines_and_Enter_does_not_open_the_hidden_row()
    {
        _vm.OpenReport(ReportKind.TrialBalance);
        Pump();
        Key(PhysicalKey.ArrowDown);                // a single-column row is highlighted first
        Key(PhysicalKey.C, RawInputModifiers.Alt);
        Key(PhysicalKey.A, RawInputModifiers.Control);
        var r = _vm.Reports!;
        Assert.True(r.IsComparative);

        Key(PhysicalKey.Enter);                    // nothing is highlighted on the comparative grid
        Assert.Equal(Screen.Report, _vm.CurrentScreen);

        Key(PhysicalKey.ArrowDown);
        Key(PhysicalKey.ArrowDown);
        Assert.Same(r.ComparativeRows[1], Painted().Single().DataContext);
        for (var i = 2; i < r.ComparativeRows.Count + 2; i++) Key(PhysicalKey.ArrowDown);
        Assert.Null(Fault(r.ComparativeRows[^1]));
    }

    [AvaloniaFact]
    public void The_payslip_highlight_runs_from_earnings_into_deductions()
    {
        _vm.OpenReport(ReportKind.Payslip);
        Pump();
        var r = _vm.Reports!;
        Assert.NotEmpty(r.PayslipDeductions);
        for (var i = 0; i <= r.PayslipEarnings.Count; i++) Key(PhysicalKey.ArrowDown);
        Assert.Same(r.PayslipDeductions[0], Painted().Single().DataContext);
    }

    /// <summary>The rebuilt report's lines are new ones, so the old highlight must not stand for any of them.</summary>
    [AvaloniaFact]
    public void Rebuilding_a_matrix_report_leaves_no_highlight()
    {
        _vm.OpenReport(ReportKind.ReceivablesOutstanding);
        Pump();
        Key(PhysicalKey.ArrowDown);
        Assert.Single(Painted());
        _vm.Reports!.Show(ReportKind.ReceivablesOutstanding);
        Pump();
        Assert.Null(_vm.Reports!.HighlightedLine);
        Assert.Empty(Painted());
    }
}
