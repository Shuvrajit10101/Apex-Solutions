using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Reports;

namespace Apex.Ledger.Io;

/// <summary>
/// Deterministic <b>offline-JSON</b> writer for the composition returns CMP-08 and GSTR-4 (Phase 9 slice 3; RQ-16). A
/// pure, framework-agnostic emitter following the determinism of <see cref="CanonicalJson"/>: <see cref="System.Text.Json"/>
/// only, culture-invariant, fixed property order, no clock/RNG. Money is emitted as <b>integer paisa</b> at the boundary
/// (<see cref="MoneyCodec.ToPaisa"/>, ER-10). The government offline-tool envelope carries <c>gstin</c> + <c>fp</c> (the
/// financial period, <c>MMYYYY</c>) + the summary sections.
/// <para>
/// <b>R7 (A14 to confirm):</b> the exact GSTN CMP-08 / GSTR-4 offline-utility JSON schema (field names / nesting /
/// <c>ret_period</c> format, and whether money is rupee-decimal rather than the integer paisa used here per ER-10) was
/// not fully verifiable at build (the published utilities document the worksheet layout, not the raw JSON keys). This
/// is therefore a <b>faithful structured emission</b>, flagged via <c>schemaStatus</c>; the projection <b>records</b>
/// (Cmp08 / Gstr4) are correct regardless — only the JSON envelope is schema-sensitive and may need a field rename pass.
/// </para>
/// </summary>
public static class GstReturnJson
{
    private const string SchemaStatusFlag = "faithful-structured; GSTN offline-tool JSON keys pending A14 confirmation (R7)";

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Serialises the CMP-08 quarterly statement for <c>[from, to]</c> to deterministic offline JSON bytes
    /// (UTF-8, no BOM). Money is integer paisa.</summary>
    public static byte[] Cmp08(Company company, DateOnly from, DateOnly to)
    {
        var r = Reports.Cmp08.Build(company, from, to);
        var dto = new Cmp08Dto
        {
            Gstin = company.Gst?.Gstin,
            Fp = FinancialPeriod(to),
            RetPeriod = $"{from:yyyy-MM-dd}/{to:yyyy-MM-dd}",
            Applicable = r.Applicable,
            SubType = r.SubType?.ToString(),
            CompositionRateBasisPoints = r.RateBasisPoints,
            TurnoverBasePaisa = MoneyCodec.ToPaisa(r.TurnoverBase),
            OutwardTurnoverCgstPaisa = MoneyCodec.ToPaisa(r.OutwardCgst),
            OutwardTurnoverSgstPaisa = MoneyCodec.ToPaisa(r.OutwardSgst),
            InwardRcmCgstPaisa = MoneyCodec.ToPaisa(r.InwardRcmCgst),
            InwardRcmSgstPaisa = MoneyCodec.ToPaisa(r.InwardRcmSgst),
            InwardRcmIgstPaisa = MoneyCodec.ToPaisa(r.InwardRcmIgst),
            InwardRcmCessPaisa = MoneyCodec.ToPaisa(r.InwardRcmCess),
            PayableCgstPaisa = MoneyCodec.ToPaisa(r.PayableCgst),
            PayableSgstPaisa = MoneyCodec.ToPaisa(r.PayableSgst),
            PayableIgstPaisa = MoneyCodec.ToPaisa(r.PayableIgst),
            PayableCessPaisa = MoneyCodec.ToPaisa(r.PayableCess),
            InterestPaisa = MoneyCodec.ToPaisa(r.Interest),
            SchemaStatus = SchemaStatusFlag,
        };
        return Serialize(dto);
    }

    /// <summary>Serialises the GSTR-4 annual return for the FY <c>[fyFrom, fyTo]</c> to deterministic offline JSON bytes
    /// (UTF-8, no BOM). Money is integer paisa.</summary>
    public static byte[] Gstr4(Company company, DateOnly fyFrom, DateOnly fyTo)
    {
        var r = Reports.Gstr4.Build(company, fyFrom, fyTo);
        var dto = new Gstr4Dto
        {
            Gstin = company.Gst?.Gstin,
            Fp = FinancialPeriod(fyTo),
            RetPeriod = $"{fyFrom:yyyy-MM-dd}/{fyTo:yyyy-MM-dd}",
            Applicable = r.Applicable,
            SubType = r.SubType?.ToString(),
            Table5Quarters = r.Quarters.Select(q => new Gstr4QuarterDto
            {
                FromDate = $"{q.From:yyyy-MM-dd}",
                ToDate = $"{q.To:yyyy-MM-dd}",
                OutwardTurnoverTaxPaisa = MoneyCodec.ToPaisa(q.OutwardTurnoverTax),
                InwardRcmTaxPaisa = MoneyCodec.ToPaisa(q.InwardRcmTax),
                PayableCgstPaisa = MoneyCodec.ToPaisa(q.PayableCgst),
                PayableSgstPaisa = MoneyCodec.ToPaisa(q.PayableSgst),
                PayableIgstPaisa = MoneyCodec.ToPaisa(q.PayableIgst),
                PayableCessPaisa = MoneyCodec.ToPaisa(q.PayableCess),
            }).ToList(),
            Table4RegisteredValuePaisa = MoneyCodec.ToPaisa(r.Inward.RegisteredValue),
            Table4ReverseChargeValuePaisa = MoneyCodec.ToPaisa(r.Inward.ReverseChargeValue),
            Table4ReverseChargeTaxPaisa = MoneyCodec.ToPaisa(r.Inward.ReverseChargeTax),
            Table4UnregisteredValuePaisa = MoneyCodec.ToPaisa(r.Inward.UnregisteredValue),
            Table4ImportServiceValuePaisa = MoneyCodec.ToPaisa(r.Inward.ImportServiceValue),
            Table6CompositionRateBasisPoints = r.Annual?.RateBasisPoints ?? 0,
            Table6AnnualCompositionTaxPaisa = MoneyCodec.ToPaisa(r.AnnualCompositionTax),
            Table6AnnualRcmTaxPaisa = MoneyCodec.ToPaisa(r.AnnualRcmTax),
            SchemaStatus = SchemaStatusFlag,
        };
        return Serialize(dto);
    }

