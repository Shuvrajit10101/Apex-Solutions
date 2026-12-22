using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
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
/// Wave 19 pc review R1 — Single Entry on the memorandum CONVERSION screen must never reverse a memorandum line. The
/// Single Entry stamp makes line 0 the Account and puts every other line on the opposite side; a memorandum arrives
/// already keyed on the Dr/Cr grid, usually debit first, so before this fix one Ctrl+H on a Payment made the expense the
/// Account and Y posted Dr Petty Cash / Cr Travel (measured on a reloaded book). Every test drives the real headless
/// <see cref="MainWindow"/> by keys on a book opened through a FRESH <see cref="CompanyStorage"/> and reads the result
/// back off another fresh store handle.
/// </summary>
public sealed class MemorandumConversionSingleEntryOrderTests
{
    private static void Pump(Window w) { w.UpdateLayout(); Dispatcher.UIThread.RunJobs(); w.UpdateLayout(); }

    private static void Key(Window w, PhysicalKey k, RawInputModifiers m = RawInputModifiers.None)
    { w.KeyPressQwerty(k, m); Pump(w); }

    private static void TypeText(Window w, string text)
    {
        foreach (var ch in text) { w.KeyTextInput(ch.ToString()); Pump(w); }
    }

    private static string NewDir() => Path.Combine(Path.GetTempPath(), "ApexPcSeOrder_" + Guid.NewGuid().ToString("N"));

