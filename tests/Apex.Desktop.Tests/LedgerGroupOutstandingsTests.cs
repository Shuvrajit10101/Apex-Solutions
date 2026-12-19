using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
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
/// The odd-paisa book both wave-15 track-kd test classes read (census 11.9 and the 11.13 regrade proof). Built through
/// a first shell, SAVED, and read back only through a FRESH <see cref="CompanyStorage"/>.
///
/// <para>As-of = books-begin + 120, which is also the date of the LAST voucher, so every report opens on it by
/// default. Acme Traders (debtor, bill-wise): INV-A 10,000.37 (day 10, due 40) less 3,333.33 Agst on day 45 = 6,667.04
/// pending (80 overdue, 110 old); INV-B 2,500.01 (day 110, due ON the as-of date); INV-C 1,234.57 (day 60, no due date
/// so due = bill date, 60 overdue); INV-D 999.99 (day 20, due 105, 15 overdue); an On Account receipt of 111.11 (day
/// 50). Closing 11,290.50 Dr = bills 11,401.61 less On Account 111.11. Bharat Retail (debtor, NOT bill-wise): 505.05
/// Dr, no bills. Zenith Supplies (creditor, bill-wise): PB-8 444.43 (day 30, due 60: 60 overdue, 90 old); PB-9
/// 7,777.77 (day 50, due 100: 20 overdue, 70 old); PB-10 3,000.03 (day 115, due 130: not due). Closing 11,222.23 Cr.
/// A cash sale of 10.01 on day 120 fixes the default as-of.</para>
/// </summary>
internal sealed class KdOutstandingsBook : IDisposable
{
    public string Dir { get; } = Path.Combine(Path.GetTempPath(), "ApexKdOuts_" + Guid.NewGuid().ToString("N"));
    public string Name { get; }
    public DateOnly AsOf { get; }
    public DateOnly BooksBegin { get; }
    public Guid InvA { get; private set; }

