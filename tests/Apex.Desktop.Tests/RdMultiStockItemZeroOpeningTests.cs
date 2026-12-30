using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Services;
using Apex.Desktop.Services;
using Apex.Desktop.ViewModels;
using Apex.Desktop.Views;
using Xunit;

namespace Apex.Desktop.Tests;

/// <summary>
/// <b>T2-253 (census row 3.3): Alt+B (Zero Opening Balance) on Multi Stock Item Alteration.</b>
///
/// <para><b>Fidelity (R7, ruling 14).</b> <c>help.tallysolutions.com/stock-items-faq/</c>, last updated
/// 2026-10-23, opened by content on 2026-12-26, entry <i>"How to remove the opening balances of all stock
/// items?"</i>: open the Multi Alter screen from the Chart of Accounts with Alt+H, select <i>All Items</i>, press
/// Alt+B, which the page labels <i>"(Zero Opening Balance)"</i>, and accept the screen; <i>"The opening balances
/// of all Stock Items will get removed."</i> Until this slice the chord answered on the multi LEDGER grid
/// only.</para>
///
/// <para><b>What is read.</b> The stock items' opening balances on the book reloaded through a fresh
/// <see cref="CompanyStorage"/>, before the chord, after the chord (staged, nothing written), and after Ctrl+A.
/// The route is keys through the real window: Chart of Accounts, Alt+H, arrows and Enter to <i>Multi Stock Item
/// Alteration</i>, Alt+B, Ctrl+A.</para>
/// </summary>
public sealed class RdMultiStockItemZeroOpeningTests
{
    private static (MainWindow Window, MainWindowViewModel Vm, CompanyStorage Storage, string Dir) NewCompany(string name)
    {
        var dir = Path.Combine(Path.GetTempPath(), "ApexRdZeroOpening_" + Guid.NewGuid().ToString("N"));
        var storage = new CompanyStorage(dir);
        var vm = new MainWindowViewModel(storage);
        var window = new MainWindow { DataContext = vm, Width = 1366, Height = 768 };
        window.Show();

        vm.NewCompanyName = name;
        vm.CreateCompany();
        Assert.Equal(Screen.Gateway, vm.CurrentScreen);
        Pump(window);
        return (window, vm, storage, dir);
    }

    private static void Pump(MainWindow w)
    {
        w.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        w.UpdateLayout();
    }

