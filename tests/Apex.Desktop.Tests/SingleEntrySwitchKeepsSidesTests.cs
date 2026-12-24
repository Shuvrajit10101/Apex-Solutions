using System;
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
using DomainLedger = Apex.Ledger.Domain.Ledger;
using Path = System.IO.Path;
using Xunit;

namespace Apex.Desktop.Tests;

/// <summary>
/// <b>T2-234 (wave 20, track qb; census 5.12; IV-628)</b>: Ctrl+H from the Dr/Cr grid to Single Entry changes no side on
/// Payment, Receipt or Contra. Every voucher is keyed on the realised window (the voucher F-key, Ctrl+H, the ledger and
/// Dr/Cr pickers by Enter and arrows, the amount typed, Ctrl+A) and read back off a book reloaded through a fresh
/// <see cref="CompanyStorage"/>: the posted sides, and the Day Book row and its drill.
/// </summary>
public sealed class SingleEntrySwitchKeepsSidesTests : IDisposable
{
    private const string BookName = "Single Entry Sides Co";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ApexSeSides_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static void Pump(Window w) { w.UpdateLayout(); Dispatcher.UIThread.RunJobs(); w.UpdateLayout(); }

    private static void Key(Window w, PhysicalKey k, RawInputModifiers m = RawInputModifiers.None)
    { w.KeyPressQwerty(k, m); Pump(w); }

    /// <summary>A saved book with the ledgers, opened on the realised window through a fresh store, at the Gateway.</summary>
    private (MainWindow W, MainWindowViewModel Vm) Open()
    {
        var storage = new CompanyStorage(_dir);
        var seed = new MainWindowViewModel(storage) { NewCompanyName = BookName };
        seed.CreateCompany();
        var c = seed.Company!;
        foreach (var (ledger, group) in new[]
                 {
                     ("Petty Cash", "Cash-in-Hand"), ("Office Cash", "Cash-in-Hand"),
                     ("Travel Expenses", "Indirect Expenses"), ("Commission Earned", "Indirect Incomes"),
                 })
            c.AddLedger(new DomainLedger(Guid.NewGuid(), ledger, c.FindGroupByName(group)!.Id, Money.Zero, true));
        storage.Save(c);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

        var vm = new MainWindowViewModel(new CompanyStorage(_dir));
        var w = new MainWindow { DataContext = vm, Width = 1920, Height = 1080 };
        w.Show();
        vm.ShowCompanySelect();
        Pump(w);
        vm.Menu.Single(m => m.Label == BookName).Activate();
        Pump(w);
        return (w, vm);
    }

