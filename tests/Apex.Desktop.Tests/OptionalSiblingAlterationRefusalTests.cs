using System;
using System.Linq;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Desktop.ViewModels;
using Xunit;
using DomainLedger = Apex.Ledger.Domain.Ledger;

namespace Apex.Desktop.Tests;

/// <summary>
/// IV-415 (wave 14, review of track jb). Since IV-411 the TDS threshold projection skips an Optional voucher, so
/// moving a SIBLING between Optional and Regular (Ctrl+L) moves the year's aggregate under a voucher that is already
/// posted. The re-carve drift guard (<c>VoucherEntryViewModel.ApplyReCarve</c>) then REFUSES a narration-only
/// alteration of that voucher, exactly as it does after a sibling is cancelled or deleted — it does NOT recompute.
/// These tests pin both directions through the real alteration screen (Ctrl+L is <c>ToggleOptional</c>), prove the
/// book did not move in memory or on disk, and require the refusal to NAME the Optional / Ctrl+L cause, which it
/// did not (it blamed only a cancel, delete or re-date the operator never made).
/// </summary>
public sealed class OptionalSiblingAlterationRefusalTests
{
    private const string Section = "194J(b)";

    private static Money AmountOn(Voucher v, Guid ledgerId) =>
        v.Lines.Where(l => l.LedgerId == ledgerId).Aggregate(Money.Zero, (a, l) => a + l.Amount);

    private static DomainLedger TdsPayable(Company c) =>
        c.Ledgers.First(l => l.TdsTcsClassification == TdsTcsLedgerKind.Tds);

    private static Voucher Post(AlterationBook book, DomainLedger expense, DomainLedger party, int day, string narration,
        bool optional = false) =>
        book.Post(VoucherBaseType.Journal, book.On(day),
            new[] { (expense, DrCr.Debit, "30000.30"), (party, DrCr.Credit, "30000.30") }, narration,
            optional ? e => e.ToggleOptional() : null);

    /// <summary>Ctrl+L on the alteration screen, then Accept.</summary>
    private static void CtrlLOnScreen(AlterationBook book, Guid voucherId)
    {
        var open = book.ForAlter(voucherId);
        Assert.False(open.IsRefused, open.Refusal);
        open.Entry!.ToggleOptional();
        Assert.True(open.Entry.AcceptAlteration(), open.Entry.Message);
    }

    private static string RefusedNarrationEdit(AlterationBook book, Guid voucherId)
    {
        var before = book.Export();
        var beforeDisk = book.ExportReloaded();
        var open = book.ForAlter(voucherId);
        Assert.False(open.IsRefused, open.Refusal);
        open.Entry!.Narration = "narration only";
        Assert.False(open.Entry.AcceptAlteration(), "Expected the narration-only alteration to be refused.");
        Assert.Equal(before, book.Export());
        Assert.Equal(beforeDisk, book.ExportReloaded());
        return open.Entry.Message!;
    }

    [Fact]
    public void Regularising_an_optional_sibling_refuses_a_narration_edit_of_a_below_threshold_voucher_and_names_ctrl_l()
    {
        using var book = AlterationBook.New("opt-sibling-regular");
        var (expense, party) = book.EnableTds(Section);
        var first = Post(book, expense, party, 5, "first", optional: true);
        Assert.True(book.Company.FindVoucher(first.Id)!.Optional);
        var second = Post(book, expense, party, 6, "second");
        Assert.Equal(2, second.Lines.Count);                      // the Optional ₹30,000.30 did not count (IV-411)
        Assert.Equal(new Money(30000.30m), AmountOn(second, party.Id));

        CtrlLOnScreen(book, first.Id);
        Assert.False(book.Company.FindVoucher(first.Id)!.Optional);

        var message = RefusedNarrationEdit(book, second.Id);
        Assert.Contains("Ctrl+L", message, StringComparison.Ordinal);
        Assert.Contains("Optional", message, StringComparison.Ordinal);
        var after = book.Company.FindVoucher(second.Id)!;
        Assert.Equal(2, after.Lines.Count);
        Assert.Equal(new Money(30000.30m), AmountOn(after, party.Id));
    }

    [Fact]
    public void Making_a_sibling_optional_refuses_a_narration_edit_of_a_voucher_that_withheld_and_names_the_cause()
    {
        using var book = AlterationBook.New("opt-sibling-optional");
        var (expense, party) = book.EnableTds(Section);
        var first = Post(book, expense, party, 5, "first");
        var second = Post(book, expense, party, 6, "second");
        Assert.Equal(new Money(3000.00m), AmountOn(second, TdsPayable(book.Company).Id));

        CtrlLOnScreen(book, first.Id);
        Assert.True(book.Company.FindVoucher(first.Id)!.Optional);

        var message = RefusedNarrationEdit(book, second.Id);
        Assert.Contains("3000.00", message.Replace(",", ""), StringComparison.Ordinal);
        Assert.Contains("made Optional", message, StringComparison.Ordinal);
        var after = book.Company.FindVoucher(second.Id)!;
        Assert.Equal(3, after.Lines.Count);
        Assert.Equal(new Money(27000.30m), AmountOn(after, party.Id));
        Assert.Equal(new Money(3000.00m), AmountOn(after, TdsPayable(book.Company).Id));
    }
}
