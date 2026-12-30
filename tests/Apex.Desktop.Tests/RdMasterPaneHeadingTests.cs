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
using Apex.Ledger.Domain;
using Apex.Desktop.Services;
using Apex.Desktop.ViewModels;
using Apex.Desktop.Views;
using Xunit;

namespace Apex.Desktop.Tests;

/// <summary>
/// <b>T2-252 (census rows 3.2 and 3.5) — the pane heading of the Stock Category and Unit masters names the verb
/// that is running.</b>
///
/// <para><b>The defect.</b> Both pane headings were axaml literals (<i>Stock Category Creation</i>,
/// <i>Unit of Measure Creation</i>), so the Alteration screen of each master was headed <i>Creation</i>. Each
/// view model already had a <c>Caption</c> that says <i>Alteration</i>; only the cascade column title read it.
/// The headings are now bound to <c>Caption</c>.</para>
///
/// <para><b>What is read.</b> The realised, effectively visible <c>TextBlock</c> looked up by name in the
/// window's visual tree, in both modes, after reaching each mode with the keys an operator presses. A view
/// model's <c>Caption</c> is not asserted on its own anywhere here: it said <i>Alteration</i> all along while
/// the screen said <i>Creation</i>.</para>
///
/// <para><b>The third test is the whole of row 3.2 again</b>: name and alias typed into the realised boxes, the
/// parent chosen in the realised <i>Under</i> picker by Tab, Enter, arrows and Enter, then create, alter and
/// delete by Ctrl+A, Ctrl+Enter and Alt+D then Y, each read off the book reloaded through a fresh
/// <see cref="CompanyStorage"/>.</para>
///
/// <para><b>Fidelity (R7, ruling 14), both pages opened by content on 2026-12-26.</b>
/// <c>help.tallysolutions.com/units-of-measurement/</c> (last updated 2026-11-22): section <i>Create Compound
/// Unit</i> says <i>"In the Unit Creation screen:"</i> and section <i>Alter Unit</i> says <i>"In the Unit
/// Alteration screen, make the necessary changes, as per your requirement."</i> So the vendor's two unit screens
/// are named <i>Unit Creation</i> and <i>Unit Alteration</i>, and the old literal <i>Unit of Measure Creation</i>
/// was neither. <c>help.tallysolutions.com/stock-group-category/</c> (last updated 2026-10-14), section
/// <i>Create Stock Categories</i>: <i>"Name: Specify the name of the stock category."</i> and <i>"Under: Select
/// Primary or an existing Stock Category."</i>; its screenshot is captioned <i>Stock Category Creation</i>. That
/// page has no alteration section, so the words <i>Stock Category Alteration</i> follow the vendor's pattern for
/// its other masters and are not quoted from it (<c>IV-688</c>).</para>
/// </summary>
public sealed class RdMasterPaneHeadingTests
{
    private static (MainWindow Window, MainWindowViewModel Vm, string Dir, string Company) NewWindow(string company)
    {
        var dir = Path.Combine(Path.GetTempPath(), "ApexRdHeading_" + Guid.NewGuid().ToString("N"));
        var vm = new MainWindowViewModel(new CompanyStorage(dir));
        vm.NewCompanyName = company;
        vm.CreateCompany();
        vm.ShowGateway();

        var window = new MainWindow { DataContext = vm, Width = 1440, Height = 900 };
        window.Show();
        Pump(window);
        return (window, vm, dir, company);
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

    private static void Cleanup(string dir)
    {
        try
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static string? ActiveLabel(MainWindowViewModel vm) =>
        vm.Columns[vm.ActiveColumnIndex].Selected?.Label;

    private static void ArrowToAndEnter(MainWindow window, MainWindowViewModel vm, string label)
    {
        var rows = vm.Columns[vm.ActiveColumnIndex].Items.Count + 2;
        for (var i = 0; i < rows; i++)
        {
            if (ActiveLabel(vm) == label) { Key(window, PhysicalKey.Enter); return; }
            Key(window, PhysicalKey.ArrowDown);
        }
        Assert.Fail($"'{label}' was not reachable by arrow navigation from the active column.");
    }

    /// <summary>Masters, Create, <paramref name="label"/>, by keyboard only.</summary>
    private static void OpenMaster(MainWindow window, MainWindowViewModel vm, string label, Screen expected)
    {
        ArrowToAndEnter(window, vm, "Create");
        ArrowToAndEnter(window, vm, label);
        Assert.Equal(expected, vm.CurrentScreen);
        Assert.NotNull(vm.MasterListScreen);
    }

    private static void BackToTheList(MainWindow window, MainWindowViewModel vm, string label, Screen screen)
    {
        vm.ShowGateway();
        Pump(window);
        OpenMaster(window, vm, label, screen);
        Assert.False(vm.MasterListScreen!.IsAltering);
    }

    private static void ArrowTo(MainWindow window, MainWindowViewModel vm, string name)
    {
        for (var i = 0; i < 60; i++)
        {
            if (vm.MasterListScreen?.HighlightedMasterRow?.MasterName == name) return;
            Key(window, PhysicalKey.ArrowDown);
        }
        Assert.Fail($"'{name}' was not reachable by arrow navigation on the existing-masters list.");
    }

    private static IEnumerable<Visual> Descendants(Visual v)
    {
        foreach (var c in v.GetVisualChildren())
        {
            yield return c;
            foreach (var g in Descendants(c)) yield return g;
        }
    }

    /// <summary>The ONE effectively visible heading of that name. Two would mean a stale pane is still painted.</summary>
    private static TextBlock Heading(MainWindow w, string name)
    {
        var found = Descendants(w).OfType<TextBlock>()
            .Where(t => t.Name == name && t.IsEffectivelyVisible)
            .ToList();
        Assert.Single(found);
        return found[0];
    }

    /// <summary>Every effectively visible text on screen, for the "nothing still says Creation" assertion.</summary>
    private static List<string> VisibleTexts(MainWindow w) =>
        Descendants(w).OfType<TextBlock>()
            .Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text))
            .Select(t => t.Text!)
            .ToList();

