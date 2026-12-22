using Apex.Ledger.Domain;
using Apex.Ledger.Services;

namespace Apex.Ledger.Reports;

/// <summary>
/// <b>Form GSTR-9C</b> — the self-certified <b>reconciliation statement</b> (Phase 9 slice 8a; RQ-17; DP-18) that
/// reconciles the annual return (<see cref="Gstr9"/>) turnover, tax and ITC to the <b>audited annual financial
/// statements</b> (the books). Self-certified since FY2020-21 (no CA/CMA attestation); applicability AATO &gt; ₹5 cr —
/// treated here as <b>advisory</b> (the app has no turnover-history gate), so it is produced for any regular GST company.
/// <para>
/// The two sides are computed <b>independently</b> — the books (the FY-window <see cref="ProfitAndLoss.TotalIncome"/> +
/// the FY gross-accrual tax-ledger legs) versus the return (<see cref="Gstr9"/>) — and the <b>unreconciled difference is
/// COMPUTED AND SHOWN, never forced to zero</b> (that transparent delta is the whole deliverable; the accrual books and
/// the posted GST lines legitimately differ on Schedule-III supplies, non-GST income, timing). The "per books" anchors
/// are FY-WINDOW GROSS ACCRUAL FLOWS — the P&amp;L revenue and the Output-credit / Input-debit legs over <c>[From, To]</c>
/// — NOT from-inception net closings (which prior-FY residuals inflate and the Rule-88A set-off / PMT-06 discharge drain).
/// </para>
/// <list type="bullet">
///   <item><b>Part A Table 5</b> — gross-turnover recon: 5A books turnover → 5Q return turnover → <b>5R unreconciled</b>.</item>
///   <item><b>Part III Tables 9–11</b> — tax recon: tax per return vs tax per books → <b>11 unreconciled tax</b>.</item>
///   <item><b>Part B Table 12</b> — net-ITC recon: 12A ITC per books → 12E ITC per GSTR-9 → <b>12F unreconciled</b>.</item>
/// </list>
/// A Composition dealer and a GST-off company (e.g. the accounts-only Robert fixture) yield a not-applicable statement.
/// Deterministic, paisa-exact; posts and persists nothing.
/// </summary>
public sealed record Gstr9c(
    DateOnly From,
    DateOnly To,
    bool Applicable,
    string? Gstin,
    string LegalName)
{
    // ---- Part A Table 5 — reconciliation of gross turnover. ----
    /// <summary>5A — turnover as per the audited financial statements (the FY-window P&amp;L total income anchor).</summary>
    public Money Table5ABooksTurnover { get; init; }
    /// <summary>5Q — turnover as declared in the annual return (GSTR-9 Table 5N total turnover).</summary>
    public Money Table5QReturnTurnover { get; init; }
    /// <summary>5C — "Unadjusted advances at the end of the Financial Year (+)" (official form, CBIC CGST Rules Part B
    /// forms, 01-06-2021): the taxed service advances received on or before the year end and neither adjusted nor
    /// refunded by it (wave 18 nd, T2-211). Read off the advance register, not off GSTR-9.</summary>
    public Money Table5CUnadjustedAdvancesEnd { get; init; }
    /// <summary>5I — "Unadjusted Advances at the beginning of the Financial Year (-)": the same register as of the day
    /// before the year starts.</summary>
    public Money Table5IUnadjustedAdvancesBeginning { get; init; }

    /// <summary>5P — annual turnover after the adjustments this product can state (5A + 5C − 5I). The other adjustment
    /// rows of the form (unbilled revenue, deemed supply, discounts, …) have no source in the books and are not built.</summary>
    public Money Table5PAdjustedTurnover => new(Table5ABooksTurnover.Amount
        + Table5CUnadjustedAdvancesEnd.Amount - Table5IUnadjustedAdvancesBeginning.Amount);

    // ---- Part III Tables 9–11 — reconciliation of rate-wise tax liability. ----
    /// <summary>Tax payable as per GSTR-9 (Table 9 payable = Table 4 total tax).</summary>
    public Money Table9TaxPerReturn { get; init; }
    /// <summary>Tax payable as per the books (Σ the Output tax-ledger CREDIT legs over the FY — output tax charged —
    /// less the DEBIT legs a return note posted there).</summary>
    public Money Table9TaxPerBooks { get; init; }

    // ---- Part B Table 12 — reconciliation of net ITC. ----
    /// <summary>12A — ITC availed as per the audited books (Σ the Input tax-ledger DEBIT legs over the FY — ITC availed —
    /// less the CREDIT legs a return note posted there).</summary>
    public Money Table12ABooksItc { get; init; }
    /// <summary>12E — net ITC as per GSTR-9 (Table 6 availed − Table 7 reversed).</summary>
    public Money Table12EReturnItc { get; init; }

    // ---- The unreconciled-difference lines — COMPUTED AND SHOWN, never forced to zero. ----

    /// <summary>5R — the unreconciled gross-turnover difference (5P books after adjustments − 5Q return; 5P is 5A on a
    /// book with no advances). Reported, never forced to zero.</summary>
    public Money Table5RUnreconciledTurnover => new(Table5PAdjustedTurnover.Amount - Table5QReturnTurnover.Amount);

    /// <summary>Table 11 — the unreconciled tax difference (return − books). Reported, never forced to zero.</summary>
    public Money Table11UnreconciledTax => new(Table9TaxPerReturn.Amount - Table9TaxPerBooks.Amount);

    /// <summary>12F — the unreconciled net-ITC difference (12A books − 12E return). Reported, never forced to zero.</summary>
    public Money Table12FUnreconciledItc => new(Table12ABooksItc.Amount - Table12EReturnItc.Amount);

    /// <summary>
    /// Builds GSTR-9C for a regular company over the FY <c>[fyFrom, fyTo]</c>, reconciling GSTR-9 to the books; a
    /// Composition dealer and a GST-off company yield a not-applicable statement.
    /// </summary>
    public static Gstr9c Build(Company company, DateOnly fyFrom, DateOnly fyTo, Guid? registrationId = null)
    {
        ArgumentNullException.ThrowIfNull(company);

        // 9C reconciles a regular taxpayer's GSTR-9 to the audited books; a Composition dealer and a GST-off company
        // (e.g. accounts-only Robert) yield a not-applicable statement (ER-13 auto).
        if (!company.GstEnabled || company.Gst?.RegistrationType == GstRegistrationType.Composition)
            return NotApplicable(company, fyFrom, fyTo, registrationId);

        // The two sides — computed INDEPENDENTLY (fact 2): the return (GSTR-9) and the books (P&L income + the Input /
        // Output tax-ledger closings). The unreconciled differences are the record's computed properties (never forced).
        var g9 = Gstr9.Build(company, fyFrom, fyTo, registrationId);

        // 5A "books turnover" is the FY-WINDOW revenue, NOT the cumulative books-begin→To income: the return side (5Q)
        // is strictly FY-scoped, so a prior-FY sale must not inflate the books side (else 5R is spuriously non-zero for a
        // perfectly reconciled multi-year company). Use the windowed P&L overload over [fyFrom, fyTo].
        var books = ProfitAndLoss.Build(company, fyTo, new ReportOptions { Period = new PeriodRange(fyFrom, fyTo) });
        var gst = new GstService(company);

        // The tax/ITC "per books" anchors must be the FY GROSS ACCRUAL flows, NOT the from-inception NET closing
        // balances: a Rule-88A set-off (Dr Output / Cr Input) and a PMT-06 cash discharge (Dr Output / Cr Cash) draw the
        // net closings toward zero, so a normally-discharged company would spuriously show Table 11 = the full liability
        // and Table 12F = −(the full ITC). We instead sum only the ACCRUAL-direction legs over [fyFrom, fyTo]: the Output
        // ledgers' CREDIT legs (output tax CHARGED) and the Input ledgers' DEBIT legs (ITC AVAILED). A net movement would
        // still be wrong (it nets out the discharge legs) — so the leg-sum is directional. This leaves the unreconciled
        // lines surfacing only GENUINE book-vs-return differences, never the routine discharge.

        // FY-windowed directional leg-sum over a tax ledger: Σ the line amounts on it whose DrCr side matches `side`,
        // counted over [fyFrom, fyTo] (opening balance + prior-FY vouchers excluded). Isolates the accrual legs from the
        // opposite-side set-off / payment discharge legs.
        //
        // 🔴 T2-114 (census 6.12 clause ii) — A RETURN NOTE IS AN ACCRUAL REVERSAL, NOT A DISCHARGE. A sales-return
        // Credit Note posts its Output tax on the DEBIT side and a purchase-return Debit Note posts its Input tax on
        // the CREDIT side (ComputeInvoiceTax `reverseSides: IsReturnNote`). The pure directional sum dropped both, so
        // the books anchors stayed GROSS while GSTR-9 Tables 4/6 (off GSTR-3B, signed since PR #145) were NET, and
        // Table 11 / 12F reported the return itself as an unreconciled difference. So an opposite-side leg is
        // SUBTRACTED when — and only when — the voucher posting it is a return note; the Rule-88A set-off (Journal)
        // and the PMT-06 cash discharge (Payment) are not return notes and stay excluded exactly as before.
        //
        // 🔴 WAVE 18 nd (T2-211) — THE RELEASE OF AN ADVANCE'S TAX IS AN ACCRUAL REVERSAL TOO. A taxed advance posts
        // Cr Output on its receipt (AdvanceReceiptService.BuildAdvanceReceipt); when the advance is adjusted against an
        // invoice or refunded, the release pair posts Dr Output / Cr "Output Tax on Advances". The pure directional sum
        // kept the receipt's Cr and dropped the release's Dr, so the books anchor counted an adjusted advance's tax AND
        // the invoice's own tax, and Table 11 reported the advance tax as unreconciled (measured −1,933.33 on
        // Gstr9AdvanceAndRcmOutwardReloadTests' book, whose true answer is 0). A voucher that CREDITS the suspense is
        // that release, so its opposite-side Output leg is subtracted exactly as a return note's is.
        var advanceSuspense = company.FindLedgerByName(GstService.AdvanceTaxSuspenseLedgerName);
        decimal LegSum(Domain.Ledger ledger, DrCr side)
        {
            var sum = 0m;
            foreach (var v in company.Vouchers)
            {
                if (v.Date < fyFrom) continue;
                var type = company.FindVoucherType(v.TypeId);
                if (type is null || !LedgerBalances.CountsAsOf(v, fyTo, type.BaseType)) continue;
                var isReturnNote = VoucherEffects.IsReturnNote(type.BaseType)
                    || (advanceSuspense is not null
                        && v.Lines.Any(l => l.LedgerId == advanceSuspense.Id && l.Side == DrCr.Credit));
                foreach (var line in v.Lines)
                {
                    if (line.LedgerId != ledger.Id) continue;
                    if (line.Side == side) sum += line.Amount.Amount;
                    else if (isReturnNote) sum -= line.Amount.Amount;
                }
            }
            return sum;
        }

        // ITC per books = Σ the Input {head} DEBIT legs over the FY (ITC availed); the set-off's Cr Input utilisation leg
        // is on the opposite side, so it is excluded and never nets the anchor down.
        decimal InputAccrual(GstTaxHead head)
        {
            var l = gst.FindTaxLedger(head, GstTaxDirection.Input);
            return l is null ? 0m : LegSum(l, DrCr.Debit);
        }

        // Tax per books = Σ the Output {head} CREDIT legs over the FY (output tax charged); the set-off's Dr Output and
        // the cash discharge's Dr Output legs are on the opposite side, so they are excluded.
        decimal OutputAccrual(GstTaxHead head)
        {
            var l = gst.FindTaxLedger(head, GstTaxDirection.Output);
            return l is null ? 0m : LegSum(l, DrCr.Credit);
        }

        var booksItc = InputAccrual(GstTaxHead.Central) + InputAccrual(GstTaxHead.State) + InputAccrual(GstTaxHead.Integrated);
        var booksTax = OutputAccrual(GstTaxHead.Central) + OutputAccrual(GstTaxHead.State) + OutputAccrual(GstTaxHead.Integrated);

        return new Gstr9c(fyFrom, fyTo, true, Gstr9.GstinOf(company, registrationId), company.Name)
        {
            Table5ABooksTurnover = books.TotalIncome,      // 5A — audited P&L revenue (the books anchor)
            Table5QReturnTurnover = g9.Table5NTurnover,    // 5Q — GSTR-9 total turnover
            Table5CUnadjustedAdvancesEnd = new Money(UnadjustedAdvancesAsOf(company, fyTo, registrationId)),
            Table5IUnadjustedAdvancesBeginning = new Money(UnadjustedAdvancesAsOf(company, fyFrom.AddDays(-1), registrationId)),
            Table9TaxPerReturn = g9.Table4TotalTax,        // tax per GSTR-9 (Table 9 payable)
            Table9TaxPerBooks = new Money(booksTax),       // tax per books (Output-ledger postings)
            Table12ABooksItc = new Money(booksItc),        // 12A — ITC per books (Input-ledger closings)
            Table12EReturnItc = g9.NetItc,                 // 12E — net ITC per GSTR-9 (6 − 7)
        };
    }

    /// <summary>
    /// The taxed service advances outstanding at the close of <paramref name="asOf"/>: received by then (the receipt
    /// voucher counts as of that day) and neither adjusted against an invoice nor refunded by then. Taxed advances only,
    /// because those are the advances GSTR-9 Table 4F (and so 5N) carries; a de-taxed goods advance is in neither side.
    /// Scoped by the RECEIPT voucher's registration, as GSTR-1 Table 11A is.
    /// </summary>
    internal static decimal UnadjustedAdvancesAsOf(Company company, DateOnly asOf, Guid? registrationId)
    {
        if (company.AdvanceReceipts.Count == 0) return 0m;
        var scope = registrationId is { } req ? (Guid?)(req == Guid.Empty ? GstRegistration.PrimaryId : req) : null;
        bool CountsBy(Guid? voucherId) =>
            voucherId is { } id && company.FindVoucher(id) is { } v && v.Date <= asOf
            && company.FindVoucherType(v.TypeId) is { } t && LedgerBalances.CountsAsOf(v, asOf, t.BaseType);

        var sum = 0m;
        foreach (var a in company.AdvanceReceipts)
        {
            if (!a.IsService || a.AdvanceTax.Amount == 0m) continue;
            if (scope is { } s && (company.FindVoucher(a.ReceiptVoucherId) is not { } rv
                                   || GstReportSupport.RegistrationOf(rv) != s)) continue;
            if (!CountsBy(a.ReceiptVoucherId)) continue;
            if (CountsBy(a.AdjustedAgainstInvoiceVoucherId) || CountsBy(a.RefundVoucherId)) continue;
            sum += a.AdvanceAmount.Amount;
        }
        return sum;
    }

    /// <summary>The not-applicable 9C, named for the registration it was asked for — see
    /// <see cref="Gstr9.GstinOf"/> for why the primary's GSTIN was the wrong answer here.</summary>
    private static Gstr9c NotApplicable(Company company, DateOnly fyFrom, DateOnly fyTo, Guid? registrationId) =>
        new(fyFrom, fyTo, false, Gstr9.GstinOf(company, registrationId), company.Name);
}
