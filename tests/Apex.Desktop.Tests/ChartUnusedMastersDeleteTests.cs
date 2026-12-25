using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Apex.Desktop.Services;
using Apex.Desktop.ViewModels;
using Apex.Desktop.Views;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Services;
using DomainLedger = Apex.Ledger.Domain.Ledger;

namespace Apex.Desktop.Tests;

/// <summary>
/// Census 2.13, both open clauses, by real keys on a reloaded book: "(a) LEDGERS ONLY" and "(b) VIEW-ONLY".
///
/// <para>Vendor, read by content 2026-12-24. help.tallysolutions.com/tally-prime/charts-of-accounts-tally/: <i>"press
/// Ctrl+J (Exception Reports) &gt; Show Unused and press Enter. In the List of Ledgers (Unused) screen, select one or
/// more ledgers using Spacebar and press Alt+D (Delete). Press Y to accept deletion."</i>, <i>"press F10 (Other
/// Master)"</i>, and what cannot be deleted: a predefined master, one with transactions, one another master uses.
/// help.tallysolutions.com/stock-items-faq/: <i>"Open Chart of Accounts &gt; Stock Items. Press Ctrl+J ... Show Unused.
/// Press F2 (Period)"</i> and <i>"Press F5 (Stock Item View) ... Select the required stock items using Spacebar &gt;
/// press Alt+D"</i>. Ours: all-or-nothing on a refused batch (IV-651) and the period rule (IV-650).</para>
///
/// <para>Every deletion is asserted on the masters SQLite returns through a fresh store.</para>
/// </summary>
public sealed class ChartUnusedMastersDeleteTests
{
    private static readonly string[] Parties = { "Alpha Party", "Beta Party", "Gamma Party", "Traded Party" };

    private static void SeedLedgers(Company c)
    {
        var debtors = c.FindGroupByName("Sundry Debtors")!.Id;
        foreach (var name in Parties)
            c.AddLedger(new DomainLedger(Guid.NewGuid(), name, debtors, Money.Zero, true));
        var sales = new DomainLedger(Guid.NewGuid(), "Sales Qd", c.FindGroupByName("Sales Accounts")!.Id, Money.Zero, false);
        c.AddLedger(sales);
        new LedgerService(c).Post(new Voucher(Guid.NewGuid(), c.FindVoucherTypeByName("Journal")!.Id,
            c.BooksBeginFrom.AddDays(3), new[]
            {
                new EntryLine(c.FindLedgerByName("Traded Party")!.Id, Money.FromRupees(1_000.01m), DrCr.Debit),
                new EntryLine(sales.Id, Money.FromRupees(1_000.01m), DrCr.Credit),
            }));
    }

    private static void SeedStock(Company c)
    {
        var inventory = new InventoryService(c);
        var unit = inventory.CreateSimpleUnit("nos", "Numbers");
        var goods = inventory.CreateStockGroup("Goods");
        var spares = inventory.CreateStockGroup("Spares", goods.Id);
        var main = c.Godowns.Single(g => g.IsMainLocation).Id;
        inventory.CreateStockItem("Idle Bolt", goods.Id, unit.Id);
        inventory.CreateStockItem("Idle Nut", spares.Id, unit.Id);
        var opened = inventory.CreateStockItem("Opened Washer", goods.Id, unit.Id);
        inventory.AddOpeningBalance(opened.Id, main, 1_250m, Money.FromRupees(3.01m));
        inventory.AddOpeningBalance(opened.Id, main, 250m, Money.FromRupees(5.05m));
        var moved = inventory.CreateStockItem("Moved Rivet", goods.Id, unit.Id);
        new InventoryPostingService(c).Post(new InventoryVoucher(Guid.NewGuid(),
            c.FindVoucherTypeByName("Receipt Note")!.Id, c.BooksBeginFrom.AddDays(20),
            new[] { new InventoryAllocation(moved.Id, main, 7m, StockDirection.Inward, Money.FromRupees(2.03m)) }));
        var gear = inventory.CreateStockItem("Bom Gear", goods.Id, unit.Id);
        var tooth = inventory.CreateStockItem("Bom Tooth", spares.Id, unit.Id);
        new BomService(c).CreateBom(gear.Id, "Standard", 1m,
            new[] { new BomLine(BomLineType.Component, tooth.Id, 12m) });
    }

