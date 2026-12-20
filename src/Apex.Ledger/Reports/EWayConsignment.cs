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
    /// value is the goods' own line values. CGST/SGST/IGST are what the posted rate gives on it whenever that rule
    /// gives the posted tax on the whole group, so amending the price revision alone never moves the goods' figures;
    /// a posted tax the rule does not explain is taken pro rata. Cess is the goods' own. A leg left with no value or no
    /// tax is dropped: a cess leg kept at nil would state a cess rate on goods that bear none.
    ///
    /// <para>When the posted groups cannot be explained (<see cref="UnmatchedValueOnlyItem"/>) every leg comes back
    /// whole, which can only over-state the consignment.</para>
    /// </summary>
    public static IReadOnlyList<TaxLeg> MovingTaxLegs(Company company, Voucher voucher)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(voucher);

        var posted = PostedLegs(voucher);
        if (SplitGroups(company, voucher, posted, out _) is not { } groups) return posted;

        var moving = new List<TaxLeg>(posted.Count);
        foreach (var (leg, rate) in WithGroups(posted))
        {
            if (rate is not { } key || !groups.TryGetValue(key, out var group) || !group.HasRevision)
            {
                moving.Add(leg);
                continue;
            }
            var amount = leg.Gst.TaxHead == GstTaxHead.Cess
                ? new Money(group.GoodsCess).RoundToPaisa().Amount
                : HeadTaxOn(leg, group.GoodsValue);
            if (group.GoodsValue > 0m && amount > 0m)
                moving.Add(leg with { Amount = new Money(amount), TaxableValue = new Money(group.GoodsValue) });
        }
        return moving;
    }

    /// <summary>
    /// The value-only item to name when the voucher's item lines, rated by the masters as they stand now, no longer
    /// add up to the rate groups (and cess) it was posted with, or <c>null</c> when they do. Some item was made exempt,
    /// re-rated, or had its cess changed since, so which tax the revision bore cannot be told.
    /// </summary>
    public static StockItem? UnmatchedValueOnlyItem(Company company, Voucher voucher)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(voucher);
        SplitGroups(company, voucher, PostedLegs(voucher), out var unmatched);
        return unmatched is null ? null : company.FindStockItem(unmatched.StockItemId);
    }

    /// <summary>Refuses, by item name, a note whose goods cannot be valued apart from its price revision. Every path that
    /// states a figure on the document asks it: preparing the record, and writing the EWB-01.</summary>
    public static void EnsureKnown(Company company, Voucher voucher)
    {
        if (UnmatchedValueOnlyItem(company, voucher) is { } item)
            throw new InvalidOperationException(
                $"'{item.Name}' is a value-only price revision on this note, and the GST details of the note's items no "
                + "longer agree with the tax it was posted with, so the value of the goods moving cannot be separated "
                + "from it. Alter and accept the note again, or raise the price revision on its own debit note.");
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

    /// <summary>Each posted leg with the rate group it belongs to: a head's own, and for a cess leg the group posted just
    /// before it (a cess leg seen before any head belongs to the first group).</summary>
    private static IEnumerable<(TaxLeg Leg, int? Rate)> WithGroups(List<TaxLeg> posted)
    {
        int? group = posted.Where(l => l.Gst.TaxHead != GstTaxHead.Cess).Select(l => (int?)l.IntegratedRate).FirstOrDefault();
        foreach (var leg in posted)
        {
            if (leg.Gst.TaxHead != GstTaxHead.Cess) group = leg.IntegratedRate;
            yield return (leg, group);
        }
    }

    /// <summary>The leg's head of the tax on <paramref name="goodsValue"/>.</summary>
    private static decimal HeadTaxOn(TaxLeg leg, decimal goodsValue)
    {
        return Head(leg.TaxableValue) == leg.Amount.Amount
            ? Head(new Money(goodsValue))
            : ProRata.Rupees(leg.Amount.Amount, goodsValue, leg.TaxableValue.Amount);

        decimal Head(Money taxable)
        {
            var tax = GstService.ComputeLineTax(taxable, leg.IntegratedRate, leg.Gst.TaxHead == GstTaxHead.Integrated);
            return (leg.Gst.TaxHead switch
            {
                GstTaxHead.Central => tax.Cgst,
                GstTaxHead.State => tax.Sgst,
                _ => tax.Igst,
            }).Amount;
        }
    }

    /// <summary>What the moving goods contribute to one posted rate group.</summary>
    private readonly record struct Group(decimal GoodsValue, decimal GoodsCess, bool HasRevision);

    /// <summary>
    /// Per posted rate group, the goods' value and (unrounded) cess, or <c>null</c> when there is nothing to split or it
    /// cannot be split. The voucher does not store which group a line was taxed in, so the masters assign it by the
    /// rule the posting used, and the assignment is <b>checked against the posted figures</b>: every group's value and
    /// cess must come out exactly. The lines taxable now are tried, then those without the lines taxable at 0% (posting
    /// writes no tax leg for them, so they are in no group). On a single-group note, where the group is known and only
    /// membership is in doubt, every line is tried last if the goods are still taxable (a revision whose item was made
    /// exempt after posting).
    /// </summary>
    private static Dictionary<int, Group>? SplitGroups(
        Company company, Voucher voucher, List<TaxLeg> posted, out VoucherInventoryLine? unmatched)
    {
        unmatched = null;
        if (!voucher.InventoryLines.Any(l => l.IsValueOnly)) return null;

        var values = new Dictionary<int, decimal>();
        var cess = new Dictionary<int, decimal>();
        foreach (var (leg, rate) in WithGroups(posted))
        {
            if (rate is not { } key) continue;
            if (leg.Gst.TaxHead == GstTaxHead.Cess) cess[key] = cess.GetValueOrDefault(key) + leg.Amount.Amount;
            else values[key] = Math.Max(values.GetValueOrDefault(key), leg.TaxableValue.Amount);
        }
        if (values.Count == 0) return null;

        var valueLedger = GstReportSupport.BucketingValueLedger(company, voucher);
        var taxable = voucher.InventoryLines
            .Where(l => !GstReportSupport.IsNonTaxableStockLine(company, voucher, valueLedger, l)).ToList();

        var split = Assign(taxable) ?? Assign(taxable.Where(l => MasterRateOf(l) != 0).ToList());
        if (split is null && values.Count == 1 && MovingLines(voucher).All(taxable.Contains))
            split = Assign(voucher.InventoryLines);
        if (split is null)
            unmatched = voucher.InventoryLines.FirstOrDefault(
                            l => l.IsValueOnly && !(taxable.Contains(l) && values.ContainsKey(RateOf(l))))
                        ?? voucher.InventoryLines.First(l => l.IsValueOnly);
        return split;

        int MasterRateOf(VoucherInventoryLine line) =>
            GstReportSupport.BucketingRateOf(company, voucher, company.FindStockItem(line.StockItemId), valueLedger);

        int RateOf(VoucherInventoryLine line) => values.Count == 1 ? values.Keys.Single() : MasterRateOf(line);

        Dictionary<int, Group>? Assign(IReadOnlyList<VoucherInventoryLine> lines)
        {
            var result = new Dictionary<int, Group>();
            foreach (var byRate in lines.Where(l => l.Value.Amount != 0m).GroupBy(RateOf))
            {
                var goods = byRate.Where(l => !l.IsValueOnly).ToList();
                var goodsCess = goods.Sum(CessOn);
                if (byRate.Sum(l => l.Value.Amount) != values.GetValueOrDefault(byRate.Key)
                    || new Money(goodsCess + byRate.Where(l => l.IsValueOnly).Sum(CessOn)).RoundToPaisa().Amount
                        != cess.GetValueOrDefault(byRate.Key))
                    return null;
                result[byRate.Key] = new Group(goods.Sum(l => l.Value.Amount), goodsCess, goods.Count < byRate.Count());
            }
            return values.Keys.All(result.ContainsKey) ? result : null;
        }

        decimal CessOn(VoucherInventoryLine line)
        {
            try
            {
                return new GstService(company).ResolveCess(company.FindStockItem(line.StockItemId), valueLedger,
                    voucher.Date, line.BilledQuantity)?.CessBeforeRounding(line.Value) ?? 0m;
            }
            catch (InvalidOperationException)
            {
                return 0m;   // an RSP cess whose RSP is gone from the master: the posted cess then does not come out
            }
        }
    }
}
