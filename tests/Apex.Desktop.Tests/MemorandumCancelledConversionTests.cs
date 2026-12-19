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
/// Wave 16 lb review 2 (IV-473) — a CANCELLED memorandum is never converted into a real voucher. Ctrl+J &gt;
/// Cancelled Vouchers puts cancelled memoranda on the register; bare C there is refused and Enter opens the read-only
/// detail, but Ctrl+Enter (on the row, or on that detail) opens the memo's ALTERATION screen, where a voucher-type key,
/// Ctrl+A and Y used to convert it: measured on 7714e05f, the cancelled 777.77 memo came back off a fresh store as a
/// live regular voucher. The type key now refuses by name (<c>VoucherEntryViewModel.SetMemorandumConvertTarget</c>)
/// and the engine refuses too (<c>LedgerService.ConvertToRegular</c>, pinned in Apex.Ledger.Tests). Driven by real
/// keys; the book is read back off a fresh <see cref="CompanyStorage"/>.
/// </summary>
public sealed class MemorandumCancelledConversionTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ApexLbCxConv_" + Guid.NewGuid().ToString("N"));
    private readonly string _name = "Lb CxConv " + Guid.NewGuid().ToString("N")[..6];
    private readonly Guid _mx;
    private MainWindow? _w;

    public MemorandumCancelledConversionTests()
    {
        var storage = new CompanyStorage(_dir);
        var vm = new MainWindowViewModel(storage) { NewCompanyName = _name };
        vm.CreateCompany();
        var c = vm.Company!;
        var d = c.BooksBeginFrom;
        var travel = new DomainLedger(Guid.NewGuid(), "Travel", c.FindGroupByName("Indirect Expenses")!.Id, Money.Zero, true);
        var till = new DomainLedger(Guid.NewGuid(), "Till Cash", c.FindGroupByName("Cash-in-Hand")!.Id, Money.Zero, true);
        c.AddLedger(travel);
        c.AddLedger(till);
        var svc = new LedgerService(c);
        _mx = svc.Post(new Voucher(Guid.NewGuid(), c.FindVoucherTypeByName("Memorandum")!.Id, d.AddDays(11),
            new[]
            {
                new EntryLine(travel.Id, Money.FromRupees(777.77m), DrCr.Debit),
                new EntryLine(till.Id, Money.FromRupees(777.77m), DrCr.Credit),
            }.ToList(), narration: "Dropped trip")).Id;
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

    private Company Reload()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var s = new CompanyStorage(_dir);
        return s.Load(s.ListCompanies().Single(x => x.Name == _name));
    }

    /// <summary>Alt+G &gt; Memorandum Register &gt; Ctrl+J &gt; Cancelled Vouchers (bounded walk), highlight the memo.</summary>
    private MainWindowViewModel OpenCancelledListOnTheMemo()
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

        Key(PhysicalKey.J, RawInputModifiers.Control);
        var col = vm.Columns[vm.ActiveColumnIndex];
        for (var i = 0; i <= col.Items.Count && col.Selected?.Label != "Cancelled Vouchers"; i++) Key(PhysicalKey.ArrowDown);
        if (col.Selected?.Label != "Cancelled Vouchers") Assert.Fail("'Cancelled Vouchers' was never highlighted.");
        Key(PhysicalKey.Enter);
        var r = vm.Reports!;
        Assert.Equal(MemorandumRegisterView.Cancelled, r.MemorandumView);
        for (var i = 0; i < 4 && r.SelectedRow?.DrillVoucherId != _mx; i++) Key(PhysicalKey.ArrowDown);
        Assert.Equal(_mx, r.SelectedRow!.DrillVoucherId);
        return vm;
    }

    /// <summary>On the memo's alteration screen: F7 (Journal) must be refused by name; then Ctrl+A, answering Y if a
    /// conversion question is put (so a regression SHOWS on the reloaded book). Asserts the book is untouched.</summary>
    private void TypeKeyIsRefusedAndTheBookKeepsTheCancelledMemo(MainWindowViewModel vm)
    {
        Assert.Equal(Screen.VoucherEntry, vm.CurrentScreen);
        Assert.True(vm.IsAlteringMemorandum, "Ctrl+Enter did not open the cancelled memo's alteration screen");

        Key(PhysicalKey.F7);
        var armed = vm.VoucherEntry!.IsConvertingMemorandum;
        var notice = vm.Notice;
        Key(PhysicalKey.A, RawInputModifiers.Control);
        var convertAsked = vm.IsAcceptPromptOpen
            && (vm.AcceptPromptText ?? string.Empty).StartsWith("Convert", StringComparison.Ordinal);
        if (convertAsked) Key(PhysicalKey.Y);
        else if (vm.IsAcceptPromptOpen) Key(PhysicalKey.N);

        Assert.False(armed, "F7 changed a CANCELLED memorandum's voucher type for conversion");
        Assert.Contains("cancelled memorandum is not converted", notice, StringComparison.Ordinal);
        Assert.False(convertAsked, "a conversion of a CANCELLED memorandum was put to the operator");

        var book = Reload();
        var memo = book.FindVoucher(_mx);
        Assert.NotNull(memo);
        Assert.True(memo!.Cancelled);
        Assert.Equal(VoucherBaseType.Memorandum, book.FindVoucherType(memo.TypeId)!.BaseType);
        Assert.Equal(777.77m, memo.TotalDebit.Amount);
        Assert.DoesNotContain(book.Vouchers,
            v => book.FindVoucherType(v.TypeId)!.BaseType != VoucherBaseType.Memorandum);
        Assert.DoesNotContain(book.VoucherEditLog, e => e.Verb == VoucherEditVerb.ConvertMemorandum);
    }

    [AvaloniaFact]
    public void Ctrl_Enter_on_the_cancelled_list_row_then_a_type_key_does_not_convert_the_memo()
    {
        var vm = OpenCancelledListOnTheMemo();
        Key(PhysicalKey.Enter, RawInputModifiers.Control);
        TypeKeyIsRefusedAndTheBookKeepsTheCancelledMemo(vm);
    }

    [AvaloniaFact]
    public void Ctrl_Enter_on_the_read_only_detail_Enter_opens_then_a_type_key_does_not_convert_the_memo()
    {
        var vm = OpenCancelledListOnTheMemo();
        Key(PhysicalKey.Enter);
        Assert.Equal(Screen.VoucherDetail, vm.CurrentScreen);   // IV-473: Enter opens the read-only detail
        Key(PhysicalKey.Enter, RawInputModifiers.Control);
        TypeKeyIsRefusedAndTheBookKeepsTheCancelledMemo(vm);
    }
}
