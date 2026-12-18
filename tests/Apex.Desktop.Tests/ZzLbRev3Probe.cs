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
using DomainLedger = Apex.Ledger.Domain.Ledger;

namespace Apex.Desktop.Tests;

// TEMPORARY REVIEWER PROBE (lb review 3) - removed before the review ends; never committed.
public sealed class ZzLbRev3Probe : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ZzLbRev3_" + Guid.NewGuid().ToString("N"));
    private readonly string _name = "ZzRev3 " + Guid.NewGuid().ToString("N")[..6];
    private Guid _cx, _pd, _live;
    private MainWindow? _w;

    public void Dispose()
    {
        _w?.Close();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static void Pump(Window w) { w.UpdateLayout(); Dispatcher.UIThread.RunJobs(); w.UpdateLayout(); }
    private void Key(PhysicalKey k, RawInputModifiers m = RawInputModifiers.None) { _w!.KeyPressQwerty(k, m); Pump(_w); }

    private Company Reload()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var st = new CompanyStorage(_dir);
        return st.Load(st.ListCompanies().Single(e => e.Name == _name));
    }

    private void Seed()
    {
        var storage = new CompanyStorage(_dir);
        var vm0 = new MainWindowViewModel(storage) { NewCompanyName = _name };
        vm0.CreateCompany();
        var c = vm0.Company!;
        var s = c.BooksBeginFrom;
        var cap = new DomainLedger(Guid.NewGuid(), "Zcap", c.FindGroupByName("Capital Account")!.Id, Money.FromRupees(10_000.03m), false);
        var cash = new DomainLedger(Guid.NewGuid(), "Zcash", c.FindGroupByName("Cash-in-Hand")!.Id, Money.FromRupees(10_000.03m), true);
        var post = new DomainLedger(Guid.NewGuid(), "Zpostage", c.FindGroupByName("Indirect Expenses")!.Id, Money.Zero, true);
        foreach (var l in new[] { cap, cash, post }) c.AddLedger(l);
        var memo = c.FindVoucherTypeByName("Memorandum")!.Id;
        var svc = new LedgerService(c);
        Voucher M(int d, decimal a, bool pd) => svc.Post(new Voucher(Guid.NewGuid(), memo, s.AddDays(d),
            new List<EntryLine> { new(post.Id, Money.FromRupees(a), DrCr.Debit), new(cash.Id, Money.FromRupees(a), DrCr.Credit) },
            narration: "probe", postDated: pd));
        _cx = M(3, 1_234.57m, false).Id;
        svc.Cancel(_cx);
        _pd = M(4, 2_222.23m, true).Id;
        _live = M(5, 31.01m, false).Id;
        storage.Save(c);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
    }

    private MainWindowViewModel OpenList(string label, Guid target)
    {
        var vm = new MainWindowViewModel(new CompanyStorage(_dir));
        _w = new MainWindow { DataContext = vm, Width = 1600, Height = 1000 };
        _w.Show();
        vm.ShowCompanySelect(); Pump(_w);
        vm.Menu.Single(m => m.Label == _name).Activate(); Pump(_w);
        Key(PhysicalKey.G, RawInputModifiers.Alt);
        foreach (var ch in "Memorandum Register") { _w.KeyTextInput(ch.ToString()); Pump(_w); }
        Key(PhysicalKey.Enter);
        Key(PhysicalKey.J, RawInputModifiers.Control);
        var col = vm.Columns[vm.ActiveColumnIndex];
        for (var i = 0; i <= col.Items.Count && col.Selected?.Label != label; i++) Key(PhysicalKey.ArrowDown);
        Assert.Equal(label, col.Selected?.Label);
        Key(PhysicalKey.Enter);
        var r = vm.Reports!;
        for (var i = 0; i < 6 && r.SelectedRow?.DrillVoucherId != target; i++) Key(PhysicalKey.ArrowDown);
        Assert.Equal(target, r.SelectedRow!.DrillVoucherId);
        return vm;
    }

    private static void AssertBalanced(Company book)
    {
        var bs = BalanceSheet.Build(book, book.BooksBeginFrom.AddDays(300));
        Assert.True(bs.Balanced, $"BS {bs.TotalAssets} vs {bs.TotalLiabilities}");
    }

    [AvaloniaFact]
    public void Q1_cancelled_memo_payment_key_via_ctrl_enter_is_refused_and_book_untouched()
    {
        Seed();
        var vm = OpenList("Cancelled Vouchers", _cx);
        // bare C first: refused
        Key(PhysicalKey.C);
        Assert.False(vm.IsConvertMemorandumOpen);
        Key(PhysicalKey.Enter, RawInputModifiers.Control);
        Assert.Equal(Screen.VoucherEntry, vm.CurrentScreen);
        Key(PhysicalKey.F5);
        var armed = vm.VoucherEntry!.IsConvertingMemorandum;
        var notice = vm.Notice;
        Key(PhysicalKey.A, RawInputModifiers.Control);
        var asked = vm.IsAcceptPromptOpen && (vm.AcceptPromptText ?? "").StartsWith("Convert", StringComparison.Ordinal);
        if (vm.IsAcceptPromptOpen) Key(PhysicalKey.Y);
        _w!.Close(); _w = null;
        var book = Reload();
        Assert.True(book.FindVoucher(_cx)!.Cancelled, "cancelled flag lost");
        Assert.DoesNotContain(book.Vouchers, v => book.FindVoucherType(v.TypeId)!.BaseType != VoucherBaseType.Memorandum);
        Assert.False(armed, "type key armed on a cancelled memo; notice=" + notice);
        Assert.False(asked);
        Assert.Contains("cancelled", notice);
        AssertBalanced(book);
    }

    [AvaloniaFact]
    public void Q2_post_dated_list_ctrl_enter_unmark_and_convert_to_payment_then_reload_balances()
    {
        Seed();
        var vm = OpenList("Post-Dated Vouchers", _pd);
        Key(PhysicalKey.Enter, RawInputModifiers.Control);
        Assert.Equal(Screen.VoucherEntry, vm.CurrentScreen);
        Assert.True(vm.VoucherEntry!.IsPostDated);
        // left marked: refused
        Key(PhysicalKey.F5);
        Key(PhysicalKey.A, RawInputModifiers.Control);
        Assert.False(vm.IsAcceptPromptOpen, "marked post-dated memo offered conversion");
        Assert.Contains("post-dated", vm.Notice);
        // clear the mark and convert
        Key(PhysicalKey.T, RawInputModifiers.Control);
        Assert.False(vm.VoucherEntry!.IsPostDated);
        Key(PhysicalKey.A, RawInputModifiers.Control);
        Assert.True(vm.IsAcceptPromptOpen, "unmarked conversion refused: " + vm.Notice);
        Key(PhysicalKey.Y);
        _w!.Close(); _w = null;
        var book = Reload();
        Assert.Null(book.FindVoucher(_pd));
        var pay = Assert.Single(book.Vouchers, v => book.FindVoucherType(v.TypeId)!.BaseType == VoucherBaseType.Payment);
        Assert.False(pay.PostDated);
        Assert.Equal(2_222.23m, pay.TotalDebit.Amount);
        Assert.True(book.FindVoucher(_cx)!.Cancelled);
        AssertBalanced(book);
        var cash = book.Ledgers.Single(l => l.Name == "Zcash");
        Assert.Equal(10_000.03m - 2_222.23m, LedgerBalances.SignedClosing(book, cash, book.BooksBeginFrom.AddDays(300)));
    }
}
