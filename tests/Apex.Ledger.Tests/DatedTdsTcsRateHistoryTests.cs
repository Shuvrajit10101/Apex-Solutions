using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Reports;
using Apex.Ledger.Services;
using Xunit;
using Domain = Apex.Ledger.Domain;

namespace Apex.Ledger.Tests;

/// <summary>
/// Census <b>6.28 clause (ii)</b> and <b>6.36</b> (wave 14, track jc, schema v72) — the engine half of the DATED rate
/// history (<see cref="NatureOfPayment.RateHistory"/>, <see cref="NatureOfGoods.RateHistory"/>), and <b>T2-186 (1)</b>.
///
/// <para><b>Vendor ground (R7, ruling 14), opened by content 2026-12-02.</b> help.tallysolutions.com/create-tds-masters/:
/// <i>"To view the history of Rate and Exemption Limit Details provided for different dates, press Ctrl+I (More
/// Details) &gt; type or select TDS Details (History)"</i>; help.tallysolutions.com/tcs-faq-tally/: <i>"Add a new line
/// below the existing one."</i>, <i>"Do not remove or alter the existing line, as it will affect the recorded
/// transactions."</i>, <i>"Applicable from: 01-Apr-2026."</i></para>
///
/// <para>Every assertion is on a POSTED voucher's own stamped TDS/TCS line (the figure that is filed), never on the
/// projection the test built. The store and the keyboard halves are in <c>DatedRateLinesV72SchemaTests</c> and
/// <c>NatureRateHistoryKeyboardTests</c>.</para>
/// </summary>
public class DatedTdsTcsRateHistoryTests
{
    private static readonly DateOnly Fy = new(2025, 4, 1);
    private const string Pan = "AAPFU0939F";

    private static Domain.Ledger AddLedger(Company c, string name, string group, bool debit)
    {
        var l = new Domain.Ledger(Guid.NewGuid(), name, c.FindGroupByName(group)!.Id, Money.Zero, debit);
        c.AddLedger(l);
        return l;
    }

    private static (Company C, Domain.Ledger Party, Domain.Ledger Expense) NewTdsBook()
    {
        var c = CompanyFactory.CreateSeeded("Dated TDS Co", Fy);
        new TdsTcsService(c).EnableTds(new TdsConfig { Tan = "MUMA12345B" });
        var j = c.FindNatureOfPaymentByCode("194J(b)")!;
        var party = AddLedger(c, "Consultant", "Sundry Creditors", false);
        party.TdsApplicable = true; party.TdsNatureOfPaymentId = j.Id;
        party.DeducteeType = DeducteeType.Firm; party.PartyPan = Pan;
        return (c, party, AddLedger(c, "Professional Fees", "Indirect Expenses", true));
    }

