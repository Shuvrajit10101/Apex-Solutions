using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Reports;
using Apex.Ledger.Services;
using Apex.Desktop.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using DomainLedger = Apex.Ledger.Domain.Ledger;

namespace Apex.Desktop.ViewModels;

/// <summary>
/// The reusable voucher-entry screen — one view model for Contra (F4), Payment (F5),
/// Receipt (F6), Journal (F7), Sales (F8) and Purchase (F9). It owns the header (voucher-type
/// name, auto voucher number, date), a grid of Dr/Cr particulars lines, a live balance indicator
/// (Σ Dr vs Σ Cr — accept is blocked while unbalanced), and a narration field.
///
/// <para>MVVM boundary: this class references the engine (<see cref="LedgerService"/>) and the
/// persistence via <see cref="CompanyStorage"/>, but no Avalonia/UI types — so it is unit-testable
/// headlessly. On <see cref="Accept"/> it builds a <see cref="Voucher"/>, posts it through
/// <see cref="LedgerService.Post"/> (which rejects an unbalanced/invalid voucher), then persists the
/// whole company aggregate to its <c>.db</c> via <see cref="CompanyStorage.Save"/>.</para>
/// </summary>
public sealed partial class VoucherEntryViewModel : ViewModelBase, ISetsWorkingDate
{

    /// <summary>
    /// WI-5 (4c): the working-date field <b>F2</b> targets on this screen — the voucher date. Assigning routes
    /// through the one shared day-first parser and echoes the canonical spelling.
    /// </summary>
    public string WorkingDateText
    {
        get => DateText;
        set => DateText = value;
    }

    private readonly Company _company;
    private VoucherType _type;   // not readonly: a memo's conversion changes it (SetMemorandumConvertTarget, T2-215)
    private readonly LedgerService _service;
    private readonly GstService _gst;
    private readonly CompanyStorage _storage;
    private readonly Action _onSaved;
    private readonly Action _onCancelled;

    /// <summary>The voucher type this screen is entering (Payment, Receipt, …).</summary>
    public VoucherType Type => _type;

    /// <summary>
    /// 🔴 <b>Census 5.11 — the behaviour reader for <i>Provide narration for each ledger in voucher</i></b>, a flag
    /// stored since v53 that nothing read. When on, every Dr/Cr line offers its own narration field
    /// (<see cref="VoucherLineViewModel.LineNarration"/>), persisted per line on <c>entry_lines.narration</c> (v68).
    /// help.tallysolutions.com/voucher-types-tally/ (Set up transaction options), by content 2026-10-25:
    /// <i>"Enable Provide narration for each ledger in voucher to add narration for individual ledgers"</i>.
    /// </summary>
    public bool IsLineNarrationEnabled => _type.ProvideNarrationForEachLedger;

    /// <summary>
    /// 🔴 <b>Census 5.11, wave 8 (IV-235) — the per-ledger narration on the INVOICE header's ledgers.</b> The vendor
    /// names the invoice modes (help.tallysolutions.com/voucher-types-tally/, by content 2026-10-26: <i>"… to add
    /// narration for individual ledgers based on the voucher mode, such as Accounting/Item Invoice or As
    /// Voucher"</i>). An item invoice's KEYED ledgers are the party, the Sales/Purchases value ledger and each
    /// additional-cost row; this is the party leg's narration (both invoice modes) and
    /// <see cref="ValueLineNarration"/> the value leg's (item invoice only). Engine-derived legs (GST, TCS) take
    /// none — the alteration guard refuses rather than drops one an import put there (IV-199).
    /// </summary>
    [ObservableProperty] private string _partyLineNarration = string.Empty;

    /// <summary>The item invoice's value (Sales/Purchases) leg narration — see <see cref="PartyLineNarration"/>.</summary>
    [ObservableProperty] private string _valueLineNarration = string.Empty;

    /// <summary>True once an alteration has loaded a posted invoice-leg narration into a header/cost field — the
    /// field then stays visible even if the type's flag was switched off since, so text the operator cannot see is
    /// never silently kept or dropped (the IV-196 rule, extended to the invoice legs).</summary>
    private bool _invoiceLegNarrationLoaded;

    /// <summary>Whether the invoice header shows its per-ledger narration row (party; value leg nested under
    /// <c>ShowStockLedgerPicker</c> in the view).</summary>
    public bool ShowInvoiceLineNarration =>
        (IsItemInvoice || IsAccountingInvoice) && (IsLineNarrationEnabled || _invoiceLegNarrationLoaded);

    private bool InvoiceLegNarrationFieldsOn => IsLineNarrationEnabled || _invoiceLegNarrationLoaded;

    private static string? NormaliseLegNarration(string? text) =>
        string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    /// <summary>
    /// w8 fix (review ec LOW-2): the header narration this mode would DROP, named for the operator, or <c>null</c>.
    /// Accounting Invoice posts the party narration but has no single value leg; As Voucher reads neither field.
    /// Both fields are hidden in those modes, so the way out is Ctrl+H back to Item Invoice.
    /// </summary>
    private string? HeaderNarrationOrphanedByModeError()
    {
        if (IsItemInvoice) return null;
        string? caption = null;
        string? text = null;
        if (NormaliseLegNarration(ValueLineNarration) is { } value)
        {
            caption = StockLedgerCaption;
            text = value;
        }
        else if (!IsAccountingInvoice && NormaliseLegNarration(PartyLineNarration) is { } party)
        {
            caption = "Party A/c name";
            text = party;
        }
        if (text is null) return null;
        var mode = IsAccountingInvoice ? "Accounting Invoice" : "As Voucher";
        return $"The {caption} narration (\"{text}\") was typed in Item Invoice mode and {mode} mode has no field "
             + "for it, so it would be lost. Press Ctrl+H to return to Item Invoice, then post it there or clear it.";
    }

    /// <summary>Voucher-type display name for the header, e.g. "Payment".</summary>
    public string TypeName => _type.Name;

    /// <summary>The company's ledgers each line's picker chooses from.</summary>
    public IReadOnlyList<DomainLedger> Ledgers { get; }

    /// <summary>The editable Dr/Cr particulars lines.</summary>
    public ObservableCollection<VoucherLineViewModel> Lines { get; } = new();

    // =============================================================== item-invoice mode (catalog §10; slice 3.4c)

    /// <summary>
    /// The natures that can be entered "as invoice" (item-invoice mode) — <b>Purchase, Sales, Credit Note and
    /// Debit Note</b>, read from the single home <see cref="VoucherEffects.CanCarryItemInvoiceLines"/>. For every
    /// other voucher type item-invoice mode is unavailable (Ctrl+H's Change Mode cycle does not offer it and the
    /// inventory panel never shows), so those screens behave exactly as before.
    ///
    /// <para>🔴 <b>Census 4.7/4.8, defect T0-10 — the two notes were added here and this is the door.</b> The
    /// vendor records a sales return as a Credit Note in Item Invoice mode (Ctrl+H) carrying the stock item,
    /// quantity and rate, and a purchase return the same way on a Debit Note
    /// (help.tallysolutions.com, "How to Record a Sales Return Using Credit Note Under GST in TallyPrime" and
    /// "How to Record Purchase Returns under GST"). Before this, a return moved money and <b>no stock</b>, so
    /// closing stock was wrong by every return the business made.</para>
    ///
    /// <para><b>What did NOT widen with it.</b> Price levels, TCS collection, Additional Cost of Purchase, the
    /// Supplier-Invoice/Reference capture and the Tracking Number column all test the strict Purchase or Sales
    /// base type of their own, deliberately: they belong to raising a bill, not to reversing one. See
    /// <see cref="ShowItemTrackingNumber"/>, which states the double-billing hazard in its own words.</para>
    /// </summary>
    public bool CanBeItemInvoice => VoucherEffects.CanCarryItemInvoiceLines(_type.BaseType);

    /// <summary>
    /// True on the <b>purchase side</b> of the books — a Purchase or a Debit Note (a purchase return). Decides
    /// which accounting family the derived stock leg is drawn from (Purchase Accounts / Stock-in-Hand versus Sales
    /// Accounts) and which GST head the tax legs touch (Input versus Output). <b>Not</b> the same question as
    /// <see cref="IsPurchaseInvoice"/>, which stays strict for the purchase-invoice-only features.
    /// </summary>
    public bool IsPurchaseSideInvoice => VoucherEffects.IsPurchaseSideInvoice(_type.BaseType);

    /// <summary>
    /// True for a Credit or Debit Note — a document that REVERSES an earlier one. Every derived leg (party, stock
    /// and tax alike) is posted on the opposite side from the invoice it mirrors, and the stock moves the opposite
    /// way. See <see cref="ItemInvoiceStockDirection"/>.
    /// </summary>
    public bool IsReturnNote => VoucherEffects.IsReturnNote(_type.BaseType);

    /// <summary>
    /// 🔴 Which way this voucher's item lines move stock — the ONE home
    /// (<see cref="VoucherEffects.ItemInvoiceStockDirection"/>), never a local <c>IsPurchaseInvoice ? … : …</c>.
    /// A two-way test on a four-way fact stamped a sales return OUTWARD, which would have taken the returned goods
    /// off the shelf a second time and doubled the very error T0-10 is about.
    ///
    /// <para>🔴 <b>TOTAL ON PURPOSE.</b> <see cref="BuildDerivedSummary"/> and the side properties below are
    /// evaluated on EVERY voucher screen, carrier or not — a Journal and a Reversing Journal reach them while the
    /// preview line is being composed. The domain function throws on a non-carrier (correctly: nobody should ask
    /// it which way a Journal moves stock), so the non-carrier case is answered HERE, with the exact value the
    /// superseded <c>IsPurchaseInvoice ? Inward : Outward</c> expression returned for those types. That keeps
    /// every non-carrier screen byte-identical (ER-13); it is not a second opinion about the carriers, which are
    /// still answered by the one home alone.</para>
    /// </summary>
    private StockDirection ItemInvoiceStockDirection =>
        CanBeItemInvoice
            ? VoucherEffects.ItemInvoiceStockDirection(_type.BaseType)
            : StockDirection.Outward;

    /// <summary>The side the derived <b>stock/value</b> leg is posted on: goods IN are backed by a debit, goods
    /// OUT by a credit. The party leg is always the opposite (<see cref="ItemInvoicePartySide"/>). One rule that
    /// stays true for all four carriers, and the same one <c>VoucherValidator.EnsureItemInvoiceValid</c> applies,
    /// so the screen can never derive a leg the engine then rejects.</summary>
    private DrCr ItemInvoiceValueSide =>
        ItemInvoiceStockDirection == StockDirection.Inward ? DrCr.Debit : DrCr.Credit;

    /// <summary>The side the derived <b>party</b> leg is posted on — always the opposite of
    /// <see cref="ItemInvoiceValueSide"/>.</summary>
    private DrCr ItemInvoicePartySide =>
        ItemInvoiceValueSide == DrCr.Debit ? DrCr.Credit : DrCr.Debit;

    /// <summary>
    /// True for a <b>Sales or Purchase</b> voucher — the accounting-(service)-invoice mode (G-7; SG p.80 names its
    /// two use cases: service purchases and fixed-asset purchases).
    /// <para><b>History, kept because it is the reason this predicate is dangerous to touch.</b> The purchase arm was
    /// written, then gated off, because shipping it silently BROKE MONEY: <c>TdsPossible</c> and
    /// <c>DetectTdsShape</c> read the plain <c>Lines</c> collection, which is EMPTY in accounting mode, so a
    /// professional-fee purchase posted <c>Cr Consultant 1,18,000 / Dr Professional Fees 1,00,000 / Dr Input CGST
    /// 9,000 / Dr Input SGST 9,000</c> with <b>no §194J TDS carve-out at all</b> (and RCM mis-evaluated the same
    /// way). The stated precondition for flipping this predicate was "wire TDS/RCM to the Particulars lines first".
    /// That is now done — see <see cref="DetectAccountingTdsShape"/>, <see cref="DetectAccountingRcmShape"/>,
    /// <see cref="AssessableExGst"/>'s accounting branch, and the carve-out/RCM application in
    /// <see cref="AcceptAccountingInvoice"/>. <c>PurchaseAccountingInvoiceTdsTests</c> is the regression guard: it
    /// proves §194J still fires, still rounds to the rupee, still records a below-threshold assessment, and still
    /// declines on the sentinel. <b>Do not widen this predicate further without the equivalent proof.</b></para>
    /// </summary>
    public bool CanBeAccountingInvoice =>
        _type.BaseType is VoucherBaseType.Sales or VoucherBaseType.Purchase;

    /// <summary>
    /// The per-voucher <b>entry mode</b> (catalog §10; Tally "Change Mode", Ctrl+H) — the single source of truth for
    /// which grid/render the screen shows: the classic Dr/Cr grid (<see cref="VoucherEntryMode.AsVoucher"/>), the
    /// cash/bank <see cref="VoucherEntryMode.SingleEntry"/> re-render of those same lines, the stock-item Item Invoice
    /// (<see cref="VoucherEntryMode.ItemInvoice"/>, Ctrl+H), or the service/accounting-ledger Accounting Invoice
    /// (<see cref="VoucherEntryMode.AccountingInvoice"/>). All post ordinary balanced <c>Voucher</c> legs; the mode
    /// is transient screen state, never persisted (inferred downstream from the posted legs — see the print/GSTR-1 paths).
    ///
    /// <para><b>This field initialiser is NOT the opening mode.</b> It is only the resting value the object holds
    /// before the constructor runs. The mode a screen actually OPENS in is seeded per voucher type — see
    /// <see cref="SeedOpeningMode"/> — because Payment, Receipt and Contra open in Single Entry.</para>
    /// </summary>
    [ObservableProperty] private VoucherEntryMode _mode = VoucherEntryMode.AsVoucher;

    /// <summary>
    /// Seeds the mode the screen OPENS in, per voucher type: <see cref="VoucherEntryMode.SingleEntry"/> on the three
    /// cash/bank vouchers (<see cref="CanBeSingleEntry"/> — Contra F4, Payment F5, Receipt F6),
    /// <see cref="VoucherEntryMode.AsVoucher"/> on the other twenty.
    ///
    /// <para><b>The evidence is inference from absence, so here is its exact shape.</b> Three separate walkthroughs in
    /// <c>703679456-TALLY-PRIME-WITH-GST-Notes-PDF.pdf</c> (<c>pdftotext -layout</c>) reach the Dr/Cr screen by turning
    /// the single-entry setting <b>off</b>, and each then keys Cr and Dr fields — i.e. Double Entry:
    /// <list type="bullet">
    ///   <item>line 334 — "Use single entry mode for payment/receipt/contra vouchers? <b>NO</b>", followed at line 337
    ///     onward by "In Credit field …", "In Debit field …";</item>
    ///   <item>line 1634 — "Press F12 &amp; Activate Use Single Entry Mode for Pymt/Rcpt/Contra <b>set to No</b>",
    ///     followed by "In the Cr field select …";</item>
    ///   <item>line 1965 — "In F12: Configure 'Use single entry mode for pymt/Rect/Contra?' <b>set to No</b>",
    ///     followed by "In Dr. field …".</item>
    /// </list>
    /// An instruction to turn a setting off is only meaningful if the shipped state is on. Layout corroboration:
    /// <c>664311548-Tally-Prime-Book.pdf</c> pp.26-27, 29, 31-32; <c>696054070-TALLY-PRIME-STUDY-GUIDE.pdf</c> p.76.</para>
    ///
    /// <para><b>The one apparent counter-example, recorded rather than buried.</b> GSTN line 330 reads "4. Select
    /// single entry mode for payment/receipt/contra vouchers", which in isolation looks like an instruction to switch
    /// Single Entry ON. It is not: it names the setting being navigated to (steps 3-6 are a list of settings to visit),
    /// and line 334 — four lines later, in the same numbered walkthrough — supplies its value, <b>NO</b>. Steps 7-12 of
    /// that same walkthrough then key Credit and Debit fields. Reading line 330 as "turn it on" contradicts the twelve
    /// steps beneath it. So the claim is not that the string never appears affirmatively; it is that <b>no walkthrough
    /// in the corpus ever ends up in Single Entry by switching it on</b> — every one that mentions the setting is
    /// switching it off.</para>
    ///
    /// <para><b>Residual uncertainty.</b> The corpus reaches Double Entry through an F12 flag, which is the ERP-9-era
    /// control. That evidence establishes the <b>shipped state</b>, not which control changes it. We therefore seed the
    /// state and leave Ctrl+H ("Change Voucher Mode", cited at GSTN line 328) as the way out; no F12 flag is invented,
    /// and nothing here is persisted. Adding that F12 toggle later is a separate additive change — it would alter which
    /// control reaches Double Entry, never which state the screen opens in.</para>
    ///
    /// <para><b>Assigns through the generated property, not the backing field.</b> The field-assignment form trips
    /// analyzer MVVMTK0034, and more importantly it would skip <c>OnModeChanged</c> — whose
    /// <see cref="SyncSingleEntrySides"/> call is what stamps the documented Dr/Cr polarity onto the starter lines.
    /// Must therefore be called AFTER the two starter lines exist, or there is nothing to stamp.</para>
    /// </summary>
    private void SeedOpeningMode()
    {
        if (CanBeSingleEntry) Mode = VoucherEntryMode.SingleEntry;
    }

    /// <summary>
    /// Ctrl+H — whether this Purchase/Sales voucher is being entered <b>as an item invoice</b> (catalog §10):
    /// the user enters a party + inventory lines (Stock Item / Godown / Qty / Rate / Batch) and the VM
    /// auto-derives the two balancing accounting legs, so the pairing invariant always holds without any
    /// hand-balancing. When off, the plain Dr/Cr grid is used and the voucher behaves exactly as before.
    /// Only ever true when <see cref="CanBeItemInvoice"/>. Now a <b>derived alias</b> of <see cref="Mode"/> so every
    /// existing binding, test and code path is unchanged; the source of truth is <see cref="Mode"/>.
    /// </summary>
    public bool IsItemInvoice => Mode == VoucherEntryMode.ItemInvoice;

    /// <summary>
    /// Whether this Purchase/Sales voucher is being entered <b>as an accounting (service) invoice</b>: the user enters
    /// a party + service-income <b>ledger</b> lines under Particulars (no stock item) and the VM resolves auto SAC-based
    /// GST from each ledger's GST block, splitting CGST/SGST (intra) vs IGST (inter). No stock/godown/valuation is ever
    /// entered (<c>HasInventoryLines</c> stays false). Only ever true when <see cref="CanBeAccountingInvoice"/>.
    /// <para>The <see cref="CanBeAccountingInvoice"/> conjunct is the <b>whole</b> deferral gate, deliberately placed
    /// here rather than only in <see cref="ChangeMode"/>: every downstream consumer (the Accept routing, the
    /// Recalculate routing, the GST gate, the grid gates) reads THIS property, so even forcing <see cref="Mode"/>
    /// directly cannot arm the deferred purchase path.</para>
    /// </summary>
    public bool IsAccountingInvoice => Mode == VoucherEntryMode.AccountingInvoice && CanBeAccountingInvoice;

    /// <summary>Whether this voucher is in the classic Dr/Cr "As Voucher" mode — the default, and the plain-grid gate.
    /// Defined as the COMPLEMENT of the two invoice modes (not <c>Mode == AsVoucher</c>) so the three gates stay a
    /// total, mutually-exclusive partition: a Purchase forced to <c>Mode == AccountingInvoice</c> renders — and posts
    /// as — the plain Dr/Cr voucher rather than showing no grid at all.</summary>
    public bool IsAsVoucherMode => !IsItemInvoice && !IsAccountingInvoice;

    /// <summary>
    /// Whether the classic <b>Dr/Cr grid</b> is the visible render. Single Entry (G-6) is a re-render of the SAME
    /// lines, so it deliberately leaves <see cref="IsAsVoucherMode"/> true — that is what keeps Accept routing to the
    /// unchanged plain-grid posting path — and only swaps which grid is on screen. Without this split gate the two
    /// grids would render on top of each other.
    /// </summary>
    public bool ShowPlainDrCrGrid => IsAsVoucherMode && !IsSingleEntry;

    /// <summary>Whether the invoice overlay (party header + line grid + GST band) is shown — true in Item OR
    /// Accounting mode; the plain Dr/Cr grid shows in its complement (<see cref="IsAsVoucherMode"/>).</summary>
    public bool ShowInvoiceOverlay => !IsAsVoucherMode;

    /// <summary>The caption of the shared running-total figure beside the derived Dr/Cr summary. Mode-aware: an
    /// accounting (service) invoice has no items, so reading "Items Total" on it was simply wrong.</summary>
    public string LineTotalCaption => IsAccountingInvoice ? "Services Total ₹ " : "Items Total ₹ ";

    /// <summary>True for a Purchase item-invoice (stock inward; party = supplier; Dr Purchases / Cr Supplier).</summary>
    public bool IsPurchaseInvoice => _type.BaseType == VoucherBaseType.Purchase;

    /// <summary>The party-field caption for the current nature — "Supplier" on the purchase side (Purchase and the
    /// Debit Note that returns goods to that same supplier), "Customer" on the sales side (Sales and the Credit
    /// Note that takes goods back from that same customer). Census 4.7/4.8.</summary>
    public string PartyCaption => IsPurchaseSideInvoice ? "Supplier" : "Customer";

    /// <summary>The accounting-leg caption for the derived-summary line. On a return note the leg is the RETURNS
    /// side of the same family — the operator picks a "Purchase Returns" (under Purchase Accounts) or "Sales
    /// Returns" (under Sales Accounts) ledger, so the caption names the family, not the document.</summary>
    /// <para>T2-165 (wave 11): an outward §34 debit note revises our own SALE, so its leg is captioned "Sales", the
    /// family the vendor's steps select ("Select the Sales ledger.", help.tallysolutions.com/increase-in-sale-value/).</para>
    public string StockLedgerCaption => IsOutwardSection34DebitNote
        ? "Sales"
        : IsPurchaseSideInvoice
        ? (IsReturnNote ? "Purchase Returns" : "Purchases")
        : (IsReturnNote ? "Sales Returns" : "Sales");

    /// <summary>The stock items the item-invoice line pickers choose from.</summary>
    public IReadOnlyList<StockItem> StockItems { get; }

    /// <summary>The godowns the item-invoice line pickers choose from.</summary>
    public IReadOnlyList<Godown> Godowns { get; }

    /// <summary>The party (supplier/customer) choices — "(none)" first, then every ledger.</summary>
    public ObservableCollection<PartyOption> Parties { get; } = new();

    /// <summary>The chosen party (supplier for a Purchase, customer for a Sales); null ⇒ not yet picked.</summary>
    [ObservableProperty] private PartyOption? _selectedParty;

    /// <summary>The Purchases-/Sales-accounts ledger the value leg posts to (auto-defaulted, user-overridable).</summary>
    public ObservableCollection<DomainLedger> StockLedgers { get; } = new();

    /// <summary>The chosen Purchases (for Purchase) / Sales (for Sales) accounting ledger the value leg posts to.</summary>
    [ObservableProperty] private DomainLedger? _selectedStockLedger;

    /// <summary>The editable item-invoice inventory lines (Stock Item / Godown / Qty / Rate / Batch).</summary>
    public ObservableCollection<InventoryVoucherLineViewModel> InventoryLines { get; } = new();

    // ============================================ Bill-wise Details on the INVOICE modes (G-1; SG pp.79–82)

    /// <summary>
    /// The <b>Bill-wise Details</b> allocation rows for the party leg of an invoice-mode voucher (G-1).
    ///
    /// <para><b>Why this exists separately from <see cref="VoucherLineViewModel.BillAllocations"/>.</b> The plain
    /// Dr/Cr grid hangs allocations off the <i>line</i>, because the party there IS a line. In the two invoice modes
    /// there is no party line to hang them from — the party leg is <b>derived</b> at Accept from the running total —
    /// so the allocations belong to the SCREEN and reconcile against <see cref="InvoicePartyTotal"/>.</para>
    ///
    /// <para><b>The gap this closes.</b> Both invoice Accept paths previously built the party <c>EntryLine</c> with
    /// no allocations at all, while <c>Outstandings</c> only counts lines that HAVE them — so a company invoicing
    /// normally had an empty Receivables report, empty ageing, no overdue tracking and nothing to settle against,
    /// with no error and no warning. The corpus puts the sub-screen squarely on both modes: SG p.79 step 7 (Purchase
    /// Item Invoice), p.80 step 6 (Purchase Accounting Invoice), p.81 step 6 (Sales Item Invoice), p.82 step 5
    /// (Sales Accounting Invoice).</para>
    /// </summary>
    public ObservableCollection<BillAllocationRowViewModel> InvoiceBillAllocations { get; } = new();

    /// <summary>
    /// The amount the invoice bill split must foot to — the <b>party total</b> (taxable + additional cost + GST +
    /// cess + TCS), i.e. exactly what the derived party leg will carry. Restamped by each mode's recalc, so the
    /// running split summary tracks the invoice as it is typed.
    /// </summary>
    [ObservableProperty] private decimal _invoicePartyTotal;

    /// <summary>The running "Allocated X of Y" summary for the invoice bill-wise panel.</summary>
    [ObservableProperty] private string _invoiceBillSummary = string.Empty;

    /// <summary>
    /// The <b>four-layer gate</b> for the invoice Bill-wise panel, per the spec's four-layer config model — a field
    /// appears only when every layer permits it:
    /// <list type="number">
    ///   <item><b>F11 capability</b> — no company-level "Enable Bill-wise entry" flag exists on
    ///     <see cref="Company"/> yet (spec C-04: layers 1 and 3 are collapsed in this codebase), so this layer is
    ///     permissive. Adding it is schema work and is deliberately NOT done here.</item>
    ///   <item><b>F12 on the ledger master</b> — no layer-2 concept exists anywhere in this codebase (spec §1.1),
    ///     so this layer is permissive too.</item>
    ///   <item><b>The master's own field value</b> — <see cref="Ledger.MaintainBillByBill"/> on the SELECTED PARTY.
    ///     This is the operative gate and is enforced here.</item>
    ///   <item><b>F12 on the voucher screen</b> — <see cref="UseDefaultBillWiseAllocation"/> (spec C-41, "Use
    ///     default Bill-wise details for Bill Allocation"): Yes (the SHIPPED default) ⇒ the screen does NOT appear
    ///     and the allocation is derived silently. This layer governs <b>visibility only</b> — see
    ///     <see cref="InvoiceBillWiseApplies"/>.</item>
    /// </list>
    /// Plus the structural precondition that we are actually in an invoice mode (the plain grid keeps its own
    /// per-line panel).
    /// </summary>
    /// <para>🔴 <b>THE SECOND DISJUNCT IS More Details (census 14.4)</b> — layer 4 is satisfied either by the
    /// operator turning the screen option OFF <i>or</i> by Ctrl+I asking for this field group on THIS voucher
    /// alone. See <see cref="MoreDetailsBillWiseRequested"/> for why that is a separate flag and not a write to
    /// the option.</para>
    /// </summary>
    public bool ShowInvoiceBillWise =>
        InvoiceBillWiseApplies && (!UseDefaultBillWiseAllocation || MoreDetailsBillWiseRequested);

    /// <summary>
    /// 🔴 <b>Ctrl+I "More Details" asked for the Bill-wise screen ON THIS VOUCHER ONLY</b> (census 14.4).
    ///
    /// <para><b>Fidelity (Ruling 14 tier 1).</b> help.tallysolutions.com documents Ctrl+I as "To add more details
    /// to a master or voucher <b>for the current instance</b>", and on the banking pages spells out the
    /// defining half verbatim: <i>"press Ctrl+I (More Details) to enter any of the values <b>without activating
    /// the options in F12 (Configure)</b>."</i></para>
    ///
    /// <para>That bolded half is the whole reason this is a SECOND flag rather than More Details simply setting
    /// <see cref="UseDefaultBillWiseAllocation"/> to false: <b>More Details must not WRITE the option.</b>
    /// Everything that reads the knob — the checkbox the operator is looking at, the first disjunct of
    /// <see cref="ShowInvoiceBillWise"/>, and the refusal message that tells them to "Clear 'Use default
    /// Bill-wise details for Bill Allocation' to review the split" — must still see the setting they chose.
    /// <see cref="MoreDetailsViewModel"/> is this flag's only writer, and a test asserts the knob is unchanged
    /// across a reveal.</para>
    ///
    /// <para>🔴 <b>WHAT THIS DOES NOT MEAN IN THIS BUILD, stated so the comment is not read as more than it
    /// is.</b> The vendor's "for the current instance" implies the NEXT voucher is unaffected. That is true
    /// here — but <b>trivially</b>, and not because of this flag: <c>MainWindowViewModel.OpenVoucher</c>
    /// constructs a FRESH <see cref="VoucherEntryViewModel"/> per voucher, so
    /// <see cref="UseDefaultBillWiseAllocation"/> is itself per-entry-screen state and re-defaults on the next
    /// voucher too. This codebase has no persistent screen-option store for either to outlive. The real,
    /// observable difference the separate flag buys is the one above — the option is not rewritten under the
    /// operator — and a later slice that DOES make screen options persist must keep it that way.</para>
    /// </summary>
    [ObservableProperty] private bool _moreDetailsBillWiseRequested;

    partial void OnMoreDetailsBillWiseRequestedChanged(bool value)
    {
        // Revealing the panel must also SEED it, exactly as turning the option off does — otherwise More Details
        // opens an empty allocation grid on a voucher whose party leg already carries a derived allocation, and
        // the operator would be looking at a blank where a filled bill reference belongs. Recalculate() is the
        // same path OnUseDefaultBillWiseAllocationChanged relies on for that seeding.
        OnPropertyChanged(nameof(ShowInvoiceBillWise));
        Recalculate();
    }

    /// <summary>
    /// Whether bill-wise allocation <b>applies</b> to this invoice at all — the structural precondition (an invoice
    /// mode) plus the operative master gate (<see cref="Ledger.MaintainBillByBill"/> on the selected party).
    ///
    /// <para><b>Why this is separate from <see cref="ShowInvoiceBillWise"/>.</b> The allocation and the SUB-SCREEN are
    /// different things. TallyPrime's default bill allocation posts a real bill-wise allocation while showing the
    /// operator nothing: with "Use default Bill-wise details for Bill Allocation" set to Yes, "you will not see any
    /// difference in the voucher … On saving the sales transaction, the bill gets linked to the party as default bill
    /// allocation. The voucher number appears as the bill reference" (official TallyPrime, <i>How to Manage
    /// Outstanding Receivables in TallyPrime</i> → Change Bill Allocation). So THIS property gates the allocation —
    /// seeding, validation and posting — and <see cref="UseDefaultBillWiseAllocation"/> gates only whether the
    /// operator gets to see and edit it. One seeding path serves both, which is why the revealed panel opens
    /// pre-filled rather than blank.</para>
    /// </summary>
    public bool InvoiceBillWiseApplies =>
        ShowInvoiceOverlay
        && SelectedParty?.Ledger is { MaintainBillByBill: true };

    /// <summary>
    /// Voucher-screen F12 "Use default Bill-wise details for Bill Allocation" (spec C-41) — Yes ⇒ the allocation is
    /// derived automatically and the Bill-wise screen never appears; No ⇒ the screen appears, pre-filled with that
    /// same derivation, for the operator to change.
    ///
    /// <para><b>Default Yes, because that is what TallyPrime ships.</b> Official TallyPrime (Change Bill Allocation):
    /// with it Yes "you will not see any difference in the voucher"; set it to No and "you can select the bill
    /// references in the Bill-wise Details screen". The corpus shows the same default from the other side —
    /// <c>719244897-Tally-Book.pdf</c> p.81 has the author explicitly set "F12: Use default bill-wise details for bill
    /// allocation — No" precisely IN ORDER to make the sub-screen appear for teaching. This flag previously defaulted
    /// to No with a comment claiming that matched TallyPrime; it was backwards, and the symptom was an extra column
    /// demanding a bill reference that TallyPrime fills in silently.</para>
    ///
    /// <para>Transient screen state, never persisted. Switching it back ON abandons any hand-made split and returns
    /// to the single derived allocation — "default" means default.</para>
    /// </summary>
    [ObservableProperty] private bool _useDefaultBillWiseAllocation = true;

    partial void OnUseDefaultBillWiseAllocationChanged(bool value)
    {
        // Back to the DEFAULT allocation ⇒ discard whatever the operator built by hand, so the hidden state is always
        // the derived one. Leaving a stale multi-row split behind would post a split the operator can no longer see.
        if (value)
        {
            _invoiceBillDirty = false;
            InvoiceBillAllocations.Clear();
            _autoBillName = string.Empty;
            _autoBillDueDateText = string.Empty;
        }
        OnPropertyChanged(nameof(ShowInvoiceBillWise));
        Recalculate();
    }

    /// <summary>Σ of the invoice allocation row magnitudes.</summary>
    public decimal InvoiceBillAllocatedTotal
    {
        get
        {
            var sum = 0m;
            foreach (var a in InvoiceBillAllocations) sum += a.ParsedAmount;
            return sum;
        }
    }

    /// <summary>
    /// True when the invoice bill split is valid: bill-wise does not apply (no constraint), or every touched row is
    /// complete and the complete rows sum EXACTLY to <see cref="InvoicePartyTotal"/> — the same exact-sum rule the
    /// plain grid and <c>VoucherValidator</c> already enforce (spec C-28, SG p.92).
    ///
    /// <para>The gate is deliberately keyed on <see cref="InvoiceBillWiseApplies"/>, not on panel visibility, so the
    /// DEFAULT (hidden) allocation is held to the identical exact-sum rule. It is exact by construction there — the
    /// row is stamped from the party total the Accept path just computed — but a silent path is exactly the kind that
    /// must not be exempt from the invariant that stops a mis-footed allocation posting.</para>
    /// </summary>
    public bool InvoiceBillSplitOk
    {
        get
        {
            if (!InvoiceBillWiseApplies) return true;
            if (InvoiceBillAllocations.Any(a => !a.IsBlank && !a.IsComplete)) return false;
            var complete = InvoiceBillAllocations.Where(a => a.IsComplete).ToList();
            if (complete.Count == 0) return false;
            return complete.Sum(a => a.ParsedAmount) == InvoicePartyTotal && InvoicePartyTotal > 0m;
        }
    }

    /// <summary>Set once the operator has touched the split themselves — after which the auto-fill stops restamping
    /// the single seeded row from the running total, so a deliberate split is never silently overwritten.</summary>
    private bool _invoiceBillDirty;

    /// <summary>The bill reference this screen last auto-stamped. A row still carrying it is still OURS to restamp
    /// (so capturing the Supplier Invoice No. after the party replaces the provisional voucher-number reference);
    /// anything else was typed by the operator and is never clobbered.</summary>
    private string _autoBillName = string.Empty;

    /// <summary>The due date this screen last auto-stamped — same ownership rule as <see cref="_autoBillName"/>.</summary>
    private string _autoBillDueDateText = string.Empty;

    /// <summary>
    /// The bill reference TallyPrime fills in for you (SG p.92 field spec; official TallyPrime "the voucher number
    /// appears as the bill reference"). Per base type:
    /// <list type="bullet">
    ///   <item><b>Purchase</b> ⇒ the <b>Supplier Invoice No.</b> when one has been captured — the counterparty's own
    ///     document number is the bill (<c>719244897-Tally-Book.pdf</c> p.81 works it end to end: Supplier Invoice No.
    ///     311 ⇒ <c>New Ref | Name: 311 | 30 days | 25,000 Cr</c>).</item>
    ///   <item><b>Sales</b> ⇒ our own <b>rendered</b> voucher number: a sale has no counterparty document number, and
    ///     the number we render (prefix/pad/suffix and all, via <see cref="FormattedVoucherNumber"/>) IS the document
    ///     number this app prints on the invoice, so the bill reference must be the same string.</item>
    /// </list>
    /// <para><b>INFERENCE (not sourced):</b> a Purchase whose Supplier Invoice No. was left blank falls back to our
    /// own rendered voucher number. The corpus only covers the case where the number IS captured; the fallback is
    /// this codebase's choice, made because the alternative — an unnamed New Ref — opens a payable that can never be
    /// matched by a later Agst Ref.</para>
    /// <para>The last resort (<see cref="VoucherNumber"/> as plain digits) exists only for a voucher type numbered
    /// <see cref="NumberingMethod.None"/>, where the render is legitimately empty: without it the derived allocation
    /// would be nameless, hence incomplete, and Accept would refuse behind a panel the operator cannot see.</para>
    /// </summary>
    private string AutoBillReferenceName()
    {
        if (IsPurchaseInvoice && !string.IsNullOrWhiteSpace(ReferenceNo))
            return ReferenceNo.Trim();

        var rendered = FormattedVoucherNumber;
        if (!string.IsNullOrWhiteSpace(rendered)) return rendered;

        return VoucherNumber > 0
            ? VoucherNumber.ToString(System.Globalization.CultureInfo.InvariantCulture)
            : string.Empty;
    }

    /// <summary>
    /// The due date TallyPrime fills in for you — SG p.92: "Due Date, or Credit Days: reflected automatically as per
    /// the given credit period specified for the party ledger". Blank when the party specifies no credit period,
    /// which is also what a blank field already means downstream
    /// (<see cref="BillAllocation.EffectiveDueDate"/> derives it), so the two agree to the day.
    /// </summary>
    private string AutoBillDueDateText()
        => SelectedParty?.Ledger?.DefaultCreditPeriodDays is { } days && days > 0
            ? ApexDate.Format(Date.AddDays(days))
            : string.Empty;

    /// <summary>Re-entrancy guard: stamping a row's amount raises its change notification, which re-enters the sync.</summary>
    private bool _syncingInvoiceBills;

    /// <summary>Adds a Bill-wise row to the invoice panel and marks the split operator-owned.</summary>
    public BillAllocationRowViewModel AddInvoiceBillAllocation(BillRefType refType = BillRefType.NewRef)
    {
        var row = new BillAllocationRowViewModel(OnInvoiceBillRowChanged, refType);
        InvoiceBillAllocations.Add(row);
        if (!_syncingInvoiceBills) _invoiceBillDirty = true;
        RefreshInvoiceBillSummary();
        return row;
    }

    /// <summary>Removes a Bill-wise row from the invoice panel (keeps at least one while the panel is on).</summary>
    public void RemoveInvoiceBillAllocation(BillAllocationRowViewModel row)
    {
        if (InvoiceBillAllocations.Count <= 1) return;
        InvoiceBillAllocations.Remove(row);
        _invoiceBillDirty = true;
        RefreshInvoiceBillSummary();
        Recalculate();
    }

    private void OnInvoiceBillRowChanged()
    {
        if (_syncingInvoiceBills) return;

        // Dirtiness is judged on the AMOUNTS, not on "the operator touched something". Typing the bill reference
        // NAME into the auto-seeded row must NOT freeze the auto-fill — otherwise naming the bill first and adding
        // an item line second leaves the allocation stuck at the old total, and the split silently stops footing.
        if (InvoiceBillAllocations.Count != 1 || InvoiceBillAllocations[0].ParsedAmount != InvoicePartyTotal)
            _invoiceBillDirty = true;

        RefreshInvoiceBillSummary();
        OnPropertyChanged(nameof(InvoiceBillSplitOk));
        OnPropertyChanged(nameof(InvoiceBillAllocatedTotal));
        // Re-derive the Accept gate: InvoiceBillSplitOk is a CanAccept conjunct, so without this the Accept button
        // stayed greyed after the operator typed the bill name and only un-greyed on an unrelated field change.
        Recalculate();
    }

    /// <summary>
    /// Keeps the invoice Bill-wise allocation in step with the running party total. Called by BOTH invoice recalcs
    /// with the total the party leg will carry. It runs whenever <see cref="InvoiceBillWiseApplies"/> — panel shown or
    /// not — because the DEFAULT allocation is derived by exactly the same code that pre-fills the visible panel.
    /// <list type="bullet">
    ///   <item>Bill-wise does not apply ⇒ the rows are cleared, so switching party or mode never leaves stray
    ///     allocations behind (the posted voucher is then byte-identical to one entered before this feature existed —
    ///     ER-13).</item>
    ///   <item>It applies and the operator has NOT touched the split ⇒ the single New-Ref row is stamped with the
    ///     full party total, the derived reference (<see cref="AutoBillReferenceName"/>) and the derived due date
    ///     (<see cref="AutoBillDueDateText"/>) — SG p.92's field spec, all three "captured automatically". With the
    ///     panel hidden this IS TallyPrime's default bill allocation; with it shown it is the pre-fill the operator
    ///     corrects.</item>
    ///   <item>It applies and the operator HAS split it ⇒ nothing is restamped; only the summary refreshes.</item>
    /// </list>
    /// </summary>
    private void SyncInvoiceBillWise(decimal partyTotal)
    {
        if (_syncingInvoiceBills) return;
        _syncingInvoiceBills = true;
        try
        {
            InvoicePartyTotal = partyTotal;
            OnPropertyChanged(nameof(InvoiceBillWiseApplies));
            OnPropertyChanged(nameof(ShowInvoiceBillWise));

            if (!InvoiceBillWiseApplies)
            {
                if (InvoiceBillAllocations.Count > 0) InvoiceBillAllocations.Clear();
                _invoiceBillDirty = false;
                _autoBillName = string.Empty;
                _autoBillDueDateText = string.Empty;
                InvoiceBillSummary = string.Empty;
                return;
            }

            if (InvoiceBillAllocations.Count == 0)
            {
                AddInvoiceBillAllocation(BillRefType.NewRef);
                _invoiceBillDirty = false;
            }

            if (!_invoiceBillDirty && InvoiceBillAllocations.Count == 1)
            {
                var row = InvoiceBillAllocations[0];
                row.AmountText = partyTotal.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

                // Restamp only while the field is still ours: blank, or still carrying what we last put there. A value
                // the operator typed is a deliberate override and outlives every later recalculation.
                var autoName = AutoBillReferenceName();
                if (row.NameRequired && (string.IsNullOrWhiteSpace(row.Name) || row.Name == _autoBillName))
                {
                    row.Name = autoName;
                    _autoBillName = autoName;
                }

                var autoDue = AutoBillDueDateText();
                if (string.IsNullOrWhiteSpace(row.DueDateText) || row.DueDateText == _autoBillDueDateText)
                {
                    row.DueDateText = autoDue;
                    _autoBillDueDateText = autoDue;
                }
            }
        }
        finally
        {
            _syncingInvoiceBills = false;
        }
        RefreshInvoiceBillSummary();
        OnPropertyChanged(nameof(InvoiceBillSplitOk));
        OnPropertyChanged(nameof(InvoiceBillAllocatedTotal));
    }

    private void RefreshInvoiceBillSummary()
    {
        if (!ShowInvoiceBillWise) { InvoiceBillSummary = string.Empty; return; }
        var allocated = InvoiceBillAllocatedTotal;
        var target = InvoicePartyTotal;
        var diff = target - allocated;
        // The one grouping rule (drift lock D2), not a local copy of "#,##0.00" + the culture.
        string F(decimal v) => Apex.Ledger.IndianMoneyFormat.Amount(v);
        InvoiceBillSummary = diff == 0m && target > 0m
            ? $"Allocated {F(allocated)} of {F(target)}  —  fully allocated"
            : diff > 0m
                ? $"Allocated {F(allocated)} of {F(target)}  —  {F(diff)} unallocated"
                : $"Allocated {F(allocated)} of {F(target)}  —  over-allocated by {F(-diff)}";
    }

    /// <summary>
    /// The domain <see cref="BillAllocation"/>s to stamp on the derived party leg, or <c>null</c> when bill-wise does
    /// not apply — <c>null</c> (not an empty list) so the built <see cref="EntryLine"/> is byte-identical to one built
    /// before this feature existed (ER-13). Keyed on <see cref="InvoiceBillWiseApplies"/>, so the DEFAULT (hidden)
    /// allocation posts exactly as the visible one does: "on saving … the bill gets linked to the party as default
    /// bill allocation" (official TallyPrime).
    /// </summary>
    private IReadOnlyList<BillAllocation>? ToInvoiceBillAllocations()
    {
        if (!InvoiceBillWiseApplies) return null;
        var rows = InvoiceBillAllocations.Where(a => a.IsComplete).Select(a => a.ToAllocation()).ToList();
        return rows.Count > 0 ? rows : null;
    }

    /// <summary>
    /// The first typed amount on the plain Dr/Cr grid that the INTEGER-paisa store could not carry — the line
    /// amount itself, then its bill-wise and cost allocation rows — or <c>null</c> when every figure is storable
    /// (W0-13 S2a).
    ///
    /// <para>Scoped exactly like the gates it precedes: blank rows are skipped (an untouched trailing row is not
    /// an error), allocation rows are read only on a line whose panel is actually in play, and the FIRST offender
    /// wins so the operator gets one specific message rather than a list.</para>
    ///
    /// <para>The line amount is checked before its allocations deliberately: a line that is itself unstorable will
    /// have unstorable allocations too (they must sum to it), and naming the line is the more useful diagnosis.</para>
    /// </summary>
    private string? UnstorableGridAmountError()
    {
        foreach (var line in Lines)
        {
            if (!line.IsBlank && line.AmountError is { } lineError) return lineError;

            // W0-13's fourth typed amount, added by finding L2-03: the FOREX magnitude. It is not reached through
            // AmountError — the base is DERIVED (forex x rate, snapped to the paisa), so it is paisa-exact however
            // fine the forex figure is — and a >2dp forex amount posted, validated and SAVED, after which the
            // canonical export threw on a company the app itself had produced.
            if (line.ForexAmountError is { } forexError) return forexError;

            if (line.IsBillWise)
                foreach (var bill in line.BillAllocations)
                    if (!bill.IsBlank && bill.AmountError is { } billError) return billError;

            if (line.IsCostApplicable)
                foreach (var cost in line.CostAllocations)
                    if (!cost.IsBlank && cost.AmountError is { } costError) return costError;
        }
        return null;
    }

    /// <summary>
    /// The shared Accept-time refusal for the invoice bill split, used by BOTH invoice Accept paths. Re-derives the
    /// split against the party total the Accept path actually computed — never against a stale display figure — so a
    /// tax or TCS change that moved the total after the last recalc cannot post a mis-footed allocation.
    /// </summary>
    private bool InvoiceBillAllocationsOk(decimal partyTotal)
    {
        if (!InvoiceBillWiseApplies) return true;
        SyncInvoiceBillWise(partyTotal);
        if (InvoiceBillSplitOk) return true;

        // W0-13 S2a — an unstorable row amount is named for what it is, ABOVE the two generic branches below.
        // This is the sharpest instance of the defect: the invoice Accept paths Post (which appends the voucher to
        // the shared Company) and only then Save — so before this guard a sub-paisa split that footed to the party
        // total EXACTLY left the refused invoice on the aggregate and made every later, unrelated save throw.
        // That is the CAUSE; the missing rollback it relied on is closed separately, in the save guard both Accept
        // paths now carry (S2b), so this is a front line over a closed site rather than over an open one.
        var unstorable = InvoiceBillAllocations
            .Where(a => !a.IsBlank)
            .Select(a => a.AmountError)
            .FirstOrDefault(e => e is not null);
        if (unstorable is not null)
        {
            Message = unstorable;
            return false;
        }

        Message = InvoiceBillAllocations.Any(a => !a.IsBlank && !a.IsComplete)
            ? "Every bill-wise row needs a positive amount and (except On Account) a bill reference name."
            : $"The bill-wise allocation must total {Apex.Ledger.IndianMoneyFormat.Amount(InvoicePartyTotal)} " +
              $"— the party's invoice total. Currently allocated {Apex.Ledger.IndianMoneyFormat.Amount(InvoiceBillAllocatedTotal)}.";

        // The derived allocation is exact by construction, so this branch means something upstream desynced. With the
        // panel hidden the operator has nothing to correct, so name the switch that reveals it rather than stranding
        // them behind a refusal with no visible cause.
        if (!ShowInvoiceBillWise)
            Message += " Clear \"Use default Bill-wise details for Bill Allocation\" to review the split.";
        return false;
    }

    // =============================================================== batch allocation (G-5; BOOK pp.130–132)

    /// <summary>
    /// <b>Layer 4</b> of the batch gate — the voucher-screen knob "Use batch-wise details for item allocation".
    /// TallyPrime abolished the single global "F12 &gt; Voucher Entry" page: configuration belongs to the screen
    /// you are standing on (spec §2.6), so this is per-entry-screen state, defaulted <b>on</b> so a batch-enabled
    /// company gets the corpus walkthrough (BOOK pp.131–132) without configuring anything. Turning it off
    /// suppresses the batch sub-screen on THIS screen only; a value already committed to a line keeps acting
    /// (C-15: a Yes feature that is then hidden stays Yes).
    /// <para><b>Not bound to the F12 KEY.</b> Our entire F12 surface on a voucher screen is the voucher-numbering
    /// config (spec §2.6 closing note; <c>MainWindowViewModel.IsVoucherNumberingContext</c>), so this knob is a
    /// field on the invoice options panel beside its sibling company/type switches instead of stealing that
    /// shipped screen.</para>
    /// </summary>
    [ObservableProperty] private bool _useBatchWiseDetails = true;

    partial void OnUseBatchWiseDetailsChanged(bool value) => RecalculateItemInvoice();

    /// <summary>
    /// 🔴 <b>Ctrl+I "More Details" asked for the batch sub-screen ON THIS VOUCHER ONLY</b> (census 14.4). The
    /// per-instance twin of <see cref="UseBatchWiseDetails"/>, for the same reason
    /// <see cref="MoreDetailsBillWiseRequested"/> exists: the vendor's More Details reaches an option-gated
    /// field "without activating the options in F12 (Configure)", so the knob above must come out of this
    /// byte-identical. <see cref="MoreDetailsViewModel"/> is its only writer.
    /// </summary>
    [ObservableProperty] private bool _moreDetailsBatchRequested;

    partial void OnMoreDetailsBatchRequestedChanged(bool value) => RecalculateItemInvoice();

    /// <summary>True iff the layer-4 batch knob is worth showing at all — a Sales/Purchase item invoice on a
    /// company that maintains batch-wise details (C-06). Off ⇒ the checkbox never appears (ER-13).</summary>
    public bool CanUseBatchWiseDetails => CanBeItemInvoice && _company.MaintainBatchwiseDetails;

    /// <summary>
    /// Raised when the batch-allocation sub-screen should open for an item-invoice line whose item Maintains-in
    /// Batches: item, godown, line quantity, whether the movement is OUTWARD (Sales — so the sub-screen seeds the
    /// FEFO/FIFO issue plan, DP-1), and the callback that writes the committed allocations back to the line. The
    /// shell (not this VM) owns opening the cascade column — the same contract the stock screens use.
    /// </summary>
    public event Action<StockItem, Godown, decimal, bool,
        Action<IReadOnlyList<BatchAllocation>>>? BatchAllocationRequested;

    /// <summary>
    /// The full four-layer gate for the batch sub-screen on an item invoice (G-5, closing C-20):
    /// <list type="number">
    ///   <item><b>L1 — F11</b>: the company maintains batch-wise details (C-06);</item>
    ///   <item><b>L2 — mode</b>: this is a Purchase/Sales entered <i>as an item invoice</i> (the only screens
    ///     BOOK pp.131–132 walks);</item>
    ///   <item><b>L3 — master</b>: the picked stock item has "Maintain in Batches" on, with a godown and a
    ///     positive quantity known (the sub-screen allocates a real quantity, so it needs one);</item>
    ///   <item><b>L4 — screen</b>: <see cref="UseBatchWiseDetails"/> permits the field here (spec §2.6).</item>
    /// </list>
    /// A stock item without batches fails L3 and the whole feature is invisible to it (ER-13).
    /// </summary>
    public bool LineWantsBatchAllocation(InventoryVoucherLineViewModel line) =>
        _company.MaintainBatchwiseDetails
        // L4 is satisfied by the screen knob OR by More Details (Ctrl+I) asking for the field group on THIS
        // voucher alone (census 14.4). L1/L3 above and below are untouched: More Details reveals an
        // option-gated field, it never overrides the company flag or the item's own MaintainInBatches.
        && (UseBatchWiseDetails || MoreDetailsBatchRequested)
        && IsItemInvoice && CanBeItemInvoice
        && line is { ShowsBatch: true, SelectedItem: { MaintainInBatches: true }, SelectedGodown: not null }
        && line.ParsedQuantity > 0m;

    /// <summary>
    /// Alt+B / "⧉" on an item-invoice line — asks the shell for the batch-allocation sub-screen and writes the
    /// accepted allocations back onto the line. Outward for a Sales invoice (stock leaves, so the sub-screen
    /// seeds the FEFO/FIFO plan from existing batches), inward for a Purchase (nothing on hand to draw from, so
    /// the operator types the received batch — BOOK p.131). A hard no-op unless
    /// <see cref="LineWantsBatchAllocation"/>.
    /// </summary>
    public void RequestBatchAllocation(InventoryVoucherLineViewModel line)
    {
        if (line is null || !LineWantsBatchAllocation(line)) return;
        BatchAllocationRequested?.Invoke(
            // Census 4.7/4.8: the flag means "this line takes stock OUT" (the sub-screen must then allocate against
            // what is actually on hand). Read it from the direction, not from "is it a purchase" — on a Debit Note
            // that two-way test said inward and the sub-screen would have offered lots it is not drawing from.
            line.SelectedItem!, line.SelectedGodown!, line.ParsedQuantity,
            ItemInvoiceStockDirection == StockDirection.Outward,
            line.SetBatchAllocations);
    }

    /// <summary>
    /// Whole-screen Alt+B fallback (NFR-2): opens the sub-screen for the first line it applies to. Returns false
    /// — a safe no-op — when no line currently qualifies.
    /// </summary>
    public bool RequestBatchAllocationForFirstEligibleLine()
    {
        var line = InventoryLines.FirstOrDefault(LineWantsBatchAllocation);
        if (line is null) return false;
        RequestBatchAllocation(line);
        return true;
    }

    // =============================================================== Price Levels (Book pp.34–35; catalog §11; slice 5)

    /// <summary>
    /// The Price-Level header choices for a Sales item-invoice (slice 5; RQ-30): a "Not Applicable" sentinel
    /// (no auto-fill) first, then every defined <see cref="PriceLevel"/>. Populated only when the feature is on.
    /// </summary>
    public ObservableCollection<PriceLevelSelectorOption> PriceLevelOptions { get; } = new();

    /// <summary>
    /// The chosen Price-Level header (slice 5; RQ-30): initialised from the selected party's
    /// <see cref="Ledger.DefaultPriceLevelId"/>, freely overridable, or "Not Applicable" for no auto-fill. On
    /// change the item lines re-resolve their auto-filled Rate/Discount (a user-dirtied line is left alone).
    /// </summary>
    [ObservableProperty] private PriceLevelSelectorOption? _selectedPriceLevel;

    /// <summary>
    /// Guards the Price-Level auto-fill against re-entrancy: stamping a line's Rate/Discount raises change
    /// notifications that re-enter <see cref="RecalculateItemInvoice"/>; this bool makes the nested
    /// <see cref="RefreshPriceLevelDefaults"/> a no-op so the pass terminates.
    /// </summary>
    private bool _refreshingPrices;

    /// <summary>
    /// True when the Price-Level header selector + per-line Discount column are shown (slice 5; RQ-30/RQ-52): a
    /// <b>Sales</b> item-invoice on a company whose "Enable multiple Price Levels" flag is on. Off ⇒ no header
    /// field, no auto-fill, no discount column — a non-price-level Sales screen is byte-identical (ER-13).
    /// </summary>
    public bool ShowPriceLevelSelector =>
        // 🔴 Census 4.7/4.8 — `!IsPurchaseInvoice` was a safe reading of "Sales" only while the carrier set was two
        // types wide. Now that Credit/Debit Notes carry item lines it would turn price levels on for BOTH notes,
        // so this asks for the Sales base type by name. A return is priced at what was actually invoiced, not
        // re-priced off a current price list.
        IsItemInvoice && _type.BaseType == VoucherBaseType.Sales && _company.EnableMultiplePriceLevels;

    /// <summary>Running Σ of the item-line values (each qty × rate) — the amount the two derived legs carry.</summary>
    [ObservableProperty] private string _itemsTotalText = "0.00";

    /// <summary>The derived-Dr/Cr summary line shown under the items total (e.g. "Dr Purchases 5,000.00 · Cr Acme 5,000.00").</summary>
    [ObservableProperty] private string _derivedSummary = string.Empty;

    // =============================================================== GST on the item-invoice (catalog §12; slice 4e)

    /// <summary>
    /// True when this Purchase/Sales <b>item invoice</b> is GST-aware — i.e. item-invoice mode is on AND the
    /// company has GST enabled (<see cref="Company.GstEnabled"/>). Only then does the screen resolve each line's
    /// GST rate, split intra CGST/SGST vs inter IGST, DISPLAY the tax + party total, and POST the additive tax
    /// lines. On a GST-off company this stays <c>false</c> and the invoice behaves exactly as the Phase-3
    /// item-invoice (two accounting legs, no tax).
    /// </summary>
    public bool IsGstInvoice => IsItemInvoice && _company.GstEnabled;

    /// <summary>
    /// True when this Purchase/Sales <b>accounting (service) invoice</b> is GST-aware — accounting-invoice mode is on
    /// AND the company has GST enabled. Only then does the screen resolve each Particulars line's SAC-based GST from
    /// the ledger's GST block, DISPLAY the tax + party total, and POST the additive tax lines. The sibling of
    /// <see cref="IsGstInvoice"/> for the accounting path; on a GST-off company it stays <c>false</c> and the invoice
    /// posts the plain income + party legs with no tax (byte-identical to a hand-keyed ledger-only sale, ER-13).
    /// </summary>
    public bool IsAccountingGstInvoice => IsAccountingInvoice && _company.GstEnabled;

    /// <summary>The shared gate for the GST totals band (CGST/SGST/IGST/Cess + party total): shown for a GST-aware
    /// Item invoice OR a GST-aware Accounting invoice. Repoints the band that previously read <see cref="IsGstInvoice"/>
    /// alone so the accounting path's computed tax is visible.</summary>
    public bool ShowGstTotals => IsGstInvoice || IsAccountingGstInvoice;

    /// <summary>The Particulars (service ledger + amount) grid is shown on an accounting invoice (Sales only — see
    /// <see cref="CanBeAccountingInvoice"/>, which <see cref="IsAccountingInvoice"/> already folds in).</summary>
    public bool ShowParticularsGrid => IsAccountingInvoice;

    /// <summary>The editable Accounting-Invoice Particulars lines (service-income / expense ledger + amount).</summary>
    public ObservableCollection<AccountingInvoiceLineViewModel> AccountingInvoiceLines { get; } = new();

    /// <summary>
    /// The service-income (Sales) / expense (Purchase) ledgers the Particulars line pickers choose from —
    /// Income/Expense-nature ledgers that are not GST tax ledgers.
    /// <para><b>An <see cref="ObservableCollection{T}"/>, rebuilt IN PLACE.</b> It used to be a ctor-built
    /// <c>.ToList()</c> snapshot handed to every row, which <see cref="RefreshMasterPickers"/> never rebuilt — so
    /// Alt+C create-on-the-fly was dead on the Particulars ledger field (measured: <c>AccountingInvoiceLedgers contains
    /// new ledger = False</c> while Parties and StockLedgers both refreshed True), and on a company with no income
    /// ledger the whole mode was unusable. Every row binds to THIS instance, so an in-place rebuild reaches all of them.</para>
    /// </summary>
    public ObservableCollection<DomainLedger> AccountingInvoiceLedgers { get; } = new();

    /// <summary>The invoice CGST total (paisa-exact display); "0.00" when off/inter-state/exempt.</summary>
    [ObservableProperty] private string _gstCgstText = "0.00";

    /// <summary>The invoice SGST total (paisa-exact display); "0.00" when off/inter-state/exempt.</summary>
    [ObservableProperty] private string _gstSgstText = "0.00";

    /// <summary>The invoice IGST total (paisa-exact display); "0.00" when off/intra-state/exempt.</summary>
    [ObservableProperty] private string _gstIgstText = "0.00";

    /// <summary>
    /// The invoice Compensation-Cess total (paisa-exact display; Phase 9 slice 1). "0.00" for a company that bears
    /// no cess (byte-identical when advanced-GST off, ER-13) — a cess line resolves only when a dated
    /// <see cref="GstCessRate"/> window (or a per-item override) matches the item's HSN on the voucher date.
    /// </summary>
    [ObservableProperty] private string _gstCessText = "0.00";

    /// <summary>The invoice party total = Σ taxable + Σ additional cost + Σ tax + Σ cess + Σ TCS (what the party is owed).</summary>
    [ObservableProperty] private string _partyTotalText = "0.00";

    // =============================================================== TCS additive collection on the Sales item-invoice (catalog §13; Phase 7 slice 5)

    /// <summary>
    /// True when this is a TCS-aware <b>Sales item invoice</b>: item-invoice mode is on, the nature is Sales (never
    /// Purchase — TCS is seller-side), and the company has TCS enabled (<see cref="Company.TcsEnabled"/>). Only then
    /// does the screen resolve each line's §206C Nature of Goods (goods-driven — from the STOCK ITEM's
    /// <see cref="StockItem.TcsNatureOfGoodsId"/> or the sales ledger, NOT the party), compute the additive TCS via
    /// <see cref="TcsService.BuildCollection"/>, DISPLAY the collection code + rate + amount, and POST the "TCS Payable"
    /// credit leg. On a TCS-off company (or a Purchase) this stays <c>false</c> and the invoice is byte-identical
    /// to the Phase-4 GST item-invoice (ER-13).
    /// </summary>
    public bool IsTcsSalesInvoice =>
        // 🔴 Census 4.7/4.8 — same widening hazard as ShowPriceLevelSelector: `!IsPurchaseInvoice` would now be
        // true on both notes and would collect TCS on a sales RETURN. TCS §206C is collected on a sale; the Sales
        // base type is asked for by name. (Reversing collected TCS on a return is a separate, unbuilt capability
        // — it is reported, not silently approximated by letting this band open.)
        IsItemInvoice && _type.BaseType == VoucherBaseType.Sales && _company.TcsEnabled;

    /// <summary>
    /// True when the TCS collection band is shown on the Sales item-invoice: <see cref="IsTcsSalesInvoice"/>, the
    /// chosen party is a <b>collectee</b> (carries a <see cref="Ledger.CollecteeType"/>), and at least one complete
    /// item line resolves to a §206C Nature of Goods that is selectable for the voucher date (the legacy §206C(1H)
    /// nature is non-selectable on/after 01-Apr-2025). Off ⇒ the band is hidden and the sale posts byte-identically
    /// (ER-13).
    /// </summary>
    [ObservableProperty] private bool _showTcs;

    /// <summary>The TCS band caption, FY-gated (CA S9) — the TCS charging section is <b>§206C</b> under the 1961 Act
    /// and <b>§394</b> under the 2025 Act, so the caption cannot be a literal in the view. Note this is §206C, the
    /// charging section — <b>not</b> §206CC, the (unverified, deliberately unmapped) no-PAN higher-rate section.</summary>
    public string TcsNatureOfGoodsCaption =>
        $"TCS — Nature of Goods (§{StatuteVocabulary.SectionLabel("206C", _company.FinancialYearStart.Year)})";

    /// <summary>The resolved §206C collection code for the band header (e.g. "6CE" scrap, or "Multiple" on a mixed
    /// invoice); empty when no TCS.</summary>
    [ObservableProperty] private string _tcsCollectionCodeText = string.Empty;

    /// <summary>The applied TCS rate for the band (e.g. "1%", or "5% (No PAN)" under §206CC); empty when no TCS or a
    /// mixed-rate invoice.</summary>
    [ObservableProperty] private string _tcsRateText = string.Empty;

    /// <summary>The TCS collected (nearest rupee), paisa-exact display; "0.00" below threshold / no TCS.</summary>
    [ObservableProperty] private string _tcsAmountText = "0.00";

    /// <summary>The one-line human summary of the collection shown under the band figures.</summary>
    [ObservableProperty] private string _tcsSummary = string.Empty;

    // =============================================================== TDS withholding on plain-grid vouchers (catalog §13; Phase 7 slice 2)

    /// <summary>
    /// The <b>TDS compute + auto-deduct</b> engine (Phase 7 slice 2) — the SAME service the posting uses (ER-4). The
    /// screen never re-implements the maths: it calls <see cref="TdsService.BuildCarveOut"/> for both the live panel
    /// and the accepted voucher, so what the operator sees is exactly what posts.
    /// </summary>
    private readonly TdsService _tds;

    /// <summary>
    /// The TCS <b>compute + auto-collect</b> engine (Phase 7 slice 5) — the SAME service the posting uses (ER-4). TCS
    /// is <b>additive</b> (collected on top, the mirror of GST, unlike the TDS carve-out): on a Sales item-invoice
    /// where a stock item / sales ledger is TCS-applicable under a §206C Nature of Goods AND the party is a collectee,
    /// the party total rises by the collected TCS. The screen never re-implements the maths: it calls
    /// <see cref="TcsService.BuildCollection"/> for both the live panel and the accepted voucher.
    /// </summary>
    private readonly TcsService _tcs;

    /// <summary>
    /// The <b>reverse-charge (RCM)</b> engine (Phase 9 slice 2) — the SAME service the posting uses (ER-4). The screen
    /// never re-implements applicability or the maths: it calls <see cref="RcmService.Resolve"/> for the live panel and
    /// <see cref="RcmService.BuildReverseCharge"/> for the accepted voucher's dual leg.
    /// </summary>
    private readonly RcmService _rcm;

    /// <summary>Re-entrancy guard for the TDS panel refresh (auto-defaulting the nature selector raises a change
    /// notification that would re-enter <see cref="Recalculate"/>); mirrors <see cref="_refreshingPrices"/>.</summary>
    private bool _updatingTds;

    /// <summary>
    /// The Nature-of-Payment (TDS section) choices for the withholding panel — every seeded/defined
    /// <see cref="NatureOfPayment"/> on the company. Empty (and the panel never shows) when TDS is not enabled.
    /// </summary>
    public ObservableCollection<NatureOfPayment> TdsNatureOptions { get; } = new();

    /// <summary>
    /// The "Not Applicable" sentinel in <see cref="TdsNatureOptions"/> — lets the operator <b>decline</b> TDS on a
    /// mixed/edge voucher (mirrors the Price-Level Not-Applicable option). Reference-identity compared; never a real
    /// section, never posts. Present in the picker only when TDS is enabled (natures exist).
    /// </summary>
    public static readonly NatureOfPayment TdsNotApplicable =
        new(Guid.Empty, "N/A", "Not Applicable (decline TDS)", 0, 0, "NA");

    /// <summary>
    /// The chosen Nature of Payment (TDS section) for this voucher's withholding — defaulted from the
    /// <b>expense</b> (Dr) ledger's own <see cref="Ledger.TdsNatureOfPaymentId"/> (the section is expense-driven,
    /// NOT party-driven), else a sensible first-seeded fallback, freely overridable in the panel (including the
    /// "Not Applicable" sentinel to decline). Changing it re-computes the deduction via the engine.
    /// </summary>
    [ObservableProperty] private NatureOfPayment? _selectedTdsNature;

    /// <summary>
    /// True when the TDS withholding panel is shown: TDS is enabled on the company, this is a plain-grid
    /// Payment/Journal/Purchase (never item-invoice), and the grid holds a complete expense (Dr) line plus a
    /// deductee-party (Cr) line. Off ⇒ the panel is hidden and the voucher posts byte-identically (ER-13).
    /// </summary>
    [ObservableProperty] private bool _showTdsPanel;

    /// <summary>The resolved TDS section code for the panel header (e.g. "194J(b)"); empty when no TDS.</summary>
    [ObservableProperty] private string _tdsSectionText = string.Empty;

    /// <summary>The applied rate for the panel (e.g. "10%", or "20% (No PAN)"); empty when no TDS.</summary>
    [ObservableProperty] private string _tdsRateText = string.Empty;

    /// <summary>The TDS amount withheld (nearest rupee), paisa-exact display; "0.00" below threshold / no TDS.</summary>
    [ObservableProperty] private string _tdsAmountText = "0.00";

    /// <summary>The net amount payable to the deductee after the carve-out (= gross − TDS); "0.00" when no TDS.</summary>
    [ObservableProperty] private string _tdsNetPayableText = "0.00";

    /// <summary>The one-line human summary of the withholding shown under the panel figures.</summary>
    [ObservableProperty] private string _tdsSummary = string.Empty;

    // =============================================================== additional cost of purchase (Book pp.133–141; catalog §11; slice 6.3)

    /// <summary>
    /// "Track Additional Costs for Purchases" (Book pp.133–141; Phase 6 slice 3 RQ-16..RQ-20) — the voucher-type
    /// flag proxied for the voucher-type-editor checkbox on the Purchase entry screen. Reading returns the live
    /// <see cref="VoucherType.TrackAdditionalCosts"/>; setting it mutates the (persisted) type and saves the
    /// company, then refreshes the additional-cost gating. Only meaningful on a Purchase type.
    /// </summary>
    public bool TrackAdditionalCosts
    {
        get => _type.TrackAdditionalCosts;
        set
        {
            if (_type.TrackAdditionalCosts == value) return;
            _type.TrackAdditionalCosts = value;
            _storage.Save(_company);
            OnPropertyChanged();
            OnPropertyChanged(nameof(ShowAdditionalCosts));
            RecalculateItemInvoice();
        }
    }

    /// <summary>True iff the voucher-type-editor "Track Additional Costs" checkbox is shown — only on a Purchase
    /// that can be entered as an item invoice (never on a Sales or a non-invoiceable type).</summary>
    public bool CanTrackAdditionalCosts => IsPurchaseInvoice && CanBeItemInvoice;

    // =============================================================== Actual vs Billed qty (Book pp.145–147; slice 6.4)

    /// <summary>
    /// "Use separate Actual and Billed Quantity columns in invoices" (Book pp.145–147; Phase 6 slice 4 RQ-22) —
    /// the company/F11 flag proxied for the checkbox on the Sales/Purchase item-invoice screen. Reading returns
    /// the live <see cref="Company.UseSeparateActualBilledQuantity"/>; setting it mutates the (persisted) company
    /// and saves it, then re-gates each item line's Billed column + recomputes the totals. Off ⇒ one Qty column
    /// and Billed ≡ Actual (byte-identical to today, ER-13).
    /// </summary>
    public bool UseSeparateActualBilledQuantity
    {
        get => _company.UseSeparateActualBilledQuantity;
        set
        {
            if (_company.UseSeparateActualBilledQuantity == value) return;
            _company.UseSeparateActualBilledQuantity = value;
            _storage.Save(_company);
            OnPropertyChanged();
            OnPropertyChanged(nameof(ShowActualBilledColumns));
            OnPropertyChanged(nameof(QuantityHeader));
            SyncActualBilledOnLines();
            RecalculateItemInvoice();
        }
    }

    /// <summary>True iff the "Use separate Actual &amp; Billed Qty" checkbox is shown — a Sales/Purchase that can be
    /// entered as an item invoice (Note 2: Actual/Billed is Sales/Purchase-only). Never on a non-invoiceable type.</summary>
    public bool CanUseSeparateActualBilled => CanBeItemInvoice;

    /// <summary>True when the Billed-quantity column band + the "Qty (Actual)" relabel are shown — the company flag
    /// is on AND this is a Sales/Purchase item invoice. Drives the header column's visibility (per-line visibility
    /// is <see cref="InventoryVoucherLineViewModel.ShowActualBilled"/>).</summary>
    public bool ShowActualBilledColumns =>
        IsItemInvoice && CanBeItemInvoice && _company.UseSeparateActualBilledQuantity;

    /// <summary>The Quantity column header: "Qty (Actual)" when the A/B split is shown, plain "Quantity" otherwise
    /// (brand-neutral — never any "Tally" text).</summary>
    public string QuantityHeader => ShowActualBilledColumns ? "Qty (Actual)" : "Quantity";

    // =============================================================== zero-valued transactions (Book pp.142–143; slice 6.4)

    /// <summary>
    /// "Allow zero-valued transactions" (Book pp.142–143; Phase 6 slice 4 RQ-21) — the voucher-type flag proxied
    /// for the checkbox on the Sales/Purchase item-invoice screen (mirrors <see cref="TrackAdditionalCosts"/>).
    /// Reading returns the live <see cref="VoucherType.AllowZeroValuedTransactions"/>; setting it mutates the
    /// (persisted) type and saves the company, then re-gates. When on, an item line entered <i>free</i> (Rate/Value
    /// = ₹0) is accepted — it moves stock but posts ₹0 to accounts and ₹0 to GST. Off ⇒ a fat-finger ₹0 line is
    /// still rejected (ER-13). Only surfaced on a Sales/Purchase base type.
    /// </summary>
    public bool AllowZeroValued
    {
        get => _type.AllowZeroValuedTransactions;
        set
        {
            if (_type.AllowZeroValuedTransactions == value) return;
            _type.AllowZeroValuedTransactions = value;
            _storage.Save(_company);
            OnPropertyChanged();
            RecalculateItemInvoice();
        }
    }

    /// <summary>True iff the "Allow zero-valued transactions" checkbox is shown — only a Sales/Purchase that can be
    /// entered as an item invoice (RQ-21: Sales/Purchase-only). Never on a non-invoiceable type.</summary>
    public bool CanAllowZeroValued => CanBeItemInvoice;

    /// <summary>Pushes the company's Actual/Billed flag to every item line so its Billed column shows/hides in sync.</summary>
    private void SyncActualBilledOnLines()
    {
        var on = CanBeItemInvoice && _company.UseSeparateActualBilledQuantity;
        foreach (var l in InventoryLines) l.ShowActualBilled = on;
    }

    /// <summary>
    /// True when the additional-cost entry area is shown (Book pp.133–141; RQ-16): a Purchase entered as an item
    /// invoice whose voucher type has <see cref="VoucherType.TrackAdditionalCosts"/> on. Off ⇒ the area is hidden
    /// and no additional cost loads any stock rate (a plain freight line stays purely P&amp;L, RQ-19 / ER-13).
    /// </summary>
    public bool ShowAdditionalCosts => IsItemInvoice && IsPurchaseInvoice && _type.TrackAdditionalCosts;

    /// <summary>The additional-cost ledgers the row pickers choose from — ledgers whose
    /// <see cref="Ledger.MethodOfAppropriation"/> is non-null (a plain Direct-Expenses ledger stays out, RQ-19).</summary>
    public IReadOnlyList<DomainLedger> AdditionalCostLedgers { get; }

    /// <summary>The repeatable additional-cost entry rows (ledger + amount); always one blank trailing row.</summary>
    public ObservableCollection<AdditionalCostRowViewModel> AdditionalCosts { get; } = new();

    /// <summary>The running Σ of the complete additional-cost rows (paisa-exact display).</summary>
    [ObservableProperty] private string _additionalCostTotalText = "0.00";

    [ObservableProperty] private string _title = string.Empty;
    [ObservableProperty] private DateOnly _date;
    [ObservableProperty] private int _voucherNumber;
    [ObservableProperty] private string _narration = string.Empty;

    /// <summary>The <b>rendered</b> preview of the number Accept will post (numbering-design-v2 §4) — the affixed/padded
    /// "Voucher No." for the previewed <see cref="VoucherNumber"/> on the current <see cref="Date"/>. It is EQUAL to the
    /// number the engine assigns and renders on Accept (both compute <c>max+1</c> for this type and render with the same
    /// (type, Date)); it refreshes in <see cref="OnDateChanged"/> so crossing an affix-row boundary updates the previewed
    /// prefix in lock-step. With an empty numbering config this is byte-identical to <c>VoucherNumber</c>.</summary>
    public string FormattedVoucherNumber =>
        Apex.Ledger.Services.VoucherNumberFormatter.Render(_type, VoucherNumber, Date);

    partial void OnVoucherNumberChanged(int value) => OnPropertyChanged(nameof(FormattedVoucherNumber));
    /// <summary>
    /// <b>census 5.10 — may the operator TYPE the Voucher No. on this screen?</b> True under
    /// <see cref="NumberingMethod.Manual"/> (they must — the engine never numbers a Manual voucher) and under
    /// <see cref="NumberingMethod.AutomaticManualOverride"/> (they may, over the suggested number). False under
    /// Automatic, Multi-user Auto and None, where the field stays the read-only preview it has always been.
    ///
    /// <para>Before the Voucher Type master shipped, the Voucher No. was a <c>&lt;Run&gt;</c> inside a
    /// <c>TextBlock</c> on all four entry screens and there was no way to choose Manual anyway. Now that the
    /// method is selectable, a Manual type WITHOUT this would post every voucher unnumbered — the picker would be
    /// a label over a broken book.</para>
    /// </summary>
    public bool IsVoucherNumberEditable => _type.AllowsManualNumberEntry;

    /// <summary>
    /// 🔴 <b>THE NUMBER THIS SCREEN ACTUALLY POSTS — census 5.10 / T2-131.</b> Every <c>new Voucher(…)</c> on this
    /// screen's three CREATE paths (plain grid, accounting invoice, item invoice) read <c>number: 0</c> with the
    /// comment <i>"let the engine assign the automatic number"</i>. But <c>LedgerService.Post</c> numbers only a
    /// type whose method <see cref="VoucherType.AssignsNumberAutomatically"/> — so on a <b>Manual</b>-numbering
    /// type nothing numbered the voucher at all: the operator's keyed Voucher No. was <b>discarded</b> and the
    /// voucher posted as <c>0</c>, invisible in every report because <c>VoucherNumberFormatter.Render</c> returns
    /// <c>""</c> for <c>&lt;= 0</c>, and therefore invisible to Prevent Duplicates too.
    ///
    /// <para><b>FIDELITY (R7, ruling 14) — <i>help.tallysolutions.com/use-voucher-numbering-methods/</i>, verbatim:
    /// Manual is <i>"Select this to manually enter the voucher number in each voucher"</i>, and Automatic (Manual
    /// Override) is <i>"Select this if you want to automate the number for vouchers, and manually override the
    /// automated number, if required"</i> — the same page works the override through: a voucher auto-numbered 10
    /// typed over as 21 leaves <i>"the next prefilled number will be 22"</i>, which our max+1
    /// <c>NextNumber</c> gives for free ONCE the 21 actually reaches the book.</b></para>
    ///
    /// <para>The question asked is the TYPE's own, never a comparison to one member:
    /// <list type="bullet">
    ///   <item><b>Manual</b> ⇒ the operator must key it; the engine never numbers it. Pass it.</item>
    ///   <item><b>Automatic (Manual Override)</b> ⇒ the box is a suggestion they may type over. Pass what is in
    ///         it; <c>Post</c> leaves a positive number alone.</item>
    ///   <item><b>Automatic / Multi-user Auto</b> ⇒ the box is read-only. Pass 0 so the engine assigns at POST
    ///         time rather than this screen's opening preview, which another entry screen in the same session may
    ///         have overtaken.</item>
    ///   <item><b>None</b> ⇒ read-only and unnumbered. 0 is the answer.</item>
    /// </list></para>
    ///
    /// <para>🔴 <b>THE <c>&gt; 0</c> IS NOT BELT-AND-BRACES.</b> The typeable control is a plain two-way <c>int</c>
    /// binding (<c>Views/MainWindow.axaml</c>, the Voucher No. TextBox shown under
    /// <see cref="IsVoucherNumberEditable"/>), so <c>"-5"</c> is keyable. Passing it through would store a NEGATIVE
    /// <c>Voucher.Number</c> on the book — a state nothing else in this product can produce and one that renders
    /// as <c>""</c> everywhere. Clamping sends 0, which under Manual means "unnumbered" (what this screen did
    /// before the fix) and under Automatic (Manual Override) hands the decision back to the engine.</para>
    ///
    /// <para><b>Residual, recorded rather than fixed here</b> (same as the inventory screen): a Manual type whose
    /// box is cleared still posts unnumbered rather than being refused, and <c>Voucher.Number</c> is an
    /// <c>int</c>, so the vendor's <i>"anything that you wish"</i> alphanumeric Manual number is still
    /// unkeepable. Both are named on census 5.10; neither is invented away here.</para>
    /// </summary>
    private int NumberToPost => IsVoucherNumberEditable && VoucherNumber > 0 ? VoucherNumber : 0;

    /// <summary>
    /// Ctrl+T — marks this voucher <b>post-dated</b> (catalog §8, post-dated cheques): the posted voucher
    /// is excluded from current balances until its date is reached (<see cref="Voucher.PostDated"/> ⇒ the
    /// engine's CountsAsOf skips it while its date is in the future). Toggled on the header; the built
    /// voucher carries the flag.
    /// </summary>
    [ObservableProperty] private bool _isPostDated;

    /// <summary>
    /// Ctrl+L — marks this voucher <b>Optional</b> (catalog §7): a provisional entry that stays out of the
    /// real books (<see cref="Voucher.Optional"/> ⇒ the engine's CountsAsOf skips it) until it is
    /// regularised, and is surfaced only through a Scenario that includes its voucher type. Toggled on the
    /// header alongside Post-Dated; the built voucher carries the flag.
    /// </summary>
    [ObservableProperty] private bool _isOptional;

    /// <summary>
    /// True only for a <b>Reversing Journal</b> (catalog §7): the voucher is provisional (never in the real
    /// books) and carries an <b>Applicable Upto</b> date (<see cref="ApplicableUptoText"/>) — under a
    /// scenario it counts only while the as-of date is ≤ that date, then it reverses out. Drives the
    /// "Applicable Upto" field's visibility on the header.
    /// </summary>
    public bool IsReversing => _type.BaseType == VoucherBaseType.ReversingJournal;

    /// <summary>
    /// True for any provisional voucher type (<b>Memorandum</b> / <b>Reversing Journal</b>): it never
    /// affects the real books, so the header shows a "provisional" hint and the Optional toggle is hidden
    /// (it is already off-books by nature).
    /// </summary>
    public bool IsProvisionalType =>
        _type.BaseType is VoucherBaseType.Memorandum or VoucherBaseType.ReversingJournal;

    /// <summary>
    /// The Reversing Journal's "Applicable Upto" date as editable text (dd-MMM-yyyy). Defaults to the
    /// financial-year end; parsed on <see cref="Accept"/>. Ignored for every non-reversing voucher.
    /// </summary>
    [ObservableProperty] private string _applicableUptoText = string.Empty;

    /// <summary>
    /// True only for a Purchase or Sales voucher: the header exposes the <b>counterparty captured field</b>
    /// (numbering-design-v2 §8) — "Supplier Invoice No." on a Purchase, "Reference No." on a Sales. Drives the
    /// field's visibility.
    /// </summary>
    public bool ShowReferenceCapture =>
        _type.BaseType is VoucherBaseType.Purchase or VoucherBaseType.Sales;

    /// <summary>The label for the counterparty captured field, per base type: "Supplier Invoice No." on a Purchase
    /// (the other party's number is the supplier's invoice number), "Reference No." on a Sales.</summary>
    public string ReferenceNoCaption =>
        _type.BaseType == VoucherBaseType.Purchase ? "Supplier Invoice No." : "Reference No.";

    /// <summary>
    /// The counterparty document number (numbering-design-v2 §8) — the OTHER party's number, captured as free text.
    /// It receives NO auto prefix/suffix/numbering (that is our own <see cref="VoucherNumber"/>); flowed to
    /// <see cref="Voucher.ReferenceNo"/> on Accept. Blank ⇒ null ⇒ byte-identical to a voucher without one (ER-13).
    /// </summary>
    [ObservableProperty] private string _referenceNo = string.Empty;

    /// <summary>
    /// The counterparty document's date as editable text (dd-MMM-yyyy); optional. Blank ⇒ no date. Parsed on
    /// Accept and flowed to <see cref="Voucher.ReferenceDate"/>; unparseable non-blank input is rejected (never
    /// silently discarded).
    /// </summary>
    [ObservableProperty] private string _referenceDateText = string.Empty;

    /// <summary>
    /// The voucher date as editable text, in the one canonical <see cref="ApexDate.Canonical"/> spelling
    /// (WI-5). Input is read by the shared DAY-FIRST parser, so "03/04/2024" is 3-Apr — never the 4-Mar
    /// month-first misread the old InvariantCulture parse produced.
    /// <para>
    /// Unparseable input is <b>rejected, never silently discarded</b>: <see cref="Date"/> keeps its last
    /// valid value, <see cref="Message"/> names the problem, and the field is re-notified so the rejected
    /// text snaps back to the canonical rendering of the date actually held. (Previously the typed text
    /// stayed on screen while a DIFFERENT date posted — screen and stored value silently disagreed.)
    /// </para>
    /// </summary>
    public string DateText
    {
        get => ApexDate.Format(Date);
        set
        {
            if (ApexDate.TryParse(value, Date, out var parsed))
                Date = parsed;
            else
                Message = ApexDate.ErrorFor(value);

            // Re-notify UNCONDITIONALLY. On success this echoes the canonical spelling even when the parsed
            // date equals the current one (Date would not raise); on failure it replaces the rejected text
            // with the date actually held. The property-changed path alone cannot do this — it only fires
            // when Date CHANGES, which is exactly why the discard used to be silent.
            OnPropertyChanged(nameof(DateText));
        }
    }

    // Live totals / balance indicator.
    [ObservableProperty] private string _totalDebitText = "0.00";
    [ObservableProperty] private string _totalCreditText = "0.00";
    [ObservableProperty] private string _differenceText = "Balanced";
    [ObservableProperty] private bool _isBalanced;
    [ObservableProperty] private bool _canAccept;

    /// <summary>Error/status line surfaced under the grid (rejected posting, blank rows, …).</summary>
    [ObservableProperty] private string? _message;

    /// <summary>The number assigned to the voucher once accepted (0 until then).</summary>
    [ObservableProperty] private int _savedNumber;

    /// <summary>
    /// 🔴 <b>The IDENTITY of the voucher this screen last committed</b> — <see cref="Guid.Empty"/> until an
    /// accept succeeds (census 5.11, the <c>Print voucher after saving</c> flag).
    ///
    /// <para><b>Why the id and not just <see cref="SavedNumber"/>.</b> The shell has to open the Voucher Printing
    /// screen for <i>the voucher that was just saved</i>, and a NUMBER does not identify one: numbering is
    /// per-series, a Manual or <c>None</c> method can leave it 0 or repeated, and <c>5.3</c>'s accepted residual
    /// is that a deleted top number is REUSED. Looking a number back up would therefore print a different
    /// voucher — the exact class of defect <c>PickAddVoucherType</c> records for resolving a chosen type back
    /// down to its base kind.</para>
    ///
    /// <para>Written at ALL FOUR accept exits (the three creation posts and the alteration <c>Replace</c>),
    /// immediately beside <see cref="SavedNumber"/>, and only AFTER <c>_storage.Save</c> has returned — so a
    /// refused save that rolls the voucher back off the aggregate leaves this untouched and nothing can print a
    /// document for a voucher the book does not hold.</para>
    /// </summary>
    [ObservableProperty] private Guid _savedVoucherId;

    public VoucherEntryViewModel(
        Company company,
        VoucherType type,
        CompanyStorage storage,
        Action onSaved,
        Action onCancelled,
        DateOnly? date = null)
    {
        _company = company ?? throw new ArgumentNullException(nameof(company));
        _type = type ?? throw new ArgumentNullException(nameof(type));
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _onSaved = onSaved ?? throw new ArgumentNullException(nameof(onSaved));
        _onCancelled = onCancelled ?? throw new ArgumentNullException(nameof(onCancelled));

        _service = new LedgerService(company);
        _gst = new GstService(company);
        _tds = new TdsService(company);
        _tcs = new TcsService(company);
        _rcm = new RcmService(company);
        _advance = new AdvanceReceiptService(company);
        Ledgers = company.Ledgers;

        // Reverse-charge inward-supply routing (Phase 9 slice 2; RQ-11). Import of goods is deliberately NOT offered —
        // it is never reverse charge (customs IGST → GSTR-3B 4A(1)). The panel itself only shows when an RCM-flagged
        // expense leg is on a GST company's plain grid, so these options are inert otherwise (ER-13).
        //
        // The "Not Applicable" decline sentinel LEADS the list, exactly as it does in the TDS Nature-of-Payment picker —
        // but, exactly as there, it is never the DEFAULT (see UpdateRcmPanel): reverse charge is mandatory when a
        // notified category fires, so it must self-account unless the operator actively says otherwise.
        RcmSupplyKinds.Add(RcmNotApplicable);
        RcmSupplyKinds.Add(RcmDomestic);
        RcmSupplyKinds.Add(new RcmSupplyKindOption
        {
            Kind = RcmService.SupplyKind.ImportOfServices,
            Display = "Import of services (§5(3) — always IGST)",
        });

        // TDS Nature-of-Payment choices (Phase 7 slice 2). Empty when TDS is not enabled, so the withholding
        // panel never shows and a plain voucher is byte-identical (ER-13). When natures exist, the "Not Applicable"
        // sentinel leads the list so the operator can decline TDS on a mixed/edge voucher.
        if (company.NaturesOfPayment.Any())
        {
            TdsNatureOptions.Add(TdsNotApplicable);
            foreach (var n in company.NaturesOfPayment.OrderBy(n => n.SectionCode, StringComparer.OrdinalIgnoreCase))
                TdsNatureOptions.Add(n);
        }

        // Item-invoice masters (only meaningful on a Purchase/Sales, but always populated so the toggle is cheap).
        StockItems = company.StockItems;
        Godowns = company.Godowns;

        // Additional-cost ledgers (Book pp.133–141): the Direct-Expenses ledgers marked as additional-cost
        // ledgers (a non-null Method of Appropriation). A plain Direct-Expenses ledger stays out (RQ-19).
        AdditionalCostLedgers = company.Ledgers
            .Where(l => l.IsAdditionalCostLedger)
            .OrderBy(l => l.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        // Accounting-invoice (service) Particulars pickers — the service-income (Sales) / expense (Purchase) ledgers,
        // Income/Expense-nature and never a GST tax ledger. Always populated so the Ctrl+H mode switch is cheap; inert
        // on a type where the mode is unreachable. A ledger-only accounting invoice never touches any of the
        // item-invoice stock machinery.
        RebuildAccountingInvoiceLedgers();

        BuildItemInvoicePickers();
        // Census 2.6 — the Voucher Class picker for this type. Holds only the "◦ Not Applicable" row on a type with
        // no accounting class, and ShowVoucherClassSelector then keeps the field off the screen entirely (ER-13).
        BuildVoucherClassOptions();
        BuildSection34Pickers(); // §34 note pickers (a no-op on any non-Credit/Debit-Note type)
        BuildAdvancePickers();   // outstanding-advance pickers (a no-op unless this type adjusts/refunds one)
        AddAdditionalCostRow(); // one blank trailing row ready to type into
        AddAccountingInvoiceLine(); // one blank trailing Particulars row ready to type into
        RefreshItemLedgerChoices();
        AddItemLedgerRow();         // T2-238 (2): one blank additional-ledger row under the items

        // Default date: last voucher date, else books-begin (never before books, which Post rejects).
        var last = company.Vouchers.Count == 0
            ? (DateOnly?)null
            : company.Vouchers.Max(v => v.Date);
        Date = date ?? last ?? company.BooksBeginFrom;

        VoucherNumber = _service.NextNumber(type.Id);
        Title = $"{type.Name} Voucher";

        // A Reversing Journal defaults its "Applicable Upto" to the financial-year end.
        _applicableUptoText = ApexDate.Format(company.FinancialYearStart.AddYears(1).AddDays(-1));

        // Seed two starter lines: the first Dr, the second Cr (opens with a By/To pair).
        AddLine(DrCr.Debit);
        AddLine(DrCr.Credit);

        // …then seed the OPENING mode, which on Payment/Receipt/Contra is Single Entry (see SeedOpeningMode for the
        // corpus evidence). Strictly after the two AddLine calls: entering the mode stamps the Account/Particulars
        // polarity onto line 0 and line 1, so it needs them to exist. On a Payment this re-stamps the pair Cr/Dr,
        // inverting the Dr/Cr default two lines above — which is the whole point (BOOK p.32).
        SeedOpeningMode();

        Recalculate();
    }

    partial void OnDateChanged(DateOnly value)
    {
        OnPropertyChanged(nameof(DateText));
        // numbering-design-v2 §4: the previewed number must track the date so an affix-row boundary crossing updates
        // the previewed prefix in lock-step with what Accept posts.
        OnPropertyChanged(nameof(FormattedVoucherNumber));
        // Push the new date to every line so a forex line can default its rate from the rate in force.
        foreach (var line in Lines) line.SetVoucherDate(value);

        // The date now feeds date-dependent derivations — the TCS band's 206C(1H) FA2025 year-gate
        // (NatureOfGoods.IsSelectableOn) and the §206C(1H) ₹50-lakh cumulative-FY projection both read Date. Re-derive
        // the invoice so what is SHOWN matches what Accept POSTS (ER-4): editing the header date across the 01-Apr-2025
        // cutoff (or an FY boundary) must flip ShowTcs / the collection band in lock-step with the posting.
        if (IsItemInvoice) RecalculateItemInvoice(); else Recalculate();
    }

    /// <summary>Adds a blank particulars line (default side supplied); recomputes the balance.</summary>
    public VoucherLineViewModel AddLine(DrCr side = DrCr.Debit)
    {
        var line = new VoucherLineViewModel(Ledgers, Recalculate, _company, side);
        line.SetVoucherDate(Date);
        line.ShowLineNarration = IsLineNarrationEnabled;   // census 5.11 — the flag's behaviour reader
        Lines.Add(line);
        return line;
    }

    // =============================================================== Single Entry mode (G-6; BOOK pp.26,29,31-32)

    /// <summary>
    /// True for the three cash/bank vouchers the corpus teaches in Single Entry — Contra (F4), Payment (F5) and
    /// Receipt (F6). Every other type has no Single Entry layout (Journal has no single cash side; Purchase/Sales
    /// use the invoice modes instead).
    /// </summary>
    public bool CanBeSingleEntry =>
        _type.BaseType is VoucherBaseType.Contra or VoucherBaseType.Payment or VoucherBaseType.Receipt;

    /// <summary>
    /// Whether this voucher is being entered in <b>Single Entry</b> mode: an <c>Account</c> field plus a
    /// <c>Particulars</c> list, no Dr/Cr labels. Only ever true when <see cref="CanBeSingleEntry"/>, so forcing
    /// <see cref="Mode"/> on a Journal cannot produce a screen with no grid.
    /// </summary>
    public bool IsSingleEntry => Mode == VoucherEntryMode.SingleEntry && CanBeSingleEntry;

    /// <summary>
    /// The side the <b>Account</b> field posts to — <b>and the single most dangerous value in this class</b>.
    /// <para>The corpus states the inversion twice, in as many words: Receipt/Contra <i>"Dr means Account &amp; Cr
    /// means Particulars"</i> (BOOK p.29); Payment <i>"Cr means Account &amp; Dr means Particulars"</i> (BOOK p.32).
    /// Flipping this reverses every cash and bank entry in the books, silently and in bulk.</para>
    /// </summary>
    public DrCr SingleEntryAccountSide =>
        _type.BaseType == VoucherBaseType.Payment ? DrCr.Credit : DrCr.Debit;

    /// <summary>The side the Particulars lines post to — always the opposite of the Account side.</summary>
    public DrCr SingleEntryParticularsSide =>
        SingleEntryAccountSide == DrCr.Debit ? DrCr.Credit : DrCr.Debit;

    /// <summary>
    /// The Account line — the ONE cash/bank side. It is <see cref="Lines"/>[0] re-presented, not a separate object:
    /// Single Entry is a view over the same collection the classic grid posts from, which is what keeps the posting
    /// path, the validators and every sub-panel completely untouched (D5).
    /// </summary>
    public VoucherLineViewModel? SingleEntryAccountLine => Lines.Count > 0 ? Lines[0] : null;

    /// <summary>The ledger picked in the <c>Account</c> field (the cash/bank side).</summary>
    public DomainLedger? SingleEntryAccount
    {
        get => SingleEntryAccountLine?.SelectedLedger;
        set
        {
            if (SingleEntryAccountLine is not { } line) return;
            line.SelectedLedger = value;
            SyncSingleEntrySides();
            OnPropertyChanged();
            Recalculate();
        }
    }

    /// <summary>
    /// The <c>Particulars</c> rows (the many side) — <see cref="Lines"/> from index 1 onward. A live projection, so
    /// adding or removing a particular is an ordinary line operation and nothing has to be kept in step.
    /// </summary>
    public IReadOnlyList<VoucherLineViewModel> SingleEntryParticulars =>
        Lines.Skip(1).ToList();

    /// <summary>
    /// The Account amount — <b>derived</b>, never typed: it is Σ of the Particulars amounts, which is what makes the
    /// voucher balance by construction. (In Single Entry the operator states only the many side; Tally fills the one
    /// side. Typing it would let the two disagree, and the balance rule would reject the voucher with no obvious
    /// cause.)
    /// </summary>
    public decimal SingleEntryAccountTotal
    {
        get
        {
            var sum = 0m;
            foreach (var l in Lines.Skip(1)) sum += l.ParsedAmount;
            return sum;
        }
    }

    /// <summary>
    /// The polarity reminder shown under the Single-Entry grid. The corpus states it in as many words on each
    /// screen, because the inversion between Payment and Receipt/Contra is the documented trap.
    /// </summary>
    public string SingleEntryModeHint =>
        SingleEntryUnstampedRefusal() is { } unstamped ? unstamped :
        SingleEntryAccountSide == DrCr.Debit
            ? "Single Entry — Account is debited, Particulars are credited."
            : "Single Entry — Account is credited, Particulars are debited.";

    /// <summary>Adds a Particulars row on the correct (non-Account) side.</summary>
    public VoucherLineViewModel AddSingleEntryParticular()
    {
        var line = AddLine(SingleEntryParticularsSide);
        OnPropertyChanged(nameof(SingleEntryParticulars));
        Recalculate();
        return line;
    }

    // =============================================================== settlement pre-load (Phase 10.11 S2 / VL-4)

    /// <summary>
    /// The report as-of a settlement pre-load was validated against, or null on an ordinary voucher. Its presence
    /// is what arms <see cref="SettlementAllocationError"/>; on every hand-keyed voucher this class behaves
    /// exactly as before.
    /// </summary>
    private DateOnly? _settlementAsOf;

    /// <summary>
    /// Pre-loads the bills selected on the Outstandings report as Against-Reference allocations, so the operator
    /// confirms the date, the cash/bank ledger and every per-bill amount and then Accepts — which is what
    /// TallyPrime makes them do anyway [CORPUS-SG p.92 §5.5]. Replaces the deleted Ctrl+B path that posted the
    /// whole thing unasked (register row IV-5).
    ///
    /// <para><b>The Account (cash/bank) side is deliberately left EMPTY.</b> Defaulting it to a ledger named
    /// "Cash" is the defect this slice removes, wearing a new hat.</para>
    ///
    /// <para><b>Two orderings here are load-bearing, and getting either wrong fails silently.</b>
    /// (1) The mode is forced to Single Entry BEFORE anything is stamped: <see cref="SyncSingleEntrySides"/> is
    /// what derives the Account amount from Σ Particulars, and it returns immediately when
    /// <see cref="IsSingleEntry"/> is false — so a pre-load onto the wrong mode leaves the Account line at zero,
    /// Accept greyed, and no explanation on screen. (2) The party ledger is assigned BEFORE its allocations:
    /// assignment fires <see cref="VoucherLineViewModel.SyncBillWise"/>, which seeds one blank New-Ref row on a
    /// bill-wise ledger and CLEARS the collection on a non-bill-wise one, so allocations stamped first are
    /// wiped.</para>
    ///
    /// <para>The blank starter rows are REUSED, never appended beside: the screen opens with one blank Particulars
    /// line and the ledger assignment seeds one blank bill row. A leftover blank is <c>IsBlank</c>, so
    /// <see cref="VoucherLineViewModel.BillSplitOk"/> ignores it silently — it would pass every test while
    /// rendering on screen as an empty row that reads as a bug.</para>
    /// </summary>
    public void PreloadSettlement(SettlementPreload preload)
    {
        ArgumentNullException.ThrowIfNull(preload);
        if (!CanBeSingleEntry)
            throw new InvalidOperationException(
                $"A settlement pre-load needs a Single-Entry cash/bank voucher; '{_type.Name}' has no such layout.");

        Mode = VoucherEntryMode.SingleEntry;   // idempotent — guarantees the derived-Account stamp is live
        _settlementAsOf = preload.AsOf;

        foreach (var party in preload.Parties)
        {
            // A party with NO allocations describes nothing to settle. Skipping it is not just tidiness: the
            // cleanup loop below cannot reach a target of zero (see the note there), and the line it would
            // otherwise leave behind is a zero-amount party row the operator did not ask for.
            if (party.Allocations.Count == 0) continue;

            // Reuse the blank starter Particulars line for the FIRST party actually stamped, then add one per
            // party after it. Keyed on the line still being blank, NOT on the loop index: a skipped empty party
            // at index 0 would leave the starter unconsumed, so an index test would append beside it and strand
            // exactly the stray empty row this reuse exists to prevent.
            var line = Lines.Count > 1 && Lines[1].IsBlank ? Lines[1] : AddSingleEntryParticular();

            line.SelectedLedger = party.Party;   // FIRST — see the ordering note above
            var total = party.Allocations.Sum(a => a.Amount.Amount);
            line.AmountText = MoneyText(total);

            for (var i = 0; i < party.Allocations.Count; i++)
            {
                var allocation = party.Allocations[i];
                var row = i < line.BillAllocations.Count
                    ? line.BillAllocations[i]                                // reuse the seeded blank row
                    : line.AddBillAllocation(BillRefType.AgstRef);
                row.RefType = BillRefType.AgstRef;
                row.Name = allocation.Name;
                row.AmountText = MoneyText(allocation.Amount.Amount);
            }

            // Nothing should be left over, but a stale seed beside stamped rows is exactly the silent-blank-row
            // failure described above — so drop any, rather than trust the arithmetic above.
            //
            // THE SECOND CONDITION IS NOT REDUNDANT. VoucherLineViewModel.RemoveBillAllocation enforces a floor:
            // it RETURNS WITHOUT REMOVING when the line is down to one row. Without `Count > 1` the loop stops
            // making progress the moment it reaches that floor and spins forever on the UI thread — the app would
            // have to be killed. The `continue` above makes a target of zero unreachable today, but the floor is
            // owned by another class and this loop must be safe on its own terms.
            while (line.BillAllocations.Count > party.Allocations.Count && line.BillAllocations.Count > 1)
                line.RemoveBillAllocation(line.BillAllocations[^1]);
        }

        Recalculate();
    }

    private static string MoneyText(decimal value)
        => value.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// Re-validates every Against-Reference row of a PRE-LOADED settlement against the books, returning the
    /// engine's own message on the first failure and null when all is well.
    ///
    /// <para><b>Why this exists at all.</b> <c>BillSettlementService.SettleAndPost</c> was the only caller of
    /// <c>BuildSettlementAllocations</c>, i.e. the only path in the app that ever checked an Agst-Ref against a
    /// genuinely open bill or capped a knock at its pending amount. The in-voucher Bill-wise panel binds the bill
    /// name to a plain <c>TextBox</c> (register defect D5) and <c>VoucherValidator.EnsureBillAllocationsValid</c>
    /// only checks that allocations sum to the line amount — so deleting the posting without this guard would
    /// have made settlement strictly LESS safe than the defect being removed. One transposed character would post
    /// a knock against a bill that does not exist, and <c>Outstandings</c> drops a non-positive pending, so the
    /// real bill stays open while an orphan reference vanishes from the report entirely.</para>
    ///
    /// <para><b>Scope, stated so it is not mistaken for a D5 fix.</b> It arms only on a voucher this class
    /// pre-loaded (<see cref="_settlementAsOf"/> is set). A hand-keyed Receipt with a typed Agst-Ref is validated
    /// no more than before — that is D5's slice, and widening it needs
    /// <c>VoucherValidator.EnsureBillAllocationsValid</c> to take the <c>Company</c> it currently does not.</para>
    ///
    /// <para>The as-of is the report's, captured at pre-load: it is the exact set of open bills the operator was
    /// looking at when they chose. Re-deriving it from the (operator-editable) voucher date would refuse a
    /// legitimate settlement back-dated before the bill was raised.</para>
    /// </summary>
    private string? SettlementAllocationError()
    {
        if (_settlementAsOf is not { } asOf) return null;

        // POOLED PER PARTY, NOT PER LINE. BuildSettlementAllocations caps the knocks naming one bill by their
        // running TOTAL, which only works if it sees them all at once. Validating line-by-line would hand it two
        // separate single-knock batches whenever the operator adds a second Particulars row for the SAME party —
        // each batch passes, and their sum over-settles the bill exactly as two rows on one line would.
        var byParty = new Dictionary<Guid, (DomainLedger Ledger, List<BillSettlementService.Knock> Knocks)>();
        foreach (var line in Lines)
        {
            if (line.SelectedLedger is not { } ledger || !line.IsBillWise) continue;

            var knocks = line.BillAllocations
                .Where(a => a.RefType == BillRefType.AgstRef && !a.IsBlank)
                .Select(a => new BillSettlementService.Knock(
                    (a.Name ?? string.Empty).Trim(), new Money(a.ParsedAmount)))
                .ToList();
            if (knocks.Count == 0) continue;

            if (byParty.TryGetValue(ledger.Id, out var existing)) existing.Knocks.AddRange(knocks);
            else byParty[ledger.Id] = (ledger, knocks);
        }

        var service = new BillSettlementService(_company);
        foreach (var (ledger, knocks) in byParty.Values)
        {
            try { service.BuildSettlementAllocations(ledger, asOf, knocks); }
            catch (InvalidOperationException ex) { return ex.Message; }
        }
        return null;
    }

    /// <summary>Removes a Particulars row (never the Account line, and never below the two-line minimum).</summary>
    public void RemoveSingleEntryParticular(VoucherLineViewModel line)
    {
        if (Lines.Count <= 2 || ReferenceEquals(line, SingleEntryAccountLine)) return;
        Lines.Remove(line);
        OnPropertyChanged(nameof(SingleEntryParticulars));
        Recalculate();
    }

    /// <summary>
    /// Stamps the documented polarity onto the underlying lines and keeps the derived Account amount in step: line 0
    /// takes <see cref="SingleEntryAccountSide"/>, every other line the opposite, and the Account amount becomes
    /// Σ Particulars. A no-op outside Single Entry, so the classic grid keeps full manual control of both sides.
    /// </summary>
    private void SyncSingleEntrySides()
    {
        if (!IsSingleEntry) return;

        // 🔴 NEVER ON AN ALTERING SCREEN THAT DID NOT OPEN IN SINGLE ENTRY (finding L1-02). This stamp is a no-op by
        // construction on a voucher genuinely keyed in Single Entry — which is what SeedAlterationMode tests for —
        // but on one keyed in the Dr/Cr grid it FLIPS every side and REWRITES line 0's amount. One Ctrl+H did
        // exactly that: an expense became an income, cash went UP on a payment, and the replacement still balanced,
        // so nothing downstream objected.
        //
        // The guard is here rather than only on the accept, because the damage is done on the way IN and Ctrl+H
        // does not undo it: OnModeChanged's own comment records that "leaving it simply stops re-stamping, so the
        // lines survive the flip intact" — so a gate that only refused while IsSingleEntry was true would be walked
        // past by pressing Ctrl+H twice. Blocking the stamp itself makes the mode a pure view switch on an altering
        // screen, and AcceptAlteration still refuses to POST from that view (it does not describe the voucher).
        //
        // Wave 19 pc (T2-228): NOT on a memorandum conversion. After the type key the screen is a FRESH entry of the
        // target type (the post is a new voucher, never a Replace), so Ctrl+H into Single Entry stamps the polarity
        // exactly as it does on a fresh Payment / Receipt / Contra; the vendor names no limit on the changes.
        if (IsAlteringInPlace && !_alteringPostedAsSingleEntry) return;

        // Wave 19 pc review R1: nor on a conversion whose memorandum lines cannot be put in Single Entry order without
        // reversing one (see PrepareSingleEntryOrder). The view stays a pure view switch, as L1-02's is, and the
        // conversion is refused from it by name (MemorandumConversionRefusal).
        // Wave 20 qb (T2-234; IV-628): the same on every screen whose stamp is live, a fresh entry included.
        if (_singleEntryUnstamped) return;

        if (_syncingSingleEntry) return;
        _syncingSingleEntry = true;
        try
        {
            for (var i = 0; i < Lines.Count; i++)
                Lines[i].Side = i == 0 ? SingleEntryAccountSide : SingleEntryParticularsSide;

            if (SingleEntryAccountLine is { } account)
            {
                var total = SingleEntryAccountTotal;
                var text = total.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
                if (account.AmountText != text) account.AmountText = text;
            }
        }
        finally
        {
            _syncingSingleEntry = false;
        }
    }

    /// <summary>Re-entrancy guard: stamping a side/amount raises change notifications that re-enter Recalculate.</summary>
    private bool _syncingSingleEntry;

    /// <summary>
    /// Wave 19 pc review R1, widened to fresh entry by wave 20 qb (T2-234; IV-628) — true while the screen is in Single
    /// Entry and its keyed lines could not be put in Single Entry order without reversing one.
    /// <see cref="SyncSingleEntrySides"/> does not stamp while it is set; <see cref="Accept"/>,
    /// <see cref="AcceptAlteration"/> and <see cref="MemorandumConversionRefusal"/> refuse from that view by name.
    /// </summary>
    private bool _singleEntryUnstamped;

    /// <summary>The refusal the last Ctrl+H put on the message line, so leaving the view removes that sentence only.</summary>
    private string? _singleEntryRefusalShown;

    /// <summary>
    /// 🔴 Wave 19 pc review R1 — the Single Entry stamp makes line 0 the Account and puts EVERY other line on the
    /// opposite side. A memorandum arrives on the conversion screen already keyed on the Dr/Cr grid, usually debit
    /// first (Dr Travel / Cr Petty Cash), so one Ctrl+H into Single Entry on a Payment made Travel the Account and
    /// posted Dr Petty Cash / Cr Travel — cash UP on a payment, an expense credited — under a question naming the same
    /// total either way (measured by the reviewer on a reloaded book). That is finding L1-02's defect, whose guard the
    /// conversion route had lifted. Called on every mode change, before the stamp can run: on a conversion entering
    /// Single Entry, the ONE keyed line already on the Account's side is moved to the top, so the stamp reverses
    /// nothing; when there is no such single line (two cash lines, say), the stamp is withheld instead.
    /// <para>🔴 <b>Wave 20 qb (T2-234; IV-628): on EVERY screen whose stamp is live</b> — a fresh Payment, Receipt or
    /// Contra keyed on the Dr/Cr grid had the same two sides reversed by Ctrl+H, and so did a posted Single Entry voucher
    /// given a second Account-side line in the grid while being altered. The vendor describes the two modes of one payment
    /// (<c>help.tallysolutions.com/payments-and-receipts-tally/</c>, last updated November 5, 2026: the cash ledger "under
    /// Account" and the expense "under Particulars"; or "debit the expense" and "Credit the Cash") and is silent on
    /// switching a voucher already keyed, so the rule here is ours: the switch changes no side. A screen altering a
    /// grid-keyed voucher is still left alone entirely (L1-02): its stamp never runs.</para>
    /// <para>When NO keyed line is on the Account's side yet (only the expense was keyed), a blank line goes to the top
    /// as the Account still to be picked.</para>
    /// </summary>
    private void PrepareSingleEntryOrder()
    {
        _singleEntryUnstamped = false;
        if (!IsSingleEntry || (IsAlteringInPlace && !_alteringPostedAsSingleEntry)) return;

        // A line with no ledger and no amount states nothing: a fresh screen's Account line opens with a derived "0.00".
        static bool Unkeyed(VoucherLineViewModel l) => l.IsBlank || (l.SelectedLedger is null && l.AmountText == "0.00");
        bool InOrder() => Lines.Select((l, i) => (l, i)).All(x =>
            Unkeyed(x.l) || x.l.Side == (x.i == 0 ? SingleEntryAccountSide : SingleEntryParticularsSide));

        if (!InOrder())
        {
            var onAccountSide = Lines.Where(l => !Unkeyed(l) && l.Side == SingleEntryAccountSide).ToList();
            if (onAccountSide.Count > 1)
            {
                _singleEntryUnstamped = true;
                return;
            }
            // The one keyed line on the Account's side, or (every keyed line being a particular) an unkeyed one: once it is
            // on top the polarity holds, so the stamp can only write what is already right.
            var account = onAccountSide.SingleOrDefault() ?? Lines.FirstOrDefault(Unkeyed) ?? AddLine(SingleEntryAccountSide);
            Lines.Move(Lines.IndexOf(account), 0);
        }

        // A derived "0.00" left on a line that is no longer the Account would read as a half-filled particular.
        _syncingSingleEntry = true;   // the write re-enters Recalculate; the stamp waits for the whole order
        try
        {
            foreach (var l in Lines.Skip(1).Where(Unkeyed)) l.AmountText = string.Empty;
        }
        finally { _syncingSingleEntry = false; }
    }

    /// <summary>Why a voucher whose keyed lines have more than one line on the Account's side is not accepted from Single
    /// Entry (T2-234; IV-628), or null.</summary>
    private string? SingleEntryUnstampedRefusal() =>
        IsSingleEntry && _singleEntryUnstamped
            ? $"Single Entry has one Account, on the {(SingleEntryAccountSide == DrCr.Credit ? "Cr" : "Dr")} side of a "
              + $"{_type.Name}. This voucher has more than one line on that side, so it cannot be shown in Single Entry "
              + "without reversing a line. No side was changed. Press Ctrl+H to go back to the Dr/Cr grid."
            : null;

    /// <summary>Removes a line (keeping a minimum of two); recomputes the balance.</summary>
    public void RemoveLine(VoucherLineViewModel line)
    {
        if (Lines.Count <= 2) return;
        Lines.Remove(line);
        Recalculate();
    }

    /// <summary>Adds a bill-wise allocation row to a line (the sub-panel "+ Add bill" button).</summary>
    public void AddBillAllocation(VoucherLineViewModel line)
    {
        line.AddBillAllocation();
        Recalculate();
    }

    /// <summary>Adds a cost-allocation row to a line (the sub-panel "+ Add centre" button).</summary>
    public void AddCostAllocation(VoucherLineViewModel line)
    {
        line.AddCostAllocation();
        Recalculate();
    }

    /// <summary>Recomputes Σ Dr, Σ Cr, the difference indicator, and whether Accept is allowed.</summary>
    public void Recalculate()
    {
        // 🔴 S5b — inert while a posted voucher is being re-keyed line by line. In Single Entry this method stamps
        // line 0's amount to Σ of the remaining lines, so running it against a half-built collection would zero the
        // account line before the rest of the voucher existed. RehydrateFrom calls it once, at the end.
        if (_rehydrating) return;

        // TDS withholding panel (Phase 7 slice 2): refresh first so it is cleared in item-invoice mode too (the
        // helper self-gates via TdsPossible, which is false when item-invoice is on). Cheap + pure.
        UpdateTdsPanel();

        // RCM panel (Phase 9 slice 2): likewise self-gates via RcmPossible (false in item-invoice mode / GST off), and
        // is deliberately side-effect-free — see UpdateRcmPanel's note on why it never previews through the builder.
        UpdateRcmPanel();

        // §34 advisory (Phase 9 slice 2b): the 30-Nov cut-off is a function of the VOUCHER DATE, so it must refresh
        // whenever the date does — not only when a §34 field is touched. Wired only to its own field handlers, it went
        // stale on a re-date and kept asserting "within the limit" on a note Accept would refuse. Self-gates on
        // ShowSection34Details and is pure, so it is a no-op on every other screen (ER-13).
        UpdateSection34Panel();

        // In item-invoice mode the plain Dr/Cr grid is not the Accept gate — the item-invoice indicators are
        // (a change to the always-present blank starter lines must not clobber that gate).
        if (IsItemInvoice) { RecalculateItemInvoice(); return; }

        // Likewise in accounting-invoice (service) mode: the Particulars grid is the Accept gate, not the plain
        // Dr/Cr grid. BLOCKER-1 — without this route Recalculate() falls through to the plain-grid branch and stomps
        // CanAccept to false from the empty starter Lines, permanently disabling Accept in accounting mode.
        if (IsAccountingInvoice) { RecalculateAccountingInvoice(); return; }

        // G-6: Single Entry keeps posting through THIS branch (it is a re-render of the same Lines), so all it needs
        // is the polarity + derived-Account stamp before the totals are summed. Ordering matters: the Account amount
        // is Σ Particulars, so stamping it first is what makes the balance check below pass by construction.
        SyncSingleEntrySides();

        decimal dr = 0m, cr = 0m;
        foreach (var l in Lines)
        {
            if (l.Side == DrCr.Debit) dr += l.ParsedAmount;
            else cr += l.ParsedAmount;
        }

        TotalDebitText = IndianFormat.AmountAlways(dr);
        TotalCreditText = IndianFormat.AmountAlways(cr);

        var diff = dr - cr;
        IsBalanced = diff == 0m && dr > 0m;

        if (diff == 0m)
            DifferenceText = dr > 0m ? "Balanced" : "Nil";
        else if (diff > 0m)
            DifferenceText = $"Debit short/Credit excess by {IndianFormat.AmountAlways(Math.Abs(diff))}";
        else
            DifferenceText = $"Credit short/Debit excess by {IndianFormat.AmountAlways(Math.Abs(diff))}";

        // Accept requires: at least two complete lines, no half-filled row, balanced (>0), and — for any
        // bill-wise / cost-applicable line — a valid split (allocations sum to the line amount; cost is
        // optional but, once touched, must sum exactly).
        var completeLines = Lines.Count(l => l.IsComplete);
        var hasHalfFilledRow = Lines.Any(l => !l.IsBlank && !l.IsComplete);
        var billSplitsOk = Lines.Where(l => l.IsComplete).All(l => l.BillSplitOk);
        var costSplitsOk = Lines.Where(l => l.IsComplete).All(l => l.CostSplitOk);
        CanAccept = IsBalanced && completeLines >= 2 && !hasHalfFilledRow && billSplitsOk && costSplitsOk
                    && SingleEntryUnstampedRefusal() is null;

        // On a PRE-LOADED settlement only, an Agst-Ref must still name a genuinely open bill and must not exceed
        // its pending amount — the check SettleAndPost used to be the sole owner of (see SettlementAllocationError).
        // A no-op on every hand-keyed voucher, so nothing else in the app changes shape.
        if (CanAccept && SettlementAllocationError() is not null) CanAccept = false;
    }

    // =============================================================== TDS withholding (catalog §13; Phase 7 slice 2)

    /// <summary>The <b>shape</b> of a potential TDS withholding on the plain grid: a complete <i>Is-TDS-Applicable</i>
    /// expense/purchase <b>debit</b> leg (which drives applicability AND the default section) plus a complete
    /// deductee-party <b>credit</b> line (positive amount = the gross obligation). When the shape holds the panel
    /// shows; the operator may still decline via the "Not Applicable" sentinel.</summary>
    /// <param name="PartyLine">The plain-grid party line the carve-out replaces. <b>Null in accounting-invoice
    /// mode</b> (G-7), where the party leg is DERIVED at Accept rather than typed — the accounting Accept path
    /// applies the carve-out to the leg it builds instead of matching a grid row by reference.</param>
    private readonly record struct TdsShape(
        VoucherLineViewModel? PartyLine, DomainLedger Deductee, Money Gross, DomainLedger Expense);

    /// <summary>The resolved context of a <b>firing</b> TDS withholding: the deductee party's Cr line, the deductee
    /// ledger, the gross obligation, and the Nature of Payment (section) — resolved from the EXPENSE ledger's default
    /// (or the operator's override), never the party's default.</summary>
    private readonly record struct TdsContext(
        VoucherLineViewModel? PartyLine, DomainLedger Deductee, Money Gross, NatureOfPayment Nature);

    /// <summary>True when TDS could apply on this screen: TDS is enabled, this is a plain-grid Payment/Journal/
    /// Purchase (never item-invoice). The concrete applicability (an Is-TDS-Applicable expense Dr leg + a deductee
    /// party Cr leg) is tested in <see cref="DetectTdsShape"/>; when absent the voucher posts byte-identically (ER-13).</summary>
    private bool TdsPossible =>
        _company.TdsEnabled
        && !IsItemInvoice
        && _type.BaseType is VoucherBaseType.Payment or VoucherBaseType.Journal or VoucherBaseType.Purchase;

    /// <summary>Whether a Cr-side ledger is a TDS <b>deductee</b> party — per its documented meaning it carries a
    /// <see cref="Ledger.DeducteeType"/> (legal status). This is deliberately NOT the expense ledger's
    /// <see cref="Ledger.TdsApplicable"/> flag (that gates the Dr/expense leg): the party drives only the RATE
    /// (PAN present ⇒ with-PAN, no PAN ⇒ 20% / 5% for 194Q), never applicability or the section.</summary>
    private static bool IsDeducteeLedger(DomainLedger l) => l.DeducteeType is not null;

    /// <summary>True when the operator has <b>declined</b> TDS on this voucher via the "Not Applicable" sentinel.</summary>
    private bool IsTdsDeclined => SelectedTdsNature is { } s && ReferenceEquals(s, TdsNotApplicable);

    /// <summary>
    /// Detects the TDS <b>shape</b> on the current plain grid (the panel-visibility gate): on a TDS-enabled
    /// Payment/Journal/Purchase, at least one complete <i>Is-TDS-Applicable</i> expense/purchase <b>debit</b> leg
    /// AND a complete deductee-party <b>credit</b> line with a positive gross. A non-TDS expense paid to a deductee
    /// (no Is-TDS-Applicable Dr leg) does <b>not</b> qualify — no withholding. Returns <c>null</c> ⇒ the panel hides
    /// and the voucher posts byte-identically (ER-13).
    /// </summary>
    private TdsShape? DetectTdsShape()
    {
        if (!TdsPossible) return null;

        // G-7: in accounting-invoice mode the plain grid is EMPTY — the expense legs are the Particulars lines and
        // the party is the header party. Reading Lines here is exactly what dropped the §194J carve-out.
        if (IsAccountingInvoice) return DetectAccountingTdsShape();

        // The EXPENSE (Dr) leg drives applicability: a complete debit line whose ledger is *Is TDS Applicable*.
        var expenseLine = Lines.FirstOrDefault(l =>
            l.IsComplete && l.Side == DrCr.Debit && l.SelectedLedger is { TdsApplicable: true });
        if (expenseLine is null) return null; // no Is-TDS-Applicable expense leg ⇒ no withholding

        // The PARTY (Cr) leg must be a deductee (carries a DeducteeType); it drives only the rate, not the section.
        var partyLine = Lines.FirstOrDefault(l =>
            l.IsComplete && l.Side == DrCr.Credit && l.SelectedLedger is { } led && IsDeducteeLedger(led));
        if (partyLine is null) return null;

        var gross = new Money(partyLine.ParsedAmount);
        if (gross.Amount <= 0m) return null;

        return new TdsShape(partyLine, partyLine.SelectedLedger!, gross, expenseLine.SelectedLedger!);
    }

    /// <summary>
    /// G-7 — the TDS shape on a <b>Purchase accounting invoice</b>, read from the Particulars lines instead of the
    /// (empty) plain grid. The mapping is exact:
    /// <list type="bullet">
    ///   <item>the EXPENSE Dr legs are the complete Particulars lines — applicability and the default section come
    ///     from the first one flagged <see cref="Ledger.TdsApplicable"/>, exactly as on the grid;</item>
    ///   <item>the deductee party is the header party (it carries a <see cref="Ledger.DeducteeType"/>);</item>
    ///   <item>the gross obligation is the party total the derived Cr leg will carry (taxable + GST + cess) — the
    ///     party is obliged to be paid the tax-inclusive invoice, and the withholding is then assessed on the
    ///     GST-EXCLUSIVE base separately (<see cref="AssessableExGst"/>, CBDT Circular 23/2017).</item>
    /// </list>
    /// A <b>Sales</b> accounting invoice returns null: withholding is the purchaser's obligation, never the
    /// seller's, so the Sales arm of this mode is untouched by the rewire (ER-13).
    /// </summary>
    private TdsShape? DetectAccountingTdsShape()
    {
        if (!IsPurchaseInvoice) return null;
        if (SelectedParty?.Ledger is not { } party || !IsDeducteeLedger(party)) return null;

        var expense = AccountingInvoiceLines
            .FirstOrDefault(l => l.IsComplete && l.SelectedLedger is { TdsApplicable: true })?.SelectedLedger;
        if (expense is null) return null; // no Is-TDS-Applicable Particulars line ⇒ no withholding

        var gross = AccountingInvoicePartyAmount();
        if (gross.Amount <= 0m) return null;

        return new TdsShape(PartyLine: null, party, gross, expense);
    }

    /// <summary>Σ of the complete Particulars lines — the accounting invoice's taxable (GST-exclusive) value.</summary>
    private Money AccountingInvoiceTaxable()
    {
        var sum = 0m;
        foreach (var l in AccountingInvoiceLines)
            if (l.IsComplete && l.ParsedAmount is { } a) sum += a;
        return new Money(sum);
    }

    /// <summary>
    /// The amount the derived party leg of an accounting invoice will carry: taxable + GST + cess. Pure and
    /// exception-safe — an unresolvable GST input falls back to the bare taxable value here and is refused with a
    /// friendly message by the Accept path, which re-runs the same compute.
    /// </summary>
    private Money AccountingInvoicePartyAmount()
    {
        var taxable = AccountingInvoiceTaxable();
        if (!IsAccountingGstInvoice) return taxable;
        try
        {
            if (ComputeAccountingInvoiceGst() is not { HasUnresolved: false } gst) return taxable;
            return new Money(taxable.Amount + gst.Tax.TotalTax.Amount + gst.Tax.TotalCess.Amount);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            return taxable;
        }
    }

    /// <summary>
    /// Resolves the <b>firing</b> TDS context from the shape: <c>null</c> when there is no shape or the operator
    /// declined via "Not Applicable"; otherwise the Nature of Payment comes from the operator's override, else the
    /// EXPENSE ledger's default section (<see cref="DefaultNatureFor"/>) — never the party's default. Drives the
    /// carve-out on Accept; <c>null</c> ⇒ byte-identical posting (ER-13).
    /// </summary>
    private TdsContext? DetectTdsContext()
    {
        if (DetectTdsShape() is not { } shape) return null;
        if (IsTdsDeclined) return null; // operator chose "Not Applicable"

        var nature = SelectedTdsNature is { } sel && !ReferenceEquals(sel, TdsNotApplicable)
            ? sel
            : DefaultNatureFor(shape.Expense);
        if (nature is null) return null;

        return new TdsContext(shape.PartyLine, shape.Deductee, shape.Gross, nature);
    }

    /// <summary>The default Nature of Payment resolved from the <b>expense</b> ledger's own default section
    /// (<see cref="Ledger.TdsNatureOfPaymentId"/>) — the section is expense-driven. When the expense ledger has no
    /// default, a sensible fallback to the first seeded nature (operator-selectable in the panel), but <b>never</b>
    /// the party's default. <c>null</c> only when no nature exists at all.</summary>
    private NatureOfPayment? DefaultNatureFor(DomainLedger expense)
    {
        if (expense.TdsNatureOfPaymentId is { } id && _company.FindNatureOfPayment(id) is { } n) return n;
        return _company.NaturesOfPayment.FirstOrDefault();
    }

    /// <summary>
    /// The <b>GST-exclusive</b> assessable base for the current plain grid (CBDT Circular 23/2017 — TDS is computed
    /// on the value excluding GST): the sum of the complete <b>debit</b> (expense/purchase) lines, EXCLUDING any leg
    /// that posts to a <b>Duties &amp; Taxes</b> ledger (the Input CGST/SGST/IGST legs of a GST bill booked through a
    /// Journal). Equals the party's gross obligation when no GST leg is on the grid, so a plain non-GST voucher is
    /// unchanged; when Input-GST debit lines are present it nets them out so TDS is not over-withheld on the tax.
    /// </summary>
    private Money AssessableExGst()
    {
        // G-7: on an accounting invoice the Particulars lines are ALREADY GST-exclusive — the tax legs are derived
        // additively and never appear as Particulars rows — so the taxable total IS the assessable base. Reading
        // the empty plain grid here would have assessed TDS on ₹0.
        if (IsAccountingInvoice) return AccountingInvoiceTaxable();

        var sum = 0m;
        foreach (var l in Lines.Where(l => l.IsComplete && l.Side == DrCr.Debit))
            if (l.SelectedLedger is { } led && !ClassificationRules.IsDutiesAndTaxesLedger(led, _company))
                sum += l.ParsedAmount;
        return new Money(sum);
    }

    /// <summary>
    /// Refreshes the TDS withholding panel from the SAME <see cref="TdsService.BuildCarveOut"/> the accept path
    /// uses (ER-4): resolves the deduction on the deductee's gross obligation, with the TDS assessed on the
    /// <b>GST-exclusive</b> base (<see cref="AssessableExGst"/> — Input GST debit legs netted out, Circular
    /// 23/2017), and surfaces the section, rate, withheld amount and net payable.
    /// A no-op (panel hidden, figures cleared) when no TDS applies, so a non-TDS voucher is byte-identical (ER-13).
    /// Re-entrancy-guarded: auto-defaulting the nature selector raises a change notification.
    /// </summary>
    private void UpdateTdsPanel()
    {
        if (_updatingTds) return;
        _updatingTds = true;
        try
        {
            if (DetectTdsShape() is not { } shape)
            {
                ShowTdsPanel = false;
                TdsSectionText = string.Empty;
                TdsRateText = string.Empty;
                TdsAmountText = "0.00";
                TdsNetPayableText = "0.00";
                TdsSummary = string.Empty;
                return;
            }

            // The shape holds ⇒ the panel shows (the operator may still decline via "Not Applicable").
            ShowTdsPanel = true;

            // Default the selector to the EXPENSE ledger's section on first sight (only when unset — any override,
            // including the "Not Applicable" decline, sticks).
            if (SelectedTdsNature is null) SelectedTdsNature = DefaultNatureFor(shape.Expense);

            if (DetectTdsContext() is not { } ctx)
            {
                // Declined ("Not Applicable") or no nature to resolve — show a zeroed, byte-identical-posting state
                // (the full gross is payable) while keeping the panel visible so the operator can re-enable TDS.
                TdsSectionText = string.Empty;
                TdsRateText = string.Empty;
                TdsAmountText = "0.00";
                TdsNetPayableText = IndianFormat.AmountAlways(shape.Gross.Amount);
                TdsSummary = $"TDS not applied — full ₹{IndianFormat.AmountAlways(shape.Gross.Amount)} " +
                             $"payable to {shape.Deductee.Name}.";
                return;
            }

            TdsService.CarveOut carve;
            try
            {
                // 🔴 ON AN ALTERING SCREEN THE PANEL MUST EXCLUDE THE VOUCHER'S OWN POSTED ASSESSMENT, exactly
                // as the accept path does (ER-4: one engine, and one set of arguments to it). Without this the panel
                // read the voucher back as its own "prior": a below-threshold 30,000.30 fee re-opened showing
                // "TDS 194J(b) @ 10%: 3,000.00 withheld - Net payable 27,000.30" while AcceptAlteration posted the
                // full gross and no payable leg at all. The figure was on screen before any keystroke, because
                // RehydrateFrom ends in Recalculate().
                carve = _tds.BuildCarveOut(
                    ctx.Gross, AssessableExGst(), ctx.Nature, ctx.Deductee, Date, AlterationProjectionMarker,
                    postedRateBasisPoints: AlterationPostedTdsRateBasisPoints,
                    postedAssessableValue: AlterationPostedTds?.AssessableValue,
                    postedTdsAmount: AlterationPostedTds?.TdsAmount);
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
            {
                // e.g. a not-paisa-exact typed amount, or TDS ≥ obligation — hide the panel rather than crash.
                ShowTdsPanel = false;
                return;
            }

            var w = carve.Withholding;
            ShowTdsPanel = true;
            TdsSectionText = ctx.Nature.SectionCode;
            TdsRateText = (w.RateBasisPoints / 100m).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)
                          + "%" + (w.PanApplied ? string.Empty : " (No PAN)");
            TdsAmountText = IndianFormat.AmountAlways(carve.TdsAmount.Amount);
            TdsNetPayableText = IndianFormat.AmountAlways(carve.NetPartyAmount.Amount);
            TdsSummary = carve.Applies
                ? $"TDS {ctx.Nature.SectionCode} @ {TdsRateText}: ₹{TdsAmountText} withheld · " +
                  $"Net payable to {ctx.Deductee.Name} ₹{TdsNetPayableText}"
                // T2-188 (wave 15, track kb): a declared transporter with a PAN under a nature whose F12 Allow
                // transporter category is on is EXEMPT, not below threshold — saying "below threshold" would tell the
                // operator a deduction arrives once the aggregate crosses it, which it never does (IV-443).
                : w.ExemptInLieuOfPan
                ? $"{ctx.Nature.SectionCode}: transporter with PAN — no TDS (Exempt in lieu of PAN), full " +
                  $"₹{IndianFormat.AmountAlways(ctx.Gross.Amount)} payable to {ctx.Deductee.Name}"
                : $"{ctx.Nature.SectionCode}: below threshold — no TDS, full " +
                  $"₹{IndianFormat.AmountAlways(ctx.Gross.Amount)} payable to {ctx.Deductee.Name}";
        }
        finally
        {
            _updatingTds = false;
        }
    }

    /// <summary>
    /// The voucher whose POSTING MOMENT the cumulative-FY threshold projection must be taken at — the voucher being
    /// altered, or <c>null</c> on a fresh entry screen (there is nothing to exclude: the voucher is not in the book
    /// yet). Every <see cref="TdsService.BuildCarveOut"/> call on this screen passes it, so the panel, the bill-wise
    /// preview and the accept path cannot disagree about which transactions count towards the threshold.
    /// </summary>
    private Guid? AlterationProjectionMarker => IsAlteringInPlace ? _alteringVoucherId : null;   // nb review: a memo conversion posts a FRESH voucher (PostAndSave passes none), so its panel projects the whole book too

    /// <summary>
    /// 🔴 <b>The rate the voucher being altered was POSTED with</b> — read straight off its own stamped
    /// <c>TdsLineTax.RateBasisPoints</c>; <c>null</c> on a fresh entry screen. Handed to every
    /// <see cref="TdsService.BuildCarveOut"/> call on this screen so the advisory panel, the bill-wise net preview
    /// and the accept path cannot disagree about a <b>grandfathered §194C rate</b> (ER-4: one engine, one set of
    /// arguments to it). Without it the panel would read "§194C @ 2%" while Accept posted 1% — exactly the class
    /// of defect <c>VoucherAlterDerivedLegDriftTests.The_withholding_panel_on_an_altering_screen_states_what_accept
    /// _will_post</c> exists to catch.
    /// <para>The ACCEPT path does not use this property: <see cref="ApplyReCarve"/> passes
    /// <c>pin.RateBasisPoints</c>, which <c>VoucherAlterationDerivedLegs.Invert</c> already read off the posted
    /// voucher and validated on the way in. Both are the same number by construction; the pin is the stronger
    /// source, so the path that moves money uses it.</para>
    /// </summary>
    private int? AlterationPostedTdsRateBasisPoints => AlterationPostedTds?.RateBasisPoints;

    /// <summary>
    /// 🔴 <b>The withholding detail the voucher being altered was POSTED with</b> — its stamped
    /// <see cref="TdsLineTax"/>, or <c>null</c> on a fresh entry screen. It carries three facts about the voucher
    /// that the engine needs and cannot recover for itself: the rate it was posted at (the <b>§194C</b>
    /// grandfathering carrier) and the assessable base and TDS amount it was posted with (together the
    /// <b>§194-I</b> one — see <c>TdsService.GrandfatheredLiability</c>). Every
    /// <see cref="TdsService.BuildCarveOut"/> call on this screen feeds all three, so the advisory panel, the
    /// bill-wise net preview and the accept path cannot disagree (ER-4: one engine, one set of arguments).
    /// </summary>
    private TdsLineTax? AlterationPostedTds =>
        IsAlteringInPlace ? PostedTdsDetail(_company.FindVoucher(_alteringVoucherId)) : null;

    /// <summary>The one <see cref="TdsLineTax"/> a posted voucher carries (on the TDS-Payable leg when it
    /// withheld, on the party leg when it was assessed below threshold); <c>null</c> when it carries none.</summary>
    private static TdsLineTax? PostedTdsDetail(Voucher? posted) =>
        posted?.Lines.Select(l => l.Tds).FirstOrDefault(t => t is not null);

    /// <summary>
    /// The deductee's grid row as an <see cref="EntryLine"/> — ledger, amount, side and every keyed child. Handed to
    /// <see cref="TdsService.BuildCarveOut"/> so the derived party leg keeps the bill-wise / cost-centre / bank /
    /// forex detail instead of the carve destroying it (both accept paths SPLICE the derived leg over this whole
    /// row, so anything the builder does not put back is gone).
    /// </summary>
    private static EntryLine? KeyedPartyTemplate(VoucherLineViewModel? line)
    {
        // Null on the accounting-invoice path, where the party leg is BUILT rather than keyed on a grid row (its
        // bill-wise panel is already targeted at the net, so there is nothing to carry and nothing to re-derive).
        if (line?.SelectedLedger is null) return null;
        var bills = line.ToBillAllocations();
        var costs = line.ToCostAllocations();
        return new EntryLine(
            line.SelectedLedger.Id, new Money(line.ParsedAmount), line.Side,
            bills.Count > 0 ? bills : null,
            costs.Count > 0 ? costs : null,
            line.ToBankAllocation(),
            line.ToForexInfo(),
            narration: line.ToLineNarration());
    }

    /// <summary>The operator changing the TDS section re-computes the deduction (unless the change came from the
    /// auto-default inside <see cref="UpdateTdsPanel"/>, which is guarded to avoid re-entrancy).</summary>
    partial void OnSelectedTdsNatureChanged(NatureOfPayment? value)
    {
        if (_updatingTds) return;
        Recalculate();
    }

    // =============================================================== RCM inward supply (catalog §12; Phase 9 slice 2; RQ-3/RQ-7/RQ-8/RQ-11)

    /// <summary>Re-entrancy guard for the RCM panel refresh (auto-defaulting the supply-kind selector raises a change
    /// notification that would re-enter <see cref="Recalculate"/>); mirrors <see cref="_updatingTds"/>.</summary>
    private bool _updatingRcm;

    /// <summary>
    /// The inward-supply routing choices for the RCM panel (RQ-11). <b>Import of goods is deliberately absent</b>: it is
    /// never a reverse-charge supply (IGST is paid at customs on the Bill of Entry → GSTR-3B 4A(1)) and
    /// <see cref="RcmService.BuildReverseCharge"/> hard-fails on it — offering it could only ever earn a refusal.
    /// The list leads with the <see cref="RcmNotApplicable"/> decline sentinel.
    /// </summary>
    public ObservableCollection<RcmSupplyKindOption> RcmSupplyKinds { get; } = new();

    /// <summary>The "Not Applicable" decline sentinel — the mirror of the TDS picker's own. Identified by its null
    /// <see cref="RcmSupplyKindOption.Kind"/>; per-screen (never shared) so one voucher's decline cannot leak into
    /// another's.</summary>
    public RcmSupplyKindOption RcmNotApplicable { get; } = new()
    {
        Kind = null,
        Display = "◦ Not Applicable — forward charge / not a supply",
    };

    /// <summary>The ordinary domestic routing — the DEFAULT selection whenever an RCM shape appears.</summary>
    private RcmSupplyKindOption RcmDomestic { get; } = new()
    {
        Kind = RcmService.SupplyKind.Domestic,
        Display = "Domestic inward supply (§9(3) / §9(4))",
    };

    /// <summary>The chosen inward-supply routing — Domestic (RCM by place of supply) or Import of services (always
    /// IGST, §5(3)). Changing it re-resolves applicability through the engine.</summary>
    [ObservableProperty] private RcmSupplyKindOption? _selectedRcmSupplyKind;

    /// <summary>
    /// §9(4) — true iff <b>we</b> (the recipient) are a real-estate <b>promoter</b>, the sole surviving §9(4) trigger
    /// (Notn 7/2019). Default false, matching the engine default, so the blanket §9(4) stays OFF (RQ-3).
    /// </summary>
    [ObservableProperty] private bool _rcmRecipientIsPromoter;

    /// <summary>True iff <b>we</b> (the recipient) are a <b>body corporate</b> — drives the recipient qualifier on the
    /// GTA / security / renting-of-motor-vehicle categories. Defaults to true, matching the engine default.</summary>
    [ObservableProperty] private bool _rcmRecipientIsBodyCorporate = true;

    /// <summary>Rule 47A — generate a <b>self-invoice</b> for this inward supply on accept. A <b>registered</b> supplier
    /// issues its own tax invoice, so the engine declines (and the message says so) rather than raising a bogus one.</summary>
    [ObservableProperty] private bool _generateRcmSelfInvoice;

    /// <summary>Rule 52 — generate a <b>payment voucher</b> for this reverse-charge supplier payment on accept.</summary>
    [ObservableProperty] private bool _generateRcmPaymentVoucher;

    /// <summary>
    /// True when the RCM panel is shown: GST is enabled, this is a plain-grid Purchase/Journal (never an item invoice),
    /// and the grid holds a complete <i>reverse-charge-applicable</i> expense (Dr) line plus a complete supplier (Cr)
    /// line. Off ⇒ the panel is hidden and the voucher posts byte-identically (ER-13).
    /// </summary>
    [ObservableProperty] private bool _showRcmPanel;

    /// <summary>"Yes — reverse charge applies" / "No — forward charge" for the panel header.</summary>
    [ObservableProperty] private string _rcmAppliesText = string.Empty;

    /// <summary>The matched notified category (or "Import of services — §5(3)"); empty when RCM does not apply.</summary>
    [ObservableProperty] private string _rcmCategoryText = string.Empty;

    /// <summary>The resolved integrated RCM rate for the panel (e.g. "18%"); empty when RCM does not apply.</summary>
    [ObservableProperty] private string _rcmRateText = string.Empty;

    /// <summary>The resolved place-of-supply routing ("Inter-State (IGST)" / "Intra-State (CGST+SGST)").</summary>
    [ObservableProperty] private string _rcmPosText = string.Empty;

    /// <summary>The self-accounted RCM tax (paisa-exact display) — the amount of BOTH legs of the dual pair. This is the
    /// <b>total</b> cash liability, Compensation Cess included (<see cref="RcmCessText"/> breaks the cess out).</summary>
    [ObservableProperty] private string _rcmTaxText = "0.00";

    /// <summary>True when this reverse-charge supply bears Compensation Cess — the cess line shows only then (ER-13).</summary>
    [ObservableProperty] private bool _showRcmCess;

    /// <summary>The self-accounted RCM Compensation Cess (paisa-exact display); "0.00" when the supply bears none.</summary>
    [ObservableProperty] private string _rcmCessText = "0.00";

    /// <summary>The one-line human summary of the dual leg shown under the panel figures.</summary>
    [ObservableProperty] private string _rcmSummary = string.Empty;

    /// <summary>One reverse-charge <b>leg</b>: a distinct <i>ReverseChargeApplicable</i> expense ledger (whose GST block
    /// drives applicability, the rate and the category) and the assessable value booked to it on this voucher.</summary>
    private readonly record struct RcmLeg(DomainLedger Expense, Money Taxable);

    /// <summary>The <b>shape</b> of a potential reverse-charge inward supply on the plain grid: <b>every</b> complete
    /// <i>ReverseChargeApplicable</i> expense/purchase <b>debit</b> leg (the supplier charges no tax, so each Dr expense
    /// IS its own assessable value), plus the complete <b>supplier</b> credit line they were bought from.
    /// <para>
    /// <see cref="Legs"/> is a SET, not a single leg: one supplier invoice routinely carries two notified heads (legal
    /// @18% + GTA @5%), and each attracts its own dual leg at its own rate. Taking only the first silently
    /// under-collected the cash-only §49(4) liability on the rest.
    /// </para></summary>
    /// <param name="PartyLine">The plain-grid supplier line. <b>Null in accounting-invoice mode</b> (G-7), where the
    /// supplier is the header party and no grid row exists.</param>
    private readonly record struct RcmShape(
        IReadOnlyList<RcmLeg> Legs, VoucherLineViewModel? PartyLine, DomainLedger Party)
    {
        /// <summary>The total assessable value across every reverse-charge leg (the panel's headline base).</summary>
        public Money Taxable => Legs.Aggregate(Money.Zero, (a, l) => a + l.Taxable);
    }

    /// <summary>True when reverse charge could apply on this screen: GST is enabled and this is a plain-grid
    /// Purchase/Journal. The concrete applicability (an RCM-flagged expense Dr leg + a supplier Cr leg + a matching
    /// notified category on the date) is tested by <see cref="DetectRcmShape"/> + the engine's own
    /// <see cref="RcmService.Resolve"/>; absent either, the voucher posts byte-identically (ER-13).</summary>
    private bool RcmPossible =>
        _company.GstEnabled
        && !IsItemInvoice
        && _type.BaseType is VoucherBaseType.Purchase or VoucherBaseType.Journal;

    /// <summary>
    /// Whether a Cr-side ledger is a genuine <b>supplier</b>: it carries party GST details, or it sits under <b>Sundry
    /// Creditors</b> (the payables nature — the same test the rest of the app uses to identify a party, mirroring
    /// <see cref="PosBillingViewModel"/>'s Sundry-Debtors lookup).
    /// <para>
    /// This deliberately rejects "any complete credit line". A reverse-charge supply is a supply <i>from a supplier</i>;
    /// without one there is nothing to self-account against. Accepting any credit leg meant a plain accrual Journal
    /// (Dr Expense / Cr Outstanding Expenses) — which has no supplier on it at all — silently posted a cash-only §49(4)
    /// liability against an accrual head. A false posting on an ORDINARY voucher is the worst failure this screen has.
    /// </para>
    /// </summary>
    private bool IsSupplierLedger(DomainLedger l) =>
        l.PartyGst is not null
        || ClassificationRules.GroupIsUnder(l.GroupId, "Sundry Creditors", _company);

    /// <summary>True when the operator has <b>declined</b> reverse charge on this voucher via the "Not Applicable"
    /// sentinel — the mirror of <see cref="IsTdsDeclined"/>. The screen cannot know every reason a notified-looking
    /// inward supply is really forward charge, so the decline must exist and must post nothing.</summary>
    private bool IsRcmDeclined => SelectedRcmSupplyKind is { Kind: null };

    /// <summary>
    /// Detects the reverse-charge <b>shape</b> on the current plain grid (the panel-visibility gate): <b>every</b>
    /// complete debit leg whose ledger's GST block is flagged
    /// <see cref="StockItemGstDetails.ReverseChargeApplicable"/> — the master flag, exactly mirroring TDS's
    /// <c>TdsApplicable</c> gate — plus a complete <b>supplier</b> (Cr) line. A company with no RCM-flagged ledger, or a
    /// voucher with no supplier on it, never sees the panel (ER-13). Note the flag only makes the panel <i>visible</i>:
    /// whether RCM actually fires is the engine's call (a matching effective category + qualifiers).
    /// </summary>
    private RcmShape? DetectRcmShape()
    {
        if (!RcmPossible) return null;

        // G-7: same rewire as TDS — in accounting-invoice mode the expense legs are the Particulars lines and the
        // supplier is the header party. Reading Lines here made RCM mis-evaluate to "no shape" on every service
        // purchase, silently under-collecting the cash-only §49(4) liability.
        if (IsAccountingInvoice) return DetectAccountingRcmShape();

        // The EXPENSE (Dr) legs drive applicability, the rate and the category — their GST block is what Resolve reads.
        // Grouped by ledger so one head booked across several lines is ONE dual leg on the summed value, while distinct
        // heads (each with its own notified rate) keep their own.
        var legs = Lines
            .Where(l => l.IsComplete && l.Side == DrCr.Debit
                        && l.SelectedLedger is { SalesPurchaseGst.ReverseChargeApplicable: true })
            .GroupBy(l => l.SelectedLedger!.Id)
            .Select(g => new RcmLeg(g.First().SelectedLedger!, new Money(g.Sum(l => l.ParsedAmount))))
            .Where(leg => leg.Taxable.Amount > 0m)
            .ToList();
        if (legs.Count == 0) return null;

        // The SUPPLIER (Cr) leg: prefer one carrying party GST details (its state code drives the intra/inter split);
        // else any genuine payables-nature party. No supplier ⇒ no shape (see IsSupplierLedger).
        var partyLine =
            Lines.FirstOrDefault(l => l.IsComplete && l.Side == DrCr.Credit && l.SelectedLedger is { PartyGst: not null })
            ?? Lines.FirstOrDefault(l => l.IsComplete && l.Side == DrCr.Credit
                                         && l.SelectedLedger is { } led && IsSupplierLedger(led));
        if (partyLine is null) return null;

        return new RcmShape(legs, partyLine, partyLine.SelectedLedger!);
    }

    /// <summary>
    /// G-7 — the reverse-charge shape on a <b>Purchase accounting invoice</b>, read from the Particulars lines.
    /// Mirrors the plain-grid detector clause for clause: RCM-flagged expense ledgers grouped by ledger (so one head
    /// booked across several rows is ONE dual leg on the summed value, while distinct notified heads keep their own
    /// rates), plus a genuine supplier — here the header party. A Sales accounting invoice returns null: reverse
    /// charge is an inward-supply mechanism.
    /// </summary>
    private RcmShape? DetectAccountingRcmShape()
    {
        if (!IsPurchaseInvoice) return null;
        if (SelectedParty?.Ledger is not { } party || !IsSupplierLedger(party)) return null;

        var legs = AccountingInvoiceLines
            .Where(l => l.IsComplete && l.SelectedLedger is { SalesPurchaseGst.ReverseChargeApplicable: true })
            .GroupBy(l => l.SelectedLedger!.Id)
            .Select(g => new RcmLeg(g.First().SelectedLedger!, new Money(g.Sum(l => l.ParsedAmount ?? 0m))))
            .Where(leg => leg.Taxable.Amount > 0m)
            .ToList();
        if (legs.Count == 0) return null;

        return new RcmShape(legs, PartyLine: null, party);
    }

    /// <summary>Resolves reverse-charge applicability for ONE leg of a shape through the engine (pure; no posting, no
    /// company mutation) — the SAME <see cref="RcmService.Resolve"/> the dual-leg build calls internally (ER-4). Each
    /// leg resolves independently against the shape's supplier: its own category, its own rate.</summary>
    private RcmService.RcmResolution ResolveRcm(RcmShape shape, RcmLeg leg) =>
        _rcm.Resolve(
            leg.Expense.SalesPurchaseGst, shape.Party.PartyGst, item: null, leg.Expense, Date,
            SelectedRcmSupplyKind?.Kind ?? RcmService.SupplyKind.Domestic,
            RcmRecipientIsPromoter, RcmRecipientIsBodyCorporate, _gstRegistrationId);

    /// <summary>
    /// Refreshes the RCM panel from the engine's own <see cref="RcmService.Resolve"/> + the static
    /// <see cref="GstService.ComputeLineTax"/>.
    /// <para>
    /// <b>Why not preview through <see cref="RcmService.BuildReverseCharge"/>?</b> Because it is <i>not</i> pure: it
    /// lazily creates the "RCM Output {head}" ledgers (<see cref="GstService.EnsureRcmOutputLedger"/>). Previewing
    /// through it would mutate the company on every keystroke — conjuring RCM ledgers on a company that may never post
    /// an RCM voucher (an ER-13 break). Resolve + ComputeLineTax are <b>exactly</b> what BuildReverseCharge computes
    /// internally, so the previewed figures are the posted figures to the paisa (ER-4) with no side effect.
    /// </para>
    /// A no-op (panel hidden, figures cleared) when no RCM shape exists, so a non-RCM voucher is byte-identical (ER-13).
    /// </summary>
    private void UpdateRcmPanel()
    {
        if (_updatingRcm) return;
        _updatingRcm = true;
        try
        {
            if (DetectRcmShape() is not { } shape)
            {
                ShowRcmPanel = false;
                RcmAppliesText = string.Empty;
                RcmCategoryText = string.Empty;
                RcmRateText = string.Empty;
                RcmPosText = string.Empty;
                RcmTaxText = "0.00";
                ShowRcmCess = false;
                RcmCessText = "0.00";
                RcmSummary = string.Empty;
                return;
            }

            // The shape holds ⇒ the panel shows (the engine may still resolve "does not apply" — shown as such).
            // The default is DOMESTIC, never the decline sentinel: reverse charge is mandatory when a notified category
            // fires, so it must self-account unless the operator actively declines (mirrors the TDS default).
            ShowRcmPanel = true;
            SelectedRcmSupplyKind ??= RcmDomestic;

            if (IsRcmDeclined)
            {
                // Declined — show a zeroed, byte-identical-posting state while keeping the panel visible so the operator
                // can re-enable reverse charge (mirrors UpdateTdsPanel's declined branch).
                RcmAppliesText = "No — declined by the operator";
                RcmCategoryText = string.Empty;
                RcmRateText = string.Empty;
                RcmPosText = string.Empty;
                RcmTaxText = "0.00";
                ShowRcmCess = false;
                RcmCessText = "0.00";
                RcmSummary =
                    "Reverse charge declined — no self-accounting pair is posted and the supplier's own tax (if any) "
                    + "applies in the ordinary way. Pick a supply kind above to re-enable it.";
                return;
            }

            // Resolve EVERY leg (each has its own category and rate) and total what would actually post.
            var firing = shape.Legs
                .Select(leg => (Leg: leg, Res: ResolveRcm(shape, leg)))
                .Where(x => x.Res.Applies)
                .ToList();

            if (firing.Count == 0)
            {
                RcmAppliesText = "No — forward charge";
                RcmCategoryText = string.Empty;
                RcmRateText = string.Empty;
                RcmPosText = string.Empty;
                RcmTaxText = "0.00";
                ShowRcmCess = false;
                RcmCessText = "0.00";
                RcmSummary =
                    $"No notified reverse-charge category fires for this supply on {DateText} — the supplier charges "
                    + $"tax in the ordinary way. No self-accounting pair is posted.";
                return;
            }

            // 🔴 T0-18 — a leg whose rate no rung of the hierarchy declares. BuildReverseCharge REFUSES this at
            // accept (ER-5) rather than posting the recipient's own liability at an assumed rate, so the panel must
            // say so here instead of arithmetic-ing on the -1 sentinel and showing a negative tax. Named, not hidden:
            // the operator is told which ledger has no rate and on which date, while the panel stays visible.
            // (RcmLeg is a STRUCT, so a bare FirstOrDefault would hand back a zeroed leg that reads as a match —
            // lift it to a nullable and let "no element" be the null.)
            var ratelessLeg = firing
                .Where(x => x.Res.IsRateUnresolved)
                .Select(x => (RcmLeg?)x.Leg)
                .FirstOrDefault();
            if (ratelessLeg is { } rateless)
            {
                RcmAppliesText = "Yes — reverse charge applies";
                RcmCategoryText = string.Empty;
                RcmRateText = "—";
                RcmPosText = firing[0].Res.InterState ? "Inter-State (IGST)" : "Intra-State (CGST+SGST)";
                RcmTaxText = "0.00";
                ShowRcmCess = false;
                RcmCessText = "0.00";
                RcmSummary =
                    $"Reverse charge applies, but no GST rate is declared for '{rateless.Expense.Name}' at any level "
                    + $"of the rate hierarchy on {DateText} — set the rate on the expense ledger, its accounting "
                    + "group, the stock item, its stock group or the company default. This voucher cannot be "
                    + "accepted until it is: the engine will not post a self-accounting pair at an assumed rate.";
                return;
            }

            // The previewed figure must be the POSTED figure to the paisa (ER-4). BuildReverseCharge also resolves and
            // posts a Compensation-Cess pair, so previewing through ComputeLineTax alone understated the cash liability
            // — a preview that lies about the posting. The SAME dated resolver the builder uses is called here.
            // Only the AD-VALOREM mode is previewable: a per-unit (Specific / RSP-factor) cess needs a quantity the
            // plain grid does not carry, and the builder itself fail-fasts on it rather than posting a silent ₹0.
            var tax = Money.Zero;
            var cess = Money.Zero;
            foreach (var (leg, res) in firing)
            {
                tax += GstService.ComputeLineTax(leg.Taxable, res.RateBasisPoints, res.InterState).Total;
                if (_gst.ResolveCess(item: null, leg.Expense, Date, quantity: 0m) is { Mode: CessValuationMode.AdValorem } c)
                    cess += c.ComputeCess(leg.Taxable);
            }

            var total = tax + cess;
            var interState = firing[0].Res.InterState;
            var heads = interState ? "IGST" : "CGST+SGST";
            var scheme = firing[0].Res.Scheme == RcmItcScheme.ImportOfServices ? "GSTR-3B 4A(2)" : "GSTR-3B 4A(3)";

            RcmAppliesText = "Yes — reverse charge applies";
            // Import of services is reverse charge BY LAW (§5(3)) — the engine matches no category for it, so name the
            // statutory basis rather than leaving the operator staring at a blank category on a firing RCM. With several
            // notified heads on one voucher, each is named so the operator can see what was matched.
            RcmCategoryText = string.Join(" · ", firing
                .Select(x => x.Res.Category is { } cat
                    ? $"{cat.Label} ({cat.Notification})"
                    : SelectedRcmSupplyKind?.Kind == RcmService.SupplyKind.ImportOfServices
                        ? "Import of services — §5(3) IGST Act"
                        : string.Empty)
                .Where(s => s.Length > 0)
                .Distinct());
            // One rate is a rate; several heads at several rates is a blend, so name each rather than imply a single one.
            RcmRateText = string.Join(" / ", firing
                .Select(x => (x.Res.RateBasisPoints / 100m).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "%")
                .Distinct());
            RcmPosText = interState ? "Inter-State (IGST)" : "Intra-State (CGST+SGST)";
            RcmTaxText = IndianFormat.AmountAlways(total.Amount);
            ShowRcmCess = cess.Amount != 0m;
            RcmCessText = IndianFormat.AmountAlways(cess.Amount);

            var taxableTotal = firing.Aggregate(Money.Zero, (a, x) => a + x.Leg.Taxable);
            var legNote = firing.Count > 1 ? $" across {firing.Count} reverse-charge legs" : string.Empty;
            var cessNote = ShowRcmCess
                ? $" (including Compensation Cess ₹{RcmCessText}, ring-fenced to its own head)"
                : string.Empty;
            RcmSummary =
                $"Self-accounted on ₹{IndianFormat.AmountAlways(taxableTotal.Amount)} @ {RcmRateText}{legNote}: "
                + $"Cr RCM Output {heads} ₹{RcmTaxText}{cessNote} — payable in CASH (§49(4) bars any ITC set-off against "
                + $"the reverse-charge liability) · Dr Input {heads} ₹{RcmTaxText} — the matching credit, claimed "
                + $"separately ({scheme}). The supplier charges no tax.";
        }
        finally
        {
            _updatingRcm = false;
        }
    }

    /// <summary>The operator changing the supply kind / the §9(4) promoter / body-corporate qualifiers re-resolves the
    /// applicability (guarded against the auto-default inside <see cref="UpdateRcmPanel"/>).</summary>
    partial void OnSelectedRcmSupplyKindChanged(RcmSupplyKindOption? value)
    {
        if (_updatingRcm) return;
        Recalculate();
    }

    partial void OnRcmRecipientIsPromoterChanged(bool value)
    {
        if (_updatingRcm) return;
        Recalculate();
    }

    partial void OnRcmRecipientIsBodyCorporateChanged(bool value)
    {
        if (_updatingRcm) return;
        Recalculate();
    }

    // =============================================================== §34 credit / debit note (catalog §12; Phase 9 slice 2b; RQ-24; ER-12; DP-27)

    /// <summary>
    /// True when this voucher <b>can</b> carry §34 GST details: a Credit-Note / Debit-Note on a GST company. The details
    /// themselves are opt-in (<see cref="IsSection34Note"/>) — not every note on a GST company is a §34 GST note (an
    /// inter-branch or exempt-supply adjustment is not), and the engine treats the link as an optional annotation whose
    /// absence keeps the reports byte-identical (ER-13).
    /// </summary>
    public bool CanBeSection34Note =>
        _company.GstEnabled && _type.BaseType is VoucherBaseType.CreditNote or VoucherBaseType.DebitNote;

    /// <summary>
    /// Opt-in: this note carries §34 GST details (RQ-24). Off ⇒ no <see cref="GstCreditDebitNoteLink"/> is created and
    /// the note posts exactly as it does today (ER-13). On ⇒ the original-invoice reference becomes <b>mandatory</b>
    /// (ER-12: a §34 note is never a free-floating tax delta) and the §34(2) cut-off is enforced.
    /// </summary>
    [ObservableProperty] private bool _isSection34Note;

    /// <summary>The §34 note direction, derived from the voucher's own base type — a Credit Note <b>reduces</b> the
    /// supplier's output tax (capped by the §34(2) 30-Nov cut-off); a Debit Note <b>increases</b> it (uncapped).</summary>
    public CdnType Section34Type =>
        _type.BaseType == VoucherBaseType.CreditNote ? CdnType.Credit : CdnType.Debit;

    /// <summary>True when the §34 detail fields (original-invoice picker, reason, 9B target, override) are shown.</summary>
    public bool ShowSection34Details => CanBeSection34Note && IsSection34Note;

    /// <summary>
    /// True when the §34(2) <b>Override</b> affordance is shown — on any liability-reducing <b>credit</b> note carrying
    /// §34 details.
    /// <para>
    /// Deliberately <b>not</b> gated on <see cref="CdnPastTimeLimit"/>: §34(2) also refuses a credit note whose original
    /// supply <i>date is unknown</i> (the cut-off cannot be verified), and in that state "past the limit" is false. Gating
    /// the override on it would leave the operator refused by a guard whose only stated escape is a control that is not
    /// on screen — the dead-guard defect UI-2 shipped three times.
    /// </para>
    /// </summary>
    public bool ShowCdnOverride => ShowSection34Details && Section34Type == CdnType.Credit;

    /// <summary>The original-invoice choices: a "(none)" sentinel (so the ER-12 guard can actually fire), a
    /// consolidated/unregistered reference option, then every posted Sales/Purchase invoice dated on or before this note.</summary>
    public ObservableCollection<CdnOriginalInvoiceOption> CdnOriginalInvoices { get; } = new();

    /// <summary>The chosen original invoice this note adjusts — the link GSTR-1 Table 9B / 9C reads.</summary>
    [ObservableProperty] private CdnOriginalInvoiceOption? _selectedCdnOriginalInvoice;

    /// <summary>The original invoice number, typed for a <b>consolidated / unregistered</b> reference (ER-12's second
    /// limb — used when no voucher link is available).</summary>
    [ObservableProperty] private string _cdnOriginalInvoiceNumber = string.Empty;

    /// <summary>The original supply date (dd-MMM-yyyy) for a consolidated reference — it drives the §34(2) FY basis.</summary>
    [ObservableProperty] private string _cdnOriginalInvoiceDateText = string.Empty;

    /// <summary>The standard §34 reason vocabulary the note is issued under (required by the link record).</summary>
    public ObservableCollection<string> CdnReasonCodes { get; } = new();

    /// <summary>The chosen §34 reason (e.g. "01 Sales return"); required when §34 details are on.</summary>
    [ObservableProperty] private string? _selectedCdnReasonCode;

    /// <summary>True ⇒ a registered-party note (GSTR-1 Table 9B); false ⇒ an unregistered CDN.</summary>
    [ObservableProperty] private bool _cdnIs9BTarget = true;

    /// <summary>Explicitly permit a credit note past the §34(2) 30-Nov cut-off (house style: the default blocks).</summary>
    [ObservableProperty] private bool _cdnOverrideTimeLimit;

    /// <summary>True when the typed consolidated-reference fields are shown (the consolidated option is chosen).</summary>
    [ObservableProperty] private bool _showCdnConsolidatedFields;

    /// <summary>True when the resolved note is past its §34(2) cut-off — drives the override affordance.</summary>
    [ObservableProperty] private bool _cdnPastTimeLimit;

    /// <summary>The §34 advisory shown under the picker (the 30-Nov cut-off, or why the note is refused).</summary>
    [ObservableProperty] private string _cdnSummary = string.Empty;

    /// <summary>
    /// Populates the §34 pickers. The candidates are the posted <b>Sales/Purchase</b> invoices (either nature can be the
    /// original supply a note adjusts), most recent first. Called once from the constructor; a no-op on a non-note type.
    /// </summary>
    private void BuildSection34Pickers()
    {
        if (!CanBeSection34Note) return;

        CdnOriginalInvoices.Clear();
        CdnOriginalInvoices.Add(new CdnOriginalInvoiceOption { Display = "◦ (none selected)" });
        CdnOriginalInvoices.Add(new CdnOriginalInvoiceOption
        {
            IsConsolidated = true,
            Display = "◦ Consolidated / unregistered — enter the reference",
        });
        // 🔴 Phase 10.11 S3 — `!v.Cancelled` IS LOAD-BEARING, and it went in with the slice that made Alt+X
        // reachable. This picker offers the ORIGINAL SUPPLY a §34 credit/debit note adjusts, and the filter was
        // base type ALONE. A cancelled invoice has zero effect on the books, so choosing one as the original
        // would write a GstCreditDebitNoteLink pointing at a supply that never happened — a note adjusting
        // nothing, carried into GSTR-1 against a document the recipient can never match. The leak was latent only
        // because nothing in the UI could cancel a voucher; it goes live the moment this slice ships, which is
        // why it is closed HERE and not deferred.
        //
        // 🔴 T2-164 (wave 11, IV-320) — A CREDIT NOTE IS OFFERED SALES ORIGINALS ONLY. §34(1) gives a credit note to
        // "the registered person, who has supplied", so on this voucher that is us, and the original it adjusts is
        // OUR sale. The supplier's credit note on one of OUR purchases is recorded on a DEBIT NOTE: the vendor's
        // purchase-return steps record the return "using a Debit Note" and enter "the credit note number provided by
        // the supplier" (help.tallysolutions.com/tally-prime/gst-purchase/record-a-debit-note-under-gst/). Offering a
        // purchase here let the screen post a sales-return-shaped note (Output tax, stock IN) against a supplier: a
        // GSTR-1 cdnr row naming the supplier and a 3.1(a) reduction. A Debit Note keeps both natures: a Sales
        // original is our §34(3) note (T2-163), a Purchase original a purchase return.
        //
        // T2-174 (wave 13, IV-388): `!v.Optional` for the same reason as `!v.Cancelled`. An Optional invoice is
        // recorded "without affecting your books of accounts" (help.tallysolutions.com/create-optional-voucher/), so
        // it is not yet a supply a note can adjust. Ctrl+L (Regular) puts it back on the list.
        foreach (var v in _company.Vouchers
                     .Where(v => !v.Cancelled && !v.Optional && IsOfferableSection34Original(v))
                     .OrderByDescending(v => v.Date).ThenByDescending(v => v.Number))
            CdnOriginalInvoices.Add(new CdnOriginalInvoiceOption { Invoice = v, Display = CdnCandidateDisplay(v) });
        SelectedCdnOriginalInvoice = CdnOriginalInvoices.FirstOrDefault();

        // The standard GST §34 reason vocabulary (the link record requires a reason).
        CdnReasonCodes.Clear();
        foreach (var r in new[]
                 {
                     "01 Sales return",
                     "02 Post-supply discount",
                     "03 Deficiency in services",
                     "04 Correction in invoice",
                     "05 Change in place of supply",
                     "06 Finalisation of provisional assessment",
                     "07 Others",
                 })
            CdnReasonCodes.Add(r);
    }

    /// <summary>
    /// Whether a voucher's nature may be the ORIGINAL this note adjusts: a Sales invoice for either note, and a
    /// Purchase invoice for a Debit Note only (T2-164; see <see cref="BuildSection34Pickers"/>).
    /// </summary>
    private bool IsOfferableSection34Original(Voucher v) =>
        _company.FindVoucherType(v.TypeId)?.BaseType switch
        {
            VoucherBaseType.Sales => true,
            VoucherBaseType.Purchase => Section34Type == CdnType.Debit,
            _ => false,
        };

    /// <summary>
    /// The refusal for a §34 CREDIT note whose original is a PURCHASE (T2-164), or <c>null</c>. The picker no longer
    /// offers that pair, so this is reached only by re-opening a note posted before wave 11 (an alteration
    /// re-seeds the posted link), and it names the verb the operator should use instead.
    /// </summary>
    internal const string CreditNoteOnPurchaseRefusal =
        "A credit note on this voucher is OUR note to a customer, so the original it adjusts must be one of our sales. "
        + "A credit note received from a supplier against a purchase is recorded on a Debit Note (purchase return). "
        + "Cancel this note and enter it as a Debit Note against the purchase.";

    /// <summary>A one-line description of a candidate original invoice (type, number, date, party, value).</summary>
    private string CdnCandidateDisplay(Voucher v)
    {
        var typeName = _company.FindVoucherType(v.TypeId)?.Name ?? "Voucher";
        var party = v.PartyId is { } pid ? _company.FindLedger(pid)?.Name : null;
        var total = v.Lines.Where(l => l.Side == DrCr.Debit).Aggregate(Money.Zero, (a, l) => a + l.Amount);
        var partyPart = string.IsNullOrWhiteSpace(party) ? string.Empty : $" · {party}";
        return $"{typeName} No. {_company.FormatVoucherNumber(v)} · {v.Date:dd-MMM-yyyy}{partyPart} · ₹{IndianFormat.AmountAlways(total.Amount)}";
    }

    /// <summary>
    /// The resolved original-invoice reference (ER-12): a picked voucher contributes its id + number + date; the
    /// consolidated option contributes only what the operator typed. A "(none)" selection resolves to nothing — which is
    /// exactly what the Accept guard refuses on.
    /// </summary>
    private (Guid? VoucherId, string? Number, DateOnly? Date) ResolveCdnOriginal()
    {
        if (SelectedCdnOriginalInvoice is not { } opt || opt.IsNone) return (null, null, null);

        if (opt.Invoice is { } invoice)
            return (invoice.Id, _company.FormatVoucherNumber(invoice), invoice.Date);

        var number = string.IsNullOrWhiteSpace(CdnOriginalInvoiceNumber) ? null : CdnOriginalInvoiceNumber.Trim();
        // WI-5: the shared lenient day-first parser, so a typed original-invoice date accepts the same
        // spellings as every other date field in the app.
        DateOnly? date = ApexDate.TryParse(CdnOriginalInvoiceDateText, Date, out var parsed) ? parsed : null;
        return (null, number, date);
    }

    /// <summary>
    /// Refreshes the §34 advisory. The <b>30-November cut-off itself comes from the engine</b>
    /// (<see cref="CreditDebitNoteService.NovemberThirtyFollowing"/>, ER-4) — the screen never re-derives the Indian-FY
    /// rule. A debit note is uncapped (no issuance cut-off), so it simply says so.
    /// </summary>
    private void UpdateSection34Panel()
    {
        OnPropertyChanged(nameof(ShowSection34Details));
        OnPropertyChanged(nameof(ShowCdnOverride));
        ShowCdnConsolidatedFields = ShowSection34Details && SelectedCdnOriginalInvoice is { IsConsolidated: true };

        if (!ShowSection34Details)
        {
            CdnSummary = string.Empty;
            CdnPastTimeLimit = false;
            return;
        }

        var (voucherId, number, date) = ResolveCdnOriginal();
        if (voucherId is null && string.IsNullOrWhiteSpace(number))
        {
            CdnPastTimeLimit = false;
            CdnSummary = "Select the original invoice this note adjusts (or choose 'Consolidated…' and type the original "
                         + "invoice number) — a §34 note is never a free-floating tax delta.";
            return;
        }

        if (Section34Type == CdnType.Debit)
        {
            CdnPastTimeLimit = false;
            CdnSummary = "§34 debit note — increases the original supply's output tax. No §34(2) issuance cut-off applies "
                         + "to a debit note.";
            return;
        }

        // A liability-reducing credit note is capped by §34(2). Without the original supply date the cut-off cannot be
        // verified at all — refusing (rather than waving it through) mirrors the engine's own guard.
        if (date is not { } originalDate)
        {
            CdnPastTimeLimit = false;
            CdnSummary = "A liability-reducing §34 credit note needs the original supply date to verify the 30-November "
                         + "declaration cut-off — type the original invoice date (dd-MMM-yyyy).";
            return;
        }

        var deadline = CreditDebitNoteService.NovemberThirtyFollowing(originalDate);
        CdnPastTimeLimit = Date > deadline;
        CdnSummary = CdnPastTimeLimit
            ? $"§34(2): this credit note (dated {DateText}) is PAST the {deadline:dd-MMM-yyyy} declaration cut-off "
              + $"(30-November following the original supply's FY) — a liability-reducing credit note declared after the "
              + $"cut-off is not permitted. Tick Override to force."
            : $"§34(2): the declaration cut-off for the {originalDate:dd-MMM-yyyy} supply is {deadline:dd-MMM-yyyy} — "
              + $"this note is within the limit.";
    }

    // T2-163: both of these can move a debit note between the Input and the Output head, so the item-invoice
    // preview (the derived-legs line) is recomputed too; Accept re-derives the tax regardless.
    partial void OnIsSection34NoteChanged(bool value)
    {
        UpdateSection34Panel();
        RefreshValueLedgerFamily();   // T2-165: the tick can make a debit note outward, which moves its value family
        if (IsItemInvoice) RecalculateItemInvoice();
    }

    partial void OnSelectedCdnOriginalInvoiceChanged(CdnOriginalInvoiceOption? value)
    {
        UpdateSection34Panel();
        RefreshValueLedgerFamily();   // T2-165: so can picking a Sales original
        if (IsItemInvoice) RecalculateItemInvoice();
    }
    partial void OnCdnOriginalInvoiceNumberChanged(string value) => UpdateSection34Panel();
    partial void OnCdnOriginalInvoiceDateTextChanged(string value) => UpdateSection34Panel();

    /// <summary>
    /// Pre-validates the §34 details before the engine is touched (friendly refusals): the original-invoice reference
    /// (ER-12), the reason, and the §34(2) 30-Nov cut-off on a liability-reducing credit note. Returns false ⇒ Accept
    /// aborts with <see cref="Message"/> set. A no-op when §34 details are off (ER-13).
    /// </summary>
    private bool ValidateSection34()
    {
        if (!ShowSection34Details) return true;

        var (voucherId, number, date) = ResolveCdnOriginal();
        if (voucherId is null && string.IsNullOrWhiteSpace(number))
        {
            Message = "Select the original invoice this §34 note adjusts — or choose 'Consolidated / unregistered' and "
                      + "type the original invoice number. A §34 note is never a free-floating tax delta.";
            return false;
        }
        if (string.IsNullOrWhiteSpace(SelectedCdnReasonCode))
        {
            Message = "Select the §34 reason this credit/debit note is issued under.";
            return false;
        }
        // T2-164: a credit note against one of our PURCHASES is the supplier's document, recorded on a Debit Note.
        if (Section34Type == CdnType.Credit
            && voucherId is { } originalVoucherId
            && _company.FindVoucher(originalVoucherId) is { } original
            && _company.FindVoucherType(original.TypeId)?.BaseType == VoucherBaseType.Purchase)
        {
            Message = CreditNoteOnPurchaseRefusal;
            return false;
        }

        // §34(2) applies only to a CREDIT note (it reduces the supplier's liability); debit notes are uncapped.
        if (Section34Type == CdnType.Credit && !CdnOverrideTimeLimit)
        {
            if (date is not { } originalDate)
            {
                Message = "A liability-reducing §34 credit note requires the original supply date to verify the §34(2) "
                          + "30-November declaration cut-off — type the original invoice date (dd-MMM-yyyy), or tick "
                          + "Override to bypass the check.";
                return false;
            }
            var deadline = CreditDebitNoteService.NovemberThirtyFollowing(originalDate);
            if (Date > deadline)
            {
                Message = $"Credit note dated {DateText} is past the §34(2) declaration cut-off of "
                          + $"{deadline:dd-MMM-yyyy} (30-November following the original supply's FY) — a "
                          + "liability-reducing credit note declared after the cut-off is not permitted (tick Override to force).";
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Registers the <see cref="GstCreditDebitNoteLink"/> for a just-posted §34 note (RQ-24) — the record GSTR-1 Table 9B
    /// and the amendment tables read.
    /// <para>
    /// <b>Why not <see cref="CreditDebitNoteService.BuildCreditDebitNote"/>?</b> Because it also <i>computes and returns
    /// the Output-tax legs</i> — and on this plain-grid screen the operator has already entered those legs by hand.
    /// Calling it would post the tax twice. The genuinely missing §34 essential here is the <b>link</b> (ER-12), so the
    /// link is created directly while the statutory §34(2) rule is still taken from the engine
    /// (<see cref="CreditDebitNoteService.NovemberThirtyFollowing"/>) rather than re-derived (ER-4).
    /// </para>
    /// </summary>
    private void RegisterSection34Link(Guid cdnVoucherId, Stack<Action> undo)
    {
        var (voucherId, number, date) = ResolveCdnOriginal();
        var link = new GstCreditDebitNoteLink(
            Guid.NewGuid(), cdnVoucherId, Section34Type, voucherId, number, date,
            SelectedCdnReasonCode!, CdnIs9BTarget);
        _company.AddCreditDebitNoteLink(link);
        // The link references the note voucher; if the save then fails and the voucher is unwound, this must go too.
        undo.Push(() => _company.RemoveCreditDebitNoteLink(link));
    }

    /// <summary>
    /// 🔴 <b>Census 4.7/4.8 — THE §34 LINK'S ALTERATION INVERSE.</b> Seeds the §34 panel from the
    /// <see cref="GstCreditDebitNoteLink"/> the posted note already carries, so an alteration re-opens the note
    /// the BOOK holds rather than a blank panel.
    ///
    /// <para><b>Why this had to exist before the alteration arm could ship.</b>
    /// <see cref="VoucherAlterationEligibility"/> refused a §34 note by name, and its sentence said why:
    /// <c>RegisterSection34Link</c> mints a fresh <see cref="Guid"/> on every accept, so a re-accept would leave
    /// ONE note carrying TWO links. <c>Gstr1.BuildTable9B</c> walks <c>company.CreditDebitNoteLinks</c> and folds
    /// one row — and one signed CGST/SGST/IGST contribution — PER LINK, so the second link does not merely
    /// duplicate a display row: it DOUBLES the note's reversal in the filed return. The inverse is therefore not
    /// cosmetic.</para>
    ///
    /// <para>🔴 <b>THE OVERRIDE FLAG IS REPRODUCED, NOT GRANTED.</b> <c>CdnOverrideTimeLimit</c> is not stored on
    /// the link, and a §34 credit note whose posting had to tick it would otherwise be refused on re-accept by
    /// the §34(2) cut-off — an alteration blocked by a guard the POSTING already cleared, on a voucher that is
    /// on the book either way. So it is seeded TRUE only when the posted note is genuinely past its own cut-off
    /// (which is the only state in which the posting can have used it), and left FALSE otherwise. That is
    /// rehydrating what was posted, exactly as every other field here does; it never hands an in-time note an
    /// override it did not have, and <c>Section34AlterationTests</c> pins both halves.</para>
    /// </summary>
    private void RehydrateSection34From(Voucher voucher)
    {
        if (!CanBeSection34Note) return;
        if (_company.CreditDebitNoteLinks.FirstOrDefault(l => l.CdnVoucherId == voucher.Id) is not { } link)
            return;

        IsSection34Note = true;
        SelectedCdnReasonCode = link.ReasonCode;
        CdnIs9BTarget = link.Is9BTarget;

        // 🔴 T2-164 — a CREDIT note posted before wave 11 may link a PURCHASE, which the picker no longer offers. Put
        // that one original back rather than fall through to the consolidated branch below: re-accepting through that
        // branch would silently rewrite the link to a consolidated reference and change the note's GST routing.
        // ValidateSection34 then refuses it by name (CreditNoteOnPurchaseRefusal).
        if (link.OriginalInvoiceVoucherId is { } legacyId
            && CdnOriginalInvoices.All(o => o.Invoice?.Id != legacyId)
            && _company.FindVoucher(legacyId) is { Cancelled: false } legacy
            && _company.FindVoucherType(legacy.TypeId)?.BaseType == VoucherBaseType.Purchase)
        {
            CdnOriginalInvoices.Add(new CdnOriginalInvoiceOption { Invoice = legacy, Display = CdnCandidateDisplay(legacy) });
        }

        // T2-174 review (wave 13, IV-388): the picker no longer offers an OPTIONAL original to a new note, but a note
        // posted while its original was Regular keeps that link when the original is later marked Optional (Ctrl+L in
        // alteration). Put that one original back for the same reason as the T2-164 case above: falling through to
        // the consolidated branch would rewrite the posted link to a consolidated reference on re-accept, and
        // regularising the original afterwards would not restore it.
        if (link.OriginalInvoiceVoucherId is { } optionalId
            && CdnOriginalInvoices.All(o => o.Invoice?.Id != optionalId)
            && _company.FindVoucher(optionalId) is { Cancelled: false, Optional: true } optionalOriginal
            && IsOfferableSection34Original(optionalOriginal))
        {
            CdnOriginalInvoices.Add(new CdnOriginalInvoiceOption
            {
                Invoice = optionalOriginal, Display = CdnCandidateDisplay(optionalOriginal),
            });
        }

        if (link.OriginalInvoiceVoucherId is { } originalId
            && CdnOriginalInvoices.FirstOrDefault(o => o.Invoice?.Id == originalId) is { } picked)
        {
            SelectedCdnOriginalInvoice = picked;
        }
        else
        {
            // ER-12's second limb — a consolidated / unregistered reference. The picker's own consolidated
            // sentinel is selected (never the "(none)" one, which is what the Accept guard refuses on), and the
            // denormalised number and date are put back into the typed fields they came out of.
            //
            // 🔴 AND THIS BRANCH ALSO CATCHES A LINKED ORIGINAL THAT IS NO LONGER OFFERED — a linked invoice
            // that has since been CANCELLED is filtered out of `BuildSection34Pickers` by name. Falling back to
            // the denormalised number/date keeps the note's statutory reference intact instead of silently
            // resolving to "(none)" and then being refused for a reference the book still holds.
            SelectedCdnOriginalInvoice = CdnOriginalInvoices.FirstOrDefault(o => o.IsConsolidated)
                                      ?? SelectedCdnOriginalInvoice;
            CdnOriginalInvoiceNumber = link.OriginalInvoiceNumber ?? string.Empty;
            CdnOriginalInvoiceDateText =
                link.OriginalInvoiceDate is { } od ? ApexDate.Format(od) : string.Empty;
        }

        // See the summary: reproduced from the posted state, never granted.
        CdnOverrideTimeLimit =
            link.CdnType == CdnType.Credit
            && link.OriginalInvoiceDate is { } basis
            && voucher.Date > CreditDebitNoteService.NovemberThirtyFollowing(basis);

        UpdateSection34Panel();
    }

    /// <summary>
    /// 🔴 <b>Census 4.7/4.8 — the §34 link's write half, run by <see cref="CommitAlteration"/>.</b> Returns a
    /// named refusal, or <c>null</c> having re-pointed the note's single link at the amended values.
    ///
    /// <para><b>THE LINK'S <see cref="GstCreditDebitNoteLink.Id"/> IS CARRIED, NOT RE-MINTED</b>, which is the
    /// whole difference between this and <see cref="RegisterSection34Link"/>. One note keeps exactly one link,
    /// so <c>Gstr1</c> Table 9B folds it exactly once; and because <c>CanonicalMapper</c> orders the collection
    /// by <c>l.Id</c>, an alteration that changes nothing about the §34 details leaves the canonical export
    /// byte-identical rather than re-ordering it.</para>
    ///
    /// <para>🔴 <b>THE TWO TRANSITIONS ARE REFUSED BY NAME RATHER THAN SHIPPED UNTESTED.</b> Turning the §34
    /// tick ON for a note posted without a link would CREATE a statutory declaration from an alteration screen,
    /// and turning it OFF would DESTROY one — in both cases moving the note into or out of GSTR-1 Table 9B with
    /// nothing on screen saying a return had changed. Neither is this slice's to ship, and a silent no-op (which
    /// is what the alteration path did before this method existed, because it called nothing at all) is the
    /// failure mode ORCHESTRATOR RULING 1 names. The operator is told which verb to use instead.</para>
    /// </summary>
    private string? ReplaceSection34Link(Guid cdnVoucherId, Stack<Action> undo)
    {
        var existing = _company.CreditDebitNoteLinks.FirstOrDefault(l => l.CdnVoucherId == cdnVoucherId);

        if (existing is null && !ShowSection34Details) return null;        // not a §34 note, before or after

        if (existing is null)
            return "This note was posted WITHOUT §34 GST details, so it has no credit/debit-note link and does "
                 + "not appear in GSTR-1 Table 9B. Adding one here would create a statutory declaration from an "
                 + "alteration screen. Cancel the note and enter a fresh §34 note instead.";

        if (!ShowSection34Details)
            return "This note was posted WITH §34 GST details and is declared in GSTR-1 Table 9B. Clearing the "
                 + "§34 tick here would withdraw it from a filed return with nothing recording the withdrawal. "
                 + "Cancel the note instead, which reverses it on the books and in the return together.";

        var (originalId, number, date) = ResolveCdnOriginal();
        var replacement = new GstCreditDebitNoteLink(
            existing.Id,                 // 🔴 carried — see this method's summary
            cdnVoucherId,
            Section34Type,               // derived from the voucher type, which Replace refuses to change
            originalId, number, date,
            SelectedCdnReasonCode!,      // ValidateSection34 has already refused a blank one
            CdnIs9BTarget);

        _company.RemoveCreditDebitNoteLink(existing);
        _company.AddCreditDebitNoteLink(replacement);
        undo.Push(() =>
        {
            _company.RemoveCreditDebitNoteLink(replacement);
            _company.AddCreditDebitNoteLink(existing);
        });
        return null;
    }

    // =============================================================== GST on advances (catalog §12; Phase 9 slice 2b; RQ-25; Rule 50/51)

    /// <summary>The action a voucher type offers against an outstanding advance.</summary>
    public enum AdvanceAction
    {
        /// <summary>Neither — this voucher type does nothing to an advance.</summary>
        None,

        /// <summary>A Journal applies the advance to the tax invoice (→ GSTR-1 11B); the operator books
        /// <c>Dr Advance from customer / Cr Customer</c> and the suspense-releasing pair is appended.</summary>
        Adjust,

        /// <summary>A Payment returns the advance (Rule 51); the operator books <c>Dr Advance / Cr Bank</c> and the
        /// suspense-releasing pair is appended.</summary>
        Refund,
    }

    /// <summary>
    /// The <b>GST-on-advances</b> engine (Phase 9 slice 2b) — the SAME service the posting uses (ER-4). The screen never
    /// re-implements the maths; the live figures come from the pure <see cref="GstService.ComputeLineTax"/> the engine
    /// itself calls (see <see cref="UpdateAdvancePanel"/> for why the builder is never used to preview).
    /// </summary>
    private readonly AdvanceReceiptService _advance;

    // ---- (a) booking the advance on a Receipt voucher (Rule 50) ----

    /// <summary>True when this voucher <b>can</b> carry a GST advance: a Receipt on a GST company. Opt-in below.</summary>
    public bool CanBeAdvanceReceipt => _company.GstEnabled && _type.BaseType == VoucherBaseType.Receipt;

    /// <summary>Opt-in: this receipt is an <b>advance</b> against a future supply (RQ-25). Off ⇒ no advance record, no
    /// tax pair, no suspense ledger — an ordinary receipt posts exactly as before (ER-13).</summary>
    [ObservableProperty] private bool _isAdvanceReceipt;

    /// <summary>True when the advance-receipt fields are shown.</summary>
    public bool ShowAdvanceReceiptDetails => CanBeAdvanceReceipt && IsAdvanceReceipt;

    /// <summary>True ⇒ a <b>service</b> advance (GST due on receipt, §13); false ⇒ a <b>goods</b> advance, which is
    /// de-taxed by Notn 66/2017 — no tax pair and no 11A row.</summary>
    [ObservableProperty] private bool _advanceIsService = true;

    /// <summary>The <b>net (ex-tax)</b> advance the GST is computed on. Typed explicitly rather than back-derived from
    /// the receipt's gross: dividing a gross out by (1 + rate) does not generally land on a paisa, and the engine
    /// (rightly) refuses a non-paisa-exact advance — a silently-rounded base is exactly the kind of wrong number this
    /// screen must never invent.</summary>
    [ObservableProperty] private string _advanceAmountText = string.Empty;

    /// <summary>The integrated rate as a percentage (Rule-50 fallback 18% when the rate is not yet known).</summary>
    [ObservableProperty] private string _advanceRateText = "18";

    /// <summary>True ⇒ IGST; false ⇒ CGST+SGST. Rule 50 falls back to inter-state when the place of supply is unknown.</summary>
    [ObservableProperty] private bool _advanceInterState;

    /// <summary>The place-of-supply State/UT code recorded on the advance (optional).</summary>
    [ObservableProperty] private string _advancePlaceOfSupplyStateCode = string.Empty;

    /// <summary>The advance tax due on receipt (paisa-exact display); "0.00" for a de-taxed goods advance.</summary>
    [ObservableProperty] private string _advanceTaxText = "0.00";

    /// <summary>The gross the party actually remits = net advance + advance tax.</summary>
    [ObservableProperty] private string _advanceGrossText = "0.00";

    /// <summary>The one-line human summary of the advance shown under the figures.</summary>
    [ObservableProperty] private string _advanceSummary = string.Empty;

    // ---- (b) adjusting / refunding an outstanding advance (Rule 51; GSTR-1 11B) ----

    /// <summary>The action this voucher type offers against an outstanding advance — a Journal <b>adjusts</b> it against
    /// the tax invoice, a Payment <b>refunds</b> it. Every other type offers neither.</summary>
    public AdvanceAction AdvanceActionForType => _type.BaseType switch
    {
        VoucherBaseType.Journal => AdvanceAction.Adjust,
        VoucherBaseType.Payment => AdvanceAction.Refund,
        _ => AdvanceAction.None,
    };

    /// <summary>The outstanding (neither adjusted nor refunded) advances, plus a "(none)" sentinel. An already-adjusted
    /// advance is <b>absent</b> — the picker cannot offer a double adjustment in the first place.</summary>
    public ObservableCollection<AdvanceReceiptOption> OutstandingAdvances { get; } = new();

    /// <summary>The advance being adjusted / refunded by this voucher.</summary>
    [ObservableProperty] private AdvanceReceiptOption? _selectedOutstandingAdvance;

    /// <summary>The tax invoice an advance is being adjusted against (Adjust mode only) — the 11B anchor.</summary>
    public ObservableCollection<AdvanceInvoiceOption> AdvanceInvoices { get; } = new();

    /// <summary>The chosen tax invoice the advance is applied to.</summary>
    [ObservableProperty] private AdvanceInvoiceOption? _selectedAdvanceInvoice;

    /// <summary>True when the adjust/refund panel is shown: a GST company, a Journal (adjust) or Payment (refund), and
    /// at least one outstanding advance to act on. A company that never books an advance never sees it (ER-13).</summary>
    public bool ShowAdvanceActionPanel =>
        _company.GstEnabled
        && !IsItemInvoice
        && AdvanceActionForType != AdvanceAction.None
        && OutstandingAdvances.Any(o => !o.IsNone);

    /// <summary>True when the invoice picker is shown (adjusting, not refunding).</summary>
    public bool ShowAdvanceInvoicePicker =>
        ShowAdvanceActionPanel && AdvanceActionForType == AdvanceAction.Adjust;

    /// <summary>The adjust/refund panel caption + advisory.</summary>
    [ObservableProperty] private string _advanceActionSummary = string.Empty;

    /// <summary>
    /// Populates the advance pickers: the outstanding advances (never an adjusted/refunded one) and the candidate tax
    /// invoices. Called once from the constructor; a no-op on a type that offers no advance action.
    /// </summary>
    private void BuildAdvancePickers()
    {
        if (!_company.GstEnabled || AdvanceActionForType == AdvanceAction.None) return;

        OutstandingAdvances.Clear();
        OutstandingAdvances.Add(new AdvanceReceiptOption { Display = "◦ (none selected)" });
        // 🔴 Phase 10.11 S3 — THE THIRD PICKER LEAK, and it is inside the same method as the second. This method
        // builds TWO lists and only the invoice list below originally got the cancelled filter. `LedgerService.Cancel`
        // sets the voucher's flag and touches nothing else, so the `GstAdvanceReceipt` survives a cancelled booking
        // receipt untouched and this list went on offering it — on BOTH routes, adjust (Journal) and refund
        // (Payment). Harm is the mirror image of the invoice leak: once the receipt is cancelled its
        // `Cr Output {head}` / `Dr Output Tax on Advances` pair is off the books, so adjusting or refunding against
        // it releases suspense that was never recognised and marks the advance settled from a voucher with zero
        // effect. Filtering on the RECEIPT VOUCHER rather than on the record, because the record has no flag.
        foreach (var a in _company.AdvanceReceipts
                     .Where(a => a.AdjustedAgainstInvoiceVoucherId is null && a.RefundVoucherId is null
                         // T2-174 sweep II (IV-412): an Optional receipt booked no advance tax until Ctrl+L.
                         && _company.FindVoucher(a.ReceiptVoucherId) is { Cancelled: false, Optional: false }))
            OutstandingAdvances.Add(new AdvanceReceiptOption { Receipt = a, Display = AdvanceDisplay(a) });
        SelectedOutstandingAdvance = OutstandingAdvances.FirstOrDefault();

        AdvanceInvoices.Clear();
        AdvanceInvoices.Add(new AdvanceInvoiceOption { Display = "◦ (none selected)" });
        // 🔴 Phase 10.11 S3 — the SECOND of the two picker leaks, closed for the same reason as the §34 one
        // above: this list offers the invoice an outstanding advance is ADJUSTED AGAINST, and it filtered on base
        // type alone. Adjusting an advance against a cancelled sale would retire real advance tax against a
        // supply with no value, and the advance would be marked settled by an invoice that is not on the books.
        // T2-174 (wave 13, IV-388): an Optional sale is not on the books either, so it is not offered until Ctrl+L.
        foreach (var v in _company.Vouchers
                     .Where(v => !v.Cancelled && !v.Optional
                         && _company.FindVoucherType(v.TypeId)?.BaseType == VoucherBaseType.Sales)
                     .OrderByDescending(v => v.Date).ThenByDescending(v => v.Number))
            AdvanceInvoices.Add(new AdvanceInvoiceOption { Invoice = v, Display = CdnCandidateDisplay(v) });
        SelectedAdvanceInvoice = AdvanceInvoices.FirstOrDefault();
    }

    /// <summary>A one-line description of an outstanding advance (its receipt voucher, kind, net amount and tax).</summary>
    private string AdvanceDisplay(GstAdvanceReceipt a)
    {
        // Kept compact: this string is shown inside a ComboBox, which ellipsizes — a longer label pushed the tax figure
        // out of sight. The full consequence is spelled out in AdvanceActionSummary underneath.
        var receipt = _company.FindVoucher(a.ReceiptVoucherId);
        var receiptPart = receipt is null ? "Advance" : $"Receipt {_company.FormatVoucherNumber(receipt)} · {receipt.Date:dd-MMM-yy}";
        var kind = a.IsService ? "service" : "goods";
        return $"{receiptPart} · {kind} · net ₹{IndianFormat.AmountAlways(a.AdvanceAmount.Amount)} · "
               + $"tax ₹{IndianFormat.AmountAlways(a.AdvanceTax.Amount)}";
    }

    /// <summary>The typed net advance, or null when blank/unparseable.</summary>
    private decimal? ParsedAdvanceAmount =>
        decimal.TryParse((AdvanceAmountText ?? string.Empty).Trim(),
            System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var v)
            ? v
            : null;

    /// <summary>The typed rate as basis points (18 ⇒ 1800), or the Rule-50 fallback when blank/unparseable.</summary>
    private int ParsedAdvanceRateBasisPoints =>
        decimal.TryParse((AdvanceRateText ?? string.Empty).Trim(),
            System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var pct)
            && pct >= 0m
            ? (int)Math.Round(pct * 100m, MidpointRounding.AwayFromZero)
            : AdvanceReceiptService.RuleFiftyFallbackRateBasisPoints;

    /// <summary>
    /// Refreshes the advance-receipt figures.
    /// <para>
    /// As with RCM, the preview goes through the pure static <see cref="GstService.ComputeLineTax"/> and <b>never</b>
    /// <see cref="AdvanceReceiptService.BuildAdvanceReceipt"/> — the builder lazily creates the "Output Tax on Advances"
    /// suspense ledger AND registers a <see cref="GstAdvanceReceipt"/> on the company, so previewing through it would
    /// conjure a suspense ledger and a phantom advance record on every keystroke. ComputeLineTax is exactly what the
    /// builder computes internally, so what is shown is what posts, to the paisa (ER-4).
    /// </para>
    /// </summary>
    private void UpdateAdvancePanel()
    {
        OnPropertyChanged(nameof(ShowAdvanceReceiptDetails));

        if (!ShowAdvanceReceiptDetails)
        {
            AdvanceTaxText = "0.00";
            AdvanceGrossText = "0.00";
            AdvanceSummary = string.Empty;
            return;
        }

        if (ParsedAdvanceAmount is not { } net || net <= 0m)
        {
            AdvanceTaxText = "0.00";
            AdvanceGrossText = "0.00";
            AdvanceSummary = "Enter the net (ex-tax) advance this receipt covers.";
            return;
        }

        // A goods advance is de-taxed (Notn 66/2017) — no tax pair, no 11A row.
        if (!AdvanceIsService)
        {
            AdvanceTaxText = "0.00";
            AdvanceGrossText = IndianFormat.AmountAlways(net);
            AdvanceSummary =
                "Goods advance — de-taxed (Notn 66/2017): no GST is due on receipt and no tax pair is posted. The "
                + "advance is recorded, but it raises no GSTR-1 11A row.";
            return;
        }

        var bp = ParsedAdvanceRateBasisPoints;
        var tax = GstService.ComputeLineTax(new Money(net), bp, AdvanceInterState);
        var heads = AdvanceInterState ? "IGST" : "CGST+SGST";

        AdvanceTaxText = IndianFormat.AmountAlways(tax.Total.Amount);
        AdvanceGrossText = IndianFormat.AmountAlways(net + tax.Total.Amount);
        AdvanceSummary =
            $"Service advance (§13 — GST due on receipt): Cr Output {heads} ₹{AdvanceTaxText} · Dr Output Tax on "
            + $"Advances ₹{AdvanceTaxText} (a self-balancing pair added on top of your receipt legs, so revenue is not "
            + $"inflated) → GSTR-1 11A. The party remits ₹{AdvanceGrossText} gross; the suspense is released (11B) when "
            + "the tax invoice adjusts this advance.";
    }

    /// <summary>Refreshes the adjust/refund advisory.</summary>
    private void UpdateAdvanceActionPanel()
    {
        OnPropertyChanged(nameof(ShowAdvanceActionPanel));
        OnPropertyChanged(nameof(ShowAdvanceInvoicePicker));

        if (!ShowAdvanceActionPanel || SelectedOutstandingAdvance is not { Receipt: { } adv })
        {
            AdvanceActionSummary = string.Empty;
            return;
        }

        var tax = IndianFormat.AmountAlways(adv.AdvanceTax.Amount);
        AdvanceActionSummary = AdvanceActionForType == AdvanceAction.Adjust
            ? $"Adjusting this advance releases the ₹{tax} suspense (Dr Output tax / Cr Output Tax on Advances) so the "
              + "invoice's own output tax is not double-counted → GSTR-1 11B. Book the ordinary application legs "
              + "(Dr Advance from customer / Cr the customer) on the grid; the release pair is appended automatically."
            : $"Refunding this advance (Rule 51) releases the ₹{tax} suspense and reverses the advance's output "
              + "recognition. Book the ordinary refund legs (Dr Advance from customer / Cr Bank) on the grid; the "
              + "release pair is appended automatically.";
    }

    partial void OnIsAdvanceReceiptChanged(bool value) => UpdateAdvancePanel();
    partial void OnAdvanceIsServiceChanged(bool value) => UpdateAdvancePanel();
    partial void OnAdvanceAmountTextChanged(string value) => UpdateAdvancePanel();
    partial void OnAdvanceRateTextChanged(string value) => UpdateAdvancePanel();
    partial void OnAdvanceInterStateChanged(bool value) => UpdateAdvancePanel();
    partial void OnSelectedOutstandingAdvanceChanged(AdvanceReceiptOption? value) => UpdateAdvanceActionPanel();

    /// <summary>
    /// Restores an advance record the engine mutated, after a rejected post. <see cref="AdvanceReceiptService"/> is
    /// <b>not</b> pure — <c>BuildAdvanceReceipt</c> registers a record and <c>AdjustAgainstInvoice</c>/<c>Refund</c>
    /// replace one — so a voucher the engine then refuses would otherwise leave a phantom or wrongly-adjusted advance
    /// behind on the in-memory company (and the next Accept would register a second one). This is the compensating undo.
    /// </summary>
    private void RestoreAdvance(GstAdvanceReceipt original)
    {
        if (_company.FindAdvanceReceipt(original.Id) is { } mutated) _company.RemoveAdvanceReceipt(mutated);
        _company.AddAdvanceReceipt(original);
    }

    /// <summary>Removes an advance record the engine registered, after a rejected post (the undo for a booked advance).</summary>
    private void UnregisterAdvance(GstAdvanceReceipt registered)
    {
        if (_company.FindAdvanceReceipt(registered.Id) is { } found) _company.RemoveAdvanceReceipt(found);
    }

    /// <summary>
    /// Generates the Rule-47A <b>self-invoice</b> and/or the Rule-52 <b>payment voucher</b> for a just-posted RCM
    /// voucher (RQ-8), returning the note to append to the accept message. Only ever called when reverse charge
    /// actually applied. A <b>registered</b> supplier issues its own tax invoice, so the engine returns <c>null</c> for
    /// the self-invoice — surfaced as an explanation rather than a silent no-op.
    /// <para>
    /// Both generators ADD a document to the company, so each pushes its compensating undo onto <paramref name="undo"/>:
    /// these documents link to the posted voucher id, and if the save then fails the voucher is unwound — a surviving
    /// document would point at a voucher that no longer exists (the same dangling-reference shape as the advance
    /// phantom this guard was built for).
    /// </para>
    /// </summary>
    private string GenerateRcmDocuments(Guid voucherId, RcmShape shape, Stack<Action> undo)
    {
        var notes = new List<string>();

        // An altered voucher keeps the document it already has (RcmDocumentRefusal), so each kind is raised once.
        if (GenerateRcmSelfInvoice && !HasRcmDocument(voucherId, RcmDocumentKind.SelfInvoice))
        {
            // Registered ⇔ the party carries GST details that are not B2C (a GSTIN + a Regular/Composition type).
            var supplierIsRegistered = shape.Party.PartyGst is { IsB2C: false };
            var doc = _rcm.GenerateSelfInvoice(voucherId, Date, Date, supplierIsRegistered, shape.Party.Id);
            if (doc is not null) undo.Push(() => _company.RemoveRcmDocument(doc));
            notes.Add(doc is null
                ? $"Self-invoice not raised — {shape.Party.Name} is registered and issues its own tax invoice (Rule 47A)."
                : $"Self-invoice No. {doc.SeriesNumber} generated (Rule 47A).");
        }

        if (GenerateRcmPaymentVoucher && !HasRcmDocument(voucherId, RcmDocumentKind.PaymentVoucher))
        {
            var doc = _rcm.GeneratePaymentVoucher(voucherId, Date, shape.Party.Id);
            undo.Push(() => _company.RemoveRcmDocument(doc));
            notes.Add($"Payment voucher No. {doc.SeriesNumber} generated (Rule 52).");
        }

        return notes.Count == 0 ? string.Empty : " " + string.Join(" ", notes);
    }

    private bool HasRcmDocument(Guid voucherId, RcmDocumentKind kind) =>
        _company.RcmDocuments.Any(d => d.SourceVoucherId == voucherId && d.Kind == kind);

    /// <summary>
    /// T2-214 (wave 18): the self-invoice or payment voucher already raised from the voucher being altered is a numbered
    /// document, so an alteration keeps it, once. Refused by name: an edit that would leave it describing a supply the
    /// voucher no longer records, and clearing its box, which cannot withdraw it.
    /// </summary>
    private string? RcmDocumentRefusal(Voucher existing, Voucher replacement)
    {
        foreach (var doc in _company.RcmDocuments.Where(d => d.SourceVoucherId == existing.Id))
        {
            var isSelfInvoice = doc.Kind == RcmDocumentKind.SelfInvoice;
            var name = $"{(isSelfInvoice ? "Self-invoice" : "Payment voucher")} No. {doc.SeriesNumber}";
            if (!replacement.Lines.Any(l => l.Gst is { IsReverseCharge: true }))
                return $"{name} was raised from this voucher for its reverse charge, and this alteration leaves no reverse "
                     + "charge on it. Undo that change, or cancel this voucher and raise a fresh one.";
            if (doc.SupplierLedgerId is { } supplier && DetectRcmShape()?.Party.Id != supplier)
                return $"{name} was raised from this voucher in the name of "
                     + $"'{_company.FindLedger(supplier)?.Name ?? "another supplier"}'. Put that supplier back, or cancel this "
                     + "voucher and raise a fresh one.";
            if (!(isSelfInvoice ? GenerateRcmSelfInvoice : GenerateRcmPaymentVoucher))
                return $"{name} has already been raised from this voucher, and clearing its box does not withdraw it. Tick "
                     + "the box again to alter the voucher.";
        }
        return null;
    }

    // =============================================================== Phase 10.11 S5b — ALTER a posted voucher

    /// <summary>The posted voucher this screen was opened to ALTER, or <see cref="Guid.Empty"/> for a fresh entry.</summary>
    private Guid _alteringVoucherId;

    /// <summary>
    /// Suppresses <see cref="Recalculate"/> while <see cref="RehydrateFrom(Voucher)"/> is mid-flight.
    ///
    /// <para>🔴 <b>Not an optimisation — a correctness guard.</b> In Single Entry, <c>Recalculate</c> calls
    /// <c>SyncSingleEntrySides</c>, which OVERWRITES line 0's amount with Σ of the remaining lines. Rehydration adds
    /// the posted lines one at a time, so the very first of those calls would see a single line, compute Σ of
    /// nothing, and stamp the account line's amount to <b>zero</b> — silently, before any of the other lines
    /// existed. One <c>Recalculate</c> runs at the end instead, when the collection is whole.</para>
    /// </summary>
    private bool _rehydrating;

    /// <summary>
    /// Whether the voucher being altered was POSTED in the Single-Entry shape — captured once by
    /// <see cref="RehydrateFrom(Voucher)"/> from the same predicate <see cref="SeedAlterationMode"/> used, and read
    /// by <see cref="SyncSingleEntrySides"/> so a Ctrl+H on a grid-keyed voucher cannot re-stamp its sides
    /// (finding L1-02). It is re-derived from the POSTED voucher rather than read off screen state, because screen
    /// state is precisely what a stray mode change has already corrupted.
    /// </summary>
    private bool _alteringPostedAsSingleEntry;

    /// <summary>
    /// Whether the voucher being altered was POSTED as an ITEM INVOICE — captured once by
    /// <see cref="RehydrateFrom(Voucher)"/> from <c>Voucher.HasInventoryLines</c>, which is PERSISTED, and read by
    /// <see cref="AcceptAlterationCore"/> to decide which accept verb runs. Re-derived from the POSTED voucher
    /// rather than read off <see cref="Mode"/> for the same reason <see cref="_alteringPostedAsSingleEntry"/> is:
    /// screen state is precisely what a stray Ctrl+H has already corrupted.
    /// </summary>
    private bool _alteringPostedAsItemInvoice;

    /// <summary>T2-199: the posted voucher is an accounting (service) invoice, re-keyed on the Particulars grid. Read off
    /// the PERSISTED flag at rehydration, for the reason <see cref="_alteringPostedAsItemInvoice"/> gives.</summary>
    private bool _alteringPostedAsAccountingInvoice;

    /// <summary>T2-203: the rehydration pre-fills a NEW voucher (Alt+2). See the row's <c>forDuplicate</c>.</summary>
    private bool _rehydratingForDuplicate;

    /// <summary>True when this screen is altering a POSTED voucher rather than entering a new one.</summary>
    public bool IsAltering => _alteringVoucherId != Guid.Empty; private bool IsAlteringInPlace => IsAltering && _memorandumConvertTarget is null;   // nb review: false once a type key makes this screen a memo conversion

    /// <summary>The posted voucher being altered, or <see cref="Guid.Empty"/> for a fresh entry.</summary>
    public Guid AlteringVoucherId => _alteringVoucherId;

    // ====================== census 4.17 clause (2), wave 15 track kc — a memorandum's voucher type is CHANGED here

    private VoucherType? _memorandumConvertTarget;

    /// <summary>
    /// The voucher type a MEMORANDUM being altered on this screen will be recorded as, once the operator changed
    /// its type with a voucher-type key; null otherwise. Vendor, by content (<c>help.tallysolutions.com/memorandum-voucher/</c>,
    /// last updated October 22, 2026): <i>"record the actual transaction by changing the voucher type and entering
    /// the required amount"</i>. Set by <see cref="SetMemorandumConvertTarget"/>; read by the shell's Ctrl+A, which
    /// converts rather than alters — since wave 18 nb by posting this screen through the target type's ordinary build
    /// (<see cref="AcceptMemorandumConversion"/>, IV-548), no longer through <c>LedgerService.ConvertToRegular</c>.
    /// </summary>
    public VoucherType? MemorandumConvertTarget => _memorandumConvertTarget;

    /// <summary>True once a memorandum's type was changed on this alteration screen (drives the header badge).</summary>
    public bool IsConvertingMemorandum => _memorandumConvertTarget is not null;

    /// <summary>The header badge: the type the memorandum becomes, and the key that ASKS to convert it — Ctrl+A raises
    /// the Y/N question, it does not convert on the keystroke (T2-196, wave 16 lb; IV-469).</summary>
    public string MemorandumConvertCaption => _memorandumConvertTarget is { } t
        ? $"→ {t.Name} (Ctrl+A asks to convert)"
        : string.Empty;

    /// <summary>
    /// Changes the voucher type this memorandum will be recorded as. Refuses by name (returns the sentence) on a
    /// screen that is not altering a posted memorandum, and on a target the engine would refuse (inactive, or not
    /// an accounting kind — <see cref="LedgerService.IsConvertibleTargetBaseType"/>). Nothing is posted here.
    /// </summary>
    public string? SetMemorandumConvertTarget(VoucherType target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (!IsAlteringPostedMemorandum)
            return "Only a memorandum being altered can have its voucher type changed.";
        // Wave 16 lb review 2 (IV-473): Ctrl+J > Cancelled Vouchers lists cancelled memoranda, and Ctrl+Enter (on the
        // row, or on the read-only detail Enter opens) brings one to this screen. Refused at the type key, by name.
        if (_company.FindVoucher(_alteringVoucherId) is { Cancelled: true })
            return "This memorandum is cancelled; a cancelled memorandum is not converted.";
        if (!target.IsActive)
            return $"'{target.Name}' is inactive; activate it before converting a memorandum into it.";
        if (!LedgerService.IsConvertibleTargetBaseType(target.BaseType) || VoucherTypeResolver.IsSpecialisedVariant(target))
            return $"A memorandum cannot be converted into '{target.Name}'; choose an accounting voucher type.";

        // Wave 18 nb: the type is changed from the Dr/Cr grid only. Ctrl+H on a Sales / Purchase target can move this
        // screen to an item or accounting invoice view, and a second type key from there would leave a Payment in
        // an invoice grid it has no builder for.
        if (!IsAsVoucherMode)
            return "Press Ctrl+H back to the Dr/Cr grid (As Voucher) before changing the voucher type again.";

        // Wave 18 nb (census 4.17, T2-215). Vendor, by content (help.tallysolutions.com/create-memorandum-voucher/,
        // last updated November 23, 2026): "Select the required voucher type and make the necessary changes." From
        // this key on, the screen IS the target type's entry screen — its reference capture, its withholding and
        // reverse-charge panels, its numbering and its advance / §34 pickers — so every change the operator makes is
        // made as that type allows, and Ctrl+A > Y posts through that type's ordinary build
        // (AcceptMemorandumConversion). Nothing is posted here.
        _type = target;
        _memorandumConvertTarget = target;
        // Wave 19 pc verify V1: Single Entry sits inside IsAsVoucherMode, so this key is taken IN Single Entry and the
        // Account's side can flip (Contra Dr -> Payment Cr) with no mode change. Re-prepare the order for the NEW type
        // before anything below can stamp, or line 0 keeps the old type's Account and every line is reversed.
        PrepareSingleEntryOrder();
        VoucherNumber = _service.NextNumber(target.Id);   // the target series' next number, not the memo's
        Title = $"{target.Name} Voucher";
        BuildVoucherClassOptions();
        BuildSection34Pickers();
        BuildAdvancePickers();
        RebuildAccountingInvoiceLedgers();
        RefreshItemLedgerChoices();   // T2-238 (2): the target type's classes decide which ledger is a round-off
        // Wave 19 pc (T2-228): the item invoice's value-ledger picker was built for the MEMORANDUM's family when the
        // screen opened; a Purchase target needs the Purchases family, exactly as a fresh Purchase entry offers.
        RefreshValueLedgerFamily();
        Message = $"Voucher type changed to {target.Name}. Make any changes the {target.Name} voucher needs, then "
                + "press Ctrl+A to convert the memorandum (you will be asked Y/N).";
        OnPropertyChanged(string.Empty);   // every type-derived gate and caption on the screen
        Recalculate();
        return null;
    }

    /// <summary>
    /// Wave 18 nb — true while this screen is altering a posted MEMORANDUM, before or after its type was changed by a
    /// voucher-type key (the screen's own <see cref="Type"/> is the target type after the key, so it cannot answer).
    /// </summary>
    public bool IsAlteringPostedMemorandum =>
        IsAltering
        && _company.FindVoucher(_alteringVoucherId) is { } posted
        && _company.FindVoucherType(posted.TypeId) is { BaseType: VoucherBaseType.Memorandum };

    /// <summary>
    /// Wave 18 nb (census 4.17, <c>T2-215</c>) — whether this screen can be converted, read when Ctrl+A raises the Y/N
    /// question. <paramref name="total"/> is the debit total keyed on the grid (what the question names).
    /// <para>🔴 <b>SUPERSEDES IV-452's amount-only rule.</b> Vendor, by content
    /// (<c>help.tallysolutions.com/create-memorandum-voucher/</c>, last updated November 23, 2026): <i>"Select the
    /// required voucher type and make the necessary changes."</i> After the type key this screen IS the target type's
    /// entry screen, so the date, ledgers, sides, added or removed lines, narrations, bill / cost-centre / bank /
    /// forex detail, the reference and Ctrl+T are whatever the operator made them, and
    /// <see cref="AcceptMemorandumConversion"/> posts them through the target type's ordinary build. Nothing is
    /// compared with the memorandum any more, because nothing is carried from it.</para>
    /// <para>What is still refused, each by name (<see cref="MemorandumConversionRefusal"/>): no type changed, the
    /// memorandum gone or cancelled, a grid the ordinary accept would refuse (half-filled, a bad split, out of
    /// balance), and an invoice view whose own Accept gate is closed. 🔴 Wave 19 pc (T2-228): the item and accounting
    /// invoice views and Single Entry are NO LONGER refused (IV-550 superseded); each posts through its own build.</para>
    /// </summary>
    public bool TryReadMemorandumConversion(out VoucherType? target, out Money? total, out string? refusal)
    {
        target = _memorandumConvertTarget;
        total = null;
        refusal = MemorandumConversionRefusal();
        if (refusal is not null) return false;

        // Wave 19 pc (T2-228): on an invoice view the question names the invoice value the party leg will carry (the
        // figure the screen shows as the party total), not the memorandum's grid, which an invoice view does not post.
        total = IsItemInvoice || IsAccountingInvoice
            ? new Money(decimal.Parse(PartyTotalText, System.Globalization.NumberStyles.Number,
                System.Globalization.CultureInfo.InvariantCulture))
            : new Money(Lines.Where(l => l.IsComplete && l.Side == DrCr.Debit).Sum(l => l.ParsedAmount));
        return true;
    }

    /// <summary>The named refusal a conversion from this screen meets before anything is posted, or null.</summary>
    private string? MemorandumConversionRefusal()
    {
        if (_memorandumConvertTarget is not { } target || !IsAltering)
            return "The voucher type has not been changed on this screen; nothing to convert.";

        if (_company.FindVoucher(_alteringVoucherId) is not { } memo)
            return "The memorandum being converted is no longer in this company's books — it may have been "
                 + "deleted meanwhile. Nothing was changed.";

        if (memo.Cancelled)
            return "This memorandum is cancelled; a cancelled memorandum is not converted.";

        // 🔴 Wave 19 pc (census 4.17, T2-228) — SUPERSEDES IV-550. Vendor, by content
        // (help.tallysolutions.com/create-memorandum-voucher/, last updated November 23, 2026): "Select the required
        // voucher type and make the necessary changes." — no limit is named, so the item and accounting invoice views
        // (Ctrl+H) and Single Entry are taken here exactly as on a fresh entry of the target type, and the post runs
        // through that view's own build (AcceptMemorandumConversion). The invoice views' readiness is the screen's own
        // Accept gate (CanAccept, kept by each view's recalculation); a not-ready invoice is refused before the
        // question, so "Y" is never asked about an invoice that cannot post.
        if (IsItemInvoice || IsAccountingInvoice)
        {
            if (IsAccountingInvoice && HeaderNarrationOrphanedByModeError() is { } orphanedOnInvoice)
                return orphanedOnInvoice;
            if (!CanAccept)
                return $"The {target.Name} {(IsItemInvoice ? "item" : "accounting")} invoice on this screen is not "
                     + "complete yet — it needs its party and at least one complete line. Nothing was converted.";
            return null;
        }

        // Wave 19 pc review R1: Single Entry has ONE Account line; a memorandum with more than one line on the Account's
        // side cannot be shown in it without reversing a line, so the stamp was withheld and the conversion is refused.
        if (IsSingleEntry && _singleEntryUnstamped)
            return $"This memorandum does not have exactly one {(SingleEntryAccountSide == DrCr.Credit ? "Cr" : "Dr")} line, so it "
                 + "has no single Account for Single Entry. Press Ctrl+H back to As Voucher to convert it to "
                 + $"{target.Name}. Nothing was converted.";

        if (HeaderNarrationOrphanedByModeError() is { } orphaned) return orphaned;
        if (PlainGridRefusal() is { } gridRefusal) return gridRefusal;

        if (!IsBalanced)
            return $"Voucher is out of balance (Dr {TotalDebitText} ≠ Cr {TotalCreditText}). Nothing was converted.";

        return null;
    }

    /// <summary>
    /// The memorandum this screen's accept is converting, or <see cref="Guid.Empty"/>. Set only for the duration of
    /// <see cref="AcceptMemorandumConversion"/>; read by <see cref="PostAndSave"/>, which retires the memorandum in
    /// the same guarded window as the post, before the one save.
    /// </summary>
    private Guid _convertingMemorandumId;

    /// <summary>
    /// Wave 18 nb (census 4.17, <c>T2-215</c>) — "Y" on the conversion question. Posts what this screen shows ONCE,
    /// through the target type's ORDINARY build and validation (<see cref="PostAndSave"/>: the withholding carve-out,
    /// the reverse-charge pair, the advance lines, the §34 link, the F3 registration and the reference all derived as
    /// on any fresh entry of that type), then removes the memorandum and writes ONE
    /// <see cref="VoucherEditVerb.ConvertMemorandum"/> line (<see cref="LedgerService.RetireConvertedMemorandum"/>),
    /// then saves once. Any refusal or failure, the save included, unwinds the whole window, so the book is left as
    /// it was: the memorandum on it, no regular voucher, no log line. Returns the converted voucher, or null with
    /// <see cref="Message"/> set.
    /// <para>The post-dated mark is the screen's own (Ctrl+T), carried onto the converted voucher, so the engine's
    /// "a post-dated memorandum loses its mark" refusal (IV-468) does not apply to this route: nothing is lost.</para>
    /// </summary>
    public Voucher? AcceptMemorandumConversion()
    {
        Message = null;
        if (MemorandumConversionRefusal() is { } refusal)
        {
            Message = refusal;
            return null;
        }

        var target = _memorandumConvertTarget!;
        var memoId = _alteringVoucherId;
        try
        {
            _service.EnsureMemorandumConvertible(memoId, target.Id, postDatedMarkCleared: true);
        }
        catch (InvalidOperationException ex)
        {
            Message = $"Cannot convert: {ex.Message}";
            return null;
        }

        // Wave 19 pc (T2-228): the whole-book guard. Each view's own accept removes its posted voucher on its refusal
        // exits; this window holds the rest of "a failure leaves the book unchanged" for every view in ONE place: the
        // retired memorandum and its log line go back, and a tax or reverse-charge ledger an engine created on the way
        // is removed (as AcceptAlteration's own window does).
        var ledgersBefore = _company.Ledgers.Select(l => l.Id).ToHashSet();
        var undo = new Stack<Action>();
        var committed = false;
        _convertingMemorandumId = memoId;
        try
        {
            // Wave 19 pc (T2-228) — the view's OWN build, in Accept()'s own order: an item invoice through
            // AcceptItemInvoice (its §34 essentials, stock, GST and TCS legs), an accounting invoice through
            // AcceptAccountingInvoice (SAC GST, its TDS carve and reverse charge), and the Dr/Cr grid or Single Entry
            // through PostAndSave. Each retires the memorandum in its own guarded window, before its one save
            // (RetireConvertingMemorandum).
            if (IsItemInvoice)
            {
                committed = AcceptItemInvoice();
                return committed ? _company.FindVoucher(SavedVoucherId) : null;
            }
            if (IsAccountingInvoice)
            {
                committed = AcceptAccountingInvoice();
                return committed ? _company.FindVoucher(SavedVoucherId) : null;
            }

            if (!ValidateSection34()) return null;
            var voucherId = Guid.NewGuid();
            committed = PostAndSave(voucherId, undo);
            return committed ? _company.FindVoucher(voucherId) : null;
        }
        catch (UnbalancedVoucherException)
        {
            Message = $"Voucher is out of balance (Dr {TotalDebitText} ≠ Cr {TotalCreditText}). Nothing was converted.";
            return null;
        }
        catch (InvalidVoucherException ex)
        {
            Message = $"Cannot convert: {ex.Message}";
            return null;
        }
        catch (InvalidOperationException ex)
        {
            Message = $"Cannot convert: {ex.Message}";
            return null;
        }
        finally
        {
            _convertingMemorandumId = Guid.Empty;
            if (!committed)
            {
                while (undo.Count > 0) undo.Pop().Invoke();
                // Wave 19 pc backstop (T2-228): whatever exit was taken, the book goes back to what it was — the
                // memorandum and its log line on it, no ledger an engine created on the way.
                RestoreRetiredMemorandum();
                UnwindLedgersCreatedSince(ledgersBefore);
            }
            _retiredMemorandum = null;
        }
    }

    /// <summary>
    /// Wave 19 pc (T2-228) — the memorandum this conversion retired, held until the save commits so any refusal exit
    /// of any view's accept (or <see cref="AcceptMemorandumConversion"/>'s own backstop) can put it back.
    /// </summary>
    private LedgerService.MemorandumRetirement? _retiredMemorandum;

    /// <summary>
    /// Wave 19 pc (T2-228) — called by EVERY accept path (plain grid / Single Entry, item invoice, accounting invoice)
    /// after its post and before its one save: when this screen is converting a memorandum, writes the ONE
    /// <see cref="VoucherEditVerb.ConvertMemorandum"/> line and removes the memorandum. A no-op (null) on any other
    /// screen. Returns the named refusal when the engine refuses; the caller then unwinds its post.
    /// </summary>
    private string? RetireConvertingMemorandum(Guid postedId)
    {
        if (_convertingMemorandumId == Guid.Empty) return null;
        try
        {
            _retiredMemorandum = _service.RetireConvertedMemorandum(_convertingMemorandumId, postedId);
            return null;
        }
        catch (InvalidOperationException ex)
        {
            return $"Cannot convert: {ex.Message}";
        }
    }

    /// <summary>Puts a retired memorandum (and its log line) back; a no-op when none was retired.</summary>
    private void RestoreRetiredMemorandum()
    {
        if (_retiredMemorandum is not { } retired) return;
        _retiredMemorandum = null;
        _service.RestoreUnconvertedMemorandum(retired);
    }

    /// <summary>The success sentence of every accept path: a conversion names itself, any other post reads as before.</summary>
    private string AcceptedMessage(Voucher posted, string tail = "") =>
        _convertingMemorandumId != Guid.Empty
            ? $"Memorandum converted to {_type.Name} No. {_company.FormatVoucherNumber(posted)}.{tail}"
            : $"{_type.Name} No. {_company.FormatVoucherNumber(posted)} accepted.{tail}";

    // =============================================================== F3 — Company/Tax Registration (census 6.23)

    private Guid _gstRegistrationId = GstRegistration.PrimaryId;

    /// <summary>
    /// 🔴 <b>THE REGISTRATION THIS VOUCHER WILL BE RECORDED UNDER</b> — the vendor's <b>F3 (Company/Tax
    /// Registration)</b> selection, carried on the screen that posts (census row 6.23; gap register
    /// <b>T2-121(i)</b>). <see cref="GstRegistration.PrimaryId"/> for the company's own first registration,
    /// which is the default and the only possible value on a single-registration book.
    ///
    /// <para><b>R7 — ATTESTED, opened BY CONTENT 2026-10-13.</b>
    /// <c>help.tallysolutions.com/tally-prime/gst-regular-sales/gst-sales-tally/</c>, verbatim: <i>"For
    /// TallyPrime 3.0 &amp; later, if you have multiple registrations, press F3 (Company/Tax Registration) and
    /// select the registration under which you want to create the voucher."</i> The same page dates the
    /// capability — <i>"For TallyPrime 2.1 or earlier, multiple registrations under the same company are not
    /// supported"</i>.</para>
    ///
    /// <para>🔴 <b>WHY THIS IS THE FIX FOR FOUR SEPARATE FINDINGS AND NOT A CONVENIENCE.</b> Before it,
    /// <see cref="Voucher.GstRegistrationId"/> was written in exactly TWO places in all of <c>src/</c> — the
    /// reversal stamp and the DB read-back — and <b>neither was a voucher-entry path</b>. So no voucher could
    /// ever carry a non-primary registration, and therefore <b>every non-primary registration's ITC gate,
    /// GSTR-3B and GSTR-6 rendered STRUCTURALLY ZERO</b> while an empty GSTR-3B looks exactly like a valid NIL
    /// return an operator could file. Rules 37 / 37A / 43 were unpostable there, and census row <b>6.24
    /// (ISD)</b> was arithmetically always zero because an ISD can only ever be an additional registration.
    /// This property is the missing half.</para>
    /// </summary>
    public Guid SelectedGstRegistrationId => _gstRegistrationId;

    /// <summary>The selected registration itself, or <c>null</c> when the company has no GST block at all.</summary>
    public GstRegistration? SelectedGstRegistration =>
        _company.Gst?.FindRegistration(_gstRegistrationId);

    /// <summary>Every registration the voucher could be recorded under — the primary plus the additional ones.
    /// Empty when the company has no GST block.</summary>
    public IReadOnlyList<GstRegistration> AvailableGstRegistrations =>
        _company.Gst?.AllRegistrations ?? Array.Empty<GstRegistration>();

    /// <summary>
    /// Whether the F3 selection is OFFERED at all. False on every single-registration book, which is why those
    /// books see no new affordance, keep F3 = Change Company, and post byte-identical vouchers (ER-13) — the
    /// vendor itself scopes the instruction with <i>"if you have multiple registrations"</i>.
    /// </summary>
    public bool CanSelectGstRegistration => _company.Gst is { IsMultiRegistration: true };

    /// <summary>The caption the screen header and the button bar show for the current selection.</summary>
    public string GstRegistrationCaption =>
        SelectedGstRegistration is { } r
            ? (string.IsNullOrWhiteSpace(r.Gstin) ? r.Name : $"{r.Name} — {r.Gstin}")
            : "—";

    /// <summary>
    /// The sentence that refuses the F3 selection on an ALTERATION, named rather than silent.
    /// <para>🔴 <b>THIS REFUSAL IS OURS AND IS LABELLED AS SUCH.</b> The vendor's page says F3 selects the
    /// registration to <i>"create the voucher"</i> under; it does not say what moving a POSTED voucher between
    /// registrations does, and nothing sourceable was found that does. Moving one is not an edit to a field —
    /// it moves the voucher out of one filed return and into another, under a different GSTIN, which is the
    /// wrong-filed-document class this build refuses by construction elsewhere (<c>GstReportSupport</c>'s own
    /// unscoped-return throw). So an alteration CARRIES the posted attribution verbatim, exactly as it carries
    /// the provisional-state vector under <c>LedgerService.Replace</c> §12.8, and the selector says so instead
    /// of appearing to work. See <c>docs/invented-vs-cloned.md</c>.</para>
    /// </summary>
    public const string RegistrationLockedOnAlterationRefusal =
        "The GST registration a voucher was recorded under cannot be changed by altering it — the voucher " +
        "belongs to that registration's filed return. Cancel or delete it and record it again under the other " +
        "registration.";

    /// <summary>
    /// Whether F3 (Company/Tax Registration) is locked on this screen: an alteration of a posted voucher keeps the
    /// registration it was recorded under (<see cref="RegistrationLockedOnAlterationRefusal"/>).
    /// <para>🔴 Wave 19 pc (census 4.17, T2-228) — SUPERSEDES IV-549 (a): NOT locked on a memorandum conversion. After
    /// the voucher-type key the screen posts a NEW voucher of the target type (the memorandum belongs to no filed return
    /// — it is off the books), so the registration is picked exactly as on a fresh entry. Vendor, by content
    /// (<c>help.tallysolutions.com/create-memorandum-voucher/</c>, last updated November 23, 2026): <i>"Select the
    /// required voucher type and make the necessary changes."</i></para>
    /// </summary>
    public bool IsGstRegistrationLocked => IsAlteringInPlace;

    /// <summary>
    /// Applies an F3 (Company/Tax Registration) selection. Returns <c>null</c> on success, or the named sentence
    /// to show the operator.
    /// <para>Refuses an id the company does not hold, so a stale picker row can never stamp a voucher with a
    /// registration that has since been deleted.</para>
    /// </summary>
    public string? SelectGstRegistration(Guid registrationId)
    {
        if (IsGstRegistrationLocked) return RegistrationLockedOnAlterationRefusal;
        if (_company.Gst is not { } gst)
            return "This company has no GST details, so there is no registration to record the voucher under.";
        if (gst.FindRegistration(registrationId) is not { } chosen)
            return "That GST registration is no longer on this company. Nothing was changed.";

        _gstRegistrationId = chosen.Id;
        OnPropertyChanged(nameof(SelectedGstRegistrationId));
        OnPropertyChanged(nameof(SelectedGstRegistration));
        OnPropertyChanged(nameof(GstRegistrationCaption));
        // T2-209: the registration's State decides CGST + SGST or IGST, so the figures on screen are re-derived here,
        // not at the next keystroke.
        Recalculate();
        return null;
    }

    /// <summary>
    /// 🔴 <b>Stamps <see cref="Voucher.GstRegistrationId"/> on a voucher this screen is about to post, and is
    /// the ONLY place on this screen that writes it.</b> Called on every <c>new Voucher(...)</c> this file
    /// <b>POSTS</b> — the three creation paths (plain grid, accounting invoice, item invoice) and the two
    /// alteration replacements — so a path cannot be added that posts an unattributed voucher without deleting
    /// a call.
    ///
    /// <para>🔴 <b>FIVE OF THE SIX, AND THE SIXTH IS NAMED RATHER THAN GLOSSED.</b> An earlier draft of this
    /// sentence said "every <c>new Voucher(...)</c> this file builds", which is <b>not true</b> and is the kind
    /// of near-miss claim this project keeps catching. The sixth is the <c>temp</c> voucher in the
    /// additional-cost landed-rate <b>preview</b>: it is handed to
    /// <c>AdditionalCostApportionment.ForPurchase</c> to compute display columns, is <b>never posted and never
    /// persisted</b>, and that apportionment does not read the registration. So it correctly carries no stamp —
    /// and saying which one and why is what lets a future reader confirm that rather than take it on trust.</para>
    ///
    /// <para><b>The primary is written as <c>null</c>, never as the all-zero Guid.</b> That is the contract
    /// <c>vouchers.gst_registration_id</c> has carried since v61 and the reason no book was ever back-filled:
    /// NULL <i>means</i> the company's own first registration. Writing <c>Guid.Empty</c> instead would also
    /// violate the column's <c>REFERENCES gst_registrations(id)</c> clause, since the primary registration
    /// deliberately has no row in that table.</para>
    ///
    /// <para><b>On an ALTERATION the posted value is carried verbatim</b> (see
    /// <see cref="RegistrationLockedOnAlterationRefusal"/>): <paramref name="carryFrom"/> is the posted voucher,
    /// and its attribution — including a <c>null</c> — is what the replacement gets.</para>
    /// </summary>
    private Voucher StampGstRegistration(Voucher voucher, Voucher? carryFrom = null)
    {
        voucher.GstRegistrationId = carryFrom is not null
            ? carryFrom.GstRegistrationId
            : _gstRegistrationId == GstRegistration.PrimaryId ? null : _gstRegistrationId;
        // Wave 18 nd (T2-212, v75): the import-of-goods flag rides the same one stamping point, so every posting path
        // (and every alteration, which re-opens the flag from the posted voucher) carries it. A Purchase only.
        voucher.IsImportOfGoods = IsPurchaseInvoice && IsImportOfGoods;
        return voucher;
    }

    /// <summary>
    /// Wave 18 nd (census 6.12, T2-212; schema v75): this purchase records an <b>import of goods</b> — GSTR-9 Table 6E
    /// "Import of goods (including supplies from SEZs)"; the vendor's nature of transaction "Imports Taxable (Goods)".
    /// Shown on a GST Purchase; changes no posting, only where the ITC is reported.
    /// </summary>
    [ObservableProperty] private bool _isImportOfGoods;

    /// <summary>True where <see cref="IsImportOfGoods"/> is offered: a Purchase on a GST company.</summary>
    public bool ShowImportOfGoods => IsPurchaseInvoice && _company.GstEnabled;

    /// <summary>
    /// 🔴 <b>True while this screen holds keying that discarding it would DESTROY</b> — the predicate the shell's
    /// type F-keys (F4–F9) consult before they replace this screen with another voucher type.
    ///
    /// <para><b>The defect it closes (S5d/S5e review, C9 — MAJOR).</b> The F4–F9 button-bar rows were enabled on
    /// <c>hasCompany</c> alone, and <c>OpenVoucher</c> → <c>OpenPageColumn</c> → <c>ClearSubScreens</c> sets
    /// <c>VoucherEntry = null</c> unconditionally, so ONE plain F8 replaced a half-keyed entry with a blank Sales
    /// one — measured: <c>Line0 amount now = ''</c>, <c>Narration now = ''</c>, <c>Notice</c> and <c>Message</c>
    /// both empty. No prompt, no notice, nothing.</para>
    ///
    /// <para>🔴 <b>WHY IT IS NOT WRITTEN ON <see cref="IsAltering"/>, and this is the load-bearing decision.</b>
    /// The review's completeness critic SPLIT this finding for exactly this reason: the silent discard is a
    /// voucher-ENTRY-screen defect, not an alteration-screen one. A guard written on <c>IsAltering</c> would have
    /// closed the alteration half and left a half-keyed NEW entry destroyed by the same keystroke — the more
    /// common case of the two. The alteration case is the worse half only because it ADDITIONALLY tears down the
    /// report column beneath it, which the new-entry case has none of. <c>IsAltering</c> appears below as one
    /// DISJUNCT (a rehydrated screen always holds work, whether or not the operator has typed into it yet), never
    /// as the gate.</para>
    ///
    /// <para><b>An UNTOUCHED fresh screen is deliberately not "work".</b> F4–F9 switching voucher type on a blank
    /// entry is useful, shipped and unchanged (ER-13) — narrowing that would be a behaviour change dressed as a
    /// defect fix. The four grids are asked with the SAME <c>IsBlank</c> predicate each row already exposes to its
    /// own validation, so this cannot drift from what the screen calls empty.</para>
    ///
    /// <para><b>What this deliberately does NOT decide.</b> What the type F-key ought to do INSTEAD on an
    /// alteration screen is a separate, corpus-scoped question: the corpus attests exactly one conversion —
    /// memorandum → payment via F5 on the memorandum alteration screen (Book 664311548) — and
    /// <c>MainWindowViewModel.ConvertMemorandum</c> exists with zero production callers and no key route. That
    /// limb is NOT built here.</para>
    /// </summary>
    public bool HasUnsavedWork =>
        IsAltering
        || Lines.Any(l => !l.IsBlank)
        || InventoryLines.Any(l => !l.IsBlank)
        || AccountingInvoiceLines.Any(l => !l.IsBlank)
        || AdditionalCosts.Any(r => !r.IsBlank)
        || ItemLedgers.Any(r => !r.IsBlank)
        || !string.IsNullOrWhiteSpace(Narration);

    /// <summary>
    /// 🔴 <b>S5b's entry door — opens this screen on a POSTED voucher, pre-filled, or refuses BY NAME.</b>
    ///
    /// <para>The result is never a bare <c>null</c> and never a silent no-op: it holds either a rehydrated view
    /// model or a family-specific sentence saying why this voucher's posted shape cannot be rebuilt from the entry
    /// screen. See <see cref="VoucherAlterationEligibility"/> for the thirty-row enumeration behind those refusals,
    /// and design §6.6a for their derivation.</para>
    ///
    /// <para><b>Accepting an alteration is <see cref="AcceptAlteration"/>, NOT <see cref="Accept"/></b>, and
    /// <see cref="Accept"/> hard-refuses on an altering screen. <c>Accept</c> is build + <c>Post</c> + REGISTRATION
    /// SIDE EFFECTS: it re-runs <c>DetectTdsContext</c>, <c>DetectRcmShape</c> and <c>BuildAdvanceLines</c> against
    /// <b>today's</b> masters, so a voucher that carried no withholding carve at posting could ACQUIRE one on a
    /// narration-only alteration — and one that carried a carve could lose it. It would also mint a fresh
    /// <see cref="Guid"/> and post a SECOND voucher, leaving the original standing (§6.6a.6, fourth thing).</para>
    /// </summary>
    public static VoucherAlterationOpen ForAlter(
        Company company,
        Guid voucherId,
        CompanyStorage storage,
        Action onSaved,
        Action onCancelled)
    {
        ArgumentNullException.ThrowIfNull(company);

        if (VoucherAlterationEligibility.RefusalFor(company, voucherId) is { } refusal)
            return VoucherAlterationOpen.Refused(refusal);

        // Both are non-null: RefusalFor returned null, which it only does after resolving each of them.
        var voucher = company.FindVoucher(voucherId)!;
        var type = company.FindVoucherType(voucher.TypeId)!;

        // The date is deliberately NOT passed to the constructor: RehydrateFrom sets it, and having exactly one
        // writer is what makes that assignment falsifiable by a test (a voucher that is not the latest in the book
        // would otherwise open on the constructor's default and no assertion could tell).
        var entry = new VoucherEntryViewModel(company, type, storage, onSaved, onCancelled);
        return entry.RehydrateFrom(voucher) is { } lineRefusal
            ? VoucherAlterationOpen.Refused(lineRefusal)
            : VoucherAlterationOpen.Opened(entry);
    }

    // =============================================================== W2-15 — DUPLICATE a posted voucher (Alt+2)

    /// <summary>
    /// 🔴 <b>W2-15's entry door — opens a FRESH entry screen PRE-FILLED from a posted voucher, or refuses BY
    /// NAME.</b> Census row 5.4.
    ///
    /// <para><b>Fidelity (R7; RULING 14 — grounded on the vendor's own help, the corpus being gone).</b>
    /// <i>help.tallysolutions.com/day-book-tally/</i> names the Day-Book verb verbatim as <i>"Press
    /// <b>Alt</b>+<b>2</b> (Duplicate Vch)"</i>, and states its numbering for the case this screen opens on — the
    /// <b>same date</b> — as <i>"the duplicated voucher receives the next available number for that voucher
    /// type"</i>. That is exactly <c>LedgerService.NextNumber</c> (max + 1), which the constructor already
    /// previewed and which <see cref="DetachAsDuplicate"/> puts back after the rehydration has overwritten it with
    /// the SOURCE voucher's own number.</para>
    ///
    /// <para>🔴 <b>THE DIVERGENCE, LABELLED AS OURS (RULING 9), because it is not this slice's to fix.</b> The
    /// vendor's other limb — a duplicate whose date the operator MOVES <i>"takes the last voucher number for that
    /// type on the new date"</i> — presupposes a date-scoped numbering engine. This application numbers a type
    /// globally as max + 1 with no date scope at all, so our duplicate keeps max + 1 whatever the operator does to
    /// the date. Re-engineering that would change the number every voucher in the product gets, not just a
    /// duplicate's, so it is recorded here and pinned by a test rather than smuggled in.</para>
    ///
    /// <para><b>Why it reuses <see cref="RehydrateFrom(Voucher)"/> and then DETACHES, rather than having a
    /// prefill of its own.</b> The rehydration is the documented inverse of the four line writers — it inverts the
    /// engine's derived legs so the grid holds what the operator KEYED, seeds the entry mode from the POSTED
    /// shape rather than the type's opening default, and carries the provisional-state vector. A second,
    /// independent "copy the voucher onto the screen" would be a parallel implementation of all of that, free to
    /// drift; the class of defect this codebase already records against every pair of independently-derived
    /// projections. One inverse, two doors.</para>
    ///
    /// <para><b>Why the SAME eligibility predicate.</b> A duplicate is re-keyed on precisely the grid an
    /// alteration is re-keyed on, so "can this posted shape be rebuilt from the entry screen?" is the identical
    /// question and gets the identical answer. Asking a weaker question here would let a duplicate open a shape
    /// the screen cannot express and post a corrupted second copy of it — strictly worse than the alteration
    /// case, because nothing on screen would say the original had been misread.</para>
    ///
    /// <para><b>What Accept then does, and why that is right.</b> The result is NOT altering, so
    /// <see cref="Accept"/> runs — build + <c>Post</c> + the registration side effects. That is correct for a
    /// duplicate and wrong for an alteration, which is the whole reason the two doors differ: a duplicate is a
    /// NEW document and must be stamped by today's masters (a party that has since acquired a
    /// <c>DeducteeType</c> carves withholding on the copy), whereas an alteration must not acquire or lose one.
    /// </para>
    /// </summary>
    public static VoucherAlterationOpen ForDuplicate(
        Company company,
        Guid voucherId,
        CompanyStorage storage,
        Action onSaved,
        Action onCancelled)
    {
        ArgumentNullException.ThrowIfNull(company);

        if (VoucherAlterationEligibility.RefusalFor(company, voucherId) is { } refusal)
            return VoucherAlterationOpen.Refused(refusal);

        var voucher = company.FindVoucher(voucherId)!;
        var type = company.FindVoucherType(voucher.TypeId)!;

        var entry = new VoucherEntryViewModel(company, type, storage, onSaved, onCancelled)
        {
            _rehydratingForDuplicate = true,
        };
        if (entry.RehydrateFrom(voucher) is { } lineRefusal)
            return VoucherAlterationOpen.Refused(lineRefusal);

        entry.DetachAsDuplicate();
        return VoucherAlterationOpen.Opened(entry);
    }

    /// <summary>
    /// Turns a screen that <see cref="RehydrateFrom(Voucher)"/> has just pre-filled from a posted voucher back
    /// into a <b>fresh entry</b>: it forgets which voucher it was filled from, and takes back the next-number
    /// preview the rehydration overwrote.
    ///
    /// <para>🔴 <b>Both lines are load-bearing, and each fails differently if dropped.</b>
    /// <list type="bullet">
    ///   <item>Leaving <c>_alteringVoucherId</c> set would make Ctrl+A run <see cref="AcceptAlteration"/> — the
    ///     copy would <b>REPLACE the original</b> instead of joining it, so a verb whose entire purpose is to
    ///     produce a second document would destroy the first one. There is no message that would report this: the
    ///     screen would say "altered", which is exactly what it did.</item>
    ///   <item>Leaving <see cref="VoucherNumber"/> at the source voucher's own number would post the copy under
    ///     the SAME document number as the original — two documents, one number, on a book that renders that
    ///     number onto tax invoices.</item>
    /// </list></para>
    ///
    /// <para>The two <c>_alteringPostedAs…</c> flags are deliberately left as the rehydration set them: they
    /// record the shape the SOURCE was posted in, and their only readers are
    /// <see cref="SyncSingleEntrySides"/> (which consults <c>_alteringPostedAsSingleEntry</c> only under
    /// <see cref="IsAltering"/>, now false) and <c>AcceptAlterationCore</c> (which this screen can no longer
    /// reach). Clearing them would be a change no test could fail, so it is not made.</para>
    /// </summary>
    private void DetachAsDuplicate()
    {
        _alteringVoucherId = Guid.Empty;
        VoucherNumber = _service.NextNumber(_type.Id);

        // 🔴 Census 4.7/4.8 — THE §34(2) OVERRIDE IS DROPPED ON A DUPLICATE, AND THIS LINE EXISTS BECAUSE THE
        // ALTERATION WORK WOULD OTHERWISE HAVE OPENED A HOLE HERE.
        //
        // `RehydrateSection34From` now seeds `CdnOverrideTimeLimit` from the posted note, which is right for an
        // ALTERATION (the posting already exercised it on a voucher that is on the book either way) and WRONG
        // for a duplicate — this method's own summary states the rule: "a duplicate is a NEW document and must
        // be stamped by today's masters". Carried, the override would let a fresh §34 credit note past the
        // 30-November cut-off with the operator never seeing the guard. The rest of the §34 panel IS kept: a
        // duplicate of a note adjusting an invoice is a note adjusting that same invoice, and `Accept` mints it
        // a link of its own through `RegisterSection34Link`.
        CdnOverrideTimeLimit = false;

        // 🔴 T2-165 / IV-324 — THE LEGACY VALUE-LEDGER CARRY IS DROPPED ON A DUPLICATE, for the same reason. The
        // rehydrate carries a pre-wave-11 outward debit note's Purchase Returns ledger so an ALTERATION re-opens on
        // its own figures; on a duplicate it would stay selected and Ctrl+A would post a NEW outward note with its
        // value on Purchase Returns, the T2-165 shape (GSTR-9C 5R = −value). The picker is rebuilt to today's family
        // (Sales) and falls to its first ledger, which the operator sees before accepting.
        if (_carriedLegacyValueLedgerId is not null)
        {
            _carriedLegacyValueLedgerId = null;
            _stockLedgersBuiltForPurchaseFamily = null;   // force the rebuild so the carried ledger leaves the picker
            RefreshValueLedgerFamily();
        }

        // 🔴 T2-174 verifier (wave 13, IV-388) — THE OPTIONAL ORIGINAL PUT BACK FOR AN ALTERATION IS TAKEN OFF A
        // DUPLICATE. `RehydrateSection34From` returns a note's own Optional original to the picker so an ALTERATION
        // keeps the posted link. A duplicate is a NEW note, and `BuildSection34Pickers` does not offer a new note an
        // Optional sale; left in, Ctrl+A minted a fresh link naming a supply that is not on the books. The panel
        // falls to the consolidated reference carrying the original's number and date — where a duplicate of a note
        // whose original is no longer offered (a cancelled one) already lands. The selection moves BEFORE the option
        // is removed, so a bound ComboBox never sees its selected item vanish.
        if (CdnOriginalInvoices.FirstOrDefault(o => o.Invoice is { Optional: true }) is { Invoice: { } optional } optionalOption)
        {
            if (ReferenceEquals(SelectedCdnOriginalInvoice, optionalOption))
            {
                SelectedCdnOriginalInvoice = CdnOriginalInvoices.FirstOrDefault(o => o.IsConsolidated)
                                          ?? SelectedCdnOriginalInvoice;
                CdnOriginalInvoiceNumber = _company.FormatVoucherNumber(optional);
                CdnOriginalInvoiceDateText = ApexDate.Format(optional.Date);
            }
            CdnOriginalInvoices.Remove(optionalOption);
            UpdateSection34Panel();
        }
    }

    /// <summary>
    /// Re-keys this freshly-constructed screen from <paramref name="voucher"/>. Returns <c>null</c> on success, or a
    /// named refusal when a line cannot be re-keyed (the master-drift and forex cases
    /// <see cref="VoucherLineViewModel.RehydrateFrom"/> owns, which need the REAL panel gates and so cannot be
    /// decided from the posted voucher alone).
    ///
    /// <para>🔴 <b>The provisional-state vector is carried onto the live header properties, not into a frozen
    /// snapshot</b> (design §12.8 consequence 2). <c>Replace</c> REFUSES a change to <c>Optional</c>,
    /// <c>PostDated</c> or <c>ApplicableUpto</c>, so a rehydration that dropped one would turn a silent balance
    /// move into a loud failure — which is exactly why that refusal exists. Carrying them onto the live properties
    /// (rather than freezing them and rebuilding from the frozen copy) keeps the OTHER half honest too: an operator
    /// who really does press Ctrl+L gets the engine's refusal naming the verb they should have used, instead of
    /// having their keystroke silently ignored.</para>
    /// </summary>
    private string? RehydrateFrom(Voucher voucher)
    {
        // 🔴 S5e — WHICH GRID re-keys this voucher is decided ONCE, here, off the POSTED voucher, and every
        // branch below reads this local rather than the screen's live Mode: Mode is what a stray Ctrl+H has
        // already moved by the time an operator can press anything, which is exactly the class of hole
        // AcceptAlterationCore's Single-Entry gate was added for.
        _alteringPostedAsItemInvoice = voucher.HasInventoryLines;
        _alteringPostedAsAccountingInvoice = voucher.IsAccountingInvoice && !voucher.HasInventoryLines;

        // 🔴 S5c — INVERT the engine's own legs FIRST, so the grid holds what the operator KEYED. On a
        // TDS-carved voucher the posted party leg is the DERIVED net and a separate TDS-Payable leg sits beside it;
        // filling the grid from the posted lines would show the operator a net they never typed and, on accept,
        // re-carve THAT net — drifting the party credit by exactly the withholding. The refusal returned here is
        // the same one VoucherAlterationEligibility.DerivedLegRefusal already made, so this cannot open a shape the
        // predicate refuses; it is repeated because the two must never diverge and there is only one implementation.
        //
        // 🔴 AND IT IS SKIPPED ON AN ITEM INVOICE, for the reason VoucherAlterationEligibility.DerivedLegRefusal
        // states in full: Invert refuses any GST stamp that is not half of a reverse-charge pair, which is correct
        // for the Dr/Cr grid (nothing on that screen writes one) and WRONG for the item grid, whose own
        // ComputeItemInvoiceGst stamped it and re-derives it on accept. Running it here would refuse every
        // GST-bearing purchase invoice for a reason that does not apply to the screen re-keying it. The two must
        // not diverge, so BOTH the predicate and this method route on the same one property.
        VoucherAlterationDerivedLegs.Inversion? inverted = null;
        if (!_alteringPostedAsItemInvoice && !_alteringPostedAsAccountingInvoice
            && VoucherAlterationDerivedLegs.Invert(_company, voucher, out inverted) is { } inversionRefusal)
            return inversionRefusal;

        _alteringVoucherId = voucher.Id;
        _rehydrating = true;
        try
        {
            SeedAlterationMode(voucher);

            // The voucher's OWN number, not the NextNumber preview the constructor computed — this screen is not
            // adding to the sequence. Replace accepts a replacement carrying the voucher's own number by name.
            VoucherNumber = voucher.Number;
            Date = voucher.Date;
            Narration = voucher.Narration ?? string.Empty;

            // 🔴 v66 / census 6.23 — the posted voucher's GST REGISTRATION, seeded so the header shows which
            // registration's return this voucher belongs to while it is being altered. It is seeded and NOT
            // editable: SelectGstRegistration refuses while IsGstRegistrationLocked (an in-place alteration; wave 19 pc:
            // a memorandum conversion is a fresh entry and may re-pick it), and StampGstRegistration carries the
            // posted value verbatim onto the replacement. See RegistrationLockedOnAlterationRefusal for why.
            _gstRegistrationId = voucher.GstRegistrationId ?? GstRegistration.PrimaryId;

            // 🔴 the provisional-state vector — see this method's summary.
            IsOptional = voucher.Optional;
            IsPostDated = voucher.PostDated;

            // T2-214: the boxes say what this voucher HAS. A duplicate is a new document and has neither yet.
            if (!_rehydratingForDuplicate)
            {
                GenerateRcmSelfInvoice = HasRcmDocument(voucher.Id, RcmDocumentKind.SelfInvoice);
                GenerateRcmPaymentVoucher = HasRcmDocument(voucher.Id, RcmDocumentKind.PaymentVoucher);
            }
            if (voucher.ApplicableUpto is { } upto) ApplicableUptoText = ApexDate.Format(upto);

            // 🔴 Census 4.7/4.8 — THE §34 PANEL, SEEDED FROM THE POSTED LINK. Without this a posted §34 note
            // re-opens with the panel OFF and every field blank, so the operator is shown a note that is not the
            // one on the book — and `ReplaceSection34Link` would then read an empty panel. See that method.
            RehydrateSection34From(voucher);

            // The counterparty capture is only keyed on a Purchase/Sales; on every other type AcceptAlteration
            // carries the posted values straight through instead (TryResolveReferenceCapture hands back null/null
            // off those two natures, which would DROP a reference an import had put there).
            if (ShowReferenceCapture)
            {
                ReferenceNo = voucher.ReferenceNo ?? string.Empty;
                ReferenceDateText = voucher.ReferenceDate is { } refDate ? ApexDate.Format(refDate) : string.Empty;
            }

            // Wave 18 nd (T2-212, v75): the import-of-goods flag re-opens as it was posted.
            IsImportOfGoods = voucher.IsImportOfGoods;

            if (_alteringPostedAsItemInvoice)
            {
                if (RehydrateItemInvoiceFrom(voucher) is { } itemRefusal)
                    return "This voucher cannot be re-opened for alteration: " + itemRefusal;
            }
            else if (_alteringPostedAsAccountingInvoice)
            {
                if (RehydrateAccountingInvoiceFrom(voucher) is { } serviceRefusal)
                    return "This voucher cannot be re-opened for alteration: " + serviceRefusal;
            }
            else
            {
                Lines.Clear();
                foreach (var posted in inverted!.KeyedLines)
                {
                    var line = AddLine(posted.Side);
                    if (line.RehydrateFrom(posted) is { } refusal)
                        return "This voucher cannot be re-opened for alteration: " + refusal;
                }

                // Census 5.11 (v68): the narrations just loaded into an editable field under their line — the
                // operator may clear or rewrite these, so CommitAlteration's dropped-narration guard excuses them.
                _editableLineNarrations = Lines.Select(l => l.ToLineNarration()).OfType<string>().ToList();

                // 🔴 The withholding panel opens on the section that was POSTED, not on the expense ledger's
                // default. Without this the panel would default through DefaultNatureFor(expense) — and if that
                // master default has moved since posting, the operator would be shown a section the voucher never
                // carried and AcceptAlteration's pin check would refuse an alteration nobody had changed.
                if (inverted!.Tds is { } tdsPin && _company.FindNatureOfPayment(tdsPin.NatureId) is { } postedNature)
                    SelectedTdsNature = postedNature;
            }
        }
        finally
        {
            _rehydrating = false;
        }

        Recalculate();
        return null;
    }

    /// <summary>
    /// 🔴 <b>Seeds the entry mode from the VOUCHER, never from the voucher type's opening default</b> (design
    /// §6.6a.6 answer 2). <c>HasInventoryLines</c> and <c>IsAccountingInvoice</c> are both PERSISTED, and
    /// <c>Replace</c> refuses a change to the latter by name — so a Sales type whose opening default is an item
    /// invoice would otherwise re-open a plain Dr/Cr Sales in the wrong grid and post a different voucher.
    ///
    /// <para><b>Single Entry is seeded only when the posted shape actually IS one, and that condition is not
    /// cosmetic.</b> Single Entry is not persisted — it is a re-render of the same lines — so it can only be
    /// inferred. <c>SyncSingleEntrySides</c> stamps line 0 to the account side, every other line to the opposite,
    /// and rewrites line 0's amount to Σ of the rest. On a voucher that genuinely was keyed in Single Entry those
    /// are all no-ops by construction; on a Payment keyed in the double-entry grid with two bank credits, they
    /// would silently FLIP a side and REWRITE an amount. So the shape is tested, and a voucher that does not match
    /// it re-opens in the plain Dr/Cr grid — which posts through the identical path.</para>
    /// </summary>
    private void SeedAlterationMode(Voucher voucher)
    {
        // 🔴 S5e — THE ITEM-INVOICE BRANCH IS NOW LIVE. It shipped stubbed and documented as unreachable
        // (finding L2-10) because EntryModeRefusal refused the whole family at the door; that refusal is gone
        // (S5e for purchases, T2-11 for sales), so every item invoice reaches this line and it is the landing site the
        // stub was kept for. Deleting it no longer reddens nothing: the screen would open a stock-bearing voucher on the
        // plain Dr/Cr grid, show the derived legs as editable rows, and AcceptAlterationCore's mode gate would then
        // refuse an alteration the operator could not fix.
        if (voucher.HasInventoryLines) { Mode = VoucherEntryMode.ItemInvoice; return; }

        // The service-invoice branch is live for SALES since T2-199 and for PURCHASES since T2-214.
        if (voucher.IsAccountingInvoice) { Mode = VoucherEntryMode.AccountingInvoice; return; }

        _alteringPostedAsSingleEntry = IsPostedAsSingleEntry(voucher);
        Mode = _alteringPostedAsSingleEntry ? VoucherEntryMode.SingleEntry : VoucherEntryMode.AsVoucher;
    }

    /// <summary>
    /// Whether <paramref name="voucher"/>'s posted lines are exactly the shape Single Entry produces — one
    /// account-side line FIRST, every other line on the opposite side. A balanced voucher of that shape has line
    /// 0's amount equal to Σ of the rest, so <c>SyncSingleEntrySides</c>'s stamp is provably a no-op on it.
    ///
    /// <para><b>One clause, deliberately, and here is why the obvious second one is not here.</b> The natural
    /// spelling adds <c>voucher.Lines[0].Side == SingleEntryAccountSide</c> — but for a POSTED voucher that is
    /// IMPLIED: the voucher is balanced, so if every line from index 1 onward sits on the particulars side, line 0
    /// must sit on the account side or Σ Dr ≠ Σ Cr. A mutation run confirmed it: deleting that clause reddened
    /// nothing, because no reachable voucher can fail it while passing the clause below. A guard no test can fail
    /// is dead code wearing the costume of safety, so it is stated in prose instead.</para>
    /// </summary>
    private bool IsPostedAsSingleEntry(Voucher voucher) =>
        CanBeSingleEntry
        && voucher.Lines.Skip(1).All(l => l.Side == SingleEntryParticularsSide);

    /// <summary>
    /// 🔴 <b>Accepts an ALTERATION — the same keying as <see cref="Accept"/>, with no registration side effect, and
    /// ending in <c>LedgerService.Replace</c>.</b> Returns <c>false</c> with <see cref="Message"/> set on any
    /// refusal.
    ///
    /// <para><b>Why it ends in <c>Replace</c> and never in <c>Post</c> (design §3.4, binding).</b>
    /// <c>BankAllocation.BankDate</c> is written onto a POSTED voucher by a later human action
    /// (<c>BankReconciliation.SetBankDate</c>) and exists NOWHERE on this screen, so
    /// <see cref="VoucherLineViewModel.ToBankAllocation"/> never writes one. A <c>Post</c> would therefore destroy
    /// every bank reconciliation date on the voucher, silently, with no test failing.
    /// <c>Replace.CarryBankDatesForward</c> is what compensates — including its ECHO rule, which exists precisely
    /// because this caller hands back the posted date it read.</para>
    ///
    /// <para><b>Why it re-runs eligibility.</b> The screen may have been open while a master moved. Eligibility is
    /// cheap and the alternative is a refusal from the engine phrased in terms the operator never saw.</para>
    ///
    /// <para><b>Line tax is not echoed, and cannot be.</b> Finding L3-07 binds this caller to RE-DERIVE line tax
    /// rather than carry a stale stamp, because GSTR-1 and GSTR-3B read the STAMPED taxable value, not the posted
    /// amounts — so an echo makes a return declare a figure the book does not hold. <see cref="BuildPlainEntryLines()"/>
    /// is constructed WITHOUT any <c>gst</c>/<c>tds</c>/<c>tcs</c> argument, so there is no code path here that could
    /// carry one forward; every derived leg on the replacement is built fresh by
    /// <see cref="ReDeriveEngineLegs"/> through the same engine that posted it.</para>
    ///
    /// <para>🔴 <b>S5c — and the DETECTION problem S5b left behind.</b> This method still runs NO detection of
    /// its own: the POSTED voucher decides WHETHER a leg is derived, the amended content decides HOW MUCH, and any
    /// disagreement is refused by name. That is why a narration-only alteration cannot ACQUIRE a withholding
    /// because a party master gained a <c>DeducteeType</c> after posting, and cannot LOSE one because a master
    /// lost it. See <see cref="VoucherAlterationDerivedLegs"/> for the rule in full.</para>
    /// </summary>
    public bool AcceptAlteration()
    {
        Message = null;

        // 🔴 THE SAME WHOLE-WINDOW ROLLBACK Accept HAS (see the `undo` stack there), and for the same measured
        // reason. ApplyReStamp calls the IMPURE RcmService.BuildReverseCharge — which calls
        // GstService.EnsureRcmOutputLedger — BEFORE the shape-drift check can refuse, so a REFUSED alteration was
        // leaving new tax ledgers on the company: measured, "RCM Output CGST" and "RCM Output SGST" added by a
        // refusal, the in-memory canonical export no longer identical, and then PERSISTED by the next unrelated
        // save. It reproduced on two unrelated fixtures — a supplier state moved after posting, and an
        // import-of-services voucher with NO master drift at all — so it is generic to any refusal whose
        // re-resolution reaches a tax head the book does not yet have.
        //
        // A LEDGER SNAPSHOT rather than a per-engine undo, on purpose: it catches every ledger any engine on this
        // path creates, including the ones a future family will add, without each engine having to report what it
        // made. And a WHOLE-WINDOW guard rather than a patch at each refusal exit, because this method has nine of
        // them and PostAndSave's own history is that a per-exit rollback leaks from the exits nobody thought of.
        var ledgersBefore = _company.Ledgers.Select(l => l.Id).ToHashSet();
        var committed = false;
        try
        {
            committed = AcceptAlterationCore();
            return committed;
        }
        finally
        {
            if (!committed) UnwindLedgersCreatedSince(ledgersBefore);
        }
    }

    /// <summary>
    /// The body of <see cref="AcceptAlteration"/>, run inside that method's rollback window. Returns false ⇒ refused
    /// with <see cref="Message"/> set, and every ledger the engines created on the way is unwound by the caller.
    /// </summary>
    private bool AcceptAlterationCore()
    {
        if (!IsAltering)
        {
            Message = "This screen is entering a new voucher, not altering a posted one — use Accept.";
            return false;
        }

        if (_company.FindVoucher(_alteringVoucherId) is not { } existing)
        {
            Message = "The voucher being altered is no longer in this company's books — it may have been deleted "
                    + "meanwhile. Nothing was changed.";
            return false;
        }

        // 🔴 S5e — AN ITEM INVOICE IS ACCEPTED BY ITS OWN VERB, and which verb runs is decided by the POSTED
        // voucher, never by the live Mode. Both halves matter: a voucher posted as an item invoice must not be
        // accepted from the plain grid (its inventory lines and derived legs are not in Lines at all, so the
        // replacement would carry NO stock and a hand-keyed pair of rows), and a voucher posted on the plain grid
        // must not be accepted from the item grid (which would invent inventory lines the voucher never had).
        if (_alteringPostedAsItemInvoice)
        {
            if (!IsItemInvoice)
            {
                Message = "This voucher was entered as an ITEM INVOICE — its stock lines and its derived Dr/Cr "
                        + "legs live on the item grid, not on the plain Dr/Cr grid you are looking at. Press "
                        + "Ctrl+H to switch back to it before accepting, or the replacement would carry no stock "
                        + "at all.";
                return false;
            }
            return AcceptItemInvoiceAlteration(existing);
        }

        // T2-199: the same rule for a service invoice — its rows live on the Particulars grid, so only that grid accepts.
        if (_alteringPostedAsAccountingInvoice)
        {
            if (!IsAccountingInvoice)
            {
                Message = "This voucher was entered as an ACCOUNTING INVOICE. Its service lines are on the Particulars "
                        + "grid, not on the one you are looking at. Press Ctrl+H to switch back to it before accepting.";
                return false;
            }
            return AcceptAccountingInvoiceAlteration(existing);
        }

        // 🔴 Ctrl+H is still live on an altering screen, and it must not become a back door into a family S5b
        // refuses. Both invoice modes key their voucher from a DIFFERENT collection — InventoryLines and
        // AccountingInvoiceLines — which this method does not read at all, so accepting in one of them would post
        // the old plain-grid lines while the operator was looking at (and had possibly keyed) an invoice grid.
        // The two arms above are the families with an inverse of their own; a plain-grid voucher flipped into an
        // invoice mode by a stray Ctrl+H is refused here.
        if (!IsAsVoucherMode)
        {
            Message = "This voucher is being altered on the plain Dr/Cr grid. Switch back to it before accepting — "
                    + "it was not entered as an invoice, and the invoice grids are not what this alteration would "
                    + "post.";
            return false;
        }

        // 🔴 AND CTRL+H'S OTHER HALF — the one the gate above does NOT close (finding L1-02, a measured BLOCKER).
        // Single Entry sits INSIDE IsAsVoucherMode by design (it is a re-render of the same lines, which is what
        // keeps Accept routing to the plain path), so one ChangeMode() on an altering Payment/Receipt/Contra walked
        // straight past the check above. Entering the mode runs SyncSingleEntrySides, which stamps line 0 to the
        // account side, EVERY other line to the opposite side, and rewrites line 0's amount to Σ of the rest — on a
        // voucher keyed in the Dr/Cr grid with two bank credits that silently FLIPS every side and REWRITES an
        // amount. The replacement still balances, so Replace accepted it and the alteration reported success while
        // an expense became an income and cash went UP on a payment.
        //
        // 🔴 THIS IS THE SECOND OF TWO HALVES, and on its own it is NOT enough — measured. OnModeChanged's own
        // comment records that "leaving it simply stops re-stamping, so the lines survive the flip intact", so a
        // gate that only fires while IsSingleEntry is true is walked past by pressing Ctrl+H TWICE: the sides are
        // flipped on the way in and stay flipped on the way out. The stamp is therefore blocked at its source (see
        // SyncSingleEntrySides), and this gate exists because accepting from a view that does not describe the
        // voucher is wrong even when it is no longer destructive.
        //
        // The shape is re-derived from the POSTED voucher, not read off screen state, by the same predicate
        // SeedAlterationMode used: on a voucher genuinely keyed in Single Entry the stamp is a no-op by
        // construction, so that shape is still free to accept.
        if (IsSingleEntry && !IsPostedAsSingleEntry(existing))
        {
            Message = "This voucher was keyed in the Dr/Cr grid, not in Single Entry. Accepting it here would "
                    + "re-stamp every line's side and rewrite the first line's amount, so switch back to the "
                    + "Dr/Cr grid before accepting.";
            return false;
        }

        if (SingleEntryUnstampedRefusal() is { } noSingleAccount)   // T2-234: a second Account-side line keyed in the grid
        {
            Message = noSingleAccount;
            return false;
        }

        if (VoucherAlterationEligibility.RefusalFor(_company, _alteringVoucherId) is { } refusal)
        {
            Message = refusal;
            return false;
        }

        if (PlainGridRefusal() is { } gridRefusal)
        {
            Message = gridRefusal;
            return false;
        }

        // 🔴 The engine's own legs, re-derived. Invert reads the POSTED voucher again (not screen state) so the
        // pin is a fact about the book rather than about anything the operator may have moved since it opened.
        if (VoucherAlterationDerivedLegs.Invert(_company, existing, out var inverted) is { } inversionRefusal)
        {
            Message = inversionRefusal;
            return false;
        }

        var entryLines = BuildPlainEntryLines(out var sources);
        if (ReDeriveEngineLegs(existing, inverted!, sources, entryLines) is { } deriveRefusal)
        {
            Message = deriveRefusal;
            return false;
        }

        if (entryLines.Count < 2)
        {
            Message = "A voucher needs at least two lines.";
            return false;
        }

        DateOnly? applicableUpto = null;
        if (IsReversing)
        {
            if (!ApexDate.TryParse(ApplicableUptoText, Date, out var upto))
            {
                Message = ApexDate.ErrorFor(ApplicableUptoText);
                return false;
            }
            if (upto < Date)
            {
                Message = "Applicable Upto must be on or after the voucher date.";
                return false;
            }
            applicableUpto = upto;
        }

        // Off a Purchase/Sales the screen never captures a reference, so the POSTED values are carried rather than
        // re-read as null — otherwise an imported Journal's reference would be dropped by the alteration.
        var referenceNo = existing.ReferenceNo;
        var referenceDate = existing.ReferenceDate;
        if (ShowReferenceCapture && !TryResolveReferenceCapture(out referenceNo, out referenceDate)) return false;

        var replacement = new Voucher(
            existing.Id,                 // clause 2 — the Guid is every outside link's only handle
            existing.TypeId,             // the preserved number belongs to THIS type's sequence
            Date,
            entryLines,
            number: existing.Number,     // clause 3 — Replace accepts the voucher's own number by name
            narration: string.IsNullOrWhiteSpace(Narration) ? null : Narration.Trim(),
            partyId: existing.PartyId,   // never keyed on the plain grid; dropping it would move the party analysis
            cancelled: existing.Cancelled,          // Cancel's verb, not Alter's — Replace refuses a change
            optional: IsOptional,                   // 🔴 the provisional-state vector, carried from the header
            postDated: IsPostDated,                 //    properties RehydrateFrom seeded from the posted voucher
            applicableUpto: applicableUpto,         //    (§12.8 — Replace refuses a change to any of the three)
            referenceNo: referenceNo,
            referenceDate: referenceDate,
            isAccountingInvoice: existing.IsAccountingInvoice); // get-only, and Replace refuses a change

        // v66 / census 6.23 — the attribution belongs to the registration's FILED return, so an alteration must
        // not move it (see RegistrationLockedOnAlterationRefusal).
        //
        // 🔴 `carryFrom` IS DEFENCE IN DEPTH AND IS HONESTLY LABELLED AS SUCH — it is NOT what makes this
        // correct today, and no test pins it. MEASURED, not assumed: dropping `carryFrom: existing` here leaves
        // VoucherGstRegistrationAttributionTests green at 5/5, because RehydrateFrom seeds _gstRegistrationId
        // from the posted voucher and SelectGstRegistration then REFUSES every reachable attempt to move it, so
        // the screen's own value is already the posted one. The load-bearing mechanism is that seed — removing
        // IT reddens Altering_a_posted_voucher_refuses_the_registration_change_by_name_and_carries_the_original
        // with `Expected: 7e5ce78c-… / Actual: 00000000-…`. This argument is kept, not deleted, because the
        // seed is one new door away from being bypassable and the field it guards decides which GSTIN a filed
        // document was issued under. Do NOT write a test claiming to pin this line: it would be pinning the
        // seed. (Same category as the Alt+X arm's !IsTyping clauses, labelled the same way for the same reason.)
        StampGstRegistration(replacement, carryFrom: existing);

        return CommitAlteration(
            existing, replacement,
            $"Voucher is out of balance (Dr {TotalDebitText} ≠ Cr {TotalCreditText}). Not altered.");
    }

    /// <summary>
    /// The shared tail of every alteration verb: <c>Replace</c>, then save, then report. Extracted so the plain-grid
    /// path and the item-invoice path cannot drift on the two things that are easy to get wrong here — that the
    /// engine's warnings reach the operator, and that a FAILED SAVE rolls the in-memory swap back.
    ///
    /// <para>🔴 <b>A FAILED SAVE ROLLS THE SWAP BACK</b>, exactly as the Alt+X arm rolls its flag back. The engine
    /// mutates the in-memory aggregate and the save happens after it, so without this the books would hold the
    /// amended voucher, the .db the original, and every later save would carry the divergence. Restoring is a
    /// rollback of a transaction that did not commit — the second <c>Replace</c> is safe because
    /// <c>CarryBankDatesForward</c> only ever WRITES to the replacement it is handed and never to the outgoing
    /// voucher, so <paramref name="existing"/> still holds the reconcile ticks it was posted with.</para>
    /// </summary>
    private bool CommitAlteration(Voucher existing, Voucher replacement, string unbalancedMessage)
    {
        // 🔴 Census 5.11 (v68) — a line narration the operator was never shown must not vanish on accept. See
        // VoucherAlterationDerivedLegs.DroppedLineNarrationRefusal. Ahead of every write, so nothing to roll back.
        if (VoucherAlterationDerivedLegs.DroppedLineNarrationRefusal(
                _company, existing.Lines, replacement.Lines, _editableLineNarrations,
                // The CURRENT narrations in the editable fields — the grid's, or (census 5.11 wave 8) the item
                // invoice's header and cost-row fields — see the guard.
                _alteringPostedAsItemInvoice ? CurrentInvoiceLegNarrations()
                    : _alteringPostedAsAccountingInvoice
                    ? AccountingInvoiceLines.Select(l => l.ToLineNarration())
                        .Append(NormaliseLegNarration(PartyLineNarration)).OfType<string>().ToList()
                    : Lines.Select(l => l.ToLineNarration()).OfType<string>().ToList(),
                "voucher") is { } dropped)
        {
            Message = dropped;
            return false;
        }

        if (RcmDocumentRefusal(existing, replacement) is { } documentRefusal)
        {
            Message = documentRefusal;
            return false;
        }

        // 🔴 THE OPTIONAL DELTA IS SPLIT OUT OF THE ALTERATION AND APPLIED THROUGH ITS OWN VERB, FIRST.
        //
        // WHAT WAS MEASURED HERE BEFORE THIS BLOCK EXISTED: the vendor's documented way to regularise a
        // provisional entry is *"you can regularise the transaction by opening it and pressing Ctrl+L (Regular)"*
        // (help.tallysolutions.com/tally-prime/accounting/accounting-entry-tally/, opened by content 2026-10-09;
        // the same page attests the other direction *"during voucher entry or in alteration mode"*). Both halves
        // of that route were already built — `RehydrateFrom` seeds `IsOptional` from the posted voucher and
        // `ToggleOptional` flips it on Ctrl+L — and then Ctrl+A threw, because §7.4 of `LedgerService.Replace`
        // REFUSES a replacement that moves the provisional-state vector. The operator saw
        // "Cannot alter: Replace does not change a voucher's provisional state (voucher …)". So the vendor's
        // regularise route dead-ended at an engine guard, and census rows 5.7/5.8 recorded the consequence as
        // "zero post-construction writers … a posted Optional voucher can never be regularised".
        //
        // 🔴 THE GUARD IS NOT WEAKENED, AND THAT IS THE WHOLE DESIGN. §7.4 says in as many words: *"The toggle
        // belongs on its own verb; a UI that wants Ctrl+L / Ctrl+T must call THAT verb rather than Replace."*
        // This is a screen doing exactly that. `SetOptional` moves the flag and logs it; `Replace` then runs with
        // the flag ALREADY at its new value on the live voucher, so its guard sees no delta and stays as strict as
        // it was for every other caller. Nothing in the engine was relaxed to make this work.
        //
        // WHY FIRST RATHER THAN AFTER: `Replace` reads `existing.Optional` fresh at its top, so the flag has to be
        // moved before it runs for the guard to pass. The cost is that every failure path below has to put the
        // flag back, which `RollBackOptional` does — and the save-failure path has to discard THREE log entries,
        // not two, in strict LIFO order. Both are handled explicitly rather than left to be rediscovered.
        var optionalWas = existing.Optional;
        VoucherEditLogEntry? optionalEntry = null;
        if (replacement.Optional != optionalWas)
        {
            try
            {
                _service.SetOptional(existing.Id, replacement.Optional);
            }
            catch (Exception ex) when (ex is InvalidVoucherException or InvalidOperationException)
            {
                Message = $"Cannot alter: {ex.Message}";
                return false;
            }
            optionalEntry = _company.LastVoucherEditLogEntry;
        }

        // 🔴 Census 5.8 (wave 10) — Ctrl+T in alteration, through its OWN verb, for the identical reason as Ctrl+L
        // above: §7.4 of Replace refuses a Post-Dated move. Applied AFTER SetOptional, so every rollback below
        // undoes it FIRST (LIFO). Before LedgerService.SetPostDated existed a post-dated cheque could never be
        // marked current from this screen; the operator got "Cannot alter: Replace does not change a voucher's
        // provisional state".
        var postDatedWas = existing.PostDated;
        VoucherEditLogEntry? postDatedEntry = null;
        if (replacement.PostDated != postDatedWas)
        {
            try
            {
                _service.SetPostDated(existing.Id, replacement.PostDated);
            }
            catch (Exception ex) when (ex is InvalidVoucherException or InvalidOperationException)
            {
                RollBackOptional(existing.Id, optionalEntry, optionalWas);
                Message = $"Cannot alter: {ex.Message}";
                return false;
            }
            postDatedEntry = _company.LastVoucherEditLogEntry;
        }

        IReadOnlyList<VoucherAlterationWarning> warnings;
        try
        {
            _service.Replace(existing.Id, replacement, out warnings);
        }
        catch (UnbalancedVoucherException)
        {
            RollBackPostDated(existing.Id, postDatedEntry, postDatedWas);
            RollBackOptional(existing.Id, optionalEntry, optionalWas);
            Message = unbalancedMessage;
            return false;
        }
        catch (Exception ex) when (ex is InvalidVoucherException or InvalidOperationException)
        {
            RollBackPostDated(existing.Id, postDatedEntry, postDatedWas);
            RollBackOptional(existing.Id, optionalEntry, optionalWas);
            Message = $"Cannot alter: {ex.Message}";
            return false;
        }

        // 🔴 Census 4.7/4.8 — THE §34 LINK'S INVERSE, AFTER Replace AND BEFORE THE SAVE, so the link and the
        // voucher it annotates reach disk in ONE aggregate write and are unwound together if that write fails.
        // A no-op on every voucher that is not a §34 note, so every other family is byte-identical (ER-13).
        //
        // 🔴 AFTER Replace rather than before, and the order is load-bearing: `Replace` is the step that can
        // still refuse (unbalanced, a provisional-state move, a diverged statutory record), and a link already
        // re-pointed at that moment would be left describing a replacement the book never took.
        var undoSection34 = new Stack<Action>();
        if (ReplaceSection34Link(existing.Id, undoSection34) is { } linkRefusal)
        {
            try { _service.Replace(existing.Id, existing, out _); }
            catch (Exception rollbackFailure)
                when (rollbackFailure is InvalidVoucherException or InvalidOperationException
                   or UnbalancedVoucherException)
            {
                Message = $"{linkRefusal} (Putting the original voucher back ALSO failed: "
                        + $"{rollbackFailure.Message} — close this company without saving.)";
                return false;
            }

            // The refused alteration appended one edit-log entry and the rollback Replace above appended a
            // second; neither describes anything that reached disk. Newest first — the only order
            // DiscardUncommittedEditLogEntry accepts. Same discipline as the save-failure path below.
            for (var i = 0; i < 2; i++)
                if (_company.LastVoucherEditLogEntry is { } appended)
                    _service.DiscardUncommittedEditLogEntry(appended);

            RollBackPostDated(existing.Id, postDatedEntry, postDatedWas);
            RollBackOptional(existing.Id, optionalEntry, optionalWas);
            Message = linkRefusal;
            return false;
        }

        // T2-214: a box ticked in alteration raises its document, as it does on a fresh entry; one already raised is kept.
        var rcmDocNote = replacement.Lines.Any(l => l.Gst is { IsReverseCharge: true }) && DetectRcmShape() is { } rcmShape
            ? GenerateRcmDocuments(existing.Id, rcmShape, undoSection34)
            : string.Empty;

        try
        {
            _storage.Save(_company);
        }
        catch (Exception ex) when (SaveFailure.IsReportable(ex))
        {
            try
            {
                // The link first, then the voucher — the mirror of the order they were applied in.
                while (undoSection34.Count > 0) undoSection34.Pop()();
                _service.Replace(existing.Id, existing, out _);

                // 🔴 v52 — DISCARD BOTH EDIT-LOG ENTRIES, NEWEST FIRST. The failed alteration appended one and the
                // rollback Replace immediately above appended a second; neither describes anything that reached
                // disk, and leaving them would make the next successful save on any screen persist a pair of
                // fictitious alterations. `DiscardUncommittedEditLogEntry` refuses anything but the most recent
                // entry, so this LIFO order is the only order it accepts — which is exactly the bound that stops
                // it being an audit-erasure API.
                for (var i = 0; i < 2; i++)
                    if (_company.LastVoucherEditLogEntry is { } appended)
                        _service.DiscardUncommittedEditLogEntry(appended);

                // 🔴 AND THE THIRD, LAST, BECAUSE LIFO IS THE ONLY ORDER THE DISCARD ACCEPTS. When Ctrl+L moved
                // the Optional flag, `SetOptional` appended an entry BEFORE the two above, so it is the most
                // recent one only once they are gone. `RollBackOptional` puts the flag back in the same call,
                // which matters more than the log line: a save that did not commit must not leave a voucher
                // Optional (or live) on the book while the .db holds the other state.
                RollBackPostDated(existing.Id, postDatedEntry, postDatedWas);
                RollBackOptional(existing.Id, optionalEntry, optionalWas);

                Message = $"Could not save the company: {ex.Message} The alteration was not kept — nothing was "
                        + "changed.";
            }
            catch (Exception rollbackFailure)
            {
                Message = $"Could not save the company: {ex.Message} Putting the original voucher back ALSO "
                        + $"failed ({rollbackFailure.Message}), so this company is now ahead of its file — close "
                        + "it without saving.";
            }
            return false;
        }

        SavedNumber = replacement.Number;
        SavedVoucherId = replacement.Id;             // census 5.11 — see SavedVoucherId
        Message = $"{_type.Name} No. {_company.FormatVoucherNumber(replacement)} altered." + rcmDocNote
                + WarningNote(warnings);
        _onSaved();
        return true;
    }

    private void RollBackPostDated(Guid voucherId, VoucherEditLogEntry? entry, bool restoreTo)
    {
        // The Ctrl+T sibling of RollBackOptional (census 5.8), bounded and swallowed the same way.
        if (entry is null) return;
        try
        {
            _service.DiscardUncommittedPostDatedChange(voucherId, entry, restoreTo);
        }
        catch (InvalidOperationException)
        {
        }
    }

    /// <summary>
    /// Puts a <c>SetOptional</c> back when the alteration it was part of did not commit. A no-op when Ctrl+L did
    /// not move the flag (<paramref name="entry"/> is <c>null</c>), which is the overwhelmingly common case.
    ///
    /// <para><b>The rollback is allowed to fail without taking the message with it.</b> Every caller is already on
    /// a failure path and has its own operator message to deliver; a throw from here would replace a precise
    /// refusal ("Voucher is out of balance…") with an engine-internal one, which is strictly worse for the
    /// operator. The flag's state is still correct in the one case that can actually matter — the engine's own
    /// guard refuses a rollback that describes no change — so swallowing here cannot silently move the books.</para>
    /// </summary>
    private void RollBackOptional(Guid voucherId, VoucherEditLogEntry? entry, bool restoreTo)
    {
        if (entry is null) return;
        try
        {
            _service.DiscardUncommittedOptionalChange(voucherId, entry, restoreTo);
        }
        catch (InvalidOperationException)
        {
            // See the summary: the caller's own refusal message is the more useful one.
        }
    }

    // =============================================================== Phase 10.11 S5e — the ITEM INVOICE inverse

    /// <summary>
    /// 🔴 <b>Re-keys the ITEM-INVOICE screen from a posted voucher — the inverse of
    /// <see cref="BuildItemInvoice"/>.</b> Returns <c>null</c> on success, or a named refusal.
    ///
    /// <para><b>Every posted leg is CLASSIFIED, and an unclassified one is refused.</b> The build writes exactly
    /// four kinds of accounting leg — the value (stock) leg, the derived party leg, the additional-cost debits and
    /// the engine's tax lines — so the inverse partitions the posted lines into those four and refuses anything
    /// left over BY NAME. A partition that silently ignored a leg it did not recognise would drop it from the
    /// replacement, which is the one outcome that must not be available: the voucher would still balance (the
    /// party leg is derived from the item rows, so it re-foots without it) and nothing downstream would notice.</para>
    ///
    /// <para>🔴 <b>The tax legs are deliberately NOT re-keyed — they are re-derived at accept.</b> Design finding
    /// L3-07 binds every alteration caller to RE-DERIVE a stamped GST figure rather than echo it, because GSTR-1
    /// and GSTR-3B read the STAMPED taxable value and not the posted amounts. <see cref="BuildItemInvoice"/> runs
    /// <c>ComputeItemInvoiceGst</c> from the amended item rows, and
    /// <see cref="AcceptItemInvoiceAlteration"/> pins the resulting SHAPE against the posted one, so a moved rate
    /// master is refused by name instead of silently restating a filed figure.</para>
    ///
    /// <para>🔴 <b>The additional-cost legs are recoverable BY PREDICATE, and that is what makes this a true
    /// inverse rather than a guess.</b> <c>AdditionalCostApportionment.ForPurchase</c> classifies them with no
    /// stored marker at all — a Purchase type with <c>TrackAdditionalCosts</c> on, a <c>Dr</c> line, and a ledger
    /// whose <c>MethodOfAppropriation</c> is non-null — and the valuation engine re-runs that predicate on every
    /// read. Rehydrating into <see cref="AdditionalCosts"/> rows over the same ledger set therefore reproduces the
    /// engine's own classification by construction; a ledger that has since LOST its method is refused, because
    /// re-accepting it would move the item landed rates without touching a figure on screen.</para>
    /// </summary>
    private string? RehydrateItemInvoiceFrom(Voucher voucher)
    {
        if (voucher.PartyId is not { } partyId)
            return "it was posted as an item invoice with no party ledger recorded on it. The party leg is DERIVED "
                 + "from that field, so the screen has nothing to derive it from.";

        if (Parties.FirstOrDefault(o => o.Ledger?.Id == partyId) is not { } partyOption)
            return "the party it was raised on is no longer in this company, so the derived party leg cannot be "
                 + "rebuilt.";
        SelectedParty = partyOption;

        // Census 4.7/4.8: the same two sides the build path derives, from the same one rule — so a posted note can
        // be re-opened for alteration. A two-way `IsPurchaseInvoice` test here would look for a Credit Note's party
        // on the debit side, find nothing, and refuse to re-open a voucher this screen itself had just written.
        var valueSide = ItemInvoiceValueSide;
        var partySide = ItemInvoicePartySide;

        var partyLegs = voucher.Lines.Where(l => l.LedgerId == partyId && l.Side == partySide).ToList();
        if (partyLegs.Count != 1)
            return partyLegs.Count == 0
                ? $"its party ('{partyOption.Ledger!.Name}') carries no {partySide} leg on the posted voucher, so "
                + "the derived party total cannot be identified."
                : $"its party ('{partyOption.Ledger!.Name}') is on {partyLegs.Count} separate legs. An item "
                + "invoice derives exactly one party leg, so this shape can only have arrived from an import.";
        var partyLeg = partyLegs[0];

        var valueLegs = voucher.Lines
            .Where(l => !ReferenceEquals(l, partyLeg) && l.Side == valueSide && !l.HasGst
                        && StockLedgers.Any(sl => sl.Id == l.LedgerId))
            .ToList();
        // 🔴 T2-165 residual (IV-324) — an outward §34 debit note posted before wave 11 carries its value on a
        // PURCHASE-family ledger (Purchase Returns), which the Sales-family picker no longer offers. Accept that one
        // legacy leg when this voucher already posts it, keep its ledger in the picker, and re-key it as posted:
        // re-opening must not move a figure, and the operator can still choose a Sales ledger before accepting.
        if (valueLegs.Count == 0 && IsOutwardSection34DebitNote)
        {
            var legacyLegs = voucher.Lines
                .Where(l => !ReferenceEquals(l, partyLeg) && l.Side == valueSide && !l.HasGst
                            && _company.FindLedger(l.LedgerId) is { } legacyLedger
                            && IsStockLegLedgerOfFamily(legacyLedger, purchaseFamily: true))
                .ToList();
            if (legacyLegs.Count == 1)
            {
                _carriedLegacyValueLedgerId = legacyLegs[0].LedgerId;
                _stockLedgersBuiltForPurchaseFamily = null;   // force the rebuild so the carried ledger is listed
                RefreshValueLedgerFamily();
                valueLegs = legacyLegs;
            }
        }
        if (valueLegs.Count != 1)
            return valueLegs.Count == 0
                ? $"no {StockLedgerCaption} leg on it points at a ledger this screen offers for the value leg, so "
                + "the item total has nothing to post against."
                // 🔴 CENSUS 2.6 MADE THIS SENTENCE'S OLD ENDING FALSE. It used to read "so this shape can only
                // have arrived from an import", and a split value leg is now the ORDINARY shape of an invoice
                // raised under a voucher class that pre-maps ledgers. Naming the real cause matters: an operator
                // told "an import" has nowhere to go, and one told "a voucher class" knows to raise a fresh
                // invoice under the same class instead. The refusal itself is unchanged — this screen re-derives
                // exactly one value leg, so re-accepting WOULD collapse the split.
                : $"it carries {valueLegs.Count} separate {StockLedgerCaption} legs — the shape a voucher class "
                + "that pre-maps ledgers posts. This screen derives exactly one value leg, so it cannot re-key "
                + "that split; cancel and raise a fresh invoice under the same class.";
        var valueLeg = valueLegs[0];
        SelectedStockLedger = StockLedgers.First(sl => sl.Id == valueLeg.LedgerId);

        // 🔴 T1-23 — the VALUE leg's bill-wise flag, checked AT THE DOOR, exactly as RehydrateInvoiceBillWise
        // checks the party's and for the same measured reason. The split itself is CARRIED (see
        // CaptureDerivedLegChildren), but a carried split whose ledger no longer maintains balances bill-by-bill
        // is refused by the ENGINE — "Ledger 'X' does not maintain balances bill-by-bill" — after the operator has
        // re-keyed the whole invoice. Only ONE direction is checkable here, and the asymmetry with the party is
        // deliberate: the party's panel can ACQUIRE a split the posted leg never had, so its rehydration compares
        // both ways; the value leg has no panel at all, so it can only ever lose one.
        if (valueLeg.HasBillAllocations && _company.FindLedger(valueLeg.LedgerId) is { } valueMaster
            && !valueMaster.MaintainBillByBill)
            return $"its {StockLedgerCaption} leg on '{valueMaster.Name}' carries "
                 + $"{valueLeg.BillAllocations.Count} bill-wise allocation(s) and '{valueMaster.Name}' no longer "
                 + "maintains balances bill-by-bill, so they could not be written back — re-accepting would drop "
                 + "them and leave that ledger's bill-wise outstanding unallocated.";

        var costLegs = new List<EntryLine>();
        foreach (var line in voucher.Lines)
        {
            if (ReferenceEquals(line, partyLeg) || ReferenceEquals(line, valueLeg)) continue;
            // T2-245: a TCS record of nil rides the party leg, and a second one the value leg. On any other leg it was not
            // posted by this screen, and the skip below would drop the leg's own amount with it.
            if (line.Tcs is { } nil && nil.TcsAmount == Money.Zero)
                return $"it carries a TCS record of nil ({nil.CollectionCode}) on "
                     + $"'{_company.FindLedger(line.LedgerId)?.Name ?? "an unknown ledger"}', which is neither the "
                     + $"customer's leg nor the {StockLedgerCaption} leg, so it can only have arrived from an import and "
                     + "cannot be re-derived.";
            if (line.HasGst || line.HasTcs) continue;        // re-derived at accept — see this method's summary
            if (line.Side != valueSide)
                // A downward round-off posted by a voucher class lands here: it is a leg on the side OPPOSITE the
                // value leg, which no hand-keyed item invoice produces. Refusing is right — this screen has no
                // panel to re-key it on — but the sentence has to name the likely cause or the operator is told
                // only that something unnameable is in the way.
                return $"it carries a leg on '{_company.FindLedger(line.LedgerId)?.Name ?? "an unknown ledger"}' "
                     + "that is none of the four an item invoice builds (the value leg, the party leg, an "
                     + "additional cost or an engine tax line) — a voucher class's round-off or additional entry "
                     + "has this shape. The screen cannot re-key it and re-accepting would drop it; cancel and "
                     + "raise a fresh invoice under the same class.";
            costLegs.Add(line);
        }

        if (RehydrateAdditionalCosts(voucher, costLegs) is { } costRefusal) return costRefusal;

        // 🔴 THE CHILD COLLECTIONS ARE CAPTURED HERE, WHERE THE PARTITION ALREADY KNOWS WHICH LEG IS WHICH.
        // Classifying a leg is not the same as reading it: the partition above resolves each posted line to a ROLE
        // and then reads only LedgerId and Amount out of it, so every optional collection hanging off it was left
        // behind and BuildItemInvoice rebuilt the leg bare. See CaptureDerivedLegChildren for what is carried and
        // what is (still) not.
        CaptureDerivedLegChildren(partyLeg, valueLeg, costLegs);
        LoadInvoiceLegNarrations(partyLeg, valueLeg, costLegs);

        InventoryLines.Clear();
        foreach (var posted in voucher.InventoryLines)
        {
            var row = AddInventoryLine();
            // T2-176: the §34 details were rehydrated first, so the value-only gate is already decidable here.
            row.AllowsValueOnly = IsOutwardSection34DebitNote;
            if (row.RehydrateFrom(posted, _rehydratingForDuplicate) is { } lineRefusal) return lineRefusal;
        }
        AddInventoryLine();   // one blank trailing row, so the grid is ready to type into (as a fresh entry is)

        return RehydrateInvoiceBillWise(partyLeg, partyOption.Ledger!);
    }

    /// <summary>
    /// T2-199 (wave 17, track ma; purchases T2-214, wave 18 track nc): re-keys the Particulars grid from a posted
    /// ACCOUNTING (service) INVOICE — the inverse of <see cref="BuildAccountingInvoice"/>. Returns <c>null</c>, or a named
    /// refusal.
    ///
    /// <para>The build writes the derived party leg, one leg on the other side per Particulars row, the engine's tax and, on
    /// a purchase, the TDS Payable leg and the reverse-charge pairs. Only the rows are re-keyed; the rest is re-derived at
    /// accept, so the party total can never be moved off the sum of the rows. Any other leg, and any detail on a leg this
    /// screen has no panel for, is refused by name rather than dropped.</para>
    /// </summary>
    private string? RehydrateAccountingInvoiceFrom(Voucher voucher)
    {
        if (voucher.PartyId is not { } partyId
            || Parties.FirstOrDefault(o => o.Ledger?.Id == partyId) is not { } partyOption)
            return "the party it was raised on is not recorded on it, or is no longer in this company, so the derived "
                 + "party leg cannot be rebuilt.";
        SelectedParty = partyOption;

        // On a purchase, take the withholding and the reverse-charge pairs out first; what is left is the same shape as a
        // sale with the sides exchanged.
        VoucherAlterationDerivedLegs.Inversion? inverted = null;
        if (IsPurchaseInvoice
            && VoucherAlterationDerivedLegs.InvertAccountingInvoice(_company, voucher, out inverted) is { } inversionRefusal)
            return inversionRefusal;
        var keyed = inverted?.KeyedLines ?? voucher.Lines;
        var (partySide, verb) = IsPurchaseInvoice ? (DrCr.Credit, "credit") : (DrCr.Debit, "debit");

        var partyLegs = keyed.Where(l => l.Side == partySide).ToList();
        if (partyLegs.Count != 1 || partyLegs[0].LedgerId != partyId || partyLegs[0].HasGst)
            return $"an accounting invoice {verb}s its party once and nothing else, and this one does not {verb} only "
                 + $"'{partyOption.Ledger!.Name}', so it can only have arrived from an import.";
        var partyLeg = partyLegs[0];
        if (partyLeg.CostAllocations.Count > 0 || partyLeg.BankAllocation is not null || partyLeg.Forex is not null)
            return $"its party leg on '{partyOption.Ledger!.Name}' carries a cost-centre, bank or currency detail this "
                 + "screen has no panel for, so re-accepting would drop it.";

        var serviceLegs = keyed.Where(l => l.Side != partySide && !l.HasGst).ToList();
        AccountingInvoiceLines.Clear();
        AddAccountingInvoiceLine();
        foreach (var leg in serviceLegs)
        {
            if (AccountingInvoiceLedgers.FirstOrDefault(l => l.Id == leg.LedgerId) is not { } ledger)
                return $"its leg on '{_company.FindLedger(leg.LedgerId)?.Name ?? "an unknown ledger"}' is not on a ledger "
                     + $"this grid offers (a service {(IsPurchaseInvoice ? "expense" : "income")} ledger), so it cannot be "
                     + "re-keyed.";
            if (leg.BillAllocations.Count > 0 || leg.CostAllocations.Count > 0 || leg.BankAllocation is not null
                || leg.Forex is not null)
                return $"its leg on '{ledger.Name}' carries a bill-wise, cost-centre, bank or currency detail this grid "
                     + "has no panel for, so re-accepting would drop it.";

            // The change hook keeps one blank row at the end, which is the row the next leg is keyed into.
            var row = AccountingInvoiceLines[^1];
            row.SelectedLedger = ledger;
            row.AmountText = ExactDecimalText(leg.Amount.Amount);
            row.LineNarration = leg.Narration ?? string.Empty;
            if (leg.Narration is not null) row.ShowLineNarration = true;
        }

        if (inverted is not null) SeedPostedWithholdingAndReverseCharge(inverted);

        PartyLineNarration = partyLeg.Narration ?? string.Empty;
        _editableLineNarrations = serviceLegs.Append(partyLeg).Select(l => l.Narration).OfType<string>().ToList();
        if (partyLeg.Narration is not null)
        {
            _invoiceLegNarrationLoaded = true;
            OnPropertyChanged(nameof(ShowInvoiceLineNarration));
        }

        return RehydrateInvoiceBillWise(partyLeg, partyOption.Ledger!);
    }

    /// <summary>
    /// T2-214: sets the TDS and reverse-charge panels to what the posted purchase accounting invoice says, so the build
    /// derives the same legs. Runs once the rows are keyed.
    ///
    /// <para><b>Posted with the family:</b> its section, its supply routing (off the stamped ITC scheme) and the recipient
    /// qualifiers, which are not stored: the first pair under which exactly the posted rows fire. <b>Posted without it,</b>
    /// while today's masters would add it: "Not Applicable", so re-opening does not acquire a leg. A duplicate is a new
    /// document and takes today's masters (<see cref="ForDuplicate"/>).</para>
    /// </summary>
    private void SeedPostedWithholdingAndReverseCharge(VoucherAlterationDerivedLegs.Inversion posted)
    {
        if (posted.Tds is { } tds)
            SelectedTdsNature = _company.FindNatureOfPayment(tds.NatureId);
        else if (!_rehydratingForDuplicate && DetectTdsShape() is not null)
            SelectedTdsNature = TdsNotApplicable;

        if (posted.Rcm is not { } rcm)
        {
            if (!_rehydratingForDuplicate && FiringReverseChargeLedgerIds().Count > 0)
                SelectedRcmSupplyKind = RcmNotApplicable;
            return;
        }

        if (rcm.IsImportOfServices)
            SelectedRcmSupplyKind = RcmSupplyKinds.First(k => k.Kind == RcmService.SupplyKind.ImportOfServices);
        foreach (var (promoter, bodyCorporate) in new[] { (false, true), (true, true), (false, false), (true, false) })
        {
            (RcmRecipientIsPromoter, RcmRecipientIsBodyCorporate) = (promoter, bodyCorporate);
            if (FiringTaxables().SequenceEqual(rcm.PostedTaxables!)) return;
        }
        (RcmRecipientIsPromoter, RcmRecipientIsBodyCorporate) = (false, true);   // none fits: refused by name at accept

        IEnumerable<decimal> FiringTaxables() =>
            DetectRcmShape() is { } shape
                ? shape.Legs.Where(l => ResolveRcm(shape, l).Applies).Select(l => l.Taxable.Amount).OrderBy(a => a)
                : [];
    }

    // ------------------------------------------- the OPTIONAL PAYLOAD on the three DERIVED legs (review item 3)

    /// <summary>
    /// 🔴 <b>What one POSTED derived leg carried besides its ledger and its amount</b>, captured at rehydration so
    /// <see cref="BuildItemInvoice"/> can put it back instead of rebuilding the leg bare.
    ///
    /// <para><b>Why the AMOUNT is part of the record.</b> A cost allocation must foot its own leg exactly, per
    /// category (<c>VoucherValidator.EnsureCostAllocationsValid</c>), and a forex pair must reproduce the leg's
    /// base to the paisa (<c>EnsureForexValid</c>). So a carried child is sound only while the figure it was
    /// stamped against has not moved — carrying it blindly onto an amended leg would either be refused by the
    /// engine in words the operator never saw, or (for a split that happens still to foot) restate an attribution
    /// nobody re-cut. The amount is what makes "carry" and "refuse by name" separable.</para>
    ///
    /// <para>🔴 <b>WHAT IS CARRIED, AND WHAT IS STILL NOT.</b> <c>EntryLine</c>'s optional payload is
    /// <c>BillAllocations · CostAllocations · BankAllocation · Forex · Gst · Tds · Tcs · Payroll</c>.
    /// <c>Gst</c> is deliberately RE-DERIVED and its shape pinned; a <c>Tds</c>, a non-below-threshold <c>Tcs</c>
    /// or a <c>Payroll</c> detail on any leg is refused at the door by
    /// <see cref="RehydrateItemInvoiceFrom"/>'s own arms or by the derived-leg refusals beside them. The other
    /// FOUR are what this record carries.</para>
    ///
    /// <para>🔴 <b>The bill-wise split is carried on EVERY leg BUT the party's</b> (census T1-23). On the party leg
    /// it is RE-KEYED, because that is the one leg the screen has a panel for
    /// (<see cref="RehydrateInvoiceBillWise"/>) — carrying it there too would post the split twice. Everywhere else
    /// there is no panel at all, and the shipped code simply dropped it: a Purchase Accounts ledger with
    /// <c>MaintainBillByBill</c> set is legal (<c>EnsureBillAllocationsValid</c> gates only on that flag and on the
    /// split footing the line, neither of which is party-specific), and re-accepting silently left that ledger's
    /// bill-wise outstanding unallocated under a plain "… altered." message.</para>
    ///
    /// <para>🔴 <b>And the bank allocation is carried too</b> (census T1-22) — the limb this comment used to call
    /// "unexamined" and argue was unreachable. It IS reachable: the party picker offers <i>"(none)" + every
    /// ledger</i>, so a bank ledger can be the party of a cash-and-carry invoice, and a canonical import (or any
    /// <c>LedgerService.Replace</c> caller) can put an allocation on that leg. Measured, a re-accept destroyed the
    /// cheque number, its type, its instrument date AND the bank date a human had reconciled.</para>
    /// </summary>
    private sealed record CarriedLegChildren(
        Guid LedgerId,
        Money Amount,
        IReadOnlyList<BillAllocation> BillAllocations,
        IReadOnlyList<CostAllocation> CostAllocations,
        BankAllocation? Bank,
        ForexInfo? Forex,
        string? Narration = null)
    {
        /// <summary>Nothing to carry — the ordinary invoice, which therefore posts byte-identically (ER-13).</summary>
        public bool IsEmpty =>
            BillAllocations.Count == 0 && CostAllocations.Count == 0 && Bank is null && Forex is null;

        /// <summary>
        /// 🔴 <b>The children whose soundness depends on the leg's AMOUNT</b>, which is what separates them from the
        /// bank allocation. A bill-wise split must sum exactly to the line (<c>EnsureBillAllocationsValid</c>), a
        /// cost split must total it per category (<c>EnsureCostAllocationsValid</c>) and a forex pair must
        /// reproduce it to the paisa (<c>EnsureForexValid</c>) — so carrying one onto a leg the amendment moved
        /// either gets refused by the engine in words the operator never saw, or (for a split that happens still to
        /// foot) restates an attribution nobody re-cut. A <see cref="Domain.BankAllocation"/> carries no amount at
        /// all — <c>EnsureBankAllocationValid</c> does no split-sum check, it only demands a bank ledger — so it
        /// stays sound across an amount change and is carried regardless. Its <c>BankDate</c> is a separate
        /// question, and deliberately NOT this screen's: putting the allocation back is exactly what gives
        /// <c>LedgerService.Replace</c>'s <c>CarryBankDatesForward</c> a line to pair against, so §3.4's own
        /// carry-when-unmoved / clear-with-a-warning rule applies unchanged rather than being re-implemented here.
        /// </summary>
        public bool HasFootingChildren =>
            BillAllocations.Count > 0 || CostAllocations.Count > 0 || Forex is not null;
    }

    /// <summary>Census 5.11 (v68): the posted line narrations the alteration loaded into an editable field (the
    /// Dr/Cr and Single Entry grids; and, since wave 8, an item invoice's party, value and additional-cost legs).</summary>
    private List<string> _editableLineNarrations = new();

    /// <summary>
    /// 🔴 <b>Census 5.11 wave 8 (IV-235)</b> — loads the posted party and value legs' narrations into their header
    /// fields (the cost rows' are loaded by <see cref="RehydrateAdditionalCosts"/>), records them as EDITABLE so
    /// <see cref="CommitAlteration"/>'s guard honours a deliberate clear, and keeps the fields visible when the
    /// type's flag has since been switched off.
    /// </summary>
    private void LoadInvoiceLegNarrations(EntryLine partyLeg, EntryLine valueLeg, List<EntryLine> costLegs)
    {
        PartyLineNarration = partyLeg.Narration ?? string.Empty;
        ValueLineNarration = valueLeg.Narration ?? string.Empty;
        _editableLineNarrations = new[] { partyLeg, valueLeg }.Concat(costLegs)
            .Select(l => l.Narration).OfType<string>().ToList();
        if (_editableLineNarrations.Count == 0) return;
        _invoiceLegNarrationLoaded = true;
        foreach (var row in AdditionalCosts.Concat(ItemLedgers)) row.ShowLineNarration = true;
        OnPropertyChanged(nameof(ShowInvoiceLineNarration));
    }

    /// <summary>The invoice header and cost-row narrations as keyed NOW (see the dropped-narration guard).</summary>
    private List<string> CurrentInvoiceLegNarrations() =>
        new[] { NormaliseLegNarration(PartyLineNarration), NormaliseLegNarration(ValueLineNarration) }
            .Concat(AdditionalCosts.Concat(ItemLedgers).Select(r => r.ToLineNarration()))
            .OfType<string>().ToList();

    private CarriedLegChildren? _carriedValueLegChildren;
    private CarriedLegChildren? _carriedPartyLegChildren;
    private List<CarriedLegChildren>? _carriedCostLegChildren;

    /// <summary>
    /// Takes the child collections off the three kinds of posted derived leg the partition has just classified.
    /// Called ONLY from <see cref="RehydrateItemInvoiceFrom"/>, so every field stays null on a fresh entry and
    /// <see cref="BuildItemInvoice"/>'s Post caller is untouched.
    /// </summary>
    private void CaptureDerivedLegChildren(EntryLine partyLeg, EntryLine valueLeg, List<EntryLine> costLegs)
    {
        // 🔴 The PARTY leg's bill-wise split is captured as EMPTY, and that is the one asymmetry in this method.
        // RehydrateInvoiceBillWise re-keys it into the invoice Bill-wise panel and BuildItemInvoice writes the
        // panel's own rows back, so capturing it here as well would carry AND re-key one split — the party leg
        // would post it twice. Every other leg has no panel at all, which is why it is captured there (T1-23).
        _carriedPartyLegChildren = Capture(partyLeg, carryBills: false);
        _carriedValueLegChildren = Capture(valueLeg, carryBills: true);
        _carriedCostLegChildren = costLegs.Select(l => Capture(l, carryBills: true)).ToList();

        // Copied, not aliased: the posted lines are replaced wholesale by the build, and a captured reference to
        // a collection on a discarded object is the kind of thing that survives a review and not a refactor.
        static CarriedLegChildren Capture(EntryLine leg, bool carryBills) =>
            new(leg.LedgerId, leg.Amount,
                carryBills ? leg.BillAllocations.ToList() : Array.Empty<BillAllocation>(),
                leg.CostAllocations.ToList(), leg.BankAllocation, leg.Forex, leg.Narration);
    }

    /// <summary>
    /// Hands back the children <paramref name="carried"/> holds so the rebuilt leg can be stamped with them — or
    /// sets <see cref="Message"/> and returns <c>false</c> when the leg has moved out from under them.
    ///
    /// <para>The rule is two lines, and the second is the one T1-22 added. <b>(1) The LEDGER must not move</b> —
    /// every one of these children belongs to the ledger it was posted against (a cheque was drawn on the bank it
    /// names; a bill reference is that ledger's outstanding), and this screen has no panel to re-key any of them
    /// on, so a re-point is refused BY NAME. <b>(2) The AMOUNT must not move — for the FOOTING children only</b>
    /// (see <see cref="CarriedLegChildren.HasFootingChildren"/>). A bank allocation carries no amount and is
    /// therefore carried across an ordinary amendment, which is what keeps a cheque-paid invoice amendable at all;
    /// a bill-wise split, a cost split or a forex pair must reproduce the leg, so moving it is refused rather than
    /// dropped silently. Both directions are covered: a fresh entry (nothing captured) and a leg that carried
    /// nothing both fall straight through, so an ordinary invoice is unchanged (ER-13).</para>
    /// </summary>
    private bool TryCarryDerivedLegChildren(
        CarriedLegChildren? carried, string legCaption, Guid rebuiltLedgerId, Money rebuiltAmount,
        out IReadOnlyList<BillAllocation>? billAllocations,
        out IReadOnlyList<CostAllocation>? costAllocations,
        out BankAllocation? bank,
        out ForexInfo? forex,
        out string? narration)
    {
        billAllocations = null;
        costAllocations = null;
        bank = null;
        forex = null;
        // Census 5.11 (v68): the line narration rides the rebuilt leg while its LEDGER is unmoved. It is not a
        // child that refuses (it moves no figure); on a re-point it is simply not carried, and CommitAlteration's
        // dropped-narration guard then refuses by name rather than letting it vanish.
        narration = carried is not null && carried.LedgerId == rebuiltLedgerId ? carried.Narration : null;
        if (carried is null || carried.IsEmpty) return true;

        var postedName = _company.FindLedger(carried.LedgerId)?.Name ?? "a ledger no longer in this company";

        if (carried.LedgerId != rebuiltLedgerId)
        {
            var rebuiltName = _company.FindLedger(rebuiltLedgerId)?.Name ?? "another ledger";
            Message = $"The {legCaption} was posted on '{postedName}' carrying {CarriedChildrenCaption(carried)}, "
                    + $"and this alteration re-points it to '{rebuiltName}'. Those belong to the ledger they were "
                    + "posted against, and this screen has no panel to re-key them on, so accepting would "
                    + "silently drop them. Put the posted ledger back, or cancel this invoice and raise a fresh "
                    + "one.";
            return false;
        }

        if (carried.HasFootingChildren && carried.Amount != rebuiltAmount)
        {
            Message = $"The {legCaption} on '{postedName}' carries {FootingChildrenCaption(carried)} stated "
                    + $"against {carried.Amount}, and this alteration moves that leg to {rebuiltAmount}. A "
                    + "bill-wise split and a cost allocation must each foot their own leg and a forex amount must "
                    + "reproduce it to the paisa, and this screen has no panel to re-cut them on, so accepting "
                    + "would silently drop them. Restore the posted total, or cancel this invoice and raise a "
                    + "fresh one.";
            return false;
        }

        billAllocations = carried.BillAllocations.Count > 0 ? carried.BillAllocations : null;
        costAllocations = carried.CostAllocations.Count > 0 ? carried.CostAllocations : null;
        bank = carried.Bank;
        forex = carried.Forex;
        return true;
    }

    /// <summary>Names everything a leg carries, in the operator's terms, for the re-point refusal above.</summary>
    private static string CarriedChildrenCaption(CarriedLegChildren carried) =>
        JoinCaption(FootingCaptionParts(carried).Concat(
            carried.Bank is null
                ? Array.Empty<string>()
                : new[] { "a bank instrument reference (its type, number and instrument date)" }));

    /// <summary>
    /// Names only the children that have to FOOT the leg, for the moved-amount refusal — which the bank allocation
    /// never reaches, so naming it there would describe a loss that is not happening.
    /// </summary>
    private static string FootingChildrenCaption(CarriedLegChildren carried) =>
        JoinCaption(FootingCaptionParts(carried));

    private static IEnumerable<string> FootingCaptionParts(CarriedLegChildren carried)
    {
        if (carried.BillAllocations.Count > 0)
            yield return $"a bill-wise split across {carried.BillAllocations.Count} bill reference(s)";
        if (carried.CostAllocations.Count > 0)
            yield return $"{carried.CostAllocations.Count} cost-centre allocation(s)";
        if (carried.Forex is not null)
            yield return "a foreign-currency amount and rate";
    }

    /// <summary>"a", "a and b", "a, b and c" — so the refusal reads as a sentence at any count.</summary>
    private static string JoinCaption(IEnumerable<string> parts)
    {
        var list = parts.ToList();
        return list.Count switch
        {
            0 => "nothing",
            1 => list[0],
            _ => string.Join(", ", list.Take(list.Count - 1)) + " and " + list[^1],
        };
    }

    /// <summary>
    /// Re-keys the additional-cost rows from the posted debits that are neither the value leg, the party leg nor an
    /// engine tax line. Both directions of the tracking drift are refused: legs with the panel switched off would
    /// vanish, and no legs with the panel on is legitimate (the panel is optional, exactly as the plain grid's cost
    /// panel is, so only the OFF direction destroys posted data).
    /// </summary>
    private string? RehydrateAdditionalCosts(Voucher voucher, List<EntryLine> costLegs)
    {
        if (costLegs.Count == 0) return null;

        // T2-11: a SALES invoice has no additional-cost panel, so a leg here is an additional ledger (T2-238 (2)) or a
        // voucher class's additional entry, which is still refused.
        if (_type.BaseType == VoucherBaseType.Sales) return RehydrateItemLedgers(voucher, costLegs);

        if (!ShowAdditionalCosts)
            return $"it carries {costLegs.Count} additional-cost leg(s), and 'Track Additional Costs' is no longer "
                 + "on for this voucher type — the panel would not open, so re-accepting would drop them from the "
                 + "supplier's total and from the item landed rates.";

        AdditionalCosts.Clear();
        foreach (var leg in costLegs)
        {
            if (AdditionalCostLedgers.FirstOrDefault(l => l.Id == leg.LedgerId) is not { } ledger)
                return $"one of its additional-cost legs posts to "
                     + $"'{_company.FindLedger(leg.LedgerId)?.Name ?? "a ledger not in this company"}', which no "
                     + "longer carries a Method of Appropriation — the row cannot be re-keyed, and the valuation "
                     + "engine would stop loading it onto the item rates.";

            // Reuse the blank row OnAdditionalCostChanged has just appended rather than adding a second one, or
            // the panel comes back with a blank row between every pair of real ones.
            var row = AdditionalCosts.Count > 0 && AdditionalCosts[^1].IsBlank
                ? AdditionalCosts[^1]
                : AddAdditionalCostRow();
            row.SelectedLedger = ledger;
            row.AmountText = ExactDecimalText(leg.Amount.Amount);
            row.LineNarration = leg.Narration ?? string.Empty;   // census 5.11 wave 8 (IV-235) — editable now
        }

        if (AdditionalCosts.Count == 0 || !AdditionalCosts[^1].IsBlank) AddAdditionalCostRow();
        return null;
    }

    /// <summary>
    /// Re-keys the invoice Bill-wise panel from the DERIVED party leg. The gate is
    /// <see cref="InvoiceBillWiseApplies"/> — the live <c>MaintainBillByBill</c> flag on the selected party — and
    /// it is compared against the posted shape in BOTH directions, exactly as
    /// <c>VoucherLineViewModel.RehydrateBillAllocations</c> does on the plain grid and for the same measured
    /// reason: turn the flag off after posting and the panel silently stops writing, so the allocations vanish on
    /// re-accept with no message at all.
    /// </summary>
    private string? RehydrateInvoiceBillWise(EntryLine partyLeg, DomainLedger party)
    {
        if (InvoiceBillWiseApplies != partyLeg.HasBillAllocations)
            return partyLeg.HasBillAllocations
                ? $"'{party.Name}' no longer maintains balances bill-by-bill, so the invoice Bill-wise panel would "
                + $"not open and the {partyLeg.BillAllocations.Count} allocation(s) posted on the party leg would "
                + "silently vanish on re-accept."
                : $"'{party.Name}' now maintains balances bill-by-bill but the posted party leg carries no "
                + "allocation, so re-accepting would link a bill reference the invoice never had.";

        if (!partyLeg.HasBillAllocations) return null;

        // The screen's own writer never states CreditPeriodDays (BillAllocationRowViewModel.ToAllocation passes
        // only an explicit due date), so an allocation carrying one cannot be re-keyed — dropping it would move
        // the bill's ageing silently.
        if (partyLeg.BillAllocations.FirstOrDefault(a => a.CreditPeriodDays is not null) is { } withPeriod)
            return $"a bill-wise allocation on '{party.Name}' ('{withPeriod.Name}') carries an explicit credit "
                 + "period, which this screen states as a due date rather than a number of days — re-accepting "
                 + "would drop it and move the bill's ageing.";

        InvoiceBillAllocations.Clear();
        foreach (var a in partyLeg.BillAllocations)
        {
            var row = AddInvoiceBillAllocation(a.RefType);
            row.Name = a.Name;
            row.DueDateText = a.DueDate is { } due ? ApexDate.Format(due) : string.Empty;
            row.AmountText = ExactDecimalText(a.Amount.Amount);
        }

        // 🔴 DIRTINESS IS JUDGED EXACTLY AS OnInvoiceBillRowChanged JUDGES IT — one row footing to the party
        // total is the AUTO-DERIVED shape, anything else is the operator's own split — and getting this wrong is a
        // MEASURED defect, not a nicety. Forcing it dirty (the obvious "the posted split is the operator's,
        // whatever produced it") froze the default single New-Ref row at the total the invoice had WHEN IT WAS
        // POSTED, so amending any quantity, or re-deriving under a moved tax master, was then refused with
        // "the bill-wise allocation must total X … currently allocated Y" — a refusal about a split the operator
        // had never touched and, with the panel hidden by default, could not even see. Two of this file's own
        // tests reddened on it.
        //
        // AddInvoiceBillAllocation has already set the flag on every row it added, so it is RE-DECIDED here rather
        // than merely left alone. The comparison is against the POSTED party leg, because InvoicePartyTotal is not
        // computed yet: RecalculateItemInvoice is suppressed while the rehydration is mid-flight.
        //
        // 🔴 ONLY ONE HALF OF THIS EXPRESSION IS FALSIFIABLE TODAY, and saying so beats implying otherwise.
        // Forcing it TRUE reddens two tests (above). Forcing it FALSE reddens none - because a POSTED one-row split
        // necessarily equals the party total (Accept refuses a split that does not foot), so the second clause can
        // never be the one that fires; and SyncInvoiceBillWise restamps only when Count == 1, so the first clause
        // changes nothing either. The expression is nevertheless written as the SAME rule OnInvoiceBillRowChanged
        // applies, in the same words, because the alternative is two spellings of one concept that a later change
        // to either restamp rule would silently pull apart.
        _invoiceBillDirty =
            InvoiceBillAllocations.Count != 1
            || InvoiceBillAllocations[0].ParsedAmount != partyLeg.Amount.Amount;
        return null;
    }

    /// <summary>
    /// 🔴 <b>Accepts an alteration of an ITEM INVOICE.</b> The same build the fresh Accept runs
    /// (<see cref="BuildItemInvoice"/>, so GST, TCS, the additional-cost pool, the batch split and the bill-wise
    /// allocation are derived by ONE implementation), ending in <c>LedgerService.Replace</c> and never in
    /// <c>Post</c> — for the reason <see cref="AcceptAlteration"/> states in full: <c>Post</c> would mint a fresh
    /// <see cref="Guid"/> and leave the original standing, and only <c>Replace</c> carries the bank reconciliation
    /// dates forward.
    ///
    /// <para><b>The provisional-state vector is CARRIED, not re-stated.</b> <c>Replace</c> refuses a change to
    /// <c>Optional</c> / <c>PostDated</c> / <c>ApplicableUpto</c> by name, so the replacement is built from the
    /// header properties <see cref="RehydrateFrom(Voucher)"/> seeded off the posted voucher, and from the posted
    /// <c>ApplicableUpto</c> (which an item invoice's screen cannot express at all).</para>
    /// </summary>
    private bool AcceptItemInvoiceAlteration(Voucher existing)
    {
        // Re-run eligibility: the screen may have been open while a master moved, and a refusal phrased in the
        // predicate's own words beats one phrased by the engine in terms the operator never saw.
        if (VoucherAlterationEligibility.RefusalFor(_company, _alteringVoucherId) is { } refusal)
        {
            Message = refusal;
            return false;
        }

        // 🔴 Census 4.7/4.8 — THE SAME §34 GUARD THE FRESH ACCEPT RUNS, in the same place in the order.
        // `AcceptItemInvoice` calls this before it builds; without it here an alteration could blank the reason
        // code or the original-invoice reference and `ReplaceSection34Link` would then write a link the ER-12
        // constructor refuses — a throw out of the commit instead of a sentence the operator can act on.
        if (!ValidateSection34()) return false;

        if (BuildItemInvoice() is not { } built) return false;

        // T2-213: every figure the engine stamps is judged on the POSTED voucher, re-opened untouched under today's masters.
        // If those masters still give what was posted, anything else on the replacement is the operator's own edit.
        // T2-227 (wave 19, track pb; IV-591): a branch voucher the older rule taxed by the FIRST registration's State is
        // refused naming the branch registration, ahead of the generic "a master moved" sentence it would otherwise get.
        if (BranchIgstExceptions.AlterationRefusal(_company, existing) is { } olderRule)
        {
            Message = olderRule;
            return false;
        }
        if ((ReopenAsPosted(existing, out var asPosted)
             ?? EngineTaxDriftRefusal(existing, () => asPosted.ReDerivedTaxOnPostedRows(existing))
             ?? TcsDriftRefusal(existing, built.EntryLines, asPosted)) is { } driftRefusal)
        {
            Message = driftRefusal;
            return false;
        }

        var replacement = new Voucher(
            existing.Id,                 // clause 2 — the Guid is every outside link's only handle
            existing.TypeId,             // the preserved number belongs to THIS type's sequence
            Date,
            built.EntryLines,
            number: existing.Number,     // clause 3 — Replace accepts the voucher's own number by name
            narration: string.IsNullOrWhiteSpace(Narration) ? null : Narration.Trim(),
            partyId: built.PartyId,      // KEYED on this screen (unlike the plain grid), so it is the built value
            cancelled: existing.Cancelled,          // Cancel's verb, not Alter's — Replace refuses a change
            optional: IsOptional,                   // 🔴 the provisional-state vector, carried from the header
            postDated: IsPostDated,                 //    properties RehydrateFrom seeded from the posted voucher
            applicableUpto: existing.ApplicableUpto,//    (the item screen cannot state one at all)
            inventoryLines: built.InventoryLines,
            // Carried, not dropped: this screen never keys a tender and an item invoice never carries one, but a
            // metadata list silently emptied by a screen that does not know about it is the exact defect class the
            // provisional-vector rule exists to stop. If one were ever present, EnsurePosTendersValid refuses the
            // replacement loudly instead of the tender split vanishing.
            posTenders: existing.PosTenders,
            referenceNo: built.ReferenceNo,
            referenceDate: built.ReferenceDate,
            isAccountingInvoice: existing.IsAccountingInvoice); // get-only, and Replace refuses a change

        // v66 / census 6.23 — carried verbatim, same rule AND the same honest label as the plain-grid
        // alteration above: `carryFrom` is defence in depth here too, and the seed in RehydrateFrom is what the
        // behaviour actually rests on. See that call site for the measurement.
        StampGstRegistration(replacement, carryFrom: existing);

        return CommitAlteration(
            existing, replacement,
            "The altered item invoice is out of balance. Not altered.");
    }

    /// <summary>
    /// T2-214 (wave 18): whether a MASTER, rather than this screen, would restate the invoice's TCS.
    /// <paramref name="asPosted"/> is the posted sale re-opened untouched, and assessed under today's masters. If that does not give back what was posted, the customer, an
    /// item, a nature's rate or the company's TCS setting moved, and the accept is refused by name. If it does, whatever the
    /// rows on screen now collect is the operator's own edit and posts.
    ///
    /// <para>One figure can move with no master moving: the amount, where a threshold or the year's other sales to this
    /// customer changed. That is refused only while the assessable value is as posted, which is the rule the TDS re-carve
    /// follows (<see cref="TdsCarveDriftRefusal"/>).</para>
    /// </summary>
    private static string? TcsDriftRefusal(
        Voucher existing, List<EntryLine> rebuiltLines, VoucherEntryViewModel asPosted)
    {
        static List<TcsLineTax> Stamps(IEnumerable<TcsLineTax?> details) =>
            details.OfType<TcsLineTax>().OrderBy(t => t.NatureId).ToList();
        static IEnumerable<(Guid, Guid, int, bool, Money)> Terms(List<TcsLineTax> stamps) =>
            stamps.Select(t => (t.NatureId, t.CollecteeLedgerId, t.RateBasisPoints, t.PanApplied, t.AssessableValue));
        static IEnumerable<decimal> Amounts(List<TcsLineTax> stamps) => stamps.Select(t => t.TcsAmount.Amount);

        var posted = Stamps(existing.Lines.Select(l => l.Tcs));
        var (payable, notCollected) = TcsLegs(asPosted.ComputeItemInvoiceTcs());
        var today = Stamps(payable.Select(l => l.Tcs).Concat(notCollected));

        // T2-245: before wave 21 an invoice kept ONE record of a nature on which nothing was collected, so a sale with two
        // posted the first and lost the other. Such a sale is everything today's masters give, less records of nil, with
        // the party leg's own record present. No master has to have moved, and the sentence below would say one had.
        var postedTerms = Terms(posted).ToHashSet();
        var missing = today.Where(t => !postedTerms.Contains(Terms([t]).Single())).ToList();
        if (posted.Count + missing.Count == today.Count && missing.Count > 0
            && posted.Any(t => t.TcsAmount == Money.Zero) && missing.All(t => t.TcsAmount == Money.Zero))
            return "This invoice has more natures of goods on which no TCS is collected than it records: "
                 + $"{string.Join(", ", missing.Select(t => t.CollectionCode))} is not on it. It was posted when an invoice "
                 + "kept one such record, or an item's or a ledger's Nature of Goods has been set since. Alteration does not "
                 + "add a record to a posted invoice: later sales to this customer were assessed without it. Cancel this "
                 + "invoice and raise a fresh one.";

        if (!Terms(posted).SequenceEqual(Terms(today)))
            return posted.Count == 0
                ? "This invoice was posted with no TCS, and today's masters would collect TCS on it: the customer, an item, the "
                + "sales ledger or the company's TCS setting has changed since. Alteration does not add a collection nobody "
                + "keyed. Undo that change, or cancel this invoice and raise a fresh one."
                : "The TCS on this invoice is not what today's masters collect on the same rows: the customer's collectee type "
                + "or PAN, an item's Nature of Goods, that nature's rate or the company's TCS setting has changed since it was "
                + "posted. Form 27EQ reads the posted figures, so they are not restated. Undo that change, or cancel this "
                + "invoice and raise a fresh one.";

        if (!Amounts(posted).SequenceEqual(Amounts(today)) && Terms(posted).SequenceEqual(Terms(Stamps(rebuiltLines.Select(l => l.Tcs)))))
            return $"This invoice collected {new Money(Amounts(posted).Sum())} of TCS, and the same rows now compute "
                 + $"{new Money(Amounts(today).Sum())}: the nature's threshold has changed, or another sale to this customer "
                 + "has been altered, cancelled, re-dated or made Optional or Regular since it was posted. Form 27EQ reads the "
                 + "posted figure, so it is not restated. Amend the sale if it has changed itself.";

        return null;
    }

    /// <summary>The posted voucher on a screen of its own, opened under today's masters and touched by nobody: what an
    /// accept with no edit would build from. Returns the refusal to open it, or <c>null</c>.</summary>
    private string? ReopenAsPosted(Voucher existing, out VoucherEntryViewModel asPosted)
    {
        asPosted = new VoucherEntryViewModel(_company, _type, _storage, onSaved: () => { }, onCancelled: () => { });
        return asPosted.RehydrateFrom(existing);
    }

    /// <summary>
    /// The three tax pins every invoice alteration runs before it replaces the voucher: the cess magnitude, the shape of
    /// the tax legs, and their magnitude. Returns the refusal, or <c>null</c>.
    /// <paramref name="reDerive"/> gives the tax today's masters put on the POSTED rows, party and date
    /// (<see cref="ReopenAsPosted"/>); <c>null</c> when a posted row has no rate any more.
    ///
    /// <para>T2-213 (wave 18): the rebuilt voucher is not looked at. It used to be, so an edit that gave the invoice other
    /// GST legs (a row at another rate, a party in another State, a date under another rate) was refused as if a master had
    /// moved. Holding rows, party and date at what was posted leaves a master as the only thing that can differ.</para>
    /// </summary>
    private static string? EngineTaxDriftRefusal(Voucher existing, Func<GstService.InvoiceTax?> reDerive)
    {
        GstService.InvoiceTax? reDerivedTax;
        try
        {
            reDerivedTax = reDerive();
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            // A cess that can no longer be valued (no Retail Sale Price) on a posted row the operator has since removed.
            return $"This invoice cannot be re-priced under today's masters: {ex.Message} Correct the master, or raise a credit "
                 + "note and a fresh invoice.";
        }

        // The reverse-charge pairs of a purchase accounting invoice have pins of their own (PurchaseDerivedLegRefusal).
        var postedLines = existing.Lines.Where(l => l.Gst is not { IsReverseCharge: true }).ToList();

        // 🔴 THE COMPENSATION-CESS MAGNITUDE IS PINNED SEPARATELY, AND FIRST — because the shape signature below
        // structurally cannot see it. A Cess leg's stamped rate is a SENTINEL 0 for a Specific (per-unit) cess, an
        // RSP-factor cess and any mixed ad-valorem group, so a cess master moved from one per-unit figure to
        // another leaves the signature identical while the re-derived cess, and the party's balance with it, moves
        // by the difference. FIRST, so the operator is told it was the CESS: on this drift the tax heads and their
        // rates are exactly what did NOT move, and the shape sentence below would say otherwise.
        if (reDerivedTax is { } forCess
            && VoucherAlterationDerivedLegs.CessMagnitudeDriftRefusal(
                   VoucherAlterationDerivedLegs.StampedCessTotal(postedLines), forCess.TotalCess, "invoice")
               is { } cessRefusal)
            return cessRefusal;

        // 🔴 THE SHAPE OF THE ENGINE'S TAX LEGS IS PINNED. An alteration is ALLOWED to move
        // a tax figure (that is what amending a quantity does); what it must never do is silently restate the tax
        // because a MASTER moved under a voucher nobody touched. A rate master edited, an item repointed to another
        // HSN, a party's state changed from intra to inter — each of those changes which heads at which rates the
        // re-derivation produces, and each is refused here by name rather than written into a filed return.
        var postedShape = VoucherAlterationDerivedLegs.TaxHeadSignature(postedLines);
        var shapeToday = VoucherAlterationDerivedLegs.TaxHeadSignature(reDerivedTax?.TaxLines ?? []);
        if (reDerivedTax is null || !postedShape.SequenceEqual(shapeToday))
            return "The GST this invoice would now be taxed under is not the shape it was posted with: the same rows, party and "
                    + "date now give other tax heads or rates, so a master moved after posting (a GST rate, an HSN or the party's "
                    + "State). GSTR-1 and GSTR-3B read the stamped figures, so they are not restated for that. Correct the master, "
                    + "or raise a credit note and a fresh invoice.";

        // 🔴 …AND THE MAGNITUDE OF THOSE LEGS IS PINNED TOO, on the two axes the shape above structurally cannot
        // see: an intra-state rate moved between an even bp and the odd one above it (the CGST/SGST legs carry
        // integratedBp / 2, an INTEGER division, so 1800 and 1801 both stamp 900), and a master flipped
        // Taxable → Exempt beside a same-rate sibling that keeps the leg alive. Both were MEASURED accepting a
        // narration-only alteration that moved the ITC and the supplier's credit. LAST, so a drift that DID move a
        // head or a rate is named by the shape sentence above rather than by this one. Held to the POSTED rows, so
        // an ordinary amendment is not seen here at all.
        if (reDerivedTax is { } forMagnitude
            && VoucherAlterationDerivedLegs.TaxMagnitudeDriftRefusal(
                   postedLines, forMagnitude.TaxLines, "invoice")
               is { } magnitudeRefusal)
            return magnitudeRefusal;

        return null;
    }

    /// <summary>
    /// T2-199 (wave 17, track ma; purchases T2-214, wave 18 track nc): accepts an alteration of an ACCOUNTING (service)
    /// INVOICE. The same build the fresh accept runs (<see cref="BuildAccountingInvoice"/>), so the party leg is RE-DERIVED
    /// from the Particulars rows and the tax from the engine; then the withholding and reverse-charge pins of a purchase,
    /// the same GST pins as an item invoice, and <c>LedgerService.Replace</c>.
    /// </summary>
    private bool AcceptAccountingInvoiceAlteration(Voucher existing)
    {
        if (VoucherAlterationEligibility.RefusalFor(_company, _alteringVoucherId) is { } refusal)
        {
            Message = refusal;
            return false;
        }

        if (BuildAccountingInvoice() is not { } built) return false;

        // T2-227: as on the item invoice — the older rule's branch voucher is refused naming its registration.
        if (BranchIgstExceptions.AlterationRefusal(_company, existing) is { } olderRule)
        {
            Message = olderRule;
            return false;
        }

        VoucherAlterationDerivedLegs.Inversion? inverted = null;
        if (((IsPurchaseInvoice
                ? VoucherAlterationDerivedLegs.InvertAccountingInvoice(_company, existing, out inverted) : null)
             ?? ReopenAsPosted(existing, out var asPosted)
             ?? (inverted is null ? null : PurchaseDerivedLegRefusal(existing, built, inverted, asPosted))
             ?? EngineTaxDriftRefusal(
                    existing, () => asPosted.ReDerivedTaxOnPostedServiceLegs(inverted?.KeyedLines ?? existing.Lines)))
            is { } driftRefusal)
        {
            Message = driftRefusal;
            return false;
        }

        var replacement = new Voucher(
            existing.Id,
            existing.TypeId,
            Date,
            built.EntryLines,
            number: existing.Number,
            narration: string.IsNullOrWhiteSpace(Narration) ? null : Narration.Trim(),
            partyId: built.PartyId,
            cancelled: existing.Cancelled,
            optional: IsOptional,
            postDated: IsPostDated,
            applicableUpto: existing.ApplicableUpto,
            posTenders: existing.PosTenders,
            referenceNo: built.ReferenceNo,
            referenceDate: built.ReferenceDate,
            isAccountingInvoice: existing.IsAccountingInvoice);
        StampGstRegistration(replacement, carryFrom: existing);

        return CommitAlteration(
            existing, replacement,
            "The altered accounting invoice is out of balance. Not altered.");
    }

    /// <summary>
    /// T2-214: the withholding and reverse-charge pins of an altered purchase accounting invoice. Returns the refusal, or
    /// <c>null</c>.
    ///
    /// <para><b>TDS</b> follows the Dr/Cr grid's rule (<see cref="ReDeriveEngineLegs"/>): the POSTED voucher decides whether a
    /// withholding is on it, from whom and under which section; the rows decide how much. <b>Reverse charge</b> is a GST leg
    /// and follows T2-213's: the posted rows under today's masters (<paramref name="asPosted"/>) must give the posted pairs,
    /// and then the rows on screen decide. The one thing the screen may not do is decline a reverse charge that was
    /// posted.</para>
    /// </summary>
    private string? PurchaseDerivedLegRefusal(
        Voucher existing, AccountingInvoiceBuild built, VoucherAlterationDerivedLegs.Inversion inverted,
        VoucherEntryViewModel asPosted)
    {
        if (inverted.Tds is { } tdsPin)
        {
            if (TdsContextDriftRefusal(DetectTdsContext(), tdsPin) is { } contextRefusal) return contextRefusal;
            if (TdsCarveDriftRefusal(DetectTdsContext()!.Value.Gross, built.Carve!, tdsPin) is { } carveRefusal)
                return carveRefusal;
        }
        else if (built.Carve is not null)
            return "This invoice was posted with no TDS assessment, and accepting it now would add one. Alteration does not "
                 + "add a withholding. Choose 'Not Applicable' in the TDS panel, or cancel this invoice and raise a fresh one.";

        // Posted without reverse charge, the re-opened invoice is seeded to have none, so there is no master to judge.
        if (inverted.Rcm is not { } rcmPin) return null;

        if (IsRcmDeclined) return ReverseChargeWithdrawnRefusal(built.RcmShape);
        if (ReverseChargeWithdrawnRefusal(asPosted.DetectRcmShape()) is { } withdrawn) return withdrawn;
        var today = asPosted.BuildReverseCharges(asPosted.DetectRcmShape()!.Value, out var buildRefusal);
        if (buildRefusal is not null) return buildRefusal;
        if (!rcmPin.Matches(today)) return ReverseChargeShapeMoved;

        // 🔴 The signature cannot see a notified rate that moved by one basis point on an intra-State supply (the two halves
        // round to the same figure), so the amounts are compared too.
        return VoucherAlterationDerivedLegs.TaxMagnitudeDriftRefusal(
            existing.Lines.Where(l => l.Gst is { IsReverseCharge: true }), today, "invoice");
    }

    /// <summary>The GST today's masters put on the POSTED service legs — the accounting-invoice sibling of
    /// <see cref="ReDerivedTaxOnPostedRows"/>: same resolver and engine as <see cref="ComputeAccountingInvoiceGst"/>, over
    /// the posted service legs instead of the live rows. A reverse-charge leg bears no forward tax, as there. <c>null</c>
    /// when a posted leg cannot be re-priced.</summary>
    private GstService.InvoiceTax? ReDerivedTaxOnPostedServiceLegs(IEnumerable<EntryLine> keyedLines)
    {
        if (!IsAccountingGstInvoice) return EmptyInvoiceTax();

        var taxable = new List<GstService.TaxableLine>();
        var serviceSide = IsPurchaseInvoice ? DrCr.Debit : DrCr.Credit;
        var reverseCharge = FiringReverseChargeLedgerIds();
        foreach (var leg in keyedLines.Where(l => l.Side == serviceSide && !l.HasGst && !reverseCharge.Contains(l.LedgerId)))
        {
            if (_company.FindLedger(leg.LedgerId) is not { } ledger
                || !TryAddServiceTaxable(ledger, leg.Amount, taxable)) return null;
        }
        return _gst.ComputeInvoiceTax(
            taxable, _gst.IsInterState(SelectedParty?.Ledger?.PartyGst, _gstRegistrationId), GstDirection);   // T2-226
    }

    /// <summary>
    /// Renders <paramref name="value"/> so that parsing it back yields the SAME decimal — the lossless-render
    /// discipline the plain grid's inverse already follows, here for the rehydrated additional-cost and bill-wise
    /// amounts.
    /// </summary>
    private static string ExactDecimalText(decimal value) =>
        value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// Removes every ledger that appeared on the company since <paramref name="before"/> was taken — the
    /// compensating undo for the impure engines <see cref="ReDeriveEngineLegs"/> runs. A refused alteration has to
    /// leave the book exactly as it found it; a successful one keeps what it created, which is the point of
    /// creating it.
    /// </summary>
    private void UnwindLedgersCreatedSince(HashSet<Guid> before)
    {
        foreach (var created in _company.Ledgers.Where(l => !before.Contains(l.Id)).ToList())
            _company.RemoveLedger(created);
    }

    /// <summary>The operator-facing tail of the alteration message: the warnings <c>Replace</c> raised (a cleared
    /// bank reconciliation, a moved date, a diverged statutory record). Empty when it raised none, so an ordinary
    /// alteration reads exactly as a plain success.</summary>
    private static string WarningNote(IReadOnlyList<VoucherAlterationWarning> warnings) =>
        warnings.Count == 0 ? string.Empty : " " + string.Join(" ", warnings.Select(w => w.Message));

    // =============================================================== Phase 10.11 S5c — the RE-DERIVATION

    /// <summary>
    /// 🔴 <b>Rebuilds the engine-derived legs of an alteration — the whole point of S5c.</b> Nothing is copied
    /// forward: the withholding carve-out is re-computed from the RESTORED GROSS and the reverse-charge pair is
    /// re-stamped from the amended taxable value, both through the same engines that posted them (ER-4).
    ///
    /// <para><b>The detection rule, stated where it is enforced.</b> Detection is consulted <b>only for a family the
    /// POSTED voucher already carries</b> — <paramref name="inverted"/>'s pins are read off the book, never off
    /// today's masters. So a voucher posted with no carve never meets a detector at all (it cannot ACQUIRE one when
    /// a party master gains a <c>DeducteeType</c> after posting), and a voucher posted WITH one re-derives it and is
    /// refused by name if today's masters would produce a different SHAPE (it cannot silently LOSE one). The only
    /// thing an alteration may move is the AMOUNT.</para>
    /// </summary>
    private string? ReDeriveEngineLegs(
        Voucher existing,
        VoucherAlterationDerivedLegs.Inversion inverted,
        List<VoucherLineViewModel> sources,
        List<EntryLine> entryLines)
    {
        if (inverted.Tds is { } tdsPin && ApplyReCarve(existing, tdsPin, sources, entryLines) is { } carveRefusal)
            return carveRefusal;

        if (inverted.Rcm is { } rcmPin && ApplyReStamp(rcmPin, entryLines) is { } stampRefusal)
            return stampRefusal;

        return null;
    }

    /// <summary>
    /// 🔴 <b>Re-carves the withholding FROM THE RESTORED GROSS.</b> The rehydration put the withheld amount back
    /// onto the deductee's leg, so <c>DetectTdsContext</c> reads the gross the operator keyed (or the gross they
    /// have just amended it to) — exactly the figure the original posting carved from. Re-applying the stored carve
    /// to a new base instead would move the party credit by exactly the withholding, which is the single worst
    /// outcome available in this phase (design §3.2).
    ///
    /// <para>🔴 <b>And the cumulative-FY threshold is projected at this voucher's POSTING MOMENT, through
    /// <c>asPostedBefore</c>.</b> At posting the voucher was not in the book yet; at re-accept it is, carrying its
    /// own <c>TdsLineTax</c> — and so is everything posted after it. Handing this voucher's id to
    /// <c>TdsService.BuildCarveOut</c> as <c>asPostedBefore</c> makes <c>ProjectPriorCumulative</c> resolve that
    /// marker to a <b>list index</b> and project over <c>vouchers[0..limit)</c> only, which is exactly the set that
    /// stood in the book when this voucher was posted (<c>Company.Vouchers</c> is in posting order, and
    /// <c>LedgerService.Replace</c> deliberately preserves it). Without it, on §194J (₹50,000 cumulative) a
    /// ₹30,000 payment that was correctly BELOW threshold at posting reads 30,000 prior + 30,000 current =
    /// 60,000 and ACQUIRES a withholding on a narration-only alteration.</para>
    ///
    /// <para>🔴 <b>Do not reintroduce the "exclude this voucher's own id" form — it shipped as a
    /// blocker.</b> That earlier argument dropped only the named voucher and left the projection selecting by DATE,
    /// so a sibling posted LATER but dated on or before this voucher still counted as "prior" although it was not in
    /// the book at posting. Measured on §194J(b): two same-dated ₹30,000.30 journals, then a NARRATION-ONLY
    /// alteration of the first moved the party credit ₹30,000.30 → ₹27,000.30 and created a
    /// ₹3,000.00 TDS Payable leg — a statutory liability raised by editing a narration. The reachable
    /// window was "posted later, dated on or before", i.e. every same-day batch and every back-dated correction.
    /// Cutting the projection at the posting moment closes that window; excluding an id cannot, because what it
    /// leaves behind is still a date test.</para>
    /// </summary>
    private string? ApplyReCarve(
        Voucher existing,
        VoucherAlterationDerivedLegs.TdsPin pin,
        List<VoucherLineViewModel> sources,
        List<EntryLine> entryLines)
    {
        if (TdsContextDriftRefusal(DetectTdsContext(), pin) is { } contextRefusal) return contextRefusal;
        var ctx = DetectTdsContext()!.Value;

        TdsService.CarveOut carve;
        try
        {
            carve = _tds.BuildCarveOut(
                ctx.Gross, AssessableExGst(), ctx.Nature, ctx.Deductee, Date,
                asPostedBefore: existing.Id,
                keyedPartyLine: KeyedPartyTemplate(ctx.PartyLine),
                // 🔴 GRANDFATHERING, AND IT IS THE PIN ITSELF THAT CARRIES IT. A §194C voucher posted before the
                // deductee-type branch existed carries 100 bp although its deductee is a company or a firm; without
                // this argument the re-carve would resolve 200 bp, the rate pin four lines below would disagree, and
                // EVERY already-posted non-Ind/HUF §194C voucher would become unalterable — a rate defect turned into
                // a data-migration problem. The value is the POSTED voucher's own stamped RateBasisPoints, read back
                // by VoucherAlterationDerivedLegs.InvertWithholding, so the rule is a fact about this voucher and
                // never a date comparison. TdsService.GrandfatheredRate absorbs exactly one disagreement (posted on
                // the section's Ind/HUF arm, now resolving its other-than-individual arm) and refuses the rest, so
                // a moved rate master and a PAN added or removed since posting still reach the pin below.
                postedRateBasisPoints: pin.RateBasisPoints,
                // 🔴 THE SECOND GRANDFATHERING, AND IT IS NOT A RATE. §194-I's threshold is a PER-MONTH limb
                // (first proviso: rent "for a month or part of a month" against ₹50,000, and no annual limb at
                // all); the engine used to test an annualised ₹6,00,000 FY aggregate instead. So on §194-I the
                // drift a re-carve can meet is not "the percentage moved" but "the threshold was crossed at all":
                // a ₹60,000 rent bill posted under the old rule withheld NOTHING where the statute takes
                // ₹6,000.00, and twelve ₹40,000 months withheld ₹4,000 in the eleventh where the statute takes
                // nothing. Either way the refusal below would fire on a voucher nobody touched — a narration fix
                // or a cost-centre correction on any §194-I voucher in any existing book would be REFUSED. The
                // posted ASSESSABLE and the posted TDS travel together and pin the posted OUTCOME, so the
                // re-carve reproduces the posted figure and the voucher stays alterable. Facts about this
                // voucher, read off its own stamped TdsLineTax; never a date comparison. The pin releases the
                // moment the operator amends the base, which is the one case where the statutory answer for the
                // AMENDED figure is the right one — see TdsService.GrandfatheredLiability.
                postedAssessableValue: PostedTdsDetail(existing)?.AssessableValue,
                postedTdsAmount: PostedTdsDetail(existing)?.TdsAmount);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            return $"Cannot re-compute the TDS withholding: {ex.Message}";
        }

        if (TdsCarveDriftRefusal(ctx.Gross, carve, pin) is { } driftRefusal) return driftRefusal;

        // The deductee's leg becomes the DERIVED net (or the full gross carrying the assessment detail, below
        // threshold) and the TDS-Payable leg is appended — the identical splice PostAndSave makes, over the same
        // ordered source rows, so no index can drift out of step with the builder.
        var index = sources.FindIndex(l => ReferenceEquals(l, ctx.PartyLine));
        if (index < 0)
            return "The deductee's line is no longer complete on this grid, so the withholding cannot be re-carved "
                 + "onto it.";

        entryLines[index] = carve.PartyLine;
        if (carve.TdsPayableLine is { } payableLine) entryLines.Add(payableLine);
        return null;
    }

    /// <summary>The withholding pins that can be judged before a carve: still there, same party, same section. Shared by the
    /// Dr/Cr grid (<see cref="ApplyReCarve"/>) and the purchase accounting invoice (T2-214).</summary>
    private static string? TdsContextDriftRefusal(TdsContext? context, VoucherAlterationDerivedLegs.TdsPin pin)
    {
        if (context is not { } ctx)
            return $"This voucher was posted with a {pin.SectionCode} TDS withholding, and the entry screen no "
                 + "longer finds one on it — the expense ledger's 'Is TDS Applicable' flag, the party's deductee "
                 + "status or the section may have been changed since it was posted, TDS has been switched off, or "
                 + "the TDS panel is set to 'Not Applicable'. "
                 + "Accepting would drop the withholding and credit the party the full gross, so it is refused.";

        if (ctx.Deductee.Id != pin.DeducteeLedgerId)
            return $"This voucher withheld {pin.SectionCode} TDS from a different party than the one the grid now "
                 + $"shows as the deductee ('{ctx.Deductee.Name}'). Alter does not move a posted withholding to "
                 + "another party.";

        if (ctx.Nature.Id != pin.NatureId)
            return $"This voucher was posted under section {pin.SectionCode} and the withholding panel now shows "
                 + $"{ctx.Nature.SectionCode}. Alter re-computes the AMOUNT of a posted withholding, never its "
                 + "section — a re-sectioned deduction belongs to a different challan and a different return line.";

        return null;
    }

    /// <summary>The withholding pins that need the re-computed carve: the rate, the transporter exemption and, while the
    /// party's gross has not moved, the amount. Shared as <see cref="TdsContextDriftRefusal"/> is.</summary>
    private static string? TdsCarveDriftRefusal(Money gross, TdsService.CarveOut carve, VoucherAlterationDerivedLegs.TdsPin pin)
    {
        if (carve.Withholding.RateBasisPoints != pin.RateBasisPoints)
            return $"This voucher withheld {pin.SectionCode} TDS at {pin.RateBasisPoints / 100m:0.##}% and the same "
                 + $"section now resolves to {carve.Withholding.RateBasisPoints / 100m:0.##}% — the section's rate, "
                 + "or the deductee's PAN (which decides whether the §206AA no-PAN rate applies), has changed since "
                 + "this voucher was posted. Re-computing at the new rate would restate a deduction that has already "
                 + "been reported, so it is refused.";

        // 🔴 NOTHING THE OPERATOR TYPED MOVED, BUT THE ANSWER DID — refused, in BOTH directions.
        //
        // The three refusals above compare the deductee, the section and the rate. None of them compared whether
        // the voucher WITHHELD AT ALL, and none of them compared the assessable base, so the applies/not-applies
        // transition and every input to that base were unguarded. Measured, each on an alteration that changed
        // nothing but the narration (or, in the third, nothing but the date) of a voucher that had withheld
        // 3,000.00 under 194J(b):
        //   * cancel a sibling voucher in the same FY  => party 27,000.30 / TDS Payable 3,000.00 / 3 lines became
        //     party 30,000.30 / no payable leg / 2 lines, AcceptAlteration true, and no warning of any kind;
        //   * delete that sibling                      => identical;
        //   * move the voucher's own DATE into the next FY (which S5a's contract makes warn-and-proceed) =>
        //     identical, and the success message reported the date change while saying nothing about the statutory
        //     liability it had just removed;
        //   * re-classify an ordinary debit ledger under Duties & Taxes, which shrinks AssessableExGst => a filed
        //     12,000.00 deduction restated to 10,000.00 with 2,000 moved back to the party.
        // The contract this breaks is stated in bold on VoucherAlterationDerivedLegs: a voucher posted WITH a
        // derived leg "can never silently LOSE it ... Silence is the one outcome that is not available."
        //
        // The rule is deliberately stated on the OPERATOR'S input rather than on any one master: while the restored
        // gross is unchanged the re-carve MUST reproduce the posted withholding, whatever moved underneath it. An
        // amendment that does move the gross is a legitimate re-carve and is not touched by this.
        //
        // 🔴 T2-188 (wave 15 kb review): the same rule for the Exempt-in-lieu-of-PAN stamp, checked FIRST so the
        // refusal names the real cause. A below-threshold voucher and an exempt transporter payment both carry TDS 0,
        // so the amount guard below cannot tell them apart: measured on a real v72 book climbed to v73, a
        // narration-only alteration after the party was marked a transporter re-stamped a posted below-threshold
        // voucher as exempt (it left TDS Not Deducted and joined Form 26Q's Exempt in lieu of PAN block), and the
        // reverse after the flag was removed. A voucher that DEDUCTED and now computes exempt is refused here too.
        if (gross == pin.RestoredGross && carve.Withholding.ExemptInLieuOfPan != pin.PostedExemptInLieuOfPan)
            return pin.PostedExemptInLieuOfPan
                ? $"This voucher was posted as a {pin.SectionCode} transporter payment reported under Exempt in lieu "
                  + "of PAN, and it no longer computes as one — the party's Transporter flag, its PAN, or the Nature of "
                  + "Payment's Allow transporter category option has changed since it was posted. Re-computing would "
                  + "move it out of Form 26Q's Exempt in lieu of PAN list for a quarter already reported, so it is "
                  + "refused. Amend the gross if the payment itself changed."
                : $"This voucher was posted under {pin.SectionCode} without the transporter exemption, and it now "
                  + "computes as Exempt in lieu of PAN — the party has been marked a Transporter, or the Nature of "
                  + "Payment's Allow transporter category option has been turned on, since it was posted. "
                  + "Re-computing would restate a quarter already reported, so it is refused. Amend the gross if the "
                  + "payment itself changed.";

        if (gross == pin.RestoredGross && carve.TdsAmount != pin.PostedTdsAmount)
            return $"This voucher withheld {pin.PostedTdsAmount} of {pin.SectionCode} TDS. Nothing on this grid has "
                 + $"moved the party's gross of {pin.RestoredGross}, and yet the same section now computes "
                 + $"{carve.TdsAmount} — a voucher cancelled, deleted or re-dated since posting has changed the "
                 // IV-415 (wave 14 jb review): an Optional voucher no longer counts toward the aggregate (IV-411),
                 // so making a sibling Regular with Ctrl+L, or Optional, moves it too — and that must be named here.
                 + "year's aggregate for this deductee, a voucher for this deductee made Regular (Ctrl+L) or made "
                 + "Optional (an Optional voucher does not count toward it) has changed it, the section's threshold "
                 + "has been altered on its Nature of "
                 + "Payment master, or a master edit has moved the assessable base. "
                 + "Re-computing would restate a deduction that has already been reported, so it is refused. Amend "
                 + "the gross if the supply itself changed.";

        return null;
    }

    /// <summary>
    /// 🔴 <b>Re-stamps the reverse-charge pair — RECOMPUTED, never echoed</b> (design finding L3-07). GSTR-1 and
    /// GSTR-3B read the STAMPED <c>GstLineTax.TaxableValue</c>, not the posted amounts, so a replacement that
    /// carried the posted pair forward would let a filed return declare a figure the book no longer holds. The pair
    /// is therefore rebuilt from the amended expense legs through <see cref="RcmService.BuildReverseCharge"/>, the
    /// same call <c>PostAndSave</c> makes.
    ///
    /// <para><b>The drift guard is a SHAPE comparison, not an amount comparison.</b> The pin holds ledger, side,
    /// head, rate and ITC scheme; amounts and taxable values are excluded because they are exactly what an
    /// alteration moves. So an amended expense re-stamps cleanly, while a notified rate that moved, a supplier
    /// whose registration changed, a place of supply that flipped the intra/inter split, or an operator-only input
    /// this screen cannot recover from the posted voucher (the supply KIND, the promoter and body-corporate
    /// qualifiers — none of which is persisted anywhere) all change the shape and are refused by name.</para>
    /// </summary>
    private string? ApplyReStamp(VoucherAlterationDerivedLegs.RcmPin pin, List<EntryLine> entryLines)
    {
        var found = DetectRcmShape();
        if (ReverseChargeWithdrawnRefusal(found) is { } withdrawn) return withdrawn;
        var shape = found!.Value;

        var rebuilt = BuildReverseCharges(shape, out var buildRefusal);
        if (buildRefusal is not null) return buildRefusal;

        if (!pin.Matches(rebuilt))
            return ReverseChargeShapeMoved;

        entryLines.AddRange(rebuilt);
        return null;
    }

    private string? ReverseChargeWithdrawnRefusal(RcmShape? shape)
    {
        if (IsRcmDeclined)
            return "This voucher self-accounts reverse charge, and the reverse-charge panel is now set to 'Not "
                 + "Applicable'. Accepting would drop the §49(4) liability and its matching input credit, so it is "
                 + "refused — Alter re-computes a posted reverse charge, it does not withdraw one.";

        if (shape is null)
            return "This voucher self-accounts reverse charge, and the entry screen no longer finds a "
                 + "reverse-charge shape on it — the expense ledger's 'reverse charge applicable' flag or the "
                 + "supplier's identity may have changed since it was posted. Accepting would drop the §49(4) "
                 + "liability and its matching input credit, so it is refused.";

        return null;
    }

    private const string ReverseChargeShapeMoved =
        "The reverse-charge tax this voucher self-accounted no longer re-computes to the same shape: "
        + "the heads, the notified rate or the input-credit scheme have moved since it was posted, or it "
        + "was posted under a supply routing this screen cannot read back from the voucher (the supply "
        + "kind, and the promoter / body-corporate qualifiers, are keyed at entry and are not stored on "
        + "the voucher). Restating an already-reported §49(4) liability is refused.";

    /// <summary>The reverse-charge pairs of every head of <paramref name="shape"/> that fires, under the routing and the
    /// qualifiers on the panel; or the reason one cannot be computed.</summary>
    private List<EntryLine> BuildReverseCharges(RcmShape shape, out string? refusal)
    {
        refusal = null;
        var rebuilt = new List<EntryLine>();
        foreach (var leg in shape.Legs)
        {
            if (!ResolveRcm(shape, leg).Applies) continue;
            try
            {
                rebuilt.AddRange(_rcm.BuildReverseCharge(
                    leg.Taxable, item: null, leg.Expense, shape.Party.PartyGst, Date,
                    SelectedRcmSupplyKind?.Kind ?? RcmService.SupplyKind.Domestic,
                    RcmRecipientIsPromoter, RcmRecipientIsBodyCorporate, registrationId: _gstRegistrationId).Lines);
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
            {
                refusal = $"Cannot re-compute reverse charge on '{leg.Expense.Name}': {ex.Message}";
            }
        }
        return rebuilt;
    }

    /// <summary>
    /// The up-front, plain-grid refusals made before the engine is touched — <b>the single copy</b> that both
    /// <see cref="Accept"/> and <see cref="AcceptAlteration"/> call. Returns the message, or <c>null</c> when the
    /// grid is fit to post.
    ///
    /// <para>🔴 <b>It says "the single copy" because it was not one</b> (finding L3-06). This method's previous
    /// summary said the checks had been "factored out so <c>AcceptAlteration</c> makes exactly the same ones";
    /// <c>Accept</c> in fact still carried its own inline re-implementation of all eight, in the same order with
    /// character-identical messages, and never called this at all. Identical-by-coincidence is exactly the state
    /// from which two lists drift silently, so <c>Accept</c> now calls this.</para>
    /// </summary>
    private string? PlainGridRefusal()
    {
        // W0-13 S2a — an amount the INTEGER-paisa store cannot carry is refused HERE, naming the field, before any
        // of the gates below. It has to come first: a sub-paisa line amount also reads as "half-filled" (the
        // storability test is folded into IsComplete), and a sub-paisa ALLOCATION reads as a bad split even though
        // the split foots exactly — so without this, the operator would be told to fix the one thing that is
        // already right. Left unguarded the figure reached Paisa.FromMoney and came back as a raw persistence
        // exception; see UnstorableGridAmountError.
        if (UnstorableGridAmountError() is { } unstorable) return unstorable;

        // Reject half-filled rows up front with a clear message (before touching the engine).
        if (Lines.Any(l => !l.IsBlank && !l.IsComplete))
            return "Every entered line needs a ledger and a positive amount.";

        // WI-5: reject an UNREADABLE typed date up front rather than silently banking a null. A blank
        // instrument / bill due date legitimately means "none"; text that cannot be read does not, and dropping it
        // would post a voucher whose dates disagree with what the operator typed.
        if (Lines.FirstOrDefault(l => l.HasUnreadableInstrumentDate) is { } badLineDate)
            return ApexDate.ErrorFor(badLineDate.InstrumentDateText);

        if (Lines.SelectMany(l => l.BillAllocations).FirstOrDefault(b => b.HasUnreadableDueDate) is { } badDueDate)
            return ApexDate.ErrorFor(badDueDate.DueDateText);

        // Reject an invalid bill-wise split up front (allocations must sum to the line amount).
        if (Lines.FirstOrDefault(l => l.IsComplete && !l.BillSplitOk) is { } badBill)
            return $"Bill-wise allocations for '{badBill.SelectedLedger!.Name}' must sum to the line amount "
                 + $"({IndianFormat.AmountAlways(badBill.ParsedAmount)}).";

        // Reject an Agst-Ref that no longer names an open bill of the party, or that over-settles one, on a
        // PRE-LOADED settlement (register row IV-5 + D5). The bill name is a free TextBox, so the operator can edit
        // the pre-loaded reference into something that is not a bill; nothing else in the app would catch it.
        // Deliberately AFTER the bill-split check, so the commoner "allocations must sum to the line amount"
        // message still wins when both are wrong.
        if (SettlementAllocationError() is { } settlementError) return settlementError;

        // 🔴 THE MESSAGE NAMES THE SHORT AXIS (finding L3-03). The old sentence stated the SUPERSEDED partition
        // rule — "must sum to the line amount (5,000.00)" — and a legacy cross-category voucher, the exact
        // population CostAllocationStrictness.Legacy admits through Load and import, arrives here with allocations
        // that sum to exactly 5,000.00 and still cannot be accepted, because Replace validates with Strict. The
        // operator was told to satisfy a rule the voucher already satisfied. This wording mirrors
        // VoucherValidator's own C-27 text, so the screen and the engine now say the same thing.
        if (Lines.FirstOrDefault(l => l.IsComplete && !l.CostSplitOk) is { } badCost)
            return badCost.ShortCostAxis is { } shortAxis
                ? $"Cost allocations for '{badCost.SelectedLedger!.Name}' total "
                + $"{IndianFormat.AmountAlways(shortAxis.Allocated)} under cost category "
                + $"'{shortAxis.Category.Name}' but the line amount is "
                + $"{IndianFormat.AmountAlways(badCost.ParsedAmount)}; each cost category must be allocated in "
                + "full (categories are parallel axes, not a split of the line)."
                : $"Cost allocations for '{badCost.SelectedLedger!.Name}' must sum to the line amount "
                + $"({IndianFormat.AmountAlways(badCost.ParsedAmount)}).";

        if (Lines.FirstOrDefault(l => l.SelectedLedger is not null && l.IsForexLine && !l.ForexOk) is { } badForex)
            return $"Forex details for '{badForex.SelectedLedger!.Name}' need both an amount in "
                 + $"{badForex.ForexCurrencyCode} and a rate of exchange.";

        return null;
    }

    /// <summary>
    /// The plain-grid <see cref="EntryLine"/> set — the four line writers run over every complete row, and
    /// <b>nothing else</b>. No withholding carve, no reverse-charge pair, no advance pair, and no stamped
    /// <c>Gst</c>/<c>Tds</c>/<c>Tcs</c> argument anywhere: those are the arguments an alteration must never echo,
    /// and the way to guarantee that is for this builder to have no way to supply one.
    /// </summary>
    private List<EntryLine> BuildPlainEntryLines() => BuildPlainEntryLines(out _);

    /// <summary>
    /// The same builder, also handing back the ROW VIEW MODELS it built from, in the same order. S5c's re-carve
    /// needs to splice the deductee's carved leg into the built list, and matching by index against a separately
    /// re-evaluated <c>Where(IsComplete)</c> would be a silent alignment bug waiting for the day the predicate
    /// changes. One enumeration, one order, no matching.
    /// </summary>
    private List<EntryLine> BuildPlainEntryLines(out List<VoucherLineViewModel> sources)
    {
        sources = Lines.Where(l => l.IsComplete).ToList();
        return sources.Select(ToPlainEntryLine).ToList();
    }

    /// <summary>One completed grid row as the plain builders post it — the ONE projection used by
    /// <see cref="BuildPlainEntryLines(out List{VoucherLineViewModel})"/>. (Wave 15 kc's memorandum-conversion edit check
    /// and its line fingerprint are gone since wave 18 nb: a conversion now posts the grid itself, IV-548.)</summary>
    private static EntryLine ToPlainEntryLine(VoucherLineViewModel l)
    {
        var billAllocs = l.ToBillAllocations();
        var costAllocs = l.ToCostAllocations();
        return new EntryLine(
            l.SelectedLedger!.Id, new Money(l.ParsedAmount), l.Side,
            billAllocs.Count > 0 ? billAllocs : null,
            costAllocs.Count > 0 ? costAllocs : null,
            l.ToBankAllocation(),
            l.ToForexInfo(),
            narration: l.ToLineNarration());
    }

    /// <summary>
    /// Ctrl+A accept: builds the voucher from the non-blank lines, posts it (engine rejects an
    /// unbalanced/invalid voucher — nothing persists on failure), then saves the company to its
    /// <c>.db</c>. On success surfaces the assigned number and returns to the Gateway.
    ///
    /// <para>🔴 <b>Hard-refuses on an ALTERING screen</b> (design §6.6a.6, fourth thing). This method is
    /// build + <c>Post</c> + REGISTRATION SIDE EFFECTS: it mints a fresh <see cref="Guid"/> and posts a SECOND
    /// voucher — leaving the original standing, so the book would hold the entry twice — and it re-runs
    /// <c>DetectTdsContext</c>, <c>DetectRcmShape</c> and <c>BuildAdvanceLines</c> against TODAY'S masters, so a
    /// narration-only alteration could acquire or lose a withholding carve. <see cref="AcceptAlteration"/> is the
    /// alteration verb.</para>
    /// </summary>
    public bool Accept()
    {
        Message = null;

        if (IsAltering)
        {
            Message = "This screen is altering a posted voucher — accepting it as a new entry would post a second "
                    + "voucher and re-run withholding and reverse-charge detection against today's masters. Use "
                    + "the alteration accept instead.";
            return false;
        }


        // Item-invoice mode routes to its own accept path (auto-derived legs + inventory lines).
        if (IsItemInvoice) return AcceptItemInvoice();

        // w8 fix (review ec LOW-2): a header narration typed in Item Invoice mode and then left behind by Ctrl+H is
        // refused by name, never dropped. The non-item builds have no field that reads it.
        if (HeaderNarrationOrphanedByModeError() is { } orphanedByMode)
        {
            Message = orphanedByMode;
            return false;
        }

        // Accounting-invoice (service) mode routes to its own accept path (income ledger legs + auto SAC GST; no stock).
        if (IsAccountingInvoice) return AcceptAccountingInvoice();

        // T2-234 (wave 20, track qb; IV-628): the grid's lines have no single Account, so this view does not describe them.
        if (SingleEntryUnstampedRefusal() is { } noSingleAccount)
        {
            Message = noSingleAccount;
            return false;
        }

        // 🔴 ONE COPY, NOT TWO (finding L3-06). This block used to be re-implemented inline here, eight checks
        // deep, character-identical to PlainGridRefusal — which AcceptAlteration calls and whose own doc comment
        // claimed the checks had been "factored out so AcceptAlteration makes exactly the same ones". They had not
        // been; they had been DUPLICATED, and the two lists agreed only by coincidence. That is not academic: the
        // cost message in one of them stated the superseded partition rule, and fixing it in one copy would have
        // left the other quoting the abolished rule at the operator.
        if (PlainGridRefusal() is { } gridRefusal)
        {
            Message = gridRefusal;
            return false;
        }

        // §34 note essentials (RQ-24; ER-12): the original-invoice reference, the reason, and the §34(2) 30-Nov cut-off
        // on a liability-reducing credit note. A no-op unless the operator opted into §34 details (ER-13).
        if (!ValidateSection34()) return false;

        // The voucher id is minted up front: the GST-advance engine links its records to THIS voucher (a Rule-50 advance
        // record, or a Rule-51 refund), so the id must exist before the lines are built.
        var voucherId = Guid.NewGuid();

        // ---------------------------------------------------------------- the guarded mutation window
        // Everything PostAndSave does mutates the in-memory company through engines that are NOT pure: the advance engine
        // registers/replaces a GstAdvanceReceipt, Post appends the voucher, the RCM builder raises the Rule-47A/52
        // documents, the §34 link is registered. Each mutation pushes its compensating undo onto `undo`, and anything
        // short of an outright success unwinds the lot here — newest first.
        //
        // This is deliberately a WHOLE-WINDOW guard rather than a per-exit patch. The rollback used to run only from the
        // two engine-refusal catches, so the other five refusal exits leaked whatever the advance engine had already
        // registered. The narrowest of them was the deadliest: a GOODS advance is de-taxed (Notn 66/2017), so the engine
        // registers the record and hands back NO tax lines — the "needs at least two lines" gate then refused with the
        // record already on the company. That phantom pointed at a voucher id that was never posted, and
        // gst_advance_receipts.receipt_voucher_id is NOT NULL REFERENCES vouchers(id), so the operator doing exactly what
        // the refusal message asked (add the missing leg, Accept again) hit a FOREIGN KEY violation that escaped Accept
        // uncaught, lost the legitimate voucher, and bricked every save for the rest of the session.
        //
        // A no-op on the ordinary voucher: nothing is pushed, so a plain post is byte-identical (ER-13).
        var undo = new Stack<Action>();
        var committed = false;
        try
        {
            committed = PostAndSave(voucherId, undo);
            return committed;
        }
        catch (UnbalancedVoucherException)
        {
            Message = $"Voucher is out of balance (Dr {TotalDebitText} ≠ Cr {TotalCreditText}). Not saved.";
            return false;
        }
        catch (InvalidVoucherException ex)
        {
            Message = $"Cannot accept: {ex.Message}";
            return false;
        }
        finally
        {
            if (!committed)
                while (undo.Count > 0) undo.Pop().Invoke();
        }
    }

    /// <summary>
    /// The mutating half of <see cref="Accept"/>, run inside that method's rollback guard: derives the withholding /
    /// reverse-charge / advance legs, posts the voucher, raises its RCM documents + §34 link, and saves the aggregate.
    /// Every company mutation pushes a compensating undo onto <paramref name="undo"/>, so the caller can unwind the
    /// whole window on ANY non-success exit. Returns false ⇒ refused with <see cref="Message"/> set; may throw
    /// <see cref="UnbalancedVoucherException"/> / <see cref="InvalidVoucherException"/> (the caller relays both).
    /// </summary>
    /// <summary>
    /// Resolves the counterparty captured field (numbering-design-v2 §8) for the post: the free-text
    /// <see cref="ReferenceNo"/> (blank ⇒ null) and the optional <see cref="ReferenceDateText"/> (blank ⇒ null,
    /// unparseable ⇒ rejected with a message). Captured only on a Purchase/Sales voucher — every other type gets
    /// null/null so the posted voucher is byte-identical to today (ER-13). Returns false (and sets
    /// <see cref="Message"/>) only when a non-blank reference date fails to parse.
    /// </summary>
    private bool TryResolveReferenceCapture(out string? referenceNo, out DateOnly? referenceDate)
    {
        referenceNo = null;
        referenceDate = null;
        if (!ShowReferenceCapture) return true; // never captured off a Purchase/Sales voucher

        referenceNo = string.IsNullOrWhiteSpace(ReferenceNo) ? null : ReferenceNo.Trim();

        if (!string.IsNullOrWhiteSpace(ReferenceDateText))
        {
            if (!ApexDate.TryParse(ReferenceDateText, Date, out var refDate))
            {
                Message = ApexDate.ErrorFor(ReferenceDateText);
                return false;
            }
            referenceDate = refDate;
        }
        return true;
    }

    private bool PostAndSave(Guid voucherId, Stack<Action> undo)
    {
        // GST on advances (RQ-25). All three actions come from the SAME engine the panel previewed (ER-4), and all three
        // MUTATE the company (registering / replacing a GstAdvanceReceipt), so each pushes a compensating undo.
        var advanceLines = new List<EntryLine>();
        if (!BuildAdvanceLines(voucherId, advanceLines, undo)) return false;

        // TDS withholding carve-out (Phase 7 slice 2): when a deductee party + expense line are on the grid, the
        // party's Cr leg is replaced with the DERIVED net (gross − TDS) and a TDS-Payable Cr leg is appended — via
        // the SAME TdsService.BuildCarveOut the panel showed (ER-4), so gross Dr == net Cr + TDS Cr by construction
        // and VoucherValidator accepts the carve-out. Null (no TDS) ⇒ every line posts verbatim (byte-identical,
        // ER-13). Below threshold ⇒ the party is credited the full gross carrying the assessment detail (TDS 0).
        TdsService.CarveOut? carve = null;
        var tds = DetectTdsContext();
        if (tds is { } tctx)
        {
            try
            {
                // The keyed party row goes IN so its bill-wise / cost / bank / forex children come back OUT on the
                // derived leg. Without it the splice below dropped every child the operator had keyed, silently: a
                // bill-by-bill creditor's New Ref vanished at posting and Outstandings then reported NO open bill at
                // all for a vendor the company owed 1,08,000.30, on BOTH the withheld and the below-threshold arm.
                carve = _tds.BuildCarveOut(
                    tctx.Gross, AssessableExGst(), tctx.Nature, tctx.Deductee, Date,
                    keyedPartyLine: KeyedPartyTemplate(tctx.PartyLine));
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
            {
                Message = $"Cannot compute TDS: {ex.Message}";
                return false;
            }
        }

        // Reverse-charge dual legs (Phase 9 slice 2): for EVERY RCM-flagged expense leg on the grid (paired with the
        // resolved supplier leg) that the engine resolves as firing, the self-accounting pair — Cr "RCM Output {head}"
        // (the cash-only §49(4) liability) + Dr "Input {head}" (the matching credit) — is appended on top of the
        // ordinary purchase legs. Each pair is the SAME amount on both sides, so it is self-balancing and the grid's own
        // balance is untouched. Resolution is checked FIRST (pure) so the builder — which lazily creates the RCM ledgers
        // — is never touched on a supply that does not attract reverse charge (ER-13).
        //
        // One pair PER LEG, never just the first: a single supplier invoice routinely carries two notified heads (legal
        // @18% + GTA @5%), and taking Lines.FirstOrDefault silently under-collected the §49(4) liability on the rest —
        // no warning, no refusal, Accept reporting success.
        var rcmPostings = new List<RcmService.RcmPosting>();
        var rcmShape = DetectRcmShape();
        if (rcmShape is { } rs && !IsRcmDeclined)
        {
            foreach (var leg in rs.Legs)
            {
                if (!ResolveRcm(rs, leg).Applies) continue;
                try
                {
                    rcmPostings.Add(_rcm.BuildReverseCharge(
                        leg.Taxable, item: null, leg.Expense, rs.Party.PartyGst, Date,
                        SelectedRcmSupplyKind?.Kind ?? RcmService.SupplyKind.Domestic,
                        RcmRecipientIsPromoter, RcmRecipientIsBodyCorporate, registrationId: _gstRegistrationId));
                }
                catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
                {
                    Message = $"Cannot compute reverse charge on '{leg.Expense.Name}': {ex.Message}";
                    return false;
                }
            }
        }
        var rcmApplies = rcmPostings.Any(p => p.Applies);

        var entryLines = Lines
            .Where(l => l.IsComplete)
            .Select(l =>
            {
                // The deductee party leg is carved to NET (carrying the withholding detail); everything else verbatim.
                if (carve is { } cv && tds is { } t && ReferenceEquals(l, t.PartyLine))
                    return cv.PartyLine;

                var billAllocs = l.ToBillAllocations();
                var costAllocs = l.ToCostAllocations();
                var bankAlloc = l.ToBankAllocation();
                var forex = l.ToForexInfo();
                return new EntryLine(
                    l.SelectedLedger!.Id, new Money(l.ParsedAmount), l.Side,
                    billAllocs.Count > 0 ? billAllocs : null,
                    costAllocs.Count > 0 ? costAllocs : null,
                    bankAlloc,
                    forex,
                    narration: l.ToLineNarration());
            })
            .ToList();

        // Append the TDS-Payable credit leg (only when the threshold was crossed).
        if (carve is { TdsPayableLine: { } payableLine })
            entryLines.Add(payableLine);

        // Append every reverse-charge self-accounting pair (each self-balancing, so the voucher stays balanced).
        foreach (var rcmPosting in rcmPostings)
            entryLines.AddRange(rcmPosting.Lines);

        // Append the GST-advance pair — the tax-on-advance pair (Rule 50) or the suspense-releasing reversal
        // (adjustment / Rule-51 refund). Self-balancing, so the grid's own balance is untouched.
        entryLines.AddRange(advanceLines);

        if (entryLines.Count < 2)
        {
            Message = "A voucher needs at least two lines.";
            return false;
        }

        // A Reversing Journal must carry a valid "Applicable Upto" date (on/after the voucher date).
        DateOnly? applicableUpto = null;
        if (IsReversing)
        {
            if (!ApexDate.TryParse(ApplicableUptoText, Date, out var upto))
            {
                Message = ApexDate.ErrorFor(ApplicableUptoText);
                return false;
            }
            if (upto < Date)
            {
                Message = "Applicable Upto must be on or after the voucher date.";
                return false;
            }
            applicableUpto = upto;
        }

        // Counterparty captured field (numbering-design-v2 §8) — "Supplier Invoice No." / "Reference No.".
        if (!TryResolveReferenceCapture(out var referenceNo, out var referenceDate)) return false;

        var voucher = new Voucher(
            voucherId,
            _type.Id,
            Date,
            entryLines,
            number: NumberToPost, // census 5.10 — the KEYED number on a Manual type; 0 lets the engine assign
            narration: string.IsNullOrWhiteSpace(Narration) ? null : Narration.Trim(),
            // Provisional types (Memorandum / Reversing Journal) are off-books by nature; the Optional
            // toggle only applies to real voucher types.
            optional: !IsProvisionalType && IsOptional,
            postDated: IsPostDated,
            applicableUpto: applicableUpto,
            referenceNo: referenceNo,
            referenceDate: referenceDate);

        // 🔴 v66 / census 6.23 / T2-121(i): the F3 (Company/Tax Registration) attribution. BEFORE the post, so
        // the engine and every GST projection see the registration the operator chose.
        StampGstRegistration(voucher);

        var posted = _service.Post(voucher); // throws on unbalanced/invalid — never persisted
        undo.Push(() => _company.RemoveVoucher(posted));

        // Rule-47A self-invoice / Rule-52 payment voucher (RQ-8) — only for a voucher that actually carries a
        // reverse-charge pair, and only once the post has succeeded (the documents link to the posted voucher id).
        // Generated BEFORE the save so they persist with the voucher in one aggregate write.
        var rcmDocNote = rcmApplies && rcmShape is { } shapeForDocs
            ? GenerateRcmDocuments(posted.Id, shapeForDocs, undo)
            : string.Empty;

        // The §34 link (already pre-validated by ValidateSection34) — registered against the posted note id, and
        // persisted with it in the same aggregate write below.
        if (ShowSection34Details) RegisterSection34Link(posted.Id, undo);

        // Wave 18 nb (census 4.17, T2-215) — a memorandum converted on its alteration screen leaves the book HERE, in
        // the same guarded window as the post and before the one save: the ConvertMemorandum log line is written and
        // the memo removed, and AcceptMemorandumConversion's backstop puts both back if the save below (or anything
        // after the post) fails (wave 19 pc: one restore for every view, RestoreRetiredMemorandum).
        if (RetireConvertingMemorandum(posted.Id) is { } retireRefusal)
        {
            Message = retireRefusal;   // the undo stack unwinds the post
            return false;
        }

        // The save is INSIDE the guarded window on purpose. A store refusal (a constraint violation, a locked/missing
        // file, a full disk) must never escape Accept as a raw exception: the finally unwinds every mutation above —
        // voucher, documents, §34 link, advance record — so the in-memory company matches the .db that was never
        // written, and the operator gets a message instead of a crash with a company that can no longer be saved.
        try
        {
            _storage.Save(_company);         // persist the whole aggregate to the .db
        }
        catch (Exception ex)
        {
            Message = $"Could not save the company: {ex.Message} The voucher was not kept — nothing was changed.";
            return false;
        }

        SavedNumber = posted.Number;
        SavedVoucherId = posted.Id;                  // census 5.11 — see SavedVoucherId
        Message = AcceptedMessage(posted, rcmDocNote);
        _onSaved();
        return true;
    }

    /// <summary>
    /// Builds the GST-advance entry lines for this voucher (RQ-25) and hands back the compensating undo for the
    /// company mutation the engine performs. Three mutually-exclusive shapes:
    /// <list type="bullet">
    ///   <item><b>Receipt + advance opt-in</b> → <see cref="AdvanceReceiptService.BuildAdvanceReceipt"/>: the Rule-50
    ///     tax-on-advance pair (empty for a de-taxed goods advance) + a registered record.</item>
    ///   <item><b>Journal + an outstanding advance</b> → <see cref="AdvanceReceiptService.AdjustAgainstInvoice"/>: the
    ///     suspense-releasing reversal → GSTR-1 11B.</item>
    ///   <item><b>Payment + an outstanding advance</b> → <see cref="AdvanceReceiptService.Refund"/> (Rule 51).</item>
    /// </list>
    /// Returns false ⇒ Accept aborts with <see cref="Message"/> set. A no-op (no lines, no undo) when no advance is in
    /// play, so an ordinary receipt/journal/payment posts byte-identically (ER-13).
    /// <para>
    /// Each engine call that mutates the company pushes its compensating undo onto <paramref name="undo"/> IMMEDIATELY,
    /// before this method can take any further refusal exit — the mutation and its undo are never separated.
    /// </para>
    /// </summary>
    private bool BuildAdvanceLines(Guid voucherId, List<EntryLine> lines, Stack<Action> undo)
    {
        // ---- (a) booking a Rule-50 advance on this Receipt ----
        if (ShowAdvanceReceiptDetails)
        {
            if (ParsedAdvanceAmount is not { } net || net <= 0m)
            {
                Message = "Enter the net (ex-tax) advance amount this receipt covers.";
                return false;
            }

            AdvanceReceiptService.AdvanceReceiptPosting posting;
            try
            {
                posting = _advance.BuildAdvanceReceipt(
                    voucherId, AdvanceIsService, new Money(net), ParsedAdvanceRateBasisPoints, AdvanceInterState,
                    string.IsNullOrWhiteSpace(AdvancePlaceOfSupplyStateCode)
                        ? null
                        : AdvancePlaceOfSupplyStateCode.Trim());
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
            {
                Message = $"Cannot book the advance: {ex.Message}";
                return false;
            }

            lines.AddRange(posting.TaxLines);
            var registered = posting.Receipt;
            undo.Push(() => UnregisterAdvance(registered));
            return true;
        }

        // ---- (b) adjusting / refunding an outstanding advance ----
        if (!ShowAdvanceActionPanel || SelectedOutstandingAdvance is not { Receipt: { } picked }) return true;

        // The picker holds the advance record as it was when THIS screen opened. That snapshot must never be handed to
        // the engine: an adjustment/refund replaces the record with a NEW object (same identity), leaving the snapshot
        // frozen in its original, still-outstanding-looking state. So if another screen adjusted the advance meanwhile,
        // the engine's own guards — which read the object passed in — would see "not yet adjusted" and wave the second
        // adjustment straight through; worse, the record it then tries to replace is no longer in the collection, so the
        // remove no-ops and the add leaves TWO records sharing one id (which the store rejects outright on save).
        // Re-resolving by id against the live company makes the guards read CURRENT state and fire correctly.
        var advance = _company.FindAdvanceReceipt(picked.Id);
        if (advance is null)
        {
            Message = "That advance receipt no longer exists — reopen this voucher to refresh the list.";
            return false;
        }

        // The undo is armed BEFORE the engine is asked to adjust/refund, so the mutation can never outlive a later
        // refusal. Restoring an unmutated record is a harmless same-object swap, so arming early costs nothing.
        undo.Push(() => RestoreAdvance(advance));

        try
        {
            if (AdvanceActionForType == AdvanceAction.Adjust)
            {
                if (SelectedAdvanceInvoice is not { Invoice: { } invoice })
                {
                    Message = "Select the tax invoice this advance is being adjusted against.";
                    return false;
                }
                lines.AddRange(_advance.AdjustAgainstInvoice(advance, invoice.Id));
            }
            else
            {
                lines.AddRange(_advance.Refund(advance, voucherId));
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            // e.g. an advance already adjusted / already refunded (a stale picker), or a partial adjustment the S2b
            // engine refuses. Surface the engine's own explanation rather than crashing.
            var verb = AdvanceActionForType == AdvanceAction.Adjust ? "adjust" : "refund";
            Message = $"Cannot {verb} the advance: {ex.Message}";
            return false;
        }

        return true;
    }

    /// <summary>Ctrl+T — toggles the post-dated flag for this voucher (post-dated cheque handling).</summary>
    public void TogglePostDated() => IsPostDated = !IsPostDated;

    /// <summary>
    /// Ctrl+L — toggles the Optional flag for this voucher (a provisional entry surfaced only through a
    /// scenario). No-op for a provisional type (Memorandum / Reversing Journal), which is off-books already.
    /// </summary>
    public void ToggleOptional()
    {
        if (IsProvisionalType) return;
        IsOptional = !IsOptional;
    }

    /// <summary>Esc / the Cancel button: discards the in-progress voucher and returns to the Gateway. (Alt+X
    /// stopped reaching here in Phase 10.11 S3 — it now cancels a POSTED voucher from a report.)</summary>
    public void Cancel() => _onCancelled();

    // =============================================================== item-invoice mode (catalog §10; slice 3.4c)

    /// <summary>
    /// Populates the item-invoice pickers for a Purchase/Sales: the party list ("(none)" + every ledger),
    /// the Purchases-/Sales-accounts ledger list (only ledgers under the right accounting head), and a
    /// sensible default for each. Called once from the constructor; no-op-safe on a non-invoice type (the
    /// lists simply go unused). Never touches the plain Dr/Cr <see cref="Lines"/>.
    /// </summary>
    private void BuildItemInvoicePickers()
    {
        Parties.Clear();
        Parties.Add(new PartyOption { Ledger = null, Display = "◦ (none)" });
        foreach (var l in _company.Ledgers.OrderBy(l => l.Name, StringComparer.OrdinalIgnoreCase))
            Parties.Add(new PartyOption { Ledger = l, Display = l.Name });
        SelectedParty = Parties.FirstOrDefault();

        // The value leg posts to a Purchases (Purchase Accounts, or Stock-in-Hand) ledger for a Purchase, or a
        // Sales (Sales Accounts) ledger for a Sales — the exact groups the pairing invariant recognises as the
        // stock leg. Offer only those ledgers and default to the first one.
        StockLedgers.Clear();
        _stockLedgersBuiltForPurchaseFamily = ValueLegIsPurchaseFamily;   // T2-165: the family this list holds
        foreach (var l in _company.Ledgers
                     .Where(IsStockLegLedger)
                     .OrderBy(l => l.Name, StringComparer.OrdinalIgnoreCase))
            StockLedgers.Add(l);
        SelectedStockLedger = StockLedgers.FirstOrDefault();

        // Price-Level header choices (slice 5; RQ-30): "Not Applicable" first, then every defined level. Populated
        // regardless of the flag (cheap); the header field itself is gated by ShowPriceLevelSelector.
        PriceLevelOptions.Clear();
        PriceLevelOptions.Add(new PriceLevelSelectorOption { Level = null, Display = "◦ Not Applicable" });
        foreach (var lvl in _company.PriceLevels.OrderBy(l => l.Name, StringComparer.OrdinalIgnoreCase))
            PriceLevelOptions.Add(new PriceLevelSelectorOption { Level = lvl, Display = lvl.Name });
        SelectedPriceLevel = PriceLevelOptions.FirstOrDefault();

        // Seed one blank item line so the grid is ready to type into the moment the mode is turned on.
        if (InventoryLines.Count == 0) AddInventoryLine();
        RecalculateItemInvoice();
    }

    /// <summary>
    /// WI-1 — re-reads the company's ledgers into the party / stock-leg pickers WITHOUT disturbing the
    /// in-progress voucher, so a ledger created on the fly (Alt+C) is immediately selectable in the field that
    /// created it. <see cref="BuildItemInvoicePickers"/> cannot be reused here: it RESETS both selections to the
    /// first row and seeds a blank item line — on a half-typed invoice that is itself data loss.
    /// <para>The current selections are re-resolved by ledger id (not by object identity of the wrapper), so a
    /// party already chosen stays chosen across the refresh.</para>
    /// </summary>
    public void RefreshMasterPickers()
    {
        var partyId = SelectedParty?.Ledger?.Id;
        var stockLedgerId = SelectedStockLedger?.Id;

        Parties.Clear();
        Parties.Add(new PartyOption { Ledger = null, Display = "◦ (none)" });
        foreach (var l in _company.Ledgers.OrderBy(l => l.Name, StringComparer.OrdinalIgnoreCase))
            Parties.Add(new PartyOption { Ledger = l, Display = l.Name });
        SelectedParty = Parties.FirstOrDefault(p => p.Ledger?.Id == partyId) ?? Parties.FirstOrDefault();

        StockLedgers.Clear();
        _stockLedgersBuiltForPurchaseFamily = ValueLegIsPurchaseFamily;   // T2-165: the family this list holds
        foreach (var l in _company.Ledgers
                     .Where(IsStockLegLedger)
                     .OrderBy(l => l.Name, StringComparer.OrdinalIgnoreCase))
            StockLedgers.Add(l);
        SelectedStockLedger = StockLedgers.FirstOrDefault(l => l.Id == stockLedgerId)
                              ?? StockLedgers.FirstOrDefault();

        // The accounting-invoice Particulars picker refreshes with the others. Omitting it left Alt+C DEAD on that
        // field: the ledger was created and the operator returned to a blank ComboBox, because the row's option list
        // was a ctor-built snapshot that predated the new master.
        RebuildAccountingInvoiceLedgers();
        RefreshItemLedgerChoices();   // T2-238 (2): the same, for the additional-ledger rows
    }

    /// <summary>Pushes the Price-Level Discount-column gate to every item line so it shows/hides in sync (ER-13).</summary>
    private void SyncPriceLevelOnLines()
    {
        var on = ShowPriceLevelSelector;
        foreach (var l in InventoryLines) l.ShowDiscount = on || l.HoldsPostedDiscount;
        OnPropertyChanged(nameof(ShowDiscountColumn));
    }

    /// <summary>The Disc % heading: on with the price-level feature, and also while a re-opened row holds a discount it
    /// was POSTED with (T2-11), so that cell is never on screen without its heading.</summary>
    public bool ShowDiscountColumn => ShowPriceLevelSelector || InventoryLines.Any(l => l.HoldsPostedDiscount);

    partial void OnSelectedPriceLevelChanged(PriceLevelSelectorOption? value)
    {
        // A new header level re-resolves every un-dirtied line's auto-fill (a user override sticks; RQ-30).
        RecalculateItemInvoice();
    }

    /// <summary>
    /// The Price-Level auto-fill (slice 5; RQ-30). For each item line with an item + a positive quantity, resolves
    /// the slab for (SelectedPriceLevel, item, qty, VoucherDate) and stamps the Rate (+ Discount %) into the line —
    /// but ONLY when the line has not been operator-dirtied (the "auto-fill clobbers the manual edit" trap). A
    /// no-op when the feature is off / no level is chosen ("Not Applicable") / no slab resolves — the line then
    /// keeps whatever the operator typed. Re-entrancy-guarded (stamping raises change notifications that re-enter
    /// this via RecalculateItemInvoice).
    /// </summary>
    private void RefreshPriceLevelDefaults()
    {
        if (_refreshingPrices) return;
        if (!ShowPriceLevelSelector || SelectedPriceLevel is not { Level: { } level }) return;

        _refreshingPrices = true;
        try
        {
            foreach (var l in InventoryLines)
            {
                if (l.SelectedItem is not { } item) continue;
                var qty = l.ParsedActualQuantity;
                if (qty <= 0m) continue;

                var resolved = PriceResolver.Resolve(_company, level.Id, item.Id, qty, Date);
                if (resolved is { } price)
                {
                    var rateText = IndianFormat.AmountAlways(price.Rate.Amount);
                    var discountText = price.DiscountPercent > 0m
                        ? price.DiscountPercent.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)
                        : string.Empty;
                    l.ApplyPriceAutoFill(rateText, discountText);
                }
                else
                {
                    // No slab resolves for this (level, item, qty, date) — clear any auto-fill previously stamped on
                    // this un-dirtied line, so a stale Rate/Discount belonging to a different item or level never
                    // lingers (e.g. switching the line to an item with no price list). The operator's own edit still
                    // sticks: ApplyPriceAutoFill writes only when the field is not user-dirty.
                    l.ApplyPriceAutoFill(string.Empty, string.Empty);
                }
            }
        }
        finally
        {
            _refreshingPrices = false;
        }
    }

    /// <summary>
    /// True when the item's own <b>Market Valuation Method</b> is allowed to auto-fill a line Rate on this
    /// screen: a <b>Sales</b> item invoice that is being <b>entered</b>, never altered.
    ///
    /// <para><b>R7 — ATTESTED.</b> <c>https://help.tallysolutions.com/stock-valuation-methods-tallyprime/</c>
    /// ("How to Apply Stock Valuation Methods in TallyPrime | TallyHelp"), opened and read by content 2026-10-01:
    /// "<i>Market Valuation Methods help you to auto-fill the selling price of the items while recording
    /// sales.</i>" That sentence is the whole scope of this gate, and the three exclusions below each come out of
    /// it rather than out of taste.</para>
    ///
    /// <list type="bullet">
    ///   <item><b>The Sales base type by name, not <c>!IsPurchaseInvoice</c>.</b> Credit and Debit Notes carry
    ///   item lines too (census 4.7/4.8), and a <b>return is priced at what was actually invoiced</b> — exactly
    ///   the reasoning <see cref="ShowPriceLevelSelector"/> already records. A sales return re-priced off today's
    ///   average selling price would post a credit note for a figure the customer was never charged.</item>
    ///   <item><b>Purchases are excluded because the figure is a SELLING price.</b> Auto-filling it onto a
    ///   purchase line would book the stock inward at our own margin — the T0-2 defect (ruling 26) running in the
    ///   opposite direction, and it would land in closing stock, not just on a screen.</item>
    ///   <item>🔴 <b><see cref="IsAltering"/> is excluded, and this is the load-bearing one.</b> Re-opening a
    ///   saved invoice rehydrates lines whose <c>IsRateUserDirty</c> is false, so an auto-fill pass would
    ///   OVERWRITE the rate the invoice was actually raised at with today's market figure — silent, retrospective
    ///   money loss on a posted document. The rehydration's own <c>_rehydrating</c> suppression does not cover
    ///   this: one pass runs when the screen is whole, and that pass would be the clobbering one.</item>
    /// </list>
    /// </summary>
    private bool AllowsMarketValuationAutoFill =>
        IsItemInvoice && _type.BaseType == VoucherBaseType.Sales && !IsAlteringInPlace;   // wave 19 pc: a memo conversion is a fresh Sales

    /// <summary>
    /// 🔴 <b>THE MARKET VALUATION AUTO-FILL — the route that makes <see cref="MarketValuationService"/> reachable
    /// by an operator (census 3.4, user ruling 26).</b> Menu path <b>Gateway → Vouchers → Sales (F8) → item
    /// invoice (Ctrl+V)</b>: pick an item whose Market Valuation Method is set, and its Rate arrives filled.
    ///
    /// <para><b>Precedence, stated because it is a judgement.</b> A resolved <b>Price-List slab wins</b>: a price
    /// list is an explicit per-level, per-quantity, dated agreement, while a market valuation method is the item's
    /// own standing basis. So this pass skips any line for which <see cref="PriceResolver"/> resolves a slab, and
    /// fills only where the price list is silent (feature off, "Not Applicable", or no slab for this
    /// quantity/date). Running after <see cref="RefreshPriceLevelDefaults"/> is what makes that ordering real.</para>
    ///
    /// <para><b>It can only ever ADD a figure, never clear one.</b> <c>null</c> from the service is the expected
    /// answer for <see cref="MarketValuationMethod.AtZeroPrice"/> and for an item with nothing to compute from,
    /// and the line is then left exactly as it was. That is what keeps an existing book byte-identical (ER-13):
    /// <c>AtZeroPrice</c> is ordinal 0 and therefore every pre-v65 item's stored method, so no book that existed
    /// before this change sees a single rate move. A non-positive rate is also ignored rather than stamped —
    /// auto-filling ₹0 would give the goods away.</para>
    ///
    /// <para>Operator edits still win: <c>ApplyPriceAutoFill</c> writes only into a line that is not
    /// rate-dirty. Re-entrancy is guarded by the same <c>_refreshingPrices</c> flag the price-level pass uses.</para>
    /// </summary>
    private void RefreshMarketValuationDefaults()
    {
        if (_refreshingPrices) return;
        if (!AllowsMarketValuationAutoFill) return;

        _refreshingPrices = true;
        try
        {
            var market = new MarketValuationService(_company);
            var level = ShowPriceLevelSelector ? SelectedPriceLevel?.Level : null;

            foreach (var l in InventoryLines)
            {
                if (l.SelectedItem is not { } item) continue;
                if (l.IsRateUserDirty) continue;

                // A resolved price-list slab is the stronger signal and has already been stamped — leave it.
                if (level is not null
                    && PriceResolver.Resolve(_company, level.Id, item.Id, l.ParsedActualQuantity, Date) is not null)
                    continue;

                if (market.SellingRate(item.Id, Date) is not { } rate) continue;
                if (rate.Amount <= 0m) continue;

                l.ApplyPriceAutoFill(IndianFormat.AmountAlways(rate.Amount), discount: null);
            }
        }
        finally
        {
            _refreshingPrices = false;
        }
    }

    /// <summary>
    /// Whether a ledger is a valid value-leg target for this voucher's nature — purchase SIDE (Purchase, Debit
    /// Note): under Purchase Accounts (primary ancestor) or under Stock-in-Hand; sales side (Sales, Credit Note):
    /// under Sales Accounts (primary ancestor).
    /// Mirrors <c>VoucherValidator.IsStockLegLedger</c> so the auto-derived leg always satisfies the engine —
    /// census 4.7/4.8 widened both together, and asking the family (not the base type) is what keeps them equal.
    /// </summary>
    /// <para>🔴 <b>T2-165 (wave 11, IV-321) — an outward §34 debit note draws its value leg from SALES.</b> A debit
    /// note to a customer is an upward revision of our own sale, and the vendor's own steps for it say "Select the
    /// Sales ledger." (help.tallysolutions.com/increase-in-sale-value/). Drawing it from Purchase Accounts posted the
    /// value to Purchase Returns and filed GSTR-9C 5R = −value. The family therefore follows
    /// <see cref="ValueLegIsPurchaseFamily"/>, the same flag the engine's pairing accepts.</para>
    private bool IsStockLegLedger(DomainLedger ledger) =>
        ledger.Id == _carriedLegacyValueLedgerId || IsStockLegLedgerOfFamily(ledger, ValueLegIsPurchaseFamily);

    /// <summary>
    /// 🔴 <b>T2-165 residual (wave 11 fix pass, IV-324) — the Purchase-family ledger an outward §34 debit note
    /// posted BEFORE wave 11 carries its value on</b>, or <c>null</c>. Set only by
    /// <see cref="RehydrateItemInvoiceFrom"/>, and only when the voucher being altered already posts its value
    /// there; it keeps that ONE ledger in the (now Sales-family) picker so the note re-opens with its own figures
    /// instead of being refused. The operator may move it to a Sales ledger; nothing moves it silently.
    /// </summary>
    private Guid? _carriedLegacyValueLedgerId;

    private bool IsStockLegLedgerOfFamily(DomainLedger ledger, bool purchaseFamily)
    {
        var group = _company.FindGroup(ledger.GroupId);
        if (group is null) return false;
        if (purchaseFamily)
        {
            if (ClassificationRules.IsStockInHandLedger(ledger, _company)) return true;
            return string.Equals(ClassificationRules.PrimaryAncestorOf(group, _company).Name,
                "Purchase Accounts", StringComparison.OrdinalIgnoreCase);
        }
        return string.Equals(ClassificationRules.PrimaryAncestorOf(group, _company).Name,
            "Sales Accounts", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Whether the value leg is drawn from the PURCHASE family (Purchase Accounts / Stock-in-Hand). True on the
    /// purchase side — EXCEPT an outward §34 debit note (T2-165), which revises our own sale and so takes a Sales
    /// ledger, exactly as the vendor's "increase in sale value" steps do.
    /// </summary>
    private bool ValueLegIsPurchaseFamily => IsPurchaseSideInvoice && !IsOutwardSection34DebitNote;

    /// <summary>The family <see cref="StockLedgers"/> was last built for; <c>null</c> until first built.</summary>
    private bool? _stockLedgersBuiltForPurchaseFamily;

    /// <summary>
    /// 🔴 <b>T2-165 — re-reads the value-ledger picker when the note's direction moves it to the other family.</b>
    /// The §34 tick, the picked original and (for a consolidated note) the party can each turn a Debit Note into an
    /// outward one, and the picker was built once in the constructor, so without this the operator was offered only
    /// Purchase Returns / Purchases for a note to a customer. A selection still valid in the new family is kept;
    /// otherwise the first ledger of that family is selected. A no-op when the family did not change, which is
    /// every voucher that is not a Debit Note (ER-13).
    /// </summary>
    private void RefreshValueLedgerFamily()
    {
        var purchaseFamily = ValueLegIsPurchaseFamily;
        if (_stockLedgersBuiltForPurchaseFamily == purchaseFamily) return;
        _stockLedgersBuiltForPurchaseFamily = purchaseFamily;

        var keepId = SelectedStockLedger?.Id;
        StockLedgers.Clear();
        foreach (var l in _company.Ledgers
                     .Where(IsStockLegLedger)
                     .OrderBy(l => l.Name, StringComparer.OrdinalIgnoreCase))
            StockLedgers.Add(l);
        SelectedStockLedger = StockLedgers.FirstOrDefault(l => l.Id == keepId) ?? StockLedgers.FirstOrDefault();
        OnPropertyChanged(nameof(StockLedgerCaption));
    }

    partial void OnSelectedPartyChanged(PartyOption? value)
    {
        // T2-165: a consolidated §34 debit note is outward when its party is a debtor, so the party can move the
        // value-ledger family. Re-read it before the recalculation below prices the invoice.
        if (CanBeSection34Note) RefreshValueLedgerFamily();
        // Default the Price-Level header from the party's default level (slice 5; RQ-30), still overridable. Only
        // when the feature is on; otherwise the header is inert. Assigning re-runs the auto-fill via its handler.
        if (ShowPriceLevelSelector)
        {
            // Always reset the header to the NEW party's default level — a party with no default resets it to
            // "Not Applicable" rather than silently inheriting the previously selected party's level (RQ-30).
            var match = value?.Ledger?.DefaultPriceLevelId is { } levelId
                ? PriceLevelOptions.FirstOrDefault(o => o.Level?.Id == levelId)
                : null;
            SelectedPriceLevel = match ?? PriceLevelOptions.FirstOrDefault(o => o.IsNotApplicable);
        }
        // G-1: the party drives the Bill-wise gate (layer 3 — Maintain balances bill-by-bill), so the ACCOUNTING
        // path must recalc through its own routine too. Previously this always ran the item recalc, which in
        // accounting mode returns before the Accept gate and would have stamped the panel from an item total of ₹0.
        // Wave 19 pd (T2-230 (2)): the import-of-goods box defaults from the party, as the vendor draws the annual
        // computation's "Import of goods" row for "Registration type – Regular with party type set to SEZ or party country
        // is other than India" (help.tallysolutions.com/tally-prime/india-gst/gst-annual-computation-tally/, read by content
        // 2026-12-22). A DEFAULT, not a rule: the box stays the operator's to untick, a box ticked by hand is never cleared
        // here, and an alteration keeps what was posted.
        // Reviewer fix (wave 19 pd): the same vendor row ALSO requires "Type of Supply: Goods in ledger or journal voucher"
        // / "Capital Goods in ledger". An accounting (service) invoice from an SEZ unit is not an import of goods, so the
        // box is defaulted only on the item invoice, whose lines are stock items; on the accounting invoice it stays the
        // operator's to tick.
        if (ShowImportOfGoods && !IsAltering)
        {
            if (IsItemInvoice && GstAnnualComputation.IsImportOfGoodsParty(value?.Ledger?.PartyGst))
            {
                IsImportOfGoods = true;
                _importOfGoodsDefaulted = true;
            }
            else if (_importOfGoodsDefaulted)
            {
                IsImportOfGoods = false;
                _importOfGoodsDefaulted = false;
            }
        }
        if (IsAccountingInvoice) RecalculateAccountingInvoice();
        else RecalculateItemInvoice();
    }

    /// <summary>True while <see cref="IsImportOfGoods"/> holds the party's default rather than a tick by hand (T2-230 (2)).</summary>
    private bool _importOfGoodsDefaulted;

    partial void OnSelectedStockLedgerChanged(DomainLedger? value) => RecalculateItemInvoice();

    /// <summary>
    /// Toggles item-invoice mode on a Purchase/Sales (a no-op on any other type), redefined over the
    /// 3-value <see cref="Mode"/> as a 2-way As-Voucher↔Item-Invoice flip so its exact current behaviour (and all its
    /// tests) are preserved. Recomputes so the Accept gate reflects the new mode immediately.
    ///
    /// <para>🔴 <b>NO LONGER A KEYBOARD CHORD'S VERB (user ruling 17, 2026-09-06).</b> This used to be Ctrl+I.
    /// Ctrl+I is now More Details (census 14.4) and has NO alias back to here. The remaining callers are the
    /// "Item Invoice (Ctrl+H)" checkbox's Click handler and existing tests; from the keyboard, item-invoice mode
    /// is reached through <see cref="ChangeMode"/> (Ctrl+H), whose three-way cycle passes through it. Do not
    /// re-bind a chord to this method without checking that chord against <c>ShellChordTable</c> first.</para>
    /// </summary>
    public void ToggleItemInvoice()
    {
        if (!CanBeItemInvoice) return;
        Mode = IsItemInvoice ? VoucherEntryMode.AsVoucher : VoucherEntryMode.ItemInvoice;
    }

    /// <summary>
    /// Ctrl+H "Change Mode" — cycles a Purchase/Sales voucher through the entry modes
    /// As Voucher → Item Invoice → Accounting Invoice → As Voucher (a no-op on any other type). Faithful to Tally's
    /// per-voucher mode switch on the same Sales/Purchase voucher type (NOT an F12 flag).
    /// <para>On a <b>Purchase</b> the Accounting arm is skipped entirely (<see cref="CanBeAccountingInvoice"/>), so the
    /// cycle degrades to the 2-way As Voucher ↔ Item Invoice flip: the purchase-side accounting invoice is DEFERRED
    /// scope and silently dropped §194J TDS.</para>
    /// </summary>
    public void ChangeMode()
    {
        // G-6: Ctrl+H is TallyPrime's ONE "Change Mode" picker — the same key on every voucher, with a different
        // mode list per type. On the cash/bank family it flips Single ⟷ Double Entry (BOOK pp.29, 32; SG p.76).
        if (CanBeSingleEntry)
        {
            Mode = IsSingleEntry ? VoucherEntryMode.AsVoucher : VoucherEntryMode.SingleEntry;
            return;
        }

        if (!CanBeItemInvoice) return;
        Mode = Mode switch
        {
            VoucherEntryMode.AsVoucher => VoucherEntryMode.ItemInvoice,
            VoucherEntryMode.ItemInvoice when CanBeAccountingInvoice => VoucherEntryMode.AccountingInvoice,
            _ => VoucherEntryMode.AsVoucher,
        };
    }

    /// <summary>The Accounting-Invoice checkbox affordance — flips As-Voucher↔Accounting, the direct-select sibling of
    /// <see cref="ToggleItemInvoice"/>. A no-op wherever the mode is unavailable, which includes every Purchase
    /// (<see cref="CanBeAccountingInvoice"/>).</summary>
    public void ToggleAccountingInvoice()
    {
        if (!CanBeAccountingInvoice) return;
        Mode = IsAccountingInvoice ? VoucherEntryMode.AsVoucher : VoucherEntryMode.AccountingInvoice;
    }

    partial void OnModeChanged(VoucherEntryMode value)
    {
        // Wave 19 pc review R1 — FIRST, before anything below can re-enter the Single Entry stamp.
        PrepareSingleEntryOrder();

        // Leaving accounting mode must not leave its band behind. ItemsTotalText / the GST texts / PartyTotalText /
        // DerivedSummary are SHARED with the item path, and the plain As-Voucher branch of Recalculate() writes none
        // of them — so without this the service invoice's CGST 450.00 and "Cr Services …" summary survived a Ctrl+H
        // into a mode that has no such figures. Cleared BEFORE the Recalculate() below, which then repopulates
        // whatever the new mode owns.
        if (value != VoucherEntryMode.AccountingInvoice) ResetAccountingDisplayState();

        // Switching mode changes which grid gates Accept AND whether GST / additional-cost tracking / the
        // Actual-Billed columns are wired in; notify every derived flag and re-derive. Carries the full old
        // OnIsItemInvoiceChanged notification set PLUS the new accounting-mode flags (dropping any leaves a stale band).
        OnPropertyChanged(nameof(IsItemInvoice));
        OnPropertyChanged(nameof(IsAccountingInvoice));
        OnPropertyChanged(nameof(IsAsVoucherMode));
        OnPropertyChanged(nameof(ShowInvoiceOverlay));
        OnPropertyChanged(nameof(IsGstInvoice));
        OnPropertyChanged(nameof(IsAccountingGstInvoice));
        OnPropertyChanged(nameof(ShowGstTotals));
        OnPropertyChanged(nameof(ShowParticularsGrid));
        OnPropertyChanged(nameof(IsTcsSalesInvoice));
        OnPropertyChanged(nameof(ShowAdditionalCosts));
        OnPropertyChanged(nameof(ShowItemLedgers));   // T2-238 (2)
        OnPropertyChanged(nameof(ShowActualBilledColumns));
        OnPropertyChanged(nameof(QuantityHeader));
        OnPropertyChanged(nameof(ShowPriceLevelSelector));
        OnPropertyChanged(nameof(ShowDiscountColumn));
        OnPropertyChanged(nameof(LineTotalCaption));
        OnPropertyChanged(nameof(ShowInvoiceLineNarration));   // census 5.11 wave 8 (IV-235)
        // Census 2.6 — ActiveVoucherClass is itself mode-gated, so a Ctrl+H out of item-invoice mode must put the
        // Sales/Purchases value-ledger field back. Without this the field stayed hidden on a plain Dr/Cr grid that
        // has no class at all, and the operator had no way to name the value leg.
        NotifyVoucherClassGates();
        // G-6: the Single-Entry render gates + its projections. Entering the mode stamps the documented polarity on
        // the existing lines; leaving it simply stops re-stamping, so the lines (and their now-visible Dr/Cr labels)
        // survive the flip intact — Ctrl+H is a view switch, never data loss.
        OnPropertyChanged(nameof(IsSingleEntry));
        OnPropertyChanged(nameof(ShowPlainDrCrGrid));
        OnPropertyChanged(nameof(SingleEntryAccount));
        OnPropertyChanged(nameof(SingleEntryParticulars));
        OnPropertyChanged(nameof(SingleEntryAccountTotal));
        OnPropertyChanged(nameof(SingleEntryModeHint));   // T2-234: it says so when no single Account exists
        SyncSingleEntrySides();
        SyncActualBilledOnLines();
        // Recalculate() dispatches to the correct per-mode recalc (item / accounting / plain) and refreshes the
        // advisory panels — so the Accept gate is correct for the mode just entered.
        Recalculate();

        // T2-234: say at once why this view will not be accepted, and take the sentence away with the view.
        if (_singleEntryRefusalShown is { } shown && Message == shown) Message = null;
        _singleEntryRefusalShown = SingleEntryUnstampedRefusal();
        if (_singleEntryRefusalShown is { } refusal) Message = refusal;
    }

    /// <summary>Clears the display fields the accounting-invoice recalc owns, so none of them can outlive the mode
    /// (see <see cref="OnModeChanged"/>). Deliberately does NOT touch <c>CanAccept</c> — the Recalculate() that
    /// immediately follows re-derives the gate for the mode being entered.</summary>
    private void ResetAccountingDisplayState()
    {
        ItemsTotalText = "0.00";
        GstCgstText = "0.00";
        GstSgstText = "0.00";
        GstIgstText = "0.00";
        GstCessText = "0.00";
        PartyTotalText = "0.00";
        DerivedSummary = string.Empty;
    }

    /// <summary>Whether a ledger is a valid Particulars-line target on this nature — a service-income (Sales) /
    /// expense (Purchase) ledger by primary-ancestor nature, never a GST tax ledger, and never a ledger that declares
    /// a <b>GOODS</b> supply. Deliberately broad otherwise, so any user-defined service ledger (Sales Accounts /
    /// Direct or Indirect Income) is offered; a taxable ledger with no resolvable SAC/rate still fails fast at Accept
    /// (never a silent ₹0).
    ///
    /// <para><b>The goods exclusion is a Rule-46 validity guard, not a nicety.</b> An Accounting Invoice prints its
    /// lines with a BLANK Quantity and a BLANK Rate — a service has neither. Rule 46(f) requires the quantity <i>and</i>
    /// unit for a supply of GOODS, so billing a goods ledger here produces a tax invoice that is invalid on its face
    /// (measured before this guard: a Goods-supply ledger was offered, Accept succeeded, and the document printed
    /// <c>hsn/sac=847130 qty="" rate=""</c>). Goods belong on an item invoice, which carries real quantities.</para>
    ///
    /// <para>The test is "declares Goods", not "declares Services": a ledger with <b>no</b> <c>SalesPurchaseGst</c>
    /// block at all declares no supply type — that is every ledger in a GST-off company, and every ledger just created
    /// on the fly with Alt+C — and excluding those would empty the picker and break the feature. Only an explicit
    /// <see cref="GstSupplyType.Goods"/> declaration is refused.</para></summary>
    private bool IsAccountingLineLedger(DomainLedger ledger)
    {
        if (ledger.GstClassification is not null) return false; // never a GST tax (Duties &amp; Taxes) ledger
        if (ledger.SalesPurchaseGst is { SupplyType: GstSupplyType.Goods }) return false; // goods ⇒ item invoice
        var group = _company.FindGroup(ledger.GroupId);
        if (group is null) return false;
        var nature = ClassificationRules.PrimaryNatureOf(group, _company);
        return IsPurchaseInvoice ? nature == GroupNature.Expense : nature == GroupNature.Income;
    }

    /// <summary>
    /// Rebuilds the Particulars ledger picker IN PLACE (the rows bind to the live collection instance, so a
    /// re-assignment would not reach them). Called from the ctor and from <see cref="RefreshMasterPickers"/>, which is
    /// what makes Alt+C create-on-the-fly work on the Particulars ledger field.
    /// <para>Each row's already-picked ledger is captured and restored across the rebuild: a bound <c>ComboBox</c>
    /// nulls its <c>SelectedItem</c> when its <c>ItemsSource</c> is cleared, and that write would flow back through the
    /// TwoWay binding and silently blank a half-typed invoice. Restoring the SAME instance raises no change
    /// notification, so this costs nothing on the common path.</para>
    /// </summary>
    private void RebuildAccountingInvoiceLedgers()
    {
        var picked = AccountingInvoiceLines.Select(l => (Line: l, Id: l.SelectedLedger?.Id)).ToList();

        AccountingInvoiceLedgers.Clear();
        foreach (var l in _company.Ledgers
                     .Where(IsAccountingLineLedger)
                     .OrderBy(l => l.Name, StringComparer.OrdinalIgnoreCase))
            AccountingInvoiceLedgers.Add(l);

        foreach (var (line, id) in picked)
            if (id is { } ledgerId)
                line.SelectedLedger = AccountingInvoiceLedgers.FirstOrDefault(l => l.Id == ledgerId) ?? line.SelectedLedger;
    }

    /// <summary>Adds a Particulars line (service ledger + amount); mirrors <see cref="AddAdditionalCostRow"/> and keeps
    /// a single trailing blank row via <see cref="OnAccountingInvoiceLineChanged"/>.</summary>
    public AccountingInvoiceLineViewModel AddAccountingInvoiceLine()
    {
        var row = new AccountingInvoiceLineViewModel(AccountingInvoiceLedgers, OnAccountingInvoiceLineChanged)
        {
            ShowLineNarration = IsLineNarrationEnabled,   // census 5.11 — the flag's reader on the service grid
        };
        AccountingInvoiceLines.Add(row);
        return row;
    }

    /// <summary>Removes a Particulars line (keeping at least one); recomputes the invoice.</summary>
    public void RemoveAccountingInvoiceLine(AccountingInvoiceLineViewModel line)
    {
        if (AccountingInvoiceLines.Count <= 1) return;
        AccountingInvoiceLines.Remove(line);
        RecalculateAccountingInvoice();
    }

    private void OnAccountingInvoiceLineChanged()
    {
        // Keep exactly one trailing blank row so there is always a fresh line to type into (mirrors additional costs).
        if (AccountingInvoiceLines.Count == 0 || !AccountingInvoiceLines[^1].IsBlank)
            AddAccountingInvoiceLine();
        RecalculateAccountingInvoice();
    }

    /// <summary>Adds a blank additional-cost row (ledger + amount); keeps one trailing blank row.</summary>
    public AdditionalCostRowViewModel AddAdditionalCostRow()
    {
        var row = new AdditionalCostRowViewModel(AdditionalCostLedgers, OnAdditionalCostChanged)
        {
            ShowLineNarration = InvoiceLegNarrationFieldsOn,   // census 5.11 wave 8 (IV-235)
        };
        AdditionalCosts.Add(row);
        return row;
    }

    private void OnAdditionalCostChanged()
    {
        if (AdditionalCosts.Count == 0 || !AdditionalCosts[^1].IsBlank)
            AddAdditionalCostRow();
        RecalculateItemInvoice();
    }

    /// <summary>
    /// True when the item-invoice grid shows the <b>Tracking No.</b> column (census 9.8) — the F11 feature AND a
    /// voucher that can carry item lines whose goods a note may have moved.
    /// <para>The bill half of the tracking mechanism lives on a <b>Purchase</b> or <b>Sales</b> invoice, which
    /// are exactly the two <see cref="CanBeItemInvoice"/> covers here; a Credit/Debit Note reverses a bill rather
    /// than raising one, and offering the column there would let one tracking number be billed twice and net to
    /// zero in <c>BillsPending</c> — a reversal reading as a reconciliation.</para>
    /// </summary>
    public bool ShowItemTrackingNumber =>
        _company.UseTrackingNumbers && CanBeItemInvoice
        && _type.BaseType is VoucherBaseType.Purchase or VoucherBaseType.Sales;

    /// <summary>True when the item-invoice grid shows the <b>Cost Tracking Number</b> column (census 9.7). Not
    /// restricted by base type beyond being an item invoice — a lot's cost lifecycle spans every document that
    /// touches it. See <c>InventoryVoucherEntryViewModel.ShowCostTrackingNumber</c>.</summary>
    public bool ShowItemCostTrackingNumber => _company.EnableCostTracking && CanBeItemInvoice;

    /// <summary>
    /// Pushes the still-open Receipt/Delivery Notes onto every item line's tracking-number picker (census
    /// 9.8) — the vendor's <i>"You can select the tracking number of the receipt note to track the received
    /// goods in the purchase invoice."</i>
    /// </summary>
    /// <remarks>
    /// <para>🔴 <b>THE LIST IS COMPUTED ONCE AND SHARED BY EVERY LINE, AND THE LINES ARE NOT FILTERED BY THEIR
    /// OWN STOCK ITEM.</b> A note commonly carries several items under one tracking number, and the operator
    /// keys the bill line's item AFTER picking the note it bills; filtering by the item already on the line
    /// would make the correct number invisible on a blank line, which is the state every line starts in.</para>
    /// <para><b>The as-of date is the voucher's OWN date, not today.</b> A bill dated 05-Apr cannot be raised
    /// against a note dated 10-Apr, and <see cref="BillsPending"/> applies exactly that bound, so passing
    /// <see cref="Date"/> is what keeps the picker and the report answering the same question.</para>
    /// <para><b>Nothing is offered when the column is off</b> — the early return leaves every line's list
    /// empty, so <c>ShowTrackingNumberPicker</c> is false and no stale option survives an F11 toggle.</para>
    /// </remarks>
    private void RefreshTrackingNumberChoices()
    {
        if (!ShowItemTrackingNumber)
        {
            foreach (var l in InventoryLines) l.SetTrackingNumberChoices(Array.Empty<TrackingNumberChoice>());
            return;
        }

        var purchase = _type.BaseType == VoucherBaseType.Purchase;
        var open = Report.BuildOpenTrackingNumbers(_company, Date, purchase);

        var choices = new List<TrackingNumberChoice>(open.Count);
        foreach (var o in open)
        {
            // The label is OURS — the vendor does not describe the columns of its list. It names the number
            // first because that is what the pick WRITES; everything after the dash is there to tell two
            // free-text numbers apart.
            var items = string.Join(", ", o.PendingItemNames);
            var party = string.IsNullOrWhiteSpace(o.PartyName) ? string.Empty : $" · {o.PartyName}";
            choices.Add(new TrackingNumberChoice(
                $"{o.TrackingNumber} — {ApexDate.Format(o.Date)}{party} · {items}",
                o.TrackingNumber));
        }

        foreach (var l in InventoryLines) l.SetTrackingNumberChoices(choices);
    }

    /// <summary>Adds a blank item-invoice inventory line (Movement kind: Item / Godown / Qty / Rate / Batch).</summary>
    public InventoryVoucherLineViewModel AddInventoryLine()
    {
        // WI-10 Gap 2: hand the line the company's units so its picker can offer the item's base unit plus every
        // compound unit that reduces to it. Without this argument the picker's option list is empty, ShowUnit is
        // false and the column never appears — which is exactly the state the item-invoice grid was in before
        // this slice, and why the CA's "2 Dozen @ ₹10" invoice line was unreachable.
        var line = new InventoryVoucherLineViewModel(
            InventoryLineKind.Movement, StockItems, Godowns, RecalculateItemInvoice, _company.Units)
        {
            ShowActualBilled = CanBeItemInvoice && _company.UseSeparateActualBilledQuantity,
            ShowDiscount = ShowPriceLevelSelector,
            // W-K1 (census 9.8 / 9.7). Set at construction so a freshly added line shows the columns
            // immediately; RecalculateItemInvoice re-syncs them on every change (which is what keeps them
            // correct after an F11 toggle).
            ShowTrackingNumber = ShowItemTrackingNumber,
            ShowCostTrackingNumber = ShowItemCostTrackingNumber,
        };
        InventoryLines.Add(line);
        RecalculateItemInvoice();
        return line;
    }

    /// <summary>Removes an item-invoice inventory line (keeping at least one); recomputes the total.</summary>
    public void RemoveInventoryLine(InventoryVoucherLineViewModel line)
    {
        if (InventoryLines.Count <= 1) return;
        InventoryLines.Remove(line);
        RecalculateItemInvoice();
    }

    /// <summary>The Σ of the complete item lines' values (each <b>Billed</b> qty × rate, paisa-exact). Value derives
    /// from Billed, NOT Actual (RQ-23): a short-billed / zero-valued line contributes its billed value only.</summary>
    public decimal ItemsTotal
    {
        get
        {
            var sum = 0m;
            foreach (var l in InventoryLines)
                // Value derives from the NET (after Price-Level discount) rate — equals the raw rate when no
                // discount/column, so a non-price-level line is byte-identical (DP-A; ER-13). LineValue is the
                // ONE definition of a line's figure (ER-4) — rate × BILLED qty, whether or not the line is split
                // across batches, because a split re-attributes the quantity and never revalues the line.
                if (l.IsComplete && l.EffectiveRate is not null)
                    sum += l.LineValue.Amount;
            return sum;
        }
    }

    /// <summary>
    /// The GST direction for this voucher's nature: the <b>purchase side</b> claims Input tax (ITC), the
    /// <b>sales side</b> charges Output tax.
    ///
    /// <para>🔴 <b>Census 4.7/4.8 — this chooses the LEDGER, and a return note does not change it.</b> A Credit
    /// Note for a sales return un-charges tax we charged, so it still touches <b>Output</b> CGST/SGST/IGST; a
    /// Debit Note for a purchase return gives back credit we claimed, so it still touches <b>Input</b>. Only the
    /// SIDE reverses, and that is carried separately (<see cref="IsReturnNote"/> → <c>reverseSides</c> on
    /// <c>GstService.ComputeInvoiceTax</c>). Flipping the direction on a note would post a sales return against
    /// Input CGST — claiming ITC on a sale, in a filed return.</para>
    /// </summary>
    ///
    /// <para>🔴 <b>T2-163 (wave 9) — THE ONE EXCEPTION: A §34 DEBIT NOTE TO A CUSTOMER.</b> A Debit Note is a
    /// purchase-side base type, so the rule above posted every debit note against INPUT tax. That is right for a
    /// purchase return and wrong for a §34(3) debit note WE issue to OUR customer (an upward revision of our own
    /// sale): it increases our OUTPUT liability. Measured through the real keys (Alt+F5, Ctrl+H, the customer, §34
    /// on, "Consolidated…"): <c>Input CGST Cr 54 / Input SGST Cr 54</c>, and GSTR-9 Table 18 filed a NEGATIVE inward
    /// row. Such a note now takes the head and the side <see cref="CreditDebitNoteService.BuildCreditDebitNote"/>
    /// gives a <see cref="CdnType.Debit"/> note — Output, on the Credit (increasing) side — see
    /// <see cref="IsOutwardSection34DebitNote"/> and <see cref="ReverseTaxSides"/>.</para>
    private GstTaxDirection GstDirection =>
        IsPurchaseSideInvoice && !IsOutwardSection34DebitNote ? GstTaxDirection.Input : GstTaxDirection.Output;

    /// <summary>
    /// 🔴 <b>T2-163 — whether this voucher is a §34 debit note to a CUSTOMER.</b> True when the §34 details are on,
    /// the note is a debit note, and the counterparty is on the sales side: the original invoice it adjusts is a
    /// SALES voucher, or — with no linked original ("Consolidated / unregistered") — the party ledger sits under
    /// Sundry Debtors. A §34 debit note against a PURCHASE original, or to a supplier, is a purchase return and keeps
    /// its Input head. The counterparty test is OURS (IV-278): the §34 link records no direction of its own.
    /// </summary>
    private bool IsOutwardSection34DebitNote =>
        ShowSection34Details
        && Section34Type == CdnType.Debit
        && (SelectedCdnOriginalInvoice?.Invoice is { } original
            ? _company.FindVoucherType(original.TypeId)?.BaseType == VoucherBaseType.Sales
            : SelectedParty?.Ledger is { } party
              && ClassificationRules.GroupIsUnder(party.GroupId, "Sundry Debtors", _company));

    /// <summary>
    /// Whether the tax legs post on the side OPPOSITE the head's ordinary one (census 4.7/4.8). True on a return
    /// note — EXCEPT a §34 debit note to a customer (T2-163), which raises our Output tax exactly as a sale does, so
    /// its Output legs sit on the Credit side like <see cref="CreditDebitNoteService"/>'s.
    /// </summary>
    private bool ReverseTaxSides => IsReturnNote && !IsOutwardSection34DebitNote;

    /// <summary>The outcome of computing GST over the current complete item lines (for both display and posting).</summary>
    private readonly record struct ItemInvoiceGst(
        GstService.InvoiceTax Tax, bool InterState, StockItem? UnresolvedItem, DomainLedger? UnresolvedLedger = null)
    {
        public bool HasUnresolved => UnresolvedItem is not null || UnresolvedLedger is not null;
    }

    /// <summary>
    /// Resolves each complete item line's GST rate + taxability (item → value-ledger → company, most-granular-wins),
    /// routes intra vs inter from the party's recorded State vs the State of the registration the voucher is recorded
    /// under (T2-209: the F3 selection, not the company's first registration), and computes the additive
    /// per-(head,rate) tax via <see cref="GstService.ComputeInvoiceTax"/>. Exempt/Nil/Non-GST lines contribute no
    /// taxable value (zero tax). A taxable line with no resolvable rate is flagged in
    /// <see cref="ItemInvoiceGst.UnresolvedItem"/> so the caller fails fast with a friendly message (never a
    /// silent zero, never a crash). Returns <c>null</c> when GST is not wired in (<see cref="IsGstInvoice"/> false).
    /// </summary>
    private ItemInvoiceGst? ComputeItemInvoiceGst()
    {
        if (!IsGstInvoice) return null;

        // Census 2.6 — a voucher class replaces the one value ledger with a TABLE of them, so the ledger-level rate
        // fallback moves with it. GstAnchorLedger states the rule and why a multi-ledger class deliberately has no
        // anchor rather than an arbitrary one. Without a class this IS SelectedStockLedger (ER-13).
        var valueLedger = GstAnchorLedger;
        // T2-226: the party form of the rule, so a party typed SEZ is inter-State (IGST Act s.7(5)(b)).
        var interState = _gst.IsInterState(SelectedParty?.Ledger?.PartyGst, _gstRegistrationId);

        var taxable = new List<GstService.TaxableLine>();
        foreach (var l in InventoryLines.Where(l => l.IsComplete))
        {
            // T2-176: a value-only line carries no rate; its taxable value is its amount (LineValue), and its item
            // still resolves the GST rate below exactly as a goods line's does.
            if (!l.IsValueOnlyEntry && (l.ParsedRate is not { } rate || rate <= 0m)) continue;
            // GST taxable value derives from Billed, NOT Actual (RQ-23) — a short-billed line taxes only the
            // billed quantity, and a zero-valued (rate 0) free line is skipped above so it bears no GST. The
            // value uses the NET (after Price-Level discount) rate (DP-A); equals raw when no discount (ER-13).
            // ER-4: the SAME LineValue the totals and the posting use, so a batch-split line's tax base is the
            // Σ of its posted batch rows rather than a separately-rounded figure.
            var lineValue = l.LineValue;

            // Phase 9 slice 1: resolve the rate AS OF the voucher Date so a supply before 22-Sep-2025 resolves the
            // legacy rate and one on/after resolves the GST 2.0 rate (the dated override only fires when the item's
            // HSN matches a dated rate-history row — else byte-identical to Phase-4/8, ER-13).
            var res = _gst.ResolveRate(l.SelectedItem, valueLedger, Date);
            if (GstService.IsUnresolved(res))
                return new ItemInvoiceGst(EmptyInvoiceTax(), interState, l.SelectedItem);
            if (!res.IsTaxable) continue; // Exempt/Nil/Non-GST ⇒ no tax
            // Resolve the ring-fenced Compensation Cess for this line as of the same Date (null ⇒ no cess ⇒
            // byte-identical when off). Specific/RSP cess needs the billed quantity; ad-valorem uses the value.
            var cess = _gst.ResolveCess(l.SelectedItem, valueLedger, Date, l.ParsedBilledQuantity);
            taxable.Add(new GstService.TaxableLine(lineValue, res.RateBasisPoints, cess));
        }

        // 🔴 T2-223 (wave 19, track pb; IV-588) — THE CLASS'S CHARGES ARE SUPPLIES TOO. A voucher class's Additional
        // Accounting Entry (freight, packing) on a ledger enabled for GST is taxed at that ledger's own rate, in the SAME
        // engine call as the goods, so a same-rate charge joins the goods' group and another rate has its own. Vendor:
        // "Use additional ledgers when you need to record items such as discounts or freight charges and calculate GST and
        // TCS on them" and "Ensure that these ledgers are enabled for GST and TCS applicability"
        // (help.tallysolutions.com/tcs-transactions-tally/, last updated November 18, 2026). Before this, keyed on the
        // real window, 3 Pumps at 411.37 with 37.05 of class freight at 18% posted IGST 222.14 on the goods alone.
        // The rule for one charge is the Accounting Invoice's (TryAddServiceTaxable); ChargeBearsGst says which ledgers it
        // is asked about (T2-238 (3): a no-block ledger under a service SAC too). The keyed additional-ledger rows
        // (T2-238 (2)) are charged the same way. The round-off entry is not here: it is computed after the
        // tax (BuildItemInvoice) so the invoice it rounds already carries this tax. No class ⇒ nothing added (ER-13).
        foreach (var (chargeLedger, amount) in ItemInvoiceCharges())
        {
            if (!ChargeBearsGst(chargeLedger)) continue;
            if (!TryAddServiceTaxable(chargeLedger, amount, taxable))
                return new ItemInvoiceGst(EmptyInvoiceTax(), interState, UnresolvedItem: null, UnresolvedLedger: chargeLedger);
        }

        // Census 4.7/4.8: `reverseSides` on a return note puts every tax leg on the opposite side while keeping the
        // Output/Input head — a credit note DEBITS Output CGST. False on an invoice ⇒ byte-identical (ER-13).
        var tax = _gst.ComputeInvoiceTax(taxable, interState, GstDirection, reverseSides: ReverseTaxSides);
        return new ItemInvoiceGst(tax, interState, UnresolvedItem: null);
    }

    /// <summary>
    /// 🔴 The GST today's masters put on the <b>POSTED</b> item rows — the tax the alteration compares the STAMPED
    /// tax against, on BOTH of the axes the shape signature cannot see: the Compensation-Cess magnitude
    /// (<see cref="VoucherAlterationDerivedLegs.CessMagnitudeDriftRefusal"/>, which reads <c>TotalCess</c>) and the
    /// per-leg amount and taxable value (<see cref="VoucherAlterationDerivedLegs.TaxMagnitudeDriftRefusal"/>, which
    /// reads <c>TaxLines</c>). ONE re-derivation feeds both, deliberately: two would be two chances for the inputs
    /// to drift apart, and the whole point of the comparison is that its inputs are identical to the posting's.
    ///
    /// <para><b>The posted rows, deliberately, and that is the whole design.</b> Re-deriving over the AMENDED rows
    /// would refuse every real amendment, because moving a quantity moves the cess — which alter is allowed to do.
    /// Holding the rows at what was posted removes them as a variable, so the only thing that can make the two
    /// figures disagree is a master that moved underneath: the item's own cess block, a dated HSN cess row, or the
    /// voucher date the two are resolved as of. That is the same rule <see cref="ComputeItemInvoiceGst"/> follows —
    /// SAME resolver, SAME engine, SAME rounding — so an unchanged book compares equal to the paisa rather than
    /// approximately.</para>
    ///
    /// <para>Returns <c>null</c> — "do not compare" — when the posted rows cannot be re-priced at all: an item that
    /// is no longer a master, or a taxable item with no resolvable rate. Both are refused by name in their own
    /// words elsewhere on this path (the rehydration for the missing item, <c>BuildItemInvoice</c>'s unresolved-rate
    /// message for the rate), and a tax sentence about a book that cannot be priced at all would be the wrong
    /// sentence.</para>
    /// </summary>
    private GstService.InvoiceTax? ReDerivedTaxOnPostedRows(Voucher existing)
    {
        if (!IsGstInvoice) return EmptyInvoiceTax();

        var valueLedger = SelectedStockLedger;
        // T2-226: the party form of the rule, so a party typed SEZ is inter-State (IGST Act s.7(5)(b)).
        var interState = _gst.IsInterState(SelectedParty?.Ledger?.PartyGst, _gstRegistrationId);

        var taxable = new List<GstService.TaxableLine>(existing.InventoryLines.Count);
        foreach (var posted in existing.InventoryLines)
        {
            if (posted.Rate.Amount <= 0m) continue;   // a zero-valued free line bears no tax and no cess
            if (StockItems.FirstOrDefault(i => i.Id == posted.StockItemId) is not { } item) return null;

            var res = _gst.ResolveRate(item, valueLedger, Date);
            if (GstService.IsUnresolved(res)) return null;
            if (!res.IsTaxable) continue;            // Exempt/Nil/Non-GST ⇒ no cess either (ResolveCess agrees)

            var cess = _gst.ResolveCess(item, valueLedger, Date, posted.BilledQuantity);
            taxable.Add(new GstService.TaxableLine(posted.Value, res.RateBasisPoints, cess));
        }

        // T2-238 (2): the posted additional ledgers, re-opened as rows, are priced by the posting's own rule.
        foreach (var (chargeLedger, amount) in ItemInvoiceCharges())
            if (ChargeBearsGst(chargeLedger) && !TryAddServiceTaxable(chargeLedger, amount, taxable)) return null;

        // Census 4.7/4.8 — the ALTERATION projection must mirror the entry path exactly, or re-saving a posted
        // credit note would move every tax leg to the other side. Same one flag, same one reason.
        return _gst.ComputeInvoiceTax(taxable, interState, GstDirection, reverseSides: ReverseTaxSides);
    }

    // =============================================================== batch allocation → posted lines (G-5)

    /// <summary>
    /// Expands ONE batch-split item line into one <see cref="VoucherInventoryLine"/> per batch (BOOK pp.130–132
    /// <b>[verified-A1]</b>), so the stock genuinely moves lot by lot instead of hiding behind a "Multi (N)"
    /// label. Returns false — with a friendly <see cref="Message"/> and nothing appended — when the split cannot
    /// be posted safely:
    /// <list type="bullet">
    ///   <item>Σ batch qty ≠ the line's Actual qty (a stale split: the operator changed the quantity after
    ///     allocating). Refusing beats posting a quantity that is not the one on screen.</item>
    ///   <item>the Actual/Billed split is in play AND Billed ≠ Actual. TallyPrime carries Actual <i>and</i>
    ///     Billed inside the batch grid; ours captures one quantity per batch, so there is no defensible way to
    ///     decide WHICH lot was short-billed. Blocked explicitly rather than guessed at.</item>
    ///   <item>the per-batch rows cannot foot to the line's own value
    ///     (<see cref="InventoryVoucherLineViewModel.LineValue"/>) because each row snaps to the paisa
    ///     separately. A split re-attributes the quantity; it must never change what the line is worth.</item>
    /// </list>
    /// </summary>
    private bool TryAppendSplitBatchLines(
        InventoryVoucherLineViewModel line, Money rate, StockDirection direction,
        List<VoucherInventoryLine> into)
    {
        var itemName = line.SelectedItem!.Name;
        var allocated = line.BatchAllocations.Sum(a => a.Quantity);
        if (allocated != line.ParsedActualQuantity)
        {
            Message = $"Item '{itemName}': the batch allocation totals {allocated} but the line quantity is " +
                      $"{line.ParsedActualQuantity}. Re-open the batch allocation (Alt+B) and re-balance it.";
            return false;
        }

        if (line.ParsedBilledQuantity != line.ParsedActualQuantity)
        {
            Message = $"Item '{itemName}': a line split across several batches cannot also carry a Billed " +
                      "quantity different from the Actual one — allocate it on separate lines instead.";
            return false;
        }

        // A split RE-ATTRIBUTES the quantity across lots; it must never REVALUE the line (ER-4). Each posted row
        // is valued independently — VoucherInventoryLine.Value = ForexBase(Rate, BilledQuantity) — so N rows snap
        // to the paisa N times where the unsplit line snaps once, and Σ-of-rounded ≠ rounded-of-Σ as soon as a
        // batch quantity is fractional (1.5 × ₹19.75 = ₹29.625 twice ⇒ ₹59.26 against the line's ₹59.25).
        //
        // There is no way to absorb that residual inside the posted shape: Value is DERIVED from Rate ×
        // BilledQuantity, the rate is shared and must stay paisa-exact, and nudging a row's billed quantity would
        // move StockValuationUnitRate — i.e. it would change what the units COST, which batch selection must
        // never do. So the drift is refused here instead: posting it would either bill the customer a paisa they
        // do not owe (the stock leg is Σ of the posted rows, which is what the pairing invariant enforces) or
        // leave the screen's total, the GST base and the ledger disagreeing. The operator can re-cut the batch
        // quantities, or enter the lots on separate lines — where two lines genuinely are two line values.
        var lineValue = Money.ForexBase(rate, line.ParsedBilledQuantity);
        var splitValue = Money.Zero;
        foreach (var a in line.BatchAllocations) splitValue += Money.ForexBase(rate, a.Quantity);
        if (splitValue != lineValue)
        {
            Message = $"Item '{itemName}': splitting this line across {line.BatchAllocations.Count} batches " +
                      $"would value it at ₹{splitValue.Amount:0.00} instead of ₹{lineValue.Amount:0.00} — a " +
                      "batch split may re-attribute the quantity but must never change what the line is worth. " +
                      "Re-cut the batch quantities, or enter the lots on separate lines.";
            return false;
        }

        foreach (var a in line.BatchAllocations)
            into.Add(new VoucherInventoryLine(
                line.SelectedItem!.Id, line.SelectedGodown!.Id, a.Quantity, rate,
                direction: direction,
                batchLabel: a.BatchNumber,
                // Billed ≡ Actual here, and the foot-to-LineValue guard above has already PROVED that Σ of these
                // rows is precisely LineValue — the figure the screen showed and GST taxed (ER-4).
                billedQuantity: a.Quantity,
                unitId: line.UnitId,
                // W-K1 (census 9.8 / 9.7): a batch-split line is still ONE bill line as far as the operator is
                // concerned, so every row it splits into carries the SAME tracking data. Omitting them here is
                // the exact shape of a silent data loss: the unsplit path (below) would carry them and the split
                // path would not, so whether a bill reconciled against its Receipt Note would depend on whether
                // its item happened to be batch-tracked.
                trackingNumber: line.Tracking,
                costTrackingNumber: line.CostTracking,
                listRate: line.KeyedListRate, discountPercent: line.KeyedDiscountPercent));   // T2-11 (v74)

        return true;
    }

    /// <summary>
    /// Creates the <see cref="BatchMaster"/> for every batch the operator raised inline on the sub-screen
    /// ("New Number" + Mfg Dt. + Expiry Date; BOOK p.131 <b>[verified-A1]</b>) that does not exist yet. A batch
    /// number is unique WITHIN an item (RQ-1), so an inline number that already exists is simply reused — the
    /// voucher stamps the existing lot rather than failing. Returns false with a friendly message if the master
    /// cannot be created, so the voucher is never posted against a batch that was rejected.
    /// </summary>
    private bool TryCreateInlineBatchMasters(IReadOnlyList<InventoryVoucherLineViewModel> lines)
    {
        var service = new BatchService(_company);
        var created = false;

        foreach (var line in lines)
        {
            if (line.SelectedItem is not { MaintainInBatches: true } item) continue;
            foreach (var a in line.BatchAllocations)
            {
                if (!a.IsNewBatch) continue;
                if (_company.FindBatchByNumber(item.Id, a.BatchNumber) is not null) continue;
                try
                {
                    service.CreateBatch(item.Id, a.BatchNumber,
                        manufacturingDate: a.ManufacturingDate,
                        expiryDate: a.ExpiryDate,
                        godownId: line.SelectedGodown?.Id);
                    created = true;
                }
                catch (InvalidOperationException ex)
                {
                    Message = ex.Message;
                    return false;
                }
            }
        }

        if (created) _storage.Save(_company);
        return true;
    }

    /// <summary>An empty (no-tax) <see cref="GstService.InvoiceTax"/> used when a line is unresolved.</summary>
    private static GstService.InvoiceTax EmptyInvoiceTax() => new()
    {
        TaxLines = Array.Empty<EntryLine>(),
        LineBreakdown = Array.Empty<GstService.LineTax>(),
    };

    // =============================================================== GST on the ACCOUNTING (service) invoice

    /// <summary>The outcome of computing GST over the current complete Particulars (service-income) lines — the
    /// sibling of <see cref="ItemInvoiceGst"/> for the accounting-invoice path. Carries the unresolved <b>ledger</b>
    /// (a taxable Particulars ledger with no resolvable SAC/rate) so the caller fails fast with a friendly message —
    /// never a silent ₹0.</summary>
    private readonly record struct AccountingInvoiceGst(
        GstService.InvoiceTax Tax, bool InterState, DomainLedger? UnresolvedLedger)
    {
        public bool HasUnresolved => UnresolvedLedger is not null;
    }

    /// <summary>
    /// Resolves each complete Particulars line's GST rate + taxability from the <b>ledger's SAC</b>
    /// (<see cref="GstService.ResolveRate"/> called with <c>item: null</c> ⇒ the ledger <c>SalesPurchaseGst</c> path),
    /// routes intra CGST/SGST vs inter IGST from the party's recorded State vs the voucher's own registration's State, and computes the
    /// additive per-(head,rate) tax via the SAME <see cref="GstService.ComputeInvoiceTax"/> the item path uses — so it
    /// inherits paisa-exact compute-then-split parity, per-rate grouping, Composition suppression and the ring-fenced
    /// Cess treatment for free. The line amount IS the taxable value (no qty×rate). Exempt/Nil/Non-GST ledgers contribute
    /// no taxable value (zero tax). A taxable ledger with no resolvable rate is flagged in
    /// <see cref="AccountingInvoiceGst.UnresolvedLedger"/> so the caller fails fast. Returns <c>null</c> when GST is not
    /// wired in (<see cref="IsAccountingGstInvoice"/> false).
    /// <para>
    /// <b>Reverse-charge lines are excluded</b> (see <see cref="FiringReverseChargeLedgerIds"/>). On a reverse-charge
    /// inward supply the SUPPLIER charges no tax — that is the entire mechanism — and
    /// <see cref="AcceptAccountingInvoice"/> already appends the self-accounting dual pair for it. Resolving an
    /// ordinary forward-charge rate here as well credited the supplier the tax it never charged AND debited Input tax
    /// twice against a single liability, on a voucher that still balanced. That combination first became reachable
    /// when <see cref="CanBeAccountingInvoice"/> widened to Purchase.
    /// </para>
    /// </summary>
    private AccountingInvoiceGst? ComputeAccountingInvoiceGst()
    {
        if (!IsAccountingGstInvoice) return null;

        // T2-226: the party form of the rule, so a party typed SEZ is inter-State (IGST Act s.7(5)(b)).
        var interState = _gst.IsInterState(SelectedParty?.Ledger?.PartyGst, _gstRegistrationId);
        var reverseCharge = FiringReverseChargeLedgerIds();

        var taxable = new List<GstService.TaxableLine>();
        foreach (var l in AccountingInvoiceLines.Where(l => l.IsComplete))
        {
            if (l.ParsedAmount is not { } amt || amt <= 0m) continue;

            // Reverse charge ⇒ no forward-charge leg at all: the tax movement is the dual pair Accept appends, and the
            // party is owed the BARE taxable value. Per LINE, never per voucher — one invoice routinely carries a
            // notified head alongside ordinary forward-charge services, and those keep their Input tax.
            if (l.SelectedLedger is { } led && reverseCharge.Contains(led.Id)) continue;

            var value = new Money(amt); // the line amount IS the taxable value (a service carries no qty×rate)

            if (!TryAddServiceTaxable(l.SelectedLedger, value, taxable))
                return new AccountingInvoiceGst(EmptyInvoiceTax(), interState, l.SelectedLedger);
        }

        var tax = _gst.ComputeInvoiceTax(taxable, interState, GstDirection);
        return new AccountingInvoiceGst(tax, interState, UnresolvedLedger: null);
    }

    /// <summary>
    /// Adds one service leg to the taxable set, or nothing when the ledger is Exempt/Nil/Non-GST. Returns <c>false</c> when
    /// the ledger is taxable with no resolvable rate. The one rule for a live Particulars row and for a posted leg being
    /// re-priced in alteration, so the two cannot resolve differently.
    /// </summary>
    private bool TryAddServiceTaxable(DomainLedger? ledger, Money value, List<GstService.TaxableLine> into)
    {
        // Resolve the rate AS OF the voucher Date from the LEDGER's SAC (item: null ⇒ ResolveBase step-2). A rate
        // history override only fires when the ledger's HSN/SAC matches a dated row — else byte-identical.
        var res = _gst.ResolveRate(item: null, ledger, Date);
        if (GstService.IsUnresolved(res)) return false;
        if (!res.IsTaxable) return true; // Exempt/Nil/Non-GST service ⇒ no tax

        // Compensation Cess for a service is ad-valorem only (no quantity) — pass quantity 0. null ⇒ no cess.
        into.Add(new GstService.TaxableLine(
            value, res.RateBasisPoints, _gst.ResolveCess(item: null, ledger, Date, quantity: 0m)));
        return true;
    }

    /// <summary>
    /// The Particulars ledgers on which reverse charge <b>actually fires</b> on this voucher — the exact set
    /// <see cref="AcceptAccountingInvoice"/> will build a dual pair for, resolved through the SAME
    /// <see cref="ResolveRcm"/> (ER-4: one resolver, never a second opinion).
    /// <para>
    /// Deliberately narrower than "the ledger carries <c>ReverseChargeApplicable</c>". The master flag only makes the
    /// panel visible; whether the supply IS reverse charge is the engine's call against the notified category, the
    /// supplier/recipient qualifiers and the date — a Sponsorship fee billed to a non-body-corporate, or any supply on
    /// which the operator has ticked "Not Applicable", is an ordinary forward-charge purchase and MUST keep its Input
    /// tax leg. Skipping on the flag alone would under-credit those suppliers by the whole tax.
    /// </para>
    /// Empty (and cheap) on every voucher with no reverse-charge shape, so the ordinary service invoice is
    /// byte-identical (ER-13). Pure — <see cref="ResolveRcm"/> resolves, it never builds, so no RCM ledger is conjured.
    /// </summary>
    private HashSet<Guid> FiringReverseChargeLedgerIds()
    {
        var ids = new HashSet<Guid>();
        if (IsRcmDeclined) return ids;
        if (DetectRcmShape() is not { } shape) return ids;
        foreach (var leg in shape.Legs)
            if (ResolveRcm(shape, leg).Applies) ids.Add(leg.Expense.Id);
        return ids;
    }

    /// <summary>
    /// Recomputes the accounting-invoice indicators: the running Particulars total (shown in the shared
    /// <see cref="LineTotalCaption"/>/"Taxable Value" band), the live CGST/SGST/IGST/Cess + party total, the derived
    /// Dr/Cr summary, and whether Accept is allowed (a party picked, ≥ 1 complete Particulars line, no half-filled
    /// row, positive total, and no unresolved taxable ledger). Mirrors <see cref="RecalculateItemInvoice"/> over the
    /// Particulars lines; never touches <c>InventoryLines</c> or <see cref="ComputeItemInvoiceGst"/>.
    /// <para>A NO-OP outside accounting mode. The display fields it writes are SHARED with the item path, so writing
    /// them from a Particulars-line change while another mode is live cross-contaminated that mode's band; and on a
    /// Purchase (where the mode is deferred) it must not run at all.</para>
    /// </summary>
    public void RecalculateAccountingInvoice()
    {
        if (!IsAccountingInvoice || _rehydrating) return;   // re-keying a posted one: one pass runs when it is whole

        // G-7: a Particulars-line change routes STRAIGHT here (OnAccountingInvoiceLineChanged), not through
        // Recalculate(), so without these the TDS/RCM advisory panels never appeared in accounting mode at all —
        // the operator would have had no warning that a §194J withholding was about to be applied. Both self-gate
        // and are re-entrancy-guarded, so this is a no-op wherever they do not apply.
        UpdateTdsPanel();
        UpdateRcmPanel();

        var total = 0m;
        foreach (var l in AccountingInvoiceLines)
            if (l.IsComplete && l.ParsedAmount is { } a) total += a;
        ItemsTotalText = IndianFormat.AmountAlways(total);

        var party = SelectedParty?.Ledger?.Name ?? "party";

        // Mirror the item recalc's fail-fast guard: an unresolvable-cess input (e.g. an RSP-factor cess service with
        // no declared price) must surface a message and clear the gate rather than propagate out of the change handler.
        AccountingInvoiceGst? gst;
        try
        {
            gst = ComputeAccountingInvoiceGst();
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            Message = ex.Message;
            GstCgstText = "0.00";
            GstSgstText = "0.00";
            GstIgstText = "0.00";
            GstCessText = "0.00";
            PartyTotalText = IndianFormat.AmountAlways(total);
            DerivedSummary = BuildAccountingDerivedSummary(party, total, 0m, 0m, 0m, 0m, total);
            CanAccept = false;
            return;
        }

        var cgst = gst?.Tax.TotalCgst.Amount ?? 0m;
        var sgst = gst?.Tax.TotalSgst.Amount ?? 0m;
        var igst = gst?.Tax.TotalIgst.Amount ?? 0m;
        var cess = gst?.Tax.TotalCess.Amount ?? 0m; // ring-fenced out of the tax total, still added to the party total
        var taxTotal = cgst + sgst + igst;
        var partyTotal = total + taxTotal + cess;

        GstCgstText = IndianFormat.AmountAlways(cgst);
        GstSgstText = IndianFormat.AmountAlways(sgst);
        GstIgstText = IndianFormat.AmountAlways(igst);
        GstCessText = IndianFormat.AmountAlways(cess);
        PartyTotalText = IndianFormat.AmountAlways(partyTotal);
        DerivedSummary = BuildAccountingDerivedSummary(party, total, cgst, sgst, igst, cess, partyTotal);

        // G-1: the accounting invoice carries the SAME Bill-wise sub-screen (SG p.80 step 6 / p.82 step 5).
        // The target is the NET the party will actually be owed after any previewed TDS withholding — Accept
        // reconciles the allocations against that same NET, and a panel demanding the GROSS reported a split as
        // "fully allocated" that Accept then refused against a figure the operator was never shown (ER-4).
        SyncInvoiceBillWise(PreviewNetPartyAmount(partyTotal));

        var completeLines = AccountingInvoiceLines.Count(l => l.IsComplete);
        var hasHalfFilled = AccountingInvoiceLines.Any(l => !l.IsBlank && !l.IsComplete);
        var hasUnresolved = gst?.HasUnresolved ?? false; // a taxable ledger with no SAC/rate blocks Accept (no silent ₹0)
        CanAccept =
            SelectedParty?.Ledger is not null
            && completeLines >= 1
            && !hasHalfFilled
            && !hasUnresolved
            && total > 0m
            && InvoiceBillSplitOk;
    }

    /// <summary>
    /// The party's <b>net</b> obligation after the TDS withholding this screen has previewed — i.e. exactly the
    /// <c>carve.NetPartyAmount</c> <see cref="AcceptAccountingInvoice"/> will stamp on the derived party leg, resolved
    /// through the SAME <see cref="TdsService.BuildCarveOut"/> the advisory panel uses (ER-4: one engine, never a
    /// second opinion). Returns <paramref name="partyTotal"/> unchanged whenever no withholding fires — no deductee,
    /// no Is-TDS-Applicable Particulars line, the operator declined, below threshold (a zero carve nets to the gross),
    /// or the carve-out itself refuses — so a non-TDS invoice is byte-identical (ER-13).
    /// <para>Used to target the Bill-wise panel, because what the operator is told to allocate must be what Accept
    /// demands: the bill is opened for the amount actually payable to the party, not the pre-withholding gross.</para>
    /// </summary>
    private decimal PreviewNetPartyAmount(decimal partyTotal)
    {
        if (DetectTdsContext() is not { } ctx) return partyTotal;
        try
        {
            // Same argument as UpdateTdsPanel: one engine, one set of arguments (ER-4). A preview that projected an
            // altered purchase against itself would target the bill-wise panel at a net Accept does not post.
            return _tds.BuildCarveOut(
                           ctx.Gross, AssessableExGst(), ctx.Nature, ctx.Deductee, Date, AlterationProjectionMarker,
                           postedRateBasisPoints: AlterationPostedTdsRateBasisPoints,
                           postedAssessableValue: AlterationPostedTds?.AssessableValue,
                           postedTdsAmount: AlterationPostedTds?.TdsAmount)
                       .NetPartyAmount.Amount;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            return partyTotal; // mirrors UpdateTdsPanel's guard — never crash out of a keystroke handler
        }
    }

    /// <summary>
    /// Builds the accounting-invoice derived Dr/Cr summary. Sales ⇒ "Dr Party (taxable+tax) · Cr Services (taxable)
    /// [· Cr Output CGST/SGST or IGST · Cr Output Cess]"; Purchase ⇒ the mirror (Dr Services / Dr Input tax / Cr Party).
    /// The income legs are collapsed to a single "Services"/"Purchases" caption for the one-line summary — the posted
    /// voucher still carries one leg per Particulars line.
    /// </summary>
    private string BuildAccountingDerivedSummary(string party, decimal taxable, decimal cgst, decimal sgst, decimal igst, decimal cess, decimal partyTotal)
    {
        string A(decimal v) => IndianFormat.AmountAlways(v);
        var caption = IsPurchaseInvoice ? "Purchases" : "Services";
        var side = IsPurchaseInvoice ? "Dr" : "Cr"; // tax follows the income leg's side (Input Dr / Output Cr)
        var head = IsPurchaseInvoice ? "Input" : "Output";

        var extraLegs = new List<string>();
        if (igst != 0m) extraLegs.Add($"{side} {head} IGST {A(igst)}");
        else
        {
            if (cgst != 0m) extraLegs.Add($"{side} {head} CGST {A(cgst)}");
            if (sgst != 0m) extraLegs.Add($"{side} {head} SGST {A(sgst)}");
        }
        if (cess != 0m) extraLegs.Add($"{side} {head} Cess {A(cess)}");
        var taxPart = extraLegs.Count > 0 ? "  ·  " + string.Join("  ·  ", extraLegs) : string.Empty;

        return IsPurchaseInvoice
            ? $"Dr {caption} {A(taxable)}{taxPart}  ·  Cr {party} {A(partyTotal)}"
            : $"Dr {party} {A(partyTotal)}{taxPart}  ·  Cr {caption} {A(taxable)}";
    }

    /// <summary>
    /// Ctrl+A accept for accounting-invoice (service) mode: pre-validates (friendly message, before the engine),
    /// builds one income/expense leg per Particulars line + the auto SAC-based GST tax legs + the party leg (so the
    /// pairing invariant holds by construction), and posts it through <see cref="LedgerService.Post"/> — with
    /// <b>no inventory lines</b>, so <c>HasInventoryLines</c> stays false and the stock/godown/valuation machinery is
    /// never entered. Any domain error is surfaced to <see cref="Message"/> without crashing. Mirrors
    /// <see cref="AcceptItemInvoice"/>.
    /// </summary>
    private bool AcceptAccountingInvoice()
    {
        if (BuildAccountingInvoice() is not { } built) return false;

        var voucher = new Voucher(
            Guid.NewGuid(),
            _type.Id,
            Date,
            built.EntryLines,
            number: NumberToPost, // census 5.10 — the KEYED number on a Manual type; 0 lets the engine assign
            narration: string.IsNullOrWhiteSpace(Narration) ? null : Narration.Trim(),
            partyId: built.PartyId,
            optional: IsOptional,
            postDated: IsPostDated,
            // No inventory lines — HasInventoryLines stays false; no stock is entered.
            referenceNo: built.ReferenceNo,
            referenceDate: built.ReferenceDate,
            // v49: stamp the ACCOUNTING-INVOICE fact on the voucher. This — not an inference from the posted GST
            // legs — is what makes the print path call it a tax invoice, so a zero-rated (LUT/export) or a
            // wholly-exempt service invoice, both of which post NO tax leg, still print as the Rule-46 tax invoices
            // they are; and a hand-keyed As-Voucher sale is excluded structurally (it never sets this).
            isAccountingInvoice: true);

        // 🔴 v66 / census 6.23 / T2-121(i): the F3 attribution on the accounting-invoice path too. A service
        // invoice is exactly the document whose GSTIN decides which return it lands in.
        StampGstRegistration(voucher);

        try
        {
            var posted = _service.Post(voucher); // enforces pairing/atomicity — never persisted on failure

            // 🔴 T2-192 (wave 16, track ld) — the Rule-47A self-invoice / Rule-52 payment voucher on THIS path too.
            // Until now only the As Voucher accept called GenerateRcmDocuments, so an operator who keyed a
            // reverse-charge purchase here (the mode the vendor's own unregistered-dealer RCM steps use) and ticked
            // the box got NO self-invoice and no message. Same gate as the As Voucher path: only when a
            // reverse-charge pair actually posted, and only after the post succeeded (the documents link to the
            // posted id). Each document's undo is pushed so a refused save below unwinds it WITH the voucher.
            var rcmDocUndo = new Stack<Action>();
            string rcmDocNote;
            try
            {
                rcmDocNote = built.RcmPostings.Any(p => p.Applies) && built.RcmShape is { } shapeForDocs
                    ? GenerateRcmDocuments(posted.Id, shapeForDocs, rcmDocUndo)
                    : string.Empty;
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
            {
                while (rcmDocUndo.Count > 0) rcmDocUndo.Pop()();
                _company.RemoveVoucher(posted);
                Message = $"Cannot accept: {ex.Message}";
                return false;
            }

            // Wave 19 pc (T2-228): a memorandum converted from this view leaves the book here, before the one save.
            if (RetireConvertingMemorandum(posted.Id) is { } retireRefusal)
            {
                while (rcmDocUndo.Count > 0) rcmDocUndo.Pop()();
                _company.RemoveVoucher(posted);
                Message = retireRefusal;
                return false;
            }

            // W0-13 S2b — THE SAVE GETS ITS OWN GUARD, and the restore runs FIRST and UNCONDITIONALLY. This is the
            // shape PostAndSave already had; the two invoice Accepts never got it. Post has appended the voucher to
            // the shared Company, Save is transactional, and the narrow filter below matches neither a
            // SqliteException (SQLITE_BUSY / READONLY / FULL) nor an OverflowException — so an ordinary locked-file
            // failure escaped Accept UNHANDLED with the refused invoice still on the aggregate, and every LATER
            // save diverged from the .db. A type filter must never be what decides whether the rollback runs.
            try
            {
                _storage.Save(_company);
            }
            catch (Exception ex)
            {
                while (rcmDocUndo.Count > 0) rcmDocUndo.Pop()();
                _company.RemoveVoucher(posted);
                if (!SaveFailure.IsReportable(ex)) throw;
                Message = $"Could not save the company: {ex.Message} " +
                          "The voucher was not kept — nothing was changed.";
                return false;
            }

            SavedNumber = posted.Number;
            SavedVoucherId = posted.Id;              // census 5.11 — see SavedVoucherId
            Message = AcceptedMessage(posted, rcmDocNote);
            _onSaved();
            return true;
        }
        catch (UnbalancedVoucherException)
        {
            Message = "The accounting invoice is out of balance. Not saved.";
            return false;
        }
        catch (InvalidVoucherException ex)
        {
            Message = $"Cannot accept: {ex.Message}";
            return false;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            Message = $"Cannot accept: {ex.Message}";
            return false;
        }
    }

    /// <summary>One built accounting (service) invoice — the legs, the header fields the screen keys, and the
    /// reverse-charge postings the fresh accept raises its documents from. The sibling of
    /// <see cref="ItemInvoiceBuild"/>, and it exists for the same reason: the Post caller and the Replace caller share
    /// one derivation.</summary>
    private sealed record AccountingInvoiceBuild(
        List<EntryLine> EntryLines,
        Guid PartyId,
        string? ReferenceNo,
        DateOnly? ReferenceDate,
        List<RcmService.RcmPosting> RcmPostings,
        RcmShape? RcmShape,
        TdsService.CarveOut? Carve);

    /// <summary>Builds an accounting invoice from the Particulars rows, or returns <c>null</c> with <see cref="Message"/>
    /// set. Shared by <see cref="AcceptAccountingInvoice"/> and <see cref="AcceptAccountingInvoiceAlteration"/>.</summary>
    private AccountingInvoiceBuild? BuildAccountingInvoice()
    {
        Message = null;

        // Belt-and-braces on the deferral gate: Accept() only routes here when IsAccountingInvoice (which folds in
        // CanBeAccountingInvoice), so this is unreachable today — it exists so that re-enabling the purchase side can
        // only ever be done deliberately, by flipping CanBeAccountingInvoice after wiring TDS/RCM to the Particulars
        // lines. Without those, a professional-fee purchase posts with NO §194J carve-out.
        if (!CanBeAccountingInvoice)
        {
            Message = "Accounting-invoice mode is available on Sales vouchers only.";
            return null;
        }

        if (SelectedParty?.Ledger is not { } party)
        {
            Message = $"Select the {PartyCaption.ToLowerInvariant()} for this accounting invoice.";
            return null;
        }

        // Reject half-filled (touched-but-incomplete) Particulars rows up front with a clear message.
        if (AccountingInvoiceLines.Any(l => !l.IsBlank && !l.IsComplete))
        {
            Message = "Every particulars line needs a ledger and a paisa-exact amount greater than zero.";
            return null;
        }

        var complete = AccountingInvoiceLines.Where(l => l.IsComplete).ToList();
        if (complete.Count == 0)
        {
            Message = "Enter at least one particulars line before accepting.";
            return null;
        }

        // One income (Sales ⇒ Cr) / expense (Purchase ⇒ Dr) leg per Particulars line — never a single collapsed leg,
        // so a Consultancy-Income row and a Freight-Income row post two separate legs (the correct accounting shape).
        var incomeLines = new List<EntryLine>(complete.Count);
        var taxable = Money.Zero;
        foreach (var l in complete)
        {
            var amt = new Money(l.ParsedAmount!.Value);
            taxable += amt;
            incomeLines.Add(new EntryLine(l.SelectedLedger!.Id, amt, IsPurchaseInvoice ? DrCr.Debit : DrCr.Credit,
                narration: l.ToLineNarration()));   // census 5.11 (v68)
        }

        // GST (only when enabled): resolve each line's SAC rate, split intra CGST/SGST vs inter IGST, and build the
        // additive tax lines (posted to the correct Output/Input tax ledgers, carrying GstLineTax so the invoice flows
        // into GSTR-1/3B). A taxable ledger with no resolvable rate fails fast (never a silent ₹0).
        var taxLines = new List<EntryLine>();
        var partyAmount = taxable;
        if (IsAccountingGstInvoice)
        {
            AccountingInvoiceGst gst;
            try
            {
                gst = ComputeAccountingInvoiceGst()!.Value;
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
            {
                Message = $"Cannot accept: {ex.Message}";
                return null;
            }
            if (gst.HasUnresolved)
            {
                Message = $"Ledger '{gst.UnresolvedLedger!.Name}' is taxable but no GST rate/SAC is set on the ledger " +
                          "or the company. Set a rate before accepting.";
                return null;
            }
            taxLines.AddRange(gst.Tax.TaxLines);
            // party = taxable + tax + cess. TotalTax excludes the ring-fenced Cess, so add TotalCess explicitly or a
            // cess-bearing service voucher would be out of balance. TotalCess is 0 when off (ER-13).
            partyAmount = new Money(taxable.Amount + gst.Tax.TotalTax.Amount + gst.Tax.TotalCess.Amount);
        }

        // ---------------------------------------------------------------- G-7: TDS withholding on the purchase side
        //
        // THE defect this mode was disabled for. The carve-out is computed from the SAME engine the advisory panel
        // previewed (ER-4), on the party's gross obligation, assessed on the GST-EXCLUSIVE base (Circular 23/2017 —
        // AssessableExGst returns the Particulars total in this mode). Null ⇒ no withholding ⇒ the party is credited
        // in full and the voucher is byte-identical to one posted before this rewire (ER-13).
        TdsService.CarveOut? carve = null;
        if (DetectTdsContext() is { } tctx)
        {
            try
            {
                // The posted facts are null on a fresh entry. In alteration they make the same threshold test the posting
                // made, as the panel and the Bill-wise target already do (PreviewNetPartyAmount).
                carve = _tds.BuildCarveOut(
                    tctx.Gross, AssessableExGst(), tctx.Nature, tctx.Deductee, Date, AlterationProjectionMarker,
                    postedRateBasisPoints: AlterationPostedTdsRateBasisPoints,
                    postedAssessableValue: AlterationPostedTds?.AssessableValue,
                    postedTdsAmount: AlterationPostedTds?.TdsAmount);
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
            {
                Message = $"Cannot compute TDS: {ex.Message}";
                return null;
            }
        }

        // ---------------------------------------------------------------- G-7: reverse charge on the purchase side
        //
        // One self-balancing dual pair PER notified head (never just the first — a single supplier invoice routinely
        // carries two, and taking only the first under-collects the §49(4) liability on the rest). Resolution is
        // checked first because it is pure; the builder lazily creates the RCM ledgers, so it is never touched on a
        // supply that does not attract reverse charge (ER-13).
        var rcmPostings = new List<RcmService.RcmPosting>();
        var rcmShape = DetectRcmShape();
        if (rcmShape is { } rs && !IsRcmDeclined)
        {
            foreach (var leg in rs.Legs)
            {
                if (!ResolveRcm(rs, leg).Applies) continue;
                try
                {
                    rcmPostings.Add(_rcm.BuildReverseCharge(
                        leg.Taxable, item: null, leg.Expense, rs.Party.PartyGst, Date,
                        SelectedRcmSupplyKind?.Kind ?? RcmService.SupplyKind.Domestic,
                        RcmRecipientIsPromoter, RcmRecipientIsBodyCorporate, registrationId: _gstRegistrationId));
                }
                catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
                {
                    Message = $"Cannot compute reverse charge on '{leg.Expense.Name}': {ex.Message}";
                    return null;
                }
            }
        }

        // Party leg: Sales ⇒ Dr Party (taxable + tax); Purchase ⇒ Cr Party. Pairing holds by construction
        // (Σ income + Σ tax == party). G-1: the Bill-wise allocation rides on it exactly as on the item invoice
        // (SG p.80 step 6 / p.82 step 5); null when the panel is off ⇒ byte-identical leg (ER-13).
        //
        // When TDS fires the party leg is carved to the NET obligation, so the
        // bill-wise split must foot to that NET figure — it is the amount actually payable to the party, and it is
        // what VoucherValidator reconciles the allocations against.
        var effectivePartyAmount = carve?.NetPartyAmount ?? partyAmount;
        if (!InvoiceBillAllocationsOk(effectivePartyAmount.Amount)) return null;
        var invoiceBills = ToInvoiceBillAllocations();

        // Census 5.11 wave 8 (IV-235): the party ledger's own narration, from the shared invoice header field.
        var partyNarration = NormaliseLegNarration(PartyLineNarration);
        var partyLine = IsPurchaseInvoice
            ? new EntryLine(party.Id, effectivePartyAmount, DrCr.Credit,
                            billAllocations: invoiceBills,
                            // T2-214: the detail rides the party leg only below threshold, where there is no TDS Payable
                            // leg to carry it (TdsService.BuildCarveOut's own rule). It used to ride both, and Form 26Q
                            // reported the deduction twice.
                            tds: carve is { Applies: false } ? carve.Detail : null, narration: partyNarration)
            : new EntryLine(party.Id, partyAmount, DrCr.Debit, billAllocations: invoiceBills,
                            narration: partyNarration);

        var entryLines = new List<EntryLine>(1 + incomeLines.Count + taxLines.Count) { partyLine };
        entryLines.AddRange(incomeLines);
        entryLines.AddRange(taxLines);

        // The TDS-Payable credit leg — appended only when the threshold was actually crossed. Its absence on a
        // withholding purchase WAS the money defect.
        if (carve is { TdsPayableLine: { } payableLine })
            entryLines.Add(payableLine);

        // Every reverse-charge self-accounting pair (each is Cr RCM Output + Dr Input for the same amount, so the
        // voucher's own balance is untouched).
        foreach (var rcmPosting in rcmPostings)
            entryLines.AddRange(rcmPosting.Lines);

        // Counterparty captured field (numbering-design-v2 §8) — "Reference No." (Sales) / "Supplier Invoice No.".
        if (!TryResolveReferenceCapture(out var referenceNo, out var referenceDate)) return null;

        return new AccountingInvoiceBuild(
            entryLines, party.Id, referenceNo, referenceDate, rcmPostings, rcmShape, carve);
    }

    // =============================================================== TCS additive collection (catalog §13; Phase 7 slice 5)

    /// <summary>The outcome of assessing the current Sales item-invoice for TCS (for both display and posting): the
    /// per-nature collection posts (one per resolved §206C nature — collected or below-threshold), the total TCS
    /// collected, and the display fields for the band (single-nature ⇒ its code/rate; mixed ⇒ "Multiple").</summary>
    private readonly record struct ItemInvoiceTcs(
        IReadOnlyList<TcsService.CollectionPost> Posts, Money TotalTcs, string DisplayCode, string DisplayRate,
        int NatureCount, string CollecteeName)
    {
        /// <summary>True iff any nature crossed its §206C threshold so TCS was actually collected.</summary>
        public bool AnyCollected => TotalTcs.Amount > 0m;
    }

    /// <summary>
    /// Computes the additive TCS for the current Sales item-invoice via the SAME <see cref="TcsService"/> the posting
    /// uses (ER-4). <b>Goods-driven</b> (the S2 lesson applied to TCS): each complete, positively-rated item line's
    /// §206C <see cref="NatureOfGoods"/> comes from the STOCK ITEM (or the sales ledger), never the party; a line whose
    /// nature is the legacy §206C(1H) is skipped for dates ≥ 01-Apr-2025 (the year-gate). The <b>party</b> supplies
    /// only PAN/rate (PAN ⇒ with-PAN; no-PAN ⇒ §206CC higher rate) + the collectee gate. Lines are grouped by nature;
    /// each group's assessable base is its Σ value plus — per the nature's <see cref="NatureOfGoods.BaseIncludesGst"/>
    /// flag — its GST (computed by the SAME <see cref="GstService"/> engine, so it matches the invoice's Output tax to
    /// the paisa). Returns <c>null</c> when TCS is not wired in (off / a Purchase / no collectee / no TCS-applicable
    /// line) so the sale is byte-identical (ER-13).
    /// </summary>
    private ItemInvoiceTcs? ComputeItemInvoiceTcs()
    {
        if (!IsTcsSalesInvoice) return null;
        if (SelectedParty?.Ledger is not { CollecteeType: not null } collectee) return null;

        // T2-238 (1): under a class that pre-maps ledgers the picker is off the screen, so the value ledger is the class's.
        var salesLedger = GstAnchorLedger;
        var interState = _gst.IsInterState(collectee.PartyGst, _gstRegistrationId);   // T2-226: the party type too

        // Group the complete, positively-rated item lines by their resolved, date-selectable §206C nature.
        var order = new List<NatureOfGoods>();
        var value = new Dictionary<Guid, decimal>();
        var taxable = new Dictionary<Guid, List<GstService.TaxableLine>>();
        var before = Money.Zero;   // the item value of the lines above, which a class's split runs over
        foreach (var l in InventoryLines.Where(l => l.IsComplete))
        {
            var above = before;
            before = new Money(above.Amount + l.LineValue.Amount);
            if (l.ParsedRate is not { } rate || rate <= 0m) continue;
            // ER-4: the same LineValue the totals / GST / posting use (see ComputeItemInvoiceGst). A class that splits the
            // value has no single sales ledger, so each share is asked about its own (T2-238 (1); see the helper).
            foreach (var (shareLedger, share) in TcsValueShares(above, l.LineValue))
            {
                var nature = _tcs.ResolveNature(l.SelectedItem, shareLedger);
                if (nature is null || !nature.IsSelectableOn(Date)) continue; // non-TCS line / legacy year-gated ⇒ skip

                if (!value.ContainsKey(nature.Id)) { order.Add(nature); value[nature.Id] = 0m; taxable[nature.Id] = new(); }
                value[nature.Id] += share.Amount;

                // The GST attributable to this line (for the base-incl-GST natures) — only for a GST-taxable line.
                // Resolve the rate as of the voucher Date so the TCS-on-GST base tracks the dated rate too (Phase 9 S1).
                if (IsGstInvoice)
                {
                    var res = _gst.ResolveRate(l.SelectedItem, salesLedger, Date);
                    if (!GstService.IsUnresolved(res) && res.IsTaxable)
                        taxable[nature.Id].Add(new GstService.TaxableLine(share, res.RateBasisPoints));
                }
            }
        }

        // 🔴 T2-238 (1) (wave 20, track qb; IV-629) — A CHARGE ENABLED FOR TCS IS IN THE COLLECTION. Vendor: "Use additional
        // ledgers when you need to record items such as discounts or freight charges and calculate GST and TCS on them", with
        // "Set Is TCS Applicable to Applicable. Select the Nature of Goods." on that ledger
        // (help.tallysolutions.com/tcs-transactions-tally/, last updated November 18, 2026). The nature is the charge
        // ledger's own; a ledger not enabled for TCS stays out, as an item with no nature does. Its GST joins the base of a
        // nature whose base includes GST, priced by the rule that taxes it on this invoice.
        foreach (var (chargeLedger, amount) in ItemInvoiceCharges())
        {
            var nature = _tcs.ResolveNature(item: null, chargeLedger);
            if (nature is null || !nature.IsSelectableOn(Date)) continue;
            if (!value.ContainsKey(nature.Id)) { order.Add(nature); value[nature.Id] = 0m; taxable[nature.Id] = new(); }
            value[nature.Id] += amount.Amount;
            if (IsGstInvoice && ChargeBearsGst(chargeLedger)) TryAddServiceTaxable(chargeLedger, amount, taxable[nature.Id]);
        }

        // A one-paisa line can take a paisa off a split class's last share, and a value below zero is no assessment. A value
        // of exactly zero is one (T2-246): a free line on a type that allows zero value posts "6CL 0 = 0", and dropping it
        // here made that posted sale read as if a master had moved, so it could not be altered.
        order.RemoveAll(n => value[n.Id] < 0m);
        if (order.Count == 0) return null; // no TCS-applicable line ⇒ byte-identical sale (ER-13)

        var posts = new List<TcsService.CollectionPost>(order.Count);
        var total = 0m;
        foreach (var nature in order)
        {
            var groupGst = IsGstInvoice && taxable[nature.Id].Count > 0
                ? _gst.ComputeInvoiceTax(taxable[nature.Id], interState, GstTaxDirection.Output).TotalTax
                : Money.Zero;
            var post = _tcs.BuildCollection(
                new Money(value[nature.Id]), groupGst, nature, collectee, Date, AlterationProjectionMarker);
            posts.Add(post);
            total += post.TcsAmount.Amount;
        }

        // Display: a single nature shows its code + rate; a mixed invoice shows "Multiple" (the total still foots).
        string code, rateText;
        if (order.Count == 1)
        {
            var col = posts[0].Collection;
            code = order[0].CollectionCode;
            rateText = (col.RateBasisPoints / 100m).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)
                       + "%" + (col.PanApplied ? string.Empty : " (No PAN)");
        }
        else
        {
            code = $"Multiple ({order.Count})";
            rateText = string.Empty;
        }

        return new ItemInvoiceTcs(posts, new Money(total), code, rateText, order.Count, collectee.Name);
    }

    /// <summary>
    /// What an assessment posts: one TCS Payable leg per nature collected, and one detail of nil per nature that was assessed
    /// and collected nothing (below its threshold, or a tax that rounds to nil).
    /// <para>🔴 T2-245 (wave 21, track ra; IV-658): EVERY such detail, not the first. An entry line holds one detail, so one
    /// stored detail cannot carry a sale with two such natures: with only the first kept, 1 Bolt at 30 (6CE, nil) ahead of
    /// 500 Nuts (6CR, s.206C(1H)) stored the Bolt's and lost the 43,55,551.20 receipt, and the next sale collected nothing
    /// where 1,098 was due. <see cref="RideTcsNotCollected"/> gives each a leg.</para>
    /// </summary>
    private static (List<EntryLine> Payable, List<TcsLineTax> NotCollected) TcsLegs(ItemInvoiceTcs? tcs)
    {
        var posts = tcs?.Posts ?? [];
        return (posts.Where(p => p.Applies).Select(p => p.TcsPayableLine).OfType<EntryLine>().ToList(),
                posts.Where(p => !p.Applies).Select(p => p.Detail).ToList());
    }

    /// <summary>
    /// T2-245 (IV-658): the details of nil beyond the party leg's ride the value legs, one each, in the order the natures
    /// come on the invoice. <paramref name="valueLegs"/> are the first lines of <paramref name="entryLines"/>. Returns the
    /// refusal when the invoice has more such natures than legs to record them on, since a record left out is a receipt a
    /// later sale's threshold never sees.
    /// </summary>
    private string? RideTcsNotCollected(List<EntryLine> entryLines, int valueLegs, DrCr valueSide, List<TcsLineTax> notCollected)
    {
        var rest = notCollected.Skip(1).ToList();
        var homes = Enumerable.Range(0, valueLegs).Where(i => entryLines[i].Side == valueSide).ToList();
        if (rest.Count > homes.Count)
            return $"This invoice has {notCollected.Count} natures of goods on which no TCS is collected "
                 + $"({string.Join(", ", notCollected.Select(t => t.CollectionCode))}) and can record {1 + homes.Count} of "
                 + $"them: one on the customer's leg and one on each {StockLedgerCaption} leg. Each record is what a later "
                 + "sale's threshold is tested against, so none is left out. Raise the others on a separate invoice.";
        foreach (var (home, detail) in homes.Zip(rest))
        {
            var leg = entryLines[home];
            entryLines[home] = new EntryLine(
                leg.LedgerId, leg.Amount, leg.Side, leg.BillAllocations, leg.CostAllocations, leg.BankAllocation, leg.Forex,
                leg.Gst, leg.Tds, detail, leg.Payroll, leg.Narration);
        }
        return null;
    }

    /// <summary>Refreshes the TCS band from a computed <see cref="ItemInvoiceTcs"/> (or clears it when null); shown
    /// only on a TCS-aware Sales item-invoice to a collectee with a TCS-applicable line (ER-13 when off).</summary>
    private void UpdateTcsDisplay(ItemInvoiceTcs? tcs)
    {
        if (tcs is not { } t)
        {
            ShowTcs = false;
            TcsCollectionCodeText = string.Empty;
            TcsRateText = string.Empty;
            TcsAmountText = "0.00";
            TcsSummary = string.Empty;
            return;
        }

        ShowTcs = true;
        TcsCollectionCodeText = t.DisplayCode;
        TcsRateText = t.DisplayRate;
        TcsAmountText = IndianFormat.AmountAlways(t.TotalTcs.Amount);
        TcsSummary = t.AnyCollected
            ? (t.NatureCount == 1
                ? $"TCS {t.DisplayCode} @ {t.DisplayRate}: ₹{TcsAmountText} collected on top from {t.CollecteeName} " +
                  $"(added to the party total)."
                : $"TCS on {t.NatureCount} natures of goods: ₹{TcsAmountText} collected on top from {t.CollecteeName} " +
                  $"(added to the party total).")
            : $"{t.DisplayCode}: {WhyNothingCollected(t)} — no TCS collected from {t.CollecteeName}.";
    }

    /// <summary>Why an assessment collects nothing: every nature is below its threshold, every one rounds to nil, or (two or
    /// more natures) some of each.</summary>
    private static string WhyNothingCollected(ItemInvoiceTcs t)
    {
        var crossed = t.Posts.Count(p => p.Collection.Applies);   // a threshold crossed, and the tax nil to the rupee
        return crossed == 0 ? "below threshold"
            : crossed == t.Posts.Count ? "the TCS rounds to nil"
            : "below threshold, or a TCS that rounds to nil";
    }

    /// <summary>
    /// Recomputes the item-invoice indicators: the running items total, the derived Dr/Cr summary line, and —
    /// while in item-invoice mode — whether Accept is allowed (a party + a value ledger picked, ≥ 1 complete
    /// item line each with a positive rate, and no half-filled row). When GST is enabled it also recomputes the
    /// live tax totals (CGST/SGST/IGST) and the party total (taxable + tax) so the screen reflects the tax.
    /// </summary>
    public void RecalculateItemInvoice()
    {
        // 🔴 S5e — the same mid-flight suppression Recalculate() carries, and for the same class of reason. The
        // rehydration fills the party, the value ledger, the item rows, the additional-cost rows and the bill-wise
        // split one assignment at a time, and EVERY one of those raises a change notification that re-enters here.
        // SyncInvoiceBillWise would then reconcile a half-built invoice against a party total computed from the
        // rows that happen to exist so far. One pass runs at the end instead, when the screen is whole.
        //
        // 🔴 MUTATION RESULT: deleting this line reddens NOTHING, and the reason is worth stating rather than
        // leaving for someone to rediscover. Every field a mid-flight pass could write - the bill-wise rows, the
        // landed-rate columns, the totals - is overwritten by the single pass that runs when the rehydration
        // finishes, and the two passes that could do real damage both self-gate: RefreshPriceLevelDefaults (which
        // stamps a Rate onto an un-dirtied line) on ShowPriceLevelSelector, false on every screen that can reach
        // this method, and RefreshMarketValuationDefaults on !IsAltering - rehydration only happens on an
        // alteration, which is precisely the case that pass refuses. It is kept as a suppression, not claimed as a
        // live safeguard.
        if (_rehydrating) return;

        // Price Levels (slice 5; RQ-30): keep the per-line Discount column gate in sync, then auto-fill each
        // un-dirtied line's Rate/Discount from the resolver BEFORE the totals are computed (so they reflect the
        // stamped values). Both are no-ops when the feature is off, so a non-price-level screen is unchanged.
        SyncPriceLevelOnLines();
        RefreshPriceLevelDefaults();

        // 🔴 Market Valuation (census 3.4, ruling 26) — the item's own selling-price basis fills the Rate where the
        // price list is silent. It runs AFTER the price-level pass on purpose: that ordering IS the precedence rule
        // (a resolved slab wins). It can only add a figure, never clear one, so a book whose items all carry the
        // ordinal-0 AtZeroPrice — i.e. every book that existed before v65 — is unchanged (ER-13).
        RefreshMarketValuationDefaults();

        // G-5: keep each line's "⧉ Allocate batches" affordance in sync with the full four-layer gate, so it is
        // shown only where it actually does something (the RQ-52 UI-leak discipline the stock screens already use).
        foreach (var l in InventoryLines)
            l.WantsBatchAllocation = LineWantsBatchAllocation(l);

        // 🔴 T2-176 (wave 16, track ld): the value-only Amount is offered on an outward §34 debit note ONLY — the
        // vendor's price-revision note ("Do not specify Quantity and Rate."). Re-synced on every pass, so turning
        // §34 off, or changing the party to a supplier, withdraws it from every row.
        var allowsValueOnly = IsItemInvoice && IsOutwardSection34DebitNote;
        foreach (var l in InventoryLines)
            l.AllowsValueOnly = allowsValueOnly;

        // W-K1 (census 9.8 / 9.7): keep the two tracking columns in sync with their F11 gates on every item
        // line, for the same reason as the batch affordance above — a construction-time-only assignment leaves a
        // line posting a value from a column the operator has since switched off.
        foreach (var l in InventoryLines)
        {
            l.ShowTrackingNumber = ShowItemTrackingNumber;
            l.ShowCostTrackingNumber = ShowItemCostTrackingNumber;
        }

        // Census 9.8 — refresh the bill-side tracking-number selection on the same pass and for the same
        // reason: the offered notes depend on the voucher's DATE and on the F11 gate, both of which the
        // operator can change after the lines were built.
        RefreshTrackingNumberChoices();

        var total = ItemsTotal;
        ItemsTotalText = IndianFormat.AmountAlways(total);

        var party = SelectedParty?.Ledger?.Name ?? "party";

        // Additional cost of purchase (Book pp.133–141) — Σ of the complete additional-cost rows (0 when untracked),
        // added to the party total and apportioned onto the item landed rates below (RQ-16..RQ-20).
        var additionalTotal = AdditionalCostsTotal();
        AdditionalCostTotalText = IndianFormat.AmountAlways(additionalTotal);

        // GST summary (only when wired in) — computed once, shown as CGST/SGST/IGST + party total, and folded
        // into the derived-Dr/Cr summary so it reflects the additive tax legs.
        // Phase 9 slice 1 (A10 fix, finding #1): the compute fails fast when a cess valuation input is missing —
        // e.g. an RSP-factor Compensation-Cess item (HSN 2403 / 21069020 / …) carrying no declared Retail Sale
        // Price. The Accept path already wraps the SAME compute (see Accept()); mirror the guard on the LIVE recalc
        // so a mid-entry line does NOT let the exception propagate out of the property-change handler and break the
        // voucher screen before the friendly Accept message is reachable. Surface the message, clear the tax/cess
        // display + gate, and return; Accept re-runs the compute and blocks the post with the same message.
        ItemInvoiceGst? gst;
        try
        {
            gst = ComputeItemInvoiceGst();
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            Message = ex.Message;
            GstCgstText = "0.00";
            GstSgstText = "0.00";
            GstIgstText = "0.00";
            GstCessText = "0.00";
            var errorPartyTotal = total + additionalTotal + ItemLedgersTotal();
            PartyTotalText = IndianFormat.AmountAlways(errorPartyTotal);
            UpdateTcsDisplay(null);
            DerivedSummary = BuildDerivedSummary(party, total, additionalTotal, 0m, 0m, 0m, 0m, errorPartyTotal);
            if (IsItemInvoice) CanAccept = false; // an unresolvable-cess line must not be acceptable
            return;
        }
        var cgst = gst?.Tax.TotalCgst.Amount ?? 0m;
        var sgst = gst?.Tax.TotalSgst.Amount ?? 0m;
        var igst = gst?.Tax.TotalIgst.Amount ?? 0m;
        // Compensation Cess (Phase 9 slice 1) is ring-fenced OUT of the CGST/SGST/IGST tax total but still added to
        // the party total (the party pays it). 0 for a company that bears no cess (byte-identical when off, ER-13).
        var cess = gst?.Tax.TotalCess.Amount ?? 0m;
        var taxTotal = cgst + sgst + igst;

        // TCS additive collection (Phase 7 slice 5) — Sales-only, goods-driven, collectee party. Computed via the
        // SAME engine the post uses (ER-4) and folded into the party total (collected on top). No-op (band hidden,
        // ₹0) on a Purchase / TCS-off company / non-collectee / non-TCS goods, so the sale is byte-identical (ER-13).
        var tcs = ComputeItemInvoiceTcs();
        var tcsTotal = tcs?.TotalTcs.Amount ?? 0m;
        UpdateTcsDisplay(tcs);

        var ledgerTotal = ItemLedgersTotal();   // T2-238 (2): 0 with no additional-ledger row (ER-13)
        ItemLedgerTotalText = IndianFormat.AmountAlways(ledgerTotal);

        var partyTotal = total + additionalTotal + ledgerTotal + taxTotal + cess + tcsTotal;

        // 🔴 CENSUS 2.6 — the class's freight / per-unit duty / round-off move what the party owes, so the band has
        // to show the figure that will actually post. Omitting this showed ₹1 182.36 above an invoice posting
        // ₹1 182.00, AND fed SyncInvoiceBillWise below the wrong total, which makes Accept refuse a bill-wise
        // invoice under a class for a mismatch nothing on screen explains. Zero without a class (ER-13).
        partyTotal += ClassAdditionalTotalForDisplay(
            new Money(total), new Money(additionalTotal + ledgerTotal + taxTotal + cess + tcsTotal));

        GstCgstText = IndianFormat.AmountAlways(cgst);
        GstSgstText = IndianFormat.AmountAlways(sgst);
        GstIgstText = IndianFormat.AmountAlways(igst);
        GstCessText = IndianFormat.AmountAlways(cess);
        PartyTotalText = IndianFormat.AmountAlways(partyTotal);

        // Stamp the read-only landed (effective) stock rate onto each complete item line via the SAME engine the
        // post/valuation uses (ER-4). No-op when tracking is off (columns collapse — untracked screen unchanged).
        RefreshLandedRates(InventoryLines.Where(l => l.IsComplete).ToList());

        DerivedSummary = BuildDerivedSummary(party, total, additionalTotal, cgst, sgst, igst, cess, partyTotal);

        // G-1: keep the Bill-wise panel footing against the SAME party total the derived party leg will carry.
        SyncInvoiceBillWise(partyTotal);

        if (!IsItemInvoice) return; // plain-mode Accept is governed by Recalculate()

        var completeLines = InventoryLines.Count(l => l.IsComplete);
        var hasHalfFilled = InventoryLines.Any(l => !l.IsBlank && !l.IsComplete);
        // Every complete line needs a positive rate — UNLESS the voucher type allows zero-valued transactions
        // (RQ-21), in which case a ₹0 free-goods line (rate ≥ 0) is legitimate. Without the flag a 0 rate blocks
        // Accept exactly as before (ER-13).
        var allowZero = _type.AllowZeroValuedTransactions;
        var everyLineRateOk = InventoryLines
            .Where(l => l.IsComplete)
            .All(l => l.IsValueOnlyEntry || (l.ParsedRate is { } r && (r > 0m || (allowZero && r >= 0m))));

        CanAccept =
            SelectedParty?.Ledger is not null
            // Census 2.6 — a class that pre-maps ledgers IS the value-leg answer, and its field is off the screen,
            // so gating Accept on a picker the operator was never shown would be unexplainable. Mirrors the same
            // condition BuildItemInvoice refuses on, so the gate and the build cannot disagree.
            && (ClassSuppliesValueLedgers || SelectedStockLedger is not null)
            && completeLines >= 1
            && !hasHalfFilled
            && everyLineRateOk
            // A zero-valued invoice may total ₹0 (all lines free); otherwise the value must be positive.
            && (total > 0m || allowZero)
            // G-1: a bill-wise party's split must foot to the party total (spec C-28).
            && InvoiceBillSplitOk;
    }

    /// <summary>
    /// Builds the derived-Dr/Cr summary line. Without GST it is the plain two-leg summary (Dr Purchases/Cr party,
    /// or Dr party/Cr Sales). With GST the additive tax leg(s) are inserted — Input CGST/SGST on a purchase,
    /// Output CGST/SGST (or IGST) on a sale — and the party leg carries taxable + tax, e.g.
    /// "Dr Purchases 1,000.00 · Dr Input CGST 90.00 · Dr Input SGST 90.00 · Cr Supplier 1,180.00".
    /// </summary>
    private string BuildDerivedSummary(string party, decimal taxable, decimal additional, decimal cgst, decimal sgst, decimal igst, decimal cess, decimal partyTotal)
    {
        string A(decimal v) => IndianFormat.AmountAlways(v);
        var stock = StockLedgerCaption;
        // Census 4.7/4.8: the tax legs sit on the SAME side as the value leg on every carrier — Input Dr / Output
        // Cr on an invoice, and both reversed on a return note. Derived from the one value-side rule so the
        // preview can never describe a posting different from the one BuildItemInvoice actually writes.
        var valueIsDebit = ItemInvoiceValueSide == DrCr.Debit;
        var side = valueIsDebit ? "Dr" : "Cr";
        // The tax HEAD does not reverse with the note — see GstDirection.
        var head = GstDirection == GstTaxDirection.Input ? "Input" : "Output";   // T2-163: one rule, not two

        var extraLegs = new List<string>();
        // Additional-cost legs (Purchase invoice only) — each posts a Dr to its Direct-Expenses ledger (RQ-19).
        if (IsPurchaseInvoice && additional != 0m)
            extraLegs.Add($"Dr Additional Costs {A(additional)}");
        if (igst != 0m) extraLegs.Add($"{side} {head} IGST {A(igst)}");
        else
        {
            if (cgst != 0m) extraLegs.Add($"{side} {head} CGST {A(cgst)}");
            if (sgst != 0m) extraLegs.Add($"{side} {head} SGST {A(sgst)}");
        }
        // Ring-fenced Compensation Cess leg (Phase 9 slice 1) — added only when a cess-bearing line resolves (0 ⇒
        // omitted, so a non-cess invoice's summary is byte-identical to Phase-4/8, ER-13).
        if (cess != 0m) extraLegs.Add($"{side} {head} Cess {A(cess)}");
        foreach (var (ledger, amount, _) in KeyedItemLedgers()) extraLegs.Add($"{side} {ledger.Name} {A(amount.Amount)}");
        var taxPart = extraLegs.Count > 0 ? "  ·  " + string.Join("  ·  ", extraLegs) : string.Empty;

        return valueIsDebit
            ? $"Dr {stock} {A(taxable)}{taxPart}  ·  Cr {party} {A(partyTotal)}"
            : $"Dr {party} {A(partyTotal)}{taxPart}  ·  Cr {stock} {A(taxable)}";
    }

    /// <summary>The Σ of the complete additional-cost rows (paisa-exact); 0 when the area is off/untracked.</summary>
    private decimal AdditionalCostsTotal()
    {
        if (!ShowAdditionalCosts) return 0m;
        var sum = 0m;
        foreach (var r in AdditionalCosts)
            if (r.IsComplete && r.ParsedAmount is { } a) sum += a;
        return sum;
    }

    /// <summary>
    /// Stamps each complete item line's read-only <b>landed</b> (effective) stock rate + value using the SAME
    /// engine the post/valuation uses (<see cref="AdditionalCostApportionment.ForPurchase"/>, ER-4): builds a
    /// throwaway Voucher of this type carrying the item lines + the additional-cost Dr lines and lets the engine
    /// derive the apportionment from each ledger's method. No-op (columns cleared/collapsed) when tracking is off
    /// or an item line is incomplete, so an untracked screen is byte-unchanged (ER-13).
    /// </summary>
    private void RefreshLandedRates(IReadOnlyList<InventoryVoucherLineViewModel> completeItems)
    {
        foreach (var l in InventoryLines)
        {
            l.ShowLanded = false;
            l.LandedRateText = string.Empty;
            l.LandedValueText = string.Empty;
        }
        if (!ShowAdditionalCosts || completeItems.Count == 0) return;

        var invLines = new List<VoucherInventoryLine>(completeItems.Count);
        var allowZero = _type.AllowZeroValuedTransactions;
        foreach (var l in completeItems)
        {
            // Wait for every item line to be valid; a ₹0 rate is only valid on a zero-valued-enabled type (RQ-21).
            if (l.IsValueOnlyEntry) return;   // T2-176: a value-only line moves no goods, so there is nothing to land
            if (l.ParsedRate is not { } rate || rate < 0m || (rate == 0m && !allowZero)) return;
            // Actual drives stock; Billed drives value — the landed apportionment uses each line's billed value.
            // The rate is the NET (after Price-Level discount) rate (DP-A); equals raw when no discount (ER-13).
            invLines.Add(new VoucherInventoryLine(
                l.SelectedItem!.Id, l.SelectedGodown!.Id, l.ParsedActualQuantity, l.EffectiveRate ?? new Money(rate),
                StockDirection.Inward, l.Batch, billedQuantity: l.ParsedBilledQuantity,
                // WI-10 Gap 2: the preview must model the SAME line the posting will build, unit included —
                // otherwise a by-quantity apportionment would weigh 2 where the posted voucher weighs 24 and the
                // operator would be shown a landed rate the books never use.
                unitId: l.UnitId));
        }

        var costLines = new List<EntryLine>();
        foreach (var r in AdditionalCosts)
            if (r.IsComplete && r.SelectedLedger is { } led && r.ParsedAmount is { } amt)
                costLines.Add(new EntryLine(led.Id, new Money(amt), DrCr.Debit));
        if (costLines.Count == 0) return; // no additional cost ⇒ no landed columns (identical old valuation path)

        var temp = new Voucher(Guid.NewGuid(), _type.Id, Date, costLines, inventoryLines: invLines);
        var landed = AdditionalCostApportionment.ForPurchase(_company, temp);

        for (var i = 0; i < completeItems.Count && i < landed.Count; i++)
        {
            var ll = landed[i];
            completeItems[i].ShowLanded = true;
            // WI-10 Gap 2: LandedUnitRate is per the item's BASE unit (the engine's unit). This column sits
            // beside the Rate column, which is per the LINE unit, so it is converted BACK with the documented
            // exact inverse — showing a per-Nos landed rate next to a per-Dozen rate would read as a 12× drop in
            // cost. LandedValue is a total and is unit-invariant, so it is displayed as-is. For a line with no
            // unit RateFromBaseMeasure is the identity, so the display is unchanged (ER-13).
            completeItems[i].LandedRateText =
                IndianFormat.AmountAlways(LandedRateInLineUnit(completeItems[i], ll.LandedUnitRate));
            completeItems[i].LandedValueText = IndianFormat.AmountAlways(ll.LandedValue.Amount);
        }
    }

    /// <summary>
    /// A per-BASE-unit landed rate from <see cref="AdditionalCostApportionment"/> re-expressed per the unit the
    /// LINE is stated in (WI-10 Gap 2), via the documented exact inverse <see cref="Unit.RateFromBaseMeasure"/>,
    /// so the Landed Rate column is directly comparable to the Rate column beside it. Identity for a line that
    /// carries no unit (ER-13).
    /// </summary>
    private decimal LandedRateInLineUnit(InventoryVoucherLineViewModel line, decimal baseRate)
    {
        if (line.UnitId is not { } unitId) return baseRate;
        var unit = _company.FindUnit(unitId);
        return unit is null ? baseRate : unit.RateFromBaseMeasure(baseRate);
    }

    /// <summary>
    /// Ctrl+A accept for item-invoice mode: pre-validates (friendly message, before the engine), auto-derives
    /// the two balancing accounting legs so the pairing invariant is inherently satisfied, builds the
    /// <see cref="Voucher"/> with those legs + the <see cref="VoucherInventoryLine"/>s, and posts it through
    /// <see cref="LedgerService.Post"/> (which enforces pairing + atomicity + no-negative-stock — nothing
    /// persists on failure), then saves the company. Any domain error is surfaced to <see cref="Message"/>
    /// without crashing.
    /// </summary>
    /// <summary>
    /// One built item invoice: the balanced accounting legs, the stock lines, and the two fields the header
    /// captures. <b>Everything that decides a FIGURE is in here</b>, so the Post caller and the Replace caller
    /// cannot drift apart on what an item invoice IS — which is the whole reason this record exists rather than a
    /// second, parallel accept path (design finding L3-07's mirror obligation: one derivation, two verbs).
    /// </summary>
    private sealed record ItemInvoiceBuild(
        List<EntryLine> EntryLines,
        List<VoucherInventoryLine> InventoryLines,
        Guid PartyId,
        string? ReferenceNo,
        DateOnly? ReferenceDate);

    /// <summary>
    /// Builds an item invoice's accounting legs + stock lines from the screen, or returns <c>null</c> with
    /// <see cref="Message"/> set on any refusal. Shared verbatim by <see cref="AcceptItemInvoice"/> (which Posts a
    /// new voucher) and <see cref="AcceptItemInvoiceAlteration"/> (which Replaces a posted one), so GST, TCS, the
    /// additional-cost pool, the batch split and the bill-wise allocation are derived ONCE.
    /// </summary>
    private ItemInvoiceBuild? BuildItemInvoice()
    {
        Message = null;

        if (SelectedParty?.Ledger is not { } party)
        {
            Message = $"Select the {PartyCaption.ToLowerInvariant()} for this item invoice.";
            return null;
        }
        // 🔴 CENSUS 2.6 — A CLASS CANNOT BE APPLIED TO A POSTED VOUCHER BEING ALTERED, AND THIS REFUSAL IS LOUD ON
        // PURPOSE. The alteration path carries the posted value leg's cost-centre / forex / bill-wise children
        // forward by matching ONE value leg (TryCarryDerivedLegChildren below), and a class that pre-maps ledgers
        // splits that leg into several. Letting it through would drop those children under the word "altered", which
        // is the exact loss TryCarryDerivedLegChildren was written to stop.
        if (_alteringPostedAsItemInvoice && ActiveVoucherClass is not null)
        {
            Message = "A voucher class cannot be applied while altering a posted invoice — the class re-derives the "
                    + "value leg, and this screen cannot carry the posted leg's cost-centre, forex and bill-wise "
                    + "detail across that change. Clear the class, or cancel and raise a fresh invoice under it.";
            return null;
        }

        // Without a class the value leg needs its one Sales/Purchases ledger. WITH a class that pre-maps ledgers the
        // class supplies them and the field is off the screen (see ShowStockLedgerPicker), so demanding it here
        // would refuse every class invoice for a field the operator was never shown.
        var valueLedger = SelectedStockLedger;
        if (!ClassSuppliesValueLedgers && valueLedger is null)
        {
            Message = $"No {StockLedgerCaption} ledger is configured to post the value leg to.";
            return null;
        }

        // Reject half-filled (touched-but-incomplete) rows up front with a clear message.
        if (InventoryLines.Any(l => !l.IsBlank && !l.IsComplete))
        {
            Message = "Every item line needs a stock item, a godown, a positive quantity (≤ 6 dp) and a " +
                      "positive rate (≤ 2 dp / to the paisa).";
            return null;
        }

        var complete = InventoryLines.Where(l => l.IsComplete).ToList();
        if (complete.Count == 0)
        {
            Message = "Enter at least one item line before accepting.";
            return null;
        }

        // IV-497: a price revision moves no goods, so there is no lot to put it on. A batch typed beside a value-only
        // Amount is refused by name rather than dropped - before the batch masters below are raised for it.
        if (complete.FirstOrDefault(l => l.IsValueOnlyEntry && l.Batch is not null) is { } revision)
        {
            Message = $"Item '{revision.SelectedItem!.Name}' has an Amount with no Quantity or Rate (a price revision), "
                    + $"so no goods move and batch '{revision.Batch}' cannot be recorded on it. Clear the Batch/Lot, "
                    + "or enter a Quantity and Rate.";
            return null;
        }

        // G-5: raise the batch masters the operator created inline on the sub-screen ("New Number", BOOK p.131)
        // BEFORE the lines are built, so the Mfg Dt. / Expiry Date typed beside the number are actually recorded
        // and the batch is a first-class master rather than a bare label. Done here — not when the sub-screen is
        // accepted — so abandoning the voucher leaves no orphan masters behind.
        if (!TryCreateInlineBatchMasters(complete)) return null;

        // Build the item-invoice stock lines. Each line normally needs a positive rate; a ₹0 rate is accepted only
        // when the voucher type allows zero-valued transactions (RQ-21) — a legitimate free-goods line that moves
        // stock (Actual qty) but posts ₹0. Without the flag a ₹0 line is still rejected with a friendly message.
        var allowZero = _type.AllowZeroValuedTransactions;
        var inventoryLines = new List<VoucherInventoryLine>(complete.Count);
        foreach (var l in complete)
        {
            // 🔴 T2-176 (wave 16, track ld) — THE VALUE-ONLY LINE: the item named, no Quantity, no Rate, an Amount
            // (help.tallysolutions.com/increase-in-sale-value/: "Do not specify Quantity and Rate."). It posts as a
            // zero-quantity line whose value is the amount, so the item (and its HSN and rate) stays on the note for
            // the returns while NO stock moves (VoucherInventoryLine.IsValueOnly; every stock engine skips it).
            if (l.IsValueOnlyEntry)
            {
                if (!IsOutwardSection34DebitNote)
                {
                    Message = $"Item '{l.SelectedItem!.Name}' has an Amount but no Quantity or Rate. A value-only "
                            + "line is accepted only on a section 34 debit note to a customer (a price revision).";
                    return null;
                }
                inventoryLines.Add(new VoucherInventoryLine(
                    l.SelectedItem!.Id, l.SelectedGodown!.Id, 0m, new Money(l.ParsedValueOnlyAmount!.Value),
                    direction: ItemInvoiceStockDirection,
                    costTrackingNumber: l.CostTracking));   // IV-497: more revenue on that lot (Item Cost Analysis)
                continue;
            }
            if (l.ParsedRate is not { } rate || rate < 0m || (rate == 0m && !allowZero))
            {
                Message = $"Item '{l.SelectedItem!.Name}' needs a rate greater than zero " +
                          "(enable 'Allow zero-valued transactions' to enter a free-goods line at ₹0).";
                return null;
            }
            if (l.KeyedDiscountPercent is { } discount && !VoucherInventoryLine.IsStorableDiscount(discount))
            {
                Message = $"Item '{l.SelectedItem!.Name}': the discount {l.DiscountText.Trim()}% can have at most 3 "
                        + "decimal places.";
                return null;
            }
            // 🔴 Census 4.7/4.8 (T0-10) — THE ONE HOME. This line used to read
            // `IsPurchaseInvoice ? Inward : Outward`: a two-way test on a four-way fact, which would have stamped a
            // SALES RETURN as outward and taken the returned goods off the shelf a second time.
            var direction = ItemInvoiceStockDirection;
            var postedRate = l.EffectiveRate ?? new Money(rate);

            // G-5 — a line ALLOCATED ACROSS SEVERAL BATCHES posts as one item line PER BATCH, each carrying its
            // own batch number and quantity, so the stock genuinely moves in and out of the right lots (BOOK
            // pp.130–132). The sub-screen has already proved Σ batch qty = the line qty (C-29); this re-checks it
            // at the boundary rather than trusting a stale split, and refuses instead of silently posting a
            // different quantity from the one on screen.
            if (l.HasBatchSplit)
            {
                if (!TryAppendSplitBatchLines(l, postedRate, direction, inventoryLines)) return null;
                continue;
            }

            // Actual (ParsedActualQuantity) moves stock; Billed (ParsedBilledQuantity) drives value + GST (RQ-23).
            // When the A/B column is off, Billed ≡ Actual so the line is byte-identical to today (ER-13). The
            // posted rate is the NET (after Price-Level discount) rate (DP-A); equals raw when no discount (ER-13).
            inventoryLines.Add(new VoucherInventoryLine(
                l.SelectedItem!.Id, l.SelectedGodown!.Id, l.ParsedActualQuantity, postedRate,
                // Direction is stamped from the voucher nature by the posting service; a placeholder is fine.
                direction: direction,
                batchLabel: l.Batch, billedQuantity: l.ParsedBilledQuantity,
                // WI-10 Gap 2: the unit the typed quantity AND rate are stated in. l.UnitId is the gated field —
                // it returns null unless the picker is actually shown AND a non-base unit is chosen, so a hidden
                // picker can never stamp a unit onto the line (the hidden-sub-form discipline). The quantity is
                // posted AS TYPED (2), not base-normalised: Value = 2 × ₹10 = ₹20 must foot against the Sales
                // leg, and the engine converts to 24 Nos for stock on its own side.
                unitId: l.UnitId,
                // W-K1 (census 9.8 / 9.7): the BILL half of the tracking mechanism. This string and the one on
                // the Receipt/Delivery Note's allocation are what BillsPending nets against each other — a bill
                // that drops it leaves its goods pending for ever, which is the exact failure the report exists
                // to make visible. Both read null when their column is hidden.
                trackingNumber: l.Tracking,
                costTrackingNumber: l.CostTracking,
                // T2-11 (v74): the terms behind a discounted rate, so the invoice can be re-opened on them.
                listRate: l.KeyedListRate, discountPercent: l.KeyedDiscountPercent));
        }

        // Σ item value (tax EXCLUDED) — the amount the STOCK leg carries, so the pairing invariant
        // (value leg == Σ item value) holds by construction; GST + additional cost are additive on top of it.
        var taxable = Money.Zero;
        foreach (var il in inventoryLines) taxable += il.Value;

        // Additional cost of purchase (Book pp.133–141; RQ-16): each additional-cost ledger posts its own Dr to
        // its Direct-Expenses ledger (so the expense hits P&L — it is NOT swallowed), AND its amount raises the
        // party total (it is part of the invoice payable to the supplier). The SAME amounts are apportioned onto
        // the item landed rates by the valuation engine — a valuation adjustment, not a second GL posting.
        var additionalCostLines = new List<EntryLine>();
        var additionalTotal = Money.Zero;
        // 🔴 The posted additional-cost legs that carried children (see CarriedLegChildren), matched off one at a
        // time by LEDGER AND AMOUNT rather than positionally — the panel's rows can be added, cleared or
        // re-ordered between the rehydration and this accept, so position proves nothing. Whatever is still
        // unmatched when the loop ends is a leg whose children this build would have dropped: it is refused below
        // by name rather than posted bare. Null on a fresh entry ⇒ this whole limb is inert (ER-13).
        var unmatchedCostChildren = _carriedCostLegChildren?.Where(ch => !ch.IsEmpty).ToList();
        if (ShowAdditionalCosts)
        {
            foreach (var r in AdditionalCosts.Where(r => !r.IsBlank))
            {
                if (!r.IsComplete || r.SelectedLedger is not { } led || r.ParsedAmount is not { } amt)
                {
                    Message = "Every additional-cost line needs a ledger and a paisa-exact amount greater than zero.";
                    return null;
                }
                var costAmount = new Money(amt);
                IReadOnlyList<BillAllocation>? carriedCostBills = null;
                IReadOnlyList<CostAllocation>? carriedCostAllocations = null;
                BankAllocation? carriedCostBank = null;
                ForexInfo? carriedCostForex = null;
                string? carriedCostNarration = null;
                if (unmatchedCostChildren?.FirstOrDefault(ch => ch.LedgerId == led.Id && ch.Amount == costAmount)
                    is { } matched)
                {
                    carriedCostBills = matched.BillAllocations.Count > 0 ? matched.BillAllocations : null;
                    carriedCostAllocations = matched.CostAllocations.Count > 0 ? matched.CostAllocations : null;
                    carriedCostBank = matched.Bank;
                    carriedCostForex = matched.Forex;
                    unmatchedCostChildren.Remove(matched);
                }
                // Census 5.11 wave 8 (IV-235): the row's OWN field is the authority. An alteration loads the posted
                // narration into it (RehydrateAdditionalCosts), so an amended amount keeps it and a deliberate clear
                // is honoured — the dropped-narration guard excuses exactly what was loaded into a field.
                carriedCostNarration = r.ToLineNarration();
                additionalCostLines.Add(new EntryLine(
                    led.Id, costAmount, DrCr.Debit, billAllocations: carriedCostBills,
                    costAllocations: carriedCostAllocations, bankAllocation: carriedCostBank,
                    forex: carriedCostForex, narration: carriedCostNarration));
                additionalTotal += costAmount;
            }
        }

        if (unmatchedCostChildren is { Count: > 0 })
        {
            var orphan = unmatchedCostChildren[0];
            var orphanName = _company.FindLedger(orphan.LedgerId)?.Name ?? "a ledger no longer in this company";
            Message = $"The additional-cost leg on '{orphanName}' carries {CarriedChildrenCaption(orphan)} stated "
                    + $"against {orphan.Amount}, and this alteration no longer posts that leg at that amount. A "
                    + "cost allocation must foot its own leg, and this screen has no cost-centre panel to re-cut "
                    + "it on, so accepting would silently drop it. Restore the posted amount, or cancel this "
                    + "invoice and raise a fresh one.";
            return null;
        }

        // T2-238 (2): the keyed additional ledgers. Each posts on the value side and raises what the party owes.
        if (ItemLedgerRefusal() is { } ledgerRefusal)
        {
            Message = ledgerRefusal;
            return null;
        }
        var keyedLedgers = KeyedItemLedgers().ToList();
        additionalTotal += new Money(keyedLedgers.Sum(r => r.Amount.Amount));

        // GST (only when enabled): resolve each line's rate + taxability, split intra CGST/SGST vs inter IGST, and
        // build the additive tax entry lines (posted to the correct Output/Input ledgers, carrying GstLineTax so
        // the invoice flows into GSTR-1/3B/Tax Analysis). A taxable line with no resolvable rate fails fast.
        var taxLines = new List<EntryLine>();
        var partyAmount = new Money(taxable.Amount + additionalTotal.Amount);
        if (IsGstInvoice)
        {
            ItemInvoiceGst gst;
            try
            {
                gst = ComputeItemInvoiceGst()!.Value;
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
            {
                Message = $"Cannot accept: {ex.Message}";
                return null;
            }
            if (gst.UnresolvedLedger is { } unratedCharge)
            {
                // T2-223: a class charge on a GST-enabled ledger that names no rate at any level.
                Message = $"Ledger '{unratedCharge.Name}' (an additional ledger of this invoice) is taxable but no "
                        + "GST rate is set on the ledger, its group, or the company. Set a rate before accepting.";
                return null;
            }
            if (gst.HasUnresolved)
            {
                Message = $"Item '{gst.UnresolvedItem!.Name}' is taxable but no GST rate is set on the item, " +
                          $"the {StockLedgerCaption} ledger, or the company. Set a rate before accepting.";
                return null;
            }
            taxLines.AddRange(gst.Tax.TaxLines);
            // party = taxable + additional cost + tax + cess. The engine's TaxLines already INCLUDE the ring-fenced
            // Cess entry line(s) (Phase 9 slice 1), but TotalTax excludes cess — so the party leg must add TotalCess
            // explicitly or a cess-bearing voucher would be out of balance. TotalCess is 0 when off (ER-13).
            partyAmount = new Money(taxable.Amount + additionalTotal.Amount + gst.Tax.TotalTax.Amount + gst.Tax.TotalCess.Amount);
        }

        // TCS additive collection (Phase 7 slice 5) — Sales only, goods-driven, collectee party. Computed via the
        // SAME engine the band showed (ER-4): the party debit rises by the collected TCS, and a "TCS Payable" credit
        // leg is appended per nature so the sale still balances (Dr Party value+GST+TCS = Cr Sales + Cr Output GST +
        // Cr TCS Payable). A below-threshold nature rides its (TCS 0) detail on the party leg so the §206C(1H)
        // cumulative-FY receipts projection stays exact; a second such nature rides a value leg (T2-245, see TcsLegs).
        // Null (no TCS) ⇒ the sale posts byte-identically (ER-13).
        var tcsResult = ComputeItemInvoiceTcs();
        var (tcsPayableLines, tcsNotCollected) = TcsLegs(tcsResult);
        if (tcsResult is { } tcs) partyAmount = new Money(partyAmount.Amount + tcs.TotalTcs.Amount);

        // ═══ CENSUS 2.6 — THE VOUCHER CLASS'S OWN LEGS ═══════════════════════════════════════════════════════
        //
        // 🔴 THESE LEGS POST WITHOUT A PROMPT, so the two things that make them safe are both here and neither is
        // optional. FIRST, the round-off is measured against the INVOICE, not a pre-tax subtotal: everything the
        // other engines have already put on this invoice — the additional-cost pool, GST, cess and TCS — is exactly
        // (partyAmount − taxable) at this point, and that is what goes in as otherCharges. Round the pre-tax figure
        // instead and a GST invoice comes out at ₹11 800.47, which is not round, silently, on every voucher.
        // SECOND, the additional legs are SIGNED and the party moves WITH them: a downward round-off is a negative
        // leg, and a party total that ignored it would overstate what is owed by the rounding.
        //
        // Null when no class is in force, which is every invoice on a type that offers none (ER-13).
        var classLegs = ComputeVoucherClassLegs(
            taxable, new Money(partyAmount.Amount - taxable.Amount), inventoryLines);

        if (classLegs is { } cls)
        {
            // T2-223: the charge legs taxed above (ComputeItemInvoiceGst, over the screen's lines) must be the legs that
            // post (over the built lines), or a charge would post with another charge's tax. Both read
            // VoucherClassPosting.ChargeLegs over the same quantity, so this never fires on a sound screen; it is the
            // refusal, by name, if the two ever part.
            var taxedCharges = ClassChargeLegsOnScreen();
            if (cls.AdditionalLegs.Count < taxedCharges.Count
                || !cls.AdditionalLegs.Take(taxedCharges.Count).SequenceEqual(taxedCharges))
            {
                Message = "The voucher class's additional entries no longer match the quantities they were taxed on. "
                        + "Re-key the item lines and accept again.";
                return null;
            }
            var classAdditional = cls.AdditionalLegs.Sum(l => l.Amount.Amount);
            partyAmount = new Money(partyAmount.Amount + classAdditional);
        }

        // Auto-derive the accounting legs (no hand-balancing): the party carries taxable + additional + tax + TCS; the
        // stock/value leg carries taxable only; the additional-cost + tax + TCS-payable lines are additive. Purchase →
        // Dr Purchases (taxable) / Dr Additional Costs / Dr Input tax / Cr Supplier. Sales → Dr Customer / Cr Sales /
        // Cr Output tax / Cr TCS Payable.
        //
        // G-1: the Bill-wise allocation is stamped ON the derived party leg — this is the whole fix. Validated
        // against the party total computed RIGHT HERE (not a stale display figure), so a GST/TCS change that moved
        // the total since the last recalc cannot post a mis-footed allocation. Null when the panel is off, so a
        // non-bill-wise party posts a byte-identical leg (ER-13).
        if (!InvoiceBillAllocationsOk(partyAmount.Amount)) return null;
        var invoiceBills = ToInvoiceBillAllocations();

        // 🔴 THE CHILD COLLECTIONS THE POSTED VALUE AND PARTY LEGS CARRIED GO BACK ON — or the alteration is
        // refused BY NAME. These two constructions are where the loss happened: the partition upstream classifies
        // every posted leg but reads only LedgerId and Amount out of it, so a bare `new EntryLine(...)` here
        // destroyed the cost-centre attribution and the forex stamp on save, under the message "altered."
        // TryCarryDerivedLegChildren states the carry-or-refuse rule. The VALUE leg is tested FIRST because it is
        // the leg the operator's own edit moves, so its sentence is the one that explains what they just did; the
        // party leg moves with it and would otherwise report the same amendment in the supplier's terms.
        //
        // A class that pre-maps ledgers has no single value leg to carry anything onto — and cannot reach here on
        // an alteration at all (refused by name at the top of this method), so there is nothing carried to lose.
        IReadOnlyList<BillAllocation>? valueBills = null;
        IReadOnlyList<CostAllocation>? valueCostAllocations = null;
        BankAllocation? valueBank = null;
        ForexInfo? valueForex = null;
        string? valueNarration = null;
        if (!ClassSuppliesValueLedgers
            && !TryCarryDerivedLegChildren(
                _carriedValueLegChildren, "value leg", valueLedger!.Id, taxable,
                out valueBills, out valueCostAllocations, out valueBank, out valueForex, out _))
            return null;
        if (!TryCarryDerivedLegChildren(
                _carriedPartyLegChildren, "party leg", party.Id, partyAmount,
                out _, out var partyCostAllocations, out var partyBank, out var partyForex, out _))
            return null;
        // 🔴 Census 5.11 wave 8 (IV-235): the party and value narrations come from their header FIELDS, which an
        // alteration loads from the posted legs — the field is the one source, so keyed text posts on a fresh
        // invoice, an untouched posted narration survives a re-accept, and a deliberate clear is honoured.
        var partyNarration = NormaliseLegNarration(PartyLineNarration);
        if (!ClassSuppliesValueLedgers) valueNarration = NormaliseLegNarration(ValueLineNarration);
        else if (NormaliseLegNarration(ValueLineNarration) is { } orphanedValueNarration)
        {
            // A class that pre-maps ledgers takes the value-ledger field (and its narration) off the screen; words
            // typed there before the class was chosen would otherwise vanish without a sentence.
            Message = $"The {StockLedgerCaption} narration (\"{orphanedValueNarration}\") has no single value leg to "
                    + "ride on under this voucher class, which splits the value across its own ledgers. Clear the "
                    + "class, or clear that narration.";
            return null;
        }

        // The party's bill-wise comes from the PANEL (invoiceBills), never from the carry — see
        // CaptureDerivedLegChildren for why the party leg is the one leg whose split is captured empty.
        // 🔴 Census 4.7/4.8 — the two sides come from the ONE rule (goods IN ⇒ value leg Dr, party Cr; goods OUT ⇒
        // the reverse), which is also what VoucherValidator.EnsureItemInvoiceValid re-derives when it foots the
        // pairing. The `tcs:` below-threshold detail rides the party leg only where TCS can arise at all — the
        // sales side — and IsTcsSalesInvoice keeps it to a Sales invoice, so on a Credit Note it is always null.
        var partyLine = new EntryLine(
            party.Id, partyAmount, ItemInvoicePartySide, billAllocations: invoiceBills,
            costAllocations: partyCostAllocations, bankAllocation: partyBank, forex: partyForex,
            tcs: ItemInvoicePartySide == DrCr.Debit ? tcsNotCollected.FirstOrDefault() : null,
            narration: partyNarration);   // census 5.11 (v68)
        // The value leg's NATURAL SIDE — Cr on a sale, Dr on a purchase, and REVERSED on a return note, which is
        // the same ONE rule above rather than a second one. 🔴 MERGE NOTE (wave 29): this was
        // `IsPurchaseInvoice ? Debit : Credit` when the voucher-class work (census 2.6) landed it, and that
        // two-way reading is exactly the defect census 4.7/4.8 closes — it would have posted a Credit Note's value
        // leg on the SELLING side and doubled the error rather than reversing it. A class's legs are signed
        // relative to this side, and VoucherClassLeg.ToEntryLine flips a negative leg to the opposite side rather
        // than dropping it, which is what makes a downward round-off reduce the invoice instead of doubling it.
        var valueSide = ItemInvoiceValueSide;

        // 🔴 CENSUS 2.6 — THE LEDGER PRE-MAP REPLACES THE ONE VALUE LEG WITH THE CLASS'S SPLIT. VoucherClassPosting
        // .Allocate gives the LAST share the remainder, so Σ shares == taxable to the paisa by construction; the
        // voucher therefore balances for the same reason the single-leg form does. Without a class — or under a
        // class that only ADDS ledgers and pre-maps none — this is the single leg IN ITS ORIGINAL POSITION, first
        // and ahead of the party leg, so an existing invoice's leg ORDER is untouched too (ER-13).
        var entryLines = new List<EntryLine>(2 + additionalCostLines.Count + taxLines.Count + tcsPayableLines.Count);
        if (classLegs is { AllocationLegs.Count: > 0 } premap)
        {
            foreach (var leg in premap.AllocationLegs)
                entryLines.Add(leg.ToEntryLine(valueSide));
        }
        else
        {
            entryLines.Add(new EntryLine(
                valueLedger!.Id, taxable, valueSide, billAllocations: valueBills,
                costAllocations: valueCostAllocations, bankAllocation: valueBank, forex: valueForex,
                narration: valueNarration));   // census 5.11 (v68)
        }

        // T2-245: a second nature on which no TCS is collected keeps its record on a value leg. None on any other invoice,
        // so its legs are untouched (ER-13).
        if (RideTcsNotCollected(entryLines, entryLines.Count, valueSide, tcsNotCollected) is { } tcsRecordRefusal)
        {
            Message = tcsRecordRefusal;
            return null;
        }

        entryLines.Add(partyLine);
        entryLines.AddRange(additionalCostLines);
        entryLines.AddRange(taxLines);
        entryLines.AddRange(tcsPayableLines);
        foreach (var (ledger, amount, narration) in keyedLedgers)   // T2-238 (2)
            entryLines.Add(new EntryLine(ledger.Id, amount, valueSide, narration: narration));

        // …and the class's Additional Accounting Entries (freight, a per-unit duty, the invoice round-off). Each is
        // already folded into partyAmount above, so appending them here is what balances the voucher.
        if (classLegs is { } added)
        {
            foreach (var leg in added.AdditionalLegs)
                entryLines.Add(leg.ToEntryLine(valueSide));
        }

        // Counterparty captured field (numbering-design-v2 §8) — "Supplier Invoice No." / "Reference No.".
        if (!TryResolveReferenceCapture(out var referenceNo, out var referenceDate)) return null;

        return new ItemInvoiceBuild(entryLines, inventoryLines, party.Id, referenceNo, referenceDate);
    }

    /// <summary>
    /// Ctrl+A accept for item-invoice mode: builds the invoice (see <see cref="BuildItemInvoice"/>) and posts it
    /// through <see cref="LedgerService.Post"/> (which enforces pairing + atomicity — nothing persists on
    /// failure), then saves the company. Any domain error is surfaced to <see cref="Message"/> without crashing.
    /// </summary>
    private bool AcceptItemInvoice()
    {
        // 🔴 Census 4.7/4.8 (T0-10) — THE §34 ESSENTIALS, WHICH THIS PATH USED TO BYPASS ENTIRELY.
        // Accept() routes item-invoice mode here BEFORE it reaches ValidateSection34 and RegisterSection34Link, so
        // until now a note could not carry stock and the omission was harmless. The moment a Credit Note may be
        // entered as an item invoice it stops being harmless: the note would post its money and its stock and
        // register NO GstCreditDebitNoteLink, so it would never appear in GSTR-1 Table 9B — a return the books show
        // and the filed document does not. Both halves are therefore done here, with the same calls and in the same
        // order as the plain-grid path. ShowSection34Details is false on every Purchase/Sales invoice, so an
        // invoice takes the identical old path (ER-13).
        if (!ValidateSection34()) return false;

        if (BuildItemInvoice() is not { } built) return false;

        var voucher = new Voucher(
            Guid.NewGuid(),
            _type.Id,
            Date,
            built.EntryLines,
            number: NumberToPost, // census 5.10 — the KEYED number on a Manual type; 0 lets the engine assign
            narration: string.IsNullOrWhiteSpace(Narration) ? null : Narration.Trim(),
            partyId: built.PartyId,
            optional: IsOptional,
            postDated: IsPostDated,
            inventoryLines: built.InventoryLines,
            referenceNo: built.ReferenceNo,
            referenceDate: built.ReferenceDate);

        // 🔴 v66 / census 6.23 / T2-121(i): the F3 attribution on the item-invoice path.
        StampGstRegistration(voucher);

        try
        {
            var posted = _service.Post(voucher); // enforces pairing + atomic stock + no-negative — never persisted on failure

            // Census 4.7/4.8: the §34 link, against the POSTED note id, before the save so it persists in the same
            // aggregate write — and unwound below with the voucher if that write fails, so a refused save can never
            // leave a link pointing at a voucher that is not in the book.
            var undoSection34 = new Stack<Action>();
            if (ShowSection34Details) RegisterSection34Link(posted.Id, undoSection34);

            // Wave 19 pc (T2-228): a memorandum converted from this view leaves the book here, before the one save.
            if (RetireConvertingMemorandum(posted.Id) is { } retireRefusal)
            {
                while (undoSection34.Count > 0) undoSection34.Pop()();
                _company.RemoveVoucher(posted);
                Message = retireRefusal;
                return false;
            }

            // W0-13 S2b — the same save guard as AcceptAccountingInvoice and PostAndSave: restore FIRST and
            // UNCONDITIONALLY, and only then let SaveFailure.IsReportable decide message-vs-rethrow. See the note
            // there; on this path Post has also applied the stock movement, which RemoveVoucher reverses with it.
            try
            {
                _storage.Save(_company);
            }
            catch (Exception ex)
            {
                while (undoSection34.Count > 0) undoSection34.Pop()();
                _company.RemoveVoucher(posted);
                if (!SaveFailure.IsReportable(ex)) throw;
                Message = $"Could not save the company: {ex.Message} " +
                          "The voucher was not kept — nothing was changed.";
                return false;
            }

            SavedNumber = posted.Number;
            SavedVoucherId = posted.Id;              // census 5.11 — see SavedVoucherId
            Message = AcceptedMessage(posted);
            _onSaved();
            return true;
        }
        catch (UnbalancedVoucherException)
        {
            Message = "The item invoice is out of balance. Not saved.";
            return false;
        }
        catch (InvalidVoucherException ex)
        {
            Message = $"Cannot accept: {ex.Message}";
            return false;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            Message = $"Cannot accept: {ex.Message}";
            return false;
        }
    }
}

/// <summary>
/// One option in the RCM <b>supply-kind</b> picker (Phase 9 slice 2; RQ-11) — the inward-supply routing the engine's
/// <see cref="RcmService.Resolve"/> takes. Only <see cref="RcmService.SupplyKind.Domestic"/> and
/// <see cref="RcmService.SupplyKind.ImportOfServices"/> are ever offered: import of <i>goods</i> is never reverse charge
/// (customs IGST on the Bill of Entry → GSTR-3B 4A(1)) and the engine hard-fails on it.
/// <para>
/// A <c>null</c> <see cref="Kind"/> is the <b>decline sentinel</b> ("Not Applicable — forward charge / not a supply"),
/// mirroring the TDS Nature-of-Payment picker's own sentinel: the screen cannot know every reason a notified-looking
/// inward supply is really forward charge, so the operator must be able to say so and have nothing post.
/// </para>
/// </summary>
public sealed class RcmSupplyKindOption
{
    /// <summary>The inward-supply routing, or <c>null</c> for the "Not Applicable" decline sentinel.</summary>
    public RcmService.SupplyKind? Kind { get; init; }
    public string Display { get; init; } = string.Empty;
}

/// <summary>
/// One option in the §34 note's <b>original-invoice</b> picker (Phase 9 slice 2b; RQ-24; ER-12) — the link GSTR-1
/// Table 9B / the amendment tables read. Three shapes: the <see cref="IsNone"/> sentinel (nothing chosen — the ER-12
/// guard fires on it), the <see cref="IsConsolidated"/> option (no voucher link; the operator types the original
/// invoice number + date), or a real posted <see cref="Voucher"/>.
/// </summary>
public sealed class CdnOriginalInvoiceOption
{
    public Voucher? Invoice { get; init; }
    public bool IsConsolidated { get; init; }
    public string Display { get; init; } = string.Empty;
    public bool IsNone => Invoice is null && !IsConsolidated;
}

/// <summary>
/// One option in the <b>outstanding-advance</b> picker (Phase 9 slice 2b; RQ-25) — an advance that has been neither
/// adjusted against an invoice nor refunded. The <see cref="IsNone"/> sentinel means "no advance action on this voucher".
/// </summary>
public sealed class AdvanceReceiptOption
{
    public GstAdvanceReceipt? Receipt { get; init; }
    public string Display { get; init; } = string.Empty;
    public bool IsNone => Receipt is null;
}

/// <summary>
/// One option in the <b>tax-invoice</b> picker an advance is adjusted against (Phase 9 slice 2b; RQ-25 → GSTR-1 11B).
/// The <see cref="IsNone"/> sentinel means nothing chosen — which the Accept guard refuses on.
/// </summary>
public sealed class AdvanceInvoiceOption
{
    public Voucher? Invoice { get; init; }
    public string Display { get; init; } = string.Empty;
    public bool IsNone => Invoice is null;
}
