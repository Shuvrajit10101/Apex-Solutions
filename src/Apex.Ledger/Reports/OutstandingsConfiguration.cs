using Apex.Ledger.Domain;

namespace Apex.Ledger.Reports;

/// <summary>The F12 <b>Appearance of Names</b> choice of the outstandings views. Vendor (Tally.ERP 9 edition,
/// help.tallysolutions.com/docs/te9rel61/Reports/MIS_Reports/display_receivables.htm, by content 2026-12-20):
/// <i>"Select a display name style for ledger names."</i> The four are the ones ERP 9 lists on
/// docs/te9rel66/Reports/MIS_Reports/Group_Outstandings_Report.htm (IV-509).</summary>
public enum LedgerNameStyle
{
    /// <summary>The ledger's name (the shipped default).</summary>
    NameOnly,

    /// <summary>The ledger's alias; the name when it has none.</summary>
    AliasOnly,

    /// <summary>"Name (Alias)"; the name alone when there is no alias.</summary>
    NameAndAlias,

    /// <summary>"Alias (Name)"; the name alone when there is no alias.</summary>
    AliasAndName,
}

/// <summary>The F12 <b>Sorting Method</b> of the outstandings views. Part of the Tally.ERP 9 list: its Ref No., Currency
/// and decreasing-date methods are not offered (IV-509). TallyPrime's pages name no method.</summary>
public enum BillSorting
{
    /// <summary>The report's own order (the shipped default).</summary>
    Default,

    /// <summary>By the displayed party name, then the bill reference, A to Z.</summary>
    AlphabeticalIncreasing,

    /// <summary>By the displayed party name, then the bill reference, Z to A.</summary>
    AlphabeticalDecreasing,

    /// <summary>By pending amount, smallest first.</summary>
    AmountIncreasing,

    /// <summary>By pending amount, largest first.</summary>
    AmountDecreasing,

    /// <summary>By bill date, earliest first.</summary>
    BillDate,

    /// <summary>By due date, earliest first.</summary>
    DueDate,
}

/// <summary>
/// The <b>F12 (Configure)</b> values of the six outstandings views (census 11.13 / 11.9, T2-206; IV-508). Vendor,
/// TallyPrime, help.tallysolutions.com/manage-receivables-outstanding-tally/ (last updated 2026-12-16, by content
/// 2026-12-20): <i>"Press F12 (Configure) to set the values you want to view."</i> That page does not list the
/// values; the list is the vendor's <b>Tally.ERP 9</b> page named on <see cref="LedgerNameStyle"/>.
/// <para>Display only: none of these re-nets a bill or changes a pending amount. The vendor's "Range of Bills to
/// show" is not here because it is <see cref="TypeOfBills"/>, the same state Ctrl+B sets.</para>
/// </summary>
public sealed record OutstandingsConfiguration
{
    /// <summary>"Include Post-Dated Transactions" — the Post-Dated Amount of each bill.</summary>
    public bool IncludePostDated { get; init; }

    /// <summary>"Show Bills in Foreign Exchange" — each bill's pending amount in the currency it was recorded in.</summary>
    public bool ShowForeignExchange { get; init; }

    /// <summary>"Show Opening Amount".</summary>
    public bool ShowOpeningAmount { get; init; } = true;

    /// <summary>"Show Due On".</summary>
    public bool ShowDueOn { get; init; } = true;

    /// <summary>"Show Overdue days/ Age of Bill in Days".</summary>
    public bool ShowOverdueDays { get; init; } = true;

    /// <summary>"Show Qty Info in Detailed Format" — item, quantity and rate under each transaction of an open bill.</summary>
    public bool ShowQuantityInfo { get; init; }

    /// <summary>"Show Narrations also" — the narration under each transaction of an open bill.</summary>
    public bool ShowNarrations { get; init; }

    /// <summary>"Appearance of Names".</summary>
    public LedgerNameStyle NameStyle { get; init; } = LedgerNameStyle.NameOnly;