    public KdOutstandingsBook(string name)
    {
        var storage = new CompanyStorage(Dir);
        var vm = new MainWindowViewModel(storage);
        vm.NewCompanyName = name + " " + Guid.NewGuid().ToString("N")[..6];
        vm.CreateCompany();
        var c = vm.Company!;
        Name = c.Name;
        var s = c.BooksBeginFrom;
        BooksBegin = s;
        AsOf = s.AddDays(120);

        var svc = new LedgerService(c);
        var journal = c.FindVoucherTypeByName("Journal")!;
        var acme = new DomainLedger(Guid.NewGuid(), "Acme Traders", c.FindGroupByName("Sundry Debtors")!.Id,
            Money.Zero, true, maintainBillByBill: true);
        var bharat = new DomainLedger(Guid.NewGuid(), "Bharat Retail", c.FindGroupByName("Sundry Debtors")!.Id,
            Money.Zero, true);
        var zenith = new DomainLedger(Guid.NewGuid(), "Zenith Supplies", c.FindGroupByName("Sundry Creditors")!.Id,
            Money.Zero, false, maintainBillByBill: true);
        var sales = new DomainLedger(Guid.NewGuid(), "Sales Kd", c.FindGroupByName("Sales Accounts")!.Id,
            Money.Zero, false);
        var purchases = new DomainLedger(Guid.NewGuid(), "Purchases Kd", c.FindGroupByName("Purchase Accounts")!.Id,
            Money.Zero, true);
        var cash = new DomainLedger(Guid.NewGuid(), "Cash Kd", c.FindGroupByName("Cash-in-Hand")!.Id,
            Money.Zero, true);
        foreach (var l in new[] { acme, bharat, zenith, sales, purchases, cash }) c.AddLedger(l);

        BillAllocation New(string reference, decimal amount, int? dueDay) => dueDay is { } d
            ? new BillAllocation(BillRefType.NewRef, reference, Money.FromRupees(amount), dueDate: s.AddDays(d))
            : new BillAllocation(BillRefType.NewRef, reference, Money.FromRupees(amount));

        Guid Sale(int day, string reference, decimal amount, int? dueDay)
        {
            var v = new Voucher(Guid.NewGuid(), journal.Id, s.AddDays(day), new[]
            {
                new EntryLine(acme.Id, Money.FromRupees(amount), DrCr.Debit,
                    billAllocations: new[] { New(reference, amount, dueDay) }),
                new EntryLine(sales.Id, Money.FromRupees(amount), DrCr.Credit),
            });
            svc.Post(v);
            return v.Id;
        }

        void Purchase(int day, string reference, decimal amount, int dueDay) =>
            svc.Post(new Voucher(Guid.NewGuid(), journal.Id, s.AddDays(day), new[]
            {
                new EntryLine(purchases.Id, Money.FromRupees(amount), DrCr.Debit),
                new EntryLine(zenith.Id, Money.FromRupees(amount), DrCr.Credit,
                    billAllocations: new[] { New(reference, amount, dueDay) }),
            }));

        InvA = Sale(10, "INV-A", 10_000.37m, 40);
        svc.Post(new Voucher(Guid.NewGuid(), journal.Id, s.AddDays(45), new[]
        {
            new EntryLine(cash.Id, Money.FromRupees(3_333.33m), DrCr.Debit),
            new EntryLine(acme.Id, Money.FromRupees(3_333.33m), DrCr.Credit, billAllocations: new[]
                { new BillAllocation(BillRefType.AgstRef, "INV-A", Money.FromRupees(3_333.33m)) }),
        }));
        svc.Post(new Voucher(Guid.NewGuid(), journal.Id, s.AddDays(50), new[]
        {
            new EntryLine(cash.Id, Money.FromRupees(111.11m), DrCr.Debit),
            new EntryLine(acme.Id, Money.FromRupees(111.11m), DrCr.Credit, billAllocations: new[]
                { new BillAllocation(BillRefType.OnAccount, string.Empty, Money.FromRupees(111.11m)) }),
        }));
        Sale(110, "INV-B", 2_500.01m, 120);
        Sale(60, "INV-C", 1_234.57m, null);
        Sale(20, "INV-D", 999.99m, 105);
        svc.Post(new Voucher(Guid.NewGuid(), journal.Id, s.AddDays(30), new[]
        {
            new EntryLine(bharat.Id, Money.FromRupees(505.05m), DrCr.Debit),
            new EntryLine(sales.Id, Money.FromRupees(505.05m), DrCr.Credit),
        }));
        Purchase(30, "PB-8", 444.43m, 60);
        Purchase(50, "PB-9", 7_777.77m, 100);
        Purchase(115, "PB-10", 3_000.03m, 130);
        svc.Post(new Voucher(Guid.NewGuid(), journal.Id, s.AddDays(120), new[]
        {
            new EntryLine(cash.Id, Money.FromRupees(10.01m), DrCr.Debit),
            new EntryLine(sales.Id, Money.FromRupees(10.01m), DrCr.Credit),
        }));

        storage.Save(c);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
    }

    /// <summary>The book read back through a fresh store handle.</summary>
    public Company Reload()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var fresh = new CompanyStorage(Dir);
        return fresh.Load(fresh.ListCompanies().Single(e => e.Name == Name));
    }

    /// <summary>A SECOND shell over a FRESH store, with the saved company opened from Company Select.</summary>
    public MainWindowViewModel OpenInFreshShell()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var vm = new MainWindowViewModel(new CompanyStorage(Dir));
        vm.ShowCompanySelect();
        var bound = vm.Menu.Count + 2;
        for (var i = 0; i < bound; i++)
        {
            if (vm.Menu[vm.SelectedIndex].Label == Name)
            {
                vm.Menu[vm.SelectedIndex].Activate();
                Assert.NotNull(vm.Company);
                return vm;
            }
            vm.MoveDown();
        }
        Assert.Fail($"'{Name}' was not reachable on Company Select.");
        return vm;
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

