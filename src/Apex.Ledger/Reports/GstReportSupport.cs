using Apex.Ledger.Domain;
using Apex.Ledger.Services;

namespace Apex.Ledger.Reports;

/// <summary>
/// Shared read-only primitives for the GST report projections (phase4-gst-requirements RQ-20..RQ-24; ER-7).
/// Every GST report reads the <b>posted</b> tax straight off the tax <see cref="EntryLine"/>s'
/// <see cref="GstLineTax"/> metadata — the head, the applied rate, the taxable value the tax was computed on,
/// and the line's own <see cref="EntryLine.Amount"/> (the tax) — so the returns never recompute tax; they
/// reconcile to the tax-ledger postings by construction. A voucher's <b>direction</b> (outward vs inward) is
/// derived from its type's base type (DP-11): Sales/Credit-Note ⇒ outward (Output tax), Purchase/Debit-Note ⇒
/// inward (Input tax). Cancelled and post-dated-after-<c>to</c> vouchers are excluded via
/// <see cref="LedgerBalances.CountsAsOf(Voucher, DateOnly, VoucherBaseType?)"/> — the same filter the balances
/// use — so a report over the tax lines foots to the ledger postings.
/// </summary>
public static class GstReportSupport
{
    /// <summary>
    /// The GST direction implied by a voucher base type (DP-11), or <c>null</c> for a base type that never
    /// carries GST (contra/payment/receipt/journal/order/inventory/payroll). Sales &amp; Credit-Note are
    /// <b>outward</b> (an outward supply, Output tax → GSTR-1 / GSTR-3B §3.1); Purchase &amp; Debit-Note are
    /// <b>inward</b> (Input tax / ITC → GSTR-3B §4).
    /// </summary>
    public static GstTaxDirection? DirectionOf(VoucherBaseType baseType) => baseType switch
    {
        VoucherBaseType.Sales or VoucherBaseType.CreditNote => GstTaxDirection.Output,
        VoucherBaseType.Purchase or VoucherBaseType.DebitNote => GstTaxDirection.Input,
        _ => null,
    };

    /// <summary>
    /// Enumerates the posted vouchers that carry GST in the window <c>[from, to]</c> on the requested
    /// <paramref name="direction"/> (outward or inward), already filtered for cancelled / optional / provisional
    /// / post-dated-after-<paramref name="to"/> (via <see cref="LedgerBalances.CountsAsOf(Voucher, DateOnly,
    /// VoucherBaseType?)"/>) and the lower date bound. Each yielded voucher has at least one tax
    /// (<see cref="GstLineTax"/>) line. GST-off companies yield nothing.
    /// </summary>
    public static IEnumerable<(Voucher Voucher, VoucherType Type)> PostedGstVouchers(
        Company company, DateOnly from, DateOnly to, GstTaxDirection direction, Guid? registrationId = null)
    {
        foreach (var pair in PostedDirectionalVouchers(company, from, to, direction, registrationId))
            if (pair.Voucher.Lines.Any(l => l.HasGst))
                yield return pair;
    }

    /// <summary>
    /// The registration a voucher is recorded under (census 6.23), normalised: a <c>null</c>
    /// <see cref="Voucher.GstRegistrationId"/> — which is every voucher in every pre-v61 book — reads as the
    /// company's own first registration, <see cref="GstRegistration.PrimaryId"/>.
    /// </summary>
    public static Guid RegistrationOf(Voucher voucher) =>
        voucher.GstRegistrationId ?? GstRegistration.PrimaryId;

    /// <summary>
    /// 🔴 <b>The guard that makes a wrong filed document impossible rather than merely unlikely (census 6.23).</b>
    /// Once a company holds more than one GST registration, folding a return over ALL its vouchers would merge two
    /// States' supplies into one document filed against one GSTIN. Every GST projection funnels through
    /// <see cref="PostedDirectionalVouchers"/>, so the refusal is placed there, once, rather than trusted to each
    /// report remembering to scope itself.
    ///
    /// <para><b>Single-registration books are completely unaffected</b> — <c>IsMultiRegistration</c> is false, so
    /// this never throws and the unscoped call yields exactly what it yielded at v60 (ER-13).</para>
    /// </summary>
    /// <exception cref="InvalidOperationException">The company holds multiple registrations and the caller named
    /// none.</exception>
    private static void EnsureRegistrationScoped(Company company, Guid? registrationId)
    {
        if (registrationId is not null) return;
        if (company.Gst is not { IsMultiRegistration: true }) return;

        throw new InvalidOperationException(
            "This company holds multiple GST registrations, so a GST return must name the registration it is " +
            "filed for. Select a registration (F3 — Company/Tax Registration) and run the report again. " +
            "A return folded over every registration would combine supplies made under different GSTINs into a " +
            "single filed document.");
    }

    /// <summary>
    /// Enumerates <b>all</b> posted vouchers in the window <c>[from, to]</c> on the requested
    /// <paramref name="direction"/> — including exempt/nil supplies that carry <b>no</b> tax line — already
    /// filtered for cancelled / optional / provisional / post-dated-after-<paramref name="to"/> and the lower
    /// date bound. GSTR-1 uses this so exempt outward supplies still appear in the HSN summary and exempt
    /// bucket; the taxable ones are the subset with a tax line. GST-off companies yield nothing.
    /// </summary>
    public static IEnumerable<(Voucher Voucher, VoucherType Type)> PostedDirectionalVouchers(
        Company company, DateOnly from, DateOnly to, GstTaxDirection direction, Guid? registrationId = null)
    {
        if (!company.GstEnabled) yield break;

        // v61 (census 6.23): refuse an unscoped return on a multi-registration company BEFORE yielding anything,
        // so no caller can consume a partially-correct sequence. Single-registration books never reach the throw.
        EnsureRegistrationScoped(company, registrationId);

        // Normalise the requested scope once: naming the primary explicitly and leaving it null mean the same
        // thing, and every pre-v61 voucher stores null.
        var scope = registrationId is { } req ? (Guid?)(req == Guid.Empty ? GstRegistration.PrimaryId : req) : null;

        foreach (var v in company.Vouchers)
        {
            if (v.Date < from) continue;
            var type = company.FindVoucherType(v.TypeId);
            if (type is null) continue;
            if (DirectionOf(type.BaseType) != direction) continue;
            if (!LedgerBalances.CountsAsOf(v, to, type.BaseType)) continue; // cancelled/post-dated/date filter
            if (scope is { } s && RegistrationOf(v) != s) continue;         // v61: fold over ONE registration
            yield return (v, type);
        }
    }

    /// <summary>The party ledger's <b>recorded</b> GST State code on a voucher, or <c>null</c> when the voucher has no
    /// party, the party has no GST block, or the block records no State. Deliberately NOT whitespace-normalised — the
    /// stored value is what every consumer must see, and <see cref="RoutingOf(Company, string?, Guid?)"/> is the one place
    /// that decides what a blank one means.</summary>
    private static string? PartyStateCodeOf(Company company, Voucher voucher) =>
        voucher.PartyId is Guid pid && company.FindLedger(pid)?.PartyGst?.StateCode is { } code ? code : null;

    /// <summary>
    /// The place-of-supply state code for a voucher (DP-7): the party ledger's recorded GST state, falling back
    /// to the issuing registration's State (<see cref="SupplierStateCodeOf(Company, Voucher)"/>) for a walk-in with no recorded state. Used to label GSTR-1 rows.
    /// <para>This IS the IGST s.10(1)(ca) ladder — "the location as per the address of the said person recorded in the
    /// invoice, and the location of the supplier where the address … is not recorded" — so it is the DERIVATION.
    /// A document that has already been ISSUED needs <see cref="IssuedPlaceOfSupply"/> instead, which reconciles this
    /// ladder against the tax the voucher actually posted.</para>
    /// </summary>
    public static string? PlaceOfSupply(Company company, Voucher voucher) =>
        PartyStateCodeOf(company, voucher) ?? SupplierStateCodeOf(company, voucher);

    /// <summary>
    /// <b>THE ONE intra/inter routing rule (drift lock D8).</b> <c>true</c> = inter-state (IGST), <c>false</c> =
    /// intra-state (CGST+SGST), and <b><c>null</c> = the book cannot route this supply at all</b> because it does not
    /// declare its own home State.
    ///
    /// <para><b>Why <c>null</c> and not <c>false</c>.</b> The statute closes every gap on the RECIPIENT's side by
    /// falling back to "the location of the supplier" — IGST s.10(1)(ca) for goods to an unregistered person,
    /// s.12(2)(b)(ii) for domestic services, the s.13(2) proviso for cross-border services. It has no answer for a
    /// missing SUPPLIER location, because a registered supplier always has one (the first two digits of its GSTIN
    /// <i>are</i> its State code). "No home State" is therefore a data-integrity scenario, not a statutory one, and
    /// <c>false</c> would not be the statute's default applied to an unknown — it would be the positive assertion
    /// "the place of supply is the home State" made while the home State is precisely what is missing. Sourced in
    /// <c>docs/diverged-rules-de-place-of-supply-grounding.md</c> §4–§5.</para>
    ///
    /// <para><b>The shape is a nullable <c>bool</c> for the same reason
    /// <see cref="PostedForwardRouting"/> is</b> — see its note: that method used to be a plain <c>bool</c> with "no
    /// tax leg" collapsing into "intra-state", and the fix was to admit a third answer rather than invent a default.
    /// This is the identical problem one rung up, and a nullable composes with it at the print path with no
    /// conversion layer.</para>
    ///
    /// <para><b>Unchanged from <c>GstService.IsInterState</c>, the rule this is extracted from:</b> a
    /// null/blank/whitespace party State is <c>false</c> (intra) — the s.10(1)(ca) fallback with a KNOWN supplier
    /// location, DP-8 — and the comparison is <see cref="StringComparison.Ordinal"/> on the untrimmed codes.</para>
    ///
    /// <para><b>🔴 CHANGED from the OTHER copy this replaces — <c>EWayBillService</c>'s private
    /// <c>IsInterState</c> — on a SECOND axis, and it changes a statutory e-Way answer. Stated here because the
    /// first draft of this note said "unchanged" flatly and that was true of only one of the two.</b> That copy read
    /// <see cref="PlaceOfSupply"/>, whose <c>StateCode is { } code</c> pattern matches a <b>non-null EMPTY or
    /// WHITESPACE</b> string, and then compared it unequal to the home code — so a party State of <c>""</c> or
    /// <c>"   "</c> answered <b>inter-state</b> there while answering <b>intra-state</b> here. Reachable: the
    /// canonical-XML import writes <c>PartyGstDetails.StateCode</c> straight from an attribute value with no
    /// empty-to-null step. <b>The new answer is taken deliberately, not inherited:</b> s.10(1)(ca) fixes the place of
    /// supply at the supplier's own location when the recipient's address is not recorded, so an unrecorded recipient
    /// State is a <i>determined</i> intra-state supply, not an unknown — that is what the paragraph above is about,
    /// and the e-Way copy was the one departing from it. The consequence is measured and pinned by
    /// <c>EWayBlankPartyStateRoutingTests</c>: on a company that exempts intra-state e-Way, a ₹59,000 movement to a
    /// blank-State party is <c>NotRequired</c> where the deleted copy answered <c>Required</c>.</para>
    /// T2-209: <paramref name="registrationId"/> (null = the first one) has no default; leaving it out was the defect.</summary>
    public static bool? RoutingOf(Company company, string? partyStateCode, Guid? registrationId)
    {
        ArgumentNullException.ThrowIfNull(company);
        var home = SupplierStateCodeOf(company, registrationId);
        if (home is null) return null;                                     // cannot route — no supplier location
        if (string.IsNullOrWhiteSpace(partyStateCode)) return false;       // DP-8 / s.10(1)(ca): the supplier's State
        return !string.Equals(home, partyStateCode, StringComparison.Ordinal);
    }

