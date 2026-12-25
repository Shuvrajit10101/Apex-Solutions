using Apex.Ledger.Domain;
using Apex.Ledger.Services;

namespace Apex.Ledger.Reports;

/// <summary>
/// One <b>ordinary-invoice amendment</b> row of GSTR-1 (Phase 9 slice 8b; RQ-29; DP-33) — Table <b>9A</b>
/// (B2BA amended B2B / B2CLA amended B2C-Large / EXPA amended exports) or Table <b>10</b> (B2CSA amended B2C-Others).
/// An amendment references the <b>original</b> document (its number + date + period) and re-states the <b>revised</b>
/// values; only the <see cref="DifferentialTax"/> (revised − original) is actually settled. Because no persisted
/// amend-link exists (adding one is a schema change, deferred), the ordinary-invoice amendment is an <b>advisory,
/// best-effort</b> projection (<see cref="Advisory"/> = true): it is detected when a document number + party seen in an
/// already-filed period reappears — restated — in the current period.
/// </summary>
public sealed record Gstr1AmendmentRow(
    string SectionCode,
    string? OriginalPartyGstin,
    string OriginalDocNumber,
    DateOnly OriginalDocDate,
    Money OriginalTaxableValue,
    Money OriginalTax,
    Money RevisedTaxableValue,
    Money RevisedCgst,
    Money RevisedSgst,
    Money RevisedIgst,
    bool Advisory)
{
    /// <summary>The form-table number this section code maps to ("9A" or "10").</summary>
    public string FormTable => Gstr1Amendments.FormTableOf(SectionCode);

    /// <summary>Σ the revised tax across heads (CGST + SGST + IGST).</summary>
    public Money RevisedTax => new(RevisedCgst.Amount + RevisedSgst.Amount + RevisedIgst.Amount);

    /// <summary>The differential taxable value settled by the amendment (revised − original).</summary>
    public Money DifferentialTaxableValue => new(RevisedTaxableValue.Amount - OriginalTaxableValue.Amount);

    /// <summary>The differential tax settled by the amendment (revised − original); only this delta is actually paid.</summary>
    public Money DifferentialTax => new(RevisedTax.Amount - OriginalTax.Amount);

    /// <summary>The recipient's name as the original document stated it (wave 21 rc, T2-250). An export (EXPA) has no GSTIN
    /// of the recipient to show, so the row is identified by this.</summary>
    public string? PartyName { get; init; }
}

/// <summary>
/// One <b>amended credit/debit note</b> row of GSTR-1 (Phase 9 slice 8b; RQ-29; DP-33) — Table <b>9C</b>
/// (CDNRA amended registered CDN / CDNURA amended unregistered CDN). Modelled cleanly off the existing §34
/// <see cref="GstCreditDebitNoteLink"/> (no schema): a credit/debit note whose <b>original invoice reference points at a
/// prior filed period</b> is the no-schema proxy for a cross-period CDN amendment. The row carries the original-invoice
/// reference and the note's <b>signed</b> revised tax (a credit note negative, a debit note positive).
/// </summary>
public sealed record Gstr1CdnAmendmentRow(
    string SectionCode,
    CdnType NoteType,
    Guid? OriginalInvoiceVoucherId,
    string? OriginalInvoiceNumber,
    DateOnly OriginalInvoiceDate,
    DateOnly NoteDate,
    Money RevisedTaxableValue,
    Money RevisedCgst,
    Money RevisedSgst,
    Money RevisedIgst)
{
    /// <summary>The form-table number this section code maps to ("9C").</summary>
    public string FormTable => Gstr1Amendments.FormTableOf(SectionCode);

    /// <summary>Σ the signed revised tax across heads (CGST + SGST + IGST).</summary>
    public Money RevisedTax => new(RevisedCgst.Amount + RevisedSgst.Amount + RevisedIgst.Amount);
}

