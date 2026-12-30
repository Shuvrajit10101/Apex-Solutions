using Apex.Ledger.Domain;
using Apex.Ledger.Services;

namespace Apex.Ledger.Reports;

/// <summary>
/// <b>Which lines of an item invoice belong to which posted rate group</b> — the one rule GSTR-1 Table 12 (and so GSTR-9
/// Tables 17/18), INV-01 and EWB-01 read (wave 18, track na; T2-208, T2-210; IV-540, IV-541). A voucher stores its tax
/// per rate group, not per line, so each reader has to put the lines back; they used to put <b>every</b> line of a
/// one-rate invoice in the one group, and no service ledger in any.
///
/// <para><b>A line TAXABLE AT 0% is in no posted group.</b> <c>GstService</c> writes no tax leg for a zero amount, so the
/// line gave nothing to the posted taxable value and takes no share of the tax. It is not exempt either
/// (<see cref="GstReportSupport.IsNonTaxableStockLine"/> stays false for it); its value is reported at rate 0.</para>
///
/// <para><b>A service ledger beside the stock is in a group when the posted taxable value says so.</b> The group's taxable
/// value is a posted fact: if it equals the group's stock plus the ledger, the ledger was taxed there; if it equals the
/// stock alone, the ledger bore no tax and is on no table of the return, so listing it here would take Table 17 away from
/// Tables 4 and 5.</para>
///
/// <para>The same fact settles a master edited after posting: an item since made 0% is kept in the group when only its
/// value makes the posted figure come out. Where nothing adds up the masters as they stand decide, and an invoice whose
/// every line now reads 0% keeps its posted tax on those lines rather than on none.</para>
/// </summary>
public static class ItemInvoiceTaxSplit
{
    /// <summary>A service ledger posted beside the stock lines.</summary>
    /// <param name="Rate">The posted rate group it was taxed in; 0 for one taxable at 0%; <c>null</c> for an exempt, nil-rated
    /// or non-GST one.</param>
    public readonly record struct ServiceLeg(Domain.Ledger Ledger, decimal Value, int? Rate);

    /// <param name="ZeroRated">The stock lines taxable at 0%: members of no posted group.</param>
    /// <param name="ServiceLegs">The service ledgers the return carries, in voucher order.</param>
    public sealed record Result(IReadOnlySet<VoucherInventoryLine> ZeroRated, IReadOnlyList<ServiceLeg> ServiceLegs);

    /// <summary>Splits an item invoice that posted tax.</summary>
    /// <param name="valueLedger">From <see cref="GstReportSupport.BucketingValueLedger"/>.</param>
    /// <param name="posted">Each posted rate group's integrated rate and taxable value.</param>
    public static Result Of(
        Company company, Voucher voucher, Domain.Ledger? valueLedger, IReadOnlyList<(int Rate, decimal Taxable)> posted)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(voucher);
        ArgumentNullException.ThrowIfNull(posted);

        var taxable = voucher.InventoryLines
            .Where(l => !GstReportSupport.IsNonTaxableStockLine(company, voucher, valueLedger, l)).ToList();
        var zero = taxable.Where(l => GstReportSupport.IsTaxableAtZero(
            company, voucher, company.FindStockItem(l.StockItemId), valueLedger)).ToHashSet();

        var legs = new List<ServiceLeg>();
        var taxed = new List<(int Index, Domain.Ledger Ledger, decimal Value, int Rate)>();
        foreach (var (ledger, value) in ServiceLedgerLegs(company, voucher))
        {
            if (Gstr1.IsNonTaxableServiceLedger(company, voucher, ledger)) legs.Add(new(ledger, value, null));
            else if (GstReportSupport.IsTaxableAtZero(company, voucher, null, ledger)) legs.Add(new(ledger, value, 0));
            else
            {
                taxed.Add((legs.Count, ledger, value, GstReportSupport.BucketingRateOf(company, voucher, null, ledger)));
                legs.Add(default);
            }
        }

