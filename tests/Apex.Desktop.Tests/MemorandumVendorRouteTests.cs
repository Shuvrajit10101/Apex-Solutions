using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia;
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
using Apex.Ledger.Reports;
using Apex.Ledger.Services;
using Xunit;

namespace Apex.Desktop.Tests;

/// <summary>
/// Census 4.17 clause (2), wave 15 track kc — <b>the vendor's memorandum route.</b> Vendor, read by content
/// (<c>help.tallysolutions.com/memorandum-voucher/</c>, last updated October 22, 2026): <i>"The Memorandum Register
/// in TallyPrime provides a month-wise view of all recorded memorandum vouchers."</i> · <i>"Press Alt+G (Go To) &gt;
/// type or select Memorandum Register &gt; press Enter."</i> · <i>"Drill down from a particular month to view the
/// list of Memorandum Vouchers."</i> · <i>"You can drill down to individual vouchers and record the actual
/// transaction by changing the voucher type and entering the required amount."</i>
///
/// <para>Every test drives the REAL headless <see cref="MainWindow"/> through its real key handler. The headline
/// test opens the book through a FRESH <see cref="CompanyStorage"/> and reads the artefacts (Day Book, ledger
/// closings, edit log, the register itself) off ANOTHER fresh store handle afterwards. Plus T2-189 F4 (chooser
/// scroll, a rendered-geometry assertion) and F6 (hint text).</para>
/// </summary>
public sealed class MemorandumVendorRouteTests
{
    private static void Pump(Window window)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    private static void Cleanup(Window? window, string dir)
    {
        window?.Close();
        try
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static string NewDir() =>
        Path.Combine(Path.GetTempPath(), "ApexMemoVendor_" + Guid.NewGuid().ToString("N"));

    private static Company Reload(string dir, string name)
    {
        var fresh = new CompanyStorage(dir);
        return fresh.Load(fresh.ListCompanies().Single(e => e.Name == name));
    }

    /// <summary>
    /// A book on disk with an ODD-PAISA memorandum (Dr Travel Expenses / Cr Petty Cash, 2,500.01, narration "Cash
    /// advanced for travel") dated in the SECOND month of the books, plus a second memorandum of 100.03 in the FIRST
    /// month, so the month layer has two populated months. Returns the second-month memo's id.
    /// </summary>
    private static Guid SeedBookOnDisk(string dir, string name, bool threeLine = false, Action<Company>? tweak = null)
    {
        var storage = new CompanyStorage(dir);
        var vm = new MainWindowViewModel(storage);
        vm.NewCompanyName = name;
        vm.CreateCompany();
        var c = vm.Company!;
        var travel = new Apex.Ledger.Domain.Ledger(Guid.NewGuid(), "Travel Expenses",
            c.FindGroupByName("Indirect Expenses")!.Id, Money.Zero, openingIsDebit: true);
        c.AddLedger(travel);
        var petty = new Apex.Ledger.Domain.Ledger(Guid.NewGuid(), "Petty Cash",
            c.FindGroupByName("Cash-in-Hand")!.Id, Money.Zero, openingIsDebit: true);
        c.AddLedger(petty);
        var memoType = c.FindVoucherTypeByName("Memorandum")!.Id;
        var svc = new LedgerService(c);

        svc.Post(new Voucher(Guid.NewGuid(), memoType, c.BooksBeginFrom, new List<EntryLine>
        {
            new(travel.Id, new Money(100.03m), DrCr.Debit),
            new(petty.Id, new Money(100.03m), DrCr.Credit),
        }, narration: "Stamp float"));

        var lines = new List<EntryLine>();
        if (threeLine)
        {
            var staff = new Apex.Ledger.Domain.Ledger(Guid.NewGuid(), "Staff Welfare",
                c.FindGroupByName("Indirect Expenses")!.Id, Money.Zero, openingIsDebit: true);
            c.AddLedger(staff);
            lines.Add(new EntryLine(travel.Id, new Money(2000.01m), DrCr.Debit));
            lines.Add(new EntryLine(staff.Id, new Money(500.00m), DrCr.Debit));
        }
        else
        {
            lines.Add(new EntryLine(travel.Id, new Money(2500.01m), DrCr.Debit));
        }
        lines.Add(new EntryLine(petty.Id, new Money(2500.01m), DrCr.Credit));
        var memo = svc.Post(new Voucher(Guid.NewGuid(), memoType, c.BooksBeginFrom.AddMonths(1).AddDays(4), lines,
            narration: "Cash advanced for travel"));
        tweak?.Invoke(c);
        storage.Save(c);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        return memo.Id;
    }

    /// <summary>Opens the book through a FRESH view model / store by Enter on its Company Select row.</summary>
    private static (MainWindow Window, MainWindowViewModel Vm) OpenBook(string dir, string name)
    {
        var vm = new MainWindowViewModel(new CompanyStorage(dir));
        var window = new MainWindow { DataContext = vm, Width = 1920, Height = 1080 };
        window.Show();
        vm.ShowCompanySelect();
        Pump(window);
        vm.Menu.Single(m => m.Label == name).Activate();
        Pump(window);
        Assert.NotNull(vm.Company);
        return (window, vm);
    }

    private static void Key(MainWindow window, PhysicalKey key, RawInputModifiers mods = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, mods);
        Pump(window);
    }

