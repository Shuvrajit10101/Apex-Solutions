using Apex.Ledger.Domain;

namespace Apex.Ledger.Services;

/// <summary>
/// The shared guards for the <b>Delete</b> verb (Phase 10.11 S4 / VL-2). Deliberately built on the
/// <see cref="MasterAlterationRules"/> shape — <b>every method THROWS <see cref="InvalidOperationException"/> and
/// none of them mutates the company</b> — rather than inventing a second convention for the same job. Pure,
/// framework- and DB-agnostic, and directly unit-tested.
///
/// <para><b>🔴 WHY THIS FILE IS THE DANGEROUS HALF OF S4.</b> <c>LedgerService.Delete</c> has existed since Phase 1
/// and, until this slice, <b>nothing in the application called it</b>. S4 is what makes it reachable, so every
/// consequence of removing a posted voucher arrives with this slice and not with the engine that has silently
/// carried it for ten phases. <b>Scope, corrected:</b> S4 reaches the ACCOUNTING half only.
/// <c>InventoryPostingService.Delete</c> — which carries a byte-identical copy of the numbering behaviour — is
/// <b>still unreachable</b>: the only two surfaces that hand a Guid to the delete verb are the Day Book row builder
/// and the ledger register, and both iterate <c>Company.Vouchers</c>. There is deliberately <b>no</b>
/// <c>EnsureInventoryVoucherDeletable</c> here, so the slice that adds an inventory register drill owes one before
/// it wires the key rather than inheriting a comment that implies it is already covered.</para>
///
/// <para><b>🔴 CONSEQUENCE 1 — NUMBER REUSE (the numbering guard).</b> <c>LedgerService.NextNumber</c> is
/// <c>max + 1</c> computed by <b>scanning the vouchers</b>; there is no stored counter and no
/// <c>last_used_number</c> column anywhere in the schema. So deleting the <b>highest-numbered</b> voucher of a type
/// makes the next post <b>REUSE its number</b> — two different documents, at different times, carrying the same
/// tax-invoice number, with the first no longer on the books to prove which was which. The engine's own doc comment
/// says Delete "may leave a gap in numbering", which describes the MID-sequence case and misses this one.
/// <br/><b>The ruling (plan.md §5, decision D-3): refuse Delete on a filed statutory document and offer Cancel
/// instead. No numbering floor, no counter table, no schema change.</b> Cancel keeps the voucher in
/// <c>Company.Vouchers</c>, so it keeps counting toward <c>max</c> and the number is never handed out twice.
/// See <see cref="EnsureVoucherDeletable"/> and <see cref="IsFiledStatutoryDocument"/>.</para>
///
/// <para><b>🔴 THE ACCEPTED RESIDUAL, RECORDED HERE SO IT IS NEVER DISCOVERED INSTEAD.</b> Refusing only the
/// FILED documents means <b>deleting the highest-numbered voucher that is NOT filed still reuses its number.</b>
/// That is a KNOWN AND ACCEPTED behaviour under D-3 — an unfiled document number has no statutory life — and it is
/// pinned by a test (<c>MasterDeletionRulesTests</c>, the "accepted residual" case) precisely so it cannot become
/// an unrecorded surprise. What would change it is a stored numbering floor, which needs a schema version and is
/// explicitly deferred.</para>
///
/// <para><b>🔴 CONSEQUENCE 2 — A COMPANY THAT CAN NEVER BE SAVED AGAIN (the referential guard). The first cut of
/// this file called this an "orphan pointer" and that was the wrong severity by a wide margin.</b> Every record
/// that lives BESIDE a voucher and points at it by <see cref="Guid"/> is persisted as a row with a real
/// <c>REFERENCES vouchers(id)</c> foreign key, the store runs <c>PRAGMA foreign_keys = ON</c> on every connection,
/// and Save is a <b>delete-all + full re-insert</b>. So a sibling row the guard fails to count does not dangle
/// quietly: the very next Save raises <c>SQLITE_CONSTRAINT_FOREIGNKEY</c>, the row is already gone from the
/// in-memory aggregate, and <b>every later save on the open company throws too</b>. The guard is not a nicety and
/// it is not about report cosmetics — it is the only thing standing between Delete and an unsavable book.
/// <br/><b>Therefore the tally is driven off the schema's FK inventory, not off a hand-picked list.</b>
/// <see cref="GuardedForeignKeyColumns"/> names every column, and a test in the persistence suite asserts that set
/// equals what the schema actually declares, so a table added later cannot slip past this file in silence.</para>
///
/// <para><b>🔴 AND ONE REFERENCE CLASS THAT NO FOREIGN KEY CAN SEE.</b> A bill-wise reference is a free
/// <b>string</b> (<c>bill_allocations.name</c>, no FK of any kind), so deleting the invoice that OPENED a bill
/// while a later receipt still knocks it off is invisible to both SQLite and to a Guid-shaped rule. It COMMITS —
/// and the party's money then appears on neither Outstandings total, with the suite's own documented
/// <i>Σ open bills == ledger closing balance</i> invariant silently false. It is the only route in this surface
/// that produces a wrong FIGURE with a successful save; every FK case fails loudly instead. Hence
/// <see cref="CountBillSettlementsAgainstBillsOpenedBy"/> is a tally category in its own right.</para>
///
/// <para><b>The master side (corpus-attested, unlike the voucher side).</b> The Study Guide states outright that
/// <i>"You cannot delete any ledger, if any transaction(s) has been already made with that ledger. To delete the
/// ledger, delete all the transactions related to that ledger and then you can delete the ledger."</i>
/// (STUDY-GUIDE PDF p.67 — both sentences, re-verified first-hand). <see cref="EnsureLedgerDeletable"/> is that
/// rule, refusing with the count AND carrying the attested remedy — which is a real instruction for the first time
/// precisely because this slice is the one that ships the delete verb the remedy names.
/// <see cref="EnsureGroupDeletable"/> and <see cref="EnsureStockItemDeletable"/> are the same shape for the two
/// other master kinds S4 routes Delete from.</para>
///
/// <para><b>🔴 R7 — FIDELITY, AND THE THREE CATEGORIES KEPT APART.</b>
/// <list type="bullet">
///   <item><b>ATTESTED, extended by us:</b> the ledger-with-transactions refusal above is a corpus rule, and so is
///     its remedy sentence. What is ours is the <i>count</i> in the message and the extension of the same shape to
///     groups and stock items.</item>
///   <item>🔴 <b>THE PROMPT COUNT — TWO SEPARATE R7 CLAIMS, SETTLED BY THE USER 2026-08-18. THE BEHAVIOUR IS
///     UNCHANGED (one prompt on all five routes); ONLY THE RECORD IS. Do not merge these two: conflating them is
///     the exact R7 defect a review lens caught on S3.</b>
///     <list type="bullet">
///       <item><b>(A) THE VOUCHER ROUTES — OUR DECISION AGAINST WEAK, SELF-CONTRADICTORY ATTESTATION.</b>
///         BOOK PDF <b>pp.22-23</b> carries a heading reading <i>"How to Delete Voucher …?"</i> directly over
///         <i>"Alt+D &gt; Press Two times Enter"</i>, and the same entry then contradicts itself — its path reads
///         <c>Alter &gt; Voucher type</c>. <b>The attestation is poor, and it EXISTS.</b> We keep ONE prompt and
///         record it as a decision taken <i>against</i> that attestation — explicitly <b>not</b> "corpus silent"
///         and <b>not</b> a decline-to-extend-an-unattested-behaviour.</item>
///       <item><b>(B) THE THREE MASTER ROUTES (ledger, group, stock item) — A DELIBERATE DIVERGENCE FROM AN
///         ATTESTED SCOPE.</b> Here the DOUBLE prompt is cleanly attested: BOOK PDF <b>p.21</b> for a ledger
///         (<i>"… &gt; Alt+D &gt; Press Two times Enter"</i>) and STUDY-GUIDE PDF <b>p.277</b>, with its wording,
///         for a Group Company (<i>"Delete Yes or No?"</i> then <i>"Are you sure Yes or No?"</i>). We ship ONE
///         prompt anyway and record it as a divergence from an attested scope — a different claim, on different
///         evidence, from (A). <i>(Recorded beside it because it narrows the divergence without changing its
///         category: STUDY-GUIDE PDF <b>p.67</b> attests a SINGLE prompt for the same ledger object —
///         <i>"Press Alt+D supply Yes to confirm Deletion"</i>. The ruling categorises this route as a divergence
///         rather than as "a conflict resolved in favour of p.67": we do not get to pick the friendly source and
///         call the result fidelity.)</i></item>
///     </list>
///     <b>SUPERSEDED, kept quoted so the category history is legible:</b> this bullet read
///     <i>"ATTESTED BUT IN CONFLICT — we ship one attested reading and cite it … a conflict resolved in favour of
///     one attested source — a THIRD R7 category"</i>. That single category is replaced by the two above.
///     See <c>MainWindowViewModel.RequestDeleteHighlighted</c>, which carries the same record for the
///     surfaces.</item>
///   <item><b>UNVERIFIED-BY-DESIGN — ours, corpus silent:</b> the referential guard, the numbering guard, the
///     bill-wise guard, the accepted residual, the decision to offer Cancel as the remedy, and every message string
///     in this file. The corpus is silent on what deleting a voucher does to a linked statutory document and silent
///     on what happens to its number.</item>
/// </list></para>
///
/// <para><b>Out of scope by ruling</b> (all recorded in plan.md §5): no audit trail of any kind — after this slice
/// an operator can delete a posted voucher and the books carry no record that it happened; no cascade that deletes
/// the blocking side records for the operator; no un-delete; no numbering floor.</para>
/// </summary>
public static class MasterDeletionRules
{
    // ==================================================================== the FK inventory these guards cover