    /// <summary>Serialises the GSTR-9 annual return for the FY <c>[fyFrom, fyTo]</c> to deterministic offline JSON bytes
    /// (UTF-8, no BOM). Money is integer paisa (ER-10).
    ///
    /// <para>🔴 <b>T2-123 — <paramref name="registrationId"/> IS NOW THREADED, AND IT IS WHAT MAKES THE TABLE-7
    /// SCOPE FIX VISIBLE ON THE EMITTED BYTES.</b> <c>Gstr9.ReadTable7</c> folded EVERY registration's ITC
    /// reversals into whichever registration's annual return was built (see its own note); the figure lands here as
    /// <c>tbl7_*</c>. Unscoped, this writer also hit <c>EnsureRegistrationScoped</c>'s refusal on a
    /// multi-registration company — one of the six reachability failures T2-119 (ii) filed rather than fixed — so
    /// the payload could not be emitted at all. The envelope's <c>gstin</c> is resolved through
    /// <c>GstConfig.FindRegistration</c> for the same reason GSTR-1's is: emitting a branch's figures under the
    /// primary's GSTIN would be a worse artefact than refusing. <c>null</c> ⇒ the company's only registration, so a
    /// single-registration book is byte-identical (ER-13).</para>
    ///
    /// <para>⚠️ <b>WHAT IS STILL COMPANY-WIDE INSIDE THIS PAYLOAD, STATED SO THE SCOPING IS NOT OVER-READ:</b>
    /// <c>tbl8_a</c> (GSTR-2B snapshots) and the two <c>tbl9</c> paid figures (PMT-06 challans / Rule-88A set-off
    /// lines) are NOT registration-scoped — the first cannot be without a schema change and the latter two are the
    /// cash / credit pools census 6.23 records as deliberately company-wide. This payload is therefore scoped on its
    /// supply, ITC and reversal tables and pooled on its 8A/9 tables; it is not a per-registration artefact
    /// end to end, and no portal-schema conformance is claimed for it.</para>
    /// </summary>
    public static byte[] Gstr9(Company company, DateOnly fyFrom, DateOnly fyTo, Guid? registrationId = null)
    {
        var r = Reports.Gstr9.Build(company, fyFrom, fyTo, registrationId);
        var dto = new Gstr9Dto
        {
            Gstin = company.Gst?.FindRegistration(registrationId)?.Gstin ?? company.Gst?.Gstin,
            Fp = FinancialPeriod(fyTo),
            RetPeriod = $"{fyFrom:yyyy-MM-dd}/{fyTo:yyyy-MM-dd}",
            Applicable = r.Applicable,
            Tbl4Cgst = MoneyCodec.ToPaisa(r.Table4Cgst),
            Tbl4Sgst = MoneyCodec.ToPaisa(r.Table4Sgst),
            Tbl4Igst = MoneyCodec.ToPaisa(r.Table4Igst),
            Tbl4Cess = MoneyCodec.ToPaisa(r.Table4Cess),
            Tbl4RcmCgst = MoneyCodec.ToPaisa(r.Table4RcmCgst),
            Tbl4RcmSgst = MoneyCodec.ToPaisa(r.Table4RcmSgst),
            Tbl4RcmIgst = MoneyCodec.ToPaisa(r.Table4RcmIgst),
            Tbl4RcmCess = MoneyCodec.ToPaisa(r.Table4RcmCess),
            Tbl4TaxableValue = MoneyCodec.ToPaisa(r.Table4TaxableValue),
            Tbl4TotalTax = MoneyCodec.ToPaisa(r.Table4TotalTax),
            Tbl4FValue = MoneyCodec.ToPaisa(r.Table4FAdvanceValue),
            Tbl4FCgst = MoneyCodec.ToPaisa(r.Table4FCgst),
            Tbl4FSgst = MoneyCodec.ToPaisa(r.Table4FSgst),
            Tbl4FIgst = MoneyCodec.ToPaisa(r.Table4FIgst),
            Tbl5Exempt = MoneyCodec.ToPaisa(r.Table5ExemptNilNonGst),
            Tbl5CRcm = MoneyCodec.ToPaisa(r.Table5CRcmOutwardValue),
            Tbl5HCredit = MoneyCodec.ToPaisa(r.Table5HCreditNotes),
            Tbl5IDebit = MoneyCodec.ToPaisa(r.Table5IDebitNotes),
            Tbl5NTurnover = MoneyCodec.ToPaisa(r.Table5NTurnover),
            Tbl4DValue = MoneyCodec.ToPaisa(r.Table4DSezValue),
            Tbl4DIgst = MoneyCodec.ToPaisa(r.Table4DSezIgst),
            Tbl4EValue = MoneyCodec.ToPaisa(r.Table4EDeemedExportValue),
            Tbl4ECgst = MoneyCodec.ToPaisa(r.Table4EDeemedExportCgst),
            Tbl4ESgst = MoneyCodec.ToPaisa(r.Table4EDeemedExportSgst),
            Tbl4EIgst = MoneyCodec.ToPaisa(r.Table4EDeemedExportIgst),
            Tbl5BValue = MoneyCodec.ToPaisa(r.Table5BSezValue),
            Tbl6EIgst = MoneyCodec.ToPaisa(r.Table6EImportOfGoodsIgst),
            Tbl6Cgst = MoneyCodec.ToPaisa(r.Table6Cgst),
            Tbl6Sgst = MoneyCodec.ToPaisa(r.Table6Sgst),
            Tbl6Igst = MoneyCodec.ToPaisa(r.Table6Igst),
            Tbl6Cess = MoneyCodec.ToPaisa(r.Table6Cess),
            Tbl6ItcAvailed = MoneyCodec.ToPaisa(r.Table6ItcAvailed),
            Tbl6HReclaimed = MoneyCodec.ToPaisa(r.Table6HReclaimed),
            Tbl7Rule37 = MoneyCodec.ToPaisa(r.Table7Rule37),
            Tbl7Rule39 = MoneyCodec.ToPaisa(r.Table7Rule39),
            Tbl7Rule42 = MoneyCodec.ToPaisa(r.Table7Rule42),
            Tbl7Rule43 = MoneyCodec.ToPaisa(r.Table7Rule43),
            Tbl7Section17_5 = MoneyCodec.ToPaisa(r.Table7Section17_5),
            Tbl7Other = MoneyCodec.ToPaisa(r.Table7Other),
            Tbl7Cess = MoneyCodec.ToPaisa(r.Table7Cess),
            Tbl7ItcReversed = MoneyCodec.ToPaisa(r.Table7ItcReversed),
            Tbl8A = MoneyCodec.ToPaisa(r.Table8A),
            Tbl8B = MoneyCodec.ToPaisa(r.Table8B),
            Tbl8D = MoneyCodec.ToPaisa(r.Table8D),
            Tbl9PaidThroughItc = MoneyCodec.ToPaisa(r.Table9PaidThroughItc),
            Tbl9PaidInCash = MoneyCodec.ToPaisa(r.Table9PaidInCash),
            Tbl17Hsn = r.Table17Hsn.Select(h => new Gstr9HsnDto
            {
                HsnSac = h.HsnSac,
                TaxableValuePaisa = MoneyCodec.ToPaisa(h.TaxableValue),
                CgstPaisa = MoneyCodec.ToPaisa(h.Cgst),
                SgstPaisa = MoneyCodec.ToPaisa(h.Sgst),
                IgstPaisa = MoneyCodec.ToPaisa(h.Igst),
                CessPaisa = MoneyCodec.ToPaisa(h.Cess),
            }).ToList(),
            // Census 6.12 — Table 18, the inward HSN summary, in the same row shape as Table 17.
            Tbl18Hsn = r.Table18InwardHsn.Select(h => new Gstr9HsnDto
            {
                HsnSac = h.HsnSac,
                TaxableValuePaisa = MoneyCodec.ToPaisa(h.TaxableValue),
                CgstPaisa = MoneyCodec.ToPaisa(h.Cgst),
                SgstPaisa = MoneyCodec.ToPaisa(h.Sgst),
                IgstPaisa = MoneyCodec.ToPaisa(h.Igst),
                CessPaisa = MoneyCodec.ToPaisa(h.Cess),
            }).ToList(),
            SchemaStatus = SchemaStatusFlag,
        };
        return Serialize(dto);
    }

    /// <summary>Serialises the GSTR-9A composition annual return for the FY <c>[fyFrom, fyTo]</c> to deterministic offline
    /// JSON bytes (UTF-8, no BOM). Money is integer paisa (ER-10).</summary>
    public static byte[] Gstr9a(Company company, DateOnly fyFrom, DateOnly fyTo)
    {
        var r = Reports.Gstr9a.Build(company, fyFrom, fyTo);
        var dto = new Gstr9aDto
        {
            Gstin = company.Gst?.Gstin,
            Fp = FinancialPeriod(fyTo),
            RetPeriod = $"{fyFrom:yyyy-MM-dd}/{fyTo:yyyy-MM-dd}",
            Applicable = r.Applicable,
            TotalTurnoverPaisa = MoneyCodec.ToPaisa(r.TotalTurnover),
            TaxableTurnoverPaisa = MoneyCodec.ToPaisa(r.TaxableTurnover),
            TaxPaidCgstPaisa = MoneyCodec.ToPaisa(r.TaxPaidCgst),
            TaxPaidSgstPaisa = MoneyCodec.ToPaisa(r.TaxPaidSgst),
            CompositionTaxPaidPaisa = MoneyCodec.ToPaisa(r.CompositionTaxPaid),
            RcmInwardTaxPaisa = MoneyCodec.ToPaisa(r.RcmInwardTax),
            LateFeePaisa = MoneyCodec.ToPaisa(r.LateFee),
            SchemaStatus = SchemaStatusFlag,
        };
        return Serialize(dto);
    }

    /// <summary>Serialises the GSTR-9C reconciliation statement for the FY <c>[fyFrom, fyTo]</c> to deterministic offline
    /// JSON bytes (UTF-8, no BOM). Money is integer paisa (ER-10). The unreconciled-difference lines are emitted verbatim
    /// (never forced to zero).</summary>
    public static byte[] Gstr9c(Company company, DateOnly fyFrom, DateOnly fyTo)
    {
        var r = Reports.Gstr9c.Build(company, fyFrom, fyTo);
        var dto = new Gstr9cDto
        {
            Gstin = company.Gst?.Gstin,
            Fp = FinancialPeriod(fyTo),
            RetPeriod = $"{fyFrom:yyyy-MM-dd}/{fyTo:yyyy-MM-dd}",
            Applicable = r.Applicable,
            Tbl5ABooksTurnoverPaisa = MoneyCodec.ToPaisa(r.Table5ABooksTurnover),
            Tbl5QReturnTurnoverPaisa = MoneyCodec.ToPaisa(r.Table5QReturnTurnover),
            Tbl5CAdvancesEndPaisa = MoneyCodec.ToPaisa(r.Table5CUnadjustedAdvancesEnd),
            Tbl5IAdvancesBeginningPaisa = MoneyCodec.ToPaisa(r.Table5IUnadjustedAdvancesBeginning),
            Tbl5RUnreconciledTurnoverPaisa = MoneyCodec.ToPaisa(r.Table5RUnreconciledTurnover),
            Tbl9TaxPerReturnPaisa = MoneyCodec.ToPaisa(r.Table9TaxPerReturn),
            Tbl9TaxPerBooksPaisa = MoneyCodec.ToPaisa(r.Table9TaxPerBooks),
            Tbl11UnreconciledTaxPaisa = MoneyCodec.ToPaisa(r.Table11UnreconciledTax),
            Tbl12ABooksItcPaisa = MoneyCodec.ToPaisa(r.Table12ABooksItc),
            Tbl12EReturnItcPaisa = MoneyCodec.ToPaisa(r.Table12EReturnItc),
            Tbl12FUnreconciledItcPaisa = MoneyCodec.ToPaisa(r.Table12FUnreconciledItc),
            SchemaStatus = SchemaStatusFlag,
        };
        return Serialize(dto);
    }