    private static string[] Ledgers(MainWindowViewModel vm) =>
        vm.ChartOfAccounts!.Rows.Where(r => r.LedgerId is not null).Select(r => r.Name).ToArray();

    private static string[] Items(MainWindowViewModel vm) =>
        vm.ChartOfAccounts!.Rows.Where(r => r.StockItemId is not null).Select(r => r.Name).ToArray();

    // =============================================================================== (b) VIEW-ONLY, on ledgers

    /// <summary>The vendor's whole ledger recipe: Ctrl+J, Show Unused, Enter, Spacebar twice, Alt+D, Y.</summary>
    [AvaloniaFact]
    public void Two_unused_ledgers_ticked_with_Spacebar_are_deleted_with_AltD_then_Y()
    {
        using var book = new QdMasterBook("Qd Ledger Delete Co", SeedLedgers);
        var before = book.Reload().Ledgers.Select(l => l.Name).ToHashSet();
        var (w, vm) = book.Open();
        try
        {
            QdMasterBook.OpenChart(w, vm);
            QdMasterBook.ShowUnused(w, vm);
            Assert.Equal("List of Ledgers (Unused)", vm.ScreenTitle);
            Assert.DoesNotContain("Traded Party", Ledgers(vm));

            QdMasterBook.Tick(w, vm, "Alpha Party", "Gamma Party");
            Assert.Contains("2 ledgers selected. Alt+D deletes them.", QdMasterBook.Texts(w));
            Assert.Equal(2, QdMasterBook.Named<ItemsControl>(w, "ChartRows").GetVisualDescendants()
                .OfType<TextBlock>().Count(t => t.Text == "✓" && t.IsEffectivelyVisible));

            KdKeys.Press(w, PhysicalKey.D, RawInputModifiers.Alt);
            Assert.True(vm.IsAcceptPromptOpen);
            Assert.StartsWith("Delete the 2 selected ledgers? This cannot be undone. (Y/N)", vm.AcceptPromptText);
            Assert.EndsWith("'Alpha Party', 'Gamma Party'", vm.AcceptPromptText);
            Assert.Contains("Alpha Party", book.Reload().Ledgers.Select(l => l.Name));   // nothing before the Y

            KdKeys.Press(w, PhysicalKey.Y);
            Assert.Equal("2 ledgers 'Alpha Party', 'Gamma Party' deleted.", vm.Notice);
            Assert.DoesNotContain("Alpha Party", Ledgers(vm));
            Assert.Contains("Beta Party", Ledgers(vm));

            before.ExceptWith(new[] { "Alpha Party", "Gamma Party" });
            Assert.Equal(before.Order(), book.Reload().Ledgers.Select(l => l.Name).Order());
        }
        finally { w.Close(); }
    }

    /// <summary>A predefined ledger and a used one in the selection: both named, nothing deleted, no question asked.
    /// "Cash" is unused here, so it IS on the Unused list and only the guard stops it.</summary>
    [AvaloniaFact]
    public void A_predefined_or_used_ledger_in_the_selection_is_refused_by_name_and_nothing_is_deleted()
    {
        using var book = new QdMasterBook("Qd Refuse Co", SeedLedgers);
        var (w, vm) = book.Open();
        try
        {
            QdMasterBook.OpenChart(w, vm);
            QdMasterBook.Tick(w, vm, "Alpha Party", "Cash", "Traded Party");
            KdKeys.Press(w, PhysicalKey.D, RawInputModifiers.Alt);

            Assert.False(vm.IsAcceptPromptOpen);
            Assert.Contains("'Cash' is a predefined ledger and cannot be deleted.", vm.Notice);
            Assert.Contains("Cannot delete ledger 'Traded Party': 1 voucher has already been posted against it.", vm.Notice);
            Assert.Contains("Nothing was deleted.", vm.Notice);
            KdKeys.Press(w, PhysicalKey.Y);
            Assert.Equal(new[] { "Alpha Party", "Cash", "Traded Party" }, book.Reload().Ledgers.Select(l => l.Name)
                .Where(n => n is "Alpha Party" or "Cash" or "Traded Party").Order());

            // Clear the two that cannot go, and the third does.
            QdMasterBook.Tick(w, vm, "Cash", "Traded Party");
            KdKeys.Press(w, PhysicalKey.D, RawInputModifiers.Alt);
            Assert.Equal("Delete ledger 'Alpha Party'? This cannot be undone. (Y/N)", vm.AcceptPromptText);
            KdKeys.Press(w, PhysicalKey.Y);
            var after = book.Reload();
            Assert.Null(after.FindLedgerByName("Alpha Party"));
            Assert.NotNull(after.FindLedgerByName("Cash"));
            Assert.NotNull(after.FindLedgerByName("Traded Party"));
        }
        finally { w.Close(); }
    }