    /// <summary>
    /// 🔴 <b>EVERY foreign-key column in the schema that points at a voucher, a ledger, a group or a stock item and
    /// that a guard in this file therefore has to count</b>, written as <c>table.column</c>.
    ///
    /// <para><b>Why this list is public and why it is not documentation.</b> The first cut of this file counted
    /// five of the twelve tables holding a voucher's Guid and five of the sixteen holding a stock item's, because
    /// both lists were transcribed by hand from a prose table. Every omission was a company that could never be
    /// saved again (see the summary). <c>MasterDeletionForeignKeyCoverageTests</c> in the persistence suite parses
    /// <c>Schema.CreateV1</c> and asserts the declared FK set equals this list union
    /// <see cref="ForeignKeyColumnsThatDieWithTheirParent"/> — so adding a table with a new
    /// <c>REFERENCES vouchers(id)</c> column turns RED here until somebody decides which bucket it belongs in.</para>
    /// </summary>
    public static readonly IReadOnlyList<string> GuardedForeignKeyColumns =
    [
        // ---- pointing at a VOUCHER (EnsureVoucherDeletable / VoucherReferenceTally)
        "challan_voucher_links.voucher_id",
        "einvoice_records.source_voucher_id",
        "eway_bills.source_voucher_id",
        "gst_advance_receipts.adjusted_against_invoice_vid",
        "gst_advance_receipts.receipt_voucher_id",
        "gst_advance_receipts.refund_voucher_id",
        "gst_cdn_links.cdn_voucher_id",
        "gst_cdn_links.original_invoice_voucher_id",
        "gst_challans.voucher_id",
        "gst_drc03.voucher_id",
        "gst_setoff_lines.voucher_id",
        "gstr2b_recon.matched_voucher_id",
        "itc_reversals.reversal_voucher_id",
        "itc_reversals.source_voucher_id",
        "rcm_documents.source_voucher_id",
        "tcs_challan_voucher_links.voucher_id",

        // ---- pointing at a LEDGER (EnsureLedgerDeletable)
        "additional_cost_lines.ledger_id",
        // v57 (census 8.5): a cheque book is a TOP-LEVEL row keyed to its bank ledger, written from
        // Company.ChequeBooks and not from the ledger's own graph — so deleting the bank without deleting its
        // books would leave a row whose parent is gone, and the very next Save would fail the FK. It is guarded,
        // unlike cheque_layouts, which IS part of the ledger's graph and leaves with it.
        "cheque_books.ledger_id",
        "budget_lines.ledger_id",
        "entry_lines.ledger_id",
        "inventory_vouchers.party_id",
        "pay_heads.employer_expense_ledger_id",
        "pay_heads.ledger_id",
        "pos_tender_allocations.ledger_id",
        "pos_tender_ledger_defaults.ledger_id",
        "pos_voucher_type_config.default_party_id",
        "rcm_documents.supplier_ledger_id",
        // v62 (census 2.6): both voucher-class child tables name a ledger. A class belongs to a voucher TYPE, so
        // neither row is enumerated from the ledger's own graph and neither leaves with it — guarded, like
        // cheque_books and unlike cheque_layouts. See LedgerReferenceParts for why the refusal matters beyond the
        // FK: these rows post money automatically.
        "voucher_class_additional_entries.ledger_id",
        "voucher_class_ledger_allocations.ledger_id",
        // v67 (census 2.4): the Voucher Type screen's "Default bank". A voucher type is written from
        // Company.VoucherTypes, not from the ledger's own graph, so the row does NOT leave with the ledger —
        // guarded, like cheque_books and unlike cheque_layouts.
        "voucher_types.default_bank_ledger_id",
        "vouchers.party_id",

        // ---- pointing at a GROUP (EnsureGroupDeletable)
        "budget_lines.group_id",
        // 🔴 v70 (census 2.9): budgets.under_id USED to sit here — it REFERENCED groups(id) and the group guard
        // counted "budgets filed under it". It now REFERENCES budgets(id), so it moved to the BUDGET section below.
        "companies.profit_and_loss_head_id",
        "groups.parent_id",
        "ledgers.group_id",
        "pay_heads.under_group_id",

        // ---- pointing at a STOCK ITEM (EnsureStockItemDeletable)
        "batch_masters.stock_item_id",
        "bill_of_materials.stock_item_id",
        "bom_lines.component_stock_item_id",
        "inventory_allocations.stock_item_id",
        "job_work_order_lines.component_stock_item_id",
        "job_work_orders.fg_stock_item_id",
        "order_lines.stock_item_id",
        "physical_stock_lines.stock_item_id",
        "price_lists.stock_item_id",
        "stock_opening_balances.stock_item_id",
        "voucher_inventory_lines.stock_item_id",

        // ---- pointing at a GODOWN (EnsureGodownDeletable) — W28 C2, census 3.7.
        // 🔴 NINE of these eleven were counted by NOTHING before wave 28. InventoryService.DeleteGodown guarded
        // the default location, godowns.parent_id and stock_opening_balances.godown_id and stopped there, so a
        // godown named by any posted line could be removed from memory and the next Save would fail the FK.
        "batch_masters.godown_id",
        "bom_lines.godown_id",
        "godowns.parent_id",
        "inventory_allocations.godown_id",
        "job_work_order_lines.godown_id",
        "job_work_orders.fg_godown_id",
        "order_lines.godown_id",
        "physical_stock_lines.godown_id",
        "pos_voucher_type_config.default_godown_id",
        "stock_opening_balances.godown_id",
        "voucher_inventory_lines.godown_id",

        // ---- pointing at a UNIT (EnsureUnitDeletable) — W28 C2, census 3.5.
        // stock_items.alternate_unit_id arrived at census 3.6 (v60) and the delete guard was never revisited; the
        // two line-level columns were never counted at all.
        "inventory_allocations.unit_id",
        "stock_items.alternate_unit_id",
        "stock_items.base_unit_id",
        "units.first_unit_id",
        "units.tail_unit_id",
        "voucher_inventory_lines.unit_id",

        // ---- pointing at a STOCK GROUP / STOCK CATEGORY (EnsureStockGroupDeletable / …CategoryDeletable)
        "stock_categories.parent_id",
        "stock_groups.parent_id",
        "stock_items.category_id",
        "stock_items.stock_group_id",

        // ---- pointing at a COST CATEGORY / COST CENTRE (EnsureCostCategoryDeletable / …CentreDeletable)
        // W28 C2, census 2.7 / 2.8 — neither master had a delete service of ANY kind before this wave, so none of
        // these five columns had ever been considered.
        "cost_allocations.category_id",
        "cost_allocations.centre_id",
        "cost_centres.category_id",
        "cost_centres.parent_id",
        "godowns.job_cost_centre_id",
        // v67 (census 2.9): a budget line that targets this cost centre. Written from Company.Budgets, not from
        // the centre's own graph, so it does not leave with the centre — guarded, exactly like
        // budget_lines.ledger_id and budget_lines.group_id above.
        "budget_lines.cost_centre_id",

        // ---- pointing at a BUDGET (EnsureBudgetDeletable) — v70, census 2.9.
        // A child budget is written from Company.Budgets, NOT from its parent's graph, so deleting the parent does
        // not take it along: the next Save's second pass would write an under_id naming a budget that no longer
        // exists and fail the FK. Guarded, like groups.parent_id.
        "budgets.under_id",
    ];

    /// <summary>
    /// The FK columns that need <b>no</b> guard because the row is written from the parent's own object graph and
    /// therefore leaves with it on the next delete-all + re-insert. These are the voucher's own children — its
    /// entry lines, its item-invoice lines and its POS tender rows — plus, from v57, a bank ledger's cheque
    /// layout. Nothing else in the schema qualifies: a stock item's opening balance, for instance, is a top-level
    /// row and IS guarded, and so is a cheque BOOK.
    ///
    /// <para><b>Why <c>cheque_layouts</c> belongs here and <c>cheque_books</c> does not, since the two arrived in
    /// the same version and point at the same parent.</b> A layout is written from <c>Ledger.ChequeLayout</c> — it
    /// is a block on the ledger object, exactly like the party mailing details, and a deleted ledger simply is not
    /// enumerated, so no row is written. A cheque book is written from <c>Company.ChequeBooks</c>, a collection of
    /// its own that knows nothing about whether its ledger survived; leaving it unguarded is precisely the
    /// "permitted delete that makes the open company unsavable" this file exists to prevent.</para>
    /// </summary>
    public static readonly IReadOnlyList<string> ForeignKeyColumnsThatDieWithTheirParent =
    [
        // v70 (census 2.9): written from Budget.Lines, the budget's own graph — a deleted budget is simply not
        // enumerated, so its lines go with it. Listed now because budgets(id) joined the guarded parent set.
        "budget_lines.budget_id",
        "cheque_layouts.ledger_id",
        "entry_lines.voucher_id",
        "pos_tender_allocations.voucher_id",
        "voucher_inventory_lines.voucher_id",
    ];

    // ==================================================================== voucher: the numbering guard (D-3)

    /// <summary>
    /// True when the voucher carries a <b>filed statutory document whose number is legally frozen</b>, and is
    /// therefore refused for deletion by <see cref="EnsureVoucherDeletable"/>.
    ///
    /// <para>The frozen signal is any status that <b>REACHED THE PORTAL AND RECEIVED A NUMBER</b>:
    /// <b>Generated</b> (an IRN / EWB number was issued) OR <b>Cancelled</b> (it was reported and the document
    /// number is permanently burned; a cancelled doc-no is never reusable). <c>Pending</c>, <c>Failed</c> and
    /// <c>NotApplicable</c> never reached the portal and freeze nothing.</para>
    ///
    /// <para>🔴 <b>THE e-WAY HALF WAS WRONG AND IS FIXED HERE.</b> It used to lean on
    /// <c>Company.FindEWayBillRecordForVoucher</c>, whose only exclusion is <c>Cancelled</c>, and treated any hit as
    /// live. But <c>EWayBillRecord</c>'s constructor sets <c>Pending</c> unconditionally, so <b>every</b> record
    /// starts there and <c>MarkFailed</c> is how a <b>portal REJECTION</b> is recorded — meaning a merely-staged
    /// EWB-01, and a request the portal threw out, were both refused with the sentence <i>"it is a filed statutory
    /// document, and a filed document number can never be reissued"</i>. A <c>Pending</c> record has no
    /// <c>EwbNumber</c> at all; there is no number to burn. The status is now tested explicitly rather than
    /// inferred from a finder, and the e-Way half reads exactly like the e-invoice half — which was already
    /// correct. (Those records still BLOCK, at any status, through the referential guard: the row holds the
    /// voucher's Guid and the foreign key does not care whether the portal ever answered.)</para>
    ///
    /// <para><b>Why the two-status test here even though alteration uses a one-status test.</b> The standing
    /// ruling for ALTERATION refuses only <c>Generated</c>, which is defensible — a cancelled IRN's voucher
    /// content is no longer filed. For NUMBERING it is not: the document number stays burned either way. The
    /// difference is deliberate, not an inconsistency.</para>
    /// </summary>
    public static bool IsFiledStatutoryDocument(Company company, Guid voucherId)
    {
        ArgumentNullException.ThrowIfNull(company);

        if (company.EInvoiceRecords.Any(
                r => r.SourceVoucherId == voucherId
                  && r.Status is EInvoiceStatus.Generated or EInvoiceStatus.Cancelled)) return true;

        // Expired is a DERIVED terminal view of a Generated bill and is listed so the set reads as "reached the
        // portal", not as an enumeration of stored ordinals.
        if (company.EWayBillRecords.Any(
                r => r.SourceVoucherId == voucherId
                  && r.Status is EWayStatus.Generated or EWayStatus.Cancelled or EWayStatus.Expired)) return true;

        return false;
    }

    /// <summary>
    /// True when the voucher carries an e-invoice or e-Way Bill record that is NOT a filed document
    /// (<see cref="IsFiledStatutoryDocument"/> is false for it): a request that was staged, or one the portal
    /// rejected. Such a record stores the document number it was staged under
    /// (<c>EInvoiceRecord.DocumentNumberUpper</c>, <c>EWayBillRecord.DocumentNumberUpper</c>) and nothing rewrites
    /// it.
    ///
    /// <para><b>Why renumbering must not reach such a voucher</b> (wave 21 review, finding F1). Renumbering the
    /// voucher leaves the record naming the number the voucher used to have. That number then belongs to another
    /// voucher, and <c>EInvoiceService.PrepareRecord</c> refuses that other voucher with <i>"Document number ... is
    /// already used by an e-invoice record"</i>, because <c>Company.HasEInvoiceDocumentNumber</c> counts every
    /// record at any status. No screen can clear the stale record, so a covered invoice could never be
    /// e-invoiced. Measured: Sales 1, 2, 3 (staged), 4; delete 2; the invoice that was 4 is now 3 and is refused.
    /// The staged INV-01 or EWB-01 file may also already have been uploaded under the old number.</para>
    ///
    /// <para>This is NOT a reason to refuse deleting the voucher itself as a filed document (a staged request
    /// burned no number, see <see cref="IsFiledStatutoryDocument"/>); it is only read by the two renumbering
    /// planners, <see cref="VoucherDeletionNumbering"/> and <see cref="VoucherInsertion"/>, over the vouchers
    /// that would MOVE. Ours: the vendor's pages say nothing about a staged request under renumbering.</para>
    /// </summary>
    public static bool HoldsStagedPortalRequest(Company company, Guid voucherId)
    {
        ArgumentNullException.ThrowIfNull(company);

        if (IsFiledStatutoryDocument(company, voucherId)) return false;

        return company.EInvoiceRecords.Any(r => r.SourceVoucherId == voucherId)
            || company.EWayBillRecords.Any(r => r.SourceVoucherId == voucherId);
    }

