using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Reports;
using Apex.Ledger.Services;
using Xunit;
using Domain = Apex.Ledger.Domain;

namespace Apex.Ledger.Tests;

/// <summary>
/// 🔴 <b>T2-188 (WAVE 15, TRACK kb, SCHEMA v73) — THE F12 <i>ALLOW TRANSPORTER CATEGORY</i> OPTION ON A NATURE OF
/// PAYMENT, AND ITS EFFECT ON A §194C DEDUCTION AND ON FORM 26Q.</b>
///
/// <para><b>Vendor ground (R7, ruling 14)</b>, help.tallysolutions.com/create-tds-masters/ (last updated 2026-11-18),
/// opened by content 2026-12-03: <i>"Press F12 (Configure)."</i> and <i>"Set Allow transporter category to Yes, to
/// capture the value of transaction recorded with party having PAN, under Exempt in lieu of PAN available in Form
/// 26Q."</i> The page does not say how a party is marked as a transporter; the party flag is OURS (IV-443).</para>
///
/// <para>What this file proves on the engine: a declared transporter WITH a PAN under a nature with the option on
/// deducts nothing from the first rupee (above both §194C limbs), the posted line is stamped
/// <see cref="TdsLineTax.ExemptInLieuOfPan"/>, Form 26Q reports it under Exempt in lieu of PAN and NOT as a deductee
/// row, and the TDS-not-deducted / nature-summary reports do not call it "below threshold". Each of the three
/// conditions (option, party flag, PAN) is necessary: without any one of them the ordinary deduction runs.</para>
/// </summary>
public class TransporterCategoryTests
{
    private const string ValidTan = "MUMA12345B";
    private const string Pan = "AAPFU0939F";
    private static readonly DateOnly Fy = new(2025, 4, 1);
    private static readonly DateOnly On = new(2025, 5, 10);

    private static Company NewCompany(bool allowTransporterCategory)
    {
        var c = CompanyFactory.CreateSeeded("Transport Co", Fy);
        new TdsTcsService(c).EnableTds(new TdsConfig { Tan = ValidTan, DeductorType = DeductorType.Company });
        var nop = c.FindNatureOfPaymentByCode("194C")!;
        c.Tds!.ReplaceNatureOfPayment(nop.WithAllowTransporterCategory(allowTransporterCategory));
        return c;
    }

    private static Domain.Ledger Party(Company c, bool transporter, string? pan = Pan, string name = "Road Carriers")
    {
        var l = new Domain.Ledger(Guid.NewGuid(), name, c.FindGroupByName("Sundry Creditors")!.Id, Money.Zero, false)
        {
            TdsApplicable = true, TdsNatureOfPaymentId = c.FindNatureOfPaymentByCode("194C")!.Id,
            DeducteeType = DeducteeType.Firm, PartyPan = pan, IsTransporter = transporter,
        };
        c.AddLedger(l);
        return l;
    }

