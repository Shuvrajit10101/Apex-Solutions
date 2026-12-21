using Apex.Ledger.Domain;
using Apex.Ledger.Services;

namespace Apex.Ledger.Reports;

/// <summary>The sections of the GST annual computation that drill to a monthly summary and on to vouchers
/// (census 6.12 O1, wave 16 track la, IV-458).</summary>
public enum GstAnnualSection
{
    /// <summary>GSTR-9 Table 4 — outward supplies on which tax is payable (forward charge, net of notes).</summary>
    OutwardTaxable,
    /// <summary>GSTR-9 Table 4G — inward supplies on which tax is payable on reverse charge.</summary>
    InwardReverseCharge,
    /// <summary>GSTR-9 Table 5 — outward supplies on which tax is not payable (exempt / nil / non-GST).</summary>
    OutwardNotTaxable,
    /// <summary>GSTR-9 Table 6 — input tax credit availed.</summary>
    ItcAvailed,
    /// <summary>GSTR-9 Table 6H — input tax credit reclaimed (wave 17 mc; not part of the Table 6 figure here).</summary>
    ItcReclaimed,
    /// <summary>GSTR-9 Table 7 — input tax credit reversed and ineligible credit declared (wave 17 mc, T2-200 (4)).</summary>
    ItcReversed,
    /// <summary>GSTR-9 Table 4F — advances on which tax has been paid but invoice has not been issued (wave 18 nd,
    /// T2-211). Read off GSTR-1 Tables 11A / 11B, not off GSTR-3B.</summary>
    Advances,
    /// <summary>GSTR-9 Table 5C (net of 5H / 5I) — outward supplies on which the recipient pays reverse charge (wave 18
    /// nd, T2-211). Read off GSTR-1 Table 4B, not off GSTR-3B.</summary>
    OutwardReverseCharge,
}

/// <summary>One set of annual-computation figures: taxable value and the four tax heads.</summary>
public sealed record GstAnnualFigures(Money Taxable, Money Igst, Money Cgst, Money Sgst, Money Cess)
{
    /// <summary>All-zero figures.</summary>
    public static readonly GstAnnualFigures Zero = new(Money.Zero, Money.Zero, Money.Zero, Money.Zero, Money.Zero);

    /// <summary>IGST + CGST + SGST/UTGST. Cess is ring-fenced in its own column (ER-2), as on GSTR-9.</summary>
    public Money TotalTax => new(Igst.Amount + Cgst.Amount + Sgst.Amount);

    /// <summary>True when every figure is zero.</summary>
    public bool IsZero => Taxable.Amount == 0m && Igst.Amount == 0m && Cgst.Amount == 0m && Sgst.Amount == 0m
                          && Cess.Amount == 0m;

    /// <summary>Figure-wise sum.</summary>
    public GstAnnualFigures Plus(GstAnnualFigures o) => new(
        new Money(Taxable.Amount + o.Taxable.Amount), new Money(Igst.Amount + o.Igst.Amount),
        new Money(Cgst.Amount + o.Cgst.Amount), new Money(Sgst.Amount + o.Sgst.Amount),
        new Money(Cess.Amount + o.Cess.Amount));

    /// <summary>Figure-wise difference.</summary>
    public GstAnnualFigures Minus(GstAnnualFigures o) => new(
        new Money(Taxable.Amount - o.Taxable.Amount), new Money(Igst.Amount - o.Igst.Amount),
        new Money(Cgst.Amount - o.Cgst.Amount), new Money(Sgst.Amount - o.Sgst.Amount),
        new Money(Cess.Amount - o.Cess.Amount));
}

/// <summary>One month of a section's monthly summary.</summary>
public sealed record GstAnnualMonthRow(DateOnly From, DateOnly To, GstAnnualFigures Figures);

/// <summary>One voucher of a section's voucher register, with its contribution to the month's figure.</summary>
public sealed record GstAnnualVoucherRow(
    Guid VoucherId, DateOnly Date, string Number, string VoucherType, string Party, GstAnnualFigures Figures);

/// <summary>A section's voucher register for one month: the voucher rows, the month's figure from GSTR-3B, and the
/// part of that figure no voucher row carries (zero when every rupee is attributed).</summary>
public sealed record GstAnnualRegister(
    IReadOnlyList<GstAnnualVoucherRow> Rows, GstAnnualFigures MonthFigure, GstAnnualFigures Unattributed);

