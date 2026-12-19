using Apex.Ledger.Domain;
using Apex.Ledger.Services;

namespace Apex.Ledger.Reports;

/// <summary>
/// <b>What of a voucher travels on the truck</b> — the ONE rule both e-Way Bill consumers read (wave 16, track ld,
/// IV-496): <see cref="EWayBillService.ConsignmentValue"/> (the threshold test, the candidate list, the record) and
/// the EWB-01 writer (<c>EWayBillJson</c>: item list, head values). A <b>value-only</b> line
/// (<see cref="VoucherInventoryLine.IsValueOnly"/>, a §34 price revision) moves no goods, so neither its value nor its
/// tax belongs to the consignment.
///
/// <para><b>Ground, opened by content 2026-12-19.</b> CGST Rule 138(1) asks for the e-Way Bill from a person "who causes
/// movement of goods of consignment value exceeding fifty thousand rupees", and Explanation 2 values the document
/// "issued in respect of the said consignment" (cbic-gst.gov.in, CGST Rules 2017 Part A). For a document that also
/// carries something that does not move, the e-Way Bill portal's own FAQ says: "Consignment value and HSN needs to be
/// determined for goods only not for services as only the goods are in movement"
/// (docs.ewaybillgst.gov.in/html/faq.html). Neither source names a price revision; applying the same rule to it is
/// our reading.</para>
///
/// <para>A voucher with no value-only line passes through with every posted figure untouched.</para>
/// </summary>
public static class EWayConsignment
{
    /// <summary>One posted forward tax leg (cess included), reduced to the part borne by goods that move.</summary>
    /// <param name="Gst">The posted tax detail (head, rate, reverse-charge flag) — unreduced.</param>
    /// <param name="IntegratedRate">The integrated rate group (bp) the leg was posted under; 0 for a cess leg,
    /// which belongs to the group posted just before it.</param>
    /// <param name="Amount">The tax on the moving goods.</param>
    /// <param name="TaxableValue">The group's taxable value less the value-only lines in it.</param>
    public readonly record struct TaxLeg(GstLineTax Gst, int IntegratedRate, Money Amount, Money TaxableValue);

    /// <summary>The item lines that move goods — every line but the value-only ones.</summary>
    public static IReadOnlyList<VoucherInventoryLine> MovingLines(Voucher voucher)
    {
        ArgumentNullException.ThrowIfNull(voucher);
        return voucher.InventoryLines.Where(l => !l.IsValueOnly).ToList();
    }

    /// <summary><see cref="GstReportSupport.OutwardSupplyValue"/> less the value-only lines, split the same way.</summary>
    public static (Money Total, Money Taxable) MovingSupplyValue(Company company, Voucher voucher, VoucherBaseType baseType)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(voucher);
        var (total, taxable) = GstReportSupport.OutwardSupplyValue(company, voucher, baseType);
        if (!voucher.InventoryLines.Any(l => l.IsValueOnly)) return (total, taxable);

