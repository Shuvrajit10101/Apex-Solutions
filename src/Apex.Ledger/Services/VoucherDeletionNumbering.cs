using System;
using System.Collections.Generic;
using System.Linq;
using Apex.Ledger.Domain;

namespace Apex.Ledger.Services;

/// <summary>
/// What deleting a posted voucher (Alt+D) would do to its voucher type's number series, computed BEFORE anything
/// is removed, so the shell can refuse, or proceed with the consequence named.
/// </summary>
/// <param name="Refusal">A named sentence when the deletion must not proceed, else <c>null</c>.</param>
/// <param name="Renumbers">Every surviving voucher whose number the deletion rewrites, ascending by the number
/// it carries today. Empty when nothing moves.</param>
/// <param name="Method">The numbering method the plan was computed under.</param>
public sealed record VoucherDeletionPlan(
    string? Refusal,
    IReadOnlyList<VoucherRenumber> Renumbers,
    NumberingMethod Method)
{
    /// <summary>True when this plan may be applied at all.</summary>
    public bool IsAllowed => Refusal is null;

    /// <summary>True when applying this plan rewrites at least one surviving voucher's number.</summary>
    public bool RewritesExistingNumbers => Renumbers.Count > 0;
}

/// <summary>
/// <b>Voucher deletion (Alt+D): the number-series half</b> (census rows 5.3 and 5.5). The sibling of
/// <see cref="VoucherInsertion"/>, and it reads the same per-type switch,
/// <see cref="VoucherType.RetainOriginalVoucherNo"/>.
///
/// <para><b>What the vendor says</b> (R7, ruling 14). <c>help.tallysolutions.com/use-voucher-numbering-methods/</c>,
/// last updated 2026-11-20, opened by content on 2026-12-26. Under <i>Automatic</i>, for <i>Renumber Vouchers</i>:
/// <i>"This setting ensures that when you insert or delete a voucher, the existing voucher numbers are adjusted
/// automatically."</i> and <i>"Example: If the sequence is 1, 2, 3 and voucher 2 is deleted, the remaining
/// vouchers are renumbered as 1, 2."</i> For <i>Retain Original Voucher No.</i>: <i>"Set this option, if you do
/// not want to change the existing voucher numbers on insertion of new vouchers or deletion of existing
/// vouchers."</i> and <i>"Deleting voucher 2 from the sequence 1, 2, 3 will result in a sequence of 1, 3."</i>
/// The <i>Multi-User Auto</i> section offers the same pair. The <i>Automatic (Manual Override)</i>, <i>Manual</i>
/// and <i>None</i> sections do not mention the setting, so nothing is renumbered under those three
/// (<see cref="VoucherType.SupportsInsertionBehaviour"/>).</para>
///
/// <para><b>The rule.</b> Under <i>Renumber Vouchers</i>, every surviving voucher of the deleted voucher's type
/// that carries a HIGHER number moves down by one. That is the vendor's example read as a rule: 1, 2, 3 less 2
/// leaves 1, 2. The map <c>n -&gt; n - 1</c> over the numbers above the vacated one closes the gap and cannot
/// produce a duplicate. Under <i>Retain Original Voucher No.</i> nothing moves and the gap stays: 1, 3.</para>
///
/// <para><b>Three places where the page is silent, and what this does there (ours, see
/// <c>docs/invented-vs-cloned.md</c> IV-689 to IV-692).</b>
/// <list type="bullet">
/// <item><b>Which vouchers are "the remaining vouchers".</b> The page gives a three-voucher example and no rule
/// for a series whose numbers are out of date order. This selects by NUMBER (every higher number of the type),
/// not by date, because that is the selection that always closes the gap exactly.</item>
/// <item><b>A filed document among the vouchers that would move.</b> Its number has been reported (an IRN or an
/// e-Way Bill number was issued against it), so the deletion is refused with
/// <see cref="FiledDocumentRefusal"/>. The predicate is
/// <see cref="MasterDeletionRules.IsFiledStatutoryDocument"/>, the one <see cref="VoucherInsertion.Plan"/>
/// uses, so insertion and deletion freeze the same documents. A voucher that carries a STAGED request (one
/// that never received a portal number) is frozen too, with <see cref="StagedDocumentRefusal"/>: its record
/// stores the number it was staged under, and a renumbering would leave that record naming another voucher's
/// number (<see cref="MasterDeletionRules.HoldsStagedPortalRequest"/>).</item>
/// <item><b>The next number after the HIGHEST voucher is deleted.</b> The page does not state it. Under
/// <i>Renumber Vouchers</i> the series is contiguous again and the next post takes <c>max + 1</c>, which is the
/// deleted voucher's number. Under <i>Retain Original Voucher No.</i> the next post also takes
/// <c>max + 1</c>, so it too takes the deleted number. The page's section for release 7.0 and earlier says
/// <i>"When you delete transactions or mark them as optional, then the corresponding voucher numbers remains
/// unused."</i> and offers them back through <i>Unused Vch No.</i> (Ctrl+Alt+U). That picker and a stored
/// record of unused numbers are not built here: they need a store, and this slice has no schema budget.</item>
/// </list></para>
///
/// <para><b>A number another voucher also holds.</b> If a second voucher of the type carries the deleted
/// voucher's number, removing one of the two leaves no gap, so nothing is renumbered. Moving the higher numbers
/// down would create a new duplicate.</para>
/// </summary>
public static class VoucherDeletionNumbering
{
    /// <summary>
    /// The sentence shown when a filed statutory document would be renumbered. Public so tests assert the text
    /// the operator reads and the shell cannot drift from it.
    /// </summary>
    public const string FiledDocumentRefusal =
        "deleting it would renumber a later voucher that has already been filed (a generated IRN or e-Way Bill), "
        + "changing a document number that has been reported. Cancel it instead (Alt+X): a cancelled voucher "
        + "keeps its number, so no other number moves.";