/// <summary>One HSN/SAC row at one rate (census 6.12 O4: "each rate is shown separately").</summary>
public sealed record GstAnnualHsnRow(
    string HsnSac, string Description, int RateBasisPoints, string? Uqc, decimal Quantity, GstAnnualFigures Figures)
{
    /// <summary>The row's Type of Supply (T2-201): <c>Goods</c>, <c>Services</c>, or both when one code carries both.</summary>
    public string TypeOfSupply { get; init; } = string.Empty;
}

/// <summary>One voucher's contribution to one HSN/SAC row at one rate.</summary>
public sealed record GstAnnualHsnVoucherRow(
    Guid VoucherId, DateOnly Date, string Number, string VoucherType, string Party, string? Uqc, decimal Quantity,
    GstAnnualFigures Figures)
{
    /// <summary>The Type of Supply of this voucher's legs under the row (T2-201).</summary>
    public string TypeOfSupply { get; init; } = string.Empty;
}

/// <summary>
/// <b>GST Annual Computation</b> — the drill-down surface that feeds GSTR-9 (census 6.12 O1-O4, wave 16 track la,
/// IV-458..IV-462). Vendor (<c>help.tallysolutions.com/tally-prime/india-gst/gst-annual-computation-tally/</c>,
/// updated 2026-04-15, opened by content 2026-12-08): <i>"You can drill down from any section to view the overall
/// summary, monthly-summary, voucher register, and vouchers"</i>; <i>"Press F5 to switch between Summary View and
/// Registration Period View."</i>; <i>"In case a HSN/SAC has multiple tax rates, each rate is shown separately."</i>
///
/// <para>🔴 <b>NO FIGURE HERE IS A SECOND AGGREGATION OF THE YEAR.</b> The overall summary IS <see cref="Gstr9.Build"/>'s
/// figures; a month is that month's <see cref="Gstr3b.Build"/> (the very returns GSTR-9 sums); an HSN rate row is the
/// GSTR-1 Table-12 accumulation keyed by rate (<see cref="Gstr1.HsnSummaryByRate"/>), summed over the same monthly
/// windows GSTR-9 Table 17 sums. Where a lower level cannot be built by construction (the voucher register reads
/// each document's posted lines), the part of the month's figure no voucher carries is returned as
/// <see cref="GstAnnualRegister.Unattributed"/> rather than hidden, so every level foots to the level above it.</para>
/// </summary>
public static partial class GstAnnualComputation
{
    /// <summary>The caption of a section, with its GSTR-9 table number.</summary>
    public static string CaptionOf(GstAnnualSection section) => section switch
    {
        GstAnnualSection.OutwardTaxable => "4  Outward supplies on which tax is payable",
        GstAnnualSection.InwardReverseCharge => "4G  Inward supplies on which tax is payable on reverse charge",
        GstAnnualSection.OutwardNotTaxable => "5  Outward supplies on which tax is not payable",
        GstAnnualSection.ItcAvailed => "6  Input tax credit availed",
        GstAnnualSection.ItcReclaimed => "6H  Amount of ITC reclaimed",
        GstAnnualSection.ItcReversed => "7  ITC reversed and ineligible ITC declared",
        GstAnnualSection.Advances => "4F  Advances on which tax has been paid but invoice has not been issued",
        GstAnnualSection.OutwardReverseCharge => "5C  Outward supplies subject to reverse charge",
        _ => section.ToString(),
    };

    /// <summary>True for the two sections GSTR-9 takes from GSTR-1 rather than GSTR-3B (4F and 5C).</summary>
    public static bool IsReadOffGstr1(GstAnnualSection section) =>
        section is GstAnnualSection.Advances or GstAnnualSection.OutwardReverseCharge;

