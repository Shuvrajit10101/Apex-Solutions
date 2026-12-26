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
using Apex.Ledger.Reports;
using Apex.Ledger.Services;
using Apex.Desktop.Services;
using Apex.Desktop.ViewModels;
using Apex.Desktop.Views;
using Xunit;

namespace Apex.Desktop.Tests;

/// <summary>
/// <b>Census rows 5.3 and 5.5: Alt+D then Y honours the voucher type's <i>"Numbering behaviour on the
/// insertion/deletion"</i>, and the operator can choose that behaviour on the Voucher Type screen.</b>
///
/// <para><b>Fidelity (R7, ruling 14).</b> <c>help.tallysolutions.com/use-voucher-numbering-methods/</c>, last
/// updated 2026-11-20, opened by content on 2026-12-26. Under <i>Automatic</i>: <i>"you can select the Numbering
/// behaviour on the insertion/deletion to Renumber Vouchers or Retain Original Voucher No. as required"</i>.
/// <i>Renumber Vouchers</i>: <i>"Example: If the sequence is 1, 2, 3 and voucher 2 is deleted, the remaining
/// vouchers are renumbered as 1, 2."</i> <i>Retain Original Voucher No.</i>: <i>"Deleting voucher 2 from the
/// sequence 1, 2, 3 will result in a sequence of 1, 3."</i></para>
///
/// <para><b>What is read.</b> The Day Book of the book RELOADED through a fresh <see cref="CompanyStorage"/>
/// (which document carries which number), and the Day Book rows on screen after the deletion. Every act under
/// test is a key press through the real window handler: the walk to the Day Book, the highlight, Alt+D, Y, and,
/// for the second option, the walk to Voucher Type Alteration and the picker.</para>
///
/// <para><b>Ours</b>: the refusal when a later voucher of the type is a filed document
/// (<c>docs/invented-vs-cloned.md</c> IV-690). The page says nothing about filed documents.</para>
/// </summary>
public sealed class RdVoucherDeletionNumberingTests
{
    private static (MainWindow Window, MainWindowViewModel Vm, string Dir) NewWindow(string company)
    {
        var dir = Path.Combine(Path.GetTempPath(), "ApexRdDelNum_" + Guid.NewGuid().ToString("N"));
        var vm = new MainWindowViewModel(new CompanyStorage(dir));
        vm.NewCompanyName = company;
        vm.CreateCompany();
        vm.ShowGateway();

        var window = new MainWindow { DataContext = vm, Width = 1440, Height = 900 };
        window.Show();
        Pump(window);
        return (window, vm, dir);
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

    private static void Cleanup(MainWindow window, string dir)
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

    private static Company LoadBack(string dir, string company)
    {
        var storage = new CompanyStorage(dir);
        return storage.Load(new CompanyEntry(company, storage.PathForName(company)));
    }

    private static IEnumerable<Visual> Descendants(Visual v)
    {
        foreach (var c in v.GetVisualChildren())
        {
            yield return c;
            foreach (var g in Descendants(c)) yield return g;
        }
    }

    private static string? ActiveLabel(MainWindowViewModel vm) =>
        vm.Columns[vm.ActiveColumnIndex].Selected?.Label;

    /// <summary>Arrow down the active menu column to <paramref name="label"/> and press Enter. Bounded.</summary>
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

    /// <summary>
    /// Three Receipts of 100, 200 and 300 on three consecutive days, each keyed on the real voucher screen and
    /// accepted with Ctrl+A, so they are numbered by the shipped numbering path. The amount identifies the
    /// document in every assertion.
    /// </summary>
    private static List<Voucher> SeedThreeReceipts(MainWindow window, MainWindowViewModel vm)
    {
        vm.ShowLedgerMaster();
        vm.LedgerMaster!.Name = "Capital A/c";
        vm.LedgerMaster!.SelectedGroup = vm.Company!.FindGroupByName("Capital Account");
        Key(window, PhysicalKey.A, RawInputModifiers.Control);
        var capital = vm.Company!.FindLedgerByName("Capital A/c")!;
        var cash = vm.Company!.FindLedgerByName("Cash")!;

        var day = vm.Company!.FinancialYearStart.AddDays(5);
        foreach (var amount in new[] { "100", "200", "300" })
        {
            vm.OpenVoucher(VoucherBaseType.Receipt);
            var e = vm.VoucherEntry!;
            e.Date = day;
            e.Lines[0].SelectedLedger = cash;
            e.Lines[0].Side = DrCr.Debit;
            e.Lines[0].AmountText = amount;
            e.Lines[1].SelectedLedger = capital;
            e.Lines[1].Side = DrCr.Credit;
            e.Lines[1].AmountText = amount;
            Key(window, PhysicalKey.A, RawInputModifiers.Control);
            day = day.AddDays(1);
        }

        var receipts = vm.Company!.Vouchers.ToList();
        Assert.Equal(new[] { 1, 2, 3 }, receipts.Select(v => v.Number).ToArray());
        return receipts;
    }

    /// <summary>Gateway, Day Book, then arrow to the row of <paramref name="voucherId"/>. Keys only, bounded.</summary>
    private static void WalkToDayBookRow(MainWindow window, MainWindowViewModel vm, Guid voucherId)
    {
        vm.ShowGateway();
        Pump(window);
        ArrowToAndEnter(window, vm, "Day Book");
        Assert.NotNull(vm.Reports);

        var rows = vm.Reports!.Rows.Count + 2;
        for (var i = 0; i < rows; i++)
        {
            var at = vm.Reports!.SelectedRow;
            if (at is not null && (at.DrillVoucherId == voucherId || at.DrillInventoryVoucherId == voucherId)) return;
            Key(window, PhysicalKey.ArrowDown);
        }
        Assert.Fail("The voucher's Day Book row was not reachable by arrow keys.");
    }

    /// <summary>"amount=number" for every row of <paramref name="typeName"/> in the reloaded book's Day Book.</summary>
    private static string[] ReloadedDayBook(string dir, string company, string typeName)
    {
        var c = LoadBack(dir, company);
        return DayBook.Build(c, c.BooksBeginFrom, c.FinancialYearStart.AddYears(1).AddDays(-1))
            .Where(r => r.VoucherTypeName == typeName)
            .Select(r => $"{r.Amount.Amount:0}={r.Number}")
            .ToArray();
    }

    /// <summary>"amount: particulars" for every voucher row the Day Book shows on screen.</summary>
    private static string[] OnScreenDayBook(MainWindowViewModel vm) =>
        vm.Reports!.Rows
            .Where(r => r.DrillVoucherId != Guid.Empty || r.DrillInventoryVoucherId != Guid.Empty)
            .Select(r => $"{r.Amount}: {r.Particulars[(r.Particulars.IndexOf("  ", StringComparison.Ordinal) + 2)..]}")
            .ToArray();

    /// <summary>
    /// Gateway, Create, Voucher Type, arrow to <paramref name="typeName"/>, Ctrl+Enter, Tab to the
    /// <i>Numbering behaviour on the insertion/deletion</i> picker, Enter, arrow to <i>Retain Original Voucher
    /// No.</i>, Enter, Ctrl+A. Keys only, every loop bounded.
    /// </summary>
    private static void ChooseRetainOnTheVoucherTypeScreen(MainWindow window, MainWindowViewModel vm, string typeName)
    {
        vm.ShowGateway();
        Pump(window);
        ArrowToAndEnter(window, vm, "Create");
        ArrowToAndEnter(window, vm, "Voucher Type");
        Assert.Equal(Screen.VoucherTypeMaster, vm.CurrentScreen);

        for (var i = 0; i < 80 && vm.MasterListScreen?.HighlightedMasterRow?.MasterName != typeName; i++)
            Key(window, PhysicalKey.ArrowDown);
        Assert.Equal(typeName, vm.MasterListScreen?.HighlightedMasterRow?.MasterName);
        Key(window, PhysicalKey.Enter, RawInputModifiers.Control);
        Assert.True(vm.VoucherTypeMaster!.IsAltering);

        ComboBox? picker = null;
        for (var i = 0; i < 80 && picker is null; i++)
        {
            if (window.FocusManager?.GetFocusedElement() is ComboBox { Name: "VtInsertionBehaviourPicker" } c)
                picker = c;
            else
                Key(window, PhysicalKey.Tab);
        }
        Assert.NotNull(picker);
        Assert.True(picker!.IsEffectivelyVisible);
        Assert.Equal("Renumber Vouchers", (picker.SelectedItem as InsertionBehaviourOption)?.Display);

        Key(window, PhysicalKey.Enter);
        Assert.True(picker.IsDropDownOpen);
        for (var i = 0; i <= picker.ItemCount; i++)
        {
            var focused = TopLevel.GetTopLevel(window)?.FocusManager?.GetFocusedElement();
            if (focused is ComboBoxItem { DataContext: InsertionBehaviourOption { Retain: true } }) break;
            Key(window, PhysicalKey.ArrowDown);
        }
        Key(window, PhysicalKey.Enter);
        Assert.False(picker.IsDropDownOpen);
        Assert.Equal("Retain Original Voucher No.", (picker.SelectedItem as InsertionBehaviourOption)?.Display);

        Key(window, PhysicalKey.A, RawInputModifiers.Control);
    }

    // ======================================================================= the vendor's first example

    /// <summary>
    /// <i>Renumber Vouchers</i>, the default. Receipts 1, 2, 3; Alt+D then Y on number 2. The question names the
    /// renumbering before it is answered; afterwards the receipt of 300 that was number 3 is number 2, on screen
    /// and in the reloaded book.
    /// </summary>
    [AvaloniaFact]
    public void AltD_then_Y_under_Renumber_Vouchers_closes_the_gap_on_the_reloaded_book()
    {
        const string company = "Rd Renumber Co";
        var (window, vm, dir) = NewWindow(company);
        try
        {
            var receipts = SeedThreeReceipts(window, vm);
            Assert.Equal(new[] { "100=1", "200=2", "300=3" }, ReloadedDayBook(dir, company, "Receipt"));

            WalkToDayBookRow(window, vm, receipts[1].Id);
            Key(window, PhysicalKey.D, RawInputModifiers.Alt);

            Assert.True(vm.IsAcceptPromptOpen);
            Assert.Contains("Delete Receipt No. 2 dated ", vm.AcceptPromptText);
            Assert.Contains("renumbered to close the gap: No. 3 becomes No. 2.", vm.AcceptPromptText);
            // Nothing has happened yet.
            Assert.Equal(new[] { "100=1", "200=2", "300=3" }, ReloadedDayBook(dir, company, "Receipt"));

            Key(window, PhysicalKey.Y);

            Assert.Equal(new[] { "100=1", "300=2" }, ReloadedDayBook(dir, company, "Receipt"));
            Assert.Equal(
                new[] { "100.00: Receipt No. 1", "300.00: Receipt No. 2" },
                OnScreenDayBook(vm));
            Assert.StartsWith("Receipt No. 2 dated ", vm.Notice);
            Assert.Contains(" deleted.", vm.Notice);
            Assert.Contains("No. 3 became No. 2.", vm.Notice);
        }
        finally { Cleanup(window, dir); }
    }

    // ======================================================================= the vendor's second example

    /// <summary>
    /// <i>Retain Original Voucher No.</i>, chosen by keys on Voucher Type Alteration and read back off the
    /// reloaded book before anything is deleted. Receipts 1, 2, 3; Alt+D then Y on number 2. The question says
    /// nothing about renumbering, and the reloaded book reads 1, 3.
    /// </summary>
    [AvaloniaFact]
    public void AltD_then_Y_under_Retain_Original_Voucher_No_keeps_the_gap_on_the_reloaded_book()
    {
        const string company = "Rd Retain Co";
        var (window, vm, dir) = NewWindow(company);
        try
        {
            Assert.False(LoadBack(dir, company).FindVoucherTypeByName("Receipt")!.RetainOriginalVoucherNo);
            ChooseRetainOnTheVoucherTypeScreen(window, vm, "Receipt");
            Assert.True(LoadBack(dir, company).FindVoucherTypeByName("Receipt")!.RetainOriginalVoucherNo);
            // Only the type that was altered.
            Assert.False(LoadBack(dir, company).FindVoucherTypeByName("Payment")!.RetainOriginalVoucherNo);

            var receipts = SeedThreeReceipts(window, vm);
            WalkToDayBookRow(window, vm, receipts[1].Id);
            Key(window, PhysicalKey.D, RawInputModifiers.Alt);

            Assert.True(vm.IsAcceptPromptOpen);
            Assert.Contains("Delete Receipt No. 2 dated ", vm.AcceptPromptText);
            Assert.DoesNotContain("renumber", vm.AcceptPromptText, StringComparison.OrdinalIgnoreCase);

            Key(window, PhysicalKey.Y);

            Assert.Equal(new[] { "100=1", "300=3" }, ReloadedDayBook(dir, company, "Receipt"));
            Assert.Equal(
                new[] { "100.00: Receipt No. 1", "300.00: Receipt No. 3" },
                OnScreenDayBook(vm));
            Assert.DoesNotContain("renumber", vm.Notice, StringComparison.OrdinalIgnoreCase);
        }
        finally { Cleanup(window, dir); }
    }

    // ======================================================================= the picker

    /// <summary>
    /// The picker is on screen under <i>Automatic</i> and <i>Multi-user Auto</i> and is not under the other
    /// three methods, read off the realised control while the numbering method is changed. The election a type
    /// carries comes back selected when its alteration is reopened.
    /// </summary>
    [AvaloniaFact]
    public void The_behaviour_picker_is_offered_under_the_two_methods_the_vendor_offers_it_for()
    {
        const string company = "Rd Picker Co";
        var (window, vm, dir) = NewWindow(company);
        try
        {
            ChooseRetainOnTheVoucherTypeScreen(window, vm, "Receipt");

            vm.ShowGateway();
            Pump(window);
            ArrowToAndEnter(window, vm, "Create");
            ArrowToAndEnter(window, vm, "Voucher Type");
            for (var i = 0; i < 80 && vm.MasterListScreen?.HighlightedMasterRow?.MasterName != "Receipt"; i++)
                Key(window, PhysicalKey.ArrowDown);
            Key(window, PhysicalKey.Enter, RawInputModifiers.Control);
            Assert.True(vm.VoucherTypeMaster!.IsAltering);

            ComboBox Picker() => Descendants(window).OfType<ComboBox>().Single(c => c.Name == "VtInsertionBehaviourPicker");
            Assert.True(Picker().IsEffectivelyVisible);
            Assert.Equal("Retain Original Voucher No.", (Picker().SelectedItem as InsertionBehaviourOption)?.Display);

            var master = vm.VoucherTypeMaster!;
            foreach (var option in master.NumberingMethods)
            {
                master.SelectedNumbering = option;
                Pump(window);
                var offered = option.Value is NumberingMethod.Automatic or NumberingMethod.MultiUserAuto;
                Assert.Equal(offered, Picker().IsEffectivelyVisible);
            }

            // A NEW type takes the election too: created with the second option, it reloads with it; created
            // under a method the picker is not offered for, it reloads with the default whatever was selected.
            vm.ShowGateway();
            Pump(window);
            ArrowToAndEnter(window, vm, "Create");
            ArrowToAndEnter(window, vm, "Voucher Type");
            var create = vm.VoucherTypeMaster!;
            Assert.False(create.IsAltering);
            Assert.Equal("Renumber Vouchers", create.SelectedInsertionBehaviour?.Display);
            create.Name = "Export Receipt";
            create.SelectedInsertionBehaviour = create.InsertionBehaviours.Single(o => o.Retain);
            Key(window, PhysicalKey.A, RawInputModifiers.Control);
            Assert.Equal("Renumber Vouchers", create.SelectedInsertionBehaviour?.Display);   // reset for the next type

            create.Name = "Manual Receipt";
            create.SelectedNumbering = create.NumberingMethods.Single(o => o.Value == NumberingMethod.Manual);
            create.SelectedInsertionBehaviour = create.InsertionBehaviours.Single(o => o.Retain);
            Key(window, PhysicalKey.A, RawInputModifiers.Control);

            var reloaded = LoadBack(dir, company);
            Assert.True(reloaded.FindVoucherTypeByName("Export Receipt")!.RetainOriginalVoucherNo);
            Assert.False(reloaded.FindVoucherTypeByName("Manual Receipt")!.RetainOriginalVoucherNo);
        }
        finally { Cleanup(window, dir); }
    }

    // ======================================================================= ours: the freeze

    /// <summary>
    /// OURS. Receipt number 3 carries a generated IRN. Alt+D on number 2 would renumber it, so no question is
    /// asked: the notice says why and names Cancel, and the reloaded book still reads 1, 2, 3.
    /// </summary>
    [AvaloniaFact]
    public void AltD_that_would_renumber_a_filed_document_is_refused_before_the_question()
    {
        const string company = "Rd Freeze Co";
        var (window, vm, dir) = NewWindow(company);
        try
        {
            var receipts = SeedThreeReceipts(window, vm);
            vm.Company!.AddEInvoiceRecord(EInvoiceRecord.Rehydrate(
                Guid.NewGuid(), receipts[2].Id, "RCPT-3", EInvoiceStatus.Generated,
                irn: new string('a', 64), ackNo: "112210000123456", ackDate: receipts[2].Date,
                signedQr: "eyJhbGciOi", signedJson: Array.Empty<byte>(),
                cancelledOn: null, cancelReasonCode: null));

            WalkToDayBookRow(window, vm, receipts[1].Id);
            Key(window, PhysicalKey.D, RawInputModifiers.Alt);

            Assert.False(vm.IsAcceptPromptOpen);
            Assert.Contains("Cannot delete Receipt No. 2", vm.Notice);
            Assert.Contains(VoucherDeletionNumbering.FiledDocumentRefusal, vm.Notice);

            // A stray Y deletes nothing.
            Key(window, PhysicalKey.Y);
            Assert.Equal(new[] { 1, 2, 3 }, vm.Company!.Vouchers.Select(v => v.Number).ToArray());
            Assert.Equal(new[] { "100=1", "200=2", "300=3" }, ReloadedDayBook(dir, company, "Receipt"));
        }
        finally { Cleanup(window, dir); }
    }

    // ======================================================================= the stock aggregate

    /// <summary>
    /// The stock and order aggregate, through the same Day Book and the same keys. Receipt Notes 1, 2, 3 (worth
    /// 500, 1000 and 1500); Alt+D then Y on number 2; the reloaded book reads 1, 2 with the 1500 note now
    /// number 2.
    /// </summary>
    [AvaloniaFact]
    public void AltD_then_Y_on_a_stock_voucher_closes_the_gap_on_the_reloaded_book()
    {
        const string company = "Rd Stock Renumber Co";
        var (window, vm, dir) = NewWindow(company);
        try
        {
            var c = vm.Company!;
            var inv = new InventoryService(c);
            var unit = inv.CreateSimpleUnit("Nos", "Numbers");
            var group = c.FindStockGroupByName("Primary") ?? inv.CreateStockGroup("Primary");
            var item = inv.CreateStockItem("Widget", group.Id, unit.Id);
            var note = c.FindVoucherTypeByName("Receipt Note")!;
            Assert.True(note.SupportsInsertionBehaviour);
            Assert.False(note.RetainOriginalVoucherNo);

            var day = c.FinancialYearStart.AddDays(5);
            var notes = new List<InventoryVoucher>();
            foreach (var qty in new[] { 10m, 20m, 30m })
            {
                var v = new InventoryVoucher(Guid.NewGuid(), note.Id, day, new[]
                {
                    new InventoryAllocation(item.Id, c.MainLocation!.Id, qty, StockDirection.Inward, Money.FromRupees(50m)),
                });
                new InventoryPostingService(c).Post(v);
                notes.Add(v);
                day = day.AddDays(1);
            }
            Assert.Equal(new[] { 1, 2, 3 }, notes.Select(v => v.Number).ToArray());

            WalkToDayBookRow(window, vm, notes[1].Id);
            Key(window, PhysicalKey.D, RawInputModifiers.Alt);
            Assert.True(vm.IsAcceptPromptOpen);
            Assert.Contains("renumbered to close the gap: No. 3 becomes No. 2.", vm.AcceptPromptText);
            Key(window, PhysicalKey.Y);

            var reloaded = LoadBack(dir, company);
            var after = reloaded.InventoryVouchers
                .Where(v => v.TypeId == note.Id)
                .OrderBy(v => v.Number)
                .Select(v => $"{v.Allocations.Sum(a => a.Quantity):0}={v.Number}")
                .ToArray();
            Assert.Equal(new[] { "10=1", "30=2" }, after);
            Assert.Contains("No. 3 became No. 2.", vm.Notice);
        }
        finally { Cleanup(window, dir); }
    }
}