    /// <summary>N keeps every ledger and the ticks, and the dismissed question cannot be answered later.</summary>
    [AvaloniaFact]
    public void N_deletes_nothing_and_disarms_the_batch()
    {
        using var book = new QdMasterBook("Qd No Co", SeedLedgers);
        var (w, vm) = book.Open();
        try
        {
            QdMasterBook.OpenChart(w, vm);
            QdMasterBook.Tick(w, vm, "Alpha Party", "Beta Party");
            KdKeys.Press(w, PhysicalKey.D, RawInputModifiers.Alt);
            Assert.True(vm.IsAcceptPromptOpen);
            KdKeys.Press(w, PhysicalKey.Space);                         // the ticks cannot move under the question
            KdKeys.Press(w, PhysicalKey.N);
            Assert.False(vm.IsAcceptPromptOpen);
            KdKeys.Press(w, PhysicalKey.Y);
            Assert.Equal(2, vm.ChartOfAccounts!.SelectedRows.Count);
            Assert.All(Parties, p => Assert.NotNull(book.Reload().FindLedgerByName(p)));
        }
        finally { w.Close(); }
    }

    /// <summary>The book can change while the question is up. Y asks every guard again: one ledger used since then stops
    /// the whole batch, and neither the book nor SQLite loses the other.</summary>
    [AvaloniaFact]
    public void Y_asks_every_guard_again_before_it_deletes_anything()
    {
        using var book = new QdMasterBook("Qd Reask Co", SeedLedgers);
        var (w, vm) = book.Open();
        try
        {
            QdMasterBook.OpenChart(w, vm);
            QdMasterBook.Tick(w, vm, "Alpha Party", "Beta Party");
            KdKeys.Press(w, PhysicalKey.D, RawInputModifiers.Alt);
            Assert.True(vm.IsAcceptPromptOpen);

            var c = vm.Company!;
            new LedgerService(c).Post(new Voucher(Guid.NewGuid(), c.FindVoucherTypeByName("Journal")!.Id,
                c.BooksBeginFrom.AddDays(4), new[]
                {
                    new EntryLine(c.FindLedgerByName("Beta Party")!.Id, Money.FromRupees(9.99m), DrCr.Debit),
                    new EntryLine(c.FindLedgerByName("Sales Qd")!.Id, Money.FromRupees(9.99m), DrCr.Credit),
                }));

            KdKeys.Press(w, PhysicalKey.Y);
            Assert.Contains("Cannot delete ledger 'Beta Party': 1 voucher has already been posted against it.", vm.Notice);
            Assert.NotNull(c.FindLedgerByName("Alpha Party"));
            Assert.NotNull(c.FindLedgerByName("Beta Party"));
            Assert.NotNull(book.Reload().FindLedgerByName("Alpha Party"));
        }
        finally { w.Close(); }
    }

    /// <summary>🔴 A tick on a row a filter then hides is dropped: Alt+D must never delete what is not on screen.</summary>
    [AvaloniaFact]
    public void A_ticked_ledger_the_filter_hides_is_no_longer_selected()
    {
        using var book = new QdMasterBook("Qd Hidden Co", SeedLedgers);
        var (w, vm) = book.Open();
        try
        {
            QdMasterBook.OpenChart(w, vm);
            QdMasterBook.Tick(w, vm, "Alpha Party", "Traded Party");
            QdMasterBook.ShowUnused(w, vm);
            Assert.Equal(new[] { "Alpha Party" }, vm.ChartOfAccounts!.SelectedRows.Select(r => r.Name));
            Assert.Contains("1 ledger selected. Alt+D deletes it.", QdMasterBook.Texts(w));

            KdKeys.Press(w, PhysicalKey.D, RawInputModifiers.Alt);
            KdKeys.Press(w, PhysicalKey.Y);
            Assert.Null(book.Reload().FindLedgerByName("Alpha Party"));
            Assert.NotNull(book.Reload().FindLedgerByName("Traded Party"));
        }
        finally { w.Close(); }
    }

