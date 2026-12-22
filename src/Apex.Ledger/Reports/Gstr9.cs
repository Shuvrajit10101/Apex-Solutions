using System.Globalization;
using Apex.Ledger.Domain;
using Apex.Ledger.Services;

namespace Apex.Ledger.Reports;

/// <summary>
/// <b>Form GSTR-9</b> — the regular taxpayer's <b>annual</b> return (Phase 9 slice 8a; RQ-17; DP-18). A pure, read-only
/// projection over an FY window <c>[fyFrom, fyTo]</c>, built <b>by construction</b> as the <b>Σ of the year's already-
/// rounded monthly (or quarterly, QRMP) GSTR-3B / GSTR-1</b> — never a whole-FY re-aggregation that would round
/// differently and silently break the foot to the monthly returns (the top risk; mirrors the <c>Gstr4</c> Σ-of-quarters
/// template). Every figure therefore reconciles to Σ(the year's <see cref="Gstr3b"/>) and Σ(the year's <see cref="Gstr1"/>)
/// to the paisa.
/// <list type="bullet">
///   <item><b>Part II Table 4</b> — outward + inward-RCM supplies on which tax IS payable (Σ 3B 3.1 + 3.1(d), net of §34).</item>
///   <item><b>Part II Table 4F</b> — advances taxed but not yet invoiced (Σ GSTR-1 11A − 11B; wave 18 nd, T2-211).
///     <b>Tables 5C / 5H / 5I</b> — supplies on which the recipient pays reverse charge and their notes (Σ GSTR-1 4B).</item>
///   <item><b>Part II Table 5</b> — outward supplies on which tax is NOT payable (Σ 3B exempt/nil/non-GST). 5N turnover
///     is the anchor <see cref="Gstr9c"/> reconciles to the audited books.</item>
///   <item><b>Part III Table 6</b> — ITC availed (Σ 3B 4(A) forward + RCM ITC); Table 7 — ITC reversed, sub-bucketed by
///     rule (7A Rule 37/37A, 7C Rule 42, 7D Rule 43, 7E §17(5), 7H other) off the posted reversal tag; Table 8 — ITC
///     recon (8A from imported GSTR-2B, 8D = 8A − 8B, <b>reported, never forced to zero</b>).</item>
///   <item><b>Part IV Table 9</b> — tax paid: through ITC (Σ Rule-88A set-off Table 6.1) vs in cash (Σ PMT-06 challans).</item>
///   <item><b>Part VI Table 17</b> — HSN summary of outward supplies (Σ the year's <see cref="Gstr1.HsnSummary"/>).</item>
/// </list>
/// A Composition dealer (files 9A, <see cref="Gstr9a"/>) and a GST-off company yield a <b>not-applicable</b> (all-zero)
/// return, so ER-13 is automatic. Cess is ring-fenced in its own columns (ER-2). Deterministic, paisa-exact; posts and
/// persists nothing.
/// </summary>
public sealed record Gstr9(
    DateOnly From,
    DateOnly To,
    bool Applicable,
    string? Gstin,
    string LegalName)
{
    // ---- Part II Table 4 — outward + inward-RCM on which tax IS payable (Σ 3B, net of §34 CDN). Cess ring-fenced. ----
    /// <summary>Table 4 — forward outward CGST (Σ 3B 3.1(a), net of §34 credit/debit notes).</summary>
    public Money Table4Cgst { get; init; }
    /// <summary>Table 4 — forward outward SGST/UTGST.</summary>
    public Money Table4Sgst { get; init; }
    /// <summary>Table 4 — forward outward IGST.</summary>
    public Money Table4Igst { get; init; }
    /// <summary>Table 4 — forward outward Compensation Cess (ring-fenced, ER-2).</summary>
    public Money Table4Cess { get; init; }
    /// <summary>Table 4G — inward reverse-charge CGST (Σ 3B 3.1(d)).</summary>
    public Money Table4RcmCgst { get; init; }
    /// <summary>Table 4G — inward reverse-charge SGST/UTGST.</summary>
    public Money Table4RcmSgst { get; init; }
    /// <summary>Table 4G — inward reverse-charge IGST.</summary>
    public Money Table4RcmIgst { get; init; }
    /// <summary>Table 4G — inward reverse-charge Compensation Cess (ring-fenced, ER-2).</summary>
    public Money Table4RcmCess { get; init; }
    /// <summary>Table 4N — the taxable value of outward supplies on which tax is payable (Σ 3B taxable outward value).</summary>
    public Money Table4TaxableValue { get; init; }

    // ---- Part II Table 4F — advances on which tax has been paid but invoice has not been issued (wave 18 nd, T2-211).
    // Official form (CBIC, CGST Rules Part B forms, 01-06-2021), instruction 4F: "Details of all unadjusted advances i.e.
    // advance has been received and tax has been paid but invoice has not been issued in the current year shall be
    // declared here. Table 11A of FORM GSTR-1 may be used for filling up these details." Σ over the year's GSTR-1s of
    // Table 11A less Table 11B (an adjustment or a Rule-51 refund), so the figure is the year's net unadjusted advance.
    /// <summary>Table 4F — taxable value of the year's advances not yet invoiced (Σ GSTR-1 11A − 11B).</summary>
    public Money Table4FAdvanceValue { get; init; }
    /// <summary>Table 4F — CGST on those advances.</summary>
    public Money Table4FCgst { get; init; }
    /// <summary>Table 4F — SGST/UTGST on those advances.</summary>
    public Money Table4FSgst { get; init; }
    /// <summary>Table 4F — IGST on those advances.</summary>
    public Money Table4FIgst { get; init; }

    // ---- Part II Table 5 — outward on which tax is NOT payable (exempt / nil / non-GST). ----
    /// <summary>Table 5 — exempt / nil-rated / non-GST outward value (Σ 3B exempt bucket).</summary>
    public Money Table5ExemptNilNonGst { get; init; }

    // ---- Part II Tables 5C / 5H / 5I — outward supplies on which the recipient pays reverse charge (wave 18 nd, T2-211).
    // Official form, instruction 5C: "Aggregate value of supplies made to registered persons on which tax is payable by
    // the recipient on reverse charge basis. Details of debit and credit notes are to be mentioned separately. Table 4B
    // of FORM GSTR-1 may be used for filling up these details." The notes go to 5H (credit, −) and 5I (debit, +).
    /// <summary>Table 5C — the year's outward supplies on which the recipient pays reverse charge (GSTR-1 Table 4B
    /// supplies, before notes).</summary>
    public Money Table5CRcmOutwardValue { get; init; }
    /// <summary>Table 5H — credit notes issued against Table 5C supplies, as a positive amount the form subtracts.</summary>
    public Money Table5HCreditNotes { get; init; }
    /// <summary>Table 5I — debit notes issued against Table 5C supplies, as a positive amount the form adds.</summary>
    public Money Table5IDebitNotes { get; init; }

    // ---- Tables 4D / 4E / 5B / 6E (wave 18 nd, T2-212, schema v75). Each is a PART of a figure above, never added to it:
    // 4D and 4E are inside Table 4, 5B inside Table 5, 6E inside Table 6. They are the annual computation's category
    // rows over the year (GstAnnualComputation.Contributions), which foot to the GSTR-3B figures by construction, and are
    // net of their notes as the rest of Table 4 / 5 here is. Zero on a book with no SEZ / deemed-export party and no
    // import-of-goods purchase, where they are not even computed.
    /// <summary>Table 4D — supplies to SEZ on payment of tax: taxable value.</summary>
    public Money Table4DSezValue { get; init; }
    /// <summary>Table 4D — IGST.</summary>
    public Money Table4DSezIgst { get; init; }
    /// <summary>Table 4E — deemed exports: taxable value.</summary>
    public Money Table4EDeemedExportValue { get; init; }
    /// <summary>Table 4E — CGST.</summary>
    public Money Table4EDeemedExportCgst { get; init; }
    /// <summary>Table 4E — SGST/UTGST.</summary>
    public Money Table4EDeemedExportSgst { get; init; }
    /// <summary>Table 4E — IGST.</summary>
    public Money Table4EDeemedExportIgst { get; init; }
    /// <summary>Table 5B — supplies to SEZ without payment of tax.</summary>
    public Money Table5BSezValue { get; init; }
    /// <summary>Table 6E — ITC on import of goods, IGST.</summary>
    public Money Table6EImportOfGoodsIgst { get; init; }

    // ---- Part III Table 6 — ITC availed during the FY (Σ 3B 4(A) forward + RCM ITC). Cess ring-fenced. ----
    /// <summary>Table 6 — ITC availed, CGST (forward 4(A)(5) + RCM 4(A)(3)).</summary>
    public Money Table6Cgst { get; init; }
    /// <summary>Table 6 — ITC availed, SGST/UTGST.</summary>
    public Money Table6Sgst { get; init; }
    /// <summary>Table 6 — ITC availed, IGST (forward + import 4(A)(2) + other RCM 4(A)(3)).</summary>
    public Money Table6Igst { get; init; }
    /// <summary>Table 6 — ITC availed, Compensation Cess (ring-fenced, ER-2).</summary>
    public Money Table6Cess { get; init; }
    /// <summary>Table 6H — ITC reclaimed (Σ 3B 4(D)(1) reclaim of an earlier reversal), GST heads.</summary>
    public Money Table6HReclaimed { get; init; }
    // Wave 17 mc (census 6.12, T2-200): Table 6H / Table 7 by tax head, for the GST Annual Computation only. They are
    // the same posted lines the single figures sum; GstReturnJson writes named members and does not write these.
    /// <summary>Table 6H — reclaimed, CGST.</summary>
    public Money Table6HCgst { get; init; }
    /// <summary>Table 6H — reclaimed, SGST/UTGST.</summary>
    public Money Table6HSgst { get; init; }
    /// <summary>Table 6H — reclaimed, IGST.</summary>
    public Money Table6HIgst { get; init; }
    /// <summary>Table 6H — reclaimed, Compensation Cess (ring-fenced, not in <see cref="Table6HReclaimed"/>).</summary>
    public Money Table6HCess { get; init; }

    // ---- Part III Table 7 — ITC reversed + ineligible, sub-bucketed by rule (GST heads; cess ring-fenced separately). ----
    /// <summary>Table 7A — Rule 37 / 37A reclaimable reversals (GST heads, excl cess).</summary>
    public Money Table7Rule37 { get; init; }
    /// <summary>Table 7B — Rule 39: ISD credit notes received (wave 19 pd, T2-212 (4); journals tagged
    /// <see cref="GstAdjustmentKind.ReversalRule39"/>). Zero on every book that records none (ER-13).</summary>
    public Money Table7Rule39 { get; init; }
    /// <summary>Table 7C — Rule 42 (inputs / input-services common credit) reversal.</summary>
    public Money Table7Rule42 { get; init; }
    /// <summary>Table 7D — Rule 43 (capital-goods common credit) reversal.</summary>
    public Money Table7Rule43 { get; init; }
    /// <summary>Table 7E — §17(5) blocked-credit reversal.</summary>
    public Money Table7Section17_5 { get; init; }
    /// <summary>Table 7H — other reversals (ineligible / §34 credit note).</summary>
    public Money Table7Other { get; init; }
    /// <summary>Table 7 — Compensation Cess reversed across all rules (ring-fenced, ER-2).</summary>
    public Money Table7Cess { get; init; }
    /// <summary>Table 7 — CGST reversed across all rules (wave 17 mc; not a filed cell of its own).</summary>
    public Money Table7Cgst { get; init; }
    /// <summary>Table 7 — SGST/UTGST reversed across all rules.</summary>
    public Money Table7Sgst { get; init; }
    /// <summary>Table 7 — IGST reversed across all rules.</summary>
    public Money Table7Igst { get; init; }

    // ---- Part III Table 8 — ITC reconciliation (8A from GSTR-2B; 8D = 8A − 8B, reported). ----
    /// <summary>Table 8A — ITC as per the year's imported GSTR-2B (Σ the ITC-available lines' GST tax; cess separate).</summary>
    public Money Table8A { get; init; }
    /// <summary>Table 8A — Compensation Cess as per GSTR-2B (ring-fenced, ER-2).</summary>
    public Money Table8ACess { get; init; }

    // ---- Part IV Table 9 — tax paid (through ITC vs in cash). ----
    /// <summary>Table 9 — tax paid through ITC (Σ Rule-88A set-off Table 6.1 credit utilisation, S7 gst_setoff_lines).</summary>
    public Money Table9PaidThroughItc { get; init; }
    /// <summary>Table 9 — tax paid in cash (Σ PMT-06 deposits, S7 gst_challans).</summary>
    public Money Table9PaidInCash { get; init; }

    // ---- Part VI Table 17 — HSN summary of OUTWARD supplies (Σ the year's GSTR-1 HSN). ----
    /// <summary>Table 17 — the year's outward HSN summary (Σ each month's <see cref="Gstr1.HsnSummary"/>, merged by HSN).</summary>
    public IReadOnlyList<Gstr1HsnRow> Table17Hsn { get; init; } = [];

    // ---- Part VI Table 18 — HSN summary of INWARD supplies (census 6.12). ----
    /// <summary>Table 18 — the year's inward HSN summary (<see cref="Gstr1.InwardHsnSummary"/> over the FY), signed so a
    /// purchase return nets its HSN row down.</summary>
    public IReadOnlyList<Gstr1HsnRow> Table18InwardHsn { get; init; } = [];

    // ---- Computed foot-checks / derived figures ----

    /// <summary>Table 4 total tax payable (forward outward + 4F advances + inward-RCM, GST heads; cess ring-fenced, ER-2).
    /// The form's 4N is "Supplies and advances on which tax is to be paid", so the 4F tax is part of it.</summary>
    public Money Table4TotalTax => new(
        Table4Cgst.Amount + Table4Sgst.Amount + Table4Igst.Amount +
        Table4FCgst.Amount + Table4FSgst.Amount + Table4FIgst.Amount +
        Table4RcmCgst.Amount + Table4RcmSgst.Amount + Table4RcmIgst.Amount);

    /// <summary>Table 4F — Σ the tax on the year's unadjusted advances.</summary>
    public Money Table4FTotalTax => new(Table4FCgst.Amount + Table4FSgst.Amount + Table4FIgst.Amount);

    /// <summary>Table 5C net of its notes (5C − 5H + 5I): the year's GSTR-1 Table 4B.</summary>
    public Money Table5CNetOfNotes =>
        new(Table5CRcmOutwardValue.Amount - Table5HCreditNotes.Amount + Table5IDebitNotes.Amount);

    /// <summary>Table 5N — "Total Turnover (including advances) (4N + 5M − 4G)": taxable outward value, 4F advances,
    /// exempt/nil/non-GST and the 5C reverse-charge supplies net of their notes. The anchor GSTR-9C 5Q reconciles to.</summary>
    public Money Table5NTurnover => new(Table4TaxableValue.Amount + Table4FAdvanceValue.Amount
                                        + Table5ExemptNilNonGst.Amount + Table5CNetOfNotes.Amount);

    /// <summary>Table 6 — total ITC availed across the GST heads (excl cess, ER-2).</summary>
    public Money Table6ItcAvailed => new(Table6Cgst.Amount + Table6Sgst.Amount + Table6Igst.Amount);

    /// <summary>Table 7 — total ITC reversed across the rule sub-buckets (GST heads, excl cess, ER-2).</summary>
    public Money Table7ItcReversed => new(
        Table7Rule37.Amount + Table7Rule39.Amount + Table7Rule42.Amount + Table7Rule43.Amount +
        Table7Section17_5.Amount + Table7Other.Amount);

    /// <summary>Table 8B — ITC availed as per GSTR-9 Table 6 (the return side of the 8A reconciliation).</summary>
    public Money Table8B => Table6ItcAvailed;

    /// <summary>Table 8D — the ITC-reconciliation difference (8A − 8B). <b>Reported, never forced to zero.</b></summary>
    public Money Table8D => new(Table8A.Amount - Table8B.Amount);

    /// <summary>Table 9 — total tax payable declared (= Table 4 total tax).</summary>
    public Money Table9Payable => Table4TotalTax;

    /// <summary>Net ITC per GSTR-9 (Table 6 availed − Table 7 reversed), consumed by GSTR-9C Table 12E.</summary>
    public Money NetItc => new(Table6ItcAvailed.Amount - Table7ItcReversed.Amount);

    /// <summary>Table 17 — Σ taxable value across the outward HSN rows.</summary>
    public Money Table17TaxableValue => new(Table17Hsn.Sum(h => h.TaxableValue.Amount));

    /// <summary>Table 17 — Σ tax across the outward HSN rows.</summary>
    public Money Table17TotalTax => new(Table17Hsn.Sum(h => h.TotalTax.Amount));

    /// <summary>Table 18 — Σ taxable value across the inward HSN rows.</summary>
    public Money Table18TaxableValue => new(Table18InwardHsn.Sum(h => h.TaxableValue.Amount));

    /// <summary>Table 18 — Σ tax across the inward HSN rows (cess ring-fenced, ER-2).</summary>
    public Money Table18TotalTax => new(Table18InwardHsn.Sum(h => h.TotalTax.Amount));

    /// <summary>
    /// Builds GSTR-9 for a regular company over the FY <c>[fyFrom, fyTo]</c>; a Composition dealer (files 9A) and a
    /// GST-off company yield a not-applicable (all-zero) return.
    /// </summary>
    public static Gstr9 Build(Company company, DateOnly fyFrom, DateOnly fyTo, Guid? registrationId = null)
    {
        ArgumentNullException.ThrowIfNull(company);

        // A Composition dealer files 9A (not 9); a GST-off company has nothing to report ⇒ not-applicable (ER-13 auto).
        if (!company.GstEnabled || company.Gst?.RegistrationType == GstRegistrationType.Composition)
            return NotApplicable(company, fyFrom, fyTo, registrationId);

        decimal outC = 0m, outS = 0m, outI = 0m;
        decimal rcmC = 0m, rcmS = 0m, rcmI = 0m, rcmCess = 0m;
        decimal taxableVal = 0m, exempt = 0m;
        decimal itcC = 0m, itcS = 0m, itcI = 0m, itcCess = 0m, reclaimed = 0m;
        decimal reclC = 0m, reclS = 0m, reclI = 0m, reclCess = 0m;
        decimal advValue = 0m, advC = 0m, advS = 0m, advI = 0m;
        decimal rcmSupply = 0m, rcmCredit = 0m, rcmDebit = 0m;
        var hsn = new Dictionary<string, HsnAcc>();

        // Σ-of-already-rounded-periods (fact 1): each month's (or quarter's) GSTR-3B / GSTR-1 is rounded once, then
        // added — so the annual figures CANNOT diverge from the monthly returns (the foot holds by construction).
        foreach (var (from, to) in PeriodWindows(company, fyFrom))
        {
            var b = Gstr3b.Build(company, from, to, registrationId);
            outC += b.OutwardCgst.Amount; outS += b.OutwardSgst.Amount; outI += b.OutwardIgst.Amount;
            rcmC += b.RcmOutwardCgst.Amount; rcmS += b.RcmOutwardSgst.Amount;
            rcmI += b.RcmOutwardIgst.Amount; rcmCess += b.RcmOutwardCess.Amount;
            taxableVal += b.TaxableOutwardValue.Amount; exempt += b.ExemptNilNonGstOutward.Amount;
            // Table 6 ITC availed = forward 4(A)(5) + ISD 4(A)(4) + RCM 4(A)(2)/4(A)(3), per head (cess
            // ring-fenced, ER-2).
            // 🔴 REVIEW FIX (wave 46, track gstscope). THE 4(A)(4) TERM WAS MISSING AND IT IS FILED MONEY.
            // The ISD-receipt slice added Itc4A4Isd* to the monthly 3B's Table 4(A) and Table 4(C) but not
            // here, so a credit availed in May's 3B vanished from the annual return — breaking this loop's own
            // stated invariant that "the annual figures CANNOT diverge from the monthly returns". It propagates:
            // Table8B is Table6ItcAvailed, Table8D is 8A − 8B, and NetItc (6 − 7) is GSTR-9C's Table 12E, whose
            // books counterpart 12A IS the Input-ledger debit the ISD receipt posts — so 9C reported an
            // unreconciled ITC difference of exactly the ISD credit on a book that reconciled perfectly.
            // GSTR-9 Table 6 carries row 6(G) "Input Tax credit received from ISD" for precisely this credit.
            itcC += b.ItcCgst.Amount + b.Itc4A4IsdCgst.Amount + b.RcmItcOtherCgst.Amount;
            itcS += b.ItcSgst.Amount + b.Itc4A4IsdSgst.Amount + b.RcmItcOtherSgst.Amount;
            itcI += b.ItcIgst.Amount + b.Itc4A4IsdIgst.Amount + b.RcmItcImportIgst.Amount + b.RcmItcOtherIgst.Amount;
            itcCess += b.Itc4A4IsdCess.Amount + b.RcmItcOtherCess.Amount;
            reclaimed += b.TotalItcReclaimed.Amount;
            reclC += b.ItcReclaimed4D1Cgst.Amount; reclS += b.ItcReclaimed4D1Sgst.Amount;
            reclI += b.ItcReclaimed4D1Igst.Amount; reclCess += b.ItcReclaimed4D1Cess.Amount;

            var g1 = Gstr1.Build(company, from, to, registrationId);

            // Table 4F (T2-211): the period's GSTR-1 11A less 11B, head by head, each already a filed figure.
            foreach (var a in g1.Table11A)
            {
                advValue += a.AdvanceReceived.Amount;
                advC += a.Cgst.Amount; advS += a.Sgst.Amount; advI += a.Igst.Amount;
            }
            foreach (var a in g1.Table11B)
            {
                advValue -= a.AdvanceAdjusted.Amount;
                advC -= a.Cgst.Amount; advS -= a.Sgst.Amount; advI -= a.Igst.Amount;
            }

            // Tables 5C / 5H / 5I (T2-211): the period's GSTR-1 Table 4B documents, the supplies apart from their notes.
            foreach (var d in Gstr1.Rcm4BOutwardDocuments(company, from, to, registrationId))
            {
                if (d.SignedValue < 0m) rcmCredit -= d.SignedValue;
                else if (d.BaseType == VoucherBaseType.DebitNote) rcmDebit += d.SignedValue;
                else rcmSupply += d.SignedValue;
            }

            foreach (var h in g1.HsnSummary)
            {
                if (!hsn.TryGetValue(h.HsnSac, out var acc))
                    hsn[h.HsnSac] = acc = new HsnAcc
                    {
                        HsnSac = h.HsnSac, Description = h.Description, Uqc = h.Uqc, BaseUqc = h.BaseCode,
                        DeclaredUnitId = h.DeclaredUnitId, BaseUnitId = h.BaseUnitId, MixedBases = h.MixedBases,
                    };

                // Table 17 sums the PERIOD rows, and a period row states its quantity in its OWN Uqc — which now
                // varies period to period (April billed in DOZ, May in NOS). Adding those as-is declared "7 DOZ"
                // = 84 Nos for a year in which 29 Nos moved: money right, quantity 2.9x overstated, on a MANDATORY
                // filed field. This is exactly the rule Gstr1 applies WITHIN a period — degrade to the base unit
                // whenever two rows are not commensurable — so the annual figure cannot contradict the monthlies
                // it is built from.
                //
                // Commensurability is decided on the rows' UNIT IDENTITY, never on the Uqc LABEL. "OTH" is the
                // department's CATCH-ALL for a unit absent from its master list, so an April row of Crates and a
                // May row of Pallets both carry "OTH": comparing labels finds them equal and files "8" for a year
                // in which 81 Nos moved. (The superseded comparison also treated null == null as agreement — two
                // unknown labels are not known to be the same unit.)
                //
                // As in Gstr1, this runs on the SEEDING iteration and therefore compares a row against ITSELF.
                // Load-bearing, not an oversight: AreCommensurable is deliberately NOT reflexive on a wholly
                // unknown pair, so a single period row carrying neither a DeclaredUnitId nor a Uqc flags itself and
                // degrades to the base declaration — where the degrade is the identity, so the figure is unmoved.
                if (!UqcResolver.AreCommensurable(acc.DeclaredUnitId, acc.Uqc, h.DeclaredUnitId, h.Uqc))
                    acc.MixedUnits = true;
                // Re-tested across periods AND carried forward; see Gstr1HsnRow.MixedBases.
                if (acc.BaseUnitId != h.BaseUnitId || h.MixedBases) acc.MixedBases = true;
                acc.BaseQuantity += h.BaseQuantity;
                acc.Quantity += h.Quantity;
                acc.Taxable += h.TaxableValue.Amount;
                acc.Cgst += h.Cgst.Amount; acc.Sgst += h.Sgst.Amount; acc.Igst += h.Igst.Amount;
                acc.Cess += h.Cess.Amount;
            }
        }

        var rev = ReadTable7(company, fyFrom, fyTo, registrationId);
        var (a8Gst, a8Cess) = ReadTable8A(company, fyFrom, fyTo);
        var (paidItc, paidCash) = ReadTable9(company, fyFrom, fyTo);

        var hsnRows = hsn.Values
            .OrderBy(h => h.HsnSac, StringComparer.Ordinal)
            .Select(h => new Gstr1HsnRow(h.HsnSac, h.Description,
                h.MixedUnits ? h.BaseUqc : h.Uqc,
                h.MixedUnits ? h.BaseQuantity : h.Quantity,
                new Money(h.Taxable), new Money(h.Cgst), new Money(h.Sgst), new Money(h.Igst), new Money(h.Cess),
                h.BaseQuantity, h.BaseUqc,
                h.MixedUnits ? h.BaseUnitId : h.DeclaredUnitId, h.BaseUnitId, h.MixedBases))
            .ToList();

        // Tables 4D / 4E / 5B / 6E (T2-212): computed only when the book can hold one, so every other book is untouched.
        decimal sezV = 0m, sezI = 0m, dexV = 0m, dexC = 0m, dexS = 0m, dexI = 0m, sezWop = 0m, impI = 0m;
        if (company.Ledgers.Any(l => l.PartyGst is { PartyType: not GstPartyType.NotApplicable })
            || company.Vouchers.Any(v => v.IsImportOfGoods))
        {
            foreach (var c in GstAnnualComputation.Contributions(company, fyFrom, fyTo, registrationId, GstAnnualSection.OutwardTaxable))
            {
                if (c.Category == GstAnnualCategory.SezWithPayment) { sezV += c.Figures.Taxable.Amount; sezI += c.Figures.Igst.Amount; }
                else if (c.Category == GstAnnualCategory.DeemedExport)
                {
                    dexV += c.Figures.Taxable.Amount; dexC += c.Figures.Cgst.Amount;
                    dexS += c.Figures.Sgst.Amount; dexI += c.Figures.Igst.Amount;
                }
            }
            foreach (var c in GstAnnualComputation.Contributions(company, fyFrom, fyTo, registrationId, GstAnnualSection.OutwardNotTaxable))
                if (c.Category == GstAnnualCategory.SezWithoutPayment) sezWop += c.Figures.Taxable.Amount;
            foreach (var c in GstAnnualComputation.Contributions(company, fyFrom, fyTo, registrationId, GstAnnualSection.ItcAvailed))
                if (c.Category == GstAnnualCategory.ImportOfGoods) impI += c.Figures.Igst.Amount;
        }

        return new Gstr9(fyFrom, fyTo, true, GstinOf(company, registrationId), company.Name)
        {
            Table4DSezValue = new Money(sezV), Table4DSezIgst = new Money(sezI),
            Table4EDeemedExportValue = new Money(dexV), Table4EDeemedExportCgst = new Money(dexC),
            Table4EDeemedExportSgst = new Money(dexS), Table4EDeemedExportIgst = new Money(dexI),
            Table5BSezValue = new Money(sezWop), Table6EImportOfGoodsIgst = new Money(impI),
            Table4Cgst = new Money(outC), Table4Sgst = new Money(outS), Table4Igst = new Money(outI), Table4Cess = Money.Zero,
            Table4RcmCgst = new Money(rcmC), Table4RcmSgst = new Money(rcmS),
            Table4RcmIgst = new Money(rcmI), Table4RcmCess = new Money(rcmCess),
            Table4TaxableValue = new Money(taxableVal),
            Table4FAdvanceValue = new Money(advValue),
            Table4FCgst = new Money(advC), Table4FSgst = new Money(advS), Table4FIgst = new Money(advI),
            Table5ExemptNilNonGst = new Money(exempt),
            Table5CRcmOutwardValue = new Money(rcmSupply),
            Table5HCreditNotes = new Money(rcmCredit), Table5IDebitNotes = new Money(rcmDebit),
            Table6Cgst = new Money(itcC), Table6Sgst = new Money(itcS), Table6Igst = new Money(itcI), Table6Cess = new Money(itcCess),
            Table6HReclaimed = new Money(reclaimed),
            Table6HCgst = new Money(reclC), Table6HSgst = new Money(reclS),
            Table6HIgst = new Money(reclI), Table6HCess = new Money(reclCess),
            Table7Rule37 = new Money(rev.Rule37), Table7Rule39 = new Money(rev.Rule39), Table7Rule42 = new Money(rev.Rule42), Table7Rule43 = new Money(rev.Rule43),
            Table7Section17_5 = new Money(rev.Section17_5), Table7Other = new Money(rev.Other), Table7Cess = new Money(rev.Cess),
            Table7Cgst = new Money(rev.Cgst), Table7Sgst = new Money(rev.Sgst), Table7Igst = new Money(rev.Igst),
            Table8A = new Money(a8Gst), Table8ACess = new Money(a8Cess),
            Table9PaidThroughItc = new Money(paidItc), Table9PaidInCash = new Money(paidCash),
            Table17Hsn = hsnRows,
            Table18InwardHsn = Gstr1.InwardHsnSummary(company, fyFrom, fyTo, registrationId),
        };
    }

    private static Gstr9 NotApplicable(Company company, DateOnly fyFrom, DateOnly fyTo, Guid? registrationId) =>
        new(fyFrom, fyTo, false, GstinOf(company, registrationId), company.Name);

    /// <summary>
    /// 🔴 <b>The GSTIN this return is FILED UNDER — the registration it was built for, not the company's
    /// primary.</b> Both constructors above used <c>company.Gst?.Gstin</c>, so every FIGURE was scoped by
    /// <c>registrationId</c> and the identity above them was the head office's: a branch's annual return
    /// carried the wrong taxpayer's GSTIN. CGST §25(4) makes each registration a distinct person and §44 puts
    /// the annual-return obligation on "every registered person", so the figures and the GSTIN have to name the
    /// same one.
    /// <para>Resolved through <see cref="GstConfig.FindRegistration"/>, which already normalises <c>null</c> and
    /// <see cref="GstRegistration.PrimaryId"/> to the primary — so a single-registration book resolves to the
    /// primary, whose <c>Gstin</c> IS <c>company.Gst.Gstin</c>, and is byte-identical (ER-13). Falls back to the
    /// company GSTIN when the id names no registration this company holds, which is the previous behaviour and
    /// the only answer available.</para>
    /// </summary>
    internal static string? GstinOf(Company company, Guid? registrationId) =>
        company.Gst?.FindRegistration(registrationId)?.Gstin ?? company.Gst?.Gstin;

    /// <summary>The FY's period sub-windows — 12 calendar months (or 4 quarters for a QRMP <c>Quarterly</c> filer) — over
    /// which GSTR-3B / GSTR-1 are built and their already-rounded figures summed (fact 1). The windows tile the FY exactly.</summary>
    private static IReadOnlyList<(DateOnly From, DateOnly To)> PeriodWindows(Company company, DateOnly fyFrom)
    {
        var quarterly = company.Gst?.Periodicity == GstReturnPeriodicity.Quarterly;
        var count = quarterly ? 4 : 12;
        var step = quarterly ? 3 : 1;
        var windows = new List<(DateOnly, DateOnly)>(count);
        for (var i = 0; i < count; i++)
            windows.Add((fyFrom.AddMonths(step * i), fyFrom.AddMonths(step * (i + 1)).AddDays(-1)));
        return windows;
    }

    /// <summary>Table 7 — Σ the posted ITC-reversal lines over the FY, sub-bucketed by rule via the
    /// <see cref="GstAdjustmentKind"/> tag (7A Rule 37/37A, 7C Rule 42, 7D Rule 43, 7E §17(5), 7H ineligible/§34 CN),
    /// GST heads with cess ring-fenced (ER-2). A reclaim (4(D)(1)) and a set-off / cash-payment (Table 6.1) are NOT
    /// Table-7 reversals ⇒ excluded — so the sub-buckets sum to Σ the year's <see cref="Gstr3b.TotalItcReversed"/>.
    ///
    /// <para>🔴 <b>T2-123 SWEEP FIND — SCOPED TO <paramref name="registrationId"/>, AND BEFORE THIS IT WAS THE ONE
    /// UNSCOPED LEG OF ITS OWN <see cref="Build"/>.</b> Exactly the shape of <c>T1-64</c>/<c>T1-72</c>
    /// (<c>Gstr3b.ReadReversals</c>) and <c>T2-119</c> (ii) (<c>Gstr1.BuildTable9B</c>): <c>Build</c> receives a
    /// <c>registrationId</c> and hands it to the <c>Gstr3b</c> and <c>Gstr1</c> legs, while this sweep walked
    /// <c>company.Vouchers</c> directly and folded EVERY registration's ITC reversals into whichever registration's
    /// annual return was being built.
    ///
    /// <para><b>It is live, not latent, and the reach is named rather than assumed:</b>
    /// <c>GstOfflineReturnsViewModel.ProjectGstr9</c> calls <c>Build(company, from, to, ScopedRegistrationId)</c>
    /// from a screen that HAS a registration picker, and puts "<i>Table 7 ITC reversed</i>" on it. So on a
    /// multi-registration book a branch's Rule 37/42/43/§17(5) reversal was reported in the head office's Table 7.
    /// Worse, it made the ARTEFACT DISAGREE WITH ITSELF: this method's own summary promises the sub-buckets "sum to
    /// Σ the year's <c>Gstr3b.TotalItcReversed</c>", and <c>Build</c> computes those monthly 3B legs SCOPED — so
    /// Table 7 could not foot to the Table 4(B) figures sitting beside it in the same return.</para>
    ///
    /// <para>⚠️ <b>WHAT THIS DOES NOT CLOSE, SAID HERE RATHER THAN LEFT TO BE DISCOVERED.</b> Tables 8A, 9 and the
    /// Electronic Ledgers remain company-wide: <c>Gstr2bSnapshot</c> carries neither a registration nor a voucher to
    /// resolve one from, so scoping it is a SCHEMA change (v66, whose ownership is an open user decision), and
    /// <c>GstChallan</c>/<c>GstSetoffLine</c> are the cash / credit POOLS that census 6.23 records as deliberately
    /// company-wide — scoping their movement without scoping the closing balance would be internally inconsistent.
    /// Those are not touched here.</para></para>
    /// </summary>
    /// <param name="registrationId">The registration the annual return is being filed for (census 6.23). <c>null</c>
    /// ⇒ a single-registration company, where <c>RegistrationOf</c> normalises every voucher to
    /// <c>GstRegistration.PrimaryId</c> and the filter is a no-op — every pre-v61 book is byte-identical (ER-13).</param>
    private static (decimal Rule37, decimal Rule39, decimal Rule42, decimal Rule43, decimal Section17_5, decimal Other,
        decimal Cess, decimal Cgst, decimal Sgst, decimal Igst) ReadTable7(
        Company company, DateOnly from, DateOnly to, Guid? registrationId)
    {
        // Normalised exactly as GstReportSupport.PostedDirectionalVouchers does it.
        var scope = registrationId is { } req ? (Guid?)(req == Guid.Empty ? GstRegistration.PrimaryId : req) : null;

        decimal r37 = 0m, r39 = 0m, r42 = 0m, r43 = 0m, s175 = 0m, other = 0m, cess = 0m;
        decimal cgst = 0m, sgst = 0m, igst = 0m;
        foreach (var v in company.Vouchers)
        {
            if (v.Date < from) continue;
            // 🔴 T2-123: the reversal belongs to the registration whose voucher posted it.
            if (scope is { } s && GstReportSupport.RegistrationOf(v) != s) continue;
            var type = company.FindVoucherType(v.TypeId);
            if (type is null || !LedgerBalances.CountsAsOf(v, to, type.BaseType)) continue;
            foreach (var line in v.Lines)
            {
                if (line.Gst is not { Adjustment: { } adj } g) continue;
                var amt = line.Amount.Amount;
                if (g.TaxHead == GstTaxHead.Cess)
                {
                    if (IsTable7Reversal(adj)) cess += amt; // ring-fenced (ER-2)
                    continue;
                }
                if (IsTable7Reversal(adj))
                {
                    if (g.TaxHead == GstTaxHead.Central) cgst += amt;
                    else if (g.TaxHead == GstTaxHead.State) sgst += amt;
                    else igst += amt;
                }
                switch (adj)
                {
                    case GstAdjustmentKind.ReversalRule37 or GstAdjustmentKind.ReversalRule37A: r37 += amt; break;
                    case GstAdjustmentKind.ReversalRule39: r39 += amt; break;   // wave 19 pd, T2-212 (4): Table 7B
                    case GstAdjustmentKind.ReversalRule42: r42 += amt; break;
                    case GstAdjustmentKind.ReversalRule43: r43 += amt; break;
                    case GstAdjustmentKind.ReversalSection17_5: s175 += amt; break;
                    case GstAdjustmentKind.ReversalIneligible or GstAdjustmentKind.ReversalCreditNote: other += amt; break;
                    // Reclaim (4(D)(1)) / SetOff / CashPayment (Table 6.1) are not Table-7 reversals.
                }
            }
        }
        return (r37, r39, r42, r43, s175, other, cess, cgst, sgst, igst);
    }

    private static bool IsTable7Reversal(GstAdjustmentKind adj) => adj is
        GstAdjustmentKind.ReversalRule37 or GstAdjustmentKind.ReversalRule37A or GstAdjustmentKind.ReversalRule39
        or GstAdjustmentKind.ReversalRule42
        or GstAdjustmentKind.ReversalRule43 or GstAdjustmentKind.ReversalSection17_5
        or GstAdjustmentKind.ReversalIneligible or GstAdjustmentKind.ReversalCreditNote;

    /// <summary>Table 8A — Σ the ITC-available lines of the year's imported GSTR-2B snapshots (GST heads; cess ring-fenced,
    /// ER-2), taking the LATEST snapshot per return period (a re-import supersedes, never double-counts; ER-6). A 2A
    /// snapshot and a not-available line are excluded (the §16(2)(aa) gate lives in the portal 2B).</summary>
    private static (decimal Gst, decimal Cess) ReadTable8A(Company company, DateOnly from, DateOnly to)
    {
        // A re-import for the same return period creates a FRESH 2B snapshot (the old one untouched, ER-6) — so Table 8A
        // must take the LATEST snapshot per period (by ImportedAt), never SUM both, else a routine revision double-counts
        // the year's ITC. Dedup the FY-window 2B snapshots to one-per-period (latest ImportedAt wins; SourceFileHash
        // breaks an ImportedAt tie deterministically).
        var latestPerPeriod = company.Gstr2bSnapshots
            .Where(s => s.StatementType == GstStatementType.Gstr2b && PeriodInWindow(s.ReturnPeriod, from, to))
            .GroupBy(s => s.ReturnPeriod, StringComparer.Ordinal)
            .Select(g => g
                .OrderByDescending(s => s.ImportedAt)
                .ThenByDescending(s => s.SourceFileHash, StringComparer.Ordinal)
                .First());

        decimal gst = 0m, cess = 0m;
        foreach (var snap in latestPerPeriod)
            foreach (var line in snap.Lines)
            {
                if (!line.ItcAvailable) continue;
                gst += (line.IgstPaisa + line.CgstPaisa + line.SgstPaisa) / 100m;
                cess += line.CessPaisa / 100m;
            }
        return (gst, cess);
    }

    /// <summary>Table 9 — tax paid through ITC (Σ the non-cash Rule-88A set-off Table 6.1 lines whose period falls in the
    /// FY) vs in cash (Σ the PMT-06 challan deposits made in the FY). Reads the S7 audit rows; recomputes nothing.</summary>
    private static (decimal PaidItc, decimal PaidCash) ReadTable9(Company company, DateOnly from, DateOnly to)
    {
        decimal paidItc = 0m;
        foreach (var l in company.GstSetoffLines)
            if (!l.IsCash && PeriodInWindow(l.Period, from, to))
                paidItc += l.AmountPaisa / 100m;

        // Tax-paid-IN-CASH counts ONLY the Tax minor-head PMT-06 challans — an interest / late-fee / penalty deposit is
        // NOT tax paid (DP-34: those belong in their own Table-9 rows / are flag-only), so summing every minor head would
        // overstate the year's tax-in-cash. Cess stays ring-fenced by the same (Tax) filter (ER-2).
        decimal paidCash = 0m;
        foreach (var ch in company.GstChallans)
            if (ch.MinorHead == GstMinorHead.Tax && ch.DepositDate >= from && ch.DepositDate <= to
                && GstDepositService.ChallanCountsAsDeposited(company, ch))   // IV-398: Optional / Cancelled deposit paid nothing
                paidCash += ch.Amount.Amount;

        return (paidItc, paidCash);
    }

    /// <summary>True iff a "yyyy-MM" return period falls within the FY window <c>[from, to]</c> (invariant-culture parse).</summary>
    private static bool PeriodInWindow(string period, DateOnly from, DateOnly to)
    {
        if (period.Length < 7
            || !int.TryParse(period.AsSpan(0, 4), NumberStyles.None, CultureInfo.InvariantCulture, out var year)
            || !int.TryParse(period.AsSpan(5, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var month)
            || month is < 1 or > 12)
            return false;
        var first = new DateOnly(year, month, 1);
        return first >= new DateOnly(from.Year, from.Month, 1) && first <= to;
    }

    private sealed class HsnAcc
    {
        public string HsnSac = "";
        public string Description = "";
        public string? Uqc;
        /// <summary>The item's base-unit UQC — the label <see cref="BaseQuantity"/> carries.</summary>
        public string? BaseUqc;
        /// <summary>Σ of every period row's base-unit quantity; the commensurable fallback when
        /// <see cref="MixedUnits"/> makes <see cref="Quantity"/> unsummable. Accumulated unconditionally.</summary>
        public decimal BaseQuantity;
        /// <summary>The identity of the unit <see cref="Quantity"/> counts — what commensurability is decided on.</summary>
        public Guid? DeclaredUnitId;
        /// <summary>The identity of the unit <see cref="BaseQuantity"/> counts.</summary>
        public Guid? BaseUnitId;
        /// <summary>Set when two period rows of this HSN were not commensurable.</summary>
        public bool MixedUnits;
        /// <summary>Set when the folded period rows span unrelated BASE units; see <see cref="Gstr1HsnRow.MixedBases"/>.</summary>
        public bool MixedBases;
        public decimal Quantity;
        public decimal Taxable;
        public decimal Cgst;
        public decimal Sgst;
        public decimal Igst;
        /// <summary>Σ Compensation-Cess of the folded period rows — carried through so Table 17 states the same
        /// cess the twelve Table-12 filings did.</summary>
        public decimal Cess;
    }
}