    // ==================================================================== voucher: the referential guard

    /// <summary>
    /// The records that point at <paramref name="voucherId"/> and would be left holding a Guid that no longer
    /// resolves, described one category per element ("1 credit/debit-note link", "2 TDS challan links", …). An
    /// empty list means the voucher is referentially free.
    ///
    /// <para><b>Every category is a real foreign key.</b> See <see cref="GuardedForeignKeyColumns"/>: sixteen
    /// columns across <b>twelve</b> tables point at <c>vouchers(id)</c> and are not the voucher's own children. Any
    /// one of them left behind is <c>SQLITE_CONSTRAINT_FOREIGNKEY</c> on the next Save, not a cosmetic dangler.
    /// <br/><b>Corrected 2026-08-18: this read "eleven".</b> Counted off the voucher block of
    /// <see cref="GuardedForeignKeyColumns"/> itself, the distinct tables are <c>challan_voucher_links</c>,
    /// <c>einvoice_records</c>, <c>eway_bills</c>, <c>gst_advance_receipts</c> (three columns),
    /// <c>gst_cdn_links</c> (two), <c>gst_challans</c>, <c>gst_drc03</c>, <c>gst_setoff_lines</c>,
    /// <c>gstr2b_recon</c>, <c>itc_reversals</c> (two), <c>rcm_documents</c> and
    /// <c>tcs_challan_voucher_links</c> — <b>twelve</b>, sixteen columns. <b>The doc comment on
    /// <see cref="GuardedForeignKeyColumns"/> already said "twelve"</b>, so this file disagreed with itself; and
    /// this is the same hand-transcription slip that produced the five-of-twelve blocker that list exists to
    /// prevent. <b>Count them off the list before writing a number here.</b></para>
    ///
    /// <para><b>The §34 link is counted on BOTH of its columns, at any note status.</b> The original-invoice side
    /// used to carry a "live note" exemption that let the invoice of a CANCELLED note be deleted. That exemption
    /// was indefensible: <c>gst_cdn_links.original_invoice_voucher_id</c> is a foreign key, and a cancelled note's
    /// row is still a row. Cancelling changes a flag on the note voucher; it does not remove the link. The note's
    /// OWN side (<c>cdn_voucher_id</c>, <c>NOT NULL</c>) is counted for the same reason and NOT — as an earlier
    /// comment claimed — because a deleted note would leave a dangling GSTR-1 Table-9B pointer. It would not:
    /// <c>Gstr1.BuildTable9B</c>, <c>Gstr1Amendments.BuildTable9C</c> and <c>Gstr3b.ReadCdn</c> each resolve the
    /// note first and <c>continue</c> when it is missing, exactly as <c>ChallanReconciliation</c> does. The report
    /// surface self-heals; the foreign key does not. Stating the real reason is what makes the sibling category's
    /// old exemption visibly wrong rather than merely inconsistent.</para>
    ///
    /// <para><b>e-invoice / e-Way records are counted at ANY status</b>, Cancelled and Failed included: a rejected
    /// or cancelled portal artefact is still a row holding this voucher's Guid.</para>
    /// </summary>
    public static IReadOnlyList<string> DescribeVoucherReferences(Company company, Guid voucherId)
    {
        ArgumentNullException.ThrowIfNull(company);

        return VoucherReferenceTally(company, voucherId)
            .Where(t => t.Count > 0)
            .Select(t => Count(t.Count, t.Singular, t.Plural))
            .ToList();
    }

    /// <summary>The number of documents that block deleting <paramref name="voucherId"/> — the figure the refusal
    /// message names. Sums the same per-category tally <see cref="DescribeVoucherReferences"/> renders, so the
    /// count can never disagree with its own breakdown.</summary>
    public static int CountVoucherReferences(Company company, Guid voucherId)
    {
        ArgumentNullException.ThrowIfNull(company);
        return VoucherReferenceTally(company, voucherId).Sum(t => t.Count);
    }

    /// <summary>
    /// 🔴 <b>THE SINGLE SOURCE for both the count and the breakdown.</b> Written as one list rather than as two
    /// parallel methods on purpose: the first cut of this file counted the categories TWICE, once to describe them
    /// and once to sum them, and a category added to one and not the other would have printed
    /// <i>"2 documents reference this voucher (1 X, 1 Y, 1 Z)"</i> — a refusal contradicting itself in its own
    /// sentence, which no test asserting either half alone would catch.
    /// <see cref="ReferenceCountsAlwaysAgreeWithTheirBreakdown"/> in the test suite pins the agreement, and this
    /// shape is what makes it structurally true rather than merely currently true.
    /// </summary>
    private static IReadOnlyList<(int Count, string Singular, string Plural)> VoucherReferenceTally(
        Company company, Guid voucherId) =>
        new[]
        {
            // ---- gst_cdn_links.original_invoice_voucher_id
            (company.CreditDebitNoteLinks.Count(l => l.OriginalInvoiceVoucherId == voucherId),
             "credit/debit note issued against it", "credit/debit notes issued against it"),

            // ---- gst_cdn_links.cdn_voucher_id (the note's own side; NOT NULL)
            (company.CreditDebitNoteLinks.Count(l => l.CdnVoucherId == voucherId),
             "§34 credit/debit-note link on it", "§34 credit/debit-note links on it"),

            // ---- challan_voucher_links.voucher_id
            (company.ChallansLinkedToVoucher(voucherId).Count(),
             "TDS challan link", "TDS challan links"),

            // ---- tcs_challan_voucher_links.voucher_id
            (company.TcsChallansLinkedToVoucher(voucherId).Count(),
             "TCS challan link", "TCS challan links"),

            // ---- einvoice_records.source_voucher_id
            (company.EInvoiceRecords.Count(r => r.SourceVoucherId == voucherId),
             "e-invoice record", "e-invoice records"),

            // ---- eway_bills.source_voucher_id
            (company.EWayBillRecords.Count(r => r.SourceVoucherId == voucherId),
             "e-Way Bill record", "e-Way Bill records"),

            // ---- rcm_documents.source_voucher_id
            (company.RcmDocuments.Count(d => d.SourceVoucherId == voucherId),
             "RCM self-invoice / payment voucher", "RCM self-invoice / payment vouchers"),

            // ---- gst_setoff_lines.voucher_id
            (company.GstSetoffLines.Count(l => l.VoucherId == voucherId),
             "GST set-off line", "GST set-off lines"),

            // ---- itc_reversals.source_voucher_id
            (company.ItcReversals.Count(r => r.SourceVoucherId == voucherId),
             "ITC reversal taken against it", "ITC reversals taken against it"),

            // ---- itc_reversals.reversal_voucher_id
            (company.ItcReversals.Count(r => r.ReversalVoucherId == voucherId),
             "ITC reversal posted by it", "ITC reversals posted by it"),

            // ---- gstr2b_recon.matched_voucher_id
            (company.Gstr2bReconResults.Count(r => r.MatchedVoucherId == voucherId),
             "GSTR-2B reconciliation match", "GSTR-2B reconciliation matches"),

            // ---- gst_advance_receipts.receipt_voucher_id
            (company.AdvanceReceipts.Count(a => a.ReceiptVoucherId == voucherId),
             "GST advance receipt", "GST advance receipts"),

            // ---- gst_advance_receipts.adjusted_against_invoice_vid
            (company.AdvanceReceipts.Count(a => a.AdjustedAgainstInvoiceVoucherId == voucherId),
             "GST advance adjusted against it", "GST advances adjusted against it"),

            // ---- gst_advance_receipts.refund_voucher_id
            (company.AdvanceReceipts.Count(a => a.RefundVoucherId == voucherId),
             "GST advance refund", "GST advance refunds"),

            // ---- gst_challans.voucher_id
            (company.GstChallans.Count(g => g.VoucherId == voucherId),
             "GST challan (PMT-06)", "GST challans (PMT-06)"),

            // ---- gst_drc03.voucher_id
            (company.GstDrc03s.Count(d => d.VoucherId == voucherId),
             "DRC-03 payment", "DRC-03 payments"),

            // ---- NO FOREIGN KEY EXISTS FOR THIS ONE — see CountBillSettlementsAgainstBillsOpenedBy.
            (CountBillSettlementsAgainstBillsOpenedBy(company, voucherId),
             "settlement against a bill it opened", "settlements against bills it opened"),
        };

    /// <summary>
    /// 🔴 <b>THE ONE REFERENCE CLASS SQLITE CANNOT SEE, AND THE ONLY ONE THAT PRODUCES A WRONG FIGURE INSTEAD OF A
    /// LOUD FAILURE.</b> Counts the later allocations that KNOCK OFF a bill this voucher OPENED.
    ///
    /// <para>A bill reference is <c>BillAllocation.Name</c> — a free string, persisted as
    /// <c>bill_allocations.name TEXT NOT NULL</c> with <b>no foreign key of any kind</b>. So deleting the invoice
    /// that opened <i>INV-1</i> while a receipt still carries <c>AgstRef "INV-1"</c> is permitted by every
    /// Guid-shaped rule, <b>COMMITS</b>, and survives a reopen. What is left is a party whose ledger closing balance
    /// says one thing and whose Outstandings say another: <c>Outstandings.OpenBillsFor</c> drops the bill at
    /// <c>if (s.Pending &lt;= 0m) continue;</c> once the opening leg is gone, so the settled money is on neither
    /// total, and <c>BillWiseTests.Sum_of_open_bills_equals_ledger_closing_balance</c> — which asserts that
    /// equality as a property of the product — is silently false for that book. Nothing else in this surface can
    /// produce a wrong figure with a successful save.</para>
    ///
    /// <para><b>Matching, deliberately identical to the report's.</b> A bill's identity is
    /// (ledger, reference name) and <c>Outstandings</c> accumulates it with
    /// <c>StringComparer.OrdinalIgnoreCase</c>; this count uses the same key so the guard and the report can never
    /// disagree about which bill is which.</para>
    ///
    /// <para><b>Why CANCELLED settling vouchers are excluded here, and cancelled vouchers are NOT excluded from the
    /// ledger guard.</b> The two questions are different and the file now says so in both places. Here the harm is
    /// a FIGURE, and <c>LedgerBalances.CountsAsOf</c> already drops a cancelled voucher from every figure — so a
    /// cancelled receipt settles nothing and blocking on it would be an over-refusal. In
    /// <see cref="EnsureLedgerDeletable"/> the harm is a FOREIGN KEY, and cancelling changes a flag while the row
    /// (and its <c>entry_lines.ledger_id</c>) survives untouched.</para>
    /// </summary>
    private static int CountBillSettlementsAgainstBillsOpenedBy(Company company, Guid voucherId)
    {
        if (company.FindVoucher(voucherId) is not { } voucher) return 0;

        var opened = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in voucher.Lines)
        {
            if (!line.HasBillAllocations) continue;
            foreach (var a in line.BillAllocations)
            {
                if (a.RefType is BillRefType.NewRef or BillRefType.Advance)
                    opened.Add(BillKey(line.LedgerId, a.Name));
            }
        }

        if (opened.Count == 0) return 0;

        var settlements = 0;
        foreach (var v in company.Vouchers)
        {
            if (v.Id == voucherId || v.Cancelled) continue;
            foreach (var line in v.Lines)
            {
                if (!line.HasBillAllocations) continue;
                foreach (var a in line.BillAllocations)
                {
                    if (a.RefType == BillRefType.AgstRef && opened.Contains(BillKey(line.LedgerId, a.Name)))
                        settlements++;
                }
            }
        }

