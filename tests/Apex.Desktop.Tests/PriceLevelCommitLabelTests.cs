using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Apex.Desktop.ViewModels;
using Apex.Ledger.Services;

namespace Apex.Desktop.Tests;

/// <summary>
/// Census 3.10 (wave 20 qd): "that screen's only commit button still hard-codes <c>Create (Ctrl+A)</c>", and its heading
/// was the literal "Price Level Creation". Both are read here off the REALISED controls, on the screen reached by keys.
/// </summary>
public sealed class PriceLevelCommitLabelTests
{
    [AvaloniaFact]
    public void The_realised_button_and_heading_name_the_verb_and_CtrlA_runs_it()
    {
        using var book = new QdMasterBook("Qd Price Level Co", c =>
        {
            c.EnableMultiplePriceLevels = true;
            new PriceListService(c).CreateLevel("Wholsale");
        });
        var id = book.Reload().PriceLevels.Single().Id;
        var (w, vm) = book.Open();
        try
        {
            KdKeys.ArrowToAndEnter(w, vm, "Create");
            KdKeys.ArrowToAndEnter(w, vm, "Price Level");
            Assert.Equal("Create (Ctrl+A)", QdMasterBook.Named<Button>(w, "PriceLevelCommitButton").Content);
            Assert.Equal("Price Level Creation", QdMasterBook.Named<TextBlock>(w, "PriceLevelMasterCaption").Text);

            KdKeys.Press(w, PhysicalKey.ArrowDown);
            Assert.Equal("Wholsale", vm.PriceLevels!.HighlightedRow?.Name);
            KdKeys.Press(w, PhysicalKey.Enter, RawInputModifiers.Control);
            Assert.Equal("Save (Ctrl+A)", QdMasterBook.Named<Button>(w, "PriceLevelCommitButton").Content);
            Assert.Equal("Price Level Alteration", QdMasterBook.Named<TextBlock>(w, "PriceLevelMasterCaption").Text);

            vm.PriceLevels!.Name = "Wholesale";
            KdKeys.Press(w, PhysicalKey.A, RawInputModifiers.Control);
            var level = Assert.Single(book.Reload().PriceLevels);
            Assert.Equal((id, "Wholesale"), (level.Id, level.Name));
        }
        finally { w.Close(); }
    }
}