        var inGroup = new Dictionary<int, int>();   // index in legs => posted rate
        var zeroInGroup = false;
        if (posted.Count == 1)
        {
            var (rate, value) = posted[0];
            var stock = taxable.Where(l => !zero.Contains(l)).Sum(l => l.Value.Amount);
            var zeroValue = zero.Sum(l => l.Value.Amount);
            var sameRate = taxed.Where(l => l.Rate == rate).ToList();
            List<(int Index, Domain.Ledger Ledger, decimal Value, int Rate)>[] choices = [sameRate, taxed, []];

            var found = false;
            foreach (var withZero in new[] { false, true })
                foreach (var choice in choices)
                {
                    if (found || stock + (withZero ? zeroValue : 0m) + choice.Sum(l => l.Value) != value) continue;
                    found = true;
                    zeroInGroup = withZero;
                    foreach (var leg in choice) inGroup[leg.Index] = rate;
                }
            if (!found && taxable.Count == zero.Count)   // nothing adds up, and no stock line is left to bear the tax
            {
                zeroInGroup = sameRate.Count == 0 && zero.Count > 0;
                if (!zeroInGroup)
                    foreach (var leg in sameRate.Count > 0 ? sameRate : taxed) inGroup[leg.Index] = rate;
            }
        }
        else
        {
            foreach (var (rate, value) in posted)
            {
                var members = taxed.Where(l => l.Rate == rate).ToList();
                if (members.Count == 0) continue;
                var stock = taxable.Where(l => GstReportSupport.BucketingRateOf(
                    company, voucher, company.FindStockItem(l.StockItemId), valueLedger) == rate).Sum(l => l.Value.Amount);
                if (stock == 0m || stock + members.Sum(l => l.Value) == value)
                    foreach (var leg in members) inGroup[leg.Index] = rate;
            }
        }

