using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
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
using DomainLedger = Apex.Ledger.Domain.Ledger;

namespace Apex.Desktop.Tests;

/// <summary>
/// The odd-paisa book every wave-16 track-lc test reads, built through a first shell, SAVED, and read back only
/// through a FRESH <see cref="CompanyStorage"/>.
///
/// <para>Orbit Traders (debtor, bill-wise): ORB-1 7,777.77 (Journal, day 5, due day 20) less 2,222.21 Agst (day 40)
/// less 1,111.11 Agst keyed "orb-1" in lower case (day 50) = 4,444.45 pending, 70 days overdue at the as-of; a
/// MEMORANDUM on day 60 that names ORB-1 for 999.99 (it must NOT appear — a memo never touches the books); ORB-2
/// 505.05 (day 10, due day 200, not due). Nova Retail (debtor, bill-wise): NV-9 300.03 (day 12, due day 15). A cash sale
/// of 10.01 on day 90 fixes the default as-of at books-begin + 90.</para>
/// </summary>
internal sealed class LcBillDetailBook : IDisposable
{
    public string Dir { get; } = Path.Combine(Path.GetTempPath(), "ApexLc_" + Guid.NewGuid().ToString("N"));
    public string Name { get; }
    public DateOnly BooksBegin { get; }
    public DateOnly AsOf { get; }
    public Guid Invoice { get; }
    public Guid Receipt1 { get; }
    public Guid Receipt2 { get; }
    public Guid Memo { get; }
    public Guid OrbitId { get; }

    public LcBillDetailBook()
    {
        var storage = new CompanyStorage(Dir);
        var vm = new MainWindowViewModel(storage);
        vm.NewCompanyName = "Lc Orbit " + Guid.NewGuid().ToString("N")[..6];
        vm.CreateCompany();
        var c = vm.Company!;
        Name = c.Name;
        var s = c.BooksBeginFrom;
        BooksBegin = s;
        AsOf = s.AddDays(90);

        var svc = new LedgerService(c);
        var journal = c.FindVoucherTypeByName("Journal")!;
        var memoType = c.FindVoucherTypeByName("Memorandum")!;
        var orbit = new DomainLedger(Guid.NewGuid(), "Orbit Traders", c.FindGroupByName("Sundry Debtors")!.Id,
            Money.Zero, true, maintainBillByBill: true);
        var nova = new DomainLedger(Guid.NewGuid(), "Nova Retail", c.FindGroupByName("Sundry Debtors")!.Id,
            Money.Zero, true, maintainBillByBill: true);
        var sales = new DomainLedger(Guid.NewGuid(), "Sales Lc", c.FindGroupByName("Sales Accounts")!.Id,
            Money.Zero, false);
        var cash = new DomainLedger(Guid.NewGuid(), "Cash Lc", c.FindGroupByName("Cash-in-Hand")!.Id,
            Money.Zero, true);
        foreach (var l in new[] { orbit, nova, sales, cash }) c.AddLedger(l);
        OrbitId = orbit.Id;

        Guid Sale(Guid typeId, DomainLedger party, int day, string reference, decimal amount, int dueDay)
        {
            var v = new Voucher(Guid.NewGuid(), typeId, s.AddDays(day), new[]
            {
                new EntryLine(party.Id, Money.FromRupees(amount), DrCr.Debit, billAllocations: new[]
                    { new BillAllocation(BillRefType.NewRef, reference, Money.FromRupees(amount), dueDate: s.AddDays(dueDay)) }),
                new EntryLine(sales.Id, Money.FromRupees(amount), DrCr.Credit),
            });
            svc.Post(v);
            return v.Id;
        }

        Guid Receipt(Guid typeId, int day, string reference, decimal amount)
        {
            var v = new Voucher(Guid.NewGuid(), typeId, s.AddDays(day), new[]
            {
                new EntryLine(cash.Id, Money.FromRupees(amount), DrCr.Debit),
                new EntryLine(orbit.Id, Money.FromRupees(amount), DrCr.Credit, billAllocations: new[]
                    { new BillAllocation(BillRefType.AgstRef, reference, Money.FromRupees(amount)) }),
            });
            svc.Post(v);
            return v.Id;
        }

        Invoice = Sale(journal.Id, orbit, 5, "ORB-1", 7_777.77m, 20);
        Sale(journal.Id, orbit, 10, "ORB-2", 505.05m, 200);
        Sale(journal.Id, nova, 12, "NV-9", 300.03m, 15);
        Receipt1 = Receipt(journal.Id, 40, "ORB-1", 2_222.21m);
        Receipt2 = Receipt(journal.Id, 50, "orb-1", 1_111.11m);
        Memo = Receipt(memoType.Id, 60, "ORB-1", 999.99m);
        svc.Post(new Voucher(Guid.NewGuid(), journal.Id, s.AddDays(90), new[]
        {
            new EntryLine(cash.Id, Money.FromRupees(10.01m), DrCr.Debit),
            new EntryLine(sales.Id, Money.FromRupees(10.01m), DrCr.Credit),
        }));

        storage.Save(c);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
    }