    /// <summary>
    /// Serialises <b>FORM GSTR-6</b> — the Input Service Distributor's monthly return (census row 6.24) — for the
    /// month <c>[from, to]</c> and the ISD registration <paramref name="isdRegistrationId"/>, to deterministic
    /// offline JSON bytes (UTF-8, no BOM). Money is integer paisa (ER-10).
    ///
    /// <para>The envelope is this class's house shape (<c>gstin</c> / <c>fp</c> / <c>ret_period</c>) and carries the
    /// same <c>schemaStatus</c> flag as every other writer here: the GSTN offline-utility key names for GSTR-6 are
    /// not published unauthenticated, so this is a <b>faithful structured emission</b> and is not claimed to be
    /// portal-accepted. What IS locked by test is the arithmetic, which comes straight off the pure
    /// <see cref="Reports.Gstr6"/> projection.</para>
    ///
    /// <para>🔴 <b><c>undistributed_credit_paisa</c> AND <c>diagnostics</c> ARE EMITTED ON PURPOSE.</b> Rule 39(1)(b)
    /// caps the distribution at the credit available, and this report's own footing check is
    /// received − distributed. A GSTR-6 whose distribution does not foot is the single defect that would put wrong
    /// money on a filed return, so the gap travels WITH the file rather than living only on a screen the filer may
    /// not have open — together with the reasons, which include any reverse-charge credit withheld under §20(2).
    /// A consumer that wants only the distribution can ignore both keys; one that silently drops them is discarding
    /// the evidence that the file is short.</para>
    /// </summary>
    public static byte[] Gstr6(Company company, DateOnly from, DateOnly to, Guid isdRegistrationId)
    {
        var r = Reports.Gstr6.Build(company, from, to, isdRegistrationId);
        var dto = new Gstr6Dto
        {
            Gstin = r.IsdGstin,
            Fp = FinancialPeriod(to),
            RetPeriod = $"{from:yyyy-MM-dd}/{to:yyyy-MM-dd}",
            DueDate = r.DueDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            IsdName = r.IsdName,
            IsdStateCode = r.IsdStateCode,
            RelevantPeriodFrom = r.RelevantPeriodFrom.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            RelevantPeriodTo = r.RelevantPeriodTo.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            RelevantPeriodBasis = r.RelevantPeriodBasis,
            Tbl3ReceivedCamtPaisa = MoneyCodec.ToPaisa(r.ReceivedCgst),
            Tbl3ReceivedSamtPaisa = MoneyCodec.ToPaisa(r.ReceivedSgst),
            Tbl3ReceivedIamtPaisa = MoneyCodec.ToPaisa(r.ReceivedIgst),
            Tbl3ReceivedCsamtPaisa = MoneyCodec.ToPaisa(r.ReceivedCess),
            EligibleCreditPaisa = MoneyCodec.ToPaisa(r.EligibleCredit),
            IneligibleCreditPaisa = MoneyCodec.ToPaisa(r.IneligibleCredit),
            TotalReceivedPaisa = MoneyCodec.ToPaisa(r.TotalReceived),
            TotalDistributedPaisa = MoneyCodec.ToPaisa(r.TotalDistributed),
            UndistributedCreditPaisa = MoneyCodec.ToPaisa(r.UndistributedCredit),
            Tbl5And8Distribution = r.Distribution.Select(d => new Gstr6DistributionDto
            {
                Gstin = d.Gstin,
                Name = d.Name,
                StateCode = d.StateCode,
                Eligible = d.IsEligible,
                CamtPaisa = MoneyCodec.ToPaisa(d.Cgst),
                SamtPaisa = MoneyCodec.ToPaisa(d.Sgst),
                IamtPaisa = MoneyCodec.ToPaisa(d.Igst),
                CsamtPaisa = MoneyCodec.ToPaisa(d.Cess),
            }).ToList(),
            Diagnostics = r.Diagnostics.ToList(),
            SchemaStatus = SchemaStatusFlag,
        };
        return Serialize(dto);
    }

    // ==================================================================================================================
    //  GSTR-1 (outward supplies) and GSTR-3B (summary return) — W2-06 slice (a); census row 6.10 / T1-11.
    //
    //  🔴 R7 / RULING 9 — THESE TWO EMITTERS ARE A DOCUMENTED DIVERGENCE, LABELLED AS OURS.
    //  The GSTN upload-payload schema for GSTR-1 and GSTR-3B is published only behind the AUTHENTICATED GST developer
    //  portal (developer.gst.gov.in/apiportal/taxpayer/returns → "GSTR1 — Save GSTR1 data" → Request Payload). No
    //  unauthenticated CBIC/GSTN source states the key names or their types, so — exactly as for the five writers
    //  above — these follow THIS CLASS'S OWN house convention (integer-paisa money keys under ER-10, the
    //  gstin/fp/ret_period envelope) and carry the same schemaStatus flag. They are NOT claimed to be portal-accepted
    //  and may never be recorded as corpus- or source-verified. What IS locked by test is the arithmetic: every figure
    //  is read straight off the pure Gstr1 / Gstr3b projections, which read the posted GstLineTax and never recompute.
    // ==================================================================================================================

    /// <summary>Serialises the <b>GSTR-1</b> outward-supplies return for <c>[from, to]</c> to deterministic offline JSON
    /// bytes (UTF-8, no BOM). Money is integer paisa (ER-10). Sections: B2B invoices (Table 4A), exports (6A) and SEZ
    /// supplies (6B) when there are any, rate-wise B2C, §34 credit/debit notes (Table 9B), advances received/adjusted (Tables 11A/11B) and the HSN summary (Table 12).
    ///
    /// <para>🔴 <b>T2-119 (ii) — IT IS FILED FOR ONE REGISTRATION (census 6.23), AND <c>gstin</c> NAMES THAT ONE.</b>
    /// <paramref name="registrationId"/> is threaded into <c>Gstr1.Build</c> so the payload carries that
    /// registration's supplies and §34 notes and nothing else, and the envelope's <c>gstin</c> is resolved through
    /// <c>GstConfig.FindRegistration</c> rather than hard-coded to the primary — emitting a second registration's
    /// figures under the primary's GSTIN would be a worse artefact than the one this replaces. <c>null</c> ⇒ the
    /// company's only registration, so a single-registration book is byte-identical (ER-13).</para>
    ///
    /// <para><b>Vendor-attested (R7, opened by content):</b> "<i>If you have multiple registrations, select the
    /// required GST Registration</i>" — <c>help.tallysolutions.com/upload-gstr-1/</c>, on preparing GSTR-1 for
    /// upload.</para>
    ///
    /// <para>⚠️ <b>REPORTED, NOT FIXED HERE: THE OTHER SIX WRITERS IN THIS CLASS STILL TAKE NO REGISTRATION</b>
    /// (<c>Gstr3b</c>, <c>Gstr9</c>, <c>Gstr9c</c>, <c>Cmp08</c>, <c>Gstr4</c>, <c>Gstr9a</c>), so on a
    /// multi-registration company each one throws <c>EnsureRegistrationScoped</c>'s refusal rather than emitting.
    /// That is a reachability failure, not wrong money, and it is filed rather than swept into this slice.</para>
    /// </summary>
    public static byte[] Gstr1(Company company, DateOnly from, DateOnly to, Guid? registrationId = null)
    {
        var r = Reports.Gstr1.Build(company, from, to, registrationId);
        var dto = new Gstr1Dto
        {
            Gstin = company.Gst?.FindRegistration(registrationId)?.Gstin ?? company.Gst?.Gstin,
            Fp = FinancialPeriod(to),
            RetPeriod = $"{from:yyyy-MM-dd}/{to:yyyy-MM-dd}",
            B2B = r.Table4A.Select(b => new Gstr1B2BDto
            {
                Ctin = b.PartyGstin,
                PartyName = b.PartyName,
                Inum = b.InvoiceNumber,
                Idt = $"{b.InvoiceDate:yyyy-MM-dd}",
                Pos = b.PlaceOfSupplyStateCode,
                TxvalPaisa = MoneyCodec.ToPaisa(b.TaxableValue),
                CamtPaisa = MoneyCodec.ToPaisa(b.Cgst),
                SamtPaisa = MoneyCodec.ToPaisa(b.Sgst),
                IamtPaisa = MoneyCodec.ToPaisa(b.Igst),
                Irn = b.Irn,
            }).ToList(),
            B2Cs = r.B2C.Select(b => new Gstr1B2CsDto
            {
                RateBasisPoints = b.RateBasisPoints,
                TxvalPaisa = MoneyCodec.ToPaisa(b.TaxableValue),
                CamtPaisa = MoneyCodec.ToPaisa(b.Cgst),
                SamtPaisa = MoneyCodec.ToPaisa(b.Sgst),
                IamtPaisa = MoneyCodec.ToPaisa(b.Igst),
            }).ToList(),
            Tbl6A = ZeroRatedRows(r.Table6A),
            Tbl6B = ZeroRatedRows(r.Table6B),
            Cdnr = r.Table9B.Select(n => new Gstr1CdnrDto
            {
                Ntty = n.NoteType.ToString(),
                OriginalInum = n.OriginalInvoiceNumber,
                OriginalIdt = n.OriginalInvoiceDate is { } d ? $"{d:yyyy-MM-dd}" : null,
                Ndt = $"{n.NoteDate:yyyy-MM-dd}",
                Pos = n.PlaceOfSupplyStateCode,
                TxvalPaisa = MoneyCodec.ToPaisa(n.TaxableValue),
                CamtPaisa = MoneyCodec.ToPaisa(n.Cgst),
                SamtPaisa = MoneyCodec.ToPaisa(n.Sgst),
                IamtPaisa = MoneyCodec.ToPaisa(n.Igst),
                Rsn = n.ReasonCode,
            }).ToList(),
            At = r.Table11A.Select(a => new Gstr1AdvanceDto
            {
                RateBasisPoints = a.RateBasisPoints,
                InterState = a.InterState,
                AdvancePaisa = MoneyCodec.ToPaisa(a.AdvanceReceived),
                CamtPaisa = MoneyCodec.ToPaisa(a.Cgst),
                SamtPaisa = MoneyCodec.ToPaisa(a.Sgst),
                IamtPaisa = MoneyCodec.ToPaisa(a.Igst),
            }).ToList(),
            Atadj = r.Table11B.Select(a => new Gstr1AdvanceDto
            {
                RateBasisPoints = a.RateBasisPoints,
                InterState = a.InterState,
                AdvancePaisa = MoneyCodec.ToPaisa(a.AdvanceAdjusted),
                CamtPaisa = MoneyCodec.ToPaisa(a.Cgst),
                SamtPaisa = MoneyCodec.ToPaisa(a.Sgst),
                IamtPaisa = MoneyCodec.ToPaisa(a.Igst),
            }).ToList(),
            Hsn = r.HsnSummary.Select(h => new Gstr1HsnDto
            {
                HsnSac = h.HsnSac,
                Description = h.Description,
                Uqc = h.Uqc,
                Quantity = h.Quantity,
                TotvalPaisa = MoneyCodec.ToPaisa(h.TotalValue),
                TxvalPaisa = MoneyCodec.ToPaisa(h.TaxableValue),
                CamtPaisa = MoneyCodec.ToPaisa(h.Cgst),
                SamtPaisa = MoneyCodec.ToPaisa(h.Sgst),
                IamtPaisa = MoneyCodec.ToPaisa(h.Igst),
                CsamtPaisa = MoneyCodec.ToPaisa(h.Cess),
            }).ToList(),
            NilExemptNonGstPaisa = MoneyCodec.ToPaisa(r.ExemptNilNonGstValue),
            Rcm4BOutwardValuePaisa = MoneyCodec.ToPaisa(r.Rcm4BOutwardValue),
            TotalCgstPaisa = MoneyCodec.ToPaisa(r.TotalCgst),
            TotalSgstPaisa = MoneyCodec.ToPaisa(r.TotalSgst),
            TotalIgstPaisa = MoneyCodec.ToPaisa(r.TotalIgst),
            SchemaStatus = SchemaStatusFlag,
        };
        return Serialize(dto);
    }

