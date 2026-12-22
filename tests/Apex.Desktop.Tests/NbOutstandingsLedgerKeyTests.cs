using System;
using System.Linq;
using System.Text;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Apex.Ledger.Domain;
using Apex.Ledger.Io;
using Apex.Ledger.Reports;
using Apex.Desktop.Services;
using Apex.Desktop.ViewModels;
using Apex.Desktop.Views;
using Xunit;

namespace Apex.Desktop.Tests;

/// <summary>
/// Wave 18 nb — census 11.9, <c>T2-216</c> (5) and (6) (IV-553, IV-554), on the wave-17 odd-paisa outstandings book
/// (<see cref="MbOutstandingsBook"/>: three post-dated vouchers on days 100-102, the last voucher on the book), opened
/// through a fresh <see cref="CompanyStorage"/> in the real window and driven by keys.
/// <para>(6) Vendor, by content (<c>help.tallysolutions.com/outstandings-tally/</c>, last updated December 14, 2022,
/// "Button options in Ledger Outstanding report"): <i>"Press F4 (Ledger): change the party to view the Outstanding
/// details for a different Party."</i> F4 there used to open a Contra voucher over the report.</para>
/// <para>(5) A report opens as at the last voucher's date, post-dated ones included, so F12's Include Post-Dated
/// Transactions lists nothing until F2 is set back; the panel now says so.</para>
/// </summary>
public sealed class NbOutstandingsLedgerKeyTests : IDisposable
{
    private readonly MbOutstandingsBook _book = new();

    public void Dispose() => _book.Dispose();

    private static string Csv(ReportsViewModel r) =>
        Encoding.UTF8.GetString(CsvWriter.Write(ReportTabularProjector.Project(r)));

    /// <summary>Ctrl+A on the panel, then Esc back to the report.</summary>
    private static void Apply(MainWindow w, MainWindowViewModel vm)
    {
        KdKeys.Press(w, PhysicalKey.A, RawInputModifiers.Control);
        Assert.Contains("Applied", vm.ReportConfig!.Status, StringComparison.Ordinal);
        KdKeys.Press(w, PhysicalKey.Escape);
        Assert.Equal(Screen.Report, vm.CurrentScreen);
    }

    /// <summary>Gateway > Statements of Accounts > Outstandings > Ledger > the party, all by arrows and Enter.</summary>
    private static ReportsViewModel OpenLedgerOutstandings(MainWindow w, MainWindowViewModel vm, string party)
    {
        foreach (var step in new[] { "Statements of Accounts", "Outstandings", "Ledger", party })
            KdKeys.ArrowToAndEnter(w, vm, step);
        Assert.Equal(Screen.Report, vm.CurrentScreen);
        Assert.Equal(ReportKind.LedgerOutstandings, vm.Reports!.Kind);
        return vm.Reports!;
    }

    // ===================================================================== (6) F4 (Ledger)

    /// <summary>
    /// Ledger Outstandings for Zeta Stores, F2 to books-begin + 90. The button bar's F4 reads <i>Ledger</i>; F4 opens
    /// the List of Ledgers with Zeta highlighted (no voucher opens); Esc returns Zeta unchanged; F4 again, arrows to
    /// Alpha Mart, Enter: the SAME view now shows Alpha Mart at the SAME date, and its CSV is byte-identical to a
    /// fresh Alpha Mart view at that date read off another fresh store.
    /// <para>Mutation N7 (drop the Ledger Outstandings arm of the F4 button) reddens it at the caption; N7b (the pick
    /// does not re-scope the view) at the title.</para>
    /// </summary>
    [AvaloniaFact]
    public void F4_on_Ledger_Outstandings_changes_the_party_in_place_rather_than_opening_a_Contra()
    {
        var (w, vm) = _book.OpenInWindow();
        try
        {
            var r = OpenLedgerOutstandings(w, vm, "Zeta Stores");
            Assert.Equal("Ledger Outstandings — Zeta Stores", r.Title);
            KdKeys.Press(w, PhysicalKey.F2);
            vm.ReportConfig!.AsOfText = ApexDate.Format(_book.AsOf);
            Apply(w, vm);
            var zetaCsv = Csv(r);

            Assert.Contains(vm.ButtonBar, b => b.Key == "F4" && b.Caption == "Ledger" && b.Enabled);   // N7 reddens here
            Assert.DoesNotContain(vm.ButtonBar, b => b.Key == "F4" && b.Caption == "Contra");

            // F4, then Esc: the picker comes and goes; nothing else moves.
            KdKeys.Press(w, PhysicalKey.F4);
            Assert.Equal(Screen.OutstandingsLedgerChangePicker, vm.CurrentScreen);
            Assert.Null(vm.VoucherEntry);
            Assert.Equal("Zeta Stores", vm.Menu[vm.SelectedIndex].Label);   // the party on view is highlighted
            Assert.DoesNotContain(vm.Menu, m => m.Label is "Sales Mb" or "Cash Mb");   // parties only
            KdKeys.Press(w, PhysicalKey.Escape);
            Assert.Equal(Screen.Report, vm.CurrentScreen);
            Assert.Same(r, vm.Reports);
            Assert.Equal(zetaCsv, Csv(r));

            // F4, Alpha Mart, Enter: the same view, re-scoped, at the same date.
            KdKeys.Press(w, PhysicalKey.F4);
            KdKeys.ArrowToAndEnter(w, vm, "Alpha Mart");
            Assert.Equal(Screen.Report, vm.CurrentScreen);
            Assert.Same(r, vm.Reports);
            Assert.Equal("Ledger Outstandings — Alpha Mart", r.Title);                 // N7b reddens here
            Assert.Equal(_book.AsOf, r.AsOf);
            Assert.Equal(r.Title, vm.ScreenTitle);
            Assert.Contains(vm.Columns, c => ReferenceEquals(c.Page, r) && c.Title == r.Title);
            Assert.Contains(r.Rows, x => x.BillReference == "A-1");
            Assert.DoesNotContain(r.Rows, x => x.BillReference is "Z-1" or "Z-2");
            Assert.Null(vm.VoucherEntry);

            // The artefact: the re-scoped view's CSV equals a fresh Alpha Mart view's at the same date.
            var book = _book.Reload();
            var fresh = new ReportsViewModel(book, ReportKind.LedgerOutstandings,
                scopeMasterId: book.FindLedgerByName("Alpha Mart")!.Id);
            fresh.SetAsOf(_book.AsOf);
            Assert.Equal(Csv(fresh), Csv(r));
            Assert.NotEqual(zetaCsv, Csv(r));
        }
        finally { w.Close(); }
    }