    private static void TypeText(MainWindow window, string text)
    {
        foreach (var ch in text)
        {
            window.KeyTextInput(ch.ToString());
            Pump(window);
        }
    }

    /// <summary>The vendor's door: Alt+G, type "Memorandum Register", Enter.</summary>
    private static void GoToMemorandumRegister(MainWindow window, MainWindowViewModel vm)
    {
        Key(window, PhysicalKey.G, RawInputModifiers.Alt);
        Assert.True(vm.IsGoToOpen);
        TypeText(window, "Memorandum Register");
        Assert.Equal("Memorandum Register", vm.GoTo!.Selected!.Label);
        Key(window, PhysicalKey.Enter);
        Assert.False(vm.IsGoToOpen);
        Assert.Equal(ReportKind.MemorandumRegister, vm.Reports!.Kind);
        Assert.Equal("Memorandum Register", vm.Reports!.Title);
    }

    /// <summary>Arrows the live report's highlight onto the first row matching <paramref name="pick"/> with real
    /// Down presses — bounded by the row count, failing with the label rather than spinning.</summary>
    private static void ArrowToRow(MainWindow window, MainWindowViewModel vm, Func<ReportRow, bool> pick, string label)
    {
        // No highlight is set here: the register opens with none, and the first real Down takes the first drillable
        // row (MoveMemorandumRegisterHighlight). Every move below is a real key through the window's tunnel.
        var rows = vm.Reports!.Rows;
        for (var i = 0; i <= rows.Count; i++)
        {
            if (vm.Reports!.SelectedRow is { } r && pick(r)) return;
            Key(window, PhysicalKey.ArrowDown);
        }
        Assert.Fail($"The register highlight never reached '{label}'.");
    }

    /// <summary>The realised amount box of <paramref name="line"/> on the alteration grid.</summary>
    private static TextBox AmountBoxOf(MainWindow window, VoucherLineViewModel line) =>
        window.GetVisualDescendants().OfType<TextBox>()
            .First(t => ReferenceEquals(t.DataContext, line) && t.IsEffectivelyVisible && t.Text == line.AmountText);

    /// <summary>Puts the caret in a line's amount box with its text selected (as Tab into it does) and types.</summary>
    private static void ReKeyAmount(MainWindow window, VoucherLineViewModel line, string text)
    {
        var box = AmountBoxOf(window, line);
        box.Focus();
        box.SelectAll();
        Pump(window);
        TypeText(window, text);
    }

    /// <summary>Alt+G → register → May → the memo, ending on the memo's alteration screen.</summary>
    private static void DrillToMemoAlteration(MainWindow window, MainWindowViewModel vm, Guid memoId)
    {
        GoToMemorandumRegister(window, vm);
        var memoDate = vm.Company!.FindVoucher(memoId)!.Date;
        ArrowToRow(window, vm, r => r.DrillPeriod is { } p && p.From <= memoDate && memoDate <= p.To, "the memo's month");
        Key(window, PhysicalKey.Enter);
        ArrowToRow(window, vm, r => r.DrillVoucherId == memoId, "the memo");
        Key(window, PhysicalKey.Enter);
        Assert.Equal(Screen.VoucherEntry, vm.CurrentScreen);
        Assert.Equal(memoId, vm.VoucherEntry!.AlteringVoucherId);
        Assert.Equal("Memorandum", vm.VoucherEntry!.Type.Name);
    }

    // ============================================================ (1) the headline artefact — the vendor route