    /// <summary>"Sorting Method".</summary>
    public BillSorting Sorting { get; init; } = BillSorting.Default;

    /// <summary>The values that reproduce the report as it was before F12 acted on it.</summary>
    public static readonly OutstandingsConfiguration Default = new();

    /// <summary>The same for Overdue Receivables / Payables, which never showed the opening amount.</summary>
    public static readonly OutstandingsConfiguration OverdueDefault = new() { ShowOpeningAmount = false };
}

/// <summary>
/// The <b>Alt+F12 (Range)</b> filter of the outstandings views (census 11.9; IV-512). Vendor (TallyPrime,
/// help.tallysolutions.com/outstandings-tally/, by content 2026-12-20): <i>"to use the Range Filter option to search
/// the specific Vouchers"</i>; the fields — Date, Original Amount, Pending Amount, Ledger, Reference number — are on
/// the Tally.ERP 9 page. Every bound is inclusive and a null or blank one does not filter.
/// </summary>
public sealed record BillRangeFilter
{
    public DateOnly? DateFrom { get; init; }
    public DateOnly? DateTo { get; init; }
    public decimal? OriginalMin { get; init; }
    public decimal? OriginalMax { get; init; }
    public decimal? PendingMin { get; init; }
    public decimal? PendingMax { get; init; }
    public string? LedgerContains { get; init; }
    public string? ReferenceContains { get; init; }

    /// <summary>No condition: every bill is kept.</summary>
    public static readonly BillRangeFilter None = new();

    /// <summary>True when no condition is set.</summary>
    public bool IsEmpty => DateFrom is null && DateTo is null && OriginalMin is null && OriginalMax is null
        && PendingMin is null && PendingMax is null
        && string.IsNullOrWhiteSpace(LedgerContains) && string.IsNullOrWhiteSpace(ReferenceContains);

    /// <summary>Whether <paramref name="bill"/> meets every condition. <paramref name="ledger"/> supplies the alias,
    /// so the ledger condition finds a party by either of its names.</summary>
    public bool Keeps(OutstandingBill bill, Domain.Ledger? ledger)
    {
        ArgumentNullException.ThrowIfNull(bill);
        return (DateFrom is null || bill.Date >= DateFrom)
            && (DateTo is null || bill.Date <= DateTo)
            && InRange(bill.Original.Amount, OriginalMin, OriginalMax)
            && InRange(bill.Pending.Amount, PendingMin, PendingMax)
            && KeepsLedger(bill.LedgerName, ledger?.Alias)
            && Contains(bill.Reference, ReferenceContains);
    }

    /// <summary>The two conditions that can act on a whole ledger row of Group Outstandings: its name and its closing
    /// magnitude (against the Pending Amount bounds).</summary>
    public bool KeepsLedgerRow(GroupOutstandingsRow row, Domain.Ledger? ledger)
    {
        ArgumentNullException.ThrowIfNull(row);
        return InRange(Math.Abs(row.SignedClosing), PendingMin, PendingMax) && KeepsLedger(row.LedgerName, ledger?.Alias);
    }

    private bool KeepsLedger(string name, string? alias)
        => Contains(name, LedgerContains)
        || (!string.IsNullOrWhiteSpace(LedgerContains) && alias is not null && Contains(alias, LedgerContains));

    private static bool InRange(decimal value, decimal? min, decimal? max)
        => (min is null || value >= min) && (max is null || value <= max);

    private static bool Contains(string text, string? part)
        => string.IsNullOrWhiteSpace(part) || text.Contains(part.Trim(), StringComparison.OrdinalIgnoreCase);
}

/// <summary>A bill's pending amount in the one foreign currency all its transactions were recorded in, signed
/// Dr = + / Cr = −.</summary>
public sealed record ForeignPending(Guid CurrencyId, decimal Signed);

