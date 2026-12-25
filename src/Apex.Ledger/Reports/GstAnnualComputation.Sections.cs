using System.Globalization;
using Apex.Ledger.Domain;
using Apex.Ledger.Services;

namespace Apex.Ledger.Reports;

/// <summary>The category rows of the annual computation's Liability, Input Tax Credit and ITC Reversal sections
/// (census 6.12, T2-200 (3)/(4), wave 17 track mc, IV-519 / IV-521).</summary>
public enum GstAnnualCategory
{
    // ---- Table 4 — outward supplies on which tax is payable
    /// <summary>Supplies to a party with no GSTIN, net of notes.</summary>
    B2C,
    /// <summary>Supplies to a registered party.</summary>
    B2B,
    /// <summary>Supplies to an overseas party on which tax was charged.</summary>
    ExportWithPayment,
    /// <summary>Table 4D — supplies to a party typed SEZ on which IGST was charged (wave 18 nd, T2-212).</summary>
    SezWithPayment,
    /// <summary>Table 4E — supplies to a party typed deemed export (T2-212).</summary>
    DeemedExport,
    // ---- Table 4G
    /// <summary>Inward supplies on which this registration pays the tax on reverse charge.</summary>
    InwardReverseCharge,
    // ---- Table 5 — outward supplies on which tax is not payable
    /// <summary>Supplies to an overseas party on which no tax was charged.</summary>
    ExportWithoutPayment,
    /// <summary>Table 5B — supplies to a party typed SEZ on which no tax was charged (T2-212).</summary>
    SezWithoutPayment,
    /// <summary>Exempt supplies.</summary>
    Exempted,
    /// <summary>Nil-rated supplies, including a supply rated at an explicit 0%.</summary>
    NilRated,
    /// <summary>Supplies outside GST.</summary>
    NonGst,
    /// <summary>OURS: Table 5 value whose masters do not declare it exempt, nil-rated or non-GST — no tax was posted on it.</summary>
    UntaxedRateNotResolved,
    // ---- Table 6 — ITC availed
    /// <summary>Table 6E — ITC on a purchase flagged as an import of goods (T2-212).</summary>
    ImportOfGoods,
    /// <summary>ITC on an import of services.</summary>
    ImportOfServices,
    /// <summary>ITC on any other inward supply liable to reverse charge.</summary>
    ReverseChargeItc,
    /// <summary>ITC received from an Input Service Distributor.</summary>
    IsdItc,
    /// <summary>Every other ITC, net of purchase returns.</summary>
    AllOtherItc,
    // ---- Table 6H
    /// <summary>ITC re-availed after an earlier reversal.</summary>
    ReclaimedItc,
    // ---- Table 7 — ITC reversed
    /// <summary>Rule 37 / 37A.</summary>
    ReversalRule37,
    /// <summary>Rule 39 — an ISD credit note received: journals tagged <see cref="GstAdjustmentKind.ReversalRule39"/>
    /// (wave 19 pd, T2-212 (4); before it the row was always nil, IV-521).</summary>
    ReversalRule39,
    /// <summary>Rule 42.</summary>
    ReversalRule42,
    /// <summary>Rule 43.</summary>
    ReversalRule43,
    /// <summary>Section 17(5).</summary>
    ReversalSection17_5,
    /// <summary>Every other reversal.</summary>
    ReversalOther,
    // ---- Table 4F and Table 5C (wave 18 nd, T2-211)
    /// <summary>Advances on which tax has been paid but invoice has not been issued (net of adjustments and refunds).</summary>
    AdvancesTaxPaid,
    /// <summary>Outward supplies on which the recipient pays reverse charge, with their credit and debit notes.</summary>
    OutwardReverseCharge,
}

/// <summary>The document behind a contribution: the supply itself, or the credit / debit note against it.</summary>
public enum GstAnnualDocumentKind
{
    /// <summary>The supply (an invoice, a bill, a stat-adjustment journal).</summary>
    Supply,
    /// <summary>A credit note — reduces the category.</summary>
    CreditNote,
    /// <summary>A debit note — increases the category.</summary>
    DebitNote,
}

/// <summary>What one voucher puts into one category of a section (signed), with the place of supply (Tables 4 and 5) or
/// the supply type (Table 4G) it falls under.</summary>
public sealed record GstAnnualContribution(
    Guid VoucherId, DateOnly Date, GstAnnualCategory Category, GstAnnualDocumentKind Kind, string BreakupKey,
    GstAnnualFigures Figures);

/// <summary>One category row of a section; <see cref="Kind"/> null is the category net of its notes.</summary>
public sealed record GstAnnualCategoryRow(
    GstAnnualCategory Category, GstAnnualDocumentKind? Kind, string Caption, GstAnnualFigures Figures);

/// <summary>One row of a Liability section's place-of-supply or supply-type breakup.</summary>
public sealed record GstAnnualBreakupRow(string Key, string Caption, GstAnnualFigures Figures);

/// <summary>Where a voucher of the period stands on the annual computation. Every voucher is in exactly one.</summary>
public enum GstAnnualVoucherStatus
{
    /// <summary>At least one figure of this computation reads it.</summary>
    Included,
    /// <summary>It has no GST effect on this return: outside the books, a tax payment or set-off, or no GST in it.</summary>
    NotRelevant,
    /// <summary>It has a GST effect and no figure of this computation reads it.</summary>
    Uncertain,
}

/// <summary>Where an INCLUDED voucher stands on the HSN/SAC summary. Every included voucher is in exactly one.</summary>
public enum GstAnnualHsnStatus
{
    /// <summary>A stat-adjustment or other document that supplies nothing, so it has no HSN/SAC.</summary>
    NotApplicable,
    /// <summary>All of its value and tax is on coded HSN/SAC rows.</summary>
    Included,
    /// <summary>A leg has no HSN/SAC code, or the summary does not carry all of its tax.</summary>
    Incomplete,
}

