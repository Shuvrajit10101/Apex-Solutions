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
/// Wave 21 review of track rd: two things the reviewed head got wrong on screen, each read off what the operator
/// sees, through the real key handlers.
///
/// <para><b>F1.</b> Alt+D on a voucher whose deletion would renumber a later voucher carrying a STAGED
/// e-invoice request (one that never received a portal number) asks no question and says why. Before the fix
/// the deletion went through, the staged record went on naming the old number, and the voucher that inherited
/// that number could never be e-invoiced (<c>RdReviewStagedRequestFreezeTests</c> in the engine suite measures
/// that end to end). Ours: the vendor's page says nothing about e-invoices under renumbering.</para>
///
/// <para><b>F6.</b> The Voucher Type screen's caption <i>"Numbering behaviour on the insertion/deletion"</i>
/// (verbatim from <c>help.tallysolutions.com/use-voucher-numbering-methods/</c>, opened by content 2026-12-26)
/// was laid out in a 300-wide track. The window's font is Consolas at 14, whose every character advances
/// 0.5498 em (1126 of 2048 units), so the 45 characters need 346.4 and the screen showed
/// <i>"Numbering behaviour on the insertion/..."</i>: the word <i>deletion</i> was cut off on the screen that
/// chooses the deletion behaviour. The headless harness cannot see that by rendering (its fallback font is a
/// different width), so the test reads the realised control's own width and font size and compares them with
/// the font's published advance.</para>
/// </summary>
public sealed class RdReviewStagedFreezeAndCaptionTests
{
    /// <summary>Consolas advance width, in em: 1126 / 2048 font units, the same for every glyph and weight.</summary>
    private const double ConsolasAdvanceEm = 1126d / 2048d;