/// <summary>
/// <b>GSTR-1 amendment tables</b> (Phase 9 slice 8b; RQ-29; DP-33; §2.16) — the projections that surface amendments of
/// earlier-period outward documents declared in the current period <c>[from, to]</c>. Section codes map to form tables
/// exactly (A14-CONFIRMED): <b>9A</b> = B2BA + B2CLA + EXPA; <b>9C</b> = CDNRA + CDNURA; <b>10</b> = B2CSA
/// (the original credit/debit notes are the existing <see cref="Gstr1.Table9B"/> — Table 9B — not an amendment). No
/// schema is added:
/// <list type="bullet">
///   <item><b>Table 9C (amended CDN)</b> reuses the §34 <see cref="GstCreditDebitNoteLink"/> — a CDN whose original
///     invoice is in a prior filed period. Fully no-schema; the linkage is real.</item>
///   <item><b>Table 9A (amended B2B)</b> is an <b>advisory</b> prior-period-delta projection (no persisted amend-link;
///     an exact link would be schema, deferred). One-amendment-per-document is enforced by dedup on the original doc ref
///     (a second re-statement in the period <b>replaces</b>, never stacks).</item>
///   <item><b>Table 10 (B2CSA)</b> — consumer supplies carry no document number to key an amendment on, so it is a
///     documented carry-forward (empty) rather than a silent auto-detection that could mis-state.</item>
/// </list>
/// The current window's start acts as the already-filed-through boundary: a document dated before <c>from</c> is prior /
/// filed. A Composition / GST-off company yields a not-applicable (empty) projection (ER-13). Deterministic; posts nothing.
/// </summary>
public sealed record Gstr1Amendments(
    DateOnly From,
    DateOnly To,
    bool Applicable,
    IReadOnlyList<Gstr1AmendmentRow> Table9A,
    IReadOnlyList<Gstr1CdnAmendmentRow> Table9C)
{
    /// <summary>Maps a GSTR-1 amendment <b>section code</b> to its <b>form-table number</b> (A14-CONFIRMED). B2BA/B2CLA/
    /// EXPA → 9A; CDNRA/CDNURA → 9C; B2CSA → 10. (Note: form-table numbers deliberately differ from the API section codes.)</summary>
    public static string FormTableOf(string sectionCode) => sectionCode switch
    {
        "B2BA" or "B2CLA" or "EXPA" => "9A",
        "CDNRA" or "CDNURA" => "9C",
        "B2CSA" => "10",
        _ => throw new ArgumentOutOfRangeException(nameof(sectionCode), sectionCode, "Unknown GSTR-1 amendment section code."),
    };

    /// <summary>Builds the GSTR-1 amendment tables for the current period <c>[from, to]</c>; a Composition / GST-off
    /// company yields a not-applicable (empty) projection (ER-13).
    ///
    /// <para>🔴 <b>T2-123 — BOTH TABLES ARE SCOPED TO <paramref name="registrationId"/>, AND BEFORE THIS NEITHER
    /// WAS.</b> An amendment table is part of a GSTR-1, and a GSTR-1 is filed for ONE registration, so the
    /// amendments declared in it are that registration's. The two legs were unscoped in two DIFFERENT ways and both
    /// are closed here together, because closing either alone is wrong:
    /// <list type="bullet">
    ///   <item><b>Table 9A</b> folded through <c>Gstr1.Build</c> with <b>no</b> registration, which
    ///     <c>GstReportSupport.EnsureRegistrationScoped</c> <b>REFUSES</b> on a multi-registration company. So on
    ///     such a book this whole projection — and <see cref="Gstr3bCorrectionAdvisory"/> with it — <b>threw</b>
    ///     rather than producing a figure. <b>Measured, not inferred:</b> <c>InvalidOperationException</c>, "This
    ///     company holds multiple GST registrations, so a GST return must name the registration it is filed for."
    ///     A reachability failure, not wrong money.</item>
    ///   <item><b>Table 9C</b> walked <c>company.CreditDebitNoteLinks</c> wholesale with no filter at all — the
    ///     THIRD report-side walker of that collection to need one, after <c>Gstr3b.ReadCdn</c> (v61) and
    ///     <c>Gstr1.BuildTable9B</c> (T2-119 ii). <b>This is the wrong money, and it was MASKED by 9A's refusal:</b>
    ///     scoping 9A alone would have made the projection reachable with 9C still folding every registration's
    ///     §34 notes into it — turning a refusal into a silently wrong filed figure, which is strictly worse.</item>
    /// </list></para>
    ///
    /// <para>🔴 <b>THE RUPEE FIGURE, MEASURED ON <c>GstAmendmentRegistrationScopeTests</c>' three-registration
    /// book.</b> Karnataka and Tamil Nadu each issue ONE §34 credit note in May against their OWN April invoice.
    /// Karnataka's Table 9C must hold <b>one</b> row and its 3B prior-period correction must be <b>−₹1,800.00</b>.
    /// With 9A scoped and 9C not, it holds <b>two</b> — the second naming Tamil Nadu's <c>TN/S/22</c> — and the
    /// correction reads <b>−₹5,400.00</b>: ₹3,600.00 of another GSTIN's credit note claimed as Karnataka's
    /// correction, a <b>200% overstatement</b>, while Tamil Nadu declares the same note in its own return. One note,
    /// filed twice, against two GSTINs — the same shape as <c>T1-64</c>/<c>T1-72</c>
    /// (<c>Gstr3b.ReadReversals</c>) and <c>T2-119</c> (ii) (<c>Gstr1.BuildTable9B</c>).</para>
    ///
    /// <para><b>Vendor-attested (R7, opened by content).</b> TallyPrime's GSTR-1 report presents "<i>Amended Credit
    /// or Debit Notes (Registered) – 9C</i>" and "<i>Amended Credit or Debit Notes (Unregistered) – 9C</i>" as
    /// sections of the same report whose registration is chosen with "<i>Press F3 (Company/Tax Registration) and
    /// select the registration for which you want to view the report</i>"
    /// (<c>help.tallysolutions.com/gstr-1-report-in-tallyprime/</c>) — so 9C is per registration.
    /// ⚠️ <b>And the sentence that cuts the other way, recorded rather than omitted:</b> the same page also says
    /// "<i>If you had created multiple registrations, the report displays the combined GST details and activities
    /// across registrations</i>", which describes the vendor's UNSCOPED landing view. This product does not offer
    /// one — <c>EnsureRegistrationScoped</c> refuses it — a divergence already shipped at v61 and deliberately not
    /// touched here. What both sentences agree on is that once a registration IS named, the report is THAT
    /// registration's.</para>
    /// </summary>
    /// <param name="registrationId">The registration the return is being filed for (census 6.23). <c>null</c> ⇒ a
    /// single-registration company, where <c>RegistrationOf</c> normalises every voucher to
    /// <c>GstRegistration.PrimaryId</c> and the filter is a no-op — every pre-v61 book is byte-identical (ER-13).</param>
    public static Gstr1Amendments Build(Company company, DateOnly from, DateOnly to, Guid? registrationId = null)
    {
        ArgumentNullException.ThrowIfNull(company);

        // A Composition dealer files no GSTR-1 (CMP-08 / GSTR-4 instead) and a GST-off company has no outward return ⇒
        // a not-applicable (empty) amendment projection (ER-13 automatic).
        if (!company.GstEnabled || company.Gst?.RegistrationType == GstRegistrationType.Composition)
            return new Gstr1Amendments(from, to, false, [], []);

        var table9C = BuildTable9C(company, from, to, registrationId);
        var table9A = BuildTable9A(company, from, to, registrationId);
        return new Gstr1Amendments(from, to, true, table9A, table9C);
    }

    /// <summary>Table 9C (CDNRA / CDNURA) — the §34 credit/debit notes posted in <c>[from, to]</c> whose original invoice
    /// falls in a <b>prior</b> filed period (dated before <c>from</c>): the no-schema proxy for a cross-period CDN
    /// amendment (§5.1). Each row carries the original-invoice reference and the note's signed revised tax (a credit note
    /// negative, a debit note positive). Deterministic order (note date, then original ref, then note type).
    ///
    /// <para>🔴 <b>T2-123 — SCOPED TO <paramref name="registrationId"/>; see <see cref="Build"/> for the measured
    /// figure.</b> This method walks <c>company.CreditDebitNoteLinks</c> directly rather than through
    /// <c>GstReportSupport.PostedDirectionalVouchers</c>, so it must apply the registration filter itself — exactly
    /// as <c>Gstr3b.ReadCdn</c> and <c>Gstr1.BuildTable9B</c> already do for the same collection. The note belongs to
    /// the registration whose voucher ISSUED it, which is also what CGST Act §34(2) binds: the duty to declare falls
    /// on the person "<i>who issues</i>" the note, so the filter must scope it OUT of this return without dropping it
    /// from its own.</para>
    /// </summary>
    /// <param name="registrationId">The registration the return is being filed for (census 6.23); <c>null</c> ⇒ a
    /// single-registration book, where the filter is a no-op (ER-13).</param>
    private static IReadOnlyList<Gstr1CdnAmendmentRow> BuildTable9C(
        Company company, DateOnly from, DateOnly to, Guid? registrationId)
    {
        if (company.CreditDebitNoteLinks.Count == 0) return [];

        // Normalised exactly as PostedDirectionalVouchers, BuildTable9B and BuildAdvanceTables do it, so naming the
        // primary explicitly and leaving it null cannot disagree about which rows belong here.
        var scope = registrationId is { } req ? (Guid?)(req == Guid.Empty ? GstRegistration.PrimaryId : req) : null;

        var rows = new List<Gstr1CdnAmendmentRow>();
        foreach (var link in company.CreditDebitNoteLinks)
        {
            // The original invoice must be in a PRIOR filed period; a same-period note is an ordinary Table 9B CDN, not
            // an amendment. A note with no original date cannot be placed in the prior/current split ⇒ skipped.
            if (link.OriginalInvoiceDate is not { } origDate || origDate >= from) continue;

            var v = company.FindVoucher(link.CdnVoucherId);
            if (v is null || v.Date < from) continue;
            var type = company.FindVoucherType(v.TypeId);
            if (type is null || !LedgerBalances.CountsAsOf(v, to, type.BaseType)) continue;
            // 🔴 T2-123: the §34 note is this registration's amendment only if this registration issued it — a note
            // issued under the Tamil Nadu GSTIN must not appear in, or move the 3B correction of, the Karnataka return.
            if (scope is { } s && GstReportSupport.RegistrationOf(v) != s) continue;
            // 🔴 T2-162 (wave 9 review, fa): the same skip Gstr1.BuildTable9B makes. A note linked to a PURCHASE is the
            // supplier's document, not one of our outward notes, so it is no more an amended CDN (CDNRA) than a CDN.
            if (GstReportSupport.IsInwardLinkedCreditDebitNote(company, v)) continue;

            var heads = ReadForwardHeads(v);
            var taxable = GstReportSupport.InvoiceTaxableValue(v).Amount;
            var sign = link.CdnType == CdnType.Credit ? -1m : 1m;

            rows.Add(new Gstr1CdnAmendmentRow(
                link.Is9BTarget ? "CDNRA" : "CDNURA", link.CdnType,
                link.OriginalInvoiceVoucherId, link.OriginalInvoiceNumber, origDate, v.Date,
                new Money(sign * taxable), new Money(sign * heads.Cgst), new Money(sign * heads.Sgst), new Money(sign * heads.Igst)));
        }
        return rows
            .OrderBy(r => r.NoteDate)
            .ThenBy(r => r.OriginalInvoiceNumber, StringComparer.Ordinal)
            .ThenBy(r => r.NoteType)
            .ToList();
    }

    /// <summary>Table 9A (B2BA, EXPA) — the <b>advisory</b> prior-period-delta projection for invoices. An
    /// amendment is detected when a (party GSTIN, invoice number) seen in an already-filed period (dated before
    /// <c>from</c>) reappears — re-stated — in the current period <c>[from, to]</c>. Because no persisted amend-link
    /// exists, this is best-effort (<see cref="Gstr1AmendmentRow.Advisory"/> = true). One-amendment-per-document: the
    /// LATEST current-period re-statement is the revised value (a second re-statement replaces, never stacks); the
    /// referenced original is the LAST filed version. Deterministic order (B2BA before EXPA; original party GSTIN, or the
    /// recipient's name on an export; then doc number).
    ///
    /// <para>🔴 <b>T2-250 (wave 21, track rc; IV-682) — TABLE 9A AMENDS TABLES 4, 5 AND 6, AND IT READ TABLE 4 ALONE.</b> The
    /// two sides were <see cref="Gstr1.B2B"/>, which holds only invoices to a GSTIN that posted tax: an SEZ supply under LUT
    /// (Table 6B at rate 0) and every export (Table 6A, with or without payment) could never be amended here. Both sides
    /// are now the documents of Table 4A, Table 6B and Table 6A <b>as the same build files them</b>
    /// (<see cref="Documents"/>): a Table 6 invoice is its rows summed, so the revised taxable value of an SEZ or export
    /// invoice is its Table 6 total (the part at rate 0 included) and the row foots with 6A / 6B. A 4A or 6B invoice is
    /// <c>B2BA</c>; a 6A invoice is <c>EXPA</c>, keyed on the recipient's name and the invoice number because the form
    /// leaves an export's GSTIN blank (that key is ours).
    /// <b>Ground, read by content 2026-12-25.</b> FORM GSTR-1 [See rule 59(1)] (cbic-gst.gov.in, CGST Rules 2017 Part B
    /// forms, pp. 103-104): "9. Amendments to taxable outward supply details furnished in returns for earlier tax periods
    /// in Table 4, 5 and 6 [including debit notes, credit notes, refund vouchers issued during current period and
    /// amendments thereof]", "9A. If the invoice/Shipping bill details furnished earlier were incorrect". Vendor,
    /// help.tallysolutions.com/gstr-1-report-in-tallyprime/ (last updated November 24, 2026): "Amended B2B Invoices – 9A"
    /// and "Amended Exports Invoices – 9A" ("Displays amendments in your export sales."). <b>Not built:</b> B2CLA (Table 5
    /// is not built), Table 6C and the shipping bill (IV-620).</para>
    ///
    /// <para>🔴 <b>T2-123 — <paramref name="registrationId"/> IS THREADED INTO BOTH <c>Gstr1.Build</c> CALLS.</b>
    /// Unscoped, both of them hit <c>GstReportSupport.EnsureRegistrationScoped</c>'s refusal on a multi-registration
    /// company, which is what made this whole projection THROW rather than project (measured — see
    /// <see cref="Build"/>). It is also the correct comparison on its own terms: an amendment is a re-statement of a
    /// document THIS registration filed, so prior and current must both be read in this registration's scope.</para>
    /// </summary>
    /// <param name="registrationId">The registration the return is being filed for (census 6.23); <c>null</c> ⇒ a
    /// single-registration book, byte-identical (ER-13).</param>
    private static IReadOnlyList<Gstr1AmendmentRow> BuildTable9A(
        Company company, DateOnly from, DateOnly to, Guid? registrationId)
    {
        // The already-filed invoices (dated before the current window) and the current window's, keyed by
        // (section, GSTIN or export recipient, number).
        var prior = Latest(Documents(Gstr1.Build(company, DateOnly.MinValue, from.AddDays(-1), registrationId)));
        var current = Latest(Documents(Gstr1.Build(company, from, to, registrationId)));

        var rows = new List<(int Seq, Gstr1AmendmentRow Row)>();
        foreach (var (key, revised) in current)
        {
            if (!prior.TryGetValue(key, out var original)) continue; // brand-new invoice this period — not an amendment
            rows.Add((original.RawNumber, new Gstr1AmendmentRow(
                key.Section, original.Gstin, original.Number, original.Date,
                new Money(original.Taxable), new Money(original.Cgst + original.Sgst + original.Igst),
                new Money(revised.Taxable), new Money(revised.Cgst), new Money(revised.Sgst), new Money(revised.Igst),
                Advisory: true) { PartyName = original.PartyName }));
        }
        // Secondary order is the RAW int voucher sequence (numeric), NOT an ordinal sort of the rendered doc string —
        // otherwise invoices 2 and 10 would sort as ("10","2"). This restores the pre-retype empty-config byte-identity
        // and is a sensible order (by underlying sequence) for affixed types too. OriginalDocNumber stays display-only.
        return rows
            .OrderBy(x => x.Row.SectionCode, StringComparer.Ordinal)
            .ThenBy(x => x.Row.OriginalPartyGstin ?? x.Row.PartyName, StringComparer.Ordinal)
            .ThenBy(x => x.Seq)
            .Select(x => x.Row)
            .ToList();
    }

    /// <summary>One invoice as Table 9A restates it: whole, whichever table of the return filed it.</summary>
    private sealed record Document(
        string Section, string PartyName, string? Gstin, string Number, DateOnly Date, int RawNumber,
        decimal Taxable, decimal Cgst, decimal Sgst, decimal Igst);

    /// <summary>T2-250 — the invoices Table 9A can amend, read off ONE build of the return: Table 4A's rows as they stand, and
    /// each invoice of Table 6B (B2BA) and Table 6A (EXPA) with its rows summed, so it carries what Table 6 files for it.</summary>
    private static List<Document> Documents(Gstr1 g)
    {
        var documents = g.Table4A.Select(r => new Document(
            "B2BA", r.PartyName, r.PartyGstin, r.InvoiceNumber, r.InvoiceDate, r.RawNumber,
            r.TaxableValue.Amount, r.Cgst.Amount, r.Sgst.Amount, r.Igst.Amount)).ToList();
        foreach (var (section, table) in new[] { ("B2BA", g.Table6B), ("EXPA", g.Table6A) })
            documents.AddRange(table
                .GroupBy(r => (r.PartyName, r.PartyGstin, r.InvoiceNumber, r.InvoiceDate, r.RawNumber))
                .Select(i => new Document(
                    section, i.Key.PartyName, i.Key.PartyGstin, i.Key.InvoiceNumber, i.Key.InvoiceDate, i.Key.RawNumber,
                    i.Sum(r => r.TaxableValue.Amount), 0m, 0m, i.Sum(r => r.Igst.Amount))));
        return documents;
    }

    /// <summary>Collapses the invoices to one per (section, party, invoice number) — the LATEST by (date, then taxable /
    /// tax) — so one-amendment-per-document holds (a second re-statement replaces, never stacks). Deterministic. The party
    /// is the GSTIN; on an export, which states none, the recipient's name.</summary>
    private static Dictionary<(string Section, string Party, string Number), Document> Latest(List<Document> documents)
    {
        var map = new Dictionary<(string, string, string), Document>();
        foreach (var d in documents.OrderBy(d => d.Date)
                     .ThenBy(d => d.Taxable)
                     .ThenBy(d => d.Cgst + d.Sgst + d.Igst))
        {
            var party = d.Section == "EXPA" ? d.PartyName : d.Gstin;
            if (party is null) continue; // a B2BA document always carries a registered-party GSTIN (defensive)
            map[(d.Section, party, d.Number)] = d; // ordered ascending ⇒ the last write per key is the latest version
        }
        return map;
    }

    /// <summary>Reads a voucher's posted forward tax by head (reverse-charge lines excluded), mirroring the GSTR-1 /
    /// GSTR-3B convention — never recomputed.</summary>
    private static (decimal Cgst, decimal Sgst, decimal Igst) ReadForwardHeads(Voucher voucher)
    {
        decimal cgst = 0m, sgst = 0m, igst = 0m;
        foreach (var line in voucher.Lines)
        {
            if (line.Gst is not { } g || g.IsReverseCharge) continue;
            switch (g.TaxHead)
            {
                case GstTaxHead.Central: cgst += line.Amount.Amount; break;
                case GstTaxHead.State: sgst += line.Amount.Amount; break;
                case GstTaxHead.Integrated: igst += line.Amount.Amount; break;
            }
        }
        return (cgst, sgst, igst);
    }
}

