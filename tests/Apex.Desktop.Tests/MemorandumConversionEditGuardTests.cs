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

/// <summary>Wave 15 kc review (R1 and the reachability / Balance Sheet probes) — the reviewer's own fixture, real keys,
/// a fresh-store reload. P1 is the regression test for R1: reverting the line-detail check in
/// VoucherEntryViewModel.TryReadMemorandumConversion turns it red.</summary>
public sealed class MemorandumConversionEditGuardTests
{
    private static void Pump(Window w) { w.UpdateLayout(); Dispatcher.UIThread.RunJobs(); w.UpdateLayout(); }

    private static void Key(Window w, PhysicalKey k, RawInputModifiers m = RawInputModifiers.None)
    { w.KeyPressQwerty(k, m); Pump(w); }

    private static string NewDir() => Path.Combine(Path.GetTempPath(), "ApexKcProbe_" + Guid.NewGuid().ToString("N"));

    private static Company Reload(string dir, string name)
    {
        var s = new CompanyStorage(dir);
        return s.Load(s.ListCompanies().Single(e => e.Name == name));
    }

    // Seed: Rent (Indirect Expenses) Dr / Bank-ish cash Cr, 1,234.57, with a LINE narration on the Dr leg.
    private static Guid Seed(string dir, string name, string? lineNarration)
    {
        var storage = new CompanyStorage(dir);
        var vm = new MainWindowViewModel(storage) { NewCompanyName = name };
        vm.CreateCompany();
        var c = vm.Company!;
        var rent = new Apex.Ledger.Domain.Ledger(Guid.NewGuid(), "Office Rent",
            c.FindGroupByName("Indirect Expenses")!.Id, Money.Zero, openingIsDebit: true);
        c.AddLedger(rent);
        var till = new Apex.Ledger.Domain.Ledger(Guid.NewGuid(), "Till Cash",
            c.FindGroupByName("Cash-in-Hand")!.Id, Money.Zero, openingIsDebit: true);
        c.AddLedger(till);
        var svc = new LedgerService(c);
        var memo = svc.Post(new Voucher(Guid.NewGuid(), c.FindVoucherTypeByName("Memorandum")!.Id,
            c.BooksBeginFrom.AddDays(9), new List<EntryLine>
            {
                new(rent.Id, new Money(1234.57m), DrCr.Debit, narration: lineNarration),
                new(till.Id, new Money(1234.57m), DrCr.Credit),
            }, narration: "Rent estimate"));
        storage.Save(c);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        return memo.Id;
    }

    private static (MainWindow, MainWindowViewModel) Open(string dir, string name)
    {
        var vm = new MainWindowViewModel(new CompanyStorage(dir));
        var w = new MainWindow { DataContext = vm, Width = 1600, Height = 1000 };
        w.Show();
        vm.ShowCompanySelect();
        Pump(w);
        vm.Menu.Single(m => m.Label == name).Activate();
        Pump(w);
        return (w, vm);
    }

    private static void ToMemoAlteration(MainWindow w, MainWindowViewModel vm, Guid memoId)
    {
        Key(w, PhysicalKey.G, RawInputModifiers.Alt);
        foreach (var ch in "Memorandum Register") { w.KeyTextInput(ch.ToString()); Pump(w); }
        Key(w, PhysicalKey.Enter);
        Assert.Equal(ReportKind.MemorandumRegister, vm.Reports!.Kind);
        for (var i = 0; i < 20 && vm.Reports!.SelectedRow is not { DrillPeriod: not null, Secondary: "1 memorandum" }; i++)
            Key(w, PhysicalKey.ArrowDown);
        Assert.Equal("1 memorandum", vm.Reports!.SelectedRow!.Secondary);
        Key(w, PhysicalKey.Enter);
        for (var i = 0; i < 5 && vm.Reports!.SelectedRow?.DrillVoucherId != memoId; i++) Key(w, PhysicalKey.ArrowDown);
        Key(w, PhysicalKey.Enter);
        Assert.Equal(Screen.VoucherEntry, vm.CurrentScreen);
        Assert.Equal(memoId, vm.VoucherEntry!.AlteringVoucherId);
    }

