using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Io;
using Apex.Ledger.Reports;
using Apex.Ledger.Services;
using Apex.Desktop.Services;
using Apex.Desktop.ViewModels;
using Apex.Desktop.Views;
using Xunit;
using DomainLedger = Apex.Ledger.Domain.Ledger;

namespace Apex.Desktop.Tests;

/// <summary>
/// 🔴 <b>CENSUS 6.12 — T2-179 / T2-166 PURCHASE LIMB (wave 15, track ka, IV-439): THE LEGACY CREDIT-NOTE FINDER IS
/// REACHABLE FROM THE KEYBOARD AND ITS EXPORTED FIGURES ARE THE FILED 9C 5R.</b> OURS (no vendor report exists: the
/// vendor's screen cannot key the shape). Gateway → Exception Reports → Credit Notes against Purchases, walked with
/// the REAL arrow and Enter keys on a realised window, and Alt+G (Go To) by name; the figures are read off the CSV
/// bytes the report exports for a book re-loaded through a FRESH <see cref="CompanyStorage"/>.
/// </summary>
public sealed class CreditNotesAgainstPurchasesFinderTests : IDisposable
{
    private const string Label = "Credit Notes against Purchases";
    private readonly string _tempDir;
    private readonly CompanyStorage _storage;

    public CreditNotesAgainstPurchasesFinderTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "ApexCnOnPurchase_" + Guid.NewGuid().ToString("N"));
        _storage = new CompanyStorage(_tempDir);
    }

    public void Dispose()
    {
        try
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private sealed record Fixture(MainWindowViewModel Vm, Company Company, DateOnly NoteDate);

    /// <summary>A Regular GST company (unless <paramref name="gst"/> is false) holding a purchase of 7 @ 123.45 of an
    /// EXEMPT item and the LEGACY shape: a Credit Note returning 3 @ 123.45 against Sales, linked to the purchase.</summary>
    private Fixture Build(string name, bool gst = true)
    {
        var vm = new MainWindowViewModel(_storage);
        vm.NewCompanyName = name + " " + Guid.NewGuid().ToString("N")[..6];
        vm.CreateCompany();
        Assert.Equal(Screen.Gateway, vm.CurrentScreen);
        var c = vm.Company!;
        var start = c.BooksBeginFrom;
        var noteDate = start.AddDays(40);
        if (!gst) { _storage.Save(c); return new Fixture(vm, c, noteDate); }

        new GstService(c).EnableGst(new GstConfig
        {
            HomeStateCode = "27", Gstin = "27AAPFU0939F1ZV", RegistrationType = GstRegistrationType.Regular,
            ApplicableFrom = start, Periodicity = GstReturnPeriodicity.Monthly,
        });
        var inv = new InventoryService(c);
        var item = inv.CreateStockItem("Fresh Milk", inv.CreateStockGroup("Goods").Id,
            inv.CreateSimpleUnit("Nos", "Numbers", unitQuantityCode: "NOS").Id);
        item.Gst = new StockItemGstDetails { HsnSac = "040110", Taxability = GstTaxability.Exempt };
        DomainLedger Add(string n, string g, bool dr)
        {
            var l = new DomainLedger(Guid.NewGuid(), n, c.FindGroupByName(g)!.Id, Money.Zero, dr);
            c.AddLedger(l);
            return l;
        }
        var purchase = Add("Purchase", "Purchase Accounts", true);
        var sales = Add("Sales", "Sales Accounts", false);
        var supplier = Add("Supplier", "Sundry Creditors", false);
        supplier.PartyGst = new PartyGstDetails
        { RegistrationType = GstRegistrationType.Regular, Gstin = "27AAACR5055K1Z5", StateCode = "27" };
        Guid TypeOf(VoucherBaseType b) => c.VoucherTypes.First(t => t.BaseType == b).Id;
        var svc = new LedgerService(c);
        var pDate = start.AddDays(10);
        var p = svc.Post(new Voucher(Guid.NewGuid(), TypeOf(VoucherBaseType.Purchase), pDate,
            new List<EntryLine> { new(purchase.Id, new Money(864.15m), DrCr.Debit), new(supplier.Id, new Money(864.15m), DrCr.Credit) },
            number: 1, partyId: supplier.Id,
            inventoryLines: new[] { new VoucherInventoryLine(item.Id, c.MainLocation!.Id, 7m, new Money(123.45m)) }));
        var noteId = Guid.NewGuid();
        c.AddCreditDebitNoteLink(new GstCreditDebitNoteLink(Guid.NewGuid(), noteId, CdnType.Credit, p.Id, "1", pDate, "01 Sales return"));
        svc.Post(new Voucher(noteId, TypeOf(VoucherBaseType.CreditNote), noteDate,
            new List<EntryLine> { new(sales.Id, new Money(370.35m), DrCr.Debit), new(supplier.Id, new Money(370.35m), DrCr.Credit) },
            number: 1, partyId: supplier.Id,
            inventoryLines: new[] { new VoucherInventoryLine(item.Id, c.MainLocation!.Id, 3m, new Money(123.45m)) }));
        _storage.Save(c);
        return new Fixture(vm, c, noteDate);
    }

    private Company Reload(Company c)
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var fresh = new CompanyStorage(_tempDir);
        return fresh.Load(fresh.ListCompanies().Single(e => e.Name == c.Name));
    }

    private static void Pump(MainWindow w)
    {
        w.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        w.UpdateLayout();
    }

    private static IEnumerable<Avalonia.Visual> Descendants(Avalonia.Visual v)
    {
        foreach (var c in v.GetVisualChildren())
        {
            yield return c;
            foreach (var g in Descendants(c)) yield return g;
        }
    }

    /// <summary>Arrow down the active column (bounded by its own item count) to <paramref name="label"/> and press
    /// Enter; fails naming the label when it is not there.</summary>
    private static void ArrowToAndEnter(MainWindow window, MainWindowViewModel vm, string label)
    {
        for (var i = 0; i < vm.Menu.Count + 2; i++)
        {
            if (vm.Menu[vm.SelectedIndex].Label == label)
            {
                window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
                Pump(window);
                return;
            }
            window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
            Pump(window);
        }
        Assert.Fail($"'{label}' was not reachable by arrow keys in the active column.");
    }

    // ================================================================ reach

    /// <summary>Gateway → Exception Reports → Credit Notes against Purchases, by the real arrow and Enter keys.</summary>
    [AvaloniaFact]
    public void The_exception_reports_menu_reaches_the_finder_by_keyboard()
    {
        var f = Build("CN Finder Menu");
        var window = new MainWindow { DataContext = f.Vm, Width = 1440, Height = 900 };
        window.Show();
        Pump(window);

        ArrowToAndEnter(window, f.Vm, "Exception Reports");
        Assert.Equal("Exception Reports", f.Vm.Columns[^1].Title);
        ArrowToAndEnter(window, f.Vm, Label);

        Assert.Equal(Screen.Report, f.Vm.CurrentScreen);
        Assert.Equal(ReportKind.CreditNotesAgainstPurchases, f.Vm.Reports!.Kind);
        Assert.Equal(Label, f.Vm.Reports!.Title);
        window.Close();
    }

    /// <summary>Alt+G (Go To) by name: the Go To index is walked from the menu, so the row puts the label there too.</summary>
    [AvaloniaFact]
    public void Alt_G_Go_To_opens_the_finder_by_name()
    {
        var f = Build("CN Finder GoTo");
        var window = new MainWindow { DataContext = f.Vm, Width = 1366, Height = 768 };
        window.Show();
        Pump(window);

        window.KeyPressQwerty(PhysicalKey.G, RawInputModifiers.Alt);
        Pump(window);
        var box = Descendants(window).OfType<TextBox>().First(t => t.Name == "GoToSearchBox");
        box.Text = Label;
        Pump(window);
        Assert.Equal(Label, f.Vm.GoTo!.Selected!.Label);
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Pump(window);

        Assert.Equal(Screen.Report, f.Vm.CurrentScreen);
        Assert.Equal(ReportKind.CreditNotesAgainstPurchases, f.Vm.Reports!.Kind);
        window.Close();
    }

    /// <summary>A company without GST has no such returns, so the row is not offered (and its gate refuses).</summary>
    [AvaloniaFact]
    public void A_company_without_gst_is_not_offered_the_row()
    {
        var f = Build("CN Finder NoGst", gst: false);
        f.Vm.ShowExceptionReportsMenu();
        Assert.Equal("Exception Reports", f.Vm.Columns[^1].Title);
        Assert.DoesNotContain(f.Vm.Menu, m => m.Label == Label);
        Assert.Contains(f.Vm.Menu, m => m.Label == "Overdue Payables"); // the column itself is the right one
    }

    // ================================================================ figures off the RELOADED book

    /// <summary>
    /// 🔴 THE ARTEFACT. The finder's exported CSV for the reloaded book carries the note, its purchase, "Supplier's
    /// document", 3.1(c) 0.00 and the 9C 5R effect −370.35 — which is, paisa for paisa, the 5R the reloaded book's
    /// GSTR-9C JSON files. The Total row carries the same figure.
    /// </summary>
    [Fact]
    public void The_exported_finder_row_carries_the_5R_the_reloaded_9C_files()
    {
        var f = Build("CN Finder Figures");
        var reloaded = Reload(f.Company);

        var reports = new ReportsViewModel(reloaded, ReportKind.CreditNotesAgainstPurchases);
        reports.SetAsOf(f.NoteDate);
        var csv = Encoding.UTF8.GetString(CsvWriter.Write(ReportTabularProjector.Project(reports)));

        var header = csv.Split('\n').First(l => l.Contains("9C 5R Effect", StringComparison.Ordinal));
        Assert.Contains("Returns Read It As", header, StringComparison.Ordinal);
        var row = csv.Split('\n').Single(l => l.Contains("Supplier's document", StringComparison.Ordinal));
        Assert.Contains("Supplier", row, StringComparison.Ordinal);
        Assert.Contains("Purchase No. 1 dated", row, StringComparison.Ordinal);
        Assert.EndsWith("-370.35", row.TrimEnd('\r', '"'), StringComparison.Ordinal);
        var total = csv.Split('\n').Single(l => l.StartsWith("Total", StringComparison.Ordinal) || l.StartsWith("\"Total", StringComparison.Ordinal));
        Assert.EndsWith("-370.35", total.TrimEnd('\r', '"'), StringComparison.Ordinal);

        var (fyFrom, fyTo) = (FyStartOf(reloaded, f.NoteDate), FyStartOf(reloaded, f.NoteDate).AddYears(1).AddDays(-1));
        using var g9c = JsonDocument.Parse(GstReturnJson.Gstr9c(reloaded, fyFrom, fyTo));
        Assert.Equal(-37_035L, g9c.RootElement.GetProperty("tbl5r_unreconciled_turnover_paisa").GetInt64());
        Assert.DoesNotContain("Tally", csv, StringComparison.OrdinalIgnoreCase);
    }

    private static DateOnly FyStartOf(Company c, DateOnly d)
    {
        var m = c.FinancialYearStart.Month;
        return new DateOnly(d.Month >= m ? d.Year : d.Year - 1, m, 1);
    }
}