    public Company Reload()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var fresh = new CompanyStorage(Dir);
        return fresh.Load(fresh.ListCompanies().Single(e => e.Name == Name));
    }

    /// <summary>A fresh shell over a fresh store, the company opened by Enter on its Company Select row, hosted in a
    /// real headless window.</summary>
    public (MainWindow Window, MainWindowViewModel Vm) OpenInWindow()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var vm = new MainWindowViewModel(new CompanyStorage(Dir));
        var w = new MainWindow { DataContext = vm, Width = 1920, Height = 1080 };
        w.Show();
        vm.ShowCompanySelect();
        LcKeys.Pump(w);
        for (var i = 0; i < vm.Menu.Count + 2; i++)
        {
            if (vm.Menu[vm.SelectedIndex].Label == Name)
            {
                LcKeys.Press(w, PhysicalKey.Enter);
                Assert.NotNull(vm.Company);
                return (w, vm);
            }
            LcKeys.Press(w, PhysicalKey.ArrowDown);
        }
        Assert.Fail($"'{Name}' was not reachable on Company Select.");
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

/// <summary>Real-key helpers for the track-lc tests. Every walk is bounded (T2-169).</summary>
internal static class LcKeys
{
    public static void Pump(MainWindow w)
    {
        w.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        w.UpdateLayout();
    }

    public static void Press(MainWindow w, PhysicalKey key, RawInputModifiers mods = RawInputModifiers.None)
    {
        w.KeyPressQwerty(key, mods);
        Pump(w);
    }

    public static void Type(MainWindow w, string text)
    {
        foreach (var ch in text)
        {
            w.KeyTextInput(ch.ToString());
            Pump(w);
        }
    }

    /// <summary>Alt+G, type <paramref name="label"/>, Enter — the vendor's Go To door.</summary>
    public static void GoTo(MainWindow w, MainWindowViewModel vm, string label)
    {
        Press(w, PhysicalKey.G, RawInputModifiers.Alt);
        Assert.True(vm.IsGoToOpen);
        Type(w, label);
        Assert.Equal(label, vm.GoTo!.Selected!.Label);
        Press(w, PhysicalKey.Enter);
        Assert.False(vm.IsGoToOpen);
        Assert.Equal(Screen.Report, vm.CurrentScreen);
    }

    /// <summary>Real Down presses until the live report's SelectedRow matches — bounded by the row count.</summary>
    public static void DownToRow(MainWindow w, MainWindowViewModel vm, Func<ReportRow, bool> pick, string label)
    {
        var bound = vm.Reports!.Rows.Count + 2;
        for (var i = 0; i < bound; i++)
        {
            if (vm.Reports!.SelectedRow is { } r && pick(r)) return;
            Press(w, PhysicalKey.ArrowDown);
        }
        Assert.Fail($"The report highlight never reached '{label}' by Down.");
    }

