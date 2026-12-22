using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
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
/// Wave 15 kc INDEPENDENT VERIFIER of review fix R1 (<c>VoucherEntryViewModel.TryReadMemorandumConversion</c>'s line
/// detail fingerprint). The reviewer pinned only the LINE NARRATION arm (MemorandumConversionEditGuardTests.P1); every
/// other arm of the fingerprint — bill, cost, bank, forex — could be deleted with the suite green. Each refusal test
/// below pins one arm: an edit on the memo's alteration screen, then F7 (Journal) and Ctrl+A by real keys, and the
/// memo read back UNCHANGED off a fresh store. The no-false-refusal theory converts each untouched shape and reads the
/// detail back off the reloaded book. The last two pin the header sibling the verifier found: Ctrl+T pressed on the
/// memo's alteration screen used to be dropped silently by the conversion.
/// <para>🔴 <b>Wave 18 nb (census 4.17, T2-215, IV-548) — THE REFUSAL ARMS ARE SUPERSEDED, NOT DELETED.</b> The vendor
/// says <i>"Select the required voucher type and make the necessary changes."</i>
/// (<c>help.tallysolutions.com/create-memorandum-voucher/</c>, last updated November 23, 2026). The conversion now posts
/// the screen itself through the target type's ordinary build, so each edit below is CARRIED onto the converted voucher
/// rather than refused. The tests keep their purpose — an edit is never silently dropped — and now assert the edited
/// value on the reloaded book (which is what reddens if the conversion went back to posting the memo's own lines).</para>
/// </summary>
public sealed class MemorandumConversionVerifierTests
{
    public enum Shape { Bank, Cost, Forex, Bill, PlainCostApplicable, Plain }

    private const decimal Amount = 8312.35m;   // odd paisa; 100 USD at 83.123457 snaps to it as well

    private static void Pump(Window w) { w.UpdateLayout(); Dispatcher.UIThread.RunJobs(); w.UpdateLayout(); }

    private static void Key(Window w, PhysicalKey k, RawInputModifiers m = RawInputModifiers.None)
    { w.KeyPressQwerty(k, m); Pump(w); }

    private static string NewDir() => Path.Combine(Path.GetTempPath(), "ApexKcVerifier_" + Guid.NewGuid().ToString("N"));

    private static Company Reload(string dir, string name)
    {
        var s = new CompanyStorage(dir);
        return s.Load(s.ListCompanies().Single(e => e.Name == name));
    }

    private static Guid Seed(string dir, string name, Shape shape, string? drNarration = null)
    {
        var storage = new CompanyStorage(dir);
        var vm = new MainWindowViewModel(storage) { NewCompanyName = name };
        vm.CreateCompany();
        var c = vm.Company!;
        var rent = new Apex.Ledger.Domain.Ledger(Guid.NewGuid(), "Office Rent",
            c.FindGroupByName("Indirect Expenses")!.Id, Money.Zero, openingIsDebit: true);
        c.AddLedger(rent);

        var date = c.BooksBeginFrom.AddDays(12);
        var amt = new Money(Amount);
        if (shape is Shape.Cost or Shape.PlainCostApplicable)
        {
            c.EnableCostCentres = true;
            var cat = c.CostCategories.First();
            c.AddCostCentre(new CostCentre(Guid.NewGuid(), "North", cat.Id));
            c.AddCostCentre(new CostCentre(Guid.NewGuid(), "South", cat.Id));
        }

        Apex.Ledger.Domain.Ledger Other(string ledgerName, string group, bool debit = true)
        {
            var l = new Apex.Ledger.Domain.Ledger(Guid.NewGuid(), ledgerName, c.FindGroupByName(group)!.Id, Money.Zero,
                openingIsDebit: debit);
            return l;
        }

        EntryLine dr = new(rent.Id, amt, DrCr.Debit, narration: drNarration);
        EntryLine cr;
        switch (shape)
        {
            case Shape.Bank:
            {
                var bank = Other("HDFC Current", "Bank Accounts");
                c.AddLedger(bank);
                cr = new(bank.Id, amt, DrCr.Credit,
                    bankAllocation: new BankAllocation(BankTransactionType.ChequeOrDD, "CHQ-001", date));
                break;
            }
            case Shape.Cost:
            {
                var till = Other("Till Cash", "Cash-in-Hand");
                c.AddLedger(till);
                var north = c.CostCentres.Single(x => x.Name == "North");
                dr = new(rent.Id, amt, DrCr.Debit,
                    costAllocations: new[] { new CostAllocation(north.CategoryId, north.Id, amt) }, narration: drNarration);
                cr = new(till.Id, amt, DrCr.Credit);
                break;
            }
            case Shape.Forex:
            {
                var usd = new Currency(Guid.NewGuid(), "$", "USDK");
                c.AddCurrency(usd);
                var supplier = new Apex.Ledger.Domain.Ledger(Guid.NewGuid(), "US Supplier",
                    c.FindGroupByName("Sundry Creditors")!.Id, Money.Zero, openingIsDebit: false) { CurrencyId = usd.Id };
                c.AddLedger(supplier);
                cr = new(supplier.Id, amt, DrCr.Credit, forex: new ForexInfo(usd.Id, new Money(100m), 83.123457m));
                break;
            }
            case Shape.Bill:
            {
                var landlord = new Apex.Ledger.Domain.Ledger(Guid.NewGuid(), "Landlord",
                    c.FindGroupByName("Sundry Creditors")!.Id, Money.Zero, openingIsDebit: false) { MaintainBillByBill = true };
                c.AddLedger(landlord);
                cr = new(landlord.Id, amt, DrCr.Credit, billAllocations: new[]
                {
                    new BillAllocation(BillRefType.NewRef, "RENT-A", new Money(8000m), dueDate: date.AddDays(30)),
                    new BillAllocation(BillRefType.NewRef, "RENT-B", new Money(312.35m)),
                });
                break;
            }
            default:
            {
                var till = Other("Till Cash", "Cash-in-Hand");
                c.AddLedger(till);
                cr = new(till.Id, amt, DrCr.Credit);
                break;
            }
        }

        var memo = new LedgerService(c).Post(new Voucher(Guid.NewGuid(), c.FindVoucherTypeByName("Memorandum")!.Id, date,
            new List<EntryLine> { dr, cr }, narration: "Verifier memo"));
        storage.Save(c);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        return memo.Id;
    }