/// <summary>
/// The read-only lookups behind the F12 values of the outstandings views. None of them feeds the bill netting:
/// <see cref="Outstandings"/> is untouched.
/// </summary>
public static class OutstandingsDisplay
{
    /// <summary>The key one bill is looked up by: its ledger and its reference, case-insensitively as the bill
    /// projection keys it. An empty reference is the ledger's On Account money.</summary>
    public static (Guid LedgerId, string Reference) KeyOf(Guid ledgerId, string? reference)
        => (ledgerId, (reference ?? string.Empty).ToUpperInvariant());

    /// <summary>The ledger's name in the chosen <see cref="LedgerNameStyle"/>.</summary>
    public static string NameOf(Domain.Ledger ledger, LedgerNameStyle style)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        if (string.IsNullOrWhiteSpace(ledger.Alias)) return ledger.Name;
        return style switch
        {
            LedgerNameStyle.AliasOnly => ledger.Alias,
            LedgerNameStyle.NameAndAlias => $"{ledger.Name} ({ledger.Alias})",
            LedgerNameStyle.AliasAndName => $"{ledger.Alias} ({ledger.Name})",
            _ => ledger.Name,
        };
    }

    /// <summary>Orders <paramref name="bills"/> by <paramref name="sorting"/> (stable).</summary>
    public static IReadOnlyList<OutstandingBill> Sort(
        IReadOnlyList<OutstandingBill> bills, BillSorting sorting, Func<OutstandingBill, string> nameOf)
    {
        ArgumentNullException.ThrowIfNull(bills);
        ArgumentNullException.ThrowIfNull(nameOf);
        return sorting switch
        {
            BillSorting.AlphabeticalIncreasing => bills.OrderBy(nameOf, StringComparer.OrdinalIgnoreCase)
                .ThenBy(b => b.Reference, StringComparer.OrdinalIgnoreCase).ToList(),
            BillSorting.AlphabeticalDecreasing => bills.OrderByDescending(nameOf, StringComparer.OrdinalIgnoreCase)
                .ThenByDescending(b => b.Reference, StringComparer.OrdinalIgnoreCase).ToList(),
            BillSorting.AmountIncreasing => bills.OrderBy(b => b.Pending.Amount).ToList(),
            BillSorting.AmountDecreasing => bills.OrderByDescending(b => b.Pending.Amount).ToList(),
            BillSorting.BillDate => bills.OrderBy(b => b.Date).ToList(),
            BillSorting.DueDate => bills.OrderBy(b => b.DueDate).ToList(),
            _ => bills,
        };
    }

    /// <summary>A POST-DATED voucher still ahead of <paramref name="asOf"/> — exactly what
    /// <see cref="LedgerBalances.CountsAsOf(Voucher, DateOnly, VoucherBaseType?)"/> withholds for being post-dated.
    /// A cancelled, optional or provisional voucher is never one.</summary>
    public static bool IsPostDatedAfter(Company company, Voucher v, DateOnly asOf)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(v);
        return v.PostDated && v.Date > asOf && !v.Cancelled && !v.Optional
            && !(company.FindVoucherType(v.TypeId)?.BaseType is { } bt && LedgerBalances.IsProvisionalBaseType(bt));
    }

    /// <summary>
    /// The post-dated money of <paramref name="ledgerIds"/> after <paramref name="asOf"/>, signed Dr = + / Cr = −, per
    /// bill key (<see cref="KeyOf"/>). What no reference carries (On Account, or a line with no bill allocation) sits
    /// under the ledger's empty reference, so one ledger's entries always sum to its whole post-dated movement.
    /// </summary>
    public static IReadOnlyDictionary<(Guid LedgerId, string Reference), decimal> PostDated(
        Company company, IReadOnlySet<Guid> ledgerIds, DateOnly asOf)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(ledgerIds);
        var result = new Dictionary<(Guid, string), decimal>();
        void Add(Guid ledgerId, string reference, decimal signed)
        {
            var key = KeyOf(ledgerId, reference);
            result[key] = result.GetValueOrDefault(key) + signed;
        }

        foreach (var v in company.Vouchers)
        {
            if (!IsPostDatedAfter(company, v, asOf)) continue;
            foreach (var line in v.Lines)
            {
                if (!ledgerIds.Contains(line.LedgerId)) continue;
                var rest = line.Signed;
                foreach (var a in line.BillAllocations)
                {
                    if (a.RefType == BillRefType.OnAccount) continue;
                    var signed = line.Side == DrCr.Debit ? a.Amount.Amount : -a.Amount.Amount;
                    Add(line.LedgerId, a.Name, signed);
                    rest -= signed;
                }
                if (rest != 0m) Add(line.LedgerId, string.Empty, rest);
            }
        }
        return result;
    }

    /// <summary>The post-dated transactions of one bill, in date order — the rows that join
    /// <see cref="Outstandings.TransactionsOf"/> under an open bill while post-dated transactions are included.</summary>
    public static IReadOnlyList<BillTransaction> PostDatedTransactionsOf(
        Company company, Guid ledgerId, string reference, DateOnly asOf)
    {
        ArgumentNullException.ThrowIfNull(company);
        var result = new List<BillTransaction>();
        foreach (var v in company.Vouchers)
        {
            if (!IsPostDatedAfter(company, v, asOf)) continue;
            foreach (var line in v.Lines)
            {
                if (line.LedgerId != ledgerId) continue;
                foreach (var a in line.BillAllocations)
                    if (a.RefType != BillRefType.OnAccount
                        && string.Equals(a.Name, reference, StringComparison.OrdinalIgnoreCase))
                        result.Add(new BillTransaction(v.Id, v.Date, v.TypeId, a.RefType, line.Side, a.Amount));
            }
        }
        return result.OrderBy(t => t.Date).ToList();
    }

    /// <summary>
    /// The pending amount of every bill of <paramref name="ledgerIds"/> whose transactions as of
    /// <paramref name="asOf"/> were ALL recorded in one foreign currency. A bill with any base-currency transaction,
    /// or with two currencies, has no entry: no single foreign figure is true of it. An allocation that is part of its
    /// line takes that share of the line's foreign amount; the sum is rounded to the currency's decimals.
    /// </summary>
    public static IReadOnlyDictionary<(Guid LedgerId, string Reference), ForeignPending> ForeignPendings(
        Company company, IReadOnlySet<Guid> ledgerIds, DateOnly asOf)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(ledgerIds);
        var running = new Dictionary<(Guid, string), ForeignPending?>();
        foreach (var v in company.Vouchers)
        {
            if (!LedgerBalances.CountsAsOf(v, asOf, company.FindVoucherType(v.TypeId)?.BaseType)) continue;
            foreach (var line in v.Lines)
            {
                if (!line.HasBillAllocations || !ledgerIds.Contains(line.LedgerId)) continue;
                foreach (var a in line.BillAllocations)
                {
                    if (a.RefType == BillRefType.OnAccount) continue;
                    var key = KeyOf(line.LedgerId, a.Name);
                    if (line.Forex is not { } fx)
                    {
                        running[key] = null;
                        continue;
                    }
                    var share = a.Amount.Amount * fx.ForexAmount.Amount / line.Amount.Amount;
                    if (line.Side == DrCr.Credit) share = -share;
                    if (!running.TryGetValue(key, out var so)) running[key] = new ForeignPending(fx.CurrencyId, share);
                    else if (so is not null)
                        running[key] = so.CurrencyId == fx.CurrencyId ? so with { Signed = so.Signed + share } : null;
                }
            }
        }

        var result = new Dictionary<(Guid LedgerId, string Reference), ForeignPending>();
        foreach (var (key, value) in running)
            if (value is not null)
                result[key] = value with
                {
                    Signed = Math.Round(value.Signed, company.FindCurrency(value.CurrencyId)?.DecimalPlaces ?? 2,
                        MidpointRounding.AwayFromZero),
                };
        return result;
    }
}