/// <summary>One voucher of the period with its standing. <see cref="Reason"/> says why it is not simply included.
/// <see cref="Mark"/> is the v76 mark set by hand (T2-212 (5)); <see cref="HasConflict"/> is true when, before any mark, the
/// computation found it uncertain.</summary>
public sealed record GstAnnualVoucherEntry(
    Guid VoucherId, bool IsStockVoucher, DateOnly Date, string Number, Guid VoucherTypeId, string VoucherType, string Party,
    GstAnnualVoucherStatus Status, GstAnnualHsnStatus HsnStatus, string Reason,
    GstAnnualOverride Mark = GstAnnualOverride.None, bool HasConflict = false);

/// <summary>The lines of the Total Vouchers section (T2-200 (1)).</summary>
public enum GstAnnualVoucherLine
{
    /// <summary>Every voucher recorded in the period.</summary>
    Total,
    /// <summary>Included in Return.</summary>
    IncludedInReturn,
    /// <summary>Included in HSN/SAC Summary (part of Included in Return).</summary>
    IncludedInHsn,
    /// <summary>Incomplete HSN/SAC information (part of Included in Return).</summary>
    IncompleteHsn,
    /// <summary>OURS: the rest of Included in Return — documents with no supply to classify.</summary>
    HsnNotApplicable,
    /// <summary>Not relevant for this Report.</summary>
    NotRelevant,
    /// <summary>Uncertain Transactions (Corrections needed).</summary>
    Uncertain,
    /// <summary>Ctrl+J — Transactions Accepted as Valid: the vouchers marked so by hand (wave 19 pd, T2-212 (5)). Not a line of
    /// the Total Vouchers section; a list across it.</summary>
    AcceptedAsValid,
    /// <summary>Ctrl+J — Vouchers Ignored with Conflicts: the vouchers excluded by hand (T2-212 (5)).</summary>
    IgnoredWithConflicts,
}

/// <summary>
/// Wave 17 track mc (census 6.12, T2-200; IV-518..IV-522) — the parts of the annual computation the first build left out:
/// the Total Vouchers section, the category rows of Liability / ITC / ITC Reversal, and the place-of-supply breakup.
/// Vendor (<c>help.tallysolutions.com/tally-prime/india-gst/gst-annual-computation-tally/</c>, updated 2026-04-15, opened
/// by content 2026-12-19): <i>"You can drill down from any category to view:"</i> a month-wise summary, a place of supply
/// or supply-type breakup, and the voucher-level transactions.
///
/// <para>All of them read ONE list, <see cref="Contributions"/>: the same readers the voucher register uses, with each
/// voucher's share also labelled by category, document kind and place. So a category, a breakup row and a register are
/// three groupings of the same entries and foot to each other; the section figure beside them is still GSTR-9's.</para>
/// </summary>
public static partial class GstAnnualComputation
{
    private delegate Acc ContributionSink(Voucher voucher, GstAnnualCategory category, GstAnnualDocumentKind kind);

    /// <summary>The key of the Inter-State row of Table 4G's supply-type breakup.</summary>
    public const string InterStateKey = "INTER";

    /// <summary>The key of the Intra-State row of Table 4G's supply-type breakup.</summary>
    public const string IntraStateKey = "INTRA";

    /// <summary>Every voucher's share of <paramref name="section"/> in the window, by category, document kind and
    /// breakup key. A share that nets to nothing in every figure is left out.</summary>
    public static IReadOnlyList<GstAnnualContribution> Contributions(
        Company company, DateOnly from, DateOnly to, Guid? registrationId, GstAnnualSection section)
    {
        ArgumentNullException.ThrowIfNull(company);
        if (!company.GstEnabled) return [];
        // The reversal and reclaim reader walks the vouchers itself, so the multi-registration refusal is taken here.
        if (registrationId is null && company.Gst is { IsMultiRegistration: true })
            throw new InvalidOperationException("Name the GST registration this annual computation is for.");

        var acc = new Dictionary<(Guid, GstAnnualCategory, GstAnnualDocumentKind), (Voucher Voucher, Acc Acc)>();
        Acc Sink(Voucher v, GstAnnualCategory category, GstAnnualDocumentKind kind)
        {
            var key = (v.Id, category, kind);
            if (!acc.TryGetValue(key, out var a)) acc[key] = a = (v, new Acc());
            return a.Acc;
        }

        switch (section)
        {
            case GstAnnualSection.OutwardTaxable: ReadOutwardTaxable(company, from, to, registrationId, Sink); break;
            case GstAnnualSection.InwardReverseCharge:
                foreach (var l in GstReportSupport.RcmLines(company, from, to, registrationId))
                    if (l.IsOutputLiability)
                        Sink(l.Voucher, GstAnnualCategory.InwardReverseCharge, GstAnnualDocumentKind.Supply)
                            .Head(l.Gst.TaxHead, l.Amount.Amount);
                break;
            case GstAnnualSection.OutwardNotTaxable: ReadExempt(company, from, to, registrationId, Sink); break;
            case GstAnnualSection.ItcAvailed: ReadItc(company, from, to, registrationId, Sink); break;
            case GstAnnualSection.ItcReclaimed:
            case GstAnnualSection.ItcReversed:
                ReadAdjustments(company, from, to, registrationId, section, Sink);
                break;
            case GstAnnualSection.Advances: ReadAdvances(company, from, to, registrationId, Sink); break;
            case GstAnnualSection.OutwardReverseCharge: ReadOutwardReverseCharge(company, from, to, registrationId, Sink); break;
        }

        return acc
            .Select(kv => new GstAnnualContribution(kv.Value.Voucher.Id, kv.Value.Voucher.Date, kv.Key.Item2, kv.Key.Item3,
                kv.Value.Acc.BreakupKey ?? BreakupKeyOf(company, kv.Value.Voucher, section, kv.Value.Acc.Figures),
                kv.Value.Acc.Figures))
            .Where(c => !c.Figures.IsZero)
            .ToList();
    }