    /// <summary>Real Down presses until the live MATRIX report's SelectedMatrixRow matches — bounded.</summary>
    public static void DownToMatrixRow(MainWindow w, MainWindowViewModel vm, Func<PayrollMatrixRowVm, bool> pick,
        string label)
    {
        var bound = vm.Reports!.PayrollRows.Count + 2;
        for (var i = 0; i < bound; i++)
        {
            if (vm.Reports!.SelectedMatrixRow is { } r && pick(r)) return;
            Press(w, PhysicalKey.ArrowDown);
        }
        Assert.Fail($"The matrix highlight never reached '{label}' by Down.");
    }

    public static string[] Texts(PayrollMatrixRowVm row) => row.Cells.Select(c => c.Text).ToArray();
}

/// <summary>
/// Wave 16, track lc — <b>T2-195</b> (Up / Down on every report page) and <b>T2-199</b> (show / hide an outstanding
/// bill's transaction details in place; Enter on a detail opens the voucher in alteration), census rows 11.13 and
/// 11.9. Vendor, by content (help.tallysolutions.com/manage-receivables-outstanding-tally/, last updated 2026-11-23):
/// <i>"Select any outstanding line and press Enter to show/hide the transaction details."</i> and <i>"Press Enter on
/// the transaction details to view the voucher in alteration mode."</i> Every UI test drives the REAL headless
/// <see cref="MainWindow"/> through its real key handler on a book reloaded through a fresh store.
/// </summary>
public sealed class LcReportArrowsBillDetailTests : IDisposable
{
    private readonly LcBillDetailBook _book = new();

    public void Dispose() => _book.Dispose();

    // ================================================================ engine: the detail projection

    [Fact]
    public void Transactions_of_a_bill_are_its_allocations_in_date_order_memo_excluded_and_foot_to_its_pending()
    {
        var c = _book.Reload();
        var tx = Outstandings.TransactionsOf(c, _book.OrbitId, "ORB-1", _book.AsOf);

        Assert.Equal(new[] { _book.Invoice, _book.Receipt1, _book.Receipt2 }, tx.Select(t => t.VoucherId).ToArray());
        Assert.Equal(new[] { "7777.77 Debit NewRef", "2222.21 Credit AgstRef", "1111.11 Credit AgstRef" },
            tx.Select(t => $"{t.Amount.Amount} {t.Side} {t.RefType}").ToArray());
        Assert.DoesNotContain(tx, t => t.VoucherId == _book.Memo);

        // The details foot to the bill line they sit under — the bill projection's OWN pending figure.
        var bill = Outstandings.Build(c, _book.AsOf).Receivables.Single(b => b.Reference == "ORB-1");
        Assert.Equal(4_444.45m, bill.Pending.Amount);
        Assert.Equal(bill.Pending.Amount, tx.Sum(t => t.Side == DrCr.Debit ? t.Amount.Amount : -t.Amount.Amount));

        // As-of before the first receipt: only the invoice.
        Assert.Single(Outstandings.TransactionsOf(c, _book.OrbitId, "ORB-1", _book.BooksBegin.AddDays(39)));
    }

    // ================================================================ T2-195: arrows on report pages

