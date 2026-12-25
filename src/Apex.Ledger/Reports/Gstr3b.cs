using Apex.Ledger.Domain;
using Apex.Ledger.Services;

namespace Apex.Ledger.Reports;

/// <summary>
/// <b>GSTR-3B</b> (summary return) — a pure, read-only projection over the posted GST vouchers in
/// <c>[from, to]</c> (phase4-gst-requirements RQ-22; catalog §12; DP-9; ER-7). Every figure is read off the
/// posted tax <see cref="EntryLine"/>s' <see cref="GstLineTax"/> — never recomputed — so:
/// <list type="bullet">
///   <item><b>§3.1 outward</b> tax by head (<see cref="OutwardCgst"/>/<see cref="OutwardSgst"/>/
///     <see cref="OutwardIgst"/>) reconciles to the Output tax-ledger postings for the period;</item>
///   <item><b>§4 eligible ITC</b> by head (<see cref="ItcCgst"/>/<see cref="ItcSgst"/>/<see cref="ItcIgst"/>)
///     reconciles to the Input tax-ledger postings;</item>
///   <item><b>net tax payable</b> by head (<see cref="NetCgst"/>/<see cref="NetSgst"/>/<see cref="NetIgst"/>)
///     = outward − ITC. This is a <b>display-only computation</b> (DP-9): a negative head is a carried-forward
///     credit, not a payable. The <b>posting</b> of the Rule-88A set-off / cash-ledger payment is Phase 9 —
///     GSTR-3B here only shows the indicative arithmetic a core-GST user needs to read a 3B.</item>
/// </list>
/// Cancelled and post-dated-after-<c>to</c> vouchers are excluded; exempt/nil/non-GST outward value is shown
/// separately. A non-GST company yields an all-zero return. No UI, no DB.
/// </summary>
public sealed record Gstr3b(
    DateOnly From,
    DateOnly To,
    Money TaxableOutwardValue,
    Money ExemptNilNonGstOutward,
    Money OutwardCgst,
    Money OutwardSgst,
    Money OutwardIgst,
    Money ItcCgst,
    Money ItcSgst,
    Money ItcIgst)
{
    // ---- Phase 9 slice 2: reverse-charge (RCM) buckets (RQ-7). Default Money.Zero so a company with no RCM line is
    // byte-identical to a pre-S2 3B (ER-13). Set by Build; positional constructions (tests) keep them zero. ----

    /// <summary>Table 3.1(d) — inward supplies liable to reverse charge, CGST (the RCM output liability).</summary>
    public Money RcmOutwardCgst { get; init; }
    /// <summary>Table 3.1(d) — inward supplies liable to reverse charge, SGST/UTGST.</summary>
    public Money RcmOutwardSgst { get; init; }
    /// <summary>Table 3.1(d) — inward supplies liable to reverse charge, IGST.</summary>
    public Money RcmOutwardIgst { get; init; }
    /// <summary>Table 3.1(d) — inward supplies liable to reverse charge, Compensation Cess (ring-fenced, ER-2).</summary>
    public Money RcmOutwardCess { get; init; }

    /// <summary>Table 4(A)(2) — ITC on import of services (IGST only).</summary>
    public Money RcmItcImportIgst { get; init; }

    /// <summary>Table 4(A)(3) — ITC on other inward supplies liable to reverse charge, CGST.</summary>
    public Money RcmItcOtherCgst { get; init; }
    /// <summary>Table 4(A)(3) — ITC on other reverse-charge inward supplies, SGST/UTGST.</summary>
    public Money RcmItcOtherSgst { get; init; }
    /// <summary>Table 4(A)(3) — ITC on other reverse-charge inward supplies, IGST.</summary>
    public Money RcmItcOtherIgst { get; init; }
    /// <summary>Table 4(A)(3) — ITC on other reverse-charge inward supplies, Compensation Cess (ring-fenced, ER-2).</summary>
    public Money RcmItcOtherCess { get; init; }

    // ---- Phase 9 slice 7b: ITC-reversal projection (RQ-27; A14-CONFIRMED §11.5). Additive init-only fields defaulting
    // to Money.Zero so a company that never reverses is byte-identical to a pre-S7b 3B (ER-13). Computed by Build ONLY
    // from the posted stat-adjustment vouchers' reversal/reclaim-tagged lines (by GstAdjustmentKind) — the set-off /
    // reversal vouchers are Journal base ⇒ excluded from PostedGstVouchers, so these additions cannot move the 3.1
    // outward or 4(A) ITC sums above (§0 fact 2). Table 4(B)(1) = non-reclaimable (Rules 38/42/43 + §17(5) + credit
    // notes); 4(B)(2) = reclaimable (Rule 37/37A); 4(D)(1) = a reclaim of an earlier reversal. ----

    /// <summary>Table 4(B)(1) — non-reclaimable ITC reversal (Rules 38/42/43, §17(5), credit notes), CGST.</summary>
    public Money ItcReversed4B1Cgst { get; init; }
    /// <summary>Table 4(B)(1) — non-reclaimable ITC reversal, SGST/UTGST.</summary>
    public Money ItcReversed4B1Sgst { get; init; }
    /// <summary>Table 4(B)(1) — non-reclaimable ITC reversal, IGST.</summary>
    public Money ItcReversed4B1Igst { get; init; }
    /// <summary>Table 4(B)(1) — non-reclaimable ITC reversal, Compensation Cess (ring-fenced, ER-2).</summary>
    public Money ItcReversed4B1Cess { get; init; }

    /// <summary>Table 4(B)(2) — reclaimable ITC reversal (Rule 37 / 37A), CGST.</summary>
    public Money ItcReversed4B2Cgst { get; init; }
    /// <summary>Table 4(B)(2) — reclaimable ITC reversal (Rule 37 / 37A), SGST/UTGST.</summary>
    public Money ItcReversed4B2Sgst { get; init; }
    /// <summary>Table 4(B)(2) — reclaimable ITC reversal (Rule 37 / 37A), IGST.</summary>
    public Money ItcReversed4B2Igst { get; init; }
    /// <summary>Table 4(B)(2) — reclaimable ITC reversal (Rule 37 / 37A), Compensation Cess (ring-fenced, ER-2).</summary>
    public Money ItcReversed4B2Cess { get; init; }

    /// <summary>Table 4(D)(1) — reclaim of an earlier reversal (pulled back into net ITC via 4(A)(5)), CGST.</summary>
    public Money ItcReclaimed4D1Cgst { get; init; }
    /// <summary>Table 4(D)(1) — reclaim of an earlier reversal, SGST/UTGST.</summary>
    public Money ItcReclaimed4D1Sgst { get; init; }
    /// <summary>Table 4(D)(1) — reclaim of an earlier reversal, IGST.</summary>
    public Money ItcReclaimed4D1Igst { get; init; }
    /// <summary>Table 4(D)(1) — reclaim of an earlier reversal, Compensation Cess (ring-fenced, ER-2).</summary>
    public Money ItcReclaimed4D1Cess { get; init; }

    // ---- Table 4(A)(4) "Inward supplies from ISD" (census 6.24). Additive init-only fields defaulting to
    // Money.Zero, computed by Build ONLY from posted stat-adjustment lines tagged
    // GstAdjustmentKind.IsdCreditReceived. An ISD receipt is a Journal-base stat adjustment ⇒ excluded from
    // PostedGstVouchers, so it cannot also land in 4(A)(5) via ReadSide — the same no-double-count property the
    // reversal block above relies on. A book that never receives ISD credit is byte-identical (ER-13). ----

    /// <summary>Table 4(A)(4) — inward supplies from an Input Service Distributor, CGST.</summary>
    public Money Itc4A4IsdCgst { get; init; }
    /// <summary>Table 4(A)(4) — inward supplies from an ISD, SGST/UTGST.</summary>
    public Money Itc4A4IsdSgst { get; init; }
    /// <summary>Table 4(A)(4) — inward supplies from an ISD, IGST.</summary>
    public Money Itc4A4IsdIgst { get; init; }
    /// <summary>Table 4(A)(4) — inward supplies from an ISD, Compensation Cess (ring-fenced, ER-2).</summary>
    public Money Itc4A4IsdCess { get; init; }

    /// <summary>Σ Table 4(A)(4) across the three GST heads (excludes cess, ER-2 — matching
    /// <see cref="TotalItc"/> and <see cref="TotalItcReversed"/>).</summary>
    public Money TotalItc4A4Isd => new(Itc4A4IsdCgst.Amount + Itc4A4IsdSgst.Amount + Itc4A4IsdIgst.Amount);

    /// <summary>Σ Table 4(B) ITC reversed across the GST heads (4(B)(1) + 4(B)(2); excludes cess, ER-2).</summary>
    public Money TotalItcReversed => new(
        ItcReversed4B1Cgst.Amount + ItcReversed4B1Sgst.Amount + ItcReversed4B1Igst.Amount +
        ItcReversed4B2Cgst.Amount + ItcReversed4B2Sgst.Amount + ItcReversed4B2Igst.Amount);

    /// <summary>Σ Table 4(B)(1) alone — the PERMANENT reversals (rules 38, 42, 43 and section 17(5)) — across the
    /// GST heads (excludes cess, ER-2). Split out from <see cref="TotalItcReversed"/> because the form files the
    /// two 4(B) rows separately and only 4(B)(2) is reclaimable: CBIC Circular No. 170/02/2022-GST, para 4.3(B)/(C).
    /// </summary>
    public Money TotalItcReversed4B1 =>
        new(ItcReversed4B1Cgst.Amount + ItcReversed4B1Sgst.Amount + ItcReversed4B1Igst.Amount);

    /// <summary>Σ Table 4(B)(2) alone — the reversals that "can be reclaimed in future" (rule 37 / 37A) — across the
    /// GST heads (excludes cess, ER-2). See <see cref="TotalItcReversed4B1"/>.</summary>
    public Money TotalItcReversed4B2 =>
        new(ItcReversed4B2Cgst.Amount + ItcReversed4B2Sgst.Amount + ItcReversed4B2Igst.Amount);

    /// <summary>Σ Table 4(D)(1) ITC reclaimed across the GST heads (excludes cess, ER-2).</summary>
    public Money TotalItcReclaimed =>
        new(ItcReclaimed4D1Cgst.Amount + ItcReclaimed4D1Sgst.Amount + ItcReclaimed4D1Igst.Amount);

    /// <summary>Net CGST payable = outward − ITC (display-only, DP-9; negative ⇒ carried-forward credit).</summary>
    public Money NetCgst => new(OutwardCgst.Amount - ItcCgst.Amount);

    /// <summary>Net SGST/UTGST payable = outward − ITC (display-only, DP-9).</summary>
    public Money NetSgst => new(OutwardSgst.Amount - ItcSgst.Amount);

    /// <summary>Net IGST payable = outward − ITC (display-only, DP-9).</summary>
    public Money NetIgst => new(OutwardIgst.Amount - ItcIgst.Amount);

    /// <summary>Σ outward tax across heads.</summary>
    public Money TotalOutwardTax => new(OutwardCgst.Amount + OutwardSgst.Amount + OutwardIgst.Amount);

    /// <summary>Σ eligible ITC across heads.</summary>
    public Money TotalItc => new(ItcCgst.Amount + ItcSgst.Amount + ItcIgst.Amount);

    /// <summary>Σ Table 3.1(d) reverse-charge outward liability across the GST heads (excludes cess, ER-2).</summary>
    public Money TotalRcmOutward => new(RcmOutwardCgst.Amount + RcmOutwardSgst.Amount + RcmOutwardIgst.Amount);

    /// <summary>
    /// Σ Table 4(A)(2)+4(A)(3) reverse-charge ITC across the GST heads (excludes cess, ER-2).
    /// <para>🔴 This spans <b>two</b> form rows. Anything that displays or exports a figure captioned <b>4(A)(3)</b>
    /// must use <see cref="TotalRcmItcOther"/> instead — 4(A)(3) is expressly "other than 1 &amp; 2 above", so
    /// including <see cref="RcmItcImportIgst"/> in it double-counts the import-of-services credit.</para>
    /// </summary>
    public Money TotalRcmItc => new(
        RcmItcImportIgst.Amount + RcmItcOtherCgst.Amount + RcmItcOtherSgst.Amount + RcmItcOtherIgst.Amount);

    /// <summary>
    /// Σ <b>Table 4(A)(3) alone</b> across the GST heads (excludes cess, ER-2) — the credit on inward supplies liable
    /// to reverse charge <i>other than</i> import of goods (4(A)(1)) and import of services (4(A)(2)).
    /// <para>Authority: CBIC Circular No. 170/02/2022-GST, Table 2, "4. Eligible ITC → (A) ITC Available (whether in
    /// full or part)", row <i>"3. Inward Supplies liable to Reverse Charge (other than 1 &amp; 2 above)"</i>; that
    /// circular's worked example books the import-of-services IGST to 4(A)(2) and only the domestic RCM CGST/SGST to
    /// 4(A)(3).</para>
    /// </summary>
    public Money TotalRcmItcOther =>
        new(RcmItcOtherCgst.Amount + RcmItcOtherSgst.Amount + RcmItcOtherIgst.Amount);

    /// <summary>
    /// Σ net tax payable across heads (display-only). Negative-head credits are netted in, mirroring the
    /// indicative arithmetic; this is NOT a Rule-88A set-off (Phase 9).
    /// </summary>
    public Money TotalNetPayable => new(NetCgst.Amount + NetSgst.Amount + NetIgst.Amount);

    // ================================================================= census 6.9 — the AS-REPORTED Table-4 figures
    //
    // 🔴 WHY THESE EXIST ALONGSIDE Itc* AND Net*, RATHER THAN REPLACING THEM. The positional Itc* members are the
    // ENGINE's reading of the Input tax-ledger postings, and Net* is the outward−ITC arithmetic; both are consumed
    // by the offline-JSON writer (GstReturnJson) and by GstQrmp, so their meaning is load-bearing and is NOT
    // changed here. What the FORM asks for in Table 4 is a different arithmetic, and the screen was rendering the
    // engine's reading under the form's caption. These additive derived members give the screen the form's figures
    // without moving a single existing one. No new state, no schema.
    //
    // SOURCE, retrieved by content and quoted: CBIC Circular No. 170/02/2022-GST (cbic-gst.gov.in), para 4.3(C)
    // and para 4.3(D), with the worked Annexure.

    /// <summary>
    /// <b>Table 4(A)(5) "All other ITC" AS REPORTED</b> — the ordinary input credit PLUS any reclaim of an earlier
    /// Rule-37/37A reversal, CGST.
    /// <para><b>Why the reclaim is added.</b> CBIC Circular No. 170/02/2022-GST, para 4.3(C), on ITC reversed into
    /// Table 4(B)(2): <i>"Such ITC may be reclaimed in Table 4(A)(5) on fulfilment of necessary conditions. Further,
    /// all such reclaimed ITC shall also be shown in Table 4(D)(1)."</i> The reclaim is therefore reported TWICE —
    /// once inside 4(A)(5) and once, for information, in 4(D)(1). This engine posts a reclaim as a Journal-base
    /// stat-adjustment voucher, which <c>ReadSide</c> excludes, so <see cref="ItcCgst"/> alone omits it and would
    /// under-state 4(A)(5) by exactly the reclaimed amount.</para>
    /// </summary>
    public Money ItcReportedAllOtherCgst => new(ItcCgst.Amount + ItcReclaimed4D1Cgst.Amount);

    /// <summary>Table 4(A)(5) "All other ITC" as reported, SGST/UTGST — see <see cref="ItcReportedAllOtherCgst"/>.</summary>
    public Money ItcReportedAllOtherSgst => new(ItcSgst.Amount + ItcReclaimed4D1Sgst.Amount);

    /// <summary>Table 4(A)(5) "All other ITC" as reported, IGST — see <see cref="ItcReportedAllOtherCgst"/>.
    /// <para>Wave 19 pa (T2-230 (1)): LESS the import-of-goods IGST, which the form files in its own row 4(A)(1).</para></summary>
    public Money ItcReportedAllOtherIgst => new(ItcIgst.Amount + ItcReclaimed4D1Igst.Amount - Itc4A1ImportOfGoodsIgst.Amount);

    /// <summary>
    /// <b>Table 4(A)(1) "Import of goods"</b>, IGST (wave 19 pa, T2-230 (1)): the IGST posted on a purchase flagged
    /// <see cref="Voucher.IsImportOfGoods"/> (v75), signed as the ITC sweep signs it. It is a PART of <see cref="ItcIgst"/>
    /// (GSTR-9 Table 6 and 6E read the whole), moved out of 4(A)(5) on the filed return. FORM GSTR-3B (cbic-gst.gov.in
    /// Part B forms p.146) row "(1) Import of goods"; vendor (help.tallysolutions.com/tally-prime/india-gst/gstr-3b-report-tally/,
    /// read by content 2026-12-22): 4(A)(1) takes "Imports Taxable with Type of Supply as Goods". Zero on a book with no
    /// flagged purchase.
    /// </summary>
    public Money Itc4A1ImportOfGoodsIgst { get; init; }

    /// <summary>
    /// <b>Table 4(C) "Net ITC Available (A) − (B)"</b>, CGST — the figure actually credited to the Electronic
    /// Credit Ledger.
    /// <para><b>Formula, verbatim from the source.</b> CBIC Circular No. 170/02/2022-GST, Annexure, row
    /// <i>"(C) Net ITC Available (A)-(B)"</i>, carries the formula <c>C=A1+A2+A3+A4+A5-B1-B2</c>; para 4.3(D)
    /// states it as <i>"(4A - [4B (1) + 4B (2)])"</i>. <b>Table 4(D) does not enter it</b> — para 4.3(E)/(F) make
    /// 4(D) an information row, which is why the reclaim is added through 4(A)(5) above and NOT a second time here.</para>
    /// <para>~~<b>A1 (import of goods) and A4 (inward supplies from ISD) are structurally zero in this book:</b>
    /// there is no import-of-goods bill-of-entry capture and no ISD (census 6.24 is ABSENT).~~ 🔴 <b>THE A4 HALF
    /// IS NOW FALSE AND IS STRUCK RATHER THAN DELETED.</b> <b>A4 is real</b>: an ISD receipt posted through
    /// <c>GstIsdCreditService</c> carries <see cref="GstAdjustmentKind.IsdCreditReceived"/> and is summed into
    /// <see cref="Itc4A4IsdCgst"/> and its siblings, which now enter this formula as the Annexure's
    /// <c>A4</c> term. <b>A1 (import of goods) remains structurally zero</b> — there is still no bill-of-entry
    /// capture — and is still omitted rather than rendered as a fabricated zero.</para>
    /// <para>🔴 <b>Wave 19 pa (T2-230 (1)): A1 IS NO LONGER ZERO.</b> The v75 flag on a purchase (<see cref="Voucher.IsImportOfGoods"/>)
    /// now puts that purchase's IGST in <see cref="Itc4A1ImportOfGoodsIgst"/>, which enters the IGST formula as <c>A1</c>; it
    /// carries no CGST / SGST, so this CGST figure is unchanged.</para>
    /// </summary>
    public Money NetItcAvailableCgst => new(
        RcmItcOtherCgst.Amount + Itc4A4IsdCgst.Amount + ItcReportedAllOtherCgst.Amount
        - ItcReversed4B1Cgst.Amount - ItcReversed4B2Cgst.Amount);

    /// <summary>Table 4(C) Net ITC Available, SGST/UTGST — see <see cref="NetItcAvailableCgst"/>.</summary>
    public Money NetItcAvailableSgst => new(
        RcmItcOtherSgst.Amount + Itc4A4IsdSgst.Amount + ItcReportedAllOtherSgst.Amount
        - ItcReversed4B1Sgst.Amount - ItcReversed4B2Sgst.Amount);

    /// <summary>
    /// Table 4(C) Net ITC Available, IGST — see <see cref="NetItcAvailableCgst"/>. This is the only head that
    /// carries <b>A2</b> (<see cref="RcmItcImportIgst"/>): import of services is always IGST.
    /// </summary>
    public Money NetItcAvailableIgst => new(
        Itc4A1ImportOfGoodsIgst.Amount
        + RcmItcImportIgst.Amount + RcmItcOtherIgst.Amount + Itc4A4IsdIgst.Amount + ItcReportedAllOtherIgst.Amount
        - ItcReversed4B1Igst.Amount - ItcReversed4B2Igst.Amount);

    /// <summary>
    /// <b>Tax on outward supplies AND on inward supplies liable to reverse charge</b>, CGST — Table 3.1(a) plus
    /// Table 3.1(d).
    /// <para>🔴 <b>This is what the caption "Total output tax" has to mean.</b> <see cref="OutwardCgst"/> alone is
    /// 3.1(a) only: <c>ReadRcm</c>'s lines are deliberately excluded from <c>ReadSide</c> (no double count), so a
    /// total built from <see cref="OutwardCgst"/> silently omits the entire reverse-charge liability.</para>
    /// <para><b>And that liability is cash-only, which is why omitting it is a money error rather than a
    /// presentation one.</b> CGST Act 2017 <b>§2(82)</b>: <i>"output tax in relation to a taxable person, means the
    /// tax chargeable under this Act on taxable supply of goods or services or both made by him or by his agent but
    /// excludes tax payable by him on reverse charge basis"</i>; <b>§49(4)</b>: <i>"The amount available in the
    /// electronic credit ledger may be used for making any payment towards output tax …"</i>. Reverse-charge tax is
    /// therefore not "output tax", so the credit ledger cannot discharge it. Both quoted from the CGST Act as
    /// published on <c>cbic-gst.gov.in</c> (CGST-Act-Updated-30092020.pdf), read by content.</para>
    /// </summary>
    public Money OutwardAndRcmTaxCgst => new(OutwardCgst.Amount + RcmOutwardCgst.Amount);

    /// <summary>Table 3.1(a) + 3.1(d) tax, SGST/UTGST — see <see cref="OutwardAndRcmTaxCgst"/>.</summary>
    public Money OutwardAndRcmTaxSgst => new(OutwardSgst.Amount + RcmOutwardSgst.Amount);

    /// <summary>Table 3.1(a) + 3.1(d) tax, IGST — see <see cref="OutwardAndRcmTaxCgst"/>.</summary>
    public Money OutwardAndRcmTaxIgst => new(OutwardIgst.Amount + RcmOutwardIgst.Amount);

    // ================================================================= wave 19 pa — the FORM's 3.1(a) / 3.1(b) / 3.1(c)
    //
    // 🔴 WHY THESE ARE ADDITIVE AND THE POSITIONAL MEMBERS KEEP THEIR MEANING. TaxableOutwardValue / Outward* are
    // "every forward outward supply that posted tax" and ExemptNilNonGstOutward is "every outward supply that posted
    // none". GSTR-9 Tables 4 and 5, the annual computation's month figures and the set-off screens all read them in
    // exactly that sense (GSTR-9 Table 4 INCLUDES 4C / 4D, Table 5 INCLUDES 5A / 5B), so they are left alone. What
    // the GSTR-3B FORM asks for is a different cut of the same money, and the members below give it.
    //
    // SOURCE, read by content: FORM GSTR-3B [See rule 61(5)], CBIC "CGST Rules 2017 Part B forms"
    // (cbic-gst.gov.in/pdf/01062021-CGST-Rules-2017-Part-B-Forms.pdf, pp. 146-148): Table 3.1 rows
    // "(a) Outward taxable supplies (other than zero rated, nil rated and exempted)", "(b) Outward taxable supplies
    // (zero rated )", "(c) Other outward supplies (Nil rated, exempted)"; Instruction 1: "Value of Taxable Supplies =
    // Value of invoices + value of Debit Notes - value of credit notes + value of advances received for which
    // invoices have not been issued in the same month - value of advances adjusted against invoices"; Instruction 2:
    // "Details of advances as well as adjustment of same against invoices to be adjusted and not shown separately".
    // Vendor, read by content (help.tallysolutions.com/tally-prime/india-gst/gstr-3b-report-tally/, last updated
    // November 22, 2026): 3.1(b) lists "Exports LUT/Bond", "Exports Exempt", "Sales to SEZ – LUT/Bond", "Sales to SEZ –
    // Taxable"; 3.1(c) lists "Sales Nil Rated"; 3.1(a) takes the journals "On Account of Advance Receipts" / "Sale
    // against advance receipts".

    /// <summary>Part of <see cref="TaxableOutwardValue"/>: the taxable value of zero-rated supplies ON PAYMENT of IGST — an
    /// export (party State 96 / 99) or a supply to a party registered Regular and typed SEZ, posted with IGST.</summary>
    public Money ZeroRatedWithPaymentValue { get; init; }
    /// <summary>The IGST on <see cref="ZeroRatedWithPaymentValue"/> (part of <see cref="OutwardIgst"/>).</summary>
    public Money ZeroRatedIgst { get; init; }
    /// <summary>Part of <see cref="ExemptNilNonGstOutward"/>: the value of every untaxed supply to an export or SEZ party
    /// (LUT / bond, and an exempt or nil-rated line to one, as the vendor's 3.1(b) lists them).</summary>
    public Money ZeroRatedWithoutPaymentValue { get; init; }

    /// <summary>Net advance taxable value of the period: GSTR-1 Table 11A less Table 11B (the same events, so 3.1(a) + 3.1(b)
    /// and GSTR-1 cannot drift), signed, per registration by the receipt voucher. It INCLUDES
    /// <see cref="ZeroRatedAdvanceValue"/>.</summary>
    public Money AdvanceTaxableValue { get; init; }
    /// <summary>Net advance CGST (11A − 11B).</summary>
    public Money AdvanceCgst { get; init; }
    /// <summary>Net advance SGST/UTGST (11A − 11B).</summary>
    public Money AdvanceSgst { get; init; }
    /// <summary>Net advance IGST (11A − 11B).</summary>
    public Money AdvanceIgst { get; init; }

    /// <summary>Part of <see cref="AdvanceTaxableValue"/>: the net advances for exports and SEZ supplies on payment of IGST
    /// (wave 20 qa, T2-239; IV-622). The vendor's 3.1(b) lists the adjustments "Advance Receipts for Exports/SEZ sales", "Sale
    /// against Advance Receipts for Exports/SEZ sales" and "Cancellation of Advance Receipts for Exports/SEZ sales"
    /// (help.tallysolutions.com/tally-prime/india-gst/gstr-3b-report-tally/, last updated November 22, 2026).</summary>
    public Money ZeroRatedAdvanceValue { get; init; }
    /// <summary>The IGST on <see cref="ZeroRatedAdvanceValue"/> (part of <see cref="AdvanceIgst"/>).</summary>
    public Money ZeroRatedAdvanceIgst { get; init; }

    /// <summary><b>Table 3.1(a) as filed</b>, taxable value: forward taxed supplies other than zero-rated, plus the net
    /// advances (form Instruction 1) other than those for zero-rated supplies.</summary>
    public Money Filed31aTaxableValue =>
        new(TaxableOutwardValue.Amount - ZeroRatedWithPaymentValue.Amount
            + AdvanceTaxableValue.Amount - ZeroRatedAdvanceValue.Amount);
    /// <summary>Table 3.1(a) as filed, CGST.</summary>
    public Money Filed31aCgst => new(OutwardCgst.Amount + AdvanceCgst.Amount);
    /// <summary>Table 3.1(a) as filed, SGST/UTGST.</summary>
    public Money Filed31aSgst => new(OutwardSgst.Amount + AdvanceSgst.Amount);
    /// <summary>Table 3.1(a) as filed, IGST (the zero-rated IGST is 3.1(b)'s).</summary>
    public Money Filed31aIgst => new(OutwardIgst.Amount - ZeroRatedIgst.Amount
        + AdvanceIgst.Amount - ZeroRatedAdvanceIgst.Amount);
    /// <summary><b>Table 3.1(b) as filed</b>, taxable value: zero-rated with and without payment of tax, plus the net
    /// advances for such supplies.</summary>
    public Money Filed31bTaxableValue => new(
        ZeroRatedWithPaymentValue.Amount + ZeroRatedWithoutPaymentValue.Amount + ZeroRatedAdvanceValue.Amount);
    /// <summary>Table 3.1(b) as filed, IGST.</summary>
    public Money Filed31bIgst => new(ZeroRatedIgst.Amount + ZeroRatedAdvanceIgst.Amount);
    /// <summary><b>Table 3.1(c) as filed</b> (with 3.1(e), which this book does not separate): untaxed supplies other than
    /// zero-rated.</summary>
    public Money Filed31cValue => new(ExemptNilNonGstOutward.Amount - ZeroRatedWithoutPaymentValue.Amount);

    /// <summary>Tax of 3.1(a) + 3.1(b) + 3.1(d) — everything Table 3.1 charges — CGST. GSTR-9 Table 9 (= its Table 4 total,
    /// with 4F) equals the year's Σ of this.</summary>
    public Money Filed31TaxCgst => new(Filed31aCgst.Amount + RcmOutwardCgst.Amount);
    /// <summary>Tax of 3.1(a) + 3.1(b) + 3.1(d), SGST/UTGST.</summary>
    public Money Filed31TaxSgst => new(Filed31aSgst.Amount + RcmOutwardSgst.Amount);
    /// <summary>Tax of 3.1(a) + 3.1(b) + 3.1(d), IGST.</summary>
    public Money Filed31TaxIgst => new(Filed31aIgst.Amount + Filed31bIgst.Amount + RcmOutwardIgst.Amount);

    /// <summary>Builds GSTR-3B over <c>[from, to]</c> for the GST registration named by
    /// <paramref name="registrationId"/> (census 6.23; <c>null</c> ⇒ the company's only registration — a
    /// multi-registration company REFUSES an unscoped build, see <c>GstReportSupport</c>).</summary>
    public static Gstr3b Build(Company company, DateOnly from, DateOnly to, Guid? registrationId = null)
    {
        // Phase 9 slice 3 (RQ-16): a Composition dealer files CMP-08 / GSTR-4, NOT GSTR-3B — early-return an empty
        // summary. The dealer's inward RCM is reported in CMP-08 Table 3(ii) (not 3.1(d) here), so no data is lost. A
        // Regular company never enters this branch ⇒ byte-identical (ER-13).
        if (company.Gst?.RegistrationType == GstRegistrationType.Composition)
            return new Gstr3b(from, to, Money.Zero, Money.Zero, Money.Zero, Money.Zero, Money.Zero,
                Money.Zero, Money.Zero, Money.Zero);

        var zr = new ZeroRatedAcc();
        var (outCgst, outSgst, outIgst, taxable, exempt) = ReadSide(company, from, to, GstTaxDirection.Output, registrationId, zr);
        var imports = new ZeroRatedAcc();   // T2-230 (1): Igst = the import-of-goods IGST inside itcIgst
        var (itcCgst, itcSgst, itcIgst, _, _) = ReadSide(company, from, to, GstTaxDirection.Input, registrationId, imports);
        var adv = ReadAdvances(company, from, to, registrationId);

        var rcm = ReadRcm(company, from, to, registrationId);

        // Phase 9 slice 2b: fold the §34 CDN net (signed by note type) into 3.1(a) outward — a credit note reduces the
        // outward tax + taxable value, a debit note increases them. CDN-linked vouchers are excluded from ReadSide (both
        // directions) so they are counted here once, signed (risk #4). No CDN ⇒ zero delta (byte-identical, ER-13).
        var cdn = ReadCdn(company, from, to, registrationId, zr);
        outCgst += cdn.Cgst; outSgst += cdn.Sgst; outIgst += cdn.Igst; taxable += cdn.Taxable;

        // Phase 9 slice 7b: Table 4(B)/4(D) ITC-reversal projection — Σ the posted stat-adjustment reversal/reclaim
        // lines by their GstAdjustmentKind tag (routed to 4(B)(1) / 4(B)(2) / 4(D)(1)). Zero when no reversal was
        // posted ⇒ byte-identical (ER-13). These vouchers are Journal base ⇒ already out of the 3.1/4(A) sums.
        // 🔴 THE SCOPE MUST TRAVEL HERE TOO — this was the ONE leg of Build that took no registrationId, while
        // ReadSide, ReadRcm, ReadCdn and ExemptOutwardValue all take it. On a multi-registration book that meant
        // EVERY registration's Table 4(B)(1) / 4(B)(2) / 4(D)(1) carried the WHOLE BOOK's reversals, so one
        // branch's §17(5) reversal was filed twice — once on its own return and once on every sister return.
        var rev = ReadReversals(company, from, to, registrationId);

        // census 6.24: Table 4(A)(4) "Inward supplies from ISD" — Σ the posted stat-adjustment lines tagged
        // IsdCreditReceived. Scoped like every other leg of Build: ITC lands in the electronic credit ledger of
        // exactly ONE GSTIN, so a branch's ISD receipt belongs on that branch's 3B and on no sister return.
        var isd = ReadIsd(company, from, to, registrationId);

        return new Gstr3b(from, to,
            new Money(taxable), new Money(exempt),
            new Money(outCgst), new Money(outSgst), new Money(outIgst),
            new Money(itcCgst), new Money(itcSgst), new Money(itcIgst))
        {
            RcmOutwardCgst = new Money(rcm.OutCgst), RcmOutwardSgst = new Money(rcm.OutSgst),
            RcmOutwardIgst = new Money(rcm.OutIgst), RcmOutwardCess = new Money(rcm.OutCess),
            RcmItcImportIgst = new Money(rcm.ImportIgst),
            RcmItcOtherCgst = new Money(rcm.OtherCgst), RcmItcOtherSgst = new Money(rcm.OtherSgst),
            RcmItcOtherIgst = new Money(rcm.OtherIgst), RcmItcOtherCess = new Money(rcm.OtherCess),
            ItcReversed4B1Cgst = new Money(rev.B1Cgst), ItcReversed4B1Sgst = new Money(rev.B1Sgst),
            ItcReversed4B1Igst = new Money(rev.B1Igst), ItcReversed4B1Cess = new Money(rev.B1Cess),
            ItcReversed4B2Cgst = new Money(rev.B2Cgst), ItcReversed4B2Sgst = new Money(rev.B2Sgst),
            ItcReversed4B2Igst = new Money(rev.B2Igst), ItcReversed4B2Cess = new Money(rev.B2Cess),
            ItcReclaimed4D1Cgst = new Money(rev.D1Cgst), ItcReclaimed4D1Sgst = new Money(rev.D1Sgst),
            ItcReclaimed4D1Igst = new Money(rev.D1Igst), ItcReclaimed4D1Cess = new Money(rev.D1Cess),
            Itc4A4IsdCgst = new Money(isd.Cgst), Itc4A4IsdSgst = new Money(isd.Sgst),
            Itc4A4IsdIgst = new Money(isd.Igst), Itc4A4IsdCess = new Money(isd.Cess),
            ZeroRatedWithPaymentValue = new Money(zr.Value), ZeroRatedIgst = new Money(zr.Igst),
            ZeroRatedWithoutPaymentValue = new Money(zr.Untaxed),
            Itc4A1ImportOfGoodsIgst = new Money(imports.Igst),
            AdvanceTaxableValue = new Money(adv.Value), AdvanceCgst = new Money(adv.Cgst),
            AdvanceSgst = new Money(adv.Sgst), AdvanceIgst = new Money(adv.Igst),
            ZeroRatedAdvanceValue = new Money(adv.ZeroRatedValue), ZeroRatedAdvanceIgst = new Money(adv.ZeroRatedIgst),
        };
    }

    /// <summary>The zero-rated parts collected by the outward sweeps (wave 19 pa, T2-225).</summary>
    private sealed class ZeroRatedAcc
    {
        public decimal Value, Igst, Untaxed;
    }

    /// <summary>
    /// <b>Whether a document's recipient makes its supply zero-rated</b> (wave 19 pa, T2-225): a party whose State is
    /// overseas (96 / 99, an export) or a party registered <b>Regular</b> and typed SEZ. The same two tests the annual
    /// computation's export and SEZ rows use (<c>GstAnnualComputation.TaxableCategoryOf</c> /
    /// <c>ExemptValuesByCategory</c>), so GSTR-3B 3.1(b) and GSTR-9 4C / 4D / 5A / 5B are cut by one rule.
    /// </summary>
    internal static bool IsZeroRatedRecipient(Company company, Voucher v) =>
        IsZeroRatedParty(v.PartyId is Guid pid ? company.FindLedger(pid)?.PartyGst : null);

    private static bool IsZeroRatedParty(PartyGstDetails? party) =>
        GstReportSupport.IsOverseasStateCode(party?.StateCode)
        || party is { RegistrationType: GstRegistrationType.Regular, PartyType: GstPartyType.Sez };

    /// <summary>
    /// <b>T2-239 (wave 20 qa; IV-622) — whether an advance is for an export or an SEZ supply on payment of IGST.</b> The
    /// advance is IGST (one split CGST / SGST is a mis-posting, as on an invoice, and stays in 3.1(a)), and either its place of
    /// supply is overseas or the customer who paid it is a zero-rated recipient. The receipt is keyed on the plain grid, which
    /// records no party on the voucher, so the customer is read off its credit lines: every one that carries party GST details
    /// must be such a recipient. Read off the RECEIPT for the adjustment and the refund too, so the three always net in one box.
    /// </summary>
    private static bool IsZeroRatedAdvance(Company company, GstAdvanceReceipt advance)
    {
        if (!advance.InterState) return false;
        if (GstReportSupport.IsOverseasStateCode(advance.PlaceOfSupplyStateCode)) return true;
        if (company.FindVoucher(advance.ReceiptVoucherId) is not { } receipt) return false;
        if (receipt.PartyId is not null) return IsZeroRatedRecipient(company, receipt);
        var parties = receipt.Lines.Where(l => l.Side == DrCr.Credit)
            .Select(l => company.FindLedger(l.LedgerId)?.PartyGst).Where(p => p is not null).ToList();
        return parties.Count > 0 && parties.All(IsZeroRatedParty);
    }

    /// <summary>A zero-rated supply ON PAYMENT of tax: a zero-rated recipient and IGST posted. A zero-rated recipient with
    /// CGST / SGST posted is a mis-posting (an SEZ or export supply is inter-State, IGST Act s.7(5)) and stays in 3.1(a),
    /// where GSTR-1 files it as B2B.</summary>
    private static bool IsZeroRatedWithPayment(Company company, Voucher v) =>
        IsZeroRatedRecipient(company, v) && GstReportSupport.PostedForwardRouting(v) == true;

    /// <summary>
    /// <b>T2-224 — the advances of 3.1(a)</b>: Σ the period's <see cref="Gstr1.AdvanceEvents"/>, a receipt adding and an
    /// adjustment or Rule-51 refund subtracting, each split by the SAME total-then-split rule GSTR-1 Tables 11A / 11B use
    /// (<see cref="GstService.ComputeLineTax"/>), so 3.1(a)'s advance part equals GSTR-1 11A − 11B paisa for paisa and
    /// GSTR-9 Table 4F (Σ the year's 11A − 11B) equals the year's Σ of it. Empty when the book holds no advance (ER-13).
    /// </summary>
    private static (decimal Value, decimal Cgst, decimal Sgst, decimal Igst, decimal ZeroRatedValue, decimal ZeroRatedIgst)
        ReadAdvances(Company company, DateOnly from, DateOnly to, Guid? registrationId)
    {
        decimal value = 0m, c = 0m, s = 0m, i = 0m, zrValue = 0m, zrIgst = 0m;
        foreach (var e in Gstr1.AdvanceEvents(company, from, to, registrationId))
        {
            var sign = e.Received ? 1m : -1m;
            var a = e.Advance;
            var split = GstService.ComputeLineTax(a.AdvanceAmount, a.RateBasisPoints, a.InterState);
            value += sign * a.AdvanceAmount.Amount;
            c += sign * split.Cgst.Amount; s += sign * split.Sgst.Amount; i += sign * split.Igst.Amount;
            if (!IsZeroRatedAdvance(company, a)) continue;
            zrValue += sign * a.AdvanceAmount.Amount;
            zrIgst += sign * split.Igst.Amount;
        }
        return (value, c, s, i, zrValue, zrIgst);
    }

    /// <summary>
    /// Reads the Table <b>4(A)(4) "Inward supplies from ISD"</b> bucket (census 6.24): Σ the posted
    /// stat-adjustment lines tagged <see cref="GstAdjustmentKind.IsdCreditReceived"/>, by head. A pure projection
    /// over the posted ISD-receipt vouchers, never recomputed (ER-9). No ISD credit received ⇒ all zero, so a
    /// book that never receives any is byte-identical (ER-13).
    ///
    /// <para><b>Why this is its own leg and not part of 4(A)(5).</b> The form separates them, and the vendor
    /// states the destination explicitly — <c>help.tallysolutions.com/tally-prime/india-gst/isd-credit/</c>:
    /// <i>"The voucher will be included in GSTR-3B and appear under 4A: Input Tax Credit Available (either in
    /// part or in full) &gt; Inward supplies from ISD."</i> Folding it into "All other ITC" would file the right
    /// total under the wrong row.</para>
    ///
    /// <para><b>Sign.</b> The tagged leg is posted as a <b>debit</b> of the <c>Input {head}</c> pool (an increase
    /// in credit), and this sweep reads <c>line.Amount.Amount</c>, a positive magnitude — so it accumulates
    /// positively, which is correct for an addition row. It is deliberately <b>not</b> run through
    /// <c>GstReportSupport.SignOf</c>: that helper signs a supply voucher by its return-note character, and a
    /// stat-adjustment Journal is neither a supply nor a return.</para>
    /// </summary>
    private static (decimal Cgst, decimal Sgst, decimal Igst, decimal Cess) ReadIsd(
        Company company, DateOnly from, DateOnly to, Guid? registrationId = null)
    {
        decimal c = 0m, s = 0m, i = 0m, cess = 0m;

        foreach (var v in company.Vouchers)
        {
            if (v.Date < from) continue;
            if (registrationId is { } reg && GstReportSupport.RegistrationOf(v) != reg) continue;
            var type = company.FindVoucherType(v.TypeId);
            if (type is null || !LedgerBalances.CountsAsOf(v, to, type.BaseType)) continue;

            foreach (var line in v.Lines)
            {
                if (line.Gst is not { Adjustment: GstAdjustmentKind.IsdCreditReceived } g) continue;
                var amt = line.Amount.Amount;
                switch (g.TaxHead)
                {
                    case GstTaxHead.Central: c += amt; break;
                    case GstTaxHead.State: s += amt; break;
                    case GstTaxHead.Integrated: i += amt; break;
                    case GstTaxHead.Cess: cess += amt; break;
                }
            }
        }

        return (c, s, i, cess);
    }

    /// <summary>
    /// Reads the Table 4(B)/4(D) ITC-reversal buckets (Phase 9 slice 7b; RQ-27): Σ the posted stat-adjustment lines
    /// whose <see cref="GstLineTax.Adjustment"/> is a reversal (Rule 37/37A/42/43/§17(5)/Ineligible/CreditNote) or a
    /// reclaim, routed to 4(B)(1) (non-reclaimable) / 4(B)(2) (reclaimable) / 4(D)(1) (reclaim) by the tag. A pure
    /// projection over the posted adjustment vouchers, never recomputed (ER-9). No reversal posted ⇒ all zero (ER-13).
    ///
    /// <para>🔴 <b>Scoped to <paramref name="registrationId"/> (census 6.23), like every other leg of
    /// <see cref="Build"/>.</b> A reversal belongs to exactly one registration — the one its stat-adjustment voucher
    /// is recorded under, which <see cref="GstReversalService"/> stamps from the source purchase (or from the
    /// registration the operator named) — because Table 4(B) is a figure on a return filed against ONE GSTIN.
    /// Unscoped, a branch's reversal was folded into every registration's 3B. <c>null</c> ⇒ the whole book, which is
    /// exactly what a single-registration book has always been, so that book is byte-identical (ER-13).</para>
    /// </summary>
    private static (decimal B1Cgst, decimal B1Sgst, decimal B1Igst, decimal B1Cess,
        decimal B2Cgst, decimal B2Sgst, decimal B2Igst, decimal B2Cess,
        decimal D1Cgst, decimal D1Sgst, decimal D1Igst, decimal D1Cess) ReadReversals(
        Company company, DateOnly from, DateOnly to, Guid? registrationId = null)
    {
        decimal b1C = 0m, b1S = 0m, b1I = 0m, b1Cess = 0m;
        decimal b2C = 0m, b2S = 0m, b2I = 0m, b2Cess = 0m;
        decimal d1C = 0m, d1S = 0m, d1I = 0m, d1Cess = 0m;

        foreach (var v in company.Vouchers)
        {
            if (v.Date < from) continue;
            if (registrationId is { } reg && GstReportSupport.RegistrationOf(v) != reg) continue;
            var type = company.FindVoucherType(v.TypeId);
            if (type is null || !LedgerBalances.CountsAsOf(v, to, type.BaseType)) continue;

            foreach (var line in v.Lines)
            {
                if (line.Gst is not { Adjustment: { } adj } g) continue;
                var bucket = Table4bBucketOf(adj);
                if (bucket is not { } b) continue; // SetOff / CashPayment are Table 6.1, not 4(B)/4(D)
                var amt = line.Amount.Amount;
                switch (b, g.TaxHead)
                {
                    case (Table4bBucket.Table4B1, GstTaxHead.Central): b1C += amt; break;
                    case (Table4bBucket.Table4B1, GstTaxHead.State): b1S += amt; break;
                    case (Table4bBucket.Table4B1, GstTaxHead.Integrated): b1I += amt; break;
                    case (Table4bBucket.Table4B1, GstTaxHead.Cess): b1Cess += amt; break;
                    case (Table4bBucket.Table4B2, GstTaxHead.Central): b2C += amt; break;
                    case (Table4bBucket.Table4B2, GstTaxHead.State): b2S += amt; break;
                    case (Table4bBucket.Table4B2, GstTaxHead.Integrated): b2I += amt; break;
                    case (Table4bBucket.Table4B2, GstTaxHead.Cess): b2Cess += amt; break;
                    case (Table4bBucket.Table4D1, GstTaxHead.Central): d1C += amt; break;
                    case (Table4bBucket.Table4D1, GstTaxHead.State): d1S += amt; break;
                    case (Table4bBucket.Table4D1, GstTaxHead.Integrated): d1I += amt; break;
                    case (Table4bBucket.Table4D1, GstTaxHead.Cess): d1Cess += amt; break;
                }
            }
        }

        return (b1C, b1S, b1I, b1Cess, b2C, b2S, b2I, b2Cess, d1C, d1S, d1I, d1Cess);
    }

    /// <summary>Maps a posted line's <see cref="GstAdjustmentKind"/> to its GSTR-3B Table-4 reversal bucket, or
    /// <c>null</c> for a set-off / cash-payment tag (Table 6.1, not a 4(B)/4(D) reversal). A14-CONFIRMED §11.5:
    /// Rule 37/37A ⇒ 4(B)(2); Rule 42/43/§17(5)/Ineligible/CreditNote ⇒ 4(B)(1); a reclaim ⇒ 4(D)(1).
    /// <para>Wave 19 pd review (T2-212 (4)): an ISD credit note received (<see cref="GstAdjustmentKind.ReversalRule39"/>)
    /// ⇒ 4(B)(2). Official ground, read by content: the GST portal's GSTR-2B advisory
    /// (<c>tutorial.gst.gov.in/offlineutilities/returns/GSTR2B/GSTR-2B_Advisory.pdf</c>, PDF metadata 2024-04-22), Part B
    /// Section I, credit notes "declared and filed by your suppliers or ECOs in their FORM GSTR-1/IFF, GSTR-5 and 6" —
    /// "Such credit shall be reversed under Table 4(B)(2) of FORM GSTR-3B." Without this arm the note reduced the
    /// electronic credit ledger and GSTR-9 Table 7 but no 3B box, so 4(C) overstated net ITC by the note.</para></summary>
    private static Table4bBucket? Table4bBucketOf(GstAdjustmentKind adj) => adj switch
    {
        GstAdjustmentKind.ReversalRule37 or GstAdjustmentKind.ReversalRule37A
            or GstAdjustmentKind.ReversalRule39 => Table4bBucket.Table4B2,
        GstAdjustmentKind.ReversalRule42 or GstAdjustmentKind.ReversalRule43
            or GstAdjustmentKind.ReversalSection17_5 or GstAdjustmentKind.ReversalIneligible
            or GstAdjustmentKind.ReversalCreditNote => Table4bBucket.Table4B1,
        GstAdjustmentKind.Reclaim => Table4bBucket.Table4D1,
        _ => null, // SetOff / CashPayment
    };

    /// <summary>
    /// Reads the reverse-charge buckets (Phase 9 slice 2; RQ-7): 3.1(d) = Σ RCM output-liability lines by head; 4A(2) =
    /// Σ import-of-services RCM ITC (IGST); 4A(3) = Σ other RCM ITC by head. A pure projection over
    /// <see cref="GstReportSupport.RcmLines"/> (reads the posted RCM-tagged lines, never recomputed). These lines are
    /// <b>excluded</b> from the ordinary outward/ITC buckets in <see cref="ReadSide"/> (no double-count, risk #3).
    /// </summary>
    private static (decimal OutCgst, decimal OutSgst, decimal OutIgst, decimal OutCess,
        decimal ImportIgst, decimal OtherCgst, decimal OtherSgst, decimal OtherIgst, decimal OtherCess) ReadRcm(
        Company company, DateOnly from, DateOnly to, Guid? registrationId = null)
    {
        decimal outCgst = 0m, outSgst = 0m, outIgst = 0m, outCess = 0m;
        decimal importIgst = 0m, otherCgst = 0m, otherSgst = 0m, otherIgst = 0m, otherCess = 0m;

        foreach (var l in GstReportSupport.RcmLines(company, from, to, registrationId))
        {
            var amt = l.Amount.Amount;
            if (l.IsOutputLiability)
            {
                switch (l.Gst.TaxHead)
                {
                    case GstTaxHead.Central: outCgst += amt; break;
                    case GstTaxHead.State: outSgst += amt; break;
                    case GstTaxHead.Integrated: outIgst += amt; break;
                    case GstTaxHead.Cess: outCess += amt; break;
                }
            }
            else if (l.Scheme == RcmItcScheme.ImportOfServices)
            {
                // Import of services is always IGST → 4A(2).
                if (l.Gst.TaxHead == GstTaxHead.Integrated) importIgst += amt;
                else otherCess += l.Gst.TaxHead == GstTaxHead.Cess ? amt : 0m;
            }
            else // OtherRcm → 4A(3)
            {
                switch (l.Gst.TaxHead)
                {
                    case GstTaxHead.Central: otherCgst += amt; break;
                    case GstTaxHead.State: otherSgst += amt; break;
                    case GstTaxHead.Integrated: otherIgst += amt; break;
                    case GstTaxHead.Cess: otherCess += amt; break;
                }
            }
        }

        return (outCgst, outSgst, outIgst, outCess, importIgst, otherCgst, otherSgst, otherIgst, otherCess);
    }

    /// <summary>
    /// The §34 CDN net (Phase 9 slice 2b; RQ-24) folded into 3.1(a) outward: Σ over the credit/debit notes posted in the
    /// window of their <b>signed</b> Output tax + taxable value (a credit note negative — reduces output; a debit note
    /// positive — increases it). Read off the note's posted Output-tax lines (never recomputed), joined to the
    /// <see cref="GstCreditDebitNoteLink"/> record, decoupled from the base-type→direction map so a §34 debit note (whose
    /// base type maps to Input) still nets the <b>output</b> tax up. A company with no §34 note yields a zero delta (ER-13).
    /// </summary>
    private static (decimal Cgst, decimal Sgst, decimal Igst, decimal Taxable) ReadCdn(
        Company company, DateOnly from, DateOnly to, Guid? registrationId = null, ZeroRatedAcc? zr = null)
    {
        if (company.CreditDebitNoteLinks.Count == 0) return (0m, 0m, 0m, 0m);

        decimal cgst = 0m, sgst = 0m, igst = 0m, taxable = 0m;
        foreach (var link in company.CreditDebitNoteLinks)
        {
            var v = company.FindVoucher(link.CdnVoucherId);
            if (v is null || v.Date < from) continue;
            var type = company.FindVoucherType(v.TypeId);
            if (type is null || !LedgerBalances.CountsAsOf(v, to, type.BaseType)) continue;
            // v61 (census 6.23): §34 notes are walked off the LINK collection, not the voucher funnel, so the
            // registration filter is applied here as well — a credit note issued under the Maharashtra GSTIN must
            // not net down the Karnataka return's 3.1(a).
            if (registrationId is { } reg && GstReportSupport.RegistrationOf(v) != reg) continue;

            // 🔴 T2-162: a note linked to a PURCHASE is the supplier's document and adjusts ITC, not 3.1(a) — it is
            // counted once, in ReadSide's Input sweep. Folding its INPUT legs here moved 3.1(a) by ±₹360.
            if (GstReportSupport.IsInwardLinkedCreditDebitNote(company, v)) continue;

            var sign = link.CdnType == CdnType.Credit ? -1m : 1m;
            var noteIgst = 0m;
            foreach (var line in v.Lines)
            {
                if (line.Gst is not { } g || g.IsReverseCharge) continue;
                switch (g.TaxHead)
                {
                    case GstTaxHead.Central: cgst += sign * line.Amount.Amount; break;
                    case GstTaxHead.State: sgst += sign * line.Amount.Amount; break;
                    case GstTaxHead.Integrated: igst += sign * line.Amount.Amount; noteIgst += line.Amount.Amount; break;
                }
            }
            var noteTaxable = GstReportSupport.InvoiceTaxableValue(v).Amount;
            taxable += sign * noteTaxable;
            // Wave 19 pa (T2-225): a note against a zero-rated supply on payment moves 3.1(b), not 3.1(a).
            if (zr is not null && IsZeroRatedWithPayment(company, v))
            {
                zr.Value += sign * noteTaxable;
                zr.Igst += sign * noteIgst;
            }
        }
        return (cgst, sgst, igst, taxable);
    }

    /// <summary>
    /// Reads one side's per-head tax + (for outward) taxable and exempt outward value, off the posted tax
    /// lines. Taxable value is summed once per voucher (the whole-invoice taxable value, not per head, to avoid
    /// double-counting the CGST+SGST legs); an all-exempt/nil outward supply adds its stock value to exempt.
    /// </summary>
    private static (decimal Cgst, decimal Sgst, decimal Igst, decimal Taxable, decimal Exempt) ReadSide(
        Company company, DateOnly from, DateOnly to, GstTaxDirection direction, Guid? registrationId = null,
        ZeroRatedAcc? zr = null)
    {
        var cgst = 0m; var sgst = 0m; var igst = 0m; var taxable = 0m; var exempt = 0m;

        foreach (var (voucher, voucherType) in GstReportSupport.PostedGstVouchers(company, from, to, direction, registrationId))
        {
            // Phase 9 slice 2b: a formalised §34 credit/debit note is projected — signed — into 3.1(a) by ReadCdn; exclude
            // it from BOTH the ordinary outward and the "all other ITC" sweeps so it is never double-counted (risk #4). A
            // §34 debit note's base type maps to Input, so this exclusion also keeps it out of ITC. No CDN ⇒ no exclusion.
            // 🔴 THIS EXCLUSION IS LOAD-BEARING AND MUST STAY FIRST, now more than before: the sign below would otherwise
            // reduce a LINKED note a SECOND time on top of ReadCdn's own signed projection (4,500 − 900 − 900 = 2,700).
            // Pinned by Gstr3bUnlinkedReturnNoteSignTests.A_linked_section_34_note_is_still_reduced_exactly_once.
            // 🔴 T2-162: EXCEPT a note linked to a PURCHASE on the ITC sweep — ReadCdn no longer folds it (it is the
            // supplier's document, not ours), so it is counted here, once, signed by SignOf (−1 for a purchase return).
            if (GstReportSupport.CdnLinkFor(company, voucher) is not null
                && !(direction == GstTaxDirection.Input && GstReportSupport.IsInwardLinkedCreditDebitNote(company, voucher)))
                continue;

            // 🔴🔴 BOTH ARMS ARE SIGNED, AND THE TWO RULES ARRIVED FROM TWO DIFFERENT BRANCHES IN ONE WAVE (A12,
            // wave 44). Each branch fixed ONE direction and REFUSED the other on purpose; this is the union, so each
            // direction keeps exactly the behaviour its own reviewer gated and mutation-pinned. Nothing new was
            // invented in the merge. The two refusals, and the measurement behind each, are preserved verbatim below.
            //
            // 🔴 ONE CLAIM IN THE OUTWARD COMMENT BELOW IS NOW FALSE AND IS STRUCK HERE RATHER THAN DELETED, because
            // it is exactly the class of stale assertion this project keeps catching: it says "there is no shared sign
            // helper in this codebase … a prior report claimed a GstReportSupport.SignOf … it never existed." That was
            // TRUE of main when it was written. It is FALSE as of this wave — SignOf is declared in
            // GstReportSupport and is what the INWARD arm below calls. Nine live call sites route through it.
            //
            // 🔴 THE RETURN DOCUMENT OF THIS SIDE REDUCES IT. This sweep summed every posted voucher POSITIVELY, so an
            // UNLINKED return — the ordinary case, since a §34 link is optional — was added instead of subtracted. On
            // the inward side that inflated Table 4(A)(5) "all other ITC": measured, a ₹50,000 input service at 18%
            // (₹9,000) with ₹20,000 returned (₹3,600) reported ITC of CGST 6,300.00 + SGST 6,300.00 where
            // 2,700.00 + 2,700.00 is the net — ₹12,600.00 claimed against ₹5,400.00 available, 133% overstated. The
            // §34-linked case was already right (excluded above, projected signed by ReadCdn); it was only the
            // unlinked one that was wrong, which is why no CDN test caught it.
            //
            // 🔴 INWARD ONLY THIS WAVE, AND THAT RESTRICTION IS DELIBERATE — DO NOT WIDEN IT WITHOUT GSTR-1.
            // The OUTWARD side has the exact mirror defect: an unlinked sales-return credit note is added to 3.1(a)
            // instead of subtracted. I measured it — a ₹50,000 sale at 18% with ₹20,000 returned reports
            // CGST 6,300.00 + SGST 6,300.00 against a true 2,700.00 + 2,700.00, and GSTR-1's Table 12 rate row shows
            // taxable 70,000 / tax 12,600 against a true 30,000 / 5,400. But signing it HERE alone would make
            // GSTR-3B 3.1(a) disagree with GSTR-1, which the portal cross-checks, so the cure would be worse than
            // the disease. The outward fix must land as ONE unit with GSTR-1, and it carries a question this wave
            // cannot answer: GSTR-1's B2B section emits one ROW PER INVOICE, so an unlinked credit note there is a
            // document-CLASSIFICATION defect (it has no Table 9B record to be projected into), not merely a sign
            // one. Filed as its own item rather than half-fixed.
            //
            // ▶ THAT PRECONDITION IS NOW MET: the GSTR-1 Table 9B / cdnr record the paragraph above says the outward
            //   fix was waiting on LANDED IN THIS SAME WAVE. The outward arm here is still only the sign below, not
            //   the whole outward unit (TaxAnalysis's outward arm remains unsigned), so the remainder is filed.
            //
            // 🔴 T2-92 — THE OUTWARD SIGN. This sweep reads `line.Amount.Amount`, a positive MAGNITUDE, and never the
            // posted SIDE; before this fix Gstr3b.cs contained ZERO references to IsReturnNote or EntryLine.Side, so an
            // UNLINKED Credit Note (the §34 link is opt-in, so this is the ordinary keyboard-entered shape) was re-added
            // to §3.1(a) as though it were a fresh supply. Measured on main: CGST 5,400 filed against an Output CGST
            // ledger that had itself netted to 3,600, and taxable value 60,000 against 40,000. The POSTING was always
            // correct — ComputeItemInvoiceGst passes `reverseSides: IsReturnNote`, independent of the §34 toggle — only
            // this projection re-added it. Identical in shape to the T2-59 fix in Gstr1.Build, and it READS THE SAME ONE
            // HOME, VoucherEffects.IsReturnNote, rather than inventing a parallel predicate: there is no shared sign
            // helper in this codebase (a prior report claimed a `GstReportSupport.SignOf`; literal grep returns zero
            // hits — it never existed), and this sign-of-a-note class has already been closed one-call-site-at-a-time
            // four times here.
            //
            // 🔴 GATED TO THE OUTWARD DIRECTION, DELIBERATELY. ReadSide is SHARED with the inward (ITC) sweep, and
            // IsReturnNote is true for a DEBIT NOTE as well — so signing unconditionally would change filed ITC
            // figures in §4. A purchase return re-added to ITC is the same defect class and is REAL, but the ITC
            // surface is owned by a sibling branch; it is reported for that owner, NOT silently changed here.
            //
            // ▶ THAT SIBLING IS THE INWARD ARM OF THIS VERY EXPRESSION, landed in the same wave. The two rules agree
            //   on the outward side anyway — the CdnLinkFor guard above stands FIRST, so SignOf's linked-note arm is
            //   unreachable here and it reduces to -1 for an unlinked credit note, the same answer IsReturnNote gives.
            //   They are kept explicit per direction so neither reviewer's gated behaviour rests on that equivalence.
            var sign = direction == GstTaxDirection.Input
                ? (decimal)GstReportSupport.SignOf(company, voucher, voucherType.BaseType)
                : (VoucherEffects.IsReturnNote(voucherType.BaseType) ? -1m : 1m);
            if (sign == 0m) continue;   // "not on this side at all" — narrower than a sign change (see SignOf)

            var hasTax = false;
            var docIgst = 0m;
            foreach (var line in voucher.Lines)
            {
                if (line.Gst is not { } g) continue;
                // Phase 9 slice 2: reverse-charge lines are their own 3.1(d)/4A(2)/4A(3) buckets (ReadRcm) — EXCLUDE them
                // from the ordinary outward / "all other ITC" (4A(5)) accumulation so they are never double-counted (risk #3).
                if (g.IsReverseCharge) continue;
                hasTax = true;
                switch (g.TaxHead)
                {
                    case GstTaxHead.Central: cgst += sign * line.Amount.Amount; break;
                    case GstTaxHead.State: sgst += sign * line.Amount.Amount; break;
                    case GstTaxHead.Integrated: igst += sign * line.Amount.Amount; docIgst += line.Amount.Amount; break;
                }
            }
            if (hasTax)
            {
                var docTaxable = GstReportSupport.InvoiceTaxableValue(voucher).Amount;
                taxable += sign * docTaxable;
                // Wave 19 pa (T2-225): an export or SEZ supply on payment of IGST is the form's 3.1(b), not 3.1(a). It
                // stays inside `taxable` / `igst` (GSTR-9 Table 4 includes 4C / 4D); the filed 3.1(a) subtracts it.
                if (zr is not null && direction == GstTaxDirection.Output && IsZeroRatedWithPayment(company, voucher))
                {
                    zr.Value += sign * docTaxable;
                    zr.Igst += sign * docIgst;
                }
                // T2-230 (1): on the ITC sweep the accumulator collects the import-of-goods IGST for 4(A)(1); it stays
                // inside `igst` (GSTR-9 Table 6 / 6E read the whole) and the filed 4(A)(5) subtracts it.
                if (zr is not null && direction == GstTaxDirection.Input && voucher.IsImportOfGoods)
                    zr.Igst += sign * docIgst;
            }
        }

        // 🔴 T2-162 — a CREDIT NOTE linked to a PURCHASE (the supplier's credit note, recorded against our purchase)
        // has an OUTWARD base type, so the Input funnel above never sees it; the outward sweep excludes it as a linked
        // note and ReadCdn no longer folds it into 3.1(a). It reduces the ITC the purchase availed, so its tax legs are
        // subtracted here. Measured on main: purchase ₹10,000 @ 18% + this note ₹2,000 filed 4(A)(5) 900/900 and
        // 3.1(a) −180/−180; correct is 720/720 and 3.1(a) untouched.
        if (direction == GstTaxDirection.Input)
            foreach (var (note, noteType) in GstReportSupport.PostedGstVouchers(company, from, to, GstTaxDirection.Output, registrationId))
            {
                if (noteType.BaseType != VoucherBaseType.CreditNote
                    || !GstReportSupport.IsInwardLinkedCreditDebitNote(company, note)) continue;
                foreach (var line in note.Lines)
                {
                    if (line.Gst is not { } g || g.IsReverseCharge) continue;
                    switch (g.TaxHead)
                    {
                        case GstTaxHead.Central: cgst -= line.Amount.Amount; break;
                        case GstTaxHead.State: sgst -= line.Amount.Amount; break;
                        case GstTaxHead.Integrated: igst -= line.Amount.Amount; break;
                    }
                }
            }

        // Exempt/nil/non-GST outward value: outward vouchers with a stock/sales leg but NO tax line. These are
        // filtered out of PostedGstVouchers (which requires a tax line), so scan outward vouchers separately.
        if (direction == GstTaxDirection.Output)
            exempt = ExemptOutwardValue(company, from, to, registrationId, zr);

        return (cgst, sgst, igst, taxable, exempt);
    }

    /// <summary>
    /// The exempt/nil/non-GST outward value: the stock value of outward (Sales/Credit-Note) vouchers that carry
    /// item lines but no tax line (an exempt supply posts zero tax). Reads posted stock-line values only.
    /// </summary>
    private static decimal ExemptOutwardValue(
        Company company, DateOnly from, DateOnly to, Guid? registrationId = null, ZeroRatedAcc? zr = null)
    {
        if (!company.GstEnabled) return 0m;
        var exempt = 0m;
        foreach (var v in company.Vouchers)
        {
            if (v.Date < from) continue;
            var type = company.FindVoucherType(v.TypeId);
            if (type is null || GstReportSupport.DirectionOf(type.BaseType) != GstTaxDirection.Output) continue;
            if (!LedgerBalances.CountsAsOf(v, to, type.BaseType)) continue;
            // v61 (census 6.23): this sweep walks company.Vouchers DIRECTLY rather than through
            // PostedDirectionalVouchers, so it needs the registration filter applied here too — otherwise a
            // registration-scoped 3B would carry its own taxable supplies and EVERY registration's exempt ones.
            if (registrationId is { } reg && GstReportSupport.RegistrationOf(v) != reg) continue;
            // An outward reverse-charge supply carries zero tax too, but it belongs only in 3.1(d)-value / GSTR-1 4B —
            // NOT the exempt/nil/non-GST bucket (else it is double-represented). Exclude it (Phase 9 slice 2; RQ-7).
            if (GstReportSupport.IsOutwardReverseChargeSupply(company, v)) continue;
            // A §34 CDN-linked voucher is projected — signed — by its own table (3.1(a) via ReadCdn / GSTR-1 Table 9B),
            // so a zero-tax (exempt) §34 note must NOT also land in the exempt/nil/non-GST bucket, else GSTR-3B over-states
            // exempt outward and diverges from the GSTR-1 main sweep (which already skips CDN-linked vouchers). Finding #6.
            // 🔴 T2-166 (wave 10): "projected by its own table" covered the note's TAX only — its exempt value is
            // netted after this loop, off the link walk, exactly once (see the block below the loop).
            // 🔴 THE RCM AND §34 GUARDS STAY AHEAD OF THE MIXED-INVOICE BRANCH BELOW, deliberately: before T2-93 a
            // taxable voucher short-circuited on `Any(l => l.HasGst)` before ever reaching them, so admitting mixed
            // vouchers without this ordering would newly feed an RCM or linked-§34 voucher's exempt leg into 3.1(c) —
            // a behaviour change well beyond this defect. Both orders give the same answer for a wholly-exempt
            // voucher; only the new branch is affected.
            if (GstReportSupport.CdnLinkFor(company, v) is not null) continue;
            // 🔴 A12, wave 44 — A COMMENT WAS REMOVED HERE AND THIS RECORDS WHY, so a later reader does not think it
            // was lost in a merge. One branch left this bucket UNSIGNED and said so in a comment reading "UNSIGNED ON
            // PURPOSE, pending the outward fix … left alone so the whole outward side moves together with GSTR-1 in
            // one change". The sibling branch in the SAME WAVE did exactly that — it signs the bucket AND moves
            // GSTR-1 with it (T2-93 pins the two agreeing at 15,000). So that branch's own stated condition is
            // satisfied, its side is taken, and carrying its comment forward would have left a sentence on `main`
            // asserting this value is unsigned directly above the line that signs it.

            // 🔴 T2-93 — a RETURN of an exempt supply reduces exempt turnover. Same one home as the 3.1(a) sign above.
            var sign = VoucherEffects.IsReturnNote(type.BaseType) ? -1m : 1m;

            // 🔴 T2-93 — THE MIXED INVOICE. This line used to read `if (v.Lines.Any(l => l.HasGst)) continue;` with the
            // comment "taxable vouchers already counted", which is true of the voucher's TAXED lines and false of its
            // exempt ones: a single invoice carrying one taxed line and one exempt line lost its WHOLE exempt leg, so
            // §3.1(c) filed ZERO while GSTR-1 declared the real exempt turnover off the same books (measured: 3B 0
            // against GSTR-1 15,000, and GSTR-9 Table 5N 60,000 against Table 17 85,000). The split is per LINE, using
            // the same shared engine predicate GSTR-1's Table 12 already uses (GstReportSupport.IsNonTaxableStockLine
            // — ER-5: an UNRESOLVED rate is not an exemption), so the two returns cannot drift. The taxed lines'
            // value is still counted exactly once, by ReadSide via InvoiceTaxableValue, which reads the POSTED tax
            // lines' TaxableValue and therefore never includes an exempt line — so there is no double count.
            var untaxed = sign * ExemptValueOf(company, v);
            exempt += untaxed;
            // Wave 19 pa (T2-225): every untaxed supply to an export or SEZ party is the form's 3.1(b) (the vendor's
            // "Sales to SEZ – LUT/Bond", "Exports Exempt", …). It stays inside `exempt` (GSTR-9 Table 5 includes 5A /
            // 5B); the filed 3.1(c) subtracts it.
            if (zr is not null && IsZeroRatedRecipient(company, v)) zr.Untaxed += untaxed;
        }

        // 🔴 T2-166 (census 6.12, wave 10, §2X) — A LINKED §34 NOTE OF AN EXEMPT SUPPLY REDUCES 3.1(c).
        // The sweep above `continue`s on every linked note, and the comment there said the note is "projected —
        // signed — by its own table (3.1(a) via ReadCdn)". That is true of its TAX and its TAXED value only:
        // ReadCdn reads InvoiceTaxableValue, which is the posted tax lines' TaxableValue and so 0 for an exempt line.
        // An exempt credit note linked to a sale therefore reduced nothing at all — GSTR-9C 5R −370.35 on a reloaded
        // book (books turnover netted the return; the returns did not). It is netted HERE, off the SAME link walk
        // and filters ReadCdn uses (date, CountsAsOf, registration, the T2-162 inward-original skip) and ReadCdn's
        // own sign (Credit −1, Debit +1), so the exempt half and the taxed half of one note cannot be counted under
        // two different rules. The per-line split is ExemptValueOf, the same one the sweep above uses, so a taxed
        // line is never counted here (it is in ReadCdn) and an exempt line never in ReadCdn. GSTR-1's exempt bucket
        // nets the same notes (Gstr1.BuildTable9B, T2-167), so the two returns still agree.
        // ~~OURS, NOT YET FIXED: a note linked to a PURCHASE is skipped here as it is in ReadCdn — it is the
        // supplier's document. Where the screen posts such a note against a SALES ledger the books still move; that
        // is the posting-side T2-164 class and is recorded in IV-297.~~
        // 🔴 DECIDED, NOT FIXED — wave 15, track ka, IV-439 (T2-166 purchase limb / T2-179). The skip STAYS: a credit
        // note with no Output-tax leg that names a PURCHASE is read as the supplier's document, and a legacy book is
        // kept as posted rather than re-filed by a changed predicate. The books still move where such a note posted
        // to a SALES ledger, so GSTR-9C 5R carries that amount (−37,035 paisa on the T2-166 fixture) as a genuine
        // books-vs-returns difference. It is no longer unexplained: Exception Reports > Credit Notes against Purchases
        // (CreditNotesAgainstPurchases, which calls ExemptValueOf below) lists each such note with its 5R effect, and
        // the screen (T2-164) and the import (IV-438) can no longer create one.
        if (company.CreditDebitNoteLinks.Count == 0) return exempt;
        foreach (var link in company.CreditDebitNoteLinks)
        {
            var v = company.FindVoucher(link.CdnVoucherId);
            if (v is null || v.Date < from) continue;
            var type = company.FindVoucherType(v.TypeId);
            if (type is null || !LedgerBalances.CountsAsOf(v, to, type.BaseType)) continue;
            if (registrationId is { } reg && GstReportSupport.RegistrationOf(v) != reg) continue;
            if (GstReportSupport.IsInwardLinkedCreditDebitNote(company, v)) continue;
            if (GstReportSupport.IsOutwardReverseChargeSupply(company, v)) continue;
            var sign = link.CdnType == CdnType.Credit ? -1m : 1m;
            var untaxed = sign * ExemptValueOf(company, v);
            exempt += untaxed;
            if (zr is not null && IsZeroRatedRecipient(company, v)) zr.Untaxed += untaxed;
        }
        return exempt;
    }

    /// <summary>The exempt/nil/non-GST stock value one outward document carries: its non-taxable stock lines when it
    /// posted any tax (T2-93's mixed invoice, the shared per-line engine predicate — ER-5: an unresolved rate is not an
    /// exemption), else its whole stock value. Unsigned; the caller applies the document's sign.</summary>
    /// <remarks>
    /// <para>🔴 <b>Census 6.12 residual (wave 12, track ha, IV-317) — THE EXEMPT SERVICE LEG.</b> This read STOCK lines
    /// only, so an exempt service (ledger) leg was in GSTR-1's exempt bucket (<c>Gstr1.AccumulateHsn</c> /
    /// <c>AccumulateServiceHsn</c>) but not in 3.1(c), and so not in GSTR-9 Table 5 (Σ 3B): GSTR-9C 5R read the
    /// whole exempt service turnover as a books-vs-returns difference. A document with NO stock lines now adds
    /// its exempt service legs by the SAME two shared definitions GSTR-1 uses (<see cref="Gstr1.ServiceLegs"/>,
    /// <see cref="Gstr1.IsNonTaxableServiceLedger"/>), whether or not it also posted tax — exactly the two
    /// branches GSTR-1 counts them in — so the two returns cannot drift.</para>
    /// </remarks>
    internal static decimal ExemptValueOf(Company company, Voucher v)
    {
        var value = 0m;
        // The same question Gstr1.AccumulateHsn asks (is there a CGST, SGST or IGST leg), so the two returns take one branch.
        if (GstReportSupport.PostedForwardRouting(v) is null)
        {
            value = v.InventoryLinesValue.Amount;
        }
        else
        {
            var valueLedger = GstReportSupport.BucketingValueLedger(company, v);
            foreach (var il in v.InventoryLines)
                if (GstReportSupport.IsNonTaxableStockLine(company, v, valueLedger, il))
                    value += il.Value.Amount;
            // 🔴 T2-222 (wave 19 pa) — A LINE TAXABLE AT 0% BESIDE A TAXED ONE. It posted no tax leg (GstService writes
            // none for a zero amount), so it is in no posted group and InvoiceTaxableValue never counted it in 3.1(a);
            // and IsNonTaxableStockLine is rightly false for it (0% is not exempt), so the line above did not count it
            // either. It was in NO box while GSTR-1 Table 12 (and so GSTR-9 Table 17) filed it at rate 0. A supply
            // taxable at 0% is a nil-rated supply, and the form's box for that is 3.1(c) "Other outward supplies (Nil
            // rated, exempted)" (FORM GSTR-3B, cbic-gst.gov.in Part B forms p.146); the vendor lists "Sales Nil Rated"
            // under 3.1(c). The lines are read off ItemInvoiceTaxSplit — the one split GSTR-1 Table 12, INV-01 and
            // EWB-01 already share — so a line the posted taxable value shows WAS taxed (a master edited to 0% after
            // posting) is not counted twice. IsNonTaxableStockLine is deliberately NOT widened: ten readers ask it
            // "is this line exempt", and the answer for a 0% line is still no.
            foreach (var (_, legValue) in ZeroRatedLegsOf(company, v, valueLedger)) value += legValue;
        }

        if (v.InventoryLines.Count == 0)
            foreach (var (ledger, legValue, _) in Gstr1.ServiceLegs(company, v))
                if (Gstr1.IsNonTaxableServiceLedger(company, v, ledger))
                    value += legValue;
        // T2-210: and beside stock lines, on both kinds of item invoice, as GSTR-1's exempt bucket now counts them.
        foreach (var (_, legValue) in ItemInvoiceTaxSplit.ExemptServiceLegs(company, v)) value += legValue;
        // T2-225 (wave 19 pa): a taxable service supplied to an export or SEZ party with no tax (LUT / bond); and T2-233, a
        // service taxable at 0% to anyone, on a document that posted no tax at all.
        foreach (var (_, legValue) in UntaxedServiceLegs(company, v)) value += legValue;
        return value;
    }

    /// <summary>
    /// <b>T2-222</b> — the parts of an invoice that POSTED tax which are taxable at 0%: on an item invoice its stock lines in
    /// <see cref="ItemInvoiceTaxSplit.Result.ZeroRated"/> and its service ledgers the split rates 0; on an invoice with no
    /// stock (T2-233) the legs <see cref="ItemInvoiceTaxSplit.ZeroRatedLegsWithoutStock"/> finds. Exactly the rows
    /// <c>Gstr1.AccumulateHsn</c> files at rate 0 beside a posted group, so GSTR-9 Table 17 and Tables 4 + 5 foot.
    /// </summary>
    internal static IEnumerable<(object Line, decimal Value)> ZeroRatedLegsOf(Company company, Voucher v, Domain.Ledger? valueLedger)
    {
        var posted = GstReportSupport.ReadPostedRateGroups(v);
        if (v.InventoryLines.Count == 0)
        {
            var natural = Gstr1.NaturalServiceLegSide(company, v);
            foreach (var leg in ItemInvoiceTaxSplit.ZeroRatedLegsWithoutStock(company, v, posted.Sum(g => g.Taxable)))
                if (leg.Side == natural) yield return (leg.Ledger, leg.Value);
            yield break;
        }
        var split = ItemInvoiceTaxSplit.Of(company, v, valueLedger, posted.Select(g => (g.Rate, g.Taxable)).ToList());
        foreach (var il in v.InventoryLines)
            if (split.ZeroRated.Contains(il)) yield return (il, il.Value.Amount);
        foreach (var leg in split.ServiceLegs)
            if (leg.Rate == 0) yield return (leg.Ledger, leg.Value);
    }

    /// <summary>
    /// The TAXABLE service legs that a document which posted no forward tax still has to file. <b>T2-233 (wave 20 qa):</b> a
    /// ledger declared taxable at 0%, whoever the party is — a 0%-only accounting invoice was in no return at all. Declared 0%
    /// only: an 18% ledger posted untaxed on the plain grid is not one. <b>T2-225:</b> every taxable service leg of a document
    /// to an export or SEZ party: a supply under LUT / bond. Before, only an exempt or nil-rated service leg was ever read, so a consulting sale of
    /// 4,444.44 to an SEZ under LUT was in no GSTR-3B box and so in neither GSTR-9 Table 5 nor 5B. Goods so supplied
    /// were already counted (the whole stock value of an untaxed document); this is the service half. Read on the
    /// document's natural value side only, so a deduction (a discount debit on a sale) is never added. Shared with
    /// <c>Gstr1.AccumulateHsn</c>, which files the same legs, so GSTR-9 Table 17 still foots.
    /// </summary>
    internal static IEnumerable<(Domain.Ledger Ledger, decimal Value)> UntaxedServiceLegs(Company company, Voucher v)
    {
        if (GstReportSupport.PostedForwardRouting(v) is not null) yield break;   // it posted tax: not "without payment"
        var zeroRated = IsZeroRatedRecipient(company, v);
        // T2-248 (wave 21 rc; IV-679): or a ledger the posted document shows was not rated when it was posted, whatever
        // the master says today (ItemInvoiceTaxSplit.BoreNoTaxWhenPosted).
        var unrated = ItemInvoiceTaxSplit.BoreNoTaxWhenPosted(company, v);
        bool Files(Domain.Ledger ledger) => !Gstr1.IsNonTaxableServiceLedger(company, v, ledger)
            && (zeroRated || unrated || GstReportSupport.IsTaxableAtZero(company, v, null, ledger));
        if (v.InventoryLines.Count == 0)
        {
            var natural = Gstr1.NaturalServiceLegSide(company, v);
            foreach (var (ledger, legValue, side) in Gstr1.ServiceLegs(company, v))
                if (side == natural && Files(ledger))
                    yield return (ledger, legValue);
        }
        else
        {
            foreach (var (ledger, legValue) in ItemInvoiceTaxSplit.ServiceLedgerLegs(company, v))
                if (Files(ledger))
                    yield return (ledger, legValue);
        }
    }
}
