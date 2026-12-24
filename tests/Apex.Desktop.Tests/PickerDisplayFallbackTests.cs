using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Apex.Desktop.Converters;
using Apex.Desktop.ViewModels;
using Apex.Desktop.Views;
using Apex.Ledger;
using Apex.Ledger.Services;

namespace Apex.Desktop.Tests;

/// <summary>
/// T2-241 (wave 20 qd): an option class that carries only <c>Display</c> is found by typing its label. Before the
/// fallback the search text was the class name, so every option of a picker looked alike and typing either did nothing
/// or took the first row. Two of the affected pickers, on screens reached by keys, over a reloaded book.
/// </summary>
public sealed class PickerDisplayFallbackTests
{
    private static ComboBox PickerOf<T>(MainWindow w) =>
        w.GetVisualDescendants().OfType<ComboBox>().First(c => c.IsEffectivelyVisible
            && c.ItemsSource is { } items && items.Cast<object>().FirstOrDefault() is T);

    private static void TypeOn(MainWindow w, ComboBox picker, string text)
    {
        Assert.True(picker.Focus());
        KdKeys.Type(w, text);
    }

    [AvaloniaFact]
    public void Typing_finds_a_parent_group_and_the_group_saves_under_it()
    {
        using var book = new QdMasterBook("Qd Picker Group Co", _ => { });
        var (w, vm) = book.Open();
        try
        {
            KdKeys.ArrowToAndEnter(w, vm, "Create");
            KdKeys.ArrowToAndEnter(w, vm, "Group");
            vm.AccountGroupMaster!.Name = "North Zone";
            var picker = PickerOf<ParentAccountGroupOption>(w);
            Assert.NotEqual("Sundry Debtors", ((ParentAccountGroupOption?)picker.SelectedItem)?.Display);
            TypeOn(w, picker, "Sundry D");
            Assert.Equal("Sundry Debtors", ((ParentAccountGroupOption)picker.SelectedItem!).Display);

            KdKeys.Press(w, Avalonia.Input.PhysicalKey.A, Avalonia.Input.RawInputModifiers.Control);
            var after = book.Reload();
            Assert.Equal(after.FindGroupByName("Sundry Debtors")!.Id, after.FindGroupByName("North Zone")!.ParentId);
        }
        finally { w.Close(); }
    }

    [AvaloniaFact]
    public void Typing_finds_a_parent_stock_group_and_the_group_saves_under_it()
    {
        using var book = new QdMasterBook("Qd Picker Stock Co", c =>
        {
            var inventory = new InventoryService(c);
            inventory.CreateStockGroup("Alloys");
            inventory.CreateStockGroup("Bearings");
            inventory.CreateStockGroup("Castings");
        });
        var (w, vm) = book.Open();
        try
        {
            KdKeys.ArrowToAndEnter(w, vm, "Create");
            KdKeys.ArrowToAndEnter(w, vm, "Stock Group");
            vm.StockGroupMaster!.Name = "Roller Bearings";
            var picker = PickerOf<ParentStockGroupOption>(w);
            TypeOn(w, picker, "Bea");
            Assert.Equal("Bearings", ((ParentStockGroupOption)picker.SelectedItem!).Display);

            KdKeys.Press(w, Avalonia.Input.PhysicalKey.A, Avalonia.Input.RawInputModifiers.Control);
            var after = book.Reload();
            Assert.Equal(after.FindStockGroupByName("Bearings")!.Id,
                after.FindStockGroupByName("Roller Bearings")!.ParentId);
        }
        finally { w.Close(); }
    }

    /// <summary>The two picker option classes painted by neither <c>Name</c> nor <c>Display</c> that had no
    /// <c>ToString</c> of their own: the delivery / receipt note tracking number and the security level.</summary>
    [Fact]
    public void Options_painted_by_another_property_search_by_it()
    {
        Assert.Equal("GRN-1 of 1-Apr", PickerDisplayTextConverter.Resolve(new TrackingNumberChoice("GRN-1 of 1-Apr", "GRN-1")));
        var level = new Apex.Ledger.Domain.SecurityLevel("Cashier");
        Assert.Equal("Cashier", PickerDisplayTextConverter.Resolve(new SecurityLevelRow(level, 0)));
    }

    private sealed class Both { public string Name => "by name"; public string Display => "by display"; }

    private sealed class BlankDisplay { public string Display => " "; public override string ToString() => "by text"; }

    /// <summary>The order: Name, then Display, then ToString. An enum is untouched.</summary>
    [Fact]
    public void Name_wins_then_Display_then_ToString()
    {
        Assert.Equal("by name", PickerDisplayTextConverter.Resolve(new Both()));
        Assert.Equal("by text", PickerDisplayTextConverter.Resolve(new BlankDisplay()));
        Assert.Equal("Debit", PickerDisplayTextConverter.Resolve(DrCr.Debit));
    }
}