    /// <summary>A group on the ledger chart is a head, not a listed master: Spacebar refuses it by name.</summary>
    [AvaloniaFact]
    public void Spacebar_on_a_group_of_the_ledger_chart_says_why_it_selects_nothing()
    {
        using var book = new QdMasterBook("Qd Head Co", SeedLedgers);
        var (w, vm) = book.Open();
        try
        {
            QdMasterBook.OpenChart(w, vm);
            QdMasterBook.Tick(w, vm, "Sundry Debtors");
            Assert.Empty(vm.ChartOfAccounts!.SelectedRows);
            Assert.Equal("'Sundry Debtors' cannot be selected: Spacebar selects ledgers on this list. "
                + "Press F10 and choose Groups to select groups.", vm.Notice);
        }
        finally { w.Close(); }
    }

    // =============================================================================== (a) LEDGERS ONLY: stock items

    /// <summary>Chart of Accounts, F10, Stock Items, Show Unused, Spacebar, Alt+D, Y. Only items nothing names are
    /// listed, and the two ticked ones are gone from SQLite.</summary>
    [AvaloniaFact]
    public void Unused_stock_items_are_listed_and_deleted_together()
    {
        using var book = new QdMasterBook("Qd Stock Delete Co", SeedStock);
        var (w, vm) = book.Open();
        try
        {
            QdMasterBook.OpenChart(w, vm);
            QdMasterBook.OpenOtherMaster(w, vm, "Stock Items");
            Assert.Equal("Chart of Accounts: Stock Items", vm.ScreenTitle);
            Assert.Equal(6, Items(vm).Length);

            QdMasterBook.ShowUnused(w, vm);
            Assert.Equal("List of Stock Items (Unused)", vm.ScreenTitle);
            Assert.Equal(new[] { "Idle Bolt", "Idle Nut" }, Items(vm));

            QdMasterBook.Tick(w, vm, "Idle Bolt", "Idle Nut");
            KdKeys.Press(w, PhysicalKey.D, RawInputModifiers.Alt);
            Assert.StartsWith("Delete the 2 selected stock items?", vm.AcceptPromptText);
            KdKeys.Press(w, PhysicalKey.Y);
            Assert.Equal("2 stock items 'Idle Bolt', 'Idle Nut' deleted.", vm.Notice);
            Assert.Contains("Every stock item in this company has been used — nothing is unused.", QdMasterBook.Texts(w));

            Assert.Equal(new[] { "Bom Gear", "Bom Tooth", "Moved Rivet", "Opened Washer" },
                book.Reload().StockItems.Select(i => i.Name).Order());
        }
        finally { w.Close(); }
    }

    /// <summary>F5 (Stock Item View): the flat list with the vendor's columns, and Spacebar + Alt+D refuse every item
    /// that moved, opened or is on a bill of materials, each by name.</summary>
    [AvaloniaFact]
    public void F5_shows_the_stock_item_view_and_used_items_are_refused_by_name()
    {
        using var book = new QdMasterBook("Qd Stock View Co", SeedStock);
        var (w, vm) = book.Open();
        try
        {
            QdMasterBook.OpenChart(w, vm);
            QdMasterBook.OpenOtherMaster(w, vm, "Stock Items");
            KdKeys.Press(w, PhysicalKey.F5);
            Assert.Equal(Screen.ChartOfAccounts, vm.CurrentScreen);     // not a Payment voucher
            Assert.Equal(new[] { "Bom Gear", "Bom Tooth", "Idle Bolt", "Idle Nut", "Moved Rivet", "Opened Washer" },
                vm.ChartOfAccounts!.Rows.Select(r => r.Name));

            // 1,250 at 3.01 = 3,762.50; 250 at 5.05 = 1,262.50; together 1,500 worth 5,025.00, so 3.35 each.
            var texts = QdMasterBook.Texts(w);
            foreach (var expected in new[] { "Group", "Units", "Opening Qty", "Rate", "Opening Balance", "Goods", "nos",
                         "1,500", "3.35", "5,025.00" })
                Assert.Contains(expected, texts);

            // The four extra columns must not starve the name on a small laptop (1280 x 720).
            w.Width = 1280;
            KdKeys.Pump(w);
            var nameCell = QdMasterBook.Named<ItemsControl>(w, "ChartRows").GetVisualDescendants().OfType<TextBlock>()
                .First(t => t.Text == "Opened Washer");
            Assert.InRange(nameCell.Bounds.Width, 160, 2_000);

            QdMasterBook.Tick(w, vm, "Bom Tooth", "Moved Rivet", "Opened Washer");
            KdKeys.Press(w, PhysicalKey.D, RawInputModifiers.Alt);
            Assert.False(vm.IsAcceptPromptOpen);
            foreach (var name in new[] { "Bom Tooth", "Moved Rivet", "Opened Washer" })
                Assert.Contains($"Cannot delete stock item '{name}'", vm.Notice);

            QdMasterBook.Tick(w, vm, "Idle Nut");                       // a fourth: the refusal shortens to the names
            QdMasterBook.Tick(w, vm, "Bom Gear");
            KdKeys.Press(w, PhysicalKey.D, RawInputModifiers.Alt);
            Assert.Contains("Cannot delete 4 of the 5 selected stock items", vm.Notice);
            Assert.Contains("'Bom Gear', 'Bom Tooth', 'Moved Rivet', 'Opened Washer'", vm.Notice);
            Assert.DoesNotContain("Idle Nut", vm.Notice);
            Assert.Equal(6, book.Reload().StockItems.Count);
        }
        finally { w.Close(); }
    }

