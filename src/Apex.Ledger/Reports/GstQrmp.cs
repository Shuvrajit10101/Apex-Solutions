using Apex.Ledger.Domain;

namespace Apex.Ledger.Reports;

/// <summary>
/// The <b>M1 / M2 PMT-06 monthly-tax suggestion</b> for a QRMP filer (Phase 9 slice 8b; RQ-17; DP-19; A14-CONFIRMED).
/// A QRMP filer files GSTR-1 + GSTR-3B <b>quarterly</b> but <b>pays tax monthly</b> for the first two months of each
/// quarter (M1, M2) via a PMT-06 challan. This is a <b>pure, advisory projection</b> — S8b posts nothing; the actual
/// challan is booked by the S7 <see cref="Services.GstDepositService"/>. It surfaces the deposit computed <b>both</b>
/// fixed-sum ways plus the self-assessment method (the filer picks one):
/// <list type="bullet">
///   <item><b>Fixed-sum 35% of the preceding quarter's cash</b> — 35% of the tax paid <b>in cash</b> in the immediately
///     preceding <b>quarter</b> (the basis when the prior period was <b>quarterly</b>).</item>
///   <item><b>Fixed-sum 100% of the preceding quarter's last month's cash</b> — 100% of the cash tax of the <b>last
///     month</b> of the preceding quarter (the basis when the prior period was <b>monthly</b>). Both bases are shown; the
///     filer applies whichever matches its prior-period type — S8b never applies 35% unconditionally.</item>
///   <item><b>Self-assessment</b> — the month's forward output tax (<see cref="GstOutputLiability"/>: GSTR-3B 3.1(a) and
///     3.1(b), net advances included) less the available ITC (forward
///     4(A)(5) + the matching RCM ITC 4(A)(1)/(2)/(3) + ISD credit received 4(A)(4)), floored at zero, <b>plus</b>
///     the reverse-charge output liability added on top as a cash-only
///     floor (§49(4): RCM output is never discharged by ITC). Cess is excluded consistently across all three methods
///     (GSTR-3B carries no forward output-cess field), so no method silently counts cess while another drops it.</item>
/// </list>
/// <see cref="AlreadyDeposited"/> reconciles the suggestion to the S7 challans actually deposited in the month (the M3
/// quarterly GSTR-3B nets the M1/M2 cash already paid). "Cash paid" counts only the <b>Tax</b> minor-head PMT-06 challans
/// (an interest / late-fee deposit is not tax, DP-34). Deterministic, paisa-exact.
/// </summary>
public sealed record GstPmt06Suggestion(
    DateOnly MonthFrom,
    DateOnly MonthTo,
    Money FixedSum35PercentPriorQuarter,
    Money FixedSum100PercentLastMonth,
    Money SelfAssessment,
    Money AlreadyDeposited);

/// <summary>
/// One <b>IFF (Invoice Furnishing Facility)</b> window for M1 or M2 of a QRMP quarter (Phase 9 slice 8b; RQ-17; DP-19).
/// IFF is the <b>optional</b> upload of the invoices issued to registered persons that a QRMP filer may furnish for the first
/// two months of a quarter (capped ₹50 lakh/month, filed by the 13th of the succeeding month) so the recipient sees the ITC
/// early. It is a <b>subset of the quarterly GSTR-1</b>: an invoice furnished via IFF is <b>not</b> re-entered in the
/// quarterly return (see <see cref="GstQrmpQuarter.QuarterlyResidualB2B"/>). B2C, exports and the residual (M3) invoices
/// always go in the quarterly GSTR-1. The rows are the month's own GSTR-1 rows (never recomputed).
///
/// <para>🔴 <b>T2-250 (wave 21, track rc; IV-680) — THE SEZ INVOICES ARE ON IT, WITH AND WITHOUT PAYMENT.</b> The window listed
/// <see cref="Gstr1.B2B"/> alone, which holds only invoices that posted tax, so a supply to an SEZ unit under LUT (GSTR-1
/// Table 6B at rate 0, since wave 20) was not on the IFF at all. <see cref="B2B"/> is now Table 4A as filed and
/// <see cref="Sez"/> is Table 6B as filed, so the IFF foots with those two tables of the month's GSTR-1.
/// <b>Ground, read by content 2026-12-25.</b> CGST Rules rule 59(5) (taxinformation.cbic.gov.in, rule59_v1.00): the details
/// furnished using the IFF "shall include the - invoice wise details of inter-State and intra-State supplies made to the
/// registered persons" and the "debit and credit notes, if any, issued during the month for such invoices issued previously".
/// Vendor, help.tallysolutions.com/tally-prime/gstr-1/uploading-to-iff-for-qrmp-dealers-tally/ (last updated November 24,
/// 2026): "For the first two months of a quarter, export only the following sections: B2B Invoices (4A, 4B, 4C, 6B, 6C)",
/// "Credit/Debit Notes (Registered) (9B – CDNR)", "Amended B2B Invoices (9A – B2BA)", "Amended Credit/Debit Notes (Registered)
/// (9C – CDNRA)". An export (6A) is to no registered person and is on neither list, so it stays off the IFF.</para>
/// </summary>
/// <param name="B2B"><see cref="Gstr1.Table4A"/> for the month.</param>
/// <param name="TaxableValue">Σ taxable value of <paramref name="B2B"/> and <see cref="Sez"/>.</param>
public sealed record GstIffWindow(
    DateOnly From,
    DateOnly To,
    IReadOnlyList<Gstr1B2BRow> B2B,
    Money TaxableValue,
    bool ExceedsCap)
{
    /// <summary>The IFF monthly cap — ₹50 lakh of invoice value (A14-CONFIRMED).</summary>
    public const decimal MonthlyCapRupees = 5_000_000m;

    /// <summary><see cref="Gstr1.Table6B"/> for the month: one row per rate of each SEZ invoice, and a row at rate 0 for
    /// whatever on it bore no tax (LUT / bond). Empty when the book has no SEZ supply (ER-13).</summary>
    public IReadOnlyList<Gstr1ZeroRatedRow> Sez { get; init; } = [];

    /// <summary>The number of invoices eligible to be furnished via IFF this month: Table 4A's, and Table 6B's counted once
    /// each however many rates they carry.</summary>
    public int InvoiceCount => B2B.Count + GstQrmp.InvoicesIn(Sez);
}