    [AvaloniaFact]
    public void Down_and_Enter_on_the_Day_Book_reach_and_open_a_voucher()
    {
        var (w, vm) = _book.OpenInWindow();
        try
        {
            LcKeys.GoTo(w, vm, "Day Book");
            Assert.Equal(ReportKind.DayBook, vm.Reports!.Kind);
            Assert.Null(vm.Reports.SelectedRow);

            LcKeys.Press(w, PhysicalKey.ArrowDown);
            var first = vm.Reports.SelectedRow;
            Assert.NotNull(first);
            Assert.True(LcKeysRows.IsContent(first!));

            LcKeys.DownToRow(w, vm, r => r.DrillVoucherId == _book.Receipt1, "the day-40 receipt");
            // Up steps back to a different row; Down returns.
            LcKeys.Press(w, PhysicalKey.ArrowUp);
            Assert.NotEqual(_book.Receipt1, vm.Reports.SelectedRow!.DrillVoucherId);
            LcKeys.Press(w, PhysicalKey.ArrowDown);
            Assert.Equal(_book.Receipt1, vm.Reports.SelectedRow!.DrillVoucherId);

            // The realised ListBox shows the same highlight the keys moved.
            var list = w.GetVisualDescendants().OfType<ListBox>()
                .First(lb => Equals(lb.Tag, "drill") && ReferenceEquals(lb.ItemsSource, vm.Reports.Rows));
            Assert.Same(vm.Reports.SelectedRow, list.SelectedItem);

            LcKeys.Press(w, PhysicalKey.Enter);
            Assert.Equal(Screen.VoucherDetail, vm.CurrentScreen);
            Assert.Equal(_book.Receipt1, vm.VoucherDetail!.VoucherId);
        }
        finally { w.Close(); }
    }

    [AvaloniaFact]
    public void Down_on_the_Trial_Balance_steps_over_totals_and_Enter_opens_the_ledger()
    {
        var (w, vm) = _book.OpenInWindow();
        try
        {
            LcKeys.GoTo(w, vm, "Trial Balance");
            var r = vm.Reports!;
            Assert.Equal(ReportKind.TrialBalance, r.Kind);

            // Walk the whole report with real Down presses: the highlight never lands on a total or a heading, and it
            // clamps at the last content row instead of wrapping.
            var visited = new List<ReportRow>();
            for (var i = 0; i < r.Rows.Count + 2; i++)
            {
                LcKeys.Press(w, PhysicalKey.ArrowDown);
                visited.Add(r.SelectedRow!);
            }
            Assert.All(visited, row => Assert.False(row.IsTotal || (row.IsHeader && !row.CanDrill), row.Particulars));
            Assert.Same(r.Rows.Last(LcKeysRows.IsContent), r.SelectedRow);

            // Up from the end walks back to Orbit Traders; Enter opens its vouchers.
            for (var i = 0; i < r.Rows.Count + 2 && r.SelectedRow!.Particulars != "Orbit Traders"; i++)
                LcKeys.Press(w, PhysicalKey.ArrowUp);
            Assert.Equal("Orbit Traders", r.SelectedRow!.Particulars);
            LcKeys.Press(w, PhysicalKey.Enter);
            Assert.Equal(Screen.LedgerVouchers, vm.CurrentScreen);
            Assert.Contains("Orbit Traders", vm.LedgerVouchers!.Title, StringComparison.Ordinal);
        }
        finally { w.Close(); }
    }

    // ================================================================ T2-199 on Bills Receivable (the matrix)