        return settlements;
    }

    /// <summary>The (ledger, reference) identity of a bill, case-folded exactly the way
    /// <c>Outstandings.OpenBillsFor</c> folds it.</summary>
    private static string BillKey(Guid ledgerId, string reference) =>
        $"{ledgerId:N}|{reference.ToUpperInvariant()}";

    /// <summary>
    /// <b>THE VOUCHER DELETE GUARD.</b> Throws with a named, count-bearing message when
    /// <paramref name="voucher"/> must not be deleted; returns silently when it may be.
    ///
    /// <para><b>Order is load-bearing.</b> The numbering guard runs FIRST. A filed document always also carries an
    /// e-invoice or e-Way record and would therefore be caught by the referential guard anyway — but with a
    /// message that names a count and no remedy. The numbering refusal is the more specific diagnosis of the same
    /// voucher and it is the one that names what to do instead (<b>Cancel</b>), so it must win. Swap the order and
    /// the operator is told "1 document references this voucher" and left to guess.</para>
    ///
    /// <para>🔴 <b>THE REFERENTIAL REFUSAL NAMES A REMEDY THE PRODUCT CAN ACTUALLY PERFORM.</b> It used to open with
    /// <i>"Remove or re-link them first"</i> — an instruction no screen in the application can carry out for ANY of
    /// the categories: the six removers that exist (<c>RemoveEInvoiceRecord</c>, <c>RemoveEWayBillRecord</c>, the
    /// four challan-link removers) have exactly one caller each, the canonical-import ROLLBACK journal, and
    /// <c>RemoveCreditDebitNoteLink</c>'s only other caller is the undo of the entry that created it. Telling an
    /// operator to do something impossible is worse than a bare refusal, because they will look for the screen. The
    /// wording now states what is true — the artefacts stay, so Cancel is the route — and the debt (no
    /// discard action for a portal artefact that never reached the portal) is recorded rather than papered over.</para>
    /// </summary>
    /// <exception cref="InvalidOperationException">The voucher is a filed statutory document, or other records
    /// reference it.</exception>
    public static void EnsureVoucherDeletable(Company company, Voucher voucher)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(voucher);

        var label = DescribeVoucher(company, voucher);

        // ---- guard 1: the numbering guard (D-3). Refuse, and OFFER CANCEL.
        if (IsFiledStatutoryDocument(company, voucher.Id))
            throw new InvalidOperationException(
                $"Cannot delete {label}: it is a filed statutory document, and a filed document number can never "
                + "be reissued. Deleting it would let the next entry take its number. Cancel it instead (Alt+X) — "
                + "a cancelled voucher keeps its number in sequence and stops counting toward every balance.");

        // ---- guard 2: the referential guard. Refuse, and NAME THE COUNT.
        var references = DescribeVoucherReferences(company, voucher.Id);
        if (references.Count > 0)
        {
            var total = CountVoucherReferences(company, voucher.Id);
            var head = total == 1
                ? "1 document references this voucher"
                : $"{total} documents reference this voucher";
            throw new InvalidOperationException(
                $"Cannot delete {label}: {head} ({string.Join(", ", references)}). "
                + "No screen can detach them, so cancel the voucher instead (Alt+X).");
        }

        // ---- guard 3: the renumbering freeze (census 5.3 / 5.5). Under the type's "Renumber Vouchers"
        // behaviour a deletion moves every higher number of the type down by one; if one of those vouchers is a
        // filed document its reported number would change, so the deletion is refused here, BEFORE the Y/N
        // question, with the sentence LedgerService.Delete itself would throw. Last, because the two guards
        // above are about this voucher and are the more specific diagnosis when they apply.
        var numbering = VoucherDeletionNumbering.Plan(company, voucher);
        if (!numbering.IsAllowed)
            throw new InvalidOperationException($"Cannot delete {label}: {numbering.Refusal}");
    }

    // ==================================================================== master side

    /// <summary>
    /// <b>THE LEDGER DELETE GUARD</b> — the corpus rule, refusing with the count and carrying the corpus's own
    /// remedy: <i>"You cannot delete any ledger, if any transaction(s) has been already made with that ledger. To
    /// delete the ledger, delete all the transactions related to that ledger and then you can delete the ledger."</i>
    /// (STUDY-GUIDE PDF p.67). The second sentence used to be dropped — in the very slice that makes the remedy
    /// executable — and is restored here, which also makes this the only master refusal that names a way forward.
    ///
    /// <para>Two refusals precede it and both are ours, carried over from <see cref="MasterAlterationRules"/>'s
    /// reasoning rather than re-derived: a <b>predefined</b> ledger (Cash, Profit &amp; Loss A/c) cannot be
    /// deleted, and neither can one carrying a
    /// <see cref="MasterAlterationRules.WellKnownLedgerNames"/> name — ~14 engine sites resolve those by hardcoded
    /// string and fail <b>silently</b> when the lookup misses (the worst returns zero rounding rather than an
    /// error). If renaming one is refused because the engine would stop finding it, deleting one is strictly
    /// worse.</para>
    ///
    /// <para>🔴 <b>CANCELLED VOUCHERS COUNT, AND THAT IS DELIBERATE.</b> Everything else in the codebase excludes
    /// them — <c>LedgerBalances.CountsAsOf</c>, <c>ItemInvoiceStock.Counts</c>,
    /// <c>ChallanReconciliation.ChallanHasLiveVoucher</c> — so "excluding cancelled here too" reads like a tidy
    /// consistency fix and is the edit this line is most likely to attract. It would be a defect: cancelling sets a
    /// flag, the voucher row and its <c>entry_lines.ledger_id</c> survive, and <c>vouchers.party_id</c> is a
    /// foreign key like any other. A ledger whose only vouchers are cancelled is exactly as undeletable as one
    /// whose vouchers are live. The idiom that DOES exclude cancelled in this file
    /// (<see cref="CountBillSettlementsAgainstBillsOpenedBy"/>) is about a FIGURE, not a key; the two are
    /// distinguished in both places rather than left to look like an oversight.</para>
    ///
    /// <para>🔴 <b>AND EIGHT MORE COLUMNS THAT ARE NOT TRANSACTIONS.</b> The corpus rule is about vouchers, so the
    /// vouchers refusal keeps the attested wording. But a ledger is also named by an inventory voucher's party, an
    /// additional-cost line, a POS till configuration and its tender defaults, a pay head's posting and
    /// employer-expense ledgers, a budget line, and an RCM document's supplier — all foreign keys, none of them a
    /// transaction, and every one of them formerly a permitted delete that poisoned the open company. They get a
    /// second, differently-worded refusal so a count of "masters and settings" is never dressed up as a count of
    /// transactions.</para>
    /// </summary>
    /// <exception cref="InvalidOperationException">The ledger is predefined, reserved, carries transactions, or is
    /// named by another master or setting.</exception>
    public static void EnsureLedgerDeletable(Company company, Domain.Ledger ledger)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(ledger);

        if (ledger.IsPredefined)
            throw new InvalidOperationException(
                $"'{ledger.Name}' is a predefined ledger and cannot be deleted.");

        if (MasterAlterationRules.WellKnownLedgerNames.Contains(ledger.Name))
            throw new InvalidOperationException(
                $"'{ledger.Name}' is a reserved ledger that the engine resolves by name (GST / round-off / payroll "
                + "posting would silently stop finding it). It cannot be deleted.");

        var vouchers = CountLedgerTransactions(company, ledger);
        if (vouchers > 0)
        {
            var head = vouchers == 1
                ? "1 voucher has already been posted against it"
                : $"{vouchers} vouchers have already been posted against it";
            throw new InvalidOperationException(
                $"Cannot delete ledger '{ledger.Name}': {head}. "
                + "A ledger that carries transactions cannot be deleted. Delete those vouchers first — Alt+D on "
                + "the Day Book row — and then the ledger can go.");
        }

        ThrowIfNamed(LedgerReferenceParts(company, ledger), $"ledger '{ledger.Name}'");
    }

    /// <summary>
    /// <b>THE ONE LEDGER TRANSACTION COUNTER.</b> Extracted from <see cref="EnsureLedgerDeletable"/> — which still
    /// calls it and is still the only place that turns a non-zero answer into the attested refusal — so that
    /// <c>UnusedMasters.IsLedgerUnused</c> (census 2.13) can be the exact COMPLEMENT of the deletion rule rather
    /// than a second, drifting copy of the same three foreign keys.
    ///
    /// <para><c>vouchers.party_id</c> + <c>entry_lines.ledger_id</c> + <c>pos_tender_allocations.ledger_id</c> —
    /// all three ride on a posted accounting voucher, so all three are "a transaction has been made with that
    /// ledger".</para>
    ///
    /// <para>🔴 <b>CANCELLED VOUCHERS COUNT HERE TOO</b>, for the reason spelled out on
    /// <see cref="EnsureLedgerDeletable"/>: cancelling sets a flag and leaves the row and its foreign keys in
    /// place. A ledger whose only vouchers are cancelled has been transacted with, is not deletable, and must not
    /// be offered as "unused".</para>
    /// </summary>
    public static int CountLedgerTransactions(Company company, Domain.Ledger ledger)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(ledger);

        return company.Vouchers.Count(
            v => v.PartyId == ledger.Id
              || v.Lines.Any(l => l.LedgerId == ledger.Id)
              || v.PosTenders.Any(t => t.LedgerId == ledger.Id));
    }

    /// <summary>
    /// True when some OTHER master or setting names <paramref name="ledger"/> by a foreign key — an inventory
    /// voucher's party, an additional-cost line, a POS till default, a pay head, a budget line, an RCM document.
    /// None of these is a transaction, which is why <see cref="EnsureLedgerDeletable"/> refuses on them with
    /// separate wording; they are counted here so <c>UnusedMasters</c> can honour them too.
    /// </summary>
    public static bool IsLedgerNamedByAnotherMaster(Company company, Domain.Ledger ledger)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(ledger);

        return LedgerReferenceParts(company, ledger).Count > 0;
    }

    /// <summary>The "named by another master or setting" breakdown for a ledger, in refusal-message order. One
    /// list, two consumers: the refusal above and <see cref="IsLedgerNamedByAnotherMaster"/>.</summary>
    private static List<string> LedgerReferenceParts(Company company, Domain.Ledger ledger)
    {
        var parts = new List<string>();
        // inventory_vouchers.party_id
        AddPart(parts, company.InventoryVouchers.Count(v => v.PartyId == ledger.Id),
                "inventory voucher", "inventory vouchers");
        // additional_cost_lines.ledger_id
        AddPart(parts, company.InventoryVouchers.Sum(
                    v => v.AdditionalCostLines.Count(a => a.LedgerId == ledger.Id)),
                "additional-cost line", "additional-cost lines");
        // pos_voucher_type_config.default_party_id
        AddPart(parts, company.VoucherTypes.Count(t => t.PosConfig is { } p && p.DefaultPartyId == ledger.Id),
                "POS till default party", "POS till default parties");
        // pos_tender_ledger_defaults.ledger_id
        AddPart(parts, company.VoucherTypes.Sum(
                    t => t.PosConfig is { } p ? p.TenderLedgerDefaults.Count(d => d.Value == ledger.Id) : 0),
                "POS tender default", "POS tender defaults");
        // pay_heads.ledger_id + pay_heads.employer_expense_ledger_id
        AddPart(parts, company.PayHeads.Count(
                    h => h.LedgerId == ledger.Id || h.EmployerExpenseLedgerId == ledger.Id),
                "pay head", "pay heads");
        // budget_lines.ledger_id
        AddPart(parts, company.Budgets.Sum(b => b.Lines.Count(l => l.LedgerId == ledger.Id)),
                "budget line", "budget lines");
        // voucher_types.default_bank_ledger_id (v67; census 2.4). The Voucher Type screen's "Default bank".
        // A voucher type hangs off the COMPANY, not off this ledger, so the row does not leave when the ledger
        // does — which is why it is guarded and not in ForeignKeyColumnsThatDieWithTheirParent.
        AddPart(parts, company.VoucherTypes.Count(t => t.DefaultBankLedgerId == ledger.Id),
                "voucher type default bank", "voucher types' default bank");
        // rcm_documents.supplier_ledger_id
        AddPart(parts, company.RcmDocuments.Count(d => d.SupplierLedgerId == ledger.Id),
                "RCM document", "RCM documents");
        // cheque_books.ledger_id (v57; census 8.5). The cheque LAYOUT is deliberately not counted: it is a block
        // on this ledger object and leaves with it, so it can never dangle.
        AddPart(parts, company.ChequeBooks.Count(b => b.LedgerId == ledger.Id),
                "cheque book", "cheque books");
        // voucher_class_ledger_allocations.ledger_id (v62; census 2.6). A voucher class hangs off a voucher TYPE,
        // not off this ledger, so its rows do NOT leave when the ledger does — which is why they are guarded and
        // not in ForeignKeyColumnsThatDieWithTheirParent.
        // 🔴 AND THE REFUSAL HERE IS WORTH MORE THAN THE SAVE IT PROTECTS. Deleting a pre-mapped ledger out from
        // under a class does not merely risk an FK failure on the next Save: the class is a rule that posts money
        // on every voucher entered under it, so a class left naming a ledger that no longer exists is a silent
        // wrong-figure surface, not just a persistence problem.
        AddPart(parts, company.VoucherTypes.Sum(
                    t => t.Classes.Sum(c => c.LedgerAllocations.Count(a => a.LedgerId == ledger.Id))),
                "voucher-class allocation", "voucher-class allocations");
        // voucher_class_additional_entries.ledger_id (v62; census 2.6). Same reasoning — and this is the side that
        // carries the invoice round-off, so losing its ledger would stop a configured class from balancing.
        AddPart(parts, company.VoucherTypes.Sum(
                    t => t.Classes.Sum(c => c.AdditionalEntries.Count(e => e.LedgerId == ledger.Id))),
                "voucher-class additional entry", "voucher-class additional entries");
        return parts;
    }

    /// <summary>
    /// <b>THE GROUP DELETE GUARD.</b> A predefined group is refused outright — the 28 reserved groups are primary
    /// heads and sub-heads of the Balance Sheet and the catalogue states they cannot be deleted. A custom group is
    /// refused while anything is still filed under it, with the count broken down by kind, because deleting it
    /// would leave every child pointing at a parent that no longer exists (the report classification walks UP
    /// through <c>ParentId</c>, and a missing ancestor is how a ledger silently lands on the wrong side of the
    /// Balance Sheet) — and, on the persistence side, because <c>groups.parent_id</c>, <c>ledgers.group_id</c>,
    /// <c>budgets.under_id</c> and <c>pay_heads.under_group_id</c> are foreign keys that fail the next Save.
    ///
    /// <para>A group that is the company's <b>Profit &amp; Loss head</b> is refused first and separately: it is a
    /// single reserved slot (<c>companies.profit_and_loss_head_id</c>) and no count would be informative.</para>
    /// </summary>
    /// <exception cref="InvalidOperationException">The group is predefined, is the P&amp;L head, still has
    /// children, or is named by a budget line.</exception>
    public static void EnsureGroupDeletable(Company company, Group group)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(group);

        if (group.IsPredefined)
            throw new InvalidOperationException(
                $"'{group.Name}' is a predefined group and cannot be deleted.");

        // companies.profit_and_loss_head_id
        if (company.ProfitAndLossHead is { } pl && pl.Id == group.Id)
            throw new InvalidOperationException(
                $"'{group.Name}' is the company's Profit & Loss head and cannot be deleted.");

        var (subGroups, ledgers, payHeads) = GroupChildCounts(company, group);
        // 🔴 v70 (census 2.9): NO budget count here any more. budgets.under_id now names a parent BUDGET, never a
        // group, so "a budget filed under this group" cannot exist; counting UnderId == group.Id would only ever
        // match a Guid collision. Budget lines that TARGET the group are still counted, as references, below.
        var total = subGroups + ledgers + payHeads;
        if (total > 0)
        {
            var parts = new List<string>();
            AddPart(parts, subGroups, "sub-group", "sub-groups");
            AddPart(parts, ledgers, "ledger", "ledgers");
            AddPart(parts, payHeads, "pay head", "pay heads");

            var head = total == 1 ? "1 master is filed under it" : $"{total} masters are filed under it";
            throw new InvalidOperationException(
                $"Cannot delete group '{group.Name}': {head} ({string.Join(", ", parts)}). "
                + "Move or delete them first.");
        }

        // budget_lines.group_id — a reference, not a child, so it gets the reference wording.
        ThrowIfNamed(GroupReferenceParts(company, group), $"group '{group.Name}'");
    }

    /// <summary>
    /// True when anything is filed under <paramref name="group"/> or names it: the exact complement of what
    /// <see cref="EnsureGroupDeletable"/> counts, so <c>UnusedMasters.IsGroupUnused</c> (census 2.13) and the
    /// refusal read the same two lists. "Predefined" is not part of the answer, for the reason
    /// <see cref="UnusedMasters"/> gives for ledgers.
    /// </summary>
    public static bool IsGroupInUse(Company company, Group group)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(group);

        var (subGroups, ledgers, payHeads) = GroupChildCounts(company, group);
        return subGroups + ledgers + payHeads > 0
            || GroupReferenceParts(company, group).Count > 0
            || (company.ProfitAndLossHead is { } pl && pl.Id == group.Id);
    }

    private static (int SubGroups, int Ledgers, int PayHeads) GroupChildCounts(Company company, Group group) =>
        (company.Groups.Count(g => g.ParentId == group.Id),
         company.Ledgers.Count(l => l.GroupId == group.Id),
         company.PayHeads.Count(h => h.UnderGroupId == group.Id));

    private static List<string> GroupReferenceParts(Company company, Group group)
    {
        var parts = new List<string>();
        AddPart(parts, company.Budgets.Sum(b => b.Lines.Count(l => l.GroupId == group.Id)),
                "budget line", "budget lines");
        return parts;
    }

    /// <summary>
    /// <b>THE STOCK-ITEM DELETE GUARD</b> — the master-side rule applied to the inventory master, refusing with
    /// the count. An item is in use when any item-invoice line on an accounting voucher, any inventory-voucher
    /// line (stock-journal allocation, order line or physical-stock count) or any opening balance names it.
    ///
    /// <para>🔴 <b>THE DESCRIPTIVE MASTERS ARE NOW COUNTED TOO, AND THE OLD NOTE UNDERSTATED THEM.</b> This guard
    /// used to declare, honestly but wrongly, that not counting a bill of materials, a batch, a price list or a
    /// job-work order was "named debt" whose consequence was a dangling BOM line. Measured, it is not a dangler:
    /// <c>batch_masters</c>, <c>bill_of_materials</c>, <c>bom_lines</c>, <c>price_lists</c>, <c>job_work_orders</c>
    /// and <c>job_work_order_lines</c> all declare <c>REFERENCES stock_items(id)</c>, so deleting a component named
    /// only by a BOM emptied the master from memory, threw <c>SQLITE_CONSTRAINT_FOREIGNKEY</c> out of the key
    /// handler with an empty notice bar, and left the open company unsavable forever. They are counted.</para>
    ///
    /// <para><b>A reorder level refuses too (wave 20 qd review).</b> <c>ReorderDefinition.TargetId</c> carries no
    /// <c>REFERENCES</c> clause, so the Save succeeds and this guard used to leave it uncounted. The orphan is not
    /// harmless: the whole-company export still carries it and the import then refuses the entire file ("Stock item
    /// reference … could not be resolved"). See <see cref="EnsureNoReorderLevel"/>.</para>
    /// </summary>
    /// <exception cref="InvalidOperationException">The stock item is used by an entry, or named by another
    /// master.</exception>
    public static void EnsureStockItemDeletable(Company company, StockItem item)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(item);

        var (invoiceLines, inventoryLines, openings) = StockItemEntryCounts(company, item, AnyDate);

        var total = invoiceLines + inventoryLines + openings;
        if (total > 0)
        {
            var parts = new List<string>();
            AddPart(parts, invoiceLines, "invoice line", "invoice lines");
            AddPart(parts, inventoryLines, "inventory-voucher line", "inventory-voucher lines");
            AddPart(parts, openings, "opening balance", "opening balances");

            var head = total == 1 ? "1 entry references it" : $"{total} entries reference it";
            throw new InvalidOperationException(
                $"Cannot delete stock item '{item.Name}': {head} ({string.Join(", ", parts)}). "
                + "A stock item that carries entries cannot be deleted.");
        }

        ThrowIfNamed(StockItemReferenceParts(company, item, AnyDate), $"stock item '{item.Name}'");
        EnsureNoReorderLevel(company, ReorderScope.Item, item.Id, $"stock item '{item.Name}'");
    }

    /// <summary>Refuses a stock item, group or category that a reorder level is set for. Its own sentence, because
    /// <see cref="ThrowIfNamed"/> says the company could not be saved, which is not what happens here.</summary>
    private static void EnsureNoReorderLevel(Company company, ReorderScope scope, Guid targetId, string what)
    {
        if (company.FindReorderDefinition(scope, targetId) is null) return;
        throw new InvalidOperationException(
            $"Cannot delete {what}: a reorder level is set for it. Delete the reorder level first.");
    }

    /// <summary>
    /// True when an entry or another master names <paramref name="item"/>. Census 2.13: the exact complement of what
    /// <see cref="EnsureStockItemDeletable"/> counts, so <c>UnusedMasters.IsStockItemUnused</c> and the refusal read
    /// the same two lists.
    ///
    /// <para><paramref name="counts"/> narrows the DATED entries only (invoice lines, inventory vouchers, job-work
    /// orders); an opening balance and another master carry no date and always count. With <c>null</c> every date
    /// counts, which is the question the delete guard asks.</para>
    /// </summary>
    public static bool IsStockItemInUse(Company company, StockItem item, Func<DateOnly, bool>? counts = null)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(item);

        var (invoiceLines, inventoryLines, openings) = StockItemEntryCounts(company, item, counts ?? AnyDate);
        return invoiceLines + inventoryLines + openings > 0
            || StockItemReferenceParts(company, item, counts ?? AnyDate).Count > 0
            || company.FindReorderDefinition(ReorderScope.Item, item.Id) is not null;
    }

    private static bool AnyDate(DateOnly _) => true;

    private static (int InvoiceLines, int InventoryLines, int Openings) StockItemEntryCounts(
        Company company, StockItem item, Func<DateOnly, bool> counts) =>
        (company.Vouchers.Where(v => counts(v.Date))
                .Sum(v => v.InventoryLines.Count(l => l.StockItemId == item.Id)),
         company.InventoryVouchers.Where(v => counts(v.Date)).Sum(
             v => v.Allocations.Count(a => a.StockItemId == item.Id)
                + v.DestinationAllocations.Count(a => a.StockItemId == item.Id)
                + v.OrderLines.Count(o => o.StockItemId == item.Id)
                + v.PhysicalLines.Count(p => p.StockItemId == item.Id)),
         company.StockOpeningBalances.Count(b => b.StockItemId == item.Id));

    /// <summary>The "named by another master" breakdown for a stock item, in refusal-message order. One list, two
    /// consumers: the refusal above and <see cref="IsStockItemInUse"/>.</summary>
    private static List<string> StockItemReferenceParts(
        Company company, StockItem item, Func<DateOnly, bool> counts)
    {
        var referenceParts = new List<string>();
        // batch_masters.stock_item_id
        AddPart(referenceParts, company.BatchMasters.Count(b => b.StockItemId == item.Id),
                "batch", "batches");
        // bill_of_materials.stock_item_id
        AddPart(referenceParts, company.BillsOfMaterials.Count(b => b.StockItemId == item.Id),
                "bill of materials", "bills of materials");
        // bom_lines.component_stock_item_id
        AddPart(referenceParts, company.BillsOfMaterials.Sum(
                    b => b.Lines.Count(l => l.ComponentStockItemId == item.Id)),
                "bill-of-materials component line", "bill-of-materials component lines");
        // price_lists.stock_item_id
        AddPart(referenceParts, company.PriceLists.Count(p => p.StockItemId == item.Id),
                "price list", "price lists");
        // job_work_orders.fg_stock_item_id
        AddPart(referenceParts, company.InventoryVouchers.Count(
                    v => counts(v.Date) && v.JobWorkOrder is { } o && o.FinishedGoodStockItemId == item.Id),
                "job-work order", "job-work orders");
        // job_work_order_lines.component_stock_item_id
        AddPart(referenceParts, company.InventoryVouchers.Where(v => counts(v.Date)).Sum(
                    v => v.JobWorkOrder is { } o ? o.Lines.Count(l => l.ComponentStockItemId == item.Id) : 0),
                "job-work component line", "job-work component lines");
        return referenceParts;
    }

    /// <summary>
    /// <b>census 2.4 — the Voucher Type master's DELETE guard.</b> Refuses in three layers, all of them OURS
    /// (ruling 9: the vendor pages describe creating and altering a voucher type and say nothing about removing
    /// one).
    ///
    /// <list type="number">
    ///   <item><b>A predefined type is never deletable.</b> The twenty-four seeds are what every F-key
    ///     accelerator, Gateway row and <see cref="VoucherTypeResolver"/> route resolves against, so removing one
    ///     would break a ROUTE rather than a master — the operator would be left with a menu row that opens
    ///     nothing. The refusal names the remedy that does exist: deactivate it.</item>
    ///   <item><b>A type carrying documents is never deletable</b>, and here that is not merely a policy: both
    ///     <c>vouchers.type_id</c> and <c>inventory_vouchers.type_id</c> declare
    ///     <c>REFERENCES voucher_types(id)</c>. Without this guard the removal would succeed in memory and then
    ///     throw <c>SQLITE_CONSTRAINT_FOREIGNKEY</c> out of the next save, leaving the open company permanently
    ///     unsavable — the exact failure mode the stock-item guard above was rewritten to prevent.</item>
    ///   <item><b>A type a scenario names is never deletable</b> — <c>scenario_voucher_types.voucher_type_id</c>
    ///     carries the same clause, so this one is the <see cref="ThrowIfNamed"/> shape.</item>
    /// </list>
    ///
    /// <para>The type's own children — its numbering Prefix/Suffix rows and any POS configuration — are NOT
    /// counted: they belong to the type and leave with it, exactly as a ledger's own rows do.</para>
    /// </summary>
    /// <exception cref="InvalidOperationException">The type is predefined, carries documents, or is named by a
    /// scenario.</exception>
    public static void EnsureVoucherTypeDeletable(Company company, VoucherType type)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(type);

        if (type.IsPredefined)
            throw new InvalidOperationException(
                $"Cannot delete voucher type '{type.Name}': it is one of the predefined types the menus and "
                + "shortcut keys resolve against. Deactivate it instead — a deactivated type disappears from "
                + "entry while every voucher already posted under it stays readable.");

        var vouchers = company.Vouchers.Count(v => v.TypeId == type.Id);
        var inventoryVouchers = company.InventoryVouchers.Count(v => v.TypeId == type.Id);

        var total = vouchers + inventoryVouchers;
        if (total > 0)
        {
            var parts = new List<string>();
            AddPart(parts, vouchers, "voucher", "vouchers");
            AddPart(parts, inventoryVouchers, "inventory voucher", "inventory vouchers");

            var head = total == 1 ? "1 entry is posted under it" : $"{total} entries are posted under it";
            throw new InvalidOperationException(
                $"Cannot delete voucher type '{type.Name}': {head} ({string.Join(", ", parts)}). "
                + "A voucher type that carries entries cannot be deleted — deactivate it instead.");
        }

        var referenceParts = new List<string>();
        // scenario_voucher_types.voucher_type_id — both the included and the excluded side.
        AddPart(referenceParts,
                company.Scenarios.Count(s => s.IncludedTypeIds.Contains(type.Id)
                                          || s.ExcludedTypeIds.Contains(type.Id)),
                "scenario", "scenarios");

        ThrowIfNamed(referenceParts, $"voucher type '{type.Name}'");
    }

    // ============================================================ W28 C2: the six masters Alt+D now reaches
    //
    // 🔴 WHY THESE SIX ARRIVED TOGETHER, AND WHY THE GUARDS ARE THE LARGER HALF OF THAT SLICE.
    // Wave 28's brief described cluster C2 as "six masters have a delete service in Apex.Ledger with ZERO callers
    // in Apex.Desktop" — i.e. as pure wiring. MEASURED AT origin/main 9a83de6, THAT IS WRONG IN THE DANGEROUS
    // DIRECTION, and the code was trusted over the brief. The existing services carried only a PART of the
    // referential surface:
    //
    //   • InventoryService.DeleteGodown guarded IsMainLocation, child godowns and stock_opening_balances — and
    //     MISSED NINE other columns that declare REFERENCES godowns(id): voucher_inventory_lines.godown_id,
    //     inventory_allocations.godown_id, order_lines.godown_id, physical_stock_lines.godown_id,
    //     batch_masters.godown_id, bom_lines.godown_id, pos_voucher_type_config.default_godown_id,
    //     job_work_orders.fg_godown_id and job_work_order_lines.godown_id.
    //   • InventoryService.DeleteUnit guarded stock_items.base_unit_id and the compound components — and MISSED
    //     stock_items.alternate_unit_id, voucher_inventory_lines.unit_id and inventory_allocations.unit_id.
    //   • Cost category and cost centre had NO delete service at all.
    //
    // The consequence is not a cosmetic dangle. SqliteCompanyStore runs PRAGMA foreign_keys = ON and Save is a
    // delete-all + full re-insert, so an uncounted sibling row means the master leaves memory and the VERY NEXT
    // SAVE throws SQLITE_CONSTRAINT_FOREIGNKEY — and every later save on the open company throws too. The book on
    // screen can never be written again. That is the exact failure MasterDeletionForeignKeyCoverageTests was
    // written to prevent, and the reason it did not prevent it here is that its parser matched only
    // vouchers|ledgers|groups|stock_items. Wave 28 widened that regex to these six parents, which is what turns
    // every column above from a silent hole into a DECISION the suite forces someone to make.
    //
    // FIDELITY (R7 / ruling 14). The godown refusal is vendor-attested almost clause for clause —
    // help.tallysolutions.com/tally-prime/inventory/inventory-storage-using-godowns-locations-tally/ (fetched
    // 2026-09-14) deletes with "Alt + D" and refuses unless the godown "does not store any stock items", "was not
    // used in any transaction" and "is not a parent of other godowns", and adds "You cannot delete the default
    // godown in TallyPrime". The cost refusals are attested too:
    // help.tallysolutions.com/cost-centre-or-profit-centre-tally/ — "You can delete a Cost Category if no Cost
    // Centre or Profit Centre has been grouped under it", and a cost centre with allocated expenses must have
    // them moved "to another Cost Centre and then delete it". The unit refusal's compound clause is attested on
    // the Units of Measure pages (a unit that is part of a compound measure cannot be deleted). Everything BEYOND
    // those clauses — the exact counts, the breakdown wording and the extra FK columns — is OURS, and is here
    // because the schema demands it rather than because a page said so.

    /// <summary>
    /// <b>THE GODOWN DELETE GUARD</b> (census 3.7). Refuses in three layers, matching the vendor's three stated
    /// conditions and then going further where our schema is wider than their prose.
    ///
    /// <list type="number">
    ///   <item>The seeded <b>Main Location</b> is never deletable — the vendor's "You cannot delete the default
    ///     godown in TallyPrime". This is also structural for us: every inventory line resolves to a godown, and
    ///     removing the fallback would leave posting with nowhere to put stock.</item>
    ///   <item><b>Movements and stock</b> — the vendor's "does not store any stock items" and "was not used in
    ///     any transaction", counted across opening balances, item-invoice lines, inventory-voucher allocations
    ///     (both source and destination), order lines and physical-stock lines.</item>
    ///   <item><b>Masters and settings that merely NAME it</b> — sub-godowns (the vendor's third condition),
    ///     batches, BOM lines, a POS default and job-work orders and their lines.</item>
    /// </list>
    /// </summary>
    /// <exception cref="InvalidOperationException">The godown is the default, holds stock or movements, or is
    /// named by another master.</exception>
    public static void EnsureGodownDeletable(Company company, Godown godown)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(godown);

        if (godown.IsMainLocation)
            throw new InvalidOperationException(
                $"Cannot delete godown '{godown.Name}': it is the default location every inventory line falls "
                + "back to, so the book would have nowhere to put stock. The default godown cannot be deleted.");

        // stock_opening_balances.godown_id
        var openings = company.StockOpeningBalances.Count(b => b.GodownId == godown.Id);
        // voucher_inventory_lines.godown_id
        var invoiceLines = company.Vouchers.Sum(v => v.InventoryLines.Count(l => l.GodownId == godown.Id));
        // inventory_allocations.godown_id (both sides), order_lines.godown_id, physical_stock_lines.godown_id
        var inventoryLines = company.InventoryVouchers.Sum(
            v => v.Allocations.Count(a => a.GodownId == godown.Id)
               + v.DestinationAllocations.Count(a => a.GodownId == godown.Id)
               + v.OrderLines.Count(o => o.GodownId == godown.Id)
               + v.PhysicalLines.Count(p => p.GodownId == godown.Id));

        var total = openings + invoiceLines + inventoryLines;
        if (total > 0)
        {
            var parts = new List<string>();
            AddPart(parts, openings, "opening balance", "opening balances");
            AddPart(parts, invoiceLines, "invoice line", "invoice lines");
            AddPart(parts, inventoryLines, "inventory-voucher line", "inventory-voucher lines");

            var head = total == 1 ? "1 entry stores stock there" : $"{total} entries store stock there";
            throw new InvalidOperationException(
                $"Cannot delete godown '{godown.Name}': {head} ({string.Join(", ", parts)}). "
                + "Move the stock to another godown with an inter-godown transfer first.");
        }

        var referenceParts = new List<string>();
        // godowns.parent_id — the vendor's "is not a parent of other godowns".
        AddPart(referenceParts, company.Godowns.Count(g => g.ParentId == godown.Id),
                "sub-godown", "sub-godowns");
        // batch_masters.godown_id
        AddPart(referenceParts, company.BatchMasters.Count(b => b.GodownId == godown.Id),
                "batch", "batches");
        // bom_lines.godown_id
        AddPart(referenceParts, company.BillsOfMaterials.Sum(b => b.Lines.Count(l => l.GodownId == godown.Id)),
                "bill-of-materials line", "bill-of-materials lines");
        // pos_voucher_type_config.default_godown_id
        AddPart(referenceParts,
                company.VoucherTypes.Count(t => t.PosConfig is { } p && p.DefaultGodownId == godown.Id),
                "POS default location", "POS default locations");
        // job_work_orders.fg_godown_id
        AddPart(referenceParts,
                company.InventoryVouchers.Count(
                    v => v.JobWorkOrder is { } o && o.FinishedGoodGodownId == godown.Id),
                "job-work order", "job-work orders");
        // job_work_order_lines.godown_id
        AddPart(referenceParts,
                company.InventoryVouchers.Sum(
                    v => v.JobWorkOrder is { } o ? o.Lines.Count(l => l.GodownId == godown.Id) : 0),
                "job-work component line", "job-work component lines");

        ThrowIfNamed(referenceParts, $"godown '{godown.Name}'");
    }

    /// <summary>
    /// <b>THE UNIT-OF-MEASURE DELETE GUARD</b> (census 3.5). The vendor's attested clause is the compound one —
    /// a unit that is part of a compound measure cannot be deleted — and the rest is the schema's demand:
    /// <c>stock_items.base_unit_id</c>, <c>stock_items.alternate_unit_id</c>,
    /// <c>voucher_inventory_lines.unit_id</c> and <c>inventory_allocations.unit_id</c> all declare
    /// <c>REFERENCES units(id)</c>.
    ///
    /// <para>🔴 The last three were NOT counted by <c>InventoryService.DeleteUnit</c> before wave 28. The
    /// alternate-unit column in particular is recent (census 3.6, v60) and the delete guard was never revisited
    /// when it landed — which is exactly the drift the widened coverage test now makes impossible.</para>
    /// </summary>
    /// <exception cref="InvalidOperationException">The unit measures entries, or is named by another master.</exception>
    public static void EnsureUnitDeletable(Company company, Unit unit)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(unit);

        // voucher_inventory_lines.unit_id — a line expressed in this unit. Its QUANTITY means nothing without it.
        var invoiceLines = company.Vouchers.Sum(v => v.InventoryLines.Count(l => l.UnitId == unit.Id));
        // inventory_allocations.unit_id
        var inventoryLines = company.InventoryVouchers.Sum(
            v => v.Allocations.Count(a => a.UnitId == unit.Id)
               + v.DestinationAllocations.Count(a => a.UnitId == unit.Id));

        var total = invoiceLines + inventoryLines;
        if (total > 0)
        {
            var parts = new List<string>();
            AddPart(parts, invoiceLines, "invoice line", "invoice lines");
            AddPart(parts, inventoryLines, "inventory-voucher line", "inventory-voucher lines");

            var head = total == 1 ? "1 entry is measured in it" : $"{total} entries are measured in it";
            throw new InvalidOperationException(
                $"Cannot delete unit '{unit.Symbol}': {head} ({string.Join(", ", parts)}). "
                + "Deleting it would leave those quantities with no unit at all.");
        }

        var referenceParts = new List<string>();
        // stock_items.base_unit_id
        AddPart(referenceParts, company.StockItems.Count(i => i.BaseUnitId == unit.Id),
                "stock item", "stock items");
        // stock_items.alternate_unit_id — census 3.6 / v60.
        AddPart(referenceParts, company.StockItems.Count(i => i.AlternateUnitId == unit.Id),
                "stock item's alternate unit", "stock items' alternate unit");
        // units.first_unit_id / units.tail_unit_id — the vendor's attested compound clause.
        AddPart(referenceParts,
                company.Units.Count(u => u.FirstUnitId == unit.Id || u.TailUnitId == unit.Id),
                "compound unit", "compound units");

        ThrowIfNamed(referenceParts, $"unit '{unit.Symbol}'");
    }

    /// <summary>
    /// <b>THE STOCK-GROUP DELETE GUARD</b> (census 3.1). The whole referential surface is two columns —
    /// <c>stock_groups.parent_id</c> and <c>stock_items.stock_group_id</c> — and the pre-wave-28 service already
    /// counted both. It is restated here so every master Alt+D reaches refuses through ONE file with ONE wording,
    /// rather than two masters refusing in the engine's voice and four in this one.
    /// </summary>
    /// <exception cref="InvalidOperationException">The group has sub-groups or items under it.</exception>
    public static void EnsureStockGroupDeletable(Company company, StockGroup group)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(group);

        var subGroups = company.StockGroups.Count(g => g.ParentId == group.Id);
        var items = company.StockItems.Count(i => i.StockGroupId == group.Id);

        var total = subGroups + items;
        if (total == 0)
        {
            EnsureNoReorderLevel(company, ReorderScope.Group, group.Id, $"stock group '{group.Name}'");
            return;
        }

        var parts = new List<string>();
        AddPart(parts, subGroups, "sub-group", "sub-groups");
        AddPart(parts, items, "stock item", "stock items");

        var head = total == 1 ? "1 master is filed under it" : $"{total} masters are filed under it";
        throw new InvalidOperationException(
            $"Cannot delete stock group '{group.Name}': {head} ({string.Join(", ", parts)}). "
            + "Move or delete them first.");
    }

    /// <summary>
    /// <b>THE STOCK-CATEGORY DELETE GUARD</b> (census 3.2) — <c>stock_categories.parent_id</c> and
    /// <c>stock_items.category_id</c>, the category axis's exact analogue of the stock-group guard above.
    /// </summary>
    /// <exception cref="InvalidOperationException">The category has sub-categories or items under it.</exception>
    public static void EnsureStockCategoryDeletable(Company company, StockCategory category)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(category);

        var subCategories = company.StockCategories.Count(c => c.ParentId == category.Id);
        var items = company.StockItems.Count(i => i.CategoryId == category.Id);

        var total = subCategories + items;
        if (total == 0)
        {
            EnsureNoReorderLevel(company, ReorderScope.Category, category.Id, $"stock category '{category.Name}'");
            return;
        }

        var parts = new List<string>();
        AddPart(parts, subCategories, "sub-category", "sub-categories");
        AddPart(parts, items, "stock item", "stock items");

        var head = total == 1 ? "1 master is filed under it" : $"{total} masters are filed under it";
        throw new InvalidOperationException(
            $"Cannot delete stock category '{category.Name}': {head} ({string.Join(", ", parts)}). "
            + "Move or delete them first.");
    }

    /// <summary>
    /// <b>THE COST-CATEGORY DELETE GUARD</b> (census 2.7). The vendor states the rule outright: <i>"You can
    /// delete a Cost Category if no Cost Centre or Profit Centre has been grouped under it"</i>
    /// (help.tallysolutions.com/cost-centre-or-profit-centre-tally/, fetched 2026-09-14). We add the seeded
    /// Primary Cost Category, which <see cref="CostCategory.IsPredefined"/> has always declared undeletable, and
    /// <c>cost_allocations.category_id</c> — a category an already-posted voucher line allocates along.
    /// </summary>
    /// <exception cref="InvalidOperationException">The category is predefined, carries allocations, or has
    /// centres grouped under it.</exception>
    public static void EnsureCostCategoryDeletable(Company company, CostCategory category)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(category);

        if (category.IsPredefined)
            throw new InvalidOperationException(
                $"Cannot delete cost category '{category.Name}': it is the predefined category every cost centre "
                + "falls back to. The predefined cost category cannot be deleted.");

        // cost_allocations.category_id — a posted allocation, so this is the TRANSACTION refusal.
        var allocations = company.Vouchers.Sum(
            v => v.Lines.Sum(l => l.CostAllocations.Count(a => a.CategoryId == category.Id)));
        if (allocations > 0)
            throw new InvalidOperationException(
                $"Cannot delete cost category '{category.Name}': "
                + $"{Count(allocations, "voucher line allocates", "voucher lines allocate")} along it. "
                + "Move those allocations to another cost category first.");

        var referenceParts = new List<string>();
        // cost_centres.category_id — the vendor's own stated condition.
        AddPart(referenceParts, company.CostCentres.Count(c => c.CategoryId == category.Id),
                "cost centre", "cost centres");

        ThrowIfNamed(referenceParts, $"cost category '{category.Name}'");
    }

    /// <summary>
    /// <b>THE COST-CENTRE DELETE GUARD</b> (census 2.8). The vendor's rule is the allocation one — move "the
    /// allocation of expenses from the Cost Centre that you want to delete to another Cost Centre and then delete
    /// it". We add the two remaining columns that declare <c>REFERENCES cost_centres(id)</c>:
    /// <c>cost_centres.parent_id</c> (a centre with children) and <c>godowns.job_cost_centre_id</c> (census 9.6 —
    /// a godown designated as this centre's job/project).
    /// </summary>
    /// <exception cref="InvalidOperationException">The centre carries allocations, or is named by another
    /// master.</exception>
    public static void EnsureCostCentreDeletable(Company company, CostCentre centre)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(centre);

        // cost_allocations.centre_id
        var allocations = company.Vouchers.Sum(
            v => v.Lines.Sum(l => l.CostAllocations.Count(a => a.CentreId == centre.Id)));
        if (allocations > 0)
            throw new InvalidOperationException(
                $"Cannot delete cost centre '{centre.Name}': "
                + $"{Count(allocations, "voucher line allocates", "voucher lines allocate")} to it. "
                + "Move those allocations to another cost centre first.");

        var referenceParts = new List<string>();
        // cost_centres.parent_id
        AddPart(referenceParts, company.CostCentres.Count(c => c.ParentId == centre.Id),
                "sub-centre", "sub-centres");
        // godowns.job_cost_centre_id — census 9.6.
        AddPart(referenceParts, company.Godowns.Count(g => g.JobCostCentreId == centre.Id),
                "godown designated as this job/project", "godowns designated as this job/project");
        // budget_lines.cost_centre_id — v67, census 2.9. A cost-centre budget line is written from
        // Company.Budgets and knows nothing about whether its centre survived, so deleting the centre under it
        // would leave a row whose parent is gone and the very next Save would fail the foreign key.
        AddPart(referenceParts, company.Budgets.Sum(b => b.Lines.Count(l => l.CostCentreId == centre.Id)),
                "budget line", "budget lines");

        ThrowIfNamed(referenceParts, $"cost centre '{centre.Name}'");
    }

    // ============================================================ W33 C3: the residual master-verb parents
    //
    // 🔴 WHY THESE TWO GUARDS ARRIVE TOGETHER AND WHY THE OTHER SIX MASTERS IN THE SAME SLICE GET NONE.
    // Wave 33's cluster wires Alt+D on eight masters that never had it (Batch, BOM, Currency, Budget, Scenario,
    // Price Level, Price List, Reorder Levels). A guard is owed exactly where the schema declares a foreign key
    // into the parent that is NOT written from the parent's own object graph — the distinction
    // `ForeignKeyColumnsThatDieWithTheirParent` above draws. Derived from the DDL rather than from a list:
    //
    //   · bill_of_materials  ← bom_lines.bom_id (child, dies with it)
    //                        ← job_work_orders.fill_components_bom_id  🔴 NOT a child — GUARDED BELOW.
    //   · currencies         ← ledgers.currency_id, exchange_rates.currency_id,
    //                          entry_lines.forex_currency_id            🔴 none is a child — GUARDED BELOW.
    //   · budgets            ← budget_lines.budget_id                   (child: Budget.Lines — dies with it)
    //   · scenarios          ← scenario_voucher_types.scenario_id       (child: Scenario.IncludedTypeIds)
    //   · price_lists        ← price_list_lines.price_list_id           (child: PriceList.Slabs)
    //   · reorder_definitions← (nothing references it)
    //   · price_levels       ← price_lists.price_level_id, ledgers.default_price_level_id
    //                          — already guarded, in PriceListService.DeleteLevel, and left there.
    //   · batch_masters      ← four *.batch_id columns that the store NEVER POPULATES (SqliteCompanyStore:2299
    //                          says so outright); the real reference is the free-string batch LABEL, which
    //                          BatchService.IsBatchReferenced already counts. Left there for the same reason.
    //
    // 🔴 THE FOUR "no guard" ROWS ABOVE ARE A MEASURED ABSENCE, NOT AN OVERSIGHT. Inventing a refusal with no
    // rule behind it is the defect this file's own InventoryVoucher remarks name; a budget with no external
    // referent simply deletes.
    // 🔴 v70 (census 2.9) MOVED BUDGETS OUT OF THAT SET: budgets.under_id now REFERENCES budgets(id) and a child
    // budget is written from Company.Budgets, not from its parent — so a budget WITH budgets under it is refused
    // by EnsureBudgetDeletable below. A budget with none still simply deletes.

    /// <summary>
    /// <b>THE BUDGET DELETE GUARD</b> (census 2.9, schema v70): a budget is refused while any other budget is filed
    /// under it, with the count and the names, because <c>budgets.under_id</c> REFERENCES budgets(id) and a child
    /// is written from <c>Company.Budgets</c> rather than from its parent — deleting the parent would leave the
    /// child naming a budget that no longer exists and the next Save would fail the FK.
    ///
    /// <para><b>FIDELITY (R7).</b> The November 3, 2025 version of <c>help.tallysolutions.com/budgets-tally/</c>
    /// says <i>"As a budget is only an estimation you can delete a budget without any dependency"</i> — about
    /// TRANSACTIONS on the budgeted ledgers, groups and cost centres, which this guard does not count. Nothing on
    /// that page, live or archived, speaks to deleting a budget that has budgets under it; <b>the refusal is OURS</b>
    /// (docs/invented-vs-cloned.md IV-327), in this file's established group shape: count, name, remedy. The
    /// budget's own lines are not counted — they leave with it.</para>
    /// </summary>
    /// <exception cref="InvalidOperationException">Another budget is filed under this one.</exception>
    public static void EnsureBudgetDeletable(Company company, Budget budget)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(budget);

        var children = BudgetHierarchy.ChildrenOf(company, budget.Id);
        if (children.Count == 0) return;

        var head = children.Count == 1 ? "1 budget is filed under it" : $"{children.Count} budgets are filed under it";
        throw new InvalidOperationException(
            $"Cannot delete budget '{budget.Name}': {head} ({string.Join(", ", children.Select(c => c.Name))}). "
            + "Move or delete them first.");
    }

    /// <summary>
    /// <b>THE BILL-OF-MATERIALS DELETE GUARD</b> (census 3.9).
    ///
    /// <para>🔴 <b>THIS GUARD IS A DEFECT FIX, NOT A NEW RULE FOR A NEW VERB.</b> <c>BomService.DeleteBom</c> has
    /// existed since Phase 6 and, exactly like <c>LedgerService.Delete</c> before S4, <b>nothing in the
    /// application called it</b> — so the omission below has never been reachable. Wave 33 wires Alt+D onto the
    /// BOM master, and the very first keystroke would have made it reachable:
    /// <c>job_work_orders.fill_components_bom_id</c> is a real <c>REFERENCES bill_of_materials(id)</c> column
    /// (Schema.cs, v-current DDL) written from <c>Company.InventoryVouchers</c> — a collection of its OWN that
    /// knows nothing about whether the BOM survived. That is the <c>cheque_books</c> shape verbatim: under
    /// <c>PRAGMA foreign_keys = ON</c> plus this product's delete-all-and-reinsert save, deleting a BOM a job-work
    /// order was filled from raises <c>SQLITE_CONSTRAINT_FOREIGNKEY</c> on the NEXT save and on every save after
    /// it, with the row already gone from memory — <b>the open company can never be saved again.</b></para>
    ///
    /// <para><b>The line lines need no clause.</b> <c>bom_lines.bom_id</c> is written from
    /// <see cref="BillOfMaterials.Lines"/>, so a deleted BOM is simply not enumerated and no row is written.</para>
    ///
    /// <para><b>FIDELITY (R7).</b> <b>OURS, and recorded as ours.</b> No admissible source — vendor documentation,
    /// statutory or internal catalog — speaks to what deleting a BOM does to an order already filled from it, and
    /// no new vendor claim is made here. What is borrowed is this file's own established SHAPE: count, name the
    /// blocking records, state the consequence, name the remedy.</para>
    /// </summary>
    /// <exception cref="InvalidOperationException">A job-work order was filled from this BOM.</exception>
    public static void EnsureBomDeletable(Company company, BillOfMaterials bom)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(bom);

        // job_work_orders.fill_components_bom_id
        var orders = company.InventoryVouchers.Count(
            v => v.JobWorkOrder is { } o && o.FillComponentsBomId == bom.Id);

        if (orders > 0)
            throw new InvalidOperationException(
                $"Cannot delete BOM '{bom.Name}': "
                + $"{Count(orders, "job-work order was filled from it", "job-work orders were filled from it")}. "
                + "Each of those would be left pointing at a BOM that no longer exists, and the company could not "
                + "be saved again. Delete those orders first.");
    }

    /// <summary>
    /// <b>THE CURRENCY DELETE GUARD</b> (census 2.11). Three real foreign keys point at
    /// <c>currencies(id)</c> and <b>not one of them is written from the currency's own object graph</b>, so all
    /// three are counted here: a ledger denominated in it, a dated rate-of-exchange quote for it, and a posted
    /// entry line entered in it.
    ///
    /// <para>🔴 <b>THE POSTED-LINE CLAUSE IS THE ONE THAT MATTERS AND IT IS DELIBERATELY FIRST.</b> It is the
    /// attested master shape — <i>a master carrying transactions cannot be deleted</i> — and it is also the
    /// clause with a WRONG-FIGURE consequence rather than merely an unsavable one: a forex line's base
    /// <see cref="Money"/> is already exact, so a report would still foot, while the line's stated foreign
    /// amount and rate would name a currency that no longer exists.</para>
    ///
    /// <para><b>The BASE currency is refused outright and separately.</b> It is seeded on company create, every
    /// base-currency figure in the book is denominated in it, and <c>Company.AddCurrency</c> enforces exactly one
    /// — so removing it is not a delete with consequences, it is a book with no unit. The refusal says so rather
    /// than reporting a count.</para>
    ///
    /// <para><b>FIDELITY (R7). 🔴 PART VENDOR-ATTESTED, AND AN EARLIER DRAFT OF THIS COMMENT WAS WRONG TO CALL
    /// THE WHOLE RULE OURS.</b> The vendor's own page for this master says it in one sentence — <i>"You can delete
    /// a currency if it is not used in transactions or opening balance for ledgers"</i> — and gives the keystroke
    /// as <i>Alt+G (Go To) &gt; Alter Master &gt; Currency &gt; select the currency &gt; press Alt+D (Delete)</i>
    /// [help.tallysolutions.com/create-alter-or-delete-currencies/, read 2026-09-25]. So the transaction clause
    /// and the keystroke are ATTESTED, not extrapolated.</para>
    ///
    /// <para><b>Where we are deliberately WIDER than the attested rule, said plainly.</b> The vendor names
    /// <i>transactions</i> and <i>ledger opening balances</i>; the ledger clause below refuses <b>any</b> ledger
    /// carrying <c>currency_id</c>, opening balance or not, because in this product that column is what makes the
    /// row savable at all and a ledger left pointing at a deleted currency is the unsavable-company shape. The
    /// <b>base-currency</b> refusal and the <b>rate-of-exchange</b> clause are OURS and vendor-silent (the page
    /// treats the base currency through a separate change-base-currency procedure instead), as is every string
    /// here. <b>No vendor citation is made or implied for those three.</b></para>
    /// </summary>
    /// <exception cref="InvalidOperationException">The currency is the base, or something still names it.</exception>
    public static void EnsureCurrencyDeletable(Company company, Currency currency)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(currency);

        // 🔴 THE FORMAL NAME LEADS AND THE SYMBOL IS THE PARENTHETICAL, AND THAT IS NOT COSMETIC.
        // A symbol is NOT unique: USD, CAD, AUD, SGD and HKD are all "$". A refusal — or a confirmation — built
        // on the symbol alone would name a different row than the one the operator highlighted, on the one verb
        // in this product that cannot be undone. This is the same string shape CurrencyListRow.MasterName uses,
        // deliberately, so the question and the refusal identify the same master. A test in
        // MasterVerbsW33DeletionGuardTests caught the symbol-only first cut of this file.
        var what = $"currency '{currency.FormalName} ({currency.Symbol})'";

        if (currency.IsBaseCurrency)
            throw new InvalidOperationException(
                $"Cannot delete {what}: it is the company's base currency. "
                + "Every figure in the book is denominated in it, so it cannot be removed at all.");

        // entry_lines.forex_currency_id — the attested "master carrying transactions" clause.
        var lines = company.Vouchers.Sum(
            v => v.Lines.Count(l => l.Forex is { } f && f.CurrencyId == currency.Id));
        if (lines > 0)
            throw new InvalidOperationException(
                $"Cannot delete {what}: "
                + $"{Count(lines, "posted entry line is entered in it", "posted entry lines are entered in it")}. "
                + "Delete those transactions first, and then you can delete the currency.");

        var referenceParts = new List<string>();
        // ledgers.currency_id
        AddPart(referenceParts, company.Ledgers.Count(l => l.CurrencyId == currency.Id),
                "ledger denominated in it", "ledgers denominated in it");
        // exchange_rates.currency_id
        AddPart(referenceParts, company.ExchangeRates.Count(r => r.CurrencyId == currency.Id),
                "rate-of-exchange quote", "rate-of-exchange quotes");

        ThrowIfNamed(referenceParts, what);
    }

    // ==================================================================== helpers

    /// <summary>Appends "1 batch" / "3 batches" to <paramref name="parts"/> when the count is non-zero. One place,
    /// so a category cannot be added to the count and forgotten in the breakdown.</summary>
    private static void AddPart(List<string> parts, int n, string singular, string plural)
    {
        if (n > 0) parts.Add(Count(n, singular, plural));
    }

    /// <summary>
    /// The shared SECOND refusal for every master kind: the master is not carrying transactions, but other masters
    /// and settings still NAME it by a foreign key. Deliberately worded away from the attested transaction refusal
    /// so the two are never mistaken for each other, and it names the remedy that actually exists — go to the
    /// master that names it.
    /// </summary>
    private static void ThrowIfNamed(List<string> parts, string what)
    {
        if (parts.Count == 0) return;

        var total = parts.Count == 1 ? "1 other master or setting names it" : "Other masters and settings name it";
        throw new InvalidOperationException(
            $"Cannot delete {what}: {total} ({string.Join(", ", parts)}). "
            + "Each of those would be left pointing at a master that no longer exists, and the company could not "
            + "be saved again. Change them first.");
    }

    /// <summary>"Sales No. 3 dated 10-Jun-2024" — the operator-facing identity of a voucher, so a refusal names
    /// the same document the report row shows. The NUMBER is the half that tells the operator WHICH document, and
    /// the delete prompt is built from this same string, so both are asserted in the test suite.</summary>
    private static string DescribeVoucher(Company company, Voucher voucher)
    {
        var typeName = company.FindVoucherType(voucher.TypeId)?.Name ?? "Voucher";
        var number = company.FormatVoucherNumber(voucher);
        var numberPart = string.IsNullOrWhiteSpace(number) ? string.Empty : $" No. {number}";
        return $"{typeName}{numberPart} dated {voucher.Date:dd-MMM-yyyy}";
    }

    /// <summary>"1 e-invoice record" / "2 e-invoice records". Spelled both ways rather than concatenating an
    /// "(s)", because a refusal an operator reads under pressure should not say "1 documents".</summary>
    private static string Count(int n, string singular, string plural) => n == 1 ? $"1 {singular}" : $"{n} {plural}";
}