    /// <summary>T2-239 — the rows of Table 6A or 6B, or <c>null</c> (no key at all) when there are none, so a book without
    /// such a supply emits the bytes it always did.</summary>
    private static List<Gstr1ZeroRatedDto>? ZeroRatedRows(IReadOnlyList<Reports.Gstr1ZeroRatedRow> rows) =>
        rows.Count == 0 ? null : rows.Select(z => new Gstr1ZeroRatedDto
        {
            Ctin = z.PartyGstin,
            PartyName = z.PartyName,
            Inum = z.InvoiceNumber,
            Idt = $"{z.InvoiceDate:yyyy-MM-dd}",
            ValPaisa = MoneyCodec.ToPaisa(z.InvoiceValue),
            Pos = z.PlaceOfSupplyStateCode,
            WithPayment = z.WithPayment,
            RateBasisPoints = z.RateBasisPoints,
            TxvalPaisa = MoneyCodec.ToPaisa(z.TaxableValue),
            IamtPaisa = MoneyCodec.ToPaisa(z.Igst),
            CsamtPaisa = MoneyCodec.ToPaisa(z.Cess),
        }).ToList();

    /// <summary>Serialises the <b>GSTR-3B</b> summary return for <c>[from, to]</c> to deterministic offline JSON bytes
    /// (UTF-8, no BOM). Money is integer paisa (ER-10). Every figure is emitted <b>verbatim from the engine</b> — no
    /// arithmetic is invented here, and a negative net head (a carried-forward credit, DP-9) is emitted as it stands
    /// rather than floored to zero.</summary>
    /// <para>🔴 <b>REGISTRATION SCOPE (T2-119 (ii) / census 6.23).</b> This writer took no
    /// <paramref name="registrationId"/>, while the on-screen projection beside it (<c>ProjectGstr3b</c>) already
    /// took one — so on a multi-registration book the preview rendered the SELECTED registration and the export
    /// threw <c>EnsureRegistrationScoped</c>'s refusal instead of emitting. Scoped here because this slice touches
    /// the call site; FOUR offline writers still take none (Gstr9c, Cmp08, Gstr4, Gstr9a).</para>
    public static byte[] Gstr3b(Company company, DateOnly from, DateOnly to, Guid? registrationId = null)
    {
        var r = Reports.Gstr3b.Build(company, from, to, registrationId);
        var dto = new Gstr3bDto
        {
            // T2-209 sweep: a branch's GSTR-3B carried the first registration's GSTIN over the branch's own figures.
            Gstin = company.Gst?.FindRegistration(registrationId)?.Gstin ?? company.Gst?.Gstin,
            Fp = FinancialPeriod(to),
            RetPeriod = $"{from:yyyy-MM-dd}/{to:yyyy-MM-dd}",

            // Wave 19 pa (T2-224 / T2-225): the FORM's cut — 3.1(a) carries the net advances and not the zero-rated
            // supplies, 3.1(b) carries those, 3.1(c) the untaxed supplies other than zero-rated (Gstr3b.Filed31*).
            Tbl3_1aTxvalPaisa = MoneyCodec.ToPaisa(r.Filed31aTaxableValue),
            Tbl3_1aCamtPaisa = MoneyCodec.ToPaisa(r.Filed31aCgst),
            Tbl3_1aSamtPaisa = MoneyCodec.ToPaisa(r.Filed31aSgst),
            Tbl3_1aIamtPaisa = MoneyCodec.ToPaisa(r.Filed31aIgst),
            Tbl3_1bTxvalPaisa = MoneyCodec.ToPaisa(r.Filed31bTaxableValue),
            Tbl3_1bIamtPaisa = MoneyCodec.ToPaisa(r.Filed31bIgst),   // T2-239: with the export / SEZ advances
            Tbl3_1cNilExemptNonGstPaisa = MoneyCodec.ToPaisa(r.Filed31cValue),
            Tbl3_1dRcmCamtPaisa = MoneyCodec.ToPaisa(r.RcmOutwardCgst),
            Tbl3_1dRcmSamtPaisa = MoneyCodec.ToPaisa(r.RcmOutwardSgst),
            Tbl3_1dRcmIamtPaisa = MoneyCodec.ToPaisa(r.RcmOutwardIgst),
            Tbl3_1dRcmCsamtPaisa = MoneyCodec.ToPaisa(r.RcmOutwardCess),

            Tbl4a1ImportGoodsIamtPaisa = MoneyCodec.ToPaisa(r.Itc4A1ImportOfGoodsIgst),   // T2-230 (1)
            Tbl4a2ImportServicesIamtPaisa = MoneyCodec.ToPaisa(r.RcmItcImportIgst),
            Tbl4a3RcmOtherCamtPaisa = MoneyCodec.ToPaisa(r.RcmItcOtherCgst),
            Tbl4a3RcmOtherSamtPaisa = MoneyCodec.ToPaisa(r.RcmItcOtherSgst),
            Tbl4a3RcmOtherIamtPaisa = MoneyCodec.ToPaisa(r.RcmItcOtherIgst),
            Tbl4a3RcmOtherCsamtPaisa = MoneyCodec.ToPaisa(r.RcmItcOtherCess),
            Tbl4a4IsdCamtPaisa = MoneyCodec.ToPaisa(r.Itc4A4IsdCgst),
            Tbl4a4IsdSamtPaisa = MoneyCodec.ToPaisa(r.Itc4A4IsdSgst),
            Tbl4a4IsdIamtPaisa = MoneyCodec.ToPaisa(r.Itc4A4IsdIgst),
            Tbl4a4IsdCsamtPaisa = MoneyCodec.ToPaisa(r.Itc4A4IsdCess),
            // 🔴 THE RECLAIM BELONGS INSIDE 4(A)(5) AND THE FILED BYTES WERE OMITTING IT. The screen renders
            // Gstr3b.ItcReportedAllOther* (= Itc* + ItcReclaimed4D1*) under this caption; this writer rendered the
            // bare Itc*, so an operator who reclaimed a Rule-37 reversal saw the credit on screen and FILED a
            // 4(A)(5) short by exactly the reclaimed amount. Same class as the 4(A)(4) omission fixed above.
            // CBIC Circular No. 170/02/2022-GST (cbic-gst.gov.in), para 4.3(C), read by content: "Such ITC may be
            // reclaimed in Table 4(A)(5) on fulfilment of necessary conditions. Further, all such reclaimed ITC
            // shall also be shown in Table 4(D)(1)." It is reported TWICE on purpose — hence tbl4d1_* stays as it is.
            Tbl4a5CamtPaisa = MoneyCodec.ToPaisa(r.ItcReportedAllOtherCgst),
            Tbl4a5SamtPaisa = MoneyCodec.ToPaisa(r.ItcReportedAllOtherSgst),
            Tbl4a5IamtPaisa = MoneyCodec.ToPaisa(r.ItcReportedAllOtherIgst),

            Tbl4b1CamtPaisa = MoneyCodec.ToPaisa(r.ItcReversed4B1Cgst),
            Tbl4b1SamtPaisa = MoneyCodec.ToPaisa(r.ItcReversed4B1Sgst),
            Tbl4b1IamtPaisa = MoneyCodec.ToPaisa(r.ItcReversed4B1Igst),
            Tbl4b1CsamtPaisa = MoneyCodec.ToPaisa(r.ItcReversed4B1Cess),
            Tbl4b2CamtPaisa = MoneyCodec.ToPaisa(r.ItcReversed4B2Cgst),
            Tbl4b2SamtPaisa = MoneyCodec.ToPaisa(r.ItcReversed4B2Sgst),
            Tbl4b2IamtPaisa = MoneyCodec.ToPaisa(r.ItcReversed4B2Igst),
            Tbl4b2CsamtPaisa = MoneyCodec.ToPaisa(r.ItcReversed4B2Cess),
            Tbl4d1CamtPaisa = MoneyCodec.ToPaisa(r.ItcReclaimed4D1Cgst),
            Tbl4d1SamtPaisa = MoneyCodec.ToPaisa(r.ItcReclaimed4D1Sgst),
            Tbl4d1IamtPaisa = MoneyCodec.ToPaisa(r.ItcReclaimed4D1Igst),
            Tbl4d1CsamtPaisa = MoneyCodec.ToPaisa(r.ItcReclaimed4D1Cess),

            Tbl4cNetItcCamtPaisa = MoneyCodec.ToPaisa(r.NetItcAvailableCgst),
            Tbl4cNetItcSamtPaisa = MoneyCodec.ToPaisa(r.NetItcAvailableSgst),
            Tbl4cNetItcIamtPaisa = MoneyCodec.ToPaisa(r.NetItcAvailableIgst),
            SchemaStatus = SchemaStatusFlag,
        };
        return Serialize(dto);
    }