    private static void Key(MainWindow window, PhysicalKey key, RawInputModifiers mods = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, mods);
        Pump(window);
    }

    private static void Close(MainWindow window, string dir)
    {
        window.Close();
        try
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static IEnumerable<Visual> Descendants(Visual v)
    {
        foreach (var c in v.GetVisualChildren())
        {
            yield return c;
            foreach (var g in Descendants(c)) yield return g;
        }
    }

    /// <summary>"item=quantity@value" per opening allocation of the RELOADED book, sorted.</summary>
    private static string[] ReloadedOpenings(string dir, string companyName)
    {
        var fresh = new CompanyStorage(dir);
        var c = fresh.Load(fresh.ListCompanies().Single(e => e.Name == companyName));
        return c.StockOpeningBalances
            .Select(b => $"{c.FindStockItem(b.StockItemId)!.Name}={b.Quantity:0}@{b.Value.Amount:0}")
            .OrderBy(s => s, StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>
    /// Three stock items in two groups: Widget (10 at 50) and Gadget (5 at 20) carry opening stock, Bare carries
    /// none. Saved, so the reloaded book has something to lose.
    /// </summary>
    private static void SeedItems(MainWindowViewModel vm, CompanyStorage storage)
    {
        var c = vm.Company!;
        var inv = new InventoryService(c);
        var unit = inv.CreateSimpleUnit("Nos", "Numbers");
        var primary = c.FindStockGroupByName("Primary") ?? inv.CreateStockGroup("Primary");
        var spares = inv.CreateStockGroup("Spares");
        var widget = inv.CreateStockItem("Widget", primary.Id, unit.Id);
        var gadget = inv.CreateStockItem("Gadget", spares.Id, unit.Id);
        inv.CreateStockItem("Bare", primary.Id, unit.Id);
        inv.AddOpeningBalance(widget.Id, c.MainLocation!.Id, 10m, Money.FromRupees(50m));
        inv.AddOpeningBalance(gadget.Id, c.MainLocation!.Id, 5m, Money.FromRupees(20m));
        storage.Save(c);
    }

    /// <summary>Chart of Accounts, Alt+H, arrows to <i>Multi Stock Item Alteration</i>, Enter. Keys only, bounded.</summary>
    private static MultiMasterCreateViewModel OpenMultiStockItemAlteration(MainWindow window, MainWindowViewModel vm)
    {
        vm.ShowGateway();
        Pump(window);
        var rows = vm.Columns[vm.ActiveColumnIndex].Items.Count + 2;
        for (var i = 0; i < rows && vm.Columns[vm.ActiveColumnIndex].Selected?.Label != "Chart of Accounts"; i++)
            Key(window, PhysicalKey.ArrowDown);
        Assert.Equal("Chart of Accounts", vm.Columns[vm.ActiveColumnIndex].Selected?.Label);
        Key(window, PhysicalKey.Enter);
        Assert.True(vm.IsChartOfAccountsScreen);

        Key(window, PhysicalKey.H, RawInputModifiers.Alt);
        Assert.Equal(Screen.MultiMastersMenu, vm.CurrentScreen);

        for (var i = 0; i < vm.Menu.Count + 2 && vm.Menu[vm.SelectedIndex].Label != "Multi Stock Item Alteration"; i++)
            Key(window, PhysicalKey.ArrowDown);
        Assert.Equal("Multi Stock Item Alteration", vm.Menu[vm.SelectedIndex].Label);
        Key(window, PhysicalKey.Enter);

        Assert.Equal(Screen.MultiMasterCreate, vm.CurrentScreen);
        var grid = vm.MultiMasterCreate!;
        Assert.True(grid.IsAltering);
        Assert.Equal(MultiMasterKind.StockItem, grid.Kind);
        return grid;
    }

    // ======================================================================= the vendor's recipe

    /// <summary>
    /// The vendor's recipe by keys. Alt+B stages the removal and writes nothing; Ctrl+A removes the opening
    /// balance of every stock item on the <i>All Items</i> grid, and the reloaded book carries none. The items
    /// themselves, their names and their groups are untouched.
    /// </summary>
    [AvaloniaFact]
    public void AltB_then_CtrlA_removes_every_stock_items_opening_balance_on_the_reloaded_book()
    {
        const string company = "Rd Zero Opening Co";
        var (window, vm, storage, dir) = NewCompany(company);
        try
        {
            SeedItems(vm, storage);
            Assert.Equal(new[] { "Gadget=5@100", "Widget=10@500" }, ReloadedOpenings(dir, company));

            var grid = OpenMultiStockItemAlteration(window, vm);
            Assert.Equal(new[] { "Bare", "Gadget", "Widget" }, grid.Rows.Select(r => r.Name).OrderBy(n => n).ToArray());

            // The pointer affordance beside the chord is on screen and says what the chord does.
            var button = Descendants(window).OfType<Button>().Single(b => b.Name == "MultiMasterZeroOpeningButton");
            Assert.True(button.IsEffectivelyVisible);
            Assert.Equal("Zero Opening Balance (Alt+B)", button.Content);

            Key(window, PhysicalKey.B, RawInputModifiers.Alt);

            Assert.False(grid.MessageIsError, grid.Message);
            Assert.Equal("Opening balance will be removed from 2 stock items — press Ctrl+A to apply.", grid.Message);
            // Staged only: nothing written, in memory or on disk.
            Assert.Equal(2, vm.Company!.StockOpeningBalances.Count);
            Assert.Equal(new[] { "Gadget=5@100", "Widget=10@500" }, ReloadedOpenings(dir, company));

            Key(window, PhysicalKey.A, RawInputModifiers.Control);

            Assert.False(grid.MessageIsError, grid.Message);
            Assert.Equal("Opening balance removed from 2 stock items.", grid.Message);
            Assert.Empty(ReloadedOpenings(dir, company));

            var reloaded = new CompanyStorage(dir);
            var c = reloaded.Load(reloaded.ListCompanies().Single(e => e.Name == company));
            Assert.Equal(
                new[] { "Bare/Primary", "Gadget/Spares", "Widget/Primary" },
                c.StockItems.Select(i => $"{i.Name}/{c.FindStockGroup(i.StockGroupId)!.Name}").OrderBy(s => s).ToArray());
            Assert.Equal(0m, new InventoryService(c).OpeningValueOf(c.StockItems.Single(i => i.Name == "Widget").Id).Amount);
        }
        finally { Close(window, dir); }
    }

    /// <summary>
    /// Ctrl+A without Alt+B removes nothing: an alteration that only renames an item leaves every opening
    /// balance where it was. This is the half that a grid which zeroed on every accept would fail.
    /// </summary>
    [AvaloniaFact]
    public void CtrlA_without_AltB_leaves_the_opening_balances_alone()
    {
        const string company = "Rd Zero Opening Unpressed Co";
        var (window, vm, storage, dir) = NewCompany(company);
        try
        {
            SeedItems(vm, storage);
            var grid = OpenMultiStockItemAlteration(window, vm);

            grid.Rows.Single(r => r.Name == "Bare").Name = "Bare Renamed";
            Key(window, PhysicalKey.A, RawInputModifiers.Control);

            Assert.False(grid.MessageIsError, grid.Message);
            Assert.Equal("1 stock item altered.", grid.Message);
            Assert.Equal(new[] { "Gadget=5@100", "Widget=10@500" }, ReloadedOpenings(dir, company));
        }
        finally { Close(window, dir); }
    }

    /// <summary>
    /// The chord acts on the items the grid lists. With the header's <i>Under</i> narrowed to one stock group,
    /// only that group's items lose their opening balance; and choosing another <i>Under</i> after Alt+B drops
    /// the staged removal, so a later Ctrl+A over the new list removes nothing.
    /// </summary>
    [AvaloniaFact]
    public void AltB_acts_on_the_listed_items_only_and_a_reload_drops_the_stage()
    {
        const string company = "Rd Zero Opening Scope Co";
        var (window, vm, storage, dir) = NewCompany(company);
        try
        {
            SeedItems(vm, storage);
            var grid = OpenMultiStockItemAlteration(window, vm);

            // Stage over All Items, then narrow: the stage is gone and nothing is removed.
            Key(window, PhysicalKey.B, RawInputModifiers.Alt);
            Assert.True(grid.IsStockOpeningRemovalStaged);
            grid.SelectedUnderGroup = grid.UnderGroupOptions.Single(o => o.Parent?.Name == "Spares");
            Pump(window);
            Assert.False(grid.IsStockOpeningRemovalStaged);
            Assert.Equal(new[] { "Gadget" }, grid.Rows.Select(r => r.Name).ToArray());
            Key(window, PhysicalKey.A, RawInputModifiers.Control);
            Assert.Equal(new[] { "Gadget=5@100", "Widget=10@500" }, ReloadedOpenings(dir, company));

            // Stage over the narrowed list and accept: Gadget only.
            Key(window, PhysicalKey.B, RawInputModifiers.Alt);
            Assert.Equal("Opening balance will be removed from 1 stock item — press Ctrl+A to apply.", grid.Message);
            Key(window, PhysicalKey.A, RawInputModifiers.Control);
            Assert.Equal(new[] { "Widget=10@500" }, ReloadedOpenings(dir, company));
        }
        finally { Close(window, dir); }
    }

    /// <summary>
    /// The chord stays off the Multi Stock Item CREATION grid: Alt+B there stages nothing and the pointer
    /// affordance is not on screen.
    /// </summary>
    [AvaloniaFact]
    public void AltB_is_not_offered_on_the_creation_grid()
    {
        const string company = "Rd Zero Opening Create Co";
        var (window, vm, storage, dir) = NewCompany(company);
        try
        {
            SeedItems(vm, storage);
            vm.ShowMultiStockItemCreate();
            Pump(window);
            var grid = vm.MultiMasterCreate!;
            Assert.False(grid.IsAltering);

            var button = Descendants(window).OfType<Button>().Single(b => b.Name == "MultiMasterZeroOpeningButton");
            Assert.False(button.IsEffectivelyVisible);

            Key(window, PhysicalKey.B, RawInputModifiers.Alt);
            Assert.False(grid.IsStockOpeningRemovalStaged);
            Assert.Equal(new[] { "Gadget=5@100", "Widget=10@500" }, ReloadedOpenings(dir, company));
        }
        finally { Close(window, dir); }
    }
}