    private static TdsLineTax PostTds(Company c, Domain.Ledger party, Domain.Ledger expense, decimal gross, DateOnly on)
    {
        // The nature is looked up off the book at posting time, exactly as the entry screen does.
        var nature = c.FindNatureOfPayment(party.TdsNatureOfPaymentId!.Value)!;
        var g = Money.FromRupees(gross);
        var carve = new TdsService(c).BuildCarveOut(g, g, nature, party, on);
        var lines = new List<EntryLine> { new(expense.Id, g, DrCr.Debit), carve.PartyLine };
        if (carve.TdsPayableLine is { } p) lines.Add(p);
        var v = new LedgerService(c).Post(new Voucher(Guid.NewGuid(),
            c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Journal).Id, on, lines));
        return v.Lines.Select(l => l.Tds).OfType<TdsLineTax>().Single();
    }

    private static void AddLine(Company c, string section, NatureOfPaymentRateLine line)
    {
        var n = c.FindNatureOfPaymentByCode(section)!;
        c.Tds!.ReplaceNatureOfPayment(n.WithRateLine(line));
    }

    /// <summary>
    /// 🔴 <b>THE ARTEFACT, ENGINE SIDE.</b> 194J(b) at 10% from the books start, with a dated line at 2% from
    /// 01-Oct-2025. A ₹1,00,000 fee dated 30-Sep-2025 withholds ₹10,000.00; the same fee dated 01-Oct-2025 withholds
    /// ₹2,000.00. Both read off the posted vouchers' own TDS lines.
    /// <para><b>Mutation M1:</b> deleting <c>nature = nature.AsOf(date);</c> in <c>TdsService.ComputeWithholding</c> →
    /// the 01-Oct voucher withholds ₹10,000.00 (red).</para>
    /// </summary>
    [Fact]
    public void Two_tds_vouchers_either_side_of_an_applicable_from_date_deduct_at_their_own_rates()
    {
        var (c, party, expense) = NewTdsBook();
        AddLine(c, "194J(b)", new NatureOfPaymentRateLine(new DateOnly(2025, 10, 1), 200, 2000,
            c.FindNatureOfPaymentByCode("194J(b)")!.SingleTransactionThreshold,
            c.FindNatureOfPaymentByCode("194J(b)")!.CumulativeThreshold));

        var before = PostTds(c, party, expense, 1_00_000m, new DateOnly(2025, 9, 30));
        var after = PostTds(c, party, expense, 1_00_000m, new DateOnly(2025, 10, 1));

        Assert.Equal(1000, before.RateBasisPoints);
        Assert.Equal(Money.FromRupees(10_000m), before.TdsAmount);
        Assert.Equal(200, after.RateBasisPoints);
        Assert.Equal(Money.FromRupees(2_000m), after.TdsAmount);
    }

    /// <summary>
    /// The THRESHOLD is dated too (the vendor's "Rate and Exemption Limit Details"). A dated line from 01-Oct-2025
    /// raises 194J(b)'s single-transaction limb to ₹5,00,000 and drops the cumulative one; a ₹60,000 first fee dated
    /// 01-Oct-2025 then withholds nothing, while the same fee dated 30-Sep-2025 (first line's limbs) withholds.
    /// <para><b>Mutation M1</b> (as above) reddens this too: without the projection the ₹60,000 fee deducts.</para>
    /// </summary>
    [Fact]
    public void The_threshold_of_the_line_in_force_on_the_voucher_date_is_the_one_tested()
    {
        var (c, party, expense) = NewTdsBook();
        AddLine(c, "194J(b)", new NatureOfPaymentRateLine(new DateOnly(2025, 10, 1), 1000, 2000,
            Money.FromRupees(5_00_000m), null));
        var other = AddLedger(c, "Consultant Two", "Sundry Creditors", false);
        other.TdsApplicable = true; other.TdsNatureOfPaymentId = party.TdsNatureOfPaymentId;
        other.DeducteeType = DeducteeType.Firm; other.PartyPan = "AAPFV1234K";

        var early = PostTds(c, party, expense, 60_000m, new DateOnly(2025, 9, 30));
        var late = PostTds(c, other, expense, 60_000m, new DateOnly(2025, 10, 1));

        Assert.Equal(Money.FromRupees(6_000m), early.TdsAmount);
        Assert.Equal(Money.Zero, late.TdsAmount);
    }

    /// <summary>
    /// TCS mirror: 6CE (scrap) at 1% from the books start and 2% from 01-Apr-2026 (the vendor FAQ's own example date
    /// and rate). A ₹1,00,000 sale dated 31-Mar-2026 collects ₹1,000.00; dated 01-Apr-2026 it collects ₹2,000.00.
    /// <para><b>Mutation M2:</b> deleting <c>nature = nature.AsOf(date);</c> in <c>TcsService.Compute</c> → the April
    /// sale collects ₹1,000.00 (red).</para>
    /// </summary>
    [Fact]
    public void Two_tcs_sales_either_side_of_an_applicable_from_date_collect_at_their_own_rates()
    {
        var c = CompanyFactory.CreateSeeded("Dated TCS Co", Fy);
        new TdsTcsService(c).EnableTcs(new TcsConfig { Tan = "MUMA12345B" });
        var scrap = c.FindNatureOfGoodsByCode("6CE")!;
        c.Tcs!.ReplaceNatureOfGoods(scrap.WithRateLine(new NatureOfGoodsRateLine(new DateOnly(2026, 4, 1), 200, 500)));
        var buyer = AddLedger(c, "Buyer", "Sundry Debtors", true);
        buyer.PartyPan = Pan;
        var sales = AddLedger(c, "Scrap Sales", "Sales Accounts", false);

        TcsLineTax Post(DateOnly on)
        {
            var nature = c.FindNatureOfGoodsByCode("6CE")!;
            var col = new TcsService(c).BuildCollection(Money.FromRupees(1_00_000m), Money.Zero, nature, buyer, on);
            var v = new LedgerService(c).Post(new Voucher(Guid.NewGuid(),
                c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Journal).Id, on, new List<EntryLine>
                {
                    new(buyer.Id, Money.FromRupees(1_00_000m) + col.TcsAmount, DrCr.Debit),
                    new(sales.Id, Money.FromRupees(1_00_000m), DrCr.Credit),
                    col.TcsPayableLine!,
                }));
            return v.Lines.Select(l => l.Tcs).OfType<TcsLineTax>().Single();
        }

        var march = Post(new DateOnly(2026, 3, 31));
        var april = Post(new DateOnly(2026, 4, 1));
        Assert.Equal(100, march.RateBasisPoints);
        Assert.Equal(Money.FromRupees(1_000m), march.TcsAmount);
        Assert.Equal(200, april.RateBasisPoints);
        Assert.Equal(Money.FromRupees(2_000m), april.TcsAmount);
    }

    /// <summary>
    /// An alteration of the FIRST line (Ctrl+A on the master form) keeps every dated line, and adding a line never
    /// overwrites one. <para><b>Mutation M3:</b> dropping <c>RateHistory</c> from <c>NatureOfPayment.WithTerms</c> →
    /// the renamed nature has no lines (red). <b>M4:</b> the same in <c>NatureOfGoods.WithTerms</c> (red).</para>
    /// </summary>
    [Fact]
    public void Altering_the_first_line_keeps_every_dated_line()
    {
        var line = new NatureOfPaymentRateLine(new DateOnly(2025, 10, 1), 200, 2000);
        var nop = new NatureOfPayment(Guid.NewGuid(), "195X", "Custom", 1000, 2000, "95X").WithRateLine(line);
        var renamed = nop.WithTerms("195X", "Renamed", 1500, 2000, "95X", null, null);
        Assert.Equal(new[] { line }, renamed.RateHistory);
        Assert.Equal(1500, renamed.RateWithPanBp);

        var gline = new NatureOfGoodsRateLine(new DateOnly(2026, 4, 1), 200, 500);
        var nog = new NatureOfGoods(Guid.NewGuid(), "6CX", "Custom", 100, 500, "6CX").WithRateLine(gline);
        Assert.Equal(new[] { gline }, nog.WithTerms("6CX", "Renamed", 150, 500, "6CX", null).RateHistory);
    }

    /// <summary>
    /// The lookup rule: before the earliest line the master's own first line governs; ON the Applicable-from date the
    /// line governs; with two lines the later one takes over on its own date; lines are kept sorted whatever order
    /// they were added in; a second line on a date that already has one is refused by name.
    /// <para><b>Mutation M5:</b> <c>dateOf(line) &gt; date</c> → <c>&gt;=</c> in <c>RateLineHistory.InForceOn</c> → the
    /// line no longer governs ON its own date (red).</para>
    /// </summary>
    [Fact]
    public void The_line_in_force_is_the_last_one_on_or_before_the_date()
    {
        var nop = new NatureOfPayment(Guid.NewGuid(), "195X", "Custom", 1000, 2000, "95X")
            .WithRateLine(new NatureOfPaymentRateLine(new DateOnly(2026, 4, 1), 300, 2000))
            .WithRateLine(new NatureOfPaymentRateLine(new DateOnly(2025, 10, 1), 200, 2000));

        Assert.Equal(new[] { new DateOnly(2025, 10, 1), new DateOnly(2026, 4, 1) },
            nop.RateHistory.Select(l => l.ApplicableFrom));
        Assert.Equal(1000, nop.AsOf(new DateOnly(2025, 9, 30)).RateWithPanBp);
        Assert.Same(nop, nop.AsOf(new DateOnly(2025, 9, 30)));
        Assert.Equal(200, nop.AsOf(new DateOnly(2025, 10, 1)).RateWithPanBp);
        Assert.Equal(200, nop.AsOf(new DateOnly(2026, 3, 31)).RateWithPanBp);
        Assert.Equal(300, nop.AsOf(new DateOnly(2026, 4, 1)).RateWithPanBp);
        Assert.Equal(300, nop.LatestTerms.RateWithPanBp);
        Assert.Equal(nop.Id, nop.AsOf(new DateOnly(2026, 4, 1)).Id);

        var ex = Assert.Throws<ArgumentException>(() =>
            nop.WithRateLine(new NatureOfPaymentRateLine(new DateOnly(2026, 4, 1), 400, 2000)));
        Assert.Contains("01-Apr-2026", ex.Message, StringComparison.Ordinal);
    }

    /// <summary>A per-month section (§194-I) refuses a Cumulative-FY threshold on a dated line, as its master form does.
    /// <para><b>Mutation M6:</b> deleting the guard in <c>NatureOfPayment.WithRateLine</c> → no throw (red).</para></summary>
    [Fact]
    public void A_per_month_section_refuses_a_cumulative_threshold_on_a_dated_line()
    {
        var c = CompanyFactory.CreateSeeded("Rent Co", Fy);
        new TdsTcsService(c).EnableTds(new TdsConfig { Tan = "MUMA12345B" });
        var rent = c.NaturesOfPayment.First(n => n.ThresholdWindowIsPerMonth);
        Assert.Throws<ArgumentException>(() => rent.WithRateLine(
            new NatureOfPaymentRateLine(new DateOnly(2025, 10, 1), 1000, 2000, null, Money.FromRupees(6_00_000m))));
    }

    /// <summary>
    /// Adding a dated line moves only the vouchers dated ON OR AFTER it: <see cref="NatureOfPaymentRules.VouchersMovedBy"/>
    /// counts the 01-Oct voucher and not the 30-Sep one, so the warning on the history panel names exactly the
    /// vouchers that become unalterable.
    /// </summary>
    [Fact]
    public void A_dated_line_moves_only_the_vouchers_dated_on_or_after_it()
    {
        var (c, party, expense) = NewTdsBook();
        PostTds(c, party, expense, 1_00_000m, new DateOnly(2025, 9, 30));
        PostTds(c, party, expense, 1_00_000m, new DateOnly(2025, 10, 1));
        var j = c.FindNatureOfPaymentByCode("194J(b)")!;
        var withLine = j.WithRateLine(new NatureOfPaymentRateLine(new DateOnly(2025, 10, 1), 200, 2000,
            j.SingleTransactionThreshold, j.CumulativeThreshold));

        var moved = NatureOfPaymentRules.VouchersMovedBy(c, j, withLine);
        Assert.Equal(new[] { new DateOnly(2025, 10, 1) }, moved.Select(v => v.Date));
    }

    /// <summary>
    /// 🔴 <b>T2-186 (1) — THE OLD-VS-NEW HALF OF <c>VouchersMovedBy</c> IS PINNED.</b> A 194J(b) voucher posted at 10% is
    /// already unalterable BY DRIFT once the master is altered to 5% (its re-carve resolves 5%, not the posted 10%). A
    /// LATER alteration that only renames the nature leaves that voucher's outcome exactly where it was (5% before,
    /// 5% after), so it did not cause anything and must not be counted or blamed on it.
    /// <para><b>Mutation M7 (the census entry's M2):</b> deleting
    /// <c>&amp;&amp; (before.RateBasisPoints != after.RateBasisPoints || before.TdsAmount != after.TdsAmount)</c> in
    /// <c>NatureOfPaymentRules.VouchersMovedBy</c> → the voucher is counted (red).</para>
    /// </summary>
    [Fact]
    public void A_voucher_already_unalterable_by_drift_is_not_counted_by_an_alteration_that_does_not_move_it()
    {
        var (c, party, expense) = NewTdsBook();
        var posted = PostTds(c, party, expense, 1_00_000m, new DateOnly(2025, 6, 10));
        Assert.Equal(1000, posted.RateBasisPoints);

        var j = c.FindNatureOfPaymentByCode("194J(b)")!;
        var halved = j.WithTerms(j.SectionCode, j.Name, 500, j.RateWithoutPanBp, j.FvuSectionCode,
            j.SingleTransactionThreshold, j.CumulativeThreshold);
        c.Tds!.ReplaceNatureOfPayment(halved);
        // Precondition, stated: the voucher IS refused by drift now (re-carve 5% != posted 10%).
        var drift = new TdsService(c).ComputeWithholding(posted.AssessableValue, halved, party, new DateOnly(2025, 6, 10),
            postedRateBasisPoints: posted.RateBasisPoints, postedAssessableValue: posted.AssessableValue,
            postedTdsAmount: posted.TdsAmount);
        Assert.NotEqual(posted.RateBasisPoints, drift.RateBasisPoints);

        var renamed = halved.WithTerms(halved.SectionCode, "Professional services (renamed)", 500,
            halved.RateWithoutPanBp, halved.FvuSectionCode, halved.SingleTransactionThreshold, halved.CumulativeThreshold);
        Assert.Empty(NatureOfPaymentRules.VouchersMovedBy(c, halved, renamed));
    }

    /// <summary>
    /// The TDS Not-Deducted advisory measures the shortfall against the threshold IN FORCE on the voucher date, as the
    /// engine tested it. A ₹60,000 fee dated 01-Oct-2025 under a dated ₹5,00,000 single limb shows a ₹5,00,000
    /// threshold, not the first line's.
    /// <para><b>Mutation M8:</b> dropping <c>?.AsOf(v.Date)</c> in <c>TdsNotDeductedReport.Build</c> → the first
    /// line's threshold is shown (red).</para>
    /// </summary>
    [Fact]
    public void The_not_deducted_report_uses_the_threshold_in_force_on_the_voucher_date()
    {
        var (c, party, expense) = NewTdsBook();
        AddLine(c, "194J(b)", new NatureOfPaymentRateLine(new DateOnly(2025, 10, 1), 1000, 2000,
            Money.FromRupees(5_00_000m), null));
        var t = PostTds(c, party, expense, 60_000m, new DateOnly(2025, 10, 1));
        Assert.Equal(Money.Zero, t.TdsAmount);

        var row = Assert.Single(TdsNotDeductedReport.Build(c, new DateOnly(2026, 3, 31)).Rows);
        Assert.Equal(Money.FromRupees(5_00_000m), row.Threshold);
    }

    /// <summary>
    /// TCS mirror of the advisory: a ₹12,00,000 6CL sale dated 01-Oct-2025, under a dated line raising the threshold to
    /// ₹15,00,000, collects nothing and is listed as Not Collected against ₹15,00,000 — the threshold in force on the
    /// sale date, not the first line's ₹10,00,000.
    /// <para><b>Mutation M23:</b> dropping <c>?.AsOf(v.Date)</c> in <c>TcsNotCollectedReport.Build</c> → ₹10,00,000 is
    /// shown (red).</para>
    /// </summary>
    [Fact]
    public void The_not_collected_report_uses_the_threshold_in_force_on_the_sale_date()
    {
        var c = CompanyFactory.CreateSeeded("Dated TCS Report Co", Fy);
        new TdsTcsService(c).EnableTcs(new TcsConfig { Tan = "MUMA12345B" });
        var mv = c.FindNatureOfGoodsByCode("6CL")!;
        c.Tcs!.ReplaceNatureOfGoods(mv.WithRateLine(
            new NatureOfGoodsRateLine(new DateOnly(2025, 10, 1), 100, 500, Money.FromRupees(15_00_000m))));
        var buyer = AddLedger(c, "Car Buyer", "Sundry Debtors", true);
        buyer.PartyPan = Pan;
        var sales = AddLedger(c, "Vehicle Sales", "Sales Accounts", false);
        var on = new DateOnly(2025, 10, 1);
        var value = Money.FromRupees(12_00_000m);
        var col = new TcsService(c).BuildCollection(value, Money.Zero, c.FindNatureOfGoodsByCode("6CL")!, buyer, on);
        Assert.Equal(Money.Zero, col.TcsAmount);   // ₹12,00,000 is under the dated ₹15,00,000 line
        new LedgerService(c).Post(new Voucher(Guid.NewGuid(),
            c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Journal).Id, on, new List<EntryLine>
            {
                new(buyer.Id, value, DrCr.Debit, tcs: col.Detail),
                new(sales.Id, value, DrCr.Credit),
            }));

        var row = Assert.Single(TcsNotCollectedReport.Build(c, new DateOnly(2026, 3, 31)).Rows);
        Assert.Equal(Money.FromRupees(15_00_000m), row.Threshold);
    }
}
