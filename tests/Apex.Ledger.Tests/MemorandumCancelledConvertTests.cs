using Apex.Ledger.Domain;
using Apex.Ledger.Reports;
using Apex.Ledger.Services;
using Xunit;
using Domain = Apex.Ledger.Domain;

namespace Apex.Ledger.Tests;

/// <summary>
/// Wave 16 lb review 2 — the engine refuses to convert a CANCELLED memorandum. <c>ConvertToRegular</c> posts the
/// regular voucher with <c>cancelled: false</c> from the memo's lines, so before this guard a cancelled memo came out
/// as a live voucher moving real balances. The register's Ctrl+J &gt; Cancelled Vouchers (IV-473) lists such memos.
/// </summary>
public class MemorandumCancelledConvertTests
{
    [Fact]
    public void A_cancelled_memo_is_refused_by_name_and_survives_cancelled_with_no_regular_voucher_posted()
    {
        var c = CompanyFactory.CreateSeeded("Memo Cx Co", new DateOnly(2024, 4, 1));
        var cash = c.FindLedgerByName("Cash")!;
        var travel = new Domain.Ledger(Guid.NewGuid(), "Travel Expenses", c.FindGroupByName("Indirect Expenses")!.Id,
            Money.Zero, openingIsDebit: true);
        c.AddLedger(travel);
        var svc = new LedgerService(c);
        var memo = svc.Post(new Voucher(Guid.NewGuid(), c.FindVoucherTypeByName("Memorandum")!.Id,
            new DateOnly(2024, 4, 12),
            new[]
            {
                new EntryLine(travel.Id, Money.FromRupees(777.77m), DrCr.Debit),
                new EntryLine(cash.Id, Money.FromRupees(777.77m), DrCr.Credit),
            }, narration: "Dropped trip"));
        svc.Cancel(memo.Id);
        var before = c.Vouchers.Count;

        var ex = Assert.Throws<InvalidOperationException>(
            () => svc.ConvertToRegular(memo.Id, c.FindVoucherTypeByName("Payment")!.Id));

        Assert.Contains("cancelled memorandum is not converted", ex.Message, StringComparison.Ordinal);
        Assert.Equal(before, c.Vouchers.Count);
        Assert.True(c.FindVoucher(memo.Id)!.Cancelled);
        Assert.Equal(0m, LedgerBalances.SignedClosing(c, travel, new DateOnly(2024, 4, 30)));
        Assert.DoesNotContain(c.VoucherEditLog, e => e.Verb == VoucherEditVerb.ConvertMemorandum);
    }
}