    /// <summary>F2 (Period): an item whose only entry is outside the period joins the list, an item with an opening
    /// balance does not, and Alt+D still refuses the first because the delete guard has no period (IV-650).</summary>
    [AvaloniaFact]
    public void F2_sets_the_period_of_the_unused_list_and_the_delete_still_asks_the_whole_book()
    {
        using var book = new QdMasterBook("Qd Stock Period Co", SeedStock);
        var begin = book.Reload().BooksBeginFrom;
        var (w, vm) = book.Open();
        try
        {
            QdMasterBook.OpenChart(w, vm);
            QdMasterBook.OpenOtherMaster(w, vm, "Stock Items");
            KdKeys.Press(w, PhysicalKey.F2);
            Assert.Equal(Screen.ChartOfAccounts, vm.CurrentScreen);     // no period on the full list
            QdMasterBook.ShowUnused(w, vm);

            KdKeys.Press(w, PhysicalKey.F2);
            Assert.Equal(Screen.ChartPeriod, vm.CurrentScreen);
            var from = QdMasterBook.Named<TextBox>(w, "ChartPeriodFrom");
            var to = QdMasterBook.Named<TextBox>(w, "ChartPeriodTo");
            Assert.True(from.IsFocused);
            Assert.Equal(ApexDate.Format(begin), from.Text);

            QdMasterBook.TypeInto(w, from, ApexDate.Format(begin.AddDays(40)));
            QdMasterBook.TypeInto(w, to, ApexDate.Format(begin.AddDays(30)));
            KdKeys.Press(w, PhysicalKey.Enter);
            Assert.Equal(Screen.ChartPeriod, vm.CurrentScreen);         // refused, still open, says why
            Assert.Contains("The period cannot end before it starts.", QdMasterBook.Texts(w));

            QdMasterBook.TypeInto(w, from, ApexDate.Format(begin.AddDays(21)));
            KdKeys.Press(w, PhysicalKey.Enter);
            Assert.Equal(Screen.ChartOfAccounts, vm.CurrentScreen);
            Assert.Equal(new[] { "Idle Bolt", "Moved Rivet", "Idle Nut" }, Items(vm));

            QdMasterBook.Tick(w, vm, "Moved Rivet");
            KdKeys.Press(w, PhysicalKey.D, RawInputModifiers.Alt);
            Assert.False(vm.IsAcceptPromptOpen);
            Assert.StartsWith("Cannot delete stock item 'Moved Rivet': 1 entry references it", vm.Notice);
            Assert.Equal(6, book.Reload().StockItems.Count);
        }
        finally { w.Close(); }
    }

