namespace Apex.Ledger.Domain;

/// <summary>
/// One posting within a voucher: a ledger, a positive amount, and a side
/// (catalog §4; plan.md §4.1). The side carries the direction — amounts are
/// always magnitudes &gt; 0.
/// </summary>
/// <remarks>
/// Extension seam (later phases): inventory, cost, tax and bank allocations hang off a
/// line too. <b>Phase 2</b> adds <see cref="BillAllocations"/> — the bill-wise slices for a
/// line whose ledger maintains balances bill-by-bill; a line with no bill-wise ledger simply
/// carries an empty list, so existing non-bill-wise vouchers are unaffected. The same slice
/// adds <see cref="CostAllocations"/> — the cost-centre slices for a line whose ledger has
/// cost centres applicable. The banking slice adds <see cref="BankAllocation"/> — a single
/// optional bank detail (transaction type + instrument + bank date) for a line whose ledger is a
/// bank account. The multi-currency slice adds <see cref="Forex"/> — an optional
/// (currency, forex amount, rate) triple for a line posted in a foreign currency; the base
/// <see cref="Amount"/> stays the exact paisa value (= forex × rate), so every existing report is
/// unchanged for base lines. All of these are OPTIONAL trailing params, so existing callers are
/// unaffected.
/// </remarks>
public sealed class EntryLine
{
    private readonly List<BillAllocation> _billAllocations;
    private readonly List<CostAllocation> _costAllocations;

    /// <summary>The account posted to.</summary>
    public Guid LedgerId { get; }

    /// <summary>Magnitude, always &gt; 0 (a zero line is invalid in Phase 1).</summary>
    public Money Amount { get; }

    /// <summary>Debit or Credit.</summary>
    public DrCr Side { get; }

    /// <summary>
    /// The bill-wise allocations for this line (catalog §5). Empty for a non-bill-wise line.
    /// When present, their amounts must sum to <see cref="Amount"/> (enforced at posting).
    /// </summary>
    public IReadOnlyList<BillAllocation> BillAllocations => _billAllocations;

    /// <summary>True iff this line carries one or more bill-wise allocations.</summary>
    public bool HasBillAllocations => _billAllocations.Count > 0;

    /// <summary>
    /// The cost-centre allocations for this line (catalog §6). Empty for a line whose ledger has no
    /// cost centres applicable. When present, their amounts must sum to <see cref="Amount"/> (enforced
    /// at posting).
    /// </summary>
    public IReadOnlyList<CostAllocation> CostAllocations => _costAllocations;

    /// <summary>True iff this line carries one or more cost-centre allocations.</summary>
    public bool HasCostAllocations => _costAllocations.Count > 0;

    /// <summary>
    /// The bank-allocation detail for this line (catalog §8), or <c>null</c> for a line whose ledger is
    /// not a bank account. When present, its whole detail covers this line's amount (a bank line is not
    /// split); its <see cref="Domain.BankAllocation.BankDate"/> drives Bank Reconciliation.
    /// </summary>
    public BankAllocation? BankAllocation { get; }

    /// <summary>True iff this line carries a bank allocation.</summary>
    public bool HasBankAllocation => BankAllocation is not null;

    /// <summary>
    /// The forex detail for this line (catalog §2/§20 Multi-currency), or <c>null</c> for a base-currency
    /// line. When present, the base <see cref="Amount"/> equals <see cref="ForexInfo.ForexAmount"/> ×
    /// <see cref="ForexInfo.Rate"/> (enforced at posting), so the ledger engine treats a foreign line
    /// exactly like a base line.
    /// </summary>
    public ForexInfo? Forex { get; }

    /// <summary>True iff this line was posted in a foreign currency.</summary>
    public bool HasForex => Forex is not null;

