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
using Apex.Ledger.Reports;
using Apex.Ledger.Services;
using Apex.Desktop.Services;
using Apex.Desktop.ViewModels;
using Apex.Desktop.Views;
using Xunit;
using DomainLedger = Apex.Ledger.Domain.Ledger;

namespace Apex.Desktop.Tests;

/// <summary>
/// 🔴 <b>T2-188, T2-187 AND T2-186 (4) (WAVE 15, TRACK kb, SCHEMA v73) — BY KEYS, ON A REALISED WINDOW, READ BACK OFF A
/// FRESH STORE.</b>
/// <list type="bullet">
///   <item>help.tallysolutions.com/create-tds-masters/ (last updated 2026-11-18), opened by content 2026-12-03:
///     <i>"Press F12 (Configure)."</i>; <i>"Set Allow transporter category to Yes, to capture the value of transaction
///     recorded with party having PAN, under Exempt in lieu of PAN available in Form 26Q."</i>; <i>"To view the history
///     of Rate and Exemption Limit Details provided for different dates, press Ctrl+I (More Details)"</i>.</item>
///   <item>The party's transporter flag is OURS (IV-443): the vendor page does not say how a party is marked.</item>
/// </list>
/// Menu and list walks are bounded (T2-169).
/// </summary>
public sealed class TransporterCategoryKeyboardTests
{
    private const string ValidTan = "MUMA12345B";
    private const string Pan = "AAPFU0939F";
    private const string ContractorsLabel = "194C - Payment to contractors/sub-contractors";

    private sealed record Book(MainWindow Window, MainWindowViewModel Vm, string Dir, string Name);

    private static Book NewBook(string name, bool tcs = false)
    {
        var dir = Path.Combine(Path.GetTempPath(), "ApexW15kb_" + Guid.NewGuid().ToString("N"));
        var storage = new CompanyStorage(dir);
        var vm = new MainWindowViewModel(storage);
        vm.NewCompanyName = name;
        vm.CreateCompany();
        var c = vm.Company!;
        new TdsTcsService(c).EnableTds(new TdsConfig { Tan = ValidTan, DeductorType = DeductorType.Company });
        if (tcs) new TdsTcsService(c).EnableTcs(new TcsConfig { Tan = ValidTan });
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
        window.KeyReleaseQwerty(key, mods);   // a CheckBox toggles on the Space RELEASE
        Pump(window);
    }

    private static Company Reload(Book b)
    {
        var fresh = new CompanyStorage(b.Dir);
        return fresh.Load(fresh.ListCompanies().Single(e => string.Equals(e.Name, b.Name, StringComparison.Ordinal)));
    }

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

    private static T? Named<T>(Book b, string name) where T : Control =>
        Descendants(b.Window).OfType<T>().FirstOrDefault(c => c.Name == name && c.IsEffectivelyVisible);

    private static bool Shows(Book b, string text) =>
        Descendants(b.Window).OfType<TextBlock>().Any(t => t.IsEffectivelyVisible && t.Text == text);

    private static Control? Focused(Book b) => b.Window.FocusManager?.GetFocusedElement() as Control;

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

    // =========================================================================================== T2-188

