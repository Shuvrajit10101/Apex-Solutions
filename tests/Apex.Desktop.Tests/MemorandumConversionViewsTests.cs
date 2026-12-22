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
using Xunit;

namespace Apex.Desktop.Tests;

/// <summary>
/// Wave 19 pc — census 4.17, <c>T2-228</c> and <c>T2-231</c> (3) (IV-598..IV-601). Vendor, opened BY CONTENT 2026-12-22
/// (<c>help.tallysolutions.com/create-memorandum-voucher/</c>, last updated November 23, 2026), under converting a
/// memorandum into a regular voucher: <i>"Select the required voucher type and make the necessary changes."</i> The page
/// names no limit, so the conversion screen takes the item invoice and accounting invoice views (Ctrl+H), Single Entry
/// (Ctrl+H on a cash/bank type) and F3 (Company/Tax Registration) exactly as a fresh entry of the target type does.
///
/// <para>Every test drives the REAL headless <see cref="MainWindow"/> on a book opened through a FRESH
/// <see cref="CompanyStorage"/> (Alt+G > Memorandum Register > the month > the memo), changes the type with its key,
/// and KEYS every field: a picker is focused and its name typed (the app-wide type-to-select search), an amount box is
/// focused and its figure typed. Nothing is set through a bound property. The outcome is read back off ANOTHER fresh
/// store handle — the Day Book, GSTR-1 and the edit log.</para>
/// </summary>
public sealed class MemorandumConversionViewsTests
{
    private const string Maharashtra = "27";
    private const string Gujarat = "24";
    private const string BranchName = "Gujarat Registration";

    private static readonly string HeadGstin = GstinFor(Maharashtra, "AAPFU0939F");
    private static readonly string BranchGstin = GstinFor(Gujarat, "AAPFU0939F");

    private static string GstinFor(string state, string pan)
    {
        var body = state + pan + "1Z";
        return body + Gstin.ComputeCheckDigit(body + "0");
    }

    private static void Pump(Window w) { w.UpdateLayout(); Dispatcher.UIThread.RunJobs(); w.UpdateLayout(); }

    private static void Key(Window w, PhysicalKey k, RawInputModifiers m = RawInputModifiers.None)
    { w.KeyPressQwerty(k, m); Pump(w); }

    private static void TypeText(Window w, string text)
    {
        foreach (var ch in text) { w.KeyTextInput(ch.ToString()); Pump(w); }
    }

    private static string NewDir() => Path.Combine(Path.GetTempPath(), "ApexPcViews_" + Guid.NewGuid().ToString("N"));