    /// <summary>
    /// The GST tax detail for this line (catalog §12; phase4 RQ-12/RQ-20), or <c>null</c> for a non-tax line.
    /// Present on a line posting to a GST tax ledger (Output/Input CGST/SGST/IGST); the line's
    /// <see cref="Amount"/> is the computed tax and this detail records the head, applied rate and the taxable
    /// value the tax was computed on, so the Tax Analysis and GSTR-1/3B can project it. A non-tax line carries
    /// no <see cref="GstLineTax"/> (mirrors <see cref="Forex"/> on a base line).
    /// </summary>
    public GstLineTax? Gst { get; }

    /// <summary>True iff this line carries GST tax detail.</summary>
    public bool HasGst => Gst is not null;

    /// <summary>
    /// The TDS withholding detail for this line (catalog §13; Phase 7 slice 2), or <c>null</c> for a non-TDS line.
    /// Present on the <b>TDS Payable</b> credit line of a withholding voucher (the line's <see cref="Amount"/> is
    /// the TDS withheld), or on the party leg of a payment assessed for TDS but below threshold
    /// (<see cref="TdsLineTax.TdsAmount"/> = 0). It records the nature, the GST-exclusive assessable value, the
    /// applied rate and the deductee, so Form 26Q and the cumulative-FY threshold project it. A non-TDS line
    /// carries no <see cref="TdsLineTax"/> (mirrors <see cref="Gst"/> on a base line).
    /// </summary>
    public TdsLineTax? Tds { get; }

    /// <summary>True iff this line carries TDS withholding detail.</summary>
    public bool HasTds => Tds is not null;

    /// <summary>
    /// The TCS collection detail for this line (catalog §13; Phase 7 slice 5), or <c>null</c> for a non-TCS line.
    /// Present on the <b>TCS Payable</b> credit line of a sale where TCS is collected (the line's <see cref="Amount"/>
    /// is the TCS collected), or on the party leg of a sale assessed for TCS on which nothing was collected: below
    /// threshold, or a tax nil to the rupee (<see cref="TcsLineTax.TcsAmount"/> = 0). A line holds one detail, so a sale
    /// with a second such nature keeps that one on a value leg (T2-245, wave 21). It records the §206C nature, the (GST-inclusive) assessable value,
    /// the applied rate and the collectee, so Form 27EQ and the cumulative-FY receipts threshold project it. TCS is
    /// <b>additive</b> (the mirror of <see cref="Gst"/>), unlike the withholding <see cref="Tds"/>. A non-TCS line
    /// carries no <see cref="TcsLineTax"/>.
    /// </summary>
    public TcsLineTax? Tcs { get; }

    /// <summary>True iff this line carries TCS collection detail.</summary>
    public bool HasTcs => Tcs is not null;

    /// <summary>
    /// The payroll detail for this line (catalog §14; Phase 8 slice 3), or <c>null</c> for a non-payroll line.
    /// Present on every line of a Payroll voucher — the employee + pay head that produced it, its category
    /// (earning / deduction / net / employer pair) and the computed amount — so the payslip / pay-sheet /
    /// register read the per-employee breakdown straight off the posted voucher without recomputing (mirrors
    /// <see cref="Gst"/> / <see cref="Tds"/> on a base line).
    /// </summary>
    public PayrollLineDetail? Payroll { get; }

    /// <summary>True iff this line carries payroll detail.</summary>
    public bool HasPayroll => Payroll is not null;

    /// <summary>
    /// The per-ledger narration on this line (census 5.11, schema v68), or <c>null</c> when none was keyed.
    /// Entered on the voucher-entry screen when the voucher type has <i>Provide narration for each ledger in
    /// voucher</i> on — help.tallysolutions.com/voucher-types-tally/ (Configure Voucher Types → Set up
    /// transaction options): <i>"Enable Provide narration for each ledger in voucher to add narration for
    /// individual ledgers"</i>. Blank/whitespace normalises to <c>null</c> so a line nobody narrated is
    /// byte-identical to a pre-v68 line (ER-13). It is descriptive text only and moves no figure.
    /// </summary>
    public string? Narration { get; }