/// <summary>Real-key helpers shared by the track-kd tests. Every menu walk is bounded (T2-169).</summary>
internal static class KdKeys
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

    /// <summary>Arrows down the ACTIVE column until the highlighted row carries <paramref name="label"/>, then Enter.</summary>
    public static void ArrowToAndEnter(MainWindow w, MainWindowViewModel vm, string label)
    {
        for (var i = 0; i < vm.Menu.Count + 2; i++)
        {
            if (vm.Menu[vm.SelectedIndex].Label == label)
            {
                Press(w, PhysicalKey.Enter);
                return;
            }
            Press(w, PhysicalKey.ArrowDown);
        }
        Assert.Fail($"'{label}' was not reachable by arrow keys in the active column.");
    }

    /// <summary>Highlights the open REPORT's row matching <paramref name="match"/> on the REALISED report list
    /// (Tag="drill", bound to THIS report's rows) — the two-way binding a click or arrow key drives, the same
    /// method <c>HeadlessMainWindowTests</c> uses because a headless window grants no control focus — then presses
    /// the real Enter key on the window.</summary>
    public static void HighlightRowAndEnter(MainWindow w, ReportsViewModel r, Func<ReportRow, bool> match)
    {
        var list = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(w).OfType<ListBox>()
            .First(lb => Equals(lb.Tag, "drill") && ReferenceEquals(lb.ItemsSource, r.Rows));
        list.SelectedItem = r.Rows.Single(match);
        Pump(w);
        Assert.Same(list.SelectedItem, r.SelectedRow);
        Press(w, PhysicalKey.Enter);
    }

    public static TextBox Focused(MainWindow w) => Assert.IsType<TextBox>(w.FocusManager?.GetFocusedElement());

    /// <summary>Clears the focused box with End then bounded Backspaces, and types <paramref name="text"/>.</summary>
    public static void Retype(MainWindow w, string text)
    {
        var box = Focused(w);
        Press(w, PhysicalKey.End);
        for (var i = 0; i < 8 && (box.Text ?? string.Empty).Length > 0; i++)
            Press(w, PhysicalKey.Backspace);
        Assert.Equal(string.Empty, box.Text ?? string.Empty);
        Type(w, text);
    }

    /// <summary>The ageing band of a Ledger / Group Outstandings view: "label=debit|credit" per row after the heading.</summary>
    public static string[] TwoColumnAgeing(ReportsViewModel r)
    {
        var rows = r.Rows.ToList();
        var heading = rows.FindIndex(x => x.IsHeader && x.Particulars.StartsWith("Ageing by", StringComparison.Ordinal));
        Assert.True(heading >= 0, "no ageing heading row");
        return rows.Skip(heading + 1).Select(x => $"{x.Particulars}={x.Debit}|{x.Credit}").ToArray();
    }
}

/// <summary>
/// Census <b>11.9</b> — <b>Ledger Outstandings</b> and <b>Group Outstandings</b> (wave 15, track kd; IV-454..IV-457).
///
/// <para>Vendor (TallyPrime), opened by content 2026-12-03: help.tallysolutions.com/manage-receivables-outstanding-tally/
/// (last updated 2026-11-23) — <i>"Gateway of Tally &gt; Display More Reports &gt; Statements of Accounts &gt;
/// Outstandings &gt; Ledger"</i> and <i>"... &gt; Outstandings &gt; Group"</i>; help.tallysolutions.com/tally-prime/
/// analysis-verification/outstandings-tally/ — Ledger Outstandings <i>"displays the details of the Bill-wise and On
/// Account transactions"</i>.</para>
///
/// <para>Every figure is read off the book RELOADED through a fresh store; the keyboard tests open it in a SECOND
/// shell over a fresh store and reach the reports by the real arrow / Enter / F6 / Ctrl+E keys.</para>
/// </summary>
public sealed class LedgerGroupOutstandingsTests : IDisposable
{
    private readonly KdOutstandingsBook _book = new("Kd Outs");

    public void Dispose() => _book.Dispose();

    private static ReportsViewModel Ledger(Company c, string name) =>
        new(c, ReportKind.LedgerOutstandings, scopeMasterId: c.FindLedgerByName(name)!.Id);

    private static ReportsViewModel Group(Company c, string name) =>
        new(c, ReportKind.GroupOutstandings, scopeMasterId: c.FindGroupByName(name)!.Id);

    private static ReportRow Bill(ReportsViewModel r, string reference) =>
        r.Rows.Single(x => !x.IsHeader && !x.IsTotal && x.Particulars.EndsWith("  " + reference, StringComparison.Ordinal));

