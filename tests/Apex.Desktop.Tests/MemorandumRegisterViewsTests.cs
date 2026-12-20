using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Apex.Desktop.Services;
using Apex.Desktop.ViewModels;
using Apex.Desktop.Views;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Io;
using Apex.Ledger.Services;
using Xunit;
using DomainLedger = Apex.Ledger.Domain.Ledger;

namespace Apex.Desktop.Tests;

/// <summary>
/// Census 4.17, wave 16 track lb (T2-198) — the vendor's three views on the Memorandum Register, each reached by its
/// vendor key through the real window key handler, on a book opened through a FRESH <see cref="CompanyStorage"/>.
/// Vendor, TallyPrime, <c>help.tallysolutions.com/memorandum-voucher/</c> (last updated 2026-10-22), by content:
/// <i>"press F8 (Columnar)"</i>, <i>"press Ctrl+H (Change View) and select Columnar"</i>, <i>"press Ctrl+H and select
/// Extract"</i>, <i>"press Ctrl+J (Exception Reports)"</i> for the cancelled and post-dated vouchers.
///
/// <para>The book (odd paisa; d = books-begin): <b>M1</b> d+4 Office Rent Dr / Till Cash Cr 1,234.57; <b>M2</b> d+8
/// Travel Dr 2,499.99 / Petty Cash Cr 2,000.00 / Till Cash Cr 499.99; <b>M5</b> d+19 Courier Dr 10.10, Stationery Dr
/// 20.20 / Till Cash Cr 30.30; <b>MX</b> d+11 Travel Dr / Till Cash Cr 777.77, CANCELLED; <b>M3</b> d+39 Office Rent Dr /
/// Petty Cash Cr 100.01, POST-DATED. Live total 3,864.87; the first month holds M1, M2, M5 (3,764.86).</para>
/// </summary>
public sealed class MemorandumRegisterViewsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ApexLbViews_" + Guid.NewGuid().ToString("N"));
    private readonly string _name = "Lb Views " + Guid.NewGuid().ToString("N")[..6];
    private readonly Guid _m1, _m2, _m3, _m5, _mx;
    private MainWindow? _w;

    public MemorandumRegisterViewsTests()
    {
        var storage = new CompanyStorage(_dir);
        var vm = new MainWindowViewModel(storage) { NewCompanyName = _name };
        vm.CreateCompany();
        var c = vm.Company!;
        var d = c.BooksBeginFrom;
        DomainLedger L(string name, string group, bool dr)
        {
            var l = new DomainLedger(Guid.NewGuid(), name, c.FindGroupByName(group)!.Id, Money.Zero, openingIsDebit: dr);
            c.AddLedger(l);
            return l;
        }
        var rent = L("Office Rent", "Indirect Expenses", true);
        var till = L("Till Cash", "Cash-in-Hand", true);
        var travel = L("Travel", "Indirect Expenses", true);
        var petty = L("Petty Cash", "Cash-in-Hand", true);
        var courier = L("Courier", "Indirect Expenses", true);
        var stationery = L("Stationery", "Indirect Expenses", true);
        var memoType = c.FindVoucherTypeByName("Memorandum")!.Id;
        var svc = new LedgerService(c);
        EntryLine Dr(DomainLedger l, decimal a) => new(l.Id, Money.FromRupees(a), DrCr.Debit);
        EntryLine Cr(DomainLedger l, decimal a) => new(l.Id, Money.FromRupees(a), DrCr.Credit);
        Guid Memo(int day, string narration, bool postDated, params EntryLine[] lines) =>
            svc.Post(new Voucher(Guid.NewGuid(), memoType, d.AddDays(day), lines.ToList(), narration: narration,
                postDated: postDated)).Id;

        _m1 = Memo(4, "Rent estimate", false, Dr(rent, 1_234.57m), Cr(till, 1_234.57m));
        _m2 = Memo(8, "Trip float", false, Dr(travel, 2_499.99m), Cr(petty, 2_000.00m), Cr(till, 499.99m));
        _mx = Memo(11, "Dropped trip", false, Dr(travel, 777.77m), Cr(till, 777.77m));
        _m5 = Memo(19, "Sundries", false, Dr(courier, 10.10m), Dr(stationery, 20.20m), Cr(till, 30.30m));
        _m3 = Memo(39, "Next rent", true, Dr(rent, 100.01m), Cr(petty, 100.01m));
        svc.Cancel(_mx);

        storage.Save(c);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
    }

    public void Dispose()
    {
        _w?.Close();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static void Pump(Window w) { w.UpdateLayout(); Dispatcher.UIThread.RunJobs(); w.UpdateLayout(); }

    private void Key(PhysicalKey k, RawInputModifiers m = RawInputModifiers.None) { _w!.KeyPressQwerty(k, m); Pump(_w); }

    /// <summary>A fresh shell over a fresh store; Alt+G > "Memorandum Register" > Enter (the month-wise level).</summary>
    private MainWindowViewModel OpenRegister()
    {
        var vm = new MainWindowViewModel(new CompanyStorage(_dir));
        _w = new MainWindow { DataContext = vm, Width = 1600, Height = 1000 };
        _w.Show();
        vm.ShowCompanySelect();
        Pump(_w);
        vm.Menu.Single(m => m.Label == _name).Activate();
        Pump(_w);
        Key(PhysicalKey.G, RawInputModifiers.Alt);
        foreach (var ch in "Memorandum Register") { _w.KeyTextInput(ch.ToString()); Pump(_w); }
        Key(PhysicalKey.Enter);
        Assert.Equal(ReportKind.MemorandumRegister, vm.Reports!.Kind);
        Assert.Equal(MemorandumRegisterView.Register, vm.Reports.MemorandumView);
        return vm;
    }

    /// <summary>From the month-wise level: Down to the first month that holds memoranda, Enter (bounded).</summary>
    private void DrillFirstMonth(MainWindowViewModel vm)
    {
        for (var i = 0; i < 20 && vm.Reports!.SelectedRow is not { DrillPeriod: not null, Secondary: "3 memoranda" }; i++)
            Key(PhysicalKey.ArrowDown);
        Assert.Equal("3 memoranda", vm.Reports!.SelectedRow!.Secondary);
        Key(PhysicalKey.Enter);
        Assert.StartsWith("Memorandum Register — ", vm.Reports!.Title);
    }

    /// <summary>In the active menu column: Down until <paramref name="label"/> is highlighted (bounded by the item
    /// count, failing by name), then Enter.</summary>
    private void Choose(MainWindowViewModel vm, string label)
    {
        var col = vm.Columns[vm.ActiveColumnIndex];
        for (var i = 0; i <= col.Items.Count && col.Selected?.Label != label; i++) Key(PhysicalKey.ArrowDown);
        if (col.Selected?.Label != label) Assert.Fail($"'{label}' was never highlighted in '{col.Title}'.");
        Key(PhysicalKey.Enter);
    }

    private static string Pdf(ReportsViewModel r) =>
        Encoding.Latin1.GetString(ReportPdf.Render(ReportPrintProjector.Project(r), new PageConfig()));

    // ------------------------------------------------------------------------------------------- F8 Columnar

    [AvaloniaFact]
    public void F8_on_the_month_level_shows_the_columnar_view_with_a_column_per_ledger_and_footing_totals()
    {
        var vm = OpenRegister();
        Key(PhysicalKey.F8);
        Assert.True(vm.IsColumnarOptionsOpen);
        Key(PhysicalKey.A, RawInputModifiers.Control);   // the options step, as it opens: a column per ledger

        var r = vm.Reports!;
        Assert.Equal(MemorandumRegisterView.Columnar, r.MemorandumView);
        Assert.True(r.IsMemorandumColumnar);
        Assert.Equal(Screen.Report, vm.CurrentScreen);
        Assert.Equal("Memorandum Register (Columnar)", r.Title);

        // The realised grid: visible, the accounting grid hidden, one caption per ledger in first-appearance order.
        var grid = _w!.GetVisualDescendants().OfType<Grid>().Single(g => g.Name == "MemorandumColumnarGrid");
        Assert.True(grid.IsEffectivelyVisible);
        var headers = grid.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => t.Classes.Contains("colHdr")).Select(t => t.Text).ToList();
        Assert.Equal(new[] { "Date", "Vch No.", "Particulars", "Amount", "Office Rent", "Till Cash", "Travel",
            "Petty Cash", "Courier", "Stationery" }, headers);

        // Rows: M1, M2, M5, M3 (the post-dated memo is live) and the total; the cancelled memo is absent.
        var data = r.Rows.Where(x => !x.IsTotal).ToList();
        Assert.Equal(new[] { _m1, _m2, _m5, _m3 }, data.Select(x => x.DrillVoucherId));
        var m2 = data[1];
        Assert.Equal("2,499.99", m2.Col4);
        Assert.Equal(new[] { "", "499.99 Cr", "2,499.99 Dr", "2,000.00 Cr", "", "" }, m2.MemoCells.Select(c => c.Text));
        var m5 = data[2];
        Assert.Equal(new[] { "", "30.30 Cr", "", "", "10.10 Dr", "20.20 Dr" }, m5.MemoCells.Select(c => c.Text));
        var total = r.Rows.Single(x => x.IsTotal);
        Assert.Equal("3,864.87", total.Col4);
        Assert.Equal(new[] { "1,334.58 Dr", "1,764.86 Cr", "2,499.99 Dr", "2,100.01 Cr", "10.10 Dr", "20.20 Dr" },
            total.MemoCells.Select(c => c.Text));

        // The printed page carries the same captions and figures (Tj operands of the emitted PDF).
        var page = Pdf(r);
        Assert.Contains("(Stationery) Tj", page, StringComparison.Ordinal);
        Assert.Contains("(Petty Cash) Tj", page, StringComparison.Ordinal);
        Assert.Contains("(2,000.00 Cr) Tj", page, StringComparison.Ordinal);
        Assert.Contains("(1,764.86 Cr) Tj", page, StringComparison.Ordinal);
        Assert.Contains("(3,864.87) Tj", page, StringComparison.Ordinal);
        Assert.DoesNotContain("(777.77", page, StringComparison.Ordinal);

        // F8 again opens the options to alter them; Ctrl+H > Show Original View returns to the month-wise register.
        Assert.Contains(vm.ButtonBar, b => b.Key == "F8" && b.Caption == "Columnar");
        Key(PhysicalKey.F8);
        Assert.True(vm.IsColumnarOptionsOpen);
        Key(PhysicalKey.Escape);
        Assert.True(vm.Reports!.IsMemorandumColumnar);
        Key(PhysicalKey.H, RawInputModifiers.Control);
        Choose(vm, ChangeViewMenu.ShowOriginalViewVerb);
        Assert.Equal(MemorandumRegisterView.Register, vm.Reports!.MemorandumView);
        Assert.Contains(vm.Reports!.Rows, x => x.DrillPeriod is not null);
        Assert.False(grid.IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public void F8_on_a_months_list_level_shows_that_month_only_and_Enter_on_a_row_opens_the_memo_in_alteration()
    {
        var vm = OpenRegister();
        DrillFirstMonth(vm);
        Key(PhysicalKey.F8);
        Key(PhysicalKey.A, RawInputModifiers.Control);

        var r = vm.Reports!;
        Assert.True(r.IsMemorandumColumnar);
        Assert.Equal(new[] { _m1, _m2, _m5 }, r.Rows.Where(x => !x.IsTotal).Select(x => x.DrillVoucherId));
        Assert.Equal("3,764.86", r.Rows.Single(x => x.IsTotal).Col4);

        // Down x2 lands on M2 (arrows step over nothing here); Enter opens it in alteration, as on the list.
        for (var i = 0; i < 6 && r.SelectedRow?.DrillVoucherId != _m2; i++) Key(PhysicalKey.ArrowDown);
        Assert.Equal(_m2, r.SelectedRow!.DrillVoucherId);
        Key(PhysicalKey.Enter);
        Assert.Equal(Screen.VoucherEntry, vm.CurrentScreen);
        Assert.Equal(_m2, vm.VoucherEntry!.AlteringVoucherId);
    }

    // ------------------------------------------------------------------------------------------- Ctrl+H

    [AvaloniaFact]
    public void Ctrl_H_lists_Columnar_and_Extract_first_and_Columnar_opens_the_columnar_view()
    {
        var vm = OpenRegister();
        Key(PhysicalKey.H, RawInputModifiers.Control);
        Assert.Equal(Screen.ChangeViewMenu, vm.CurrentScreen);
        var labels = vm.Columns[vm.ActiveColumnIndex].Items.Where(i => i.IsSelectable).Select(i => i.Label).ToList();
        Assert.Equal(new[] { ChangeViewMenu.ColumnarVerb, ChangeViewMenu.ExtractVerb }
            .Concat(ChangeViewMenu.OfferedVerbs), labels);

        Choose(vm, ChangeViewMenu.ColumnarVerb);
        Assert.Equal(Screen.Report, vm.CurrentScreen);
        Assert.True(vm.IsColumnarOptionsOpen);   // the same options step F8 opens
        Key(PhysicalKey.A, RawInputModifiers.Control);
        Assert.True(vm.Reports!.IsMemorandumColumnar);
        Assert.Equal(4, vm.Reports.Rows.Count(x => x.DrillVoucherId != Guid.Empty));
    }

    [AvaloniaFact]
    public void Ctrl_H_Extract_on_the_list_level_shows_gross_debit_and_credit_per_ledger_that_tie_to_the_register()
    {
        var vm = OpenRegister();
        DrillFirstMonth(vm);
        Key(PhysicalKey.H, RawInputModifiers.Control);
        Choose(vm, ChangeViewMenu.ExtractVerb);

        var r = vm.Reports!;
        Assert.Equal(Screen.Report, vm.CurrentScreen);
        Assert.Equal(MemorandumRegisterView.Extract, r.MemorandumView);
        Assert.Equal("Memorandum Register (Extract)", r.Title);
        Assert.True(r.IsAccountingReport);
        var rows = r.Rows.Where(x => !x.IsTotal).Select(x => (x.Particulars, x.Debit, x.Credit)).ToList();
        Assert.Equal(new[]
        {
            ("Office Rent", "1,234.57", ""),
            ("Till Cash", "", "1,764.86"),
            ("Travel", "2,499.99", ""),
            ("Petty Cash", "", "2,000.00"),
            ("Courier", "10.10", ""),
            ("Stationery", "20.20", ""),
        }, rows);
        var total = r.Rows.Single(x => x.IsTotal);
        Assert.Equal(("3,764.86", "3,764.86"), (total.Debit, total.Credit));   // = the month's register total

        var page = Pdf(r);
        Assert.Contains("(Stationery) Tj", page, StringComparison.Ordinal);
        Assert.Contains("(1,764.86) Tj", page, StringComparison.Ordinal);
        Assert.Contains("(3,764.86) Tj", page, StringComparison.Ordinal);

        // Ctrl+H > Show Original View undoes the view IN PLACE: the list of that month, not the month-wise register.
        Key(PhysicalKey.H, RawInputModifiers.Control);
        Choose(vm, ChangeViewMenu.ShowOriginalViewVerb);
        Assert.Equal(MemorandumRegisterView.Register, vm.Reports!.MemorandumView);
        Assert.Equal(new[] { _m1, _m2, _m5 },
            vm.Reports!.Rows.Where(x => x.DrillVoucherId != Guid.Empty).Select(x => x.DrillVoucherId));
    }

    // ------------------------------------------------------------------------------------------- Ctrl+J

    [AvaloniaFact]
    public void Ctrl_J_offers_cancelled_and_post_dated_and_each_lists_exactly_those_memoranda()
    {
        var vm = OpenRegister();
        Assert.Contains(vm.ButtonBar, b => b.Key == "Ctrl+J" && b.Enabled);
        Key(PhysicalKey.J, RawInputModifiers.Control);
        Assert.Equal(Screen.MemorandumExceptionReportsMenu, vm.CurrentScreen);
        Assert.Equal(new[] { "Cancelled Vouchers", "Post-Dated Vouchers" },
            vm.Columns[vm.ActiveColumnIndex].Items.Where(i => i.IsSelectable).Select(i => i.Label));
        // A second Ctrl+J while the menu is up does not stack a second one.
        var columns = vm.Columns.Count;
        Key(PhysicalKey.J, RawInputModifiers.Control);
        Assert.Equal(columns, vm.Columns.Count);

        Choose(vm, "Cancelled Vouchers");
        var r = vm.Reports!;
        Assert.Equal(Screen.Report, vm.CurrentScreen);
        Assert.Equal(MemorandumRegisterView.Cancelled, r.MemorandumView);
        Assert.Equal(new[] { _mx }, r.Rows.Where(x => x.DrillVoucherId != Guid.Empty).Select(x => x.DrillVoucherId));
        Assert.Equal("777.77", r.Rows.Single(x => x.IsTotal).Amount);
        var cancelledPage = Pdf(r);
        Assert.Contains("(777.77) Tj", cancelledPage, StringComparison.Ordinal);

        // Bare C on the cancelled memo refuses by name rather than converting it.
        for (var i = 0; i < 4 && r.SelectedRow?.DrillVoucherId != _mx; i++) Key(PhysicalKey.ArrowDown);
        Key(PhysicalKey.C);
        Assert.False(vm.IsConvertMemorandumOpen);
        Assert.Contains("cancelled", vm.Notice);

        Key(PhysicalKey.J, RawInputModifiers.Control);
        Choose(vm, "Post-Dated Vouchers");
        r = vm.Reports!;
        Assert.Equal(MemorandumRegisterView.PostDated, r.MemorandumView);
        Assert.Equal(new[] { _m3 }, r.Rows.Where(x => x.DrillVoucherId != Guid.Empty).Select(x => x.DrillVoucherId));
        Assert.Contains("(100.01) Tj", Pdf(r), StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void Ctrl_J_on_a_months_list_level_lists_that_months_cancelled_memo_and_Enter_opens_it_read_only()
    {
        var vm = OpenRegister();
        DrillFirstMonth(vm);
        Key(PhysicalKey.J, RawInputModifiers.Control);
        Choose(vm, "Cancelled Vouchers");
        var r = vm.Reports!;
        Assert.StartsWith("Memorandum Register — Cancelled Vouchers", r.Title);
        for (var i = 0; i < 4 && r.SelectedRow?.DrillVoucherId != _mx; i++) Key(PhysicalKey.ArrowDown);
        Assert.Equal(_mx, r.SelectedRow!.DrillVoucherId);
        Key(PhysicalKey.Enter);
        Assert.Equal(Screen.VoucherDetail, vm.CurrentScreen);   // read-only, not the alteration screen
        Assert.Null(vm.VoucherEntry);

        // The post-dated memo is in the SECOND month, so this month's post-dated list is empty, by name.
        Key(PhysicalKey.Escape);
        Key(PhysicalKey.J, RawInputModifiers.Control);
        Choose(vm, "Post-Dated Vouchers");
        Assert.Contains(vm.Reports!.Rows, x => x.IsHeader && x.Particulars == "No post-dated memorandum vouchers in this period.");
    }
}
