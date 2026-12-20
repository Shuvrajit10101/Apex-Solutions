using System;
using System.Collections.Generic;
using System.Linq;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Services;

namespace Apex.Desktop.ViewModels;

/// <summary>
/// 🔴 <b>Phase 10.11 S5c — the INVERSE of the two engine appenders that write onto a plain-grid voucher's lines:</b>
/// the TDS withholding carve-out (<see cref="TdsService.BuildCarveOut"/>) and the reverse-charge self-accounting
/// pair (<see cref="RcmService.BuildReverseCharge"/>). Given a POSTED voucher it hands back the lines the operator
/// actually KEYED, plus a <b>pin</b> describing the derived shape, or a named refusal when the posted shape cannot
/// be inverted.
///
/// <para>🔴 <b>THE RULE THIS CLASS AND ITS CALLERS IMPLEMENT — stated once, in one place.</b>
/// <i>The POSTED VOUCHER decides WHETHER a leg is derived; the AMENDED CONTENT decides HOW MUCH; and any
/// disagreement between them is REFUSED BY NAME.</i> Concretely:
/// <list type="number">
///   <item><b>No detection is ever run for a family the posted voucher does not already carry.</b> A voucher posted
///     with no withholding cannot ACQUIRE one because a party master gained a <c>DeducteeType</c> after posting —
///     the detector is not consulted at all. This is the S5b behaviour, unchanged, and it is why lifting the
///     refusal does not regress the SIMPLE rows.</item>
///   <item><b>A voucher posted WITH a derived leg re-derives it, and can never silently lose it.</b> The carve is
///     re-computed by the same engine from the restored gross; if today's masters no longer produce the same
///     SHAPE (section, deductee, rate, or the reverse-charge head/scheme set) the alteration is refused with a
///     sentence naming what moved. Silence is the one outcome that is not available.</item>
/// </list></para>
///
/// <para>🔴 <b>RE-CARVE FROM THE RESTORED GROSS — never re-apply the stored carve to a new base.</b> On a
/// TDS-carved purchase the operator keys a GROSS; the posted lines carry the DERIVED net party credit plus a
/// separate TDS-Payable leg. <see cref="Invert"/> therefore adds the withheld amount back onto the party leg and
/// DROPS the payable leg, so the grid the operator re-opens holds the figure they typed. Re-applying the stored
/// carve to a new base instead would drift the party credit by exactly the carve — a silent wrong figure, and the
/// worst outcome available in this phase (design §3.2, the inversion trap).</para>
///
/// <para>🔴 <b>And the mirror obligation on the GST side: RECOMPUTE the stamp, never copy it</b> (design finding
/// L3-07). GSTR-1 and GSTR-3B read the STAMPED <see cref="GstLineTax.TaxableValue"/>, not the posted amounts, so a
/// replacement carrying a stale stamp makes a filed return declare a figure the book does not hold. Nothing
/// upstream catches it — <c>LedgerService.Replace</c> is symmetric with <c>Post</c> — so it is a CALLER obligation,
/// discharged by dropping every engine-written reverse-charge line here and rebuilding it through
/// <see cref="RcmService.BuildReverseCharge"/> at accept.</para>
/// </summary>
public static class VoucherAlterationDerivedLegs
{
    /// <summary>
    /// The TDS carve-out shape read off the POSTED voucher. Only <see cref="RestoredGross"/> is free to move under
    /// an alteration; the other three are the drift guard.
    /// </summary>
    /// <param name="NatureId">The posted Nature of Payment (section) — pinned, so a re-carve cannot silently
    /// re-section the withholding when the expense ledger's default has moved since posting.</param>
    /// <param name="DeducteeLedgerId">The posted deductee — pinned, so the carve cannot migrate to a different
    /// party leg.</param>
    /// <param name="RateBasisPoints">The posted rate — pinned, so a moved rate master, or a deductee PAN added or
    /// removed since posting (which flips the §206AA no-PAN rate), is refused rather than silently applied.</param>
    /// <param name="SectionCode">The posted section code, for the refusal sentences.</param>
    /// <param name="PostedTdsAmount">
    /// What was actually withheld (0 below threshold). 🔴 <b>READ, not merely written</b>: this field was
    /// captured and never compared, which left the applies/not-applies transition entirely unguarded — a posted
    /// withholding was silently DELETED whenever the cumulative-FY projection moved for any reason other than the
    /// voucher's own gross. <c>VoucherEntryViewModel.ApplyReCarve</c> is where it is compared, and the comment
    /// there records the three measured routes.
    /// </param>
    /// <param name="RestoredGross">The party's gross obligation as KEYED — the net credit plus the withheld
    /// amount. This is the figure the re-opened grid shows and the base the re-carve works from.</param>
    /// <param name="PostedExemptInLieuOfPan">T2-188 (wave 15 kb review) — the posted line's
    /// <see cref="TdsLineTax.ExemptInLieuOfPan"/> stamp. Read, like <paramref name="PostedTdsAmount"/>: a voucher
    /// posted below threshold and one posted as an exempt transporter payment both carry TDS 0, so without this
    /// the re-carve could move a posted voucher between Form 26Q's Exempt in lieu of PAN block and the TDS Not
    /// Deducted report on a narration-only alteration.</param>
    public sealed record TdsPin(
        Guid NatureId, Guid DeducteeLedgerId, int RateBasisPoints, string SectionCode,
        Money PostedTdsAmount, Money RestoredGross, bool PostedExemptInLieuOfPan = false);

