using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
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
using Apex.Ledger.Io;
using Apex.Ledger.Services;
using Xunit;
using DomainLedger = Apex.Ledger.Domain.Ledger;

namespace Apex.Desktop.Tests;

// TEMPORARY REVIEWER PROBE (lb review 2) - deleted before commit.
public sealed class ZzLbRev2Probe : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ZzLbRev2_" + Guid.NewGuid().ToString("N"));
    private readonly string _name = "ZzRev2 " + Guid.NewGuid().ToString("N")[..6];
    private DateOnly _s;
    private MainWindow? _w;

    public void Dispose()
    {
        _w?.Close();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static void Pump(Window w) { w.UpdateLayout(); Dispatcher.UIThread.RunJobs(); w.UpdateLayout(); }
    private void Key(PhysicalKey k, RawInputModifiers m = RawInputModifiers.None) { _w!.KeyPressQwerty(k, m); Pump(_w); }

    private Company Reload()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var st = new CompanyStorage(_dir);
        return st.Load(st.ListCompanies().Single(e => e.Name == _name));
    }

    private static decimal ParseSigned(string cell)
    {
        if (string.IsNullOrEmpty(cell)) return 0m;
        var parts = cell.Split(' ');
        var v = decimal.Parse(parts[0].Replace(",", ""), CultureInfo.InvariantCulture);
        return parts.Length > 1 && parts[1] == "Cr" ? -v : v;
    }

    [AvaloniaFact]
    public void P1_columnar_seven_ledgers_rows_foot_and_totals_add_and_F8_toggles_back()
    {
        var storage = new CompanyStorage(_dir);
        var vm0 = new MainWindowViewModel(storage) { NewCompanyName = _name };
        vm0.CreateCompany();
        var c = vm0.Company!;
        _s = c.BooksBeginFrom;
        var g = c.FindGroupByName("Indirect Expenses")!.Id;
        var ls = Enumerable.Range(1, 7).Select(i => new DomainLedger(Guid.NewGuid(), "ZL" + i, g, Money.Zero, true)).ToList();
        foreach (var l in ls) c.AddLedger(l);
        var memo = c.FindVoucherTypeByName("Memorandum")!.Id;
        var svc = new LedgerService(c);
        EntryLine L(int i, decimal a, DrCr s) => new(ls[i].Id, Money.FromRupees(a), s);
        svc.Post(new Voucher(Guid.NewGuid(), memo, _s.AddDays(2), new[] { L(0, 100.01m, DrCr.Debit), L(0, 50.00m, DrCr.Credit), L(1, 50.01m, DrCr.Credit) }.ToList()));
        svc.Post(new Voucher(Guid.NewGuid(), memo, _s.AddDays(3), new[] { L(2, 333.33m, DrCr.Debit), L(3, 111.11m, DrCr.Credit), L(4, 222.22m, DrCr.Credit) }.ToList()));
        svc.Post(new Voucher(Guid.NewGuid(), memo, _s.AddDays(4), new[] { L(5, 999.99m, DrCr.Debit), L(6, 999.99m, DrCr.Credit) }.ToList()));
        var cx = svc.Post(new Voucher(Guid.NewGuid(), memo, _s.AddDays(5), new[] { L(5, 7.77m, DrCr.Debit), L(6, 7.77m, DrCr.Credit) }.ToList()));
        svc.Cancel(cx.Id);
        storage.Save(c);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

        var vm = new MainWindowViewModel(new CompanyStorage(_dir));
        _w = new MainWindow { DataContext = vm, Width = 1600, Height = 1000 };
        _w.Show();
        vm.ShowCompanySelect(); Pump(_w);
        vm.Menu.Single(m => m.Label == _name).Activate(); Pump(_w);
        Key(PhysicalKey.G, RawInputModifiers.Alt);
        foreach (var ch in "Memorandum Register") { _w.KeyTextInput(ch.ToString()); Pump(_w); }
        Key(PhysicalKey.Enter);
        var r = vm.Reports!;
        Key(PhysicalKey.F8);
        Assert.True(r.IsMemorandumColumnar, "F8 did not open columnar");
        Assert.Equal(new[] { "ZL1", "ZL2", "ZL3", "ZL4", "Other Ledgers" },
            new[] { r.MemoColumnarHeader5, r.MemoColumnarHeader6, r.MemoColumnarHeader7, r.MemoColumnarHeader8, r.MemoColumnarHeader9 });
        var data = r.Rows.Where(x => x.DrillVoucherId != Guid.Empty).ToList();
        Assert.Equal(3, data.Count);   // cancelled memo excluded
        var tot = new decimal[5];
        foreach (var row in data)
        {
            var cells = new[] { row.Col5, row.Col6, row.Col7, row.Col8, row.Col9 }.Select(ParseSigned).ToArray();
            Assert.Equal(0m, cells.Sum());
            for (var i = 0; i < 5; i++) tot[i] += cells[i];
        }
        var t = r.Rows.Single(x => x.IsTotal);
        Assert.Equal(tot, new[] { t.Col5, t.Col6, t.Col7, t.Col8, t.Col9 }.Select(ParseSigned).ToArray());
        Assert.Equal("50.01 Dr", data[0].Col5);   // ZL1 nets 100.01 Dr - 50.00 Cr
        Assert.Equal("1,433.32", t.Col4);
        // Realised header
        var hdr = _w.GetVisualDescendants().OfType<TextBlock>().Where(tb => tb.IsEffectivelyVisible && tb.Text == "Other Ledgers").ToList();
        Assert.NotEmpty(hdr);
        Key(PhysicalKey.F8);
        Assert.False(r.IsMemorandumColumnar);
        Assert.Equal(MemorandumRegisterView.Register, r.MemorandumView);
        // Ctrl+H Extract by keys: Dr total == Cr total == register total.
        Key(PhysicalKey.H, RawInputModifiers.Control);
        var col = vm.Columns[vm.ActiveColumnIndex];
        for (var i = 0; i <= col.Items.Count && col.Selected?.Label != "Extract"; i++) Key(PhysicalKey.ArrowDown);
        Key(PhysicalKey.Enter);
        Assert.Equal(MemorandumRegisterView.Extract, r.MemorandumView);
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "zzlbrev2-extract.txt"),
            string.Join("\n", r.Rows.Select(x => $"{x.Particulars}|{x.Debit}|{x.Credit}|{x.Amount}|{x.IsTotal}")));
    }

    private static readonly Regex Signed = new(@"\(([0-9,]+\.[0-9]{2}) (Dr|Cr)\) Tj", RegexOptions.CultureInvariant);

    [AvaloniaFact]
    public void P2_confirmation_and_reminder_add_up_with_opening_partial_advance_on_account_and_cancelled()
    {
        var storage = new CompanyStorage(_dir);
        var vm0 = new MainWindowViewModel(storage) { NewCompanyName = _name };
        vm0.CreateCompany();
        var c = vm0.Company!;
        _s = c.BooksBeginFrom;
        var svc = new LedgerService(c);
        var j = c.FindVoucherTypeByName("Journal")!.Id;
        var deb = new DomainLedger(Guid.NewGuid(), "Echo Party", c.FindGroupByName("Sundry Debtors")!.Id,
            Money.FromRupees(1_000.01m), true, maintainBillByBill: true);
        var sales = new DomainLedger(Guid.NewGuid(), "ZSales", c.FindGroupByName("Sales Accounts")!.Id, Money.Zero, false);
        var cash = new DomainLedger(Guid.NewGuid(), "ZCash", c.FindGroupByName("Cash-in-Hand")!.Id, Money.Zero, true);
        foreach (var l in new[] { deb, sales, cash }) c.AddLedger(l);
        Voucher P(int d, params EntryLine[] lines) => svc.Post(new Voucher(Guid.NewGuid(), j, _s.AddDays(d), lines.ToList()));
        EntryLine E(DomainLedger l, decimal a, DrCr s, BillAllocation? b = null) => b is null
            ? new EntryLine(l.Id, Money.FromRupees(a), s) : new EntryLine(l.Id, Money.FromRupees(a), s, billAllocations: new[] { b });
        P(5, E(deb, 2_345.67m, DrCr.Debit, new BillAllocation(BillRefType.NewRef, "B-1", Money.FromRupees(2_345.67m), dueDate: _s.AddDays(20))), E(sales, 2_345.67m, DrCr.Credit));
        P(10, E(cash, 345.66m, DrCr.Debit), E(deb, 345.66m, DrCr.Credit, new BillAllocation(BillRefType.AgstRef, "B-1", Money.FromRupees(345.66m))));
        P(12, E(cash, 500.05m, DrCr.Debit), E(deb, 500.05m, DrCr.Credit, new BillAllocation(BillRefType.Advance, "ADV-1", Money.FromRupees(500.05m))));
        P(14, E(cash, 100.10m, DrCr.Debit), E(deb, 100.10m, DrCr.Credit, new BillAllocation(BillRefType.OnAccount, "On Account", Money.FromRupees(100.10m))));
        var cx = P(16, E(deb, 9_999.99m, DrCr.Debit, new BillAllocation(BillRefType.NewRef, "B-9", Money.FromRupees(9_999.99m))), E(sales, 9_999.99m, DrCr.Credit));
        svc.Cancel(cx.Id);
        storage.Save(c);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

        var book = Reload();
        var id = book.Ledgers.Single(l => l.Name == "Echo Party").Id;
        foreach (var kind in new[] { MultiAccountDocumentKind.ConfirmationOfAccounts, MultiAccountDocumentKind.ReminderLetter })
        {
            var doc = Assert.Single(MultiAccountPrintProjector.Project(book, new[] { id }, kind, _s, _s.AddDays(60)));
            var page = Encoding.Latin1.GetString(ReportPdf.Render(doc, new PageConfig()));
            File.WriteAllText(Path.Combine(Path.GetTempPath(), $"zzlbrev2-{kind}.txt"),
                string.Join("\n", Regex.Matches(page, @"\(([^)]*)\) Tj").Select(m => m.Groups[1].Value)));
            Assert.DoesNotContain("(B-9) Tj", page, StringComparison.Ordinal);
            Assert.Contains("(2,000.01 Dr) Tj", page, StringComparison.Ordinal);
            Assert.Contains("(500.05 Cr) Tj", page, StringComparison.Ordinal);
            Assert.Contains("(899.91 Dr) Tj", page, StringComparison.Ordinal);
            Assert.Contains("(2,399.87 Dr) Tj", page, StringComparison.Ordinal);
        }
    }
}