/// <summary>
/// One QRMP <b>quarter</b> (Phase 9 slice 8b): the quarterly GSTR-1 / GSTR-3B return window, the M1/M2 IFF B2B windows,
/// the M3-only residual B2B that goes in the quarterly GSTR-1 (so the IFF-furnished M1/M2 B2B is never double-counted),
/// and the M1/M2 PMT-06 monthly-tax suggestions.
/// </summary>
/// <param name="QuarterlyResidualB2B"><see cref="Gstr1.Table4A"/> for M3.</param>
public sealed record GstQrmpQuarter(
    int Index,
    DateOnly From,
    DateOnly To,
    GstIffWindow Month1Iff,
    GstIffWindow Month2Iff,
    IReadOnlyList<Gstr1B2BRow> QuarterlyResidualB2B,
    GstPmt06Suggestion Month1Pmt06,
    GstPmt06Suggestion Month2Pmt06)
{
    /// <summary>T2-250: <see cref="Gstr1.Table6B"/> for M3, the SEZ half of the residual (see <see cref="GstIffWindow.Sez"/>).</summary>
    public IReadOnlyList<Gstr1ZeroRatedRow> QuarterlyResidualSez { get; init; } = [];
}

/// <summary>
/// <b>QRMP</b> (Quarterly-Return-Monthly-Payment) cadence projection (Phase 9 slice 8b; RQ-17; DP-19). A pure, read-only
/// projection over the <b>existing</b> <see cref="GstConfig.Periodicity"/> election (persisted today as
/// <c>companies.gst_periodicity</c>) — <b>no schema</b>. For a Regular filer whose <see cref="GstReturnPeriodicity"/> is
/// <c>Quarterly</c> it lays out the FY's four quarters, and for each the M1/M2 IFF B2B windows + the M1/M2 PMT-06
/// suggestions (both fixed-sum bases + self-assessment). A <b>Monthly</b> filer (and a Composition / GST-off company)
/// yields a <b>not-applicable</b> (empty) projection, so ER-13 is automatic. Deterministic, paisa-exact; posts nothing.
/// </summary>
public sealed record GstQrmp(
    DateOnly From,
    DateOnly To,
    bool Applicable,
    IReadOnlyList<GstQrmpQuarter> Quarters)
{
    /// <summary>Builds the QRMP/IFF cadence for a Quarterly-filing Regular company over the FY <c>[fyFrom, fyTo]</c>; a
    /// Monthly filer / Composition / GST-off company yields a not-applicable (empty) projection (ER-13).</summary>
    public static GstQrmp Build(Company company, DateOnly fyFrom, DateOnly fyTo)
    {
        ArgumentNullException.ThrowIfNull(company);

        // QRMP is the Quarterly-Return-Monthly-Payment scheme for a REGULAR filer who elected Quarterly periodicity
        // (AATO ≤ ₹5 cr). A Monthly filer pays + files monthly (no QRMP), and a Composition dealer files CMP-08 / GSTR-4
        // (not GSTR-1/3B) — both, and a GST-off company, yield a not-applicable (empty) projection ⇒ ER-13 is automatic.
        if (!company.GstEnabled
            || company.Gst?.RegistrationType != GstRegistrationType.Regular
            || company.Gst?.Periodicity != GstReturnPeriodicity.Quarterly)
            return new GstQrmp(fyFrom, fyTo, false, []);

        var quarters = new List<GstQrmpQuarter>(4);
        for (var i = 0; i < 4; i++)
        {
            var qFrom = fyFrom.AddMonths(3 * i);
            var qTo = fyFrom.AddMonths(3 * (i + 1)).AddDays(-1);
            var m1From = qFrom;
            var m1To = qFrom.AddMonths(1).AddDays(-1);
            var m2From = qFrom.AddMonths(1);
            var m2To = qFrom.AddMonths(2).AddDays(-1);
            var m3From = qFrom.AddMonths(2);
            var m3To = qTo;

            // The immediately preceding quarter (the fixed-sum 35% basis) and its LAST month (the 100% basis).
            var pqFrom = qFrom.AddMonths(-3);
            var pqTo = qFrom.AddDays(-1);
            var pqLastMonthFrom = qFrom.AddMonths(-1);

            var m1Iff = BuildIff(company, m1From, m1To);
            var m2Iff = BuildIff(company, m2From, m2To);
            // The quarterly GSTR-1 carries only the M3 (residual) B2B — the M1/M2 B2B was furnished via IFF (no
            // double-count). B2C and everything else still go in the quarterly GSTR-1 (out of scope of this residual list).
            // T2-250: Table 4A and Table 6B as filed, the same cut the IFF windows make.
            var m3 = Gstr1.Build(company, m3From, m3To);
            var residual = m3.Table4A;

            var m1Pmt = BuildPmt06(company, m1From, m1To, pqFrom, pqTo, pqLastMonthFrom);
            var m2Pmt = BuildPmt06(company, m2From, m2To, pqFrom, pqTo, pqLastMonthFrom);

            quarters.Add(new GstQrmpQuarter(i + 1, qFrom, qTo, m1Iff, m2Iff, residual, m1Pmt, m2Pmt)
                { QuarterlyResidualSez = m3.Table6B });
        }

        return new GstQrmp(fyFrom, fyTo, true, quarters);
    }

    /// <summary>The IFF rows for a month: the month's GSTR-1 Table 4A and Table 6B exactly as filed (B2C and exports
    /// excluded), their Σ taxable value, and the ₹50 lakh cap flag. T2-250: it read <see cref="Gstr1.B2B"/> alone, so an SEZ
    /// supply under LUT was missing.</summary>
    private static GstIffWindow BuildIff(Company company, DateOnly from, DateOnly to)
    {
        var month = Gstr1.Build(company, from, to);
        var b2b = month.Table4A;
        var sez = month.Table6B;
        var taxable = b2b.Sum(r => r.TaxableValue.Amount) + sez.Sum(r => r.TaxableValue.Amount);
        return new GstIffWindow(from, to, b2b, new Money(taxable), taxable > GstIffWindow.MonthlyCapRupees) { Sez = sez };
    }

    /// <summary>The number of invoices behind a Table 6 section, which holds one row per rate.</summary>
    internal static int InvoicesIn(IReadOnlyList<Gstr1ZeroRatedRow> rows) =>
        rows.Select(r => (r.PartyGstin, r.PartyName, r.InvoiceNumber, r.InvoiceDate, r.RawNumber)).Distinct().Count();

    /// <summary>The M1/M2 PMT-06 suggestion: the fixed-sum 35%-of-preceding-quarter-cash and 100%-of-last-month-cash
    /// bases, the self-assessment net cash liability for the month, and the cash actually deposited in the month.</summary>
    private static GstPmt06Suggestion BuildPmt06(
        Company company, DateOnly monthFrom, DateOnly monthTo, DateOnly priorQuarterFrom, DateOnly priorQuarterTo,
        DateOnly priorQuarterLastMonthFrom)
    {
        var priorQuarterCash = TaxCashDeposited(company, priorQuarterFrom, priorQuarterTo);
        var lastMonthCash = TaxCashDeposited(company, priorQuarterLastMonthFrom, priorQuarterTo);

        // Self-assessment = the month's suggested cash deposit. ITC (forward + the matching RCM ITC + ISD) may reduce ONLY the
        // FORWARD output tax, floored at zero (a credit surplus carries forward, it is not a negative payment). The
        // reverse-charge output liability is CASH-ONLY (§49(4)/§2(82); ER-3): it can NEVER be discharged by ITC — not even
        // the matching RCM ITC (which itself only carries forward / offsets OTHER forward output) — so it is added on TOP
        // as a cash-only floor, mirroring the authoritative poster GstSetOffService (which layers cashRcm over the credit
        // steps). Cess is excluded consistently across all three methods: GSTR-3B exposes no forward output-cess field
        // (the accepted S1/3B gap — not fixed by a schema change here), so this light advisory drops cess everywhere
        // rather than counting it in one method while dropping it in another (see TaxCashDeposited).
        var m = Gstr3b.Build(company, monthFrom, monthTo);

        // 🔴 REVIEW FIX (wave 46 wave-3, track gstscope). THE TABLE 4(A)(4) ISD TERM BELONGS IN THIS SUBTRAHEND AND
        // WAS MISSING. The ISD-receipt slice added Itc4A4Isd* to the monthly GSTR-3B and carried it into Table 4(C),
        // the on-screen 3B, the annual return and the filed offline JSON — and not into this advisory, which is the
        // one place the figure becomes a CASH DEPOSIT the filer actually makes. Measured on the reviewer's fixture:
        // ₹18,000.00 of forward output tax against ₹14,000.00 of ISD credit availed in the same month's 3B
        // suggested a PMT-06 deposit of ₹18,000.00 instead of ₹4,000.00 — 4.5x the cash due, with the credit sitting
        // unused in the electronic credit ledger.
        //
        // It is credit the ledger genuinely holds: an ISD receipt DEBITS the Input {head} ledgers, so
        // ElectronicLedgersView — the pool the Run Set-Off screen actually posts from — already counts it, and this
        // advisory therefore disagreed with the authoritative poster beside it.
        //
        // The three terms are DISJOINT BY CONSTRUCTION, so nothing is counted twice: TotalItc is 4(A)(5) alone,
        // TotalRcmItc is 4(A)(1)/(2)/(3), and TotalItc4A4Isd is 4(A)(4) — an ISD receipt is a Journal-base stat
        // adjustment, which Gstr3b.ReadSide excludes from 4(A)(5). All three drop cess, as this advisory does
        // everywhere (see the paragraph above and TaxCashDeposited).
        // T2-237: the output side is the filed 3.1(a) + 3.1(b) tax, net advances included, a head never below zero. A
        // quarterly filer's tax period is the quarter, so earlier periods are netted by whole quarters (IV-638).
        var liability = GstOutputLiability.Build(company, monthFrom, monthTo, priorPeriodsAreQuarters: true);
        var forwardNet = Math.Max(
            0m,
            liability.Payable.Total - (m.TotalItc.Amount + m.TotalRcmItc.Amount + m.TotalItc4A4Isd.Amount));
        var self = forwardNet + m.TotalRcmOutward.Amount;

        return new GstPmt06Suggestion(
            monthFrom, monthTo,
            new Money(Round(priorQuarterCash * 0.35m)),
            new Money(lastMonthCash),
            new Money(self),
            new Money(TaxCashDeposited(company, monthFrom, monthTo)));
    }

    /// <summary>Σ the <b>Tax</b> minor-head PMT-06 challan deposits made in <c>[from, to]</c> (the "cash paid" basis). An
    /// interest / late-fee / penalty deposit is NOT tax paid (DP-34), so it is excluded — mirroring GSTR-9 Table 9. The
    /// <b>Cess</b> major head is likewise excluded so the three PMT-06 methods treat Compensation Cess CONSISTENTLY: the
    /// self-assessment drops cess (GSTR-3B exposes no forward output-cess field — the accepted S1/3B gap, not fixed by a
    /// schema change here), so the fixed-sum + already-deposited cash bases must drop it too, else one method would
    /// silently count cess while another dropped it. RCM cess, like all RCM output, is cash-only and out of this advisory
    /// (ER-2/ER-3).</summary>
    private static decimal TaxCashDeposited(Company company, DateOnly from, DateOnly to)
    {
        var sum = 0m;
        foreach (var ch in company.GstChallans)
            if (ch.MinorHead == GstMinorHead.Tax && ch.MajorHead != GstTaxHead.Cess
                && ch.DepositDate >= from && ch.DepositDate <= to
                && Services.GstDepositService.ChallanCountsAsDeposited(company, ch))   // IV-398: Optional / Cancelled deposit paid nothing
                sum += ch.Amount.Amount;
        return sum;
    }

    private static decimal Round(decimal x) => Math.Round(x, 2, MidpointRounding.AwayFromZero);
}