    /// <summary>
    /// 🔴 <b>F12 &gt; Allow transporter category, BY KEYS.</b> 194C opened for alteration by keys; F12 shows the realised
    /// Configure panel with the caret ON the option; Space sets it; Ctrl+A saves; a FRESH store reads the option back
    /// on the same id with every rate unchanged. F12 again closes the panel.
    /// <para><b>Mutations:</b> K23 deleting the NatureOfPaymentMaster arm of <c>F12Configure</c> → the panel never opens
    /// (red); K24 deleting its disjunct from <c>CanConfigureCurrentScreen</c> → the F12 row is disabled and the key is
    /// inert (red); K25 dropping <c>.WithAllowTransporterCategory(AllowTransporterCategory)</c> in <c>Alter()</c> → the
    /// fresh store reads false (red); K26 dropping <c>RequestNamedFocus("NopAllowTransporterCategory")</c> → the caret
    /// is not on the option and Space does not set it (red).</para>
    /// </summary>
    [AvaloniaFact]
    public void F12_sets_allow_transporter_category_by_keys_and_a_fresh_store_reads_it_back()
    {
        var b = NewBook("Transporter F12 Co");
        try
        {
            var before = b.Vm.Company!.FindNatureOfPaymentByCode("194C")!;
            Assert.False(before.AllowTransporterCategory);
            var alter = AlterNop(b, "194C");
            Assert.False(Shows(b, "Configuration"));

            Key(b.Window, PhysicalKey.F12);
            Assert.True(alter.IsConfigurationOpen, alter.Message);
            Assert.True(Shows(b, "Configuration"));
            var box = Named<CheckBox>(b, "NopAllowTransporterCategory");
            Assert.NotNull(box);
            Assert.Equal("Allow transporter category", box!.Content);
            Assert.Same(box, Focused(b));

            Key(b.Window, PhysicalKey.Space);
            Assert.True(box.IsChecked);
            Assert.True(alter.AllowTransporterCategory);
            Key(b.Window, PhysicalKey.A, RawInputModifiers.Control);
            Assert.Contains("altered", alter.Message);

            var stored = Reload(b).FindNatureOfPaymentByCode("194C")!;
            Assert.Equal(before.Id, stored.Id);
            Assert.True(stored.AllowTransporterCategory);
            Assert.Equal(before.RateWithPanBp, stored.RateWithPanBp);
            Assert.Equal(before.CumulativeThreshold, stored.CumulativeThreshold);

            Key(b.Window, PhysicalKey.F12);
            Assert.False(alter.IsConfigurationOpen);
        }
        finally { Close(b); }
    }

