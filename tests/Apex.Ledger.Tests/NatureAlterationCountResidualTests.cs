using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Services;
using Xunit;
using Domain = Apex.Ledger.Domain;

namespace Apex.Ledger.Tests;

/// <summary>
/// T2-186 (2) and (3) (wave 15, track kb, IV-446) — the "vouchers moved by this alteration" counts the Nature of
/// Payment and Nature of Goods Alteration screens print after a save.
/// <list type="bullet">
///   <item>(2) a voucher drift had ALREADY made unalterable is not counted again when a later alteration moves its
///     outcome a second time — the save's sentence says "is now refused", and it was refused before the save.</item>
///   <item>(3) the TCS mirror does not count a voucher a RESTORING alteration puts back on the figures it was collected
///     at — the sentence ("keeps the TCS it was collected at; the new rate applies from now on") would be about
///     nothing.</item>
/// </list>
/// </summary>
public class NatureAlterationCountResidualTests
{
    private static readonly DateOnly Fy = new(2025, 4, 1);
    private const string Pan = "AAPFU0939F";

    private static Domain.Ledger AddLedger(Company c, string name, string group, bool debit)
    {
        var l = new Domain.Ledger(Guid.NewGuid(), name, c.FindGroupByName(group)!.Id, Money.Zero, debit);
        c.AddLedger(l);
        return l;
    }

    /// <summary>
    /// (2) 194J(b) voucher posted at 10%; the master is then halved to 5% (the voucher is now refused by drift); a
    /// later alteration to 2% moves its outcome again. Before: counted (blamed on the 2% save). Now: not counted.
    /// A sibling voucher posted at 5% (alterable before the 2% save, refused after it) IS counted — the count still
    /// sees what this save newly refuses.
    /// <para><b>Mutation K21:</b> deleting <c>&amp;&amp; !refusedBefore</c> in <c>NatureOfPaymentRules.VouchersMovedBy</c>
    /// → both vouchers are counted (red).</para>
    /// </summary>
    [Fact]
    public void A_voucher_already_refused_by_drift_is_not_counted_when_a_later_alteration_moves_it_again()
    {
        var c = CompanyFactory.CreateSeeded("Drift Co", Fy);
        new TdsTcsService(c).EnableTds(new TdsConfig { Tan = "MUMA12345B" });
        var j = c.FindNatureOfPaymentByCode("194J(b)")!;
        var party = AddLedger(c, "Consultant", "Sundry Creditors", false);
        party.TdsApplicable = true; party.TdsNatureOfPaymentId = j.Id; party.DeducteeType = DeducteeType.Firm; party.PartyPan = Pan;
        var fees = AddLedger(c, "Fees", "Indirect Expenses", true);

        Voucher Post(DateOnly on)
        {
            var g = Money.FromRupees(1_00_000m);
            var carve = new TdsService(c).BuildCarveOut(g, g, c.FindNatureOfPayment(j.Id)!, party, on);
            var lines = new List<EntryLine> { new(fees.Id, g, DrCr.Debit), carve.PartyLine };
            if (carve.TdsPayableLine is { } p) lines.Add(p);
            return new LedgerService(c).Post(new Voucher(Guid.NewGuid(),
                c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Journal).Id, on, lines));
        }

        var drifted = Post(new DateOnly(2025, 6, 10));   // at 10%
        NatureOfPayment Terms(NatureOfPayment n, int bp) => n.WithTerms(n.SectionCode, n.Name, bp, n.RateWithoutPanBp,
            n.FvuSectionCode, n.SingleTransactionThreshold, n.CumulativeThreshold);
        var halved = Terms(j, 500);
        c.Tds!.ReplaceNatureOfPayment(halved);
        var fresh = Post(new DateOnly(2025, 6, 11));      // at 5%, alterable today
        var two = Terms(halved, 200);

        var moved = NatureOfPaymentRules.VouchersMovedBy(c, halved, two);
        Assert.Equal(new[] { fresh.Id }, moved.Select(v => v.Id).ToArray());
        Assert.DoesNotContain(moved, v => v.Id == drifted.Id);
    }

    /// <summary>
    /// (3) A 6CE sale collected at 1%; the nature is altered to 2% (the voucher is counted: the new terms differ from
    /// what it was collected at), then RESTORED to 1% — the restoring alteration does not count it (it is back on
    /// exactly the figures it was collected at).
    /// <para><b>Mutation K22:</b> deleting <c>differsFromPosted &amp;&amp;</c> in <c>NatureOfGoodsRules.VouchersMovedBy</c>
    /// → the restoring alteration counts it (red).</para>
    /// </summary>
    [Fact]
    public void The_tcs_count_does_not_include_a_voucher_a_restoring_alteration_puts_back_on_its_collected_figures()
    {
        var c = CompanyFactory.CreateSeeded("Restore Co", Fy);
        new TdsTcsService(c).EnableTcs(new TcsConfig { Tan = "MUMA12345B" });
        var buyer = AddLedger(c, "Buyer", "Sundry Debtors", true);
        buyer.PartyPan = Pan;
        var sales = AddLedger(c, "Scrap Sales", "Sales Accounts", false);
        var scrap = c.FindNatureOfGoodsByCode("6CE")!;
        var value = Money.FromRupees(1_00_000m);
        var on = new DateOnly(2025, 5, 10);
        var col = new TcsService(c).BuildCollection(value, Money.Zero, scrap, buyer, on);
        var posted = new LedgerService(c).Post(new Voucher(Guid.NewGuid(),
            c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Journal).Id, on,
            new[] { new EntryLine(buyer.Id, value + col.TcsAmount, DrCr.Debit), new EntryLine(sales.Id, value, DrCr.Credit),
                    col.TcsPayableLine! }));
        var collectedAt = posted.Lines.Select(l => l.Tcs).OfType<TcsLineTax>().Single().RateBasisPoints;

        var raised = scrap.WithTerms(scrap.CollectionCode, scrap.Name, collectedAt + 100, scrap.RateWithoutPanBp,
            scrap.FvuCode, scrap.Threshold);
        Assert.Single(NatureOfGoodsRules.VouchersMovedBy(c, scrap, raised));   // moved off what it was collected at
        c.Tcs!.ReplaceNatureOfGoods(raised);

        var restored = raised.WithTerms(raised.CollectionCode, raised.Name, collectedAt, raised.RateWithoutPanBp,
            raised.FvuCode, raised.Threshold);
        Assert.Empty(NatureOfGoodsRules.VouchersMovedBy(c, raised, restored));
    }
}