    /// <summary>The financial period as the government <c>MMYYYY</c> string (CMP-08 quarter's end month, GSTR-4 FY-end
    /// month), invariant-culture.</summary>
    private static string FinancialPeriod(DateOnly period) =>
        period.Month.ToString("D2", System.Globalization.CultureInfo.InvariantCulture)
        + period.Year.ToString("D4", System.Globalization.CultureInfo.InvariantCulture);

    private static byte[] Serialize(object dto)
    {
        var json = JsonSerializer.Serialize(dto, dto.GetType(), Options);
        return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(json);
    }

    private sealed record Cmp08Dto
    {
        [JsonPropertyName("gstin")] public string? Gstin { get; init; }
        [JsonPropertyName("fp")] public required string Fp { get; init; }
        [JsonPropertyName("ret_period")] public required string RetPeriod { get; init; }
        [JsonPropertyName("applicable")] public bool Applicable { get; init; }
        [JsonPropertyName("comp_sub_type")] public string? SubType { get; init; }
        [JsonPropertyName("comp_rate_bp")] public int CompositionRateBasisPoints { get; init; }
        [JsonPropertyName("turnover_base_paisa")] public long TurnoverBasePaisa { get; init; }
        [JsonPropertyName("tbl3i_out_cgst_paisa")] public long OutwardTurnoverCgstPaisa { get; init; }
        [JsonPropertyName("tbl3i_out_sgst_paisa")] public long OutwardTurnoverSgstPaisa { get; init; }
        [JsonPropertyName("tbl3ii_rcm_cgst_paisa")] public long InwardRcmCgstPaisa { get; init; }
        [JsonPropertyName("tbl3ii_rcm_sgst_paisa")] public long InwardRcmSgstPaisa { get; init; }
        [JsonPropertyName("tbl3ii_rcm_igst_paisa")] public long InwardRcmIgstPaisa { get; init; }
        [JsonPropertyName("tbl3ii_rcm_cess_paisa")] public long InwardRcmCessPaisa { get; init; }
        [JsonPropertyName("tbl3iii_pay_cgst_paisa")] public long PayableCgstPaisa { get; init; }
        [JsonPropertyName("tbl3iii_pay_sgst_paisa")] public long PayableSgstPaisa { get; init; }
        [JsonPropertyName("tbl3iii_pay_igst_paisa")] public long PayableIgstPaisa { get; init; }
        [JsonPropertyName("tbl3iii_pay_cess_paisa")] public long PayableCessPaisa { get; init; }
        [JsonPropertyName("tbl3iv_interest_paisa")] public long InterestPaisa { get; init; }
        [JsonPropertyName("schemaStatus")] public required string SchemaStatus { get; init; }
    }

    private sealed record Gstr4QuarterDto
    {
        [JsonPropertyName("from")] public required string FromDate { get; init; }
        [JsonPropertyName("to")] public required string ToDate { get; init; }
        [JsonPropertyName("out_turnover_tax_paisa")] public long OutwardTurnoverTaxPaisa { get; init; }
        [JsonPropertyName("inward_rcm_tax_paisa")] public long InwardRcmTaxPaisa { get; init; }
        [JsonPropertyName("pay_cgst_paisa")] public long PayableCgstPaisa { get; init; }
        [JsonPropertyName("pay_sgst_paisa")] public long PayableSgstPaisa { get; init; }
        [JsonPropertyName("pay_igst_paisa")] public long PayableIgstPaisa { get; init; }
        [JsonPropertyName("pay_cess_paisa")] public long PayableCessPaisa { get; init; }
    }

    private sealed record Gstr4Dto
    {
        [JsonPropertyName("gstin")] public string? Gstin { get; init; }
        [JsonPropertyName("fp")] public required string Fp { get; init; }
        [JsonPropertyName("ret_period")] public required string RetPeriod { get; init; }
        [JsonPropertyName("applicable")] public bool Applicable { get; init; }
        [JsonPropertyName("comp_sub_type")] public string? SubType { get; init; }
        [JsonPropertyName("tbl5_quarters")] public required IReadOnlyList<Gstr4QuarterDto> Table5Quarters { get; init; }
        [JsonPropertyName("tbl4a_registered_value_paisa")] public long Table4RegisteredValuePaisa { get; init; }
        [JsonPropertyName("tbl4b_rc_value_paisa")] public long Table4ReverseChargeValuePaisa { get; init; }
        [JsonPropertyName("tbl4b_rc_tax_paisa")] public long Table4ReverseChargeTaxPaisa { get; init; }
        [JsonPropertyName("tbl4c_urp_value_paisa")] public long Table4UnregisteredValuePaisa { get; init; }
        [JsonPropertyName("tbl4d_imps_value_paisa")] public long Table4ImportServiceValuePaisa { get; init; }
        [JsonPropertyName("tbl6_comp_rate_bp")] public int Table6CompositionRateBasisPoints { get; init; }
        [JsonPropertyName("tbl6_annual_comp_tax_paisa")] public long Table6AnnualCompositionTaxPaisa { get; init; }
        [JsonPropertyName("tbl6_annual_rcm_tax_paisa")] public long Table6AnnualRcmTaxPaisa { get; init; }
        [JsonPropertyName("schemaStatus")] public required string SchemaStatus { get; init; }
    }

    private sealed record Gstr9HsnDto
    {
        [JsonPropertyName("hsn_sac")] public required string HsnSac { get; init; }
        [JsonPropertyName("taxable_value_paisa")] public long TaxableValuePaisa { get; init; }
        [JsonPropertyName("cgst_paisa")] public long CgstPaisa { get; init; }
        [JsonPropertyName("sgst_paisa")] public long SgstPaisa { get; init; }
        [JsonPropertyName("igst_paisa")] public long IgstPaisa { get; init; }
        /// <summary>Compensation-Cess — Table 17 carries the same cess column Table 12 does.</summary>
        [JsonPropertyName("cess_paisa")] public long CessPaisa { get; init; }
    }

