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
/// Wave 18 nb, finishing pass — census 4.17 / 14.4, <c>T2-215</c> (IV-548..IV-551). Vendor, opened BY CONTENT
/// 2026-12-21 (<c>help.tallysolutions.com/create-memorandum-voucher/</c>, last updated November 23, 2026): <i>"Select
/// the required voucher type and make the necessary changes."</i>, <i>"Press Ctrl+A to save."</i>, and <i>"To enter the
/// Effective Date for your voucher, press Ctrl+I (More Details)"</i>.
/// <para>Three things the first builder's tests did not reach: (1) a SAVE that fails after the memo was retired puts
/// the memo and the log back (the conversion's undo); (2) the Purchase's own REVERSE-CHARGE pair fires on a converted
/// memo; (3) Ctrl+I on the conversion screen discloses Effective Date on the realised panel. Every test drives the real
/// <see cref="MainWindow"/> by keys on a book opened through a fresh <see cref="CompanyStorage"/>.</para>
/// </summary>
public sealed class MemorandumConversionNbFinishTests
{
    private static void Pump(Window w) { w.UpdateLayout(); Dispatcher.UIThread.RunJobs(); w.UpdateLayout(); }

    private static void Key(Window w, PhysicalKey k, RawInputModifiers m = RawInputModifiers.None)
    { w.KeyPressQwerty(k, m); Pump(w); }

    private static void TypeText(Window w, string text)
    {
        foreach (var ch in text) { w.KeyTextInput(ch.ToString()); Pump(w); }
    }

    private static string NewDir() => Path.Combine(Path.GetTempPath(), "ApexNbFinish_" + Guid.NewGuid().ToString("N"));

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

    /// <summary>Creates the company, lets <paramref name="build"/> add masters and return the memo's lines, posts the
    /// memorandum on <paramref name="date"/> (or 35 days into the books) and saves. Returns the memo's id.</summary>
    private static Guid SeedMemo(string dir, string name, Func<Company, List<EntryLine>> build, DateOnly? date = null,
        Action<Company>? before = null)
    {
        var storage = new CompanyStorage(dir);
        var vm = new MainWindowViewModel(storage) { NewCompanyName = name };
        vm.CreateCompany();
        var c = vm.Company!;
        before?.Invoke(c);
        var lines = build(c);
        var memo = new LedgerService(c).Post(new Voucher(Guid.NewGuid(), c.FindVoucherTypeByName("Memorandum")!.Id,
            date ?? c.BooksBeginFrom.AddDays(35), lines, narration: "Provisional"));
        storage.Save(c);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        return memo.Id;
    }