    [AvaloniaFact]
    public void Bills_receivable_Enter_shows_and_hides_a_bills_transactions_and_Enter_on_one_opens_it_in_alteration()
    {
        var (w, vm) = _book.OpenInWindow();
        try
        {
            LcKeys.GoTo(w, vm, "Receivables");
            var r = vm.Reports!;
            Assert.Equal(ReportKind.ReceivablesOutstanding, r.Kind);
            var before = r.PayrollRows.Count;

            LcKeys.DownToMatrixRow(w, vm, x => x.Cells.Count > 1 && x.Cells[1].Text == "ORB-1", "ORB-1");
            var bill = r.SelectedMatrixRow!;
            Assert.Equal("4,444.45", bill.Cells[5].Text);

            // The REALISED row paints the highlight (amber), and only that row.
            var painted = w.GetVisualDescendants().OfType<Border>()
                .Where(b => b.Classes.Contains("matrixRow")
                            && b.Background is ISolidColorBrush { Color: var col } && col == Color.Parse("#FFD54F"))
                .ToList();
            Assert.Single(painted);
            Assert.Same(bill, painted[0].DataContext);

            // Enter: the three transactions go in IN PLACE under the bill; the screen does not change.
            LcKeys.Press(w, PhysicalKey.Enter);
            Assert.Equal(Screen.Report, vm.CurrentScreen);
            Assert.Same(r, vm.Reports);
            Assert.Equal(before + 3, r.PayrollRows.Count);
            var at = r.PayrollRows.IndexOf(bill);
            var details = r.PayrollRows.Skip(at + 1).Take(3).ToList();
            Assert.All(details, d => Assert.True(d.IsBillTransaction));
            var d1 = $"{ApexDate.Format(_book.BooksBegin.AddDays(5))}";
            Assert.Equal(new[] { "      Journal No. 1", "New Ref", d1, "", "7,777.77 Dr", "", "", "" },
                LcKeys.Texts(details[0]));
            Assert.Equal("2,222.21 Cr", details[1].Cells[4].Text);
            Assert.Equal("Agst Ref", details[2].Cells[1].Text);
            Assert.Equal("1,111.11 Cr", details[2].Cells[4].Text);
            Assert.Same(bill, r.SelectedMatrixRow);

            // Down onto the day-40 receipt, Enter: the voucher opens in ALTERATION.
            LcKeys.Press(w, PhysicalKey.ArrowDown);
            LcKeys.Press(w, PhysicalKey.ArrowDown);
            Assert.Same(details[1], r.SelectedMatrixRow);
            LcKeys.Press(w, PhysicalKey.Enter);
            Assert.Equal(Screen.VoucherEntry, vm.CurrentScreen);
            Assert.True(vm.VoucherEntry!.IsAltering);
            Assert.Equal(_book.Receipt1, vm.VoucherEntry.AlteringVoucherId);

            // Esc back to the report; Up to the bill, Enter hides the details again.
            LcKeys.Press(w, PhysicalKey.Escape);
            Assert.Equal(Screen.Report, vm.CurrentScreen);
            var live = vm.Reports!;
            for (var i = 0; i < live.PayrollRows.Count + 2
                            && !(live.SelectedMatrixRow is { BillLedgerId: var id, BillReference: "ORB-1" } && id != Guid.Empty); i++)
                LcKeys.Press(w, PhysicalKey.ArrowUp);
            Assert.Equal("ORB-1", live.SelectedMatrixRow!.BillReference);
            var withDetails = live.PayrollRows.Count;
            LcKeys.Press(w, PhysicalKey.Enter);
            Assert.Equal(withDetails - 3, live.PayrollRows.Count);
            Assert.DoesNotContain(live.PayrollRows, x => x.IsBillTransaction);
        }
        finally { w.Close(); }
    }

    // ================================================================ T2-199 on Overdue Receivables

    [AvaloniaFact]
    public void Overdue_receivables_Enter_on_a_bill_shows_its_transactions_in_place_and_Enter_on_one_alters_it()
    {
        var (w, vm) = _book.OpenInWindow();
        try
        {
            LcKeys.GoTo(w, vm, "Overdue Receivables");
            var r = vm.Reports!;
            Assert.Equal(ReportKind.OverdueReceivables, r.Kind);
            var before = r.Rows.Count;

            LcKeys.DownToRow(w, vm, x => x.IsBillLine && x.BillReference == "ORB-1", "ORB-1");
            LcKeys.Press(w, PhysicalKey.Enter);
            Assert.Equal(Screen.Report, vm.CurrentScreen);
            Assert.Equal(before + 3, r.Rows.Count);
            var at = r.Rows.IndexOf(r.SelectedRow!);
            var details = r.Rows.Skip(at + 1).Take(3).ToList();
            Assert.Equal(new[] { "7,777.77 Dr", "2,222.21 Cr", "1,111.11 Cr" }, details.Select(d => d.Amount).ToArray());
            Assert.Equal(new[] { "New Ref", "Agst Ref", "Agst Ref" }, details.Select(d => d.Secondary).ToArray());
            Assert.All(details, d => Assert.True(d.IsBillTransaction));

            // The realised list shows the expanded rows.
            var list = w.GetVisualDescendants().OfType<ListBox>()
                .First(lb => Equals(lb.Tag, "drill") && ReferenceEquals(lb.ItemsSource, r.Rows));
            Assert.Equal(r.Rows.Count, list.ItemCount);

            LcKeys.DownToRow(w, vm, x => x.IsBillTransaction && x.DrillVoucherId == _book.Receipt2, "the day-50 receipt");
            LcKeys.Press(w, PhysicalKey.Enter);
            Assert.Equal(Screen.VoucherEntry, vm.CurrentScreen);
            Assert.True(vm.VoucherEntry!.IsAltering);
            Assert.Equal(_book.Receipt2, vm.VoucherEntry.AlteringVoucherId);
        }
        finally { w.Close(); }
    }