    /// <summary>F4 on any other report is still the Contra voucher (the settled keyboard contract): on Group
    /// Outstandings the badge still reads Contra.</summary>
    [AvaloniaFact]
    public void F4_elsewhere_is_still_Contra()
    {
        var (w, vm) = _book.OpenInWindow();
        try
        {
            foreach (var step in new[] { "Statements of Accounts", "Outstandings", "Group", "Sundry Debtors" })
                KdKeys.ArrowToAndEnter(w, vm, step);
            Assert.Equal(Screen.Report, vm.CurrentScreen);
            Assert.Equal(ReportKind.GroupOutstandings, vm.Reports!.Kind);
            Assert.Contains(vm.ButtonBar, b => b.Key == "F4" && b.Caption == "Contra");
        }
        finally { w.Close(); }
    }

    // ===================================================================== (5) the post-dated note on F12

    /// <summary>
    /// Ledger Outstandings for Zeta Stores opens as at the last voucher's date (day 102, itself post-dated). F12: the
    /// realised note under Include Post-Dated Transactions says the three post-dated vouchers are counted as ordinary
    /// entries at this date and names the date to set with F2 (before day 100). F2 to day 90, F12 again: the note is
    /// gone, because all three are now after the date.
    /// <para>Mutation N8 (the note is never produced) reddens it.</para>
    /// </summary>
    [AvaloniaFact]
    public void F12_says_why_Include_Post_Dated_lists_nothing_at_the_opening_date()
    {
        var (w, vm) = _book.OpenInWindow();
        try
        {
            var r = OpenLedgerOutstandings(w, vm, "Zeta Stores");
            Assert.Equal(_book.S.AddDays(102), r.AsOf);

            KdKeys.Press(w, PhysicalKey.F12);
            var note = NoteText(w);
            Assert.NotNull(note);                                                      // N8 reddens here
            // Wave 19 pc (T2-232 (4)): Zeta's own TWO post-dated vouchers (days 100 and 102), not the book's three —
            // Alpha's day-101 receipt is not on this report. Mutation P16 (drop the ledger filter) reddens here.
            Assert.StartsWith("2 post-dated vouchers for this report's ledgers are dated on or before this report's date ("
                + ApexDate.Format(_book.S.AddDays(102)) + ")", note, StringComparison.Ordinal);
            Assert.EndsWith("press F2 and set a date before " + ApexDate.Format(_book.S.AddDays(100)) + ".", note,
                StringComparison.Ordinal);
            KdKeys.Press(w, PhysicalKey.Escape);
            Assert.Equal(Screen.Report, vm.CurrentScreen);

            KdKeys.Press(w, PhysicalKey.F2);
            vm.ReportConfig!.AsOfText = ApexDate.Format(_book.AsOf);
            Apply(w, vm);
            KdKeys.Press(w, PhysicalKey.F12);
            Assert.Null(NoteText(w));
        }
        finally { w.Close(); }
    }

    /// <summary>
    /// Wave 19 pc (<c>T2-232</c> (4), IV-603): the note is the PARTY's. Ledger Outstandings for Alpha Mart, whose one
    /// post-dated voucher is the day-101 receipt: F12 says ONE post-dated voucher and names day 101 as the date to set
    /// before — not the book's three and not Zeta's day 100. Dollar Buyer, who has none, gets no note at all.
    /// <para>Mutation P16 (drop the ledger filter in <c>PostDatedAsOfNote</c>) reddens it.</para>
    /// </summary>
    [AvaloniaFact]
    public void F12_counts_only_this_partys_post_dated_vouchers()
    {
        var (w, vm) = _book.OpenInWindow();
        try
        {
            OpenLedgerOutstandings(w, vm, "Alpha Mart");
            KdKeys.Press(w, PhysicalKey.F12);
            var note = NoteText(w);
            Assert.NotNull(note);
            Assert.StartsWith("1 post-dated voucher for this report's ledgers is dated on or before", note, StringComparison.Ordinal);
            Assert.EndsWith("press F2 and set a date before " + ApexDate.Format(_book.S.AddDays(101)) + ".", note,
                StringComparison.Ordinal);
            KdKeys.Press(w, PhysicalKey.Escape);
        }
        finally { w.Close(); }

        (w, vm) = _book.OpenInWindow();
        try
        {
            OpenLedgerOutstandings(w, vm, "Dollar Buyer");
            KdKeys.Press(w, PhysicalKey.F12);
            Assert.Null(NoteText(w));
        }
        finally { w.Close(); }
    }

    /// <summary>The realised post-dated note on the open F12 panel, or null when it is not shown.</summary>
    private static string? NoteText(MainWindow w) =>
        w.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => t.Name == "PostDatedAsOfNote" && t.IsEffectivelyVisible)
            .Select(t => t.Text)
            .SingleOrDefault();
}
