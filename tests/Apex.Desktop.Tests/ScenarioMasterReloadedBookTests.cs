using System;
using System.Collections.Generic;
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
using Apex.Ledger.Reports;
using Apex.Ledger.Services;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Apex.Desktop.Tests;

/// <summary>
/// <b>Census 2.10, wave 14 — the regrade proof.</b> The cell's three open clauses (exclusion capture, Alter,
/// Delete) driven end to end by the REAL keys, each verb in a FRESH shell that opened the book from disk through
/// Company Select, and each answer read back off ANOTHER fresh <see cref="CompanyStorage"/>. Beyond the stored ids
/// (which <c>ScenarioBudgetByKeysTests</c> already reads), this file asserts the OBSERVABLE consequence: an
/// excluded Payment leaves the scenario-aware closing balance of the ledger it posts to, and un-excluding it by
/// Alter brings the figure back.
///
/// <para><b>Fidelity (R7; ruling 14).</b> <c>help.tallysolutions.com/scenarios/</c> ("last updated November 5,
/// 2026"), re-read by content 2026-12-02: the creation fields are Name / Include actuals / Include / Exclude
/// (<i>"Select the voucher types to Exclude."</i>), and scenarios may be altered and deleted ("You can alter the
/// Scenarios whenever your business requirements change"). No "Exclude forex gain/loss" or "Exclude inventory
/// tracking" switch is on the live page. No key is named for alter or delete — those keys stay ours (IV-302).</para>
/// </summary>
public sealed class ScenarioMasterReloadedBookTests
{
    private const decimal Odd = 1234.57m;

    private static void Pump(MainWindow window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }

    private static void Key(MainWindow window, PhysicalKey key, RawInputModifiers mods = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, mods);
        Pump(window);
        window.KeyReleaseQwerty(key, mods);
        Pump(window);
    }

    private static Company ReloadFresh(string dir, string name)
    {
        SqliteConnection.ClearAllPools();
        var fresh = new CompanyStorage(dir);
        return fresh.Load(fresh.ListCompanies().Single(e => string.Equals(e.Name, name, StringComparison.Ordinal)));
    }

    /// <summary>A company on disk with one REAL Payment (Dr Office Rent / Cr Cash, 1,234.57).</summary>
    private static void SeedBook(string dir, string name)
    {
        var storage = new CompanyStorage(dir);
        var vm = new MainWindowViewModel(storage);
        vm.NewCompanyName = name;
        vm.CreateCompany();
        var c = vm.Company!;
        var rent = new Apex.Ledger.Domain.Ledger(Guid.NewGuid(), "Office Rent",
            c.FindGroupByName("Indirect Expenses")!.Id, Money.Zero, openingIsDebit: true);
        c.AddLedger(rent);
        var cash = new Apex.Ledger.Domain.Ledger(Guid.NewGuid(), "Till Cash",
            c.FindGroupByName("Cash-in-Hand")!.Id, Money.Zero, openingIsDebit: true);
        c.AddLedger(cash);
        new LedgerService(c).Post(new Voucher(Guid.NewGuid(), c.FindVoucherTypeByName("Payment")!.Id,
            c.BooksBeginFrom, new List<EntryLine>
            {
                new(rent.Id, Money.FromRupees(Odd), DrCr.Debit),
                new(cash.Id, Money.FromRupees(Odd), DrCr.Credit),
            }));
        storage.Save(c);
        SqliteConnection.ClearAllPools();
    }

    /// <summary>A FRESH shell over the folder, opened on the book by Enter on its Company Select row, then
    /// Gateway → Create → Scenario by arrows and Enter.</summary>
    private static (MainWindow Window, MainWindowViewModel Vm) FreshShellOnScenarioMaster(string dir, string name)
    {
        var vm = new MainWindowViewModel(new CompanyStorage(dir));
        var window = new MainWindow { DataContext = vm };
        window.Show();
        vm.ShowCompanySelect();
        Pump(window);
        vm.Menu.Single(m => m.Label == name).Activate();
        Pump(window);
        Assert.NotNull(vm.Company);

        vm.ShowGateway();
        Pump(window);
        ArrowToAndEnter(window, vm, "Create");
        ArrowToAndEnter(window, vm, "Scenario");
        Assert.Equal(Screen.ScenarioMaster, vm.CurrentScreen);
        return (window, vm);
    }

    private static void ArrowToAndEnter(MainWindow window, MainWindowViewModel vm, string label)
    {
        var rows = vm.Columns[vm.ActiveColumnIndex].Items.Count + 2;
        for (var i = 0; i < rows; i++)
        {
            if (vm.Columns[vm.ActiveColumnIndex].Selected?.Label == label) { Key(window, PhysicalKey.Enter); return; }
            Key(window, PhysicalKey.ArrowDown);
        }
        Assert.Fail($"'{label}' was not reachable by arrow navigation from the active column.");
    }

    private static void ArrowToRow(MainWindow window, MainWindowViewModel vm, string name)
    {
        var bound = (vm.ScenarioMaster?.Existing.Count ?? 0) + 2;
        for (var i = 0; i < bound; i++)
        {
            if (vm.MasterListScreen?.HighlightedMasterRow?.MasterName == name) return;
            Key(window, PhysicalKey.ArrowDown);
        }
        Assert.Fail($"'{name}' was not reachable by arrow navigation on the existing-scenarios list.");
    }

    private static void TypeScenarioName(MainWindow window, string name)
    {
        var box = window.GetVisualDescendants().OfType<TextBox>().Single(t => t.PlaceholderText == "e.g. Provisional");
        box.Focus();
        Pump(window);
        box.SelectAll();
        window.KeyTextInput(name);
        Pump(window);
        Assert.Equal(name, box.Text);
    }

    private static void TabToTickAndSpace(MainWindow window, Guid typeId, bool exclude)
    {
        var wantedColumn = exclude ? 1 : 0;
        for (var i = 0; i < 200; i++)
        {
            if (window.FocusManager?.GetFocusedElement() is CheckBox cb
                && cb.DataContext is ScenarioTypeRow row && row.TypeId == typeId
                && Grid.GetColumn(cb) == wantedColumn)
            {
                Key(window, PhysicalKey.Space);
                return;
            }
            Key(window, PhysicalKey.Tab);
        }
        Assert.Fail($"Tab never reached the {(exclude ? "Exclude" : "Include")} tick of voucher type {typeId}.");
    }

    private static decimal ScenarioClosing(Company book, Scenario scenario) =>
        LedgerBalances.SignedClosing(book, book.FindLedgerByName("Office Rent")!, book.BooksBeginFrom, scenario);

    /// <summary>
    /// Create-with-exclusion, Alter (rename + un-exclude) and Delete — each by keys in its own fresh shell, each
    /// read back off a fresh store, with the exclusion's effect on a scenario-aware FIGURE asserted both ways.
    /// <para>Mutations (production, reverted): (S1) <c>ScenarioMasterViewModel.Create</c> collecting no excluded
    /// ids reddens the post-create reload (<c>created.Excludes</c>); (S2) <c>Alter</c> writing the BEFORE
    /// exclusion set back reddens the post-alter reload (<c>altered.Excludes</c>); (S3)
    /// <c>ScenarioMasterViewModel.DeleteMaster</c> not removing the scenario reddens the final
    /// <c>Assert.Empty(afterDelete.Scenarios)</c>. All three measured 2026-12-02.</para>
    /// </summary>
    [AvaloniaFact]
    public void Exclusion_alter_and_delete_by_keys_each_survive_a_fresh_shell_and_move_the_scenario_figure()
    {
        const string co = "W14 Scenario Regrade Co";
        var dir = Path.Combine(Path.GetTempPath(), "ApexW14Scn_" + Guid.NewGuid().ToString("N"));
        MainWindow? window = null;
        try
        {
            SeedBook(dir, co);
            var paymentId = ReloadFresh(dir, co).FindVoucherTypeByName("Payment")!.Id;

            // ---- (1) CREATE with Payment EXCLUDED, in a fresh shell
            (window, var vm) = FreshShellOnScenarioMaster(dir, co);
            Assert.False(vm.ScenarioMaster!.IsAltering);
            Assert.True(vm.ScenarioMaster.IncludeActuals);
            TypeScenarioName(window, "Forecast");
            TabToTickAndSpace(window, paymentId, exclude: true);
            Key(window, PhysicalKey.A, RawInputModifiers.Control);
            Assert.Contains("created", vm.ScenarioMaster!.Message ?? string.Empty);
            window.Close();
            window = null;

            var afterCreate = ReloadFresh(dir, co);
            var created = afterCreate.FindScenarioByName("Forecast")!;
            Assert.True(created.Excludes(paymentId));
            // The OBSERVABLE consequence: actual books carry the Payment, the scenario does not.
            Assert.Equal(Odd, LedgerBalances.SignedClosing(afterCreate,
                afterCreate.FindLedgerByName("Office Rent")!, afterCreate.BooksBeginFrom));
            Assert.Equal(0m, ScenarioClosing(afterCreate, created));

            // ---- (2) ALTER: rename and UN-exclude Payment, in another fresh shell
            (window, vm) = FreshShellOnScenarioMaster(dir, co);
            ArrowToRow(window, vm, "Forecast");
            Key(window, PhysicalKey.Enter, RawInputModifiers.Control);
            Assert.True(vm.ScenarioMaster!.IsAltering);
            Assert.True(vm.ScenarioMaster.Types.Single(t => t.TypeId == paymentId).Exclude,
                "The alteration screen must open with the stored exclusion ticked.");
            TypeScenarioName(window, "Forecast Revised");
            TabToTickAndSpace(window, paymentId, exclude: true);
            Key(window, PhysicalKey.A, RawInputModifiers.Control);
            Assert.Contains("altered", vm.ScenarioMaster!.Message ?? string.Empty, StringComparison.OrdinalIgnoreCase);
            window.Close();
            window = null;

            var afterAlter = ReloadFresh(dir, co);
            var altered = Assert.Single(afterAlter.Scenarios);
            Assert.Equal(created.Id, altered.Id);
            Assert.Equal("Forecast Revised", altered.Name);
            Assert.False(altered.Excludes(paymentId));
            Assert.Equal(Odd, ScenarioClosing(afterAlter, altered));

            // ---- (3) DELETE with Alt+D then Y, in a third fresh shell
            (window, vm) = FreshShellOnScenarioMaster(dir, co);
            ArrowToRow(window, vm, "Forecast Revised");
            Key(window, PhysicalKey.D, RawInputModifiers.Alt);
            Assert.True(vm.IsAcceptPromptOpen);
            Key(window, PhysicalKey.Y);
            Assert.Contains("deleted", vm.Notice ?? string.Empty);
            window.Close();
            window = null;

            var afterDelete = ReloadFresh(dir, co);
            Assert.Empty(afterDelete.Scenarios);
            // The Payment itself is untouched by any of it.
            Assert.Equal(Odd, LedgerBalances.SignedClosing(afterDelete,
                afterDelete.FindLedgerByName("Office Rent")!, afterDelete.BooksBeginFrom));
        }
        finally
        {
            window?.Close();
            try
            {
                SqliteConnection.ClearAllPools();
                if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
