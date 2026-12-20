using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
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
/// The odd-paisa book every wave-17 track-mb test reads: built in a first shell, SAVED, and read back only through a
/// fresh <see cref="CompanyStorage"/>. As-of for every test is books-begin + 90 (<see cref="AsOf"/>), set by key.
///
/// <para>Debtors. Zeta Stores (alias "ZS"): Z-1 5,000.50 (a Sale of 10 Nos Widget @ 500.05 with a narration, day 5, due
/// 20) less 1,000.11 (day 40) = 4,000.39, 70 overdue; Z-2 700.07 (day 30, due 200); On Account receipt 50.05. Closing
/// 4,650.41 Dr. Alpha Mart (no alias): A-1 300.03 (day 12, due 15), 75 overdue; a named Advance A-ADV 90.09 (day 70).
/// Closing 209.94 Dr. Dollar Buyer: D-1 USD 100 @ 83.3333 = 8,333.33 (day 20, due 25) less USD 40 = 3,333.33 (day 50) =
/// 5,000.00 / USD 60, 65 overdue. Closing 5,000.00 Dr. Creditor Supplier One: S-1 444.44 (day 8, due 60), 30 overdue.</para>
/// <para>Post-dated (after the as-of): Z-1 receipt 2,000.02 (day 100); Alpha On Account receipt 75.07 (day 101); a
/// post-dated sale to Zeta opening Z-9 for 600.06 (day 102).</para>
/// </summary>
internal sealed class MbOutstandingsBook : IDisposable
{
    public string Dir { get; } = Path.Combine(Path.GetTempPath(), "ApexMb_" + Guid.NewGuid().ToString("N"));
    public string Name { get; }
    public DateOnly S { get; }
    public DateOnly AsOf => S.AddDays(90);

    public MbOutstandingsBook()
    {
        var storage = new CompanyStorage(Dir);
        var vm = new MainWindowViewModel(storage) { NewCompanyName = "Mb Outs " + Guid.NewGuid().ToString("N")[..6] };
        vm.CreateCompany();
        var c = vm.Company!;
        Name = c.Name;
        S = c.BooksBeginFrom;
        var svc = new LedgerService(c);
        var journal = c.FindVoucherTypeByName("Journal")!.Id;
        var saleType = c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Sales).Id;

        DomainLedger Add(string name, string group, bool debit, bool bills = false, string? alias = null)
        {
            var l = new DomainLedger(Guid.NewGuid(), name, c.FindGroupByName(group)!.Id, Money.Zero, debit,
                maintainBillByBill: bills) { Alias = alias };
            c.AddLedger(l);
            return l;
        }
        var zeta = Add("Zeta Stores", "Sundry Debtors", true, true, "ZS");
        var alpha = Add("Alpha Mart", "Sundry Debtors", true, true);
        var dollar = Add("Dollar Buyer", "Sundry Debtors", true, true);
        var supplier = Add("Supplier One", "Sundry Creditors", false, true);
        var sales = Add("Sales Mb", "Sales Accounts", false);
        var purchases = Add("Purchases Mb", "Purchase Accounts", true);
        var cash = Add("Cash Mb", "Cash-in-Hand", true);
        var usd = new Currency(Guid.NewGuid(), "$", "USD", decimalPlaces: 2);
        c.AddCurrency(usd);
        dollar.CurrencyId = usd.Id;

        var inv = new InventoryService(c);
        var unit = inv.CreateSimpleUnit("Nos", "Numbers");
        var group = inv.CreateStockGroup("Goods Mb");
        var widget = inv.CreateStockItem("Widget", group.Id, unit.Id);

        BillAllocation Bill(BillRefType type, string name, decimal amount, int? due = null) =>
            new(type, name, Money.FromRupees(amount), dueDate: due is { } d ? S.AddDays(d) : null);

        // A posting to a party against another ledger; positive = party debited.
        void Post(int day, DomainLedger party, decimal signed, DomainLedger other, BillAllocation? bill,
            string? narration = null, bool postDated = false, ForexInfo? forex = null)
        {
            var amount = Money.FromRupees(Math.Abs(signed));
            svc.Post(new Voucher(Guid.NewGuid(), journal, S.AddDays(day), new[]
            {
                new EntryLine(party.Id, amount, signed > 0 ? DrCr.Debit : DrCr.Credit,
                    billAllocations: bill is null ? null : new[] { bill }, forex: forex),
                new EntryLine(other.Id, amount, signed > 0 ? DrCr.Credit : DrCr.Debit),
            }, narration: narration, postDated: postDated));
        }

