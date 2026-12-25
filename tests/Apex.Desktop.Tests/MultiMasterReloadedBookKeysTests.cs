using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Apex.Desktop.ViewModels;
using Apex.Desktop.Views;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Services;
using DomainLedger = Apex.Ledger.Domain.Ledger;

namespace Apex.Desktop.Tests;

/// <summary>
/// Census 2.12 (wave 20 qd): the row's three named gaps, each proved by keys on a book read back from SQLite. (a) Multi
/// Alter exists, (b) every built family runs both verbs, (c) Alt+H on the Chart of Accounts is the door. Plus the
/// family this wave adds, Cost Category (IV-648), and the two tickets that guarded the row: T2-77 (an omitted alias
/// erases it) and T2-80 (Multi Alter, families, Alt+H).
///
/// <para>Vendor: help.tallysolutions.com/tally-prime/charts-of-accounts-tally/, read by content 2026-12-24 — <i>"press
/// Alt+H (Multi-Masters) &gt; Multi Create"</i>, <i>"Multi Alter"</i>, <i>"Similarly, you can alter other masters such
/// as stock items, groups, employees, and so on"</i>. Employees are out of scope (ruling 30).</para>
/// </summary>
public sealed class MultiMasterReloadedBookKeysTests
{
    private static void Seed(Company c)
    {
        var debtors = c.FindGroupByName("Sundry Debtors")!.Id;
        c.AddLedger(new DomainLedger(Guid.NewGuid(), "Old Ledger", debtors, Money.FromRupees(101.01m), true));
        new GroupService(c).CreateGroup("Old Group", debtors, "OG");
        var inventory = new InventoryService(c);
        var unit = inventory.CreateSimpleUnit("nos", "Numbers");
        inventory.CreateStockItem("Old Item", inventory.CreateStockGroup("Goods").Id, unit.Id);
        inventory.CreateGodown("Old Godown", null, "OGD");
        c.AddCostCategory(new CostCategory(Guid.NewGuid(), "Old Category", true, true) { Alias = "OCAT" });
        c.AddCostCentre(new CostCentre(Guid.NewGuid(), "Old Centre",
            c.CostCategories.Single(x => x.IsPredefined).Id, null, "OCEN"));
    }

    /// <summary>Id, name and alias of every master of one family, off the book.</summary>
    private static Dictionary<Guid, (string Name, string? Alias)> Masters(Company c, string family) => family switch
    {
        "Ledger" => c.Ledgers.ToDictionary(x => x.Id, x => (x.Name, x.Alias)),
        "Group" => c.Groups.ToDictionary(x => x.Id, x => (x.Name, x.Alias)),
        "Stock Item" => c.StockItems.ToDictionary(x => x.Id, x => (x.Name, x.Alias)),
        "Godown" => c.Godowns.ToDictionary(x => x.Id, x => (x.Name, x.Alias)),
        "Cost Category" => c.CostCategories.ToDictionary(x => x.Id, x => (x.Name, x.Alias)),
        _ => c.CostCentres.ToDictionary(x => x.Id, x => (x.Name, x.Alias)),
    };

    private static void OpenGrid(MainWindow w, MainWindowViewModel vm, string title)
    {
        QdMasterBook.OpenChart(w, vm);
        KdKeys.Press(w, PhysicalKey.H, RawInputModifiers.Alt);
        Assert.Equal(Screen.MultiMastersMenu, vm.CurrentScreen);
        KdKeys.ArrowToAndEnter(w, vm, title);
        Assert.Equal(Screen.MultiMasterCreate, vm.CurrentScreen);
        Assert.Contains(title, QdMasterBook.Texts(w));
    }

    /// <summary>The realised controls of one grid row.</summary>
    private static Control RowOf(MainWindow w, int index)
    {
        KdKeys.Pump(w);
        return QdMasterBook.Named<ItemsControl>(w, "MultiMasterRows").ContainerFromIndex(index)!;
    }

    /// <summary>Focus the box and press Spacebar: a CheckBox toggles when the key comes back up.</summary>
    private static void SpaceOn(MainWindow w, CheckBox box)
    {
        Assert.True(box.Focus());
        KdKeys.Press(w, PhysicalKey.Space);
        w.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
        KdKeys.Pump(w);
    }

    private static TextBox NameBox(MainWindow w, int index) =>
        RowOf(w, index).GetVisualDescendants().OfType<TextBox>().First(b => b.IsEffectivelyVisible);