    /// <summary>The contributions one drill selects: a category (and one document kind of it), or a breakup row.</summary>
    public static IReadOnlyList<GstAnnualContribution> Select(
        IEnumerable<GstAnnualContribution> contributions, GstAnnualCategory? category, GstAnnualDocumentKind? kind,
        string? breakupKey) =>
        contributions.Where(c => (category is null || c.Category == category)
                                 && (kind is null || c.Kind == kind)
                                 && (breakupKey is null || c.BreakupKey == breakupKey)).ToList();

    /// <summary>The sum of a set of contributions.</summary>
    public static GstAnnualFigures Sum(IEnumerable<GstAnnualContribution> contributions) =>
        contributions.Aggregate(GstAnnualFigures.Zero, (s, c) => s.Plus(c.Figures));

    /// <summary>Contributions as voucher rows, one per voucher, in date and number order.</summary>
    public static IReadOnlyList<GstAnnualVoucherRow> VoucherRows(
        Company company, IEnumerable<GstAnnualContribution> contributions)
    {
        ArgumentNullException.ThrowIfNull(company);
        return contributions
            .GroupBy(c => c.VoucherId)
            .Select(g =>
            {
                var v = company.FindVoucher(g.Key)!;
                var (number, type, party) = Identity(company, v);
                return new GstAnnualVoucherRow(v.Id, v.Date, number, type, party, Sum(g));
            })
            .Where(r => !r.Figures.IsZero)
            .OrderBy(r => r.Date).ThenBy(r => r.Number, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>The category rows of a section for its contributions: every category this product can tell apart, nil ones
    /// included, and — where a category holds a note — the supply, credit-note and debit-note rows that make it up.</summary>
    public static IReadOnlyList<GstAnnualCategoryRow> CategoryRows(
        GstAnnualSection section, IReadOnlyCollection<GstAnnualContribution> contributions)
    {
        var rows = new List<GstAnnualCategoryRow>();
        foreach (var category in CategoriesOf(section))
        {
            var own = contributions.Where(c => c.Category == category).ToList();
            if (category == GstAnnualCategory.UntaxedRateNotResolved && own.Count == 0) continue;
            rows.Add(new GstAnnualCategoryRow(category, null, CaptionOf(category, null), Sum(own)));
            if (category == GstAnnualCategory.B2C || own.All(c => c.Kind == GstAnnualDocumentKind.Supply)) continue;
            foreach (var kind in Enum.GetValues<GstAnnualDocumentKind>())
                if (own.Any(c => c.Kind == kind))
                    rows.Add(new GstAnnualCategoryRow(category, kind, CaptionOf(category, kind),
                        Sum(own.Where(c => c.Kind == kind))));
        }
        return rows;
    }

    /// <summary>The breakup of a Liability section's contributions: by place of supply for Tables 4 and 5, by supply type
    /// (inter-State / intra-State) for Table 4G. Empty for the credit sections, where the vendor names no breakup.</summary>
    public static IReadOnlyList<GstAnnualBreakupRow> Breakup(
        GstAnnualSection section, IEnumerable<GstAnnualContribution> contributions) =>
        !HasBreakup(section)
            ? []
            : contributions.GroupBy(c => c.BreakupKey)
                .OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => new GstAnnualBreakupRow(g.Key, BreakupCaptionOf(g.Key), Sum(g)))
                .ToList();

    /// <summary>True for the three Liability sections.</summary>
    public static bool HasBreakup(GstAnnualSection section) =>
        section is GstAnnualSection.OutwardTaxable or GstAnnualSection.InwardReverseCharge
            or GstAnnualSection.OutwardNotTaxable or GstAnnualSection.Advances or GstAnnualSection.OutwardReverseCharge;

    /// <summary>The heading of a section's breakup.</summary>
    public static string BreakupHeadingOf(GstAnnualSection section) =>
        section == GstAnnualSection.InwardReverseCharge ? "Supply type" : "Place of supply";

    /// <summary>The caption of a breakup key: the State's code and name, or the supply type.</summary>
    public static string BreakupCaptionOf(string key) => key switch
    {
        InterStateKey => "Inter-State",
        IntraStateKey => "Intra-State",
        "" => "Place of supply not determined",
        _ when GstReportSupport.IsOverseasStateCode(key) => key + "-Other Countries",
        _ => IndianState.FromCode(key) is { } s ? $"{s.Code}-{s.Name}" : key,
    };

    /// <summary>The categories of a section, in the order the vendor lists them.</summary>
    public static IReadOnlyList<GstAnnualCategory> CategoriesOf(GstAnnualSection section) => section switch
    {
        GstAnnualSection.OutwardTaxable =>
            [GstAnnualCategory.B2C, GstAnnualCategory.B2B, GstAnnualCategory.ExportWithPayment,
             GstAnnualCategory.SezWithPayment, GstAnnualCategory.DeemedExport],
        GstAnnualSection.InwardReverseCharge => [GstAnnualCategory.InwardReverseCharge],
        GstAnnualSection.OutwardNotTaxable =>
            [GstAnnualCategory.ExportWithoutPayment, GstAnnualCategory.SezWithoutPayment, GstAnnualCategory.Exempted,
             GstAnnualCategory.NilRated,
             GstAnnualCategory.NonGst, GstAnnualCategory.UntaxedRateNotResolved],
        GstAnnualSection.ItcAvailed =>
            [GstAnnualCategory.ImportOfGoods, GstAnnualCategory.ImportOfServices, GstAnnualCategory.ReverseChargeItc,
             GstAnnualCategory.IsdItc, GstAnnualCategory.AllOtherItc],
        GstAnnualSection.ItcReclaimed => [GstAnnualCategory.ReclaimedItc],
        GstAnnualSection.ItcReversed =>
            [GstAnnualCategory.ReversalRule37, GstAnnualCategory.ReversalRule39, GstAnnualCategory.ReversalRule42,
             GstAnnualCategory.ReversalRule43, GstAnnualCategory.ReversalSection17_5, GstAnnualCategory.ReversalOther],
        GstAnnualSection.Advances => [GstAnnualCategory.AdvancesTaxPaid],
        GstAnnualSection.OutwardReverseCharge => [GstAnnualCategory.OutwardReverseCharge],
        _ => [],
    };

    /// <summary>The caption of a category row; <paramref name="kind"/> null is the row net of its notes.</summary>
    public static string CaptionOf(GstAnnualCategory category, GstAnnualDocumentKind? kind)
    {
        // The supplies on their own, and the words a note is "issued" for or to (empty where no note row exists).
        var (supplies, noteFor) = category switch
        {
            GstAnnualCategory.B2C => ("B2C supplies to unregistered persons", string.Empty),
            GstAnnualCategory.B2B => ("B2B supplies to registered persons", "to registered persons"),
            GstAnnualCategory.ExportWithPayment => ("Exports with payment of tax", "for export on payment of tax"),
            GstAnnualCategory.ExportWithoutPayment => ("Exports without payment of tax", "for export without payment of tax"),
            GstAnnualCategory.SezWithPayment => ("SEZ supplies with payment of tax", "for SEZ supplies with payment of tax"),
            GstAnnualCategory.DeemedExport => ("Deemed exports", "for deemed exports"),
            GstAnnualCategory.SezWithoutPayment =>
                ("SEZ supplies without payment of tax", "for SEZ supplies without payment of tax"),
            GstAnnualCategory.ImportOfGoods => ("Import of goods (including supplies from SEZs)", string.Empty),
            GstAnnualCategory.Exempted => ("Exempted supplies", "for exempted supplies"),
            GstAnnualCategory.NilRated => ("Nil rated supplies", "for nil rated supplies"),
            GstAnnualCategory.NonGst => ("Non-GST supplies", "for non-GST supplies"),
            GstAnnualCategory.UntaxedRateNotResolved =>
                ("Other supplies with no tax charged (not declared exempt)", "for other supplies with no tax charged"),
            GstAnnualCategory.InwardReverseCharge => ("Inward supplies on which tax is to be paid on reverse charge", string.Empty),
            GstAnnualCategory.ImportOfServices => ("Import of services", string.Empty),
            GstAnnualCategory.ReverseChargeItc => ("Inward supplies liable to reverse charge", string.Empty),
            GstAnnualCategory.IsdItc => ("Inward supplies from ISD", string.Empty),
            GstAnnualCategory.AllOtherItc => ("All other ITC", string.Empty),
            GstAnnualCategory.ReclaimedItc => ("Amount of ITC reclaimed", string.Empty),
            GstAnnualCategory.ReversalRule37 => ("Non-payment of consideration to supplier (Rule 37)", string.Empty),
            GstAnnualCategory.ReversalRule39 => ("ISD credit note received (Rule 39)", string.Empty),
            GstAnnualCategory.ReversalRule42 => ("Excess ITC claimed, exempt & non-business supplies (Rule 42)", string.Empty),
            GstAnnualCategory.ReversalRule43 => ("Capital goods being used for exempted supplies (Rule 43)", string.Empty),
            GstAnnualCategory.ReversalSection17_5 => ("Ineligible credit (Section 17(5))", string.Empty),
            GstAnnualCategory.ReversalOther => ("Other reversals", string.Empty),
            GstAnnualCategory.AdvancesTaxPaid =>
                ("Advances on which tax has been paid but invoice has not been issued", string.Empty),
            GstAnnualCategory.OutwardReverseCharge =>
                ("Outward supplies subject to reverse charge", "for outward supplies subject to reverse charge"),
            _ => (category.ToString(), string.Empty),
        };
        return kind switch
        {
            GstAnnualDocumentKind.CreditNote => "Credit notes issued " + noteFor,
            GstAnnualDocumentKind.DebitNote => "Debit notes issued " + noteFor,
            GstAnnualDocumentKind.Supply => supplies,
            _ => noteFor.Length == 0 ? supplies : supplies + " including credit/debit note",
        };
    }

    // ------------------------------------------------------------------------------------------ Total Vouchers

    /// <summary>
    /// Every voucher dated in the window and recorded under the registration, each with exactly one status, so the lines
    /// of the Total Vouchers section partition it (T2-200 (1), IV-518). Accounting and stock vouchers are both counted,
    /// and so are cancelled, optional and provisional ones: the vendor's line is the number of vouchers RECORDED.
    ///
    /// <para><b>Included</b> is read off the figures, not off a rule beside them: a voucher is included when it has a
    /// share in some section (<see cref="Contributions"/>) or a row on an HSN/SAC summary. A voucher outside that set is
    /// <b>not relevant</b> when it is outside the books, is a tax set-off or payment, or holds no GST at all; every other
    /// one — each sale, purchase or note, and anything posting to a GST ledger — is <b>uncertain</b>, so a document this
    /// return drops is listed for correction rather than lost. A stock voucher names no registration and is counted under
    /// the primary one.</para>
    /// </summary>
    public static IReadOnlyList<GstAnnualVoucherEntry> Vouchers(
        Company company, DateOnly from, DateOnly to, Guid? registrationId)
    {
        ArgumentNullException.ThrowIfNull(company);
        var scope = registrationId is { } r && r != Guid.Empty ? r : GstRegistration.PrimaryId;

        var included = new HashSet<Guid>();
        foreach (var section in Enum.GetValues<GstAnnualSection>())
            foreach (var c in Contributions(company, from, to, registrationId, section))
                included.Add(c.VoucherId);
        var hsn = Gstr1.HsnByVoucher(company, from, to, registrationId, inward: false)
            .Concat(Gstr1.HsnByVoucher(company, from, to, registrationId, inward: true))
            .Where(h => h.VoucherId is not null)
            .ToLookup(h => h.VoucherId!.Value);

        var entries = new List<GstAnnualVoucherEntry>();
        foreach (var v in company.Vouchers)
        {
            if (v.Date < from || v.Date > to || GstReportSupport.RegistrationOf(v) != scope) continue;
            var (number, typeName, party) = Identity(company, v);
            var baseType = company.FindVoucherType(v.TypeId)?.BaseType;
            var rows = hsn[v.Id].ToList();
            GstAnnualVoucherStatus status;
            var hsnStatus = GstAnnualHsnStatus.NotApplicable;
            string reason;
            if (included.Contains(v.Id) || rows.Count > 0)
            {
                status = GstAnnualVoucherStatus.Included;
                (hsnStatus, reason) = HsnStandingOf(company, v, baseType, rows);
            }
            else (status, reason) = StandingOfAVoucherNoFigureReads(company, v, baseType, to);
            var conflict = status == GstAnnualVoucherStatus.Uncertain;
            (status, hsnStatus, reason) = ApplyMark(company, v, baseType, rows, status, hsnStatus, reason);
            entries.Add(new GstAnnualVoucherEntry(v.Id, false, v.Date, number, v.TypeId, typeName, party, status, hsnStatus, reason,
                v.GstAnnualOverride, conflict));
        }

        if (scope == GstRegistration.PrimaryId)
            foreach (var v in company.InventoryVouchers)
            {
                if (v.Date < from || v.Date > to) continue;
                var party = v.PartyId is Guid pid ? company.FindLedger(pid)?.Name ?? string.Empty : string.Empty;
                entries.Add(new GstAnnualVoucherEntry(v.Id, true, v.Date, v.Number.ToString(CultureInfo.InvariantCulture),
                    v.TypeId, company.FindVoucherType(v.TypeId)?.Name ?? string.Empty, party,
                    GstAnnualVoucherStatus.NotRelevant, GstAnnualHsnStatus.NotApplicable,
                    v.Cancelled ? "Cancelled" : v.Optional ? "Optional" : "Stock or order voucher"));
            }

        return entries.OrderBy(e => e.Date).ThenBy(e => e.VoucherType, StringComparer.Ordinal)
            .ThenBy(e => e.Number, StringComparer.Ordinal).ToList();
    }

    /// <summary>The vouchers one Total Vouchers line stands for.</summary>
    public static IReadOnlyList<GstAnnualVoucherEntry> VouchersOf(
        IEnumerable<GstAnnualVoucherEntry> entries, GstAnnualVoucherLine line) =>
        entries.Where(e => line switch
        {
            GstAnnualVoucherLine.Total => true,
            GstAnnualVoucherLine.IncludedInReturn => e.Status == GstAnnualVoucherStatus.Included,
            GstAnnualVoucherLine.IncludedInHsn => e.HsnStatus == GstAnnualHsnStatus.Included,
            GstAnnualVoucherLine.IncompleteHsn => e.HsnStatus == GstAnnualHsnStatus.Incomplete,
            GstAnnualVoucherLine.HsnNotApplicable =>
                e.Status == GstAnnualVoucherStatus.Included && e.HsnStatus == GstAnnualHsnStatus.NotApplicable,
            GstAnnualVoucherLine.NotRelevant => e.Status == GstAnnualVoucherStatus.NotRelevant,
            GstAnnualVoucherLine.Uncertain => e.Status == GstAnnualVoucherStatus.Uncertain,
            GstAnnualVoucherLine.AcceptedAsValid => e.Mark == GstAnnualOverride.AcceptedAsValid,
            GstAnnualVoucherLine.IgnoredWithConflicts => e.Mark == GstAnnualOverride.Ignored,
            _ => false,
        }).ToList();

    /// <summary>The caption of a Total Vouchers line.</summary>
    public static string CaptionOf(GstAnnualVoucherLine line) => line switch
    {
        GstAnnualVoucherLine.Total => "Total Vouchers",
        GstAnnualVoucherLine.IncludedInReturn => "Included in Return",
        GstAnnualVoucherLine.IncludedInHsn => "Included in HSN/SAC Summary",
        GstAnnualVoucherLine.IncompleteHsn => "Incomplete HSN/SAC information",
        GstAnnualVoucherLine.HsnNotApplicable => "HSN/SAC not applicable (stat adjustments)",
        GstAnnualVoucherLine.NotRelevant => "Not relevant for this Report",
        GstAnnualVoucherLine.Uncertain => "Uncertain Transactions (Corrections needed)",
        GstAnnualVoucherLine.AcceptedAsValid => "Transactions Accepted as Valid",
        GstAnnualVoucherLine.IgnoredWithConflicts => "Vouchers Ignored with Conflicts",
        _ => line.ToString(),
    };

    /// <summary>
    /// Wave 19 pd (census 6.12, T2-212 (5); v76) — the standing a voucher's hand-set mark gives it. Vendor
    /// (<c>help.tallysolutions.com/tally-prime/india-gst/gst-annual-computation-tally/</c>, read by content 2026-12-22):
    /// <i>"Transactions Accepted as Valid … vouchers that had issues but were manually included in GST computation"</i>;
    /// <i>"Vouchers Ignored with Conflicts … vouchers that have issues and are excluded from GST computation"</i>; and the
    /// Not relevant line holds vouchers that "have been manually excluded from the computation".
    ///
    /// <para>A mark acts only on a voucher the computation finds <b>uncertain</b>. Accepted, it moves to <b>Included in
    /// Return</b>; ignored, to <b>Not relevant</b>. 🔴 <b>OURS, and stated so a count is never read as money (IV-610):</b>
    /// the section figures are GSTR-9's, and GSTR-9 does not read an uncertain voucher — that is why it is uncertain — so
    /// accepting one moves it between the Total Vouchers lines and adds no figure. A mark on a voucher the computation no
    /// longer finds uncertain (an alteration fixed it) changes nothing but keeps it on its Ctrl+J list until it is cleared.</para>
    /// </summary>
    private static (GstAnnualVoucherStatus, GstAnnualHsnStatus, string) ApplyMark(
        Company company, Voucher v, VoucherBaseType? baseType, List<Gstr1HsnRow> rows,
        GstAnnualVoucherStatus status, GstAnnualHsnStatus hsnStatus, string reason)
    {
        if (status != GstAnnualVoucherStatus.Uncertain) return (status, hsnStatus, reason);
        switch (v.GstAnnualOverride)
        {
            case GstAnnualOverride.AcceptedAsValid:
                var (hsn, _) = HsnStandingOf(company, v, baseType, rows);
                return (GstAnnualVoucherStatus.Included, hsn, "Accepted as valid by hand (" + reason + ")");
            case GstAnnualOverride.Ignored:
                return (GstAnnualVoucherStatus.NotRelevant, GstAnnualHsnStatus.NotApplicable,
                    "Ignored with conflicts by hand (" + reason + ")");
            default:
                return (status, hsnStatus, reason);
        }
    }

    /// <summary>
    /// Wave 19 pd (T2-230 (2)) — true for a supplier the vendor's annual computation treats as an import-of-goods source:
    /// <i>"Registration type – Regular with party type set to SEZ or party country is other than India"</i>
    /// (<c>help.tallysolutions.com/tally-prime/india-gst/gst-annual-computation-tally/</c>, read by content 2026-12-22). The
    /// country is read off the party's State code (96 / 99 "Other Countries"), the test the export rows already use. The
    /// purchase screen defaults its import-of-goods box from it; the stored flag stays what every return reads.
    /// </summary>
    public static bool IsImportOfGoodsParty(PartyGstDetails? party) =>
        party is { RegistrationType: GstRegistrationType.Regular, PartyType: GstPartyType.Sez }
        || GstReportSupport.IsOverseasStateCode(party?.StateCode);

    /// <summary>
    /// Wave 19 pd (census 6.12, T2-212 (5)) — sets, or clears, a voucher's hand mark on the annual computation: if the
    /// voucher already carries <paramref name="mark"/> it is cleared (<see cref="GstAnnualOverride.None"/>); otherwise it is
    /// set, but only on a voucher with a conflict to accept or ignore — one the computation finds uncertain, or one already
    /// carrying the other mark. Returns null when the mark changed, else the refusal sentence (nothing is changed). The
    /// caller saves the book.
    /// </summary>
    public static string? ToggleMark(Company company, Guid voucherId, GstAnnualOverride mark)
    {
        ArgumentNullException.ThrowIfNull(company);
        if (mark == GstAnnualOverride.None) throw new ArgumentOutOfRangeException(nameof(mark));
        if (company.FindVoucher(voucherId) is not { } v) return "That voucher is no longer in the book.";
        if (v.GstAnnualOverride == mark)
        {
            v.GstAnnualOverride = GstAnnualOverride.None;
            return null;
        }
        // Judged on the voucher's own day by the same walk the Total Vouchers lines use, so "has a conflict" means exactly
        // "the Uncertain line would list it" — before any mark.
        if (v.GstAnnualOverride == GstAnnualOverride.None
            && Vouchers(company, v.Date, v.Date, GstReportSupport.RegistrationOf(v))
                .FirstOrDefault(e => e.VoucherId == v.Id && !e.IsStockVoucher) is not { HasConflict: true })
            return "This voucher has no conflict on the annual computation, so there is nothing to accept or exclude.";
        v.GstAnnualOverride = mark;
        return null;
    }

    private static (GstAnnualHsnStatus, string) HsnStandingOf(
        Company company, Voucher v, VoucherBaseType? baseType, List<Gstr1HsnRow> rows)
    {
        if (rows.Count == 0)
            return baseType is { } bt && GstReportSupport.DirectionOf(bt) is not null
                ? (GstAnnualHsnStatus.Incomplete, "Not on the HSN/SAC summary")
                : (GstAnnualHsnStatus.NotApplicable, string.Empty);
        // "(none)" is the code both summaries give a leg no master declares an HSN/SAC for.
        if (rows.Any(r => string.IsNullOrWhiteSpace(r.HsnSac) || r.HsnSac == "(none)"))
            return (GstAnnualHsnStatus.Incomplete, "HSN/SAC not specified");
        var onSummary = Math.Abs(rows.Sum(r => r.TotalTax.Amount));
        var posted = v.Lines
            .Where(l => l.Gst is { Adjustment: null } g && g.TaxHead != GstTaxHead.Cess
                && company.FindLedger(l.LedgerId)?.GstClassification is not { IsReverseCharge: true })
            .Sum(l => l.Amount.Amount);
        if (onSummary != posted) return (GstAnnualHsnStatus.Incomplete, "Part of the tax is not on the HSN/SAC summary");
        // T2-210: the VALUE too. A service ledger at the items' own rate used to leave every rupee of tax on the item rows and
        // its own value nowhere, and read as included. What is left here is a service ledger that bore no GST at all.
        if (v.HasInventoryLines
            && Math.Abs(rows.Sum(r => r.TaxableValue.Amount)) != v.InventoryLinesValue.Amount
                + ItemInvoiceTaxSplit.ServiceLedgerLegs(company, v).Sum(l => l.Value))
            return (GstAnnualHsnStatus.Incomplete, "Part of the value is not on the HSN/SAC summary");
        return (GstAnnualHsnStatus.Included, string.Empty);
    }

    private static (GstAnnualVoucherStatus, string) StandingOfAVoucherNoFigureReads(
        Company company, Voucher v, VoucherBaseType? baseType, DateOnly to)
    {
        if (v.Cancelled) return (GstAnnualVoucherStatus.NotRelevant, "Cancelled");
        if (v.Optional) return (GstAnnualVoucherStatus.NotRelevant, "Optional");
        if (!LedgerBalances.CountsAsOf(v, to, baseType)) return (GstAnnualVoucherStatus.NotRelevant, "Outside the books");
        if (baseType is { } bt && GstReportSupport.DirectionOf(bt) is not null)
            return (GstAnnualVoucherStatus.Uncertain, GstReportSupport.IsOutwardReverseChargeSupply(company, v)
                ? "Reverse-charge supply: not carried to this return"
                : "No GST details: not carried to this return");
        if (v.Lines.Any(l => l.Gst is { Adjustment: GstAdjustmentKind.SetOff or GstAdjustmentKind.CashPayment }))
            return (GstAnnualVoucherStatus.NotRelevant, "GST set-off or payment");
        if (v.Lines.Any(l => l.Gst is not null))
            return (GstAnnualVoucherStatus.Uncertain, "Tax on this voucher type is not carried to this return");
        // OURS (wave 18 nd, T2-211): the journal that releases an advance's tax when the advance is adjusted. GSTR-1
        // Table 11B, and so Table 4F, counts that adjustment on the INVOICE the advance record names, where this
        // computation lists it; the release journal itself moves no figure of the return.
        if (company.FindLedgerByName(GstService.AdvanceTaxSuspenseLedgerName) is { } suspense
            && v.Lines.Any(l => l.LedgerId == suspense.Id && l.Side == DrCr.Credit))
            return (GstAnnualVoucherStatus.NotRelevant, "Releases the tax on an advance: counted under 4F on the invoice it adjusts");
        if (v.Lines.Any(l => company.FindLedger(l.LedgerId)?.GstClassification is not null))
            return (GstAnnualVoucherStatus.Uncertain, "Posts to a GST ledger without GST details");
        return (GstAnnualVoucherStatus.NotRelevant, "No GST in this voucher");
    }

    // ------------------------------------------------------------------------------------------ labels of a share

    private static GstAnnualDocumentKind KindOf(decimal sign) =>
        sign < 0m ? GstAnnualDocumentKind.CreditNote : GstAnnualDocumentKind.Supply;

    private static GstAnnualDocumentKind KindOf(CdnType type) =>
        type == CdnType.Credit ? GstAnnualDocumentKind.CreditNote : GstAnnualDocumentKind.DebitNote;

    private static PartyGstDetails? PartyGstOf(Company company, Voucher v) =>
        v.PartyId is Guid pid ? company.FindLedger(pid)?.PartyGst : null;

    /// <summary>An overseas party is an export and a party with no GSTIN is B2C — the two tests the e-invoice and GSTR-1
    /// already use. Since v75 (T2-212) a party typed SEZ is 4D when IGST was posted, and one typed deemed export is 4E.
    /// 🔴 A supply to an SEZ is inter-State (IGST Act s.7(5)); CGST / SGST posted on one is never stated as 4D — it stays
    /// in B2B, where GSTR-1 filed it.
    /// 🔴 Verifier fix (wave 18 nd verify): the type counts only for a party registered <b>Regular</b>. The vendor page
    /// (<c>help.tallysolutions.com/tally-prime/india-gst/gst-annual-computation-tally/</c>, read by content 2026-12-21)
    /// draws <i>SEZ supplies with payment of tax</i> from "Regular and Unknown (with or without GSTIN) with party type set
    /// to SEZ", <i>Deemed exports</i> likewise, and <i>B2C supplies to unregistered persons</i> from "Unregistered or
    /// Consumer or Unknown (without GSTIN)". We have no Unknown type, so an Unregistered / Consumer party typed SEZ or
    /// deemed export is B2C, never 4D / 4E.</summary>
    private static GstAnnualCategory TaxableCategoryOf(Company company, Voucher v)
    {
        var party = PartyGstOf(company, v);
        if (GstReportSupport.IsOverseasStateCode(party?.StateCode)) return GstAnnualCategory.ExportWithPayment;
        if (party is { RegistrationType: GstRegistrationType.Regular, PartyType: GstPartyType.Sez }
            && GstReportSupport.PostedForwardRouting(v) == true)
            return GstAnnualCategory.SezWithPayment;
        if (party is { RegistrationType: GstRegistrationType.Regular, PartyType: GstPartyType.DeemedExport })
            return GstAnnualCategory.DeemedExport;
        return party is { IsB2C: false } ? GstAnnualCategory.B2B : GstAnnualCategory.B2C;
    }

    /// <summary><see cref="Gstr3b.ExemptValueOf"/> split by what the masters declare each line to be. The parts always
    /// sum to it: whatever the walk cannot label goes to the last category rather than out of the figure.</summary>
    private static IReadOnlyList<(GstAnnualCategory Category, decimal Value)> ExemptValuesByCategory(Company company, Voucher v)
    {
        var total = Gstr3b.ExemptValueOf(company, v);
        if (total == 0m) return [];
        if (GstReportSupport.IsOverseasStateCode(PartyGstOf(company, v)?.StateCode))
            return [(GstAnnualCategory.ExportWithoutPayment, total)];
        // v75 (T2-212): an untaxed supply to a party typed SEZ is Table 5B, whatever its masters declare. Only a party
        // registered Regular (vendor: "Registration type - Regular with party type set to SEZ"; verifier fix, wave 18 nd).
        if (PartyGstOf(company, v) is { RegistrationType: GstRegistrationType.Regular, PartyType: GstPartyType.Sez })
            return [(GstAnnualCategory.SezWithoutPayment, total)];

        var parts = new SortedDictionary<GstAnnualCategory, decimal>();
        void Add(GstAnnualCategory category, decimal value)
        {
            parts[category] = parts.GetValueOrDefault(category) + value;
            total -= value;
        }

        // A LABEL only: the value is the posted line's, and the resolved rate is never multiplied by anything
        // (OneRuleDriftLockTests' ResolveRate inventory records this call).
        var gst = new GstService(company);
        GstAnnualCategory Labelled(StockItem? item, Domain.Ledger? valueLedger) =>
            UntaxedCategoryOf(gst.ResolveRate(item, valueLedger, v.Date));
        if (v.InventoryLines.Count > 0)
        {
            var valueLedger = GstReportSupport.BucketingValueLedger(company, v);
            var untaxed = GstReportSupport.PostedForwardRouting(v) is null;
            foreach (var il in v.InventoryLines)
                if (untaxed || GstReportSupport.IsNonTaxableStockLine(company, v, valueLedger, il))
                    Add(Labelled(company.FindStockItem(il.StockItemId), valueLedger), il.Value.Amount);
            foreach (var (ledger, value) in ItemInvoiceTaxSplit.ExemptServiceLegs(company, v)) Add(ServiceLabel(ledger), value);
        }
        else
        {
            foreach (var (ledger, value, _) in Gstr1.ServiceLegs(company, v))
                if (Gstr1.IsNonTaxableServiceLedger(company, v, ledger))
                    Add(ServiceLabel(ledger), value);
        }

        // T2-233 (wave 20 qa; closes IV-584 (2)): the lines and ledgers taxable at 0% are nil rated supplies. The party is not a
        // zero-rated one here, so an untaxed service leg in this list is one declared at 0%.
        foreach (var (_, value) in Gstr3b.UntaxedServiceLegs(company, v)) Add(GstAnnualCategory.NilRated, value);
        if (GstReportSupport.PostedForwardRouting(v) is not null)
            foreach (var (_, value) in Gstr3b.ZeroRatedLegsOf(company, v, GstReportSupport.BucketingValueLedger(company, v)))
                Add(GstAnnualCategory.NilRated, value);

        GstAnnualCategory ServiceLabel(Domain.Ledger ledger) => ledger.SalesPurchaseGst is { IsTaxable: false } block
            ? UntaxedCategoryOf(GstService.RateResolution.NonTaxable(block.Taxability))
            : Labelled(null, ledger);
        if (total != 0m) Add(GstAnnualCategory.UntaxedRateNotResolved, total);
        return parts.Where(p => p.Value != 0m).Select(p => (p.Key, p.Value)).ToList();
    }

    private static GstAnnualCategory UntaxedCategoryOf(GstService.RateResolution res)
    {
        if (GstService.IsUnresolved(res)) return GstAnnualCategory.UntaxedRateNotResolved;
        if (res.IsTaxable)
            return res.RateBasisPoints == 0 ? GstAnnualCategory.NilRated : GstAnnualCategory.UntaxedRateNotResolved;
        return res.Taxability switch
        {
            GstTaxability.Exempt => GstAnnualCategory.Exempted,
            GstTaxability.NilRated => GstAnnualCategory.NilRated,
            GstTaxability.NonGst => GstAnnualCategory.NonGst,
            _ => GstAnnualCategory.UntaxedRateNotResolved,
        };
    }

    /// <summary>GSTR-9 Table 7 (by rule) and Table 6H, per document: the posted stat-adjustment lines
    /// <c>Gstr9.ReadTable7</c> and <c>Gstr3b.ReadReversals</c> sum, by their tag.</summary>
    private static void ReadAdjustments(
        Company company, DateOnly from, DateOnly to, Guid? registrationId, GstAnnualSection section, ContributionSink sink)
    {
        foreach (var v in company.Vouchers)
        {
            if (!InWindow(company, v, from, to, registrationId)) continue;
            foreach (var line in v.Lines)
            {
                if (line.Gst is not { Adjustment: { } adjustment } g) continue;
                GstAnnualCategory? category = adjustment switch
                {
                    GstAdjustmentKind.Reclaim => GstAnnualCategory.ReclaimedItc,
                    GstAdjustmentKind.ReversalRule37 or GstAdjustmentKind.ReversalRule37A => GstAnnualCategory.ReversalRule37,
                    GstAdjustmentKind.ReversalRule39 => GstAnnualCategory.ReversalRule39,
                    GstAdjustmentKind.ReversalRule42 => GstAnnualCategory.ReversalRule42,
                    GstAdjustmentKind.ReversalRule43 => GstAnnualCategory.ReversalRule43,
                    GstAdjustmentKind.ReversalSection17_5 => GstAnnualCategory.ReversalSection17_5,
                    GstAdjustmentKind.ReversalIneligible or GstAdjustmentKind.ReversalCreditNote => GstAnnualCategory.ReversalOther,
                    _ => null,   // a set-off, a cash payment, an ISD receipt
                };
                if (category is { } cat && (cat == GstAnnualCategory.ReclaimedItc) == (section == GstAnnualSection.ItcReclaimed))
                    sink(v, cat, GstAnnualDocumentKind.Supply).Head(g.TaxHead, line.Amount.Amount);
            }
        }
    }

    private static string BreakupKeyOf(Company company, Voucher v, GstAnnualSection section, GstAnnualFigures figures) =>
        section switch
        {
            GstAnnualSection.OutwardTaxable or GstAnnualSection.OutwardNotTaxable or GstAnnualSection.OutwardReverseCharge
                => PlaceOfSupplyOf(company, v),
            GstAnnualSection.InwardReverseCharge => figures.Igst.Amount != 0m ? InterStateKey : IntraStateKey,
            _ => string.Empty,
        };

    /// <summary>
    /// The place of supply of an outward document, judged from the State of the registration that ISSUED it: the party's
    /// recorded State where the posted tax agrees with it; that registration's own State where CGST and SGST were posted
    /// against an out-of-State party, or the party has no State; and nothing where IGST was posted but the party's State is
    /// the registration's own. Wave 18 (T2-209, IV-538): GSTR-1's own rule, which now reads the issuing registration's
    /// State too, so the two cannot name different States for one document.
    /// </summary>
    private static string PlaceOfSupplyOf(Company company, Voucher v) =>
        GstReportSupport.IssuedPlaceOfSupply(company, v) ?? string.Empty;
}
