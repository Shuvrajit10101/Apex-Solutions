using System;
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
using Apex.Ledger.Services;
using Xunit;
using DomainLedger = Apex.Ledger.Domain.Ledger;

namespace Apex.Desktop.Tests;

/// <summary>
/// Wave 16 lb review — the Memorandum Register's Columnar view (census 4.17, T2-198, IV-471) re-projected by a
/// REBUILD that is not a view switch (Alt+F2 period window). The ledger captions are the view model's own
/// (MemoColumnarHeader5..9); this pins that the captions the operator SEES over the realised grid are the ones the
/// rows were built under, on a book opened through a fresh <see cref="CompanyStorage"/>.
///
/// <para>Book (d = books-begin): <b>M1</b> d+4 Office Rent Dr / Till Cash Cr 1,234.57; <b>M2</b> d+8 Travel Dr
/// 2,499.99 / Petty Cash Cr 2,000.00 / Till Cash Cr 499.99; <b>M3</b> d+39 Courier Dr / Petty Cash Cr 100.01.</para>
/// </summary>
public sealed class MemorandumColumnarRebuildTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ApexLbColRebuild_" + Guid.NewGuid().ToString("N"));
    private readonly string _name = "Lb ColRebuild " + Guid.NewGuid().ToString("N")[..6];
    private readonly DateOnly _d;
    private readonly Guid _m1, _m3;
    private MainWindow? _w;

    public MemorandumColumnarRebuildTests()
    {
        var storage = new CompanyStorage(_dir);
        var vm = new MainWindowViewModel(storage) { NewCompanyName = _name };
        vm.CreateCompany();
        var c = vm.Company!;
        _d = c.BooksBeginFrom;
        DomainLedger L(string name, string group)
        {
            var l = new DomainLedger(Guid.NewGuid(), name, c.FindGroupByName(group)!.Id, Money.Zero, openingIsDebit: true);
            c.AddLedger(l);
            return l;
        }
        var rent = L("Office Rent", "Indirect Expenses");
        var till = L("Till Cash", "Cash-in-Hand");
        var travel = L("Travel", "Indirect Expenses");
        var petty = L("Petty Cash", "Cash-in-Hand");
        var courier = L("Courier", "Indirect Expenses");
        var memoType = c.FindVoucherTypeByName("Memorandum")!.Id;
        var svc = new LedgerService(c);
        EntryLine Dr(DomainLedger l, decimal a) => new(l.Id, Money.FromRupees(a), DrCr.Debit);
        EntryLine Cr(DomainLedger l, decimal a) => new(l.Id, Money.FromRupees(a), DrCr.Credit);
        Guid Memo(int day, params EntryLine[] lines) =>
            svc.Post(new Voucher(Guid.NewGuid(), memoType, _d.AddDays(day), lines.ToList(), narration: "m")).Id;

        _m1 = Memo(4, Dr(rent, 1_234.57m), Cr(till, 1_234.57m));
        Memo(8, Dr(travel, 2_499.99m), Cr(petty, 2_000.00m), Cr(till, 499.99m));
        _m3 = Memo(39, Dr(courier, 100.01m), Cr(petty, 100.01m));

        storage.Save(c);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
    }

    public void Dispose()
    {
        _w?.Close();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static void Pump(Window w) { w.UpdateLayout(); Dispatcher.UIThread.RunJobs(); w.UpdateLayout(); }

    private void Key(PhysicalKey k, RawInputModifiers m = RawInputModifiers.None) { _w!.KeyPressQwerty(k, m); Pump(_w); }

    /// <summary>A fresh shell over a fresh store; Alt+G &gt; "Memorandum Register" &gt; Enter, then F8 (Columnar).</summary>
    private MainWindowViewModel OpenColumnar()
    {
        var vm = new MainWindowViewModel(new CompanyStorage(_dir));
        _w = new MainWindow { DataContext = vm, Width = 1600, Height = 1000 };
        _w.Show();
        vm.ShowCompanySelect();
        Pump(_w);
        vm.Menu.Single(m => m.Label == _name).Activate();
        Pump(_w);
        Key(PhysicalKey.G, RawInputModifiers.Alt);
        foreach (var ch in "Memorandum Register") { _w.KeyTextInput(ch.ToString()); Pump(_w); }
        Key(PhysicalKey.Enter);
        Assert.Equal(ReportKind.MemorandumRegister, vm.Reports!.Kind);

        Key(PhysicalKey.F8);
        Assert.True(vm.Reports!.IsMemorandumColumnar);
        Assert.Equal(new[] { "Date", "Vch No.", "Particulars", "Amount", "Office Rent", "Till Cash", "Travel",
            "Petty Cash", "Courier" }, Captions());
        return vm;
    }

    private string[] Captions() => _w!.GetVisualDescendants().OfType<Grid>().Single(g => g.Name == "MemorandumColumnarGrid")
        .GetVisualDescendants().OfType<TextBlock>()
        .Where(t => t.Classes.Contains("colHdr")).Select(t => t.Text ?? string.Empty).ToArray();

    [AvaloniaFact]
    public void Alt_F2_on_the_columnar_view_re_captions_the_realised_grid_to_the_new_periods_ledgers()
    {
        var vm = OpenColumnar();

        // Alt+F2, a window holding only M3 (Courier Dr / Petty Cash Cr), accept.
        Key(PhysicalKey.F2, RawInputModifiers.Alt);
        var cfg = vm.ReportConfig!;
        Assert.True(cfg.UsePeriod);
        cfg.PeriodFromText = _d.AddDays(30).ToString("dd-MM-yyyy");
        cfg.PeriodToText = _d.AddDays(60).ToString("dd-MM-yyyy");
        cfg.Apply();
        Pump(_w);

        var r = vm.Reports!;
        Assert.True(r.IsMemorandumColumnar);
        var m3 = r.Rows.Single(x => x.DrillVoucherId == _m3);
        Assert.Equal(("100.01 Dr", "100.01 Cr"), (m3.Col5, m3.Col6));
        // What the operator reads over those two cells must be the ledgers they belong to.
        var shown = Captions();
        Assert.Equal("Courier", shown[4]);
        Assert.Equal("Petty Cash", shown[5]);
        Assert.Equal(new[] { "", "", "" }, shown.Skip(6).ToArray());
    }

    /// <summary>The conversion route: Enter on the Columnar row of M1 (Office Rent / Till Cash), F7, Ctrl+A, Y. The
    /// register re-projects through Show(Kind) still in Columnar; M1's ledgers leave or move, so every caption must
    /// follow its figures. The book is read back off a fresh store to prove the conversion really happened.</summary>
    [AvaloniaFact]
    public void Converting_a_memo_from_the_columnar_view_re_captions_the_realised_grid()
    {
        var vm = OpenColumnar();
        var r = vm.Reports!;
        for (var i = 0; i < 6 && r.SelectedRow?.DrillVoucherId != _m1; i++) Key(PhysicalKey.ArrowDown);
        Assert.Equal(_m1, r.SelectedRow!.DrillVoucherId);
        Key(PhysicalKey.Enter);
        Assert.Equal(Screen.VoucherEntry, vm.CurrentScreen);
        Key(PhysicalKey.F7);
        Assert.True(vm.VoucherEntry!.IsConvertingMemorandum);
        Key(PhysicalKey.A, RawInputModifiers.Control);
        Assert.True(vm.IsAcceptPromptOpen, vm.Notice);
        Key(PhysicalKey.Y);

        Assert.Equal(Screen.Report, vm.CurrentScreen);
        r = vm.Reports!;
        Assert.True(r.IsMemorandumColumnar);
        Assert.DoesNotContain(r.Rows, x => x.DrillVoucherId == _m1);
        // M2 Travel Dr / Petty Cash Cr / Till Cash Cr, then M3 Courier Dr / Petty Cash Cr: first appearance order.
        Assert.Equal(new[] { r.MemoColumnarHeader5, r.MemoColumnarHeader6, r.MemoColumnarHeader7,
            r.MemoColumnarHeader8, r.MemoColumnarHeader9 }, new[] { "Travel", "Petty Cash", "Till Cash", "Courier", "" });
        Assert.Equal(new[] { "Travel", "Petty Cash", "Till Cash", "Courier", "" }, Captions().Skip(4).ToArray());

        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var st = new CompanyStorage(_dir);
        var book = st.Load(st.ListCompanies().Single(e => e.Name == _name));
        Assert.Null(book.FindVoucher(_m1));
        Assert.Contains(book.Vouchers, v => book.FindVoucherType(v.TypeId)!.Name == "Journal"
            && v.TotalDebit.Amount == 1_234.57m);
    }

    /// <summary>A crore-sized memo: the emitted PDF states every Columnar ledger figure in full (the Tj operand is
    /// the whole string, not a clipped one).</summary>
    [AvaloniaFact]
    public void A_crore_figure_is_stated_in_full_on_the_printed_columnar_page()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var st = new CompanyStorage(_dir);
        var c = st.Load(st.ListCompanies().Single(e => e.Name == _name));
        var rent = c.Ledgers.Single(l => l.Name == "Office Rent");
        var till = c.Ledgers.Single(l => l.Name == "Till Cash");
        new LedgerService(c).Post(new Voucher(Guid.NewGuid(), c.FindVoucherTypeByName("Memorandum")!.Id, _d.AddDays(50),
            new[]
            {
                new EntryLine(rent.Id, Money.FromRupees(12_34_56_789.01m), DrCr.Debit),
                new EntryLine(till.Id, Money.FromRupees(12_34_56_789.01m), DrCr.Credit),
            }.ToList(), narration: "big"));
        st.Save(c);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

        var vm = OpenColumnar();
        var row = vm.Reports!.Rows.Single(x => x.Col4 == "12,34,56,789.01");
        Assert.Equal(("12,34,56,789.01 Dr", "12,34,56,789.01 Cr"), (row.Col5, row.Col6));
        var page = System.Text.Encoding.Latin1.GetString(
            Apex.Ledger.Io.ReportPdf.Render(ReportPrintProjector.Project(vm.Reports!), new Apex.Ledger.Io.PageConfig()));
        Assert.Contains("(12,34,56,789.01 Dr) Tj", page, StringComparison.Ordinal);
        Assert.Contains("(12,34,56,789.01 Cr) Tj", page, StringComparison.Ordinal);
    }

    /// <summary>Measured Consolas advance of the 11.5pt data cells (the same figure Gstr1HsnColumnLockTests uses).
    /// </summary>
    private const double CellAdvance = 6.3228;

    /// <summary>
    /// Static lock (no rendering: the headless fallback shaper's metrics are inflated, and CI has no Skia), per
    /// track, never a sum. Every ColumnDefinitions inside the Grid named MemorandumColumnarGrid must give each of the
    /// five LEDGER tracks room for "99,99,99,999.99 Dr" (18 characters) after the template's 8px right margin, and
    /// the Amount track room for "99,99,99,999.99". At 110px the ledger tracks held 102px = 16 characters, so every
    /// figure of one crore or more was drawn with an ellipsis (wave 16 lb review R2).
    /// </summary>
    [Fact]
    public void Every_columnar_ledger_track_holds_a_99_crore_figure_with_its_side()
    {
        var path = System.IO.Path.GetFullPath(System.IO.Path.Combine(
            System.IO.Path.GetDirectoryName(ThisFile())!, "..", "..", "src", "Apex.Desktop", "Views", "MainWindow.axaml"));
        var doc = System.Xml.Linq.XDocument.Load(path);
        System.Xml.Linq.XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var root = doc.Descendants().Single(e => (string?)e.Attribute(x + "Name") == "MemorandumColumnarGrid");
        var specs = root.Descendants().Select(e => (string?)e.Attribute("ColumnDefinitions")).OfType<string>().ToList();
        Assert.Equal(2, specs.Count);   // the header row and the data row template
        foreach (var spec in specs)
        {
            var tracks = spec.Split(',').Select(t => t.Trim()).ToArray();
            Assert.Equal(9, tracks.Length);
            var amount = double.Parse(tracks[3], System.Globalization.CultureInfo.InvariantCulture);
            Assert.True(amount - 8 >= "99,99,99,999.99".Length * CellAdvance, $"Amount track {amount}px in '{spec}'");
            for (var i = 4; i < 9; i++)
            {
                var w = double.Parse(tracks[i], System.Globalization.CultureInfo.InvariantCulture);
                Assert.True(w - 8 >= "99,99,99,999.99 Dr".Length * CellAdvance,
                    $"ledger track {i + 1} is {w}px in '{spec}': a figure of one crore or more is clipped");
            }
        }
    }

    private static string ThisFile([System.Runtime.CompilerServices.CallerFilePath] string f = "") => f;
}
