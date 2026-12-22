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
using Apex.Ledger.Services;
using Xunit;

namespace Apex.Desktop.Tests;

/// <summary>
/// Wave 18 nb REVIEW finding R1 (census 4.17, <c>T2-215</c>, IV-548). After a voucher-type key the memo's alteration
/// screen is the target type's entry screen and Y posts a FRESH voucher (<c>PostAndSave</c> passes no
/// <c>asPostedBefore</c>, so the whole book counts toward the §194J(b) aggregate). The withholding panel still projected
/// "as posted before the memo" (it read <c>IsAltering</c>), so a voucher to the same deductee dated before the memo but
/// entered after it was left out: the panel said "below threshold — no TDS, full 30,000.03 payable" and Y posted
/// 3,000.00 withheld, the party credited 27,000.03. Panel and accept must state the same thing (ER-4).
/// <para>Mutation: restore <c>IsAltering</c> in <c>AlterationProjectionMarker</c> — this test reddens at the panel.</para>
/// </summary>
public sealed class NbReviewConversionTdsPanelTests
{
    private static void Pump(Window w) { w.UpdateLayout(); Dispatcher.UIThread.RunJobs(); w.UpdateLayout(); }
    private static void Key(Window w, PhysicalKey k, RawInputModifiers m = RawInputModifiers.None)
    { w.KeyPressQwerty(k, m); Pump(w); }
    private static void TypeText(Window w, string text) { foreach (var ch in text) { w.KeyTextInput(ch.ToString()); Pump(w); } }

    private static Company Reload(string dir, string name)
    {
        var s = new CompanyStorage(dir);
        return s.Load(s.ListCompanies().Single(e => e.Name == name));
    }

    [AvaloniaFact]
    public void The_withholding_panel_on_the_conversion_screen_states_what_Y_posts()
    {
        const string name = "Nb Review Tds Panel Co";
        var dir = Path.Combine(Path.GetTempPath(), "ApexNbRevTds_" + Guid.NewGuid().ToString("N"));
        MainWindow? w = null;
        try
        {
            var storage = new CompanyStorage(dir);
            var setup = new MainWindowViewModel(storage) { NewCompanyName = name };
            setup.CreateCompany();
            var c = setup.Company!;
            new TdsTcsService(c).EnableTds(new TdsConfig { Tan = "MUMA12345B" });
            var nop = c.FindNatureOfPaymentByCode("194J(b)")!;
            var fees = new Apex.Ledger.Domain.Ledger(Guid.NewGuid(), "Professional Fees",
                c.FindGroupByName("Indirect Expenses")!.Id, Money.Zero, true)
            { TdsApplicable = true, TdsNatureOfPaymentId = nop.Id };
            c.AddLedger(fees);
            var vendor = new Apex.Ledger.Domain.Ledger(Guid.NewGuid(), "Acme Consultants",
                c.FindGroupByName("Sundry Creditors")!.Id, Money.Zero, false)
            { DeducteeType = DeducteeType.Firm, PartyPan = "AAPFU0939F" };
            c.AddLedger(vendor);
            var svc = new LedgerService(c);

            // The memo is entered FIRST (day 40, 30,000.03; a memorandum withholds nothing) ...
            var memo = svc.Post(new Voucher(Guid.NewGuid(), c.FindVoucherTypeByName("Memorandum")!.Id,
                c.BooksBeginFrom.AddDays(40), new List<EntryLine>
                {
                    new(fees.Id, new Money(30000.03m), DrCr.Debit),
                    new(vendor.Id, new Money(30000.03m), DrCr.Credit),
                }, narration: "Retainer, provisional"));
            // ... then a real Journal to the same deductee, DATED BEFORE it (day 39), 25,000.00 assessed below threshold.
            var carve = new TdsService(c).BuildCarveOut(new Money(25000m), new Money(25000m), nop, vendor,
                c.BooksBeginFrom.AddDays(39));
            Assert.False(carve.Applies);
            svc.Post(new Voucher(Guid.NewGuid(), c.FindVoucherTypeByName("Journal")!.Id, c.BooksBeginFrom.AddDays(39),
                new List<EntryLine> { new(fees.Id, new Money(25000m), DrCr.Debit), carve.PartyLine }));
            storage.Save(c);
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

            var vm = new MainWindowViewModel(new CompanyStorage(dir));
            w = new MainWindow { DataContext = vm, Width = 1920, Height = 1080 };
            w.Show();
            vm.ShowCompanySelect(); Pump(w);
            vm.Menu.Single(m => m.Label == name).Activate(); Pump(w);
            Key(w, PhysicalKey.G, RawInputModifiers.Alt);
            TypeText(w, "Memorandum Register");
            Key(w, PhysicalKey.Enter);
            for (var i = 0; i < 20 && vm.Reports!.SelectedRow is not { DrillPeriod: not null, Secondary: "1 memorandum" }; i++)
                Key(w, PhysicalKey.ArrowDown);
            Key(w, PhysicalKey.Enter);
            for (var i = 0; i < 5 && vm.Reports!.SelectedRow?.DrillVoucherId != memo.Id; i++) Key(w, PhysicalKey.ArrowDown);
            Key(w, PhysicalKey.Enter);
            Assert.Equal(memo.Id, vm.VoucherEntry!.AlteringVoucherId);

            Key(w, PhysicalKey.F7);
            var e = vm.VoucherEntry!;
            Assert.Equal("Journal", e.Type.Name);
            Assert.True(e.ShowTdsPanel);
            // 25,000.00 + 30,000.03 crosses the 50,000 aggregate: the panel must say so before the operator accepts.
            Assert.Contains("withheld", e.TdsSummary);                    // the mutation reddens here
            Assert.Equal("3,000.00", e.TdsAmountText);
            Assert.Equal("27,000.03", e.TdsNetPayableText);

            Key(w, PhysicalKey.A, RawInputModifiers.Control);
            Assert.True(vm.IsAcceptPromptOpen, vm.Notice);
            Key(w, PhysicalKey.Y);
            w.Close(); w = null;
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

            var book = Reload(dir, name);
            Assert.Null(book.FindVoucher(memo.Id));
            var j = book.Vouchers.Single(v => v.Lines.Any(l => l.LedgerId == fees.Id && l.Amount.Amount == 30000.03m));
            Assert.Equal(3, j.Lines.Count);
            Assert.Equal(27000.03m, j.Lines.Single(l => l.LedgerId == vendor.Id).Amount.Amount);
            Assert.Equal(3000.00m, j.Lines.Single(l => l.LedgerId != vendor.Id && l.LedgerId != fees.Id).Amount.Amount);
        }
        finally
        {
            w?.Close();
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