    /// <summary>Posts a ₹2,00,000 freight bill (above BOTH §194C limbs: ₹30,000 single and ₹1,00,000 aggregate).</summary>
    private static Voucher PostFreight(Company c, Domain.Ledger party, DateOnly? on = null)
    {
        var freight = c.FindLedgerByName("Freight Inward") ?? AddExpense(c, "Freight Inward");
        var nop = c.FindNatureOfPaymentByCode("194C")!;
        var gross = Money.FromRupees(2_00_000m);
        var carve = new TdsService(c).BuildCarveOut(gross, gross, nop, party, on ?? On);
        var lines = new List<EntryLine> { new(freight.Id, gross, DrCr.Debit), carve.PartyLine };
        if (carve.TdsPayableLine is { } p) lines.Add(p);
        return new LedgerService(c).Post(new Voucher(Guid.NewGuid(),
            c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Journal).Id, on ?? On, lines));
    }

    private static Domain.Ledger AddExpense(Company c, string name)
    {
        var l = new Domain.Ledger(Guid.NewGuid(), name, c.FindGroupByName("Indirect Expenses")!.Id, Money.Zero, true);
        c.AddLedger(l);
        return l;
    }

    private static TdsLineTax Tds(Voucher v) => v.Lines.Select(l => l.Tds).OfType<TdsLineTax>().Single();

    /// <summary>
    /// 🔴 THE CARVE-OUT. Option on + transporter + PAN: ₹2,00,000 credited, NOTHING deducted, no TDS Payable leg, the
    /// party credited the full gross, the line stamped Exempt in lieu of PAN with PAN applied.
    /// <para><b>Mutation K1:</b> deleting the <c>if (nature.AllowTransporterCategory &amp;&amp; deductee.IsTransporter
    /// &amp;&amp; panApplied)</c> early return in <c>TdsService.ComputeWithholding</c> → ₹4,000 deducted (red).</para>
    /// </summary>
    [Fact]
    public void A_declared_transporter_with_pan_under_an_allowing_nature_deducts_nothing_and_is_stamped_exempt()
    {
        var c = NewCompany(allowTransporterCategory: true);
        var party = Party(c, transporter: true);
        var v = PostFreight(c, party);
        var t = Tds(v);
        Assert.Equal(Money.Zero, t.TdsAmount);
        Assert.True(t.ExemptInLieuOfPan);
        Assert.True(t.PanApplied);
        Assert.Equal(Money.FromRupees(2_00_000m), t.AssessableValue);
        var partyLine = v.Lines.Single(l => l.LedgerId == party.Id);
        Assert.Equal(Money.FromRupees(2_00_000m), partyLine.Amount);
        Assert.Equal(2, v.Lines.Count);   // no TDS Payable leg
    }

    /// <summary>Each of the three conditions is necessary: option off, party not a transporter, or no PAN → the
    /// ordinary deduction (2% on a firm with PAN = ₹4,000; 20% without PAN = ₹40,000) and no stamp.
    /// <para><b>Mutations:</b> K2 dropping <c>deductee.IsTransporter</c> from the condition → the non-transporter case
    /// deducts 0 (red); K3 dropping <c>panApplied</c> → the no-PAN case deducts 0 (red); K4 dropping
    /// <c>nature.AllowTransporterCategory</c> → the option-off case deducts 0 (red).</para></summary>
    [Theory]
    [InlineData(false, true, true, 4_000)]
    [InlineData(true, false, true, 4_000)]
    [InlineData(true, true, false, 40_000)]
    public void Without_any_one_condition_the_ordinary_deduction_runs(bool option, bool transporter, bool hasPan, int expectedTds)
    {
        var c = NewCompany(allowTransporterCategory: option);
        var party = Party(c, transporter, hasPan ? Pan : null);
        var t = Tds(PostFreight(c, party));
        Assert.Equal(Money.FromRupees(expectedTds), t.TdsAmount);
        Assert.False(t.ExemptInLieuOfPan);
    }

    /// <summary>
    /// 🔴 FORM 26Q. The exempt transaction is reported under <see cref="Form26Q.ExemptInLieuOfPan"/> with its value
    /// and TDS 0, and is NOT a deductee row (no challan can discharge it; the FVU and Form 16A read Deductees). An
    /// ordinary deduction in the same quarter stays in Deductees.
    /// <para><b>Mutation K5:</b> restoring <c>if (t.TdsAmount.Amount &lt;= 0m) continue;</c> in
    /// <c>Form26Q.CollectDeductions</c> → the exempt list is empty (red). <b>K6:</b> routing exempt units into the
    /// deductee list (<c>(false ? exemptInLieuOfPan : units)</c>) → a nil deductee row appears (red).</para>
    /// </summary>
    [Fact]
    public void Form_26Q_reports_the_transporter_under_exempt_in_lieu_of_pan_and_not_as_a_deductee()
    {
        var c = NewCompany(allowTransporterCategory: true);
        var transporter = Party(c, transporter: true);
        var contractor = Party(c, transporter: false, name: "Civil Works");
        PostFreight(c, transporter);
        PostFreight(c, contractor);

        var q = Form26Q.Build(c, 2025, 1);
        var row = Assert.Single(q.ExemptInLieuOfPan);
        Assert.Equal("Road Carriers", row.DeducteeName);
        Assert.Equal(Pan, row.DeducteePan);
        Assert.Equal(Money.FromRupees(2_00_000m), row.AmountPaid);
        Assert.Equal(Money.Zero, row.TdsAmount);
        Assert.True(row.ExemptInLieuOfPan);
        Assert.Equal(Money.FromRupees(2_00_000m), q.TotalExemptInLieuOfPan);

        var deductee = Assert.Single(q.Deductees);
        Assert.Equal("Civil Works", deductee.DeducteeName);
        Assert.Equal(Money.FromRupees(4_000m), deductee.TdsAmount);
        Assert.Equal("Exempt in lieu of PAN", Form26QDeducteeRow.ExemptInLieuOfPanLabel);
    }

    /// <summary>A quarter whose only TDS activity is an exempt transporter payment is NOT empty.
    /// <para><b>Mutation K7:</b> dropping <c>&amp;&amp; ExemptInLieuOfPan.Count == 0</c> from <c>Form26Q.IsEmpty</c> →
    /// true (red).</para></summary>
    [Fact]
    public void A_quarter_with_only_an_exempt_transporter_payment_is_not_empty()
    {
        var c = NewCompany(allowTransporterCategory: true);
        PostFreight(c, Party(c, transporter: true));
        var q = Form26Q.Build(c, 2025, 1);
        Assert.Empty(q.Deductees);
        Assert.False(q.IsEmpty);
        Assert.True(Form26Q.Build(c, 2025, 2).IsEmpty);   // the next quarter has nothing
    }

    /// <summary>
    /// The exception reports: an exempt payment is not "applicable but below threshold" — TDS Not Deducted omits it
    /// and the nature summary does not count it as a below-threshold transaction (its assessable still counts).
    /// <para><b>Mutations:</b> K8 deleting <c>if (t.ExemptInLieuOfPan) continue;</c> in <c>TdsNotDeductedReport.Build</c>
    /// → a row appears (red); K9 making the summary count unconditional → count 1 (red).</para>
    /// </summary>
    [Fact]
    public void The_exception_reports_do_not_call_an_exempt_transporter_payment_below_threshold()
    {
        var c = NewCompany(allowTransporterCategory: true);
        PostFreight(c, Party(c, transporter: true));
        var asOf = new DateOnly(2026, 3, 31);
        Assert.Empty(TdsNotDeductedReport.Build(c, asOf).Rows);
        var summary = Assert.Single(TdsNatureSummaryReport.Build(c, asOf).Rows);
        Assert.Equal(0, summary.BelowThresholdCount);
        Assert.Equal(Money.FromRupees(2_00_000m), summary.Assessable);
    }

    /// <summary>The option travels through every copy the master makes of itself: the dated-line resolver, a rate
    /// line appended by Ctrl+I, and a first-line alteration.
    /// <para><b>Mutation K10:</b> dropping <c>AllowTransporterCategory</c> from <c>AsOf</c>'s rebuild → a voucher dated
    /// after a dated line deducts (red here and in the engine).</para></summary>
    [Fact]
    public void The_option_survives_as_of_with_rate_line_and_with_terms()
    {
        var c = NewCompany(allowTransporterCategory: true);
        var nop = c.FindNatureOfPaymentByCode("194C")!;
        var dated = nop.WithRateLine(new NatureOfPaymentRateLine(new DateOnly(2025, 10, 1), 150, 2000,
            nop.SingleTransactionThreshold, nop.CumulativeThreshold));
        Assert.True(dated.AllowTransporterCategory);
        Assert.True(dated.AsOf(new DateOnly(2025, 11, 1)).AllowTransporterCategory);
        Assert.True(dated.WithTerms(nop.SectionCode, "Renamed", 100, 2000, nop.FvuSectionCode,
            nop.SingleTransactionThreshold, nop.CumulativeThreshold, null).AllowTransporterCategory);
        Assert.False(dated.WithAllowTransporterCategory(false).AllowTransporterCategory);
        Assert.Single(dated.WithAllowTransporterCategory(false).RateHistory);

        c.Tds!.ReplaceNatureOfPayment(dated);
        var t = Tds(PostFreight(c, Party(c, transporter: true), new DateOnly(2025, 11, 1)));
        Assert.True(t.ExemptInLieuOfPan);
        Assert.Equal(Money.Zero, t.TdsAmount);
    }

    /// <summary>The stamp cannot be forged onto a line that deducted, or onto one without a PAN.</summary>
    [Fact]
    public void The_stamp_refuses_a_deduction_or_a_missing_pan()
    {
        var id = Guid.NewGuid();
        Assert.Throws<ArgumentException>(() => new TdsLineTax(id, "194C", Money.FromRupees(100m), 200,
            Money.FromRupees(2m), Guid.NewGuid(), panApplied: true, exemptInLieuOfPan: true));
        Assert.Throws<ArgumentException>(() => new TdsLineTax(id, "194C", Money.FromRupees(100m), 2000,
            Money.Zero, Guid.NewGuid(), panApplied: false, exemptInLieuOfPan: true));
    }
}