    /// <summary>With nothing ticked Alt+D is the highlighted item; Enter opens one for alteration; and the exported file
    /// carries the stock columns.</summary>
    [AvaloniaFact]
    public void The_highlighted_stock_item_is_exported_deleted_and_altered()
    {
        using var book = new QdMasterBook("Qd Stock Single Co", SeedStock);
        var (w, vm) = book.Open();
        try
        {
            QdMasterBook.OpenChart(w, vm);
            QdMasterBook.OpenOtherMaster(w, vm, "Stock Items");

            KdKeys.Press(w, PhysicalKey.E, RawInputModifiers.Control);
            Assert.NotNull(vm.ExportPanel);
            vm.ExportPanel!.Folder = book.Dir;                          // the temp folder, not the user's Documents
            vm.ExportPanel.FileName = "QdChart";
            KdKeys.Press(w, PhysicalKey.A, RawInputModifiers.Control);
            var csv = File.ReadAllText(Directory.GetFiles(book.Dir, "QdChart*.csv").Single());
            Assert.Contains("Name,Type,Under,Units,Opening Qty,Rate,Opening Value", csv);
            Assert.Contains("Opened Washer,Stock Item,Goods,nos,1500,3.35,5025", csv.Replace(".00", ""));
            KdKeys.Press(w, PhysicalKey.Escape);
            Assert.Equal(Screen.ChartOfAccounts, vm.CurrentScreen);

            QdMasterBook.ArrowToRow(w, vm, "Idle Bolt");
            KdKeys.Press(w, PhysicalKey.D, RawInputModifiers.Alt);
            Assert.Equal("Delete stock item 'Idle Bolt'? This cannot be undone. (Y/N)", vm.AcceptPromptText);
            KdKeys.Press(w, PhysicalKey.Y);
            Assert.DoesNotContain("Idle Bolt", Items(vm));              // off the pane as well as off the book
            Assert.Null(book.Reload().FindStockItemByName("Idle Bolt"));

            QdMasterBook.ArrowToRow(w, vm, "Idle Nut");
            KdKeys.Press(w, PhysicalKey.Enter);
            Assert.Equal(Screen.StockItemMaster, vm.CurrentScreen);
            Assert.True(vm.StockItemMaster!.IsAltering);
            Assert.Equal("Idle Nut", vm.StockItemMaster.Name);
        }
        finally { w.Close(); }
    }

    // =============================================================================== groups, the page's third master

    /// <summary>The same page names groups beside ledgers and stock items. An empty custom group goes; a predefined one
    /// is refused by name.</summary>
    [AvaloniaFact]
    public void Unused_groups_are_deleted_and_a_predefined_one_is_refused_by_name()
    {
        using var book = new QdMasterBook("Qd Group Co", c =>
        {
            var service = new GroupService(c);
            var debtors = c.FindGroupByName("Sundry Debtors")!.Id;
            service.CreateGroup("North Zone", debtors);
            service.CreateGroup("South Zone", debtors);
            c.AddLedger(new DomainLedger(Guid.NewGuid(), "South Party", c.FindGroupByName("South Zone")!.Id, Money.Zero, true));
        });
        var (w, vm) = book.Open();
        try
        {
            QdMasterBook.OpenChart(w, vm);
            QdMasterBook.OpenOtherMaster(w, vm, "Groups");
            QdMasterBook.ShowUnused(w, vm);
            Assert.Equal("List of Groups (Unused)", vm.ScreenTitle);
            Assert.DoesNotContain(vm.ChartOfAccounts!.Rows, r => r.Name == "South Zone");

            QdMasterBook.Tick(w, vm, "North Zone", "Suspense A/c");
            KdKeys.Press(w, PhysicalKey.D, RawInputModifiers.Alt);
            Assert.False(vm.IsAcceptPromptOpen);
            Assert.Contains("'Suspense A/c' is a predefined group and cannot be deleted.", vm.Notice);

            QdMasterBook.Tick(w, vm, "Suspense A/c");
            KdKeys.Press(w, PhysicalKey.D, RawInputModifiers.Alt);
            KdKeys.Press(w, PhysicalKey.Y);
            var after = book.Reload();
            Assert.Null(after.FindGroupByName("North Zone"));
            Assert.NotNull(after.FindGroupByName("South Zone"));
            Assert.NotNull(after.FindGroupByName("Suspense A/c"));
        }
        finally { w.Close(); }
    }

    // =============================================================================== the pane follows the highlight

