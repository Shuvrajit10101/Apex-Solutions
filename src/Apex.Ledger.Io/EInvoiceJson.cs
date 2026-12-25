using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Apex.Ledger.Domain;
using Apex.Ledger.Reports;
using Apex.Ledger.Services;

namespace Apex.Ledger.Io;

/// <summary>
/// Deterministic <b>offline-JSON</b> writer for the NIC <b>INV-01</b> e-invoice request (Phase 9 slice 4a; RQ-5; ER-5,
/// ER-9, ER-10, ER-11). A pure, framework-agnostic emitter following the determinism of <see cref="GstReturnJson"/> /
/// <see cref="FvuWriter"/>: <see cref="System.Text.Json"/> only, culture-invariant, fixed property order, <b>no clock /
/// no RNG</b>, money carried internally as integer paisa (<see cref="MoneyCodec.ToPaisa"/>, ER-10) and emitted in the
/// <b>schema's rupee decimal</b> — see the units note below — UTF-8 no BOM,
/// de-branded (ER-11). It builds the <b>request</b> payload the IRP turns into an IRN — it carries <b>no IRN and no
/// signed QR</b> (those only ever arrive inbound, ER-5). Values are read off the <b>posted</b> tax lines
/// (<see cref="GstLineTax"/>), never recomputed (ER-9).
/// <para>
/// <b>R7 — the field names, types and units are the official NIC ones.</b> Source:
/// <c>https://einvoice1.gst.gov.in/Documents/EInvoice_Schema.xlsx</c>, the e-invoice schema workbook published on the
/// national e-invoice portal (retrieved 2026-08-14 by direct HTTPS GET, HTTP 200, 198,376 bytes). Its <b>"Schema"</b>
/// sheet is the normative JSON-Schema draft-07 document (types, lengths, enums, <c>required</c>), its <b>"E-Invoice
/// Attributes"</b> sheet the field table, its <b>"Validations"</b> sheet the arithmetic and rate rules.
/// <see cref="Apex.Ledger.Tests"/>' <c>NicInv01Schema</c> transcribes that table and asserts every emitted key against
/// it, so an invented name cannot reappear silently.
/// <para>
/// <b>The second source corroborates PART of this, and the part is stated.</b>
/// <c>https://einvoice1.gst.gov.in/Documents/E-INVOICE-SCHEMA.pdf</c> (same method, HTTP 200, 148,829 bytes) is the
/// <b>superseded v1.00</b> tabulation. Read with <c>pdftotext -layout</c> and searched whitespace-insensitively it
/// corroborates <c>AssVal</c>, <c>TotInvVal</c>, <c>TotAmt</c>, <c>AssAmt</c>, <c>UnitPrice</c>, <c>Qty</c>,
/// <c>HsnCd</c>, <c>CesRt</c> and <c>BuyerDtls.Stcd</c> — and <b>contains ZERO occurrences of <c>Pos</c>,
/// <c>GstRt</c>, <c>IsServc</c>, <c>LglNm</c>, <c>CesAmt</c> or <c>CesNonAdvlAmt</c></b>, spells the seller's state
/// code <c>StCd</c>, and names per-head rates <c>CgstRt</c>/<c>SgstRt</c>/<c>IgstRt</c> where the current schema has
/// the single combined <c>GstRt</c>. For those six names the xlsx is cited <b>alone</b>. An earlier revision of this
/// comment claimed unqualified corroboration; a manufactured agreement is worse than none, because it manufactures
/// confidence (this project already carries a recorded defect from citing a weak source for shipped TDS rates).
/// </para>
/// </para>
/// <para>
/// <b>Units are NIC's, not ours.</b> Money is stored internally as integer paisa but is emitted as the schema's rupee
/// <c>Number(_,2)</c>; <c>Qty</c> is a quantity (<c>Number(10,3)</c>), not millis; <c>GstRt</c> / <c>CesRt</c> are
/// decimal <b>percents</b> (<c>maximum: 999.999</c>), not basis points. <c>DocDtls.Dt</c> is <c>DD/MM/YYYY</c> per the
/// schema's own pattern <c>[0-3][0-9]/[0-1][0-9]/[2][0][1-2][0-9]</c>. Conversion happens only at this boundary, so
/// the posted figures (ER-9) are still read, never recomputed.
/// </para>
/// <para>
/// <b>Not yet conformant (pinned, not invented).</b> Each of these is covered by a <c>PINNED_…</c> test so it stays
/// visible instead of reading as conformant:
/// <list type="bullet">
/// <item>the schema makes <c>SellerDtls.LglNm/Addr1/Loc/Pin</c> and <c>BuyerDtls.LglNm/Addr1/Loc</c> mandatory; this
/// domain model carries no legal name and no address for either party, so they are <b>omitted rather than
/// fabricated</b>;</item>
/// <item><c>HsnCd</c> may still be <c>""</c> where an income ledger declares no HSN/SAC, against
/// <c>minLength: 4</c>;</item>
/// <item><c>Qty</c>/<c>Unit</c> are omitted on every ledger-only line. Both are <b>Optional</b> in the schema, so
/// omission is legal — but "Validations on Items" rule 5 makes them mandatory <i>for goods</i>, and an accounts-only
/// sale of goods has no quantity dimension in the domain model at all. Omitting beats the previous <c>"Qty": 0</c>
/// beside a non-zero <c>TotAmt</c>, which was a declaration the IRP can read and disprove;</item>
/// <item><c>DocDtls.No</c> is emitted <b>verbatim</b> and is NOT guarded against the schema's
/// <c>^([A-Z1-9]{1}[A-Z0-9/-]{0,15})$</c>. Four ordinary numbering configurations violate it — a zero-padded width
/// ("0001"), a space-padded width ("&#160;&#160;&#160;1"), a lowercase prefix, and <c>NumberingMethod.None</c> (which
/// falls back to a 32-char lowercase GUID, over <c>maxLength: 16</c>). Guarding it would change the "paper == IRP ==
/// e-Way == GSTR-1 == Day Book, one identical string" contract, which is a user decision, not this writer's;</item>
/// <item>a zero-rated (LUT/bond) export posts no tax line, so it projects <b>no item lines at all</b>, against
/// "Validations on Items" rule 11 ("a minimum of 1 item"). T2-244: except a service ledger declared taxable at 0%,
/// which is a line at rate 0 whether or not the voucher posted tax.</item>
/// </list>
/// </para>
/// </summary>
public static class EInvoiceJson
{
    private const string SchemaVersion = "1.1"; // NIC INV-01; the workbook's Sample JSON emits Version "1.1".

    /// <summary>The only value the schema's <c>TranDtls.TaxSch</c> enum admits.</summary>
    private const string TaxScheme = "GST";

    /// <summary>Integer paisa ⇒ the schema's rupee decimal. Exact: no rounding happens here.</summary>
    private static decimal Rupees(long paisa) => paisa / 100m;

    /// <summary>Basis points ⇒ the schema's decimal percent (1800 ⇒ 18). Exact.</summary>
    private static decimal Percent(int basisPoints) => basisPoints / 100m;