    // ================================================================ figures off the RELOADED book

    [Fact]
    public void Ledger_outstandings_lists_each_open_bill_and_the_on_account_money_and_totals_to_the_ledger_closing()
    {
        var c = _book.Reload();
        var r = Ledger(c, "Acme Traders");

        Assert.Equal("Ledger Outstandings — Acme Traders", r.Title);
        Assert.True(r.IsTwoColumn);
        Assert.Equal("6,667.04", Bill(r, "INV-A").Debit);
        Assert.Equal(string.Empty, Bill(r, "INV-A").Credit);
        Assert.Contains("Opening 10,000.37", Bill(r, "INV-A").Secondary, StringComparison.Ordinal);
        Assert.Contains("80 days overdue", Bill(r, "INV-A").Secondary, StringComparison.Ordinal);
        Assert.Contains("61-90 days", Bill(r, "INV-A").Secondary, StringComparison.Ordinal);
        Assert.Equal("2,500.01", Bill(r, "INV-B").Debit);
        Assert.Contains("not overdue", Bill(r, "INV-B").Secondary, StringComparison.Ordinal);
        Assert.Equal("1,234.57", Bill(r, "INV-C").Debit);
        Assert.Contains("60 days overdue", Bill(r, "INV-C").Secondary, StringComparison.Ordinal);
        Assert.Equal("999.99", Bill(r, "INV-D").Debit);
        Assert.Equal(_book.InvA, Bill(r, "INV-A").DrillVoucherId);

        var onAccount = r.Rows.Single(x => x.Particulars == "On Account");
        Assert.Equal(string.Empty, onAccount.Debit);
        Assert.Equal("111.11", onAccount.Credit);

        var total = r.Rows.Single(x => x.IsTotal);
        Assert.Equal("11,290.50", total.Debit);
        Assert.Equal("0.00", total.Credit);
        // The total IS the ledger's own closing — computed independently through the balance primitive.
        var acme = c.FindLedgerByName("Acme Traders")!;
        Assert.Equal(11_290.50m, LedgerBalances.SignedClosing(c, acme, _book.AsOf));

        Assert.Equal(new[]
            {
                "Not due=2,500.01|", "0-30 days=999.99|", "31-60 days=1,234.57|", "61-90 days=6,667.04|", "90+ days=0.00|",
            },
            KdKeys.TwoColumnAgeing(r));
    }

    [Fact]
    public void A_creditor_ledger_carries_its_bills_on_the_credit_side()
    {
        var r = Ledger(_book.Reload(), "Zenith Supplies");
        Assert.Equal("444.43", Bill(r, "PB-8").Credit);
        Assert.Equal("7,777.77", Bill(r, "PB-9").Credit);
        Assert.Equal("3,000.03", Bill(r, "PB-10").Credit);
        Assert.DoesNotContain(r.Rows, x => x.Particulars == "On Account");
        var total = r.Rows.Single(x => x.IsTotal);
        Assert.Equal("0.00", total.Debit);
        Assert.Equal("11,222.23", total.Credit);
        Assert.Equal(new[]
            {
                "Not due=|3,000.03", "0-30 days=|7,777.77", "31-60 days=|444.43", "61-90 days=|0.00", "90+ days=|0.00",
            },
            KdKeys.TwoColumnAgeing(r));
    }

    [Fact]
    public void A_ledger_without_bill_by_bill_is_wholly_on_account()
    {
        var r = Ledger(_book.Reload(), "Bharat Retail");
        var onAccount = r.Rows.Single(x => x.Particulars == "On Account");
        Assert.Equal("505.05", onAccount.Debit);
        Assert.Equal("505.05", r.Rows.Single(x => x.IsTotal).Debit);
        Assert.DoesNotContain(r.Rows, x => x.DrillVoucherId != Guid.Empty);
    }