    /// <summary>
    /// <b>The plan's artefact.</b> Alt+G → Memorandum Register (month-wise) → Enter on the month → Enter on the memo
    /// (alteration) → F5 changes its voucher type to Payment → the amount re-keyed on both legs to 2,499.99 → Ctrl+A
    /// asks Y/N naming Payment and 2,499.99 → Y. Read back off a FRESH store: the Day Book lists a Payment for
    /// 2,499.99 on the memo's date and no memorandum there, Travel Expenses and Petty Cash close at ±2,499.99, the edit
    /// log carries <see cref="VoucherEditVerb.ConvertMemorandum"/> against the memo's id, and the register's month
    /// for that memo now reads 0 memoranda while the other month's 100.03 memo is untouched.
    /// <para>Mutations: K1 (drop the <c>ChooseMemorandumConvertTarget</c> line in <c>OpenVoucherFromTypeKey</c>) — F5
    /// raises the "would discard this alteration" refusal and no badge appears: red at
    /// <c>IsConvertingMemorandum</c>. K3 (drop the convert branch in <c>AcceptVoucherEntryOrAlteration</c>) — Ctrl+A
    /// alters the memo instead and no prompt rises: red at <c>IsAcceptPromptOpen</c>.</para>
    /// </summary>
    [AvaloniaFact]
    public void A_memo_is_converted_to_a_Payment_by_changing_its_voucher_type_in_alteration_on_a_reloaded_book()
    {
        const string name = "Memo Vendor Route Co";
        var dir = NewDir();
        MainWindow? window = null;
        try
        {
            var memoId = SeedBookOnDisk(dir, name);
            (window, var vm) = OpenBook(dir, name);
            var memoDate = vm.Company!.FindVoucher(memoId)!.Date;

            GoToMemorandumRegister(window, vm);
            // The month layer: one row per month, the memo's month carrying ONE memorandum of 2,500.01.
            Assert.DoesNotContain(vm.Reports!.Rows, r => r.DrillVoucherId != Guid.Empty);
            var month = vm.Reports!.Rows.Single(r => r.DrillPeriod is { } p && p.From <= memoDate && memoDate <= p.To);
            Assert.Equal("1 memorandum", month.Secondary);
            Assert.Equal("2,500.01", month.Amount);

            ArrowToRow(window, vm, r => ReferenceEquals(r, month), "the memo's month");
            Key(window, PhysicalKey.Enter);
            Assert.StartsWith("Memorandum Register — ", vm.Reports!.Title);
            Assert.Single(vm.Reports!.Rows.Where(r => r.DrillVoucherId != Guid.Empty));

            ArrowToRow(window, vm, r => r.DrillVoucherId == memoId, "the memo");
            Key(window, PhysicalKey.Enter);
            Assert.Equal(Screen.VoucherEntry, vm.CurrentScreen);
            var entry = vm.VoucherEntry!;
            Assert.Equal(memoId, entry.AlteringVoucherId);

            // F5 — change the voucher type.
            Key(window, PhysicalKey.F5);
            Assert.Equal(Screen.VoucherEntry, vm.CurrentScreen);            // still the same alteration screen
            Assert.Same(entry, vm.VoucherEntry);
            Assert.True(entry.IsConvertingMemorandum);
            Assert.Equal("Payment", entry.MemorandumConvertTarget!.Name);
            var badge = window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "MemorandumConvertBadge");
            Assert.True(badge.IsEffectivelyVisible);
            Assert.Contains("Payment", vm.ScreenTitle);
            Assert.NotNull(vm.Company!.FindVoucher(memoId));               // nothing posted by the key

            // Re-key the amount on both legs.
            var complete = entry.Lines.Where(l => l.IsComplete).ToList();
            Assert.Equal(2, complete.Count);
            foreach (var line in complete) ReKeyAmount(window, line, "2499.99");

            // Ctrl+A asks; it does not post.
            Key(window, PhysicalKey.A, RawInputModifiers.Control);
            Assert.True(vm.IsAcceptPromptOpen);
            Assert.Contains("to Payment for 2,499.99", vm.AcceptPromptText);
            Assert.NotNull(vm.Company!.FindVoucher(memoId));

            Key(window, PhysicalKey.Y);
            Assert.Null(vm.Company!.FindVoucher(memoId));
            Assert.Equal(Screen.Report, vm.CurrentScreen);                  // the alteration column was popped
            Assert.Contains("converted to Payment", vm.Notice);
            Assert.DoesNotContain(vm.Reports!.Rows, r => r.DrillVoucherId == memoId);
            // The month-level pane to the left is rebuilt too: the memo's month now counts none (mutation K17, the
            // surviving-pane rebuild loop in ConvertPendingMemorandum deleted, leaves it at "1 memorandum").
            var monthPane = vm.Columns.Select(c => c.Page).OfType<ReportsViewModel>()
                .Single(p => p.Kind == ReportKind.MemorandumRegister && p.Title == "Memorandum Register");
            Assert.Equal("0 memoranda",
                monthPane.Rows.Single(r => r.DrillPeriod is { } p && p.From <= memoDate && memoDate <= p.To).Secondary);
            window.Close();
            window = null;
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

            // ---- read back through a FRESH store handle
            var book = Reload(dir, name);
            Assert.Null(book.FindVoucher(memoId));
            var day = DayBook.Build(book, memoDate, memoDate);
            var row = Assert.Single(day);
            Assert.Equal("Payment", row.VoucherTypeName);
            Assert.Equal(2499.99m, row.Amount.Amount);

            var travel = book.FindLedgerByName("Travel Expenses")!;
            var petty = book.FindLedgerByName("Petty Cash")!;
            var asAt = book.BooksBeginFrom.AddYears(1).AddDays(-1);
            Assert.Equal(2499.99m, LedgerBalances.SignedClosing(book, travel, asAt));
            Assert.Equal(-2499.99m, LedgerBalances.SignedClosing(book, petty, asAt));

            var log = Assert.Single(book.VoucherEditLog.Where(e => e.Verb == VoucherEditVerb.ConvertMemorandum));
            Assert.Equal(memoId, log.VoucherId);
            Assert.Empty(book.VoucherEditLog.Where(e => e.Verb == VoucherEditVerb.Alter));

            // The register, rebuilt on the reloaded book: the other month's memo is untouched, this month is empty.
            var top = new ReportsViewModel(book, ReportKind.MemorandumRegister);
            var first = top.Rows.Single(r => r.DrillPeriod is { } p && p.From <= book.BooksBeginFrom && book.BooksBeginFrom <= p.To);
            Assert.Equal("1 memorandum", first.Secondary);
            Assert.Equal("100.03", first.Amount);
            var emptied = top.Rows.Single(r => r.DrillPeriod is { } p && p.From <= memoDate && memoDate <= p.To);
            Assert.Equal("0 memoranda", emptied.Secondary);
        }
        finally { Cleanup(window, dir); }
    }

    // ============================================================ (2) a memo converts at its own figures

    /// <summary>
    /// A THREE-line memo (no amount change possible) changed to Journal with F7 and accepted untouched converts at
    /// its own figures — each leg as posted.
    /// <para>Mutation K7 (TryReadMemorandumConversion returns the first line's amount instead of null when nothing
    /// changed) — the engine refuses a re-entered amount on a three-line memo and the memo survives: red.</para>
    /// </summary>
    [AvaloniaFact]
    public void A_three_line_memo_changed_to_Journal_converts_at_its_own_figures()
    {
        const string name = "Memo Vendor Three Co";
        var dir = NewDir();
        MainWindow? window = null;
        try
        {
            var memoId = SeedBookOnDisk(dir, name, threeLine: true);
            (window, var vm) = OpenBook(dir, name);
            DrillToMemoAlteration(window, vm, memoId);

            Key(window, PhysicalKey.F7);
            Assert.Equal("Journal", vm.VoucherEntry!.MemorandumConvertTarget!.Name);
            Key(window, PhysicalKey.A, RawInputModifiers.Control);
            Assert.Contains("to Journal for 2,500.01", vm.AcceptPromptText);
            Key(window, PhysicalKey.Y);
            window.Close();
            window = null;
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

            var book = Reload(dir, name);
            Assert.Null(book.FindVoucher(memoId));
            var journal = book.Vouchers.Single(v => book.FindVoucherType(v.TypeId)!.Name == "Journal");
            Assert.Equal(3, journal.Lines.Count);
            Assert.Equal(2000.01m, journal.Lines.Single(l => book.FindLedger(l.LedgerId)!.Name == "Travel Expenses").Amount.Amount);
            Assert.Equal(500.00m, journal.Lines.Single(l => book.FindLedger(l.LedgerId)!.Name == "Staff Welfare").Amount.Amount);
            Assert.Equal(2500.01m, journal.TotalDebit.Amount);
        }
        finally { Cleanup(window, dir); }
    }

    // ============================================================ (3) an edited narration is carried, never dropped

    /// <summary>
    /// The narration edited on the alteration screen, then F5, Ctrl+A and Y: the converted Payment carries the EDITED
    /// narration on the reloaded book. It must never be silently dropped.
    /// <para>Wave 18 nb (T2-215, IV-548) superseded the wave-15 answer (a refusal by name, mutation K5): the vendor
    /// says <i>"Select the required voucher type and make the necessary changes"</i>
    /// (<c>help.tallysolutions.com/create-memorandum-voucher/</c>, last updated November 23, 2026), so the edit is
    /// taken. Mutation N1 (the conversion posts the memo's own narration) reddens it.</para>
    /// </summary>
    [AvaloniaFact]
    public void An_edited_narration_is_carried_onto_the_converted_voucher_rather_than_dropped()
    {
        const string name = "Memo Vendor Narration Co";
        var dir = NewDir();
        MainWindow? window = null;
        try
        {
            var memoId = SeedBookOnDisk(dir, name);
            (window, var vm) = OpenBook(dir, name);
            DrillToMemoAlteration(window, vm, memoId);

            var narration = window.GetVisualDescendants().OfType<TextBox>()
                .First(t => ReferenceEquals(t.DataContext, vm.VoucherEntry) && t.IsEffectivelyVisible
                            && t.Text == "Cash advanced for travel");
            narration.Focus();
            narration.SelectAll();
            Pump(window);
            TypeText(window, "Edited");

            Key(window, PhysicalKey.F5);
            Key(window, PhysicalKey.A, RawInputModifiers.Control);
            Assert.True(vm.IsAcceptPromptOpen, vm.Notice);
            Key(window, PhysicalKey.Y);
            window.Close();
            window = null;
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

            var book = Reload(dir, name);
            Assert.Null(book.FindVoucher(memoId));
            var payment = book.Vouchers.Single(v => book.FindVoucherType(v.TypeId)!.Name == "Payment");
            Assert.Equal("Edited", payment.Narration);
            Assert.Single(book.VoucherEditLog.Where(e => e.Verb == VoucherEditVerb.ConvertMemorandum));
        }
        finally { Cleanup(window, dir); }
    }

    // ============================================================ (4) N, then Esc, converts nothing

    /// <summary>
    /// F5, Ctrl+A, N, then Esc out of the alteration: nothing converted, the memo still a memo on a reloaded book,
    /// and a later unrelated Accept "Y" converts nothing (the armed slot died with the prompt).
    /// </summary>
    [AvaloniaFact]
    public void N_then_Escape_after_changing_the_type_converts_nothing()
    {
        const string name = "Memo Vendor No Co";
        var dir = NewDir();
        MainWindow? window = null;
        try
        {
            var memoId = SeedBookOnDisk(dir, name);
            (window, var vm) = OpenBook(dir, name);
            DrillToMemoAlteration(window, vm, memoId);

            Key(window, PhysicalKey.F5);
            Key(window, PhysicalKey.A, RawInputModifiers.Control);
            Assert.True(vm.IsAcceptPromptOpen);
            Key(window, PhysicalKey.N);
            Assert.False(vm.IsAcceptPromptOpen);
            for (var i = 0; i < 4 && vm.CurrentScreen == Screen.VoucherEntry; i++) Key(window, PhysicalKey.Escape);
            Assert.NotEqual(Screen.VoucherEntry, vm.CurrentScreen);

            vm.ShowLedgerMaster();
            Pump(window);
            vm.RequestMasterAccept();
            vm.ConfirmMasterAccept();
            window.Close();
            window = null;
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

            var book = Reload(dir, name);
            Assert.Equal("Memorandum", book.FindVoucherType(book.FindVoucher(memoId)!.TypeId)!.Name);
            Assert.Empty(book.VoucherEditLog.Where(e => e.Verb == VoucherEditVerb.ConvertMemorandum));
        }
        finally { Cleanup(window, dir); }
    }

    // ============================================================ (5) an inactive kind is refused at the key

    /// <summary>
    /// With Payment switched off, F5 on the memo's alteration screen sets no target and says why; it does not open a
    /// fresh voucher over the alteration either.
    /// </summary>
    [AvaloniaFact]
    public void A_type_key_whose_kind_has_no_active_series_is_refused_by_name()
    {
        const string name = "Memo Vendor Inactive Co";
        var dir = NewDir();
        MainWindow? window = null;
        try
        {
            var memoId = SeedBookOnDisk(dir, name, tweak: c => c.FindVoucherTypeByName("Payment")!.IsActive = false);
            (window, var vm) = OpenBook(dir, name);
            DrillToMemoAlteration(window, vm, memoId);
            var entry = vm.VoucherEntry!;

            Key(window, PhysicalKey.F5);
            Assert.Same(entry, vm.VoucherEntry);
            Assert.False(entry.IsConvertingMemorandum);
            Assert.False(string.IsNullOrEmpty(vm.Notice));
        }
        finally { Cleanup(window, dir); }
    }

    // ============================================================ (6) bare C on a month row says where the memo is

    /// <summary>Bare C on a MONTH row of the register opens nothing and says to drill the month first.</summary>
    [AvaloniaFact]
    public void Bare_C_on_a_month_row_names_the_drill_instead_of_doing_nothing()
    {
        const string name = "Memo Vendor C Month Co";
        var dir = NewDir();
        MainWindow? window = null;
        try
        {
            var memoId = SeedBookOnDisk(dir, name);
            (window, var vm) = OpenBook(dir, name);
            GoToMemorandumRegister(window, vm);
            var memoDate = vm.Company!.FindVoucher(memoId)!.Date;
            ArrowToRow(window, vm, r => r.DrillPeriod is { } p && p.From <= memoDate && memoDate <= p.To, "the month");

            Key(window, PhysicalKey.C);
            Assert.False(vm.IsConvertMemorandumOpen);
            Assert.Contains("Press Enter on the month", vm.Notice);
        }
        finally { Cleanup(window, dir); }
    }

    // ============================================================ (7) T2-189 F4 + F6 — the chooser

    /// <summary>
    /// T2-189 F4: with 20 targets, Down ×30 must leave the highlighted type row INSIDE the 260px viewport — read off
    /// the realised controls' geometry, not off an index. F6: the realised hint no longer claims Enter converts.
    /// <para>Mutation K6 (drop <c>ScrollConvertMemoSelectionIntoView()</c> from the Down arm) — the row sits below the
    /// viewport (the wave-14 verifier measured y=383 in 260): red at the bottom-edge assertion. Mutation K8 (restore
    /// "Enter to convert") — red at the hint assertion.</para>
    /// </summary>
    [AvaloniaFact]
    public void The_chooser_keeps_the_highlight_in_view_and_its_hint_says_Enter_asks()
    {
        const string name = "Memo Vendor Scroll Co";
        var dir = NewDir();
        MainWindow? window = null;
        try
        {
            var memoId = SeedBookOnDisk(dir, name, tweak: c =>
            {
                for (var i = 1; i <= 12; i++)
                    c.AddVoucherType(new VoucherType(Guid.NewGuid(), $"DN Series {i:00}", VoucherBaseType.DebitNote));
            });
            (window, var vm) = OpenBook(dir, name);
            Fixtures.MemorandumRegisterNav.OpenOnMonthList(vm, window, vm.Company!.FindVoucher(memoId)!.Date);
            vm.Reports!.SelectedRow = vm.Reports!.Rows.Single(r => r.DrillVoucherId == memoId);
            Pump(window);

            Key(window, PhysicalKey.C);
            Assert.True(vm.IsConvertMemorandumOpen);
            Assert.True(vm.ConvertMemo!.Targets.Count >= 20, $"only {vm.ConvertMemo.Targets.Count} targets");

            var hint = window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "ConvertMemoHint");
            Assert.DoesNotContain("Enter to convert", hint.Text);
            Assert.Contains("Enter to confirm (Y/N)", hint.Text);

            var scroller = window.GetVisualDescendants().OfType<ScrollViewer>()
                .Single(s => s.Name == "ConvertMemoTargetsScroller");
            var list = window.GetVisualDescendants().OfType<ItemsControl>().Single(c => c.Name == "ConvertMemoTargets");

            void AssertHighlightVisible(string when)
            {
                var row = (Control)list.ContainerFromIndex(vm.ConvertMemo!.SelectedIndex)!;
                var top = row.TranslatePoint(new Point(0, 0), scroller)!.Value.Y;
                var bottom = top + row.Bounds.Height;
                Assert.True(top >= -0.5, $"{when}: the highlighted row starts above the viewport (y={top}).");
                Assert.True(bottom <= scroller.Viewport.Height + 0.5,
                    $"{when}: the highlighted row ends at y={bottom}, below the {scroller.Viewport.Height}px viewport.");
            }

            for (var i = 0; i < 30; i++) Key(window, PhysicalKey.ArrowDown);
            Assert.Equal(vm.ConvertMemo!.Targets.Count - 1, vm.ConvertMemo.SelectedIndex);
            Assert.True(scroller.Extent.Height > scroller.Viewport.Height, "the list must overflow for this to mean anything");
            AssertHighlightVisible("after Down x30");

            for (var i = 0; i < 30; i++) Key(window, PhysicalKey.ArrowUp);
            Assert.Equal(0, vm.ConvertMemo!.SelectedIndex);
            AssertHighlightVisible("after Up x30");
        }
        finally { Cleanup(window, dir); }
    }

    // ============================================================ (8) the arrows move the register's highlight

    /// <summary>
    /// The register's row highlight is moved by the REAL Up/Down keys on BOTH levels: from no highlight Down takes
    /// the first month; Down steps month to month and stops on the last (never onto the total); Up comes back; on the
    /// voucher-wise level Down takes the memo.
    /// <para>Mutation K9 (delete the <c>IsMemorandumRegisterReport</c> arm in <c>StepActive</c>) — Down falls to the
    /// cascade branch, which ignores a report column: <c>SelectedRow</c> stays null, red at the first assertion.</para>
    /// </summary>
    [AvaloniaFact]
    public void Up_and_Down_move_the_register_highlight_on_both_levels()
    {
        const string name = "Memo Vendor Arrows Co";
        var dir = NewDir();
        MainWindow? window = null;
        try
        {
            var memoId = SeedBookOnDisk(dir, name);
            (window, var vm) = OpenBook(dir, name);
            GoToMemorandumRegister(window, vm);
            var months = vm.Reports!.Rows.Where(r => r.DrillPeriod is not null).ToList();
            Assert.True(months.Count >= 2);
            Assert.Null(vm.Reports!.SelectedRow);

            Key(window, PhysicalKey.ArrowDown);
            Assert.Same(months[0], vm.Reports!.SelectedRow);
            Key(window, PhysicalKey.ArrowDown);
            Assert.Same(months[1], vm.Reports!.SelectedRow);
            for (var i = 0; i < months.Count + 3; i++) Key(window, PhysicalKey.ArrowDown);
            Assert.Same(months[^1], vm.Reports!.SelectedRow);            // clamps; the total is never highlighted
            for (var i = 0; i < months.Count + 3; i++) Key(window, PhysicalKey.ArrowUp);
            Assert.Same(months[0], vm.Reports!.SelectedRow);

            Key(window, PhysicalKey.ArrowDown);                             // the memo's month (the second)
            Key(window, PhysicalKey.Enter);
            Assert.StartsWith("Memorandum Register — ", vm.Reports!.Title);
            Assert.Null(vm.Reports!.SelectedRow);
            Key(window, PhysicalKey.ArrowDown);
            Assert.Equal(memoId, vm.Reports!.SelectedRow!.DrillVoucherId);
            Key(window, PhysicalKey.ArrowDown);
            Assert.Equal(memoId, vm.Reports!.SelectedRow!.DrillVoucherId);  // not onto the Total row
        }
        finally { Cleanup(window, dir); }
    }

    // ============================================================ (9) Alt+F6 changes the type to Credit Note

    /// <summary>
    /// The note keys on the memo's alteration screen: Alt+F6 changes the memo's type to Credit Note (it does NOT
    /// open a fresh Credit Note over the alteration), and Ctrl+A then names Credit Note in the question.
    /// <para>Mutation K10 (delete the <c>Key.F6 when vm.IsAlteringMemorandum</c> arm in <c>MainWindow.axaml.cs</c>)
    /// — Alt+F6 reaches <c>OpenVoucher(CreditNote)</c>, which refuses over unsaved work or replaces the screen: the
    /// target stays null, red at <c>MemorandumConvertTarget</c>.</para>
    /// </summary>
    [AvaloniaFact]
    public void Alt_F6_on_the_memo_alteration_changes_its_type_to_Credit_Note()
    {
        const string name = "Memo Vendor Alt F6 Co";
        var dir = NewDir();
        MainWindow? window = null;
        try
        {
            var memoId = SeedBookOnDisk(dir, name);
            (window, var vm) = OpenBook(dir, name);
            DrillToMemoAlteration(window, vm, memoId);
            var entry = vm.VoucherEntry!;

            Key(window, PhysicalKey.F6, RawInputModifiers.Alt);
            Assert.Same(entry, vm.VoucherEntry);
            Assert.Equal(memoId, vm.VoucherEntry!.AlteringVoucherId);
            Assert.Equal(VoucherBaseType.CreditNote, entry.MemorandumConvertTarget?.BaseType);

            Key(window, PhysicalKey.A, RawInputModifiers.Control);
            Assert.True(vm.IsAcceptPromptOpen);
            Assert.Contains($"to {entry.MemorandumConvertTarget!.Name} for 2,500.01", vm.AcceptPromptText);
            Key(window, PhysicalKey.N);
            Assert.NotNull(vm.Company!.FindVoucher(memoId));
        }
        finally { Cleanup(window, dir); }
    }

    // ============================================================ (10) the screen-level target guards, pinned

    /// <summary>
    /// <see cref="VoucherEntryViewModel.SetMemorandumConvertTarget"/> is public and its keyboard callers only ever
    /// hand it an ACTIVE, non-specialised accounting type (<c>VoucherTypeResolver.ResolveForEntry</c> filters both),
    /// so its three refusals cannot be reached by keys today. They are pinned here, by the API, so that they are not
    /// the dead guards T2-189 F3 was: an inactive type, a non-accounting kind, and a POS till each refuse by name and
    /// set nothing; a screen that is not altering a memorandum refuses too.
    /// <para>Mutations: K11 (drop the <c>IsActive</c> check) red at the inactive case; K12 (drop the convertible-kind
    /// / specialised check) red at the Stock Journal and POS cases; K13 (drop the "only a memorandum being altered"
    /// check) red at the fresh-entry case.</para>
    /// </summary>
    [AvaloniaFact]
    public void The_screen_refuses_an_inactive_a_non_accounting_and_a_POS_target_by_name()
    {
        const string name = "Memo Vendor Guards Co";
        var dir = NewDir();
        MainWindow? window = null;
        try
        {
            var memoId = SeedBookOnDisk(dir, name);
            (window, var vm) = OpenBook(dir, name);
            DrillToMemoAlteration(window, vm, memoId);
            var entry = vm.VoucherEntry!;

            var inactive = new VoucherType(Guid.NewGuid(), "Old Payments", VoucherBaseType.Payment) { IsActive = false };
            Assert.Contains("inactive", entry.SetMemorandumConvertTarget(inactive));
            Assert.Null(entry.MemorandumConvertTarget);

            var stock = new VoucherType(Guid.NewGuid(), "Stock Moves", VoucherBaseType.StockJournal);
            Assert.Contains("cannot be converted into 'Stock Moves'", entry.SetMemorandumConvertTarget(stock));
            Assert.Null(entry.MemorandumConvertTarget);

            var till = new VoucherType(Guid.NewGuid(), "Counter Till", VoucherBaseType.Sales) { UseForPos = true };
            Assert.True(till.IsPosSales);
            Assert.Contains("cannot be converted into 'Counter Till'", entry.SetMemorandumConvertTarget(till));
            Assert.Null(entry.MemorandumConvertTarget);
            Assert.False(entry.IsConvertingMemorandum);

            // A fresh Journal entry (not an alteration of a memo) refuses any target.
            vm.OpenVoucher(VoucherBaseType.Journal);
            Pump(window);
            Assert.Equal(Screen.VoucherEntry, vm.CurrentScreen);
            Assert.False(vm.VoucherEntry!.IsAltering);
            var payment = vm.Company!.FindVoucherTypeByName("Payment")!;
            Assert.Contains("Only a memorandum being altered", vm.VoucherEntry!.SetMemorandumConvertTarget(payment));
            Assert.Null(vm.VoucherEntry!.MemorandumConvertTarget);
        }
        finally { Cleanup(window, dir); }
    }

    // ============================================================ (11) the month layer's empty state

    /// <summary>
    /// A window with NO memorandum says so in ONE structural row (IsHeader, no drill key) instead of twelve
    /// "0 memoranda" month rows; once a single memorandum exists, every month of the window is listed again, the
    /// empty ones included (IV-448).
    /// <para>Mutation K18 (delete the <c>report.Rows.Count == 0</c> early return at the top of
    /// <c>BuildMemorandumRegister</c>'s month level) — the empty book renders twelve month data rows: red here and
    /// in <c>ReportEmptyStateShapeTests.An_empty_company_produces_no_data_row_in_any_guarded_report(MemorandumRegister)</c>.</para>
    /// </summary>
    [Fact]
    public void An_empty_window_shows_one_header_row_and_a_single_memo_brings_every_month_back()
    {
        var start = new DateOnly(2025, 4, 1);
        var c = CompanyFactory.CreateSeeded("Memo Empty State Co", start, start);

        var empty = new ReportsViewModel(c, ReportKind.MemorandumRegister);
        var only = Assert.Single(empty.Rows);
        Assert.True(only.IsHeader);
        Assert.Equal("No memorandum vouchers in this period.", only.Particulars);
        Assert.Null(only.DrillPeriod);
        Assert.Equal(Guid.Empty, only.DrillVoucherId);

        var expense = new Apex.Ledger.Domain.Ledger(Guid.NewGuid(), "Travel Expenses",
            c.FindGroupByName("Indirect Expenses")!.Id, Money.Zero, openingIsDebit: true);
        c.AddLedger(expense);
        var cash = new Apex.Ledger.Domain.Ledger(Guid.NewGuid(), "Petty Cash",
            c.FindGroupByName("Cash-in-Hand")!.Id, Money.Zero, openingIsDebit: true);
        c.AddLedger(cash);
        new LedgerService(c).Post(new Voucher(Guid.NewGuid(), c.FindVoucherTypeByName("Memorandum")!.Id,
            new DateOnly(2025, 5, 7), new[]
            {
                new EntryLine(expense.Id, new Money(10.01m), DrCr.Debit),
                new EntryLine(cash.Id, new Money(10.01m), DrCr.Credit),
            }));

        var one = new ReportsViewModel(c, ReportKind.MemorandumRegister);
        var months = one.Rows.Where(r => r.DrillPeriod is not null).ToList();
        // The default window runs from the books' start to the as-of date (the last voucher, 7 May), so the month
        // layer is April and May: April holds nothing and is STILL listed, May holds the one memo.
        Assert.Equal(2, months.Count);
        Assert.Equal(new DateOnly(2025, 4, 1), months[0].DrillPeriod!.Value.From);
        Assert.Equal(new DateOnly(2025, 5, 1), months[1].DrillPeriod!.Value.From);
        Assert.Equal("0 memoranda", months[0].Secondary);                   // April, empty, still listed
        Assert.Equal("1 memorandum", months[1].Secondary);
        Assert.Equal("10.01", months[1].Amount);
        Assert.DoesNotContain(one.Rows, r => r.Particulars == "No memorandum vouchers in this period.");
    }
}
