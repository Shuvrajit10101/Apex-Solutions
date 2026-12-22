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
/// Wave 18 nb — census 4.17, <c>T2-215</c> (IV-548..IV-550). Vendor, opened BY CONTENT 2026-12-21
/// (<c>help.tallysolutions.com/create-memorandum-voucher/</c>, last updated November 23, 2026), under "Can I convert a
/// Memorandum voucher into a regular voucher?": <i>"Select the required voucher type and make the necessary
/// changes."</i> then <i>"Press Ctrl+A to save."</i>
///
/// <para>Every test drives the REAL headless <see cref="MainWindow"/> through its real key handler on a book opened
/// through a FRESH <see cref="CompanyStorage"/> (Alt+G > Memorandum Register > the month > the memo), changes the type
/// with its key, and reads the outcome back off ANOTHER fresh store handle. Field edits other than the header narration
/// and one amount (typed into their realised boxes) are made through the bound view-model properties the controls
/// write.</para>
/// </summary>
public sealed class MemorandumConversionAnyEditTests
{
    private static void Pump(Window w) { w.UpdateLayout(); Dispatcher.UIThread.RunJobs(); w.UpdateLayout(); }

    private static void Key(Window w, PhysicalKey k, RawInputModifiers m = RawInputModifiers.None)
    { w.KeyPressQwerty(k, m); Pump(w); }

    private static void TypeText(Window w, string text)
    {
        foreach (var ch in text) { w.KeyTextInput(ch.ToString()); Pump(w); }
    }

    private static string NewDir() => Path.Combine(Path.GetTempPath(), "ApexNbAnyEdit_" + Guid.NewGuid().ToString("N"));