    private static Company LoadBack(string dir, string company)
    {
        var storage = new CompanyStorage(dir);
        return storage.Load(new CompanyEntry(company, storage.PathForName(company)));
    }

    /// <summary>The visible text boxes whose data context is <typeparamref name="TVm"/>, in visual order.</summary>
    private static List<TextBox> Boxes<TVm>(MainWindow w) =>
        Descendants(w).OfType<TextBox>()
            .Where(b => b.IsEffectivelyVisible && b.DataContext is TVm)
            .ToList();

    /// <summary>Focus the realised box, clear it, and type through the window's text-input route.</summary>
    private static void TypeInto(MainWindow w, TextBox box, string text)
    {
        box.Focus();
        Pump(w);
        Assert.True(box.IsFocused);
        box.Text = string.Empty;
        foreach (var ch in text) w.KeyTextInput(ch.ToString());
        Pump(w);
        Assert.Equal(text, box.Text);
    }

    /// <summary>
    /// Tab until the caret is out of the text boxes. While a text box has the caret the arrow keys belong to it
    /// (the window's arrow arms are guarded by <c>!IsTyping</c>), so an operator who has just typed a name tabs
    /// on to the picker before walking the list. Bounded.
    /// </summary>
    private static void TabOffTheTextBoxes(MainWindow w)
    {
        for (var i = 0; i < 8; i++)
        {
            if (w.FocusManager?.GetFocusedElement() is not TextBox) return;
            Key(w, PhysicalKey.Tab);
        }
        Assert.Fail("Tab never left the text boxes.");
    }

    /// <summary>The row of <paramref name="picker"/>'s open dropdown that holds keyboard focus, or -1.</summary>
    private static int HighlightedRow(MainWindow window, ComboBox picker)
    {
        var focused = TopLevel.GetTopLevel(window)?.FocusManager?.GetFocusedElement();
        return focused is ComboBoxItem item ? picker.IndexFromContainer(item) : -1;
    }