    /// <summary>A conservative byte budget for a bulk part (NIC bulk limit ≈ 2 MB). The packer models each object's TRUE
    /// contribution to an indented JSON array (its standalone length + the extra 2-space indent every line gains when
    /// nested one level deeper + the element separator), so a full part stays strictly below 2,000,000 bytes.</summary>
    private const int PartByteBudget = 1_970_000;

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Builds the deterministic INV-01 request bytes (UTF-8, no BOM) for a single covered outward voucher.
    /// Money is emitted as the schema's rupee decimal; <c>DocDtls.No</c> is the <b>as-typed</b> rendered document number
    /// (the same string print / e-Way / GSTR-1 / Day Book emit).</summary>
    public static byte[] BuildInv01(Company company, Voucher voucher)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(voucher);
        return Serialize(BuildDto(company, voucher));
    }

    /// <summary>
    /// Builds a deterministic <b>batch</b> of INV-01 parts for the covered outward vouchers, auto-splitting so each part
    /// stays under the NIC ~2 MB bulk limit. Partitioning is deterministic: vouchers are ordered by (document date,
    /// number, id), then greedily packed, starting a new part when the next object would push the part over the budget.
    /// A single covered voucher ⇒ exactly one part; each part is independently byte-stable.
    /// </summary>
    public static IReadOnlyList<byte[]> BuildBatch(Company company, IEnumerable<Voucher> vouchers)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(vouchers);

        var ordered = vouchers
            .OrderBy(v => v.Date)
            .ThenBy(v => v.Number)
            .ThenBy(v => v.Id)
            .Select(v => BuildDto(company, v))
            .ToList();

        var parts = new List<byte[]>();
        var current = new List<Inv01Dto>();
        var currentBytes = 0;

        foreach (var dto in ordered)
        {
            var std = Serialize(dto);
            // When nested one level deeper inside the array, every line of the object gains a 2-space indent; add the
            // element separator (",\n") too. This makes currentBytes track the true array size (± the small wrapper).
            var lineCount = std.Count(b => b == (byte)'\n') + 1;
            var contribution = std.Length + lineCount * 2 + 2;
            if (current.Count > 0 && currentBytes + contribution > PartByteBudget)
            {
                parts.Add(SerializeArray(current));
                current = new List<Inv01Dto>();
                currentBytes = 0;
            }
            current.Add(dto);
            currentBytes += contribution;
        }
        if (current.Count > 0) parts.Add(SerializeArray(current));
        return parts;
    }

    // ------------------------------------------------------------------ assembly

    private static Inv01Dto BuildDto(Company company, Voucher voucher)
    {
        var gst = company.Gst ?? throw new InvalidOperationException("e-Invoice requires an enabled GST configuration.");
        var service = new EInvoiceService(company);
        var category = service.ResolveSupplyCategory(voucher)
            ?? throw new InvalidOperationException("A B2C / excluded supply cannot be emitted as an INV-01 (ER-15).");

        // INV-01 DocDtls.Typ — String(3), and its domain is exactly three values: "INV-Invoice, CRN-Credit Note,
        // DBN-Debit Note" (official schema, https://einvoice1.gst.gov.in/Documents/E-INVOICE-SCHEMA.pdf field 9).
        // This is CORRECT and must NOT be merged with EWayBillService.PartACodesFor (W0-8): the e-Way docType domain
        // is a DIFFERENT five-value set — INV / BIL / BOE / CHL / OTH — that contains no CRN or DBN at all, and the
        // e-Way engine emitting these e-invoice codes is the very defect W0-8 fixed. They overlap only on "INV";
        // sharing one switch between two statutory domains would guarantee the wrong value on one of them. Note too
        // that BIL has no counterpart here by design: a bill of supply is outside e-invoicing (Rule 48(4) reaches a
        // tax invoice), and EInvoiceService.CoverageOf already refuses to mint an IRN request for one.
        var type = company.FindVoucherType(voucher.TypeId);
        var docType = type?.BaseType switch
        {
            VoucherBaseType.CreditNote => "CRN",
            VoucherBaseType.DebitNote => "DBN",
            _ => "INV",
        };

        var party = voucher.PartyId is Guid pid ? company.FindLedger(pid) : null;

        // Posted per-rate-group heads + the ring-fenced cess total, read off the tax lines (ER-9).
        var groups = ReadRateGroups(voucher);
        var cessTotalPaisa = ReadCessTotalPaisa(voucher);
        var cgstPaisa = groups.Sum(g => g.CgstPaisa);
        var sgstPaisa = groups.Sum(g => g.SgstPaisa);
        var igstPaisa = groups.Sum(g => g.IgstPaisa);

        var items = BuildItems(company, voucher, groups);

        // 🔴 T1-73 — AssVal IS Σ AssAmt OF THE LINES THIS PAYLOAD ACTUALLY CARRIES, by construction, never a second
        // read of a different source. It used to be MoneyCodec.ToPaisa(GstReportSupport.InvoiceTaxableValue(voucher)),
        // which reads the posted TAX LINES — the method's own doc comment warns it "returns 0 for an untaxed supply
        // and must NOT be used for turnover". On a Widget ₹50,000 @ 18% + EXEMPT Fresh Milk ₹20,000 invoice that made
        // the IRP-REGISTERED invoice declare AssVal ₹50,000 against an ItemList summing to ₹70,000, and TotInvVal
        // ₹59,000 against items summing to ₹79,000 — which is the voucher's own posted party debit. Measured off the
        // emitted bytes; short by exactly the exempt value, in the understating direction, on the document the buyer's
        // ITC and our own declared turnover both rest on.
        //
        // NIC publishes BOTH equalities and they are not a matter of reading — einv-apisandbox.nic.in
        // /version1.03/generate-irn.html, "The following summation validations are to be done on Invoice total":
        // "Total Taxable Value = Taxable Value of all Items" and "Total Invoice Value = Sum of All Total Value of
        // Items - Invoice Discount + Invoice Other charges + Round-off amount". v1.01 states the second as
        // "Total Invoice Value = Total Taxable Value + Total SGST Value + Total CGST Value + Total IGST Value +
        // Total Cess Value + …", which is the shape TotInvVal is assembled in below — so with AssVal footing to the
        // ItemList, BOTH published formulations hold at once. The published tolerance is a rupee either side ("the
        // rupee part of the calculated value minus one rupee … plus one rupee"), so a ₹20,000 gap is ~19,999 outside
        // it: the IRP refuses the invoice, or registers one that understates what the buyer owes.
        //
        // This is NOT the EWB-01 question. There, totalValue is described "Sum of Taxable value", NIC publishes NO
        // rule tying it to Σ itemList.taxableAmount, and Rule 138(1) Explanation 2 expressly excludes exempt value
        // from the consignment value — so the e-Way reading is a deliberate, separately-recorded divergence. No
        // Rule-138 exclusion reaches a tax invoice, and ValDtls has no exempt-value member at all, so on the INV-01
        // the exempt line's value has nowhere to go but AssVal.
        var assessablePaisa = MoneyCodec.ToPaisa(new Money(items.Sum(i => i.AssAmt)));

        return new Inv01Dto
        {
            Version = SchemaVersion,
            TranDtls = new TranDtlsDto
            {
                TaxSch = TaxScheme,
                SupTyp = SupplyTypeCode(category, igstPaisa),
                RegRev = category == EInvoiceSupplyCategory.RcmSupplierLiable ? "Y" : "N",
            },
            DocDtls = new DocDtlsDto
            {
                Typ = docType,
                No = EInvoiceService.DocumentNumberOf(company, voucher),
                // Schema pattern [0-3][0-9]/[0-1][0-9]/[2][0][1-2][0-9]; the Sample JSON emits "11/08/2020".
                Dt = voucher.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
            },
            // T2-209: the seller is the registration the invoice is issued under (NIC checks Gstin's prefix against Stcd).
            SellerDtls = new SellerDtlsDto
            {
                Gstin = GstReportSupport.SupplierGstinOf(company, voucher),
                Stcd = GstReportSupport.SupplierStateCodeOf(company, voucher),
            },
            BuyerDtls = BuyerBlock(company, voucher, category, party),
            ItemList = items,
            ValDtls = new ValDtlsDto
            {
                AssVal = Rupees(assessablePaisa),
                CgstVal = Rupees(cgstPaisa),
                SgstVal = Rupees(sgstPaisa),
                IgstVal = Rupees(igstPaisa),
                CesVal = Rupees(cessTotalPaisa),
                TotInvVal = Rupees(assessablePaisa + cgstPaisa + sgstPaisa + igstPaisa + cessTotalPaisa),
            },
        };
    }

    /// <summary>
    /// The schema's <c>TranDtls.SupTyp</c> — enum [B2B, SEZWP, SEZWOP, EXPWP, EXPWOP, DEXP], described "B2B-Business
    /// to Business, SEZWP - SEZ with payment, SEZWOP - SEZ without payment, EXPWP - Export with Payment, EXPWOP -
    /// Export without payment, DEXP - Deemed Export".
    /// <para><b>An export's WP/WOP limb is decided by the POSTED IGST, not by the category alone.</b> The writer used
    /// to map <see cref="EInvoiceSupplyCategory.Export"/> unconditionally to <c>EXPWP</c>, so a zero-rated LUT/bond
    /// export declared that tax had been paid on it — the branch that decides refund eligibility, and a valid enum
    /// member, so no type guard could catch it. "Validations on Items" rule 9 ("In case of export transaction, IGST
    /// tax rate and value has to be passed") is what makes the pairing <c>EXPWP ⟺ IgstVal &gt; 0</c> checkable, and it
    /// is pinned as an invariant across every fixture.</para>
    /// <para>SEZ keeps its two explicitly-modelled categories: unlike Export, the with/without-payment distinction is
    /// already carried on the enum rather than inferred.</para>
    /// </summary>
    private static string SupplyTypeCode(EInvoiceSupplyCategory category, long igstPaisa) => category switch
    {
        EInvoiceSupplyCategory.Export => igstPaisa > 0 ? "EXPWP" : "EXPWOP",
        EInvoiceSupplyCategory.SezWithPayment => "SEZWP",
        EInvoiceSupplyCategory.SezWithoutPayment => "SEZWOP",
        EInvoiceSupplyCategory.DeemedExport => "DEXP",
        _ => "B2B", // Regular + RcmSupplierLiable (the RCM flag rides RegRev = Y)
    };

    /// <summary>
    /// The <c>BuyerDtls</c> block. Two of its three members are statutorily overridden for a supply that leaves the
    /// country, and BOTH overrides are the schema's own literals rather than derived data:
    /// <list type="bullet">
    /// <item><b><c>Gstin</c> = <c>"URP"</c> on a direct export.</b> The schema types it
    /// <c>string, minLength: 3, maxLength: 15, pattern: "^(([0-9]{2}[0-9A-Z]{13})|URP)$"</c> and describes it "GSTIN
    /// of buyer , URP if exporting"; "Validations" rule 15 states it outright — "In case of transaction of direct
    /// export, recipient GSTIN has to be URP and state code has to be 96, POS should be 96". An overseas recipient
    /// carries no GSTIN, so this used to emit JSON <c>null</c> (the writer's
    /// <see cref="JsonIgnoreCondition.Never"/> writes nulls out). <c>null</c> is neither a string nor <c>URP</c>, and
    /// <c>Gstin</c> is in <c>BuyerDtls</c>'s <c>required</c> list — so <b>every export was rejected on schema
    /// validation before a single figure was read</b>. An SEZ recipient IS registered, so its real GSTIN stands.</item>
    /// <item><b><c>Pos</c> = <c>Stcd</c> = <c>"96"</c> for an export.</b> Rule 15 (above). This normalises the OTHER
    /// overseas code the domestic state master admits — <see cref="GstReportSupport.IsOverseasStateCode"/> accepts both
    /// 96 and 99 — down to the single value the INV-01 rules name.</item>
    /// </list>
    /// <para>🔴 <b>T2-247 (wave 21, track rb; IV-669) — AN SEZ BUYER IS NOT AN EXPORT: it states its own State.</b> This
    /// block used to file <c>Pos</c> = <c>Stcd</c> = 96 for an SEZ unit beside the unit's real GSTIN, on two sentences it
    /// quoted as "Validations" rules 16 and 17 ("In case, Recipient is SEZ unit or SEZ developer, the Bill to State code
    /// should be 96 and also POS should be 96"; "… except if supply type is SEZ or exports wherein Recipient state code
    /// will be 96"). The type remarks give the schema workbook, retrieved 2026-08-14, as the source of that sheet.
    /// <b>Review (wave 21 rb): the workbook was read again on 2026-12-25 and STILL carries both sentences</b>
    /// (einvoice1.gst.gov.in/Documents/EInvoice_Schema.xlsx, HTTP 200, 198,376 bytes, the size of the August retrieval;
    /// sheet "Validations", rules 16 and 17). <b>So NIC's two published sources disagree today</b>, as they do on the
    /// length of a service <c>HsnCd</c> (<see cref="IsNicHsnCode"/>). <b>Neither sentence is on NIC's API page.</b>
    /// einv-apisandbox.nic.in/version1.03/generate-irn.html, read by content 2026-12-25 (HTTP 200, 84,418 bytes),
    /// "Validations in e-Invoicing System": "First two digits of the Supplier / Recipient GSTIN should match with the state
    /// code passed in the Supplier / Recipient details accordingly except if supply type is exports wherein Recipient state
    /// code will be 96." (SEZ is no longer excepted, so 96 beside a GSTIN beginning 33 is a document that rule rejects);
    /// "In case of Exports and SEZ, the supply is always Interstate" (so IGST is accepted whatever the two States are);
    /// and the schema describes <c>Pos</c> "State code of Place of supply. If POS lies
    /// outside the country, the code shall be 96." An SEZ is in India. The vendor's field table agrees
    /// (help.tallysolutions.com/e-invoice-faq/, last updated December 23, 2026): <c>BuyerDtls.Stcd</c> is "Code of the state
    /// selected for the buyer" and <c>BuyerDtls.Pos</c> "Code of state selected in Place of Supply field in the
    /// Supplimentary subform", with no SEZ exception. Where the workbook and the API page disagree, the API page is
    /// followed, with the vendor's table: it is the text NIC still edits (82,078 bytes when earlier waves read it, 84,418
    /// now; it lists the <c>SupTyp</c> values SEZWPA and SEZWPNA, which the workbook does not). Which of the two the
    /// portal applies is not known. <b>Not confirmed against the live IRP</b> (no credentials). So an SEZ buyer takes
    /// the State <see cref="DomesticBuyerStateCode"/> gives every registered buyer, and the same refusal when the State on
    /// record is not its GSTIN's.</para>
    /// <para><b>Otherwise both are the recipient's own State</b> (<see cref="DomesticBuyerStateCode"/>): the recorded one,
    /// or, when none is recorded, the State its GSTIN begins with. Never the supplier's State beside another State's GSTIN
    /// (T2-236, IV-640): NIC publishes "First two digits of the Supplier / Recipient GSTIN should match with the state code
    /// passed in the Supplier / Recipient details" and "The state code of the Supplier GSTIN and POS will decide whether
    /// the supply type is Interstate or Intrastate" (einv-apisandbox.nic.in/version1.03/generate-irn.html, "Validations in
    /// e-Invoicing System", the rules this file calls 17 and 24; read by content 2026-12-24). A document those rules would
    /// reject is refused here, by name.</para>
    /// </summary>
    private static BuyerDtlsDto BuyerBlock(
        Company company, Voucher voucher, EInvoiceSupplyCategory category, Domain.Ledger? party)
    {
        var partyGst = party?.PartyGst;
        var isExport = category == EInvoiceSupplyCategory.Export;
        var isSez = category is EInvoiceSupplyCategory.SezWithPayment or EInvoiceSupplyCategory.SezWithoutPayment;
        var stateCode = isExport
            ? OverseasPlaceOfSupply
            : DomesticBuyerStateCode(company, voucher, party, alwaysInterState: isSez);

        return new BuyerDtlsDto
        {
            Gstin = partyGst?.Gstin ?? (isExport ? UnregisteredPerson : null),
            Pos = stateCode,
            Stcd = stateCode,
        };
    }

    /// <summary>
    /// The State a domestic INV-01 states for its buyer, or a refusal naming the party, the document and what disagrees:
    /// the State recorded on the party; else the one its GSTIN begins with; else (no GSTIN and no State, an outward
    /// reverse-charge supply to an unregistered person) the supplier's, as IGST Act s.10(1)(ca) fixes it. It is refused
    /// when it is not the State of the buyer's GSTIN, or when the tax posted on the document says the opposite routing.
    /// </summary>
    /// <param name="alwaysInterState">An SEZ supply (T2-247): NIC treats it as inter-State whatever the two States are, and
    /// so does IGST Act s.7(5)(b), so IGST charged to a unit in the supplier's own State is not a contradiction.</param>
    private static string? DomesticBuyerStateCode(
        Company company, Voucher voucher, Domain.Ledger? party, bool alwaysInterState = false)
    {
        var gstin = party?.PartyGst?.Gstin is { } raw && !string.IsNullOrWhiteSpace(raw) ? raw.Trim() : null;
        var gstinState = gstin is { Length: >= 2 } ? gstin[..2] : null;
        var recorded = string.IsNullOrWhiteSpace(party?.PartyGst?.StateCode) ? null : party!.PartyGst!.StateCode;
        var home = GstReportSupport.SupplierStateCodeOf(company, voucher);
        var state = recorded ?? gstinState ?? home;

        static string Named(string? code) => IndianState.FromCode(code) is { } s ? $"{s.Name} ({s.Code})" : $"State code '{code}'";
        string Document() => $"document {EInvoiceService.DocumentNumberOf(company, voucher)}";

        if (gstinState is not null && IndianState.FromCode(gstinState) is null)
            throw new InvalidOperationException(
                $"The GSTIN of '{party!.Name}' ({gstin}) does not begin with a State code, so the e-invoice of {Document()} "
                + "cannot state the buyer's State. Correct the GSTIN on the party ledger and generate it again.");
        if (gstinState is not null && gstinState != state)
            throw new InvalidOperationException(
                $"'{party!.Name}' is recorded in {Named(state)}, but its GSTIN {gstin} belongs to {Named(gstinState)}. The "
                + $"e-invoice portal refuses {Document()} when the two differ. Correct the State or the GSTIN on the party "
                + "ledger and generate it again.");
        if (!alwaysInterState
            && GstReportSupport.PostedForwardRouting(voucher) is { } postedInter
            && GstReportSupport.RoutingOf(company, state, GstReportSupport.RegistrationOf(voucher)) is { } inter
            && postedInter != inter)
            throw new InvalidOperationException(
                $"{(postedInter ? "IGST was" : "CGST and SGST were")} charged on {Document()}, but "
                + (postedInter
                    ? $"'{party?.Name}' is in {Named(state)}, the same State as the supplier, where CGST and SGST are due. "
                    : $"'{party?.Name}' is in {Named(state)} and the supplier in {Named(home)}, where IGST is due. ")
                + "The e-invoice portal refuses the document. Correct the State or the GSTIN on the party ledger, or the tax "
                + "on the invoice, and generate it again.");
        return state;
    }

    /// <summary>The schema's own literal for an unregistered/overseas recipient — <c>BuyerDtls.Gstin</c>'s pattern
    /// admits exactly <c>^(([0-9]{2}[0-9A-Z]{13})|URP)$</c>.</summary>
    private const string UnregisteredPerson = "URP";

    /// <summary>The place-of-supply state code the INV-01 rules require when the supply leaves the domestic tax
    /// territory: "State code of Place of supply. If POS lies outside the country, the code shall be 96."</summary>
    private const string OverseasPlaceOfSupply = "96";

    /// <summary>
    /// The single place an INV-01 item line is shaped, so the schema's <c>TotItemVal</c> identity — "Assessable
    /// Amount + Igst Amount + Cgst Amount + Sgst Amount + Cess Amount + Cess Nonadvol + State cess amount + State
    /// Cess Non advol + Other charges" — is computed once and cannot drift between the three call sites. Every
    /// amount arrives as integer <b>paisa</b> and leaves as the schema's rupee decimal; the rate arrives as basis
    /// points and leaves as a percent.
    /// <para><b><c>IsServc</c> declares the NATURE OF THE SUPPLY, not which table the line came out of.</b> It used
    /// to be hard-coded <c>true</c> on both ledger-only branches — i.e. it answered "does this voucher carry stock
    /// lines?" — so every accounts-only sale of GOODS declared itself a service, beside a goods HSN, which
    /// "Validations on Items" rule 3 rejects ("If Is_Service is selected, then the HSN codes must belong to
    /// services"). The callers now read the declared <see cref="StockItemGstDetails.SupplyType"/> of the leg's own
    /// item/ledger — the same block whose <c>HsnSac</c> becomes <c>HsnCd</c>, so the code and the flag cannot
    /// disagree.</para>
    ///
    /// <para><b><c>Qty</c>/<c>Unit</c> are OPTIONAL and are omitted where the line has no quantity.</b> Both are
    /// absent from the schema's <c>ItemList[]</c> <c>required</c> list, and rule 5 makes them "optional for
    /// Services". Emitting <c>0</c> instead made the schema's own identity — "Gross Amount of Item = Quantity X
    /// Selling Unit Price" — computable and FALSE by the whole line value (rule 3 of Calculation of Values permits a
    /// deviation only up to rounding up to the next rupee). An absent optional field is merely incomplete; a zero is
    /// a false declaration.</para>
    ///
    /// <para><b>Cess is split by its posted VALUATION MODE.</b> <c>CesAmt</c> is described "Cess Amount(Advalorem) on
    /// basis of rate and quantity of item" and <c>CesNonAdvlAmt</c> is its own field, so a per-unit (Specific) or
    /// RSP-factor cess belongs in the latter. <c>CesRt</c> is the ad-valorem rate read straight off the posted cess
    /// line (ER-9), never a literal 0: with <c>CesAmt</c> carrying the full cess against a zero rate the payload
    /// contradicted "Cess Value of Item = Taxable Value of Item X Cess Rate" and the IRP's arithmetic check rejected
    /// it.</para>
    /// </summary>
    private static ItemDto Item(
        int slNo, bool isService, string hsnCd, decimal? qty, string? unit,
        long unitPricePaisa, long taxablePaisa, int rateBasisPoints,
        long cgstPaisa, long sgstPaisa, long igstPaisa,
        int cessRateBasisPoints, long cessAdValoremPaisa, long cessNonAdValoremPaisa) => new()
        {
            SlNo = slNo.ToString(CultureInfo.InvariantCulture),
            IsServc = isService ? "Y" : "N",
            HsnCd = hsnCd,
            Qty = qty,
            Unit = unit,
            UnitPrice = Rupees(unitPricePaisa),
            TotAmt = Rupees(taxablePaisa),
            AssAmt = Rupees(taxablePaisa),
            GstRt = Percent(rateBasisPoints),
            IgstAmt = Rupees(igstPaisa),
            CgstAmt = Rupees(cgstPaisa),
            SgstAmt = Rupees(sgstPaisa),
            CesRt = Percent(cessRateBasisPoints),
            CesAmt = Rupees(cessAdValoremPaisa),
            CesNonAdvlAmt = Rupees(cessNonAdValoremPaisa),
            TotItemVal = Rupees(
                taxablePaisa + igstPaisa + cgstPaisa + sgstPaisa + cessAdValoremPaisa + cessNonAdValoremPaisa),
        };

    private static IReadOnlyList<ItemDto> BuildItems(
        Company company, Voucher voucher, IReadOnlyList<RateGroup> groups)
    {
        var inventory = voucher.InventoryLines;
        if (inventory.Count == 0)
        {
            // Ledger-only voucher. An ACCOUNTING (service) invoice's income legs carry a SAC, so each rate group is
            // expanded into one item PER SERVICE LEG bearing its own HsnCd. A plain As-Voucher sale has no SAC-bearing
            // leg and keeps the original single synthetic item per rate group (HsnCd "") — byte-identical, ER-13.
            // 🔴 T1-79 / T1-80 / T1-81 — REFUSE BEFORE BUILDING, not after. Runs first so no later line of this
            // method can read a leg the document may not register. See the method for all three grounds.
            RefuseUnregistrableLedgerInvoice(company, voucher);

            var serviceLegs = ServiceLegsByRate(company, voucher, groups);
            // "Is this voucher a SERVICE invoice?" is a VOUCHER-level question, and the app already has exactly one
            // answer to it. It is the fallback only: where a leg declares its own supply type, that wins (below).
            var voucherIsService = GstReportSupport.IsServiceAccountingInvoice(company, voucher);
            var list = new List<ItemDto>();
            var slNo = 1;
            foreach (var g in groups)
            {
                if (serviceLegs.TryGetValue(g.Rate, out var legs) && legs.Count > 0)
                {
                    // Split the group's posted taxable + per-head tax + ITS OWN cess across ITS legs by value share,
                    // last leg absorbing the remainder — the same identity the item path and Gstr1's SAC attribution
                    // keep, so Σ AssAmt still foots to AssVal exactly and no line is invented or lost.
                    var groupValue = legs.Sum(l => l.Paisa);
                    long runV = 0, runC = 0, runS = 0, runI = 0, runCa = 0, runCn = 0;
                    for (var i = 0; i < legs.Count; i++)
                    {
                        var last = i == legs.Count - 1;
                        var v = last ? g.TaxablePaisa - runV
                            : (groupValue > 0 ? Apportion(g.TaxablePaisa, legs[i].Paisa, groupValue) : 0);
                        var c = last ? g.CgstPaisa - runC
                            : (groupValue > 0 ? Apportion(g.CgstPaisa, legs[i].Paisa, groupValue) : 0);
                        var s = last ? g.SgstPaisa - runS
                            : (groupValue > 0 ? Apportion(g.SgstPaisa, legs[i].Paisa, groupValue) : 0);
                        var ig = last ? g.IgstPaisa - runI
                            : (groupValue > 0 ? Apportion(g.IgstPaisa, legs[i].Paisa, groupValue) : 0);
                        var ca = last ? g.CessAdValoremPaisa - runCa
                            : (groupValue > 0 ? Apportion(g.CessAdValoremPaisa, legs[i].Paisa, groupValue) : 0);
                        var cn = last ? g.CessNonAdValoremPaisa - runCn
                            : (groupValue > 0 ? Apportion(g.CessNonAdValoremPaisa, legs[i].Paisa, groupValue) : 0);
                        if (!last) { runV += v; runC += c; runS += s; runI += ig; runCa += ca; runCn += cn; }

                        list.Add(Item(
                            slNo,
                            // The leg's OWN declared nature — the same GST block whose HsnSac becomes HsnCd below.
                            // IV-368: a no-block leg is admitted only on a SAC, so it is a service by construction.
                            isService: Gstr1.IsServiceSupplyLeg(legs[i].Ledger),
                            // The SAME resolver GSTR-1's Table-12 row uses; a ledger with no declared code still
                            // emits "" (unchanged) rather than a fabricated one.
                            hsnCd: Gstr1.ServiceSacOf(company, legs[i].Ledger) ?? "",
                            // A ledger leg carries VALUE, never a quantity — so the optional pair is omitted rather
                            // than declared 0 (which would make the gross-amount identity computable and false).
                            qty: null, unit: null,
                            unitPricePaisa: v, taxablePaisa: v, rateBasisPoints: g.Rate,
                            cgstPaisa: c, sgstPaisa: s, igstPaisa: ig,
                            cessRateBasisPoints: g.CessRateBasisPoints,
                            cessAdValoremPaisa: ca, cessNonAdValoremPaisa: cn));
                        slNo++;
                    }
                    continue;
                }

                // No leg declares a GST block for this rate group — a plain As-Voucher sale. Nothing states the
                // nature of the supply at line level, so the voucher-level predicate decides it.
                list.Add(Item(
                    slNo, isService: voucherIsService, hsnCd: "", qty: null, unit: null,
                    unitPricePaisa: g.TaxablePaisa, taxablePaisa: g.TaxablePaisa, rateBasisPoints: g.Rate,
                    cgstPaisa: g.CgstPaisa, sgstPaisa: g.SgstPaisa, igstPaisa: g.IgstPaisa,
                    cessRateBasisPoints: g.CessRateBasisPoints,
                    cessAdValoremPaisa: g.CessAdValoremPaisa, cessNonAdValoremPaisa: g.CessNonAdValoremPaisa));
                slNo++;
            }

            // 🔴 T1-73, THE SECOND PATH — AN EXEMPT SERVICE LEG IS A LINE OF THIS INVOICE AND MUST APPEAR ON IT.
            // ServiceLegsByRate excludes a non-taxable leg from every rate group, which is correct and must stay
            // (bucketing it would tax an exempt supply, the defect the goods discriminator exists to end). But its
            // own doc comment then concluded "it is simply not an INV-01 line", and THAT was wrong: the leg vanished
            // from the ItemList as well, so the registered invoice did not describe a supply the buyer was billed
            // for. Measured off the emitted bytes on Consultancy ₹10,000 @ 18% + EXEMPT Education ₹5,000: ONE item,
            // AssVal ₹10,000, TotInvVal ₹11,800 — against a posted party debit of ₹16,800. Understated by exactly
            // the exempt value, the same ₹-for-₹ defect as the stock path and, because Σ AssAmt agreed with AssVal,
            // the one NIC WOULD HAVE ACCEPTED. An accepted wrong invoice is worse than a refused one.
            //
            // The remedy is the shape the goods side already uses post-T1-59: the leg stays a line, bears GstRt 0
            // and no tax, and so joins AssVal without joining any rate group. NIC types the field
            // "GstRt": { "type": "number", "minimum": 0, … } (published schema, generate-irn v1.03), so 0 is in its
            // declared domain, and "Total Value of Item = Taxable Value of Item + SGST … + Other charges" makes an
            // untaxed line's TotItemVal its own value. Rule 46 requires the tax invoice to state the description and
            // value of ALL services supplied, and Rule 48(4) makes this payload that invoice.
            //
            // Appended after the rate groups, in voucher-line order, so the taxable lines' SlNo and every existing
            // byte are unchanged; a plain As-Voucher sale yields no leg here at all (ER-13 byte-identical).
            //
            // 🔴 T2-244 (wave 21 rb; IV-668) — and so does a leg TAXABLE AT 0% that bore none of the posted tax, by the
            // same shape and for the same reason (NonTaxableServiceLegs).
            foreach (var (ledger, paisa) in NonTaxableServiceLegs(company, voucher, groups))
            {
                list.Add(Item(
                    slNo,
                    // The leg's OWN declared nature and OWN SAC — the same two reads the taxable branch above makes,
                    // so a code and a flag cannot disagree between a taxed and an exempt line of one invoice.
                    isService: Gstr1.IsServiceSupplyLeg(ledger),
                    hsnCd: Gstr1.ServiceSacOf(company, ledger) ?? "",
                    qty: null, unit: null,
                    unitPricePaisa: paisa, taxablePaisa: paisa, rateBasisPoints: 0,
                    cgstPaisa: 0, sgstPaisa: 0, igstPaisa: 0,
                    cessRateBasisPoints: 0, cessAdValoremPaisa: 0, cessNonAdValoremPaisa: 0));
                slNo++;
            }
            return list;
        }

        // Item-invoice: attribute each rate group's per-head tax to its stock lines by value share (last line in the
        // group absorbs the remainder so Σ line tax == the group's posted tax exactly — mirrors Gstr1's HSN attribution).
        var singleRate = groups.Count == 1 ? groups[0].Rate : (int?)null;
        // Per-VOUCHER, so it is resolved once rather than per line (see GstReportSupport.BucketingValueLedger).
        // 🔴 Resolved UNCONDITIONALLY, not only on the multi-rate path: the per-line taxability discriminator below
        // needs it on every invoice, and it is one ancestry climb per voucher.
        var valueLedger = GstReportSupport.BucketingValueLedger(company, voucher);

        // 🔴 THE SAME COLLAPSE, AND HERE IT CARRIES RUPEES. ServiceLegsByRate below already excludes a non-taxable
        // LEDGER leg before the collapse ("bucketing it into a posted rate group would both tax an exempt supply and
        // break the payload's footing identity") — the GOODS path made exactly that mistake, because no per-line item
        // discriminator existed. On a Widget ₹50,000 @ 18% + EXEMPT Fresh Milk ₹20,000 invoice the milk line was
        // bucketed into the one 18% group and the INV-01 declared, against HSN 040110, GstRt 1800 with CgstAmt
        // ₹1,285.71 and SgstAmt ₹1,285.71 — real tax, on the IRP-registered invoice, against exempt goods; and the
        // taxed line was short by the same amount, so NIC's own item check (CGST Value = Taxable Value × GstRt / 2)
        // failed on BOTH lines. A non-taxable line is therefore kept OUT of every rate group: it stays an INV-01 line
        // (the goods are on the invoice) but bears zero tax and GstRt 0.
        // T2-208: so is a line TAXABLE AT 0%. T2-210: a service ledger taxed beside the stock is a line of its own and a member of
        // its own group, by the rule GSTR-1 Table 12 reads, so the registered invoice and the return split one tax one way.
        var split = ItemInvoiceTaxSplit.Of(company, voucher, valueLedger,
            groups.Select(g => (g.Rate, MoneyCodec.FromPaisa(g.TaxablePaisa).Amount)).ToList());
        var linesByRate = new Dictionary<int, List<VoucherInventoryLine>>();
        var nonTaxableLines = new HashSet<VoucherInventoryLine>();
        foreach (var il in inventory)
        {
            if (split.ZeroRated.Contains(il)
                || GstReportSupport.IsNonTaxableStockLine(company, voucher, valueLedger, il))
            {
                nonTaxableLines.Add(il);
                continue;
            }
            var rate = singleRate ?? LineIntegratedRate(company, voucher, valueLedger, il);
            if (!linesByRate.TryGetValue(rate, out var bucket)) linesByRate[rate] = bucket = new List<VoucherInventoryLine>();
            bucket.Add(il);
        }

        // Per-line tax AND per-line cess, both attributed WITHIN the line's own rate group. Cess used to be spread
        // across every line of the invoice from a single invoice-wide total (and, on the ledger-only path, dumped
        // entirely onto item #1). That was inert while `ces_amt_paisa` was an invented key the IRP could not read;
        // now that CesAmt/CesRt are the real NIC fields, the attribution has to track the group that actually bore
        // the cess, or "Cess Value of Item = Taxable Value of Item X Cess Rate" fails on every line.
        var tax = new Dictionary<VoucherInventoryLine, LineTax>();
        var serviceTax = new LineTax[split.ServiceLegs.Count];
        foreach (var g in groups)
        {
            // The group's members: stock lines first, then its service ledgers (none on an invoice that carries no service).
            var members = (linesByRate.TryGetValue(g.Rate, out var groupLines) ? groupLines : [])
                .Select(l => (Line: (VoucherInventoryLine?)l, Service: -1, Value: MoneyCodec.ToPaisa(l.Value)))
                .Concat(Enumerable.Range(0, split.ServiceLegs.Count)
                    .Where(i => split.ServiceLegs[i].Rate == g.Rate)
                    .Select(i => (Line: (VoucherInventoryLine?)null, Service: i,
                        Value: MoneyCodec.ToPaisa(new Money(split.ServiceLegs[i].Value)))))
                .ToList();
            if (members.Count == 0) continue;
            var groupValue = members.Sum(m => m.Value);
            // Cess is the goods': it is shared over the stock lines whenever the group has any.
            var cessCount = members.Any(m => m.Line is not null) ? members.Count(m => m.Line is not null) : members.Count;
            var cessValue = members.Take(cessCount).Sum(m => m.Value);
            long runC = 0, runS = 0, runI = 0, runCa = 0, runCn = 0;
            for (var i = 0; i < members.Count; i++)
            {
                var value = members[i].Value;
                long c, s, ig, ca = 0, cn = 0;
                if (i == members.Count - 1)
                {
                    c = g.CgstPaisa - runC; s = g.SgstPaisa - runS; ig = g.IgstPaisa - runI;
                }
                else
                {
                    c = Apportion(g.CgstPaisa, value, groupValue);
                    s = Apportion(g.SgstPaisa, value, groupValue);
                    ig = Apportion(g.IgstPaisa, value, groupValue);
                    runC += c; runS += s; runI += ig;
                }
                if (i == cessCount - 1)
                {
                    ca = g.CessAdValoremPaisa - runCa; cn = g.CessNonAdValoremPaisa - runCn;
                }
                else if (i < cessCount)
                {
                    ca = Apportion(g.CessAdValoremPaisa, value, cessValue);
                    cn = Apportion(g.CessNonAdValoremPaisa, value, cessValue);
                    runCa += ca; runCn += cn;
                }
                var share = new LineTax(c, s, ig, i < cessCount ? g.CessRateBasisPoints : 0, ca, cn);
                if (members[i].Line is { } stockLine) tax[stockLine] = share;
                else serviceTax[members[i].Service] = share;
            }
        }

        var items = new List<ItemDto>();
        var sl = 1;
        foreach (var il in inventory)
        {
            var item = company.FindStockItem(il.StockItemId);
            var t = tax.TryGetValue(il, out var found) ? found : default;
            var valuePaisa = MoneyCodec.ToPaisa(il.Value);
            // WI-10 Gap 2 follow-on: Qty/Unit describe the SAME physical quantity the print, e-way bill and GSTR-1
            // state (the line's own UQC, else quantity AND rate converted to base together — never one alone, the
            // 12× money defect). T2-176 (IV-495): a VALUE-ONLY line (no Qty, no Rate) declares NO Qty/Unit, as a
            // ledger leg does (Item's remarks: "Qty": 0 beside UnitPrice = TotAmt is a false declaration); its
            // UnitPrice is its amount, so UnitPrice = TotAmt = AssAmt = the posted line value.
            UqcDeclaration? decl = il.IsValueOnly ? null : UqcResolver.Declare(company, il, il.BilledQuantity);
            items.Add(Item(
                sl++,
                // A stock line's nature comes from the item's own GST block, which defaults to Goods — so this is
                // "N" for every existing item (ER-13) and reads the declaration rather than assuming it.
                isService: item?.Gst?.SupplyType == GstSupplyType.Services,
                // Census 6.4 (ii): the ONE hierarchy walk under SourceOfHsnSacDetails (an item declaring no HSN
                // takes its ledger's, group's or company's); "" is the NIC schema's own "not declared".
                hsnCd: GstReportSupport.HsnSacOf(company, item, valueLedger) ?? "",
                // Schema: Qty is Number(10,3) — a quantity, not millis.
                qty: decl is { } dq ? Math.Round(dq.Quantity, 3, MidpointRounding.AwayFromZero) : null,
                unit: decl is { } du ? du.Code ?? "OTH" : null,
                // The resolver only ever converts a rate into the base unit when the result lands paisa-exact —
                // where it would not (₹10/Crate of 12 = ₹0.8333…/Nos) it declares the line's own unit under "OTH"
                // with the entered rate instead. So decl.Rate is paisa-exact on EVERY path, and MoneyCodec's
                // throw-on-inexact guard is the right boundary: no rounding happens here, and the footing identity
                // Qty x UnitPrice == AssAmt holds exactly rather than within a tolerance.
                unitPricePaisa: decl is { } dr ? MoneyCodec.ToPaisa(new Money(dr.Rate)) : valuePaisa,
                taxablePaisa: valuePaisa,
                // NIC types GstRt as "the GST rate … that applies to the invoiced item", validated by
                // CGST Value = Taxable Value x GstRt / 2 and IGST Value = Taxable Value x GstRt
                // (einv-apisandbox.nic.in/version1.01/generate-irn.html). It is therefore the rate that must
                // reproduce THIS item's own attributed tax from THIS item's own AssAmt — the same figure the line
                // was bucketed by, never a fresh single-rung master read that could contradict it. 🔴 A non-taxable
                // line belongs to no group, so its rate is 0 — stating 1800 beside CgstAmt 0 would fail that very
                // check, and stating 1800 beside a smeared CgstAmt is the defect this closes.
                rateBasisPoints: nonTaxableLines.Contains(il)
                    ? 0
                    : singleRate ?? LineIntegratedRate(company, voucher, valueLedger, il),
                cgstPaisa: t.Cgst, sgstPaisa: t.Sgst, igstPaisa: t.Igst,
                cessRateBasisPoints: t.CessRateBasisPoints,
                cessAdValoremPaisa: t.CessAdValorem, cessNonAdValoremPaisa: t.CessNonAdValorem));
        }

        for (var i = 0; i < split.ServiceLegs.Count; i++)
        {
            var leg = split.ServiceLegs[i];
            var paisa = MoneyCodec.ToPaisa(new Money(leg.Value));
            var t = serviceTax[i];
            items.Add(Item(
                sl++, isService: Gstr1.IsServiceSupplyLeg(leg.Ledger), hsnCd: Gstr1.ServiceSacOf(company, leg.Ledger) ?? "",
                qty: null, unit: null, unitPricePaisa: paisa, taxablePaisa: paisa, rateBasisPoints: leg.Rate ?? 0,
                cgstPaisa: t.Cgst, sgstPaisa: t.Sgst, igstPaisa: t.Igst,
                cessRateBasisPoints: t.CessRateBasisPoints,
                cessAdValoremPaisa: t.CessAdValorem, cessNonAdValoremPaisa: t.CessNonAdValorem));
        }
        return items;
    }

    /// <summary>One inventory line's attributed share of its rate group's posted tax and cess (all paisa).</summary>
    private readonly record struct LineTax(
        long Cgst, long Sgst, long Igst, int CessRateBasisPoints, long CessAdValorem, long CessNonAdValorem);

    /// <summary>
    /// The integrated rate (basis points) an item-invoice stock line is bucketed by — and, on a multi-rate invoice,
    /// STATED as that item's <c>GstRt</c>.
    /// <para><b>T0-17: this used to read the stock item's GST block directly</b>, hard-wired to one rung of the
    /// five-rung hierarchy, so on a <c>LedgerFirst</c> book — the shipped default since T0-4 S2b — or under an
    /// HSN-dated rate window it could declare to the IRP a rate that contradicts the item's own stated tax, and a
    /// different rate than the invoice in the customer's hand. It now delegates to the ONE rule,
    /// <see cref="GstReportSupport.BucketingRateOf"/>, which resolves exactly as the posting did.</para>
    /// </summary>
    private static int LineIntegratedRate(
        Company company, Voucher voucher, Domain.Ledger? valueLedger, VoucherInventoryLine il) =>
        GstReportSupport.BucketingRateOf(company, voucher, company.FindStockItem(il.StockItemId), valueLedger);

    /// <summary>
    /// 🔴 <b>T1-79 / T1-80 / T1-81 — THE LEDGER-ONLY PATH'S PRE-FLIGHT: refuse to mint an INV-01 this document cannot
    /// lawfully carry, instead of emitting one and telling the operator to upload it.</b> Throws
    /// <see cref="InvalidOperationException"/> naming the ledger at fault; <c>GenerateEInvoiceViewModel</c> already
    /// catches that type off <see cref="BuildInv01"/> and shows the message, so each refusal reaches the operator as a
    /// correctable instruction rather than as an IRP rejection days later.
    ///
    /// <para><b>T1-80 — there were TWO footing mechanisms here and they disagreed.</b> This method already computed
    /// <see cref="GstReportSupport.IsServiceAccountingInvoice"/> and used it ONLY to pick <c>IsServc</c> "Y"/"N",
    /// discarding the reconciliation inside it; the payload's own footing was structural self-consistency (T1-73 made
    /// <c>AssVal</c> be Σ <c>ItemList.AssAmt</c> by construction — correct, necessary, and true of EVERY payload, so
    /// it says nothing about the books). The two now resolve to ONE:
    /// <see cref="GstReportSupport.ServiceProjectionFoots"/>, the same general-ledger reconciliation already trusted
    /// to gate the PRINTED tax invoice. Scoped two ways, both deliberate: only when the voucher actually has a SAC
    /// service leg (a plain As-Voucher sale has none and projects nothing, so it is untouched — ER-13), and on that
    /// one conjunct rather than the whole six-conjunct predicate, so a pre-v49 voucher that carries no
    /// <see cref="Voucher.IsAccountingInvoice"/> flag is still emitted exactly as before.</para>
    ///
    /// <para>🔴 <b>T1-79 — what the footing gate catches, measured.</b> On Consultancy ₹7,500 Cr @ 18% (CGST 675 +
    /// SGST 675) with an EXEMPT SAC leg of ₹1,000 posted <b>Dr</b>, the correct invoice is <c>AssVal</c> ₹6,500 and
    /// <c>TotInvVal</c> ₹7,850 — the posted party debit. The payload declared ₹8,500 and ₹9,850: <b>overstated by
    /// ₹2,000, twice the leg</b>, because <see cref="Gstr1.ServiceLegs"/> yields a MAGNITUDE and the correct
    /// contribution is −1,000. Σ <c>AssAmt</c> equalled <c>AssVal</c>, so the IRP would have ACCEPTED the overstated
    /// invoice — this project's own worst class of defect. The gate is a COMPLETE detector rather than a heuristic:
    /// double-entry balance means a deduction leg of D lowers the party leg by D while the magnitude projection rises
    /// by D, so the two differ by exactly 2D for every D &gt; 0 and the shape can never coincidentally foot. And there
    /// is no correct payload to emit instead — NIC types <c>"AssAmt": { "type": "number", "minimum": 0, … }</c>, so a
    /// line that subtracts cannot be expressed at all. <see cref="Gstr1.IsDeductionServiceLeg"/> is asserted here as
    /// well, so the refusal can NAME the offending ledger; the footing test alone would only say the totals disagree.
    /// </para>
    ///
    /// <para>🔴 <b>T1-81 — a blank <c>HsnCd</c> is a mandatory field left empty, and NIC leaves no room for a
    /// reading.</b> Retrieved and checked by content at
    /// <c>https://einv-apisandbox.nic.in/version1.03/generate-irn.html</c> (HTTP 200, 82,078 bytes): the item object's
    /// own <c>"required": ["SlNo","IsServc","HsnCd","UnitPrice","TotAmt","AssAmt","GstRt","TotItemVal"]</c> lists it
    /// for EVERY line unconditionally — there is no conditional limb — and it is typed
    /// <c>"HsnCd": { "type": "string", "minLength": 4, "maxLength": 8,
    /// "pattern": "^(?!0+$)([0-9]{4}|[0-9]{6}|[0-9]{8})$" }</c>, which <c>""</c> fails on all three counts. The same
    /// page's validations say it in prose: <i>"Each item needs to have valid HSN code with at least 4 digits. HSN Code
    /// should be valid as per the GST master."</i> So the payload is refused rather than emitted.
    ///
    /// <para><b>Scoped to a ledger that DECLARES a GST block, and that line is drawn on the domain model rather than
    /// on convenience.</b> Where a ledger carries a <c>SalesPurchaseGst</c> block with a blank <c>HsnSac</c> (both the
    /// taxable and the exempt service branches) the SAC is a field the operator can fill, so a blank is a correctable
    /// master-data defect and naming the ledger is actionable. The plain As-Voucher synthetic line is NOT touched: its
    /// sales ledger declares no GST block at all, so there is nowhere in the model to put a code, and refusing would
    /// remove the ability to e-invoice a plain ledger-only sale outright. That remains the standing, documented
    /// divergence pinned by
    /// <c>EInvoiceInv01SchemaConformanceTests.PINNED_an_income_ledger_with_no_declared_HSN_or_SAC_still_emits_an_empty_HsnCd</c>,
    /// and withdrawing a shipped capability is a user decision, not this writer's.</para></para>
    /// </summary>
    private static void RefuseUnregistrableLedgerInvoice(Company company, Voucher voucher)
    {
        var sawServiceLeg = false;

        foreach (var (ledger, _, side) in Gstr1.ServiceLegs(company, voucher))
        {
            sawServiceLeg = true;

            // T1-79 — named, so the operator learns WHICH leg is wrong rather than that the totals disagree.
            if (Gstr1.IsDeductionServiceLeg(company, voucher, side))
                throw new InvalidOperationException(
                    $"'{ledger.Name}' is posted on the {side} side, which reduces this invoice rather than adding to " +
                    "it. An e-invoice line cannot carry a negative assessable value (the NIC INV-01 schema types " +
                    "AssAmt with a minimum of 0), so this voucher cannot be registered as it stands. Record the " +
                    "reduction as a credit note against the invoice instead.");

            // T1-81 — the ledger declares a GST block, so the HSN/SAC is a field that can be filled.
            // Census 6.4 / IV-254 (wave 10): the code is the HIERARCHY's answer (ledger, then its group, then the
            // company), so this refuses only when NO rung declares one — a ledger under a group declaring 998311
            // registers with HsnCd 998311 instead of being refused.
            var sac = Gstr1.ServiceSacOf(company, ledger);
            if (sac is null)
                throw new InvalidOperationException(
                    $"'{ledger.Name}' declares no HSN/SAC code, and neither does its group nor the company. The NIC INV-01 schema makes HsnCd mandatory on every " +
                    "item line (minimum 4 digits), so an e-invoice cannot be generated for this voucher. Enter the " +
                    $"HSN/SAC on the '{ledger.Name}' ledger and generate it again.");

            // T2-57 — and a code that is PRESENT but which BOTH of NIC's published sources refuse (see IsNicHsnCode,
            // which records the two and their disagreement). The guard above tested only null-or-whitespace, so
            // `0000` — enterable through the master editor, which checks 4/6/8-and-all-digits and nothing more — was
            // emitted verbatim into a payload the IRP must reject.
            if (!IsNicHsnCode(sac))
                throw new InvalidOperationException(
                    $"'{ledger.Name}' declares the HSN/SAC code '{sac}', which NIC refuses for a service line: a " +
                    "service HSN/SAC is 4, 5 or 6 digits (8 is accepted for goods), and it may not be all zeros. " +
                    $"Correct the HSN/SAC on the '{ledger.Name}' ledger and generate it again.");
        }

        // T2-185 (5), wave 14 (IV-401) — the document the print DEMOTES from "Tax Invoice" (a leg declaring a taxable
        // supply at a non-zero or unresolved rate, with no GST posted on it) is refused here too, naming the ledger,
        // through the SAME predicate (GstReportSupport.UntaxedDeclaredTaxableServiceLeg). It used to emit AssVal 0 and
        // an EMPTY ItemList: the leg joined no posted rate group and was not a non-taxable leg either, so it vanished.
        // NIC, einv-apisandbox.nic.in/version1.03/generate-irn.html, "Validations on Items" (opened by content
        // 2026-12-02): "a minimum of 1 item should be available". Deliberately NOT a general empty-ItemList refusal:
        // the zero-rated export's empty ItemList is a separately PINNED user decision
        // (EInvoiceInv01SchemaConformanceTests.PINNED_a_zero_rated_export_emits_no_item_lines_at_all).
        if (sawServiceLeg && GstReportSupport.UntaxedDeclaredTaxableServiceLeg(company, voucher) is { } untaxed)
            throw new InvalidOperationException(
                $"'{untaxed.Name}' declares a taxable supply, but this voucher posted no GST on it, so it is not a tax " +
                "invoice and an e-invoice cannot be generated from it. Alter the voucher so that it charges the GST " +
                $"due, or record the GST rate details on '{untaxed.Name}' (or its group) and enter the invoice again.");

        // T1-80 — the ONE footing mechanism, and the only reconciliation of this document against the books. Scoped
        // to a voucher that actually projects service legs (a plain As-Voucher sale projects none).
        if (sawServiceLeg && !GstReportSupport.ServiceProjectionFoots(company, voucher))
            throw new InvalidOperationException(
                "This voucher's service legs and posted tax do not add up to the amount recorded against the party, " +
                "so an e-invoice generated from it would state a different total from the books. Correct the voucher " +
                "before generating an e-invoice.");
    }

    /// <summary>
    /// 🔴 <b>T2-57 — an <c>HsnCd</c> that NIC's OWN TWO PUBLISHED SOURCES BOTH refuse. Only those.</b>
    /// <para><b>The two sources, both retrieved and checked by content, and they DISAGREE.</b>
    /// (a) The v1.03 JSON schema at <c>https://einv-apisandbox.nic.in/version1.03/generate-irn.html</c> (HTTP 200,
    /// 82,078 bytes) types the item field <c>"HsnCd": { "type": "string", "minLength": 4, "maxLength": 8,
    /// "pattern": "^(?!0+$)([0-9]{4}|[0-9]{6}|[0-9]{8})$" }</c> — on its face 4, 6 or 8 digits only.
    /// (b) The NIC schema workbook <c>https://einvoice1.gst.gov.in/Documents/EInvoice_Schema.xlsx</c> (HTTP 200,
    /// 198,376 bytes, sheet "Validations" rule 2) says instead: <i>"Each item needs to have valid HSN code with at
    /// least 4 digits. That is, items of goods type should be 4 or 6 or 8 digits and <b>items of service type should
    /// be 4 or 5 or 6 digits</b>. HSN Code should be valid as per the GST master."</i> That workbook's own Schema
    /// sheet gives <c>HsnCd</c> <c>maxLength: 8</c> and <b>NO pattern at all</b>.</para>
    /// <para>🔴 <b>This predicate is read ONLY on service lines</b> (its single caller walks
    /// <c>Gstr1.ServiceLegs</c>, every one of which is emitted <c>IsServc: "Y"</c>), which is exactly where the two
    /// sources conflict: a <b>5-digit</b> service code is admitted by (b) and rejected by (a)'s pattern, and an
    /// <b>8-digit</b> one is admitted by (a) and excluded by (b)'s service clause. <b>So the rule here is to refuse
    /// only what BOTH sources refuse</b> — length outside {4,5,6,8}, a non-ASCII-digit character (both (a)'s
    /// <c>[0-9]</c> and (b)'s "digits"), or all zeros (<c>(?!0+$)</c> in (a); not in the GST master for (b)).
    /// Refusing a length either source accepts would make a LEGITIMATE voucher unregistrable — the same harm as the
    /// burnt-document-number defect this pre-flight path already had to fix — so it is not this writer's to refuse.
    /// Validity against the GST master itself is NOT checked here: we hold no master, and inventing one would refuse
    /// real codes.</para>
    /// <para><b>Deliberately NOT folded into <see cref="Gstr1.ServiceSacOf"/>.</b> That resolver is also read by
    /// <c>VoucherPrintProjector</c> for the PRINTED invoice's HSN column, and narrowing it would silently blank a
    /// code off paper to fix a portal payload — a bigger change than the defect. The payload's own writer owns the
    /// payload's own rule.</para>
    /// </summary>
    private static bool IsNicHsnCode(string code) =>
        code.Length is 4 or 5 or 6 or 8 && code.All(char.IsAsciiDigit) && code.Any(ch => ch != '0');

    /// <summary>
    /// The TAXABLE service-income ledger legs of a ledger-only voucher, bucketed into the posted rate group each
    /// belongs to — the e-invoice mirror of <c>Gstr1.AccumulateServiceHsn</c>'s bucketing, reading the SAME
    /// <see cref="Gstr1.ServiceLegs"/> definition so the payload's <c>HsnCd</c> cannot drift from the SAC the return
    /// files.
    /// <para>A NON-taxable (exempt/nil/non-GST) leg is deliberately excluded <b>from every rate group</b>: it
    /// contributed nothing to the posted tax, so bucketing it into a posted group would both tax an exempt supply and
    /// break the payload's footing identity. <b>🔴 T1-73 CORRECTION: this exclusion is right, but the conclusion that
    /// used to be written here — "it is simply not an INV-01 line" — was WRONG, and it cost ₹-for-₹.</b> The leg
    /// disappeared from the <c>ItemList</c> as well, so on Consultancy ₹10,000 @ 18% + EXEMPT Education ₹5,000 the
    /// emitted payload carried ONE item and declared <c>TotInvVal</c> ₹11,800 against a posted party debit of
    /// ₹16,800 — the registered tax invoice understating the invoice by exactly the exempt value, and (because
    /// Σ <c>AssAmt</c> agreed with <c>AssVal</c>) understating it in a form NIC would have ACCEPTED. The leg is now
    /// emitted by <see cref="NonTaxableServiceLegs"/> as a <c>GstRt</c> 0, zero-tax line — the same shape the goods
    /// path uses for exempt stock — which keeps it out of every rate group while putting its value on the document.
    /// Reporting the exempt value through GSTR-1's exempt bucket is a RETURN obligation and was never a substitute
    /// for describing the supply on the invoice itself (Rule 46 with Rule 48(4)).</para>
    /// <para>Empty for a plain As-Voucher sale, which is what keeps that path byte-identical.</para>
    /// </summary>
    private static Dictionary<int, List<(Domain.Ledger Ledger, long Paisa)>> ServiceLegsByRate(
        Company company, Voucher voucher, IReadOnlyList<RateGroup> groups)
    {
        var byRate = new Dictionary<int, List<(Domain.Ledger, long)>>();
        // Single-rate collapse, scoped to TAXABLE legs only (a non-taxable leg is never a group member).
        var singleRate = groups.Count == 1 ? groups[0].Rate : (int?)null;
        var zeroRated = ZeroRatedServiceLegs(company, voucher, groups);
        // T1-79 sweep: magnitudes, and safely so — RefuseUnregistrableLedgerInvoice has already run for this voucher
        // (BuildItems calls it before this method), so no deduction leg can reach here.
        foreach (var leg in Gstr1.ServiceLegs(company, voucher))
        {
            var (ledger, value, _) = leg;
            if (Gstr1.IsNonTaxableServiceLedger(company, voucher, ledger)) continue;
            // 🔴 T2-244 — a leg taxable at 0% that bore no tax is a member of no posted group either. It used to take
            // the one posted rate through the single-rate collapse below, and with it a share of another leg's tax.
            if (zeroRated.Remove(leg)) continue;
            // T0-17: the ONE bucketing rule, not a direct read of the ledger's SAC block. A leg whose declared rate
            // and whose RESOLVED rate differ (an HSN/SAC-dated window) used to leave its posted group unmatched, and
            // that group then fell through to the synthetic HsnCd "" item below — an INV-01 line declaring a supply
            // with no SAC at all, beside another line whose stated tax contradicted its own assessable amount.
            var rate = singleRate ?? GstReportSupport.BucketingRateOf(company, voucher, item: null, ledger);
            if (!byRate.TryGetValue(rate, out var list)) byRate[rate] = list = new List<(Domain.Ledger, long)>();
            list.Add((ledger, MoneyCodec.ToPaisa(new Money(value))));
        }
        return byRate;
    }

    /// <summary>
    /// The <b>NON-taxable</b> service/income ledger legs of a ledger-only voucher, in voucher-line order — the exact
    /// complement of <see cref="ServiceLegsByRate"/>, taken over the SAME <see cref="Gstr1.ServiceLegs"/> definition
    /// and discriminated by the SAME <see cref="Gstr1.IsNonTaxableServiceLedger"/> predicate, so no leg of an invoice
    /// can fall into both sets or into neither (T1-73).
    /// <para>Each becomes an INV-01 line bearing <c>GstRt</c> 0 and no tax, which is what lets its value join
    /// <c>ValDtls.AssVal</c> without joining a posted rate group. Yields nothing for a plain As-Voucher sale, whose
    /// sales ledger declares no GST block at all, so that path stays byte-identical (ER-13).</para>
    /// <para>🔴 <b>T2-244 (wave 21, track rb; IV-668) — and the legs TAXABLE AT 0% that bore none of the posted tax</b>
    /// (<see cref="ZeroRatedServiceLegs"/>). They are tested here by the same two steps, in the same order, as
    /// <see cref="ServiceLegsByRate"/> tests them, so the two methods still split every leg between them. Measured before:
    /// Consulting 1,000.01 at 18% with freight 77.77 at 0%, to a Surat buyer, was written as 998313 <c>AssAmt</c> 927.85
    /// with IGST 167.01 and 996511 <c>AssAmt</c> 72.16 at <c>GstRt</c> 18 with IGST 12.99, <c>TotInvVal</c> 1,180.01,
    /// against a party debit of 1,257.78. Now each line states the value posted to its ledger, the freight is at rate 0
    /// with no tax, and <c>TotInvVal</c> is the party's debit.</para>
    /// </summary>
    private static IEnumerable<(Domain.Ledger Ledger, long Paisa)> NonTaxableServiceLegs(
        Company company, Voucher voucher, IReadOnlyList<RateGroup> groups)
    {
        var zeroRated = ZeroRatedServiceLegs(company, voucher, groups);
        // T1-79 sweep: magnitudes, and safely so — see ServiceLegsByRate. This was the site where a ServiceLegs
        // magnitude FIRST became an INV-01 line's own value and flowed straight into ValDtls, which is what turned a
        // latent sign-blindness into an overstated registered invoice; RefuseUnregistrableLedgerInvoice now runs
        // before it.
        foreach (var leg in Gstr1.ServiceLegs(company, voucher))
            if (Gstr1.IsNonTaxableServiceLedger(company, voucher, leg.Ledger) || zeroRated.Remove(leg))
                yield return (leg.Ledger, MoneyCodec.ToPaisa(new Money(leg.Value)));
    }

    /// <summary>
    /// 🔴 <b>T2-244 — the service legs taxable at 0% that bore none of the tax the voucher posted</b>, as
    /// <see cref="ItemInvoiceTaxSplit.ZeroRatedLegsWithoutStock"/> finds them: the rule GSTR-1 Table 12 and GSTR-3B
    /// 3.1(c) already read, called and not copied, so the registered invoice and the returns cannot split one tax two
    /// ways. A ledger set to 0% after it was taxed is not among them (the posted taxable value says it bore tax).
    /// <para>A fresh list on every call: the callers take legs out of it as they match them, so two legs of one ledger
    /// and one value are counted twice and no more.</para>
    /// </summary>
    private static List<(Domain.Ledger Ledger, decimal Value, DrCr Side)> ZeroRatedServiceLegs(
        Company company, Voucher voucher, IReadOnlyList<RateGroup> groups) =>
        ItemInvoiceTaxSplit.ZeroRatedLegsWithoutStock(
            company, voucher, MoneyCodec.FromPaisa(groups.Sum(g => g.TaxablePaisa)).Amount).ToList();

    /// <summary>Delegates to <see cref="ProRata.Paisa"/> — the ONE apportionment rule (drift lock D1).</summary>
    private static long Apportion(long total, long value, long totalValue) =>
        ProRata.Paisa(total, value, totalValue);

    /// <summary>
    /// Per-(integrated rate) posted head totals + taxable + <b>that group's own compensation cess</b>, read off the
    /// tax lines (ER-9). Reverse-charge lines are excluded (consistent with
    /// <see cref="GstReportSupport.InvoiceTaxableValue"/>).
    ///
    /// <para><b>How a Cess line is matched to its GST rate group, and why it is not by rate.</b> A cess line's own
    /// <see cref="GstLineTax.RateBasisPoints"/> is the CESS rate, not the GST rate, so
    /// <see cref="GstReportSupport.IntegratedRateOf"/> cannot key it. <c>GstService.ComputeInvoiceTax</c> posts, for
    /// each rate group in order, that group's heads and then <b>immediately</b> its cess ("one entry line per rate
    /// group, on the same side as the GST heads"), and <c>entry_lines</c> is loaded
    /// <c>ORDER BY line_order, id</c> — so a cess line belongs to the most recent preceding group, and that holds
    /// across a database round-trip. A cess line seen before any head (a hand-keyed voucher) is buffered and
    /// attributed to the first group that appears, so it can never be silently dropped from the item lines while
    /// still counting in <c>CesVal</c>.</para>
    ///
    /// <para><b>Ad-valorem vs not is also a pure read.</b> The engine stamps the cess line's rate with the group's
    /// "representative ad-valorem bp (0 for specific/RSP)" — its own words — so a positive rate means the cess is
    /// ad-valorem (<c>CesAmt</c> + <c>CesRt</c>) and zero means it is not (<c>CesNonAdvlAmt</c>). Nothing is
    /// recomputed from the item masters.</para>
    /// </summary>
    private static IReadOnlyList<RateGroup> ReadRateGroups(Voucher voucher)
    {
        var byRate = new Dictionary<int, Acc>();
        int? lastRate = null;
        var pendingCess = new List<GstLineTax>();
        var pendingCessPaisa = new List<long>();

        foreach (var line in voucher.Lines)
        {
            if (line.Gst is not { } g || g.IsReverseCharge) continue;
            var amount = MoneyCodec.ToPaisa(line.Amount);

            if (g.TaxHead == GstTaxHead.Cess)
            {
                if (lastRate is int key) AddCess(key, g, amount);
                else { pendingCess.Add(g); pendingCessPaisa.Add(amount); }
                continue;
            }

            var rate = GstReportSupport.IntegratedRateOf(g, line.Amount);
            var cur = byRate.TryGetValue(rate, out var acc) ? acc : default;
            cur.Taxable = Math.Max(cur.Taxable, MoneyCodec.ToPaisa(g.TaxableValue));
            switch (g.TaxHead)
            {
                case GstTaxHead.Central: cur.Cgst += amount; break;
                case GstTaxHead.State: cur.Sgst += amount; break;
                case GstTaxHead.Integrated: cur.Igst += amount; break;
                default: continue;
            }
            byRate[rate] = cur;
            lastRate = rate;

            // Flush any cess that arrived before the first head onto the first group we see.
            for (var i = 0; i < pendingCess.Count; i++) AddCess(rate, pendingCess[i], pendingCessPaisa[i]);
            pendingCess.Clear();
            pendingCessPaisa.Clear();
        }

        return byRate
            .OrderBy(kv => kv.Key)
            .Select(kv => new RateGroup(
                kv.Key, kv.Value.Cgst, kv.Value.Sgst, kv.Value.Igst, kv.Value.Taxable,
                kv.Value.CessRateBasisPoints, kv.Value.CessAdValorem, kv.Value.CessNonAdValorem))
            .ToList();

        void AddCess(int rate, GstLineTax g, long amount)
        {
            var cur = byRate.TryGetValue(rate, out var acc) ? acc : default;
            if (g.RateBasisPoints > 0)
            {
                cur.CessAdValorem += amount;
                cur.CessRateBasisPoints = g.RateBasisPoints;
            }
            else cur.CessNonAdValorem += amount;
            byRate[rate] = cur;
        }
    }

    private struct Acc
    {
        public long Cgst, Sgst, Igst, Taxable, CessAdValorem, CessNonAdValorem;
        public int CessRateBasisPoints;
    }

    // Phase 9 slice 5: the ring-fenced posted-cess total is read via the ONE shared GstReportSupport.PostedCessTotal helper
    // so this writer and the e-Way consignment-value / EWayBillJson writers can never drift (risk #1). Converting the
    // summed decimal-rupee total to paisa is exact (Σ amount × 100 == Σ (amount × 100) for paisa-exact amounts), so the
    // emitted bytes are unchanged from the previous per-line paisa fold.
    private static long ReadCessTotalPaisa(Voucher voucher) =>
        MoneyCodec.ToPaisa(GstReportSupport.PostedCessTotal(voucher));

    private static byte[] Serialize(object dto)
    {
        var json = JsonSerializer.Serialize(dto, dto.GetType(), Options);
        return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(json);
    }

    private static byte[] SerializeArray(IReadOnlyList<Inv01Dto> dtos)
    {
        var json = JsonSerializer.Serialize(dtos, Options);
        return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(json);
    }

    private readonly record struct RateGroup(
        int Rate, long CgstPaisa, long SgstPaisa, long IgstPaisa, long TaxablePaisa,
        int CessRateBasisPoints, long CessAdValoremPaisa, long CessNonAdValoremPaisa);

    // ------------------------------------------------------------------ INV-01 DTOs (fixed property order)

    // Property order follows the workbook's published Sample JSON. It is fixed (determinism, ER-10) but carries no
    // statutory meaning — the schema is an object model, not a positional one.

    private sealed record Inv01Dto
    {
        [JsonPropertyName("Version")] public required string Version { get; init; }
        [JsonPropertyName("TranDtls")] public required TranDtlsDto TranDtls { get; init; }
        [JsonPropertyName("DocDtls")] public required DocDtlsDto DocDtls { get; init; }
        [JsonPropertyName("SellerDtls")] public required SellerDtlsDto SellerDtls { get; init; }
        [JsonPropertyName("BuyerDtls")] public required BuyerDtlsDto BuyerDtls { get; init; }
        [JsonPropertyName("ItemList")] public required IReadOnlyList<ItemDto> ItemList { get; init; }
        [JsonPropertyName("ValDtls")] public required ValDtlsDto ValDtls { get; init; }
    }

    /// <summary>required: [TaxSch, SupTyp].</summary>
    private sealed record TranDtlsDto
    {
        [JsonPropertyName("TaxSch")] public required string TaxSch { get; init; }
        [JsonPropertyName("SupTyp")] public required string SupTyp { get; init; }
        [JsonPropertyName("RegRev")] public required string RegRev { get; init; }
    }

    /// <summary>required: [Typ, No, Dt]. <c>Dt</c> is DD/MM/YYYY.</summary>
    private sealed record DocDtlsDto
    {
        [JsonPropertyName("Typ")] public required string Typ { get; init; }
        [JsonPropertyName("No")] public required string No { get; init; }
        [JsonPropertyName("Dt")] public required string Dt { get; init; }
    }

    /// <summary>The schema's required list is [Gstin, LglNm, Addr1, Loc, Pin, Stcd]; the name/address members have no
    /// source in this domain model and are omitted rather than fabricated (see the type remarks).</summary>
    private sealed record SellerDtlsDto
    {
        [JsonPropertyName("Gstin")] public string? Gstin { get; init; }
        [JsonPropertyName("Stcd")] public string? Stcd { get; init; }
    }

    /// <summary>The schema's required list is [Gstin, LglNm, Pos, Addr1, Loc, Stcd]. <c>Pos</c> is the place-of-supply
    /// state code, which decides intra vs inter-state ("Validations", rule 24).</summary>
    private sealed record BuyerDtlsDto
    {
        [JsonPropertyName("Gstin")] public string? Gstin { get; init; }
        [JsonPropertyName("Pos")] public string? Pos { get; init; }
        [JsonPropertyName("Stcd")] public string? Stcd { get; init; }
    }

    /// <summary>required: [SlNo, IsServc, HsnCd, UnitPrice, TotAmt, AssAmt, GstRt, TotItemVal]. <c>SlNo</c> is a
    /// <b>string</b> (maxLength 6). Amounts are rupees; <c>Qty</c> a quantity; <c>GstRt</c>/<c>CesRt</c> percents.</summary>
    private sealed record ItemDto
    {
        [JsonPropertyName("SlNo")] public required string SlNo { get; init; }
        [JsonPropertyName("IsServc")] public required string IsServc { get; init; }
        [JsonPropertyName("HsnCd")] public required string HsnCd { get; init; }
        // Qty and Unit are OPTIONAL in the schema (absent from the ItemList[] `required` list) and are OMITTED —
        // not written as null — where the line carries no quantity. A per-property WhenWritingNull overrides the
        // writer's global JsonIgnoreCondition.Never, which is what keeps the mandatory members' nulls visible to
        // the conformance guard while these two simply disappear.
        [JsonPropertyName("Qty")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public decimal? Qty { get; init; }
        [JsonPropertyName("Unit")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Unit { get; init; }
        [JsonPropertyName("UnitPrice")] public decimal UnitPrice { get; init; }
        [JsonPropertyName("TotAmt")] public decimal TotAmt { get; init; }
        [JsonPropertyName("AssAmt")] public decimal AssAmt { get; init; }
        [JsonPropertyName("GstRt")] public decimal GstRt { get; init; }
        [JsonPropertyName("IgstAmt")] public decimal IgstAmt { get; init; }
        [JsonPropertyName("CgstAmt")] public decimal CgstAmt { get; init; }
        [JsonPropertyName("SgstAmt")] public decimal SgstAmt { get; init; }
        [JsonPropertyName("CesRt")] public decimal CesRt { get; init; }
        [JsonPropertyName("CesAmt")] public decimal CesAmt { get; init; }
        [JsonPropertyName("CesNonAdvlAmt")] public decimal CesNonAdvlAmt { get; init; }
        [JsonPropertyName("TotItemVal")] public decimal TotItemVal { get; init; }
    }

    /// <summary>required: [AssVal, TotInvVal]. All members are the schema's rupee <c>Number(14,2)</c>.</summary>
    private sealed record ValDtlsDto
    {
        [JsonPropertyName("AssVal")] public decimal AssVal { get; init; }
        [JsonPropertyName("CgstVal")] public decimal CgstVal { get; init; }
        [JsonPropertyName("SgstVal")] public decimal SgstVal { get; init; }
        [JsonPropertyName("IgstVal")] public decimal IgstVal { get; init; }
        [JsonPropertyName("CesVal")] public decimal CesVal { get; init; }
        [JsonPropertyName("TotInvVal")] public decimal TotInvVal { get; init; }
    }
}
