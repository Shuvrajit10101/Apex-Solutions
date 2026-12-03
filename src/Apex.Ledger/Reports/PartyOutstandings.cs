using Apex.Ledger.Domain;

namespace Apex.Ledger.Reports;

/// <summary>
/// Census 11.9 — <b>Ledger Outstandings</b>: one party ledger's open bills and its On Account money as of a date,
/// with the bills aged under the F6 basis and windows.
///
/// <para><b>Vendor (TallyPrime).</b> help.tallysolutions.com/manage-receivables-outstanding-tally/ (opened by content
/// 2026-12-03, "Last updated on: November 23, 2026") routes it <i>"Gateway of Tally &gt; Display More Reports &gt;
/// Statements of Accounts &gt; Outstandings &gt; Ledger"</i> and has the operator <i>"Select the required
/// customer/supplier ledger from the List of Ledgers."</i> help.tallysolutions.com/tally-prime/analysis-verification/
/// outstandings-tally/ (same day) says the report <i>"displays the details of the Bill-wise and On Account
/// transactions"</i>. Those two halves are <see cref="Bills"/> and <see cref="OnAccount"/>.</para>
///
/// <para><b>The invariant this record is built around:</b> <see cref="SignedTotal"/> is the ledger's own signed
/// closing balance as of <see cref="AsOf"/> (<see cref="LedgerBalances.SignedClosing(Company, Domain.Ledger,
/// DateOnly)"/>), and <see cref="OnAccount"/> is whatever part of it the open bills do not carry. So the report can
/// never total to a figure the ledger itself does not hold (IV-454).</para>
/// </summary>
public sealed record LedgerOutstandings(
    Guid LedgerId,
    string LedgerName,
    OutstandingKind Kind,
    DateOnly AsOf,
    IReadOnlyList<OutstandingBill> Bills,
    decimal SignedTotal,
    IReadOnlyList<AgeingBucket> Ageing)
{
    /// <summary>The F6 basis <see cref="Ageing"/> was bucketed on.</summary>
    public AgeingMethod AgeingMethod { get; init; } = AgeingMethod.ByDueDate;

    /// <summary>The windows <see cref="Ageing"/> was taken over — label every bill from THESE (IV-305).</summary>
    public IReadOnlyList<(string Label, int Lower, int? Upper)> Windows { get; init; } = Outstandings.DefaultBuckets;

    /// <summary>Σ pending over <see cref="Bills"/> — a magnitude toward the ledger's natural side.</summary>
    public Money BillsPending
    {
        get
        {
            var s = 0m;
            foreach (var b in Bills) s += b.Pending.Amount;
            return new Money(s);
        }
    }

    /// <summary>The bills' pending total signed Dr = +, Cr = − (a receivable bill is a debit, a payable a credit).</summary>
    public decimal SignedBills => Kind == OutstandingKind.Receivable ? BillsPending.Amount : -BillsPending.Amount;

    /// <summary>The On Account remainder, signed Dr = + / Cr = −: closing minus what the open bills carry.</summary>
    public decimal SignedOnAccount => SignedTotal - SignedBills;

    /// <summary>The On Account remainder as a (side, magnitude) pair.</summary>
    public LedgerBalance OnAccount => LedgerBalance.FromSigned(SignedOnAccount);

    /// <summary>The ledger's closing as a (side, magnitude) pair — the report's total.</summary>
    public LedgerBalance Total => LedgerBalance.FromSigned(SignedTotal);
}

/// <summary>One ledger row of <see cref="GroupOutstandings"/>.</summary>
public sealed record GroupOutstandingsRow(
    Guid LedgerId,
    string LedgerName,
    OutstandingKind Kind,
    decimal SignedClosing,
    int OpenBillCount,
    Money OverduePending)
{
    /// <summary>The closing as a (side, magnitude) pair: the Debit column holds receivables, Credit payables.</summary>
    public LedgerBalance Closing => LedgerBalance.FromSigned(SignedClosing);
}

/// <summary>
/// Census 11.9 — <b>Group Outstandings</b>: every ledger under one group (at any depth) with its closing balance
/// in a Debit or Credit column, the count of its open bills and the overdue part, plus the ageing of all those
/// bills split receivable / payable.
///
/// <para><b>Vendor (TallyPrime).</b> help.tallysolutions.com/manage-receivables-outstanding-tally/ (opened by content
/// 2026-12-03): route <i>"Gateway of Tally &gt; Display More Reports &gt; Statements of Accounts &gt; Outstandings
/// &gt; Group"</i>; the page says the amounts in the <i>"Credit column"</i> represent payables and those in the Debit
/// column receivables; F5 (Ledger-wise) shows the amount per customer or supplier and Enter on a ledger drills to its
/// outstanding transactions. We open straight on the ledger-wise level (IV-455).</para>
/// </summary>
public sealed record GroupOutstandings(
    Guid GroupId,
    string GroupName,
    DateOnly AsOf,
    IReadOnlyList<GroupOutstandingsRow> Rows,
    IReadOnlyList<AgeingBucket> ReceivableAgeing,
    IReadOnlyList<AgeingBucket> PayableAgeing)
{
    /// <summary>The F6 basis both ageing summaries were bucketed on.</summary>
    public AgeingMethod AgeingMethod { get; init; } = AgeingMethod.ByDueDate;

    /// <summary>The windows both ageing summaries were taken over.</summary>
    public IReadOnlyList<(string Label, int Lower, int? Upper)> Windows { get; init; } = Outstandings.DefaultBuckets;

    /// <summary>Σ of the debit closings (receivables).</summary>
    public Money DebitTotal
    {
        get
        {
            var s = 0m;
            foreach (var r in Rows) if (r.SignedClosing > 0m) s += r.SignedClosing;
            return new Money(s);
        }
    }

    /// <summary>Σ of the credit closings (payables), as a magnitude.</summary>
    public Money CreditTotal
    {
        get
        {
            var s = 0m;
            foreach (var r in Rows) if (r.SignedClosing < 0m) s -= r.SignedClosing;
            return new Money(s);
        }
    }
}