    private Company Reload()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var fresh = new CompanyStorage(_dir);
        return fresh.Load(fresh.ListCompanies().Single(e => e.Name == BookName));
    }

    /// <summary>Picks <paramref name="index"/> on a realised picker by Enter, arrow presses and Enter.</summary>
    private static void PickByKeys(Window w, ComboBox picker, int index)
    {
        Assert.InRange(index, 0, 60);
        Assert.True(picker.Focus(), "the picker took no focus");
        Pump(w);
        Key(w, PhysicalKey.Enter);
        var steps = index - picker.SelectedIndex;   // the open list highlights the current item (-1: nothing yet)
        for (var i = 0; i < Math.Abs(steps); i++) Key(w, steps > 0 ? PhysicalKey.ArrowDown : PhysicalKey.ArrowUp);
        Key(w, PhysicalKey.Enter);
        Assert.Equal(index, picker.SelectedIndex);
    }

    /// <summary>Keys one line of the Dr/Cr grid: the side, the ledger, the amount.</summary>
    private static void KeyLine(Window w, VoucherLineViewModel line, DrCr side, string ledger, string amount)
    {
        var pickers = w.GetVisualDescendants().OfType<ComboBox>()
            .Where(b => b.IsEffectivelyVisible && ReferenceEquals(b.DataContext, line)).ToList();
        PickByKeys(w, pickers.Single(b => ReferenceEquals(b.ItemsSource, line.Sides)), line.Sides.ToList().IndexOf(side));
        PickByKeys(w, pickers.Single(b => ReferenceEquals(b.ItemsSource, line.Ledgers)),
            line.Ledgers.ToList().FindIndex(l => l.Name == ledger));
        if (amount.Length == 0) return;
        var box = w.GetVisualDescendants().OfType<TextBox>().First(b =>
            b.IsEffectivelyVisible && ReferenceEquals(b.DataContext, line) && b.PlaceholderText == "0.00");
        Assert.True(box.Focus());
        Pump(w);
        box.SelectAll();
        foreach (var ch in amount) { w.KeyTextInput(ch.ToString()); Pump(w); }
        Assert.Equal((side, ledger, amount), (line.Side, line.SelectedLedger!.Name, line.AmountText));
    }

    private static string Sides(VoucherEntryViewModel e) =>
        string.Join(", ", e.Lines.Select(l => $"{l.SelectedLedger?.Name} {(l.Side == DrCr.Debit ? "Dr" : "Cr")} {l.AmountText}"));

    /// <summary>The one posted voucher's legs, sorted, off the reloaded book; and that the Day Book's drill of it says the same.</summary>
    private string[] PostedLegs()
    {
        var book = Reload();
        var v = Assert.Single(book.Vouchers);
        var legs = v.Lines.Select(l => $"{book.FindLedger(l.LedgerId)!.Name} {(l.Side == DrCr.Debit ? "Dr" : "Cr")} {l.Amount.Amount:0.00}")
            .OrderBy(x => x, StringComparer.Ordinal).ToArray();

        var vm = new MainWindowViewModel(new CompanyStorage(_dir));
        var w = new MainWindow { DataContext = vm, Width = 1920, Height = 1080 };
        try
        {
            w.Show();
            vm.ShowCompanySelect();
            Pump(w);
            vm.Menu.Single(m => m.Label == BookName).Activate();
            Pump(w);
            vm.OpenReport(ReportKind.DayBook);
            Pump(w);
            for (var i = 0; i < 10 && vm.Reports!.SelectedRow?.DrillVoucherId != v.Id; i++) Key(w, PhysicalKey.ArrowDown);
            Key(w, PhysicalKey.Enter);
            Assert.True(vm.VoucherDetail is not null, $"the Day Book row did not drill (screen {vm.CurrentScreen})");
            foreach (var l in v.Lines)
            {
                var row = vm.VoucherDetail!.Rows.Single(r => r.Particulars.Contains(book.FindLedger(l.LedgerId)!.Name, StringComparison.Ordinal));
                Assert.Equal(l.Side == DrCr.Debit, !string.IsNullOrWhiteSpace(row.Debit));
                Assert.Equal(l.Side == DrCr.Credit, !string.IsNullOrWhiteSpace(row.Credit));
            }
        }
        finally { w.Close(); }
        return legs;
    }

    /// <summary>
    /// Keyed on the grid in the order that puts the particular first, then Ctrl+H to Single Entry: the Account is the cash
    /// ledger, no side has moved, and Ctrl+A posts what was keyed. Before the fix line 0 was stamped as the Account, so the
    /// Payment read Travel Cr / Petty Cash Dr: cash up on a payment.
    /// </summary>
    [AvaloniaTheory]
    [InlineData(PhysicalKey.F5, "Travel Expenses", DrCr.Debit, "Petty Cash", DrCr.Credit)]       // Payment: Account is Cr
    [InlineData(PhysicalKey.F6, "Commission Earned", DrCr.Credit, "Petty Cash", DrCr.Debit)]     // Receipt: Account is Dr
    [InlineData(PhysicalKey.F4, "Office Cash", DrCr.Credit, "Petty Cash", DrCr.Debit)]           // Contra: Account is Dr
    public void Ctrl_H_to_single_entry_reverses_no_side_of_a_fresh_voucher(
        PhysicalKey type, string particular, DrCr particularSide, string account, DrCr accountSide)
    {
        var (w, vm) = Open();
        try
        {
            Key(w, type);
            var e = vm.VoucherEntry!;
            Assert.True(e.IsSingleEntry);
            Key(w, PhysicalKey.H, RawInputModifiers.Control);
            Assert.True(e.ShowPlainDrCrGrid);
            KeyLine(w, e.Lines[0], particularSide, particular, "2000.01");
            KeyLine(w, e.Lines[1], accountSide, account, "2000.01");

            Key(w, PhysicalKey.H, RawInputModifiers.Control);
            Assert.True(e.IsSingleEntry);
            Assert.Equal(account, e.SingleEntryAccount?.Name);
            Assert.Equal(particularSide, e.Lines.Single(l => l.SelectedLedger?.Name == particular).Side);
            Key(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.True(vm.Company!.Vouchers.Count == 1, "not accepted: " + e.Message);
        }
        finally { w.Close(); }

        string Leg(string ledger, DrCr side) => $"{ledger} {(side == DrCr.Debit ? "Dr" : "Cr")} 2000.01";
        Assert.Equal(new[] { Leg(particular, particularSide), Leg(account, accountSide) }.OrderBy(x => x, StringComparer.Ordinal),
            PostedLegs());
    }

    /// <summary>Two cash lines on a Payment: there is no single Account. Ctrl+H shows Single Entry with nothing moved and says
    /// why; Ctrl+A is refused by name and posts nothing; Ctrl+H back takes the sentence away and Ctrl+A posts the keyed sides.</summary>
    [AvaloniaFact]
    public void A_payment_with_two_cash_lines_is_refused_from_single_entry_by_name_and_posts_from_the_grid()
    {
        var (w, vm) = Open();
        try
        {
            Key(w, PhysicalKey.F5);
            var e = vm.VoucherEntry!;
            Key(w, PhysicalKey.H, RawInputModifiers.Control);
            KeyLine(w, e.Lines[0], DrCr.Debit, "Travel Expenses", "3000.02");
            KeyLine(w, e.Lines[1], DrCr.Credit, "Petty Cash", "1000.01");
            e.AddLine(DrCr.Credit);   // the "+ Add line" button
            Pump(w);
            KeyLine(w, e.Lines[2], DrCr.Credit, "Office Cash", "2000.01");
            var keyed = Sides(e);

            Key(w, PhysicalKey.H, RawInputModifiers.Control);
            Assert.True(e.IsSingleEntry);
            Assert.Equal(keyed, Sides(e));
            Assert.Contains("more than one line on that side", e.Message);
            Assert.False(e.CanAccept);
            Key(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.Empty(vm.Company!.Vouchers);
            Assert.Contains("No side was changed", e.Message);

            Key(w, PhysicalKey.H, RawInputModifiers.Control);
            Assert.Equal(keyed, Sides(e));
            Assert.Null(e.Message);
            Key(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.True(vm.Company!.Vouchers.Count == 1, "not accepted: " + e.Message);
        }
        finally { w.Close(); }
        Assert.Equal(["Office Cash Cr 2000.01", "Petty Cash Cr 1000.01", "Travel Expenses Dr 3000.02"], PostedLegs());
    }

    /// <summary>Only the expense is keyed when Ctrl+H is pressed: it stays a particular (Dr) and the Account is the blank
    /// still to be picked, with its polarity stamped. Before the fix Travel became the Account.</summary>
    [AvaloniaFact]
    public void A_payment_with_only_its_expense_keyed_keeps_it_a_particular_and_leaves_the_account_to_pick()
    {
        var (w, vm) = Open();
        try
        {
            Key(w, PhysicalKey.F5);
            var e = vm.VoucherEntry!;
            Key(w, PhysicalKey.H, RawInputModifiers.Control);
            KeyLine(w, e.Lines[0], DrCr.Debit, "Travel Expenses", "750.03");
            Key(w, PhysicalKey.H, RawInputModifiers.Control);
            Assert.True(e.IsSingleEntry);
            Assert.Null(e.SingleEntryAccount);
            Assert.Equal(DrCr.Credit, e.Lines[0].Side);

            var account = w.GetVisualDescendants().OfType<ComboBox>().Single(b =>
                b.IsEffectivelyVisible && b.PlaceholderText == "Select cash / bank ledger…");
            PickByKeys(w, account, e.Ledgers.ToList().FindIndex(l => l.Name == "Petty Cash"));
            Key(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.True(vm.Company!.Vouchers.Count == 1, "not accepted: " + e.Message);
        }
        finally { w.Close(); }
        Assert.Equal(["Petty Cash Cr 750.03", "Travel Expenses Dr 750.03"], PostedLegs());
    }

    /// <summary>A posted Single Entry Payment, re-opened (Day Book, Ctrl+Enter), switched to the grid and given a second
    /// cash line: Ctrl+H back to Single Entry moves no side and Ctrl+A is refused by name; from the grid it is altered as
    /// keyed. Before the fix the second cash line became a debit.</summary>
    [AvaloniaFact]
    public void Altering_a_single_entry_payment_never_reverses_a_second_cash_line()
    {
        var (w, vm) = Open();
        try
        {
            Key(w, PhysicalKey.F5);
            var e = vm.VoucherEntry!;
            Key(w, PhysicalKey.H, RawInputModifiers.Control);
            KeyLine(w, e.Lines[0], DrCr.Credit, "Petty Cash", "900.07");
            KeyLine(w, e.Lines[1], DrCr.Debit, "Travel Expenses", "900.07");
            Key(w, PhysicalKey.A, RawInputModifiers.Control);
            var id = Assert.Single(vm.Company!.Vouchers).Id;

            vm.OpenReport(ReportKind.DayBook);
            Pump(w);
            for (var i = 0; i < 10 && vm.Reports!.SelectedRow?.DrillVoucherId != id; i++) Key(w, PhysicalKey.ArrowDown);
            Key(w, PhysicalKey.Enter, RawInputModifiers.Control);
            e = vm.VoucherEntry!;
            Assert.Equal(id, e.AlteringVoucherId);
            Assert.True(e.IsSingleEntry);
            Key(w, PhysicalKey.H, RawInputModifiers.Control);
            e.AddLine(DrCr.Credit);   // the "+ Add line" button
            Pump(w);
            KeyLine(w, e.Lines[0], DrCr.Credit, "Petty Cash", "400.03");
            KeyLine(w, e.Lines[2], DrCr.Credit, "Office Cash", "500.04");
            var keyed = Sides(e);

            Key(w, PhysicalKey.H, RawInputModifiers.Control);
            Assert.True(e.IsSingleEntry);
            Assert.Equal(keyed, Sides(e));
            Key(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.Contains("No side was changed", e.Message);
            Assert.Equal(2, vm.Company!.FindVoucher(id)!.Lines.Count);

            Key(w, PhysicalKey.H, RawInputModifiers.Control);
            Assert.Equal(keyed, Sides(e));
            Key(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.True(vm.Company!.FindVoucher(id)!.Lines.Count == 3, "not altered: " + e.Message);
        }
        finally { w.Close(); }
        Assert.Equal(["Office Cash Cr 500.04", "Petty Cash Cr 400.03", "Travel Expenses Dr 900.07"], PostedLegs());
    }

    /// <summary>An untouched fresh screen still takes the documented polarity on every switch: Payment Cr/Dr, Receipt and
    /// Contra Dr/Cr, and a round trip leaves nothing behind that reads as keyed.</summary>
    [AvaloniaTheory]
    [InlineData(PhysicalKey.F5, DrCr.Credit)]
    [InlineData(PhysicalKey.F6, DrCr.Debit)]
    [InlineData(PhysicalKey.F4, DrCr.Debit)]
    public void An_empty_grid_still_takes_the_account_and_particulars_polarity(PhysicalKey type, DrCr accountSide)
    {
        var (w, vm) = Open();
        try
        {
            Key(w, type);
            var e = vm.VoucherEntry!;
            Key(w, PhysicalKey.H, RawInputModifiers.Control);
            // Turn the empty grid's sides over by hand, so the stamp has something to do.
            foreach (var l in e.Lines) l.Side = l.Side == DrCr.Debit ? DrCr.Credit : DrCr.Debit;
            Key(w, PhysicalKey.H, RawInputModifiers.Control);
            Assert.True(e.IsSingleEntry);
            Assert.Equal([accountSide, e.SingleEntryParticularsSide], e.Lines.Select(l => l.Side));
            Assert.All(e.Lines.Skip(1), l => Assert.True(l.IsBlank));
            Assert.Null(e.Message);
        }
        finally { w.Close(); }
    }
}