    [Fact]
    public void Group_outstandings_lists_every_ledger_under_the_group_with_its_debit_or_credit_closing_and_ageing()
    {
        var c = _book.Reload();
        var debtors = Group(c, "Sundry Debtors");
        Assert.Equal("Group Outstandings — Sundry Debtors", debtors.Title);

        var acme = debtors.Rows.Single(x => x.Particulars == "Acme Traders");
        Assert.Equal("11,290.50", acme.Debit);
        Assert.Equal("4 pending bills, 8,901.60 overdue", acme.Secondary);
        Assert.Equal(c.FindLedgerByName("Acme Traders")!.Id, acme.DrillLedgerId);
        var bharat = debtors.Rows.Single(x => x.Particulars == "Bharat Retail");
        Assert.Equal("505.05", bharat.Debit);
        Assert.Equal("no pending bills", bharat.Secondary);
        var total = debtors.Rows.Single(x => x.IsTotal);
        Assert.Equal("11,795.55", total.Debit);
        Assert.Equal("0.00", total.Credit);
        Assert.Equal(new[]
            {
                "Not due=2,500.01|0.00", "0-30 days=999.99|0.00", "31-60 days=1,234.57|0.00", "61-90 days=6,667.04|0.00",
                "90+ days=0.00|0.00",
            },
            KdKeys.TwoColumnAgeing(debtors));

        var creditors = Group(c, "Sundry Creditors");
        var zenith = creditors.Rows.Single(x => x.Particulars == "Zenith Supplies");
        Assert.Equal("11,222.23", zenith.Credit);
        Assert.Equal("3 pending bills, 8,222.20 overdue", zenith.Secondary);
        Assert.Equal("11,222.23", creditors.Rows.Single(x => x.IsTotal).Credit);
        Assert.Equal(new[]
            {
                "Not due=0.00|3,000.03", "0-30 days=0.00|7,777.77", "31-60 days=0.00|444.43", "61-90 days=0.00|0.00",
                "90+ days=0.00|0.00",
            },
            KdKeys.TwoColumnAgeing(creditors));
    }

    [Fact]
    public void F2_as_of_and_an_Alt_F2_period_end_move_the_ledger_and_group_figures()
    {
        var c = _book.Reload();
        var r = Ledger(c, "Acme Traders");
        // F2: as at day 50 — INV-A (after the day-45 receipt), INV-D and the day-50 On Account receipt only.
        r.SetAsOf(_book.BooksBegin.AddDays(50));
        Assert.Equal("6,667.04", Bill(r, "INV-A").Debit);
        Assert.Equal("999.99", Bill(r, "INV-D").Debit);
        Assert.DoesNotContain(r.Rows, x => x.Particulars.EndsWith("  INV-B", StringComparison.Ordinal));
        Assert.DoesNotContain(r.Rows, x => x.Particulars.EndsWith("  INV-C", StringComparison.Ordinal));
        Assert.Equal("111.11", r.Rows.Single(x => x.Particulars == "On Account").Credit);
        Assert.Equal("7,555.92", r.Rows.Single(x => x.IsTotal).Debit);

        // Alt+F2: the period END is the as-of date (day 49 — before the On Account receipt).
        r.SetPeriod(_book.BooksBegin, _book.BooksBegin.AddDays(49));
        Assert.DoesNotContain(r.Rows, x => x.Particulars == "On Account");
        Assert.Equal("7,667.03", r.Rows.Single(x => x.IsTotal).Debit);

        var g = Group(c, "Sundry Debtors");
        g.SetAsOf(_book.BooksBegin.AddDays(50));
        Assert.Equal("7,555.92", g.Rows.Single(x => x.Particulars == "Acme Traders").Debit);
        Assert.Equal("2 pending bills, 6,667.04 overdue", g.Rows.Single(x => x.Particulars == "Acme Traders").Secondary);
    }

    // ================================================================ egress bytes (CSV / PDF projections)

    private static string Csv(ReportsViewModel r) => Encoding.UTF8.GetString(CsvWriter.Write(ReportTabularProjector.Project(r)));