    private static Company Reload(string dir, string name)
    {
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

    /// <summary>
    /// The odd-paisa THREE-line memorandum: Dr Travel Expenses 2,000.01 / Dr Staff Welfare 500.00 / Cr Petty Cash
    /// 2,500.01, narration "Cash advanced for travel", 35 days into the books. Plus the masters the edits need: Office
    /// Rent, a bill-by-bill Landlord, HDFC Current, and two cost centres. Returns the memo's id.
    /// </summary>
    private static Guid Seed(string dir, string name, Action<Company>? tweak = null)
    {
        var storage = new CompanyStorage(dir);
        var vm = new MainWindowViewModel(storage) { NewCompanyName = name };
        vm.CreateCompany();
        var c = vm.Company!;
        c.EnableCostCentres = true;
        var cat = c.CostCategories.First();
        c.AddCostCentre(new CostCentre(Guid.NewGuid(), "North", cat.Id));
        c.AddCostCentre(new CostCentre(Guid.NewGuid(), "South", cat.Id));

        var travel = AddLedger(c, "Travel Expenses", "Indirect Expenses");
        var staff = AddLedger(c, "Staff Welfare", "Indirect Expenses");
        var petty = AddLedger(c, "Petty Cash", "Cash-in-Hand");
        AddLedger(c, "Office Rent", "Indirect Expenses");
        AddLedger(c, "Landlord", "Sundry Creditors", debit: false, l => l.MaintainBillByBill = true);
        AddLedger(c, "HDFC Current", "Bank Accounts");
        tweak?.Invoke(c);

        var memo = new LedgerService(c).Post(new Voucher(Guid.NewGuid(), c.FindVoucherTypeByName("Memorandum")!.Id,
            c.BooksBeginFrom.AddDays(35), new List<EntryLine>
            {
                new(travel.Id, new Money(2000.01m), DrCr.Debit),
                new(staff.Id, new Money(500.00m), DrCr.Debit),
                new(petty.Id, new Money(2500.01m), DrCr.Credit),
            }, narration: "Cash advanced for travel"));
        storage.Save(c);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        return memo.Id;
    }

    /// <summary>Company Select > the book, then Alt+G > Memorandum Register > Down to the month > Enter > Down to the memo
    /// > Enter: the memo's alteration screen, all by real keys.</summary>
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

    private static VoucherLineViewModel Line(VoucherEntryViewModel e, string ledger) =>
        e.Lines.First(l => l.SelectedLedger?.Name == ledger);

    private static Apex.Ledger.Domain.Ledger Ledger(Company c, string name) => c.FindLedgerByName(name)!;

    /// <summary>Puts the caret in a realised box whose text is <paramref name="current"/> and types over it.</summary>
    private static void TypeOver(MainWindow w, object dataContext, string current, string text)
    {
        var box = w.GetVisualDescendants().OfType<TextBox>()
            .First(t => ReferenceEquals(t.DataContext, dataContext) && t.IsEffectivelyVisible && t.Text == current);
        box.Focus();
        box.SelectAll();
        Pump(w);
        TypeText(w, text);
    }

    // ===================================================================== (1) the headline: every field changed

    /// <summary>
    /// <b>The brief's artefact.</b> On the memo's alteration screen the header narration is typed over and the date
    /// moved; then <b>F9</b> makes it a Purchase, and as a Purchase: a ledger is changed (Travel → Office Rent, re-keyed
    /// 3,000.03 in its realised box, cost centre North, a line narration), a line is removed (Staff Welfare), a side is
    /// flipped (Petty Cash Cr 2,500.01 → Dr 1,000.00), two lines are added (Landlord Cr 3,000.03 with bill LL-0425;
    /// HDFC Current Cr 1,000.00 with cheque CHQ-123), the Supplier Invoice No. and date are entered (a field a
    /// memorandum does not show), and <b>Ctrl+T</b> marks it post-dated. Ctrl+A asks; Y converts.
    /// <para>Read back off a FRESH store: the memo is gone; ONE Purchase holds every one of those values; the Day Book
    /// on the new date lists it at 4,000.03 and nothing remains on the memo's old date; the edit log holds exactly ONE
    /// line, <see cref="VoucherEditVerb.ConvertMemorandum"/> against the memo, whose before-snapshot is the memo as it
    /// stood; and there is no Alter line.</para>
    /// <para>Mutations: N0 (Y runs the chooser's <c>ConvertMemorandum</c> — the memo's own lines — instead of
    /// <c>AcceptMemorandumConversion</c>) reddens it at the line count; N1 (the type key leaves <c>_type</c> alone) at
    /// the reference capture; N3 (no <c>RetireConvertedMemorandum</c>) at the memo still being on the book.</para>
    /// </summary>
    [AvaloniaFact]
    public void A_three_line_memo_with_every_field_changed_converts_once_into_that_Purchase_on_a_reloaded_book()
    {
        const string name = "Nb Any Edit Co";
        var dir = NewDir();
        MainWindow? w = null;
        try
        {
            var memoId = Seed(dir, name);
            (w, var vm) = OpenMemoAlteration(dir, name, memoId);
            var c = vm.Company!;
            var e = vm.VoucherEntry!;
            var oldDate = e.Date;
            var newDate = oldDate.AddDays(3);

            // --- before the type key: header narration (realised box, typed) and the date
            TypeOver(w, e, "Cash advanced for travel", "Rent and travel settled");
            e.DateText = ApexDate.Format(newDate);
            Pump(w);

            // --- F9: the memo becomes a Purchase, and the screen becomes a Purchase screen
            Key(w, PhysicalKey.F9);
            Assert.Same(e, vm.VoucherEntry);
            Assert.True(e.IsConvertingMemorandum);
            Assert.Equal("Purchase", e.Type.Name);
            Assert.True(e.ShowReferenceCapture);                         // N1 reddens here
            Assert.Contains("Purchase", vm.ScreenTitle);
            Assert.NotNull(c.FindVoucher(memoId));                       // nothing posted by the key

            // --- as a Purchase: ledger + amount + cost + line narration on the first line
            var first = Line(e, "Travel Expenses");
            first.SelectedLedger = Ledger(c, "Office Rent");
            Pump(w);
            TypeOver(w, first, first.AmountText, "3000.03");
            Assert.Equal(3000.03m, first.ParsedAmount);
            var cost = first.CostAllocations.First();
            cost.SelectedCentre = cost.Centres.Single(x => x.Name == "North");
            cost.AmountText = "3000.03";
            first.LineNarration = "Rent for the quarter";

            // --- a line removed, a side flipped
            e.RemoveLine(Line(e, "Staff Welfare"));
            var petty = Line(e, "Petty Cash");
            petty.Side = DrCr.Debit;
            petty.AmountText = "1000.00";

            // --- two lines added: a bill-wise creditor and a bank line
            var landlord = e.AddLine(DrCr.Credit);
            landlord.SelectedLedger = Ledger(c, "Landlord");
            landlord.AmountText = "3000.03";
            var bill = landlord.BillAllocations.Single();
            bill.Name = "LL-0425";
            bill.AmountText = "3000.03";
            var bank = e.AddLine(DrCr.Credit);
            bank.SelectedLedger = Ledger(c, "HDFC Current");
            bank.AmountText = "1000.00";
            bank.InstrumentNumber = "CHQ-123";

            // --- the Purchase-only header field, and Ctrl+T
            e.ReferenceNo = "LL-INV-9";
            e.ReferenceDateText = ApexDate.Format(oldDate);
            Key(w, PhysicalKey.T, RawInputModifiers.Control);
            Assert.True(e.IsPostDated);
            e.Recalculate();
            Pump(w);
            Assert.True(e.IsBalanced, e.DifferenceText);

            // --- Ctrl+A asks; Y converts
            Key(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.True(vm.IsAcceptPromptOpen, vm.Notice);
            Assert.Contains("to Purchase for 4,000.03", vm.AcceptPromptText);
            Assert.NotNull(c.FindVoucher(memoId));
            Key(w, PhysicalKey.Y);
            Assert.Contains("converted to Purchase", vm.Notice);
            Assert.NotEqual(Screen.VoucherEntry, vm.CurrentScreen);      // the alteration column was popped
            w.Close();
            w = null;
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

            // ================= read back through a FRESH store handle
            var book = Reload(dir, name);
            Assert.Null(book.FindVoucher(memoId));                       // N3 reddens here
            var v = Assert.Single(book.Vouchers);
            Assert.Equal("Purchase", book.FindVoucherType(v.TypeId)!.Name);
            Assert.Equal(1, v.Number);
            Assert.Equal(newDate, v.Date);
            Assert.Equal("Rent and travel settled", v.Narration);
            Assert.True(v.PostDated);
            Assert.False(v.Optional);
            Assert.Equal("LL-INV-9", v.ReferenceNo);
            Assert.Equal(oldDate, v.ReferenceDate);
            Assert.Equal(4, v.Lines.Count);                              // N0 reddens here (3)
            Assert.Equal(4000.03m, v.TotalDebit.Amount);
            Assert.Equal(4000.03m, v.TotalCredit.Amount);

            EntryLine L(string ledger) => v.Lines.Single(l => book.FindLedger(l.LedgerId)!.Name == ledger);
            Assert.DoesNotContain(v.Lines, l => book.FindLedger(l.LedgerId)!.Name is "Travel Expenses" or "Staff Welfare");

            var rent = L("Office Rent");
            Assert.Equal((DrCr.Debit, 3000.03m), (rent.Side, rent.Amount.Amount));
            Assert.Equal("Rent for the quarter", rent.Narration);
            var alloc = Assert.Single(rent.CostAllocations);
            Assert.Equal("North", book.CostCentres.Single(x => x.Id == alloc.CentreId).Name);
            Assert.Equal(3000.03m, alloc.Amount.Amount);

            var cash = L("Petty Cash");
            Assert.Equal((DrCr.Debit, 1000.00m), (cash.Side, cash.Amount.Amount));

            var ll = L("Landlord");
            Assert.Equal((DrCr.Credit, 3000.03m), (ll.Side, ll.Amount.Amount));
            var b = Assert.Single(ll.BillAllocations);
            Assert.Equal((BillRefType.NewRef, "LL-0425", 3000.03m), (b.RefType, b.Name, b.Amount.Amount));

            var hdfc = L("HDFC Current");
            Assert.Equal((DrCr.Credit, 1000.00m), (hdfc.Side, hdfc.Amount.Amount));
            Assert.Equal("CHQ-123", hdfc.BankAllocation!.InstrumentNumber);

            // The Day Book: the Purchase on the new date, nothing left on the memo's old date.
            var day = Assert.Single(DayBook.Build(book, newDate, newDate));
            Assert.Equal("Purchase", day.VoucherTypeName);
            Assert.Equal(4000.03m, day.Amount.Amount);
            Assert.Empty(DayBook.Build(book, oldDate, oldDate));

            // The edit log: exactly ONE line, the conversion, carrying the memo as it stood.
            var log = Assert.Single(book.VoucherEditLog);
            Assert.Equal(VoucherEditVerb.ConvertMemorandum, log.Verb);
            Assert.Equal(memoId, log.VoucherId);
            Assert.Contains("Cash advanced for travel", log.BeforeSnapshot);
            Assert.DoesNotContain("Rent and travel settled", log.BeforeSnapshot);

            Assert.True(BalanceSheet.Build(book, book.BooksBeginFrom.AddYears(1).AddDays(-1)).Balanced);
        }
        finally { Cleanup(w, dir); }
    }

    // ===================================================================== (2) the target type's own legs fire

    /// <summary>
    /// "Through that type's ordinary build and validation (so its TDS/RCM legs fire)". A memorandum Dr Professional
    /// Fees 50,000.03 / Cr Acme Consultants (a 194J(b) deductee firm with a PAN) posts verbatim — a memorandum has no
    /// withholding. F7 makes it a Journal; the Journal's own carve-out fires on Y: the party is credited the NET and a
    /// TDS-payable leg is credited the tax, read back off a fresh store with one ConvertMemorandum line.
    /// <para>Mutation N0 (Y posts the memo's own lines) reddens it at the line count.</para>
    /// </summary>
    [AvaloniaFact]
    public void Converting_into_a_Journal_derives_the_Journals_own_TDS_carve_out()
    {
        const string name = "Nb Memo Tds Co";
        var dir = NewDir();
        MainWindow? w = null;
        try
        {
            var storage = new CompanyStorage(dir);
            var setup = new MainWindowViewModel(storage) { NewCompanyName = name };
            setup.CreateCompany();
            var c = setup.Company!;
            new TdsTcsService(c).EnableTds(new TdsConfig { Tan = "MUMA12345B" });
            var nop = c.FindNatureOfPaymentByCode("194J(b)")!;
            var fees = AddLedger(c, "Professional Fees", "Indirect Expenses", tweak: l =>
            {
                l.TdsApplicable = true;
                l.TdsNatureOfPaymentId = nop.Id;
            });
            var vendor = AddLedger(c, "Acme Consultants", "Sundry Creditors", debit: false, l =>
            {
                l.DeducteeType = DeducteeType.Firm;
                l.PartyPan = "AAPFU0939F";
            });
            var memo = new LedgerService(c).Post(new Voucher(Guid.NewGuid(), c.FindVoucherTypeByName("Memorandum")!.Id,
                c.BooksBeginFrom.AddDays(40), new List<EntryLine>
                {
                    new(fees.Id, new Money(50000.03m), DrCr.Debit),
                    new(vendor.Id, new Money(50000.03m), DrCr.Credit),
                }, narration: "Retainer, provisional"));
            Assert.Equal(2, memo.Lines.Count);                           // the memorandum withheld nothing
            storage.Save(c);
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

            (w, var vm) = OpenMemoAlteration(dir, name, memo.Id);
            Key(w, PhysicalKey.F7);
            Assert.Equal("Journal", vm.VoucherEntry!.Type.Name);
            Assert.True(vm.VoucherEntry!.ShowTdsPanel);                  // the Journal's panel, on this screen
            Key(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.True(vm.IsAcceptPromptOpen, vm.Notice);
            Key(w, PhysicalKey.Y);
            w.Close();
            w = null;
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

            var book = Reload(dir, name);
            Assert.Null(book.FindVoucher(memo.Id));
            var j = Assert.Single(book.Vouchers);
            Assert.Equal("Journal", book.FindVoucherType(j.TypeId)!.Name);
            Assert.Equal(3, j.Lines.Count);                              // fees, party NET, TDS payable
            var party = j.Lines.Single(l => l.LedgerId == vendor.Id);
            var payable = j.Lines.Single(l => l.LedgerId != vendor.Id && l.LedgerId != fees.Id);
            Assert.Equal(DrCr.Credit, payable.Side);
            Assert.True(payable.Amount.Amount > 0m);
            Assert.Equal(50000.03m, party.Amount.Amount + payable.Amount.Amount);
            Assert.Contains(j.Lines, l => l.HasTds);
            Assert.Single(book.VoucherEditLog, x => x.Verb == VoucherEditVerb.ConvertMemorandum && x.VoucherId == memo.Id);
        }
        finally { Cleanup(w, dir); }
    }

    // ===================================================================== (3) failure leaves the book unchanged

    /// <summary>
    /// A conversion the target type's validation refuses (the date moved before the books begin) is refused by name and
    /// changes nothing: the memo is still a memorandum with its own date, no other voucher exists, and the edit log is
    /// empty — on the live book and on a fresh store. The screen stays up with the keying intact.
    /// </summary>
    [AvaloniaFact]
    public void A_conversion_the_target_type_refuses_leaves_the_book_unchanged()
    {
        const string name = "Nb Refused Co";
        var dir = NewDir();
        MainWindow? w = null;
        try
        {
            var memoId = Seed(dir, name);
            (w, var vm) = OpenMemoAlteration(dir, name, memoId);
            var c = vm.Company!;
            var e = vm.VoucherEntry!;
            var memoDate = e.Date;
            e.DateText = ApexDate.Format(c.BooksBeginFrom.AddDays(-1));
            Pump(w);
            Key(w, PhysicalKey.F7);
            Key(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.True(vm.IsAcceptPromptOpen, vm.Notice);
            Key(w, PhysicalKey.Y);
            Assert.StartsWith("Cannot convert", vm.Notice);
            Assert.Equal(Screen.VoucherEntry, vm.CurrentScreen);
            Assert.Same(e, vm.VoucherEntry);
            Assert.Single(c.Vouchers);
            Assert.Empty(c.VoucherEditLog);
            w.Close();
            w = null;
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

            var book = Reload(dir, name);
            var memo = Assert.Single(book.Vouchers);
            Assert.Equal(memoId, memo.Id);
            Assert.Equal("Memorandum", book.FindVoucherType(memo.TypeId)!.Name);
            Assert.Equal(memoDate, memo.Date);
            Assert.Equal(3, memo.Lines.Count);
            Assert.Empty(book.VoucherEditLog);
        }
        finally { Cleanup(w, dir); }
    }

    // ===================================================================== (4) the shape this conversion cannot take

    /// <summary>
    /// F8 makes the memo a Sales; Ctrl+H moves the screen to the Item Invoice view. With nothing keyed on it, Ctrl+A is
    /// refused BY NAME (the item invoice is named) and no question rises; the memo is untouched on a fresh store.
    /// 🔴 Wave 19 pc (T2-228): the view itself is no longer refused (IV-550 superseded, IV-598) — an invoice keyed on it
    /// converts (<c>MemorandumConversionViewsTests</c>); what is refused here is an EMPTY invoice, before the question.
    /// </summary>
    [AvaloniaFact]
    public void An_empty_item_invoice_view_is_refused_by_name_and_the_memo_survives()
    {
        const string name = "Nb Item Shape Co";
        var dir = NewDir();
        MainWindow? w = null;
        try
        {
            var memoId = Seed(dir, name);
            (w, var vm) = OpenMemoAlteration(dir, name, memoId);
            Key(w, PhysicalKey.F8);
            Assert.Equal("Sales", vm.VoucherEntry!.Type.Name);
            Key(w, PhysicalKey.H, RawInputModifiers.Control);
            Assert.True(vm.VoucherEntry!.IsItemInvoice);
            Key(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.False(vm.IsAcceptPromptOpen);
            Assert.Contains("item invoice", vm.Notice);
            Assert.Equal(Screen.VoucherEntry, vm.CurrentScreen);

            // A second type key from the invoice view is refused by name too, and changes nothing.
            Key(w, PhysicalKey.F5);
            Assert.Equal("Sales", vm.VoucherEntry!.Type.Name);
            Assert.Contains("Ctrl+H", vm.Notice);
            w.Close();
            w = null;
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

            var book = Reload(dir, name);
            var memo = Assert.Single(book.Vouchers);
            Assert.Equal(memoId, memo.Id);
            Assert.Equal("Memorandum", book.FindVoucherType(memo.TypeId)!.Name);
            Assert.Empty(book.VoucherEditLog);
        }
        finally { Cleanup(w, dir); }
    }

    // ===================================================================== (5) the type can be changed again

    /// <summary>
    /// F5 (Payment) then F7 (Journal): the second key re-targets the same screen (the memo is still the voucher being
    /// altered), the Journal series' number is previewed, and Y converts into a Journal — never a Payment.
    /// </summary>
    [AvaloniaFact]
    public void A_second_type_key_retargets_the_conversion()
    {
        const string name = "Nb Retarget Co";
        var dir = NewDir();
        MainWindow? w = null;
        try
        {
            var memoId = Seed(dir, name);
            (w, var vm) = OpenMemoAlteration(dir, name, memoId);
            Key(w, PhysicalKey.F5);
            Assert.Equal("Payment", vm.VoucherEntry!.Type.Name);
            Key(w, PhysicalKey.F7);
            Assert.Equal("Journal", vm.VoucherEntry!.Type.Name);
            Assert.Equal("Journal", vm.VoucherEntry!.MemorandumConvertTarget!.Name);
            Assert.Equal(1, vm.VoucherEntry!.VoucherNumber);
            Key(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.Contains("to Journal for 2,500.01", vm.AcceptPromptText);
            Key(w, PhysicalKey.Y);
            w.Close();
            w = null;
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

            var book = Reload(dir, name);
            var v = Assert.Single(book.Vouchers);
            Assert.Equal("Journal", book.FindVoucherType(v.TypeId)!.Name);
            Assert.Equal(3, v.Lines.Count);
            Assert.Single(book.VoucherEditLog);
        }
        finally { Cleanup(w, dir); }
    }
}