    /// <summary>A section's figures on the annual return — read straight off <see cref="Gstr9"/>.</summary>
    public static GstAnnualFigures AnnualFigures(Gstr9 ret, GstAnnualSection section)
    {
        ArgumentNullException.ThrowIfNull(ret);
        return section switch
        {
            GstAnnualSection.OutwardTaxable => new(ret.Table4TaxableValue, ret.Table4Igst, ret.Table4Cgst, ret.Table4Sgst, ret.Table4Cess),
            GstAnnualSection.InwardReverseCharge => new(Money.Zero, ret.Table4RcmIgst, ret.Table4RcmCgst, ret.Table4RcmSgst, ret.Table4RcmCess),
            GstAnnualSection.OutwardNotTaxable => new(ret.Table5ExemptNilNonGst, Money.Zero, Money.Zero, Money.Zero, Money.Zero),
            GstAnnualSection.ItcAvailed => new(Money.Zero, ret.Table6Igst, ret.Table6Cgst, ret.Table6Sgst, ret.Table6Cess),
            GstAnnualSection.ItcReclaimed => new(Money.Zero, ret.Table6HIgst, ret.Table6HCgst, ret.Table6HSgst, ret.Table6HCess),
            GstAnnualSection.ItcReversed => new(Money.Zero, ret.Table7Igst, ret.Table7Cgst, ret.Table7Sgst, ret.Table7Cess),
            GstAnnualSection.Advances => new(ret.Table4FAdvanceValue, ret.Table4FIgst, ret.Table4FCgst, ret.Table4FSgst, Money.Zero),
            // The vendor's row "Displays the net values of Outward supplies subject to reverse charge": 5C − 5H + 5I.
            GstAnnualSection.OutwardReverseCharge => new(ret.Table5CNetOfNotes, Money.Zero, Money.Zero, Money.Zero, Money.Zero),
            _ => GstAnnualFigures.Zero,
        };
    }

    /// <summary>A section's figures for one window, from the return GSTR-9 sums for it: GSTR-1 for 4F and 5C, GSTR-3B for
    /// every other section.</summary>
    public static GstAnnualFigures MonthFiguresOf(
        Company company, DateOnly from, DateOnly to, Guid? registrationId, GstAnnualSection section)
    {
        ArgumentNullException.ThrowIfNull(company);
        switch (section)
        {
            case GstAnnualSection.Advances:
            {
                var g1 = Gstr1.Build(company, from, to, registrationId);
                var received = g1.Table11A.Aggregate(GstAnnualFigures.Zero, (s, r) =>
                    s.Plus(new(r.AdvanceReceived, r.Igst, r.Cgst, r.Sgst, Money.Zero)));
                var adjusted = g1.Table11B.Aggregate(GstAnnualFigures.Zero, (s, r) =>
                    s.Plus(new(r.AdvanceAdjusted, r.Igst, r.Cgst, r.Sgst, Money.Zero)));
                return received.Minus(adjusted);
            }
            case GstAnnualSection.OutwardReverseCharge:
                return new(Gstr1.Build(company, from, to, registrationId).Rcm4BOutwardValue,
                    Money.Zero, Money.Zero, Money.Zero, Money.Zero);
            default:
                return MonthFigures(Gstr3b.Build(company, from, to, registrationId), section);
        }
    }

    /// <summary>A section's figures on one month's GSTR-3B — the same terms <see cref="Gstr9.Build"/> adds. Zero for 4F
    /// and 5C, which GSTR-3B does not carry (see <see cref="MonthFiguresOf"/>).</summary>
    public static GstAnnualFigures MonthFigures(Gstr3b b, GstAnnualSection section)
    {
        ArgumentNullException.ThrowIfNull(b);
        return section switch
        {
            GstAnnualSection.OutwardTaxable => new(b.TaxableOutwardValue, b.OutwardIgst, b.OutwardCgst, b.OutwardSgst, Money.Zero),
            GstAnnualSection.InwardReverseCharge => new(Money.Zero, b.RcmOutwardIgst, b.RcmOutwardCgst, b.RcmOutwardSgst, b.RcmOutwardCess),
            GstAnnualSection.OutwardNotTaxable => new(b.ExemptNilNonGstOutward, Money.Zero, Money.Zero, Money.Zero, Money.Zero),
            // Gstr9.Build's Table 6 term, head by head: forward 4(A)(5) + ISD 4(A)(4) + RCM 4(A)(2)/4(A)(3).
            GstAnnualSection.ItcAvailed => new(Money.Zero,
                new Money(b.ItcIgst.Amount + b.Itc4A4IsdIgst.Amount + b.RcmItcImportIgst.Amount + b.RcmItcOtherIgst.Amount),
                new Money(b.ItcCgst.Amount + b.Itc4A4IsdCgst.Amount + b.RcmItcOtherCgst.Amount),
                new Money(b.ItcSgst.Amount + b.Itc4A4IsdSgst.Amount + b.RcmItcOtherSgst.Amount),
                new Money(b.Itc4A4IsdCess.Amount + b.RcmItcOtherCess.Amount)),
            GstAnnualSection.ItcReclaimed => new(Money.Zero, b.ItcReclaimed4D1Igst, b.ItcReclaimed4D1Cgst,
                b.ItcReclaimed4D1Sgst, b.ItcReclaimed4D1Cess),
            GstAnnualSection.ItcReversed => new(Money.Zero,
                new Money(b.ItcReversed4B1Igst.Amount + b.ItcReversed4B2Igst.Amount),
                new Money(b.ItcReversed4B1Cgst.Amount + b.ItcReversed4B2Cgst.Amount),
                new Money(b.ItcReversed4B1Sgst.Amount + b.ItcReversed4B2Sgst.Amount),
                new Money(b.ItcReversed4B1Cess.Amount + b.ItcReversed4B2Cess.Amount)),
            _ => GstAnnualFigures.Zero,
        };
    }