    /// <summary>The routing implied by a VOUCHER's party master and its registration. Same rule, same three answers.</summary>
    public static bool? RoutingOf(Company company, Voucher voucher)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(voucher);
        return RoutingOf(company, voucher.PartyId is Guid pid ? company.FindLedger(pid)?.PartyGst : null, RegistrationOf(voucher));   // T2-226
    }

    /// <summary>
    /// The buyer's State code an ISSUED document may truthfully state — the party's live master reconciled to the tax
    /// the voucher actually POSTED. The tax on an issued document is history; the party's State is a live, editable
    /// master, and read independently they can contradict each other.
    /// <list type="bullet">
    /// <item><b>No forward tax leg posted</b> (<see cref="PostedForwardRouting"/> is <c>null</c>) ⇒ the master
    /// verbatim: there is nothing posted for the document to contradict (F1).</item>
    /// <item><b>The master agrees with the posted routing</b> — the ordinary case, and every document whose party was
    /// never edited ⇒ the master verbatim.</item>
    /// <item><b>The book cannot route at all</b> (<see cref="RoutingOf(Company, string?, Guid?)"/> is <c>null</c>) ⇒ the
    /// master verbatim: with no home State no contradiction can be DETECTED, and none may be manufactured either. The
    /// buyer's recorded State is a fact about the buyer, not about the supplier's location.</item>
    /// <item><b>Posted INTRA, master says inter</b> ⇒ the issuing registration's State: CGST+SGST asserts the place of supply IS the
    /// supplier's State, so it is fully recoverable.</item>
    /// <item><b>Posted INTER, master says intra</b> ⇒ <c>null</c>: the buyer was in SOME other State, but IGST does
    /// not record WHICH, so nothing is stated rather than a home-State value the posted IGST would deny.</item>
    /// </list>
    /// </summary>
    public static string? IssuedBuyerStateCode(Company company, Voucher voucher)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(voucher);
        var live = PartyStateCodeOf(company, voucher);
        if (PostedForwardRouting(voucher) is not { } posted) return live;   // nothing posted to contradict (F1)
        if (RoutingOf(company, voucher) is not { } derived) return live;    // unrouteable book — nothing to check
        if (derived == posted) return live;                                 // consistent — the master verbatim
        return posted ? null : SupplierStateCodeOf(company, voucher);
    }

    /// <summary>
    /// <b>The place of supply an ISSUED document states</b> — <see cref="IssuedBuyerStateCode"/> with the
    /// s.10(1)(ca) supplier-location fallback layered on where the posted tax does not deny it, then reduced to a code
    /// the State master can actually NAME. The printed invoice and the filed GSTR-1 row BOTH read this, so one supply
    /// can no longer carry two places of supply.
    ///
    /// <para><b>🔴 WHY THE LAST STEP EXISTS — sharing the value was not enough on its own.</b> The two consumers
    /// render the same string differently: the print path passes it through
    /// <see cref="Domain.IndianState.FromCode"/>, an EXACT dictionary lookup that does not trim, while GSTR-1 files
    /// the raw string. A party State recorded as <c>"19 "</c> (a trailing space) against a home of <c>"19"</c>
    /// therefore posted IGST (the routing comparison is <see cref="StringComparison.Ordinal"/> and untrimmed, §3.1's
    /// whitespace defect), printed <b>nothing</b>, and filed <b>"19 "</b> — the supplier's own State modulo a space,
    /// on an IGST-bearing document, which NIC validation 24 makes self-refuting, in a code the master does not
    /// contain at all. Handing both consumers one value only MOVED the divergence from the routing comparer into the
    /// rendering comparer.
    /// <br/><b>So the shared rule stops at a code the book can name.</b> Anything else — padded, truncated,
    /// mis-keyed — is not a place of supply, and stating nothing is the same answer the print path already gives it.
    /// <b>What this deliberately does NOT do is trim</b>: trimming here would silently flip
    /// <c>GstService.IsInterState("19 ")</c> from inter to intra and re-route the TAX, which is a posting decision and
    /// belongs to input validation on the master, not to a print/return reconciliation. The underlying defect — that a
    /// padded code is accepted onto a party master at all — is untouched and remains open.</para>
    ///
    /// <para><b>This CORRECTS a filed figure.</b> GSTR-1 used to label such a voucher with the raw
    /// <see cref="PlaceOfSupply"/> derivation, so clearing (or "correcting") a party's State after an IGST invoice
    /// was issued made the return name the <b>supplier's own State</b> as the place of supply on a document bearing
    /// IGST — which NIC e-invoice validation 24 ("the state code of the Supplier GSTIN and POS will decide whether
    /// the supply type is Interstate or Intrastate") makes self-refuting — while the reprint of the SAME voucher
    /// printed nothing at all.</para>
    ///
    /// <para><b>The blank stays blank, and that is the correct answer here.</b> Once the party State is cleared,
    /// which State the buyer was in exists NOWHERE in the book: IGST asserts "not the supplier's State" and never
    /// which one. Recovering it needs the party State SNAPSHOTTED onto the voucher at posting — a schema change and a
    /// slice of its own. What this method fixes is the two answers, not the missing fact.</para>
    /// </summary>
    public static string? IssuedPlaceOfSupply(Company company, Voucher voucher)
    {
        // A code the State master cannot name is not a recorded address — it takes the same rung of the s.10(1)(ca)
        // ladder as no address at all, rather than being filed verbatim and printed blank.
        var buyer = IssuedBuyerStateCode(company, voucher);
        if (IsStatableStateCode(buyer)) return buyer;

        // No usable buyer State ⇒ the statutory fallback is the supplier's own location, available unless the posted
        // IGST denies it (an inter-state supply's place of supply is by definition NOT the supplier's State) or the
        // book's own home code is equally unnameable.
        var home = SupplierStateCodeOf(company, voucher);
        return PostedForwardRouting(voucher) is true || !IsStatableStateCode(home) ? null : home;
    }

    /// <summary>
    /// Can a document — printed or filed — NAME this State code? True for a domestic State/UT in
    /// <see cref="Domain.IndianState.All"/> and for the two overseas codes the NIC State master defines
    /// (<see cref="IsOverseasStateCode"/>: 96 and 99, both "OTHER COUNTRIES", neither in <c>IndianState.All</c>).
    /// Everything else — <c>null</c>, blank, whitespace-padded, mis-keyed — is not a place of supply.
    /// <para>Deliberately NOT public and deliberately NOT a validator: it does not say a code is <i>correct</i>, only
    /// that the two consumers of <see cref="IssuedPlaceOfSupply"/> would agree on what it means. The overseas limb is
    /// included so that reducing an unnameable code to <c>null</c> cannot silently drop an export's 96/99 out of a
    /// filed return.</para>
    /// </summary>
    private static bool IsStatableStateCode(string? code) =>
        Domain.IndianState.FromCode(code) is not null || IsOverseasStateCode(code);

    /// <summary>
    /// <b>The ONE home for resolving a stock item's HSN/SAC</b> (drift lock D7): the item's GST block wins, then
    /// the Phase-3 <see cref="StockItem.HsnSacCode"/> field, and <c>null</c> means the item declares <b>no</b>
    /// HSN/SAC at all.
    ///
    /// <para><b>The divergence this replaces.</b> The two-level fallback
    /// <c>item?.Gst?.HsnSac ?? item?.HsnSacCode</c> was written out by hand at four call sites — the GSTR-1 HSN
    /// summary, the INV-01 e-invoice payload, the e-Way Bill payload and the printed invoice — so the resolution
    /// ORDER (GST block over legacy field) was four independent copies of one rule, free to drift apart.</para>
    ///
    /// <para><b>Why this returns <c>null</c> instead of a sentinel, and why the sentinels stay different.</b>
    /// The four consumers legitimately render "absent" differently and <b>must</b> keep doing so, so the shared
    /// rule stops at resolution and hands the caller the absence to spell:</para>
    /// <list type="bullet">
    /// <item>The GSTR-1 HSN summary buckets by HSN for a <b>human-read report</b> and labels the unclassified
    /// bucket <c>(none)</c> — a blank row key would read as a rendering fault.</item>
    /// <item>The NIC INV-01 and EWB-01 payloads file <c>HsnCd: ""</c> because the schema types the field as a
    /// string and the department's own convention for "not declared" is the empty string; filing the literal
    /// text <c>(none)</c> into a statutory code field would be a malformed submission.</item>
    /// <item>The printed invoice leaves the HSN column blank, because a Rule-46 document omits a field it has no
    /// value for rather than printing a placeholder.</item>
    /// </list>
    /// <para>These are four correct answers to four different questions, so unifying the <i>sentinel</i> would
    /// break three of them. What was genuinely duplicated — and is now unified — is the <i>resolution order</i>.</para>
    /// </summary>
    public static string? ItemRungHsnSacOf(StockItem? item) => item?.Gst?.HsnSac ?? item?.HsnSacCode;

    /// <summary>
    /// True iff a GST state code denotes an <b>overseas</b> place of supply — i.e. the supply leaves India, so it is an
    /// export rather than a domestic supply. <b>The ONE copy of this rule</b> (W0-8): the e-invoice supply-category
    /// resolver, the B2C dynamic-QR suppressor and the e-Way sub-supply router all call this, because a state code
    /// cannot mean "overseas" on one path and "domestic" on another.
    ///
    /// <para><b>Sourced (R7).</b> The official state-code master at <c>https://einvoice1.gst.gov.in/Others/MasterCodes</c>
    /// (State Codes table) lists <b>96 = OTHER COUNTRIES</b>, <b>97 = Other Territory</b> and <b>99 = OTHER
    /// COUNTRIES</b>. Only 96 and 99 are overseas.</para>
    ///
    /// <para><b>🔴 This CORRECTS a shipped defect on both halves.</b> Three call sites tested
    /// <c>stateCode is "96" or "97"</c>, which (a) mis-classified <b>97</b> as an export when "Other Territory" is a
    /// <b>domestic</b> GST territory — §2(114)(g) of the CGST Act lists "other territory" among the States/Union
    /// territories, and it is the place of supply used for India's continental shelf and exclusive economic zone — and
    /// (b) missed <b>99</b>, a genuine overseas code, entirely. The corrected rule therefore both narrows (97 is no
    /// longer an export) and widens (99 now is).</para>
    ///
    /// <para><b>Reachability caveat (CORRECTED, W0-15).</b> <see cref="Domain.IndianState.All"/> carries 97 but
    /// neither 96 nor 99. This note used to add that <c>PartyGstDetails.EnsureValid</c> "rejects any code outside that
    /// list", implying a live guard; <b>that is false</b> — <c>PartyGstDetails.EnsureValid</c> has <b>no caller
    /// anywhere in <c>src/</c></b> (the import builds a <c>PartyGstDetails</c> without it, and the ledger master screen
    /// validates the State through the picker instead), so nothing rejects a 96/99 party State at the master boundary.
    /// What actually confines the code list is the <b>UI</b>: the State picker offers <c>IndianState.All</c> and
    /// nothing else. Adding 96/99 to <c>IndianState.All</c> was
    /// deliberately NOT done here: <c>Gstin.Validate</c> checks a GSTIN's leading two digits against the same list, and
    /// widening it would start accepting GSTINs beginning "96"/"99", which do not exist. That is a separate slice.</para>
    /// </summary>
    public static bool IsOverseasStateCode(string? stateCode) => stateCode is "96" or "99";

    /// <summary>
    /// True iff a voucher is an <b>outward reverse-charge supply</b> (Phase 9 slice 2; RQ-7): an outward supply whose
    /// sales ledger carries <see cref="StockItemGstDetails.ReverseChargeApplicable"/> — the <b>recipient</b> pays the tax,
    /// so the invoice bears none. Such a supply belongs <b>only</b> in GSTR-1 Table 4B / the 3.1(d)-value bucket, never in
    /// the exempt/nil/non-GST outward bucket (it would otherwise be double-represented). A pure read over the posted lines'
    /// ledgers; a company with no such supply always returns false (byte-identical, ER-13).
    ///
    /// <para><b>"ANY line" is deliberate, and it is the safe direction (W0-1 follow-up).</b> A sale mixing a
    /// reverse-charge leg with a wholly exempt leg answers TRUE, so the print router takes TAX INVOICE for the WHOLE
    /// document. That is correct: §2(98) defines reverse charge as "the liability to pay tax by the recipient …
    /// <b>instead of the supplier</b>", so the RCM leg is a <b>taxable</b> supply; §31(3)(c) reserves the bill of
    /// supply for a supply of <b>exempted</b> goods or services or a §10 dealer, and a supply containing a taxable leg
    /// is neither; and Rule 46(p) requires a Rule-46 tax invoice to state "whether the tax is payable on reverse
    /// charge basis". Rule 46A's combined "invoice-cum-bill of supply" is <b>permissive</b> ("may be issued") and
    /// confined to an <b>unregistered</b> recipient, so it cannot make the bill of supply the required document.
    /// Answering FALSE for the mixed shape would instead demote it to a bill of supply and contradict the app's own
    /// GSTR-1, which files the same voucher in Table 4B as a taxable reverse-charge outward supply. Pinned by
    /// <c>BillOfSupplyPosAndPostingGuardTests.A_partly_reverse_charge_partly_exempt_sale_is_a_tax_invoice_for_the_whole_document</c>.</para>
    /// </summary>
    public static bool IsOutwardReverseChargeSupply(Company company, Voucher voucher)
    {
        foreach (var line in voucher.Lines)
            if (company.FindLedger(line.LedgerId)?.SalesPurchaseGst is { ReverseChargeApplicable: true })
                return true;
        return false;
    }

    /// <summary>
    /// The §34 credit/debit-note link annotating a voucher (Phase 9 slice 2b; RQ-24), or <c>null</c> when the voucher is
    /// not a formalised §34 note. A CDN-linked voucher is a first-class §34 document projected by its own outward table
    /// (GSTR-1 Table 9B, signed by <see cref="GstCreditDebitNoteLink.CdnType"/>) and folded — signed — into the output-tax
    /// buckets, so the ordinary GSTR-1/3B invoice sweeps <b>exclude</b> it (it is never double-counted, mirroring the RCM
    /// and outward-4B exclusions). A company with no §34 note always returns <c>null</c> (byte-identical, ER-13).
    /// </summary>
    public static GstCreditDebitNoteLink? CdnLinkFor(Company company, Voucher voucher) =>
        company.CreditDebitNoteLinks.FirstOrDefault(l => l.CdnVoucherId == voucher.Id);

    /// <summary>
    /// The §10 / Rule 5(f) declaration a composition dealer's <b>Bill of Supply</b> must bear (Phase 9 slice 3; RQ-10;
    /// ER-11: de-branded, never "Tally"). Printed in place of the CGST/SGST/IGST tax columns (a composition supply
    /// carries none).
    /// </summary>
    public const string BillOfSupplyDeclaration = "Composition taxable person, not eligible to collect tax on supplies";

    /// <summary>
    /// The printed title of an outward supply documented under <b>CGST Rule 46</b> (a tax invoice). The single source
    /// the print projector <b>and</b> the <c>InvoicePdf</c> renderer both read, so the printed title and the PDF
    /// metadata can never disagree, and neither can drift from <see cref="BillOfSupplyTitle"/>'s counterpart.
    /// (FIX-W1g: the renderer used to re-spell both literals itself, which made this doc comment false as written.)
    /// </summary>
    public const string TaxInvoiceTitle = "TAX INVOICE";

    /// <summary>
    /// The printed title of an outward supply documented under <b>CGST Rule 49</b> (a bill of supply) — required by
    /// CGST Act §31(3)(c) "instead of a tax invoice" from a registered person supplying exempted goods or services, or
    /// paying tax under §10 (composition).
    /// </summary>
    public const string BillOfSupplyTitle = "BILL OF SUPPLY";

    /// <summary>The drill badge's spelling of <see cref="TaxInvoiceTitle"/> — the same document kind, spelled for a
    /// screen rather than for a title band. Held beside the printed titles so the two spellings of one decision
    /// cannot drift, which is how the badge and the paper came to disagree once already (FIX-W1e).</summary>
    public const string TaxInvoiceScreenLabel = "Tax Invoice";

    /// <summary>The drill badge's spelling of <see cref="BillOfSupplyTitle"/>. Note it is NOT a mechanical
    /// title-case of the printed title ("Bill Of Supply" is wrong), which is exactly why it is a constant and not a
    /// transformation.</summary>
    public const string BillOfSupplyScreenLabel = "Bill of Supply";

    /// <summary>
    /// The printed title of a <b>recipient-side record</b> of an inward supply (RQ-11a; census T0-11 slice S2) — the
    /// document a Purchase item invoice prints as. It is deliberately NEITHER outward title: CGST Act §31(1)/(2) put
    /// the tax invoice on "a registered person <b>supplying</b>", and CGST Rule 49 opens the bill of supply with the
    /// same words, so titling an inward supply with either would swap one false statement for another.
    ///
    /// <para><b>🔴 UNVERIFIED-BY-DESIGN — OURS, ruling 9, and it can never join the corpus-verified set.</b> The
    /// source corpus names no title for a purchase print, shows no specimen, and evidences no law-driven title
    /// derivation at all; the only title mechanism it attests is a free-text per-voucher-type default. The wording is
    /// our decision (R7). The word "Tally" appears in it nowhere (ER-11 / RQ-13).</para>
    /// </summary>
    public const string PurchaseRecordTitle = "PURCHASE RECORD";

    /// <summary>The drill badge's spelling of <see cref="PurchaseRecordTitle"/> — the same decision, spelled for a
    /// screen, held beside it for the same reason the two outward pairs are. <b>OURS (ruling 9)</b>, like the
    /// title.</summary>
    public const string PurchaseRecordScreenLabel = "Purchase Record";

    /// <summary>
    /// The printed title of a <b>§34 credit note</b> we are entitled to issue (RQ-11b; census T0-11 slice S4) — a
    /// note adjusting a supply made BY us. CGST Act §34(1) puts the credit note on "the registered person <b>who has
    /// supplied</b> the goods or services"; the entitlement therefore follows the ORIGINAL document, never the base
    /// type of the note.
    /// <para><b>🔴 OURS, ruling 9.</b> The corpus names no title for a note, shows no specimen and evidences no
    /// law-driven title derivation. The word "Tally" appears in it nowhere (ER-11 / RQ-13).</para>
    /// </summary>
    public const string CreditNoteTitle = "CREDIT NOTE";

    /// <summary>The drill badge's spelling of <see cref="CreditNoteTitle"/>.</summary>
    public const string CreditNoteScreenLabel = "Credit Note";

    /// <summary>
    /// The printed title of a <b>§34 debit note</b> we are entitled — and by §34(3) obliged — to issue: a note
    /// revising UPWARD a supply made BY us.
    /// <para><b>🔴 OURS, ruling 9</b>, like every other title on these documents.</para>
    /// </summary>
    public const string DebitNoteTitle = "DEBIT NOTE";

    /// <summary>The drill badge's spelling of <see cref="DebitNoteTitle"/>.</summary>
    public const string DebitNoteScreenLabel = "Debit Note";

    /// <summary>
    /// The printed title of a <b>recipient-side record of a note adjusting an INWARD supply</b> (RQ-11b) — the
    /// document a purchase-return debit note prints as. §34 gives the note to the person who SUPPLIED, so on a
    /// purchase return the statutory document is our supplier's credit note; ours records it and is titled neither
    /// <see cref="DebitNoteTitle"/> nor <see cref="CreditNoteTitle"/>, for the same reason a purchase invoice is
    /// titled neither outward title.
    /// <para><b>🔴 OURS, ruling 9.</b></para>
    /// </summary>
    public const string PurchaseReturnRecordTitle = "PURCHASE RETURN RECORD";

    /// <summary>The drill badge's spelling of <see cref="PurchaseReturnRecordTitle"/>.</summary>
    public const string PurchaseReturnRecordScreenLabel = "Purchase Return Record";

    /// <summary>
    /// The caption over the <b>corresponding original invoice's</b> serial number on a §34 note (RQ-11b) — a
    /// MANDATORY Rule-53 particular, and one the shipped caption helper could not express: it is
    /// Purchase-vs-everything-else, so a credit note captioned its reference "Reference No.".
    ///
    /// <para><b>It is deliberately NOT applied to the plain Dr/Cr voucher print of a note.</b> There the reference
    /// VALUE is the operator's own captured counterparty reference (<c>Voucher.ReferenceNo</c>), not the original
    /// invoice number, and captioning that "Original Invoice No." would swap a merely unhelpful label for a false
    /// statement. The caption travels with the value, and the value comes from the persisted
    /// <see cref="GstCreditDebitNoteLink"/>.</para>
    /// <para><b>OURS (ruling 9)</b> as wording; the particular it states is statutory.</para>
    /// </summary>
    public const string OriginalInvoiceCaption = "Original Invoice No.";

    /// <summary>
    /// The caption <b>our own</b> voucher number bears on a recipient-side record (RQ-11a). Under the supplier's
    /// identity a caption reading "Invoice No." is a <b>false statement</b>, not a cosmetic label — it would call our
    /// internal reference the serial of a document we did not issue. The SUPPLIER's own number rides the existing
    /// reference pair, whose caption helper already returns "Supplier Invoice No." for a Purchase, so this adds a
    /// caption and no money field anywhere.
    /// <para><b>OURS (ruling 9)</b> as wording; the prohibition it satisfies is RQ-11a's and is statutory.</para>
    /// </summary>
    public const string RecordNumberCaption = "Our Record Ref.";

    /// <summary>
    /// The caption over the tax particulars of a recipient-side record. The record must STATE the tax — it is what
    /// substantiates the input tax credit we claim, so one with no tax on it cannot do its job — but that tax is the
    /// supplier's charge to us, and a document headed by his identity presenting it as tax <i>we</i> charged makes a
    /// false statutory statement. The outward document captions the same table "GST Breakup".
    /// <para><b>OURS (ruling 9).</b></para>
    /// </summary>
    public const string SupplierTaxCaption = "Tax Charged by the Supplier";

    /// <summary>
    /// What a recipient-side record says about itself, in place of the outward document's "We declare that this
    /// invoice shows the actual price…" declaration and its signature block. Both of those are OUR attestations, and
    /// CGST Rule 46(q) puts the signature on the ISSUER — so on a document headed by the supplier they would be, in
    /// the signature's case literally, an attestation in someone else's name.
    /// <para><b>OURS (ruling 9): the corpus attests no such legend.</b> Kept ASCII-safe (it reaches a PDF and a
    /// preview pane); the word "Tally" appears in it nowhere (ER-11 / RQ-13).</para>
    /// </summary>
    public const string RecipientRecordLegend =
        "This is the recipient's record of a document issued by the supplier named above. It is not a document " +
        "issued by this company, and the tax stated on it is the tax charged by the supplier.";

    /// <summary>
    /// <b>THE classification every printed document is derived from</b> (census T0-11 slices S1/S2; ADR-0002). One
    /// call answers all three questions the printer needs and they are held APART: what document (if any) is issued
    /// and by whom (<see cref="DocumentRole"/>), whether it renders with item detail, and whose identity heads it
    /// (<see cref="PartyOrientation"/>).
    ///
    /// <para><b>It CONSULTS <see cref="IsTaxInvoice"/> and <see cref="IsBillOfSupply"/>; it does not replace or widen
    /// them.</b> Both are correct as they stand and both have consumers far outside printing — <see cref="IsTaxInvoice"/>
    /// gates <see cref="IsBillOfSupply"/>'s exempt limb, which feeds <see cref="IsBillOfSupplyForFiling"/> and through
    /// it the NIC e-Way Part-A <c>docType</c> we file with a government portal. Editing either to change what the
    /// PRINTER does would move that filing. The seam is here instead, one level up, where nothing else reads it.</para>
    ///
    /// <para><b>Why the two questions are read in this order.</b> <see cref="IsBillOfSupply"/> is not a narrowing of
    /// <see cref="IsTaxInvoice"/>: its §10 limb tests the base type alone, so a composition dealer's ledger-only
    /// As-Voucher sale is a bill of supply (<c>IsBillOfSupply</c> true) that is nonetheless not rendered as an
    /// invoice document (<c>IsTaxInvoice</c> false). That shape is shipped, it is why
    /// <see cref="PrintedDocumentClass.RendersItemDetail"/> cannot be inferred from the title, and it is the clearest
    /// evidence in the codebase that entitlement and rendering were always two questions.</para>
    ///
    /// <para><b>Slice S2 is what made a document we do NOT issue reachable from here.</b> Slice S1 shipped this
    /// method able to express outward documents only, with <see cref="DocumentRole.Recorded"/> and
    /// <see cref="PartyOrientation.WeAreRecipient"/> declared and provably unreachable; the purchase branch below is
    /// what flips that, and it is deliberately the ONLY thing S2 changed in the routing layer — no call site was
    /// touched to make a purchase print.</para>
    ///
    /// <para>Sources (R7): CGST Act §31(1)/(2) (tax invoice — "a registered person supplying"), §31(3)(c) (bill of
    /// supply), §10(4); CGST Rules 46, 49 — <c>https://cbic-gst.gov.in/pdf/CGST-Act-Updated-30092020.pdf</c>.</para>
    /// </summary>
    public static PrintedDocumentClass ClassifyPrintedDocument(Company company, Voucher voucher)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(voucher);

        // §34 NOTES — read FIRST, and read through their own three-valued rule (RQ-11b, slice S4). A note's
        // entitlement is decided by the ORIGINAL document behind the persisted link, never by the note's own base
        // type and never by the adjustment direction, so none of the predicates below can answer it. A note the rule
        // cannot resolve falls through to them and is titled nothing — which is what they already say.
        if (ClassifyNoteDocument(company, voucher) is { } note) return note;

        // ORIENTATION — read FIRST among the invoice shapes, because on a supply made TO us the entitlement question
        // below is already answered ("nothing"), and the two outward predicates could only ever say so twice. RQ-11a.
        if (IsRecipientRecordDocument(company, voucher))
            return new PrintedDocumentClass(
                // §31(1)/(2) attach the duty to "a registered person SUPPLYING". We supply nothing here, so we issue
                // nothing; the supplier issued his document and this one merely records it.
                Role: DocumentRole.Recorded,
                // 🔴 OURS (ruling 9) — see the constant. Deliberately NEITHER outward title: Rule 49 puts the bill of
                // supply on the supplier just as §31(1) puts the tax invoice there, so widening either to an inward
                // supply swaps one false statement for another. The WHOLLY-EXEMPT purchase is the shape that makes
                // that concrete, and it is the shape the census's implied fix would have mis-titled.
                Title: PurchaseRecordTitle,
                ScreenLabel: PurchaseRecordScreenLabel,
                // The defect itself: the goods bought ARE the substance of the document, and the plain Dr/Cr
                // projection never reads `voucher.InventoryLines` at all.
                RendersItemDetail: true,
                // It states the tax — the record is what substantiates the input tax credit we claim — but the tax is
                // the SUPPLIER's charge to us and is captioned as his (SupplierTaxCaption).
                StatesTax: TaxParticulars.AsChargedByTheSupplier,
                // Rule 46(a): "name, address and GSTIN of the supplier" heads the document. That is not us.
                Heads: PartyOrientation.WeAreRecipient,
                // Rule 46(q) puts the signature on the ISSUER. Drawn unchanged, the shipped signature block would
                // print "For {the supplier}" over a signature line on a page WE produced.
                StatesOurDeclarationAndSignature: false);

        // ENTITLEMENT — may we issue a statutory document for this voucher, and which one?
        bool billOfSupply = IsBillOfSupply(company, voucher);
        // RENDERING — does it render as an invoice-shaped page? A separate question, deliberately read separately.
        bool rendersItemDetail = IsTaxInvoice(company, voucher);

        bool issued = billOfSupply || rendersItemDetail;
        return new PrintedDocumentClass(
            Role: issued ? DocumentRole.Issued : DocumentRole.NoStatutoryDocument,
            Title: !issued ? string.Empty : billOfSupply ? BillOfSupplyTitle : TaxInvoiceTitle,
            ScreenLabel: !issued ? string.Empty : billOfSupply ? BillOfSupplyScreenLabel : TaxInvoiceScreenLabel,
            RendersItemDetail: rendersItemDetail,
            // A bill of supply states no tax at all (Rule 49 prescribes no rate and no tax amount; §10(4) forbids a
            // §10 dealer to collect any). Everything else states it as OUR charge — including the plain voucher,
            // which states every posted leg exactly as recorded.
            StatesTax: billOfSupply ? TaxParticulars.None : TaxParticulars.AsChargedByUs,
            // Every OUTWARD document is headed by us; the inward branch above is the only other value.
            Heads: PartyOrientation.WeAreSupplier,
            StatesOurDeclarationAndSignature: issued);
    }

    /// <summary>
    /// <b>Is this voucher a recipient-side RECORD of an inward supply that renders with item detail?</b> (RQ-11a;
    /// census T0-11 slice S2.) The structural mirror of <see cref="IsTaxInvoice"/>'s item limb on the other side of
    /// the transaction — an inward supply entered in <b>item-invoice</b> mode whose posted Input tax is fully visible
    /// to the printer.
    ///
    /// <para><b>Deliberately NOT public, and deliberately not named like a document predicate.</b> It answers only
    /// the question <see cref="ClassifyPrintedDocument"/> asks it; nothing outside the classifier may branch on it,
    /// because "which document is this?" is exactly the question the three-axis split exists to stop being answered
    /// in five places — W0-9, W0-1b, W0-8 and FIX-W1e are the four times it already was.</para>
    ///
    /// <para><b>Why it does NOT consult <see cref="IsInwardBillOfSupply"/>.</b> The T0-11 design has the classifier
    /// read it so an exempt or composition-counterparty inward supply can be told apart. It cannot change any answer
    /// here: the title, the orientation and the suppression set of a recipient-side record are the same whether the
    /// inward supply was taxed, exempt or from a §10 counterparty — Rule 49's bill of supply is the SUPPLIER's
    /// document in every one of those cases, so it is <see cref="PurchaseRecordTitle"/> either way. Reading it would
    /// ship a branch no test could distinguish. It stays where its only consumers are, the e-Way engine.</para>
    ///
    /// <para><b>🔴 SLICE S3 CLOSED THE LEDGER-ONLY LIMB, and the two limbs mirror <see cref="IsTaxInvoice"/>'s own
    /// shape exactly.</b> S2 shipped the ITEM limb only, because a purchase accounting (service) invoice needs the
    /// OTHER projection pass (<c>VoucherPrintProjector.ProjectServiceInvoice</c>) and widening this predicate without
    /// widening that pass would have emitted an item table with no rows. That pass is now reached from the inward
    /// side too, so the ledger-only limb delegates to <see cref="IsRecordedServiceAccountingInvoice"/> — the inward
    /// mirror of the gate the outward side has always used. The shape is reachable through the shipped screen: the
    /// Accounting Invoice mode has been available on a Purchase since <c>CanBeAccountingInvoice</c> was widened, and
    /// before S3 such a voucher printed a plain Dr/Cr page naming no supplier, no SAC and no tax.</para>
    /// </summary>
    private static bool IsRecipientRecordDocument(Company company, Voucher voucher)
    {
        if (company.FindVoucherType(voucher.TypeId)?.BaseType != VoucherBaseType.Purchase) return false;
        // ER-4: every figure on the record ties to the posted voucher to the paisa, so tax the metadata cannot see
        // would make it understate what we owe the supplier. Same rule, same conservative direction, as the outward
        // side's PostedOutputTaxIsFullyTagged.
        if (voucher.HasInventoryLines) return PostedInputTaxIsFullyTagged(company, voucher);
        // Slice S3 — the ledger-only limb. Its own gate already carries the footing invariant, so it needs no second
        // tax-visibility test (see IsRecordedServiceAccountingInvoice for why adding one would be untestable).
        return IsRecordedServiceAccountingInvoice(company, voucher);
    }

    // ================================================================ T0-11 slice S4: the §34 note document

    /// <summary>
    /// <b>Does this voucher print as a §34 / Rule-53 NOTE document?</b> (RQ-11b; census T0-11 slice S4.) The gate
    /// <c>VoucherPrintProjector.ProjectInvoice</c> routes on, and it is exactly "the classifier resolved a note",
    /// so the routing and the title can never come from two different readings.
    /// </summary>
    public static bool IsCreditDebitNoteDocument(Company company, Voucher voucher)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(voucher);
        return ClassifyNoteDocument(company, voucher) is not null;
    }

    /// <summary>
    /// <b>🔴 THE §34 NOTE CLASSIFICATION, AND IT IS THREE-VALUED</b> (RQ-11b). <c>null</c> means "this is not a note
    /// document" — the voucher falls through to the invoice rules and is titled nothing.
    ///
    /// <para><b>The discriminator is the ORIGINAL voucher's base type, never the note's own.</b> CGST Act §34 puts
    /// both notes on "the registered person <b>who has supplied</b>". A DEBIT note raised for a purchase return
    /// adjusts a supply made TO us, so the statutory document is our supplier's credit note and ours merely RECORDS
    /// it; a DEBIT note raised for an upward revision of our own sale is one §34(3) obliges US to issue. Same base
    /// type, opposite entitlement. <see cref="GstCreditDebitNoteLink.CdnType"/> is not the field to key on either:
    /// it encodes the adjustment DIRECTION, not who issues the document.</para>
    ///
    /// <para><b>🔴 THE THIRD VALUE IS A REFUSAL, AND GETTING IT WRONG IS WORSE THAN THE DEFECT.</b>
    /// <see cref="GstCreditDebitNoteLink"/> documents a null <see cref="GstCreditDebitNoteLink.OriginalInvoiceVoucherId"/>
    /// as a <i>consolidated-party reference</i> and its constructor explicitly ACCEPTS null given a denormalised
    /// original-invoice number (ER-12) — the entry screen offers that shape through its "Consolidated…" option. So an
    /// ordinary, valid, supported consolidated-party <b>sales-return</b> credit note carries NO discriminator at all.
    /// A two-valued rule ("original Sales ⇒ issued, otherwise recorded") would title OUR OWN §34(1) credit note
    /// <see cref="PurchaseReturnRecordTitle"/> — our customer's document, headed by our customer's identity, with our
    /// signature suppressed. That is strictly worse than the untitled fallback, so an absent discriminator produces
    /// NO document: the plain Dr/Cr voucher, which states every posted leg exactly.</para>
    ///
    /// <para><b>And the footing invariant is a conjunct, not a downstream check</b> (ER-4, the same rule
    /// <see cref="ServiceInvoiceFoots"/> enforces one layer down): a note whose stated value plus posted tax does not
    /// equal what the party's account actually moved by is not a document we can issue. That is what excludes a note
    /// whose tax legs carry no <see cref="GstLineTax"/> metadata — and the RATE is a mandatory Rule-53 particular
    /// whose only non-invented source IS that metadata, so a note we cannot rate is a note we cannot issue.</para>
    ///
    /// <para>Sources (R7): CGST Act §34(1)/(3)/(4); CGST Rule 53. <b>No clause letter is written here</b> — the
    /// lettering is unreached (TLS failure on the CBIC rules host) and this project has already had to strip
    /// mis-attributed citations out of shipped code once.</para>
    /// </summary>
    private static PrintedDocumentClass? ClassifyNoteDocument(Company company, Voucher voucher)
    {
        var baseType = company.FindVoucherType(voucher.TypeId)?.BaseType;
        if (baseType is not (VoucherBaseType.CreditNote or VoucherBaseType.DebitNote)) return null;

        // No link, or a link carrying only a consolidated-party reference ⇒ the discriminator is ABSENT.
        if (CdnLinkFor(company, voucher) is not { OriginalInvoiceVoucherId: Guid originalId }) return null;
        // A link pointing at a voucher the book no longer holds is the same absence, reached a different way.
        var originalBase = company.FindVoucher(originalId) is { } original
            ? company.FindVoucherType(original.TypeId)?.BaseType
            : null;
        if (originalBase is not (VoucherBaseType.Sales or VoucherBaseType.Purchase)) return null;

        if (!NoteDocumentFoots(company, voucher)) return null;

        if (originalBase == VoucherBaseType.Purchase)
            return new PrintedDocumentClass(
                // §34 gives the note to the supplier. On a supply made TO us that is not us.
                Role: DocumentRole.Recorded,
                Title: PurchaseReturnRecordTitle,
                ScreenLabel: PurchaseReturnRecordScreenLabel,
                // It renders as a note-shaped page — party blocks, value, rate and amount — never as a Dr/Cr list.
                // "Item detail" is the RENDERING axis, and a Rule-53 note requires no per-item table to satisfy it.
                RendersItemDetail: true,
                StatesTax: TaxParticulars.AsChargedByTheSupplier,
                Heads: PartyOrientation.WeAreRecipient,
                StatesOurDeclarationAndSignature: false);

        var isCreditNote = baseType == VoucherBaseType.CreditNote;
        return new PrintedDocumentClass(
            Role: DocumentRole.Issued,
            Title: isCreditNote ? CreditNoteTitle : DebitNoteTitle,
            ScreenLabel: isCreditNote ? CreditNoteScreenLabel : DebitNoteScreenLabel,
            RendersItemDetail: true,
            StatesTax: TaxParticulars.AsChargedByUs,
            Heads: PartyOrientation.WeAreSupplier,
            StatesOurDeclarationAndSignature: true);
    }

    /// <summary>
    /// The side a §34 note's <b>party</b> leg sits on: a CREDIT note credits the party, a DEBIT note debits him.
    /// That is what the two words mean in this app's own vocabulary — <c>VoucherEntryViewModel.Section34Type</c>
    /// derives <see cref="CdnType"/> from exactly this base type — and it holds across all three shapes the design
    /// names: a sales-return credit note credits the customer, a purchase-return debit note debits the supplier, and
    /// an upward-revision debit note debits the customer.
    /// <para>The VALUE legs sit opposite it. Deriving the value side from the party side rather than spelling it per
    /// shape is what keeps the two debit-note directions — whose value legs are on the same side for opposite
    /// reasons — from needing two rules.</para>
    /// </summary>
    private static DrCr NotePartySide(VoucherBaseType baseType) =>
        baseType == VoucherBaseType.CreditNote ? DrCr.Credit : DrCr.Debit;

    /// <summary>
    /// <b>The value of the supply a §34 note adjusts</b>, read off the POSTED legs (RQ-11b: "the value of the taxable
    /// supply"). Every non-party leg that is not one of the company's own GST tax ledgers, netted on the side
    /// <see cref="NotePartySide"/> implies. Zero for a voucher that is not a note.
    ///
    /// <para><b>Why the GST ledgers are excluded by their MASTER classification and not by their metadata.</b> An
    /// untagged tax leg — the shape the shipped hand-entry grid posts — carries no <see cref="GstLineTax"/> at all,
    /// so a metadata test would silently fold the tax INTO the value of the supply and the document would foot while
    /// stating a value that is not the value of anything. Read from the ledger side it is excluded either way, the
    /// tax total then comes out zero, the footing invariant fails, and the note prints as the plain voucher.</para>
    ///
    /// <para><b>Known bound, stated rather than implied:</b> a leg that is neither the party, nor a GST ledger, nor
    /// the value of the supply — a withholding, say — would be absorbed into this figure. No path posts one on a
    /// note today; a future one must be REPRESENTED on the document before it can ride into the value, exactly as
    /// <c>VoucherPrintProjector.PostedOtherCharges</c> had to represent the additional cost of purchase.</para>
    /// </summary>
    public static Money PostedNoteAdjustedValue(Company company, Voucher voucher)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(voucher);
        var baseType = company.FindVoucherType(voucher.TypeId)?.BaseType;
        if (baseType is not (VoucherBaseType.CreditNote or VoucherBaseType.DebitNote)) return Money.Zero;

        var valueSide = NotePartySide(baseType.Value) == DrCr.Credit ? DrCr.Debit : DrCr.Credit;
        var total = 0m;
        foreach (var line in voucher.Lines)
        {
            if (voucher.PartyId is Guid pid && line.LedgerId == pid) continue;
            if (company.FindLedger(line.LedgerId)?.GstClassification is not null) continue;
            total += line.Side == valueSide ? line.Amount.Amount : -line.Amount.Amount;
        }
        return new Money(total);
    }

    /// <summary>
    /// What a §34 note recorded against its party, signed the way the note's own document states it (positive when
    /// the party's account moved the way the note's base type says it should). <c>null</c> when the voucher is not a
    /// note or names no party — there is then no adjustment for a document to state and nothing to tie to.
    /// <para>Deliberately separate from <c>VoucherPrintProjector.PostedPartyLeg</c>, whose rule is
    /// "Purchase ⇒ credit, everything else ⇒ debit". That is the right rule for an INVOICE and the wrong one for a
    /// note: it reads a sales-return credit note's customer credit as a NEGATIVE debt.</para>
    /// </summary>
    public static Money? PostedNotePartyLeg(Company company, Voucher voucher)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(voucher);
        var baseType = company.FindVoucherType(voucher.TypeId)?.BaseType;
        if (baseType is not (VoucherBaseType.CreditNote or VoucherBaseType.DebitNote)) return null;
        if (voucher.PartyId is not Guid partyId) return null;

        var chargeSide = NotePartySide(baseType.Value);
        var total = 0m;
        var sawPartyLeg = false;
        foreach (var line in voucher.Lines)
        {
            if (line.LedgerId != partyId) continue;
            sawPartyLeg = true;
            total += line.Side == chargeSide ? line.Amount.Amount : -line.Amount.Amount;
        }
        return sawPartyLeg ? new Money(total) : null;
    }

    /// <summary>
    /// The note's ER-4 footing invariant: value of the supply + posted forward tax + posted cess == what the party's
    /// account actually moved by. The direct analogue of <see cref="ServiceInvoiceFoots"/>, and a CONJUNCT of the
    /// classification for the same reason: a document that states a different figure from the one the books carry is
    /// worse than no document, so the conservative direction is to print the plain Dr/Cr voucher instead.
    /// <para>A negative value of supply is refused outright — it is not a shortfall the invariant could catch (a
    /// negative value and an inflated tax sum to the same total), and no note states one.</para>
    /// </summary>
    private static bool NoteDocumentFoots(Company company, Voucher voucher)
    {
        if (PostedNotePartyLeg(company, voucher) is not { } partyLeg) return false;

        var projected = PostedNoteAdjustedValue(company, voucher).Amount;
        if (projected < 0m) return false;
        foreach (var g in ReadPostedRateGroups(voucher)) projected += g.Cgst + g.Sgst + g.Igst;
        projected += PostedCessTotal(voucher).Amount;

        return projected == partyLeg.Amount;
    }

    /// <summary>
    /// <b>The §10 (COMPOSITION) limb of CGST Act §31(3)(c), and ONLY that limb</b> (Phase 9 slice 3; RQ-10): an
    /// outward supply (<see cref="VoucherBaseType.Sales"/>) of a company whose GST is <b>enabled</b> as Composition
    /// (<c>Gst is { Enabled: true, RegistrationType: Composition }</c>). A <b>derived</b> property (no stored flag),
    /// mirroring <see cref="IsOutwardReverseChargeSupply"/>. The <c>Enabled: true</c> gate keeps the badge consistent
    /// with the report gating: a company that enabled GST as Composition and then toggled GST OFF (the F11 disable
    /// branch clears <see cref="GstConfig.Enabled"/> but retains <c>RegistrationType = Composition</c>) renders an
    /// ordinary voucher — matching CMP-08 / GSTR-4 / the Composition-Returns menu, which all hide when GST is off. A
    /// Regular/Unregistered or GST-off company always returns false (byte-identical, ER-13).
    ///
    /// <para><b>🔴 W0-9 — this is NOT the question "is this document a bill of supply?".</b> It used to be named
    /// <c>IsBillOfSupply</c>, which is exactly why a second, wider predicate of the same name grew in
    /// <c>Apex.Desktop.Services.VoucherPrintProjector</c> and the two silently disagreed for a whole document class.
    /// The document question is <see cref="IsBillOfSupply"/>, which carries BOTH limbs of §31(3)(c). Call THIS one
    /// only where the <b>§10 scheme itself</b> is the subject.</para>
    ///
    /// <para><b>The call sites, enumerated — there are FIVE, in two groups</b> (an earlier note said "exactly two, both
    /// about the Rule 5(1)(f) declaration", which was wrong on both counts and would have made a maintainer treat the
    /// other three as mistakes):
    /// <list type="number">
    /// <item><c>VoucherPrintProjector.TopDeclarationFor</c> and <c>VoucherDetailViewModel.BillOfSupplyDeclaration</c> —
    /// the composition-specific <b>Rule 5(1)(f)</b> declaration ("Composition taxable person, not eligible to collect
    /// tax on supplies"), which a REGULAR dealer's exempt bill of supply must never bear because he is not a
    /// composition taxable person.</item>
    /// <item><see cref="IsBillOfSupply"/>'s limb 1, <see cref="IsCompositionSupplyCarryingForwardTax"/> and
    /// <see cref="IsBillOfSupplyForFiling"/> — three places where the §10 <b>scheme</b> is the subject rather than the
    /// declaration: §31(3)(c)'s second limb, the §10(4) contradiction, and the R12 filing ruling. All three would be
    /// WRONG with the wide predicate; see the note on <see cref="IsCompositionSupplyCarryingForwardTax"/> for what
    /// substituting it there would silently switch off.</item>
    /// </list></para>
    /// </summary>
    public static bool IsCompositionBillOfSupply(Company company, Voucher voucher)
    {
        if (company.Gst is not { Enabled: true, RegistrationType: GstRegistrationType.Composition }) return false;
        var type = company.FindVoucherType(voucher.TypeId);
        return type?.BaseType == VoucherBaseType.Sales;
    }

    /// <summary>
    /// The <b>outward supply value</b> of a composition sale (or sale-return note), split (Total, Taxable) by GST
    /// taxability (Phase 9 slice 3; RQ-10/RQ-16; ER-9). A composition voucher carries <b>no tax lines</b>, so turnover
    /// is read from the posted stock/sales <b>value</b>, never from tax lines (<see cref="InvoiceTaxableValue"/> reads
    /// tax lines ⇒ returns 0 and must NOT be used for turnover). An item-invoice sale reads the item-line values, each
    /// classified by its stock item's <see cref="StockItemGstDetails.IsTaxable"/> (falling back to the voucher's
    /// sales-ledger GST block, else treated as taxable). An as-voucher sale sums the sales/income legs on the
    /// <b>sales-natural side</b> — CREDIT for a Sales bill, DEBIT for a sale-return <see cref="VoucherBaseType.CreditNote"/>
    /// (which reverses the sale) — so the party/cash counter-leg is never counted and a return is valued (and classified)
    /// off its own sales ledger, mirroring <see cref="Gstr1"/>'s sign-by-base-type read. Each leg is classified by its
    /// ledger's <see cref="Domain.Ledger.SalesPurchaseGst"/>; the <b>Taxable</b> component counts only an <b>explicitly</b>
    /// taxable leg (an unclassified leg is treated as non-taxable, so it never over-includes an exempt as-voucher sale
    /// into a taxable-only base — finding #1). Reads posted amounts only; the <b>sign</b> (a return nets down) is applied
    /// by the caller.
    /// </summary>
    public static (Money Total, Money Taxable) OutwardSupplyValue(Company company, Voucher voucher, VoucherBaseType baseType)
    {
        if (voucher.HasInventoryLines)
        {
            var total = 0m; var taxable = 0m;
            var valueLedger = BucketingValueLedger(company, voucher);   // a per-voucher fact, hoisted
            foreach (var il in voucher.InventoryLines)
            {
                var v = il.Value.Amount;
                total += v;
                if (LineIsTaxable(company, il, voucher, valueLedger)) taxable += v;
            }
            return (new Money(total), new Money(taxable));
        }

        // As-voucher supply: the supply value is the sales/income legs on the sales-natural side (CREDIT for a Sales
        // bill; DEBIT for a sale-return Credit Note, which reverses the sale). Reading the sales side — rather than
        // always the credit legs — keeps the party/cash counter-leg out and reads a return off its reversed sales leg.
        // A Duties & Taxes leg (defensive — none exist for composition) is excluded so it can never inflate turnover.
        var supplySide = baseType == VoucherBaseType.CreditNote ? DrCr.Debit : DrCr.Credit;
        var t = 0m; var tx = 0m;
        foreach (var line in voucher.Lines)
        {
            if (line.Side != supplySide) continue;
            var ledger = company.FindLedger(line.LedgerId);
            if (ledger is null || ClassificationRules.IsDutiesAndTaxesLedger(ledger, company)) continue;
            var v = line.Amount.Amount;
            t += v;
            // TAXABLE component: count only an EXPLICITLY-taxable sales/income leg (finding #1). An unclassified leg
            // (no GST block) is NOT assumed taxable — that would over-include an exempt as-voucher sale into the
            // taxable-only base (Trader / §10(2A)). Total-turnover sub-types read `Total`, so an exempt sale still
            // counts for them (base-rule-aware, not a blanket flip).
            // IV-316 (5): asked of the SHARED predicate, not the block's own Taxability: a rate-less Taxable block
            // ("As per Company/Group") under an Exempt group is exempt (wave-12 review probe P2: CGST 6.18 before).
            // T2-185 (4), wave 14 (IV-400): a NO-block service ledger the walk admits on a SAC (Gstr1.IsNoBlockServiceLedger,
            // IV-368 — the Ledger master's default state) is a classified supply too, exactly as GSTR-1 files it; its
            // taxability is the walk's (IsNonTaxableServiceLedger already answers for it, IV-369). It used to fall
            // through as "unclassified" and drop out of the §10(2A)/Trader taxable base while the same leg was taxed.
            if ((ledger.SalesPurchaseGst is not null || Gstr1.IsNoBlockServiceLedger(company, ledger))
                && !Gstr1.IsNonTaxableServiceLedger(company, voucher, ledger))
                tx += v;
        }
        return (new Money(t), new Money(tx));
    }

    /// <summary>Classifies one item-invoice line as a taxable supply by the SAME walk the posting path rates it with
    /// (<see cref="IsNonTaxableStockLine"/>); an unresolved walk stays taxable (ER-5, conservative). IV-316 (5): this
    /// used to read the item's block, else the first ledger block, by its own <c>IsTaxable</c>, so a rate-less Taxable
    /// ledger block under an Exempt group counted as taxable turnover and the source order was ignored.</summary>
    private static bool LineIsTaxable(Company company, VoucherInventoryLine il, Voucher voucher, Domain.Ledger? valueLedger)
        => !IsNonTaxableStockLine(company, voucher, valueLedger, il);

    /// <summary>
    /// The integrated-rate basis points a tax line represents, for rate-wise grouping. A CGST/SGST line carries
    /// the <b>half</b> rate on its <see cref="GstLineTax.RateBasisPoints"/> (900 for an 18% intra supply), so we
    /// double it to recover the integrated slab (1800); an IGST line already carries the full rate.
    ///
    /// <para><b>🔴 W0-10 review (findings #1/#6/#8) — DOUBLING THE HALF IS LOSSY, AND THE LOST BIT IS RECOVERED FROM
    /// THE POSTED TAX.</b> <c>GstService.ComputeInvoiceTax</c> stamps the intra heads with
    /// <c>halfBp = integratedBp / 2</c> using INTEGER division, so an ODD integrated rate loses a basis point on the
    /// way in: 25 bp (0.25%, rough diamonds — a real surviving rate this app itself seeds a history row for) is stamped
    /// as 12 and doubled back to 24. Two consequences, both measured on 60.125 Nos @ ₹786.64 = ₹47,296.73 intra:
    /// the printed breakup row read <c>"0.24%"</c> beside a posted CGST 59.12 + SGST 59.12 that 0.24% cannot produce
    /// (it yields ₹113.51, not ₹118.24) — a self-contradicting CGST Rule 46(m) particular; and a 25 bp group and a
    /// 24 bp group on one invoice COLLAPSED into a single row keyed 24, whose taxable was the max of the two bases, so
    /// one whole rate group vanished from the breakup.</para>
    ///
    /// <para><b>The recovery is exact arithmetic, not a heuristic.</b> Integer truncation leaves exactly two
    /// candidates — <c>2h</c> and <c>2h+1</c> — and the POSTED tax on this very line discriminates them: we re-run the
    /// engine's own <see cref="GstService.ComputeLineTax"/> split on the leg's own declared taxable value and keep the
    /// candidate that reproduces <paramref name="postedTax"/> to the paisa. <b><c>2h</c> wins every tie and every
    /// no-match</b>, so every even rate, every IGST line and every crafted leg whose money explains nothing behaves
    /// byte-identically to before (ER-13); only a leg whose money can ONLY be the odd rate moves. This is a READ of
    /// posted data, never a recompute of it: no master is consulted and no printed money changes.</para>
    ///
    /// <para><b>All four readers share it, so the document, the return and the payloads cannot disagree</b> —
    /// <see cref="ReadPostedRateGroups"/> (the printed breakup), <see cref="InvoiceTaxableValue"/>,
    /// <c>Gstr1.ReadInvoiceRateGroups</c>, <c>EInvoiceJson.ReadRateGroups</c> and <c>EWayBillJson.ReadRateGroups</c>.
    /// The engine-side loss itself is NOT cured here: making <see cref="GstLineTax"/> carry the integrated rate outright
    /// is a persisted-schema change with a migration, recorded as a plan.md carry-forward. Pinned by
    /// <c>ItemInvoicePostedTaxTests.An_odd_basis_point_rate_prints_the_rate_the_supply_actually_bore</c> and
    /// <c>…Two_rate_groups_one_basis_point_apart_do_not_collapse_into_one_row</c>.</para>
    /// </summary>
    /// <param name="gst">The posted leg's GST metadata — the head, the (possibly halved) rate and the taxable value.</param>
    /// <param name="postedTax">That same leg's posted <see cref="EntryLine.Amount"/>, the tax it actually carries.</param>
    public static int IntegratedRateOf(GstLineTax gst, Money postedTax)
    {
        if (gst.TaxHead == GstTaxHead.Integrated) return gst.RateBasisPoints;
        var doubled = gst.RateBasisPoints * 2;
        if (gst.TaxHead is not (GstTaxHead.Central or GstTaxHead.State)) return doubled;
        // `doubled` first: it is the historical answer, so it wins every tie and every unexplained leg (ER-13).
        return Reproduces(doubled) || !Reproduces(doubled + 1) ? doubled : doubled + 1;

        bool Reproduces(int integratedBp)
        {
            var split = GstService.ComputeLineTax(gst.TaxableValue, integratedBp, interState: false);
            var head = gst.TaxHead == GstTaxHead.Central ? split.Cgst : split.Sgst;
            return head.Amount == postedTax.Amount;
        }
    }

    /// <summary>
    /// <b>T0-17 — the ONE rule for "which posted rate group does this line belong to?".</b> The single home the five
    /// former master-block rate bypasses (drift lock D9) now delegate to: <c>Gstr1</c>'s stock-line and service-leg
    /// bucketing, <c>EInvoiceJson</c>'s two, and <c>EWayBillJson</c>'s one.
    ///
    /// <para><b>Why it resolves rather than reading a master.</b> Every one of those five answers the same question,
    /// and the POSTING ENGINE answered it with <see cref="GstService.ResolveRate"/> — every voucher path calls it
    /// (drift lock D10 pins the call sites). A reader that answers it off a single hard-wired rung instead therefore
    /// disagrees with the engine whenever the walk lands anywhere else, and the line's share of the invoice's posted
    /// tax is attributed to the wrong rate group. Before T0-4 S2b the five agreed with the resolver by COINCIDENCE
    /// (the resolver was itself item-then-ledger); the shipped <see cref="GstDetailSource.LedgerFirst"/> default and
    /// the HSN-dated <see cref="GstConfig.RateHistory"/> override each break that coincidence on an ordinary book.</para>
    ///
    /// <para><b>Why the voucher DATE is passed, and why this is not the "live re-resolve" D10 warns about.</b> The
    /// dated overload reproduces the rate <b>in force when the voucher was posted</b>, which is exactly what a filed
    /// document must restate. The alternative — the raw master read these five used — was ALSO a read of today's
    /// masters, and a blinder one: it could not see the dated window at all. So this is strictly less master-drift
    /// exposure than before, not more. It is never used to COMPUTE tax: every rupee still comes from the posted legs;
    /// this only chooses which posted group a line is counted in.</para>
    ///
    /// <para><b>Residual, recorded rather than hidden (Ruling 9, OURS).</b> The per-line rate is not persisted — the
    /// domain carries the rate only on the posted <see cref="GstLineTax"/> legs, and giving each inventory line its
    /// own posted rate is a schema change with a migration (already a <c>plan.md</c> carry-forward; see
    /// <see cref="IntegratedRateOf"/>). Until that lands, a MULTI-rate document whose masters were edited after
    /// posting can still re-derive a rate matching no posted group. A single-rate document is immune: every caller
    /// collapses to the one posted group before consulting this at all.</para>
    ///
    /// <para><b>The unresolvable cases collapse to <c>0</c> deliberately</b>, preserving the five readers' shipped
    /// behaviour term for term: an explicitly non-taxable line and the ER-5 unresolved sentinel both report
    /// <c>IsTaxable == false</c>, and both previously read <c>0</c> here. <c>0</c> is not a fabricated rate — it is
    /// "no taxable group", and every caller then finds no matching posted group and leaves the line alone.</para>
    /// </summary>
    /// <param name="company">The book whose hierarchy order and rate history govern the walk.</param>
    /// <param name="voucher">The posted voucher — its <see cref="Voucher.Date"/> selects the dated window.</param>
    /// <param name="item">The stock item for a stock line; <c>null</c> for a service (ledger) leg.</param>
    /// <param name="salesPurchaseLedger">The value ledger for a stock line (see <see cref="BucketingValueLedger"/>),
    /// or the service-income leg's OWN ledger for a service leg.</param>
    public static int BucketingRateOf(
        Company company, Voucher voucher, StockItem? item, Domain.Ledger? salesPurchaseLedger)
    {
        var res = BucketingResolution(company, voucher, item, salesPurchaseLedger);
        return res.IsTaxable ? res.RateBasisPoints : 0;
    }

    /// <summary>The un-collapsed resolution behind <see cref="BucketingRateOf"/> — the SAME single dated
    /// <c>ResolveRate</c> call (still one D10 call site), for the one reader that must tell "explicitly non-taxable"
    /// from the ER-5 unresolved sentinel (<see cref="DeclaresNonZeroRate"/>, T2-185 (3)). Private: it never prices.</summary>
    private static GstService.RateResolution BucketingResolution(
        Company company, Voucher voucher, StockItem? item, Domain.Ledger? salesPurchaseLedger)
        => new GstService(company).ResolveRate(item, salesPurchaseLedger, voucher.Date);

    /// <summary>
    /// The sales/purchase ledger a voucher's <b>stock</b> lines rate against, resolved <b>exactly</b> as
    /// <c>VoucherPrintProjector.ProjectInvoice</c> and <see cref="IsWhollyExemptItemSupply"/> do — via
    /// <c>partyLedger?.Id</c>, never the raw <see cref="Voucher.PartyId"/>. The two differ when the party ledger no
    /// longer exists, and a dangling id would then admit the party's own leg as the value ledger on one path and
    /// exclude it on another, so the printed invoice and the filed payload could rate the same line differently.
    /// Hoisted out of the per-line loops by every caller: it is a per-VOUCHER fact, and the ancestry climb behind it
    /// is the only part of the walk that costs anything.
    /// </summary>
    public static Domain.Ledger? BucketingValueLedger(Company company, Voucher voucher)
    {
        var partyLedger = voucher.PartyId is Guid pid ? company.FindLedger(pid) : null;
        return ResolveValueLedger(company, voucher, partyLedger?.Id);
    }

    /// <summary>
    /// The taxable value attributable to a voucher's supply: the sum, <b>over each distinct integrated rate
    /// group</b>, of the max taxable value across that group's tax lines. A voucher now posts one tax line per
    /// (head, rate) group, so within one rate group the CGST and SGST lines each record the <b>same</b> group
    /// taxable subtotal (taking the max dedups the two intra heads); an IGST group has a single line. Summing the
    /// per-rate maxes yields the whole-invoice taxable value for a multi-rate invoice (e.g. 1000@18% + 500@5% ⇒
    /// 1500) while still not double-counting the CGST+SGST legs of any one rate group. A single-rate invoice
    /// reduces to the previous "max taxable across tax lines". A voucher with no tax line contributes zero.
    /// <b>Compensation-Cess lines are excluded</b> (Phase 9 slice 1): a cess line records the SAME taxable value on
    /// its own (doubled) cess-rate key, so counting it would double the CGST/SGST taxable value and inject a phantom
    /// rate group into GSTR-1/3B. Cess is a ring-fenced own-column charge, never a CGST/SGST/IGST rate group (ER-2).
    /// </summary>
    public static Money InvoiceTaxableValue(Voucher voucher)
    {
        var maxByRate = new Dictionary<int, decimal>();
        foreach (var line in voucher.Lines)
        {
            if (line.Gst is not { } g) continue;
            if (g.TaxHead == GstTaxHead.Cess) continue; // ring-fenced cess is not a CGST/SGST/IGST rate group
            if (g.IsReverseCharge) continue;            // Phase 9 slice 2: RCM lines are their own buckets, not forward taxable value
            var rate = IntegratedRateOf(g, line.Amount);
            var cur = maxByRate.TryGetValue(rate, out var m) ? m : 0m;
            if (g.TaxableValue.Amount > cur) maxByRate[rate] = g.TaxableValue.Amount;
        }
        return new Money(maxByRate.Values.Sum());
    }

    /// <summary>
    /// The total posted <b>Compensation-Cess</b> on a voucher — the sum of the <see cref="GstTaxHead.Cess"/>,
    /// non-reverse-charge tax-line amounts (Phase 9 slice 5; ER-9). A <b>pure read of the posted lines</b>: because S1's
    /// cess compute already dropped non-tobacco cess on/after 22-Sep-2025 (no cess line posted), this is <b>date-aware by
    /// construction</b> with <b>zero</b> date logic — reading the posted lines IS the date-aware mechanism (risk #1). This
    /// single implementation is shared by <c>EInvoiceJson</c> and the e-Way consignment-value / <c>EWayBillJson</c> writers
    /// so the two can never drift. A voucher with no posted cess line returns <see cref="Money.Zero"/>.
    /// </summary>
    public static Money PostedCessTotal(Voucher voucher)
    {
        var cess = 0m;
        foreach (var line in voucher.Lines)
            if (line.Gst is { TaxHead: GstTaxHead.Cess, IsReverseCharge: false })
                cess += line.Amount.Amount;
        return new Money(cess);
    }

    /// <summary>
    /// The total posted <b>forward</b> GST (CGST + SGST + IGST) on a voucher — the sum of the non-cess,
    /// non-reverse-charge tax-line amounts (Phase 9 slice 5; ER-9). A pure read of the posted lines, mirroring the head
    /// exclusions of <see cref="InvoiceTaxableValue"/> (ring-fenced cess and RCM lines never inflate the forward tax). Used
    /// by the e-Way consignment-value engine; a voucher with no forward tax returns <see cref="Money.Zero"/>.
    /// </summary>
    public static Money PostedForwardTaxTotal(Voucher voucher)
    {
        var tax = 0m;
        foreach (var line in voucher.Lines)
        {
            if (line.Gst is not { } g || g.IsReverseCharge) continue;
            if (g.TaxHead is GstTaxHead.Central or GstTaxHead.State or GstTaxHead.Integrated)
                tax += line.Amount.Amount;
        }
        return new Money(tax);
    }

    /// <summary>
    /// True iff a voucher posts at least one <b>forward</b> GST tax line (a non-reverse-charge CGST/SGST/IGST line) —
    /// i.e. it is a <b>regular tax-scheme</b> supply whose assessable value lives on its tax lines
    /// (<see cref="InvoiceTaxableValue"/>). A supply with <b>no</b> forward tax line — a Composition dealer's Bill of
    /// Supply, an exempt-only movement, or any other no-tax goods movement — carries its value only on the posted
    /// stock/sales lines, so its consignment value must be read from <see cref="OutwardSupplyValue"/> instead (Phase 9
    /// slice 5, finding #1). Mirrors the head/RCM exclusions of <see cref="PostedForwardTaxTotal"/> exactly, so the two
    /// can never disagree on what "carries forward tax" means. A voucher with no tax line returns <c>false</c>.
    /// </summary>
    public static bool HasForwardTaxLines(Voucher voucher)
    {
        foreach (var line in voucher.Lines)
        {
            if (line.Gst is not { } g || g.IsReverseCharge) continue;
            if (g.TaxHead is GstTaxHead.Central or GstTaxHead.State or GstTaxHead.Integrated)
                return true;
        }
        return false;
    }

    /// <summary>
    /// True iff a voucher posted at least one <b>forward</b> (non-reverse-charge) Compensation-Cess line — the twin of
    /// <see cref="HasForwardTaxLines"/> for the ring-fenced cess head, stated as a question so callers need not
    /// compare money. Mirrors the head/RCM exclusions of <see cref="PostedCessTotal"/> so the two can never disagree
    /// on WHICH lines they read.
    ///
    /// <para><b>⚠️ NOT the same predicate as <c>PostedCessTotal(voucher) != Money.Zero</c></b> (W0-1 follow-up, review
    /// finding #7 — the doc comment used to claim it was "the exact predicate" that expresses, which is false). This
    /// answers on the <b>EXISTENCE</b> of a forward cess line; <see cref="PostedCessTotal"/> answers on the <b>SUM</b>
    /// of their amounts. Two forward cess legs that net to zero (or one zero-amount leg on imported/crafted data) make
    /// this <c>true</c> while the total is <see cref="Money.Zero"/>. Pinned by
    /// <c>GstForwardTaxPredicateTests.A_cess_line_exists_even_when_the_posted_cess_sums_to_zero</c>.</para>
    ///
    /// <para><b>🔴 W0-10 review (finding #7) — THE WARNING IS RESTATED AGAINST ITS SURVIVING CONSUMER.</b> It used to
    /// say that substituting the sum for the existence would flip <c>VoucherPrintProjector.HasPostedForwardCess</c>
    /// from "use the POSTED cess" to "re-resolve cess LIVE from the master", reintroducing the F4 defect. <b>That call
    /// site no longer exists</b>: W0-10 deleted the member along with every live cess resolve on the print path, so a
    /// reader chasing it would either conclude the warning was obsolete and merge the two predicates, or waste the
    /// search. The warning still stands, for a different consumer. <see cref="CarriesForwardTax"/> reads this
    /// predicate, and <see cref="IsBillOfSupply"/>'s first gate reads <em>that</em> — so for a voucher whose forward
    /// cess legs net to zero, swapping in <c>PostedCessTotal(…) != Money.Zero</c> would silently re-classify the
    /// DOCUMENT KIND, titling as a BILL OF SUPPLY (and filing NIC <c>BIL</c>) a movement that recorded cess legs. The
    /// two are not interchangeable; the question is "did this voucher record a forward cess leg?", never "do they add
    /// up to something?".</para>
    ///
    /// <para><b>🔴 W0-9 review (finding #3) — AND THE ROUTE IS NARROWER THAN THAT PARAGRAPH SAID, SO IT IS NOW PINNED
    /// RATHER THAN ASSERTED.</b> <see cref="CarriesForwardTax"/> is a THREE-WAY disjunction, and its third disjunct
    /// <see cref="PostsToAnOrdinaryOutputTaxLedger"/> answers off the LEDGER. On every <b>shipped</b> path a posted
    /// cess line lands on a ledger the company CLASSIFIES as Output Cess, because <c>GstService.ComputeInvoiceTax</c>
    /// calls <c>EnsureCessLedgers</c> (<c>if (totalCess != 0m) …</c>) immediately before it emits one — so that disjunct
    /// holds <see cref="CarriesForwardTax"/> true whatever this predicate answers, and the document kind does NOT move
    /// for any voucher this app posts. The substitution bites only where the cess legs are tagged but do NOT land on a
    /// classified GST tax ledger: imported or hand-keyed data, which the canonical importer accepts
    /// (<c>&lt;gst&gt;</c> is optional per entryLine and the ledger it names need carry no classification). That is a
    /// real shape, and it is now pinned in the direction that matters — the DOCUMENT KIND — by
    /// <c>GstForwardTaxPredicateTests.A_netting_cess_pair_off_the_tax_ledgers_still_decides_the_document_kind</c>.
    /// A warning whose only cited pin cannot demonstrate it is how a maintainer talks himself past it.</para>
    ///
    /// <para><b>🔴 W0-9 TAIL review (findings #1/#3) — WHY THE OLD PIN CANNOT DEMONSTRATE THE FLIP, STATED CORRECTLY.</b>
    /// The paragraph above previously said the old pin
    /// <c>GstForwardTaxPredicateTests.A_cess_line_exists_even_when_the_posted_cess_sums_to_zero</c> posts its netting
    /// pair to "the company's own Output Cess ledger". <b>It does not, and the sentence was false about its own cited
    /// fixture.</b> <c>GstService.EnableGst</c> seeds Central/State/Integrated for each direction and <b>never</b> the
    /// Cess pair (<c>EnsureCessLedgers</c> is lazy — <c>SeedAdvancedGst</c>, <c>ComputeInvoiceTax</c>, the deposit /
    /// reversal / set-off / RCM paths), and that test's company calls only <c>EnableGst</c>; so its
    /// <c>FindTaxLedger(Cess, Output)</c> returns <c>null</c>, its <c>??</c> fallback builds an <b>UNCLASSIFIED</b>
    /// ledger named "Output Cess", and <see cref="PostsToAnOrdinaryOutputTaxLedger"/> is <b>FALSE</b> for it. The real
    /// reason it cannot show the flip is elsewhere: its voucher carries no stock lines and no v49 accounting-invoice
    /// flag, so <see cref="IsTaxInvoice"/> is false and <see cref="IsBillOfSupply"/> returns false at limb 2's
    /// <c>if (!IsTaxInvoice(…)) return false;</c> gate whatever <see cref="CarriesForwardTax"/> answers. Both facts are
    /// now <b>asserted inside that test</b> rather than described here, so a maintainer who checks the pin finds the
    /// stated mechanism reproducing instead of concluding the whole warning is stale.</para>
    /// </summary>
    public static bool HasPostedForwardCessLines(Voucher voucher)
    {
        foreach (var line in voucher.Lines)
            if (line.Gst is { TaxHead: GstTaxHead.Cess, IsReverseCharge: false })
                return true;
        return false;
    }

    /// <summary>
    /// True iff a voucher posts at least one line to one of the company's own <b>ordinary Output</b> GST ledgers —
    /// Output CGST / SGST / IGST / Cess, identified by the ledger's
    /// <see cref="Domain.Ledger.GstClassification"/> rather than by any line metadata. The same
    /// ledger-classification read <see cref="RcmLines"/> already performs.
    ///
    /// <para><b>Two exclusions, both load-bearing.</b> <see cref="GstTaxDirection.Input"/> ledgers are ITC — tax the
    /// business PAID, not tax it collected from a recipient. The dedicated <b>RCM Output</b> ledgers
    /// (<c>IsReverseCharge: true</c>, also <c>Direction: Output</c>) are the §49(4) liability the RECIPIENT bears, so
    /// they are not a supplier's collection either; excluding them mirrors the RCM exclusion
    /// <see cref="HasForwardTaxLines"/> and <see cref="PostedForwardTaxTotal"/> already apply. A company with no GST
    /// tax ledgers at all — every Composition company the app itself creates — always returns false, byte-identical
    /// (ER-13).</para>
    /// </summary>
    public static bool PostsToAnOrdinaryOutputTaxLedger(Company company, Voucher voucher)
    {
        // Driven from the LEDGER side, not the line side: there are at most four such ledgers, so this is one pass over
        // the masters plus a line scan only for those four — never `FindLedger` (a linear scan) once per line. It
        // matters because the consumers include `VoucherDetailViewModel.DocumentLabel` /
        // `BillOfSupplyDeclaration`, which are XAML-bound properties re-read on render.
        foreach (var ledger in company.Ledgers)
        {
            if (ledger.GstClassification is not
                { IsReverseCharge: false, Direction: GstTaxDirection.Output } cls) continue;
            if (cls.TaxHead is not (GstTaxHead.Central or GstTaxHead.State
                                    or GstTaxHead.Integrated or GstTaxHead.Cess)) continue;
            foreach (var line in voucher.Lines)
                if (line.LedgerId == ledger.Id) return true;
        }
        return false;
    }

    /// <summary>
    /// <b>🔴 W0-10 review (finding #5) — every rupee of GST the general ledger carries must be VISIBLE to the printer.</b>
    /// True iff the forward tax this voucher posted to the company's own ordinary Output GST ledgers is fully
    /// accounted for by tagged <see cref="GstLineTax"/> legs — i.e. the LEDGER-side total
    /// (<see cref="PostsToAnOrdinaryOutputTaxLedger"/>'s ledger set) equals the METADATA-side total
    /// (<see cref="PostedForwardTaxTotal"/> + <see cref="PostedCessTotal"/>).
    ///
    /// <para><b>Why it exists.</b> Since W0-10 the item pass derives 100% of its tax from <see cref="EntryLine.Gst"/>
    /// metadata, so a Sales item voucher whose Output CGST/SGST legs carry none prints a Grand Total short of the
    /// posted party leg by the WHOLE tax. Reachable without tampering: <c>CanonicalXml</c> makes <c>&lt;gst&gt;</c>
    /// optional on an entryLine (<c>ImportPlan.BuildGstLineTax</c> returns null when it is absent) and the shipped
    /// Sales As-Voucher screen builds every leg with no <c>gst:</c> argument at all. Measured: a voucher billing
    /// ₹55,810.14 with hand-typed Cr Output CGST 4,256.71 / Cr Output SGST 4,256.70 printed a TAX INVOICE demanding
    /// ₹47,296.73 — the same ₹8,513.41 understatement class W0-10 exists to prevent, reached from the other side.
    /// Before W0-10 the live <c>ComputeInvoiceTax</c> reconstructed the tax from the item masters and the document
    /// happened to foot, so the switch REVERSED the direction of failure for this shape.</para>
    ///
    /// <para><b>Deliberately NARROWER than the item-path footing guard, which has since landed</b> (T0-11 review C1:
    /// <c>VoucherPrintProjector.FootingRefusal</c>). This one asks only whether the company's own GST ledgers carry
    /// their metadata, and it is still the right question here, at the CLASSIFICATION layer: a voucher whose posted
    /// tax the printer cannot see is not an invoice document at all and takes the plain Dr/Cr voucher, whereas the
    /// footing guard sits inside the projection and refuses a document it cannot state. The old sequencing note —
    /// "a full printed-Grand-Total == posted-party-leg refusal cannot land yet, because §206C TCS rides the party
    /// debit and <c>InvoicePrintData</c> has no TCS field" — is discharged: the DTO now carries the collected TCS as
    /// an <c>InvoiceChargeRow</c>, so a §206C sale foots. Note also that <b>TCS Payable is not a GST ledger</b>, so a
    /// §206C sale never tripped THIS predicate either. Pinned in both directions by
    /// <c>ItemInvoicePostedTaxTests.An_item_invoice_whose_output_tax_legs_carry_no_metadata_prints_as_the_plain_voucher</c>
    /// and <c>…A_tcs_bearing_invoice_states_the_collected_tcs_and_foots_to_the_posted_party_leg</c>.</para>
    ///
    /// <para>Every genuine invoice satisfies it by construction — the accept paths, the POS cart and
    /// <c>CreditDebitNoteService</c> all post the engine's own <c>TaxLines</c>, each stamped — so this is
    /// byte-identical on every shipped path (ER-13). The conservative direction on a false is the same one
    /// <see cref="ServiceInvoiceFoots"/> (F2) takes: the voucher is not an invoice document at all and prints as the
    /// plain Dr/Cr voucher, which states every posted leg exactly.</para>
    /// </summary>
    public static bool PostedOutputTaxIsFullyTagged(Company company, Voucher voucher) =>
        PostedTaxIsFullyTagged(company, voucher, GstTaxDirection.Output);

    /// <summary>
    /// <b>The INWARD mirror of <see cref="PostedOutputTaxIsFullyTagged"/></b> (T0-11 slice S2), for the recipient-side
    /// record a Purchase item invoice prints as. True iff the forward tax posted to the company's own ordinary
    /// <b>Input</b> GST ledgers is fully accounted for by tagged <see cref="GstLineTax"/> legs.
    ///
    /// <para><b>Why the record needs it, in the same words the outward one does.</b> The record derives 100% of its
    /// tax from <see cref="EntryLine.Gst"/> metadata — that is what makes a reprint immune to a later master edit —
    /// so a Purchase whose Input CGST/SGST/IGST legs carry none would print a Grand Total short of the posted
    /// SUPPLIER leg by the whole tax, and RQ-11a requires every figure to tie to the posted voucher to the paisa
    /// (ER-4). The conservative direction on a false is the one the outward side already takes: it is not a record
    /// document at all and prints as the plain Dr/Cr voucher, which states every posted leg exactly.</para>
    ///
    /// <para>Every genuine purchase item invoice satisfies it by construction — <c>GstService.ComputeInvoiceTax</c>
    /// stamps a <see cref="GstLineTax"/> on every head it posts, in BOTH directions — so this refuses only the shape
    /// the outward guard refuses, for the same reason: legs built with no <c>gst:</c> argument, which import and the
    /// As-Voucher screens can produce.</para>
    /// </summary>
    public static bool PostedInputTaxIsFullyTagged(Company company, Voucher voucher) =>
        PostedTaxIsFullyTagged(company, voucher, GstTaxDirection.Input);

    /// <summary>The one body both directions share. Split out by T0-11 slice S2 rather than copied: "one rule, many
    /// copies" is the defect class that produced two disagreeing <c>IsBillOfSupply</c> predicates (W0-9), and the
    /// metadata side is direction-blind, so a second body would have differed from this one only in a filter.</summary>
    private static bool PostedTaxIsFullyTagged(Company company, Voucher voucher, GstTaxDirection direction)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(voucher);

        // Ledger-driven, exactly as PostsToAnOrdinaryOutputTaxLedger: at most four ledgers, one masters pass.
        var onLedgers = 0m;
        foreach (var ledger in company.Ledgers)
        {
            if (ledger.GstClassification is not { IsReverseCharge: false } cls || cls.Direction != direction) continue;
            if (cls.TaxHead is not (GstTaxHead.Central or GstTaxHead.State
                                    or GstTaxHead.Integrated or GstTaxHead.Cess)) continue;
            foreach (var line in voucher.Lines)
                if (line.LedgerId == ledger.Id) onLedgers += line.Amount.Amount;
        }

        // The metadata side, from the SAME two reads the projector's money comes from — so "visible to the printer"
        // means literally that, and the two can never drift apart. Both reads filter on the tax metadata and the
        // reverse-charge flag and NEVER on direction, so one expression serves both sides.
        var tagged = PostedForwardTaxTotal(voucher).Amount + PostedCessTotal(voucher).Amount;
        return onLedgers == tagged;
    }

    /// <summary>
    /// <b>W0-1 follow-up (review finding #1) — "carries forward tax" is a question about the GENERAL LEDGER, not about
    /// metadata.</b> True iff <paramref name="voucher"/> records forward (non-reverse-charge) GST collected from the
    /// recipient, by <b>either</b> route: a tagged tax line (<see cref="HasForwardTaxLines"/> /
    /// <see cref="HasPostedForwardCessLines"/>, which read <see cref="EntryLine.Gst"/>), <b>or</b> a plain untagged
    /// posting to one of the company's own ordinary Output tax ledgers
    /// (<see cref="PostsToAnOrdinaryOutputTaxLedger"/>).
    ///
    /// <para><b>Why the second route exists.</b> Only the GST-engine accept paths stamp
    /// <see cref="GstLineTax"/>. The shipped Sales <b>As-Voucher</b> screen does not: it builds every leg as a plain
    /// <c>new EntryLine(ledgerId, amount, side, …)</c> with no <c>gst:</c> argument, and its particulars picker is the
    /// unfiltered company ledger list. A composition dealer could therefore hand-key <c>Cr Output CGST / Cr Output
    /// SGST</c> and be invisible to every metadata-only predicate — so the §10(4) posting guard accepted the very
    /// entry it exists to refuse, and the document then routed as a BILL OF SUPPLY bearing the Rule 5(1)(f)
    /// declaration that he may not collect tax, printed above entry rows reading Output CGST / Output SGST.</para>
    ///
    /// <para><b>Any line, not only a credit</b> — deliberately, and it is the safe direction. The sibling
    /// <see cref="HasForwardTaxLines"/> is side-agnostic too, no shipped path posts a Sales-side DEBIT to an Output
    /// GST head, and both consumers fail SAFE on a true: the posting guard refuses an anomalous entry, and the print
    /// router falls back to the plain Dr/Cr voucher, which states every posted leg exactly.</para>
    ///
    /// <para>Sources: CGST Act §10(4), §31(3)(c), §32(2) —
    /// <c>https://cbic-gst.gov.in/pdf/CGST-Act-Updated-30092020.pdf</c>.</para>
    /// </summary>
    public static bool CarriesForwardTax(Company company, Voucher voucher)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(voucher);
        return HasForwardTaxLines(voucher)
            || HasPostedForwardCessLines(voucher)
            || PostsToAnOrdinaryOutputTaxLedger(company, voucher);
    }

    /// <summary>
    /// <b>W0-1 — the §10 CONTRADICTION, in one place.</b> True iff <paramref name="voucher"/> is a composition
    /// dealer's outward supply (<see cref="IsCompositionBillOfSupply"/>) that NONETHELESS carries posted <b>forward</b>
    /// CGST/SGST/IGST or Compensation Cess.
    ///
    /// <para><b>🔴 THE CREF ABOVE IS LOAD-BEARING, AND IT USED TO BE WRONG.</b> It read
    /// <see cref="IsBillOfSupply"/> while the body correctly called <see cref="IsCompositionBillOfSupply"/> — so a
    /// maintainer "correcting" the body to match the prose would have made this method <b>identically FALSE</b>:
    /// <see cref="IsBillOfSupply"/>'s FIRST gate is <c>if (CarriesForwardTax(…)) return false;</c>, so the conjunction
    /// <c>IsBillOfSupply(…) &amp;&amp; CarriesForwardTax(…)</c> can never be true for any voucher whatsoever. A
    /// predicate that is constantly false raises no error and breaks no compile — it just silently switches off every
    /// consumer at once: the <c>VoucherValidator</c> §10(4) POSTING guard would accept the entry it exists to refuse,
    /// <c>VoucherPrintProjector.ProjectInvoice</c>'s structural refusal would stop firing, and the measured
    /// ₹47,296.73-printed-against-₹55,810.14-posted understatement (a Grand Total short by the whole ₹8,513.41) would
    /// re-open. The two predicates are NOT interchangeable here and never can be: this one asks "is he a §10 dealer?",
    /// the wide one asks "may a bill of supply be issued?" — and the second already answers no whenever the first
    /// conjunct's partner answers yes.</para>
    ///
    /// <para>Such a voucher asserts two incompatible things at once. CGST Act §31(3)(c) makes his document a bill of
    /// supply unconditionally ("shall issue, <i>instead of a tax invoice</i>"), while §10(4) says he "shall not
    /// collect any tax from the recipient on supplies made by him" — so the tax that IS in the GL cannot lawfully sit
    /// on any document he issues. §32(2) forbids a registered person collecting tax otherwise than as the Act allows.
    /// A TAX INVOICE is the exact document §31(3)(c) denies him; a BILL OF SUPPLY shows no tax, so its total would
    /// fall short of the posted party leg.</para>
    ///
    /// <para><b>This is the single definition three layers now share</b> — the posting guard
    /// (<c>VoucherValidator</c>, which refuses the entry outright), the document-kind predicate
    /// (<see cref="IsTaxInvoice"/>) and the projector's own structural refusal
    /// (<c>VoucherPrintProjector.ProjectInvoice</c>). Copies of a routing rule are how this defect class keeps being
    /// reborn (the POS receipt was the fourth instance), so there is exactly one <b>of this predicate</b>. (W0-8: the
    /// fifth instance, <c>EWayBillService</c>'s NIC Part-A <c>docType</c>, routes through
    /// <see cref="IsBillOfSupply"/> too. The e-invoice INV-01 <c>DocDtls.Typ</c> deliberately does NOT join them: it is
    /// a different, three-value code domain.)</para>
    ///
    /// <para><b>W0-9 — the qualification the previous note carried is now DISCHARGED.</b> That note had to warn that
    /// "a bill-of-supply movement files BIL, not INV" was FALSE for half the document class, because
    /// <see cref="IsBillOfSupply"/> was then the §10 limb only while <c>VoucherPrintProjector</c> held the §31(3)(c)
    /// wholly-exempt limb — so a REGULAR dealer's exempt movement printed BILL OF SUPPLY and filed <c>INV</c>. The
    /// exempt limb has been lifted into this layer, so <see cref="IsBillOfSupply"/> is now the WHOLE section and the
    /// sentence holds unqualified. <b>This predicate is deliberately narrower</b>: it is the §10 contradiction, so it
    /// reads <see cref="IsCompositionBillOfSupply"/> — a regular dealer's exempt supply is not a §10 supply and
    /// §10(4) has nothing to say about it.</para>
    ///
    /// <para><b>W0-1 follow-up (review finding #1):</b> "carries forward tax" reads
    /// <see cref="CarriesForwardTax"/>, which answers off the GENERAL LEDGER — a plain untagged credit to an Output
    /// CGST/SGST/IGST/Cess ledger counts. The metadata-only version missed the entire As-Voucher entry path, which
    /// stamps no <see cref="GstLineTax"/> at all.</para>
    ///
    /// <para>Sources: CGST Act §31(3)(c), §10(4), §32(2) —
    /// <c>https://cbic-gst.gov.in/pdf/CGST-Act-Updated-30092020.pdf</c>.</para>
    /// </summary>
    public static bool IsCompositionSupplyCarryingForwardTax(Company company, Voucher voucher)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(voucher);
        return IsCompositionBillOfSupply(company, voucher) && CarriesForwardTax(company, voucher);
    }

    // ================================================================ W0-9: the ONE bill-of-supply rule

    /// <summary>
    /// <b>W0-9 — THE statutory document kind of an outward supply, in ONE place.</b> True iff this voucher must be
    /// issued as a <b>bill of supply</b> rather than a tax invoice.
    ///
    /// <para>CGST Act §31(3)(c): "a registered person supplying <b>exempted</b> goods or services or both <b>or</b>
    /// paying tax under the provisions of <b>section 10</b> shall issue, <i>instead of a tax invoice</i>, a bill of
    /// supply". Two limbs:</para>
    /// <list type="number">
    /// <item><b>The §10 limb</b> — a composition dealer (<see cref="IsCompositionBillOfSupply"/>). §10(4) bars him
    /// from collecting "any tax from the recipient on supplies made by him".</item>
    /// <item><b>The exempt limb</b> — a supply <b>every</b> line of which is explicitly Exempt / Nil-rated / Non-GST.
    /// §2(47) defines an exempt supply as one which "attracts nil rate of tax or which may be wholly exempt from tax
    /// under section 11 … and <b>includes non-taxable supply</b>", so all three taxabilities take this limb. A supply
    /// carrying even one taxable line is a tax invoice (Rule 46A's combined "invoice-cum-bill of supply" is permissive
    /// and confined to an unregistered recipient).</item>
    /// </list>
    ///
    /// <para><b>🔴 WHY THIS LIVES HERE, AND WHAT MOVING IT FIXED.</b> Until W0-9 the exempt limb lived in
    /// <c>Apex.Desktop.Services.VoucherPrintProjector</c> — a project <c>Apex.Ledger</c> cannot reference — while the
    /// §10 limb lived here. So there were TWO predicates named <c>IsBillOfSupply</c> and they disagreed: the printed
    /// document read the wide (Desktop) one, and the e-Way Bill Part-A <c>docType</c> read the narrow (engine) one.
    /// A REGULAR dealer's wholly-exempt goods movement — the commoner of the two shapes by far — therefore printed
    /// <b>BILL OF SUPPLY</b> on paper while the EWB-01 declared <c>docType "INV"</c>, a Tax Invoice: one consignment,
    /// two mutually exclusive statutory claims, with the wrong one on the government filing. The root cause was
    /// LAYERING, not oversight, so the fix has exactly one direction — the rule moves DOWN to where every consumer can
    /// reach it. <b>Do not add a third copy, and do not teach any consumer its own exempt test.</b></para>
    ///
    /// <para><b>Two conservative gates, both structural.</b> An <b>unresolved</b> line (no GST master anywhere,
    /// <see cref="GstService.IsUnresolved"/>) is NOT read as exempt — silence is not an exemption, and reading it as
    /// one would strip the tax breakup off a genuinely taxable supply. And a voucher that <b>posted</b> forward
    /// CGST/SGST/IGST or Compensation Cess can never be a bill of supply whatever its registration says: the document
    /// must state the debt the GL actually recorded, and a bill of supply shows no tax, so titling it one would print a
    /// Grand Total short of the posted party leg.</para>
    ///
    /// <para>Sources: CGST Act §31(3)(c), §2(47), §2(98), §10(4) —
    /// <c>https://cbic-gst.gov.in/pdf/CGST-Act-Updated-30092020.pdf</c>.</para>
    /// </summary>
    public static bool IsBillOfSupply(Company company, Voucher voucher)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(voucher);

        // FIX-W1a — §31(3)(c) binds "A REGISTERED PERSON". Both limbs therefore require GST to be ON. Limb 1 carries
        // this gate already (IsCompositionBillOfSupply tests `Gst is { Enabled: true, … }`); limb 2 shipped without it,
        // so a company that enabled GST, classified an item Exempt, then switched GST OFF in F11 — the disable branch
        // clears Enabled but RETAINS the config and every master — printed a document titled BILL OF SUPPLY and badged
        // the drill "Bill of Supply", naming a GST statutory document for a business that is not registered under GST
        // at all and whose GST menu is hidden. One gate at the top so the two limbs can never drift apart on it again.
        if (!company.GstEnabled) return false;

        // A document that carries posted forward tax states that tax, whatever else is true of the supplier.
        //
        // W0-1 follow-up (review finding #1): this reads CarriesForwardTax, which answers off the GENERAL LEDGER — a
        // plain credit to an Output CGST/SGST/IGST/Cess ledger counts, tagged or not. The two metadata-only predicates
        // it used to call require `line.Gst is not null`, which ONLY the GST-engine accept paths stamp: the shipped
        // Sales As-Voucher screen stamps none, so a composition dealer's hand-keyed Cr Output CGST / Cr Output SGST
        // sailed through this gate and the drilled voucher badged itself "Bill of Supply" with Rule 5(1)(f)'s "not
        // eligible to collect tax on supplies" printed directly above entry rows reading Output CGST 4,256.71 /
        // Output SGST 4,256.70. The exact false statutory statement FIX-W1e removed.
        if (CarriesForwardTax(company, voucher)) return false;

        // Limb 1 — §10 (composition). Applies to every outward Sales voucher, invoice-format or not.
        if (IsCompositionBillOfSupply(company, voucher)) return true;

        // FIX-W1b — an outward REVERSE-CHARGE supply is a TAXABLE supply, so §31(3)(c) does not reach it. §2(98)
        // defines reverse charge as "the liability to pay tax by the recipient … INSTEAD OF THE SUPPLIER": the tax is
        // due, it merely moves. §31(3)(c) reserves the bill of supply for an exempted supply or a §10 dealer, and
        // neither describes him — so the document stays a Rule-46 TAX INVOICE (which Rule 46(p) additionally requires
        // to state "whether the tax is payable on reverse charge basis"; that clause is a separate slice).
        //
        // It must be tested BELOW limb 1 (a §10 dealer issues a bill of supply either way) and ABOVE limb 2, because
        // limb 2 classifies purely by declared taxability: the app's own — and only reachable — shape for an outward
        // RCM sale is a sales ledger flagged `ReverseChargeApplicable` and declared Nil-rated/Exempt so it posts no
        // forward tax (Gstr1.cs:246), which limb 2 would read as "wholly exempt" and mis-title. That would put the
        // paper in direct contradiction with the app's own return, where ComputeRcm4BOutwardValue files the SAME
        // voucher in GSTR-1 Table 4B as a TAXABLE reverse-charge outward supply and Gstr1 deliberately keeps it OUT
        // of the exempt bucket (Gstr1.cs:249) — one voucher, two mutually exclusive statutory claims.
        if (IsOutwardReverseChargeSupply(company, voucher)) return false;

        // Limb 2 — wholly exempt / nil-rated / non-GST. Only a document-producing supply has lines to classify.
        if (!IsTaxInvoice(company, voucher)) return false;
        return IsServiceAccountingInvoice(company, voucher)
            ? IsWhollyExemptServiceSupply(company, voucher)
            : IsWhollyExemptItemSupply(company, voucher);
    }

    // ================================================================ W0-9 review — FILING is not PRINTING

    /// <summary>
    /// <b>W0-9 review fix — the document kind an OUTWARD movement <i>FILES</i>, which is not always the one it
    /// <i>PRINTS</i>.</b> True iff the NIC e-Way Part-A must declare <c>BIL</c> (Bill of Supply) rather than
    /// <c>INV</c> (Tax Invoice) for this outward movement. It differs from <see cref="IsBillOfSupply"/> in <b>exactly
    /// one</b> shape, deliberately: a §10 (composition) outward supply that NONETHELESS carries posted forward tax.
    ///
    /// <para><b>🔴 A RECORDED USER RULING (R12, taken 2026-08-14): file <c>BIL</c>. Dealer status decides.</b> Before
    /// W0-9 this shape filed <c>BIL</c>, because the engine predicate the e-Way path read was the §10 limb alone. W0-9
    /// routed the filing through the unified <see cref="IsBillOfSupply"/>, whose FIRST gate is
    /// <see cref="CarriesForwardTax"/> — and that gate exists for a <b>PRINT-MONEY</b> reason, stated in its own
    /// comment: a bill of supply shows no tax, so titling a tax-carrying document one "would print a Grand Total short
    /// of the posted party leg". The flip to <c>INV</c> was therefore an accident of layering: a money gate was handed
    /// authority over a <b>filing field that carries no money at all</b> — a three-letter document-kind declaration on
    /// the EWB-01.</para>
    ///
    /// <para><b>The statutory ground.</b> CGST Act §31(3)(c) is <b>unconditional</b> for a §10 person: he "shall issue,
    /// <i>instead of a tax invoice</i>, a bill of supply". Nothing in the section is contingent on what he collected —
    /// and §10(4) separately bars him from collecting "any tax from the recipient on supplies made by him", so posted
    /// forward tax on his books is an <b>unlawful fact about the ledger</b>, never a re-characterisation of the
    /// document. Filing <c>INV</c> would declare to the portal the exact document the section denies him. So the §10
    /// half of the decision routes off <see cref="IsCompositionBillOfSupply"/> alone.</para>
    ///
    /// <para><b>The ruling is confined to the §10 limb, and the asymmetry is the point.</b> A REGULAR dealer's
    /// wholly-exempt supply that posted forward tax still files <c>INV</c> (it fails both disjuncts). Nothing bars a
    /// regular dealer from collecting tax, so his posted tax is positive evidence that the supply was not exempt and
    /// the document was a tax invoice; §10(4) bars a composition dealer absolutely, so his cannot carry that meaning.
    /// Pinned by <c>OneBillOfSupplyRuleTests.The_ruling_does_not_reach_a_regular_dealers_exempt_supply_that_posted_tax</c>.</para>
    ///
    /// <para><b>The PRINT is untouched, and must be.</b> <see cref="IsBillOfSupply"/> still answers <c>false</c> for
    /// the shape and <see cref="IsTaxInvoice"/> still answers <c>false</c>, so
    /// <c>VoucherPrintProjector.ProjectInvoice</c> keeps refusing it structurally and it prints as the plain Dr/Cr
    /// voucher. There is no contradiction between paper and filing here, because no statutory <b>title</b> is printed
    /// at all — the divergence is between a filing that must name a document kind and a document that is never issued.
    /// </para>
    ///
    /// <para><b>Edge/legacy data only.</b> <c>VoucherValidator.EnsureValid</c> refuses to POST the shape on every entry
    /// path (the §10(4) guard), so it is reachable only on a book that already contains it — the Regular dealer who
    /// posts taxed sales and later opts into composition in F11, then files an old movement.</para>
    ///
    /// <para>Sources: CGST Act §31(3)(c), §10(4), §32(2) —
    /// <c>https://cbic-gst.gov.in/pdf/CGST-Act-Updated-30092020.pdf</c>.</para>
    /// </summary>
    public static bool IsBillOfSupplyForFiling(Company company, Voucher voucher)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(voucher);
        return IsCompositionBillOfSupply(company, voucher) || IsBillOfSupply(company, voucher);
    }

    /// <summary>
    /// <b>W0-9 review fix — the INWARD document kind, which was the SIXTH copy of the rule.</b> True iff the supplier's
    /// document for this inward goods movement was a <b>bill of supply</b> rather than a tax invoice, so the e-Way
    /// Part-A must file <c>BIL</c>. <c>EWayBillService.PartACodesFor</c>'s Purchase arm used to hardcode
    /// <c>("I","1","INV")</c> — a document kind decided from the BASE TYPE alone, three lines below the outward arm
    /// W0-9 had just routed through the shared rule.
    ///
    /// <para><b>The defect was live, not theoretical.</b> Sales and Purchase are the only two limbs of
    /// <c>PartACodesFor</c> that can execute in the shipped app. A Regular dealer buying wholly-exempt goods
    /// inter-state above the ₹50,000 threshold filed a <b>Tax Invoice</b> for a consignment that can only have
    /// travelled on a bill of supply. <b>Exemption is a property of the GOODS, not of the counterparty</b>, so the
    /// supplier was bound by §31(3)(c)'s first limb exactly as the outward rule binds us; and NIC's own mapping carries
    /// <c>Inward | 1 Supply | BIL</c> (From = Other GSTIN/URP, To = Self), so no code-domain constraint ever forced the
    /// wrong value.</para>
    ///
    /// <para><b>Both limbs of §31(3)(c), seen from the buyer's side.</b> The section binds the SUPPLIER, so this reads
    /// what the buyer's own books can honestly say about him: (1) a party the masters record as a <b>composition</b>
    /// dealer issues a bill of supply whatever the goods, since §31(3)(c) is unconditional for him and §10(4) means he
    /// charged nothing; (2) a supply <b>every</b> line of which resolves to an explicit non-taxable taxability is an
    /// exempt supply under §2(47) ("attracts nil rate … or … wholly exempt … and includes non-taxable supply"),
    /// whoever the supplier is. The very same <see cref="IsWhollyExemptItemSupply"/> the outward limb uses answers (2),
    /// so the two directions can never disagree about what "wholly exempt" means.</para>
    ///
    /// <para><b>Three conservative gates, mirroring the outward rule.</b> GST must be ON (a statutory GST document is
    /// not named for a business that is not registered). An <b>unresolved</b> line is not read as exempt — silence is
    /// not an exemption. And a movement whose books record <b>any</b> GST tax at all
    /// (<see cref="RecordsAnyGstTax"/> — tagged metadata, or a plain posting to any of the company's GST tax ledgers)
    /// keeps <c>INV</c>: recorded tax is evidence the supplier charged it, so his document was a tax invoice however
    /// our own item master is classified. This also keeps a reverse-charge inward supply on <c>INV</c>, which is
    /// correct — §2(98) moves the liability to the recipient "instead of the supplier", it does not extinguish it, and
    /// a Rule-46 tax invoice (or a §31(3)(f) self-invoice) is the document either way.</para>
    ///
    /// <para><b>Not modelled: imports.</b> An import purchase should file <c>2</c> Import + <c>BOE</c>; the app holds
    /// no Bill of Entry document, so it stays on the ordinary inward row rather than claim a customs document it does
    /// not have. Unchanged by this fix — see <c>EWayBillService.PartACodesFor</c>.</para>
    ///
    /// <para>Sources: CGST Act §31(3)(c), §2(47), §2(98), §10(4) —
    /// <c>https://cbic-gst.gov.in/pdf/CGST-Act-Updated-30092020.pdf</c>; NIC Supply-Type/Document-Type mapping —
    /// <c>https://docs.ewaybillgst.gov.in/apidocs/sub-docType-mapping.html</c>.</para>
    /// </summary>
    public static bool IsInwardBillOfSupply(Company company, Voucher voucher)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(voucher);

        if (!company.GstEnabled) return false;
        if (company.FindVoucherType(voucher.TypeId)?.BaseType != VoucherBaseType.Purchase) return false;

        // Recorded tax ⇒ the supplier charged it ⇒ his document was a tax invoice, whatever our masters declare.
        if (RecordsAnyGstTax(company, voucher)) return false;

        // Limb 1 — §10, from the buyer's side: the counterparty is a composition dealer.
        if (voucher.PartyId is Guid pid
            && company.FindLedger(pid)?.PartyGst is { RegistrationType: GstRegistrationType.Composition })
            return true;

        // Limb 2 — wholly exempt / nil-rated / non-GST goods. Exemption belongs to the goods, not the counterparty.
        return IsWhollyExemptItemSupply(company, voucher);
    }

    /// <summary>
    /// True iff a voucher records <b>any</b> GST tax at all, by either route: a line carrying <see cref="GstLineTax"/>
    /// metadata (any head, any direction, forward or reverse-charge), or a plain untagged posting to any ledger the
    /// company classifies as a GST tax ledger (<see cref="Domain.Ledger.GstClassification"/>).
    ///
    /// <para><b>Deliberately wider than <see cref="CarriesForwardTax"/></b>, which asks the narrower question "did this
    /// document COLLECT forward tax from the recipient?" and therefore excludes Input ledgers and the RCM Output
    /// ledgers. On the INWARD side the question is the opposite one — "is there any sign the supplier's document was a
    /// tax invoice?" — and an Input CGST debit, or an RCM leg, is exactly that sign. Substituting
    /// <see cref="CarriesForwardTax"/> here would let a purchase carrying full ITC file <c>BIL</c>.</para>
    ///
    /// <para>Driven from the LEDGER side for the classification half (there are only a handful of GST tax ledgers), the
    /// same shape <see cref="PostsToAnOrdinaryOutputTaxLedger"/> uses.</para>
    /// </summary>
    private static bool RecordsAnyGstTax(Company company, Voucher voucher)
    {
        foreach (var line in voucher.Lines)
            if (line.Gst is not null) return true;

        foreach (var ledger in company.Ledgers)
        {
            if (ledger.GstClassification is null) continue;
            foreach (var line in voucher.Lines)
                if (line.LedgerId == ledger.Id) return true;
        }
        return false;
    }

    /// <summary>The exempt limb for an ITEM supply: at least one stock line, and every one of them resolves to an
    /// explicit non-taxable taxability. An unresolved line disqualifies (see <see cref="IsBillOfSupply"/>).
    /// <para><b>Direction-neutral, and shared on purpose.</b> The outward limb of <see cref="IsBillOfSupply"/> and the
    /// inward limb of <see cref="IsInwardBillOfSupply"/> both call it, because "wholly exempt" is a statement about the
    /// GOODS (§2(47)) and cannot be allowed to mean one thing on a sale and another on a purchase.</para></summary>
    private static bool IsWhollyExemptItemSupply(Company company, Voucher voucher)
    {
        if (voucher.InventoryLines.Count == 0) return false;
        var gst = new GstService(company);
        // Resolve the value ledger EXACTLY as VoucherPrintProjector.ProjectInvoice does — `partyLedger?.Id`, not the
        // raw `voucher.PartyId`. They differ when the party ledger no longer exists: a dangling PartyId would still
        // exclude the party's own line from the fallback here while ProjectInvoice (passing null) would admit it, so
        // the two could resolve different rates and the printed title could contradict the printed breakup.
        var partyLedger = voucher.PartyId is Guid pid ? company.FindLedger(pid) : null;
        var valueLedger = ResolveValueLedger(company, voucher, partyLedger?.Id);

        // 🔴 ASSUMPTION A-QB — the posted general ledger is the STAMP. See AnchorIssuedDocumentCharacter.
        // RecordsAnyGstTax (not CarriesForwardTax) is the conservative reading: ANY sign of GST tax on the voucher,
        // forward or reverse, tagged or plain, withdraws the anchor. Both call sites have already excluded their own
        // narrower tax evidence before reaching here, so this only ever tightens.
        var anchored = AnchorIssuedDocumentCharacter && !RecordsAnyGstTax(company, voucher);

        foreach (var il in voucher.InventoryLines)
        {
            var item = company.FindStockItem(il.StockItemId);
            var res = gst.ResolveRate(item, valueLedger, voucher.Date);

            if (GstService.IsUnresolved(res)) return false;   // silence is not an exemption (ER-5)
            if (!res.IsTaxable) continue;                     // explicitly non-taxable — an exempt line

            // The live resolution says TAXABLE. Under A-QB that does not disqualify the document when the master
            // option is the only reason it says so AND the posted ledger contradicts it — see the method doc.
            if (!(anchored && gst.TaxabilityIsSourceOrderDependent(item, valueLedger, voucher.Date))) return false;
        }
        return true;
    }

    /// <summary>
    /// 🔴 <b>ASSUMPTION A-QB, AND IT IS AN ASSUMPTION — NOT A USER RULING AND NOT A CORPUS FACT. ONE LINE REVERSES
    /// IT.</b> Setting this to <c>false</c> restores, exactly, the behaviour recorded as open R12 question 2 in
    /// <c>docs/full-clone-census.md</c> §1.3 item 15: with the item Exempt and the sales ledger Taxable at 18%, the
    /// SAME already-issued paper was a BILL OF SUPPLY under <see cref="GstDetailSource.StockItemFirst"/> and a TAX
    /// INVOICE under <see cref="GstDetailSource.LedgerFirst"/> — re-titled by a master option, months later, carrying
    /// no tax because none was ever posted.
    ///
    /// <para><b>The assumption:</b> <i>an issued document must not change its statutory character retroactively. A
    /// document already given to a customer states what it stated.</i></para>
    ///
    /// <para>🔴 <b>THE STAMP ALREADY EXISTS IN POSTED DATA FOR THE MEASURED DEFECT, SO NO SCHEMA COLUMN WAS TAKEN.</b>
    /// The census reasoned that anchoring needs a posted taxability marker because <i>"a zero-rated LUT/export supply
    /// is IsTaxable = true at 0 bp and also posts no tax legs, so 'no tax legs' cannot tell the two apart"</i>. That
    /// is true and is NOT refuted — it is narrowed. The ambiguity only bites where the taxable reading carries no
    /// rate to post. Where the taxable reading carries a <b>POSITIVE</b> rate, the posted ledger is decisive by
    /// arithmetic: an 18% supply posts tax legs, and a voucher recording no GST tax at all therefore cannot have been
    /// issued under that reading. <see cref="GstService.TaxabilityIsSourceOrderDependent"/> encodes exactly that
    /// clause and answers <c>false</c> for the zero-rated case, so the anchor never fires where it would be guessing.
    /// <b>The zero-rate-versus-Exempt residual still moves with the master option and genuinely needs a column</b>;
    /// it is pinned by
    /// <c>GstIssuedDocumentCharacterTests.The_zero_rate_versus_exempt_residual_still_moves_with_the_option_and_that_needs_a_column</c>
    /// and escalated rather than taken (three sibling tracks share this v52 base).</para>
    ///
    /// <para><b>Scope: the TITLE only, and only in one direction.</b> Posted money is immune by construction —
    /// <see cref="Domain.GstLineTax"/> stamps the rate and the taxable value at post time and every report reads them
    /// back (<c>GstSourceOrderExistingBookTests</c>). The opposite direction — a document that DID collect tax being
    /// re-titled a bill of supply — was already anchored by <see cref="CarriesForwardTax"/>, this predicate's first
    /// gate. A-QB closes the remaining direction. It cannot widen the exempt limb on its own: a supply whose masters
    /// agree it is taxable is never re-titled, whether or not the voucher posted tax
    /// (<c>GstIssuedDocumentCharacterTests.An_unambiguously_taxable_untaxed_voucher_is_never_re_titled</c>).</para>
    /// </summary>
    private const bool AnchorIssuedDocumentCharacter = true;

    /// <summary>The exempt limb for a SERVICE (Accounting Invoice) supply: at least one service-income leg, and every
    /// one of them declares a non-taxable supply. A <b>zero-rated</b> (0%, LUT/export) ledger declares
    /// <c>IsTaxable = true</c>, so it correctly stays a tax invoice — a zero-rated supply is a taxable supply, not an
    /// exempt one.
    /// <para><b>SETTLED, USER-RATIFIED (R12, 2026-08-10) — a wholly exempt SERVICE sale is a BILL OF SUPPLY.</b> W0-1
    /// inverted the shipped behaviour of a wholly-exempt Accounting Invoice (TAX INVOICE ⇒ BILL OF SUPPLY) on the
    /// slice's own authority, and the pre-existing test that was written to pin the old behaviour stayed green through
    /// the inversion because it asserted a different predicate. The user has now explicitly ratified the new
    /// behaviour, so it is a decision of record rather than an unreviewed side effect. The ground is CGST Act
    /// §31(3)(c), which binds "a registered person supplying exempted goods <b>or services</b> or both" — the exempt
    /// limb reaches services on the face of the section, and §2(47) defines an exempt supply as one which "attracts
    /// nil rate of tax or which may be wholly exempt from tax under section 11 … and includes non-taxable supply".
    /// Source: <c>https://cbic-gst.gov.in/pdf/CGST-Act-Updated-30092020.pdf</c>.</para>
    /// <para><b>FIX-W1d — a leg carrying NO GST block at all.</b> This loop never SEES such a leg (it is not "treated
    /// as taxable"), because <see cref="Gstr1.ServiceLegs"/> skips every line whose ledger has <c>SalesPurchaseGst is
    /// null</c> — 🟡 wave 13, IV-368: UNLESS the walk declares a SAC for it (<see cref="Gstr1.IsNoBlockServiceLedger"/>),
    /// and then its taxability is the walk's (<see cref="Gstr1.IsNonTaxableServiceLedger"/>). On
    /// this method's own terms a plain income leg is therefore invisible, and an invoice mixing one exempt SAC leg
    /// with one plain income leg would return TRUE. The protection is structural but lives ELSEWHERE and one conjunct
    /// earlier: <see cref="ServiceInvoiceFoots"/> rejects any voucher whose projected total (built from the SAC legs
    /// alone) misses the posted party leg, so such a voucher is not an <see cref="IsServiceAccountingInvoice"/> at all
    /// and is demoted to the plain Dr/Cr print before this method is ever consulted.</para></summary>
    private static bool IsWhollyExemptServiceSupply(Company company, Voucher voucher)
    {
        bool any = false;
        foreach (var (ledger, _, _) in Gstr1.ServiceLegs(company, voucher))   // T1-79 sweep: see ServiceProjectionFoots
        {
            any = true;
            if (!Gstr1.IsNonTaxableServiceLedger(company, voucher, ledger)) return false;
        }
        return any;
    }

    // ================================================================ W0-9: the document-kind predicates it needs

    /// <summary>
    /// <b>ENTITLEMENT ONLY — this answers "may we ISSUE a Rule-46 tax invoice for this voucher?", and it must never
    /// be used to choose a RENDERER</b> (census T0-11; ADR-0002). True iff <paramref name="voucher"/> should be
    /// <i>issued</i> by this company as a GST invoice document (tax invoice or, per <see cref="IsBillOfSupply"/>,
    /// bill of supply): a Sales voucher carrying item-invoice stock lines, <b>or</b> a Sales <b>accounting (service)
    /// invoice</b> (<see cref="IsServiceAccountingInvoice"/>).
    ///
    /// <para><b>🔴 Sales-only is the CORRECT answer here, and the defect T0-11 records was at the CALL SITE.</b>
    /// CGST Act §31(1)/(2) attach the duty to "a registered person <b>supplying</b>", so on an inward supply we are
    /// entitled to issue nothing — this predicate says so and is right. What was wrong was asking it a second,
    /// unrelated question, "should this render with item detail?": a Purchase item invoice therefore fell to the
    /// plain Dr/Cr projection and printed with <b>zero item detail</b>. The rendering question is now
    /// <see cref="PrintedDocumentClass.RendersItemDetail"/> and the orientation question is
    /// <see cref="PrintedDocumentClass.Heads"/>; ask <see cref="ClassifyPrintedDocument"/>, never this. Widening this
    /// predicate to "fix" printing would title a supplier's document as ours AND move the NIC e-Way Part-A
    /// <c>docType</c>, because <see cref="IsBillOfSupply"/>'s exempt limb gates on it.</para>
    ///
    /// <para><b>W0-9 — moved down from <c>VoucherPrintProjector</c> unchanged</b>, because
    /// <see cref="IsBillOfSupply"/>'s exempt limb gates on it and that rule now serves the engine as well as the
    /// printer. <c>VoucherPrintProjector.IsTaxInvoice</c> is now a pure forward to this.</para>
    ///
    /// <para><b>FIX-W1c — the §10 CONTRADICTION is NEITHER document.</b> A composition dealer's outward supply
    /// carrying POSTED forward CGST/SGST/IGST (or cess) asserts two incompatible things at once: §31(3)(c) makes his
    /// document a bill of supply unconditionally ("shall issue, INSTEAD OF a tax invoice"), while §10(4) says he
    /// "shall not collect any tax from the recipient" — so the tax that IS in the GL cannot lawfully be on any document
    /// he issues. Picking either paper silently launders the contradiction: a TAX INVOICE is the exact document
    /// §31(3)(c) forbids him, and a BILL OF SUPPLY shows no tax, so its Grand Total would fall short of the posted
    /// party leg. So the voucher is not projected as an invoice at all and prints as the plain Dr/Cr voucher, which
    /// states the posted legs exactly as recorded.</para>
    ///
    /// <para><b>W0-1 follow-up — the POSTING is refused at ACCEPT (R12 user decision, 2026-08-10), and this branch is
    /// RE-DOCUMENTED rather than removed.</b> <c>VoucherValidator.EnsureValid</c> rejects the shape outright on every
    /// entry path, citing §10(4) by name, so no NEW voucher can reach here. The branch is not dead code and must not be
    /// deleted: the posting guard is deliberately scoped to entry, because <c>SqliteCompanyStore.Load</c> re-posts
    /// every stored voucher and a guard that refused to LOAD would make a book that ALREADY contains the shape
    /// unopenable. So an existing (or imported) anomalous voucher still opens, still reads and still reaches this
    /// predicate — and this is what makes it printable at all. The reachable route: a Regular dealer posts a taxed sale
    /// and later opts into composition (F11 GST is idempotent and checks no existing voucher), and every one of his
    /// old, lawfully-issued tax invoices hits this branch on REPRINT.</para>
    /// </summary>
    public static bool IsTaxInvoice(Company company, Voucher voucher)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(voucher);
        var type = company.FindVoucherType(voucher.TypeId);
        if (type?.BaseType != VoucherBaseType.Sales) return false;
        // The §10 contradiction, from the ONE shared definition — the same one the posting guard and
        // ProjectInvoice's structural refusal read, so the three can never drift apart.
        if (IsCompositionSupplyCarryingForwardTax(company, voucher)) return false;
        // W0-10 review (finding #5): the ITEM limb's own reconciliation. Since the item pass takes 100% of its tax
        // from GstLineTax metadata, a voucher carrying Output GST the metadata cannot see would print a Grand Total
        // short of the posted party leg — so it is not an invoice document at all. See PostedOutputTaxIsFullyTagged
        // for why this is narrower than (and does not pre-empt) plan.md's deferred item-path footing guard.
        if (voucher.HasInventoryLines) return PostedOutputTaxIsFullyTagged(company, voucher);
        return IsServiceAccountingInvoice(company, voucher);
    }

    /// <summary>
    /// True iff a <b>ledger-only Sales</b> voucher is a SERVICE (Accounting Invoice) sale — the one ledger-only shape
    /// that may print as a tax invoice. Six conjuncts, all structural:
    /// <list type="number">
    /// <item>its type's base type is <see cref="VoucherBaseType.Sales"/> (checked HERE, not only in
    /// <see cref="IsTaxInvoice"/>, so calling <c>VoucherPrintProjector.ProjectInvoice</c> directly on a ledger-only
    /// PURCHASE cannot divert into the service projection);</item>
    /// <item>it carries no stock lines (<see cref="Voucher.HasInventoryLines"/>) — an item invoice takes the item
    /// projection; and</item>
    /// <item>it was <b>posted from the Accounting Invoice entry mode</b>
    /// (<see cref="Voucher.IsAccountingInvoice"/>, schema v49) and carries at least one SAC-bearing service-income leg
    /// (<see cref="Gstr1.ServiceLegs"/>), so the document has a line to print.</item>
    /// </list>
    ///
    /// <para><b>W0-9 — moved down from <c>VoucherPrintProjector</c> unchanged</b>: it is a conjunct of
    /// <see cref="IsBillOfSupply"/>'s exempt limb, which the e-Way engine now reads.</para>
    ///
    /// <para><b>The persisted flag is the whole gate — it replaced an inference that was wrong in both directions.</b>
    /// The gate used to key on "posts a forward GST tax leg carrying <see cref="GstLineTax"/> metadata"
    /// (<see cref="HasForwardTaxLines"/>). That silently excluded two shapes that ARE valid Rule-46 tax invoices: a
    /// <b>zero-rated</b> (0%, LUT/export) service invoice and a <b>wholly-exempt</b> one, neither of which posts any
    /// tax leg. And its safety property (an existing hand-keyed As-Voucher sale types its Output CGST/SGST by hand, as
    /// plain <see cref="EntryLine"/>s with no <see cref="GstLineTax"/>, so it failed the gate) rested on "no OTHER path
    /// currently stamps <c>GstLineTax</c> on a ledger-only Sales voucher" — true of today's code, not a structural
    /// property of the data. Keying on what the user actually DID at posting time fixes both.</para>
    ///
    /// <para>Existing (pre-v49) data reads flag = false ⇒ every already-posted voucher prints exactly as it did
    /// before (ER-13).</para>
    ///
    /// <para><b>Conjunct 4 (F2) — the FOOTING INVARIANT.</b> The flag is a plain boolean that round-trips through
    /// export/import (correctly — an exported service invoice must not silently downgrade to a plain voucher), so a
    /// crafted canonical file can set it on a voucher this app never posted from the Accounting Invoice screen.
    /// Measured: exporting a hand-keyed GST sale, inserting <c>isAccountingInvoice="true"</c> and re-importing parsed
    /// with 0 errors and applied cleanly — and the voucher then printed a TAX INVOICE understating the posted debt by
    /// the whole tax (Taxable 5,000 / Tax 0 / Grand 5,000 against a posted party leg of 5,900), with an empty rate
    /// breakup. So the flag alone is not enough: the projection must also RECONCILE. <see cref="ServiceInvoiceFoots"/>
    /// requires the projected Grand Total (Σ service legs + Σ posted forward tax + Σ posted forward cess) to equal the
    /// posted party leg; when it does not, the voucher is NOT a service tax invoice and prints as the plain Dr/Cr
    /// voucher a pre-slice build produced. Every genuine service invoice foots by construction (the accept path builds
    /// the party leg from exactly those three sums), so this is byte-identical on the real path (ER-13).</para>
    ///
    /// <para><b>Conjuncts 5 (F9) and 6 (F11)</b> extend the same idea from the TOTALS to the two statements the totals
    /// cannot police — see <see cref="TaxedLegsCarryTheirTax"/> (a taxable supply may not be billed at NIL GST; the
    /// route is ordinary use, not tampering) and <see cref="RateBreakupReconciles"/> (the printed rate ROW must
    /// reconcile to the invoice's own taxable total). Every genuine service invoice satisfies both by construction.</para>
    /// </summary>
    public static bool IsServiceAccountingInvoice(Company company, Voucher voucher)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(voucher);
        return IsAccountingInvoiceShape(company, voucher, VoucherBaseType.Sales);
    }

    /// <summary>
    /// <b>The INWARD mirror of <see cref="IsServiceAccountingInvoice"/></b> (census T0-11 slice S3): a ledger-only
    /// <b>PURCHASE</b> posted from the Accounting Invoice entry mode — the shape that prints as a recipient-side
    /// RECORD of the supplier's service document (RQ-11a, which puts the "purchase accounting-(service)-invoice"
    /// inside its scope in as many words).
    ///
    /// <para><b>Why it is a second predicate and not a widened first one.</b> <see cref="IsServiceAccountingInvoice"/>
    /// answers "may we ISSUE a Rule-46 tax invoice for this ledger-only voucher?", and Sales-only is the CORRECT
    /// answer — CGST Act §31(1)/(2) attach the duty to "a registered person <b>supplying</b>". It is also a conjunct
    /// of <see cref="IsBillOfSupply"/>'s exempt limb, which feeds <see cref="IsBillOfSupplyForFiling"/> and through
    /// it the NIC e-Way Part-A <c>docType</c> we file with a government portal. Widening it to make a PURCHASE print
    /// would move that filing and would title a supplier's document as ours. So the entitlement predicate is left
    /// byte-for-byte alone and the inward shape gets its own name, consulted only by
    /// <see cref="ClassifyPrintedDocument"/> — the same seam slice S2 used for the item pass.</para>
    ///
    /// <para><b>Every conjunct is the outward one, unchanged, and each is direction-neutral for a stated reason.</b>
    /// <see cref="Gstr1.ServiceLegs"/> yields any non-party, non-tax leg whose ledger carries a SAC block, which on a
    /// purchase is the expense leg; <see cref="TaxedLegsCarryTheirTax"/> refuses a supply the ledger DECLARES taxable
    /// that nonetheless posted no tax at all; <see cref="RateBreakupReconciles"/> bounds the printed rate rows by the
    /// document's own value; and <see cref="ServiceInvoiceFoots"/> requires the projection to equal the posted party
    /// leg to the paisa (RQ-11a ER-4). That last one is what makes a withholding purchase — where a §194J carve-out
    /// credits TDS Payable and reduces the supplier's credit leg — print as the plain Dr/Cr voucher instead of a
    /// record overstating what the supplier is owed: <c>InvoicePrintData</c> has no vocabulary for a withholding, and
    /// a document that states a different figure from the one the books carry is worse than no document.</para>
    ///
    /// <para><b>It does NOT also test <see cref="PostedInputTaxIsFullyTagged"/>.</b> The item limb needs that guard
    /// because its value comes from the stock lines and its tax from the metadata, so the two can disagree; here the
    /// footing conjunct already compares the WHOLE projection against the posted party leg, so an untagged Input
    /// leg fails it. Adding the narrower test as well would ship a branch no test could distinguish.</para>
    /// </summary>
    public static bool IsRecordedServiceAccountingInvoice(Company company, Voucher voucher)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(voucher);
        return IsAccountingInvoiceShape(company, voucher, VoucherBaseType.Purchase);
    }

    /// <summary>The one body both directions share. Split out by slice S3 rather than copied: "one rule, many copies"
    /// is the defect class that produced two disagreeing <c>IsBillOfSupply</c> predicates (W0-9), and every conjunct
    /// below is direction-neutral, so a second body would have differed from this one only in the base type.
    /// <b>Nothing but the base type may ever differ between the two callers</b> — the moment one side gains a
    /// conjunct the other lacks, the outward document and the inward record are two rules again.</summary>
    private static bool IsAccountingInvoiceShape(Company company, Voucher voucher, VoucherBaseType baseType)
    {
        if (company.FindVoucherType(voucher.TypeId)?.BaseType != baseType) return false;
        if (voucher.HasInventoryLines) return false;
        if (!voucher.IsAccountingInvoice) return false;
        if (!Gstr1.ServiceLegs(company, voucher).Any()) return false;
        if (!TaxedLegsCarryTheirTax(company, voucher)) return false;
        if (!RateBreakupReconciles(company, voucher)) return false;
        return ServiceInvoiceFoots(company, voucher);
    }

    /// <summary>
    /// <b>Conjunct 5 (F9) — a TAXABLE supply may not be billed at NIL GST.</b> A voucher that posted no forward tax leg
    /// at all states "this supply bore no GST". That is TRUE of a zero-rated (0%, LUT/export) or wholly-exempt supply —
    /// both are genuine Rule-46 tax invoices, and admitting them is exactly what F1/FIX-0 exist for. It is FALSE of a
    /// leg whose ledger declares a TAXABLE supply at a NON-ZERO rate: such a document declares a taxable SAC supply,
    /// charges nothing for it, and prints an EMPTY rate breakup. It contradicts itself, so it is not projected as a tax
    /// invoice and prints as the plain Dr/Cr voucher it was posted as.
    ///
    /// <para><b>The reachable route is ordinary use, not tampering</b> (measured): post a service invoice while GST is
    /// OFF — the Accounting-Invoice screen is available on any Sales voucher, <c>IsAccountingGstInvoice</c> is false, so
    /// two legs post and the flag is stamped — then register for GST and classify the income ledger. The SAME
    /// already-issued voucher then printed <c>label="Tax Invoice" sac=998311 taxable=5000 tax=0 rows=0 grand=5000</c>.
    /// <see cref="ServiceInvoiceFoots"/> cannot catch it: a document that charges no tax foots trivially.</para>
    ///
    /// <para>The discriminator is what the ledger DECLARES (<see cref="Gstr1.IsNonTaxableServiceLedger"/> plus a
    /// non-zero declared rate), never "no tax was posted" — that reading would demote the zero-rated and exempt
    /// invoices F1 restored. ~~A taxable ledger declaring no rate of its own is left alone~~ — SUPERSEDED wave 14
    /// (T2-185 (2)(3), IV-399): a taxable ledger declaring no rate of its own now declares what the dated hierarchy walk
    /// resolves (or, when the walk resolves nothing, a taxable supply), see <see cref="DeclaresNonZeroRate"/>. The walk
    /// only decides the document's TITLE; the projector still prices nothing from it.</para>
    /// </summary>
    private static bool TaxedLegsCarryTheirTax(Company company, Voucher voucher)
        // Forward tax posted ⇒ nothing to object to. T1-79 sweep: side-INDEPENDENT by nature — the discriminator is
        // what the ledger DECLARES, as the paragraph above says in terms, so no posted side can move this verdict.
        // Wave 14: the loop moved into UntaxedDeclaredTaxableServiceLeg so INV-01 refuses the same document.
        => UntaxedDeclaredTaxableServiceLeg(company, voucher) is null;

    /// <summary>Review (wave 13 ib, R-F1): the rate a service leg DECLARES for <see cref="TaxedLegsCarryTheirTax"/>. A
    /// ledger's own block answers as before. A NO-block leg (IV-368, admitted only on a walk-declared SAC) declares
    /// nothing itself, so its declaration IS the walk's — the same resolve <see cref="Gstr1.IsNonTaxableServiceLedger"/>
    /// already makes for it. Without this the F9 guarantee lapsed for the Ledger master's default state: a service
    /// invoice posted while GST was off, then a group classified 998311 / 18%, printed as a "Tax Invoice" at NIL GST
    /// (measured: <see cref="IsServiceAccountingInvoice"/> True; False on main). This can only DEMOTE a document to the
    /// plain voucher. ~~An unresolved walk declares no rate and is left alone, as a rate-less block is; read through
    /// BucketingRateOf~~ — SUPERSEDED wave 14 (see the remarks): both now demote, and the read is the un-collapsed
    /// <c>BucketingResolution</c>, still the one D10 ResolveRate call site.</summary>
    /// <remarks>🔴 <b>Wave 14, track ja (T2-185 (2)(3), IV-399) — A RATE-LESS BLOCK AND AN UNRESOLVED WALK NO LONGER
    /// PASS AS A ZERO-RATED DECLARATION.</b> (2) The block arm read only <c>block.RateBasisPoints</c>, so a Taxable block
    /// with NO rate of its own (the Ledger master's blank "As per Company/Group", IV-316) declared "no non-zero rate"
    /// even though the walk the posting path uses rates it from the group: under a group declaring 998311 / 18%, an
    /// untaxed accounting invoice printed as a "Tax Invoice" at NIL GST (wave-13 verifier V6). Such a block now answers
    /// by the same walk a no-block leg does. (3) A taxable leg whose walk resolves NO rate anywhere (the ER-5 sentinel)
    /// was "left alone" and printed as a Tax Invoice at nil GST with an empty rate breakup (V7). It is not a zero-rated
    /// or exempt declaration — silence is not an exemption (ER-5), and <see cref="Gstr1.IsNonTaxableServiceLedger"/>
    /// already reads it as taxable — so a document that charged no tax on it is demoted to the plain voucher too. This
    /// can only DEMOTE: it never prices a rupee, and a leg the walk resolves to an explicit 0% stays a tax invoice.
    /// OURS (IV-399): the vendor page help.tallysolutions.com/set-up-service-ledgers-for-gst/ (last updated
    /// 2026-09-01) says only "Specify the SAC and GST Rate details for the service"; it does not speak to a document
    /// posted with neither.</remarks>
    private static bool DeclaresNonZeroRate(Company company, Voucher voucher, Domain.Ledger ledger)
    {
        if (ledger.SalesPurchaseGst is { } block && block.RateBasisPoints is { } bp) return bp > 0;
        var res = BucketingResolution(company, voucher, item: null, ledger);
        if (GstService.IsUnresolved(res)) return true;   // T2-185 (3): a taxable leg with no rate anywhere
        return res.IsTaxable && res.RateBasisPoints > 0; // T2-185 (2): a rate-less block reads the walk
    }

    /// <summary>T2-185 (2)(3), wave 14: the first leg of <see cref="UntaxedDeclaredTaxableServiceLeg"/>'s answer, or
    /// <c>null</c> when every service leg that posted no tax is genuinely zero-rated, exempt or non-taxable. Public so
    /// the INV-01 writer refuses the SAME document the print demotes (T2-185 (5)) and can name the ledger.</summary>
    public static Domain.Ledger? UntaxedDeclaredTaxableServiceLeg(Company company, Voucher voucher)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(voucher);
        if (PostedForwardRouting(voucher) is not null) return null;
        foreach (var (ledger, _, _) in Gstr1.ServiceLegs(company, voucher))
            if (!Gstr1.IsNonTaxableServiceLedger(company, voucher, ledger) && DeclaresNonZeroRate(company, voucher, ledger))
                return ledger;
        return null;
    }

    /// <summary>
    /// <b>Conjunct 6 (F11) — the printed rate ROW must reconcile too, not just the totals.</b>
    /// <see cref="ReadPostedRateGroups"/> takes the rate label and the taxable value VERBATIM off the
    /// <see cref="GstLineTax"/> metadata, and <see cref="ServiceInvoiceFoots"/> constrains only the TOTALS (it sums the
    /// tax AMOUNTS, never the declared bases). Measured: a flagged voucher whose tax legs are stamped
    /// <c>GstLineTax(head, 250, TaxableValue = 10,00,000)</c> FOOTS (5,000 + 900 = 5,900) yet printed
    /// <c>rows = 5% / taxable = 10,00,000 / cgst = 450</c> under a totals band saying ₹5,000 — a breakup row
    /// contradicting the document it sits on.
    ///
    /// <para>The bound is <b>≤</b>, not <b>=</b>, and that is load-bearing: an exempt leg and a zero-rated leg each
    /// carry value into the invoice taxable total while posting no tax line, so a genuine partly-exempt invoice has
    /// rate rows summing to strictly LESS than its taxable total (measured 10,000 of 15,000). Equality would demote it.
    /// Both figures are read from POSTED data only — the leg amounts and the leg metadata — so no live master can move
    /// this verdict.</para>
    /// </summary>
    private static bool RateBreakupReconciles(Company company, Voucher voucher)
    {
        var invoiceTaxable = 0m;
        // T1-79 sweep: magnitudes, deliberately. This is a BOUND (breakup ≤ invoice), and a magnitude sum is the
        // LOOSER bound of the two, so reading the sign here could only ever make this conjunct reject MORE documents
        // than it does today. The mixed-side shape is already refused one conjunct later by ServiceProjectionFoots,
        // which is the exact-equality test; tightening a bound that is not the detector would be change without
        // measurement.
        foreach (var (_, value, _) in Gstr1.ServiceLegs(company, voucher)) invoiceTaxable += value;

        var breakupTaxable = 0m;
        foreach (var g in ReadPostedRateGroups(voucher))
        {
            if (g.Taxable < 0m) return false;  // a negative base could otherwise mask an inflated one in the sum
            breakupTaxable += g.Taxable;
        }
        return breakupTaxable <= invoiceTaxable;
    }

    /// <summary>
    /// The F2 footing invariant: does the service projection's Grand Total equal the amount the voucher actually
    /// recorded against the party? A Rule-46 tax invoice states the debt; a document that states a different figure
    /// from the one the books carry is worse than no document. The three sums are exactly the ones
    /// <c>VoucherPrintProjector.ProjectServiceInvoice</c> adds up (it prints no round-off — the accounting-invoice
    /// accept path computes its tax with <c>applyInvoiceRoundOff: false</c> and posts no round-off leg), so this is a
    /// genuine end-to-end reconciliation of the projection against the GL, not a restatement of it.
    /// <para>A voucher with no party (hence no party leg to state a debt against) cannot be a tax invoice at all.</para>
    /// </summary>
    private static bool ServiceInvoiceFoots(Company company, Voucher voucher) =>
        ServiceProjectionFoots(company, voucher);

    /// <summary>
    /// 🔴 <b>T1-79 / T1-80 — THE ONE FOOTING MECHANISM, NOW READ BY THE IRP PAYLOAD AS WELL AS BY THE PRINTER.</b>
    /// Does the service projection (Σ SAC service legs + Σ posted forward tax + Σ posted forward cess) equal the
    /// amount the voucher actually recorded against the party? This is the <b>only</b> reconciliation of the
    /// document against the general ledger that this path has.
    ///
    /// <para><b>Why it became public — there were TWO footing mechanisms on the e-invoice path and they disagreed.</b>
    /// <c>EInvoiceJson</c> computes <see cref="IsServiceAccountingInvoice"/> (of which this is a conjunct) and used the
    /// verdict ONLY to choose <c>IsServc</c> "Y"/"N", throwing the reconciliation away; meanwhile the payload's own
    /// "footing" was structural self-consistency — T1-73 made <c>AssVal</c> be Σ <c>ItemList.AssAmt</c> by
    /// construction, which is correct and necessary but is <b>true of every payload</b> and therefore proves nothing
    /// about the books. On the shape below the two mechanisms gave opposite answers: self-consistency said "fine"
    /// (Σ AssAmt 8,500 == AssVal 8,500) while this reconciliation said "this is not a tax invoice" (projection 9,850
    /// against a posted party debit of 7,850). The structural identity stays; THIS is now the gate.</para>
    ///
    /// <para>🔴 <b>IT IS A COMPLETE DETECTOR OF THE SIGN DEFECT, AND THAT IS WHY <see cref="Gstr1.ServiceLegs"/>
    /// EXPOSES THE SIDE RATHER THAN APPLYING IT.</b> <see cref="Gstr1.ServiceLegs"/> yields MAGNITUDES. Double-entry
    /// balance then makes this comparison catch every deduction leg: a leg of value D posted on the side opposing the
    /// document's natural one reduces the party leg by D, while the magnitude sum here INCREASES by D, so the
    /// projection exceeds the party leg by exactly <b>2D</b> for every D &gt; 0 — it can never coincidentally foot.
    /// Measured: 9,850 against 7,850 on a ₹1,000 Dr exempt SAC leg, a gap of 2,000. Had <c>ServiceLegs</c> returned a
    /// SIGNED value instead, the projection would have come to 6,500 + 1,350 = 7,850, it would have footed exactly,
    /// this guard would have fallen silent, and the document would have been admitted to both the printed invoice and
    /// the IRP. Signing the source would have DELETED the detector. And there is no correct INV-01 to admit it to:
    /// NIC types <c>"AssAmt": { "type": "number", "minimum": 0, … }</c> and <c>"TotAmt"</c> likewise (published
    /// schema, <c>https://einv-apisandbox.nic.in/version1.03/generate-irn.html</c>, retrieved and checked by content),
    /// so the payload has no vocabulary for a line that subtracts.</para>
    ///
    /// <para><b>Flag-independent, which is what makes it safe to gate on (ER-13).</b> Unlike
    /// <see cref="IsServiceAccountingInvoice"/> it does not test <see cref="Voucher.IsAccountingInvoice"/>, so a
    /// pre-v49 ledger-only sale whose income ledger happens to carry a SAC block — which has no flag and never will —
    /// still foots and is still emitted exactly as before. Gating the payload on the whole six-conjunct predicate
    /// would have refused those vouchers; gating it on this one conjunct refuses only documents whose stated total
    /// disagrees with the books.</para>
    ///
    /// <para><b>🔴 THE T1-79 SWEEP — every reader of <see cref="Gstr1.ServiceLegs"/> and its verdict, recorded here
    /// once so the next reader does not have to re-derive nine of them.</b> The sign-of-a-reducing-entry has been
    /// wrong in four separate reports on this project, each time fixed at ONE call site, which is why this list is
    /// written down rather than left implicit:
    /// <list type="number">
    /// <item><c>Gstr1.AccumulateHsn</c>'s Table-12 service pass and <c>Gstr1.AccumulateServiceHsn</c> — read
    /// MAGNITUDES, deliberately UNCHANGED and REPORTED as an exposure. A mixed-side ledger document would file its
    /// exempt turnover with the wrong sign in Table 12 (measured: +1,000 filed where the leg reduces by 1,000). That
    /// is a GSTR-1 question with its own filed-return fixtures, none of which covers the shape, so narrowing it here
    /// without measurement would be the very mistake this list exists to prevent.</item>
    /// <item><see cref="IsWhollyExemptServiceSupply"/> and <see cref="TaxedLegsCarryTheirTax"/> — side-INDEPENDENT by
    /// nature: both ask only what a leg's LEDGER declares, never what the leg contributed, so no posted side can move
    /// either verdict.</item>
    /// <item><see cref="IsAccountingInvoiceShape"/>'s <c>.Any()</c> — an existence test; side cannot bear on it.</item>
    /// <item><see cref="RateBreakupReconciles"/> — a one-sided BOUND (breakup ≤ invoice). A magnitude sum is the
    /// looser of the two readings, so reading the sign could only reject MORE documents; the detector is this method,
    /// one conjunct later, so the bound is left alone.</item>
    /// <item><b>THIS method</b> — the detector. Magnitudes are load-bearing; see the paragraph above.</item>
    /// <item><c>VoucherPrintProjector</c>'s service rows — unreachable for a mixed-side document, because
    /// <c>ProjectInvoice</c> is gated on <see cref="IsServiceAccountingInvoice"/>, of which this method is a
    /// conjunct.</item>
    /// <item><c>EInvoiceJson.ServiceLegsByRate</c> and <c>EInvoiceJson.NonTaxableServiceLegs</c> — <b>the defect
    /// site.</b> The second is where a <c>ServiceLegs</c> magnitude first became an INV-01 line's OWN value and flowed
    /// straight into <c>ValDtls</c>; on the taxable path a magnitude had only ever been an apportionment share of a
    /// posted group total. Both are now preceded by
    /// <c>EInvoiceJson.RefuseUnregistrableLedgerInvoice</c>, which refuses the document before either runs.</item>
    /// </list></para>
    /// </summary>
    public static bool ServiceProjectionFoots(Company company, Voucher voucher)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(voucher);
        if (voucher.PartyId is not Guid partyId) return false;

        var partyLeg = 0m;
        var sawPartyLeg = false;
        foreach (var line in voucher.Lines)
            if (line.LedgerId == partyId) { partyLeg += line.Amount.Amount; sawPartyLeg = true; }
        if (!sawPartyLeg) return false;

        var projected = 0m;
        // T1-79 sweep: MAGNITUDES, and the paragraph above is why. This is the detector, not a victim, of the
        // sign-blindness — applying the sign here would make the defective document foot.
        foreach (var (_, value, _) in Gstr1.ServiceLegs(company, voucher)) projected += value;
        foreach (var g in ReadPostedRateGroups(voucher)) projected += g.Cgst + g.Sgst + g.Igst;
        projected += PostedCessTotal(voucher).Amount;

        return projected == partyLeg;
    }

    // ================================================================ W0-9: the posted-tax reads both layers share

    /// <summary>One posted (integrated-rate) forward tax group of a voucher — the rate in basis points and the
    /// taxable value and per-head tax the voucher actually POSTED for it.</summary>
    /// <param name="Rate">The integrated rate in basis points (1800 for an 18% supply, intra or inter).</param>
    /// <param name="Taxable">The taxable value the group's legs recorded (deduped across the CGST+SGST pair).</param>
    /// <param name="Cgst">Σ posted Central tax in the group.</param>
    /// <param name="Sgst">Σ posted State tax in the group.</param>
    /// <param name="Igst">Σ posted Integrated tax in the group.</param>
    public readonly record struct PostedRateGroup(
        int Rate, decimal Taxable, decimal Cgst, decimal Sgst, decimal Igst);

    /// <summary>
    /// The per-(integrated rate) posted tax of a voucher, read straight off its <see cref="GstLineTax"/> legs — the
    /// print-side twin of <c>Gstr1.ReadInvoiceRateGroups</c>, with the same head exclusions so the printed breakup and
    /// the filed return can never disagree: the ring-fenced Compensation Cess is not a CGST/SGST/IGST rate row (it
    /// records the SAME taxable value on its own doubled key and would inject a phantom row), and reverse-charge legs
    /// are their own bucket, not forward tax. Within one rate group every leg records the same group taxable, so the
    /// max dedups the intra CGST+SGST pair. Ordered by rate for determinism.
    /// <para><b>W0-9 — moved down from <c>VoucherPrintProjector</c> unchanged.</b> It is a conjunct of
    /// <see cref="IsServiceAccountingInvoice"/>, which <see cref="IsBillOfSupply"/> needs; the projector's service
    /// pass reads the same list, so there is still exactly one implementation.</para>
    /// </summary>
    public static List<PostedRateGroup> ReadPostedRateGroups(Voucher voucher)
    {
        ArgumentNullException.ThrowIfNull(voucher);
        var byRate = new Dictionary<int, (decimal Taxable, decimal Cgst, decimal Sgst, decimal Igst)>();
        foreach (var line in voucher.Lines)
        {
            if (line.Gst is not { } g || g.IsReverseCharge) continue;
            if (g.TaxHead == GstTaxHead.Cess) continue;
            var rate = IntegratedRateOf(g, line.Amount);
            var acc = byRate.TryGetValue(rate, out var cur) ? cur : default;
            switch (g.TaxHead)
            {
                case GstTaxHead.Central: acc.Cgst += line.Amount.Amount; break;
                case GstTaxHead.State: acc.Sgst += line.Amount.Amount; break;
                case GstTaxHead.Integrated: acc.Igst += line.Amount.Amount; break;
                default: continue;
            }
            if (g.TaxableValue.Amount > acc.Taxable) acc.Taxable = g.TaxableValue.Amount;
            byRate[rate] = acc;
        }
        return byRate
            .OrderBy(kv => kv.Key)
            .Select(kv => new PostedRateGroup(
                kv.Key, kv.Value.Taxable, kv.Value.Cgst, kv.Value.Sgst, kv.Value.Igst))
            .ToList();
    }

    /// <summary>
    /// The intra/inter routing the voucher's POSTED forward tax states — <c>true</c> = Integrated (inter-state),
    /// <c>false</c> = Central/State (intra-state), and <b><c>null</c> = the voucher posted no forward tax leg at all</b>
    /// and therefore states NOTHING about the routing (F1).
    ///
    /// <para>This used to be a plain <c>bool</c>, with "no tax leg" collapsing into "intra-state". That is a
    /// falsehood, not a default: a zero-rated (LUT/export) supply and a wholly-exempt one both post no tax leg
    /// (<c>ComputeAccountingInvoiceGst</c> skips a non-taxable line, and <c>GstService.AddHead</c> early-returns on a
    /// zero amount), and calling them intra-state made the document restate the SELLER's State as the buyer's, blank
    /// the buyer's real GSTIN and print CGST+SGST rows on an export. The three-valued answer keeps the posted tax
    /// authoritative wherever it actually spoke, and stays silent where it did not.</para>
    ///
    /// <para>The ring-fenced Compensation Cess is NOT a routing signal — it posts to a single Cess head regardless of
    /// intra/inter — and reverse-charge legs are the recipient's liability, not this document's forward tax.</para>
    /// </summary>
    public static bool? PostedForwardRouting(Voucher voucher)
    {
        ArgumentNullException.ThrowIfNull(voucher);
        var sawIntraHead = false;
        foreach (var line in voucher.Lines)
        {
            if (line.Gst is not { IsReverseCharge: false } g) continue;
            switch (g.TaxHead)
            {
                case GstTaxHead.Integrated: return true;
                case GstTaxHead.Central:
                case GstTaxHead.State: sawIntraHead = true; break;
            }
        }
        return sawIntraHead ? false : null;
    }

    /// <summary>The sales value ledger for rate resolution: the posted line ledger carrying a Sales/Purchase GST
    /// block, else the first non-party, non-tax ledger on the voucher.
    /// <para><b>W0-9 — moved down from <c>VoucherPrintProjector</c> unchanged</b>, because
    /// <see cref="IsBillOfSupply"/>'s exempt limb needs it.</para>
    /// <para><b>🔴 W0-10 review (finding #7) — THE STATED REASON HAS CHANGED AND THE SUBTLETY HAS NOT.</b> This note
    /// used to say the ledger choice must match "<c>ProjectInvoice</c>'s rate resolution", or the printed title could
    /// contradict the printed breakup. <b>W0-10 removed that call site entirely</b> — the projector resolves no rate at
    /// all any more; every printed figure is read off the posted legs. The surviving consumer is
    /// <see cref="IsWhollyExemptItemSupply"/>, the exempt limb of <see cref="IsBillOfSupply"/>, which is direction-
    /// neutral and shared with the inward (<see cref="IsInwardBillOfSupply"/>) side — so what must not drift is that
    /// the OUTWARD and INWARD limbs classify one voucher's value ledger the same way. <b>The <c>partyId</c> exclusion
    /// is load-bearing and must not be "simplified" away</b>: without it the party ledger itself can be returned as the
    /// fallback value ledger, and a party carries no <c>SalesPurchaseGst</c>, so the taxability read would silently
    /// answer from the wrong master.</para></summary>
    public static Domain.Ledger? ResolveValueLedger(Company company, Voucher voucher, Guid? partyId)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(voucher);
        // T2-210: on an item invoice the value ledger is the one carrying the STOCK. A freight ledger with its own SAC beside a
        // sales ledger with no GST block used to win here, so under Ledger First the goods were rated by the freight's SAC.
        var onlyStock = voucher.HasInventoryLines && voucher.Lines.Any(
            l => company.FindLedger(l.LedgerId) is { } x && ItemInvoiceTaxSplit.IsStockLeg(company, x));
        Domain.Ledger? fallback = null;
        foreach (var l in voucher.Lines)
        {
            var led = company.FindLedger(l.LedgerId);
            if (led is null || (onlyStock && !ItemInvoiceTaxSplit.IsStockLeg(company, led))) continue;
            if (led.SalesPurchaseGst is not null) return led;
            if (led.Id != partyId && led.GstClassification is null && fallback is null) fallback = led;
        }
        return fallback;
    }

    /// <summary>One posted reverse-charge tax line in a report window (Phase 9 slice 2; RQ-7).</summary>
    /// <param name="Voucher">The voucher the RCM line was posted on (a Purchase for an inward RCM supply).</param>
    /// <param name="Gst">The line's GST detail (head, rate, taxable value; carries the RCM tag + scheme).</param>
    /// <param name="Amount">The posted tax amount (paisa-exact).</param>
    /// <param name="IsOutputLiability">True ⇒ the RCM Output liability leg (→ GSTR-3B 3.1(d)); false ⇒ the ITC leg.</param>
    /// <param name="Scheme">The ITC bucket for the ITC leg (ImportOfServices → 4A(2), OtherRcm → 4A(3)); <c>null</c> on the liability leg.</param>
    public readonly record struct RcmLine(
        Voucher Voucher, GstLineTax Gst, Money Amount, bool IsOutputLiability, RcmItcScheme? Scheme);

    /// <summary>
    /// Enumerates every posted <b>reverse-charge</b>-tagged tax line in the window <c>[from, to]</c> (Phase 9 slice 2;
    /// RQ-7), a pure projection over the posted lines' <see cref="GstLineTax.IsReverseCharge"/> tag — never a recompute
    /// (ER-9). RCM breaks the 1:1 base-type→direction map (a Purchase yields an Output liability), so this scans <b>all</b>
    /// directions, filtered for cancelled / optional / provisional / post-dated-after-<paramref name="to"/> (via
    /// <see cref="LedgerBalances.CountsAsOf(Voucher, DateOnly, VoucherBaseType?)"/>) and the lower date bound. A line
    /// posting to an <c>IsReverseCharge</c> classification ledger is the output liability (→ 3.1(d)); an RCM-tagged line on
    /// an ordinary Input ledger is the ITC (→ 4A(2)/4A(3)). GST-off companies yield nothing.
    /// </summary>
    public static IEnumerable<RcmLine> RcmLines(
        Company company, DateOnly from, DateOnly to, Guid? registrationId = null)
    {
        if (!company.GstEnabled) yield break;

        // v61 (census 6.23): the RCM sweep walks company.Vouchers directly, so it carries the same refusal and the
        // same filter as PostedDirectionalVouchers — a 3B section 3.1(d) that folded every registration's reverse
        // charge into one registration's return would be a wrong filed figure, not a cosmetic one.
        EnsureRegistrationScoped(company, registrationId);

        foreach (var v in company.Vouchers)
        {
            if (v.Date < from) continue;
            var type = company.FindVoucherType(v.TypeId);
            if (type is null) continue;
            if (!LedgerBalances.CountsAsOf(v, to, type.BaseType)) continue; // cancelled/post-dated/date filter
            if (registrationId is { } reg && RegistrationOf(v) != reg) continue;
            foreach (var line in v.Lines)
            {
                if (line.Gst is not { IsReverseCharge: true } g) continue;
                var isOutput = company.FindLedger(line.LedgerId)?.GstClassification is { IsReverseCharge: true };
                yield return new RcmLine(v, g, line.Amount, isOutput, g.RcmScheme);
            }
        }
    }

    /// <summary>
    /// 🔴 <b>THE SIGN a posted voucher contributes to a figure on its OWN return side</b> — <c>+1</c> adds,
    /// <c>-1</c> reduces, <c>0</c> means "this document does not belong on that side at all".
    /// <b>READ THIS BEFORE CHANGING IT: ITS ABSENCE WAS A MEASURED 133% ITC OVERSTATEMENT ON A FILED GSTR-6.</b>
    ///
    /// <para><b>It is APPENDED at the end of this class on purpose.</b> Four documents and ADRs cite line numbers in
    /// this file, and placing these ~60 lines beside <see cref="DirectionOf"/> — where they belong by topic — drifted
    /// five load-bearing citations off the code they describe. The repo's own
    /// <c>LoadBearingCitationContentTests</c> caught it. Appending leaves every existing line number intact, so this
    /// position is load-bearing: <b>do not "tidy" it up next to DirectionOf.</b></para>
    ///
    /// <para><see cref="DirectionOf"/> answers <i>which side</i> a base type sits on, and it is right. It does NOT
    /// answer <i>which way</i> the document pushes that side's figure, and nothing else did either. Each side has
    /// exactly one <b>return</b> document, and a return REDUCES its side:</para>
    /// <list type="bullet">
    ///   <item>Outward side {Sales, Credit-Note}: a sales-return <b>credit note reduces</b> outward tax.</item>
    ///   <item>Inward side {Purchase, Debit-Note}: a purchase-return <b>debit note reduces</b> input tax (ITC).</item>
    /// </list>
    ///
    /// <para><b>The inward half was the defect, and it was invisible because the outward half looked done.</b>
    /// <b>FOUR</b> call sites hand-rolled <c>BaseType == CreditNote ? -1 : 1</c> (GSTR-1 Table 4B, the Kerala cess
    /// return, <c>Gstr6.TurnoverOf</c>, and <c>CompositionTaxService.TurnoverBase</c> — an earlier draft of this
    /// comment said "three" and missed the last one, which is exactly the drift this helper exists to end; all four
    /// are now routed here). On an <b>Output</b> sweep that expression is CORRECT. On an <b>Input</b> sweep it is a
    /// silent no-op — the base types there are Purchase and Debit-Note, and neither is a credit note — so every inward
    /// sweep added a purchase return's tax to ITC instead of subtracting it. Measured on GSTR-6: an ISD that bought a
    /// ₹50,000 input service at 18% (₹9,000 ITC) and returned ₹20,000 of it (₹3,600) reported and DISTRIBUTED
    /// ₹12,600.00 against a true net of ₹5,400.00 — 233% of the right figure, 133% overstated — apportioned across real
    /// GSTINs, with UndistributedCredit showing 0.00 so the return looked perfectly footed. The same mapping fed the
    /// ITC gate (T1-64), which advised claiming ₹12,600.00 against ₹5,400.00 available, and GSTR-3B Table 4(A)(5),
    /// which claimed it. Signing in one report and not the other three is why this is answered HERE, once.
    /// </para>
    ///
    /// <para><b>Why a §34 debit note on an OUTWARD supply returns 0 rather than -1.</b> One base type serves two
    /// documents (see <see cref="PurchaseReturnRecordTitle"/>): a purchase-return record, and a §34(3) note revising
    /// UPWARD a supply made BY us. The second is an <b>outward</b> document whose base type nonetheless maps to
    /// <see cref="GstTaxDirection.Input"/>; it is projected — signed by <see cref="GstCreditDebitNoteLink.CdnType"/> —
    /// into the output buckets by its own table, so on an inward sweep it must be EXCLUDED, not negated. Negating it
    /// would reduce ITC by a figure that was never ITC. The discriminator is the one
    /// <c>ClassifyNoteDocument</c> already uses: the linked ORIGINAL invoice's base type.</para>
    ///
    /// <para><b>An UNLINKED note keeps its side's return meaning</b> (-1 on the inward side). Without a
    /// <see cref="GstCreditDebitNoteLink"/> the §34 discriminator is absent, and <see cref="DirectionOf"/> has already
    /// placed the voucher on the inward side; treating it as the purchase return it is posted as agrees with that
    /// placement and is the conservative direction — it reduces credit rather than inflating it. A book that posts no
    /// note at all never reaches either branch, so this is byte-identical for it (ER-13).</para>
    ///
    /// <para><b>Sources (R7).</b> The arithmetic is the statute's, not ours: CGST Act §34 gives the note to the person
    /// who supplied, and CGST Rule 39(1)(b) — "<i>the amount of the credit distributed shall not exceed the amount of
    /// credit available for distribution</i>", retrieved and read by content at
    /// <c>taxinformation.cbic.gov.in/content/html/tax_repository/gst/rules/cgst_rules/active/chapter5/rule39_v1.00.html</c>
    /// — is the cap a purchase return moves down.</para>
    ///
    /// <para>🔴 <b>THE COMPLETE CONSUMER SWEEP, so the next reader does not have to re-derive it.</b> Found by
    /// <c>grep -rn "PostedGstVouchers\|PostedDirectionalVouchers\|DirectionOf("</c> over <c>src/</c>. Every sweep
    /// that accumulates money off a voucher's tax lines is listed, with how it is settled:</para>
    /// <list type="bullet">
    ///   <item><b>INWARD, signed here:</b> <c>Gstr6.Build</c>, <c>ItcGateView.Build</c>, <c>Gstr3b.ReadSide</c>,
    ///     <c>TaxAnalysis.ReadSide</c>.</item>
    ///   <item><b>INWARD, excluded rather than signed:</b> <c>Gstr4</c> (already filtered to
    ///     <c>BaseType == Purchase</c> before this slice — the project's own correct pattern, and the model for the
    ///     next one); <c>Gstr2bReconciler.BuildBooksRegister</c> (a return is not a supplier invoice and has no 2B
    ///     line to pair with — see the note there).</item>
    ///   <item><b>OUTWARD, routed here (behaviour unchanged, drift surface removed):</b> <c>Gstr1</c> Table 4B,
    ///     <c>KeralaFloodCessReturn</c>, <c>Gstr6.TurnoverOf</c>, <c>CompositionTaxService</c>.</item>
    ///   <item><b>NOT voucher sweeps, correct by construction, deliberately NOT touched:</b> <c>Gstr9c</c>,
    ///     <c>ElectronicLedgersView</c>, <c>GstSetOffService</c>, <c>GstDepositService</c>,
    ///     <c>GstReversalService</c>. These read the tax LEDGER's Dr/Cr legs, and the real voucher-entry path posts
    ///     a return note with <c>reverseSides: true</c> (<c>VoucherEntryViewModel</c> → <c>ComputeInvoiceTax</c>),
    ///     so a purchase return's input-tax leg is already a CREDIT and the ledger arithmetic nets it without any
    ///     base-type logic. Signing them would DOUBLE the reduction.</item>
    /// </list>
    ///
    /// <para>🔴 <b>THE SIGN IS READ OFF THE BASE TYPE, NEVER OFF <c>DrCr</c>, AND THAT IS NOT A STYLE CHOICE.</b>
    /// The sweeps above read <see cref="GstLineTax"/> metadata and the line's <see cref="EntryLine.Amount"/>
    /// <i>magnitude</i>; none of them consults the side. So the fix must be — and is — independent of which side the
    /// voucher posted its tax to. <c>PurchaseReturnDirectionTests</c> pins that both ways round: the same return
    /// nets identically whether it is posted invoice-shaped or with the real UI's reversed sides.</para>
    ///
    /// <para><b>The OUTWARD mirror is REAL, MEASURED and DELIBERATELY NOT FIXED HERE</b> — an unlinked sales-return
    /// credit note inflates GSTR-3B 3.1(a) and the GSTR-1 rate row the same way. It is not half-fixed because
    /// GSTR-3B 3.1(a) and GSTR-1 are cross-checked by the portal against each other, so signing one alone would
    /// replace a wrong figure with a wrong pair; and GSTR-1's B2B section emits one row per INVOICE, which makes an
    /// unlinked credit note there a document-classification question, not only a sign. See the long note in
    /// <c>Gstr3b.ReadSide</c>.</para>
    /// </summary>
    public static int SignOf(Company company, Voucher voucher, VoucherBaseType baseType)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(voucher);

        if (baseType is not (VoucherBaseType.CreditNote or VoucherBaseType.DebitNote))
            return DirectionOf(baseType) is null ? 0 : 1;

        // 🔴 A §34 NOTE BELONGS TO THE SIDE OF THE SUPPLY IT ADJUSTS, NOT TO THE SIDE ITS OWN BASE TYPE LANDS ON.
        // The discriminator is the LINKED ORIGINAL's base type — the same one ClassifyNoteDocument keys on, and for
        // the same statutory reason: §34 puts the note on "the registered person who has supplied".
        //
        // Both base types land on the WRONG side for one of their two documents, and the rule is symmetric:
        //   · DebitNote  → DirectionOf says INWARD. A §34(3) upward revision of OUR OWN SALE (original = Sales) is
        //     an OUTWARD document ⇒ contributes 0 to the inward sweep. Negating it would reduce ITC by a figure
        //     that was never ITC.
        //   · CreditNote → DirectionOf says OUTWARD. A note recording the SUPPLIER's credit note on a purchase
        //     (original = Purchase — the shape ClassifyNoteDocument titles PurchaseReturnRecordTitle) is an INWARD
        //     document ⇒ contributes 0 to the outward sweep.
        //
        // 🔴 THE CREDIT-NOTE HALF WAS MISSING AND IT IS A SECOND WRONG-SIDE DEFECT, pre-existing rather than
        // introduced here: all four outward sites hand-rolled `BaseType == CreditNote ? -1 : 1`, which returned -1
        // for a purchase-linked credit note and so REDUCED an OUTWARD figure by an inward document. Measured
        // consequences, all on the outward side: CompositionTaxService understates the composition dealer's taxable
        // turnover (and therefore the tax payable); Gstr6.TurnoverOf shrinks a recipient's t1, which moves the
        // Rule 39(1)(f) pro rata and so moves credit BETWEEN real GSTINs; KeralaFloodCessReturn shrinks the cess
        // base; GSTR-1 Table 4B shrinks the RCM outward value. No test covered the shape — every credit-note link
        // in the suite points at a Sales original — which is why centralising the rule here is what exposed it.
        //
        // Returning 0 is "not on this side at all", which is strictly narrower than a sign change: it REMOVES a
        // contribution that was never this side's, and it leaves the separate, still-open outward question — how an
        // UNLINKED sales-return credit note should be signed in GSTR-1/3B together — completely untouched.
        if (CdnLinkFor(company, voucher) is { OriginalInvoiceVoucherId: Guid originalId }
            && company.FindVoucher(originalId) is { } original
            && company.FindVoucherType(original.TypeId)?.BaseType is { } originalBase
            && DirectionOf(originalBase) is { } originalDirection
            && originalDirection != DirectionOf(baseType))
        {
            return 0;
        }

        return -1;
    }

    /// <summary>
    /// 🔴 <b>Whether a stock line is EXPLICITLY non-taxable — the per-line taxability discriminator, and the one
    /// thing the <c>singleRate</c> collapse had no way to ask.</b> The item mirror of
    /// <c>Gstr1.IsNonTaxableServiceLedger</c>, which already existed for ledger legs while the GOODS side had none.
    ///
    /// <para><b>The defect it closes (root cause of T1-59, and of the same collapse in the EWB-01 and INV-01
    /// emitters).</b> Every item consumer shortcut the per-line rate resolution whenever a voucher posted exactly ONE
    /// GST rate group — <c>groups.Count == 1 ? groups[0].Rate : null</c> — on the reasoning that a single-rate
    /// invoice's lines all belong to that one group. That reasoning is false the moment the invoice MIXES taxable and
    /// exempt goods: the exempt line posted no tax and contributed nothing to the group's taxable value, yet the
    /// collapse stamped the group's rate on it anyway. Measured on a Widget ₹50,000 @ 18% + exempt Fresh Milk
    /// ₹20,000 invoice: GSTR-1 Table 12 filed ₹1,285.71 of CGST and ₹1,285.71 of SGST against the EXEMPT HSN 040110,
    /// understated taxed HSN 847130 by the same amount per head, and dropped the ₹20,000 of exempt turnover out of
    /// the exempt bucket entirely; the EWB-01 declared <c>cgstRate</c> 9 / <c>sgstRate</c> 9 on the milk; the INV-01
    /// declared <c>GstRt</c> 1800 with real rupee tax on it.
    ///
    /// <para><b>Why the answer is NOT <see cref="BucketingRateOf"/> returning 0.</b> That method deliberately
    /// collapses BOTH "explicitly non-taxable" and the ER-5 "unresolved" sentinel to <c>0</c>, so it cannot tell them
    /// apart — and the difference is the whole question. <b>ER-5: silence is not an exemption.</b> An unresolved line
    /// is NOT reported non-taxable here; it keeps the collapse's shipped behaviour rather than being newly declared
    /// exempt on a filed return. This is exactly the discrimination <see cref="IsWhollyExemptItemSupply"/> makes.</para>
    ///
    /// <para><b>It agrees with the POSTING by construction.</b> <c>VoucherEntryViewModel.ComputeItemInvoiceGst</c>
    /// builds the tax base with the same two steps in the same order — <c>IsUnresolved</c> ⇒ fail fast, then
    /// <c>if (!res.IsTaxable) continue; // Exempt/Nil/Non-GST ⇒ no tax</c> — so a line this returns <c>true</c> for is
    /// precisely a line that contributed nothing to the posted tax, and therefore may never receive a share of it
    /// back.</para>
    /// </summary>
    /// <param name="valueLedger">The per-VOUCHER value ledger from <see cref="BucketingValueLedger"/>. Passed in
    /// rather than resolved here because the ancestry climb behind it is the only costly part of the walk, and every
    /// caller already hoists it out of its per-line loop.</param>
    public static bool IsNonTaxableStockLine(
        Company company, Voucher voucher, Domain.Ledger? valueLedger, VoucherInventoryLine line)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(voucher);
        ArgumentNullException.ThrowIfNull(line);

        var res = new GstService(company).ResolveRate(
            company.FindStockItem(line.StockItemId), valueLedger, voucher.Date);
        if (GstService.IsUnresolved(res)) return false;  // ER-5: silence is not an exemption
        return !res.IsTaxable;                           // Exempt / Nil-rated / Non-GST
    }

    /// <summary>
    /// 🔴 <b>THE HSN/SAC A DOCUMENT FILES FOR A STOCK LINE — the ONE resolver every HSN consumer calls</b> (GSTR-1
    /// Table 12 and so GSTR-9 Tables 17/18, the printed invoice, INV-01 and EWB-01). Walks the five-rung hierarchy in
    /// the order <see cref="GstConfig.SourceOfHsnSacDetails"/> names; see
    /// <see cref="GstService.ResolveDocumentHsnSac"/>. <c>null</c> means no rung declares one, and each consumer
    /// spells that absence its own way, as the note on <see cref="ItemRungHsnSacOf"/> explains.
    ///
    /// <para>🔴 <b>Wave 9: <see cref="ItemRungHsnSacOf"/> used to be called <c>HsnSacOf(StockItem)</c> and was what all
    /// four consumers read</b>, which made the stock item the whole answer and left the source option with no reader.
    /// It was renamed so no consumer keeps calling it; drift lock D7b keeps it inside the walk.</para>
    /// </summary>
    /// <param name="valueLedger">The voucher's value ledger, from <see cref="BucketingValueLedger"/> — hoisted by
    /// the caller because it is a per-voucher fact.</param>
    public static string? HsnSacOf(Company company, StockItem? item, Domain.Ledger? valueLedger)
    {
        ArgumentNullException.ThrowIfNull(company);
        return new GstService(company).ResolveDocumentHsnSac(item, valueLedger);
    }

    /// <summary>
    /// 🔴 <b>T2-162 (census 6.12) — a §34 note LINKED TO AN INWARD ORIGINAL (a Purchase): the supplier's document,
    /// which adjusts a supply made TO us.</b> True iff the note carries a <see cref="GstCreditDebitNoteLink"/> whose
    /// original voucher resolves and whose base type maps to <see cref="GstTaxDirection.Input"/>.
    ///
    /// <para><b>What it fixes.</b> <c>Gstr3b.ReadCdn</c> and <c>Gstr1.BuildTable9B</c> walked EVERY link as an OUTWARD
    /// note, and <c>Gstr3b.ReadSide</c> excluded every linked note from the ITC sweep, so a purchase-linked note's
    /// INPUT legs moved GSTR-3B 3.1(a) by ±₹360 and never reduced 4(A)(5) — GSTR-9C 12F −360.00 on a reloaded book
    /// whose 9C books anchor was already right. CGST Act §34(1)/(3) put the note on "the registered person who has
    /// supplied", and GSTR-1 is the statement of outward supplies, so a note on a purchase belongs to our inward
    /// side and nowhere in GSTR-1.</para>
    ///
    /// <para><b>The discriminator is the LINKED ORIGINAL's base type</b> — the same one <see cref="SignOf"/> and the
    /// printed-document classifier key on, so the three cannot disagree about which side a note is on. A note with
    /// a CONSOLIDATED (null) original is left to its own base type exactly as before: that shape is <c>T2-163</c>'s and
    /// is owned by another track this wave, and reading it off the posted legs here would re-file a wrong-posted
    /// outward debit note as an ITC reduction.</para>
    ///
    /// <para>🔴 <b>AND THE NOTE MUST NOT HAVE POSTED OUTPUT TAX (wave 9 review, fa).</b> Voucher entry gives a CREDIT
    /// Note OUTPUT legs whatever original it is linked to (<c>VoucherEffects.IsPurchaseSideInvoice</c> is Purchase /
    /// Debit Note only), so a credit note keyed against a purchase on the item-invoice screen books Output CGST/SGST
    /// on the debit side. Re-reading that note as an ITC reduction took ₹36 off 4(A)(5) while the books still showed
    /// OUTPUT tax reduced: GSTR-9C 12F +36.00 and Table 11 +36.00 on a reloaded book whose returns had reconciled
    /// before this fix. A return must say what the books posted, so a note whose tax sits on an Output ledger keeps
    /// its outward routing; the posting itself is the <c>T2-163</c> class (voucher-entry GST direction).</para>
    /// </summary>
    public static bool IsInwardLinkedCreditDebitNote(Company company, Voucher voucher)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(voucher);
        return CdnLinkFor(company, voucher) is { OriginalInvoiceVoucherId: Guid originalId }
            && company.FindVoucher(originalId) is { } original
            && company.FindVoucherType(original.TypeId)?.BaseType is { } originalBase
            && DirectionOf(originalBase) == GstTaxDirection.Input
            && !voucher.Lines.Any(l => l.Gst is not null
                && company.FindLedger(l.LedgerId)?.GstClassification is { Direction: GstTaxDirection.Output });
    }

    /// <summary>
    /// <b>The supplier location a document is judged from</b> (T2-209, IV-538): the State of the GST registration it is
    /// recorded under. <c>null</c> / the primary id ⇒ <see cref="GstConfig.HomeStateCode"/> exactly as stored, so a
    /// company with one registration reads what it always read; an id the company no longer holds falls back to the same.
    /// <para><b>Ground.</b> CGST Act s.25(4) (taxinformation.cbic.gov.in, opened by content 2026-12-20): a person with more
    /// than one registration shall, "in respect of each such registration, be treated as distinct persons". The vendor
    /// records the choice with F3 ("select the registration under which you want to create the voucher",
    /// help.tallysolutions.com/tally-prime/gst-regular-sales/gst-sales-tally/).</para>
    /// </summary>
    public static string? SupplierStateCodeOf(Company company, Guid? registrationId)
    {
        ArgumentNullException.ThrowIfNull(company);
        var home = company.Gst?.HomeStateCode;
        if (registrationId is not { } id || id == GstRegistration.PrimaryId) return home;
        return company.Gst?.FindRegistration(id)?.StateCode ?? home;
    }

    /// <summary>Whether a stock line (or, with <paramref name="item"/> <c>null</c>, a service ledger) resolves <b>Taxable at
    /// 0%</b>: neither exempt (<see cref="IsNonTaxableStockLine"/>) nor unresolved. Read by <see cref="ItemInvoiceTaxSplit"/>
    /// alone (T2-208).</summary>
    public static bool IsTaxableAtZero(Company company, Voucher voucher, StockItem? item, Domain.Ledger? valueLedger)
    {
        var res = BucketingResolution(company, voucher, item, valueLedger);
        return res.IsTaxable && res.RateBasisPoints == 0;
    }

    /// <summary>The State of the registration a voucher is recorded under (<see cref="RegistrationOf"/>).</summary>
    public static string? SupplierStateCodeOf(Company company, Voucher voucher)
    {
        ArgumentNullException.ThrowIfNull(voucher);
        return SupplierStateCodeOf(company, RegistrationOf(voucher));
    }

    /// <summary>The GSTIN a voucher is issued under: its own registration's, the company's first one for a voucher
    /// recorded under that (or under an id the company no longer holds). A document states it beside
    /// <see cref="SupplierStateCodeOf(Company, Voucher)"/>, and NIC checks the two against each other.</summary>
    public static string? SupplierGstinOf(Company company, Voucher voucher)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(voucher);
        var id = RegistrationOf(voucher);
        return id != GstRegistration.PrimaryId && company.Gst?.FindRegistration(id) is { } issuing
            ? issuing.Gstin
            : company.Gst?.Gstin;
    }

    /// <summary>
    /// 🔴 <b>T2-226 (wave 19, track pb; IV-590) — THE SAME RULE FOR A PARTY, WHICH ALSO READS THE PARTY TYPE.</b> A
    /// supply to (or from) a party typed <see cref="GstPartyType.Sez"/> is inter-State whatever the two States are.
    /// IGST Act 2017 s.7(5), read by content 2026-12-22 on CBIC's tax information portal
    /// (<c>taxinformation.cbic.gov.in/content/html/tax_repository/gst/acts/2017_IGST_Act/active/chapteriv/section7_v1.00.html</c>):
    /// "Supply of goods or services or both,-" ... "(b) to or by a Special Economic Zone developer or a Special Economic
    /// Zone unit;" ... "shall be treated to be a supply of goods or services or both in the course of inter-State trade or
    /// commerce." So a same-State sale to an SEZ unit bears IGST, which is what lets GSTR-9 4D and INV-01 SEZWP (both of
    /// which read the posted IGST) ever see it. Before this the rule compared States only, and a Maharashtra SEZ buyer of a
    /// Maharashtra seller was charged CGST / SGST.
    /// <para>Placed at the end of the file on purpose: the line citations other documents make into this file must not move.</para>
    /// <para><b>The unroutable answer is kept:</b> a book with no home State still answers <c>null</c>, typed SEZ or not.
    /// <b>Every other party is unchanged</b> (ER-13), and so is every reader that passes a bare State code.</para>
    /// </summary>
    public static bool? RoutingOf(Company company, PartyGstDetails? party, Guid? registrationId)
    {
        var byState = RoutingOf(company, party?.StateCode, registrationId);
        if (byState is null) return null;                                  // cannot route — no supplier location
        if (party is { PartyType: GstPartyType.Sez }) return true;         // IGST Act s.7(5)(b)
        return byState;
    }
}