    /// <summary>🔴 The highlight is a bound flag, not focus, so the pane never followed it. With a Spacebar that marks
    /// rows for deletion, a highlight below the fold is a row deleted unseen.</summary>
    [AvaloniaFact]
    public void The_highlighted_row_stays_on_screen()
    {
        using var book = new QdMasterBook("Qd Scroll Co", c =>
        {
            for (var i = 0; i < 60; i++)
                c.AddLedger(new DomainLedger(Guid.NewGuid(), $"Party {i:00}",
                    c.FindGroupByName("Sundry Debtors")!.Id, Money.Zero, true));
        });
        var (w, vm) = book.Open();
        try
        {
            QdMasterBook.OpenChart(w, vm);
            KdKeys.Press(w, PhysicalKey.F5);                            // Ledger View
            QdMasterBook.ArrowToRow(w, vm, "Party 55");

            var list = QdMasterBook.Named<ItemsControl>(w, "ChartRows");
            var row = list.ContainerFromIndex(vm.ChartOfAccounts!.HighlightedIndex)!;
            var scroller = list.GetVisualAncestors().OfType<ScrollViewer>().First();
            Assert.True(scroller.Extent.Height > scroller.Viewport.Height, "premise: the list does not fit");
            var top = row.TranslatePoint(new Point(0, 0), scroller)!.Value.Y;
            Assert.InRange(top, 0, scroller.Viewport.Height - row.Bounds.Height);
        }
        finally { w.Close(); }
    }

    /// <summary>🔴 The usual delete ticks a row and deletes it while it is highlighted, so the highlight falls to the
    /// top of the list. The pane must go with it, or the next Spacebar ticks a master nobody can see.</summary>
    [AvaloniaFact]
    public void After_a_delete_and_after_F5_the_highlighted_row_is_on_screen()
    {
        using var book = new QdMasterBook("Qd Scroll Delete Co", c =>
        {
            for (var i = 0; i < 60; i++)
                c.AddLedger(new DomainLedger(Guid.NewGuid(), $"Party {i:00}",
                    c.FindGroupByName("Sundry Debtors")!.Id, Money.Zero, true));
        });
        var (w, vm) = book.Open();
        try
        {
            QdMasterBook.OpenChart(w, vm);
            QdMasterBook.Tick(w, vm, "Party 50", "Party 55");
            KdKeys.Press(w, PhysicalKey.D, RawInputModifiers.Alt);
            KdKeys.Press(w, PhysicalKey.Y);
            Assert.Null(book.Reload().FindLedgerByName("Party 55"));
            AssertHighlightOnScreen(w, vm);

            KdKeys.Press(w, PhysicalKey.F5);                            // Ledger View, then back to the longer tree
            QdMasterBook.ArrowToRow(w, vm, "Party 59");
            KdKeys.Press(w, PhysicalKey.F5);
            Assert.Equal("Party 59", vm.ChartOfAccounts!.HighlightedRow!.Name);
            AssertHighlightOnScreen(w, vm);
        }
        finally { w.Close(); }
    }

    private static void AssertHighlightOnScreen(MainWindow w, MainWindowViewModel vm)
    {
        KdKeys.Pump(w);
        var list = QdMasterBook.Named<ItemsControl>(w, "ChartRows");
        var row = list.ContainerFromIndex(vm.ChartOfAccounts!.HighlightedIndex)!;
        var scroller = list.GetVisualAncestors().OfType<ScrollViewer>().First();
        Assert.True(scroller.Extent.Height > scroller.Viewport.Height, "premise: the list does not fit");
        Assert.InRange(row.TranslatePoint(new Point(0, 0), scroller)!.Value.Y, 0,
            scroller.Viewport.Height - row.Bounds.Height);
    }

    /// <summary>Off the chart F10 is still Other Vouchers and F5 still opens a Payment.</summary>
    [AvaloniaFact]
    public void F10_and_F5_keep_their_meaning_everywhere_else()
    {
        using var book = new QdMasterBook("Qd Keys Co", SeedLedgers);
        var (w, vm) = book.Open();
        try
        {
            KdKeys.Press(w, PhysicalKey.F10);
            Assert.NotEqual(Screen.ChartOtherMasterMenu, vm.CurrentScreen);
            Assert.Contains(vm.Menu, m => m.Label == "Memorandum");
            KdKeys.Press(w, PhysicalKey.F5);
            Assert.Equal(Screen.VoucherEntry, vm.CurrentScreen);
        }
        finally { w.Close(); }
    }
}