    public EntryLine(
        Guid ledgerId,
        Money amount,
        DrCr side,
        IEnumerable<BillAllocation>? billAllocations = null,
        IEnumerable<CostAllocation>? costAllocations = null,
        BankAllocation? bankAllocation = null,
        ForexInfo? forex = null,
        GstLineTax? gst = null,
        TdsLineTax? tds = null,
        TcsLineTax? tcs = null,
        PayrollLineDetail? payroll = null,
        string? narration = null)
    {
        // A payroll line self-describes its own amount, which by construction equals the line amount (they are
        // posted together). Enforce that invariant here — the single choke point every path (posting, import,
        // tests) flows through — so a hand-edited import (or any caller) can never persist a payroll_lines amount
        // that diverges from the ledger posting the payslip/register read back (Phase 8 slice 3; ER-1/ER-2).
        if (payroll is not null && payroll.Amount != amount)
            throw new InvalidOperationException(
                $"Payroll line detail amount {payroll.Amount} must equal its entry line amount {amount}.");

        LedgerId = ledgerId;
        Amount = amount;
        Side = side;
        _billAllocations = billAllocations?.ToList() ?? new List<BillAllocation>();
        _costAllocations = costAllocations?.ToList() ?? new List<CostAllocation>();
        BankAllocation = bankAllocation;
        Forex = forex;
        Gst = gst;
        Tds = tds;
        Tcs = tcs;
        Payroll = payroll;
        Narration = string.IsNullOrWhiteSpace(narration) ? null : narration.Trim();
    }

    /// <summary>Signed contribution: +amount for a debit, −amount for a credit.</summary>
    public decimal Signed => Side == DrCr.Debit ? Amount.Amount : -Amount.Amount;

    /// <summary>Σ of the bill-allocation magnitudes on this line.</summary>
    public Money BillAllocationTotal
    {
        get
        {
            var sum = 0m;
            foreach (var a in _billAllocations) sum += a.Amount.Amount;
            return new Money(sum);
        }
    }

    /// <summary>
    /// Σ of the cost-allocation magnitudes on this line, <b>across every cost category</b>.
    /// <para><b>Read this before using it as a check.</b> Cost categories are parallel allocation axes, not
    /// a partition (spec §4.2 rule C-27): the same amount is allocated in full under each category it is
    /// classified by. So on a multi-category line this total is a multiple of the line amount and means
    /// nothing on its own — the posting invariant is <see cref="CostAllocationTotalFor"/> ==
    /// <see cref="Amount"/> for every category in <see cref="CostAllocationCategoryIds"/>. This property
    /// remains because the superseded partition rule is still recognised on rehydration
    /// (<c>CostAllocationStrictness.Legacy</c>).</para>
    /// </summary>
    public Money CostAllocationTotal
    {
        get
        {
            var sum = 0m;
            foreach (var a in _costAllocations) sum += a.Amount.Amount;
            return new Money(sum);
        }
    }

    /// <summary>
    /// Σ of the cost-allocation magnitudes on this line that fall under <paramref name="categoryId"/> —
    /// the total along <b>one</b> allocation axis. This is the quantity the posting invariant compares to
    /// <see cref="Amount"/>. Zero for a category this line does not allocate along.
    /// </summary>
    public Money CostAllocationTotalFor(Guid categoryId)
    {
        var sum = 0m;
        foreach (var a in _costAllocations)
            if (a.CategoryId == categoryId)
                sum += a.Amount.Amount;
        return new Money(sum);
    }

    /// <summary>
    /// The distinct cost categories this line allocates along, in first-appearance order — i.e. the
    /// allocation axes actually used. Empty when the line carries no cost allocations.
    /// </summary>
    public IReadOnlyList<Guid> CostAllocationCategoryIds
    {
        get
        {
            var seen = new List<Guid>();
            foreach (var a in _costAllocations)
                if (!seen.Contains(a.CategoryId))
                    seen.Add(a.CategoryId);
            return seen;
        }
    }
}
