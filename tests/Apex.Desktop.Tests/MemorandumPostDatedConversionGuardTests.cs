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
using Apex.Ledger.Services;
using Xunit;

namespace Apex.Desktop.Tests;

/// <summary>
/// Wave 16 track lb — the post-dated guard on a memorandum's conversion (kc verifier LOW, IV-468) and the
/// conversion badge's wording (T2-196, IV-469).
///
/// <para>The guard used to read <c>IsPostDated != memo.PostDated</c>. On a memo that was ALREADY post-dated that was
/// wrong both ways round: clearing the mark with Ctrl+T (the conversion posts <c>postDated: false</c>, i.e. exactly
/// what the operator asked for) was refused, and leaving it marked passed the guard so <c>ConvertToRegular</c>
/// silently dropped the mark. Each test drives the real keys on a book opened through a fresh
/// <see cref="CompanyStorage"/> and reads the outcome back off ANOTHER fresh store.</para>
/// </summary>
public sealed class MemorandumPostDatedConversionGuardTests
{
    private const decimal Amount = 4321.07m;   // odd paisa

    private static void Pump(Window w) { w.UpdateLayout(); Dispatcher.UIThread.RunJobs(); w.UpdateLayout(); }

    private static void Key(Window w, PhysicalKey k, RawInputModifiers m = RawInputModifiers.None)
    { w.KeyPressQwerty(k, m); Pump(w); }

    private static string NewDir() => Path.Combine(Path.GetTempPath(), "ApexLbPostDated_" + Guid.NewGuid().ToString("N"));

    private static Company Reload(string dir, string name)
    {
        var s = new CompanyStorage(dir);
        return s.Load(s.ListCompanies().Single(e => e.Name == name));
    }

    private static Guid Seed(string dir, string name, bool postDated)
    {
        var storage = new CompanyStorage(dir);
        var vm = new MainWindowViewModel(storage) { NewCompanyName = name };
        vm.CreateCompany();
        var c = vm.Company!;
        var rent = new Apex.Ledger.Domain.Ledger(Guid.NewGuid(), "Office Rent",
            c.FindGroupByName("Indirect Expenses")!.Id, Money.Zero, openingIsDebit: true);
        var till = new Apex.Ledger.Domain.Ledger(Guid.NewGuid(), "Till Cash",
            c.FindGroupByName("Cash-in-Hand")!.Id, Money.Zero, openingIsDebit: true);
        c.AddLedger(rent);
        c.AddLedger(till);
        var amt = new Money(Amount);
        var memo = new LedgerService(c).Post(new Voucher(Guid.NewGuid(), c.FindVoucherTypeByName("Memorandum")!.Id,
            c.BooksBeginFrom.AddDays(12),
            new List<EntryLine> { new(rent.Id, amt, DrCr.Debit), new(till.Id, amt, DrCr.Credit) },
            narration: "Post-dated guard memo", postDated: postDated));
        storage.Save(c);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        return memo.Id;
    }

    /// <summary>Alt+G > Memorandum Register > Down to the month > Enter > Down to the memo > Enter (alteration).</summary>
    private static (MainWindow, MainWindowViewModel) OpenMemoAlteration(string dir, string name, Guid memoId)
    {
        var vm = new MainWindowViewModel(new CompanyStorage(dir));
        var w = new MainWindow { DataContext = vm, Width = 1600, Height = 1000 };
        w.Show();
        vm.ShowCompanySelect();
        Pump(w);
        vm.Menu.Single(m => m.Label == name).Activate();
        Pump(w);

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
        return (w, vm);
    }

