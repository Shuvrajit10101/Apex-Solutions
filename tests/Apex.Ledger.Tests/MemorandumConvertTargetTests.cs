using Apex.Ledger.Domain;
using Apex.Ledger.Reports;
using Apex.Ledger.Services;
using Xunit;
using Domain = Apex.Ledger.Domain;

namespace Apex.Ledger.Tests;

/// <summary>
/// Census 4.17 clause (1), wave 14 — the engine half of "convert a memorandum into the voucher type the operator
/// CHOOSES, for the amount the operator ENTERS". Vendor, by content (help.tallysolutions.com/memorandum-voucher/,
/// last updated 2026-10-22): <i>"record the actual transaction by changing the voucher type and entering the
/// required amount"</i>. Every assertion reads the books (closing balances, the voucher list, the edit log) — not a
/// flag the code under test just set.
/// </summary>
public class MemorandumConvertTargetTests
{
    private static readonly DateOnly Day = new(2024, 4, 12);
    private static readonly DateOnly AsOf = new(2024, 4, 30);

    private static Company Seed(out Domain.Ledger travel, out Domain.Ledger cash, out Domain.Ledger staff)
    {
        var c = CompanyFactory.CreateSeeded("Memo Target Co", new DateOnly(2024, 4, 1));
        cash = c.FindLedgerByName("Cash")!;
        travel = new Domain.Ledger(Guid.NewGuid(), "Travel Expenses", c.FindGroupByName("Indirect Expenses")!.Id,
            Money.Zero, openingIsDebit: true);
        c.AddLedger(travel);
        staff = new Domain.Ledger(Guid.NewGuid(), "Staff Welfare", c.FindGroupByName("Indirect Expenses")!.Id,
            Money.Zero, openingIsDebit: true);
        c.AddLedger(staff);
        return c;
    }

    private static Voucher PostMemo(Company c, params EntryLine[] lines)
    {
        var memoType = c.FindVoucherTypeByName("Memorandum")!;
        return new LedgerService(c).Post(new Voucher(Guid.NewGuid(), memoType.Id, Day, lines,
            narration: "Cash advanced for travel"));
    }

    [Fact]
    public void A_two_line_memo_converts_to_a_Payment_at_a_re_entered_odd_paisa_amount_on_both_legs()
    {
        var c = Seed(out var travel, out var cash, out _);
        var memo = PostMemo(c,
            new EntryLine(travel.Id, Money.FromRupees(2500m), DrCr.Debit),
            new EntryLine(cash.Id, Money.FromRupees(2500m), DrCr.Credit));
        var payment = c.FindVoucherTypeByName("Payment")!;

        var regular = new LedgerService(c).ConvertToRegular(memo.Id, payment.Id, Money.FromRupees(2499.99m));

        Assert.Equal(payment.Id, regular.TypeId);
        Assert.Null(c.FindVoucher(memo.Id));
        Assert.Equal(2499.99m, LedgerBalances.SignedClosing(c, travel, AsOf));
        Assert.Equal(-2499.99m, LedgerBalances.SignedClosing(c, cash, AsOf));
        Assert.All(regular.Lines, l => Assert.Equal(2499.99m, l.Amount.Amount));
        Assert.Equal("Cash advanced for travel", regular.Narration);
        var log = Assert.Single(c.VoucherEditLog.Where(e => e.Verb == VoucherEditVerb.ConvertMemorandum));
        Assert.Equal(memo.Id, log.VoucherId);
    }

    [Fact]
    public void A_null_or_unchanged_amount_keeps_the_memo_lines_verbatim()
    {
        var c = Seed(out var travel, out var cash, out var staff);
        var memo = PostMemo(c,
            new EntryLine(travel.Id, Money.FromRupees(1000.25m), DrCr.Debit),
            new EntryLine(staff.Id, Money.FromRupees(500.50m), DrCr.Debit),
            new EntryLine(cash.Id, Money.FromRupees(1500.75m), DrCr.Credit));
        var payment = c.FindVoucherTypeByName("Payment")!;

        // Same total re-entered on a three-line memo is NOT an amount change, so it is accepted.
        var regular = new LedgerService(c).ConvertToRegular(memo.Id, payment.Id, Money.FromRupees(1500.75m));

        Assert.Equal(1000.25m, LedgerBalances.SignedClosing(c, travel, AsOf));
        Assert.Equal(500.50m, LedgerBalances.SignedClosing(c, staff, AsOf));
        Assert.Equal(-1500.75m, LedgerBalances.SignedClosing(c, cash, AsOf));
        Assert.Equal(3, regular.Lines.Count);
    }

    [Fact]
    public void A_different_amount_on_a_three_line_memo_is_refused_and_the_memo_survives()
    {
        var c = Seed(out var travel, out var cash, out var staff);
        var memo = PostMemo(c,
            new EntryLine(travel.Id, Money.FromRupees(1000m), DrCr.Debit),
            new EntryLine(staff.Id, Money.FromRupees(500m), DrCr.Debit),
            new EntryLine(cash.Id, Money.FromRupees(1500m), DrCr.Credit));
        var payment = c.FindVoucherTypeByName("Payment")!;

        var ex = Assert.Throws<InvalidOperationException>(() =>
            new LedgerService(c).ConvertToRegular(memo.Id, payment.Id, Money.FromRupees(1400m)));
        Assert.Contains("two-line", ex.Message);
        Assert.NotNull(c.FindVoucher(memo.Id));
        Assert.Equal(0m, LedgerBalances.SignedClosing(c, travel, AsOf));
    }

