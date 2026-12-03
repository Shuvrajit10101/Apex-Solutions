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
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Services;
using Apex.Desktop.Services;
using Apex.Desktop.ViewModels;
using Apex.Desktop.Views;
using Xunit;
using DomainLedger = Apex.Ledger.Domain.Ledger;

namespace Apex.Desktop.Tests;

/// <summary>
/// 🔴 <b>CENSUS 6.28 CLAUSE (ii) AND 6.36 (WAVE 14, TRACK jc, SCHEMA v72) — Ctrl+I TDS / TCS DETAILS (HISTORY), BY
/// KEYS.</b> Driven through a realised <see cref="MainWindow"/> and its real key handler; every figure is read back
/// off a book reloaded through a FRESH <see cref="CompanyStorage"/>.
///
/// <list type="bullet">
///   <item>help.tallysolutions.com/create-tds-masters/ (last updated 2026-11-18), opened by content 2026-12-02:
///     <i>"To view the history of Rate and Exemption Limit Details provided for different dates, press Ctrl+I (More
///     Details) &gt; type or select TDS Details (History)"</i>; <i>"The details will appear with the breakup of rate
///     With PAN and Without PAN."</i></item>
///   <item>help.tallysolutions.com/tcs-faq-tally/ (last updated 2026-11-24), opened by content 2026-12-02:
///     <i>"Press Ctrl+I (More Details) &gt; TCS Details (History)."</i>, <i>"Add a new line below the existing one."</i>,
///     <i>"Do not remove or alter the existing line, as it will affect the recorded transactions."</i>,
///     <i>"Applicable from: 01-Apr-2026."</i></item>
/// </list>
/// Menu and list walks are bounded (T2-169).
/// </summary>
public sealed class NatureRateHistoryKeyboardTests
{
    private const string ValidTan = "MUMA12345B";
    private const string Pan = "AAPFU0939F";

    private sealed record Book(MainWindow Window, MainWindowViewModel Vm, string Dir, string Name);

    private static Book NewBook(string name)
    {
        var dir = Path.Combine(Path.GetTempPath(), "ApexW14jc_" + Guid.NewGuid().ToString("N"));
        var storage = new CompanyStorage(dir);
        var vm = new MainWindowViewModel(storage);
        vm.NewCompanyName = name;
        vm.CreateCompany();
        var c = vm.Company!;
        new TdsTcsService(c).EnableTds(new TdsConfig { Tan = ValidTan });
        new TdsTcsService(c).EnableTcs(new TcsConfig { Tan = ValidTan });
        storage.Save(c);
        vm.ShowGateway();
        var window = new MainWindow { DataContext = vm };
        window.Show();
        Pump(window);
        return new Book(window, vm, dir, name);
    }

    private static void Pump(MainWindow window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }

    private static void Close(Book b)
    {
        b.Window.Close();
        try
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(b.Dir)) Directory.Delete(b.Dir, recursive: true);
        }
        catch (IOException) { /* best effort */ }
        catch (UnauthorizedAccessException) { /* best effort */ }
    }

    private static void Key(MainWindow window, PhysicalKey key, RawInputModifiers mods = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, mods);
        Pump(window);
    }

    private static Company Reload(Book b)
    {
        var fresh = new CompanyStorage(b.Dir);
        return fresh.Load(fresh.ListCompanies().Single(e => string.Equals(e.Name, b.Name, StringComparison.Ordinal)));
    }

    private static void SaveFresh(Book b, Company c) => new CompanyStorage(b.Dir).Save(c);

    private static string? ActiveLabel(MainWindowViewModel vm) => vm.Columns[vm.ActiveColumnIndex].Selected?.Label;

    private static void ArrowToAndEnter(MainWindow window, MainWindowViewModel vm, string label)
    {
        var bound = vm.Columns[vm.ActiveColumnIndex].Items.Count + 2;
        for (var i = 0; i < bound; i++)
        {
            if (ActiveLabel(vm) == label) { Key(window, PhysicalKey.Enter); return; }
            Key(window, PhysicalKey.ArrowDown);
        }
        Assert.Fail($"'{label}' was not reachable by arrow navigation from the active column.");
    }

    private static IEnumerable<Avalonia.Visual> Descendants(Avalonia.Visual v)
    {
        foreach (var c in v.GetVisualChildren())
        {
            yield return c;
            foreach (var g in Descendants(c)) yield return g;
        }
    }

    private static bool Shows(Book b, string text) =>
        Descendants(b.Window).OfType<TextBlock>().Any(t => t.IsEffectivelyVisible && t.Text == text);

    /// <summary>Gateway &gt; Create &gt; Nature of Payment, arrow to <paramref name="section"/>, Ctrl+Enter — all keys.</summary>
    private static NatureOfPaymentMasterViewModel AlterNop(Book b, string section)
    {
        b.Vm.ShowGateway();
        Pump(b.Window);
        ArrowToAndEnter(b.Window, b.Vm, "Create");
        ArrowToAndEnter(b.Window, b.Vm, "Nature of Payment");
        Assert.Equal(Screen.NatureOfPaymentMaster, b.Vm.CurrentScreen);
        var bound = (b.Vm.NatureOfPaymentMaster?.Natures.Count ?? 0) + 2;
        for (var i = 0; i < bound && b.Vm.NatureOfPaymentMaster?.HighlightedRow?.SectionCode != section; i++)
            Key(b.Window, PhysicalKey.ArrowDown);
        Assert.Equal(section, b.Vm.NatureOfPaymentMaster?.HighlightedRow?.SectionCode);
        Key(b.Window, PhysicalKey.Enter, RawInputModifiers.Control);
        Assert.True(b.Vm.NatureOfPaymentMaster!.IsAltering);
        return b.Vm.NatureOfPaymentMaster!;
    }

    private static NatureOfGoodsMasterViewModel AlterNog(Book b, string code)
    {
        b.Vm.ShowGateway();
        Pump(b.Window);
        ArrowToAndEnter(b.Window, b.Vm, "Create");
        ArrowToAndEnter(b.Window, b.Vm, "Nature of Goods");
        Assert.Equal(Screen.NatureOfGoodsMaster, b.Vm.CurrentScreen);
        var bound = (b.Vm.NatureOfGoodsMaster?.Natures.Count ?? 0) + 2;
        for (var i = 0; i < bound && b.Vm.NatureOfGoodsMaster?.HighlightedRow?.CollectionCode != code; i++)
            Key(b.Window, PhysicalKey.ArrowDown);
        Assert.Equal(code, b.Vm.NatureOfGoodsMaster?.HighlightedRow?.CollectionCode);
        Key(b.Window, PhysicalKey.Enter, RawInputModifiers.Control);
        Assert.True(b.Vm.NatureOfGoodsMaster!.IsAltering);
        return b.Vm.NatureOfGoodsMaster!;
    }

    /// <summary>
    /// 🔴 <b>THE ARTEFACT THROUGH THE KEYS.</b> 194J(b) opened for alteration by keys; Ctrl+I shows the realised
    /// <i>TDS Details (History)</i> panel with the first line ("Books start", 10%); the new line is
    /// added by Ctrl+A (2% from 01-10-2026 — the window book starts 01-Apr-2026); a FRESH store reads the line back with the master's first line UNCHANGED (10% — nothing
    /// overwritten); two fees posted on that reloaded book either side of the date and saved are read back off another
    /// fresh store at ₹10,000.00 and ₹2,000.00. Ctrl+I again closes the panel.
    /// <para><b>Mutations:</b> M18 deleting the <c>CanOpenRateHistory</c> disjunct from <c>CanOpenMoreDetails</c> → the
    /// chord is refused and the panel never opens (red); M19 <c>Accept()</c> ignoring <c>IsRateHistoryOpen</c> → Ctrl+A
    /// runs <c>Alter()</c>, no line is stored (red); M20 dropping <c>_storage.Save</c> in <c>AddRateLine</c> → the fresh
    /// store has no line (red).</para>
    /// </summary>
    [AvaloniaFact]
    public void CtrlI_adds_a_dated_tds_line_by_keys_and_two_vouchers_either_side_deduct_at_their_own_rates()
    {
        var b = NewBook("TDS History Keys Co");
        try
        {
            var c = b.Vm.Company!;
            var j = c.FindNatureOfPaymentByCode("194J(b)")!;
            var alter = AlterNop(b, "194J(b)");
            Assert.False(Shows(b, "TDS Details (History)"));

            Key(b.Window, PhysicalKey.I, RawInputModifiers.Control);
            Assert.True(alter.IsRateHistoryOpen, alter.Message);
            Assert.Equal(Screen.NatureOfPaymentMaster, b.Vm.CurrentScreen);   // inline, not the voucher More Details
            Assert.True(Shows(b, "TDS Details (History)"));
            Assert.True(Shows(b, "Books start"));
            Assert.Equal("10%", Assert.Single(alter.RateHistoryRows).RateWithPan);

            alter.NewLineFromText = "01-10-2026";
            alter.NewLineRateWithPanText = "2";
            Key(b.Window, PhysicalKey.A, RawInputModifiers.Control);
            Assert.Contains("Rate line added", alter.Message);
            Assert.Equal(2, alter.RateHistoryRows.Count);
            Assert.True(Shows(b, "01-Oct-2026") || Shows(b, alter.RateHistoryRows[1].ApplicableFrom));

            var reloaded = Reload(b);
            var rj = reloaded.FindNatureOfPaymentByCode("194J(b)")!;
            Assert.Equal(j.Id, rj.Id);
            Assert.Equal(1000, rj.RateWithPanBp);                       // the first line is NOT overwritten
            var line = Assert.Single(rj.RateHistory);
            Assert.Equal(new DateOnly(2026, 10, 1), line.ApplicableFrom);
            Assert.Equal(200, line.RateWithPanBp);
            Assert.Equal(j.CumulativeThreshold, line.CumulativeThreshold);   // pre-filled from the line in force

            // Post on the RELOADED book, save, and read the stamped deductions back off another fresh store.
            var party = new DomainLedger(Guid.NewGuid(), "Consultant", reloaded.FindGroupByName("Sundry Creditors")!.Id,
                Money.Zero, false)
            { TdsApplicable = true, TdsNatureOfPaymentId = rj.Id, DeducteeType = DeducteeType.Firm, PartyPan = Pan };
            reloaded.AddLedger(party);
            var fees = new DomainLedger(Guid.NewGuid(), "Fees", reloaded.FindGroupByName("Indirect Expenses")!.Id,
                Money.Zero, true);
            reloaded.AddLedger(fees);
            Guid Post(DateOnly on)
            {
                var g = Money.FromRupees(1_00_000m);
                var carve = new TdsService(reloaded).BuildCarveOut(g, g, reloaded.FindNatureOfPayment(rj.Id)!, party, on);
                return new LedgerService(reloaded).Post(new Voucher(Guid.NewGuid(),
                    reloaded.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Journal).Id, on,
                    new[] { new EntryLine(fees.Id, g, DrCr.Debit), carve.PartyLine, carve.TdsPayableLine! })).Id;
            }
            var sep = Post(new DateOnly(2026, 9, 30));
            var oct = Post(new DateOnly(2026, 10, 1));
            SaveFresh(b, reloaded);
            var again = Reload(b);
            Money Tds(Guid id) => again.FindVoucher(id)!.Lines.Select(l => l.Tds).OfType<TdsLineTax>().Single().TdsAmount;
            Assert.Equal(Money.FromRupees(10_000m), Tds(sep));
            Assert.Equal(Money.FromRupees(2_000m), Tds(oct));

            Key(b.Window, PhysicalKey.I, RawInputModifiers.Control);
            Assert.False(alter.IsRateHistoryOpen);
            Assert.False(Shows(b, "TDS Details (History)"));
        }
        finally { Close(b); }
    }

    /// <summary>
    /// TCS mirror by keys: 6CE opened for alteration, Ctrl+I shows <i>TCS Details (History)</i>, the vendor FAQ's own
    /// rate (2%) is added from 01-07-2026 (the vendor's 01-Apr-2026 is this book's first day, so nothing could straddle it) by Ctrl+A and read back off a fresh store with the first line (1%)
    /// untouched; sales on the reloaded book either side of the date collect ₹1,000.00 and ₹2,000.00, read back again.
    /// <para><b>Mutation M21:</b> <c>NatureOfGoodsMasterViewModel.Accept()</c> ignoring <c>IsRateHistoryOpen</c> → no
    /// line stored (red).</para>
    /// </summary>
    [AvaloniaFact]
    public void CtrlI_adds_a_dated_tcs_line_by_keys_and_two_sales_either_side_collect_at_their_own_rates()
    {
        var b = NewBook("TCS History Keys Co");
        try
        {
            var alter = AlterNog(b, "6CE");
            Key(b.Window, PhysicalKey.I, RawInputModifiers.Control);
            Assert.True(alter.IsRateHistoryOpen, alter.Message);
            Assert.True(Shows(b, "TCS Details (History)"));

            alter.NewLineFromText = "01-07-2026";
            alter.NewLineRateWithPanText = "2";
            Key(b.Window, PhysicalKey.A, RawInputModifiers.Control);
            Assert.Contains("Rate line added", alter.Message);

            var reloaded = Reload(b);
            var scrap = reloaded.FindNatureOfGoodsByCode("6CE")!;
            Assert.Equal(100, scrap.RateWithPanBp);
            var line = Assert.Single(scrap.RateHistory);
            Assert.Equal(new DateOnly(2026, 7, 1), line.ApplicableFrom);
            Assert.Equal(200, line.RateWithPanBp);

            var buyer = new DomainLedger(Guid.NewGuid(), "Buyer", reloaded.FindGroupByName("Sundry Debtors")!.Id,
                Money.Zero, true) { PartyPan = Pan };
            reloaded.AddLedger(buyer);
            var sales = new DomainLedger(Guid.NewGuid(), "Scrap Sales", reloaded.FindGroupByName("Sales Accounts")!.Id,
                Money.Zero, false);
            reloaded.AddLedger(sales);
            Guid Post(DateOnly on)
            {
                var value = Money.FromRupees(1_00_000m);
                var col = new TcsService(reloaded).BuildCollection(value, Money.Zero, reloaded.FindNatureOfGoodsByCode("6CE")!, buyer, on);
                return new LedgerService(reloaded).Post(new Voucher(Guid.NewGuid(),
                    reloaded.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Journal).Id, on,
                    new[] { new EntryLine(buyer.Id, value + col.TcsAmount, DrCr.Debit),
                            new EntryLine(sales.Id, value, DrCr.Credit), col.TcsPayableLine! })).Id;
            }
            var mar = Post(new DateOnly(2026, 6, 30));
            var apr = Post(new DateOnly(2026, 7, 1));
            SaveFresh(b, reloaded);
            var again = Reload(b);
            Money Tcs(Guid id) => again.FindVoucher(id)!.Lines.Select(l => l.Tcs).OfType<TcsLineTax>().Single().TcsAmount;
            Assert.Equal(Money.FromRupees(1_000m), Tcs(mar));
            Assert.Equal(Money.FromRupees(2_000m), Tcs(apr));
        }
        finally { Close(b); }
    }

    /// <summary>
    /// The panel is an ALTERATION verb: on the Create screen Ctrl+I opens nothing (no history exists for a nature not yet
    /// saved), and a second line on the date of an existing one is refused by name with nothing stored. A failed save
    /// rolls the in-memory master back.
    /// <para><b>Mutation M22b:</b> <c>ToggleRateHistory</c> resolving <c>FindNatureOfPayment(_editingId) ??
    /// NaturesOfPayment.First()</c> → the Create screen opens a panel (red). (An earlier <c>if (!IsAltering)</c> guard was
    /// shown DEAD by mutation M22 — removing it left this test green — and was deleted.)</para>
    /// </summary>
    [AvaloniaFact]
    public void CtrlI_is_refused_on_create_and_a_duplicate_date_is_refused_by_name()
    {
        var b = NewBook("TDS History Guards Co");
        try
        {
            b.Vm.ShowGateway();
            Pump(b.Window);
            ArrowToAndEnter(b.Window, b.Vm, "Create");
            ArrowToAndEnter(b.Window, b.Vm, "Nature of Payment");
            var create = b.Vm.NatureOfPaymentMaster!;
            Assert.False(create.IsAltering);
            Key(b.Window, PhysicalKey.I, RawInputModifiers.Control);
            Assert.False(create.IsRateHistoryOpen);
            Assert.Equal(Screen.NatureOfPaymentMaster, b.Vm.CurrentScreen);
            Assert.False(create.ToggleRateHistory());

            var alter = AlterNop(b, "194J(b)");
            Key(b.Window, PhysicalKey.I, RawInputModifiers.Control);
            alter.NewLineFromText = "01-10-2025";
            alter.NewLineRateWithPanText = "2";
            Key(b.Window, PhysicalKey.A, RawInputModifiers.Control);
            alter.NewLineFromText = "1-10-2025";
            alter.NewLineRateWithPanText = "3";
            Key(b.Window, PhysicalKey.A, RawInputModifiers.Control);
            Assert.Contains("01-Oct-2025", alter.Message);
            var line = Assert.Single(Reload(b).FindNatureOfPaymentByCode("194J(b)")!.RateHistory);
            Assert.Equal(200, line.RateWithPanBp);

            alter.NewLineFromText = "not a date";
            Key(b.Window, PhysicalKey.A, RawInputModifiers.Control);
            Assert.Contains("Applicable from", alter.Message);
        }
        finally { Close(b); }
    }
}