    /// <summary>
    /// Chooses a parent in the <i>Under</i> picker with the keys an operator has: Tab until the picker holds the
    /// caret, Enter to open it, Up/Down to move the highlight, Enter to commit. Every loop is bounded.
    /// </summary>
    private static void PickUnderByKeys(MainWindow w, Func<ParentStockCategoryOption, bool> want)
    {
        ComboBox? picker = null;
        for (var i = 0; i < 8 && picker is null; i++)
        {
            if (w.FocusManager?.GetFocusedElement() is ComboBox { DataContext: StockCategoryMasterViewModel } c)
                picker = c;
            else
                Key(w, PhysicalKey.Tab);
        }
        Assert.NotNull(picker);
        Assert.False(picker!.IsDropDownOpen);

        Key(w, PhysicalKey.Enter);
        Assert.True(picker.IsDropDownOpen);

        var rows = picker.ItemCount;
        for (var i = 0; i < rows; i++) Key(w, PhysicalKey.ArrowUp);
        for (var i = 0; i <= rows; i++)
        {
            var at = HighlightedRow(w, picker);
            if (at >= 0 && picker.Items[at] is ParentStockCategoryOption o && want(o))
            {
                Key(w, PhysicalKey.Enter);
                Assert.False(picker.IsDropDownOpen);
                Assert.True(picker.SelectedItem is ParentStockCategoryOption chosen && want(chosen));
                return;
            }
            Key(w, PhysicalKey.ArrowDown);
        }
        Assert.Fail("The wanted parent was not reachable by arrow keys inside the Under picker.");
    }

    // ======================================================================= T2-252 — STOCK CATEGORY

    /// <summary>
    /// The Stock Category pane heading reads <i>Stock Category Creation</i> on the create screen and
    /// <i>Stock Category Alteration</i> on the screen Ctrl+Enter opens, and nothing on the alteration screen
    /// still says <i>Creation</i>.
    /// </summary>
    [AvaloniaFact]
    public void The_stock_category_pane_heading_names_the_verb_in_both_modes()
    {
        var (window, vm, dir, _) = NewWindow("Rd Cat Heading Co");
        try
        {
            OpenMaster(window, vm, "Stock Category", Screen.StockCategoryMaster);
            Assert.Equal("Stock Category Creation", Heading(window, "StockCategoryMasterCaption").Text);

            vm.StockCategoryMaster!.Name = "Premium";
            Key(window, PhysicalKey.A, RawInputModifiers.Control);
            ArrowTo(window, vm, "Premium");
            Key(window, PhysicalKey.Enter, RawInputModifiers.Control);
            Assert.True(vm.StockCategoryMaster!.IsAltering);

            Assert.Equal("Stock Category Alteration", Heading(window, "StockCategoryMasterCaption").Text);
            Assert.DoesNotContain("Stock Category Creation", VisibleTexts(window));

            // Leaving the alteration and coming back gives the create heading again.
            BackToTheList(window, vm, "Stock Category", Screen.StockCategoryMaster);
            Assert.Equal("Stock Category Creation", Heading(window, "StockCategoryMasterCaption").Text);
        }
        finally { window.Close(); Cleanup(dir); }
    }

    // ======================================================================= T2-252 — UNIT

    /// <summary>
    /// The Unit pane heading reads <i>Unit Creation</i> on the create screen and <i>Unit Alteration</i> on the
    /// screen Ctrl+Enter opens. The literal it replaces read <i>Unit of Measure Creation</i> in both modes.
    /// </summary>
    [AvaloniaFact]
    public void The_unit_pane_heading_names_the_verb_in_both_modes()
    {
        var (window, vm, dir, _) = NewWindow("Rd Unit Heading Co");
        try
        {
            OpenMaster(window, vm, "Unit", Screen.UnitMaster);
            Assert.Equal("Unit Creation", Heading(window, "UnitMasterCaption").Text);

            var create = vm.UnitMaster!;
            create.Symbol = "Nos";
            create.FormalName = "Numbers";
            Key(window, PhysicalKey.A, RawInputModifiers.Control);
            ArrowTo(window, vm, "Nos");
            Key(window, PhysicalKey.Enter, RawInputModifiers.Control);
            Assert.True(vm.UnitMaster!.IsAltering);

            Assert.Equal("Unit Alteration", Heading(window, "UnitMasterCaption").Text);
            var texts = VisibleTexts(window);
            Assert.DoesNotContain("Unit Creation", texts);
            Assert.DoesNotContain("Unit of Measure Creation", texts);

            BackToTheList(window, vm, "Unit", Screen.UnitMaster);
            Assert.Equal("Unit Creation", Heading(window, "UnitMasterCaption").Text);
        }
        finally { window.Close(); Cleanup(dir); }
    }

