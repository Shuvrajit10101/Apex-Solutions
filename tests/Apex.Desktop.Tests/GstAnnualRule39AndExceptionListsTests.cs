using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Io;
using Apex.Ledger.Reports;
using Apex.Ledger.Services;
using Apex.Desktop.Services;
using Apex.Desktop.ViewModels;
using Apex.Desktop.Views;
using Microsoft.Data.Sqlite;
using Xunit;
using static Apex.Desktop.Tests.GstAnnualSectionsBook;

namespace Apex.Desktop.Tests;

/// <summary>
/// Wave 19 track pd — census 6.12, T2-212 (4) and (5), and T2-230 (4), on <see cref="GstAnnualSectionsBook"/> (two
/// registrations, odd paisa) RELOADED through a fresh <see cref="CompanyStorage"/>, driven by the window's own keys.
/// Vendor (<c>help.tallysolutions.com/tally-prime/india-gst/gst-annual-computation-tally/</c>, last updated 2026-04-15,
/// read by content 2026-12-22): the row <i>"ISD credit note received (Rule 39)"</i> shows journals with the nature
/// <i>"Reversal of Input Tax Credit with ISD credit note – Rule 39(1)(j)(ii)"</i>; Ctrl+J lists <i>"Transactions Accepted
/// as Valid"</i> and <i>"Vouchers Ignored with Conflicts"</i>.
/// </summary>
public sealed class GstAnnualRule39AndExceptionListsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ApexGacPd_" + Guid.NewGuid().ToString("N"));
    private const string Name = "Annual Pd Co";

    public GstAnnualRule39AndExceptionListsTests()
    {
        var c = CompanyFactory.CreateSeeded(Name, FyFrom);
        Fill(c);
        new CompanyStorage(_dir).Save(c);
        SqliteConnection.ClearAllPools();
    }

    public void Dispose()
    {
        try
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private Company Reload()
    {
        SqliteConnection.ClearAllPools();
        var fresh = new CompanyStorage(_dir);
        return fresh.Load(fresh.ListCompanies().Single(e => e.Name == Name));
    }

    private string DbPath() => Directory.GetFiles(_dir, "*.db", SearchOption.AllDirectories).Single();

    private (MainWindowViewModel Vm, MainWindow W) OpenCompany()
    {
        SqliteConnection.ClearAllPools();
        var vm = new MainWindowViewModel(new CompanyStorage(_dir));
        vm.ShowCompanySelect();
        var bound = vm.Menu.Count + 2;
        for (var i = 0; i < bound && vm.Company is null; i++)
        {
            if (vm.Menu[vm.SelectedIndex].Label == Name) vm.Menu[vm.SelectedIndex].Activate();
            else vm.MoveDown();
        }
        Assert.NotNull(vm.Company);
        var w = new MainWindow { DataContext = vm, Width = 1440, Height = 900 };
        w.Show();
        vm.ShowGateway();
        KdKeys.Pump(w);
        KdKeys.ArrowToAndEnter(w, vm, "Statutory Reports");
        KdKeys.ArrowToAndEnter(w, vm, "Annual Returns");
        return (vm, w);
    }

    private (MainWindowViewModel Vm, MainWindow W) OpenReport()
    {
        var (vm, w) = OpenCompany();
        KdKeys.ArrowToAndEnter(w, vm, "GST Annual Computation");
        Assert.Equal(ReportKind.GstAnnualComputation, vm.Reports!.Kind);
        return (vm, w);
    }

    /// <summary>Walks the real Down / Up keys to the drillable row <paramref name="label"/>, presses Enter.</summary>
    private static ReportsViewModel Open(MainWindow w, MainWindowViewModel vm, string label)
    {
        var r = vm.Reports!;
        for (var i = 0; i <= r.Rows.Count; i++)
        {
            if (r.SelectedRow is { } sel && sel.Col1.Trim() == label)
            {
                KdKeys.Press(w, PhysicalKey.Enter);
                return vm.Reports!;
            }
            var target = r.Rows.ToList().FindIndex(x => x.Col1.Trim() == label && x.CanDrill);
            var at = r.SelectedRow is { } current ? r.Rows.IndexOf(current) : -1;
            KdKeys.Press(w, target < at ? PhysicalKey.ArrowUp : PhysicalKey.ArrowDown);
        }
        Assert.Fail($"'{label}' was not reachable with the Down key. Rows: {string.Join(" / ", r.Rows.Select(x => x.Col1))}");
        return r;
    }

    /// <summary>Moves the highlight with the real Down / Up keys (bounded) onto the voucher row <paramref name="id"/>.</summary>
    private static void HighlightVoucher(MainWindow w, ReportsViewModel r, Guid id)
    {
        for (var i = 0; i <= r.Rows.Count * 2; i++)
        {
            if (r.SelectedRow is { } sel && sel.DrillVoucherId == id) return;
            var target = r.Rows.ToList().FindIndex(x => x.DrillVoucherId == id);
            var at = r.SelectedRow is { } current ? r.Rows.IndexOf(current) : -1;
            KdKeys.Press(w, target < at ? PhysicalKey.ArrowUp : PhysicalKey.ArrowDown);
        }
        Assert.Fail("The voucher row was not reachable with the Down / Up keys.");
    }

    private static ReportRow Row(ReportsViewModel r, string label) => r.Rows.Single(x => x.Col1.Trim() == label);

    private static string Cells(ReportRow r) => $"{r.Col2}|{r.Col3}|{r.Col4}|{r.Col5}|{r.Col6}|{r.Col7}";

    private static ReportRow[] Vouchers(ReportsViewModel r) =>
        r.Rows.Where(x => x.DrillVoucherId != Guid.Empty || x.DrillInventoryVoucherId != Guid.Empty).ToArray();

    private static string[] Lines(ReportsViewModel summary) =>
        summary.Rows.Where(r => r.Col8.Length > 0).Select(r => $"{r.Col1.Trim()}={r.Col8}").ToArray();

    private static string Money2(decimal d) => d.ToString("0.00", CultureInfo.InvariantCulture);

    // ======================================================================== T2-212 (4) — Rule 39

    /// <summary>
    /// 🔴 T2-212 (4) BY KEYS: Alt+J on the report → Record ISD Credit → the ISD credit note picked on the REALISED combo →
    /// Ctrl+A. The annual computation's "ISD credit note received (Rule 39)" row — nil before — carries the odd-paisa heads
    /// when Esc returns; on the RELOADED book GSTR-9 Table 7B and the Table 7 total move by exactly that, and the filed JSON
    /// carries <c>tbl7b_rule39_paisa</c>.
    /// </summary>
    [AvaloniaFact]
    public void An_isd_credit_note_keyed_from_alt_j_fills_the_rule_39_row_and_gstr9_table_7b()
    {
        var before = Gstr9.Build(Reload(), FyFrom, FyTo, GstRegistration.PrimaryId);
        Assert.Equal(0m, before.Table7Rule39.Amount);
        Assert.DoesNotContain("tbl7b_rule39_paisa",
            Encoding.UTF8.GetString(GstReturnJson.Gstr9(Reload(), FyFrom, FyTo, GstRegistration.PrimaryId)));

        var (vm, w) = OpenReport();
        try
        {
            var summary = vm.Reports!;
            KdKeys.Press(w, PhysicalKey.J, RawInputModifiers.Alt);
            KdKeys.ArrowToAndEnter(w, vm, "Record ISD Credit");
            Assert.Equal(Screen.RecordIsdCredit, vm.CurrentScreen);
            var form = vm.RecordIsdCredit!;

            var box = w.GetVisualDescendants().OfType<ComboBox>()
                .Single(c => c.Name == "IsdDocumentKindBox" && c.IsEffectivelyVisible);
            Assert.Equal(["ISD Invoice/Debit Note", "ISD credit note – Rule 39(1)(j)(ii)"], box.Items.Cast<string>().ToArray());
            box.SelectedIndex = 1;
            KdKeys.Pump(w);
            Assert.True(form.IsCreditNote);
            Assert.Contains(w.GetVisualDescendants().OfType<TextBlock>(),
                t => t.IsEffectivelyVisible && t.Text == "Reversal of Input Tax Credit  >  ISD credit note – Rule 39(1)(j)(ii)");

            form.DocumentNumberText = "ISD-CN/7";
            form.CgstText = "3.03";
            form.SgstText = "3.04";
            form.SelectedCounterpart = form.CounterpartOptions.Single(l => l.Name == "Head Office Account");
            KdKeys.Press(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.True(form.LastActionSucceeded, form.Message);
            Assert.Contains(form.Recorded, r => r.Document == "Credit note ISD-CN/7");
            KdKeys.Press(w, PhysicalKey.Escape);

            Assert.Same(summary, vm.Reports);
            Assert.Equal("||3.03|3.04||6.07", Cells(Row(summary, "ISD credit note received (Rule 39)")));
            Assert.Equal(Money2(before.Table7ItcReversed.Amount + 6.07m),
                Row(summary, "7  ITC reversed and ineligible ITC declared").Col7);
        }
        finally { w.Close(); }

        var c = Reload();
        var after = Gstr9.Build(c, FyFrom, FyTo, GstRegistration.PrimaryId);
        Assert.Equal(6.07m, after.Table7Rule39.Amount);
        Assert.Equal(before.Table7ItcReversed.Amount + 6.07m, after.Table7ItcReversed.Amount);
        Assert.Equal(before.Table7Cgst.Amount + 3.03m, after.Table7Cgst.Amount);
        Assert.Equal(before.Table7Sgst.Amount + 3.04m, after.Table7Sgst.Amount);
        Assert.Contains("\"tbl7b_rule39_paisa\": 607",
            Encoding.UTF8.GetString(GstReturnJson.Gstr9(c, FyFrom, FyTo, GstRegistration.PrimaryId)));
        // The category row foots to the reloaded book's own contributions and to GSTR-9.
        var rule39 = GstAnnualComputation.Select(
            GstAnnualComputation.Contributions(c, FyFrom, FyTo, GstRegistration.PrimaryId, GstAnnualSection.ItcReversed),
            GstAnnualCategory.ReversalRule39, null, null);
        Assert.Equal(6.07m, GstAnnualComputation.Sum(rule39).Cgst.Amount + GstAnnualComputation.Sum(rule39).Sgst.Amount);
        // The posting reverses the credit: Cr Input CGST / SGST tagged Rule 39, Dr the counterpart.
        var note = c.Vouchers.Single(v => v.Lines.Any(l => l.Gst is { Adjustment: GstAdjustmentKind.ReversalRule39 }));
        Assert.All(note.Lines.Where(l => l.Gst is not null), l => Assert.Equal(DrCr.Credit, l.Side));
        Assert.Equal("Head Office Account", c.FindLedger(note.Lines.Single(l => l.Side == DrCr.Debit).LedgerId)!.Name);
    }

    // ======================================================================== T2-212 (5) — the stored Ctrl+J lists

    /// <summary>
    /// 🔴 T2-212 (5) BY KEYS: on the uncertain list Alt+J accepts one voucher as valid and Alt+H excludes the other; the
    /// Total Vouchers lines move (Included 24→25, Not relevant 4→5, Uncertain 2→0) and no figure moves; Ctrl+J then lists
    /// each under the vendor's own heading; Alt+H on the ignored list includes it again. The marks are on the RAW v76 rows
    /// and on a book reloaded through a fresh store; the filed GSTR-9 JSON is byte-identical throughout.
    /// </summary>
    [AvaloniaFact]
    public void Uncertain_vouchers_accepted_and_excluded_by_keys_are_stored_and_listed_by_ctrl_j()
    {
        var jsonBefore = GstReturnJson.Gstr9(Reload(), FyFrom, FyTo, GstRegistration.PrimaryId);
        Guid accepted, ignored;
        var (vm, w) = OpenReport();
        try
        {
            var summary = vm.Reports!;
            Assert.Contains("Included in Return=24", Lines(summary));
            Assert.Contains("Not relevant for this Report=4", Lines(summary));
            Assert.Contains("Uncertain Transactions (Corrections needed)=2", Lines(summary));

            var uncertain = Open(w, vm, "Uncertain Transactions (Corrections needed)");
            var both = Vouchers(uncertain).Select(r => r.DrillVoucherId).ToArray();
            Assert.Equal(2, both.Length);
            (accepted, ignored) = (both[0], both[1]);

            HighlightVoucher(w, uncertain, accepted);
            KdKeys.Press(w, PhysicalKey.J, RawInputModifiers.Alt);
            Assert.Equal(Screen.Report, vm.CurrentScreen);   // Alt+J on this list is Accept as is, not Stat Adjustment
            Assert.Equal("Accepted as valid: listed under Transactions Accepted as Valid (Ctrl+J).", vm.Notice);
            Assert.Equal([ignored], Vouchers(vm.Reports!).Select(r => r.DrillVoucherId).ToArray());

            HighlightVoucher(w, vm.Reports!, ignored);
            KdKeys.Press(w, PhysicalKey.H, RawInputModifiers.Alt);
            Assert.Equal("Excluded: listed under Vouchers Ignored with Conflicts (Ctrl+J).", vm.Notice);
            Assert.Empty(Vouchers(vm.Reports!));
            KdKeys.Press(w, PhysicalKey.Escape);

            Assert.Same(summary, vm.Reports);
            Assert.Contains("Included in Return=25", Lines(summary));
            Assert.Contains("Not relevant for this Report=5", Lines(summary));
            Assert.Contains("Uncertain Transactions (Corrections needed)=0", Lines(summary));

            KdKeys.Press(w, PhysicalKey.J, RawInputModifiers.Control);
            KdKeys.ArrowToAndEnter(w, vm, "Transactions Accepted as Valid");
            var acceptedList = Vouchers(vm.Reports!);
            Assert.Equal([accepted], acceptedList.Select(r => r.DrillVoucherId).ToArray());
            Assert.Contains("Accepted as valid by hand", acceptedList[0].Col1);
            KdKeys.Press(w, PhysicalKey.Escape);

            KdKeys.Press(w, PhysicalKey.J, RawInputModifiers.Control);
            KdKeys.ArrowToAndEnter(w, vm, "Vouchers Ignored with Conflicts");
            var ignoredList = vm.Reports!;
            Assert.Equal([ignored], Vouchers(ignoredList).Select(r => r.DrillVoucherId).ToArray());
            Assert.Contains("Ignored with conflicts by hand", Vouchers(ignoredList)[0].Col1);
        }
        finally { w.Close(); }

        // The raw v76 rows, then a book reloaded through a fresh store.
        Assert.Equal(new[] { $"{accepted:D}|1", $"{ignored:D}|2" }, RawMarks());
        var c = Reload();
        Assert.Equal(GstAnnualOverride.AcceptedAsValid, c.FindVoucher(accepted)!.GstAnnualOverride);
        Assert.Equal(GstAnnualOverride.Ignored, c.FindVoucher(ignored)!.GstAnnualOverride);
        Assert.Equal(jsonBefore, GstReturnJson.Gstr9(c, FyFrom, FyTo, GstRegistration.PrimaryId));   // no figure moved

        // Include the ignored voucher again from its list: Alt+H a second time clears the mark.
        (vm, w) = OpenReport();
        try
        {
            KdKeys.Press(w, PhysicalKey.J, RawInputModifiers.Control);
            KdKeys.ArrowToAndEnter(w, vm, "Vouchers Ignored with Conflicts");
            HighlightVoucher(w, vm.Reports!, ignored);
            KdKeys.Press(w, PhysicalKey.H, RawInputModifiers.Alt);
            Assert.Equal("The mark is cleared: the computation places the voucher again.", vm.Notice);
            Assert.Empty(Vouchers(vm.Reports!));
        }
        finally { w.Close(); }
        Assert.Equal(new[] { $"{accepted:D}|1" }, RawMarks());
        Assert.Contains(GstAnnualComputation.VouchersOf(
                GstAnnualComputation.Vouchers(Reload(), FyFrom, FyTo, GstRegistration.PrimaryId), GstAnnualVoucherLine.Uncertain),
            e => e.VoucherId == ignored);
    }

    /// <summary>A voucher with no conflict cannot be marked: Alt+J on the not-relevant list over a cancelled sale is refused
    /// by name and nothing is stored.</summary>
    [AvaloniaFact]
    public void A_voucher_with_no_conflict_is_refused_and_nothing_is_stored()
    {
        var (vm, w) = OpenReport();
        try
        {
            var other = Open(w, vm, "Not relevant for this Report");
            var cancelled = Vouchers(other).First(r => r.DrillVoucherId != Guid.Empty && r.Col1.Contains("Cancelled"));
            HighlightVoucher(w, other, cancelled.DrillVoucherId);
            KdKeys.Press(w, PhysicalKey.J, RawInputModifiers.Alt);
            Assert.Equal("This voucher has no conflict on the annual computation, so there is nothing to accept or exclude.",
                vm.Notice);
        }
        finally { w.Close(); }
        Assert.Empty(RawMarks());
    }

    private string[] RawMarks()
    {
        SqliteConnection.ClearAllPools();
        using var conn = new SqliteConnection(new SqliteConnectionStringBuilder
            { DataSource = DbPath(), Mode = SqliteOpenMode.ReadOnly }.ToString());
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id || '|' || gst_annual_override FROM vouchers WHERE gst_annual_override <> 0 ORDER BY gst_annual_override;";
        var rows = new System.Collections.Generic.List<string>();
        using (var r = cmd.ExecuteReader()) while (r.Read()) rows.Add(r.GetString(0));
        SqliteConnection.ClearPool(conn);
        return rows.ToArray();
    }
}
