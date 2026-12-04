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
/// Wave 14 review of track jd (census 4.17 clause 1) — <b>the convert chooser must never let Y run one verb under a
/// question that names another.</b> Measured on the builder's head: with the chooser up, Tab moved focus off the
/// amount box onto the register row behind it; Alt+X raised "Cancel Memorandum …? (Y/N)" with the chooser still
/// up; the chooser's Enter then replaced the prompt TEXT with "Convert … (Y/N)" while the cancellation stayed
/// ARMED, and Y cancelled the memo. Fixed by closing the chooser whenever any confirmation is raised
/// (<c>MainWindowViewModel.OnIsAcceptPromptOpenChanged</c>).
/// <para>Mutation: emptying that partial method's body reddens this test (the chooser is still open after Alt+X,
/// and the prompt read at Y says "Convert" while the memo is cancelled).</para>
/// </summary>
public sealed class MemorandumConvertChooserPromptCollisionTests
{
    private static void Pump(Window window)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    private static void Key(Window window, PhysicalKey key, RawInputModifiers mods = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, mods);
        Pump(window);
        window.KeyReleaseQwerty(key, mods);
        Pump(window);
    }

    [AvaloniaFact]
    public void A_cancel_raised_behind_the_chooser_closes_it_so_Y_never_runs_under_a_Convert_question()
    {
        const string name = "Memo Prompt Collision Co";
        var dir = Path.Combine(Path.GetTempPath(), "ApexMemoCollision_" + Guid.NewGuid().ToString("N"));
        MainWindow? window = null;
        try
        {
            // A book on disk with one memorandum (Dr Courier Charges / Cr Cash Float, 1,000.01).
            Guid memoId;
            {
                var storage = new CompanyStorage(dir);
                var seed = new MainWindowViewModel(storage);
                seed.NewCompanyName = name;
                seed.CreateCompany();
                var c = seed.Company!;
                var courier = new Apex.Ledger.Domain.Ledger(Guid.NewGuid(), "Courier Charges",
                    c.FindGroupByName("Indirect Expenses")!.Id, Money.Zero, openingIsDebit: true);
                var cash = new Apex.Ledger.Domain.Ledger(Guid.NewGuid(), "Cash Float",
                    c.FindGroupByName("Cash-in-Hand")!.Id, Money.Zero, openingIsDebit: true);
                c.AddLedger(courier);
                c.AddLedger(cash);
                memoId = new LedgerService(c).Post(new Voucher(Guid.NewGuid(),
                    c.FindVoucherTypeByName("Memorandum")!.Id, c.BooksBeginFrom, new List<EntryLine>
                    {
                        new(courier.Id, Money.FromRupees(1000.01m), DrCr.Debit),
                        new(cash.Id, Money.FromRupees(1000.01m), DrCr.Credit),
                    })).Id;
                storage.Save(c);
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            }

            var vm = new MainWindowViewModel(new CompanyStorage(dir));
            window = new MainWindow { DataContext = vm, Width = 1920, Height = 1080 };
            window.Show();
            vm.ShowCompanySelect();
            Pump(window);
            vm.Menu.Single(m => m.Label == name).Activate();
            Pump(window);
            Fixtures.MemorandumRegisterNav.OpenOnMonthList(vm, window, vm.Company!.BooksBeginFrom);
            vm.Reports!.SelectedRow = vm.Reports.Rows.Single(r => r.DrillVoucherId == memoId);
            Pump(window);

            Key(window, PhysicalKey.C);
            Assert.True(vm.IsConvertMemorandumOpen);

            // Focus leaves the amount box for the register row behind the overlay, and Alt+X is live there.
            Key(window, PhysicalKey.Tab);
            Assert.IsNotType<TextBox>(window.FocusManager?.GetFocusedElement());
            Key(window, PhysicalKey.X, RawInputModifiers.Alt);
            Assert.True(vm.IsAcceptPromptOpen);
            Assert.StartsWith("Cancel ", vm.AcceptPromptText);
            Assert.False(vm.IsConvertMemorandumOpen, "A question raised over the register must close the stale chooser.");

            // Whatever Enter does now, the question on screen when Y lands must name the verb Y performs.
            Key(window, PhysicalKey.Enter);
            var questionAtY = vm.AcceptPromptText;
            var promptOpenAtY = vm.IsAcceptPromptOpen;
            Key(window, PhysicalKey.Y);

            var memo = vm.Company!.FindVoucher(memoId);
            if (memo is { Cancelled: true })
            {
                Assert.True(promptOpenAtY);
                Assert.StartsWith("Cancel ", questionAtY);
            }
            Assert.Empty(vm.Company.VoucherEditLog.Where(e => e.Verb == VoucherEditVerb.ConvertMemorandum));
            Assert.DoesNotContain(vm.Company.Vouchers, v => v.Id != memoId);
        }
        finally
        {
            window?.Close();
            try
            {
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
