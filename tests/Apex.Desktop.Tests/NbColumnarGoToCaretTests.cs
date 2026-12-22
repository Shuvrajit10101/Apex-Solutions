using System;
using System.IO;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Reports;
using Apex.Ledger.Services;
using Apex.Desktop.Services;
using Apex.Desktop.ViewModels;
using Apex.Desktop.Views;
using Xunit;
using DomainLedger = Apex.Ledger.Domain.Ledger;

namespace Apex.Desktop.Tests;

/// <summary>
/// Wave 18 nb — <c>T2-220</c> (1), IV-556: on a Name of Account line of the Memorandum Register's Columnar options step
/// (F8), Alt+G then Esc used to leave the account box without the caret, so the letters typed next were lost until the
/// step was closed and reopened (wave 17 md review R4). Driven by real keys on a book opened through a fresh
/// <see cref="CompanyStorage"/>; the artefact is the realised account box's text and the account list it filters.
/// </summary>
public sealed class NbColumnarGoToCaretTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ApexNbColCaret_" + Guid.NewGuid().ToString("N"));
    private readonly string _name = "Nb ColCaret " + Guid.NewGuid().ToString("N")[..6];
    private MainWindow? _w;
    private bool _handled;

    public NbColumnarGoToCaretTests()
    {
        var storage = new CompanyStorage(_dir);
        var vm = new MainWindowViewModel(storage) { NewCompanyName = _name };
        vm.CreateCompany();
        var c = vm.Company!;
        DomainLedger L(string name, string group)
        {
            var l = new DomainLedger(Guid.NewGuid(), name, c.FindGroupByName(group)!.Id, Money.Zero, openingIsDebit: true);
            c.AddLedger(l);
            return l;
        }
        var travel = L("Travel", "Indirect Expenses");
        var petty = L("Petty Cash", "Cash-in-Hand");
        new LedgerService(c).Post(new Voucher(Guid.NewGuid(), c.FindVoucherTypeByName("Memorandum")!.Id,
            c.BooksBeginFrom.AddDays(8), new[]
            {
                new EntryLine(travel.Id, Money.FromRupees(2_499.99m), DrCr.Debit),
                new EntryLine(petty.Id, Money.FromRupees(2_499.99m), DrCr.Credit),
            }.ToList(), narration: "Trip float"));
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

    private void Key(PhysicalKey k, RawInputModifiers m = RawInputModifiers.None, int times = 1)
    {
        for (var i = 0; i < times; i++) { _handled = false; _w!.KeyPressQwerty(k, m); Pump(_w); }
    }

    /// <summary>Types as the platform does: the key first, and its character only if nothing handled the key.</summary>
    private void Type(string letters)
    {
        foreach (var ch in letters)
        {
            Key(Enum.Parse<PhysicalKey>(char.ToUpperInvariant(ch).ToString()));
            if (!_handled) { _w!.KeyTextInput(ch.ToString()); Pump(_w); }
        }
    }

    /// <summary>The register by Alt+G, F8, then down to Type of Column, Right twice (Group), Enter: the account line.</summary>
    private MainWindowViewModel OpenAccountLine()
    {
        var vm = new MainWindowViewModel(new CompanyStorage(_dir));
        _w = new MainWindow { DataContext = vm, Width = 1600, Height = 1000 };
        _w.AddHandler(InputElement.KeyDownEvent, (_, e) => _handled |= e.Handled,
            RoutingStrategies.Bubble | RoutingStrategies.Tunnel, handledEventsToo: true);
        _w.Show();
        vm.ShowCompanySelect();
        Pump(_w);
        vm.Menu.Single(m => m.Label == _name).Activate();
        Pump(_w);
        Key(PhysicalKey.G, RawInputModifiers.Alt);
        foreach (var ch in "Memorandum Register") { _w.KeyTextInput(ch.ToString()); Pump(_w); }
        Key(PhysicalKey.Enter);
        Assert.Equal(ReportKind.MemorandumRegister, vm.Reports!.Kind);

        Key(PhysicalKey.F8);
        Assert.True(vm.IsColumnarOptionsOpen);
        for (var i = 0; i < 8 && !vm.ColumnarOptions!.Lines.Last().Equals(vm.ColumnarOptions.Selected); i++)
            Key(PhysicalKey.ArrowDown);
        Key(PhysicalKey.ArrowRight, times: 2);          // automatic -> one column -> Group
        Key(PhysicalKey.Enter);
        Assert.True(vm.ColumnarOptions!.IsOnAccountLine);
        return vm;
    }

    private TextBox AccountBox() =>
        _w!.GetVisualDescendants().OfType<TextBox>().Single(b => b.Name == "ColumnarAccountBox");

    /// <summary>
    /// Alt+G over the account line, then Esc: Go To closes, the step is still up, the caret is back in the account box,
    /// and "cash" typed next reaches it and filters the list to Cash-in-Hand.
    /// <para>Mutation N9 (the Escape arm does not restore the caret) reddens it at the focused element.</para>
    /// </summary>
    [AvaloniaFact]
    public void Alt_G_then_Esc_over_the_account_line_puts_the_caret_back_in_the_account_box()
    {
        var vm = OpenAccountLine();
        Assert.Same(AccountBox(), _w!.FocusManager?.GetFocusedElement());

        Key(PhysicalKey.G, RawInputModifiers.Alt);
        Assert.True(vm.IsGoToOpen);
        Key(PhysicalKey.Escape);
        Assert.False(vm.IsGoToOpen);
        Assert.True(vm.IsColumnarOptionsOpen);
        Assert.Same(AccountBox(), _w.FocusManager?.GetFocusedElement());        // N9 reddens here

        Type("cash");
        Assert.Equal("cash", AccountBox().Text);
        Assert.Equal(new[] { "Cash-in-Hand" }, vm.ColumnarOptions!.Accounts.Select(a => a.Name));
    }

    /// <summary>The other way Go To closes — Alt+G pressed again — puts the caret back too.
    /// <para>Mutation N9b (the Alt+G arm does not restore the caret) reddens it.</para></summary>
    [AvaloniaFact]
    public void Alt_G_pressed_twice_over_the_account_line_puts_the_caret_back_in_the_account_box()
    {
        var vm = OpenAccountLine();
        Key(PhysicalKey.G, RawInputModifiers.Alt);
        Assert.True(vm.IsGoToOpen);
        Key(PhysicalKey.G, RawInputModifiers.Alt);
        Assert.False(vm.IsGoToOpen);
        Assert.Same(AccountBox(), _w!.FocusManager?.GetFocusedElement());

        Type("cash");
        Assert.Equal("cash", AccountBox().Text);
    }
}