    private static Company Reload(string dir, string name)
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var s = new CompanyStorage(dir);
        return s.Load(s.ListCompanies().Single(e => e.Name == name));
    }

    private static void Cleanup(Window? w, string dir)
    {
        w?.Close();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static Apex.Ledger.Domain.Ledger AddLedger(Company c, string name, string group, bool debit = true,
        Action<Apex.Ledger.Domain.Ledger>? tweak = null)
    {
        var l = new Apex.Ledger.Domain.Ledger(Guid.NewGuid(), name, c.FindGroupByName(group)!.Id, Money.Zero, debit);
        tweak?.Invoke(l);
        c.AddLedger(l);
        return l;
    }

    private static PartyGstDetails Registered(string state, string pan) => new()
    {
        RegistrationType = GstRegistrationType.Regular, Gstin = GstinFor(state, pan), StateCode = state,
    };

    /// <summary>
    /// A GST company (Maharashtra 27) with Pump (HSN 841370, 18%, 1,000 in stock), Sales, Purchases, a Consulting
    /// service-income ledger (SAC 998313, 18%), Pune Buyer (27) and Surat Buyer (24), Petty Cash, Travel and Staff
    /// Welfare; with <paramref name="branch"/> a second registration in Gujarat (24), which makes F3 Tax Registration.
    /// <paramref name="memo"/> returns the memorandum's lines; it is posted 35 days into the books. Returns the memo id.
    /// </summary>
    private static Guid Seed(string dir, string name, Func<Company, List<EntryLine>> memo, bool branch = false,
        Action<Company>? tweak = null)
    {
        var storage = new CompanyStorage(dir);
        var vm = new MainWindowViewModel(storage) { NewCompanyName = name };
        vm.CreateCompany();
        var c = vm.Company!;
        new GstService(c).EnableGst(new GstConfig
        {
            HomeStateCode = Maharashtra, Gstin = HeadGstin, RegistrationType = GstRegistrationType.Regular,
            ApplicableFrom = c.FinancialYearStart, Periodicity = GstReturnPeriodicity.Monthly,
        });
        if (branch)
        {
            c.Gst!.AddRegistration(new GstRegistration(
                Guid.NewGuid(), BranchName, Gujarat, BranchGstin, GstRegistrationType.Regular, c.FinancialYearStart));
            c.Gst!.EnsureValid();
        }
        new GstService(c).SeedAdvancedGst();

        var masters = new InventoryService(c);
        var nos = masters.CreateSimpleUnit("Nos", "Numbers");
        var pump = masters.CreateStockItem("Pump", masters.CreateStockGroup("Goods").Id, nos.Id);
        pump.Gst = new StockItemGstDetails { HsnSac = "841370", Taxability = GstTaxability.Taxable, RateBasisPoints = 1800 };
        masters.AddOpeningBalance(pump.Id, c.MainLocation!.Id, 1000m, Money.FromRupees(20m));

        AddLedger(c, "Sales", "Sales Accounts", debit: false);
        AddLedger(c, "Purchases", "Purchase Accounts");
        AddLedger(c, "Consulting", "Sales Accounts", debit: false, l => l.SalesPurchaseGst = new StockItemGstDetails
        { HsnSac = "998313", Taxability = GstTaxability.Taxable, RateBasisPoints = 1800, SupplyType = GstSupplyType.Services });
        AddLedger(c, "Pune Buyer", "Sundry Debtors", tweak: l => l.PartyGst = Registered(Maharashtra, "AAACC1206D"));
        AddLedger(c, "Surat Buyer", "Sundry Debtors", tweak: l => l.PartyGst = Registered(Gujarat, "AAACC1206D"));
        AddLedger(c, "Petty Cash", "Cash-in-Hand");
        AddLedger(c, "Travel Expenses", "Indirect Expenses");
        AddLedger(c, "Staff Welfare", "Indirect Expenses");
        tweak?.Invoke(c);

        var posted = new LedgerService(c).Post(new Voucher(Guid.NewGuid(), c.FindVoucherTypeByName("Memorandum")!.Id,
            c.BooksBeginFrom.AddDays(35), memo(c), narration: "Provisional"));
        storage.Save(c);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        return posted.Id;
    }

    private static Guid Id(Company c, string ledger) => c.FindLedgerByName(ledger)!.Id;

    /// <summary>Dr <paramref name="party"/> 1,180.13 / Cr Sales 1,180.13 — a memorandum of a sale not yet invoiced.</summary>
    private static Func<Company, List<EntryLine>> SaleMemo(string party) => c => new List<EntryLine>
    {
        new(Id(c, party), new Money(1180.13m), DrCr.Debit),
        new(Id(c, "Sales"), new Money(1180.13m), DrCr.Credit),
    };

    /// <summary>Company Select > the book, Alt+G > Memorandum Register > the month > the memo: its alteration screen.</summary>
    private static (MainWindow, MainWindowViewModel) OpenMemoAlteration(string dir, string name, Guid memoId)
    {
        var vm = new MainWindowViewModel(new CompanyStorage(dir));
        var w = new MainWindow { DataContext = vm, Width = 1920, Height = 1080 };
        w.Show();
        vm.ShowCompanySelect();
        Pump(w);
        vm.Menu.Single(m => m.Label == name).Activate();
        Pump(w);

        Key(w, PhysicalKey.G, RawInputModifiers.Alt);
        TypeText(w, "Memorandum Register");
        Key(w, PhysicalKey.Enter);
        Assert.Equal(ReportKind.MemorandumRegister, vm.Reports!.Kind);
        for (var i = 0; i < 20 && vm.Reports!.SelectedRow is not { DrillPeriod: not null, Secondary: "1 memorandum" }; i++)
            Key(w, PhysicalKey.ArrowDown);
        Assert.Equal("1 memorandum", vm.Reports!.SelectedRow!.Secondary);
        Key(w, PhysicalKey.Enter);
        for (var i = 0; i < 5 && vm.Reports!.SelectedRow?.DrillVoucherId != memoId; i++) Key(w, PhysicalKey.ArrowDown);
        Key(w, PhysicalKey.Enter);
        Assert.Equal(Screen.VoucherEntry, vm.CurrentScreen);
        Assert.Equal(memoId, vm.VoucherEntry!.AlteringVoucherId);
        Assert.Equal("Memorandum", vm.VoucherEntry!.Type.Name);
        return (w, vm);
    }

    /// <summary>Focuses the one VISIBLE realised picker <paramref name="match"/> finds and types <paramref name="text"/>
    /// into it — the picker's own type-to-select search does the choosing.</summary>
    private static void Pick(MainWindow w, Func<ComboBox, bool> match, string text)
    {
        var box = w.GetVisualDescendants().OfType<ComboBox>().Single(cb => cb.IsEffectivelyVisible && match(cb));
        box.Focus();
        Pump(w);
        w.KeyTextInput(text);
        Pump(w);
    }

    /// <summary>Focuses the one VISIBLE realised text box <paramref name="match"/> finds, selects what it holds, and
    /// types <paramref name="text"/> over it key by key.</summary>
    private static void Type(MainWindow w, Func<TextBox, bool> match, string text)
    {
        var box = w.GetVisualDescendants().OfType<TextBox>().Single(t => t.IsEffectivelyVisible && match(t));
        box.Focus();
        box.SelectAll();
        Pump(w);
        TypeText(w, text);
    }

    /// <summary>Keys the item invoice's party, value ledger and its first item row (Pump at the main location) by keys.</summary>
    private static void KeyItemInvoice(MainWindow w, VoucherEntryViewModel e, string party, string qty, string rate,
        string value = "Sales")
    {
        Pick(w, cb => ReferenceEquals(cb.ItemsSource, e.Parties), party);
        Assert.Equal(party, e.SelectedParty?.Ledger?.Name);
        Pick(w, cb => ReferenceEquals(cb.ItemsSource, e.StockLedgers), value);
        Assert.Equal(value, e.SelectedStockLedger?.Name);
        var row = e.InventoryLines[0];
        Pick(w, cb => ReferenceEquals(cb.DataContext, row) && cb.PlaceholderText == "Select item…", "Pump");
        Assert.Equal("Pump", row.SelectedItem?.Name);
        Pick(w, cb => ReferenceEquals(cb.DataContext, row) && cb.PlaceholderText == "Godown…", e.Godowns.First().Name);
        Assert.NotNull(row.SelectedGodown);
        Type(w, t => ReferenceEquals(t.DataContext, row) && t.PlaceholderText == "0", qty);
        Type(w, t => ReferenceEquals(t.DataContext, row) && t.PlaceholderText == "0.00", rate);
        Assert.Equal((qty, rate), (row.QuantityText, row.RateText));
    }

    private static Money Head(Voucher v, GstTaxHead head) =>
        new(v.Lines.Where(l => l.Gst?.TaxHead == head).Sum(l => l.Amount.Amount));

    // ======================================================================== (1) the item invoice view — the headline

    /// <summary>
    /// <b>The headline, by real keys.</b> A memorandum Dr Pune Buyer 1,180.13 / Cr Sales 1,180.13. <b>F8</b> makes it a
    /// Sales; <b>Ctrl+H</b> moves the screen to the Item Invoice view, as on a fresh Sales; the party, the value ledger
    /// and one item row (Pump, 3 at 333.37 = 1,000.11) are KEYED. Ctrl+A asks for 1,180.13 (1,000.11 + CGST 90.01 +
    /// SGST 90.01, each 9% of 1,000.11 = 90.0099); Y converts. Read back off a FRESH store: the memo is gone; ONE Sales
    /// item invoice carrying 3 Pump and the intra-State heads; the Day Book lists it at 1,180.13;
    /// GSTR-1 Table 4 (B2B) has Pune Buyer at 1,000.11 / 90.01 / 90.01; the edit log holds exactly ONE line,
    /// ConvertMemorandum against the memo; stock is 997.
    /// <para>Mutations: P1 (re-instate the IV-550 item-invoice refusal in <c>MemorandumConversionRefusal</c>) reddens at
    /// the question; P2 (route every view through <c>PostAndSave</c>) reddens at the inventory lines; P3 (drop
    /// <c>RetireConvertingMemorandum</c> from <c>AcceptItemInvoice</c>) reddens at the memo still on the book.</para>
    /// </summary>
    [AvaloniaFact]
    public void A_memo_keyed_into_a_Sales_item_invoice_posts_that_invoice_once_on_a_reloaded_book()
    {
        const string name = "Pc Item View Co";
        var dir = NewDir();
        MainWindow? w = null;
        try
        {
            var memoId = Seed(dir, name, SaleMemo("Pune Buyer"));
            (w, var vm) = OpenMemoAlteration(dir, name, memoId);
            var e = vm.VoucherEntry!;
            var memoDate = e.Date;

            Key(w, PhysicalKey.F8);
            Assert.Equal("Sales", e.Type.Name);
            Key(w, PhysicalKey.H, RawInputModifiers.Control);
            Assert.True(e.IsItemInvoice);
            KeyItemInvoice(w, e, "Pune Buyer", "3", "333.37");
            Assert.Equal(("90.01", "90.01", "0.00"), (e.GstCgstText, e.GstSgstText, e.GstIgstText));

            Key(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.True(vm.IsAcceptPromptOpen, vm.Notice);                          // P1 reddens here
            Assert.Contains("to Sales for 1,180.13", vm.AcceptPromptText);
            Key(w, PhysicalKey.Y);
            Assert.Contains("converted to Sales", vm.Notice);
            w.Close();
            w = null;

            var book = Reload(dir, name);
            Assert.Null(book.FindVoucher(memoId));                                  // P3 reddens here
            var v = Assert.Single(book.Vouchers);
            Assert.Equal("Sales", book.FindVoucherType(v.TypeId)!.Name);
            Assert.True(v.HasInventoryLines);                                       // P2 reddens here
            var stock = Assert.Single(v.InventoryLines);
            Assert.Equal(3m, stock.Quantity);
            Assert.Equal(memoDate, v.Date);
            Assert.Equal(1180.13m, v.Lines.Single(l => l.LedgerId == Id(book, "Pune Buyer")).Amount.Amount);
            Assert.Equal(1000.11m, v.Lines.Single(l => l.LedgerId == Id(book, "Sales")).Amount.Amount);
            Assert.Equal((90.01m, 90.01m, 0m), (Head(v, GstTaxHead.Central).Amount, Head(v, GstTaxHead.State).Amount,
                Head(v, GstTaxHead.Integrated).Amount));

            var day = Assert.Single(DayBook.Build(book, memoDate, memoDate));
            Assert.Equal(("Sales", 1180.13m, v.Id), (day.VoucherTypeName, day.Amount.Amount, day.VoucherId));

            var g1 = Gstr1.Build(book, book.FinancialYearStart, book.FinancialYearStart.AddYears(1).AddDays(-1));
            var b2b = Assert.Single(g1.B2B);
            Assert.Equal(("Pune Buyer", 1000.11m, 90.01m, 90.01m, 0m),
                (b2b.PartyName, b2b.TaxableValue.Amount, b2b.Cgst.Amount, b2b.Sgst.Amount, b2b.Igst.Amount));

            var log = Assert.Single(book.VoucherEditLog);
            Assert.Equal((VoucherEditVerb.ConvertMemorandum, memoId), (log.Verb, log.VoucherId));

            var pump = book.StockItems.Single(i => i.Name == "Pump");
            Assert.Equal(997m, StockSummary.Build(book, memoDate).Rows.Single(r => r.StockItemId == pump.Id).ClosingQuantity);
        }
        finally { Cleanup(w, dir); }
    }

    // ======================================================================== (2) the accounting invoice view

    /// <summary>
    /// F8 then Ctrl+H twice: the Accounting Invoice view of a fresh Sales. The party (Surat Buyer, Gujarat — inter-State
    /// from Maharashtra) and one Particulars line (Consulting, 5,000.07) are keyed; IGST 18% = 900.0126 → 900.01, so
    /// Ctrl+A asks for 5,900.08. Read back off a fresh store: ONE Sales flagged as an accounting invoice, IGST 900.01,
    /// GSTR-1 B2B Surat Buyer at 5,000.07 / IGST 900.01, one ConvertMemorandum line, the memo gone.
    /// <para>Mutations: P4 (re-instate the IV-550 accounting-invoice refusal) reddens at the question; P5 (drop
    /// <c>RetireConvertingMemorandum</c> from <c>AcceptAccountingInvoice</c>) at the memo still on the book.</para>
    /// </summary>
    [AvaloniaFact]
    public void A_memo_keyed_into_a_Sales_accounting_invoice_posts_its_service_GST_once()
    {
        const string name = "Pc Service View Co";
        var dir = NewDir();
        MainWindow? w = null;
        try
        {
            var memoId = Seed(dir, name, SaleMemo("Surat Buyer"));
            (w, var vm) = OpenMemoAlteration(dir, name, memoId);
            var e = vm.VoucherEntry!;
            Key(w, PhysicalKey.F8);
            for (var i = 0; i < 3 && !e.IsAccountingInvoice; i++) Key(w, PhysicalKey.H, RawInputModifiers.Control);
            Assert.True(e.IsAccountingInvoice);

            Pick(w, cb => ReferenceEquals(cb.ItemsSource, e.Parties), "Surat Buyer");
            Assert.Equal("Surat Buyer", e.SelectedParty?.Ledger?.Name);
            var line = e.AccountingInvoiceLines[0];
            Pick(w, cb => ReferenceEquals(cb.DataContext, line) && cb.PlaceholderText == "Select income ledger…", "Consulting");
            Assert.Equal("Consulting", line.SelectedLedger?.Name);
            Type(w, t => ReferenceEquals(t.DataContext, line) && t.PlaceholderText == "0.00", "5000.07");
            Assert.Equal("900.01", e.GstIgstText);

            Key(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.True(vm.IsAcceptPromptOpen, vm.Notice);                          // P4 reddens here
            Assert.Contains("to Sales for 5,900.08", vm.AcceptPromptText);
            Key(w, PhysicalKey.Y);
            Assert.Contains("converted to Sales", vm.Notice);
            w.Close();
            w = null;

            var book = Reload(dir, name);
            Assert.Null(book.FindVoucher(memoId));                                  // P5 reddens here
            var v = Assert.Single(book.Vouchers);
            Assert.Equal("Sales", book.FindVoucherType(v.TypeId)!.Name);
            Assert.True(v.IsAccountingInvoice);
            Assert.False(v.HasInventoryLines);
            Assert.Equal(900.01m, Head(v, GstTaxHead.Integrated).Amount);
            Assert.Equal(5900.08m, v.Lines.Single(l => l.LedgerId == Id(book, "Surat Buyer")).Amount.Amount);

            var g1 = Gstr1.Build(book, book.FinancialYearStart, book.FinancialYearStart.AddYears(1).AddDays(-1));
            var b2b = Assert.Single(g1.B2B);
            Assert.Equal(("Surat Buyer", 5000.07m, 900.01m), (b2b.PartyName, b2b.TaxableValue.Amount, b2b.Igst.Amount));
            Assert.Single(book.VoucherEditLog, x => x.Verb == VoucherEditVerb.ConvertMemorandum && x.VoucherId == memoId);
            Assert.Single(book.VoucherEditLog);
        }
        finally { Cleanup(w, dir); }
    }

    // ======================================================================== (3) Single Entry

    /// <summary>
    /// A memorandum Cr Petty Cash 2,500.01 / Dr Travel 2,000.01 / Dr Staff Welfare 500.00. F5 makes it a Payment;
    /// <b>Ctrl+H</b> moves the screen to Single Entry, as on a fresh Payment: Petty Cash is the Account and its amount is
    /// the sum of the particulars. Travel is re-keyed to 2,100.01 in its realised box, and the Account follows to
    /// 2,600.01 — the Single Entry stamp, live on this screen. Ctrl+A asks for 2,600.01; Y converts. Read back: ONE Payment,
    /// Petty Cash Cr 2,600.01, Travel Dr 2,100.01, Staff Welfare Dr 500.00; the Day Book at 2,600.01; one log line.
    /// <para>Mutations: P6 (put back <c>IsAltering</c> on the Single Entry stamp in <c>SyncSingleEntrySides</c>) reddens
    /// at the account amount (the Account stays 2,500.01 and the screen is out of balance); P7 (re-instate the Single
    /// Entry refusal) reddens at the question.</para>
    /// </summary>
    [AvaloniaFact]
    public void A_memo_converted_from_Single_Entry_posts_the_Payment_the_Account_field_derived()
    {
        const string name = "Pc Single Entry Co";
        var dir = NewDir();
        MainWindow? w = null;
        try
        {
            var memoId = Seed(dir, name, c => new List<EntryLine>
            {
                new(Id(c, "Petty Cash"), new Money(2500.01m), DrCr.Credit),
                new(Id(c, "Travel Expenses"), new Money(2000.01m), DrCr.Debit),
                new(Id(c, "Staff Welfare"), new Money(500.00m), DrCr.Debit),
            });
            (w, var vm) = OpenMemoAlteration(dir, name, memoId);
            var e = vm.VoucherEntry!;
            var memoDate = e.Date;
            Key(w, PhysicalKey.F5);
            Assert.Equal("Payment", e.Type.Name);
            Key(w, PhysicalKey.H, RawInputModifiers.Control);
            Assert.True(e.IsSingleEntry);
            Assert.Equal("Petty Cash", e.SingleEntryAccountLine!.SelectedLedger!.Name);

            var travel = e.Lines.Single(l => l.SelectedLedger?.Name == "Travel Expenses");
            Type(w, t => ReferenceEquals(t.DataContext, travel) && t.Text == travel.AmountText, "2100.01");
            Assert.Equal(2100.01m, travel.ParsedAmount);
            Assert.Equal(2600.01m, e.SingleEntryAccountLine!.ParsedAmount);         // P6 reddens here

            Key(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.True(vm.IsAcceptPromptOpen, vm.Notice);                          // P7 reddens here
            Assert.Contains("to Payment for 2,600.01", vm.AcceptPromptText);
            Key(w, PhysicalKey.Y);
            Assert.Contains("converted to Payment", vm.Notice);
            w.Close();
            w = null;

            var book = Reload(dir, name);
            Assert.Null(book.FindVoucher(memoId));
            var v = Assert.Single(book.Vouchers);
            Assert.Equal("Payment", book.FindVoucherType(v.TypeId)!.Name);
            EntryLine L(string ledger) => v.Lines.Single(l => l.LedgerId == Id(book, ledger));
            Assert.Equal((DrCr.Credit, 2600.01m), (L("Petty Cash").Side, L("Petty Cash").Amount.Amount));
            Assert.Equal((DrCr.Debit, 2100.01m), (L("Travel Expenses").Side, L("Travel Expenses").Amount.Amount));
            Assert.Equal((DrCr.Debit, 500.00m), (L("Staff Welfare").Side, L("Staff Welfare").Amount.Amount));
            Assert.Equal(2600.01m, Assert.Single(DayBook.Build(book, memoDate, memoDate)).Amount.Amount);
            var log = Assert.Single(book.VoucherEditLog);
            Assert.Equal((VoucherEditVerb.ConvertMemorandum, memoId), (log.Verb, log.VoucherId));
        }
        finally { Cleanup(w, dir); }
    }

    // ======================================================================== (4) F3 Company / Tax Registration

    /// <summary>
    /// A two-registration book (head office Maharashtra, branch Gujarat). A memorandum Dr Surat Buyer (Gujarat) / Cr Sales;
    /// F8, Ctrl+H to the item invoice, then <b>F3</b>: the Company/Tax Registration picker OPENS (an in-place alteration
    /// refuses it) and the Gujarat registration is chosen by arrows and Enter. The invoice is keyed (Pump 3 at 333.37):
    /// under the Gujarat registration a Gujarat buyer is intra-State, so CGST 90.01 + SGST 90.01, where the head office
    /// would charge IGST 180.02. Read back: the Sales is recorded under the branch, the branch's GSTR-1 carries its B2B row
    /// and the head office's carries none; one log line.
    /// <para>Mutations: P8 (<c>IsGstRegistrationLocked</c> back to <c>IsAltering</c>) reddens at the picker; P9 (the shell's
    /// F3 gate back to <c>entry.IsAltering</c>) reddens at the picker; P10 (<c>SelectGstRegistration</c> refusing on
    /// <c>IsAltering</c>) reddens at the heads.</para>
    /// </summary>
    [AvaloniaFact]
    public void F3_on_the_conversion_screen_records_the_converted_invoice_under_the_chosen_registration()
    {
        const string name = "Pc F3 Co";
        var dir = NewDir();
        MainWindow? w = null;
        try
        {
            var memoId = Seed(dir, name, SaleMemo("Surat Buyer"), branch: true);
            (w, var vm) = OpenMemoAlteration(dir, name, memoId);
            var e = vm.VoucherEntry!;
            var branchId = vm.Company!.Gst!.AllRegistrations.Single(r => r.Name == BranchName).Id;
            Key(w, PhysicalKey.F8);
            Key(w, PhysicalKey.H, RawInputModifiers.Control);
            Assert.True(e.IsItemInvoice);

            Key(w, PhysicalKey.F3);
            Assert.Equal(Screen.GstRegistrationPicker, vm.CurrentScreen);           // P8, P9 redden here
            var column = vm.Columns[vm.ActiveColumnIndex];
            for (var i = 0; i < column.Items.Count + 1 && column.Selected?.Label.Contains(BranchName, StringComparison.Ordinal) != true; i++)
                Key(w, PhysicalKey.ArrowDown);
            Key(w, PhysicalKey.Enter);
            Assert.Equal(Screen.VoucherEntry, vm.CurrentScreen);
            Assert.Same(e, vm.VoucherEntry);
            Assert.True(e.IsConvertingMemorandum);

            KeyItemInvoice(w, e, "Surat Buyer", "3", "333.37");
            Assert.Equal(("90.01", "90.01", "0.00"), (e.GstCgstText, e.GstSgstText, e.GstIgstText));   // P10 reddens here

            Key(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.True(vm.IsAcceptPromptOpen, vm.Notice);
            Key(w, PhysicalKey.Y);
            Assert.Contains("converted to Sales", vm.Notice);
            w.Close();
            w = null;

            var book = Reload(dir, name);
            Assert.Null(book.FindVoucher(memoId));
            var v = Assert.Single(book.Vouchers);
            Assert.Equal(branchId, v.GstRegistrationId);
            var to = book.FinancialYearStart.AddYears(1).AddDays(-1);
            var branchReturn = Gstr1.Build(book, book.FinancialYearStart, to, branchId);
            var row = Assert.Single(branchReturn.B2B);
            Assert.Equal(("Surat Buyer", 1000.11m, 90.01m, 90.01m), (row.PartyName, row.TaxableValue.Amount, row.Cgst.Amount, row.Sgst.Amount));
            Assert.Empty(Gstr1.Build(book, book.FinancialYearStart, to, GstRegistration.PrimaryId).B2B);
            Assert.Single(book.VoucherEditLog);
        }
        finally { Cleanup(w, dir); }
    }

    // ======================================================================== (5) a failure leaves the book unchanged

    /// <summary>
    /// The item invoice of (1) keyed on the conversion screen, then Ctrl+A > Y with a save that throws (a bad PIN). The
    /// conversion is refused by name and the LIVE book is as it was: the memorandum on it, no Sales, no edit-log line, the
    /// Pump stock untouched. The PIN put right, Ctrl+A > Y converts with ONE log line on a fresh store.
    /// <para>Mutation P11 (drop <c>RestoreRetiredMemorandum</c> from <c>AcceptMemorandumConversion</c>'s backstop — the
    /// one restore for every view) reddens it at the live memo.</para>
    /// </summary>
    [AvaloniaFact]
    public void A_failed_save_from_the_item_invoice_view_leaves_the_memo_and_the_stock_as_they_were()
    {
        const string name = "Pc Save Fail Co";
        var dir = NewDir();
        MainWindow? w = null;
        try
        {
            var memoId = Seed(dir, name, SaleMemo("Pune Buyer"));
            (w, var vm) = OpenMemoAlteration(dir, name, memoId);
            var c = vm.Company!;
            var e = vm.VoucherEntry!;
            var ledgers = c.Ledgers.Count;
            Key(w, PhysicalKey.F8);
            Key(w, PhysicalKey.H, RawInputModifiers.Control);
            KeyItemInvoice(w, e, "Pune Buyer", "3", "333.37");

            c.Pin = "NOT-A-PIN";
            Key(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.True(vm.IsAcceptPromptOpen, vm.Notice);
            Key(w, PhysicalKey.Y);
            Assert.Contains("Could not save the company", vm.Notice);
            Assert.Same(e, vm.VoucherEntry);

            var live = Assert.Single(c.Vouchers);                                   // P11 reddens here
            Assert.Equal(memoId, live.Id);
            Assert.Equal("Memorandum", c.FindVoucherType(live.TypeId)!.Name);
            Assert.Empty(c.VoucherEditLog);
            Assert.Equal(ledgers, c.Ledgers.Count);
            var pump = c.StockItems.Single(i => i.Name == "Pump");
            Assert.Equal(1000m, StockSummary.Build(c, e.Date).Rows.Single(r => r.StockItemId == pump.Id).ClosingQuantity);

            c.Pin = null;
            Key(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.True(vm.IsAcceptPromptOpen, vm.Notice);
            Key(w, PhysicalKey.Y);
            Assert.Contains("converted to Sales", vm.Notice);
            w.Close();
            w = null;

            var book = Reload(dir, name);
            Assert.Null(book.FindVoucher(memoId));
            Assert.True(Assert.Single(book.Vouchers).HasInventoryLines);
            Assert.Single(book.VoucherEditLog);
        }
        finally { Cleanup(w, dir); }
    }

    /// <summary>
    /// A memorandum Dr Legal Fees 10,000.01 (reverse charge, 18%) / Cr Advocate (Gujarat). F9 makes it a Purchase; Ctrl+A
    /// > Y with a save that throws. The Purchase's build created the reverse-charge ledgers on the way (RCM Output IGST),
    /// and the conversion's window removes them again: the live book holds exactly the ledgers it held before, and the
    /// memo. Then the PIN put right, the conversion succeeds and the ledgers are created for real.
    /// <para>Mutation P12 (drop <c>UnwindLedgersCreatedSince</c> from the conversion's backstop) reddens it at the ledger
    /// count.</para>
    /// </summary>
    [AvaloniaFact]
    public void A_failed_conversion_removes_the_tax_ledgers_its_build_created()
    {
        const string name = "Pc Ledger Unwind Co";
        var dir = NewDir();
        MainWindow? w = null;
        try
        {
            var memoId = Seed(dir, name, c =>
            {
                var fees = AddLedger(c, "Legal Fees", "Indirect Expenses", tweak: l => l.SalesPurchaseGst = new StockItemGstDetails
                {
                    Taxability = GstTaxability.Taxable, RateBasisPoints = 1800, SupplyType = GstSupplyType.Services,
                    ReverseChargeApplicable = true,
                    RcmCategoryId = c.Gst!.RcmCategories.First(x => x.SupplyNature == "Legal").Id,
                });
                var advocate = AddLedger(c, "Advocate (Gujarat)", "Sundry Creditors", debit: false,
                    l => l.PartyGst = Registered(Gujarat, "AAACT1206D"));
                return new List<EntryLine>
                {
                    new(fees.Id, new Money(10000.01m), DrCr.Debit),
                    new(advocate.Id, new Money(10000.01m), DrCr.Credit),
                };
            });
            (w, var vm) = OpenMemoAlteration(dir, name, memoId);
            var c = vm.Company!;
            var before = c.Ledgers.Select(l => l.Name).OrderBy(n => n, StringComparer.Ordinal).ToList();
            Assert.Null(new GstService(c).FindRcmOutputLedger(GstTaxHead.Integrated));   // the precondition
            Key(w, PhysicalKey.F9);
            Assert.Equal("Purchase", vm.VoucherEntry!.Type.Name);

            c.Pin = "NOT-A-PIN";
            Key(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.True(vm.IsAcceptPromptOpen, vm.Notice);
            Key(w, PhysicalKey.Y);
            Assert.Contains("Could not save the company", vm.Notice);
            Assert.Equal(before, c.Ledgers.Select(l => l.Name).OrderBy(n => n, StringComparer.Ordinal).ToList());   // P12
            Assert.Equal(memoId, Assert.Single(c.Vouchers).Id);

            c.Pin = null;
            Key(w, PhysicalKey.A, RawInputModifiers.Control);
            Key(w, PhysicalKey.Y);
            Assert.Contains("converted to Purchase", vm.Notice);
            w.Close();
            w = null;

            var book = Reload(dir, name);
            Assert.NotNull(new GstService(book).FindRcmOutputLedger(GstTaxHead.Integrated));
            Assert.Equal(4, Assert.Single(book.Vouchers).Lines.Count);
        }
        finally { Cleanup(w, dir); }
    }

    // ======================================================================== (6) a not-ready invoice is refused first

    /// <summary>
    /// F8, Ctrl+H to the item invoice, and Ctrl+A at once (no party, no item): refused BY NAME before the question, the
    /// memo untouched on a fresh store. Then Ctrl+H on to the Accounting Invoice view and Ctrl+A again: refused the same
    /// way. "Y" is never asked about an invoice that cannot post.
    /// <para>Mutation P13 (drop the <c>CanAccept</c> gate for the invoice views in <c>MemorandumConversionRefusal</c>)
    /// reddens it at the question.</para>
    /// </summary>
    [AvaloniaFact]
    public void An_incomplete_invoice_view_is_refused_before_the_question()
    {
        const string name = "Pc Not Ready Co";
        var dir = NewDir();
        MainWindow? w = null;
        try
        {
            var memoId = Seed(dir, name, SaleMemo("Pune Buyer"));
            (w, var vm) = OpenMemoAlteration(dir, name, memoId);
            var e = vm.VoucherEntry!;
            Key(w, PhysicalKey.F8);
            Key(w, PhysicalKey.H, RawInputModifiers.Control);
            Assert.True(e.IsItemInvoice);
            Key(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.False(vm.IsAcceptPromptOpen);                                    // P13 reddens here
            Assert.Contains("Sales item invoice on this screen is not complete", vm.Notice);

            for (var i = 0; i < 3 && !e.IsAccountingInvoice; i++) Key(w, PhysicalKey.H, RawInputModifiers.Control);
            Assert.True(e.IsAccountingInvoice);
            Key(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.False(vm.IsAcceptPromptOpen);
            Assert.Contains("Sales accounting invoice on this screen is not complete", vm.Notice);
            w.Close();
            w = null;

            var book = Reload(dir, name);
            Assert.Equal(memoId, Assert.Single(book.Vouchers).Id);
            Assert.Empty(book.VoucherEditLog);
        }
        finally { Cleanup(w, dir); }
    }

    // ======================================================================== (3b) the Dr/Cr grid, every change keyed

    /// <summary>
    /// <b><c>T2-231</c> (3) — the grid headline, by keys.</b> A memorandum Dr Travel 2,000.01 / Dr Staff Welfare 500.00 /
    /// Cr Petty Cash 2,500.01, narration "Provisional". F7 makes it a Journal; then, each on its realised control and each
    /// by typing: the header narration is typed over, the Travel line's LEDGER is re-picked as Office Rent and its amount
    /// re-keyed 2,600.01, the Staff Welfare line's SIDE is flipped to Credit and its amount re-keyed 100.00, and Ctrl+T
    /// marks it post-dated. Ctrl+A asks for 2,600.01; Y converts. Read back off a fresh store: ONE Journal carrying every
    /// keyed value, the Day Book at 2,600.01, one <c>ConvertMemorandum</c> line whose before-snapshot is the memo.
    /// <para>(The date, bill, cost-centre and bank sub-screens of the wave-18 headline remain set through bound
    /// properties there; see the track report.) Mutation P18 (the type key leaves the screen's type alone) reddens it at
    /// the question.</para>
    /// </summary>
    [AvaloniaFact]
    public void A_memo_re_keyed_on_the_grid_converts_into_that_Journal_with_every_keyed_change()
    {
        const string name = "Pc Keyed Grid Co";
        var dir = NewDir();
        MainWindow? w = null;
        try
        {
            var memoId = Seed(dir, name, c => new List<EntryLine>
            {
                new(Id(c, "Travel Expenses"), new Money(2000.01m), DrCr.Debit),
                new(Id(c, "Staff Welfare"), new Money(500.00m), DrCr.Debit),
                new(Id(c, "Petty Cash"), new Money(2500.01m), DrCr.Credit),
            }, tweak: c => AddLedger(c, "Office Rent", "Indirect Expenses"));
            (w, var vm) = OpenMemoAlteration(dir, name, memoId);
            var e = vm.VoucherEntry!;
            var memoDate = e.Date;
            Key(w, PhysicalKey.F7);
            Assert.Equal("Journal", e.Type.Name);                                   // P18 reddens here

            Type(w, t => ReferenceEquals(t.DataContext, e) && t.PlaceholderText == "Narration…", "Settled by journal");
            Assert.Equal("Settled by journal", e.Narration);

            var travel = e.Lines.Single(l => l.SelectedLedger?.Name == "Travel Expenses");
            Pick(w, cb => ReferenceEquals(cb.DataContext, travel) && cb.PlaceholderText == "Select ledger…", "Office Rent");
            Assert.Equal("Office Rent", travel.SelectedLedger?.Name);
            Type(w, t => ReferenceEquals(t.DataContext, travel) && t.PlaceholderText == "0.00", "2600.01");

            var staff = e.Lines.Single(l => l.SelectedLedger?.Name == "Staff Welfare");
            Pick(w, cb => ReferenceEquals(cb.DataContext, staff) && ReferenceEquals(cb.ItemsSource, staff.Sides), "C");
            Assert.Equal(DrCr.Credit, staff.Side);
            Type(w, t => ReferenceEquals(t.DataContext, staff) && t.PlaceholderText == "0.00", "100.00");

            Key(w, PhysicalKey.T, RawInputModifiers.Control);
            Assert.True(e.IsPostDated);
            Assert.True(e.IsBalanced, e.DifferenceText);

            Key(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.True(vm.IsAcceptPromptOpen, vm.Notice);
            Assert.Contains("to Journal for 2,600.01", vm.AcceptPromptText);
            Key(w, PhysicalKey.Y);
            Assert.Contains("converted to Journal", vm.Notice);
            w.Close();
            w = null;

            var book = Reload(dir, name);
            Assert.Null(book.FindVoucher(memoId));
            var v = Assert.Single(book.Vouchers);
            Assert.Equal("Journal", book.FindVoucherType(v.TypeId)!.Name);
            Assert.Equal("Settled by journal", v.Narration);
            Assert.True(v.PostDated);
            EntryLine L(string ledger) => v.Lines.Single(l => l.LedgerId == Id(book, ledger));
            Assert.Equal((DrCr.Debit, 2600.01m), (L("Office Rent").Side, L("Office Rent").Amount.Amount));
            Assert.Equal((DrCr.Credit, 100.00m), (L("Staff Welfare").Side, L("Staff Welfare").Amount.Amount));
            Assert.Equal((DrCr.Credit, 2500.01m), (L("Petty Cash").Side, L("Petty Cash").Amount.Amount));
            Assert.DoesNotContain(v.Lines, l => l.LedgerId == Id(book, "Travel Expenses"));
            Assert.Equal(2600.01m, Assert.Single(DayBook.Build(book, memoDate, memoDate)).Amount.Amount);
            var log = Assert.Single(book.VoucherEditLog);
            Assert.Equal((VoucherEditVerb.ConvertMemorandum, memoId), (log.Verb, log.VoucherId));
            Assert.Contains("Provisional", log.BeforeSnapshot);
        }
        finally { Cleanup(w, dir); }
    }

    // ======================================================================== (6b) the market-valuation auto-fill

    /// <summary>
    /// Pump's Market Valuation Method is Standard Price at 333.37. On a FRESH Sales item invoice picking Pump fills the
    /// rate; an in-place alteration never does (<c>AllowsMarketValuationAutoFill</c>). A conversion is a fresh Sales, so
    /// picking Pump on the conversion screen's item invoice fills 333.37 and only the quantity is keyed; Y posts 3 at
    /// 333.37 = 1,000.11, read back off a fresh store.
    /// <para>Mutation P17 (the gate back on <c>IsAltering</c>) reddens it at the rate.</para>
    /// </summary>
    [AvaloniaFact]
    public void The_market_valuation_rate_fills_on_the_conversion_screen_as_on_a_fresh_sale()
    {
        const string name = "Pc Market Rate Co";
        var dir = NewDir();
        MainWindow? w = null;
        try
        {
            var memoId = Seed(dir, name, SaleMemo("Pune Buyer"), tweak: c =>
            {
                var pump = c.StockItems.Single(i => i.Name == "Pump");
                pump.MarketValuationMethod = MarketValuationMethod.StandardPrice;
                pump.StandardPrice = Money.FromRupees(333.37m);
            });
            (w, var vm) = OpenMemoAlteration(dir, name, memoId);
            var e = vm.VoucherEntry!;
            Key(w, PhysicalKey.F8);
            Key(w, PhysicalKey.H, RawInputModifiers.Control);
            Assert.True(e.IsItemInvoice);
            Pick(w, cb => ReferenceEquals(cb.ItemsSource, e.Parties), "Pune Buyer");
            Pick(w, cb => ReferenceEquals(cb.ItemsSource, e.StockLedgers), "Sales");
            var row = e.InventoryLines[0];
            Pick(w, cb => ReferenceEquals(cb.DataContext, row) && cb.PlaceholderText == "Select item…", "Pump");
            Pick(w, cb => ReferenceEquals(cb.DataContext, row) && cb.PlaceholderText == "Godown…", e.Godowns.First().Name);
            Type(w, t => ReferenceEquals(t.DataContext, row) && t.PlaceholderText == "0", "3");
            Assert.Equal("333.37", row.RateText);                                   // P17 reddens here
            Assert.False(row.IsRateUserDirty);

            Key(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.True(vm.IsAcceptPromptOpen, vm.Notice);
            Key(w, PhysicalKey.Y);
            w.Close();
            w = null;

            var book = Reload(dir, name);
            var line = Assert.Single(Assert.Single(book.Vouchers).InventoryLines);
            Assert.Equal((3m, 333.37m, 1000.11m), (line.Quantity, line.Rate.Amount, line.Value.Amount));
        }
        finally { Cleanup(w, dir); }
    }

    // ======================================================================== (7) a Purchase item invoice

    /// <summary>
    /// A memorandum Dr Purchases 1,180.12 / Cr Pune Supplier. <b>F9</b> makes it a Purchase and <b>Ctrl+H</b> the Item
    /// Invoice view; the value-ledger picker now offers the PURCHASES family (it was built for the memorandum's), so
    /// "Purchases" is keyed into it, with the supplier, the Supplier Invoice No. (a Purchase-only field) and Pump 2 at
    /// 500.05 = 1,000.10 (CGST 90.01 + SGST 90.01, each 9% of 1,000.10 = 90.009). Read back: ONE Purchase item invoice,
    /// input tax on the Dr side, the supplier credited 1,180.12, the reference stored, stock 1,002, one log line.
    /// <para>Mutation P15 (drop <c>RefreshValueLedgerFamily</c> from <c>SetMemorandumConvertTarget</c>) reddens it at the
    /// value-ledger pick.</para>
    /// </summary>
    [AvaloniaFact]
    public void A_memo_keyed_into_a_Purchase_item_invoice_offers_the_purchase_ledgers_and_posts_the_input_tax()
    {
        const string name = "Pc Purchase View Co";
        var dir = NewDir();
        MainWindow? w = null;
        try
        {
            var memoId = Seed(dir, name, c => new List<EntryLine>
            {
                new(Id(c, "Purchases"), new Money(1180.12m), DrCr.Debit),
                new(Id(c, "Pune Supplier"), new Money(1180.12m), DrCr.Credit),
            }, tweak: c => AddLedger(c, "Pune Supplier", "Sundry Creditors", debit: false,
                l => l.PartyGst = Registered(Maharashtra, "AAACT1206D")));
            (w, var vm) = OpenMemoAlteration(dir, name, memoId);
            var e = vm.VoucherEntry!;
            var memoDate = e.Date;
            Key(w, PhysicalKey.F9);
            Assert.Equal("Purchase", e.Type.Name);
            Key(w, PhysicalKey.H, RawInputModifiers.Control);
            Assert.True(e.IsItemInvoice);
            KeyItemInvoice(w, e, "Pune Supplier", "2", "500.05", value: "Purchases");   // P15 reddens here
            Type(w, t => ReferenceEquals(t.DataContext, e) && t.PlaceholderText == "Party's no.", "PS-0077");
            Assert.Equal("PS-0077", e.ReferenceNo);

            Key(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.True(vm.IsAcceptPromptOpen, vm.Notice);
            Assert.Contains("to Purchase for 1,180.12", vm.AcceptPromptText);
            Key(w, PhysicalKey.Y);
            Assert.Contains("converted to Purchase", vm.Notice);
            w.Close();
            w = null;

            var book = Reload(dir, name);
            Assert.Null(book.FindVoucher(memoId));
            var v = Assert.Single(book.Vouchers);
            Assert.Equal("Purchase", book.FindVoucherType(v.TypeId)!.Name);
            Assert.True(v.HasInventoryLines);
            Assert.Equal("PS-0077", v.ReferenceNo);
            Assert.Equal((DrCr.Credit, 1180.12m),
                (v.Lines.Single(l => l.LedgerId == Id(book, "Pune Supplier")).Side, v.Lines.Single(l => l.LedgerId == Id(book, "Pune Supplier")).Amount.Amount));
            Assert.Equal(1000.10m, v.Lines.Single(l => l.LedgerId == Id(book, "Purchases")).Amount.Amount);
            Assert.All(v.Lines.Where(l => l.HasGst), l => Assert.Equal(DrCr.Debit, l.Side));
            Assert.Equal((90.01m, 90.01m), (Head(v, GstTaxHead.Central).Amount, Head(v, GstTaxHead.State).Amount));
            var pump = book.StockItems.Single(i => i.Name == "Pump");
            Assert.Equal(1002m, StockSummary.Build(book, memoDate).Rows.Single(r => r.StockItemId == pump.Id).ClosingQuantity);
            var log = Assert.Single(book.VoucherEditLog);
            Assert.Equal((VoucherEditVerb.ConvertMemorandum, memoId), (log.Verb, log.VoucherId));
        }
        finally { Cleanup(w, dir); }
    }
}
