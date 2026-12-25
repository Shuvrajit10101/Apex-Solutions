using System;
using System.Linq;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Services;
using Xunit;

namespace Apex.Ledger.Tests;

/// <summary>
/// Census 2.13 (wave 20 qd): the stock-item and group arms of <see cref="UnusedMasters"/>. "Unused" must be the exact
/// complement of what the delete guard counts, so every case below also asks the guard itself. Vendor
/// (help.tallysolutions.com/tally-prime/charts-of-accounts-tally/ and /stock-items-faq/, read by content 2026-12-24);
/// the period rule is ours (IV-650).
/// </summary>
public class UnusedStockItemsAndGroupsTests
{
    private static readonly DateOnly FyStart = new(2024, 4, 1);

    private static Company Seed() => CompanyFactory.CreateSeeded("Unused Stock Co", FyStart, FyStart);

    private static StockItem Item(Company c, string name)
    {
        var inventory = new InventoryService(c);
        var unit = c.FindUnitByName("nos") ?? inventory.CreateSimpleUnit("nos", "Numbers");
        var group = c.FindStockGroupByName("Goods") ?? inventory.CreateStockGroup("Goods");
        return inventory.CreateStockItem(name, group.Id, unit.Id);
    }

    private static void Receive(Company c, StockItem item, DateOnly on) =>
        new InventoryPostingService(c).Post(new InventoryVoucher(
            Guid.NewGuid(), c.FindVoucherTypeByName("Receipt Note")!.Id, on,
            new[] { new InventoryAllocation(item.Id, c.Godowns[0].Id, 3m, StockDirection.Inward, Money.FromRupees(10.01m)) }));

    private static bool Deletable(Action guard)
    {
        try { guard(); return true; }
        catch (InvalidOperationException) { return false; }
    }

    [Fact]
    public void An_item_is_unused_exactly_when_the_delete_guard_passes()
    {
        var c = Seed();
        var untouched = Item(c, "Untouched");
        var moved = Item(c, "Moved");
        var opened = Item(c, "Opened");
        var component = Item(c, "Component");
        var finished = Item(c, "Finished");
        var priced = Item(c, "Priced");
        Receive(c, moved, FyStart.AddDays(9));
        new InventoryService(c).AddOpeningBalance(opened.Id, c.Godowns[0].Id, 2m, Money.FromRupees(5m));
        new BomService(c).CreateBom(finished.Id, "Std", 1m,
            new[] { new BomLine(BomLineType.Component, component.Id, 2m) });
        var prices = new PriceListService(c);
        var level = prices.CreateLevel("Retail");
        prices.AddOrReviseList(level.Id, priced.Id, FyStart, new[] { new PriceListSlab(0m, null, Money.FromRupees(7m)) });

        foreach (var item in c.StockItems)
            Assert.Equal(Deletable(() => MasterDeletionRules.EnsureStockItemDeletable(c, item)),
                UnusedMasters.IsStockItemUnused(c, item));
        Assert.Equal(new[] { "Untouched" },
            c.StockItems.Where(i => UnusedMasters.IsStockItemUnused(c, i)).Select(i => i.Name));
        _ = untouched;
    }

    /// <summary>A reorder level names a stock item, group or category without a foreign key. Deleted under it, the
    /// master left a reference the whole-company import refuses the entire file over.</summary>
    [Fact]
    public void A_master_with_a_reorder_level_is_in_use_until_the_level_is_deleted()
    {
        var c = Seed();
        var item = Item(c, "Reordered");
        var inventory = new InventoryService(c);
        var group = inventory.CreateStockGroup("Reordered Group");
        var category = inventory.CreateStockCategory("Reordered Category");
        var levels = new ReorderLevelsService(c);
        var guards = new (ReorderScope Scope, Guid Id, Action Guard)[]
        {
            (ReorderScope.Item, item.Id, () => MasterDeletionRules.EnsureStockItemDeletable(c, item)),
            (ReorderScope.Group, group.Id, () => MasterDeletionRules.EnsureStockGroupDeletable(c, group)),
            (ReorderScope.Category, category.Id, () => MasterDeletionRules.EnsureStockCategoryDeletable(c, category)),
        };

        foreach (var (scope, id, guard) in guards)
        {
            Assert.True(Deletable(guard));
            var level = levels.CreateOrUpdate(scope, id, reorderQuantity: 25m);
            Assert.EndsWith("a reorder level is set for it. Delete the reorder level first.",
                Assert.Throws<InvalidOperationException>(guard).Message);
            if (scope == ReorderScope.Item) Assert.False(UnusedMasters.IsStockItemUnused(c, item));
            levels.Delete(level.Id);
            Assert.True(Deletable(guard));
        }
        Assert.True(UnusedMasters.IsStockItemUnused(c, item));
    }