        svc.Post(new Voucher(Guid.NewGuid(), c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Purchase).Id, S, new[]
        {
            new EntryLine(purchases.Id, Money.FromRupees(2_000m), DrCr.Debit),
            new EntryLine(cash.Id, Money.FromRupees(2_000m), DrCr.Credit),
        }, inventoryLines: new[] { new VoucherInventoryLine(widget.Id, c.MainLocation!.Id, 20m, Money.FromRupees(100m)) }));

        svc.Post(new Voucher(Guid.NewGuid(), saleType, S.AddDays(5), new[]
        {
            new EntryLine(zeta.Id, Money.FromRupees(5_000.50m), DrCr.Debit,
                billAllocations: new[] { Bill(BillRefType.NewRef, "Z-1", 5_000.50m, 20) }),
            new EntryLine(sales.Id, Money.FromRupees(5_000.50m), DrCr.Credit),
        }, narration: "Ten widgets sold to the corner shop on usual terms",
            partyId: zeta.Id,
            inventoryLines: new[]
            {
                new VoucherInventoryLine(widget.Id, c.MainLocation!.Id, 10m, Money.FromRupees(500.05m), StockDirection.Outward),
            }));
        Post(30, zeta, 700.07m, sales, Bill(BillRefType.NewRef, "Z-2", 700.07m, 200));
        Post(40, zeta, -1_000.11m, cash, Bill(BillRefType.AgstRef, "Z-1", 1_000.11m));
        Post(45, zeta, -50.05m, cash, Bill(BillRefType.OnAccount, string.Empty, 50.05m));
        Post(12, alpha, 300.03m, sales, Bill(BillRefType.NewRef, "A-1", 300.03m, 15));
        Post(70, alpha, -90.09m, cash, Bill(BillRefType.Advance, "A-ADV", 90.09m));
        Post(20, dollar, 8_333.33m, sales, Bill(BillRefType.NewRef, "D-1", 8_333.33m, 25),
            forex: new ForexInfo(usd.Id, new Money(100m), 83.3333m));
        Post(50, dollar, -3_333.33m, cash, Bill(BillRefType.AgstRef, "D-1", 3_333.33m),
            forex: new ForexInfo(usd.Id, new Money(40m), 83.3333m));
        Post(8, supplier, -444.44m, purchases, Bill(BillRefType.NewRef, "S-1", 444.44m, 60));
        Post(90, cash, 10.01m, sales, null);
        Post(100, zeta, -2_000.02m, cash, Bill(BillRefType.AgstRef, "Z-1", 2_000.02m), postDated: true);
        Post(101, alpha, -75.07m, cash, Bill(BillRefType.OnAccount, string.Empty, 75.07m), postDated: true);
        Post(102, zeta, 600.06m, sales, Bill(BillRefType.NewRef, "Z-9", 600.06m, 130), postDated: true);

        storage.Save(c);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
    }

    public Company Reload()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var fresh = new CompanyStorage(Dir);
        return fresh.Load(fresh.ListCompanies().Single(e => e.Name == Name));
    }

    /// <summary>A fresh shell over a fresh store in a real window, the company opened by Enter.</summary>
    public (MainWindow Window, MainWindowViewModel Vm) OpenInWindow(double width = 1440, double height = 900)
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var vm = new MainWindowViewModel(new CompanyStorage(Dir));
        var w = new MainWindow { DataContext = vm, Width = width, Height = height };
        w.Show();
        vm.ShowCompanySelect();
        KdKeys.Pump(w);
        KdKeys.ArrowToAndEnter(w, vm, Name);
        Assert.NotNull(vm.Company);
        vm.ShowGateway();
        KdKeys.Pump(w);
        return (w, vm);
    }

    public void Dispose()
    {
        try
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(Dir)) Directory.Delete(Dir, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

/// <summary>
/// Census 11.13 / 11.9 (T2-206), wave 17 track mb — the F12 (Configure) values, Alt+F12 (Range) and F5 / Ctrl+F8 of the
/// outstandings views, driven by the real keys on a book reloaded through a fresh store and read off the rows, the CSV
/// bytes and the drawn PDF strings. IV-508..IV-513.
/// </summary>
public sealed class MbOutstandingsConfigureTests : IDisposable
{
    private readonly MbOutstandingsBook _book = new();

    public void Dispose() => _book.Dispose();

    // ================================================================ helpers

    private static string Csv(ReportsViewModel r) =>
        Encoding.UTF8.GetString(CsvWriter.Write(ReportTabularProjector.Project(r)));

    private static string Pdf(ReportsViewModel r) =>
        string.Join("\n", OverdueExceptionReportsTests.DrawnStrings(ReportPdf.Render(ReportPrintProjector.Project(r),
            new PageConfig { Size = PageSize.A4, Orientation = PageOrientation.Landscape })));

    private static string[] Headers(ReportsViewModel r) => r.PayrollColumns.Select(c => c.Header).ToArray();

    /// <summary>The matrix cell of the one row whose Ref. No. (or, on the total, Party) is <paramref name="key"/>.</summary>
    private static string Cell(ReportsViewModel r, string key, string header)
    {
        var at = Array.IndexOf(Headers(r), header);
        Assert.True(at >= 0, $"no '{header}' column");
        return r.PayrollRows.Single(x => x.Cells[0].Text == key || x.Cells[1].Text == key).Cells[at].Text;
    }

    /// <summary>The one CSV line whose second field is <paramref name="reference"/>, split on commas.</summary>
    private static string[] CsvLine(string csv, string reference) =>
        csv.Split('\n').Select(l => l.TrimEnd('\r')).Single(l => l.Split(',').ElementAtOrDefault(1) == reference).Split(',');

    private static string[] CsvHeader(string csv) =>
        csv.Split('\n').Select(l => l.Trim('\r', '\uFEFF')).First(l => l.StartsWith("Party,", StringComparison.Ordinal)).Split(',');

    private static void TabTo(MainWindow w, Func<Control, bool> match, string what)
    {
        for (var i = 0; i < 60; i++)
        {
            if (w.FocusManager?.GetFocusedElement() is Control c && match(c)) return;
            KdKeys.Press(w, PhysicalKey.Tab);
        }
        Assert.Fail($"Tab never reached {what}.");
    }

    private static void Tick(MainWindow w, string caption)
    {
        TabTo(w, c => c is CheckBox b && Equals(b.Content, caption), caption);
        var box = (CheckBox)w.FocusManager!.GetFocusedElement()!;
        var before = box.IsChecked;
        w.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        w.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
        KdKeys.Pump(w);
        Assert.NotEqual(before, box.IsChecked);
    }

    /// <summary>Tab to the drop-down, Enter opens it, Down to the row, Enter takes it.</summary>
    private static void Pick(MainWindow w, string comboName, string caption)
    {
        TabTo(w, c => c is ComboBox b && b.Name == comboName, comboName);
        var combo = (ComboBox)w.FocusManager!.GetFocusedElement()!;
        KdKeys.Press(w, PhysicalKey.Enter);
        Assert.True(combo.IsDropDownOpen);
        var steps = combo.Items.Cast<object>().Select(o => o.ToString()).ToList().IndexOf(caption) - combo.SelectedIndex;
        for (var i = 0; i < Math.Abs(steps); i++)
            KdKeys.Press(w, steps > 0 ? PhysicalKey.ArrowDown : PhysicalKey.ArrowUp);
        KdKeys.Press(w, PhysicalKey.Enter);
        Assert.False(combo.IsDropDownOpen);
        Assert.Equal(caption, combo.SelectedItem?.ToString());
    }

    private static void TypeInto(MainWindow w, string boxName, string text)
    {
        TabTo(w, c => c is TextBox b && b.Name == boxName, boxName);
        KdKeys.Retype(w, text);
    }

    /// <summary>Alt+G to a view, then F2 and the as-at date, so every view stands on books-begin + 90.</summary>
    private void Open(MainWindow w, MainWindowViewModel vm, params string[] path)
    {
        foreach (var step in path) KdKeys.ArrowToAndEnter(w, vm, step);
        Assert.Equal(Screen.Report, vm.CurrentScreen);
        KdKeys.Press(w, PhysicalKey.F2);
        vm.ReportConfig!.AsOfText = ApexDate.Format(_book.AsOf);
        Apply(w, vm);
        Assert.Equal(_book.AsOf, vm.Reports!.AsOf);
    }

    private static readonly string[] Outs = { "Statements of Accounts", "Outstandings" };

    /// <summary>Ctrl+A on the panel, then Esc back to the report.</summary>
    private static void Apply(MainWindow w, MainWindowViewModel vm)
    {
        KdKeys.Press(w, PhysicalKey.A, RawInputModifiers.Control);
        var status = vm.ReportConfig?.Status ?? vm.ReportSortFilter!.Status;
        Assert.Contains("Applied", status, StringComparison.Ordinal);
        KdKeys.Press(w, PhysicalKey.Escape);
        Assert.Equal(Screen.Report, vm.CurrentScreen);
    }

    // ================================================================ F12 on Bills Receivable / Payable

    [AvaloniaFact]
    public void F12_hides_and_adds_the_receivable_columns_on_screen_in_the_csv_and_on_the_page()
    {
        var (w, vm) = _book.OpenInWindow();
        try
        {
            Open(w, vm, Outs.Append("Receivables").ToArray());
            var r = vm.Reports!;
            Assert.Equal(new[] { "Party", "Ref. No.", "Date", "Due Date", "Original", "Pending", "Overdue Days", "Ageing" }, Headers(r));
            var untouched = Csv(r);
            Assert.Equal("10000.49", CsvTotal(untouched, "Total Receivable", 5));

            KdKeys.Press(w, PhysicalKey.F12);
            Tick(w, "Include Post-Dated Transactions");
            Tick(w, "Show Bills in Foreign Exchange");
            Tick(w, "Show Opening Amount");
            Tick(w, "Show Due On");
            Tick(w, "Show Overdue days / Age of Bill in Days");
            Apply(w, vm);

            string[] expected = { "Party", "Ref. No.", "Date", "Pending", "Post-Dated Amount", "Foreign Currency", "Ageing" };
            Assert.Equal(expected, Headers(r));
            // Every figure stays under its own heading after the columns moved.
            Assert.Equal("4,000.39", Cell(r, "Z-1", "Pending"));
            Assert.Equal("2,000.02 Cr", Cell(r, "Z-1", "Post-Dated Amount"));
            Assert.Equal(string.Empty, Cell(r, "Z-1", "Foreign Currency"));
            Assert.Equal("USD 60.00 Dr", Cell(r, "D-1", "Foreign Currency"));
            Assert.Equal("61-90 days", Cell(r, "D-1", "Ageing"));
            Assert.Equal("10,000.49", Cell(r, "Total Receivable", "Pending"));
            Assert.Equal("2,000.02 Cr", Cell(r, "Total Receivable", "Post-Dated Amount"));

            // The realised screen draws the new headings.
            var drawn = w.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();
            Assert.Contains("Post-Dated Amount", drawn);
            Assert.Contains("Foreign Currency", drawn);
            Assert.DoesNotContain("Overdue Days", drawn);

            var csv = Csv(r);
            Assert.Equal(expected, CsvHeader(csv));
            var z1 = CsvLine(csv, "Z-1");
            Assert.Equal(new[] { "4000.39", "2,000.02 Cr".Replace(",", string.Empty) },
                new[] { z1[3], (z1[4] + z1[5]).Trim('"') });
            // The post-dated money no listed bill shows is said, its two sides apart.
            Assert.Contains("Post-dated, not on a bill listed above: 600.06 Dr, 75.07 Cr", csv, StringComparison.Ordinal);

            var page = Pdf(r);
            Assert.Contains("USD 60.00 Dr", page, StringComparison.Ordinal);
            Assert.Contains("2,000.02 Cr", page, StringComparison.Ordinal);
            Assert.Contains("10,000.49", page, StringComparison.Ordinal);

            // Back to the first five values: byte-identical to the untouched report.
            KdKeys.Press(w, PhysicalKey.F12);
            foreach (var caption in new[]
                     {
                         "Include Post-Dated Transactions", "Show Bills in Foreign Exchange", "Show Opening Amount", "Show Due On",
                         "Show Overdue days / Age of Bill in Days",
                     }) Tick(w, caption);
            Apply(w, vm);
            Assert.Equal(untouched, Csv(r));
        }
        finally { w.Close(); }
    }

    /// <summary>Field <paramref name="at"/> of the CSV line starting with <paramref name="label"/>.</summary>
    private static string CsvTotal(string csv, string label, int at) =>
        csv.Split('\n').Select(l => l.TrimEnd('\r')).Single(l => l.StartsWith(label + ",", StringComparison.Ordinal)).Split(',')[at];

    [AvaloniaFact]
    public void F12_names_sorting_and_range_of_bills_reorder_and_filter_the_receivables_and_the_total_says_overdue()
    {
        var (w, vm) = _book.OpenInWindow();
        try
        {
            Open(w, vm, Outs.Append("Receivables").ToArray());
            var r = vm.Reports!;
            string[] Refs() => r.PayrollRows.Where(x => !x.IsTotal).Select(x => x.Cells[1].Text).ToArray();
            Assert.Equal(new[] { "Z-1", "Z-2", "A-1", "D-1" }, Refs());

            KdKeys.Press(w, PhysicalKey.F12);
            Pick(w, "NameStyleCombo", "Alias (Name)");
            Pick(w, "BillSortingCombo", "Amount (Decreasing)");
            Apply(w, vm);
            Assert.Equal(new[] { "D-1", "Z-1", "Z-2", "A-1" }, Refs());
            Assert.Equal("ZS (Zeta Stores)", Cell(r, "Z-1", "Party"));
            Assert.Equal("Alpha Mart", Cell(r, "A-1", "Party"));
            Assert.StartsWith("ZS (Zeta Stores),Z-1,", string.Join(',', CsvLine(Csv(r), "Z-1")), StringComparison.Ordinal);

            KdKeys.Press(w, PhysicalKey.F12);
            Pick(w, "RangeOfBillsCombo", "Overdue Bills");
            Apply(w, vm);
            Assert.Equal(new[] { "D-1", "Z-1", "A-1" }, Refs());
            Assert.Equal("9,300.42", Cell(r, "Total Overdue Receivables", "Pending"));
            // The same state Ctrl+B's Type of Bills holds — one value, two doors.
            Assert.Equal(TypeOfBills.OverdueBills, r.TypeOfBills);
            Assert.Contains("Total Overdue Receivables,", Csv(r), StringComparison.Ordinal);
        }
        finally { w.Close(); }
    }

    [AvaloniaFact]
    public void F12_detail_values_add_the_item_the_narration_and_the_post_dated_receipt_under_an_open_bill()
    {
        var (w, vm) = _book.OpenInWindow();
        try
        {
            Open(w, vm, Outs.Append("Receivables").ToArray());
            var r = vm.Reports!;
            for (var i = 0; i < r.PayrollRows.Count + 2 && r.SelectedMatrixRow?.BillReference != "Z-1"; i++)
                KdKeys.Press(w, PhysicalKey.ArrowDown);
            KdKeys.Press(w, PhysicalKey.Enter);
            Assert.Equal(2, r.PayrollRows.Count(x => x.IsBillTransaction));

            // The bill stays open through F12, so the detail values show on the report the operator returns to.
            KdKeys.Press(w, PhysicalKey.F12);
            Tick(w, "Include Post-Dated Transactions");
            Tick(w, "Show Opening Amount");
            Tick(w, "Show Qty Info in Detailed Format");
            Tick(w, "Show Narrations also");
            Apply(w, vm);

            var detail = r.PayrollRows.Where(x => x.IsBillTransaction).ToList();
            Assert.Contains(detail, x => x.Cells[0].Text.Trim() == "Widget" && x.Cells[1].Text == "10 Nos @ 500.05");
            Assert.Equal("Narration: Ten widgets sold to the corner shop on usual terms",
                string.Join(' ', detail.Where(x => x.Cells[1].Text.Length == 0).Select(x => x.Cells[0].Text.Trim())));
            // With Original hidden the detail money moves to Pending — still one column, still footing to the bill
            // plus its post-dated receipt: 5,000.50 Dr, 1,000.11 Cr, 2,000.02 Cr.
            var pending = Array.IndexOf(Headers(r), "Pending");
            Assert.Equal(new[] { "5,000.50 Dr", "1,000.11 Cr", "2,000.02 Cr" },
                detail.Select(x => x.Cells[pending].Text).Where(t => t.Length > 0).ToArray());
            Assert.Equal("Agst Ref (post-dated)", detail[^1].Cells[1].Text);
            var csv = Csv(r);
            Assert.Contains("10 Nos @ 500.05", csv, StringComparison.Ordinal);
            Assert.Contains("Ten widgets", csv, StringComparison.Ordinal);
            Assert.Contains("10 Nos @ 500.05", Pdf(r), StringComparison.Ordinal);

            // Enter on the bill hides all of it.
            for (var i = 0; i < r.PayrollRows.Count + 2 && r.SelectedMatrixRow?.BillReference != "Z-1"; i++)
                KdKeys.Press(w, PhysicalKey.ArrowUp);
            KdKeys.Press(w, PhysicalKey.Enter);
            Assert.DoesNotContain(r.PayrollRows, x => x.IsBillTransaction);
        }
        finally { w.Close(); }
    }

    // ================================================================ F12 on the other four

    [AvaloniaFact]
    public void F12_on_overdue_receivables_changes_the_bill_facts_and_the_order_and_offers_no_range_of_bills()
    {
        var (w, vm) = _book.OpenInWindow();
        try
        {
            LcKeys.GoTo(w, vm, "Overdue Receivables");
            KdKeys.Press(w, PhysicalKey.F2);
            vm.ReportConfig!.AsOfText = ApexDate.Format(_book.AsOf);
            Apply(w, vm);
            var r = vm.Reports!;
            string Text(string reference) => r.Rows.Single(x => x.BillReference == reference).Particulars + " | "
                + r.Rows.Single(x => x.BillReference == reference).Secondary;
            Assert.StartsWith("Z-1  ·  70 days overdue | Due ", Text("Z-1"), StringComparison.Ordinal);
            Assert.DoesNotContain("Opening", Csv(r), StringComparison.Ordinal);

            KdKeys.Press(w, PhysicalKey.F12);
            Assert.False(vm.ReportConfig!.ShowRangeOfBills);
            Assert.DoesNotContain(w.GetVisualDescendants().OfType<ComboBox>(), b => b.Name == "RangeOfBillsCombo" && b.IsEffectivelyVisible);
            Tick(w, "Include Post-Dated Transactions");
            Tick(w, "Show Bills in Foreign Exchange");
            Tick(w, "Show Opening Amount");
            Tick(w, "Show Due On");
            Tick(w, "Show Overdue days / Age of Bill in Days");
            Pick(w, "BillSortingCombo", "Alphabetical (Increasing)");
            Apply(w, vm);

            Assert.StartsWith("Z-1 | Post-dated 2,000.02 Cr  ·  Opening 5,000.50  ·  Bill date ", Text("Z-1"), StringComparison.Ordinal);
            Assert.StartsWith("D-1 | USD 60.00 Dr  ·  Opening 8,333.33  ·  Bill date ", Text("D-1"), StringComparison.Ordinal);
            Assert.Equal(new[] { "Alpha Mart", "Dollar Buyer", "Zeta Stores" },
                r.Rows.Where(x => x.DrillLedgerId != Guid.Empty).Select(x => x.Particulars).ToArray());
            var csv = Csv(r);
            Assert.Contains("Opening 5,000.50", csv, StringComparison.Ordinal);
            Assert.Contains("Total Overdue Receivables,9300.42", csv, StringComparison.Ordinal);
            Assert.Contains("Post-dated on the bills above: 2,000.02 Cr", csv, StringComparison.Ordinal);
            Assert.Contains("Post-dated, not on a bill listed above: 600.06 Dr, 75.07 Cr", csv, StringComparison.Ordinal);
        }
        finally { w.Close(); }
    }

    [Theory]
    [InlineData(ReportKind.PayablesOutstanding)]
    [InlineData(ReportKind.OverduePayables)]
    public void The_payable_views_take_the_same_values(ReportKind kind)
    {
        var r = new ReportsViewModel(_book.Reload(), kind);
        r.SetAsOf(_book.AsOf);
        var untouched = Csv(r);
        var panel = new ReportConfigViewModel(r);
        panel.Apply();
        Assert.Equal(untouched, Csv(r));          // opening and applying F12 changes nothing
        panel.ShowOverdueDays = false;
        panel.Apply();
        Assert.NotEqual(untouched, Csv(r));
        Assert.Contains("444.44", Csv(r), StringComparison.Ordinal);
        Assert.DoesNotContain("30 days overdue", Csv(r), StringComparison.Ordinal);
        Assert.DoesNotContain("Overdue Days", Csv(r), StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void F12_overdue_bills_on_ledger_outstandings_drops_on_account_and_labels_the_total()
    {
        var (w, vm) = _book.OpenInWindow();
        try
        {
            Open(w, vm, Outs.Concat(new[] { "Ledger", "Zeta Stores" }).ToArray());
            var r = vm.Reports!;
            Assert.Contains("Total,4650.41,0.00", Csv(r), StringComparison.Ordinal);

            KdKeys.Press(w, PhysicalKey.F12);
            Pick(w, "RangeOfBillsCombo", "Overdue Bills");
            Pick(w, "NameStyleCombo", "Alias Only");
            Apply(w, vm);
            var csv = Csv(r);
            Assert.Equal("Ledger Outstandings — ZS", r.Title);
            Assert.Contains("Total Overdue Bills,4000.39,0.00", csv, StringComparison.Ordinal);
            Assert.DoesNotContain("On Account", csv, StringComparison.Ordinal);
            Assert.DoesNotContain("Z-2", csv, StringComparison.Ordinal);
            Assert.Contains("61-90 days,4000.39,0.00", csv, StringComparison.Ordinal);
        }
        finally { w.Close(); }
    }

    // ================================================================ F5 / Ctrl+F8 on Group Outstandings

    [AvaloniaFact]
    public void Ctrl_F8_lists_the_groups_bills_and_F5_returns_to_the_ledgers_instead_of_opening_vouchers()
    {
        var (w, vm) = _book.OpenInWindow();
        try
        {
            Open(w, vm, Outs.Concat(new[] { "Group", "Sundry Debtors" }).ToArray());
            var r = vm.Reports!;
            var ledgerWise = Csv(r);
            Assert.Contains("Total,9860.35,0.00", ledgerWise, StringComparison.Ordinal);
            Assert.Equal("Ledger-wise", vm.ButtonBar.Single(b => b.Key == "F5").Caption);
            Assert.Equal("Bill-wise", vm.ButtonBar.Single(b => b.Key == "Ctrl+F8").Caption);

            KdKeys.Press(w, PhysicalKey.F8, RawInputModifiers.Control);
            Assert.Equal(Screen.Report, vm.CurrentScreen);
            Assert.Same(r, vm.Reports);
            Assert.Null(vm.InventoryVoucherEntry);
            var z1 = r.Rows.Single(x => x.BillReference == "Z-1");
            Assert.EndsWith("  Z-1  ·  Zeta Stores", z1.Particulars, StringComparison.Ordinal);
            Assert.StartsWith("Due " + ApexDate.Format(_book.S.AddDays(20)) + "  ·  70 days overdue  ·  Opening 5,000.50", z1.Secondary, StringComparison.Ordinal);
            Assert.Equal("4,000.39", z1.Debit);
            Assert.Equal("90.09", r.Rows.Single(x => x.BillReference == "A-ADV").Credit);
            Assert.Equal("50.05", r.Rows.Single(x => x.Particulars == "On Account  ·  Zeta Stores").Credit);
            // Gross by side: 4,000.39 + 700.07 + 300.03 + 5,000.00 = 10,000.49 Dr; 90.09 + 50.05 = 140.14 Cr. The
            // difference, 9,860.35, is the ledger-wise total.
            Assert.Contains("Total,10000.49,140.14", Csv(r), StringComparison.Ordinal);
            AssertColumnsFoot(r);
            Assert.Contains("10,000.49", Pdf(r), StringComparison.Ordinal);

            // Enter on a bill shows its transactions here too.
            KdKeys.HighlightRowAndEnter(w, r, x => x.BillReference == "Z-1");
            Assert.Equal(2, r.Rows.Count(x => x.IsBillTransaction));

            // F5 under the F12 panel neither opens a Payment nor changes the level behind the panel.
            KdKeys.Press(w, PhysicalKey.F12);
            KdKeys.Press(w, PhysicalKey.F5);
            Assert.Equal(Screen.ReportConfig, vm.CurrentScreen);
            Assert.True(r.IsGroupBillWise);
            KdKeys.Press(w, PhysicalKey.Escape);

            KdKeys.Press(w, PhysicalKey.F5);
            Assert.Equal(Screen.Report, vm.CurrentScreen);
            Assert.Null(vm.VoucherEntry);
            Assert.Equal(ledgerWise, Csv(r));
            KdKeys.Press(w, PhysicalKey.F5);                    // already there: still not a Payment
            Assert.Equal(Screen.Report, vm.CurrentScreen);
            Assert.Equal(ledgerWise, Csv(r));
        }
        finally { w.Close(); }
    }

    /// <summary>The bill and On Account rows above the total sum to it, column by column.</summary>
    private static void AssertColumnsFoot(ReportsViewModel r)
    {
        var rows = r.Rows.ToList();
        var at = rows.FindIndex(x => x.IsTotal);
        Assert.True(at > 0);
        decimal Sum(Func<ReportRow, string> cell) => rows.Take(at).Where(x => !x.IsBillTransaction)
            .Sum(x => cell(x).Length == 0 ? 0m : decimal.Parse(cell(x), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(rows[at].Debit, IndianFormat.AmountAlways(Sum(x => x.Debit)));
        Assert.Equal(rows[at].Credit, IndianFormat.AmountAlways(Sum(x => x.Credit)));
        // And the ageing band foots to the bills.
        var band = rows.Skip(rows.FindIndex(x => x.Particulars.StartsWith("Ageing by", StringComparison.Ordinal)) + 1).ToList();
        decimal Parse(string t) => t.Length == 0 ? 0m : decimal.Parse(t, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(rows.Where(x => x.IsBillLine).Sum(x => Parse(x.Debit)), band.Sum(x => Parse(x.Debit)));
        Assert.Equal(rows.Where(x => x.IsBillLine).Sum(x => Parse(x.Credit)), band.Sum(x => Parse(x.Credit)));
    }

    [AvaloniaFact]
    public void F12_on_the_ledger_wise_group_offers_only_what_acts_and_carries_into_the_ledger_it_opens()
    {
        var (w, vm) = _book.OpenInWindow();
        try
        {
            Open(w, vm, Outs.Concat(new[] { "Group", "Sundry Debtors" }).ToArray());
            var r = vm.Reports!;
            KdKeys.Press(w, PhysicalKey.F12);
            var shown = w.GetVisualDescendants().OfType<CheckBox>().Where(b => b.IsEffectivelyVisible).Select(b => b.Content as string).ToList();
            Assert.Contains("Include Post-Dated Transactions", shown);
            Assert.DoesNotContain("Show Due On", shown);
            Tick(w, "Include Post-Dated Transactions");
            Pick(w, "NameStyleCombo", "Name (Alias)");
            Pick(w, "BillSortingCombo", "Amount (Increasing)");
            Apply(w, vm);
            Assert.Equal(new[] { "Alpha Mart", "Zeta Stores (ZS)", "Dollar Buyer" },
                r.Rows.Where(x => x.DrillLedgerId != Guid.Empty).Select(x => x.Particulars).ToArray());
            // The row is the whole ledger, so its post-dated money is too: the new Z-9 and the receipt.
            Assert.StartsWith("post-dated 600.06 Dr, 2,000.02 Cr, 2 pending bills", r.Rows.Single(x => x.Particulars.StartsWith("Zeta", StringComparison.Ordinal)).Secondary, StringComparison.Ordinal);
            Assert.StartsWith("post-dated 75.07 Cr, ", r.Rows.Single(x => x.Particulars == "Alpha Mart").Secondary, StringComparison.Ordinal);

            KdKeys.HighlightRowAndEnter(w, r, x => x.Particulars.StartsWith("Zeta", StringComparison.Ordinal));
            Assert.Equal(ReportKind.LedgerOutstandings, vm.Reports!.Kind);
            Assert.Equal("Ledger Outstandings — Zeta Stores (ZS)", vm.Reports.Title);
            Assert.StartsWith("Post-dated 2,000.02 Cr", vm.Reports.Rows.Single(x => x.BillReference == "Z-1").Secondary, StringComparison.Ordinal);
            Assert.Contains(vm.Reports.Rows, x => x.Particulars == "Post-dated, not on a bill listed above: 600.06 Dr");
        }
        finally { w.Close(); }
    }

    // ================================================================ Alt+F12 (Range)

    [AvaloniaFact]
    public void Alt_F12_range_filters_the_receivables_by_each_field_and_the_total_and_buckets_are_the_listed_bills()
    {
        var (w, vm) = _book.OpenInWindow();
        try
        {
            Open(w, vm, Outs.Append("Receivables").ToArray());
            var r = vm.Reports!;
            var untouched = Csv(r);
            string[] Refs() => r.PayrollRows.Where(x => !x.IsTotal).Select(x => x.Cells[1].Text).ToArray();
            void Range(string box, string text)
            {
                KdKeys.Press(w, PhysicalKey.F12, RawInputModifiers.Alt);
                Assert.Equal(Screen.ReportSortFilter, vm.CurrentScreen);
                Assert.Equal("Range Filter — Alt+F12", vm.ScreenTitle);
                vm.ClearReportSortFilter();
                TypeInto(w, box, text);
                Apply(w, vm);
            }

            Range("BillRangeDateFromText", ApexDate.Format(_book.S.AddDays(20)));
            Assert.Equal(new[] { "Z-2", "D-1" }, Refs());
            Range("BillRangeDateToText", ApexDate.Format(_book.S.AddDays(12)));
            Assert.Equal(new[] { "Z-1", "A-1" }, Refs());
            Range("BillRangeOriginalMinText", "5000.51");         // Z-1's original is 5,000.50
            Assert.Equal(new[] { "D-1" }, Refs());
            Range("BillRangeOriginalMaxText", "700.07");
            Assert.Equal(new[] { "Z-2", "A-1" }, Refs());
            Range("BillRangePendingMinText", "4000.39");
            Assert.Equal(new[] { "Z-1", "D-1" }, Refs());
            Range("BillRangeLedgerContains", "zs");               // by alias
            Assert.Equal(new[] { "Z-1", "Z-2" }, Refs());
            Range("BillRangeReferenceContains", "-1");
            Assert.Equal(new[] { "Z-1", "A-1", "D-1" }, Refs());
            Range("BillRangePendingMaxText", "4000.39");
            Assert.Equal(new[] { "Z-1", "Z-2", "A-1" }, Refs());

            Assert.Equal("5,000.49", Cell(r, "Total Receivable (range filtered)", "Pending"));
            Assert.Equal(5_000.49m, r.PayrollRows2.Sum(x => decimal.Parse(x.Cells[1].Text, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture)));
            var csv = Csv(r);
            Assert.Equal("5000.49", CsvTotal(csv, "Total Receivable (range filtered)", 5));
            Assert.Contains("Range: Pending up to 4,000.39", csv, StringComparison.Ordinal);
            Assert.DoesNotContain("D-1", csv, StringComparison.Ordinal);
            Assert.Contains("range filtered", Pdf(r), StringComparison.Ordinal);

            // A bound that cannot be read is refused and the report keeps its range.
            KdKeys.Press(w, PhysicalKey.F12, RawInputModifiers.Alt);
            TypeInto(w, "BillRangePendingMinText", "abc");
            KdKeys.Press(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.Contains("Unrecognized Pending amount", vm.ReportSortFilter!.Status, StringComparison.Ordinal);
            Assert.Equal(csv, Csv(r));
            vm.ClearReportSortFilter();
            KdKeys.Press(w, PhysicalKey.Escape);
            Assert.Equal(untouched, Csv(r));
        }
        finally { w.Close(); }
    }

    [AvaloniaFact]
    public void Alt_F12_range_on_overdue_ledger_and_group_lists_and_totals_only_the_matching_rows()
    {
        var (w, vm) = _book.OpenInWindow();
        try
        {
            // Group, ledger-wise: the two fields that fit a ledger row.
            Open(w, vm, Outs.Concat(new[] { "Group", "Sundry Debtors" }).ToArray());
            var g = vm.Reports!;
            KdKeys.Press(w, PhysicalKey.F12, RawInputModifiers.Alt);
            Assert.DoesNotContain(w.GetVisualDescendants().OfType<TextBox>(), b => b.Name == "BillRangeDateFromText" && b.IsEffectivelyVisible);
            TypeInto(w, "BillRangePendingMinText", "4650.41");
            Apply(w, vm);
            Assert.Contains("Total (range filtered),9650.41,0.00", Csv(g), StringComparison.Ordinal);
            Assert.DoesNotContain("Alpha Mart", Csv(g), StringComparison.Ordinal);

            // Bill-wise: the level change clears the range; a new one leaves On Account out.
            KdKeys.Press(w, PhysicalKey.F8, RawInputModifiers.Control);
            Assert.True(g.BillRange.IsEmpty);
            KdKeys.Press(w, PhysicalKey.F12, RawInputModifiers.Alt);
            TypeInto(w, "BillRangeLedgerContains", "alpha");
            Apply(w, vm);
            Assert.Contains("Total (range filtered),300.03,90.09", Csv(g), StringComparison.Ordinal);
            AssertColumnsFoot(g);

            // Ledger.
            KdKeys.Press(w, PhysicalKey.F5);
            KdKeys.HighlightRowAndEnter(w, g, x => x.Particulars == "Zeta Stores");
            var l = vm.Reports!;
            Assert.Equal(ReportKind.LedgerOutstandings, l.Kind);
            KdKeys.Press(w, PhysicalKey.F12, RawInputModifiers.Alt);
            Assert.DoesNotContain(w.GetVisualDescendants().OfType<TextBox>(), b => b.Name == "BillRangeLedgerContains" && b.IsEffectivelyVisible);
            TypeInto(w, "BillRangeReferenceContains", "Z-2");
            Apply(w, vm);
            Assert.Contains("Total (range filtered),700.07,0.00", Csv(l), StringComparison.Ordinal);
            Assert.DoesNotContain("On Account", Csv(l), StringComparison.Ordinal);
            AssertColumnsFoot(l);

            // Overdue: the party count, the party total and the buckets follow the range.
            LcKeys.GoTo(w, vm, "Overdue Receivables");
            var o = vm.Reports!;
            o.SetAsOf(_book.AsOf);
            KdKeys.Press(w, PhysicalKey.F12, RawInputModifiers.Alt);
            TypeInto(w, "BillRangeLedgerContains", "zeta");
            Apply(w, vm);
            Assert.Equal("4,000.39", o.Rows.Single(x => x.IsTotal).Amount);
            Assert.Equal("Total Overdue Receivables (range filtered)", o.Rows.Single(x => x.IsTotal).Particulars);
            Assert.Single(o.Rows, x => x.DrillLedgerId != Guid.Empty);
            Assert.Contains("61-90 days,4000.39", Csv(o), StringComparison.Ordinal);
            Assert.DoesNotContain("D-1", Csv(o), StringComparison.Ordinal);
        }
        finally { w.Close(); }
    }

    // ================================================================ reach on a small screen; state does not leak

    [AvaloniaFact]
    public void Every_F12_value_is_reachable_by_Tab_and_inside_the_window_at_1280_by_720()
    {
        var (w, vm) = _book.OpenInWindow(1280, 720);
        try
        {
            Open(w, vm, Outs.Append("Receivables").ToArray());
            KdKeys.Press(w, PhysicalKey.F12);
            foreach (var name in new[] { "RangeOfBillsCombo", "NameStyleCombo", "BillSortingCombo" })
            {
                TabTo(w, c => c is ComboBox b && b.Name == name, name);
                var c = (Control)w.FocusManager!.GetFocusedElement()!;
                KdKeys.Pump(w);
                var at = c.TranslatePoint(new Avalonia.Point(0, 0), w)!.Value;
                Assert.True(at.Y >= 0 && at.Y + c.Bounds.Height <= 720, $"{name} is at {at.Y}, off the 720 window");
            }
            // Apply and the status line beside it: the panel scrolls to them.
            TabTo(w, c => c is Button b && Equals(b.Content, "Apply (Ctrl+A)"), "Apply");
            var apply = (Control)w.FocusManager!.GetFocusedElement()!;
            KdKeys.Pump(w);
            var bottom = apply.TranslatePoint(new Point(0, apply.Bounds.Height), w)!.Value.Y;
            var viewport = apply.GetVisualAncestors().OfType<ScrollViewer>().First();
            var end = viewport.TranslatePoint(new Point(0, viewport.Bounds.Height), w)!.Value.Y;
            Assert.True(bottom <= end + 0.5 && end <= 720, $"Apply ends at {bottom}, its viewport at {end}");
        }
        finally { w.Close(); }
    }

    [Fact]
    public void A_viewer_that_moves_to_another_view_does_not_carry_the_values_the_range_or_the_level()
    {
        var c = _book.Reload();
        var expected = new ReportsViewModel(c, ReportKind.PayablesOutstanding);
        var r = new ReportsViewModel(c, ReportKind.ReceivablesOutstanding);
        r.SetBillConfiguration(new OutstandingsConfiguration { ShowDueOn = false, IncludePostDated = true }, TypeOfBills.AllBills);
        r.SetBillRange(new BillRangeFilter { LedgerContains = "Zeta" });
        r.Show(ReportKind.PayablesOutstanding);
        Assert.Equal(Csv(expected), Csv(r));
    }
}
