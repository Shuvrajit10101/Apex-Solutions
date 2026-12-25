using Apex.Ledger.Domain;

namespace Apex.Ledger.Reports;

/// <summary>
/// <b>The one output-tax liability a set-off may discharge</b> (wave 20 qc, T2-237, IV-638): the tax GSTR-3B files in
/// Tables 3.1(a) and 3.1(b), net advances included, per head. The ITC Set-Off projection, Run Set-Off and the QRMP
/// self-assessment all read this record, so they cannot state another liability than the filed return. Reverse charge
/// (3.1(d)) is left out on purpose: it is payable in cash only (CGST Act s.49(4)) and its readers add it on their own.
///
/// <para><b>A head can be negative, and then nothing is payable on it.</b> A period in which more advance tax is adjusted
/// or refunded than is received (GSTR-1 Table 11B above 11A), or more is credited than is sold, has a negative output tax.
/// Grounds, read by content 2026-12-24:</para>
/// <list type="bullet">
///   <item>CBIC Circular No. 26/26/2017-GST, para 4 (gstcouncil.gov.in, circularno-26-cgst.pdf): "there can be no negative
///     entries in the FORM GSTR-3B. The amount remaining for adjustment, if any, may be adjusted in the return(s) in FORM
///     GSTR-3B of subsequent month(s)".</item>
///   <item>Notification No. 12/2024-Central Tax, para 32 (gstcouncil.gov.in, central-tax-12-2024-11072024.pdf) substitutes
///     GSTR-3B Table 6.1, from a date to be notified, with column 3 "Adjustment of negative liability of previous tax
///     period" and column 4 "Net Tax Payable (2-3)", one row per head.</item>
///   <item>GSTN user guide "Create and Submit GSTR3B" (tutorial.gst.gov.in): "The Tax Payable will first be adjusted with
///     the accumulated negative liability balance from the negative liability statement". Table 3.1 itself has taken
///     negative values since September 2024, so <c>Filed</c> stays signed; only the first sentence of the circular lapsed.</item>
/// </list>
/// <para>So the excess is carried to the next month on the SAME head, never against another head and never as a payment:
/// <c>Payable = Filed − BroughtForward + CarriedForward</c>, each term but <c>Filed</c> at or above zero.</para>
///
/// <para>A window of several months is the sum of its months, because tax is payable month by month: a refund in March does
/// not undo the tax payable for February. A pure projection; nothing is posted and nothing is stored.</para>
/// </summary>
public sealed record GstOutputLiability(
    DateOnly From, DateOnly To,
    GstHeadAmounts Filed, GstHeadAmounts BroughtForward, GstHeadAmounts Payable, GstHeadAmounts CarriedForward)
{
    /// <summary>The liability of <c>[from, to]</c> (whole months) for one registration; <c>null</c> ⇒ the company's only
    /// one, and a company with several is REFUSED by <see cref="Gstr3b.Build"/> exactly as an unscoped return is.</summary>
    /// <param name="priorPeriodsAreQuarters">
    /// How the periods BEFORE the quarter <paramref name="from"/> lies in are netted. False: month by month, which is how
    /// Run Set-Off discharges the Output ledgers. True (QRMP): by whole quarters, because a quarterly filer's tax period is
    /// the quarter, so a negative month inside a positive quarter leaves nothing to carry out of it.
    /// </param>
    public static GstOutputLiability Build(
        Company company, DateOnly from, DateOnly to, Guid? registrationId = null, bool priorPeriodsAreQuarters = false)
    {
        ArgumentNullException.ThrowIfNull(company);

        // Only a note, or an advance that was adjusted or refunded, can take a month below zero. Before the first of them
        // no month can, so nothing is walked: a book with none reads the window's own return and nothing else.
        if (EarliestReducingDate(company) is not { } first || first > to)
        {
            var whole = FiledIn(company, from, to, registrationId);
            return new GstOutputLiability(from, to, whole, default, whole, default);
        }

        var carried = default(GstHeadAmounts);
        void Step(DateOnly periodFrom, int months)
        {
            var net = FiledIn(company, periodFrom, periodFrom.AddMonths(months).AddDays(-1), registrationId).Less(carried);
            carried = net.NegativePart();
        }

        var cursor = MonthStart(first);
        if (priorPeriodsAreQuarters)
        {
            var quarter = QuarterStart(company, from);
            for (var q = QuarterStart(company, first); q < quarter; q = q.AddMonths(3)) Step(q, 3);
            if (cursor < quarter) cursor = quarter;
        }
        for (; cursor < from; cursor = cursor.AddMonths(1)) Step(cursor, 1);

        var broughtForward = carried;
        var filed = default(GstHeadAmounts);
        var payable = default(GstHeadAmounts);
        for (var month = from; month <= to; month = month.AddMonths(1))
        {
            var ofMonth = FiledIn(company, month, month.AddMonths(1).AddDays(-1), registrationId);
            var net = ofMonth.Less(carried);
            filed = filed.Plus(ofMonth);
            payable = payable.Plus(net.PositivePart());
            carried = net.NegativePart();
        }
        return new GstOutputLiability(from, to, filed, broughtForward, payable, carried);
    }

    /// <summary>The tax GSTR-3B files in 3.1(a) + 3.1(b): everything Table 3.1 charges (<see cref="Gstr3b.Filed31TaxCgst"/>
    /// and its siblings, the figures GSTR-9 Table 9 is pinned to) less the reverse charge of 3.1(d).</summary>
    private static GstHeadAmounts FiledIn(Company company, DateOnly from, DateOnly to, Guid? registrationId)
    {
        var r = Gstr3b.Build(company, from, to, registrationId);
        return new GstHeadAmounts(
            r.Filed31TaxCgst.Amount - r.RcmOutwardCgst.Amount,
            r.Filed31TaxSgst.Amount - r.RcmOutwardSgst.Amount,
            r.Filed31TaxIgst.Amount - r.RcmOutwardIgst.Amount);
    }

    private static DateOnly? EarliestReducingDate(Company company)
    {
        DateOnly? first = null;
        void Take(DateOnly date) { if (first is null || date < first) first = date; }

        foreach (var v in company.Vouchers)
            if (company.FindVoucherType(v.TypeId) is { } type && VoucherEffects.IsReturnNote(type.BaseType)) Take(v.Date);
        foreach (var a in company.AdvanceReceipts)
        {
            if (a.AdjustedAgainstInvoiceVoucherId is { } invoice && company.FindVoucher(invoice) is { } adjusted) Take(adjusted.Date);
            if (a.RefundVoucherId is { } refund && company.FindVoucher(refund) is { } refunded) Take(refunded.Date);
        }
        return first;
    }

    private static DateOnly MonthStart(DateOnly date) => new(date.Year, date.Month, 1);

    /// <summary>The first month of the return quarter holding <paramref name="date"/>, counted from the company's
    /// financial-year month as <see cref="GstQrmp"/> counts its quarters.</summary>
    private static DateOnly QuarterStart(Company company, DateOnly date) =>
        MonthStart(date).AddMonths(-(((date.Month - company.FinancialYearStart.Month) % 3 + 3) % 3));
}

/// <summary>A signed amount per GST head, in rupees. The heads never net against each other here.</summary>
public readonly record struct GstHeadAmounts(decimal Cgst, decimal Sgst, decimal Igst)
{
    /// <summary>The sum of the three heads.</summary>
    public decimal Total => Cgst + Sgst + Igst;

    internal GstHeadAmounts Plus(GstHeadAmounts o) => new(Cgst + o.Cgst, Sgst + o.Sgst, Igst + o.Igst);
    internal GstHeadAmounts Less(GstHeadAmounts o) => new(Cgst - o.Cgst, Sgst - o.Sgst, Igst - o.Igst);
    internal GstHeadAmounts PositivePart() => new(Math.Max(0m, Cgst), Math.Max(0m, Sgst), Math.Max(0m, Igst));
    internal GstHeadAmounts NegativePart() => new(Math.Max(0m, -Cgst), Math.Max(0m, -Sgst), Math.Max(0m, -Igst));
}