    private static (MainWindow Window, MainWindowViewModel Vm, string Dir) NewWindow(string company)
    {
        var dir = Path.Combine(Path.GetTempPath(), "ApexRdReview_" + Guid.NewGuid().ToString("N"));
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

    /// <summary>Arrow down the active menu column to <paramref name="label"/> and press Enter. Bounded.</summary>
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

    /// <summary>Three Receipts of 150, 250 and 350, each accepted with Ctrl+A on the real voucher screen.</summary>
    private static List<Voucher> SeedThreeReceipts(MainWindow window, MainWindowViewModel vm)
    {
        vm.ShowLedgerMaster();
        vm.LedgerMaster!.Name = "Drawings";
        vm.LedgerMaster!.SelectedGroup = vm.Company!.FindGroupByName("Capital Account");
        Key(window, PhysicalKey.A, RawInputModifiers.Control);
        var drawings = vm.Company!.FindLedgerByName("Drawings")!;
        var cash = vm.Company!.FindLedgerByName("Cash")!;

        var day = vm.Company!.FinancialYearStart.AddDays(7);
        foreach (var amount in new[] { "150", "250", "350" })
        {
            vm.OpenVoucher(VoucherBaseType.Receipt);
            var e = vm.VoucherEntry!;
            e.Date = day;
            e.Lines[0].SelectedLedger = cash;
            e.Lines[0].Side = DrCr.Debit;
            e.Lines[0].AmountText = amount;
            e.Lines[1].SelectedLedger = drawings;
            e.Lines[1].Side = DrCr.Credit;
            e.Lines[1].AmountText = amount;
            Key(window, PhysicalKey.A, RawInputModifiers.Control);
            day = day.AddDays(1);
        }

        var posted = vm.Company!.Vouchers.ToList();
        Assert.Equal(new[] { 1, 2, 3 }, posted.Select(v => v.Number).ToArray());
        return posted;
    }

    private static string[] ReloadedDayBook(string dir, string company)
    {
        var c = LoadBack(dir, company);
        return DayBook.Build(c, c.BooksBeginFrom, c.FinancialYearStart.AddYears(1).AddDays(-1))
            .Where(r => r.VoucherTypeName == "Receipt")
            .Select(r => $"{r.Amount.Amount:0}={r.Number}")
            .ToArray();
    }

    // ======================================================================= F1

    /// <summary>
    /// Receipt number 3 carries a staged (Pending) e-invoice request under document number 3. Alt+D on number 2
    /// would move it to 2 while the staged request kept saying 3, so no question is asked, the notice says why
    /// and names Cancel, a stray Y deletes nothing, and the reloaded book still reads 1, 2, 3.
    /// </summary>
    [AvaloniaFact]
    public void AltD_that_would_renumber_a_staged_einvoice_request_is_refused_before_the_question()
    {
        const string company = "Rd Review Staged Co";
        var (window, vm, dir) = NewWindow(company);
        try
        {
            var receipts = SeedThreeReceipts(window, vm);
            vm.Company!.AddEInvoiceRecord(EInvoiceRecord.Rehydrate(
                Guid.NewGuid(), receipts[2].Id, vm.Company!.FormatVoucherNumber(receipts[2]), EInvoiceStatus.Pending,
                irn: null, ackNo: null, ackDate: null, signedQr: null, signedJson: null,
                cancelledOn: null, cancelReasonCode: null));
            Assert.False(MasterDeletionRules.IsFiledStatutoryDocument(vm.Company!, receipts[2].Id));

            vm.ShowGateway();
            Pump(window);
            ArrowToAndEnter(window, vm, "Day Book");
            var rows = vm.Reports!.Rows.Count + 2;
            for (var i = 0; i < rows && vm.Reports!.SelectedRow?.DrillVoucherId != receipts[1].Id; i++)
                Key(window, PhysicalKey.ArrowDown);
            Assert.Equal(receipts[1].Id, vm.Reports!.SelectedRow?.DrillVoucherId);

            Key(window, PhysicalKey.D, RawInputModifiers.Alt);

            Assert.False(vm.IsAcceptPromptOpen);
            Assert.Contains("Cannot delete Receipt No. 2", vm.Notice);
            Assert.Contains(VoucherDeletionNumbering.StagedDocumentRefusal, vm.Notice);

            Key(window, PhysicalKey.Y);
            Assert.Equal(new[] { 1, 2, 3 }, vm.Company!.Vouchers.Select(v => v.Number).ToArray());
            Assert.Equal(new[] { "150=1", "250=2", "350=3" }, ReloadedDayBook(dir, company));
            Assert.Equal("3", vm.Company!.EInvoiceRecords.Single().DocumentNumberUpper);
        }
        finally { Cleanup(window, dir); }
    }

    // ======================================================================= F6

    /// <summary>
    /// The caption of the insertion/deletion picker is not clipped: the realised caption's width is at least
    /// what its own text needs at its own font size in the window's font. Reached by keys (Create, Voucher
    /// Type), on the creation screen where the picker is offered by default.
    /// </summary>
    [AvaloniaFact]
    public void The_insertion_deletion_caption_has_room_for_every_character()
    {
        var (window, vm, dir) = NewWindow("Rd Review Caption Co");
        try
        {
            ArrowToAndEnter(window, vm, "Create");
            ArrowToAndEnter(window, vm, "Voucher Type");
            Assert.Equal(Screen.VoucherTypeMaster, vm.CurrentScreen);

            var caption = Descendants(window).OfType<TextBlock>()
                .Single(t => t.Name == "VtInsertionBehaviourCaption" && t.IsEffectivelyVisible);
            Assert.Equal("Numbering behaviour on the insertion/deletion", caption.Text);
            Assert.StartsWith("Consolas", window.FontFamily.Name);

            var needs = caption.Text!.Length * caption.FontSize * ConsolasAdvanceEm;
            Assert.True(
                caption.Bounds.Width >= needs,
                $"The caption is {caption.Bounds.Width:0.0} wide and its {caption.Text.Length} characters need "
                + $"{needs:0.0} at font size {caption.FontSize:0.#}; it would be drawn with an ellipsis.");

            // The picker beside it still has room for its longer option.
            var picker = Descendants(window).OfType<ComboBox>().Single(c => c.Name == "VtInsertionBehaviourPicker");
            Assert.True(picker.IsEffectivelyVisible);
            var longest = "Retain Original Voucher No.".Length * caption.FontSize * ConsolasAdvanceEm;
            Assert.True(picker.Bounds.Width >= longest + 40, $"The picker is only {picker.Bounds.Width:0.0} wide.");
        }
        finally { Cleanup(window, dir); }
    }
}