    [AvaloniaFact]
    public void Overdue_receivables_second_Enter_on_the_bill_hides_the_details()
    {
        var (w, vm) = _book.OpenInWindow();
        try
        {
            LcKeys.GoTo(w, vm, "Overdue Receivables");
            var r = vm.Reports!;
            var before = r.Rows.Select(x => x.Particulars).ToArray();
            LcKeys.DownToRow(w, vm, x => x.IsBillLine && x.BillReference == "ORB-1", "ORB-1");
            LcKeys.Press(w, PhysicalKey.Enter);
            Assert.Equal(before.Length + 3, r.Rows.Count);
            Assert.True(r.SelectedRow!.IsBillLine);
            LcKeys.Press(w, PhysicalKey.Enter);
            Assert.Equal(before, r.Rows.Select(x => x.Particulars).ToArray());
        }
        finally { w.Close(); }
    }

    // ================================================================ T2-199 on Ledger Outstandings (via Group)

    [AvaloniaFact]
    public void Group_then_ledger_outstandings_by_keys_expand_a_bill_on_the_ledger_side_columns()
    {
        var (w, vm) = _book.OpenInWindow();
        try
        {
            vm.ShowGateway();
            LcKeys.Pump(w);
            KdKeys.ArrowToAndEnter(w, vm, "Statements of Accounts");
            KdKeys.ArrowToAndEnter(w, vm, "Outstandings");
            KdKeys.ArrowToAndEnter(w, vm, "Group");
            KdKeys.ArrowToAndEnter(w, vm, "Sundry Debtors");
            Assert.Equal(ReportKind.GroupOutstandings, vm.Reports!.Kind);

            // Group level: Down to Orbit Traders, Enter drills to its Ledger Outstandings (vendor's next level).
            LcKeys.DownToRow(w, vm, x => x.Particulars == "Orbit Traders", "Orbit Traders");
            LcKeys.Press(w, PhysicalKey.Enter);
            var r = vm.Reports!;
            Assert.Equal(ReportKind.LedgerOutstandings, r.Kind);

            LcKeys.DownToRow(w, vm, x => x.IsBillLine && x.BillReference == "ORB-1", "ORB-1");
            Assert.Equal("4,444.45", r.SelectedRow!.Debit);
            LcKeys.Press(w, PhysicalKey.Enter);
            Assert.Equal(Screen.Report, vm.CurrentScreen);
            var at = r.Rows.IndexOf(r.SelectedRow!);
            var details = r.Rows.Skip(at + 1).TakeWhile(x => x.IsBillTransaction).ToList();
            Assert.Equal(new[] { "7,777.77|", "|2,222.21", "|1,111.11" },
                details.Select(d => $"{d.Debit}|{d.Credit}").ToArray());

            LcKeys.Press(w, PhysicalKey.ArrowDown);
            Assert.Equal(_book.Invoice, r.SelectedRow!.DrillVoucherId);
            LcKeys.Press(w, PhysicalKey.Enter);
            Assert.Equal(Screen.VoucherEntry, vm.CurrentScreen);
            Assert.Equal(_book.Invoice, vm.VoucherEntry!.AlteringVoucherId);
            // The opened voucher is the reloaded book's invoice, its odd-paisa amount intact on the alteration grid.
            Assert.Contains(vm.VoucherEntry.Lines, l => l.AmountText == "7,777.77" || l.AmountText == "7777.77");
        }
        finally { w.Close(); }
    }