    /// <summary>
    /// 🔴 <b>THE WHOLE PATH, USER-SIDE.</b> The option is set (F12, Space, Ctrl+A); a party ledger is created on the
    /// Ledger master with the realised <i>Transporter</i> box ticked by the keyboard; a ₹2,00,000 freight journal keyed
    /// on the entry screen shows <i>Exempt in lieu of PAN</i> in its TDS panel and posts with nothing deducted; a FRESH
    /// store reads back the party flag, the ₹0 deduction and the stamp; and the Form 26Q page opened over that
    /// RELOADED book shows the realised Exempt-in-lieu-of-PAN block with the transporter's row and no deductee row.
    /// <para><b>Mutations:</b> K27 dropping <c>target.IsTransporter = IsTransporter</c> in the ledger master → the fresh
    /// store reads false and the voucher deducts ₹4,000 (red); K28 deleting the <c>w.ExemptInLieuOfPan</c> branch of
    /// <c>TdsSummary</c> → the panel says "below threshold" (red); K29 deleting the exempt block fill in
    /// <c>Form26QViewModel.Rebuild</c> → the heading is empty and not shown (red).</para>
    /// </summary>
    [AvaloniaFact]
    public void A_transporter_party_keyed_on_the_ledger_master_posts_exempt_and_form_26Q_shows_it_on_a_reloaded_book()
    {
        var b = NewBook("Transporter Path Co");
        try
        {
            var alter = AlterNop(b, "194C");
            Key(b.Window, PhysicalKey.F12);
            Key(b.Window, PhysicalKey.Space);
            Key(b.Window, PhysicalKey.A, RawInputModifiers.Control);
            Assert.True(b.Vm.Company!.FindNatureOfPaymentByCode("194C")!.AllowTransporterCategory, alter.Message);

            // The expense ledger drives applicability and the section (the Tally model the fixtures use).
            var c = b.Vm.Company!;
            var freight = new DomainLedger(Guid.NewGuid(), "Freight Outward", c.FindGroupByName("Indirect Expenses")!.Id, Money.Zero, true)
            {
                TdsApplicable = true, TdsNatureOfPaymentId = c.FindNatureOfPaymentByCode("194C")!.Id,
            };
            c.AddLedger(freight);
            new CompanyStorage(b.Dir).Save(c);

            // Ledger master (Create): a Sundry Creditor with a PAN, Transporter ticked with the KEYBOARD, Ctrl+A.
            b.Vm.ShowLedgerMaster();
            Pump(b.Window);
            var lm = b.Vm.LedgerMaster!;
            lm.Name = "Road Carriers";
            lm.SelectedGroup = lm.Groups.First(g => g.Name == "Sundry Creditors");
            lm.PartyPan = Pan;
            lm.SelectedDeducteeType = lm.DeducteeTypeChoices.First(d => d.Value == DeducteeType.Firm);
            lm.MaintainBillByBill = false;   // the journal below keys no bill references
            Pump(b.Window);
            var box = Named<CheckBox>(b, "LedgerIsTransporter");
            Assert.NotNull(box);
            box!.Focus();
            Dispatcher.UIThread.RunJobs();
            Key(b.Window, PhysicalKey.Space);
            Assert.True(box.IsChecked);
            Key(b.Window, PhysicalKey.A, RawInputModifiers.Control);
            var party = b.Vm.Company!.FindLedgerByName("Road Carriers");
            Assert.True(party is not null, lm.Message);
            Assert.True(Reload(b).FindLedgerByName("Road Carriers")!.IsTransporter);

            // The entry screen: Dr Freight, Cr party, ₹2,00,000 — the panel names the exemption; Accept posts it.
            var journal = b.Vm.Company!.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Journal && !t.IsStatPaymentType);
            var on = b.Vm.Company!.FinancialYearStart.AddDays(40);
            var entry = new VoucherEntryViewModel(b.Vm.Company!, journal, new CompanyStorage(b.Dir), () => { }, () => { }, on)
            {
                Mode = VoucherEntryMode.AsVoucher,
            };
            while (entry.Lines.Count < 2) entry.AddLine();
            entry.Lines[0].SelectedLedger = b.Vm.Company!.FindLedgerByName("Freight Outward");
            entry.Lines[0].Side = DrCr.Debit;
            entry.Lines[0].AmountText = "200000";
            entry.Lines[1].SelectedLedger = b.Vm.Company!.FindLedgerByName("Road Carriers");
            entry.Lines[1].Side = DrCr.Credit;
            entry.Lines[1].AmountText = "200000";
            Assert.True(entry.ShowTdsPanel);
            Assert.Contains("Exempt in lieu of PAN", entry.TdsSummary);
            Assert.DoesNotContain("below threshold", entry.TdsSummary);
            Assert.True(entry.Accept(), entry.Message);

            var reloaded = Reload(b);
            var t = reloaded.Vouchers.SelectMany(v => v.Lines).Select(l => l.Tds).OfType<TdsLineTax>().Single();
            Assert.Equal(Money.Zero, t.TdsAmount);
            Assert.True(t.ExemptInLieuOfPan);
            Assert.True(reloaded.FindLedgerByName("Road Carriers")!.IsTransporter);

            // Form 26Q over the RELOADED book (the page's view model), then the same page realised in the window.
            var q = new Form26QViewModel(reloaded);
            var fy = q.FinancialYears.First(y => y.StartYear == reloaded.FinancialYearStart.Year);
            q.SelectedYear = fy;
            q.SelectedQuarter = q.Quarters.First(x => x.Quarter == 1 + (on.Month - 4) / 3);
            Assert.True(q.HasExemptInLieuOfPan);
            Assert.Empty(q.Deductees);
            Assert.StartsWith("Exempt in lieu of PAN (transporter with PAN, no TDS): 1 transaction, ₹", q.ExemptInLieuOfPanHeading);
            var row = Assert.Single(q.ExemptInLieuOfPanRows);
            Assert.Contains("Road Carriers", row);
            Assert.Contains("PAN " + Pan, row);
            Assert.Contains("2,00,000.00", row);

            b.Vm.ShowGateway();
            Pump(b.Window);
            b.Vm.OpenForm26Q();
            Pump(b.Window);
            var page = b.Vm.Form26Q!;
            page.SelectedYear = page.FinancialYears.First(y => y.StartYear == reloaded.FinancialYearStart.Year);
            page.SelectedQuarter = page.Quarters.First(x => x.Quarter == q.SelectedQuarter!.Quarter);
            Pump(b.Window);
            Assert.True(Shows(b, page.ExemptInLieuOfPanHeading));
            Assert.True(Shows(b, row));
        }
        finally { Close(b); }
    }

    // =========================================================================================== T2-187

    /// <summary>
    /// 🔴 <b>T2-187.</b> On 194J(b) with a dated line, the Alteration form opened by keys says — on a realised
    /// TextBlock — that it edits the FIRST line while the list shows the latest; on a nature with no dated line nothing
    /// is said. Ctrl+I opens TDS Details (History) with the caret IN the Applicable-from box, so the date is typed
    /// straight away; Ctrl+A adds the line, read back off a fresh store.
    /// <para><b>Mutations:</b> K30 setting <c>vm.EditingLineNote = null</c> in <c>ForAlter</c> → no note (red); K31
    /// dropping <c>RequestNamedFocus("NopRateHistoryFrom")</c> → the caret is elsewhere (red).</para>
    /// </summary>
    [AvaloniaFact]
    public void The_alteration_form_names_the_line_it_edits_and_ctrl_i_puts_the_caret_in_applicable_from()
    {
        var b = NewBook("Edited Line Co");
        try
        {
            var plain = AlterNop(b, "194C");
            Assert.Null(plain.EditingLineNote);

            var c = b.Vm.Company!;
            var j = c.FindNatureOfPaymentByCode("194J(b)")!;
            c.Tds!.ReplaceNatureOfPayment(j.WithRateLine(new NatureOfPaymentRateLine(new DateOnly(2026, 10, 1), 200, 2000,
                j.SingleTransactionThreshold, j.CumulativeThreshold)));
            new CompanyStorage(b.Dir).Save(c);

            var alter = AlterNop(b, "194J(b)");
            Assert.NotNull(alter.EditingLineNote);
            Assert.Contains("FIRST line (Books start)", alter.EditingLineNote);
            Assert.Contains("01-Oct-2026", alter.EditingLineNote);
            Assert.True(Shows(b, alter.EditingLineNote!));

            Key(b.Window, PhysicalKey.I, RawInputModifiers.Control);
            Assert.True(alter.IsRateHistoryOpen);
            var from = Named<TextBox>(b, "NopRateHistoryFrom");
            Assert.NotNull(from);
            Assert.Same(from, Focused(b));

            from!.Text = "01-01-2027";
            Pump(b.Window);
            Assert.Equal("01-01-2027", alter.NewLineFromText);
            Key(b.Window, PhysicalKey.A, RawInputModifiers.Control);
            Assert.Contains("Rate line added", alter.Message);
            Assert.Contains("01-Jan-2027", alter.EditingLineNote);   // the note follows the list's latest line
            Assert.Equal(2, Reload(b).FindNatureOfPaymentByCode("194J(b)")!.RateHistory.Count);
        }
        finally { Close(b); }
    }

    /// <summary>T2-187, TCS mirror: Ctrl+I on a Nature of Goods alteration puts the caret in its Applicable-from box,
    /// and a nature with a dated line names the line the form edits.
    /// <para><b>Mutation K32:</b> dropping <c>RequestNamedFocus("NogRateHistoryFrom")</c> → red.</para></summary>
    [AvaloniaFact]
    public void Ctrl_i_on_a_nature_of_goods_alteration_puts_the_caret_in_applicable_from()
    {
        var b = NewBook("Edited Goods Line Co", tcs: true);
        try
        {
            var c = b.Vm.Company!;
            var scrap = c.FindNatureOfGoodsByCode("6CE")!;
            c.Tcs!.ReplaceNatureOfGoods(scrap.WithRateLine(new NatureOfGoodsRateLine(new DateOnly(2026, 10, 1), 200, 500)));
            new CompanyStorage(b.Dir).Save(c);

            b.Vm.ShowGateway();
            Pump(b.Window);
            ArrowToAndEnter(b.Window, b.Vm, "Create");
            ArrowToAndEnter(b.Window, b.Vm, "Nature of Goods");
            var bound = (b.Vm.NatureOfGoodsMaster?.Natures.Count ?? 0) + 2;
            for (var i = 0; i < bound && b.Vm.NatureOfGoodsMaster?.HighlightedRow?.CollectionCode != "6CE"; i++)
                Key(b.Window, PhysicalKey.ArrowDown);
            Key(b.Window, PhysicalKey.Enter, RawInputModifiers.Control);
            var alter = b.Vm.NatureOfGoodsMaster!;
            Assert.True(alter.IsAltering);
            Assert.Contains("FIRST line (Books start)", alter.EditingLineNote);
            Assert.True(Shows(b, alter.EditingLineNote!));

            Key(b.Window, PhysicalKey.I, RawInputModifiers.Control);
            Assert.True(alter.IsRateHistoryOpen);
            var from = Named<TextBox>(b, "NogRateHistoryFrom");
            Assert.NotNull(from);
            Assert.Same(from, Focused(b));
        }
        finally { Close(b); }
    }

    // =========================================================================================== T2-186 (4)

    /// <summary>
    /// 🔴 <b>T2-186 (4).</b> Gateway &gt; Alter Master &gt; TDS Nature of Payment &gt; a custom nature, by keys; its name is
    /// altered and saved (Ctrl+A); Esc returns to the picker, which now shows the NEW label with the highlight on it,
    /// and Enter re-opens that nature. Before, the picker was built once: it showed the old label and Enter matched no
    /// nature and did nothing.
    /// <para><b>Mutation K33:</b> passing <c>onChanged: () =&gt; { }</c> again in <c>OpenNatureOfPaymentAlteration</c> →
    /// the old label stays and Enter opens nothing (red).</para>
    /// </summary>
    [AvaloniaFact]
    public void After_a_rename_and_esc_the_alter_master_picker_shows_the_new_label_and_enter_opens_it()
    {
        var b = NewBook("Picker Rename Co");
        try
        {
            var c = b.Vm.Company!;
            var custom = new NatureOfPayment(Guid.NewGuid(), "195Z", "Old custom name", 1000, 2000, "95Z", effectiveFrom: c.FinancialYearStart);
            c.Tds!.AddNatureOfPayment(custom);
            new CompanyStorage(b.Dir).Save(c);

            b.Vm.ShowGateway();
            Pump(b.Window);
            ArrowToAndEnter(b.Window, b.Vm, "Alter Master");
            ArrowToAndEnter(b.Window, b.Vm, MainWindowViewModel.AlterNatureOfPaymentLabel);
            Assert.Equal(GatewayMenu.AlterNatureOfPaymentPicker, b.Vm.CurrentGatewayMenu);
            ArrowToAndEnter(b.Window, b.Vm, "195Z - Old custom name");
            var alter = b.Vm.NatureOfPaymentMaster!;
            Assert.True(alter.IsAltering);
            alter.Name = "New custom name";
            Key(b.Window, PhysicalKey.A, RawInputModifiers.Control);
            Assert.Contains("altered", alter.Message);

            Key(b.Window, PhysicalKey.Escape);
            Assert.Equal(GatewayMenu.AlterNatureOfPaymentPicker, b.Vm.CurrentGatewayMenu);
            var picker = b.Vm.Columns[b.Vm.ActiveColumnIndex];
            Assert.DoesNotContain(picker.Items, i => i.Label == "195Z - Old custom name");
            Assert.Equal("195Z - New custom name", ActiveLabel(b.Vm));

            Key(b.Window, PhysicalKey.Enter);
            Assert.Equal(Screen.NatureOfPaymentMaster, b.Vm.CurrentScreen);
            Assert.Equal("New custom name", b.Vm.NatureOfPaymentMaster!.Name);
            Assert.Equal("New custom name", Reload(b).FindNatureOfPayment(custom.Id)!.Name);
        }
        finally { Close(b); }
    }
}
