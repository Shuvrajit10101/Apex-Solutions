using System;
using System.IO;
using System.Linq;
using System.Text;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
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

/// <summary>
/// Census 4.17, wave 17 track md (T2-198) — the options step behind F8 (Columnar) on the Memorandum Register, driven by
/// real keys on a book opened through a FRESH <see cref="CompanyStorage"/>. Vendor, by content 2026-12-20:
/// <c>help.tallysolutions.com/memorandum-voucher/</c> <i>"press F8 (Columnar) and enable the options you want to
/// view"</i>; <c>…/how-to-work-with-sales-register-in-tallyprime/</c> for the Columnar Register Alteration screen and
/// its four Types of Column.
///
/// <para>Book (d = books-begin): <b>M1</b> d+4 Acme Traders (debtor) Dr 1,234.57 / Yard Sales Cr 1,000.07 / Freight
/// Outward Cr 234.50; <b>M2</b> d+8 Travel Dr 2,499.99 / Petty Cash Cr 2,000.00 / Till Cash Cr 499.99; <b>M3</b> d+12
/// Petty Cash Dr / Till Cash Cr 55.55 (both in one group). Total 3,790.11.</para>
/// </summary>
public sealed class MemorandumColumnarOptionsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ApexMdColOpt_" + Guid.NewGuid().ToString("N"));
    private readonly string _name = "Md ColOpt " + Guid.NewGuid().ToString("N")[..6];
    private readonly Guid _m1, _m2, _m3;
    private MainWindow? _w;
    private bool _handled;

    public MemorandumColumnarOptionsTests()
    {
        var storage = new CompanyStorage(_dir);
        var vm = new MainWindowViewModel(storage) { NewCompanyName = _name };
        vm.CreateCompany();
        var c = vm.Company!;
        var d = c.BooksBeginFrom;
        DomainLedger L(string name, string group)
        {
            var l = new DomainLedger(Guid.NewGuid(), name, c.FindGroupByName(group)!.Id, Money.Zero, openingIsDebit: true);
            c.AddLedger(l);
            return l;
        }
        var acme = L("Acme Traders", "Sundry Debtors");
        acme.Mailing = new PartyMailingDetails { Address = "12 Park Street\nKolkata" };
        acme.PartyGst = new PartyGstDetails
            { RegistrationType = GstRegistrationType.Regular, Gstin = "19ABCDE1234F1ZX", StateCode = "19" };
        acme.PartyPan = "ABCDE1234F";
        var sales = L("Yard Sales", "Sales Accounts");
        var freight = L("Freight Outward", "Indirect Incomes");
        var travel = L("Travel", "Indirect Expenses");
        var petty = L("Petty Cash", "Cash-in-Hand");
        var till = L("Till Cash", "Cash-in-Hand");
        var memoType = c.FindVoucherTypeByName("Memorandum")!.Id;
        var svc = new LedgerService(c);
        EntryLine Dr(DomainLedger l, decimal a) => new(l.Id, Money.FromRupees(a), DrCr.Debit);
        EntryLine Cr(DomainLedger l, decimal a) => new(l.Id, Money.FromRupees(a), DrCr.Credit);
        Guid Memo(int day, string narration, params EntryLine[] lines) =>
            svc.Post(new Voucher(Guid.NewGuid(), memoType, d.AddDays(day), lines.ToList(), narration: narration)).Id;

        _m1 = Memo(4, "Quote 7", Dr(acme, 1_234.57m), Cr(sales, 1_000.07m), Cr(freight, 234.50m));
        _m2 = Memo(8, "Trip float", Dr(travel, 2_499.99m), Cr(petty, 2_000.00m), Cr(till, 499.99m));
        _m3 = Memo(12, "Float moved", Dr(petty, 55.55m), Cr(till, 55.55m));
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

    private void Key(PhysicalKey k, RawInputModifiers m = RawInputModifiers.None, int times = 1)
    {
        for (var i = 0; i < times; i++) { _handled = false; _w!.KeyPressQwerty(k, m); Pump(_w); }
    }

    /// <summary>Types as the platform does: the key first, and its character only if nothing handled the key.</summary>
    private void Type(string letters)
    {
        foreach (var ch in letters)
        {
            Key(ch == ' ' ? PhysicalKey.Space : Enum.Parse<PhysicalKey>(char.ToUpperInvariant(ch).ToString()));
            if (!_handled) { _w!.KeyTextInput(ch.ToString()); Pump(_w); }
        }
    }

    private MainWindowViewModel OpenRegister()
    {
        var vm = new MainWindowViewModel(new CompanyStorage(_dir));
        _w = new MainWindow { DataContext = vm, Width = 1600, Height = 1000 };
        _w.AddHandler(InputElement.KeyDownEvent, (_, e) => _handled |= e.Handled, RoutingStrategies.Bubble | RoutingStrategies.Tunnel,
            handledEventsToo: true);
        _w.Show();
        vm.ShowCompanySelect();
        Pump(_w);
        vm.Menu.Single(m => m.Label == _name).Activate();
        Pump(_w);
        Key(PhysicalKey.G, RawInputModifiers.Alt);
        foreach (var ch in "Memorandum Register") { _w.KeyTextInput(ch.ToString()); Pump(_w); }
        Key(PhysicalKey.Enter);
        Assert.Equal(ReportKind.MemorandumRegister, vm.Reports!.Kind);
        return vm;
    }

    private Grid ReportGrid() =>
        _w!.GetVisualDescendants().OfType<Grid>().Single(g => g.Name == "MemorandumColumnarGrid");

    private string[] Captions() => ReportGrid().GetVisualDescendants().OfType<TextBlock>()
        .Where(t => t.Classes.Contains("colHdr")).Select(t => t.Text ?? string.Empty).Skip(4).ToArray();

    private static string[] Cells(ReportsViewModel r, Guid memo) =>
        r.Rows.Single(x => x.DrillVoucherId == memo).MemoCells.Select(c => c.Text).ToArray();

    private static string[] Lines(MainWindowViewModel vm) =>
        vm.ColumnarOptions!.Lines.Select(l => $"{l.Label}: {l.Value}").ToArray();

    private static string[] Csv(ReportsViewModel r) =>
        Encoding.UTF8.GetString(CsvWriter.Write(ReportTabularProjector.Project(r))).TrimStart('\uFEFF')
            .Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToArray();

    private static decimal Signed(string cell) => cell.Length == 0 ? 0m
        : decimal.Parse(cell[..^3].Replace(",", ""), System.Globalization.CultureInfo.InvariantCulture)
          * (cell.EndsWith("Dr", StringComparison.Ordinal) ? 1 : -1);

    private const int Switches = 5;

    [AvaloniaFact]
    public void F8_opens_the_step_over_an_unchanged_register_and_Escape_leaves_it_unchanged()
    {
        var vm = OpenRegister();
        Key(PhysicalKey.F8);

        Assert.True(vm.IsColumnarOptionsOpen);
        Assert.Equal(MemorandumRegisterView.Register, vm.Reports!.MemorandumView);
        var shown = _w!.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();
        Assert.Contains("Columnar Register Alteration", shown);
        Assert.Contains("All items (automatic columns)", shown);
        Assert.Equal(new[] { "Show party name: No", "Show party address: No", "Show GSTIN/UIN: No", "Show PAN: No",
            "Show narration: No", "Type of Column: All items (automatic columns)" }, Lines(vm));

        // Keys that act on the register behind it must not: Alt+X, C, F8, Alt+F2.
        Key(PhysicalKey.X, RawInputModifiers.Alt);
        Key(PhysicalKey.C);
        Key(PhysicalKey.F2, RawInputModifiers.Alt);
        Key(PhysicalKey.F5);
        Assert.True(_handled);
        Key(PhysicalKey.F4, RawInputModifiers.Alt);   // the system's own close chord is left to it
        Assert.False(_handled);
        Assert.True(vm.IsColumnarOptionsOpen);
        Assert.False(vm.IsAcceptPromptOpen);
        Assert.False(vm.IsConvertMemorandumOpen);
        Assert.Equal(Screen.Report, vm.CurrentScreen);

        Key(PhysicalKey.Escape);
        Assert.False(vm.IsColumnarOptionsOpen);
        Assert.Equal(MemorandumRegisterView.Register, vm.Reports!.MemorandumView);
        Assert.Equal(Screen.Report, vm.CurrentScreen);
    }

    [AvaloniaFact]
    public void The_switches_add_the_partys_details_on_screen_in_the_csv_and_on_the_page()
    {
        var vm = OpenRegister();
        Key(PhysicalKey.F8);
        Key(PhysicalKey.Y);                           // Show party name
        Key(PhysicalKey.ArrowDown);
        Key(PhysicalKey.Space);                       // Show party address
        Key(PhysicalKey.Enter);
        Key(PhysicalKey.Y);                           // Show GSTIN/UIN
        Key(PhysicalKey.Tab);
        Key(PhysicalKey.ArrowRight);                  // Show PAN
        Key(PhysicalKey.ArrowDown);
        Key(PhysicalKey.Y);
        Key(PhysicalKey.N);                           // Show narration: on, then off again
        Key(PhysicalKey.Enter);
        Key(PhysicalKey.Enter);                       // the last line: accepts

        Assert.False(vm.IsColumnarOptionsOpen);
        var r = vm.Reports!;
        Assert.True(r.IsMemorandumColumnar);
        Assert.Equal(new[] { "Party Name", "Address", "GSTIN/UIN", "PAN", "Acme Traders", "Yard Sales", "Freight Outward",
            "Travel", "Petty Cash", "Till Cash" }, Captions());
        Assert.Equal(new[] { "Acme Traders", "12 Park Street, Kolkata", "19ABCDE1234F1ZX", "ABCDE1234F", "1,234.57 Dr",
            "1,000.07 Cr", "234.50 Cr", "", "", "" }, Cells(r, _m1));
        Assert.Equal(new[] { "", "", "", "" }, Cells(r, _m2).Take(4));   // no party on the memo: blank, not guessed

        var csv = Csv(r);
        Assert.Contains(csv, l => l.Contains("Party Name,Address,GSTIN/UIN,PAN,Acme Traders", StringComparison.Ordinal));
        Assert.Contains(csv, l => l.Contains("\"12 Park Street, Kolkata\",19ABCDE1234F1ZX,ABCDE1234F", StringComparison.Ordinal));
        var page = Encoding.Latin1.GetString(ReportPdf.Render(ReportPrintProjector.Project(r), new PageConfig()));
        Assert.Contains("(ABCDE1234F) Tj", page, StringComparison.Ordinal);
        Assert.Contains("(1,944.45 Cr) Tj", page, StringComparison.Ordinal);   // Petty Cash, the total row
    }

    [AvaloniaFact]
    public void Group_and_Ledger_columns_chosen_by_typing_foot_through_Other_Ledgers()
    {
        var vm = OpenRegister();
        Key(PhysicalKey.F8);
        Key(PhysicalKey.ArrowDown, times: Switches);
        Key(PhysicalKey.ArrowRight, times: 2);          // automatic -> one column -> Group
        Assert.Equal("Type of Column: Group", Lines(vm)[Switches]);
        Key(PhysicalKey.Enter);
        Type("cash");
        var box = _w!.GetVisualDescendants().OfType<TextBox>().Single(b => b.Name == "ColumnarAccountBox");
        Assert.Equal("cash", box.Text);
        Assert.Equal(new[] { "Cash-in-Hand" }, vm.ColumnarOptions!.Accounts.Select(a => a.Name));
        Key(PhysicalKey.Enter);
        Key(PhysicalKey.ArrowLeft);                     // End of List -> Ledger
        Key(PhysicalKey.Enter);
        Type("yard s");                                 // starts with Y, then holds a space and an s: all must reach the box
        Assert.Equal("yard s", box.Text);
        Key(PhysicalKey.Enter);
        Key(PhysicalKey.Enter);                         // End of List: accepts

        var r = vm.Reports!;
        Assert.Equal(new[] { "Cash-in-Hand", "Yard Sales", "Other Ledgers" }, Captions());
        Assert.Equal(new[] { "", "1,000.07 Cr", "1,000.07 Dr" }, Cells(r, _m1));
        Assert.Equal(new[] { "2,499.99 Cr", "", "2,499.99 Dr" }, Cells(r, _m2));
        Assert.Equal(new[] { "", "", "" }, Cells(r, _m3));   // both its ledgers are in Cash-in-Hand: net nil
        Assert.All(r.Rows, row => Assert.Equal(0m, row.MemoCells.Sum(c => Signed(c.Text))));
        Assert.Equal("3,790.11", r.Rows.Single(x => x.IsTotal).Col4);

        // F8 again proposes the same options; a second column for the same group is refused by name.
        Key(PhysicalKey.F8);
        Assert.Equal(new[] { "Type of Column: Group", "Name of Account: Cash-in-Hand", "Type of Column: Ledger",
            "Name of Account: Yard Sales", "Type of Column: End of List" }, Lines(vm).Skip(Switches));
        Key(PhysicalKey.Tab, times: Switches + 4);
        Key(PhysicalKey.Space);                         // End of List -> Group
        Key(PhysicalKey.Enter);
        Type("cash");
        Key(PhysicalKey.A, RawInputModifiers.Control);
        Assert.True(vm.IsColumnarOptionsOpen);
        Assert.Equal("Cash-in-Hand already has a column.", vm.ColumnarOptions!.Error);
        Key(PhysicalKey.Backspace, times: 4);
        Type("zz");
        Key(PhysicalKey.Enter);
        Assert.Equal("No group name begins with \"zz\".", vm.ColumnarOptions!.Error);
    }

    [AvaloniaFact]
    public void A_ledger_chosen_beside_its_own_group_is_counted_once_and_the_group_says_others()
    {
        var vm = OpenRegister();
        Key(PhysicalKey.F8);
        Key(PhysicalKey.ArrowDown, times: Switches);
        Key(PhysicalKey.ArrowRight, times: 2);
        Key(PhysicalKey.Enter);
        Type("cash");
        Key(PhysicalKey.Enter);
        Key(PhysicalKey.ArrowLeft);
        Key(PhysicalKey.Enter);
        Type("petty");
        Key(PhysicalKey.A, RawInputModifiers.Control);

        var r = vm.Reports!;
        Assert.Equal(new[] { "Cash-in-Hand (others)", "Petty Cash", "Other Ledgers" }, Captions());
        Assert.Equal(new[] { "499.99 Cr", "2,000.00 Cr", "2,499.99 Dr" }, Cells(r, _m2));
        Assert.Equal(new[] { "55.55 Cr", "55.55 Dr", "" }, Cells(r, _m3));
        Assert.All(r.Rows, row => Assert.Equal(0m, row.MemoCells.Sum(c => Signed(c.Text))));
    }

    [AvaloniaFact]
    public void All_items_in_one_column_lists_every_ledger_under_its_memo_and_the_arrows_stop_on_memos_only()
    {
        var vm = OpenRegister();
        Key(PhysicalKey.F8);
        Key(PhysicalKey.ArrowDown, times: Switches);
        Key(PhysicalKey.ArrowRight);
        Key(PhysicalKey.Enter);

        var r = vm.Reports!;
        Assert.Equal(new[] { "Ledger Account", "Ledger Amount" }, Captions());
        Assert.Equal(new[]
        {
            "Acme Traders|1,234.57 Dr", "Yard Sales|1,000.07 Cr", "Freight Outward|234.50 Cr",
            "Travel|2,499.99 Dr", "Petty Cash|2,000.00 Cr", "Till Cash|499.99 Cr",
            "Petty Cash|55.55 Dr", "Till Cash|55.55 Cr",
            "Total Debit|3,790.11 Dr", "Total Credit|3,790.11 Cr",
        }, r.Rows.Select(x => string.Join("|", x.MemoCells.Select(c => c.Text))));
        Assert.Equal("3,790.11", r.Rows.First(x => x.IsTotal).Col4);

        Key(PhysicalKey.ArrowDown, times: 2);
        Assert.Equal(_m2, r.SelectedRow!.DrillVoucherId);
        Key(PhysicalKey.Enter);
        Assert.Equal(_m2, vm.VoucherEntry!.AlteringVoucherId);
    }
}