    private static Company Reload(string dir, string name)
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var s = new CompanyStorage(dir);
        return s.Load(s.ListCompanies().Single(e => e.Name == name));
    }

    private static void Cleanup(Window? w, string dir)
    {
        w?.Close();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static Guid Seed(string dir, string name, Func<Company, List<EntryLine>> memo)
    {
        var storage = new CompanyStorage(dir);
        var vm = new MainWindowViewModel(storage) { NewCompanyName = name };
        vm.CreateCompany();
        var c = vm.Company!;
        foreach (var (ledger, group) in new[]
                 {
                     ("Petty Cash", "Cash-in-Hand"), ("Office Cash", "Cash-in-Hand"),
                     ("Travel Expenses", "Indirect Expenses"),
                 })
            c.AddLedger(new Apex.Ledger.Domain.Ledger(Guid.NewGuid(), ledger, c.FindGroupByName(group)!.Id, Money.Zero, true));
        var posted = new LedgerService(c).Post(new Voucher(Guid.NewGuid(), c.FindVoucherTypeByName("Memorandum")!.Id,
            c.BooksBeginFrom.AddDays(35), memo(c), narration: "Provisional"));
        storage.Save(c);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        return posted.Id;
    }

    private static Guid Id(Company c, string ledger) => c.FindLedgerByName(ledger)!.Id;

    /// <summary>Company Select > the book, Alt+G > Memorandum Register > the month > the memo: its alteration screen.</summary>
    private static (MainWindow, MainWindowViewModel) OpenMemoAlteration(string dir, string name, Guid memoId)
    {
        var vm = new MainWindowViewModel(new CompanyStorage(dir));
        var w = new MainWindow { DataContext = vm, Width = 1920, Height = 1080 };
        w.Show();
        vm.ShowCompanySelect();
        Pump(w);
        vm.Menu.Single(m => m.Label == name).Activate();
        Pump(w);
        Key(w, PhysicalKey.G, RawInputModifiers.Alt);
        TypeText(w, "Memorandum Register");
        Key(w, PhysicalKey.Enter);
        for (var i = 0; i < 20 && vm.Reports!.SelectedRow is not { DrillPeriod: not null, Secondary: "1 memorandum" }; i++)
            Key(w, PhysicalKey.ArrowDown);
        Key(w, PhysicalKey.Enter);
        for (var i = 0; i < 5 && vm.Reports!.SelectedRow?.DrillVoucherId != memoId; i++) Key(w, PhysicalKey.ArrowDown);
        Key(w, PhysicalKey.Enter);
        Assert.True(vm.VoucherEntry is not null, $"screen={vm.CurrentScreen} notice={vm.Notice} row={vm.Reports?.SelectedRow?.Secondary}");
        Assert.Equal(memoId, vm.VoucherEntry!.AlteringVoucherId);
        return (w, vm);
    }

    /// <summary>
    /// The project's own canonical memo order: Dr Travel 2,000.01 / Cr Petty Cash 2,000.01. F5, Ctrl+H: Single Entry's
    /// Account is PETTY CASH (the one Cr line, moved to the top), Travel is the particular, and no side moved. Y posts a
    /// Payment crediting Petty Cash 2,000.01 and debiting Travel, read back off a fresh store.
    /// <para>Before the fix the Account was Travel and the reloaded Payment read Cr Travel / Dr Petty Cash.</para>
    /// </summary>
    [AvaloniaFact]
    public void A_debit_first_memo_converted_from_Single_Entry_credits_the_cash_line()
    {
        const string name = "Pc Review SE Order Co";
        var dir = NewDir();
        MainWindow? w = null;
        try
        {
            var memoId = Seed(dir, name, c => new List<EntryLine>
            {
                new(Id(c, "Travel Expenses"), new Money(2000.01m), DrCr.Debit),
                new(Id(c, "Petty Cash"), new Money(2000.01m), DrCr.Credit),
            });
            (w, var vm) = OpenMemoAlteration(dir, name, memoId);
            var e = vm.VoucherEntry!;
            Key(w, PhysicalKey.F5);
            Assert.Equal("Payment", e.Type.Name);
            Key(w, PhysicalKey.H, RawInputModifiers.Control);
            Assert.True(e.IsSingleEntry);
            Assert.Equal("Petty Cash", e.SingleEntryAccount?.Name);
            Assert.Equal(DrCr.Debit, e.Lines.Single(l => l.SelectedLedger?.Name == "Travel Expenses").Side);

            Key(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.True(vm.IsAcceptPromptOpen, vm.Notice);
            Assert.Contains("to Payment for 2,000.01", vm.AcceptPromptText);
            Key(w, PhysicalKey.Y);
            Assert.Contains("converted to Payment", vm.Notice);
            w.Close();
            w = null;

            var book = Reload(dir, name);
            Assert.Null(book.FindVoucher(memoId));
            var v = Assert.Single(book.Vouchers);
            EntryLine L(string ledger) => v.Lines.Single(l => l.LedgerId == Id(book, ledger));
            Assert.Equal((DrCr.Credit, 2000.01m), (L("Petty Cash").Side, L("Petty Cash").Amount.Amount));
            Assert.Equal((DrCr.Debit, 2000.01m), (L("Travel Expenses").Side, L("Travel Expenses").Amount.Amount));
            var tb = TrialBalance.Build(book, book.FinancialYearStart.AddYears(1).AddDays(-1));
            Assert.Equal(2000.01m, tb.Rows.Single(r => r.LedgerName == "Petty Cash").Credit.Amount);
            Assert.True(tb.Balanced);
            Assert.Single(book.VoucherEditLog);
        }
        finally { Cleanup(w, dir); }
    }

    /// <summary>
    /// Dr Travel 3,000.02 / Cr Petty Cash 1,000.01 / Cr Office Cash 2,000.01: TWO Cr lines, so no single Account.
    /// F5, Ctrl+H: Single Entry shows, but NO side moves; Ctrl+A is refused by name before the question. Ctrl+H back to
    /// As Voucher, Ctrl+A > Y: the Payment posts exactly the memo's sides, read back off a fresh store.
    /// </summary>
    [AvaloniaFact]
    public void A_memo_with_two_cash_lines_is_never_reversed_by_Single_Entry_and_is_refused_from_it()
    {
        const string name = "Pc Review SE Two Cash Co";
        var dir = NewDir();
        MainWindow? w = null;
        try
        {
            var memoId = Seed(dir, name, c => new List<EntryLine>
            {
                new(Id(c, "Travel Expenses"), new Money(3000.02m), DrCr.Debit),
                new(Id(c, "Petty Cash"), new Money(1000.01m), DrCr.Credit),
                new(Id(c, "Office Cash"), new Money(2000.01m), DrCr.Credit),
            });
            (w, var vm) = OpenMemoAlteration(dir, name, memoId);
            var e = vm.VoucherEntry!;
            Key(w, PhysicalKey.F5);
            Key(w, PhysicalKey.H, RawInputModifiers.Control);
            Assert.True(e.IsSingleEntry);
            string Sides() => string.Join(",", e.Lines.Select(l => $"{l.SelectedLedger?.Name}:{l.Side}:{l.AmountText}"));
            Assert.Equal("Travel Expenses:Debit:3000.02,Petty Cash:Credit:1000.01,Office Cash:Credit:2000.01", Sides());

            Key(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.False(vm.IsAcceptPromptOpen);
            Assert.Contains("does not have exactly one Cr line", vm.Notice);

            Key(w, PhysicalKey.H, RawInputModifiers.Control);
            Assert.False(e.IsSingleEntry);
            Assert.Equal("Travel Expenses:Debit:3000.02,Petty Cash:Credit:1000.01,Office Cash:Credit:2000.01", Sides());
            Key(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.True(vm.IsAcceptPromptOpen, vm.Notice);
            Key(w, PhysicalKey.Y);
            Assert.Contains("converted to Payment", vm.Notice);
            w.Close();
            w = null;

            var book = Reload(dir, name);
            var v = Assert.Single(book.Vouchers);
            EntryLine L(string ledger) => v.Lines.Single(l => l.LedgerId == Id(book, ledger));
            Assert.Equal((DrCr.Debit, 3000.02m), (L("Travel Expenses").Side, L("Travel Expenses").Amount.Amount));
            Assert.Equal((DrCr.Credit, 1000.01m), (L("Petty Cash").Side, L("Petty Cash").Amount.Amount));
            Assert.Equal((DrCr.Credit, 2000.01m), (L("Office Cash").Side, L("Office Cash").Amount.Amount));
            Assert.Single(book.VoucherEditLog);
        }
        finally { Cleanup(w, dir); }
    }

    /// <summary>
    /// Wave 19 pc verify V1 — a type key pressed while the conversion screen is IN Single Entry. The canonical memo
    /// (Dr Travel 2,000.01 / Cr Petty Cash 2,000.01): F4 makes it a Contra, Ctrl+H puts it in Single Entry (Account side
    /// Dr, so Travel is the Account and nothing moves), then F5 makes it a Payment WITHOUT a mode change. The Payment's
    /// Account side is Cr, so the Account must become Petty Cash and Travel must stay a debit. Y posts a Payment
    /// crediting Petty Cash, read back off a fresh store.
    /// <para>Before the fix the order was prepared only on a mode change, so the stamp re-sided Travel (line 0) to Cr
    /// and Petty Cash to Dr, and Y posted the reversed Payment review R1 measured.</para>
    /// </summary>
    [AvaloniaFact]
    public void A_type_key_pressed_in_Single_Entry_never_reverses_a_memo_line()
    {
        const string name = "Pc Verify SE Type Key Co";
        var dir = NewDir();
        MainWindow? w = null;
        try
        {
            var memoId = Seed(dir, name, c => new List<EntryLine>
            {
                new(Id(c, "Travel Expenses"), new Money(2000.01m), DrCr.Debit),
                new(Id(c, "Petty Cash"), new Money(2000.01m), DrCr.Credit),
            });
            (w, var vm) = OpenMemoAlteration(dir, name, memoId);
            var e = vm.VoucherEntry!;
            Key(w, PhysicalKey.F4);
            Assert.Equal("Contra", e.Type.Name);
            Key(w, PhysicalKey.H, RawInputModifiers.Control);
            Assert.True(e.IsSingleEntry);
            Key(w, PhysicalKey.F5);
            Assert.Equal("Payment", e.Type.Name);
            Assert.True(e.IsSingleEntry);
            Assert.Equal("Petty Cash", e.SingleEntryAccount?.Name);
            Assert.Equal(DrCr.Debit, e.Lines.Single(l => l.SelectedLedger?.Name == "Travel Expenses").Side);

            Key(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.True(vm.IsAcceptPromptOpen, vm.Notice);
            Key(w, PhysicalKey.Y);
            Assert.Contains("converted to Payment", vm.Notice);
            w.Close();
            w = null;

            var book = Reload(dir, name);
            Assert.Null(book.FindVoucher(memoId));
            var v = Assert.Single(book.Vouchers);
            Assert.Equal("Payment", book.FindVoucherType(v.TypeId)!.Name);
            EntryLine L(string ledger) => v.Lines.Single(l => l.LedgerId == Id(book, ledger));
            Assert.Equal((DrCr.Credit, 2000.01m), (L("Petty Cash").Side, L("Petty Cash").Amount.Amount));
            Assert.Equal((DrCr.Debit, 2000.01m), (L("Travel Expenses").Side, L("Travel Expenses").Amount.Amount));
            Assert.Single(book.VoucherEditLog);
        }
        finally { Cleanup(w, dir); }
    }
}