    /// <summary>
    /// The reverse-charge shape read off the POSTED voucher, as a sorted multiset of per-line signatures
    /// (ledger · side · head · rate · ITC scheme). <b>Amounts are deliberately absent</b>: they are what an
    /// alteration is allowed to move. Everything else is drift.
    /// </summary>
    /// <param name="IsImportOfServices">The supply routing the pair was posted under, read off the stamped ITC scheme.</param>
    /// <param name="PostedTaxables">The taxable value of each reverse-charge leg, sorted: which rows fired.</param>
    public sealed record RcmPin(
        IReadOnlyList<string> Signature, bool IsImportOfServices = false, IReadOnlyList<decimal>? PostedTaxables = null)
    {
        /// <summary>True when a freshly recomputed reverse-charge line set has the same shape as the posted one.</summary>
        public bool Matches(IEnumerable<EntryLine> recomputed) =>
            Signature.SequenceEqual(SignatureOf(recomputed));
    }

    /// <summary>The keyed lines plus the pins — what <c>ForAlter</c> rehydrates from and <c>AcceptAlteration</c>
    /// re-derives against.</summary>
    public sealed record Inversion(IReadOnlyList<EntryLine> KeyedLines, TdsPin? Tds, RcmPin? Rcm)
    {
        /// <summary>True when the posted voucher carries no engine-derived leg at all — the SIMPLE shape S5b
        /// already served, where <see cref="KeyedLines"/> is the posted line list unchanged.</summary>
        public bool IsPlain => Tds is null && Rcm is null;
    }

    /// <summary>
    /// Inverts <paramref name="voucher"/>'s engine-derived legs. Returns <c>null</c> and sets
    /// <paramref name="inversion"/> when the posted shape can be re-keyed; otherwise returns the named refusal
    /// and leaves <paramref name="inversion"/> null.
    /// </summary>
    public static string? Invert(Company company, Voucher voucher, out Inversion? inversion)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(voucher);
        inversion = null;

        var lines = voucher.Lines.ToList();

        if (InvertReverseCharge(company, lines, out var rcmPin) is { } rcmRefusal) return rcmRefusal;
        if (InvertWithholding(company, lines, out var tdsPin) is { } tdsRefusal) return tdsRefusal;

        // Whatever GST stamp is LEFT after the reverse-charge pair has been lifted was not written by an appender
        // this class can invert — a hand-stamped line from a canonical-XML import, or an engine family whose own
        // refusal arm did not fire. Refusing it keeps the "never echo a stamp" obligation absolute: there is no
        // path from here that carries an un-recomputed GstLineTax into a replacement.
        if (lines.FirstOrDefault(l => l.HasGst) is { } stamped)
        {
            var head = stamped.Gst!.TaxHead;
            return $"This voucher carries an engine-stamped {head} GST figure on a line that is not part of a "
                 + "reverse-charge pair — the taxable value GSTR-1 and GSTR-3B read. It cannot be re-derived from "
                 + "the entry grid, and carrying it forward unchanged would let a return declare a figure the book "
                 + "no longer holds.";
        }

        if (lines.FirstOrDefault(l => l.HasTcs) is { } collected)
        {
            var section = collected.Tcs!.CollectionCode;
            return $"This voucher carries a TCS collection ({section}): the collected amount and its assessable "
                 + "value are stamped on the line and read by Form 27EQ. TCS is collected on the INVOICE screens, "
                 + "never on the Dr/Cr grid, so this grid has nothing to re-derive it from.";
        }