    /// <summary>The same refusal when the FIRST two lines happen to sit on opposite sides (Dr, Cr, Cr) — the line
    /// count, not the side pattern of lines 0 and 1, is what makes a memo a two-leg entry. Mutation: deleting the
    /// <c>Lines.Count != 2</c> clause of <c>AdmitsAmountChange</c> reddens this (and only this).</summary>
    [Fact]
    public void A_different_amount_on_a_Dr_Cr_Cr_memo_is_refused_by_name()
    {
        var c = Seed(out var travel, out var cash, out var staff);
        var memo = PostMemo(c,
            new EntryLine(travel.Id, Money.FromRupees(1500m), DrCr.Debit),
            new EntryLine(cash.Id, Money.FromRupees(1000m), DrCr.Credit),
            new EntryLine(staff.Id, Money.FromRupees(500m), DrCr.Credit));
        var payment = c.FindVoucherTypeByName("Payment")!;

        var ex = Assert.Throws<InvalidOperationException>(() =>
            new LedgerService(c).ConvertToRegular(memo.Id, payment.Id, Money.FromRupees(1400m)));
        Assert.Contains("two-line", ex.Message);
        Assert.NotNull(c.FindVoucher(memo.Id));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("12.345")]
    public void A_zero_or_sub_paisa_amount_is_refused(string text)
    {
        var c = Seed(out var travel, out var cash, out _);
        var memo = PostMemo(c,
            new EntryLine(travel.Id, Money.FromRupees(100m), DrCr.Debit),
            new EntryLine(cash.Id, Money.FromRupees(100m), DrCr.Credit));
        var payment = c.FindVoucherTypeByName("Payment")!;

        Assert.Throws<InvalidOperationException>(() =>
            new LedgerService(c).ConvertToRegular(memo.Id, payment.Id,
                Money.FromRupees(decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture))));
        Assert.NotNull(c.FindVoucher(memo.Id));
    }

    [Fact]
    public void An_inactive_target_type_is_refused_by_the_engine_and_the_memo_survives()
    {
        var c = Seed(out var travel, out var cash, out _);
        var memo = PostMemo(c,
            new EntryLine(travel.Id, Money.FromRupees(750m), DrCr.Debit),
            new EntryLine(cash.Id, Money.FromRupees(750m), DrCr.Credit));
        var payment = c.FindVoucherTypeByName("Payment")!;
        payment.IsActive = false;

        var ex = Assert.Throws<InvalidOperationException>(() =>
            new LedgerService(c).ConvertToRegular(memo.Id, payment.Id));
        Assert.Contains("inactive", ex.Message);
        Assert.NotNull(c.FindVoucher(memo.Id));
        Assert.Equal(0m, LedgerBalances.SignedClosing(c, travel, AsOf));
        Assert.Empty(c.VoucherEditLog.Where(e => e.Verb == VoucherEditVerb.ConvertMemorandum));
    }

    [Theory]
    [InlineData(VoucherBaseType.Memorandum)]
    [InlineData(VoucherBaseType.ReversingJournal)]
    [InlineData(VoucherBaseType.StockJournal)]
    [InlineData(VoucherBaseType.Payroll)]
    public void A_non_accounting_or_provisional_target_kind_is_refused(VoucherBaseType kind)
    {
        var c = Seed(out var travel, out var cash, out _);
        var memo = PostMemo(c,
            new EntryLine(travel.Id, Money.FromRupees(10m), DrCr.Debit),
            new EntryLine(cash.Id, Money.FromRupees(10m), DrCr.Credit));
        var target = new VoucherType(Guid.NewGuid(), "Target " + kind, kind);
        c.AddVoucherType(target);

        Assert.Throws<InvalidOperationException>(() => new LedgerService(c).ConvertToRegular(memo.Id, target.Id));
        Assert.NotNull(c.FindVoucher(memo.Id));
    }

    [Fact]
    public void A_user_defined_second_Payment_series_is_converted_into_by_identity()
    {
        var c = Seed(out var travel, out var cash, out _);
        var memo = PostMemo(c,
            new EntryLine(travel.Id, Money.FromRupees(321.09m), DrCr.Debit),
            new EntryLine(cash.Id, Money.FromRupees(321.09m), DrCr.Credit));
        var branch = new VoucherType(Guid.NewGuid(), "Branch Payment", VoucherBaseType.Payment);
        c.AddVoucherType(branch);

        var regular = new LedgerService(c).ConvertToRegular(memo.Id, branch.Id, amount: null);

        Assert.Equal(branch.Id, regular.TypeId);
        Assert.Equal(321.09m, LedgerBalances.SignedClosing(c, travel, AsOf));
    }
}
