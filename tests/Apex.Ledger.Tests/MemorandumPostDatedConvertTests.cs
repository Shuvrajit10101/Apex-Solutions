using Apex.Ledger.Domain;
using Apex.Ledger.Reports;
using Apex.Ledger.Services;
using Xunit;

namespace Apex.Ledger.Tests;

/// <summary>
/// T2-204 (wave 17, track md, IV-532) — the engine refuses to convert a memorandum marked POST-DATED. The regular
/// voucher is posted un-marked, so before this guard a caller that skipped the screens' own refusal turned an entry
/// meant for a future date into one that counted at once, and nothing said the mark was gone.
/// </summary>
public class MemorandumPostDatedConvertTests
{
    private static (Company C, LedgerService Svc, Voucher Memo, Domain.Ledger Travel) Book()
    {
        var c = CompanyFactory.CreateSeeded("Memo Pd Co", new DateOnly(2024, 4, 1));
        var travel = new Domain.Ledger(Guid.NewGuid(), "Travel Expenses", c.FindGroupByName("Indirect Expenses")!.Id,
            Money.Zero, openingIsDebit: true);
        c.AddLedger(travel);
        var svc = new LedgerService(c);
        var memo = svc.Post(new Voucher(Guid.NewGuid(), c.FindVoucherTypeByName("Memorandum")!.Id,
            new DateOnly(2024, 4, 12),
            new[]
            {
                new EntryLine(travel.Id, Money.FromRupees(777.77m), DrCr.Debit),
                new EntryLine(c.FindLedgerByName("Cash")!.Id, Money.FromRupees(777.77m), DrCr.Credit),
            }, narration: "Cheque due later", postDated: true));
        return (c, svc, memo, travel);
    }

    [Fact]
    public void A_post_dated_memo_is_refused_by_name_and_survives_marked()
    {
        var (c, svc, memo, travel) = Book();
        var ex = Assert.Throws<InvalidOperationException>(
            () => svc.ConvertToRegular(memo.Id, c.FindVoucherTypeByName("Payment")!.Id));

        Assert.Contains("marked post-dated", ex.Message, StringComparison.Ordinal);
        Assert.True(Assert.Single(c.Vouchers).PostDated);
        Assert.Equal(0m, LedgerBalances.SignedClosing(c, travel, new DateOnly(2024, 4, 30)));
        Assert.DoesNotContain(c.VoucherEditLog, e => e.Verb == VoucherEditVerb.ConvertMemorandum);
    }

    [Fact]
    public void A_post_dated_memo_whose_mark_the_operator_cleared_converts_unmarked()
    {
        var (c, svc, memo, travel) = Book();
        var regular = svc.ConvertToRegular(memo.Id, c.FindVoucherTypeByName("Payment")!.Id, amount: null,
            postDatedMarkCleared: true);

        Assert.False(regular.PostDated);
        Assert.Null(c.FindVoucher(memo.Id));
        Assert.Equal(777.77m, LedgerBalances.SignedClosing(c, travel, new DateOnly(2024, 4, 30)));
    }
}