    private static (MainWindow, MainWindowViewModel) OpenMemoAlteration(string dir, string name, Guid memoId)
    {
        var vm = new MainWindowViewModel(new CompanyStorage(dir));
        var w = new MainWindow { DataContext = vm, Width = 1600, Height = 1000 };
        w.Show();
        vm.ShowCompanySelect();
        Pump(w);
        vm.Menu.Single(m => m.Label == name).Activate();
        Pump(w);

        Key(w, PhysicalKey.G, RawInputModifiers.Alt);
        foreach (var ch in "Memorandum Register") { w.KeyTextInput(ch.ToString()); Pump(w); }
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

    private static VoucherLineViewModel Line(VoucherEntryViewModel e, string ledger) =>
        e.Lines.First(l => l.IsComplete && l.SelectedLedger!.Name == ledger);

    private static void Cleanup(Window? w, string dir)
    {
        w?.Close();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    /// <summary>Edit, F7, Ctrl+A, Y (wave 18 nb: the edit is carried, IV-548). Returns the converted Journal read off a
    /// fresh store, after asserting the memo is gone and exactly one ConvertMemorandum line names it.</summary>
    private static Voucher CarriedOntoTheConversion(string name, Shape shape, Action<VoucherEntryViewModel> edit)
    {
        var dir = NewDir();
        MainWindow? w = null;
        try
        {
            var memoId = Seed(dir, name, shape);
            (w, var vm) = OpenMemoAlteration(dir, name, memoId);
            edit(vm.VoucherEntry!);
            Pump(w);
            Key(w, PhysicalKey.F7);
            Assert.True(vm.VoucherEntry!.IsConvertingMemorandum);
            Key(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.True(vm.IsAcceptPromptOpen, "an edit on the memo's screen was refused: " + vm.Notice);
            Key(w, PhysicalKey.Y);
            w.Close();
            w = null;
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

            var book = Reload(dir, name);
            _lastReloaded = book;
            Assert.Null(book.FindVoucher(memoId));
            var v = Assert.Single(book.Vouchers);
            Assert.Equal("Journal", book.FindVoucherType(v.TypeId)!.Name);
            Assert.Single(book.VoucherEditLog, e => e.Verb == VoucherEditVerb.ConvertMemorandum && e.VoucherId == memoId);
            return v;
        }
        finally { Cleanup(w, dir); }
    }

    [AvaloniaFact]
    public void An_edited_bank_instrument_number_is_carried_onto_the_converted_voucher()
    {
        var v = CarriedOntoTheConversion("Kc Verifier Bank Edit", Shape.Bank,
            e => Line(e, "HDFC Current").InstrumentNumber = "CHQ-999");
        Assert.Equal("CHQ-999", v.Lines.Single(l => l.BankAllocation is not null).BankAllocation!.InstrumentNumber);
    }

    [AvaloniaFact]
    public void An_edited_cost_centre_is_carried_onto_the_converted_voucher()
    {
        var v = CarriedOntoTheConversion("Kc Verifier Cost Edit", Shape.Cost, e =>
        {
            var row = Line(e, "Office Rent").CostAllocations.Single(r => r.IsComplete);
            row.SelectedCentre = row.Centres.Single(c => c.Name == "South");
        });
        var alloc = v.Lines.Single(l => l.HasCostAllocations).CostAllocations.Single();
        Assert.Equal(Amount, alloc.Amount.Amount);
        Assert.Equal(alloc.CentreId, SouthCentreIdOf(v));
    }

    /// <summary>The "South" centre's id on the book the converted voucher was read from (ids survive the reload).</summary>
    private static Guid SouthCentreIdOf(Voucher converted) =>
        _lastReloaded!.CostCentres.Single(c => c.Name == "South").Id;

    [ThreadStatic] private static Company? _lastReloaded;

    /// <summary>100 USD at 83.1235 snaps to the same 8,312.35 as at 83.123457, so ledger, side and amount all still
    /// match — only the forex detail differs, and the converted voucher carries the edited rate.</summary>
    [AvaloniaFact]
    public void An_edited_forex_rate_that_keeps_the_base_amount_is_carried_onto_the_converted_voucher()
    {
        var v = CarriedOntoTheConversion("Kc Verifier Forex Edit", Shape.Forex, e =>
        {
            var line = Line(e, "US Supplier");
            line.ForexRateText = "83.1235";
            Assert.Equal(Amount, line.ParsedAmount);
        });
        Assert.Equal(83.1235m, v.Lines.Single(l => l.Forex is not null).Forex!.Rate);
    }

    [AvaloniaFact]
    public void An_edited_bill_reference_is_carried_onto_the_converted_voucher()
    {
        var v = CarriedOntoTheConversion("Kc Verifier Bill Edit", Shape.Bill,
            e => Line(e, "Landlord").BillAllocations[1].Name = "RENT-Z");
        Assert.Equal(new[] { "RENT-A", "RENT-Z" },
            v.Lines.Single(l => l.HasBillAllocations).BillAllocations.Select(a => a.Name));
    }

    /// <summary>No false refusal: each UNTOUCHED shape converts to a Journal by F7 / Ctrl+A / Y and the converted
    /// voucher on the reloaded book carries the memo's own detail; the Balance Sheet balances.</summary>
    [AvaloniaTheory]
    [InlineData(Shape.Bank)]
    [InlineData(Shape.Cost)]
    [InlineData(Shape.Forex)]
    [InlineData(Shape.Bill)]
    public void An_untouched_memo_of_each_detail_shape_converts_and_keeps_its_detail(Shape shape)
    {
        var name = "Kc Verifier Untouched " + shape;
        var dir = NewDir();
        MainWindow? w = null;
        try
        {
            var memoId = Seed(dir, name, shape, drNarration: "dr note");
            (w, var vm) = OpenMemoAlteration(dir, name, memoId);
            Key(w, PhysicalKey.F7);
            Key(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.True(vm.IsAcceptPromptOpen, "false refusal: " + vm.Notice);
            Assert.Contains("for 8,312.35", vm.AcceptPromptText);
            Key(w, PhysicalKey.Y);
            w.Close();
            w = null;
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

            var book = Reload(dir, name);
            Assert.Null(book.FindVoucher(memoId));
            var v = Assert.Single(book.Vouchers);
            Assert.Equal("Journal", book.FindVoucherType(v.TypeId)!.Name);
            Assert.Equal("dr note", v.Lines.Single(l => l.Side == DrCr.Debit).Narration);
            Assert.Single(book.VoucherEditLog, e => e.Verb == VoucherEditVerb.ConvertMemorandum && e.VoucherId == memoId);
            Assert.True(BalanceSheet.Build(book, book.BooksBeginFrom.AddYears(1).AddDays(-1)).Balanced);
            switch (shape)
            {
                case Shape.Bank:
                    var bank = v.Lines.Single(l => l.BankAllocation is not null).BankAllocation!;
                    Assert.Equal("CHQ-001", bank.InstrumentNumber);
                    Assert.Equal(book.BooksBeginFrom.AddDays(12), bank.InstrumentDate);
                    break;
                case Shape.Cost:
                    var alloc = v.Lines.Single(l => l.HasCostAllocations).CostAllocations.Single();
                    Assert.Equal("North", book.CostCentres.Single(c => c.Id == alloc.CentreId).Name);
                    Assert.Equal(Amount, alloc.Amount.Amount);
                    break;
                case Shape.Forex:
                    var fx = v.Lines.Single(l => l.Forex is not null).Forex!;
                    Assert.Equal(83.123457m, fx.Rate);
                    Assert.Equal(100m, fx.ForexAmount.Amount);
                    break;
                case Shape.Bill:
                    var bills = v.Lines.Single(l => l.HasBillAllocations).BillAllocations;
                    Assert.Equal(new[] { "RENT-A", "RENT-B" }, bills.Select(a => a.Name));
                    Assert.Equal(book.BooksBeginFrom.AddDays(42), bills[0].DueDate);
                    break;
            }
        }
        finally { Cleanup(w, dir); }
    }

    /// <summary>The re-entered-amount path is not falsely refused by the fingerprint on a cost-applicable ledger
    /// (blank optional cost row on both sides) and keeps the memo's line narration.</summary>
    [AvaloniaFact]
    public void A_reentered_amount_on_a_cost_applicable_plain_memo_converts_and_keeps_the_line_narration()
    {
        const string name = "Kc Verifier Amount";
        var dir = NewDir();
        MainWindow? w = null;
        try
        {
            var memoId = Seed(dir, name, Shape.PlainCostApplicable, drNarration: "keep me");
            (w, var vm) = OpenMemoAlteration(dir, name, memoId);
            Assert.True(Line(vm.VoucherEntry!, "Office Rent").IsCostApplicable);
            foreach (var l in vm.VoucherEntry!.Lines.Where(l => l.IsComplete).ToList()) l.AmountText = "9001.01";
            Pump(w);
            Key(w, PhysicalKey.F7);
            Key(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.True(vm.IsAcceptPromptOpen, "false refusal: " + vm.Notice);
            Assert.Contains("for 9,001.01", vm.AcceptPromptText);
            Key(w, PhysicalKey.Y);
            w.Close();
            w = null;
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

            var v = Assert.Single(Reload(dir, name).Vouchers);
            Assert.All(v.Lines, l => Assert.Equal(9001.01m, l.Amount.Amount));
            Assert.All(v.Lines, l => Assert.False(l.HasCostAllocations));
            Assert.Equal("keep me", v.Lines.Single(l => l.Side == DrCr.Debit).Narration);
        }
        finally { Cleanup(w, dir); }
    }

    /// <summary>The header sibling of R1, found by the verifier: Ctrl+T is live on the memo's alteration screen, but
    /// <c>LedgerService.ConvertToRegular</c> always posts <c>postDated: false</c>, so the mark was dropped without a word
    /// (measured before the fix: the prompt rose and the reloaded book held a Journal with PostDated false).
    /// <para>Wave 18 nb (IV-548): the conversion now posts the screen, so the mark is CARRIED onto the converted
    /// Journal instead of being refused. Mutation N2 (post <c>postDated: false</c> on a conversion) reddens it.</para></summary>
    [AvaloniaFact]
    public void Ctrl_T_on_the_memo_alteration_screen_is_carried_onto_the_converted_voucher()
    {
        const string name = "Kc Verifier Ctrl T";
        var dir = NewDir();
        MainWindow? w = null;
        try
        {
            var memoId = Seed(dir, name, Shape.Plain);
            (w, var vm) = OpenMemoAlteration(dir, name, memoId);
            Key(w, PhysicalKey.T, RawInputModifiers.Control);
            Assert.True(vm.VoucherEntry!.IsPostDated);
            Key(w, PhysicalKey.F7);
            Key(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.True(vm.IsAcceptPromptOpen, vm.Notice);
            Key(w, PhysicalKey.Y);
            w.Close();
            w = null;
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

            var book = Reload(dir, name);
            Assert.Null(book.FindVoucher(memoId));
            var v = Assert.Single(book.Vouchers);
            Assert.Equal("Journal", book.FindVoucherType(v.TypeId)!.Name);
            Assert.True(v.PostDated);
            Assert.Single(book.VoucherEditLog, e => e.Verb == VoucherEditVerb.ConvertMemorandum);
        }
        finally { Cleanup(w, dir); }
    }

    /// <summary>Ctrl+T pressed twice leaves the mark clear, and the conversion posts an un-marked Journal.</summary>
    [AvaloniaFact]
    public void Ctrl_T_pressed_twice_converts_normally()
    {
        const string name = "Kc Verifier Ctrl T Twice";
        var dir = NewDir();
        MainWindow? w = null;
        try
        {
            var memoId = Seed(dir, name, Shape.Plain);
            (w, var vm) = OpenMemoAlteration(dir, name, memoId);
            Key(w, PhysicalKey.T, RawInputModifiers.Control);
            Key(w, PhysicalKey.F7);
            Key(w, PhysicalKey.T, RawInputModifiers.Control);
            Assert.False(vm.VoucherEntry!.IsPostDated);
            Key(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.True(vm.IsAcceptPromptOpen, vm.Notice);
            Key(w, PhysicalKey.Y);
            w.Close();
            w = null;
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

            var book = Reload(dir, name);
            Assert.Null(book.FindVoucher(memoId));
            var v = Assert.Single(book.Vouchers);
            Assert.Equal("Journal", book.FindVoucherType(v.TypeId)!.Name);
            Assert.False(v.PostDated);
            Assert.Equal(Amount, v.TotalDebit.Amount);
        }
        finally { Cleanup(w, dir); }
    }
}
