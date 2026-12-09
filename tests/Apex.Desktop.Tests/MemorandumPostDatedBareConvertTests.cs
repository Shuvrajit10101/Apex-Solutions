using System;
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
using Apex.Ledger.Services;
using Xunit;
using DomainLedger = Apex.Ledger.Domain.Ledger;

namespace Apex.Desktop.Tests;

/// <summary>
/// Wave 16 lb finish (IV-474) — the bare-C sibling of IV-468. <c>LedgerService.ConvertToRegular</c> always posts
/// <c>postDated: false</c>, so converting a post-dated memorandum from the register's bare-C chooser used to drop the
/// mark without a word; Ctrl+J &gt; Post-Dated Vouchers lists exactly those memos under that key. The door now refuses
/// by name. Driven by real keys on a book opened through a fresh <see cref="CompanyStorage"/>, and the outcome is read
/// back off ANOTHER fresh store.
/// </summary>
public sealed class MemorandumPostDatedBareConvertTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ApexLbBareC_" + Guid.NewGuid().ToString("N"));
    private readonly string _name = "Lb BareC " + Guid.NewGuid().ToString("N")[..6];
    private readonly Guid _live, _postDated;
    private MainWindow? _w;

    public MemorandumPostDatedBareConvertTests()
    {
        var storage = new CompanyStorage(_dir);
        var vm = new MainWindowViewModel(storage) { NewCompanyName = _name };
        vm.CreateCompany();
        var c = vm.Company!;
        var d = c.BooksBeginFrom;
        DomainLedger L(string name, string group)
        {
            var l = new DomainLedger(Guid.NewGuid(), name, c.FindGroupByName(group)!.Id, Money.Zero, openingIsDebit: true);
            c.AddLedger(l);
            return l;
        }
        var rent = L("Office Rent", "Indirect Expenses");
        var till = L("Till Cash", "Cash-in-Hand");
        var memoType = c.FindVoucherTypeByName("Memorandum")!.Id;
        var svc = new LedgerService(c);
        Guid Memo(int day, decimal amount, bool postDated) =>
            svc.Post(new Voucher(Guid.NewGuid(), memoType, d.AddDays(day),
                new[]
                {
                    new EntryLine(rent.Id, Money.FromRupees(amount), DrCr.Debit),
                    new EntryLine(till.Id, Money.FromRupees(amount), DrCr.Credit),
                }.ToList(),
                narration: postDated ? "Next rent" : "Rent estimate", postDated: postDated)).Id;

        _live = Memo(4, 1_234.57m, postDated: false);
        _postDated = Memo(6, 100.01m, postDated: true);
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

    private Company Reload()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var s = new CompanyStorage(_dir);
        return s.Load(s.ListCompanies().Single(x => x.Name == _name));
    }

    /// <summary>Alt+G &gt; "Memorandum Register" &gt; Enter (the month-wise level).</summary>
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
        return vm;
    }

    /// <summary>The register, then Ctrl+J &gt; Post-Dated Vouchers (bounded walk).</summary>
    private MainWindowViewModel OpenPostDatedList()
    {
        var vm = OpenRegister();
        Key(PhysicalKey.J, RawInputModifiers.Control);
        var col = vm.Columns[vm.ActiveColumnIndex];
        for (var i = 0; i <= col.Items.Count && col.Selected?.Label != "Post-Dated Vouchers"; i++) Key(PhysicalKey.ArrowDown);
        if (col.Selected?.Label != "Post-Dated Vouchers") Assert.Fail("'Post-Dated Vouchers' was never highlighted.");
        Key(PhysicalKey.Enter);
        Assert.Equal(MemorandumRegisterView.PostDated, vm.Reports!.MemorandumView);
        return vm;
    }

    [AvaloniaFact]
    public void Bare_C_on_a_post_dated_memo_is_refused_by_name_and_the_memo_survives_marked()
    {
        var vm = OpenPostDatedList();
        var r = vm.Reports!;
        for (var i = 0; i < 4 && r.SelectedRow?.DrillVoucherId != _postDated; i++) Key(PhysicalKey.ArrowDown);
        Assert.Equal(_postDated, r.SelectedRow!.DrillVoucherId);

        Key(PhysicalKey.C);
        var chooserOpened = vm.IsConvertMemorandumOpen;
        // If the door is gone, drive the conversion all the way so the reload SHOWS the lost mark.
        if (chooserOpened) { Key(PhysicalKey.Enter); Key(PhysicalKey.Y); }

        Assert.False(chooserOpened, "bare C opened the convert chooser on a post-dated memorandum");
        Assert.Contains("post-dated", vm.Notice, StringComparison.Ordinal);

        var book = Reload();
        var memo = book.FindVoucher(_postDated);
        Assert.NotNull(memo);
        Assert.True(memo!.PostDated);
        Assert.Equal(VoucherBaseType.Memorandum, book.FindVoucherType(memo.TypeId)!.BaseType);
        Assert.DoesNotContain(book.Vouchers,
            v => book.FindVoucherType(v.TypeId)!.BaseType != VoucherBaseType.Memorandum);
    }

    [AvaloniaFact]
    public void Bare_C_on_an_unmarked_memo_still_opens_the_convert_chooser()
    {
        var vm = OpenRegister();
        // Month level -> the first month holding a memo -> its list (bounded).
        for (var i = 0; i < 20 && vm.Reports!.SelectedRow is not { DrillPeriod: not null }; i++) Key(PhysicalKey.ArrowDown);
        Key(PhysicalKey.Enter);
        var r = vm.Reports!;
        for (var i = 0; i < 4 && r.SelectedRow?.DrillVoucherId != _live; i++) Key(PhysicalKey.ArrowDown);
        Assert.Equal(_live, r.SelectedRow!.DrillVoucherId);
        Key(PhysicalKey.C);
        Assert.True(vm.IsConvertMemorandumOpen);
    }
}