        inversion = new Inversion(lines, tdsPin, rcmPin);
        return null;
    }

    /// <summary>
    /// T2-214 (wave 18) — the inverse for a PURCHASE ACCOUNTING (service) INVOICE, which the Particulars grid re-keys. The
    /// same two inversions as <see cref="Invert"/>, with three differences that belong to that screen:
    /// <list type="bullet">
    ///   <item><see cref="Inversion.KeyedLines"/> keeps the party leg at its POSTED net, because the invoice's Bill-wise panel
    ///     is targeted at the net; <see cref="TdsPin.RestoredGross"/> holds the gross. So a bill split over several
    ///     references is no obstacle here.</item>
    ///   <item>The forward-charge GST legs stay in the list, tagged: that screen's own engine stamped them and re-derives
    ///     them on accept.</item>
    ///   <item>An import of services, and the pair a composition dealer posts, can both be told apart: the first by its
    ///     stamped ITC scheme, the second because that screen posts each cost debit straight after its liability leg.</item>
    /// </list>
    /// </summary>
    public static string? InvertAccountingInvoice(Company company, Voucher voucher, out Inversion? inversion)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(voucher);
        inversion = null;

        if (voucher.Lines.Any(l => l.HasTcs))
            return "This purchase carries a TCS collection, which is collected on a sale, so it can only have arrived from "
                 + "an import and this screen has nothing to re-derive it from.";
        if (voucher.Lines.FirstOrDefault(l => l.Gst is { Adjustment: not null }) is { } adjusted)
            return $"This accounting invoice carries a GST statutory adjustment ({adjusted.Gst!.Adjustment}) on one of its "
                 + "legs. It was computed for a return period, not keyed on the Particulars grid, so re-accepting would "
                 + "drop it.";

        var lines = voucher.Lines.ToList();
        if (InvertReverseCharge(company, lines, out var rcmPin, accountingInvoice: true) is { } rcmRefusal) return rcmRefusal;

        // InvertWithholding wants ONE detail and a childless party leg. The party's copy of a withheld detail is the shape
        // builds before wave 18 posted (Voucher.TdsAssessments), and the split is the Bill-wise panel's to re-key.
        var carved = lines
            .Select(l => l.LedgerId == voucher.PartyId && l.Side == DrCr.Credit
                ? new EntryLine(l.LedgerId, l.Amount, l.Side,
                    tds: voucher.TdsAssessments.Any(t => ReferenceEquals(t, l.Tds)) ? l.Tds : null)
                : l)
            .ToList();
        if (InvertWithholding(company, carved, out var tdsPin) is { } tdsRefusal) return tdsRefusal;
        if (tdsPin is not null && tdsPin.DeducteeLedgerId != voucher.PartyId)
            return $"This accounting invoice withholds {tdsPin.SectionCode} TDS from a ledger that is not its party, so it can "
                 + "only have arrived from an import.";
        lines.RemoveAll(l => l.HasTds && l.LedgerId != voucher.PartyId);

        inversion = new Inversion(lines, tdsPin, rcmPin);
        return null;
    }

    // ------------------------------------------------------------------ the TDS carve-out

    /// <summary>
    /// Removes the TDS-Payable leg and restores the party's GROSS credit, mutating <paramref name="lines"/> in
    /// place. Two posted shapes exist and they fail differently, so both are matched explicitly rather than by a
    /// tag scan:
    /// <list type="bullet">
    ///   <item><b>Withheld</b> — <c>Cr Party = NET</c> (untagged) beside <c>Cr TDS Payable = TDS</c> carrying the
    ///     <see cref="TdsLineTax"/>. The payable leg goes; the party leg is restored to <c>net + TDS</c>.</item>
    ///   <item><b>Below threshold</b> — no payable leg at all; the party is credited the FULL gross and the detail
    ///     (with <c>TdsAmount</c> 0) rides that line so the FY cumulative projection still counts the assessment.
    ///     Only the tag comes off; the amount was never carved.</item>
    /// </list>
    /// </summary>
    private static string? InvertWithholding(Company company, List<EntryLine> lines, out TdsPin? pin)
    {
        pin = null;

        var tagged = lines.Where(l => l.HasTds).ToList();
        if (tagged.Count == 0) return null;
        if (tagged.Count > 1)
            return $"This voucher carries {tagged.Count} withholding assessments on its lines. The entry screen "
                 + "computes exactly one carve-out per voucher, so it cannot re-key this shape — it can only have "
                 + "arrived from an import.";

        var carveLine = tagged[0];
        var detail = carveLine.Tds!;

        if (company.FindLedger(detail.DeducteeLedgerId) is null)
            return "The deductee party this voucher withheld tax from is no longer in this company, so the "
                 + "withholding cannot be re-computed and the gross that was keyed cannot be restored.";

        // The section is the pin the re-carve is measured against, so a voucher whose section is not in this
        // company is refused AT THE DOOR rather than opened and refused at accept. That shape is reachable: the
        // canonical import builds a TdsLineTax straight from XML, and a company that never enabled TDS has no
        // Nature of Payment at all.
        if (company.FindNatureOfPayment(detail.NatureId) is null)
            return $"This voucher withheld TDS under section {detail.SectionCode}, which is not one of this "
                 + "company's Natures of Payment — the deduction cannot be re-computed, so the gross the operator "
                 + "keyed cannot be restored and the screen cannot re-open it.";

        // Below-threshold shape: the detail rides the party's own (full-gross) credit.
        if (carveLine.LedgerId == detail.DeducteeLedgerId)
        {
            if (detail.TdsAmount.Amount != 0m)
                return "The withholding detail on this voucher sits on the deductee's own line while recording a "
                     + "deducted amount, which is not a shape this screen posts — a deducted amount always sits on "
                     + "a separate TDS Payable leg. This voucher can only have arrived from an import.";

            var index = lines.IndexOf(carveLine);
            lines[index] = Untagged(carveLine);
            pin = new TdsPin(detail.NatureId, detail.DeducteeLedgerId, detail.RateBasisPoints, detail.SectionCode,
                Money.Zero, carveLine.Amount, detail.ExemptInLieuOfPan);
            return null;
        }

        // Withheld shape: carveLine is the TDS Payable leg.
        if (detail.TdsAmount.Amount == 0m)
            return "This voucher records a zero withholding on a leg that is not the deductee's, which is not a "
                 + "shape this screen posts. It can only have arrived from an import.";
        if (carveLine.Amount != detail.TdsAmount)
            return $"The TDS Payable leg on this voucher is {carveLine.Amount} while the withholding detail it "
                 + $"carries records {detail.TdsAmount}. The two disagree, so the gross the operator keyed cannot "
                 + "be recovered by adding the withholding back.";

        var partyLines = lines
            .Where(l => l.Side == DrCr.Credit && l.LedgerId == detail.DeducteeLedgerId && !l.HasTds)
            .ToList();
        if (partyLines.Count != 1)
            return partyLines.Count == 0
                ? "This voucher withholds tax from a party that has no credit line left on it, so the gross that "
                + "was keyed cannot be recovered."
                : $"This voucher withholds tax from a party credited on {partyLines.Count} separate lines, so "
                + "there is no single leg to add the withholding back onto.";

        var party = partyLines[0];
        var gross = party.Amount + detail.TdsAmount;

        // 🔴 THE CHILDREN COME BACK TO THE GROSS TOO, and that is not decoration: the entry grid demands that a
        // bill-wise split sum to the line amount and that a cost split total it per category, so restoring the leg
        // to the gross while leaving a split keyed at the net produces a grid the screen refuses to accept
        // ("Bill-wise allocations for 'X' must sum to the line amount"). This is the exact inverse of
        // TdsService.CarveBills / CarveCosts, which take the withheld amount OUT of the single reference.
        var restoredBills = RestoreAllocation(
            party.BillAllocations, detail.TdsAmount,
            b => new BillAllocation(b.RefType, b.Name, b.Amount + detail.TdsAmount, b.DueDate, b.CreditPeriodDays));
        var restoredCosts = RestoreAllocation(
            party.CostAllocations, detail.TdsAmount,
            a => new CostAllocation(a.CategoryId, a.CentreId, a.Amount + detail.TdsAmount));

        // More than one reference on a withheld leg cannot have come from this screen (the carve refuses to post
        // it), so it is an import shape, and there is no way to decide which reference the withholding came out of.
        if (restoredBills is null && party.BillAllocations.Count > 1)
            return $"This voucher's withheld credit to the deductee is split across {party.BillAllocations.Count} "
                 + "bill references. The gross the operator keyed can only be restored by adding the withholding "
                 + "back onto one of them, and there is no way to tell which — so this shape cannot be re-keyed on "
                 + "the entry grid.";
        if (restoredCosts is null && party.CostAllocations.Count > 1)
            return $"This voucher's withheld credit to the deductee is split across {party.CostAllocations.Count} "
                 + "cost-centre allocations. The gross the operator keyed can only be restored by adding the "
                 + "withholding back onto one of them, and there is no way to tell which — so this shape cannot be "
                 + "re-keyed on the entry grid.";

        lines.Remove(carveLine);
        lines[lines.IndexOf(party)] = new EntryLine(
            party.LedgerId, gross, party.Side,
            restoredBills,
            restoredCosts,
            party.BankAllocation,
            party.Forex,
            narration: party.Narration);   // census 5.11 (v68)

        pin = new TdsPin(detail.NatureId, detail.DeducteeLedgerId, detail.RateBasisPoints, detail.SectionCode,
            detail.TdsAmount, gross);
        return null;
    }

    /// <summary>
    /// Adds <paramref name="tds"/> back onto the ONE allocation the carve took it out of. <c>null</c> when there is
    /// nothing to restore (no allocation at all) <b>and</b> when there is more than one — the caller distinguishes
    /// those two cases by the source count, because only the second is a refusal.
    /// </summary>
    private static IReadOnlyList<T>? RestoreAllocation<T>(
        IReadOnlyList<T> allocations, Money tds, Func<T, T> restore)
    {
        if (allocations.Count != 1) return null;
        return tds.Amount == 0m ? allocations : new[] { restore(allocations[0]) };
    }

    private static EntryLine Untagged(EntryLine line) =>
        new(line.LedgerId, line.Amount, line.Side,
            line.BillAllocations.Count > 0 ? line.BillAllocations : null,
            line.CostAllocations.Count > 0 ? line.CostAllocations : null,
            line.BankAllocation,
            line.Forex,
            narration: line.Narration);   // census 5.11 (v68): the below-threshold deductee row keeps its narration

    // ------------------------------------------------------------------ the reverse-charge pair

    /// <summary>
    /// Removes every engine-written reverse-charge line, mutating <paramref name="lines"/> in place. Under a
    /// REGULAR registration the pair is <c>Cr RCM Output {head}</c> + <c>Dr Input {head}</c> and BOTH legs carry
    /// <c>GstLineTax.IsReverseCharge</c>, so the tag is a complete and exact selector.
    ///
    /// <para>🔴 <b>A COMPOSITION-SHAPED pair is refused by name rather than inverted, and that is a measured
    /// limit, not an oversight.</b> Under composition <c>BuildReverseCharge</c> routes the balancing debit to the
    /// non-creditable "RCM Tax" expense ledger and deliberately leaves it UNTAGGED (there must be no ITC-tagged
    /// line, because composition blocks all credit). An untagged ordinary expense debit is indistinguishable from
    /// one the operator keyed, so lifting it would mean guessing — and guessing wrong either drops a real expense
    /// leg or keeps an engine one.</para>
    ///
    /// <para>🔴 <b>The shape is read off the BOOK, never off today's registration type — and it used to be the
    /// other way round, which failed in BOTH directions.</b> <c>company.Gst.RegistrationType</c> is a master an
    /// operator can change in production (the GST configuration screen), and the two directions were measured:
    /// a voucher posted under REGULAR, whose balancing debit IS tagged and IS exactly invertible, became
    /// PERMANENTLY unalterable the moment the company opted into composition — refused by a sentence describing a
    /// shape it demonstrably did not have; and a voucher posted under COMPOSITION, after a conversion to Regular,
    /// OPENED, put the engine's untagged RCM-tax debit on the grid as if the operator had keyed it, and left the
    /// alteration screen out of balance by exactly that leg (Dr 11,800.59 against Cr 10,000.50) before refusing
    /// with a raw engine exception telling the operator to enable GST on a company where GST was already enabled.
    /// The posted shape is self-describing and needs no master at all: under Regular each pair is a tagged CREDIT
    /// plus a tagged DEBIT, and under composition it is a tagged CREDIT with an UNTAGGED debit — so "no tagged
    /// reverse-charge debit" IS the composition shape.</para>
    /// </summary>
    private static string? InvertReverseCharge(
        Company company, List<EntryLine> lines, out RcmPin? pin, bool accountingInvoice = false)
    {
        pin = null;

        var rcmLines = lines.Where(l => l.Gst is { IsReverseCharge: true }).ToList();
        if (rcmLines.Count == 0) return null;

        var compositionCosts = accountingInvoice ? CompositionCostLegs(company, lines) : null;
        if (rcmLines.All(l => l.Side == DrCr.Credit) && compositionCosts is null)
            return "This voucher self-accounts reverse charge with the balancing debit booked to the non-creditable "
                 + "RCM tax expense, carrying no tax tag at all — the shape a COMPOSITION registration posts, "
                 + "because composition blocks input credit. That leg is indistinguishable on the grid from an "
                 + "expense the operator keyed, so the engine's own lines cannot be told apart from the keyed ones.";

        // The supply KIND is keyed at entry and is persisted NOWHERE, so an import-of-services voucher cannot be
        // re-opened under the routing it was posted with: the screen rehydrates the selector to Domestic and shows
        // "Domestic inward supply (§9(3) / §9(4))" on a §5(3) voucher. The ITC scheme IS on the book, which is what
        // makes that refusable at the DOOR rather than opened under a re-labelled routing and refused at accept —
        // and a wrong routing on the screen is a wrong figure even when nothing is posted.
        var importOfServices = rcmLines.Any(l => l.Gst!.RcmScheme == RcmItcScheme.ImportOfServices);
        if (importOfServices && !accountingInvoice)
            return "This voucher self-accounts reverse charge on an IMPORT OF SERVICES (§5(3), GSTR-3B table "
                 + "4A(2)). The supply kind is keyed on the entry screen and is not stored on the voucher, so "
                 + "re-opening it would show the supply routed as a domestic inward supply — a different table of "
                 + "the return from the one this voucher was posted under.";

        pin = new RcmPin(SignatureOf(rcmLines), importOfServices,
            rcmLines.Where(l => l.Side == DrCr.Credit && l.Gst!.TaxHead is GstTaxHead.Central or GstTaxHead.Integrated)
                .Select(l => l.Gst!.TaxableValue.Amount).OrderBy(a => a).ToList());
        foreach (var l in rcmLines.Concat(compositionCosts ?? [])) lines.Remove(l);
        return null;
    }

    /// <summary>
    /// The untagged cost debits of a composition dealer's reverse-charge pairs on an accounting invoice, or <c>null</c> when
    /// the posted legs do not have that shape. That screen appends each pair whole, so the debit follows its liability leg,
    /// for the same amount, on the engine's own cost ledger.
    /// </summary>
    private static List<EntryLine>? CompositionCostLegs(Company company, List<EntryLine> lines)
    {
        if (company.FindLedgerByName(GstService.RcmNonCreditableCostLedgerName) is not { } cost) return null;
        var found = new List<EntryLine>();
        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i] is not { Side: DrCr.Credit, Gst.IsReverseCharge: true }) continue;
            if (i + 1 >= lines.Count || lines[i + 1] is not { Side: DrCr.Debit, Gst: null } debit
                || debit.LedgerId != cost.Id || debit.Amount != lines[i].Amount) return null;
            found.Add(debit);
        }
        return found;
    }

    /// <summary>
    /// 🔴 <b>The order-independent shape signature of an ITEM INVOICE's engine-stamped tax legs</b> — ledger, side,
    /// head and rate, sorted. The item screen's inverse RE-DERIVES those legs through <c>ComputeItemInvoiceGst</c>
    /// (the same engine that stamped them), so what has to be pinned is not the figures — an alteration is allowed
    /// to move those — but the SHAPE: which heads, at which rates, to which ledgers. A rate master moved since
    /// posting, an item repointed to another HSN, a party's state changed from intra to inter: each of those
    /// silently restates the tax on a narration-only amendment, and each shows up here as a signature that no
    /// longer matches. <b>Amounts are excluded on purpose</b>, exactly as they are from <see cref="SignatureOf"/>.
    ///
    /// <para>🔴 <b>WHAT THIS SIGNATURE IS BLIND TO — enumerated, because a guard that does not say where it stops
    /// gets read as covering everything.</b> It compares ledger, side, head and <see cref="GstLineTax.RateBasisPoints"/>
    /// and NOTHING ELSE, so each of the following moves a stamped figure without moving the signature:
    /// <list type="number">
    ///   <item><b>The Compensation-Cess MAGNITUDE</b> whenever the cess is not uniformly ad-valorem. The Cess leg's
    ///     <c>RateBasisPoints</c> is a REPRESENTATIVE value, not the cess's rate: <c>ComputeInvoiceTax</c> writes
    ///     the ad-valorem bp only when every cess line in the rate group carries the same ad-valorem rate, and the
    ///     constant sentinel <c>0</c> for a Specific (per-unit) cess, an RSP-factor cess, and any group mixing two
    ///     ad-valorem cess rates. A per-unit cess master moved from one figure to another therefore leaves this
    ///     signature identical. <b>Covered instead</b> by <see cref="CessMagnitudeDriftRefusal"/>, which both accept
    ///     paths run BEFORE this comparison — the cess is pinned by its AMOUNT on the posted rows because there is
    ///     no rate on the leg to pin it by.</item>
    ///   <item><b>An INTRA-state GST rate master moved between an even bp and the odd bp above it</b> — because
    ///     the CGST/SGST legs are stamped with <c>integratedBp / 2</c>, an INTEGER division, so 500 and 501 both
    ///     stamp 250. Measured on a purchase item invoice: moving the item's rate 5.00% → 5.01% left the signature
    ///     at <c>[Central@250, State@250]</c> on both sides and the alteration was accepted with "Purchase No. 1
    ///     altered." while the ITC moved 185.19 → 185.56 and the supplier's credit 3,888.90 → 3,889.27. An
    ///     INTER-state invoice is safe (the IGST leg carries the full bp). <b>Covered instead</b> by
    ///     <see cref="TaxMagnitudeDriftRefusal"/>, which both accept paths run AFTER this comparison — the drift is
    ///     invisible to a rate comparison at any precision the leg carries, so it is pinned by AMOUNT (census
    ///     T0-14, closed).</item>
    ///   <item><b>The stamped <see cref="GstLineTax.TaxableValue"/>, and with it a TAXABILITY flip that another
    ///     line of the same rate group masks.</b> Excluding the base is right for an ordinary amendment (which
    ///     moves bases), but it also hides a moved MASTER: measured on a two-item invoice with both items at 18%,
    ///     flipping ONE item Taxable → Exempt left the signature at <c>[Central@900, State@900]</c> while the
    ///     stamped base fell 7,654.15 → 3,950.44 and the supplier's credit fell 9,031.90 → 8,365.23 — accepted,
    ///     silently. Only a flip that empties the whole rate group would be caught here, because only then does a
    ///     leg disappear. <b>Covered instead</b> by <see cref="TaxMagnitudeDriftRefusal"/>, which pins the stamped
    ///     taxable value as well as the amount (census T0-15, closed).</item>
    ///   <item><b>Everything on a leg that carries no <see cref="EntryLine.Gst"/> stamp at all</b> — the value leg,
    ///     the party leg, the additional-cost legs, a round-off leg, and the RCM expense leg (which is pinned
    ///     separately by <see cref="SignatureOf"/>).</item>
    ///   <item><b>The number of legs per (ledger, side, head, rate) key.</b> The comparison is a sorted SEQUENCE, so
    ///     two legs collapsing into one WOULD show; but two legs of the same key swapping amounts would not.</item>
    /// </list>
    /// <b>No limb of this list is OPEN.</b> The two that were (the integer half-rate collapse and the masked
    /// taxability flip) are closed by <see cref="TaxMagnitudeDriftRefusal"/>; the remaining two are statements of
    /// what this signature is FOR, not gaps — a leg with no stamp is not an engine tax leg, and the sequence
    /// comparison is what makes the leg COUNT part of the shape. Anything added to this list must arrive with a
    /// test that reddens when its covering guard is deleted.</para>
    /// </summary>
    internal static IReadOnlyList<string> TaxHeadSignature(IEnumerable<EntryLine> lines) =>
        lines
            .Where(l => l.HasGst)
            .Select(l => string.Join(
                "|", l.LedgerId.ToString("N"), l.Side.ToString(), l.Gst!.TaxHead.ToString(),
                l.Gst.RateBasisPoints.ToString(System.Globalization.CultureInfo.InvariantCulture)))
            .OrderBy(x => x, StringComparer.Ordinal)
            .ToList();

    /// <summary>
    /// Σ of the engine-stamped <b>Compensation-Cess</b> legs on a posted voucher, as a magnitude (the side is
    /// uniform — Input on a purchase, Output on a sale — so the amounts add without sign). Zero when the voucher
    /// carries no cess leg at all, which is the ordinary case.
    /// </summary>
    internal static Money StampedCessTotal(IEnumerable<EntryLine> lines) =>
        new(lines.Where(l => l.Gst is { TaxHead: GstTaxHead.Cess }).Sum(l => l.Amount.Amount));

    /// <summary>
    /// 🔴 <b>THE CESS-MAGNITUDE PIN — the half of the tax-shape check that <see cref="TaxHeadSignature"/>
    /// structurally cannot do.</b> A Compensation-Cess leg records its head and a rate that is a SENTINEL for every
    /// valuation mode except a uniformly-ad-valorem group (<c>GstService.ComputeInvoiceTax</c>), so a cess master
    /// moved from ₹400/unit to ₹900/unit leaves the signature byte-identical while the re-derived cess — and the
    /// party's balance with it — moves by the difference. Pinning it therefore has to be done by AMOUNT.
    ///
    /// <para><b>Comparing amounts does not refuse ordinary amendments,</b> which is the trap this shape avoids:
    /// <paramref name="reDerivedOnPostedRows"/> is the cess today's masters put on the <b>POSTED</b> item rows, not
    /// on the amended ones. The item rows are therefore held fixed on both sides and the ONLY thing that can make
    /// the two figures differ is a master (or a date) that moved since posting. Amending a quantity, a rate or a
    /// line moves the cess freely and is not seen here at all — exactly as the shape signature lets a tax figure
    /// move while pinning which legs there are.</para>
    ///
    /// <para><b>Run this BEFORE <see cref="TaxHeadSignature"/>,</b> so a cess that moved is named as cess rather
    /// than reaching the operator inside the generic "the tax heads or their rates have moved" sentence — which on
    /// a specific-cess drift is not even true, since the heads and rates are precisely what did NOT move.</para>
    /// </summary>
    /// <param name="documentWord">"invoice" or "bill" — the word the calling screen calls its document by.</param>
    internal static string? CessMagnitudeDriftRefusal(
        Money stamped, Money reDerivedOnPostedRows, string documentWord)
    {
        if (stamped.Amount == reDerivedOnPostedRows.Amount) return null;

        return $"The Compensation Cess on this {documentWord} is not the cess it was posted with: the SAME item "
             + $"rows value at {F(reDerivedOnPostedRows)} under today's masters, against the {F(stamped)} that is "
             + $"stamped on the {documentWord}. A per-unit or retail-price cess records no rate on its tax leg, so "
             + "a moved cess master does not change the shape of the tax at all — only the money. Alter re-computes "
             + "the AMOUNT of a posted tax leg, never restates it because a master moved under a document nobody "
             + "touched, because GSTR-1 and GSTR-3B read the stamped figure. Correct the cess master, or raise a "
             + $"credit note and a fresh {documentWord}.";
    }

    /// <summary>Money as the operator sees it on the screen this refusal is shown on — through the ONE grouping
    /// rule (drift lock D2), never a local copy of the format string and the culture.</summary>
    private static string F(Money m) => IndianMoneyFormat.Amount(m);

    /// <summary>
    /// 🔴 <b>THE TAX-MAGNITUDE PIN — the other half of what <see cref="TaxHeadSignature"/> structurally cannot do,
    /// and it closes BOTH of that method's formerly-open blind spots with ONE comparison.</b>
    ///
    /// <para><b>T0-14, the integer half-rate collapse.</b> <c>GstService.ComputeInvoiceTax</c> stamps the CGST and
    /// SGST legs with <c>integratedBp / 2</c> — an INTEGER division — so an intra-state rate moved from an even
    /// basis point to the odd one above it (500 → 501, 1800 → 1801) leaves BOTH legs carrying the identical half
    /// rate while the tax moves. <b>The integrated bp is not recoverable from the posted leg</b>: 250 is 500 and it
    /// is also 501, and the POSTED voucher is the only record of what it was taxed at. So the "stamp the integrated
    /// bp into the signature" shape is not available without a schema change, and even then it would only reach
    /// vouchers posted after it — the drift has to be pinned by AMOUNT.</para>
    ///
    /// <para><b>T0-15, a taxability flip masked by a same-rate sibling.</b> The shape signature excludes the
    /// stamped <see cref="GstLineTax.TaxableValue"/> — right for an ordinary amendment, which moves bases — so a
    /// master flipped Taxable → Exempt beside another item at the same rate leaves every leg standing at the same
    /// rate while the base and the tax collapse. Pinning the base needs the same treatment for the same reason.</para>
    ///
    /// <para>🔴 <b>AND IT DOES NOT REFUSE ORDINARY AMENDMENTS — the shape the cess pin proved.</b>
    /// <paramref name="reDerivedOnPostedRows"/> is the tax today's masters put on the <b>POSTED</b> item rows, not
    /// on the amended ones. The rows are therefore held fixed on both sides, which removes them as a variable: the
    /// only thing that can make the two disagree is a master (or a date, or a place of supply) that moved since
    /// posting. Amending a quantity, a rate or a line moves the tax freely and is not seen here at all. That is not
    /// an argument, it is a test — <c>An_ordinary_quantity_amendment_of_a_same_rate_invoice_is_still_accepted</c>
    /// and its POS twin exist so that turning this into a blanket refusal reddens the suite.</para>
    ///
    /// <para><b>Run this AFTER <see cref="TaxHeadSignature"/>,</b> the opposite of where the cess pin runs, and the
    /// asymmetry is deliberate. A cess drift moves NO head and NO rate, so the shape sentence would be false on it;
    /// every drift this method catches that ALSO moved a head or a rate is better named by the shape sentence, and
    /// the shape check has already returned by the time control reaches here.</para>
    /// </summary>
    /// <param name="stamped">The posted voucher's own lines — every GST-stamped one is compared.</param>
    /// <param name="reDerivedOnPostedRows">The tax lines today's masters produce from the POSTED item rows.</param>
    /// <param name="documentWord">"invoice" or "bill" — the word the calling screen calls its document by.</param>
    internal static string? TaxMagnitudeDriftRefusal(
        IEnumerable<EntryLine> stamped, IEnumerable<EntryLine> reDerivedOnPostedRows, string documentWord)
    {
        var was = MagnitudeRows(stamped);
        var now = MagnitudeRows(reDerivedOnPostedRows);
        if (was.Count == now.Count && was.Zip(now).All(p => p.First == p.Second)) return null;

        return $"The GST on this {documentWord} is not the tax it was posted with: the SAME item rows value at "
             + $"{F(TaxTotal(now))} of tax on a taxable value of {F(BaseTotal(now))} under today's masters, against "
             + $"the {F(TaxTotal(was))} on {F(BaseTotal(was))} stamped on the {documentWord}. The tax HEADS and "
             + "their rates are unchanged, so nothing about the SHAPE of the tax shows this: an intra-state rate "
             + "moved by a fraction of a point halves to the same figure on the CGST and SGST legs, and an item "
             + "flipped to exempt beside another at the same rate leaves every leg standing. Alter re-computes the "
             + $"AMOUNT of a posted tax leg, never restates it because a master moved under a {documentWord} nobody "
             + "touched, because GSTR-1 and GSTR-3B read the stamped taxable value. Correct the master, or raise a "
             + $"credit note and a fresh {documentWord}.";
    }

    /// <summary>One engine-stamped tax leg, reduced to what the magnitude comparison reads. The LEDGER is
    /// deliberately absent: <see cref="TaxHeadSignature"/> pins it and runs first, so these rows say only what the
    /// money is.</summary>
    private readonly record struct MagnitudeRow(
        GstTaxHead Head, DrCr Side, int RateBasisPoints, decimal Taxable, decimal Amount);

    /// <summary>The engine-stamped tax legs as an order-independent multiset.</summary>
    private static List<MagnitudeRow> MagnitudeRows(IEnumerable<EntryLine> lines) =>
        lines
            .Where(l => l.HasGst)
            .Select(l => new MagnitudeRow(
                l.Gst!.TaxHead, l.Side, l.Gst.RateBasisPoints, l.Gst.TaxableValue.Amount, l.Amount.Amount))
            .OrderBy(r => (int)r.Head)
            .ThenBy(r => (int)r.Side)
            .ThenBy(r => r.RateBasisPoints)
            .ThenBy(r => r.Taxable)
            .ThenBy(r => r.Amount)
            .ToList();

    private static Money TaxTotal(List<MagnitudeRow> rows) => new(rows.Sum(r => r.Amount));

    /// <summary>
    /// Σ of the DISTINCT taxable values the tax legs are stamped with — the assessable value GSTR-1 declares.
    ///
    /// <para><b>Distinct by (side, rate, base), because a rate group posts its base TWICE.</b> On an intra-state
    /// group the Central and State legs carry the SAME base at the SAME half rate, so summing every leg would
    /// double it; keying the distinct on the head instead of dropping it would double it just as surely, which is
    /// why the head is not in the key. Two different rate groups cannot collide (there is one group per rate, so
    /// their rates differ), and a Cess leg is excluded outright: it repeats its group's base under a cess rate of
    /// its own, which would add that base a second time. A 0%-rated group posts no leg at all and so contributes
    /// nothing — the same blindness GSTR-1's own taxable-value column has, and the reason this figure is quoted
    /// BESIDE the tax rather than instead of it.</para>
    /// </summary>
    private static Money BaseTotal(List<MagnitudeRow> rows) =>
        new(rows
            .Where(r => r.Head != GstTaxHead.Cess)
            .Select(r => (r.Side, r.RateBasisPoints, r.Taxable))
            .Distinct()
            .Sum(r => r.Taxable));

    /// <summary>
    /// The order-independent shape signature of a reverse-charge line set: ledger, side, head, rate and ITC scheme,
    /// sorted. <b>The taxable value and the amount are excluded on purpose</b> — they are precisely what an
    /// alteration moves, and pinning them would refuse every real amendment while pinning nothing that matters.
    /// </summary>
    internal static IReadOnlyList<string> SignatureOf(IEnumerable<EntryLine> lines) =>
        lines
            .Where(l => l.Gst is { IsReverseCharge: true })
            .Select(l =>
            {
                var g = l.Gst!;
                var scheme = g.RcmScheme is { } s ? ((int)s).ToString() : "-";
                return $"{l.LedgerId:N}|{(int)l.Side}|{(int)g.TaxHead}|{g.RateBasisPoints}|{scheme}";
            })
            .OrderBy(s => s, StringComparer.Ordinal)
            .ToList();

    /// <summary>
    /// 🔴 <b>Census 5.11 (v68) — no alteration may silently drop a per-ledger narration the operator never saw.</b>
    /// A line narration can reach a posted voucher on a line the altering screen does not show as an editable field:
    /// an engine-derived leg (a TDS-Payable leg, a re-derived GST or TCS leg on an item invoice), or any line on a
    /// screen that has no narration field at all (the POS bill). Each such screen REBUILDS its lines on accept, so
    /// before this guard the narration vanished under an ordinary "altered." message. It is a canonical import away
    /// from any book.
    ///
    /// <para>The rule: every narration on <paramref name="posted"/> must either survive onto
    /// <paramref name="rebuilt"/> or have been loaded into a field the operator could edit
    /// (<paramref name="editable"/>), which is how a deliberate clear or rewrite on the Dr/Cr grid stays legal.
    /// Matched as a multiset of texts, so two lines carrying the same words are counted twice. Returns the refusal
    /// naming the ledger and the words, or <c>null</c> when nothing would be lost.</para>
    ///
    /// <para>🔴 <b>The editable fields' CURRENT texts (<paramref name="keyedNow"/>) are taken out of the rebuilt
    /// pool before any un-excused narration is matched against it</b> (A12 review, wave 7). Without that, an
    /// editable line and a derived leg posted with the SAME words were both satisfied by the one surviving copy on
    /// the editable line, and the derived leg's narration was dropped under "altered." (measured on a withheld TDS
    /// Journal whose party and TDS-Payable legs both read "May fees").</para>
    /// </summary>
    public static string? DroppedLineNarrationRefusal(
        Company company, IEnumerable<EntryLine> posted, IEnumerable<EntryLine> rebuilt,
        IEnumerable<string> editable, IEnumerable<string> keyedNow, string documentNoun)
    {
        var available = rebuilt.Select(l => l.Narration).Where(n => n is not null).Select(n => n!).ToList();
        foreach (var keyed in keyedNow) available.Remove(keyed);   // these ride the editable lines, not derived legs
        var excused = editable.ToList();
        foreach (var line in posted)
        {
            if (line.Narration is not { } narration) continue;
            if (excused.Remove(narration)) continue;
            if (available.Remove(narration)) continue;
            var ledgerName = company.FindLedger(line.LedgerId)?.Name ?? "a ledger no longer in this company";
            return $"The posted line on '{ledgerName}' carries its own narration (\"{narration}\"), and this "
                 + "screen has no field for it on that line, so accepting would silently drop it. Cancel this "
                 + $"{documentNoun} and raise a fresh one if the narration is no longer wanted.";
        }
        return null;
    }
}