    /// <summary>The calendar months of the financial year starting <paramref name="fyFrom"/>.</summary>
    public static IReadOnlyList<(DateOnly From, DateOnly To)> Months(DateOnly fyFrom)
    {
        var months = new List<(DateOnly, DateOnly)>(12);
        var first = new DateOnly(fyFrom.Year, fyFrom.Month, 1);
        for (var i = 0; i < 12; i++)
            months.Add((first.AddMonths(i), first.AddMonths(i + 1).AddDays(-1)));
        return months;
    }

    /// <summary>
    /// The monthly summary of one section: each month's figure is that month's <see cref="Gstr3b.Build"/>. The
    /// months sum to the annual figure because <see cref="Gstr9.Build"/> is built as the sum of the same returns.
    /// </summary>
    public static IReadOnlyList<GstAnnualMonthRow> MonthlySummary(
        Company company, DateOnly fyFrom, Guid? registrationId, GstAnnualSection section)
    {
        ArgumentNullException.ThrowIfNull(company);
        return Months(fyFrom)
            .Select(m => new GstAnnualMonthRow(m.From, m.To, MonthFiguresOf(company, m.From, m.To, registrationId, section)))
            .ToList();
    }

    /// <summary>
    /// The voucher register of one section for one window (a month): each document's posted contribution, read by
    /// the rules GSTR-3B applies to that section, and whatever part of the window's GSTR-3B figure no row carries.
    /// </summary>
    public static GstAnnualRegister Register(
        Company company, DateOnly from, DateOnly to, Guid? registrationId, GstAnnualSection section)
    {
        ArgumentNullException.ThrowIfNull(company);
        var rows = VoucherRows(company, Contributions(company, from, to, registrationId, section));
        var month = MonthFiguresOf(company, from, to, registrationId, section);
        var attributed = rows.Aggregate(GstAnnualFigures.Zero, (s, r) => s.Plus(r.Figures));
        return new GstAnnualRegister(rows, month, month.Minus(attributed));
    }

    /// <summary>
    /// The HSN/SAC summary for the year, one row per (HSN/SAC, rate) — Summary View. Outward rows are each month's
    /// <see cref="Gstr1.HsnSummaryByRate"/> summed over the FY (the windows GSTR-9 Table 17 sums); inward rows are
    /// <see cref="Gstr1.InwardHsnSummaryByRate"/> over the FY (the window Table 18 reads).
    /// </summary>
    public static IReadOnlyList<GstAnnualHsnRow> HsnSummary(
        Company company, DateOnly fyFrom, DateOnly fyTo, Guid? registrationId, bool inward)
    {
        ArgumentNullException.ThrowIfNull(company);
        if (inward) return Project(Gstr1.InwardHsnSummaryByRate(company, fyFrom, fyTo, registrationId));
        var periods = Months(fyFrom).Select(m => Gstr1.HsnSummaryByRate(company, m.From, m.To, registrationId));
        return Merge(periods);
    }

    /// <summary>The HSN/SAC rows of one period (Registration Period View, after a period is chosen).</summary>
    public static IReadOnlyList<GstAnnualHsnRow> HsnForPeriod(
        Company company, DateOnly from, DateOnly to, Guid? registrationId, bool inward)
    {
        ArgumentNullException.ThrowIfNull(company);
        return Project(inward
            ? Gstr1.InwardHsnSummaryByRate(company, from, to, registrationId)
            : Gstr1.HsnSummaryByRate(company, from, to, registrationId));
    }