/// <summary>
/// The <b>GSTR-3B correction advisory</b> view (Phase 9 slice 8b; RQ-29; DP-33; §2.16). There is <b>no direct amendment
/// of a filed GSTR-3B</b>: a correction flows either (1) <b>before</b> filing 3B through <b>GSTR-1A</b> (optional,
/// same tax period, once per period, cannot change GSTIN — live Aug-2024), or (2) <b>after</b> filing through the
/// <b>subsequent period's</b> return. From <b>Jul-2025 the 3B outward tables (3.1/3.2) are auto-populated from
/// GSTR-1/IFF/GSTR-1A and hard-locked</b> (non-editable). This view is therefore <b>advisory</b> — it surfaces the net
/// tax of the amendments of prior periods that are being declared in the current period (a correction of an earlier
/// period flowing through the current 3B), plus the mechanism text; it posts nothing and asserts no editable 3B. A
/// Composition / GST-off company yields a not-applicable projection (ER-13). Deterministic.
/// </summary>
public sealed record Gstr3bCorrectionAdvisory(
    DateOnly From,
    DateOnly To,
    bool Applicable,
    Money PriorPeriodCorrectionTax,
    Money PriorPeriodCorrectionTaxable,
    int CorrectionCount,
    string Mechanism)
{
    /// <summary>The advisory-mechanism note surfaced to the user (current-law GSTR-1A / subsequent-period / hard-lock).</summary>
    public const string MechanismNote =
        "A filed GSTR-3B is not directly amendable: correct before filing via GSTR-1A (same period, once), else in a "
        + "subsequent period's return. From Jul-2025 the 3B outward tables (3.1/3.2) are auto-populated and hard-locked.";

    /// <summary>True when there is a prior-period correction to declare in the current period (advisory).</summary>
    public bool RequiresCorrection => PriorPeriodCorrectionTax.Amount != 0m || PriorPeriodCorrectionTaxable.Amount != 0m;

    /// <summary>Builds the 3B-correction advisory for the current period <c>[from, to]</c>; a Composition / GST-off
    /// company yields a not-applicable projection (ER-13).
    ///
    /// <para>🔴 <b>T2-123 — SCOPED, BECAUSE IT IS DERIVED ENTIRELY FROM <see cref="Gstr1Amendments"/>.</b> A 3B is
    /// filed for one registration, so the prior-period correction flowing through it is that registration's. On the
    /// three-registration book this is the figure that carried the whole error: Karnataka's correction reads
    /// <b>−₹5,400.00</b> unscoped against a true <b>−₹1,800.00</b> (see <see cref="Gstr1Amendments.Build"/>).</para>
    /// </summary>
    /// <param name="registrationId">The registration the 3B is being filed for (census 6.23); <c>null</c> ⇒ a
    /// single-registration book, byte-identical (ER-13).</param>
    public static Gstr3bCorrectionAdvisory Build(
        Company company, DateOnly from, DateOnly to, Guid? registrationId = null)
    {
        ArgumentNullException.ThrowIfNull(company);

        if (!company.GstEnabled || company.Gst?.RegistrationType == GstRegistrationType.Composition)
            return new Gstr3bCorrectionAdvisory(from, to, false, Money.Zero, Money.Zero, 0, MechanismNote);

        // There is no direct amendment of a filed 3B: a correction of a prior period is declared in the CURRENT period's
        // return and flows through the current 3B. The correction is exactly the net tax of the GSTR-1 amendments of
        // prior periods declared now — the ordinary-invoice DIFFERENTIAL (9A) + the signed CDN adjustment (9C).
        var amend = Gstr1Amendments.Build(company, from, to, registrationId);

        var tax = amend.Table9A.Sum(r => r.DifferentialTax.Amount) + amend.Table9C.Sum(r => r.RevisedTax.Amount);
        var taxable = amend.Table9A.Sum(r => r.DifferentialTaxableValue.Amount) + amend.Table9C.Sum(r => r.RevisedTaxableValue.Amount);
        var count = amend.Table9A.Count + amend.Table9C.Count;

        return new Gstr3bCorrectionAdvisory(from, to, true, new Money(tax), new Money(taxable), count, MechanismNote);
    }
}