    [Fact]
    public void Csv_bytes_carry_the_ledger_and_group_figures_in_their_debit_and_credit_columns()
    {
        var c = _book.Reload();
        var ledger = Csv(Ledger(c, "Acme Traders"));
        Assert.Contains("Particulars,Debit,Credit", ledger, StringComparison.Ordinal);
        Assert.Contains("INV-A  Opening 10,000.37", ledger, StringComparison.Ordinal);
        Assert.Contains(",6667.04,", ledger, StringComparison.Ordinal);
        Assert.Contains("On Account  money no open bill carries,,111.11", ledger, StringComparison.Ordinal);
        Assert.Contains("Total,11290.50,0.00", ledger, StringComparison.Ordinal);
        Assert.Contains("61-90 days,6667.04,", ledger, StringComparison.Ordinal);

        var group = Csv(Group(c, "Sundry Creditors"));
        Assert.Contains("Zenith Supplies  3 pending bills, 8,222.20 overdue\",,11222.23", group, StringComparison.Ordinal);
        Assert.Contains("Total,0.00,11222.23", group, StringComparison.Ordinal);
        Assert.Contains("31-60 days,0.00,444.43", group, StringComparison.Ordinal);
    }

    [Fact]
    public void The_printed_page_draws_the_ledger_figures()
    {
        var r = Ledger(_book.Reload(), "Acme Traders");
        var drawn = DrawnStrings(ReportPdf.Render(ReportPrintProjector.Project(r), new PageConfig
        {
            Size = PageSize.A4,
            Orientation = PageOrientation.Portrait,
            FooterText = "Apex Solutions  -  Page {page} of {pages}",
        }));
        Assert.Contains(drawn, d => d.Contains("6,667.04", StringComparison.Ordinal));
        Assert.Contains(drawn, d => d.Contains("11,290.50", StringComparison.Ordinal));
        Assert.Contains(drawn, d => d.Contains("On Account", StringComparison.Ordinal));
    }