        var valueLedger = GstReportSupport.BucketingValueLedger(company, voucher);
        foreach (var il in voucher.InventoryLines)
        {
            if (!il.IsValueOnly) continue;
            total -= il.Value;
            if (!GstReportSupport.IsNonTaxableStockLine(company, voucher, valueLedger, il)) taxable -= il.Value;
        }
        return (total, taxable);
    }

    /// <summary>The moving goods' (taxable value, CGST + SGST + IGST, cess), or <c>null</c> when they bore no forward tax
    /// (a Bill of Supply, or exempt goods beside a taxable price revision) and must be valued off the item lines.</summary>
    public static (Money Taxable, Money ForwardTax, Money Cess)? MovingTaxTotals(Company company, Voucher voucher)
    {
        ArgumentNullException.ThrowIfNull(voucher);
        if (!voucher.InventoryLines.Any(l => l.IsValueOnly))
            return GstReportSupport.HasForwardTaxLines(voucher)
                ? (GstReportSupport.InvoiceTaxableValue(voucher), GstReportSupport.PostedForwardTaxTotal(voucher),
                    GstReportSupport.PostedCessTotal(voucher))
                : null;

        var legs = MovingTaxLegs(company, voucher);
        var heads = legs.Where(l => l.Gst.TaxHead != GstTaxHead.Cess).ToList();
        if (heads.Count == 0) return null;
        return (
            new Money(heads.GroupBy(l => l.IntegratedRate).Sum(g => g.Max(l => l.TaxableValue.Amount))),
            new Money(heads.Sum(l => l.Amount.Amount)),
            new Money(legs.Where(l => l.Gst.TaxHead == GstTaxHead.Cess).Sum(l => l.Amount.Amount)));
    }

    /// <summary>
    /// The voucher's forward tax legs in posting order, each reduced to the part borne by moving goods. The taxable
    /// value is exact (group less the value-only lines bucketed to it); CGST/SGST/IGST are the POSTED amounts taken
    /// pro rata on it, so nothing is re-priced from a rate. Cess is reduced by what the value-only line itself bore
    /// (<see cref="GstService.CessCharge.CessBeforeRounding"/> at quantity zero: an ad-valorem share, and nothing
    /// for a per-unit or RSP cess, which follows quantity). A group left with no value is dropped.
    /// </summary>
    public static IReadOnlyList<TaxLeg> MovingTaxLegs(Company company, Voucher voucher)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(voucher);

        var posted = PostedLegs(voucher);

        var revisions = Revisions(company, voucher, posted, out _);
        if (revisions.Count == 0) return posted;

        var moving = new List<TaxLeg>(posted.Count);
        int? group = posted.FirstOrDefault(l => l.Gst.TaxHead != GstTaxHead.Cess) is { Gst: not null } first
            ? first.IntegratedRate : null;   // a cess leg seen before any head belongs to the first group
        foreach (var leg in posted)
        {
            var isCess = leg.Gst.TaxHead == GstTaxHead.Cess;
            if (!isCess) group = leg.IntegratedRate;   // a cess leg belongs to the group posted just before it
            if (group is not { } key || !revisions.TryGetValue(key, out var revision))
            {
                moving.Add(leg);
                continue;
            }
            var taxable = leg.TaxableValue.Amount - revision.Value;
            if (taxable <= 0m) continue;
            var amount = isCess
                ? Math.Max(0m, leg.Amount.Amount - new Money(revision.Cess).RoundToPaisa().Amount)
                : ProRata.Rupees(leg.Amount.Amount, taxable, leg.TaxableValue.Amount);
            moving.Add(leg with { Amount = new Money(amount), TaxableValue = new Money(taxable) });
        }
        return moving;
    }

    /// <summary>
    /// The first value-only item whose value cannot be matched to a posted rate group (its GST rate was changed after a
    /// multi-rate note was posted), or <c>null</c>. Its share of the posted tax is then unknowable:
    /// <see cref="MovingTaxLegs"/> leaves it in (never under-covering) and
    /// <see cref="EWayBillService.PrepareRecord"/> refuses to state a figure on the document.
    /// </summary>
    public static StockItem? UnmatchedValueOnlyItem(Company company, Voucher voucher)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(voucher);
        var posted = PostedLegs(voucher);
        Revisions(company, voucher, posted, out var unmatched);
        return unmatched is null ? null : company.FindStockItem(unmatched.StockItemId);
    }

    private static List<TaxLeg> PostedLegs(Voucher voucher)
    {
        var posted = new List<TaxLeg>();
        foreach (var line in voucher.Lines)
            if (line.Gst is { IsReverseCharge: false } g)
                posted.Add(new TaxLeg(g,
                    g.TaxHead == GstTaxHead.Cess ? 0 : GstReportSupport.IntegratedRateOf(g, line.Amount),
                    line.Amount, g.TaxableValue));
        return posted;
    }

    /// <summary>Per posted rate group, the value-only value and the (unrounded) cess it bore. Lines are bucketed by the
    /// same rule the EWB-01 writer buckets goods with: a non-taxable line is in no group, and a single posted group
    /// takes every taxable line.</summary>
    private static Dictionary<int, (decimal Value, decimal Cess)> Revisions(
        Company company, Voucher voucher, List<TaxLeg> posted, out VoucherInventoryLine? unmatched)
    {
        unmatched = null;
        var result = new Dictionary<int, (decimal Value, decimal Cess)>();
        if (!voucher.InventoryLines.Any(l => l.IsValueOnly)) return result;

        var groups = new Dictionary<int, decimal>();
        foreach (var leg in posted)
            if (leg.Gst.TaxHead != GstTaxHead.Cess)
                groups[leg.IntegratedRate] = Math.Max(
                    groups.GetValueOrDefault(leg.IntegratedRate), leg.TaxableValue.Amount);
        if (groups.Count == 0) return result;

        var gst = new GstService(company);
        var valueLedger = GstReportSupport.BucketingValueLedger(company, voucher);
        foreach (var il in voucher.InventoryLines)
        {
            if (!il.IsValueOnly || GstReportSupport.IsNonTaxableStockLine(company, voucher, valueLedger, il)) continue;
            var item = company.FindStockItem(il.StockItemId);
            var rate = groups.Count == 1
                ? groups.Keys.First()
                : GstReportSupport.BucketingRateOf(company, voucher, item, valueLedger);
            var sofar = result.GetValueOrDefault(rate);
            if (!groups.TryGetValue(rate, out var groupValue) || sofar.Value + il.Value.Amount > groupValue)
            {
                unmatched ??= il;
                continue;
            }
            result[rate] = (sofar.Value + il.Value.Amount,
                sofar.Cess + CessOn(gst, item, valueLedger, voucher.Date, il.Value));
        }
        return result;
    }

    private static decimal CessOn(
        GstService gst, StockItem? item, Domain.Ledger? valueLedger, DateOnly date, Money value)
    {
        try
        {
            return gst.ResolveCess(item, valueLedger, date, 0m)?.CessBeforeRounding(value) ?? 0m;
        }
        catch (InvalidOperationException)
        {
            return 0m;   // an RSP-factor cess with no RSP on the master: it follows quantity, so a value-only line bore none
        }
    }
}