    // ======================================================================= census 3.2 — the whole row

    /// <summary>
    /// Row 3.2 end to end. Name and alias are typed into the realised boxes and the parent is chosen in the
    /// realised picker by keys; create is Ctrl+A,
    /// alter is Ctrl+Enter then Ctrl+A, delete is Alt+D then Y. After each verb the book is reloaded through a
    /// fresh <see cref="CompanyStorage"/> and the stored category is read.
    /// </summary>
    [AvaloniaFact]
    public void A_stock_category_is_created_altered_and_deleted_by_keys_with_name_alias_and_parent()
    {
        var (window, vm, dir, company) = NewWindow("Rd Cat Verbs Co");
        try
        {
            OpenMaster(window, vm, "Stock Category", Screen.StockCategoryMaster);

            // ---- create a parent, then a child under it, typing into the realised boxes
            var boxes = Boxes<StockCategoryMasterViewModel>(window);
            Assert.Equal(2, boxes.Count);                      // Name, Alias
            TypeInto(window, boxes[0], "Brands");
            Key(window, PhysicalKey.A, RawInputModifiers.Control);

            boxes = Boxes<StockCategoryMasterViewModel>(window);
            TypeInto(window, boxes[0], "Premium");
            TypeInto(window, boxes[1], "PRM");
            PickUnderByKeys(window, o => o.Category?.Name == "Brands");
            Key(window, PhysicalKey.A, RawInputModifiers.Control);

            var afterCreate = LoadBack(dir, company);
            var brands = afterCreate.StockCategories.Single(x => x.Name == "Brands");
            var premium = afterCreate.StockCategories.Single(x => x.Name == "Premium");
            Assert.Equal("PRM", premium.Alias);
            Assert.Equal(brands.Id, premium.ParentId);
            Assert.Null(brands.ParentId);
            var premiumId = premium.Id;

            // ---- alter: Ctrl+Enter on the row, change all three, Ctrl+A
            TabOffTheTextBoxes(window);
            ArrowTo(window, vm, "Premium");
            Key(window, PhysicalKey.Enter, RawInputModifiers.Control);
            Assert.True(vm.StockCategoryMaster!.IsAltering);
            Assert.Equal("Stock Category Alteration", Heading(window, "StockCategoryMasterCaption").Text);

            boxes = Boxes<StockCategoryMasterViewModel>(window);
            Assert.Equal("Premium", boxes[0].Text);            // the form came back filled
            Assert.Equal("PRM", boxes[1].Text);
            TypeInto(window, boxes[0], "Premium Grade");
            TypeInto(window, boxes[1], "PG");
            var under = Descendants(window).OfType<ComboBox>()
                .Single(c => c.IsEffectivelyVisible && c.DataContext is StockCategoryMasterViewModel);
            Assert.Equal("Brands", (under.SelectedItem as ParentStockCategoryOption)?.Category?.Name);
            PickUnderByKeys(window, o => o.IsPrimary);
            Key(window, PhysicalKey.A, RawInputModifiers.Control);

            var afterAlter = LoadBack(dir, company);
            Assert.Equal(2, afterAlter.StockCategories.Count);
            var altered = afterAlter.StockCategories.Single(x => x.Id == premiumId);
            Assert.Equal("Premium Grade", altered.Name);
            Assert.Equal("PG", altered.Alias);
            Assert.Null(altered.ParentId);

            // ---- delete: back to the list, Alt+D, Y
            BackToTheList(window, vm, "Stock Category", Screen.StockCategoryMaster);
            ArrowTo(window, vm, "Premium Grade");
            Key(window, PhysicalKey.D, RawInputModifiers.Alt);
            Assert.True(vm.IsAcceptPromptOpen);
            Key(window, PhysicalKey.Y);

            var afterDelete = LoadBack(dir, company);
            Assert.DoesNotContain(afterDelete.StockCategories, x => x.Id == premiumId);
            Assert.Single(afterDelete.StockCategories, x => x.Name == "Brands");
        }
        finally { window.Close(); Cleanup(dir); }
    }
}