    /// <summary>The strings a PDF actually DREW (same parse as <c>OverdueExceptionReportsTests.DrawnStrings</c>).</summary>
    private static List<string> DrawnStrings(byte[] pdf)
    {
        string text = Encoding.Latin1.GetString(pdf);
        var drawn = new List<string>();
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] != '(') continue;
            if (i > 0 && text[i - 1] == '\\') continue;
            var sb = new StringBuilder();
            int j = i + 1;
            bool closed = false;
            for (; j < text.Length; j++)
            {
                char ch = text[j];
                if (ch == '\\')
                {
                    if (j + 1 < text.Length) sb.Append(text[++j]);
                    continue;
                }
                if (ch == ')') { closed = true; break; }
                sb.Append(ch);
            }
            if (!closed || j + 3 >= text.Length || text.Substring(j + 1, 3) != " Tj") continue;
            drawn.Add(sb.ToString());
            i = j + 3;
        }
        return drawn;
    }

    // ================================================================ reach: the real keys, a fresh store

    [AvaloniaFact]
    public void Outstandings_Group_then_Enter_on_a_ledger_then_Enter_on_a_bill_by_keyboard_on_a_fresh_store()
    {
        var vm = _book.OpenInFreshShell();
        var w = new MainWindow { DataContext = vm, Width = 1440, Height = 900 };
        w.Show();
        try
        {
            vm.ShowGateway();
            KdKeys.Pump(w);
            KdKeys.ArrowToAndEnter(w, vm, "Statements of Accounts");
            KdKeys.ArrowToAndEnter(w, vm, "Outstandings");
            KdKeys.ArrowToAndEnter(w, vm, "Group");
            Assert.Equal("Group Outstandings", vm.Columns[^1].Title);
            KdKeys.ArrowToAndEnter(w, vm, "Sundry Debtors");

            Assert.Equal(Screen.Report, vm.CurrentScreen);
            Assert.Equal(ReportKind.GroupOutstandings, vm.Reports!.Kind);
            Assert.True(vm.IsReportContext);
            Assert.Equal("11,795.55", vm.Reports.Rows.Single(x => x.IsTotal).Debit);

            var group = vm.Reports;
            KdKeys.HighlightRowAndEnter(w, group, x => x.Particulars == "Acme Traders");

            Assert.Equal(ReportKind.LedgerOutstandings, vm.Reports!.Kind);
            Assert.Equal("11,290.50", vm.Reports.Rows.Single(x => x.IsTotal).Debit);

            // Wave 16 (lc): Enter on a bill shows its transaction details IN PLACE (vendor: "Select any outstanding
            // line and press Enter to show/hide the transaction details."); the invoice is the first detail row.
            KdKeys.HighlightRowAndEnter(w, vm.Reports, x => x.Particulars.EndsWith("  INV-A", StringComparison.Ordinal));
            Assert.Equal(Screen.Report, vm.CurrentScreen);
            Assert.Equal(ReportKind.LedgerOutstandings, vm.Reports!.Kind);
            Assert.Contains(vm.Reports.Rows, x => x.IsBillTransaction && x.DrillVoucherId == _book.InvA);

            // Esc once: back from the ledger view to the group view the drill started from.
            KdKeys.Press(w, PhysicalKey.Escape);
            Assert.Same(group, vm.Reports);
            Assert.Equal("11,795.55", vm.Reports!.Rows.Single(x => x.IsTotal).Debit);
        }
        finally { w.Close(); }
    }

    /// <summary>
    /// The group view's F2 as-of and F6 windows, both set by keys, carry into the Ledger Outstandings an Enter on a
    /// ledger row opens — so the drilled ledger foots to the row the operator pressed Enter on.
    /// </summary>
    [AvaloniaFact]
    public void A_group_drill_carries_the_F2_as_of_and_the_F6_windows_into_the_ledger_view_on_a_fresh_store()
    {
        var vm = _book.OpenInFreshShell();
        var w = new MainWindow { DataContext = vm, Width = 1440, Height = 900 };
        w.Show();
        try
        {
            vm.ShowGateway();
            KdKeys.Pump(w);
            KdKeys.ArrowToAndEnter(w, vm, "Statements of Accounts");
            KdKeys.ArrowToAndEnter(w, vm, "Outstandings");
            KdKeys.ArrowToAndEnter(w, vm, "Group");
            KdKeys.ArrowToAndEnter(w, vm, "Sundry Debtors");
            Assert.Equal(ReportKind.GroupOutstandings, vm.Reports!.Kind);

            // F2: as at books-begin + 50, applied with Ctrl+A.
            KdKeys.Press(w, PhysicalKey.F2);
            var cfg = Assert.IsType<ReportConfigViewModel>(vm.ReportConfig);
            Assert.False(cfg.UsePeriod);
            cfg.AsOfText = _book.BooksBegin.AddDays(50).ToString("dd-MMM-yyyy", System.Globalization.CultureInfo.InvariantCulture);
            KdKeys.Press(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.Equal("Applied — report recomputed.", cfg.Status);
            // The panel is a column to the report's right; Esc closes it back onto the re-projected report.
            KdKeys.Press(w, PhysicalKey.Escape);
            Assert.Equal(Screen.Report, vm.CurrentScreen);
            Assert.Equal(_book.BooksBegin.AddDays(50), vm.Reports!.AsOf);
            Assert.Equal("7,555.92", vm.Reports.Rows.Single(x => x.Particulars == "Acme Traders").Debit);

            // F6 > Ageing by Due Date > criteria 1-15 / 16-60 / ...
            KdKeys.Press(w, PhysicalKey.F6);
            KdKeys.Press(w, PhysicalKey.Enter);
            Assert.Equal(Screen.AgeingCriteria, vm.CurrentScreen);
            KdKeys.Press(w, PhysicalKey.Tab);
            KdKeys.Retype(w, "15");
            KdKeys.Press(w, PhysicalKey.Tab);
            KdKeys.Retype(w, "16");
            KdKeys.Press(w, PhysicalKey.Enter);
            Assert.Equal(Screen.Report, vm.CurrentScreen);
            Assert.Equal(ReportKind.GroupOutstandings, vm.Reports!.Kind);

            KdKeys.HighlightRowAndEnter(w, vm.Reports, x => x.Particulars == "Acme Traders");

            var ledger = vm.Reports!;
            Assert.Equal(ReportKind.LedgerOutstandings, ledger.Kind);
            Assert.Equal(_book.BooksBegin.AddDays(50), ledger.AsOf);
            Assert.Equal("7,555.92", ledger.Rows.Single(x => x.IsTotal).Debit);
            Assert.Equal(new[]
                {
                    "Not due=999.99|", "1-15 days=6,667.04|", "16-60 days=0.00|", "61-90 days=0.00|", "91+ days=0.00|",
                },
                KdKeys.TwoColumnAgeing(ledger));
        }
        finally { w.Close(); }
    }

    [AvaloniaFact]
    public void Outstandings_Ledger_picker_then_F6_criteria_re_age_and_Ctrl_E_writes_the_csv_on_a_fresh_store()
    {
        var vm = _book.OpenInFreshShell();
        var w = new MainWindow { DataContext = vm, Width = 1440, Height = 900 };
        w.Show();
        var outDir = Path.Combine(_book.Dir, "export");
        try
        {
            vm.ShowGateway();
            KdKeys.Pump(w);
            KdKeys.ArrowToAndEnter(w, vm, "Statements of Accounts");
            KdKeys.ArrowToAndEnter(w, vm, "Outstandings");
            KdKeys.ArrowToAndEnter(w, vm, "Ledger");
            Assert.Equal("Ledger Outstandings", vm.Columns[^1].Title);
            // The list holds the parties only — not the sales, purchase or cash ledgers.
            Assert.DoesNotContain(vm.Menu, m => m.Label == "Sales Kd");
            KdKeys.ArrowToAndEnter(w, vm, "Acme Traders");
            Assert.Equal(ReportKind.LedgerOutstandings, vm.Reports!.Kind);

            // F6 > Ageing by Due Date > criteria: 1-15 / 16-60 / 61-90 / 91+.
            KdKeys.Press(w, PhysicalKey.F6);
            Assert.Equal(Screen.AgeingMethodPicker, vm.CurrentScreen);
            KdKeys.Press(w, PhysicalKey.Enter);
            Assert.Equal(Screen.AgeingCriteria, vm.CurrentScreen);
            KdKeys.Press(w, PhysicalKey.Tab);
            KdKeys.Retype(w, "15");
            KdKeys.Press(w, PhysicalKey.Tab);
            KdKeys.Retype(w, "16");
            KdKeys.Press(w, PhysicalKey.Enter);

            Assert.Equal(Screen.Report, vm.CurrentScreen);
            var r = vm.Reports!;
            Assert.Equal(new[]
                {
                    "Not due=2,500.01|", "1-15 days=999.99|", "16-60 days=1,234.57|", "61-90 days=6,667.04|", "91+ days=0.00|",
                },
                KdKeys.TwoColumnAgeing(r));
            Assert.Contains("1-15 days", Bill(r, "INV-D").Secondary, StringComparison.Ordinal);

            // Ctrl+E > CSV > Ctrl+A: the bytes on disk.
            KdKeys.Press(w, PhysicalKey.E, RawInputModifiers.Control);
            Assert.Equal(Screen.Export, vm.CurrentScreen);
            Directory.CreateDirectory(outDir);
            var panel = vm.ExportPanel!;
            panel.Folder = outDir;
            panel.Format = ExportFormat.Csv;
            panel.AppendTimestamp = false;
            var path = panel.BuildConfig().FullPath;
            KdKeys.Press(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.True(File.Exists(path), "Ctrl+A on the Export panel wrote no file: " + panel.Status);
            var csv = Encoding.UTF8.GetString(File.ReadAllBytes(path));
            Assert.Contains("Total,11290.50,0.00", csv, StringComparison.Ordinal);
            Assert.Contains("On Account  money no open bill carries,,111.11", csv, StringComparison.Ordinal);
            Assert.Contains("Ageing by Due Date  (windows set on F6)", csv, StringComparison.Ordinal);
            Assert.Contains("1-15 days,999.99,", csv, StringComparison.Ordinal);
            Assert.Contains("16-60 days,1234.57,", csv, StringComparison.Ordinal);

            var artefacts = Environment.GetEnvironmentVariable("APEX_KD_ARTEFACT_DIR");
            if (!string.IsNullOrEmpty(artefacts) && Directory.Exists(artefacts))
                File.Copy(path, Path.Combine(artefacts, "kd-ledger-outstandings-acme.csv"), overwrite: true);
        }
        finally { w.Close(); }
    }
}