    /// <summary>
    /// The sentence shown when a voucher that would be renumbered carries an e-invoice or e-Way Bill request that
    /// was staged (or rejected) and never received a portal number. Ours (wave 21 review, finding F1): the
    /// staged record stores the document number it was staged under and nothing rewrites it, so after a
    /// renumbering it would name a number that belongs to another voucher, and that other voucher could never be
    /// e-invoiced (<see cref="MasterDeletionRules.HoldsStagedPortalRequest"/>).
    /// </summary>
    public const string StagedDocumentRefusal =
        "deleting it would renumber a later voucher that has an e-invoice or e-Way Bill request staged under its "
        + "present number, and the staged request would go on naming that number. Cancel it instead (Alt+X): a "
        + "cancelled voucher keeps its number, so no other number moves.";

    /// <summary>The plan for deleting the accounting voucher <paramref name="deleting"/>. Mutates nothing.</summary>
    public static VoucherDeletionPlan Plan(Company company, Voucher deleting)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(deleting);

        return PlanCore(
            company,
            company.FindVoucherType(deleting.TypeId),
            deleting.Id,
            deleting.Number,
            company.Vouchers.Where(v => v.TypeId == deleting.TypeId).Select(v => (v.Id, v.Number)));
    }

    /// <summary>The plan for deleting the stock or order voucher <paramref name="deleting"/>. Mutates nothing.</summary>
    public static VoucherDeletionPlan Plan(Company company, InventoryVoucher deleting)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(deleting);

        return PlanCore(
            company,
            company.FindVoucherType(deleting.TypeId),
            deleting.Id,
            deleting.Number,
            company.InventoryVouchers.Where(v => v.TypeId == deleting.TypeId).Select(v => (v.Id, v.Number)));
    }

    private static VoucherDeletionPlan PlanCore(
        Company company,
        VoucherType? type,
        Guid deletingId,
        int deletingNumber,
        IEnumerable<(Guid Id, int Number)> sameType)
    {
        var none = Array.Empty<VoucherRenumber>();
        var method = type?.Numbering ?? NumberingMethod.None;

        // The vendor offers the setting under Automatic and Multi-user Auto only, so the other three methods
        // renumber nothing. Retain Original Voucher No. is the vendor's "1, 3".
        if (type is null || !type.SupportsInsertionBehaviour || type.RetainOriginalVoucherNo)
            return new VoucherDeletionPlan(null, none, method);

        // An unnumbered voucher vacates no number.
        if (deletingNumber <= 0)
            return new VoucherDeletionPlan(null, none, method);

        var others = sameType.Where(v => v.Id != deletingId).ToList();

        // Another voucher still holds this number, so the deletion leaves no gap to close.
        if (others.Any(v => v.Number == deletingNumber))
            return new VoucherDeletionPlan(null, none, method);

        var movers = others.Where(v => v.Number > deletingNumber).OrderBy(v => v.Number).ToList();
        if (movers.Count == 0)
            return new VoucherDeletionPlan(null, none, method);

        // The freeze, checked over the vouchers that would actually move and before any plan is handed back.
        foreach (var v in movers)
            if (MasterDeletionRules.IsFiledStatutoryDocument(company, v.Id))
                return new VoucherDeletionPlan(FiledDocumentRefusal, none, method);

        // A staged (never filed) e-invoice or e-Way Bill request among the movers. Asked after the filed check
        // over ALL movers, so a filed document anywhere in the range is the diagnosis the operator reads first.
        foreach (var v in movers)
            if (MasterDeletionRules.HoldsStagedPortalRequest(company, v.Id))
                return new VoucherDeletionPlan(StagedDocumentRefusal, none, method);

        var renumbers = movers.Select(v => new VoucherRenumber(v.Id, v.Number, v.Number - 1)).ToList();
        return new VoucherDeletionPlan(null, renumbers, method);
    }

    /// <summary>
    /// Applies <paramref name="plan"/>'s renumbering. A no-op for a plan that rewrites nothing; throws for a
    /// refused plan. Every target and value is read from the plan, never re-derived, so each voucher is written
    /// once and the order of application cannot matter (the same reason as <see cref="VoucherInsertion.Apply"/>).
    /// A credit or debit note that names a renumbered invoice as its original moves with it
    /// (<see cref="VoucherRenumbering"/>). Call it AFTER the voucher has been removed.
    /// </summary>
    public static void Apply(Company company, VoucherDeletionPlan plan)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(plan);
        if (!plan.IsAllowed)
            throw new InvalidOperationException("Refused deletion plan applied: " + plan.Refusal);

        VoucherRenumbering.Write(company, plan.Renumbers);
    }
}