/// <summary>
/// The Ledger-wise and Group-wise outstandings projections (census 11.9). Both are views over
/// <see cref="Outstandings"/> — no second bill netting exists — and over the same closing-balance rule as
/// <see cref="LedgerBalances.SignedClosing(Company, Domain.Ledger, DateOnly)"/>.
/// </summary>
public static class PartyOutstandings
{
    /// <summary>
    /// The Ledger Outstandings of <paramref name="ledgerId"/> as of <paramref name="asOf"/>. A ledger that does
    /// not maintain bill-by-bill carries no bills — its whole closing is On Account — which is the same selection
    /// <see cref="Outstandings.Build"/> makes for Bills Receivable / Payable, so a bill can never appear here that
    /// those reports do not list.
    /// </summary>
    public static LedgerOutstandings BuildLedger(
        Company company,
        Guid ledgerId,
        DateOnly asOf,
        AgeingMethod ageingMethod = AgeingMethod.ByDueDate,
        IReadOnlyList<AgeingPeriod>? ageingPeriods = null)
    {
        ArgumentNullException.ThrowIfNull(company);
        var ledger = company.FindLedger(ledgerId)
            ?? throw new InvalidOperationException($"Ledger {ledgerId} not found.");
        var windows = Outstandings.WindowsFor(ageingMethod, ageingPeriods);
        var kind = Outstandings.KindOf(company, ledger);
        var bills = ledger.MaintainBillByBill
            ? Outstandings.OpenBillsFor(company, ledger, asOf)
            : Array.Empty<OutstandingBill>();
        var closing = LedgerBalances.SignedClosing(company, ledger, asOf);

        return new LedgerOutstandings(ledger.Id, ledger.Name, kind, asOf, bills, closing,
            Outstandings.AgeingOf(bills, asOf, ageingMethod, windows))
        {
            AgeingMethod = ageingMethod,
            Windows = windows,
        };
    }

    /// <summary>
    /// The Group Outstandings of <paramref name="groupId"/> as of <paramref name="asOf"/>: one row per ledger under
    /// the group at any depth whose closing is non-zero or which still carries an open bill, in name order.
    /// One <see cref="Outstandings.Build"/> call supplies every bill, so a row's open bills are exactly the ones
    /// Bills Receivable / Payable list for that party.
    /// </summary>
    public static GroupOutstandings BuildGroup(
        Company company,
        Guid groupId,
        DateOnly asOf,
        AgeingMethod ageingMethod = AgeingMethod.ByDueDate,
        IReadOnlyList<AgeingPeriod>? ageingPeriods = null)
    {
        ArgumentNullException.ThrowIfNull(company);
        var group = company.FindGroup(groupId)
            ?? throw new InvalidOperationException($"Group {groupId} not found.");
        var windows = Outstandings.WindowsFor(ageingMethod, ageingPeriods);

        var members = new List<Domain.Ledger>();
        var closing = new Dictionary<Guid, decimal>();
        foreach (var l in company.Ledgers)
        {
            if (!ClassificationRules.LedgerIsUnderGroup(l, groupId, company)) continue;
            members.Add(l);
            closing[l.Id] = l.SignedOpening;
        }

        // ONE voucher pass for the closings, on the rule LedgerBalances.SignedClosing applies.
        foreach (var v in company.Vouchers)
        {
            if (!LedgerBalances.CountsAsOf(v, asOf, company.FindVoucherType(v.TypeId)?.BaseType)) continue;
            foreach (var line in v.Lines)
                if (closing.TryGetValue(line.LedgerId, out var running))
                    closing[line.LedgerId] = running + line.Signed;
        }

        var all = Outstandings.Build(company, asOf, scenario: null, ageingMethod, TypeOfBills.AllBills, ageingPeriods);
        var billsByLedger = new Dictionary<Guid, List<OutstandingBill>>();
        foreach (var b in all.Receivables.Concat(all.Payables))
        {
            if (!closing.ContainsKey(b.LedgerId)) continue;
            if (!billsByLedger.TryGetValue(b.LedgerId, out var list)) billsByLedger[b.LedgerId] = list = new();
            list.Add(b);
        }

        var rows = new List<GroupOutstandingsRow>();
        var receivableBills = new List<OutstandingBill>();
        var payableBills = new List<OutstandingBill>();
        foreach (var l in members.OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase))
        {
            billsByLedger.TryGetValue(l.Id, out var bills);
            bills ??= new List<OutstandingBill>();
            if (closing[l.Id] == 0m && bills.Count == 0) continue;

            var overdue = 0m;
            foreach (var b in bills) if (b.IsOverdue(asOf)) overdue += b.Pending.Amount;
            var kind = Outstandings.KindOf(company, l);
            (kind == OutstandingKind.Receivable ? receivableBills : payableBills).AddRange(bills);
            rows.Add(new GroupOutstandingsRow(l.Id, l.Name, kind, closing[l.Id], bills.Count, new Money(overdue)));
        }

        return new GroupOutstandings(group.Id, group.Name, asOf, rows,
            Outstandings.AgeingOf(receivableBills, asOf, ageingMethod, windows),
            Outstandings.AgeingOf(payableBills, asOf, ageingMethod, windows))
        {
            AgeingMethod = ageingMethod,
            Windows = windows,
        };
    }
}