    // ================================================================ placement: menus keep their arrows

    [AvaloniaFact]
    public void Arrows_on_the_gateway_menu_still_move_the_menu_not_a_report()
    {
        var (w, vm) = _book.OpenInWindow();
        try
        {
            vm.ShowGateway();
            LcKeys.Pump(w);
            var start = vm.SelectedIndex;
            LcKeys.Press(w, PhysicalKey.ArrowDown);
            Assert.NotEqual(start, vm.SelectedIndex);
        }
        finally { w.Close(); }
    }
}

/// <summary>
/// Wave 16, track lc — <b>T2-197</b>: on the Credit Notes against Purchases finder (ours, IV-439) Up / Down move the
/// row highlight and Enter opens the NOTE the row stands for. Before this the matrix rows carried no voucher id, so
/// the finder named a note the operator could not reach from it. The book is the ka finder's legacy shape (a Credit
/// Note returning 3 @ 123.45 against Sales, linked to a purchase), saved and reopened through a fresh store.
/// </summary>
public sealed class LcCreditNoteFinderEnterTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ApexLcCn_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private (string Name, Guid NoteId) Seed()
    {
        var storage = new CompanyStorage(_dir);
        var vm = new MainWindowViewModel(storage);
        vm.NewCompanyName = "Lc Finder " + Guid.NewGuid().ToString("N")[..6];
        vm.CreateCompany();
        var c = vm.Company!;
        var start = c.BooksBeginFrom;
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
        svc.Post(new Voucher(noteId, TypeOf(VoucherBaseType.CreditNote), start.AddDays(40),
            new List<EntryLine> { new(sales.Id, new Money(370.35m), DrCr.Debit), new(supplier.Id, new Money(370.35m), DrCr.Credit) },
            number: 1, partyId: supplier.Id,
            inventoryLines: new[] { new VoucherInventoryLine(item.Id, c.MainLocation!.Id, 3m, new Money(123.45m)) }));
        storage.Save(c);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        return (c.Name, noteId);
    }

    [AvaloniaFact]
    public void Down_then_Enter_on_a_finder_row_opens_the_credit_note_it_names()
    {
        var (name, noteId) = Seed();
        var vm = new MainWindowViewModel(new CompanyStorage(_dir));
        var w = new MainWindow { DataContext = vm, Width = 1920, Height = 1080 };
        w.Show();
        try
        {
            vm.ShowCompanySelect();
            LcKeys.Pump(w);
            for (var i = 0; i < vm.Menu.Count + 2 && vm.Menu[vm.SelectedIndex].Label != name; i++)
                LcKeys.Press(w, PhysicalKey.ArrowDown);
            Assert.Equal(name, vm.Menu[vm.SelectedIndex].Label);
            LcKeys.Press(w, PhysicalKey.Enter);
            Assert.NotNull(vm.Company);

            LcKeys.GoTo(w, vm, "Credit Notes against Purchases");
            var r = vm.Reports!;
            Assert.Equal(ReportKind.CreditNotesAgainstPurchases, r.Kind);

            LcKeys.Press(w, PhysicalKey.ArrowDown);
            Assert.Equal(noteId, r.SelectedMatrixRow!.DrillVoucherId);
            Assert.Equal("Supplier", r.SelectedMatrixRow.Cells[2].Text);
            // The total row is stepped over: a second Down stays on the one note.
            LcKeys.Press(w, PhysicalKey.ArrowDown);
            Assert.Equal(noteId, r.SelectedMatrixRow!.DrillVoucherId);

            LcKeys.Press(w, PhysicalKey.Enter);
            Assert.Equal(Screen.VoucherDetail, vm.CurrentScreen);
            Assert.Equal(noteId, vm.VoucherDetail!.VoucherId);
        }
        finally { w.Close(); }
    }
}

internal static class LcKeysRows
{
    public static bool IsContent(ReportRow r) => ReportsViewModel.IsKeyboardRow(r);
}