    /// <summary>P1 — a LINE narration edited on the memo's alteration screen, then F5, Ctrl+A, Y. Either the edit is
    /// refused by name, or it reaches the converted voucher. It must never be silently dropped.
    /// <para>Wave 18 nb (T2-215, IV-548): the vendor says <i>"make the necessary changes"</i>, so the second arm is
    /// now the answer: the edit REACHES the converted Payment (it used to be refused by name).</para></summary>
    [AvaloniaFact]
    public void P1_an_edited_line_narration_is_not_silently_dropped_by_the_conversion()
    {
        const string name = "Kc Probe Line Narration";
        var dir = NewDir();
        MainWindow? w = null;
        try
        {
            var memoId = Seed(dir, name, "orig line note");
            (w, var vm) = Open(dir, name);
            ToMemoAlteration(w, vm, memoId);
            var line = vm.VoucherEntry!.Lines.First(l => l.IsComplete && l.LineNarration == "orig line note");
            line.LineNarration = "edited line note";
            Pump(w);

            Key(w, PhysicalKey.F5);
            Assert.True(vm.VoucherEntry!.IsConvertingMemorandum);
            Key(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.True(vm.IsAcceptPromptOpen, vm.Notice);
            Key(w, PhysicalKey.Y);
            w.Close();
            w = null;
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

            var book = Reload(dir, name);
            // Carried: the memo gone, one Payment carrying the EDITED line narration, one conversion logged.
            Assert.Null(book.FindVoucher(memoId));
            var payment = book.Vouchers.Single(v => book.FindVoucherType(v.TypeId)!.Name == "Payment");
            Assert.Contains(payment.Lines, l => l.Narration == "edited line note");
            Assert.DoesNotContain(payment.Lines, l => l.Narration == "orig line note");
            Assert.Single(book.VoucherEditLog, e => e.Verb == VoucherEditVerb.ConvertMemorandum && e.VoucherId == memoId);
        }
        finally
        {
            w?.Close();
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>P2 — every voucher-type key the doc names converts the memo (F4/F6/F8/F9/Alt+F5), not just the
    /// three the branch tests press; and the Balance Sheet still balances on the reloaded book after a Receipt
    /// conversion of an odd-paisa memo.</summary>
    [AvaloniaTheory]
    [InlineData(PhysicalKey.F4, RawInputModifiers.None, VoucherBaseType.Contra)]
    [InlineData(PhysicalKey.F6, RawInputModifiers.None, VoucherBaseType.Receipt)]
    [InlineData(PhysicalKey.F8, RawInputModifiers.None, VoucherBaseType.Sales)]
    [InlineData(PhysicalKey.F9, RawInputModifiers.None, VoucherBaseType.Purchase)]
    [InlineData(PhysicalKey.F5, RawInputModifiers.Alt, VoucherBaseType.DebitNote)]
    public void P2_each_type_key_converts_and_the_balance_sheet_balances(PhysicalKey key, RawInputModifiers mods, VoucherBaseType expected)
    {
        var name = "Kc Probe Keys " + expected;
        var dir = NewDir();
        MainWindow? w = null;
        try
        {
            var memoId = Seed(dir, name, null);
            (w, var vm) = Open(dir, name);
            ToMemoAlteration(w, vm, memoId);
            var entry = vm.VoucherEntry!;
            Key(w, key, mods);
            Assert.Same(entry, vm.VoucherEntry);
            Assert.Equal(expected, entry.MemorandumConvertTarget?.BaseType);
            Key(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.True(vm.IsAcceptPromptOpen, vm.Notice);
            Assert.Contains("for 1,234.57", vm.AcceptPromptText);
            Key(w, PhysicalKey.Y);
            w.Close();
            w = null;
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

            var book = Reload(dir, name);
            Assert.Null(book.FindVoucher(memoId));
            var v = Assert.Single(book.Vouchers);
            Assert.Equal(expected, book.FindVoucherType(v.TypeId)!.BaseType);
            Assert.Equal(1234.57m, v.TotalDebit.Amount);
            var asAt = book.BooksBeginFrom.AddYears(1).AddDays(-1);
            Assert.Equal(1234.57m, LedgerBalances.SignedClosing(book, book.FindLedgerByName("Office Rent")!, asAt));
            Assert.Equal(-1234.57m, LedgerBalances.SignedClosing(book, book.FindLedgerByName("Till Cash")!, asAt));
            var bs = BalanceSheet.Build(book, asAt);
            Assert.True(bs.Balanced, $"BS L={bs.TotalLiabilities} A={bs.TotalAssets}");
            Assert.Single(book.VoucherEditLog, e => e.Verb == VoucherEditVerb.ConvertMemorandum && e.VoucherId == memoId);
        }
        finally
        {
            w?.Close();
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>P3 — no false refusal: an UNTOUCHED memo whose credit leg carries a bill allocation (a bill-wise
    /// creditor) converts by F5 / Ctrl+A / Y, and the Payment on the reloaded book carries the same bill.</summary>
    [AvaloniaFact]
    public void P3_an_untouched_memo_with_a_bill_allocation_still_converts_and_keeps_its_bill()
    {
        const string name = "Kc Probe Bill";
        var dir = NewDir();
        MainWindow? w = null;
        try
        {
            var storage = new CompanyStorage(dir);
            var seedVm = new MainWindowViewModel(storage) { NewCompanyName = name };
            seedVm.CreateCompany();
            var c = seedVm.Company!;
            var rent = new Apex.Ledger.Domain.Ledger(Guid.NewGuid(), "Office Rent",
                c.FindGroupByName("Indirect Expenses")!.Id, Money.Zero, openingIsDebit: true);
            c.AddLedger(rent);
            var landlord = new Apex.Ledger.Domain.Ledger(Guid.NewGuid(), "Landlord",
                c.FindGroupByName("Sundry Creditors")!.Id, Money.Zero, openingIsDebit: false) { MaintainBillByBill = true };
            c.AddLedger(landlord);
            var memo = new LedgerService(c).Post(new Voucher(Guid.NewGuid(), c.FindVoucherTypeByName("Memorandum")!.Id,
                c.BooksBeginFrom.AddDays(9), new List<EntryLine>
                {
                    new(rent.Id, new Money(1234.57m), DrCr.Debit),
                    new(landlord.Id, new Money(1234.57m), DrCr.Credit,
                        billAllocations: new[] { new BillAllocation(BillRefType.NewRef, "RENT-OCT", new Money(1234.57m)) }),
                }, narration: "Rent estimate"));
            storage.Save(c);
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

            (w, var vm) = Open(dir, name);
            ToMemoAlteration(w, vm, memo.Id);
            Key(w, PhysicalKey.F7);
            Key(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.True(vm.IsAcceptPromptOpen, vm.Notice);
            Key(w, PhysicalKey.Y);
            w.Close();
            w = null;
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

            var book = Reload(dir, name);
            Assert.Null(book.FindVoucher(memo.Id));
            var v = Assert.Single(book.Vouchers);
            Assert.Equal("Journal", book.FindVoucherType(v.TypeId)!.Name);
            var bill = Assert.Single(v.Lines.Single(l => l.LedgerId == landlord.Id).BillAllocations);
            Assert.Equal("RENT-OCT", bill.Name);
            Assert.Equal(1234.57m, bill.Amount.Amount);
        }
        finally
        {
            w?.Close();
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