    private sealed record Gstr9Dto
    {
        [JsonPropertyName("gstin")] public string? Gstin { get; init; }
        [JsonPropertyName("fp")] public required string Fp { get; init; }
        [JsonPropertyName("ret_period")] public required string RetPeriod { get; init; }
        [JsonPropertyName("applicable")] public bool Applicable { get; init; }
        [JsonPropertyName("tbl4_out_cgst_paisa")] public long Tbl4Cgst { get; init; }
        [JsonPropertyName("tbl4_out_sgst_paisa")] public long Tbl4Sgst { get; init; }
        [JsonPropertyName("tbl4_out_igst_paisa")] public long Tbl4Igst { get; init; }
        [JsonPropertyName("tbl4_out_cess_paisa")] public long Tbl4Cess { get; init; }
        [JsonPropertyName("tbl4g_rcm_cgst_paisa")] public long Tbl4RcmCgst { get; init; }
        [JsonPropertyName("tbl4g_rcm_sgst_paisa")] public long Tbl4RcmSgst { get; init; }
        [JsonPropertyName("tbl4g_rcm_igst_paisa")] public long Tbl4RcmIgst { get; init; }
        [JsonPropertyName("tbl4g_rcm_cess_paisa")] public long Tbl4RcmCess { get; init; }
        [JsonPropertyName("tbl4n_taxable_value_paisa")] public long Tbl4TaxableValue { get; init; }
        [JsonPropertyName("tbl4_total_tax_paisa")] public long Tbl4TotalTax { get; init; }
        // Wave 18 nd (T2-211): Table 4F and Tables 5C / 5H / 5I. Each key is written only when non-zero, so a book with
        // neither an advance nor an outward reverse-charge supply emits the same bytes it did before these rows existed.
        [JsonPropertyName("tbl4f_adv_value_paisa"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public long Tbl4FValue { get; init; }
        [JsonPropertyName("tbl4f_adv_cgst_paisa"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public long Tbl4FCgst { get; init; }
        [JsonPropertyName("tbl4f_adv_sgst_paisa"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public long Tbl4FSgst { get; init; }
        [JsonPropertyName("tbl4f_adv_igst_paisa"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public long Tbl4FIgst { get; init; }
        [JsonPropertyName("tbl5_exempt_paisa")] public long Tbl5Exempt { get; init; }
        [JsonPropertyName("tbl5c_rcm_outward_paisa"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public long Tbl5CRcm { get; init; }
        [JsonPropertyName("tbl5h_credit_notes_paisa"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public long Tbl5HCredit { get; init; }
        [JsonPropertyName("tbl5i_debit_notes_paisa"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public long Tbl5IDebit { get; init; }
        [JsonPropertyName("tbl5n_turnover_paisa")] public long Tbl5NTurnover { get; init; }
        // Wave 18 nd (T2-212): the parts of Tables 4 / 5 / 6 a v75 party type or import flag names. Written only when
        // non-zero, so a book with neither emits the bytes it did before (ER-13).
        [JsonPropertyName("tbl4d_sez_value_paisa"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public long Tbl4DValue { get; init; }
        [JsonPropertyName("tbl4d_sez_igst_paisa"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public long Tbl4DIgst { get; init; }
        [JsonPropertyName("tbl4e_dexp_value_paisa"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public long Tbl4EValue { get; init; }
        [JsonPropertyName("tbl4e_dexp_cgst_paisa"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public long Tbl4ECgst { get; init; }
        [JsonPropertyName("tbl4e_dexp_sgst_paisa"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public long Tbl4ESgst { get; init; }
        [JsonPropertyName("tbl4e_dexp_igst_paisa"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public long Tbl4EIgst { get; init; }
        [JsonPropertyName("tbl5b_sez_value_paisa"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public long Tbl5BValue { get; init; }
        [JsonPropertyName("tbl6e_impg_igst_paisa"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public long Tbl6EIgst { get; init; }
        [JsonPropertyName("tbl6_itc_cgst_paisa")] public long Tbl6Cgst { get; init; }
        [JsonPropertyName("tbl6_itc_sgst_paisa")] public long Tbl6Sgst { get; init; }
        [JsonPropertyName("tbl6_itc_igst_paisa")] public long Tbl6Igst { get; init; }
        [JsonPropertyName("tbl6_itc_cess_paisa")] public long Tbl6Cess { get; init; }
        [JsonPropertyName("tbl6_itc_availed_paisa")] public long Tbl6ItcAvailed { get; init; }
        [JsonPropertyName("tbl6h_reclaimed_paisa")] public long Tbl6HReclaimed { get; init; }
        [JsonPropertyName("tbl7a_rule37_paisa")] public long Tbl7Rule37 { get; init; }
        // Wave 19 pd (T2-212 (4)): Table 7B, ISD credit notes received. Written only when non-zero, so a book that records
        // none emits the bytes it did before (ER-13).
        [JsonPropertyName("tbl7b_rule39_paisa"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public long Tbl7Rule39 { get; init; }
        [JsonPropertyName("tbl7c_rule42_paisa")] public long Tbl7Rule42 { get; init; }
        [JsonPropertyName("tbl7d_rule43_paisa")] public long Tbl7Rule43 { get; init; }
        [JsonPropertyName("tbl7e_section17_5_paisa")] public long Tbl7Section17_5 { get; init; }
        [JsonPropertyName("tbl7h_other_paisa")] public long Tbl7Other { get; init; }
        [JsonPropertyName("tbl7_cess_paisa")] public long Tbl7Cess { get; init; }
        [JsonPropertyName("tbl7_itc_reversed_paisa")] public long Tbl7ItcReversed { get; init; }
        [JsonPropertyName("tbl8a_itc_2b_paisa")] public long Tbl8A { get; init; }
        [JsonPropertyName("tbl8b_itc_availed_paisa")] public long Tbl8B { get; init; }
        [JsonPropertyName("tbl8d_difference_paisa")] public long Tbl8D { get; init; }
        [JsonPropertyName("tbl9_paid_through_itc_paisa")] public long Tbl9PaidThroughItc { get; init; }
        [JsonPropertyName("tbl9_paid_in_cash_paisa")] public long Tbl9PaidInCash { get; init; }
        [JsonPropertyName("tbl17_hsn")] public required IReadOnlyList<Gstr9HsnDto> Tbl17Hsn { get; init; }
        [JsonPropertyName("tbl18_hsn")] public required IReadOnlyList<Gstr9HsnDto> Tbl18Hsn { get; init; }
        [JsonPropertyName("schemaStatus")] public required string SchemaStatus { get; init; }
    }

    private sealed record Gstr9aDto
    {
        [JsonPropertyName("gstin")] public string? Gstin { get; init; }
        [JsonPropertyName("fp")] public required string Fp { get; init; }
        [JsonPropertyName("ret_period")] public required string RetPeriod { get; init; }
        [JsonPropertyName("applicable")] public bool Applicable { get; init; }
        [JsonPropertyName("total_turnover_paisa")] public long TotalTurnoverPaisa { get; init; }
        [JsonPropertyName("taxable_turnover_paisa")] public long TaxableTurnoverPaisa { get; init; }
        [JsonPropertyName("tax_paid_cgst_paisa")] public long TaxPaidCgstPaisa { get; init; }
        [JsonPropertyName("tax_paid_sgst_paisa")] public long TaxPaidSgstPaisa { get; init; }
        [JsonPropertyName("comp_tax_paid_paisa")] public long CompositionTaxPaidPaisa { get; init; }
        [JsonPropertyName("rcm_inward_tax_paisa")] public long RcmInwardTaxPaisa { get; init; }
        [JsonPropertyName("late_fee_paisa")] public long LateFeePaisa { get; init; }
        [JsonPropertyName("schemaStatus")] public required string SchemaStatus { get; init; }
    }

    // ---- GSTR-1 (W2-06) --------------------------------------------------------------------------------------------

    private sealed record Gstr1B2BDto
    {
        [JsonPropertyName("ctin")] public string? Ctin { get; init; }
        [JsonPropertyName("party_name")] public required string PartyName { get; init; }
        [JsonPropertyName("inum")] public required string Inum { get; init; }
        [JsonPropertyName("idt")] public required string Idt { get; init; }
        [JsonPropertyName("pos")] public string? Pos { get; init; }
        [JsonPropertyName("txval_paisa")] public long TxvalPaisa { get; init; }
        [JsonPropertyName("camt_paisa")] public long CamtPaisa { get; init; }
        [JsonPropertyName("samt_paisa")] public long SamtPaisa { get; init; }
        [JsonPropertyName("iamt_paisa")] public long IamtPaisa { get; init; }
        [JsonPropertyName("irn")] public string? Irn { get; init; }
    }

    private sealed record Gstr1B2CsDto
    {
        [JsonPropertyName("rt_bp")] public int RateBasisPoints { get; init; }
        [JsonPropertyName("txval_paisa")] public long TxvalPaisa { get; init; }
        [JsonPropertyName("camt_paisa")] public long CamtPaisa { get; init; }
        [JsonPropertyName("samt_paisa")] public long SamtPaisa { get; init; }
        [JsonPropertyName("iamt_paisa")] public long IamtPaisa { get; init; }
    }

    /// <summary>T2-239 (wave 20 qa) — a row of Table 6A / 6B. The key names are ours, as every key here: the department's own
    /// payload schema for GSTR-1 is not readable without a developer login (tried 2026-12-24).</summary>
    private sealed record Gstr1ZeroRatedDto
    {
        [JsonPropertyName("ctin")] public string? Ctin { get; init; }
        [JsonPropertyName("party_name")] public required string PartyName { get; init; }
        [JsonPropertyName("inum")] public required string Inum { get; init; }
        [JsonPropertyName("idt")] public required string Idt { get; init; }
        [JsonPropertyName("val_paisa")] public long ValPaisa { get; init; }
        [JsonPropertyName("pos")] public string? Pos { get; init; }
        [JsonPropertyName("with_payment")] public bool WithPayment { get; init; }
        [JsonPropertyName("rt_bp")] public int RateBasisPoints { get; init; }
        [JsonPropertyName("txval_paisa")] public long TxvalPaisa { get; init; }
        [JsonPropertyName("iamt_paisa")] public long IamtPaisa { get; init; }
        [JsonPropertyName("csamt_paisa")] public long CsamtPaisa { get; init; }
    }

    private sealed record Gstr1CdnrDto
    {
        [JsonPropertyName("ntty")] public required string Ntty { get; init; }
        [JsonPropertyName("orig_inum")] public string? OriginalInum { get; init; }
        [JsonPropertyName("orig_idt")] public string? OriginalIdt { get; init; }
        [JsonPropertyName("ndt")] public required string Ndt { get; init; }
        [JsonPropertyName("pos")] public string? Pos { get; init; }
        [JsonPropertyName("txval_paisa")] public long TxvalPaisa { get; init; }
        [JsonPropertyName("camt_paisa")] public long CamtPaisa { get; init; }
        [JsonPropertyName("samt_paisa")] public long SamtPaisa { get; init; }
        [JsonPropertyName("iamt_paisa")] public long IamtPaisa { get; init; }
        [JsonPropertyName("rsn")] public required string Rsn { get; init; }
    }

    private sealed record Gstr1AdvanceDto
    {
        [JsonPropertyName("rt_bp")] public int RateBasisPoints { get; init; }
        [JsonPropertyName("inter_state")] public bool InterState { get; init; }
        [JsonPropertyName("advance_paisa")] public long AdvancePaisa { get; init; }
        [JsonPropertyName("camt_paisa")] public long CamtPaisa { get; init; }
        [JsonPropertyName("samt_paisa")] public long SamtPaisa { get; init; }
        [JsonPropertyName("iamt_paisa")] public long IamtPaisa { get; init; }
    }

    private sealed record Gstr1HsnDto
    {
        [JsonPropertyName("hsn_sac")] public required string HsnSac { get; init; }
        [JsonPropertyName("desc")] public required string Description { get; init; }
        [JsonPropertyName("uqc")] public string? Uqc { get; init; }
        [JsonPropertyName("qty")] public decimal Quantity { get; init; }
        /// <summary>Table 12 "Total Value" — taxable value plus every tax INCLUDING cess. Stated beside, not instead
        /// of, <c>txval_paisa</c>; this payload filed the cell BLANK until it was added here.</summary>
        [JsonPropertyName("totval_paisa")] public long TotvalPaisa { get; init; }
        [JsonPropertyName("txval_paisa")] public long TxvalPaisa { get; init; }
        [JsonPropertyName("camt_paisa")] public long CamtPaisa { get; init; }
        [JsonPropertyName("samt_paisa")] public long SamtPaisa { get; init; }
        [JsonPropertyName("iamt_paisa")] public long IamtPaisa { get; init; }
        /// <summary>Compensation-Cess on this HSN row — Table 12 states cess in its own column beside the tax
        /// amount, and this payload filed the cell BLANK until it was added here.</summary>
        [JsonPropertyName("csamt_paisa")] public long CsamtPaisa { get; init; }
    }

    private sealed record Gstr1Dto
    {
        [JsonPropertyName("gstin")] public string? Gstin { get; init; }
        [JsonPropertyName("fp")] public required string Fp { get; init; }
        [JsonPropertyName("ret_period")] public required string RetPeriod { get; init; }
        [JsonPropertyName("b2b")] public required IReadOnlyList<Gstr1B2BDto> B2B { get; init; }
        [JsonPropertyName("b2cs")] public required IReadOnlyList<Gstr1B2CsDto> B2Cs { get; init; }
        [JsonPropertyName("tbl6a_exports"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public IReadOnlyList<Gstr1ZeroRatedDto>? Tbl6A { get; init; }
        [JsonPropertyName("tbl6b_sez"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public IReadOnlyList<Gstr1ZeroRatedDto>? Tbl6B { get; init; }
        [JsonPropertyName("cdnr")] public required IReadOnlyList<Gstr1CdnrDto> Cdnr { get; init; }
        [JsonPropertyName("at")] public required IReadOnlyList<Gstr1AdvanceDto> At { get; init; }
        [JsonPropertyName("atadj")] public required IReadOnlyList<Gstr1AdvanceDto> Atadj { get; init; }
        [JsonPropertyName("hsn")] public required IReadOnlyList<Gstr1HsnDto> Hsn { get; init; }
        [JsonPropertyName("nil_exempt_nongst_paisa")] public long NilExemptNonGstPaisa { get; init; }
        [JsonPropertyName("tbl4b_rcm_outward_value_paisa")] public long Rcm4BOutwardValuePaisa { get; init; }
        [JsonPropertyName("total_cgst_paisa")] public long TotalCgstPaisa { get; init; }
        [JsonPropertyName("total_sgst_paisa")] public long TotalSgstPaisa { get; init; }
        [JsonPropertyName("total_igst_paisa")] public long TotalIgstPaisa { get; init; }
        [JsonPropertyName("schemaStatus")] public required string SchemaStatus { get; init; }
    }

    // ---- GSTR-3B (W2-06) -------------------------------------------------------------------------------------------

    private sealed record Gstr3bDto
    {
        [JsonPropertyName("gstin")] public string? Gstin { get; init; }
        [JsonPropertyName("fp")] public required string Fp { get; init; }
        [JsonPropertyName("ret_period")] public required string RetPeriod { get; init; }

        [JsonPropertyName("tbl3_1a_txval_paisa")] public long Tbl3_1aTxvalPaisa { get; init; }
        [JsonPropertyName("tbl3_1a_camt_paisa")] public long Tbl3_1aCamtPaisa { get; init; }
        [JsonPropertyName("tbl3_1a_samt_paisa")] public long Tbl3_1aSamtPaisa { get; init; }
        [JsonPropertyName("tbl3_1a_iamt_paisa")] public long Tbl3_1aIamtPaisa { get; init; }
        // Wave 19 pa (T2-225): Table 3.1(b) "Outward taxable supplies (zero rated )" (FORM GSTR-3B, cbic-gst.gov.in Part B
        // forms p.146). Key names are ours, as for every tbl* key here. Written only when non-zero, so a book with no
        // export or SEZ supply emits the bytes it did before. No CGST / SGST key: a zero-rated supply on payment is IGST.
        [JsonPropertyName("tbl3_1b_txval_paisa"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public long Tbl3_1bTxvalPaisa { get; init; }
        [JsonPropertyName("tbl3_1b_iamt_paisa"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public long Tbl3_1bIamtPaisa { get; init; }
        [JsonPropertyName("tbl3_1c_nil_exempt_nongst_paisa")] public long Tbl3_1cNilExemptNonGstPaisa { get; init; }
        [JsonPropertyName("tbl3_1d_rcm_camt_paisa")] public long Tbl3_1dRcmCamtPaisa { get; init; }
        [JsonPropertyName("tbl3_1d_rcm_samt_paisa")] public long Tbl3_1dRcmSamtPaisa { get; init; }
        [JsonPropertyName("tbl3_1d_rcm_iamt_paisa")] public long Tbl3_1dRcmIamtPaisa { get; init; }
        [JsonPropertyName("tbl3_1d_rcm_csamt_paisa")] public long Tbl3_1dRcmCsamtPaisa { get; init; }

        // Wave 19 pa (T2-230 (1)): Table 4(A)(1) "Import of goods" (FORM GSTR-3B, cbic-gst.gov.in Part B forms p.146), the
        // IGST of a purchase flagged as an import (v75). Key name ours; written only when non-zero, so a book with no flagged
        // purchase emits the bytes it did before. 4(A)(5) below no longer carries it.
        [JsonPropertyName("tbl4a1_import_goods_iamt_paisa"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public long Tbl4a1ImportGoodsIamtPaisa { get; init; }
        [JsonPropertyName("tbl4a2_import_services_iamt_paisa")] public long Tbl4a2ImportServicesIamtPaisa { get; init; }
        [JsonPropertyName("tbl4a3_rcm_other_camt_paisa")] public long Tbl4a3RcmOtherCamtPaisa { get; init; }
        [JsonPropertyName("tbl4a3_rcm_other_samt_paisa")] public long Tbl4a3RcmOtherSamtPaisa { get; init; }
        [JsonPropertyName("tbl4a3_rcm_other_iamt_paisa")] public long Tbl4a3RcmOtherIamtPaisa { get; init; }
        [JsonPropertyName("tbl4a3_rcm_other_csamt_paisa")] public long Tbl4a3RcmOtherCsamtPaisa { get; init; }

        // ---- Table 4(A)(4) "Inward supplies from ISD" ------------------------------------------------------------
        // 🔴 THESE FOUR KEYS WERE MISSING AND THE OMISSION WAS A FILING DEFECT, NOT A GAP. The ISD-receipt slice
        // wired Itc4A4Isd* into Gstr3b.Build, into the Table 4(C) net and into the on-screen 3B, but NOT into this
        // envelope — so the screen showed an ISD credit and the artefact actually FILED did not carry it. The GSTN
        // offline tool derives 4(C) from the rows it is handed, so the filed ITC was understated by the whole of
        // Table 4(A)(4). A return that disagrees with its own screen is worse than one that is merely incomplete.
        //
        // Vendor grounding (R7, ruling 14 tier 1), read BY CONTENT —
        // help.tallysolutions.com/tally-prime/india-gst/isd-credit/: "The voucher will be included in GSTR-3B and
        // appear under 4A: Input Tax Credit Available (either in part or in full) > Inward supplies from ISD."
        // The 4(C) formula these feed is CBIC Circular No. 170/02/2022-GST, Annexure row "(C) Net ITC Available
        // (A)-(B)": C = A1+A2+A3+A4+A5-B1-B2 — A4 is this row.
        //
        // KEY NAMES ARE OURS, exactly as the class-level note on the other tbl* keys says: the GSTN payload schema
        // is published only behind the authenticated developer portal, so these follow the house convention
        // (integer paisa, tbl<table>_<head>amt_paisa) and ride the same schemaStatus flag. Cess IS emitted here even
        // though 4(A)(5) carries no csamt key: the engine HAS the ring-fenced 4(A)(4) cess figure (ER-2), and
        // dropping a figure we hold would repeat the very omission this block fixes.
        [JsonPropertyName("tbl4a4_isd_camt_paisa")] public long Tbl4a4IsdCamtPaisa { get; init; }
        [JsonPropertyName("tbl4a4_isd_samt_paisa")] public long Tbl4a4IsdSamtPaisa { get; init; }
        [JsonPropertyName("tbl4a4_isd_iamt_paisa")] public long Tbl4a4IsdIamtPaisa { get; init; }
        [JsonPropertyName("tbl4a4_isd_csamt_paisa")] public long Tbl4a4IsdCsamtPaisa { get; init; }

        [JsonPropertyName("tbl4a5_camt_paisa")] public long Tbl4a5CamtPaisa { get; init; }
        [JsonPropertyName("tbl4a5_samt_paisa")] public long Tbl4a5SamtPaisa { get; init; }
        [JsonPropertyName("tbl4a5_iamt_paisa")] public long Tbl4a5IamtPaisa { get; init; }

        [JsonPropertyName("tbl4b1_camt_paisa")] public long Tbl4b1CamtPaisa { get; init; }
        [JsonPropertyName("tbl4b1_samt_paisa")] public long Tbl4b1SamtPaisa { get; init; }
        [JsonPropertyName("tbl4b1_iamt_paisa")] public long Tbl4b1IamtPaisa { get; init; }
        [JsonPropertyName("tbl4b1_csamt_paisa")] public long Tbl4b1CsamtPaisa { get; init; }
        [JsonPropertyName("tbl4b2_camt_paisa")] public long Tbl4b2CamtPaisa { get; init; }
        [JsonPropertyName("tbl4b2_samt_paisa")] public long Tbl4b2SamtPaisa { get; init; }
        [JsonPropertyName("tbl4b2_iamt_paisa")] public long Tbl4b2IamtPaisa { get; init; }
        [JsonPropertyName("tbl4b2_csamt_paisa")] public long Tbl4b2CsamtPaisa { get; init; }
        [JsonPropertyName("tbl4d1_camt_paisa")] public long Tbl4d1CamtPaisa { get; init; }
        [JsonPropertyName("tbl4d1_samt_paisa")] public long Tbl4d1SamtPaisa { get; init; }
        [JsonPropertyName("tbl4d1_iamt_paisa")] public long Tbl4d1IamtPaisa { get; init; }
        [JsonPropertyName("tbl4d1_csamt_paisa")] public long Tbl4d1CsamtPaisa { get; init; }

        // ---- Table 4(C) "Net ITC Available (A) − (B)" ------------------------------------------------------------
        // 🔴 ADDED, AND IT REPLACES AN INVENTED TABLE 6.1 (see the struck keys below). 4(C) is the figure that is
        // actually credited to the electronic credit ledger, and the envelope did not carry it at all even though
        // the screen renders it — the same "the screen shows it and the filed artefact does not" defect as 4(A)(4).
        // CBIC Circular No. 170/02/2022-GST (cbic-gst.gov.in), read by content — para 4.2: "the amount of Net ITC
        // Available as per Table 4(C) of FORM GSTR-3B gets credited into the electronic credit ledger (ECL) of the
        // registered person"; para 4.3(D): "the net ITC Available will be calculated in Table 4 (C) which is as per
        // the formula (4A - [4B (1) + 4B (2)]) and same will be credited to the ECL".
        //
        // KEY NAMES ARE OURS, on the same terms as every other tbl* key on this envelope (the GSTN upload schema is
        // published only behind the authenticated developer portal), and they ride the same schemaStatus flag.
        [JsonPropertyName("tbl4c_net_itc_camt_paisa")] public long Tbl4cNetItcCamtPaisa { get; init; }
        [JsonPropertyName("tbl4c_net_itc_samt_paisa")] public long Tbl4cNetItcSamtPaisa { get; init; }
        [JsonPropertyName("tbl4c_net_itc_iamt_paisa")] public long Tbl4cNetItcIamtPaisa { get; init; }

        // ---- Table 6.1 "Payment of tax" — REMOVED, DELIBERATELY, AND STRUCK RATHER THAN DELETED --------------------
        // ~~[JsonPropertyName("tbl6_1_net_camt_paisa")] public long Tbl6_1NetCamtPaisa { get; init; }~~
        // ~~[JsonPropertyName("tbl6_1_net_samt_paisa")] public long Tbl6_1NetSamtPaisa { get; init; }~~
        // ~~[JsonPropertyName("tbl6_1_net_iamt_paisa")] public long Tbl6_1NetIamtPaisa { get; init; }~~
        //
        // 🔴 THESE THREE WERE OUR OWN INVENTION AND THEY FILED A WRONG NUMBER. They carried Gstr3b.Net* =
        // Outward − ItcCgst, which is wrong in BOTH directions at once:
        //   (i)  the credit it nets is the raw posted input credit, NOT Table 4(C) — so it ignores 4(A)(2)/(3) RCM
        //        credit, 4(A)(4) ISD credit, both 4(B) reversals and the 4(D)(1) reclaim. W3ReviewIsdFiledJsonTests
        //        pinned that shape as "pre-existing, recorded not fixed"; this is the fix.
        //   (ii) it omits the Table 3.1(d) reverse-charge liability altogether, and that liability is CASH-ONLY, so
        //        no single net figure can be right here. CGST Act §2(82) excludes reverse-charge tax from "output
        //        tax" and §49(4) lets the credit ledger pay only "output tax" (cbic-gst.gov.in, quoted in full on
        //        Gstr3b.OutwardAndRcmTaxCgst). Netting the two legs together offers a set-off the statute forbids.
        //
        // AND THE VENDOR DOES NOT FILL THIS TABLE EITHER, which is why removal — not a two-legged replacement — is
        // the clone-faithful answer. help.tallysolutions.com/tally-prime/india-gst/gstr-3b-report-tally/ ("How to
        // View GSTR-3B Report in TallyPrime"), opened by content: "6.1 Payment of tax This section will be left
        // blank." Payment depends on the electronic cash and credit ledgers, which an accounting book does not hold.
        //
        // NO INFORMATION IS LOST: 3.1(a) tax, 3.1(d) tax and the newly emitted 4(C) are all on this envelope, so the
        // payment table is derivable by the portal from the rows it is handed — which is how it is meant to arrive.
        [JsonPropertyName("schemaStatus")] public required string SchemaStatus { get; init; }
    }

    private sealed record Gstr9cDto
    {
        [JsonPropertyName("gstin")] public string? Gstin { get; init; }
        [JsonPropertyName("fp")] public required string Fp { get; init; }
        [JsonPropertyName("ret_period")] public required string RetPeriod { get; init; }
        [JsonPropertyName("applicable")] public bool Applicable { get; init; }
        [JsonPropertyName("tbl5a_books_turnover_paisa")] public long Tbl5ABooksTurnoverPaisa { get; init; }
        [JsonPropertyName("tbl5q_return_turnover_paisa")] public long Tbl5QReturnTurnoverPaisa { get; init; }
        // Wave 18 nd (T2-211): written only when non-zero, so a book with no advance is byte-identical.
        [JsonPropertyName("tbl5c_unadjusted_advances_end_paisa"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public long Tbl5CAdvancesEndPaisa { get; init; }
        [JsonPropertyName("tbl5i_unadjusted_advances_beginning_paisa"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public long Tbl5IAdvancesBeginningPaisa { get; init; }
        [JsonPropertyName("tbl5r_unreconciled_turnover_paisa")] public long Tbl5RUnreconciledTurnoverPaisa { get; init; }
        [JsonPropertyName("tbl9_tax_per_return_paisa")] public long Tbl9TaxPerReturnPaisa { get; init; }
        [JsonPropertyName("tbl9_tax_per_books_paisa")] public long Tbl9TaxPerBooksPaisa { get; init; }
        [JsonPropertyName("tbl11_unreconciled_tax_paisa")] public long Tbl11UnreconciledTaxPaisa { get; init; }
        [JsonPropertyName("tbl12a_books_itc_paisa")] public long Tbl12ABooksItcPaisa { get; init; }
        [JsonPropertyName("tbl12e_return_itc_paisa")] public long Tbl12EReturnItcPaisa { get; init; }
        [JsonPropertyName("tbl12f_unreconciled_itc_paisa")] public long Tbl12FUnreconciledItcPaisa { get; init; }
        [JsonPropertyName("schemaStatus")] public required string SchemaStatus { get; init; }
    }

    /// <summary>One distribution row of the GSTR-6 payload — a recipient of credit, on one side of the
    /// Rule 39(1)(g) eligible/ineligible split, after the Rule 39(1)(j) head conversion.</summary>
    private sealed record Gstr6DistributionDto
    {
        [JsonPropertyName("gstin")] public string? Gstin { get; init; }
        [JsonPropertyName("name")] public required string Name { get; init; }
        [JsonPropertyName("state_cd")] public required string StateCode { get; init; }
        [JsonPropertyName("eligible")] public bool Eligible { get; init; }
        [JsonPropertyName("camt_paisa")] public long CamtPaisa { get; init; }
        [JsonPropertyName("samt_paisa")] public long SamtPaisa { get; init; }
        [JsonPropertyName("iamt_paisa")] public long IamtPaisa { get; init; }
        [JsonPropertyName("csamt_paisa")] public long CsamtPaisa { get; init; }
    }

    private sealed record Gstr6Dto
    {
        [JsonPropertyName("gstin")] public string? Gstin { get; init; }
        [JsonPropertyName("fp")] public required string Fp { get; init; }
        [JsonPropertyName("ret_period")] public required string RetPeriod { get; init; }
        [JsonPropertyName("due_date")] public required string DueDate { get; init; }
        [JsonPropertyName("isd_name")] public required string IsdName { get; init; }
        [JsonPropertyName("isd_state_cd")] public required string IsdStateCode { get; init; }
        [JsonPropertyName("relevant_period_from")] public required string RelevantPeriodFrom { get; init; }
        [JsonPropertyName("relevant_period_to")] public required string RelevantPeriodTo { get; init; }
        [JsonPropertyName("relevant_period_basis")] public required string RelevantPeriodBasis { get; init; }
        // 🔴 THESE WERE NAMED tbl4_received_* AND THAT WAS THE WRONG TABLE ON A FILED RETURN.
        // Credit RECEIVED for distribution is Form GSTR-6 **Table 3**, "Input tax credit received for
        // distribution". Table 4 is "Total ITC available and Eligible ITC/Ineligible ITC distributed" — the
        // eligible/ineligible split below, not the receipts. Checked by content against the GSTN user guide
        // (tutorial.gst.gov.in/userguide/returns/GSTR-6_faq.htm) and the GSTR-6 offline-utility documentation
        // (tutorial.gst.gov.in/downloads/gstr6offlineutility.pdf), which enumerates "3. ITC Received, 5, 8
        // Distribution of ITC, 6B CDN, 6A ITC received (B2BA), 6C CDNA and 9 Amendment of distribution of ITC".
        [JsonPropertyName("tbl3_received_camt_paisa")] public long Tbl3ReceivedCamtPaisa { get; init; }
        [JsonPropertyName("tbl3_received_samt_paisa")] public long Tbl3ReceivedSamtPaisa { get; init; }
        [JsonPropertyName("tbl3_received_iamt_paisa")] public long Tbl3ReceivedIamtPaisa { get; init; }
        [JsonPropertyName("tbl3_received_csamt_paisa")] public long Tbl3ReceivedCsamtPaisa { get; init; }
        // Table 4's eligible/ineligible split. Left WITHOUT a table-number prefix deliberately: the sub-row
        // lettering within Table 4 was not retrievable by content, and a guessed "tbl4a"/"tbl4b" would be an
        // invented claim on a filed document. The unprefixed name asserts nothing it cannot support.
        [JsonPropertyName("eligible_credit_paisa")] public long EligibleCreditPaisa { get; init; }
        [JsonPropertyName("ineligible_credit_paisa")] public long IneligibleCreditPaisa { get; init; }
        [JsonPropertyName("total_received_paisa")] public long TotalReceivedPaisa { get; init; }
        [JsonPropertyName("total_distributed_paisa")] public long TotalDistributedPaisa { get; init; }
        [JsonPropertyName("undistributed_credit_paisa")] public long UndistributedCreditPaisa { get; init; }
        // The GSTN offline utility captures the distribution across Tables 5 AND 8 together ("5, 8 Distribution of
        // ITC" in its own documentation), so the key names both rather than claiming either alone.
        [JsonPropertyName("tbl5_8_distribution")] public required IReadOnlyList<Gstr6DistributionDto> Tbl5And8Distribution { get; init; }
        [JsonPropertyName("diagnostics")] public required IReadOnlyList<string> Diagnostics { get; init; }
        [JsonPropertyName("schemaStatus")] public required string SchemaStatus { get; init; }
    }
}
