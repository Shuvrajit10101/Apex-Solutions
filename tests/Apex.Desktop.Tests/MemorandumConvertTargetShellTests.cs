using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
/// Census 4.17 clause (1), wave 14 — <b>the operator chooses what a memorandum becomes, and for how much.</b>
/// Before this the shell's convert verb hard-coded the Journal base type, while the vendor's TallyPrime page
/// (<c>help.tallysolutions.com/memorandum-voucher/</c>, last updated 2026-10-22, read by content) converts a memo
/// by <i>"changing the voucher type and entering the required amount"</i>.
///
/// <para>Every test drives the REAL headless <see cref="MainWindow"/> through its real key handler, and the
/// headline test opens the book through a FRESH <see cref="CompanyStorage"/> before converting and reads the
/// artefacts (Day Book, closing balances, edit log) off ANOTHER fresh store handle afterwards.</para>
/// </summary>
public sealed class MemorandumConvertTargetShellTests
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

    private static Company Reload(string dir, string name)
    {
        var fresh = new CompanyStorage(dir);
        return fresh.Load(fresh.ListCompanies().Single(e => e.Name == name));
    }

    /// <summary>
    /// Creates a company on disk carrying ONE memorandum (Dr Travel Expenses / Cr Petty Cash, 2,500.00) — the
    /// vendor's "cash advanced, regularise for the actual amount spent" shape — and returns its id. Optionally
    /// adds a user-defined second Payment series and/or a three-line memo instead.
    /// </summary>
    private static Guid SeedBookOnDisk(string dir, string name, bool threeLine = false,
        Action<Company>? tweak = null)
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
        var lines = new List<EntryLine>();
        if (threeLine)
        {
            var staff = new Apex.Ledger.Domain.Ledger(Guid.NewGuid(), "Staff Welfare",
                c.FindGroupByName("Indirect Expenses")!.Id, Money.Zero, openingIsDebit: true);
            c.AddLedger(staff);
            lines.Add(new EntryLine(travel.Id, Money.FromRupees(2000m), DrCr.Debit));
            lines.Add(new EntryLine(staff.Id, Money.FromRupees(500m), DrCr.Debit));
        }
        else
        {
            lines.Add(new EntryLine(travel.Id, Money.FromRupees(2500m), DrCr.Debit));
        }
        lines.Add(new EntryLine(petty.Id, Money.FromRupees(2500m), DrCr.Credit));
        var memo = new LedgerService(c).Post(new Voucher(Guid.NewGuid(),
            c.FindVoucherTypeByName("Memorandum")!.Id, c.BooksBeginFrom, lines,
            narration: "Cash advanced for travel"));
        tweak?.Invoke(c);
        storage.Save(c);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        return memo.Id;
    }

    /// <summary>Opens the book through a FRESH view model / store by pressing Enter on its Company Select row,
    /// then opens the Memorandum Register with the highlight on the memo.</summary>
    private static (MainWindow Window, MainWindowViewModel Vm) OpenOnRegister(string dir, string name, Guid memoId)
    {
        var vm = new MainWindowViewModel(new CompanyStorage(dir));
        var window = new MainWindow { DataContext = vm, Width = 1920, Height = 1080 };
        window.Show();
        vm.ShowCompanySelect();
        Pump(window);
        var row = vm.Menu.Single(m => m.Label == name);
        row.Activate();
        Pump(window);
        Assert.NotNull(vm.Company);

        Fixtures.MemorandumRegisterNav.OpenOnMonthList(vm, window, vm.Company!.BooksBeginFrom);
        vm.Reports!.SelectedRow = vm.Reports!.Rows.Single(r => r.DrillVoucherId == memoId);
        Pump(window);
        return (window, vm);
    }

    /// <summary>Arrows the chooser's highlight onto <paramref name="typeName"/> with real Down presses — a bounded
    /// walk that fails naming the label rather than spinning.</summary>
    private static void ArrowTo(MainWindow window, MainWindowViewModel vm, string typeName)
    {
        var chooser = vm.ConvertMemo!;
        // Back to the top first, bounded by the list length.
        for (var i = 0; i < chooser.Targets.Count && chooser.SelectedIndex > 0; i++)
        {
            window.KeyPressQwerty(PhysicalKey.ArrowUp, RawInputModifiers.None);
            Pump(window);
        }
        for (var i = 0; i <= chooser.Targets.Count; i++)
        {
            if (chooser.Selected?.Name == typeName) return;
            window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
            Pump(window);
        }
        Assert.Fail($"The convert chooser never highlighted '{typeName}'.");
    }

    private static void TypeText(MainWindow window, string text)
    {
        foreach (var ch in text)
        {
            window.KeyTextInput(ch.ToString());
            Pump(window);
        }
    }

    private static TextBox AmountBox(MainWindow window) =>
        window.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "ConvertMemoAmountBox");

    // ================================================================ (1) the headline artefact

    /// <summary>
    /// The plan's artefact: a memo converted to a <b>Payment</b>, by keys, on a reloaded book, at a re-entered
    /// odd-paisa amount — then read back off a fresh store: the Day Book lists a Payment for 2,499.99 and no
    /// memorandum, the two ledgers close at 2,499.99 on their own sides, and the edit log carries
    /// <see cref="VoucherEditVerb.ConvertMemorandum"/> against the memo's id.
    /// <para>Mutation: reverting <c>ConvertPendingMemorandum</c> to the Journal-resolving
    /// <c>ConvertMemorandum(memorandumVoucherId)</c> reddens this (the Day Book row reads "Journal").</para>
    /// </summary>
    [AvaloniaFact]
    public void A_memo_becomes_a_Payment_for_a_re_entered_amount_by_keys_on_a_reloaded_book()
    {
        const string name = "Memo To Payment Co";
        var dir = Path.Combine(Path.GetTempPath(), "ApexMemoTarget_" + Guid.NewGuid().ToString("N"));
        MainWindow? window = null;
        try
        {
            var memoId = SeedBookOnDisk(dir, name);
            (window, var vm) = OpenOnRegister(dir, name, memoId);

            window.KeyPressQwerty(PhysicalKey.C, RawInputModifiers.None);
            Pump(window);
            Assert.True(vm.IsConvertMemorandumOpen);

            // The overlay is realised and offers Payment and Journal by the company's own names.
            var names = vm.ConvertMemo!.Targets.Select(t => t.Name).ToList();
            Assert.Contains("Payment", names);
            Assert.Contains("Journal", names);
            Assert.DoesNotContain("Memorandum", names);
            Assert.Equal("Journal", vm.ConvertMemo.Selected!.Name);   // the old behaviour stays the default

            ArrowTo(window, vm, "Payment");

            // The amount box holds the caret with its text selected, so typing REPLACES the memo's 2500.00.
            var box = AmountBox(window);
            Assert.Equal("2500.00", box.Text);
            Assert.True(box.IsFocused);
            TypeText(window, "2499.99");
            Assert.Equal("2499.99", box.Text);

            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Pump(window);
            Assert.False(vm.IsConvertMemorandumOpen);
            Assert.True(vm.IsAcceptPromptOpen);
            Assert.Contains("to Payment for 2,499.99", vm.AcceptPromptText);
            Assert.NotNull(vm.Company!.FindVoucher(memoId));          // only asked

            window.KeyPressQwerty(PhysicalKey.Y, RawInputModifiers.None);
            Pump(window);
            window.Close();
            window = null;
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

            // ---- read back through a FRESH store handle
            var book = Reload(dir, name);
            Assert.Null(book.FindVoucher(memoId));
            var day = DayBook.Build(book, book.BooksBeginFrom, book.BooksBeginFrom);
            var row = Assert.Single(day);
            Assert.Equal("Payment", row.VoucherTypeName);
            Assert.Equal(2499.99m, row.Amount.Amount);

            var travel = book.FindLedgerByName("Travel Expenses")!;
            var petty = book.FindLedgerByName("Petty Cash")!;
            Assert.Equal(2499.99m, LedgerBalances.SignedClosing(book, travel, book.BooksBeginFrom));
            Assert.Equal(-2499.99m, LedgerBalances.SignedClosing(book, petty, book.BooksBeginFrom));

            var log = Assert.Single(book.VoucherEditLog.Where(e => e.Verb == VoucherEditVerb.ConvertMemorandum));
            Assert.Equal(memoId, log.VoucherId);
        }
        finally { Cleanup(window, dir); }
    }

    // ================================================================ (2) inactive types are never offered

    /// <summary>
    /// A switched-off series is not offered, and a user-defined second Payment series is — and is converted
    /// INTO by identity, not resolved to the predefined one.
    /// <para>Mutation: dropping <c>t.IsActive &amp;&amp;</c> from <c>ConvertMemorandumViewModel.TargetTypes</c> reddens
    /// the DoesNotContain("Receipt") assertion.</para>
    /// </summary>
    [AvaloniaFact]
    public void An_inactive_type_is_not_offered_and_a_second_series_is_chosen_by_identity()
    {
        const string name = "Memo Series Co";
        var dir = Path.Combine(Path.GetTempPath(), "ApexMemoTarget_" + Guid.NewGuid().ToString("N"));
        MainWindow? window = null;
        Guid branchId = Guid.Empty;
        try
        {
            var memoId = SeedBookOnDisk(dir, name, tweak: c =>
            {
                c.FindVoucherTypeByName("Receipt")!.IsActive = false;
                var branch = new VoucherType(Guid.NewGuid(), "Branch Payment", VoucherBaseType.Payment);
                c.AddVoucherType(branch);
                branchId = branch.Id;
            });
            (window, var vm) = OpenOnRegister(dir, name, memoId);

            window.KeyPressQwerty(PhysicalKey.C, RawInputModifiers.None);
            Pump(window);
            var names = vm.ConvertMemo!.Targets.Select(t => t.Name).ToList();
            Assert.DoesNotContain("Receipt", names);
            Assert.Contains("Branch Payment", names);

            ArrowTo(window, vm, "Branch Payment");
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Pump(window);
            Assert.Contains("to Branch Payment for 2,500.00", vm.AcceptPromptText);
            window.KeyPressQwerty(PhysicalKey.Y, RawInputModifiers.None);
            Pump(window);
            window.Close();
            window = null;
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

            var book = Reload(dir, name);
            var converted = Assert.Single(book.Vouchers);
            Assert.Equal(branchId, converted.TypeId);
            Assert.Equal(2500m, converted.TotalDebit.Amount);
        }
        finally { Cleanup(window, dir); }
    }

    // ================================================================ (3) Esc arms nothing

    /// <summary>
    /// Esc closes the chooser and arms NOTHING: a later unrelated Accept "Y" must not convert the memo.
    /// <para>Mutation: arming <c>_pendingConvertMemorandumId</c> at chooser-open (in
    /// <c>RequestConvertHighlightedMemorandum</c>) reddens this.</para>
    /// </summary>
    [AvaloniaFact]
    public void Escape_closes_the_chooser_and_a_later_unrelated_Y_converts_nothing()
    {
        const string name = "Memo Escape Co";
        var dir = Path.Combine(Path.GetTempPath(), "ApexMemoTarget_" + Guid.NewGuid().ToString("N"));
        MainWindow? window = null;
        try
        {
            var memoId = SeedBookOnDisk(dir, name);
            (window, var vm) = OpenOnRegister(dir, name, memoId);

            window.KeyPressQwerty(PhysicalKey.C, RawInputModifiers.None);
            Pump(window);
            Assert.True(vm.IsConvertMemorandumOpen);
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Pump(window);
            Assert.False(vm.IsConvertMemorandumOpen);
            Assert.False(vm.IsAcceptPromptOpen);
            Assert.Equal(ReportKind.MemorandumRegister, vm.Reports!.Kind);   // Esc did not also leave the report

            vm.ShowLedgerMaster();
            Pump(window);
            vm.RequestMasterAccept();
            vm.ConfirmMasterAccept();

            Assert.NotNull(vm.Company!.FindVoucher(memoId));
            Assert.Empty(vm.Company!.VoucherEditLog.Where(e => e.Verb == VoucherEditVerb.ConvertMemorandum));
        }
        finally { Cleanup(window, dir); }
    }

    // ================================================================ (4) a bad amount is refused in the overlay

    /// <summary>
    /// A sub-paisa amount is refused INSIDE the chooser — no confirmation, the memo intact, the reason painted.
    /// <para>Mutation: making <c>TryReadAmount</c> skip the <c>IsPaisaExact</c> check reddens this (the prompt rises).</para>
    /// </summary>
    [AvaloniaFact]
    public void A_sub_paisa_amount_is_refused_in_the_chooser_with_the_reason_shown()
    {
        const string name = "Memo Bad Amount Co";
        var dir = Path.Combine(Path.GetTempPath(), "ApexMemoTarget_" + Guid.NewGuid().ToString("N"));
        MainWindow? window = null;
        try
        {
            var memoId = SeedBookOnDisk(dir, name);
            (window, var vm) = OpenOnRegister(dir, name, memoId);

            window.KeyPressQwerty(PhysicalKey.C, RawInputModifiers.None);
            Pump(window);
            TypeText(window, "12.345");
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Pump(window);

            Assert.True(vm.IsConvertMemorandumOpen);
            Assert.False(vm.IsAcceptPromptOpen);
            Assert.Contains("paisa", vm.ConvertMemo!.Error);
            Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(),
                t => t.IsEffectivelyVisible && (t.Text ?? string.Empty).Contains("exact to the paisa"));
            Assert.NotNull(vm.Company!.FindVoucher(memoId));
        }
        finally { Cleanup(window, dir); }
    }

    // ================================================================ (5) a three-line memo converts at its own amount

    /// <summary>
    /// A memo with more than two lines cannot take one re-entered amount (which leg would move?) — the amount box
    /// is read-only, says why, and the conversion posts the memo's own lines.
    /// <para>Mutation: making <c>CanEditAmount</c> always true reddens the IsReadOnly assertion.</para>
    /// </summary>
    [AvaloniaFact]
    public void A_three_line_memo_shows_a_locked_amount_and_converts_at_its_own_figures()
    {
        const string name = "Memo Three Line Co";
        var dir = Path.Combine(Path.GetTempPath(), "ApexMemoTarget_" + Guid.NewGuid().ToString("N"));
        MainWindow? window = null;
        try
        {
            var memoId = SeedBookOnDisk(dir, name, threeLine: true);
            (window, var vm) = OpenOnRegister(dir, name, memoId);

            window.KeyPressQwerty(PhysicalKey.C, RawInputModifiers.None);
            Pump(window);
            Assert.True(AmountBox(window).IsReadOnly);
            Assert.False(vm.ConvertMemo!.CanEditAmount);

            ArrowTo(window, vm, "Payment");
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Pump(window);
            window.KeyPressQwerty(PhysicalKey.Y, RawInputModifiers.None);
            Pump(window);
            window.Close();
            window = null;
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

            var book = Reload(dir, name);
            Assert.Equal(2000m, LedgerBalances.SignedClosing(book, book.FindLedgerByName("Travel Expenses")!,
                book.BooksBeginFrom));
            Assert.Equal(500m, LedgerBalances.SignedClosing(book, book.FindLedgerByName("Staff Welfare")!,
                book.BooksBeginFrom));
            Assert.Equal("Payment", Assert.Single(DayBook.Build(book, book.BooksBeginFrom, book.BooksBeginFrom))
                .VoucherTypeName);
        }
        finally { Cleanup(window, dir); }
    }
}