    private static void Cleanup(Window? w, string dir)
    {
        w?.Close();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    /// <summary>(a) A post-dated memo whose mark the operator CLEARS with Ctrl+T converts: the conversion posts the
    /// un-marked voucher the screen shows. The old guard refused this (false refusal).</summary>
    [AvaloniaFact]
    public void A_post_dated_memo_unmarked_with_Ctrl_T_converts_to_an_unmarked_journal()
    {
        const string name = "Lb PostDated Unmark";
        var dir = NewDir();
        MainWindow? w = null;
        try
        {
            var memoId = Seed(dir, name, postDated: true);
            (w, var vm) = OpenMemoAlteration(dir, name, memoId);
            Assert.True(vm.VoucherEntry!.IsPostDated);              // the mark is rehydrated from the reloaded memo
            Key(w, PhysicalKey.T, RawInputModifiers.Control);
            Assert.False(vm.VoucherEntry!.IsPostDated);
            Key(w, PhysicalKey.F7);
            Assert.True(vm.VoucherEntry!.IsConvertingMemorandum);
            Key(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.True(vm.IsAcceptPromptOpen, "un-marking a post-dated memo was refused: " + vm.Notice);
            Key(w, PhysicalKey.Y);
            w.Close();
            w = null;
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

            var book = Reload(dir, name);
            Assert.Null(book.FindVoucher(memoId));
            var v = Assert.Single(book.Vouchers);
            Assert.Equal("Journal", book.FindVoucherType(v.TypeId)!.Name);
            Assert.False(v.PostDated);
            Assert.Equal(Amount, v.TotalDebit.Amount);
            Assert.Contains(book.VoucherEditLog, e => e.Verb == VoucherEditVerb.ConvertMemorandum);
        }
        finally { Cleanup(w, dir); }
    }

    /// <summary>(b) A post-dated memo LEFT marked is refused by name rather than converted with its mark silently
    /// dropped. The old guard let it through (IsPostDated == memo.PostDated) and the reloaded book held an
    /// un-marked Journal.</summary>
    [AvaloniaFact]
    public void A_post_dated_memo_left_marked_is_refused_by_name_and_survives_marked()
    {
        const string name = "Lb PostDated Kept";
        var dir = NewDir();
        MainWindow? w = null;
        try
        {
            var memoId = Seed(dir, name, postDated: true);
            (w, var vm) = OpenMemoAlteration(dir, name, memoId);
            Assert.True(vm.VoucherEntry!.IsPostDated);
            Key(w, PhysicalKey.F7);
            Key(w, PhysicalKey.A, RawInputModifiers.Control);
            var prompted = vm.IsAcceptPromptOpen;
            if (prompted) Key(w, PhysicalKey.Y);               // so the reload SHOWS the loss if the guard is gone
            Assert.False(prompted, "a post-dated memo was about to be converted with its mark dropped");
            Assert.Contains("marked post-dated", vm.Notice);
            Assert.Equal(Screen.VoucherEntry, vm.CurrentScreen);
            w.Close();
            w = null;
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

            var book = Reload(dir, name);
            var memo = Assert.Single(book.Vouchers);
            Assert.Equal(memoId, memo.Id);
            Assert.Equal("Memorandum", book.FindVoucherType(memo.TypeId)!.Name);
            Assert.True(memo.PostDated);
            Assert.DoesNotContain(book.VoucherEditLog, e => e.Verb == VoucherEditVerb.ConvertMemorandum);
        }
        finally { Cleanup(w, dir); }
    }

    /// <summary>T2-196 — the REALISED badge says Ctrl+A ASKS to convert (it raises the Y/N), and the Y/N it names
    /// does rise on Ctrl+A.</summary>
    [AvaloniaFact]
    public void The_realised_convert_badge_says_Ctrl_A_asks_to_convert()
    {
        const string name = "Lb Badge Wording";
        var dir = NewDir();
        MainWindow? w = null;
        try
        {
            var memoId = Seed(dir, name, postDated: false);
            (w, var vm) = OpenMemoAlteration(dir, name, memoId);
            Key(w, PhysicalKey.F5);                              // Payment
            Assert.True(vm.VoucherEntry!.IsConvertingMemorandum);

            var badge = w.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "MemorandumConvertBadge");
            Assert.True(badge.IsEffectivelyVisible);
            var text = badge.GetVisualDescendants().OfType<TextBlock>().Single().Text;
            Assert.Equal("→ Payment (Ctrl+A asks to convert)", text);
            Assert.DoesNotContain("Ctrl+A converts", text);

            Key(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.True(vm.IsAcceptPromptOpen, vm.Notice);       // what the badge promises: a question, not a post
            Key(w, PhysicalKey.N);
        }
        finally { Cleanup(w, dir); }
    }
}
