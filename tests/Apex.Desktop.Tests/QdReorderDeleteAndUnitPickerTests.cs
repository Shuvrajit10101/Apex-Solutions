using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Apex.Desktop.Converters;
using Apex.Desktop.ViewModels;
using Apex.Ledger.Domain;
using Apex.Ledger.Io;
using Apex.Ledger.Seed;
using Apex.Ledger.Services;

namespace Apex.Desktop.Tests;

/// <summary>
/// Wave 20 qd, from the independent verification of the review's own fixes: the reorder-level refusal driven end to
/// end by keys, and the pickers over a master that has neither a <c>Name</c> nor a <c>Display</c> (T2-241's class).
/// </summary>
public sealed class QdReorderDeleteAndUnitPickerTests
{
    /// <summary>A reordered item is not offered as unused and is refused by name from the chart; the remedy the refusal
    /// names is on the Reorder Levels master; and the book left behind can still be exported and imported.</summary>
    [AvaloniaFact]
    public void A_reordered_item_is_refused_until_its_level_is_deleted_and_the_book_still_imports()
    {
        using var book = new QdMasterBook("Qd Reorder Co", c =>
        {
            var inventory = new InventoryService(c);
            var unit = inventory.CreateSimpleUnit("nos", "Numbers");
            var goods = inventory.CreateStockGroup("Goods");
            inventory.CreateStockItem("Idle Bolt", goods.Id, unit.Id);
            var item = inventory.CreateStockItem("Reordered Nut", goods.Id, unit.Id);
            new ReorderLevelsService(c).CreateOrUpdate(ReorderScope.Item, item.Id, reorderQuantity: 25m);
        });

        var (w, vm) = book.Open();
        try
        {
            QdMasterBook.OpenChart(w, vm);
            QdMasterBook.OpenOtherMaster(w, vm, "Stock Items");
            QdMasterBook.Tick(w, vm, "Idle Bolt", "Reordered Nut");
            KdKeys.Press(w, PhysicalKey.D, RawInputModifiers.Alt);
            Assert.False(vm.IsAcceptPromptOpen);
            Assert.Contains("Cannot delete stock item 'Reordered Nut': a reorder level is set for it. "
                + "Delete the reorder level first.", vm.Notice);
            QdMasterBook.ShowUnused(w, vm);
            Assert.Equal(new[] { "Idle Bolt" },
                vm.ChartOfAccounts!.Rows.Where(r => r.StockItemId is not null).Select(r => r.Name));
        }
        finally { w.Close(); }
        Assert.Equal(2, book.Reload().StockItems.Count);

        (w, vm) = book.Open();
        try
        {
            KdKeys.ArrowToAndEnter(w, vm, "Create");
            KdKeys.ArrowToAndEnter(w, vm, "Reorder Levels");
            KdKeys.Press(w, PhysicalKey.ArrowDown);
            KdKeys.Press(w, PhysicalKey.D, RawInputModifiers.Alt);
            KdKeys.Press(w, PhysicalKey.Y);
        }
        finally { w.Close(); }
        Assert.Empty(book.Reload().ReorderDefinitions);

        (w, vm) = book.Open();
        try
        {
            QdMasterBook.OpenChart(w, vm);
            QdMasterBook.OpenOtherMaster(w, vm, "Stock Items");
            QdMasterBook.Tick(w, vm, "Reordered Nut");
            KdKeys.Press(w, PhysicalKey.D, RawInputModifiers.Alt);
            KdKeys.Press(w, PhysicalKey.Y);
        }
        finally { w.Close(); }

        var after = book.Reload();
        Assert.Equal(new[] { "Idle Bolt" }, after.StockItems.Select(i => i.Name));
        var target = CompanyFactory.CreateSeeded("Qd Reorder Target", after.BooksBeginFrom);
        var result = new CompanyImportService(target).Apply(CanonicalMapper.ToModel(after), DuplicatePolicy.Skip);
        Assert.True(result.Applied, string.Join(" | ", result.Errors));
    }

    /// <summary>The Base unit picker of the Stock Item master paints the unit's symbol. It searched by the type name, so
    /// "k" found nothing and the item was saved in whichever unit was already picked.</summary>
    [AvaloniaFact]
    public void Typing_a_units_symbol_picks_it_and_the_item_saves_in_it()
    {
        using var book = new QdMasterBook("Qd Unit Picker Co", c =>
        {
            var inventory = new InventoryService(c);
            inventory.CreateSimpleUnit("nos", "Numbers");
            inventory.CreateSimpleUnit("box", "Boxes");
            inventory.CreateSimpleUnit("kg", "Kilograms");
            inventory.CreateStockGroup("Goods");
        });
        var (w, vm) = book.Open();
        try
        {
            KdKeys.ArrowToAndEnter(w, vm, "Create");
            KdKeys.ArrowToAndEnter(w, vm, "Stock Item");
            vm.StockItemMaster!.Name = "Copper Wire";
            var picker = w.GetVisualDescendants().OfType<ComboBox>().First(c => c.IsEffectivelyVisible
                && c.ItemsSource is { } items && items.Cast<object>().FirstOrDefault() is Unit);
            Assert.NotEqual("kg", ((Unit?)picker.SelectedItem)?.Symbol);
            Assert.True(picker.Focus());
            KdKeys.Type(w, "kg");
            Assert.Equal("kg", ((Unit)picker.SelectedItem!).Symbol);

            KdKeys.Press(w, PhysicalKey.A, RawInputModifiers.Control);
            var after = book.Reload();
            Assert.Equal(after.Units.Single(u => u.Symbol == "kg").Id,
                after.StockItems.Single(i => i.Name == "Copper Wire").BaseUnitId);
        }
        finally { w.Close(); }
    }

    /// <summary>The same for the two other masters painted this way: a payroll unit by its symbol, a currency by its
    /// formal name.</summary>
    [Fact]
    public void A_payroll_unit_and_a_currency_search_by_what_their_picker_paints()
    {
        Assert.Equal("Hrs", PickerDisplayTextConverter.Resolve(PayrollUnit.Simple(Guid.NewGuid(), "Hrs", "Hours")));
        Assert.Equal("USD", PickerDisplayTextConverter.Resolve(new Currency(Guid.NewGuid(), "$", "USD")));
    }
}