    /// <summary>The period-wise view: each month's HSN/SAC total (Registration Period View).</summary>
    public static IReadOnlyList<GstAnnualMonthRow> HsnPeriods(
        Company company, DateOnly fyFrom, Guid? registrationId, bool inward) =>
        Months(fyFrom)
            .Select(m => new GstAnnualMonthRow(m.From, m.To,
                HsnForPeriod(company, m.From, m.To, registrationId, inward)
                    .Aggregate(GstAnnualFigures.Zero, (s, r) => s.Plus(r.Figures))))
            .ToList();

    /// <summary>The vouchers behind one (HSN/SAC, rate) row over <c>[from, to]</c>: the same accumulation keyed by
    /// document (<see cref="Gstr1.HsnByVoucher"/>), so the rows sum to the HSN rate row exactly.</summary>
    public static IReadOnlyList<GstAnnualHsnVoucherRow> HsnTransactions(
        Company company, DateOnly from, DateOnly to, Guid? registrationId, bool inward, string hsnSac, int rateBasisPoints)
    {
        ArgumentNullException.ThrowIfNull(company);
        return Gstr1.HsnByVoucher(company, from, to, registrationId, inward)
            .Where(h => h.HsnSac == hsnSac && (h.RateBasisPoints ?? 0) == rateBasisPoints && h.VoucherId is not null)
            .Select(h =>
            {
                var v = company.FindVoucher(h.VoucherId!.Value)!;
                var (number, type, party) = Identity(company, v);
                return new GstAnnualHsnVoucherRow(v.Id, v.Date, number, type, party, h.Uqc, h.Quantity, FiguresOf(h))
                { TypeOfSupply = TypeOfSupplyOf(h.SupplyOfGoods, h.SupplyOfServices) };
            })
            .OrderBy(r => r.Date).ThenBy(r => r.Number, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>The registrations a GST annual computation can be drawn for — every registration except an Input
    /// Service Distributor's, which files GSTR-6, not GSTR-9.</summary>
    public static IReadOnlyList<GstRegistration> Registrations(Company company)
    {
        ArgumentNullException.ThrowIfNull(company);
        return company.Gst?.AllRegistrations
            .Where(r => r.RegistrationType != GstRegistrationType.InputServiceDistributor)
            .ToList() ?? [];
    }

    // ------------------------------------------------------------------------------------------ readers

    /// <summary>GSTR-3B 3.1(a) per document: the forward Output tax lines (signed by the return-note rule) and the
    /// §34-linked outward notes (signed by note type) — <c>Gstr3b.ReadSide</c> + <c>Gstr3b.ReadCdn</c>.</summary>
    private static void ReadOutwardTaxable(
        Company company, DateOnly from, DateOnly to, Guid? registrationId, ContributionSink sink)
    {
        foreach (var (v, type) in GstReportSupport.PostedGstVouchers(company, from, to, GstTaxDirection.Output, registrationId))
        {
            if (GstReportSupport.CdnLinkFor(company, v) is not null) continue;
            var sign = VoucherEffects.IsReturnNote(type.BaseType) ? -1m : 1m;
            var a = sink(v, TaxableCategoryOf(company, v), KindOf(sign));
            if (AddForwardHeads(v, sign, a))
                a.Taxable += sign * GstReportSupport.InvoiceTaxableValue(v).Amount;
        }

        foreach (var link in company.CreditDebitNoteLinks)
        {
            if (company.FindVoucher(link.CdnVoucherId) is not { } v || !InWindow(company, v, from, to, registrationId))
                continue;
            if (GstReportSupport.IsInwardLinkedCreditDebitNote(company, v)) continue;
            var sign = link.CdnType == CdnType.Credit ? -1m : 1m;
            var a = sink(v, TaxableCategoryOf(company, v), KindOf(link.CdnType));
            AddForwardHeads(v, sign, a);
            a.Taxable += sign * GstReportSupport.InvoiceTaxableValue(v).Amount;
        }
    }

    /// <summary>GSTR-3B 3.1(c) per document — <c>Gstr3b.ExemptOutwardValue</c>'s two sweeps.</summary>
    private static void ReadExempt(
        Company company, DateOnly from, DateOnly to, Guid? registrationId, ContributionSink sink)
    {
        foreach (var v in company.Vouchers)
        {
            if (!InWindow(company, v, from, to, registrationId)) continue;
            var type = company.FindVoucherType(v.TypeId)!;
            if (GstReportSupport.DirectionOf(type.BaseType) != GstTaxDirection.Output) continue;
            if (GstReportSupport.IsOutwardReverseChargeSupply(company, v)) continue;
            if (GstReportSupport.CdnLinkFor(company, v) is not null) continue;
            var sign = VoucherEffects.IsReturnNote(type.BaseType) ? -1m : 1m;
            foreach (var (category, value) in ExemptValuesByCategory(company, v))
                sink(v, category, KindOf(sign)).Taxable += sign * value;
        }
        foreach (var link in company.CreditDebitNoteLinks)
        {
            if (company.FindVoucher(link.CdnVoucherId) is not { } v || !InWindow(company, v, from, to, registrationId))
                continue;
            if (GstReportSupport.IsInwardLinkedCreditDebitNote(company, v)) continue;
            if (GstReportSupport.IsOutwardReverseChargeSupply(company, v)) continue;
            var sign = link.CdnType == CdnType.Credit ? -1m : 1m;
            foreach (var (category, value) in ExemptValuesByCategory(company, v))
                sink(v, category, KindOf(link.CdnType)).Taxable += sign * value;
        }
    }

    /// <summary>GSTR-9 Table 6 per document: GSTR-3B 4(A)(5) (signed by <see cref="GstReportSupport.SignOf"/>, a
    /// purchase-linked credit note subtracting), the RCM ITC legs 4(A)(2)/4(A)(3) and the ISD receipts 4(A)(4).</summary>
    private static void ReadItc(
        Company company, DateOnly from, DateOnly to, Guid? registrationId, ContributionSink sink)
    {
        Acc Itc(Voucher v, GstAnnualCategory category) => sink(v, category, GstAnnualDocumentKind.Supply);
        foreach (var (v, type) in GstReportSupport.PostedGstVouchers(company, from, to, GstTaxDirection.Input, registrationId))
        {
            if (GstReportSupport.CdnLinkFor(company, v) is not null
                && !GstReportSupport.IsInwardLinkedCreditDebitNote(company, v)) continue;
            var sign = (decimal)GstReportSupport.SignOf(company, v, type.BaseType);
            if (sign == 0m) continue;
            // v75 (T2-212): a purchase flagged as an import of goods is Table 6E; its posted heads are unchanged.
            AddForwardHeads(v, sign, Itc(v, v.IsImportOfGoods ? GstAnnualCategory.ImportOfGoods : GstAnnualCategory.AllOtherItc),
                includeCess: false);
        }
        foreach (var (note, type) in GstReportSupport.PostedGstVouchers(company, from, to, GstTaxDirection.Output, registrationId))
        {
            if (type.BaseType != VoucherBaseType.CreditNote
                || !GstReportSupport.IsInwardLinkedCreditDebitNote(company, note)) continue;
            AddForwardHeads(note, -1m, Itc(note, GstAnnualCategory.AllOtherItc), includeCess: false);
        }
        foreach (var l in GstReportSupport.RcmLines(company, from, to, registrationId))
        {
            if (l.IsOutputLiability) continue;
            var a = Itc(l.Voucher, l.Scheme == RcmItcScheme.ImportOfServices
                ? GstAnnualCategory.ImportOfServices : GstAnnualCategory.ReverseChargeItc);
            if (l.Scheme == RcmItcScheme.ImportOfServices)
            {
                // Gstr3b.ReadRcm: an import of services is IGST 4(A)(2); its cess is folded into the other-RCM cess.
                if (l.Gst.TaxHead == GstTaxHead.Integrated) a.Igst += l.Amount.Amount;
                else if (l.Gst.TaxHead == GstTaxHead.Cess) a.Cess += l.Amount.Amount;
            }
            else a.Head(l.Gst.TaxHead, l.Amount.Amount);
        }
        foreach (var v in company.Vouchers)
        {
            if (!InWindow(company, v, from, to, registrationId)) continue;
            foreach (var line in v.Lines)
                if (line.Gst is { Adjustment: GstAdjustmentKind.IsdCreditReceived } g)
                    Itc(v, GstAnnualCategory.IsdItc).Head(g.TaxHead, line.Amount.Amount);
        }
    }

    /// <summary>GSTR-9 Table 4F per document (T2-211): each event <see cref="Gstr1.AdvanceEvents"/> yields — the advance
    /// on its receipt voucher, and its reversal on the invoice that adjusted it or the voucher that refunded it — with the
    /// tax split GSTR-1 Tables 11A / 11B use, so the documents foot to the month's 11A − 11B exactly. The breakup key is
    /// the advance's recorded place of supply.</summary>
    private static void ReadAdvances(
        Company company, DateOnly from, DateOnly to, Guid? registrationId, ContributionSink sink)
    {
        foreach (var e in Gstr1.AdvanceEvents(company, from, to, registrationId))
        {
            if (company.FindVoucher(e.VoucherId) is not { } v) continue;
            var a = e.Advance;
            var split = GstService.ComputeLineTax(a.AdvanceAmount, a.RateBasisPoints, a.InterState);
            var sign = e.Received ? 1m : -1m;
            var acc = sink(v, GstAnnualCategory.AdvancesTaxPaid, GstAnnualDocumentKind.Supply);
            acc.Taxable += sign * a.AdvanceAmount.Amount;
            acc.Igst += sign * split.Igst.Amount;
            acc.Cgst += sign * split.Cgst.Amount;
            acc.Sgst += sign * split.Sgst.Amount;
            acc.BreakupKey ??= AdvancePlaceOf(company, a);
        }
    }

    /// <summary>The place of supply an advance was recorded at; for an intra-State advance with none recorded, the State
    /// of the registration that collected it; otherwise not determined.</summary>
    private static string AdvancePlaceOf(Company company, GstAdvanceReceipt a)
    {
        if (IndianState.IsValidCode(a.PlaceOfSupplyStateCode) || GstReportSupport.IsOverseasStateCode(a.PlaceOfSupplyStateCode))
            return a.PlaceOfSupplyStateCode!;
        if (a.InterState) return string.Empty;
        var receipt = company.FindVoucher(a.ReceiptVoucherId);
        var home = receipt is null ? company.Gst?.HomeStateCode
            : company.Gst?.FindRegistration(GstReportSupport.RegistrationOf(receipt))?.StateCode ?? company.Gst?.HomeStateCode;
        return IndianState.IsValidCode(home) ? home! : string.Empty;
    }

    /// <summary>GSTR-9 Table 5C / 5H / 5I per document (T2-211): GSTR-1 Table 4B's own documents, a supply, a credit note
    /// (negative) or a debit note.</summary>
    private static void ReadOutwardReverseCharge(
        Company company, DateOnly from, DateOnly to, Guid? registrationId, ContributionSink sink)
    {
        foreach (var d in Gstr1.Rcm4BOutwardDocuments(company, from, to, registrationId))
        {
            var kind = d.SignedValue < 0m ? GstAnnualDocumentKind.CreditNote
                : d.BaseType == VoucherBaseType.DebitNote ? GstAnnualDocumentKind.DebitNote
                : GstAnnualDocumentKind.Supply;
            sink(d.Voucher, GstAnnualCategory.OutwardReverseCharge, kind).Taxable += d.SignedValue;
        }
    }

    /// <summary>The voucher filter GSTR-3B applies to the documents it walks off a collection rather than off the
    /// directional funnel: on or after <paramref name="from"/>, counting as of <paramref name="to"/>, and recorded
    /// under the registration.</summary>
    private static bool InWindow(Company company, Voucher v, DateOnly from, DateOnly to, Guid? registrationId)
    {
        if (v.Date < from) return false;
        if (company.FindVoucherType(v.TypeId) is not { } type || !LedgerBalances.CountsAsOf(v, to, type.BaseType))
            return false;
        return registrationId is not { } reg || GstReportSupport.RegistrationOf(v) == reg;
    }

    /// <summary>Adds a document's forward (non-RCM) tax lines by head, signed. Cess is not part of GSTR-3B
    /// 3.1(a) / 4(A)(5) here (those readers skip it), so it is left out to keep the register on the same rule.</summary>
    private static bool AddForwardHeads(Voucher v, decimal sign, Acc a, bool includeCess = false)
    {
        var any = false;
        foreach (var line in v.Lines)
        {
            if (line.Gst is not { } g || g.IsReverseCharge) continue;
            any = true;
            if (g.TaxHead == GstTaxHead.Cess && !includeCess) continue;
            a.Head(g.TaxHead, sign * line.Amount.Amount);
        }
        return any;
    }

    // ------------------------------------------------------------------------------------------ HSN helpers

    private static GstAnnualFigures FiguresOf(Gstr1HsnRow h) => new(h.TaxableValue, h.Igst, h.Cgst, h.Sgst, h.Cess);

    private static IReadOnlyList<GstAnnualHsnRow> Project(IEnumerable<Gstr1HsnRow> rows) =>
        rows.Select(h => new GstAnnualHsnRow(h.HsnSac, h.Description, h.RateBasisPoints ?? 0, h.Uqc, h.Quantity, FiguresOf(h))
                { TypeOfSupply = TypeOfSupplyOf(h.SupplyOfGoods, h.SupplyOfServices) })
            .OrderBy(r => r.HsnSac, StringComparer.Ordinal).ThenBy(r => r.RateBasisPoints)
            .ToList();

    /// <summary>Sums period rows by (HSN, rate) exactly as <see cref="Gstr9.Build"/> sums Table 17's period rows by HSN,
    /// including its unit rule: two period rows that are not commensurable fall back to the base-unit quantity.</summary>
    private static IReadOnlyList<GstAnnualHsnRow> Merge(IEnumerable<IReadOnlyList<Gstr1HsnRow>> periods)
    {
        var acc = new Dictionary<(string, int), MergeAcc>();
        foreach (var period in periods)
            foreach (var h in period)
            {
                var key = (h.HsnSac, h.RateBasisPoints ?? 0);
                if (!acc.TryGetValue(key, out var a))
                    acc[key] = a = new MergeAcc
                    {
                        HsnSac = h.HsnSac, Description = h.Description, Rate = key.Item2, Uqc = h.Uqc, BaseUqc = h.BaseCode,
                        DeclaredUnitId = h.DeclaredUnitId,
                    };
                if (!UqcResolver.AreCommensurable(a.DeclaredUnitId, a.Uqc, h.DeclaredUnitId, h.Uqc)) a.MixedUnits = true;
                a.Quantity += h.Quantity;
                a.BaseQuantity += h.BaseQuantity;
                a.Figures = a.Figures.Plus(FiguresOf(h));
                a.Goods |= h.SupplyOfGoods;
                a.Services |= h.SupplyOfServices;
            }
        return acc.Values
            .Select(a => new GstAnnualHsnRow(a.HsnSac, a.Description, a.Rate,
                a.MixedUnits ? a.BaseUqc : a.Uqc, a.MixedUnits ? a.BaseQuantity : a.Quantity, a.Figures)
                { TypeOfSupply = TypeOfSupplyOf(a.Goods, a.Services) })
            .OrderBy(r => r.HsnSac, StringComparer.Ordinal).ThenBy(r => r.RateBasisPoints)
            .ToList();
    }

    /// <summary>The caption of a row's Type of Supply (T2-201).</summary>
    private static string TypeOfSupplyOf(bool goods, bool services) => (goods, services) switch
    {
        (true, true) => "Goods and Services",
        (_, true) => "Services",
        (true, _) => "Goods",
        _ => string.Empty,
    };

    private static (string Number, string Type, string Party) Identity(Company company, Voucher v) => (
        EInvoiceService.DocumentNumberOf(company, v),
        company.FindVoucherType(v.TypeId)?.Name ?? string.Empty,
        v.PartyId is Guid pid ? company.FindLedger(pid)?.Name ?? string.Empty : string.Empty);

    private sealed class MergeAcc
    {
        public string HsnSac = "";
        public string Description = "";
        public int Rate;
        public string? Uqc;
        public string? BaseUqc;
        public Guid? DeclaredUnitId;
        public bool MixedUnits;
        public bool Goods;
        public bool Services;
        public decimal Quantity;
        public decimal BaseQuantity;
        public GstAnnualFigures Figures = GstAnnualFigures.Zero;
    }

    private sealed class Acc
    {
        public decimal Taxable, Igst, Cgst, Sgst, Cess;

        /// <summary>The breakup key a reader states itself (the advance's recorded place of supply), overriding the one
        /// read off the voucher; null leaves the voucher's.</summary>
        public string? BreakupKey;

        public GstAnnualFigures Figures =>
            new(new Money(Taxable), new Money(Igst), new Money(Cgst), new Money(Sgst), new Money(Cess));

        public void Head(GstTaxHead head, decimal amount)
        {
            switch (head)
            {
                case GstTaxHead.Central: Cgst += amount; break;
                case GstTaxHead.State: Sgst += amount; break;
                case GstTaxHead.Integrated: Igst += amount; break;
                case GstTaxHead.Cess: Cess += amount; break;
            }
        }
    }
}