    private static List<EntryLine> ThreeLines(Company c)
    {
        var travel = AddLedger(c, "Travel Expenses", "Indirect Expenses");
        var staff = AddLedger(c, "Staff Welfare", "Indirect Expenses");
        var petty = AddLedger(c, "Petty Cash", "Cash-in-Hand");
        return new List<EntryLine>
        {
            new(travel.Id, new Money(2000.01m), DrCr.Debit),
            new(staff.Id, new Money(500.00m), DrCr.Debit),
            new(petty.Id, new Money(2500.01m), DrCr.Credit),
        };
    }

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
        return (w, vm);
    }

    // ===================================================================== (1) a failed save unwinds the conversion

    /// <summary>
    /// The memo's narration is edited, F7 makes it a Journal, Ctrl+A asks and Y is pressed with a save that throws
    /// (a bad PIN, which <c>CompanyStorage.Save</c> throws on out of <c>Company.EnsureValid()</c>, the way
    /// <c>ProvisionalFlagRollbackTests</c> provokes it). The conversion is refused by name, the LIVE book still holds
    /// the memo (a memorandum, at its own date) and no Journal, and the edit log is empty. The PIN put right, Ctrl+A > Y
    /// again converts with exactly ONE ConvertMemorandum line, read back off a fresh store — so the failed attempt left
    /// no log line behind to be persisted by the next save.
    /// <para>Mutation N4 (drop the undo that puts the retired memo back,
    /// <c>RestoreUnconvertedMemorandum</c>) reddens it at the live memo.</para>
    /// </summary>
    [AvaloniaFact]
    public void A_save_that_fails_after_the_memo_was_retired_puts_the_memo_and_the_log_back()
    {
        const string name = "Nb Save Fail Co";
        var dir = NewDir();
        MainWindow? w = null;
        try
        {
            var memoId = SeedMemo(dir, name, ThreeLines);
            (w, var vm) = OpenMemoAlteration(dir, name, memoId);
            var c = vm.Company!;
            var e = vm.VoucherEntry!;
            var memoDate = e.Date;
            e.Narration = "Settled as a journal";
            Key(w, PhysicalKey.F7);
            Assert.Equal("Journal", e.Type.Name);

            c.Pin = "NOT-A-PIN";                                         // the next Save throws
            Key(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.True(vm.IsAcceptPromptOpen, vm.Notice);
            Key(w, PhysicalKey.Y);
            Assert.Contains("Could not save the company", vm.Notice);
            Assert.Equal(Screen.VoucherEntry, vm.CurrentScreen);
            Assert.Same(e, vm.VoucherEntry);

            // The live book: the memo back (N4 reddens here), no Journal, no log line.
            var live = Assert.Single(c.Vouchers);
            Assert.Equal(memoId, live.Id);
            Assert.Equal("Memorandum", c.FindVoucherType(live.TypeId)!.Name);
            Assert.Equal(memoDate, live.Date);
            Assert.Empty(c.VoucherEditLog);

            // Put the PIN right and convert again: one Journal, ONE log line, on a fresh store.
            c.Pin = null;
            Key(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.True(vm.IsAcceptPromptOpen, vm.Notice);
            Key(w, PhysicalKey.Y);
            Assert.Contains("converted to Journal", vm.Notice);
            w.Close();
            w = null;
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

            var book = Reload(dir, name);
            Assert.Null(book.FindVoucher(memoId));
            var j = Assert.Single(book.Vouchers);
            Assert.Equal("Journal", book.FindVoucherType(j.TypeId)!.Name);
            Assert.Equal("Settled as a journal", j.Narration);
            Assert.Equal(2500.01m, j.TotalDebit.Amount);
            var log = Assert.Single(book.VoucherEditLog);
            Assert.Equal((VoucherEditVerb.ConvertMemorandum, memoId), (log.Verb, log.VoucherId));
        }
        finally { Cleanup(w, dir); }
    }

    // ===================================================================== (2) the Purchase's reverse-charge pair

    /// <summary>
    /// "Through that type's ordinary build (so its TDS/RCM legs fire)". A memorandum Dr Legal Fees 10,000.01 (a
    /// reverse-charge service, 18%) / Cr Advocate (Gujarat, inter-State) posts verbatim — a memorandum has no reverse
    /// charge. F9 makes it a Purchase; on Y the Purchase's own self-accounting pair is appended: Cr RCM Output IGST
    /// 1,800.00 and Dr Input IGST 1,800.00 (18% of 10,000.01 = 1,800.0018, to the paisa), read back off a fresh store,
    /// the memo gone and one ConvertMemorandum line.
    /// <para>Mutation N0 (Y posts the memo's own lines through the chooser) reddens it at the line count.</para>
    /// </summary>
    [AvaloniaFact]
    public void Converting_into_a_Purchase_appends_the_Purchases_own_reverse_charge_pair()
    {
        const string name = "Nb Memo Rcm Co";
        var dir = NewDir();
        MainWindow? w = null;
        var fy = new DateOnly(2025, 4, 1);
        try
        {
            Guid feesId = Guid.Empty, advocateId = Guid.Empty;
            var memoId = SeedMemo(dir, name, c =>
            {
                var gst = new GstService(c);
                gst.EnableGst(new GstConfig
                {
                    HomeStateCode = "27",
                    Gstin = "27AAPFU0939F1ZV",
                    RegistrationType = GstRegistrationType.Regular,
                    ApplicableFrom = fy,
                    Periodicity = GstReturnPeriodicity.Monthly,
                });
                gst.SeedAdvancedGst();
                var fees = AddLedger(c, "Legal Fees", "Indirect Expenses", tweak: l => l.SalesPurchaseGst = new StockItemGstDetails
                {
                    Taxability = GstTaxability.Taxable,
                    RateBasisPoints = 1800,
                    SupplyType = GstSupplyType.Services,
                    ReverseChargeApplicable = true,
                    RcmCategoryId = c.Gst!.RcmCategories.First(x => x.SupplyNature == "Legal").Id,
                });
                var advocate = AddLedger(c, "Advocate (Gujarat)", "Sundry Creditors", debit: false, l => l.PartyGst =
                    new PartyGstDetails
                    {
                        RegistrationType = GstRegistrationType.Regular,
                        Gstin = "24AAACC1206D1ZM",
                        StateCode = "24",
                    });
                feesId = fees.Id;
                advocateId = advocate.Id;
                return new List<EntryLine>
                {
                    new(fees.Id, new Money(10000.01m), DrCr.Debit),
                    new(advocate.Id, new Money(10000.01m), DrCr.Credit),
                };
            }, date: new DateOnly(2025, 4, 10), before: c =>
            {
                c.FinancialYearStart = fy;
                c.BooksBeginFrom = fy;
            });

            (w, var vm) = OpenMemoAlteration(dir, name, memoId);
            Assert.Equal(2, vm.Company!.FindVoucher(memoId)!.Lines.Count);   // the memorandum carried no pair
            Key(w, PhysicalKey.F9);
            Assert.Equal("Purchase", vm.VoucherEntry!.Type.Name);
            Assert.True(vm.VoucherEntry!.ShowRcmPanel);                     // the Purchase's panel, on this screen
            Key(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.True(vm.IsAcceptPromptOpen, vm.Notice);
            Key(w, PhysicalKey.Y);
            Assert.Contains("converted to Purchase", vm.Notice);
            w.Close();
            w = null;
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

            var book = Reload(dir, name);
            Assert.Null(book.FindVoucher(memoId));
            var p = Assert.Single(book.Vouchers);
            Assert.Equal("Purchase", book.FindVoucherType(p.TypeId)!.Name);
            Assert.Equal(4, p.Lines.Count);                                 // N0 reddens here (2)
            var g = new GstService(book);
            var rcmOut = g.FindRcmOutputLedger(GstTaxHead.Integrated)!;
            var input = g.FindTaxLedger(GstTaxHead.Integrated, GstTaxDirection.Input)!;
            Assert.Equal((DrCr.Credit, 1800.00m),
                (p.Lines.Single(l => l.LedgerId == rcmOut.Id).Side, p.Lines.Single(l => l.LedgerId == rcmOut.Id).Amount.Amount));
            Assert.Equal((DrCr.Debit, 1800.00m),
                (p.Lines.Single(l => l.LedgerId == input.Id).Side, p.Lines.Single(l => l.LedgerId == input.Id).Amount.Amount));
            Assert.Equal(10000.01m, p.Lines.Single(l => l.LedgerId == feesId).Amount.Amount);
            Assert.Equal(10000.01m, p.Lines.Single(l => l.LedgerId == advocateId).Amount.Amount);
            Assert.Single(book.VoucherEditLog, x => x.Verb == VoucherEditVerb.ConvertMemorandum && x.VoucherId == memoId);
        }
        finally { Cleanup(w, dir); }
    }

    // ===================================================================== (2b) the accounting invoice view is refused

    /// <summary>
    /// The sibling of the empty item-invoice refusal: F9 makes the memo a Purchase, Ctrl+H twice moves the screen to the
    /// Accounting Invoice view, and with nothing keyed on it Ctrl+A is refused BY NAME (the accounting invoice is named)
    /// with no question; the memo is untouched on a fresh store and the log is empty.
    /// 🔴 Wave 19 pc (T2-228): the view itself is no longer refused (IV-550 superseded, IV-598); an EMPTY invoice is.
    /// <para>Mutation P13 (drop the <c>CanAccept</c> gate for the invoice views in <c>MemorandumConversionRefusal</c>)
    /// reddens it.</para>
    /// </summary>
    [AvaloniaFact]
    public void An_empty_accounting_invoice_view_is_refused_by_name_and_the_memo_survives()
    {
        const string name = "Nb Acct Invoice Shape Co";
        var dir = NewDir();
        MainWindow? w = null;
        try
        {
            var memoId = SeedMemo(dir, name, ThreeLines);
            (w, var vm) = OpenMemoAlteration(dir, name, memoId);
            Key(w, PhysicalKey.F9);
            Assert.Equal("Purchase", vm.VoucherEntry!.Type.Name);
            for (var i = 0; i < 3 && !vm.VoucherEntry!.IsAccountingInvoice; i++)
                Key(w, PhysicalKey.H, RawInputModifiers.Control);
            Assert.True(vm.VoucherEntry!.IsAccountingInvoice);
            Key(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.False(vm.IsAcceptPromptOpen);
            Assert.Contains("accounting invoice", vm.Notice);
            Assert.Equal(Screen.VoucherEntry, vm.CurrentScreen);
            w.Close();
            w = null;
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

            var book = Reload(dir, name);
            var memo = Assert.Single(book.Vouchers);
            Assert.Equal(memoId, memo.Id);
            Assert.Equal("Memorandum", book.FindVoucherType(memo.TypeId)!.Name);
            Assert.Equal(3, memo.Lines.Count);
            Assert.Empty(book.VoucherEditLog);
        }
        finally { Cleanup(w, dir); }
    }

    // ===================================================================== (3) Effective Date disclosed on Ctrl+I

    /// <summary>
    /// The vendor puts Effective Date under Ctrl+I (More Details) on this very page. Ours has no store for it (a
    /// voucher has no effective date apart from its own date, and this wave's one migration belongs to another track),
    /// so the panel's own footnote must say so: Ctrl+I on the conversion screen, by the real key, and the REALISED
    /// footnote text names Effective Date. Escape hands the conversion screen back intact.
    /// <para>Mutation N6 (drop the Effective Date entry from <c>MoreDetailsViewModel.WithheldFields</c>) reddens it.</para>
    /// </summary>
    [AvaloniaFact]
    public void Ctrl_I_on_the_conversion_screen_discloses_that_Effective_Date_is_not_available()
    {
        const string name = "Nb Effective Date Co";
        var dir = NewDir();
        MainWindow? w = null;
        try
        {
            var memoId = SeedMemo(dir, name, ThreeLines);
            (w, var vm) = OpenMemoAlteration(dir, name, memoId);
            var e = vm.VoucherEntry!;
            Key(w, PhysicalKey.F5);
            Assert.Equal("Payment", e.Type.Name);

            Key(w, PhysicalKey.I, RawInputModifiers.Control);
            Assert.Equal(Screen.MoreDetails, vm.CurrentScreen);
            var footnote = w.GetVisualDescendants().OfType<TextBlock>()
                .Where(t => t.IsEffectivelyVisible && t.Text is { } s && s.StartsWith("Not available in this build:", StringComparison.Ordinal))
                .Select(t => t.Text!)
                .Single();
            Assert.Contains("Effective Date", footnote);
            Assert.Null(typeof(Voucher).GetProperty("EffectiveDate"));   // the claim behind the footnote

            Key(w, PhysicalKey.Escape);
            Assert.Equal(Screen.VoucherEntry, vm.CurrentScreen);
            Assert.Same(e, vm.VoucherEntry);
            Assert.Equal("Payment", vm.VoucherEntry!.Type.Name);
            Assert.True(vm.VoucherEntry!.IsConvertingMemorandum);
        }
        finally { Cleanup(w, dir); }
    }
}
