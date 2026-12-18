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
/// Wave 16 lb review R3 — a CANCELLED memorandum must never be converted into a real voucher (IV-473 promises it is
/// not). Ctrl+J &gt; Cancelled Vouchers puts cancelled memoranda on the register; bare C there is refused, and Enter
/// opens the read-only detail — but Ctrl+Enter (alter the highlighted voucher) opens ANY voucher in alteration, and on
/// a memorandum's alteration screen a voucher-type key, Ctrl+A and Y convert it. Driven by real keys; the book is
/// read back off a fresh <see cref="CompanyStorage"/>.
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

    [AvaloniaFact]
    public void A_cancelled_memo_opened_with_Ctrl_Enter_from_the_cancelled_list_is_not_converted()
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

        // Ctrl+Enter: alter the highlighted voucher. Then the conversion keys, answered Y if the question is asked.
        Key(PhysicalKey.Enter, RawInputModifiers.Control);
        var asked = false;
        if (vm.CurrentScreen == Screen.VoucherEntry && vm.VoucherEntry is { IsAltering: true })
        {
            Key(PhysicalKey.F7);
            Key(PhysicalKey.A, RawInputModifiers.Control);
            asked = vm.IsAcceptPromptOpen;
            if (asked) Key(PhysicalKey.Y);
        }

        var book = Reload();
        Assert.DoesNotContain(book.Vouchers,
            v => book.FindVoucherType(v.TypeId)!.BaseType != VoucherBaseType.Memorandum);
        var memo = book.FindVoucher(_mx);
        Assert.NotNull(memo);
        Assert.True(memo!.Cancelled);
        Assert.False(asked, "a conversion of a CANCELLED memorandum was put to the operator");
    }
}
