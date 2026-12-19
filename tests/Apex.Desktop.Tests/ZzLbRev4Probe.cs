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

// TEMPORARY REVIEWER PROBE (lb review 4) - never committed.
public sealed class ZzLbRev4Probe : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ZzLbRev4_" + Guid.NewGuid().ToString("N"));
    private readonly string _name = "ZzRev4 " + Guid.NewGuid().ToString("N")[..6];
    private Guid _cx, _live;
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
        var cap = new DomainLedger(Guid.NewGuid(), "Wcap", c.FindGroupByName("Capital Account")!.Id, Money.FromRupees(5_000.07m), false);
        var bank = new DomainLedger(Guid.NewGuid(), "Wcash", c.FindGroupByName("Cash-in-Hand")!.Id, Money.FromRupees(5_000.07m), true);
        var rent = new DomainLedger(Guid.NewGuid(), "Wrent", c.FindGroupByName("Indirect Expenses")!.Id, Money.Zero, true);
        foreach (var l in new[] { cap, bank, rent }) c.AddLedger(l);
        var memo = c.FindVoucherTypeByName("Memorandum")!.Id;
        var svc = new LedgerService(c);
        Voucher M(int d, decimal a) => svc.Post(new Voucher(Guid.NewGuid(), memo, s.AddDays(d),
            new List<EntryLine> { new(rent.Id, Money.FromRupees(a), DrCr.Debit), new(bank.Id, Money.FromRupees(a), DrCr.Credit) },
            narration: "rev4"));
        _cx = M(2, 4_321.09m).Id;
        svc.Cancel(_cx);
        _live = M(6, 12.34m).Id;
        storage.Save(c);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
    }

    private MainWindowViewModel Open()
    {
        var vm = new MainWindowViewModel(new CompanyStorage(_dir));
        _w = new MainWindow { DataContext = vm, Width = 1600, Height = 1000 };
        _w.Show();
        vm.ShowCompanySelect(); Pump(_w);
        vm.Menu.Single(m => m.Label == _name).Activate(); Pump(_w);
        return vm;
    }

    private void AssertUntouched(Company book)
    {
        var cx = book.FindVoucher(_cx);
        Assert.NotNull(cx);
        Assert.True(cx!.Cancelled, "cancelled flag lost");
        Assert.Equal(VoucherBaseType.Memorandum, book.FindVoucherType(cx.TypeId)!.BaseType);
        Assert.DoesNotContain(book.Vouchers, v => book.FindVoucherType(v.TypeId)!.BaseType != VoucherBaseType.Memorandum);
        var bs = BalanceSheet.Build(book, book.BooksBeginFrom.AddDays(300));
        Assert.True(bs.Balanced, $"BS {bs.TotalAssets} vs {bs.TotalLiabilities}");
        var cash = book.Ledgers.Single(l => l.Name == "Wcash");
        Assert.Equal(5_000.07m, LedgerBalances.SignedClosing(book, cash, book.BooksBeginFrom.AddDays(300)));
    }

    // The shell's public convert door (every UI route funnels here): a cancelled memo must be refused by the engine.
    [AvaloniaFact]
    public void R4a_shell_ConvertMemorandum_on_a_cancelled_memo_is_refused_and_the_reloaded_book_is_untouched()
    {
        Seed();
        var vm = Open();
        var journal = vm.Company!.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Journal && t.IsActive);
        var result = vm.ConvertMemorandum(_cx, journal, null);
        Assert.Null(result);
        Assert.Contains("cancelled", vm.Message ?? string.Empty);
        _w!.Close(); _w = null;
        AssertUntouched(Reload());
    }

    // Ctrl+J > Cancelled Vouchers > Ctrl+Enter > F7 Journal > Ctrl+A (> Y if asked): nothing converts, the memo stays.
    [AvaloniaFact]
    public void R4b_cancelled_memo_F7_then_Ctrl_A_never_posts_and_reload_balances()
    {
        Seed();
        var vm = Open();
        Key(PhysicalKey.G, RawInputModifiers.Alt);
        foreach (var ch in "Memorandum Register") { _w!.KeyTextInput(ch.ToString()); Pump(_w); }
        Key(PhysicalKey.Enter);
        Key(PhysicalKey.J, RawInputModifiers.Control);
        var col = vm.Columns[vm.ActiveColumnIndex];
        for (var i = 0; i <= col.Items.Count && col.Selected?.Label != "Cancelled Vouchers"; i++) Key(PhysicalKey.ArrowDown);
        Key(PhysicalKey.Enter);
        var r = vm.Reports!;
        for (var i = 0; i < 6 && r.SelectedRow?.DrillVoucherId != _cx; i++) Key(PhysicalKey.ArrowDown);
        Assert.Equal(_cx, r.SelectedRow!.DrillVoucherId);
        Key(PhysicalKey.Enter, RawInputModifiers.Control);
        Assert.Equal(Screen.VoucherEntry, vm.CurrentScreen);
        Key(PhysicalKey.F7);
        Assert.False(vm.VoucherEntry!.IsConvertingMemorandum, "F7 armed a conversion on a cancelled memo");
        Assert.Contains("cancelled", vm.Notice ?? string.Empty);
        Key(PhysicalKey.A, RawInputModifiers.Control);
        for (var i = 0; i < 2 && vm.IsAcceptPromptOpen; i++) Key(PhysicalKey.Y);
        _w!.Close(); _w = null;
        AssertUntouched(Reload());
    }
}