        foreach (var leg in taxed)
            if (inGroup.TryGetValue(leg.Index, out var rate)) legs[leg.Index] = new(leg.Ledger, leg.Value, rate);
        return new Result(
            zeroInGroup ? new HashSet<VoucherInventoryLine>() : zero,
            legs.Where(l => l.Ledger is not null).ToList());
    }

    /// <summary>
    /// 🔴 <b>T2-233 (wave 20, track qa; IV-618) — the same rule for an invoice with NO stock.</b> The service legs of an
    /// accounting invoice that are taxable at 0% and so bore none of the tax the voucher posted. They used to be put in the one
    /// posted group: 77.77 at 0% beside 1,000.01 at 18% was filed with CGST / SGST 6.49 each and was in no GSTR-3B box.
    /// <para>Declared 0% only (<see cref="GstReportSupport.IsTaxableAtZero"/>), never "no tax was posted": an 18% ledger posted
    /// untaxed on the plain grid is not a nil-rated supply. And a ledger SET to 0% after posting still bore the tax: when the
    /// legs that are not at 0% leave a gap to the posted taxable value, the 0% legs that make up exactly that gap were taxed
    /// and are left where they are.</para>
    /// <para>Legs on both sides are returned, with their side: none of them may take a share of the tax, and only one on the
    /// document's natural side is a supply to file (a 0% leg on the other side is a deduction, never added).</para>
    /// <para>🔴 <b>T2-248 (wave 21, track rc; IV-678) — the mirror: a ledger GIVEN a rate after posting.</b> The master as it
    /// stands today no longer says 0%, so the leg was put back in the posted group: 77.77 beside consulting 1,000.01 at 18%
    /// filed CGST / SGST 6.49 each again. The posted voucher decides instead. When the posted taxable value is SHORT of the
    /// legs that are rated today, the rated legs that make up exactly the shortfall bore no tax when the document was posted,
    /// and are returned with the declared ones. Narrow on purpose: only legs on the document's natural side whose ledger
    /// resolves a rate above 0% today (a ledger with no rate anywhere is not read as nil rated: silence is not an
    /// exemption, ER-5), never a document that carries a reverse-charge tax line or a ledger under reverse charge (there the
    /// untaxed leg is the reverse-charge supply), and only when the posted figures name ONE set of ledgers. Where two different sets would each
    /// make up the shortfall, the set whose rate today is in no posted rate group is taken; failing that nothing is decided
    /// and the masters read as before.</para>
    /// </summary>
    /// <param name="postedTaxable">The Σ taxable value of the voucher's posted rate groups.</param>
    public static IReadOnlyList<(Domain.Ledger Ledger, decimal Value, DrCr Side)> ZeroRatedLegsWithoutStock(
        Company company, Voucher voucher, decimal postedTaxable)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(voucher);
        if (voucher.HasInventoryLines) return [];

        var natural = Gstr1.NaturalServiceLegSide(company, voucher);
        decimal Signed(decimal value, DrCr side) => natural is { } n && side != n ? -value : value;

        var zero = new List<(Domain.Ledger Ledger, decimal Value, DrCr Side)>();
        var legs = new List<(Domain.Ledger Ledger, decimal Value, DrCr Side, bool Zero)>();   // every taxable leg, in voucher order
        var gap = postedTaxable;
        foreach (var leg in Gstr1.ServiceLegs(company, voucher))
        {
            if (Gstr1.IsNonTaxableServiceLedger(company, voucher, leg.Ledger)) continue;
            var atZero = GstReportSupport.IsTaxableAtZero(company, voucher, null, leg.Ledger);
            legs.Add((leg.Ledger, leg.Value, leg.Side, atZero));
            if (atZero) zero.Add(leg);
            else gap -= Signed(leg.Value, leg.Side);
        }
        if (gap == 0m) return zero;

        if (zero.Count is > 0 and <= 12)
            for (var mask = 1; mask < 1 << zero.Count; mask++)
                if (zero.Where((_, i) => (mask >> i & 1) == 1).Sum(l => Signed(l.Value, l.Side)) == gap)
                    return zero.Where((_, i) => (mask >> i & 1) == 0).ToList();

        return UntaxedRatedLegs(company, voucher, postedTaxable, -gap, natural, legs) is { } untaxed
            ? legs.Where((l, i) => l.Zero || untaxed.Contains(i)).Select(l => (l.Ledger, l.Value, l.Side)).ToList()
            : zero;
    }

    /// <summary>T2-248 — the legs rated today (indexes in <paramref name="legs"/>) that make up exactly the
    /// <paramref name="shortfall"/> of the posted taxable value, or <c>null</c> when the posted figures do not name one set.</summary>
    private static HashSet<int>? UntaxedRatedLegs(
        Company company, Voucher voucher, decimal postedTaxable, decimal shortfall, DrCr? natural,
        List<(Domain.Ledger Ledger, decimal Value, DrCr Side, bool Zero)> legs)
    {
        if (shortfall <= 0m || postedTaxable <= 0m) return null;   // a document that posted no tax is BoreNoTaxWhenPosted's
        if (voucher.Lines.Any(l => l.Gst is { IsReverseCharge: true })
            || GstReportSupport.IsOutwardReverseChargeSupply(company, voucher)) return null;

        var candidates = Enumerable.Range(0, legs.Count).Where(i => !legs[i].Zero && legs[i].Side == natural
            && IsRatedToday(company, voucher, legs[i].Ledger)).ToList();
        if (candidates.Count is 0 or > 12) return null;

        var postedRates = GstReportSupport.ReadPostedRateGroups(voucher).Select(g => g.Rate).ToHashSet();
        bool OffEveryPostedRate(int i) =>
            !postedRates.Contains(GstReportSupport.BucketingRateOf(company, voucher, null, legs[i].Ledger));
        // Two sets of the same ledgers and values are one answer (the same ledger keyed twice).
        string Named(List<int> set) => string.Join("|", set
            .Select(i => $"{legs[i].Ledger.Id:N}:{legs[i].Value.ToString(System.Globalization.CultureInfo.InvariantCulture)}")
            .OrderBy(s => s, StringComparer.Ordinal));

        var sets = new List<List<int>>();
        for (var mask = 1; mask < 1 << candidates.Count; mask++)
        {
            var set = candidates.Where((_, i) => (mask >> i & 1) == 1).ToList();
            if (set.Sum(i => legs[i].Value) == shortfall) sets.Add(set);
        }
        if (sets.Count == 0) return null;
        var offRate = sets.Where(s => s.All(OffEveryPostedRate)).ToList();
        var pool = offRate.Count > 0 ? offRate : sets;
        return pool.Select(Named).Distinct(StringComparer.Ordinal).Count() == 1 ? pool[0].ToHashSet() : null;
    }

    /// <summary>
    /// 🔴 <b>T2-248 (IV-679) — a document that posted NO tax at all.</b> Whether its taxable service legs bore none because
    /// none was rated when it was posted, so that a ledger at 0% then and given a rate since is still a nil-rated supply
    /// (a 0%-only invoice of 33.33 left every return when its ledger was given a rate). No tax row is there to read, so
    /// the one posted fact that speaks is <see cref="Voucher.IsAccountingInvoice"/>: that screen prices every rated ledger and
    /// refuses a ledger whose rate cannot be resolved, so a document it posted with no tax held no ledger rated above 0%.
    /// <para>Only a ledger that resolves a rate above 0% today (the edit this rule is for; one with no rate anywhere stays
    /// out of every table, ER-5), on a document that carries no GST row of any kind (a reverse-charge pair is one) and no
    /// ledger under reverse charge, dated on or after the company's GST start where one is recorded. A voucher keyed on the
    /// plain grid records nothing of the kind, so there the master as it stands still decides (an 18% ledger posted untaxed
    /// is in no table; a ledger at 0% then and rated now reads the same and is NOT recovered: the limit recorded in
    /// IV-679).</para>
    /// <para>🔴 <b>Wave 21 review (IV-679) — THE SCREEN PRICES A RATED LEDGER ONLY WHILE GST IS ON AND THE DEALER IS
    /// REGULAR, so the flag speaks only from the day the book proves that.</b> Measured by keys on the reviewed head: a
    /// company with GST off keys an accounting invoice of 4,321.09, GST is then turned on and the ledger rated 18%, and the
    /// invoice was filed as a nil-rated supply in Table 12, 3.1(c) and GSTR-9 Table 5 although no master of a GST book was
    /// ever edited. The guard on <see cref="GstConfig.ApplicableFrom"/> could not stop it: the GST screen has no field for
    /// that date, so only an imported book records one. Where none is recorded, the start is now the date of the EARLIEST
    /// document in the book that posted a forward CGST / SGST / IGST row (<see cref="FirstForwardTaxDate"/>): a posted
    /// fact, and the first proof that the invoice screens were pricing. A document dated before it says nothing, and a
    /// book with no such row at all says nothing (the master decides, as before this track). A Composition company posts
    /// no forward row (<c>GstService.ComputeInvoiceTax</c> writes none), so its invoices are not read as nil rated after
    /// it is made Regular either, unless a start date was imported. A credit or debit note can never carry the flag, so a
    /// note that posted no tax is still read by today's master (recorded in IV-679).</para>
    /// </summary>
    public static bool BoreNoTaxWhenPosted(Company company, Voucher voucher, Domain.Ledger ledger)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(voucher);
        ArgumentNullException.ThrowIfNull(ledger);
        if (!voucher.IsAccountingInvoice) return false;
        if (voucher.Lines.Any(l => l.Gst is not null) || GstReportSupport.IsOutwardReverseChargeSupply(company, voucher)
            || !IsRatedToday(company, voucher, ledger)) return false;
        // Last, because it reads the book: only a flagged, untaxed document of a ledger rated today gets this far.
        return (company.Gst?.ApplicableFrom ?? FirstForwardTaxDate(company)) is { } start && voucher.Date >= start;
    }

    /// <summary>The date of the earliest document in the book that posted a forward CGST, SGST or IGST row, or <c>null</c>
    /// when no document has: the day from which the posted vouchers themselves show GST being charged.</summary>
    private static DateOnly? FirstForwardTaxDate(Company company)
    {
        DateOnly? first = null;
        foreach (var v in company.Vouchers)
            if ((first is not { } f || v.Date < f) && GstReportSupport.PostedForwardRouting(v) is not null)
                first = v.Date;
        return first;
    }

    /// <summary>Whether a service ledger resolves Taxable at a rate above 0% as the masters stand: neither exempt, nor
    /// declared at 0%, nor the unresolved walk (all three read 0 from <see cref="GstReportSupport.BucketingRateOf"/>).</summary>
    private static bool IsRatedToday(Company company, Voucher voucher, Domain.Ledger ledger) =>
        GstReportSupport.BucketingRateOf(company, voucher, null, ledger) > 0;

    /// <summary>The exempt, nil-rated and non-GST service ledgers on an item invoice, whether or not it posted tax: their value
    /// belongs to the exempt bucket (GSTR-1), 3.1(c) (GSTR-3B) and Table 5 (GSTR-9), as an accounting invoice's does.</summary>
    public static IEnumerable<(Domain.Ledger Ledger, decimal Value)> ExemptServiceLegs(Company company, Voucher voucher) =>
        ServiceLedgerLegs(company, voucher).Where(l => Gstr1.IsNonTaxableServiceLedger(company, voucher, l.Ledger));

    /// <summary>
    /// Every service ledger on an item invoice: <see cref="Gstr1.ServiceLegs"/> on the side that adds to the document, less the
    /// ledgers that carry the stock itself (the pairing invariant's own test, <c>VoucherValidator</c>). Empty for a voucher
    /// with no stock lines, whose service legs the accounting-invoice path reads.
    /// </summary>
    public static IEnumerable<(Domain.Ledger Ledger, decimal Value)> ServiceLedgerLegs(Company company, Voucher voucher)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(voucher);
        if (!voucher.HasInventoryLines) yield break;
        var natural = Gstr1.NaturalServiceLegSide(company, voucher);
        foreach (var (ledger, value, side) in Gstr1.ServiceLegs(company, voucher))
            if (side == natural && !IsStockLeg(company, ledger))
                yield return (ledger, value);
    }

    /// <summary>Whether a ledger carries an item invoice's stock value: under Sales Accounts, Purchase Accounts or
    /// Stock-in-Hand.</summary>
    internal static bool IsStockLeg(Company company, Domain.Ledger ledger)
    {
        try
        {
            return VoucherValidator.IsStockLegLedger(ledger, company, isPurchaseSide: false)
                || VoucherValidator.IsStockLegLedger(ledger, company, isPurchaseSide: true);
        }
        catch (InvalidOperationException)
        {
            return false;   // a cyclic chart says nothing about the ledger
        }
    }
}