    [AvaloniaTheory]
    [InlineData("Ledger", "Old Ledger")]
    [InlineData("Group", "Old Group")]
    [InlineData("Stock Item", "Old Item")]
    [InlineData("Godown", "Old Godown")]
    [InlineData("Cost Category", "Old Category")]
    [InlineData("Cost Centre", "Old Centre")]
    public void AltH_Multi_Alter_renames_the_original_master_and_keeps_its_alias(string family, string old)
    {
        using var book = new QdMasterBook("Qd Multi Alter Co", Seed);
        var before = Masters(book.Reload(), family);
        var id = before.Single(m => m.Value.Name == old).Key;
        var (w, vm) = book.Open();
        try
        {
            OpenGrid(w, vm, $"Multi {family} Alteration");
            var grid = vm.MultiMasterCreate!;
            var index = grid.Rows.ToList().FindIndex(r => r.ExistingId == id);
            QdMasterBook.TypeInto(w, NameBox(w, index), "New Name");
            KdKeys.Press(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.False(grid.MessageIsError, grid.Message);

            var after = Masters(book.Reload(), family);
            before[id] = ("New Name", before[id].Alias);
            Assert.Equal(before.OrderBy(m => m.Key), after.OrderBy(m => m.Key));     // same ids, no copy, alias kept
        }
        finally { w.Close(); }
    }

    /// <summary>Multi Create on the new family: two rows typed, the second's flags moved by Spacebar, one Ctrl+A.</summary>
    [AvaloniaFact]
    public void AltH_Multi_Cost_Category_Creation_writes_both_rows_and_their_flags()
    {
        using var book = new QdMasterBook("Qd Multi Category Co", _ => { });
        var (w, vm) = book.Open();
        try
        {
            OpenGrid(w, vm, "Multi Cost Category Creation");
            var texts = QdMasterBook.Texts(w);
            Assert.Contains("Name of Cost Category", texts);
            Assert.Contains("Allocate Revenue Items", texts);
            Assert.Contains("Allocate Non-Revenue Items", texts);
            Assert.DoesNotContain("Under Group", texts);                              // it sits under nothing

            QdMasterBook.TypeInto(w, NameBox(w, 0), "Departments");
            QdMasterBook.TypeInto(w, NameBox(w, 1), "Projects");
            var flags = RowOf(w, 1).GetVisualDescendants().OfType<CheckBox>().Where(b => b.IsEffectivelyVisible).ToList();
            Assert.Equal(2, flags.Count);
            SpaceOn(w, flags[0]);                                                     // revenue off

            KdKeys.Press(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.Contains("Row 2 (Projects): a cost category must allocate revenue and/or non-revenue items "
                + "(at least one must be Yes).", QdMasterBook.Texts(w));
            Assert.Single(book.Reload().CostCategories);                              // neither row was written

            SpaceOn(w, flags[1]);                                                     // non-revenue on
            KdKeys.Press(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.Contains("2 cost categories created.", QdMasterBook.Texts(w));

            var after = book.Reload();
            Assert.Equal(3, after.CostCategories.Count);
            var departments = after.FindCostCategoryByName("Departments")!;
            var projects = after.FindCostCategoryByName("Projects")!;
            Assert.Equal((true, false), (departments.AllocateRevenueItems, departments.AllocateNonRevenueItems));
            Assert.Equal((false, true), (projects.AllocateRevenueItems, projects.AllocateNonRevenueItems));
        }
        finally { w.Close(); }
    }

    /// <summary>Altering only a flag is a change, and it is the flag that lands: the name, id and alias stay.</summary>
    [AvaloniaFact]
    public void Multi_Cost_Category_Alteration_writes_a_flag_and_keeps_everything_else()
    {
        using var book = new QdMasterBook("Qd Category Flag Co", Seed);
        var id = book.Reload().FindCostCategoryByName("Old Category")!.Id;
        var (w, vm) = book.Open();
        try
        {
            OpenGrid(w, vm, "Multi Cost Category Alteration");
            Assert.Equal("Alter All (Ctrl+A)", QdMasterBook.Named<Button>(w, "MultiMasterCommitButton").Content);
            var index = vm.MultiMasterCreate!.Rows.ToList().FindIndex(r => r.ExistingId == id);
            SpaceOn(w, RowOf(w, index).GetVisualDescendants().OfType<CheckBox>().Last(b => b.IsEffectivelyVisible));
            KdKeys.Press(w, PhysicalKey.A, RawInputModifiers.Control);

            var category = book.Reload().FindCostCategory(id)!;
            Assert.Equal(("Old Category", "OCAT", true, false), (category.Name, category.Alias!,
                category.AllocateRevenueItems, category.AllocateNonRevenueItems));
        }
        finally { w.Close(); }
    }

    /// <summary>The family is also a row of the Create column, and goes with the F11 cost-centre flag.</summary>
    [AvaloniaFact]
    public void Multi_Cost_Category_is_on_the_Create_column_only_while_cost_centres_are_enabled()
    {
        using var on = new QdMasterBook("Qd Category On Co", _ => { });
        var (w, vm) = on.Open();
        try
        {
            KdKeys.ArrowToAndEnter(w, vm, "Create");
            KdKeys.ArrowToAndEnter(w, vm, "Multi Cost Category");
            Assert.Equal("Multi Cost Category Creation", vm.MultiMasterCreate!.Title);
        }
        finally { w.Close(); }

        using var off = new QdMasterBook("Qd Category Off Co", _ => { });
        var (w2, vm2) = off.Open();
        try
        {
            vm2.Company!.EnableCostCentres = false;                  // set on the open company: the flag has no column
            KdKeys.ArrowToAndEnter(w2, vm2, "Create");
            Assert.Contains(vm2.Menu, m => m.Label == "Multi Godown");
            Assert.DoesNotContain(vm2.Menu, m => m.Label.StartsWith("Multi Cost", StringComparison.Ordinal));
        }
        finally { w2.Close(); }
    }
}