    [Fact]
    public void A_period_ignores_entries_outside_it_and_never_an_opening_or_another_master()
    {
        var c = Seed();
        var moved = Item(c, "Moved In June");
        var opened = Item(c, "Opened");
        var on = new DateOnly(2024, 6, 15);
        Receive(c, moved, on);
        new InventoryService(c).AddOpeningBalance(opened.Id, c.Godowns[0].Id, 2m, Money.FromRupees(5m));

        Assert.True(UnusedMasters.IsStockItemUnused(c, moved, new(2024, 7, 1), new(2024, 7, 31)));
        Assert.False(UnusedMasters.IsStockItemUnused(c, moved, on, on));           // both ends are inside
        Assert.True(UnusedMasters.IsStockItemUnused(c, moved, on.AddDays(1), on.AddDays(1)));
        Assert.True(UnusedMasters.IsStockItemUnused(c, moved, on.AddDays(-1), on.AddDays(-1)));
        Assert.False(UnusedMasters.IsStockItemUnused(c, opened, new(2024, 7, 1), new(2024, 7, 31)));

        // The guard has no period: the item is still refused.
        var refusal = Assert.Throws<InvalidOperationException>(
            () => MasterDeletionRules.EnsureStockItemDeletable(c, moved));
        Assert.Contains("'Moved In June'", refusal.Message);
        Assert.Contains("1 inventory-voucher line", refusal.Message);
    }

    /// <summary>The multi-master rollback point covers the seventh collection: a refused cost-category batch leaves
    /// neither the altered fields nor an added category behind.</summary>
    [Fact]
    public void The_master_snapshot_restores_cost_categories()
    {
        var c = Seed();
        var primary = c.CostCategories.Single();
        var snapshot = MasterStateSnapshot.Capture(c);
        new CostMasterService(c).AlterCostCategory(primary.Id, "Changed", true, true, "CH");
        c.AddCostCategory(new CostCategory(Guid.NewGuid(), "Added"));

        snapshot.Restore();

        Assert.Same(primary, Assert.Single(c.CostCategories));
        Assert.Equal(("Primary Cost Category", true, false, (string?)null), (primary.Name,
            primary.AllocateRevenueItems, primary.AllocateNonRevenueItems, primary.Alias));
    }

    [Fact]
    public void A_custom_group_is_unused_exactly_when_the_delete_guard_passes()
    {
        var c = Seed();
        var service = new GroupService(c);
        var debtors = c.FindGroupByName("Sundry Debtors")!;
        var empty = service.CreateGroup("Empty Zone", debtors.Id);
        var parent = service.CreateGroup("Parent Zone", debtors.Id);
        var child = service.CreateGroup("Child Zone", parent.Id);
        var holder = service.CreateGroup("Holder Zone", debtors.Id);
        c.AddLedger(new Domain.Ledger(Guid.NewGuid(), "Party", holder.Id, Money.Zero, true));

        foreach (var group in new[] { empty, parent, child, holder })
            Assert.Equal(Deletable(() => MasterDeletionRules.EnsureGroupDeletable(c, group)),
                UnusedMasters.IsGroupUnused(c, group));
        Assert.True(UnusedMasters.IsGroupUnused(c, empty));
        Assert.True(UnusedMasters.IsGroupUnused(c, child));
        Assert.False(UnusedMasters.IsGroupUnused(c, parent));
        Assert.False(UnusedMasters.IsGroupUnused(c, holder));
        Assert.False(UnusedMasters.IsGroupUnused(c, c.ProfitAndLossHead!));
    }
}
