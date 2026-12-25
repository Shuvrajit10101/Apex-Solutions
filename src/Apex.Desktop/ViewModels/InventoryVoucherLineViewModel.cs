using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using Apex.Ledger;
using Apex.Ledger.Domain;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Apex.Desktop.ViewModels;

/// <summary>
/// The line shape an <see cref="InventoryVoucherLineViewModel"/> row edits — it decides which quantity
/// column is shown/validated. All three share Stock Item + Godown pickers and an optional Batch label; they
/// differ only in the quantity field:
/// <list type="bullet">
///   <item><see cref="Order"/> — a PO/SO order line: Qty (ordered) + optional Rate, no stock effect.</item>
///   <item><see cref="Movement"/> — a GRN/Delivery/Rejection/Stock-Journal allocation line: Qty (moved,
///     &gt; 0) + optional Rate; the <b>direction</b> is fixed by the voucher type (implied), not chosen
///     here.</item>
///   <item><see cref="Counted"/> — a Physical-Stock count line: Counted Qty (≥ 0), no rate.</item>
/// </list>
/// </summary>
public enum InventoryLineKind
{
    /// <summary>PO/SO order line (Qty ordered + optional Rate; no stock effect).</summary>
    Order,

    /// <summary>Stock-movement allocation line (Qty moved &gt; 0 + optional Rate; direction implied by type).</summary>
    Movement,

    /// <summary>Physical-Stock count line (Counted Qty ≥ 0; no rate).</summary>
    Counted,
}

/// <summary>
/// One entry of the bill-side tracking-number selection (census 9.8) — either a Receipt/Delivery Note whose
/// goods are still unbilled, or the vendor's <b>New Number</b> escape.
/// </summary>
/// <remarks>
/// <para>🔴 <b>R7 — the SELECTION and the New Number entry are the vendor's; the caption and the label format
/// are OURS.</b> <i>"You can select the tracking number of the receipt note to track the received goods in the
/// purchase invoice."</i> and <i>"Select New Number for the Tracking No."</i>
/// (<c>help.tallysolutions.com/purchase-order-tally/</c>, opened by content 2026-10-23); the sales twin is on
/// <c>help.tallysolutions.com/sales-order-tally/</c>. <b>The phrase "List of Tracking Numbers" is NOT on
/// either page</b> — it is the census's wording for the gap, and is deliberately not used as a caption. See
/// <c>docs/invented-vs-cloned.md</c> IV-149.</para>
/// </remarks>
/// <param name="Label">What the picker row reads — ours.</param>
/// <param name="Number">The tracking string to write, or <c>null</c> for the <b>New Number</b> entry.</param>
public sealed record TrackingNumberChoice(string Label, string? Number)
{
    /// <summary>True for the vendor's <b>New Number</b> entry, which clears the box for the operator to
    /// type rather than writing a number of its own.</summary>
    public bool IsNewNumber => Number is null;

    /// <summary>The painted label, which is what typing in the picker searches (T2-241's class: a record's own
    /// <c>ToString</c> starts with the type name).</summary>
    public override string ToString() => Label;
}

/// <summary>
/// One editable line in the inventory/order voucher-entry grid: the picked <see cref="Stock Item"/>, the
/// <see cref="Godown"/>, a quantity typed as text, an optional per-unit rate (paisa-exact) and an optional
/// batch/lot label. It mirrors <see cref="VoucherLineViewModel"/> (the accounting Dr/Cr line) but for the
/// separate <see cref="InventoryVoucher"/> aggregate — there is no Dr/Cr side (a stock movement's direction
/// is implied by the voucher type). Parsing/validation is deferred to the parent
/// <see cref="InventoryVoucherEntryViewModel"/>; this class only holds the editable state and raises change
/// notifications so the parent's live totals/Accept-enabled recompute as the user types.
///
/// <para>MVVM boundary: references only the domain, no Avalonia/UI types, so it is headlessly unit-testable.</para>
/// </summary>
public sealed partial class InventoryVoucherLineViewModel : ViewModelBase
{
    private readonly Action _onChanged;

    /// <summary>Which quantity column this line edits (order / movement / counted).</summary>
    public InventoryLineKind Kind { get; }

    /// <summary>The stock items the picker chooses from (shared list, set by the parent).</summary>
    public IReadOnlyList<StockItem> StockItems { get; }

    /// <summary>The godowns the picker chooses from (shared list, set by the parent).</summary>
    public IReadOnlyList<Godown> Godowns { get; }

    [ObservableProperty] private StockItem? _selectedItem;
    [ObservableProperty] private Godown? _selectedGodown;
    [ObservableProperty] private string _quantityText = string.Empty;
    [ObservableProperty] private string _billedQuantityText = string.Empty;
    [ObservableProperty] private string _rateText = string.Empty;
    [ObservableProperty] private string _discountText = string.Empty;
    [ObservableProperty] private string _batchLabel = string.Empty;

    /// <summary>
    /// 🔴 T2-176 (wave 16, track ld) — the AMOUNT of a value-only line. Offered only while
    /// <see cref="AllowsValueOnly"/> (a §34 debit note to a customer in item-invoice mode): the vendor's price-revision
    /// steps name the item, then "Do not specify Quantity and Rate." and "In Amount, enter the additional sale value."
    /// (help.tallysolutions.com/increase-in-sale-value/). Ignored when Quantity or Rate is typed — see
    /// <see cref="IsValueOnlyEntry"/>.
    /// </summary>
    [ObservableProperty] private string _valueOnlyAmountText = string.Empty;

    /// <summary>Set by the parent: true only on an outward §34 debit note in item-invoice mode, the one place a
    /// value-only line is accepted (the domain validator holds the same line, Debit Note only).</summary>
    [ObservableProperty] private bool _allowsValueOnly;

    // --------------------------------------------------------------- price-level auto-fill (slice 5; RQ-30)

    /// <summary>
    /// When the parent auto-fill is writing <see cref="RateText"/> / <see cref="DiscountText"/> it sets this
    /// so the change is NOT recorded as an operator edit — the classic "auto-fill clobbers the manual edit"
    /// trap is avoided by only ever marking the field dirty for a genuine user keystroke.
    /// </summary>
    private bool _suppressDirty;

    /// <summary>
    /// True once the operator has typed into the Rate field themselves (RQ-30). The Price-Level auto-fill
    /// writes a resolved rate ONLY when the line is not user-dirty, so an operator override always sticks
    /// through a later Qty / Price-Level re-resolve. Reset by <see cref="ClearPriceAutoFill"/> when the item
    /// changes (a new item starts a fresh, un-dirtied line).
    /// </summary>
    [ObservableProperty] private bool _isRateUserDirty;

    /// <summary>True once the operator has typed into the Discount field themselves (RQ-30) — same sticky rule.</summary>
    [ObservableProperty] private bool _isDiscountUserDirty;

    /// <summary>
    /// True when this line shows the gated <b>Price Level</b> Discount % column (slice 5; RQ-30). Kept in sync by
    /// the parent <see cref="VoucherEntryViewModel"/>: on only when the company's "Enable multiple Price Levels"
    /// flag is on AND this is a Sales item-invoice line. Off ⇒ the Discount column collapses and the line is
    /// byte-identical to a non-price-level line (ER-13).
    /// </summary>
    [ObservableProperty] private bool _showDiscount;

    /// <summary>T2-11 (v74): this row was re-opened from a line POSTED with a discount, so its Discount % column stays
    /// on screen whatever the company's price-level flag says today. The posted line decides, never the live flag.</summary>
    public bool HoldsPostedDiscount { get; private set; }

    /// <summary>The list rate the writer records beside a discounted rate (v74); <c>null</c> when no discount is in
    /// force, so an undiscounted line posts exactly as it did before v74 (ER-13).</summary>
    public Money? KeyedListRate => ParsedDiscountPercent > 0m && ParsedRate is { } r ? new Money(r) : null;

    /// <summary>The discount % recorded with <see cref="KeyedListRate"/>; both are set or neither is.</summary>
    public decimal? KeyedDiscountPercent => KeyedListRate is null ? null : ParsedDiscountPercent;

    /// <summary>
    /// True when this line shows the separate <b>Billed</b> quantity column alongside the <b>Actual</b>
    /// quantity (Book pp.145–147; Phase 6 slice 4 RQ-22). Kept in sync by the parent
    /// <see cref="VoucherEntryViewModel"/>: on only when the company's "Use separate Actual &amp; Billed Qty"
    /// flag (<see cref="Company.UseSeparateActualBilledQuantity"/>) is on <b>and</b> this is a Sales/Purchase
    /// item-invoice (Movement) line. Off ⇒ the Billed column collapses and <see cref="ParsedBilledQuantity"/>
    /// ≡ <see cref="ParsedActualQuantity"/> (byte-identical to a non-A/B line, ER-13).
    /// </summary>
    [ObservableProperty] private bool _showActualBilled;

    /// <summary>
    /// True only when the batch-allocation sub-screen actually applies to this line (RQ-52 UI leak fix): the
    /// company maintains batch-wise details, the item Maintains-in-Batches, and item + godown + a positive
    /// quantity are all present. Kept in sync by the parent <see cref="InventoryVoucherEntryViewModel"/> on every
    /// change; the "⧉" batch affordance binds its visibility to this so it only shows where it does something.
    /// </summary>
    [ObservableProperty] private bool _wantsBatchAllocation;

    /// <summary>
    /// True when this line should show the read-only <b>landed</b> (effective) rate + value columns (Book
    /// pp.133–141; Phase 6 slice 3 ER-4). Kept in sync by the parent VM: on when the voucher tracks additional
    /// costs (a Purchase item-invoice with a tracked type, or a Stock-Journal transfer with additional-cost
    /// lines). Off ⇒ the Auto landed columns collapse to zero width, so an untracked screen is byte-unchanged.
    /// </summary>
    [ObservableProperty] private bool _showLanded;

    /// <summary>The engine's landed unit rate for this line (read-only display; blank until computed, ER-4).</summary>
    [ObservableProperty] private string _landedRateText = string.Empty;

    /// <summary>The engine's landed value for this line = purchase value + apportioned additional cost (read-only).</summary>
    [ObservableProperty] private string _landedValueText = string.Empty;

    /// <summary>True when this line's kind carries a per-unit Rate column (Order / Movement, not Counted).</summary>
    public bool ShowsRate => Kind is InventoryLineKind.Order or InventoryLineKind.Movement;

    /// <summary>True when this line's kind carries a Batch column (Movement / Counted, not Order).</summary>
    public bool ShowsBatch => Kind is InventoryLineKind.Movement or InventoryLineKind.Counted;

    // --------------------------------------------------------------- W-K1 · tracking data (census 9.8 / 9.7)

    /// <summary>
    /// The <b>Tracking No.</b> on this movement (census 9.8) — the string that links a Receipt Note to its
    /// Purchase bill and a Delivery Note to its Sales bill. Blank ⇒ untracked.
    /// <para>Free text and NOT a picker: a note is routinely keyed BEFORE the bill that will quote its number
    /// exists, so there is nothing to pick from. See <see cref="InventoryAllocation.TrackingNumber"/>.</para>
    /// <para>🔴 <b>It is SEEDED with the voucher's own number, not left blank</b>, on the two base kinds the
    /// vendor attests it for — <c>"Enter a Tracking No. By default, the invoice number appears. You can change
    /// it if required by creating a New Number."</c>
    /// (<c>help.tallysolutions.com/sales-order-tally/</c> and <c>.../purchase-order-tally/</c>). The parent entry
    /// VM owns the seeding and the base-kind scope; see
    /// <c>InventoryVoucherEntryViewModel.SeedTrackingNumberDefaults</c>. Until W44 this comment claimed the
    /// vendor default while the field initialised to <see cref="string.Empty"/> and nothing ever wrote it — the
    /// box opened blank, so every Receipt Note posted untracked and Purchase Bills Pending reported each receipt
    /// as permanently unbilled.</para>
    /// </summary>
    [ObservableProperty] private string _trackingNumber = string.Empty;

    /// <summary>
    /// True once the OPERATOR has written <see cref="TrackingNumber"/> — set by the property's own change hook,
    /// and deliberately NOT by <see cref="SeedTrackingNumberDefault"/>.
    ///
    /// <para>🔴 <b>This is what makes the default a default rather than an overwrite.</b> The seed re-runs on
    /// every <c>Recalculate</c> (so the box follows the voucher number while the operator moves the date), and
    /// without this flag that re-run would reinstate the number over a value the operator had typed — or over one
    /// they had deliberately CLEARED, which is how a note is marked untracked. A cleared box that refills itself
    /// is indistinguishable from a dead control.</para>
    /// </summary>
    public bool TrackingNumberIsOperatorSet { get; private set; }

    /// <summary>Guards <see cref="OnTrackingNumberChanged"/> while the seed — not the operator — is writing.</summary>
    private bool _seedingTrackingNumber;

    // ------------------------------------------------- census 9.8 · the bill-side tracking-number selection

    /// <summary>
    /// The notes this bill line may be raised against, plus the vendor's <b>New Number</b> entry. Owned and
    /// refreshed by the parent <c>VoucherEntryViewModel.RecalculateItemInvoice</c>; EMPTY on the note side,
    /// which is why <see cref="ShowTrackingNumberPicker"/> is false there.
    ///
    /// <para>🔴 <b>WHY THE NOTE SIDE GETS NO PICKER, STATED SO IT IS NOT READ AS AN OVERSIGHT.</b> A Receipt
    /// or Delivery Note is routinely keyed BEFORE the bill that will quote its number exists, so there is
    /// nothing to pick from; the vendor's own rule there is a DEFAULT, not a selection — <i>"Enter a Tracking
    /// No. By default, the invoice number appears"</i> — and that default is already shipped by
    /// <c>InventoryVoucherEntryViewModel.SeedTrackingNumberDefaults</c>. The two sides implement two different
    /// attested behaviours, not one behaviour half-built.</para>
    /// </summary>
    public ObservableCollection<TrackingNumberChoice> TrackingNumberChoices { get; } = new();

    /// <summary>
    /// True when the tracking-number picker is shown — the column is on AND there is something to pick.
    /// <para>The second half matters: a combo box offering nothing but <b>New Number</b> is a control that
    /// cannot do anything, and on the note side the list is always empty.</para>
    /// </summary>
    public bool ShowTrackingNumberPicker => ShowTrackingNumber && TrackingNumberChoices.Count > 0;

    /// <summary>
    /// The picked entry. Setting it to a note writes that note's number into <see cref="TrackingNumber"/>
    /// through the ORDINARY setter, so the write counts as operator-set and the seed can never undo it;
    /// setting it to <b>New Number</b> clears the box for the operator to type.
    /// </summary>
    [ObservableProperty] private TrackingNumberChoice? _selectedTrackingNumberChoice;

    /// <summary>Guards the two-way loop between the picker and the text box.</summary>
    private bool _syncingTrackingChoice;

    partial void OnSelectedTrackingNumberChoiceChanged(TrackingNumberChoice? value)
    {
        if (_syncingTrackingChoice || value is null) return;

        _syncingTrackingChoice = true;
        try
        {
            // Both arms go through the ORDINARY TrackingNumber setter, never through
            // SeedTrackingNumberDefault: a pick is the operator speaking, and must set the operator-set flag
            // so a later Recalculate cannot write the seeded voucher number back over it.
            TrackingNumber = value.Number ?? string.Empty;
        }
        finally { _syncingTrackingChoice = false; }
    }

    /// <summary>
    /// Replaces the picker's option list, preserving the operator's current selection where the number is
    /// still offered. Called by the parent on every recalculation.
    /// </summary>
    /// <param name="choices">The notes still open, in the order the picker should show them. The
    /// <b>New Number</b> entry is appended here rather than by the caller, so it can never be forgotten.</param>
    public void SetTrackingNumberChoices(IReadOnlyList<TrackingNumberChoice> choices)
    {
        ArgumentNullException.ThrowIfNull(choices);

        // 🔴 NO OPEN NOTE ⇒ NO LIST AT ALL, not a list holding "New Number" by itself. The vendor's New Number
        // entry means "key one of your own", and the free-text box beside the picker already does exactly
        // that — so a one-entry picker would be a control whose only option is the control next to it. This
        // is also what keeps ShowTrackingNumberPicker false on the note side and under an F11 toggle-off.
        if (choices.Count == 0)
        {
            if (TrackingNumberChoices.Count == 0) return;
            _syncingTrackingChoice = true;
            try
            {
                TrackingNumberChoices.Clear();
                SelectedTrackingNumberChoice = null;
            }
            finally { _syncingTrackingChoice = false; }
            OnPropertyChanged(nameof(ShowTrackingNumberPicker));
            return;
        }

        // Rebuild only when the offered numbers actually changed. An unconditional Clear()/re-Add on every
        // keystroke would reset SelectedTrackingNumberChoice to null and make the combo box look like it
        // forgot the operator's pick.
        var unchanged = TrackingNumberChoices.Count == choices.Count + 1;
        if (unchanged)
        {
            for (var i = 0; i < choices.Count; i++)
            {
                if (TrackingNumberChoices[i] == choices[i]) continue;
                unchanged = false;
                break;
            }
        }
        if (unchanged) return;

        _syncingTrackingChoice = true;
        try
        {
            TrackingNumberChoices.Clear();
            foreach (var c in choices) TrackingNumberChoices.Add(c);
            TrackingNumberChoices.Add(NewNumberChoice);

            SelectedTrackingNumberChoice = TrackingNumberChoices
                .FirstOrDefault(c => c.Number is { } n
                    && string.Equals(n, TrackingNumber, StringComparison.Ordinal));
        }
        finally { _syncingTrackingChoice = false; }

        OnPropertyChanged(nameof(ShowTrackingNumberPicker));
    }

    /// <summary>The vendor's <b>New Number</b> entry — <i>"Select New Number for the Tracking No."</i></summary>
    public static TrackingNumberChoice NewNumberChoice { get; } = new("New Number", null);

    /// <summary>
    /// Writes the vendor's default into <see cref="TrackingNumber"/> WITHOUT marking it operator-set, and does
    /// nothing at all once <see cref="TrackingNumberIsOperatorSet"/> is true.
    ///
    /// <para><b>Rehydrating a line that CARRIES a tracking number counts as the operator having set it.</b>
    /// <see cref="RehydrateFromAllocation"/> assigns <see cref="TrackingNumber"/> through the ordinary setter, so
    /// re-opening such a voucher marks the flag and the seed can never touch that line.</para>
    ///
    /// <para>🔴 <b>W45 REVIEW CORRECTION — IT DOES <i>NOT</i> HOLD FOR A LINE POSTED WITH A BLANK TRACKING
    /// NUMBER, and an earlier version of this comment claimed it did.</b> The claim was that the parent's
    /// constructor has already seeded the new-entry default into the line, so the rehydrate writes
    /// <see cref="string.Empty"/> over a non-empty string. It does not:
    /// <c>InventoryVoucherEntryViewModel.RehydrateFrom</c> calls <c>Lines.Clear()</c> in every arm and builds
    /// fresh rows, which the altering guard then declines to seed — so the rehydrate writes Empty over Empty, a
    /// no-op this setter's ordinal equality check swallows, and the flag stays <c>false</c> on that line.</para>
    ///
    /// <para><b>That line is nonetheless safe, and the thing keeping it safe is the early return below rather
    /// than the altering guard.</b> Deleting <c>if (TrackingNumberIsOperatorSet) return;</c> reddens nine tests
    /// including one that reads the posted tracking string back off the reloaded book; deleting the altering
    /// guard reddens two, neither of which reads the book. The full measurement, and why the W45 review's
    /// opposite conclusion did not survive it, are recorded on
    /// <c>InventoryVoucherEntryViewModel.SeedTrackingNumberDefaults</c>.</para>
    /// </summary>
    public void SeedTrackingNumberDefault(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (TrackingNumberIsOperatorSet) return;
        if (string.Equals(TrackingNumber, value, StringComparison.Ordinal)) return;

        _seedingTrackingNumber = true;
        try { TrackingNumber = value; }
        finally { _seedingTrackingNumber = false; }
    }

    /// <summary>
    /// The operator-keyed <b>Cost Tracking Number</b> on this movement (census 9.7) — the lot whose cost this
    /// line contributes to, across its purchase-to-sales lifecycle. Blank ⇒ not cost-tracked.
    /// </summary>
    [ObservableProperty] private string _costTrackingNumber = string.Empty;

    /// <summary>
    /// True when the Tracking No. column is shown — the F11 <see cref="Company.UseTrackingNumbers"/> gate, kept
    /// in sync by the parent entry VM. Off ⇒ the column collapses and <see cref="Tracking"/> reads null, so a
    /// company that never turns the feature on posts a byte-identical line (ER-13).
    /// </summary>
    [ObservableProperty] private bool _showTrackingNumber;

    /// <summary>True when the Cost Tracking Number column is shown — the F11
    /// <see cref="Company.EnableCostTracking"/> gate. Same collapse rule as
    /// <see cref="ShowTrackingNumber"/>.</summary>
    [ObservableProperty] private bool _showCostTrackingNumber;

    /// <summary>The trimmed Tracking No., or null when blank or the column is hidden.
    /// <para>🔴 <b>The <see cref="ShowTrackingNumber"/> guard is load-bearing, not decorative.</b> Without it a
    /// value typed while the feature was on would keep posting after the operator turned it off — from a column
    /// no longer on screen. That is the same class of defect as a hidden control that still contributes a value,
    /// and it is why <see cref="Batch"/> carries the identical guard.</para></summary>
    public string? Tracking =>
        ShowTrackingNumber && !string.IsNullOrWhiteSpace(TrackingNumber) ? TrackingNumber.Trim() : null;

    /// <summary>The trimmed Cost Tracking Number, or null when blank or the column is hidden. Same guard and
    /// same reason as <see cref="Tracking"/>.</summary>
    public string? CostTracking =>
        ShowCostTrackingNumber && !string.IsNullOrWhiteSpace(CostTrackingNumber)
            ? CostTrackingNumber.Trim()
            : null;

    partial void OnTrackingNumberChanged(string value)
    {
        // The seed writes through this same setter, so the flag is set only when the writer was NOT the seed.
        if (!_seedingTrackingNumber) TrackingNumberIsOperatorSet = true;

        // Keep the picker pointing at whatever the box now holds, so typing a number by hand selects it and
        // typing over one deselects it. Without this the combo keeps showing a note the line no longer
        // references — a control that lies about the value beside it.
        if (!_syncingTrackingChoice && TrackingNumberChoices.Count > 0)
        {
            _syncingTrackingChoice = true;
            try
            {
                SelectedTrackingNumberChoice = TrackingNumberChoices
                    .FirstOrDefault(c => c.Number is { } n
                        && string.Equals(n, value, StringComparison.Ordinal));
            }
            finally { _syncingTrackingChoice = false; }
        }

        _onChanged();
    }

    partial void OnShowTrackingNumberChanged(bool value)
        => OnPropertyChanged(nameof(ShowTrackingNumberPicker));

    partial void OnCostTrackingNumberChanged(string value) => _onChanged();

    // --------------------------------------------------------------- line unit (WI-10 slice B)

    /// <summary>
    /// Every unit defined in the company (set by the parent; empty when the parent supplies none). The
    /// per-line <see cref="UnitOptions"/> are filtered out of this by the picked item's base unit.
    /// </summary>
    public IReadOnlyList<Unit> AllUnits { get; }

    /// <summary>
    /// The units this line's quantity may legally be stated in: the picked item's own <b>base</b> unit
    /// first, followed by every <b>compound</b> unit that reduces to it (i.e. whose
    /// <see cref="Unit.BaseMeasureUnitId"/> is that base unit) — so an item held in Nos offers "Nos" and
    /// "Doz-Nos", never "Kg-g". Empty until an item is picked. This is precisely the filter the
    /// <see cref="Unit.BaseMeasureUnitId"/> direction fix makes correct.
    /// </summary>
    public ObservableCollection<Unit> UnitOptions { get; } = new();

    /// <summary>
    /// The unit the typed <see cref="QuantityText"/> is stated in. Defaults to the item's base unit, so an
    /// untouched line behaves exactly as it did before line units existed.
    /// </summary>
    [ObservableProperty] private Unit? _selectedUnit;

    /// <summary>
    /// True when this line has a real choice of unit — the item's base unit plus at least one compound unit
    /// reducing to it. With no alternative the picker is hidden and the line is byte-identical to a
    /// pre-line-unit line (ER-13).
    /// </summary>
    public bool ShowUnit => UnitOptions.Count > 1;

    /// <summary>
    /// The unit id to stamp on the posted <see cref="InventoryAllocation"/>, or <c>null</c> when the quantity
    /// is already in the item's base unit. Returning null for the base unit (and whenever the picker is
    /// hidden) keeps an unchanged line's persisted + exported shape byte-identical to before this feature
    /// (ER-13) — and it is the <b>gated-field discipline</b>: a unit is written only when the picker is
    /// actually shown, so a hidden picker can never silently stamp a unit onto the line.
    /// </summary>
    public Guid? UnitId =>
        ShowUnit && SelectedUnit is { } u && SelectedItem is { } item && u.Id != item.BaseUnitId
            ? u.Id
            : null;

    /// <summary>
    /// The typed quantity converted into the stock item's <b>base</b> unit — the quantity the engine
    /// accumulates on hand. "2 Doz-Nos" ⇒ 24 Nos. Equals <see cref="ParsedQuantity"/> whenever the line is in
    /// the base unit.
    /// </summary>
    public decimal ParsedQuantityInBaseUnit =>
        UnitId is not null && SelectedUnit is { } u ? u.QuantityInBaseMeasure(ParsedQuantity) : ParsedQuantity;

    /// <summary>
    /// Rebuilds <see cref="UnitOptions"/> for the currently picked item and re-defaults
    /// <see cref="SelectedUnit"/> when the previous pick no longer applies (a different item's units).
    /// </summary>
    private void RefreshUnitOptions()
    {
        var previous = SelectedUnit;
        UnitOptions.Clear();

        if (SelectedItem is { } item && AllUnits.Count > 0)
        {
            var baseUnit = AllUnits.FirstOrDefault(u => u.Id == item.BaseUnitId);
            if (baseUnit is not null)
            {
                UnitOptions.Add(baseUnit);
                foreach (var u in AllUnits)
                    if (u.IsCompound && u.BaseMeasureUnitId == item.BaseUnitId)
                        UnitOptions.Add(u);
            }
        }

        OnPropertyChanged(nameof(ShowUnit));
        // Keep the operator's pick when it is still legal for the new item; otherwise fall back to the base
        // unit (the first option) so the line always states a unit it can actually be converted from.
        SelectedUnit = previous is not null && UnitOptions.Any(u => u.Id == previous.Id)
            ? UnitOptions.First(u => u.Id == previous.Id)
            : UnitOptions.FirstOrDefault();
    }

    public InventoryVoucherLineViewModel(
        InventoryLineKind kind,
        IReadOnlyList<StockItem> stockItems,
        IReadOnlyList<Godown> godowns,
        Action onChanged,
        IReadOnlyList<Unit>? units = null)
    {
        Kind = kind;
        StockItems = stockItems ?? throw new ArgumentNullException(nameof(stockItems));
        Godowns = godowns ?? throw new ArgumentNullException(nameof(godowns));
        _onChanged = onChanged ?? throw new ArgumentNullException(nameof(onChanged));
        AllUnits = units ?? Array.Empty<Unit>();

        // Default the godown to the Main Location so the common single-godown case needs no picking.
        foreach (var g in godowns)
            if (g.IsMainLocation) { _selectedGodown = g; break; }
    }

    partial void OnSelectedItemChanged(StockItem? value)
    {
        // A new item starts a fresh, un-dirtied line so the Price-Level auto-fill can supply its rate.
        ClearPriceAutoFill();
        // …and a fresh item cannot keep the previous item's batch allocation: a batch number is unique WITHIN an
        // item (RQ-1), so carrying it over would stamp another item's lot onto this one.
        ClearBatchAllocations();
        RefreshUnitOptions();
        _onChanged();
    }

    partial void OnSelectedUnitChanged(Unit? value) => _onChanged();

    partial void OnSelectedGodownChanged(Godown? value)
    {
        // Batch balances are per godown (spec §4.3), so moving the line to another godown invalidates the split.
        ClearBatchAllocations();
        _onChanged();
    }

    partial void OnQuantityTextChanged(string value)
    {
        // The sub-screen guarantees Σ batch qty = the line qty at the moment it was accepted (C-29). Editing the
        // quantity afterwards breaks that, so the stale split is dropped rather than left to post a quantity the
        // operator can no longer see — re-open the sub-screen to re-allocate.
        if (_batchAllocations.Count > 0 && _batchAllocations.Sum(a => a.Quantity) != ParsedQuantity)
            ClearBatchAllocations();
        _onChanged();
    }

    partial void OnBilledQuantityTextChanged(string value) => _onChanged();

    partial void OnValueOnlyAmountTextChanged(string value) => _onChanged();

    partial void OnAllowsValueOnlyChanged(bool value) => OnPropertyChanged(nameof(IsValueOnlyEntry));

    /// <summary>The parsed value-only amount (null when blank, unparsable, not paisa-exact or not &gt; 0).</summary>
    public decimal? ParsedValueOnlyAmount =>
        TryParse(ValueOnlyAmountText, out var a) && a > 0m && new Money(a).IsPaisaExact ? a : null;

    /// <summary>
    /// T2-176 — true when this row IS a value-only line: allowed here, an item named, Quantity, Billed and Rate all
    /// blank, and an amount typed. Typing a quantity or a rate turns it back into an ordinary goods line, so the two
    /// shapes can never be mixed on one row.
    /// </summary>
    public bool IsValueOnlyEntry =>
        AllowsValueOnly
        && string.IsNullOrWhiteSpace(QuantityText)
        && string.IsNullOrWhiteSpace(BilledQuantityText)
        && string.IsNullOrWhiteSpace(RateText)
        && !string.IsNullOrWhiteSpace(ValueOnlyAmountText);

    partial void OnRateTextChanged(string value)
    {
        // Only a genuine operator keystroke marks the line dirty; an auto-fill write is suppressed (RQ-30).
        if (!_suppressDirty) IsRateUserDirty = true;
        _onChanged();
    }

    partial void OnDiscountTextChanged(string value)
    {
        if (!_suppressDirty) IsDiscountUserDirty = true;
        _onChanged();
    }

    partial void OnBatchLabelChanged(string value)
    {
        // Typing over the label the sub-screen wrote is an explicit override: the committed allocation no longer
        // describes what the operator wants, so it is dropped rather than posted behind the new text. Suppressed
        // while the sub-screen is writing the label itself (or it would erase the allocation it just committed).
        if (!_writingBatchLabel && _batchAllocations.Count > 0)
        {
            _batchLabelFromAllocation = false;
            _batchAllocations = Array.Empty<BatchAllocation>();
            OnPropertyChanged(nameof(BatchAllocations));
            OnPropertyChanged(nameof(HasBatchSplit));
        }
        _onChanged();
    }

    /// <summary>
    /// Writes the Price-Level auto-fill values (RQ-30) WITHOUT marking the line dirty. The parent calls this only
    /// for a line that is not operator-dirtied, so an override is never clobbered. Setting
    /// <paramref name="rate"/>/<paramref name="discount"/> to null leaves that field untouched.
    /// </summary>
    public void ApplyPriceAutoFill(string? rate, string? discount)
    {
        _suppressDirty = true;
        try
        {
            if (rate is not null && !IsRateUserDirty) RateText = rate;
            if (discount is not null && !IsDiscountUserDirty) DiscountText = discount;
        }
        finally
        {
            _suppressDirty = false;
        }
    }

    /// <summary>Resets the auto-fill dirty flags (a fresh item line) without touching the typed text.</summary>
    public void ClearPriceAutoFill()
    {
        IsRateUserDirty = false;
        IsDiscountUserDirty = false;
    }

    /// <summary>The parsed quantity (0 when blank/unparsable). This is the <b>Actual</b> (stock) quantity.</summary>
    public decimal ParsedQuantity => TryParse(QuantityText, out var q) ? q : 0m;

    /// <summary>The parsed <b>Actual</b> (stock) quantity — the same value as <see cref="ParsedQuantity"/>,
    /// named to make the Actual/Billed split explicit at the call site (Phase 6 slice 4 RQ-22/RQ-23).</summary>
    public decimal ParsedActualQuantity => ParsedQuantity;

    /// <summary>
    /// The parsed <b>Billed</b> quantity — the quantity the <b>accounts</b> (and GST) are updated with (RQ-23).
    /// When the A/B column is shown (<see cref="ShowActualBilled"/>) and a billed value is typed, it is used;
    /// otherwise it defaults to the <b>Actual</b> quantity, so a feature-off line is byte-identical (ER-13).
    /// </summary>
    public decimal ParsedBilledQuantity =>
        ShowActualBilled && TryParse(BilledQuantityText, out var b) ? b : ParsedActualQuantity;

    /// <summary>The parsed rate (null when blank; 0 or more otherwise).</summary>
    public decimal? ParsedRate =>
        string.IsNullOrWhiteSpace(RateText) ? null : (TryParse(RateText, out var r) ? r : null);

    /// <summary>
    /// The parsed Price-Level discount percent (slice 5; RQ-30/DP-A). Only participates when the gated
    /// <see cref="ShowDiscount"/> column is shown AND a value is typed; otherwise 0, so the value path is
    /// byte-identical to a non-price-level line (<c>value = qty × rate</c>, ER-13).
    /// </summary>
    public decimal ParsedDiscountPercent =>
        ShowDiscount && !string.IsNullOrWhiteSpace(DiscountText) && TryParse(DiscountText, out var d) ? d : 0m;

    /// <summary>
    /// The net per-unit rate after any Price-Level discount (DP-A): <c>rate × (1 − discount/100)</c>, rounded to
    /// the paisa deterministically. When the discount is 0 / the column is hidden this equals the raw rate exactly
    /// (a paisa-exact rate rounds to itself), so the existing <c>value = qty × rate</c> invariant is preserved and
    /// posting/valuation are untouched. Null when no rate is typed.
    /// </summary>
    public Money? EffectiveRate =>
        ParsedRate is { } r
            ? VoucherInventoryLine.NetRate(new Money(r), ParsedDiscountPercent)
            : (Money?)null;

    /// <summary>True when a rate was typed (so the parent must validate it is paisa-exact + ≥ 0).</summary>
    public bool HasRate => ShowsRate && !string.IsNullOrWhiteSpace(RateText);

    /// <summary>The trimmed batch label, or null when blank / not a batch-carrying kind.</summary>
    public string? Batch =>
        ShowsBatch && !string.IsNullOrWhiteSpace(BatchLabel) ? BatchLabel.Trim() : null;

    // --------------------------------------------------------------- batch allocation (G-5; BOOK pp.130–132)

    private IReadOnlyList<BatchAllocation> _batchAllocations = Array.Empty<BatchAllocation>();

    /// <summary>
    /// True while <see cref="BatchLabel"/> was WRITTEN BY the sub-screen rather than typed by the operator. It is
    /// what makes dropping a stale allocation safe: the derived label — which may be the summary "Multi (N)",
    /// not a real batch number — is cleared with it, so a discarded split can never leave "Multi (2)" behind to
    /// be posted as if it were a batch. An operator-typed label is never touched.
    /// </summary>
    private bool _batchLabelFromAllocation;

    /// <summary>Suppresses the "operator retyped the label" reaction while the sub-screen writes it itself.</summary>
    private bool _writingBatchLabel;

    /// <summary>
    /// The batch allocations committed for this line by the batch-allocation sub-screen (G-5; BOOK pp.130–132
    /// <b>[verified-A1]</b>). <b>Empty</b> for every line that never opened the sub-screen — which is every line
    /// on a non-batch item — so such a line posts exactly as it did before this feature existed (ER-13).
    ///
    /// <para>Their quantities are guaranteed by the sub-screen to sum to <see cref="ParsedQuantity"/> (C-29), so
    /// splitting a line across several batches never invents or loses stock.</para>
    /// </summary>
    public IReadOnlyList<BatchAllocation> BatchAllocations => _batchAllocations;

    /// <summary>
    /// True when this line was allocated across MORE THAN ONE batch — the only case in which the posted shape
    /// differs from a pre-slice line (one grid line becomes one posted item line per batch). A single-batch
    /// allocation posts as exactly one line carrying that batch number, identical in shape to a hand-typed label.
    /// </summary>
    public bool HasBatchSplit => _batchAllocations.Count > 1;

    /// <summary>
    /// Writes the sub-screen's committed allocations onto this line and reflects them in the grid's Batch/Lot
    /// cell — one batch shows its number, several show a "Multi (N)" summary (the same convention the stock
    /// screens already use). Passing an empty list clears the allocation back to the free-text label.
    /// </summary>
    public void SetBatchAllocations(IReadOnlyList<BatchAllocation> allocations)
    {
        _batchAllocations = allocations ?? Array.Empty<BatchAllocation>();
        if (_batchAllocations.Count > 0)
        {
            _writingBatchLabel = true;
            try
            {
                BatchLabel = _batchAllocations.Count == 1
                    ? _batchAllocations[0].BatchNumber
                    : $"Multi ({_batchAllocations.Count})";
            }
            finally
            {
                _writingBatchLabel = false;
            }
            _batchLabelFromAllocation = true;
        }
        OnPropertyChanged(nameof(BatchAllocations));
        OnPropertyChanged(nameof(HasBatchSplit));
        _onChanged();
    }

    /// <summary>
    /// Drops any committed batch allocation (a fresh item / godown, or a quantity the split no longer matches),
    /// along with the label the sub-screen derived from it — never a label the operator typed themselves.
    /// </summary>
    public void ClearBatchAllocations()
    {
        if (_batchAllocations.Count == 0) return;
        _batchAllocations = Array.Empty<BatchAllocation>();
        OnPropertyChanged(nameof(BatchAllocations));
        OnPropertyChanged(nameof(HasBatchSplit));
        if (_batchLabelFromAllocation)
        {
            _batchLabelFromAllocation = false;
            BatchLabel = string.Empty;      // raises its own change notification
        }
    }

    /// <summary>
    /// The <b>one</b> definition of this line's extended value (ER-4 — one source per figure), used by the live
    /// totals, by GST/TCS and by the posting so they can never disagree: <c>rate × Billed qty</c>, snapped to the
    /// paisa. <see cref="Money.Zero"/> when no rate is typed.
    ///
    /// <para><b>A batch split deliberately does NOT enter here.</b> Allocating the line across lots decides WHICH
    /// units move, never what they are worth — the goods and the rate are the same either way, so the customer
    /// must be billed the same figure split or unsplit. Valuing a split as Σ (rate × each batch quantity) breaks
    /// that: <see cref="Money.ForexBase"/> snaps every product to the paisa, so N batch rows round N times where
    /// the line rounds once, and Σ-of-rounded ≠ rounded-of-Σ the moment a batch quantity is fractional (1.5 ×
    /// ₹19.75 = ₹29.625 twice ⇒ ₹59.26 against the line's own ₹59.25). Keeping the ONE definition on the Billed
    /// basis also keeps a short-billed line honest (RQ-23): the batch rows always carry the ACTUAL quantity, so
    /// summing them would put the invoice total and the GST/TCS base on the Actual basis.</para>
    ///
    /// <para>The posted rows are held to this figure at the posting boundary — see
    /// <c>VoucherEntryViewModel.TryAppendSplitBatchLines</c>, which refuses a split whose rows cannot foot to it
    /// rather than letting the two diverge.</para>
    /// </summary>
    public Money LineValue =>
        IsValueOnlyEntry
            ? (ParsedValueOnlyAmount is { } amount ? new Money(amount) : Money.Zero)   // T2-176: the amount itself
            : EffectiveRate is { } rate ? Money.ForexBase(rate, ParsedBilledQuantity) : Money.Zero;

    /// <summary>
    /// True once the row has been touched at all (any field). A wholly blank row is ignored by the parent so
    /// the always-present blank trailing row never blocks Accept.
    /// </summary>
    public bool IsBlank =>
        SelectedItem is null
        && string.IsNullOrWhiteSpace(QuantityText)
        && string.IsNullOrWhiteSpace(BilledQuantityText)
        && string.IsNullOrWhiteSpace(RateText)
        && string.IsNullOrWhiteSpace(DiscountText)
        && string.IsNullOrWhiteSpace(BatchLabel)
        && string.IsNullOrWhiteSpace(ValueOnlyAmountText)   // T2-176: an amount alone touches the row
        // W-K1 (census 9.8 / 9.7): a row where the operator has typed ONLY a tracking number is touched, not
        // blank. Omitting these two would let the parent silently discard that row — the operator would type a
        // reference, tab on, and find it gone, with no error to explain why.
        // 🔴 W45 REVIEW: it must be the OPERATOR's tracking number that makes the row touched, never the seeded
        // vendor default. SeedTrackingNumberDefault stamps every row in the grid with the voucher's own number
        // (census 9.8), so testing the string alone made a wholly untouched extra row non-blank — the parent then
        // counted it as half-filled and refused the WHOLE voucher ("Every entered line needs a stock item, a
        // godown and a positive quantity"), on exactly the two kinds the default ships for. Proved by
        // ReviewW45TrackingSeedTests.Tracking_on_an_untouched_extra_line_blocks_accept.
        && (!TrackingNumberIsOperatorSet || string.IsNullOrWhiteSpace(TrackingNumber))
        && string.IsNullOrWhiteSpace(CostTrackingNumber);

    /// <summary>
    /// True when the row is fully and validly specified for its kind: an item + a godown picked, and a
    /// quantity that parses within precision and satisfies the kind's sign rule (Order/Movement need &gt; 0,
    /// a Counted line allows ≥ 0). A typed rate must be paisa-exact + ≥ 0. This is the parent's Accept gate.
    /// </summary>
    public bool IsComplete
    {
        get
        {
            if (SelectedItem is null || SelectedGodown is null) return false;
            // T2-176: a value-only row is complete on its item, its godown and a positive paisa-exact amount.
            if (IsValueOnlyEntry) return ParsedValueOnlyAmount is not null;
            if (!TryParse(QuantityText, out var qty)) return false;
            if (!Quantities.IsWithinPrecision(qty)) return false;
            if (Kind == InventoryLineKind.Counted ? qty < 0m : qty <= 0m) return false;

            // Billed quantity (only when the A/B column is shown, RQ-22): when typed it must parse, be ≥ 0 and
            // 6-dp exact (no upper bound vs Actual — RQ-25); when blank it defaults to Actual, so no extra rule.
            if (ShowActualBilled && !string.IsNullOrWhiteSpace(BilledQuantityText))
            {
                if (!TryParse(BilledQuantityText, out var billed)) return false;
                if (billed < 0m) return false;
                if (!Quantities.IsWithinPrecision(billed)) return false;
            }

            if (HasRate)
            {
                if (ParsedRate is not { } r) return false;
                if (r < 0m) return false;
                if (!new Money(r).IsPaisaExact) return false;
            }

            // Price-Level discount (only when the gated column is shown): a typed value must parse and be in
            // [0, 100). Blank/hidden ⇒ no rule, so a non-price-level line is byte-identical (ER-13).
            if (ShowDiscount && !string.IsNullOrWhiteSpace(DiscountText))
            {
                if (!TryParse(DiscountText, out var disc)) return false;
                if (disc < 0m || disc >= 100m) return false;
            }
            return true;
        }
    }

    // =============================================================== Phase 10.11 S5e — the rehydration INVERSE

    /// <summary>
    /// <b>The inverse of the item-line writer</b> - the <c>new VoucherInventoryLine(...)</c> call in
    /// <c>VoucherEntryViewModel.AcceptItemInvoice</c> and <c>PosBillingViewModel.Accept</c>: re-keys this blank row
    /// from a POSTED <see cref="VoucherInventoryLine"/> so that re-running the writer reproduces it exactly.
    /// Returns <c>null</c> on success, or a <b>named refusal</b> when the posted line carries something this row
    /// cannot express today.
    ///
    /// <para>&#x1F534; <b>REHYDRATION IS FLAT - one grid row per POSTED line, and a batch split is NEVER
    /// reconstructed.</b> A line allocated across N batches posts N item rows
    /// (<c>VoucherEntryViewModel.TryAppendSplitBatchLines</c>), so N posted rows fit two keyed states: one split
    /// row, or N separate rows. They are not, however, two different VOUCHERS: the guard at that posting boundary
    /// refuses any split whose per-batch values do not foot to the line value, and forces Billed = Actual on it, so
    /// every split that actually posts is <b>value-identical</b> to the N-separate-rows keying. Rehydrating flat is
    /// therefore a true inverse of the POSTED shape; the only thing lost is the operator's knowledge that the
    /// sub-screen was used, and no figure depends on it.</para>
    ///
    /// <para>&#x1F534; <b>A discounted line re-opens on the terms RECORDED on it (T2-11, v74)</b>:
    /// <see cref="VoucherInventoryLine.ListRate"/> in Rate and its discount in Discount %. A line with no recorded
    /// terms opens at its POSTED rate with a blank discount. That covers a line posted before v74, whose list rate
    /// was never stored: it is not guessed at, and no live flag is read. Either way Rate and Discount are marked as
    /// the operator's own, so the price-list auto-fill cannot write a discount over a rate that already has one.</para>
    /// </summary>
    /// <param name="forDuplicate">True when the row pre-fills a NEW voucher copied from the posted one (Alt+2).</param>
    public string? RehydrateFrom(VoucherInventoryLine posted, bool forDuplicate = false)
    {
        ArgumentNullException.ThrowIfNull(posted);

        var item = StockItems.FirstOrDefault(i => i.Id == posted.StockItemId);
        if (item is null)
            return "one of its item lines moves a stock item that is no longer in this company, so the entry "
                 + "screen cannot show it.";

        var godown = Godowns.FirstOrDefault(g => g.Id == posted.GodownId);
        if (godown is null)
            return $"the location one of its '{item.Name}' lines moved through is no longer in this company, so "
                 + "the entry screen cannot show it.";

        // Assigning the item is what rebuilds UnitOptions (and clears the price auto-fill dirt), so it comes first -
        // exactly as VoucherLineViewModel.RehydrateFrom assigns the ledger before filling the panels it opens.
        SelectedItem = item;
        SelectedGodown = godown;

        if (RehydrateUnit(posted, item) is { } unitRefusal) return unitRefusal;

        // T2-176 (wave 16, track ld): a VALUE-ONLY posted line re-keys as the Amount alone — Quantity and Rate stay
        // blank, as they were keyed. The row only reads as value-only where it is allowed, which the parent sets
        // from the note's §34 nature; anywhere else it is refused by name rather than re-keyed as "0 @ amount".
        if (posted.IsValueOnly)
        {
            ValueOnlyAmountText = ExactDecimalText(posted.Rate.Amount);
            if (!IsValueOnlyEntry || LineValue != posted.Value)
                return $"the '{item.Name}' line is a value-only price revision (no quantity, no rate), which this "
                     + "screen can re-key only on a section 34 debit note to a customer.";
            CostTrackingNumber = posted.CostTrackingNumber ?? string.Empty;   // IV-497
            if (CostTracking != posted.CostTrackingNumber || posted.BatchLabel is not null || posted.TrackingNumber is not null)
                return $"the value-only '{item.Name}' line carries a batch, tracking or cost tracking number this screen "
                     + "does not show on a price revision, so re-accepting would drop it.";
            return null;
        }

        QuantityText = ExactDecimalText(posted.Quantity);

        // Billed is written ONLY when it differs from Actual: with the A/B columns off, ParsedBilledQuantity is
        // DEFINED as Actual, so leaving the field blank is what keeps a feature-off line byte-identical (ER-13).
        if (posted.BilledQuantity != posted.Quantity)
        {
            if (!ShowActualBilled)
                return $"'{item.Name}' was billed {posted.BilledQuantity} against an actual {posted.Quantity}, "
                     + "and the separate Actual/Billed quantity columns are switched off on this company - so the "
                     + "screen would re-bill the actual quantity and move the invoice value.";
            BilledQuantityText = ExactDecimalText(posted.BilledQuantity);
        }

        if (posted.ListRate is { } list && posted.DiscountPercent is { } percent)
        {
            HoldsPostedDiscount = true;
            ShowDiscount = true;
            RateText = ExactDecimalText(list.Amount);
            DiscountText = ExactDecimalText(percent);
        }
        else
        {
            RateText = ExactDecimalText(posted.Rate.Amount);
            DiscountText = string.Empty;
        }
        // Set explicitly: writing "" over "" raises no change, so a blank discount would otherwise read as un-keyed and
        // the auto-fill would discount an already-discounted rate a second time.
        IsRateUserDirty = true;
        IsDiscountUserDirty = true;
        BatchLabel = posted.BatchLabel ?? string.Empty;

        // T2-203 (wave 17, track ma): the writer posts both tracking data, so the inverse re-keys both. A duplicate
        // takes the lot but never the Tracking No. - the goods that number names are already billed by the original.
        if (!forDuplicate) TrackingNumber = posted.TrackingNumber ?? string.Empty;
        CostTrackingNumber = posted.CostTrackingNumber ?? string.Empty;

        // &#x1F534; THE WHOLE POINT OF AN INVERSE: what the writer will rebuild must be what was posted. Each figure
        // is compared against the value this row now REBUILDS (not against the text it holds), so a lossy render, a
        // hidden gate or a live discount column is caught HERE rather than at the store or, worse, nowhere.
        //
        // &#x1F534; MUTATION RESULT, RECORDED RATHER THAN CLAIMED. Deleting the RATE comparison alone reddens
        // NOTHING on today's inputs, and that is not a gap in the tests - it is what the guard being a BACKSTOP
        // means. Every reachable input satisfies it by construction: VoucherInventoryLine's own constructor
        // refuses a rate that is not paisa-exact and terms that do not produce the rate, and ExactDecimalText is
        // lossless. It is kept because the door may be widened again, and because it DOES fire on a
        // perturbed rate: injecting a nonce into RateText above reddens 13 tests in the alteration suite, and with
        // this comparison removed the same nonce reddens the byte-identical export comparisons instead - i.e. the
        // defect escapes the screen and is caught only at the end of the round trip.
        if (ParsedQuantity != posted.Quantity)
            return $"the actual quantity on '{item.Name}' cannot be re-keyed exactly ({posted.Quantity} was "
                 + $"posted, the screen rebuilds {ParsedQuantity}).";
        if (ParsedBilledQuantity != posted.BilledQuantity)
            return $"the billed quantity on '{item.Name}' cannot be re-keyed exactly ({posted.BilledQuantity} was "
                 + $"posted, the screen rebuilds {ParsedBilledQuantity}).";
        if (EffectiveRate is not { } rebuiltRate || rebuiltRate.Amount != posted.Rate.Amount)
            return $"the rate on '{item.Name}' cannot be re-keyed exactly ({posted.Rate.Amount} was posted, the "
                 + $"screen rebuilds {RebuiltRateText()}).";
        if (Batch != posted.BatchLabel)
            return $"the batch on '{item.Name}' cannot be re-keyed exactly ('{posted.BatchLabel}' was posted, the "
                 + $"screen rebuilds '{Batch}').";
        if (UnitId != posted.UnitId)
            return $"the unit on '{item.Name}' cannot be re-keyed exactly, so its quantity and rate would be "
                 + "restated in a different unit from the one they were posted in.";

        // T2-203: a hidden column reads null (see Tracking / CostTracking), so a posted number behind one would be
        // blanked on accept. Refused by name. A duplicate is a new document and simply goes without it.
        if (forDuplicate) return null;
        if (Tracking != posted.TrackingNumber)
            return $"'{item.Name}' was posted with Tracking No. '{posted.TrackingNumber}', which this screen does not "
                 + "show, so re-accepting would break its link to the note it bills. If tracking numbers are "
                 + "switched off on this company, switch them on (F11) and alter it again.";
        if (CostTracking != posted.CostTrackingNumber)
            return $"'{item.Name}' was posted with Cost Tracking No. '{posted.CostTrackingNumber}', which this screen "
                 + "does not show, so re-accepting would take the line out of that lot in Item Cost Analysis. If "
                 + "cost tracking is switched off on this company, switch it on (F11) and alter it again.";

        return null;
    }

    private string RebuiltRateText() =>
        EffectiveRate is { } r ? r.Amount.ToString(CultureInfo.InvariantCulture) : "nothing";

    /// <summary>
    /// Re-keys <see cref="SelectedUnit"/> from the posted line. A posted <c>null</c> unit means "the item's own
    /// base unit", which <see cref="RefreshUnitOptions"/> has already selected and which <see cref="UnitId"/>
    /// renders back as <c>null</c> - so nothing is written for it. A posted unit the item no longer offers (its
    /// compound unit deleted or repointed) is refused by name: silently falling back to the base unit would
    /// restate a "2 Doz @ 10" line as "2 Nos @ 10".
    /// </summary>
    private string? RehydrateUnit(VoucherInventoryLine posted, StockItem item)
    {
        if (posted.UnitId is not { } unitId) return null;

        var unit = UnitOptions.FirstOrDefault(u => u.Id == unitId);
        if (unit is null || !ShowUnit)
            return $"one of its '{item.Name}' lines states its quantity and rate in a unit this item no longer "
                 + "offers, so the screen cannot re-key it without restating the line in another unit.";

        SelectedUnit = unit;
        return null;
    }

    // ===================================================== PURE-STOCK rehydration (census 4.9–4.16, 9.2)

    /// <summary>
    /// 🔴 <b>The inverse of <c>InventoryVoucherEntryViewModel.BuildMovementNote</c> / <c>BuildStockJournal</c> for
    /// ONE posted <see cref="InventoryAllocation"/></b> — re-keys the line onto this row, or returns a NAMED
    /// sentence saying why the posted shape cannot be re-keyed.
    ///
    /// <para><b>The round-trip backstop is the whole point and is the same discipline
    /// <see cref="RehydrateFrom(VoucherInventoryLine)"/> follows</b>: every figure is compared against the value
    /// this row now REBUILDS (<see cref="ParsedQuantity"/>, <see cref="Batch"/>, <see cref="UnitId"/>,
    /// <see cref="Tracking"/>, <see cref="CostTracking"/>) rather than against the text it holds. A hidden column
    /// that would silently drop a posted value is therefore caught HERE, at the door, instead of moving stock.
    /// 🔴 That is not theoretical on this family: <see cref="Batch"/>, <see cref="Tracking"/> and
    /// <see cref="CostTracking"/> each return <c>null</c> when their column is switched off, so a voucher posted
    /// with batch tracking on and re-opened after it was switched off would rebuild WITHOUT the batch and move
    /// the stock to the unbatched bucket.</para>
    ///
    /// <para><see cref="InventoryAllocation.Direction"/> is deliberately NOT rehydrated: it is not a keyed field
    /// on this screen. The direction of a movement-note line is derived from the voucher's base type and the
    /// grid it sits in (source ⇒ Outward, destination ⇒ Inward), so the writer restamps exactly what was posted.
    /// <c>InventoryVoucherEntryViewModel.RehydrateFrom</c> asserts that, per line, before it opens.</para>
    /// </summary>
    public string? RehydrateFromAllocation(InventoryAllocation posted)
    {
        ArgumentNullException.ThrowIfNull(posted);

        if (SeedItemAndGodown(posted.StockItemId, posted.GodownId) is { } refusal) return refusal;
        var item = SelectedItem!;

        if (RehydrateUnitId(posted.UnitId, item) is { } unitRefusal) return unitRefusal;

        QuantityText = ExactDecimalText(posted.Quantity);
        RateText = posted.Rate is { } rate ? ExactDecimalText(rate.Amount) : string.Empty;
        BatchLabel = posted.BatchLabel ?? string.Empty;
        TrackingNumber = posted.TrackingNumber ?? string.Empty;
        CostTrackingNumber = posted.CostTrackingNumber ?? string.Empty;

        if (ParsedQuantity != posted.Quantity)
            return $"the quantity on '{item.Name}' cannot be re-keyed exactly ({posted.Quantity} was posted, the "
                 + $"screen rebuilds {ParsedQuantity}).";

        var rebuiltRate = HasRate && ParsedRate is { } r ? new Money(r) : (Money?)null;
        if (rebuiltRate?.Amount != posted.Rate?.Amount)
            return $"the rate on '{item.Name}' cannot be re-keyed exactly ({Describe(posted.Rate?.Amount)} was "
                 + $"posted, the screen rebuilds {Describe(rebuiltRate?.Amount)}).";

        if (Batch != posted.BatchLabel)
            return $"the batch on '{item.Name}' cannot be re-keyed exactly ('{posted.BatchLabel}' was posted, the "
                 + $"screen rebuilds '{Batch}') — batch details are switched off on this company, so re-saving "
                 + "would move the stock out of its batch.";

        if (Tracking != posted.TrackingNumber)
            return $"the Tracking No. on '{item.Name}' cannot be re-keyed ('{posted.TrackingNumber}' was posted, "
                 + $"the screen rebuilds '{Tracking}') — the tracking-number column is switched off on this "
                 + "company, so re-saving would break the link to its bill.";

        if (CostTracking != posted.CostTrackingNumber)
            return $"the Cost Tracking Number on '{item.Name}' cannot be re-keyed ("
                 + $"'{posted.CostTrackingNumber}' was posted, the screen rebuilds '{CostTracking}') — cost "
                 + "tracking is switched off on this company, so re-saving would detach the lot.";

        if (UnitId != posted.UnitId)
            return $"the unit on '{item.Name}' cannot be re-keyed exactly, so its quantity and rate would be "
                 + "restated in a different unit from the one they were posted in.";

        return null;
    }

    /// <summary>The inverse of <c>InventoryVoucherEntryViewModel.BuildOrder</c> for one posted
    /// <see cref="OrderLine"/>. An order line carries no batch, unit or tracking data, so the backstop is the
    /// quantity and the rate.</summary>
    public string? RehydrateFromOrderLine(OrderLine posted)
    {
        ArgumentNullException.ThrowIfNull(posted);

        if (SeedItemAndGodown(posted.StockItemId, posted.GodownId) is { } refusal) return refusal;
        var item = SelectedItem!;

        QuantityText = ExactDecimalText(posted.Quantity);
        RateText = posted.Rate is { } rate ? ExactDecimalText(rate.Amount) : string.Empty;

        if (ParsedQuantity != posted.Quantity)
            return $"the ordered quantity on '{item.Name}' cannot be re-keyed exactly ({posted.Quantity} was "
                 + $"posted, the screen rebuilds {ParsedQuantity}).";

        var rebuiltRate = HasRate && ParsedRate is { } r ? new Money(r) : (Money?)null;
        if (rebuiltRate?.Amount != posted.Rate?.Amount)
            return $"the rate on '{item.Name}' cannot be re-keyed exactly ({Describe(posted.Rate?.Amount)} was "
                 + $"posted, the screen rebuilds {Describe(rebuiltRate?.Amount)}).";

        return null;
    }

    /// <summary>The inverse of <c>InventoryVoucherEntryViewModel.BuildPhysical</c> for one posted
    /// <see cref="PhysicalStockLine"/>. 🔴 A physical count carries NO rate — the register deliberately leaves the
    /// rate and value cells empty because a count is not a movement — so nothing writes
    /// <see cref="RateText"/> here.</summary>
    public string? RehydrateFromPhysicalLine(PhysicalStockLine posted)
    {
        ArgumentNullException.ThrowIfNull(posted);

        if (SeedItemAndGodown(posted.StockItemId, posted.GodownId) is { } refusal) return refusal;
        var item = SelectedItem!;

        QuantityText = ExactDecimalText(posted.CountedQuantity);
        BatchLabel = posted.BatchLabel ?? string.Empty;

        if (ParsedQuantity != posted.CountedQuantity)
            return $"the counted quantity on '{item.Name}' cannot be re-keyed exactly "
                 + $"({posted.CountedQuantity} was posted, the screen rebuilds {ParsedQuantity}).";

        if (Batch != posted.BatchLabel)
            return $"the batch on '{item.Name}' cannot be re-keyed exactly ('{posted.BatchLabel}' was posted, the "
                 + $"screen rebuilds '{Batch}') — batch details are switched off on this company, so re-saving "
                 + "the count would move the stock out of its batch.";

        return null;
    }

    /// <summary>
    /// Resolves and assigns the item and godown a posted pure-stock line names, or refuses by name. Assigning the
    /// ITEM comes first because that is what rebuilds <see cref="UnitOptions"/>, exactly as
    /// <see cref="RehydrateFrom(VoucherInventoryLine)"/> orders it.
    /// </summary>
    private string? SeedItemAndGodown(Guid stockItemId, Guid godownId)
    {
        var item = StockItems.FirstOrDefault(i => i.Id == stockItemId);
        if (item is null)
            return "one of its lines moves a stock item that is no longer in this company, so the entry screen "
                 + "cannot show it.";

        var godown = Godowns.FirstOrDefault(g => g.Id == godownId);
        if (godown is null)
            return $"the location one of its '{item.Name}' lines moved through is no longer in this company, so "
                 + "the entry screen cannot show it.";

        SelectedItem = item;
        SelectedGodown = godown;
        return null;
    }

    /// <summary>
    /// <see cref="RehydrateUnit"/> for a bare posted unit id — the pure-stock lines carry a <c>Guid?</c> rather
    /// than a <c>VoucherInventoryLine</c>. Same rule and same refusal: a posted unit the item no longer offers is
    /// refused by name, because falling back to the base unit would restate "2 Doz @ 10" as "2 Nos @ 10".
    /// </summary>
    private string? RehydrateUnitId(Guid? postedUnitId, StockItem item)
    {
        if (postedUnitId is not { } unitId) return null;

        var unit = UnitOptions.FirstOrDefault(u => u.Id == unitId);
        if (unit is null || !ShowUnit)
            return $"one of its '{item.Name}' lines states its quantity and rate in a unit this item no longer "
                 + "offers, so the screen cannot re-key it without restating the line in another unit.";

        SelectedUnit = unit;
        return null;
    }

    private static string Describe(decimal? amount) =>
        amount is { } a ? a.ToString(CultureInfo.InvariantCulture) : "no rate";

    /// <summary>
    /// Renders <paramref name="value"/> so that parsing it back yields the SAME decimal - the same lossless-render
    /// discipline <c>VoucherLineViewModel.ExactDecimalText</c> follows on the plain grid, and for the same reason:
    /// a tidy fixed-places format silently truncates, and a truncated quantity or rate moves money.
    /// </summary>
    private static string ExactDecimalText(decimal value) => value.ToString(CultureInfo.InvariantCulture);

    private static bool TryParse(string? text, out decimal value)
        => decimal.TryParse(
            (text ?? string.Empty).Trim(),
            NumberStyles.AllowDecimalPoint | NumberStyles.AllowThousands | NumberStyles.AllowLeadingSign,
            CultureInfo.InvariantCulture,
            out value);
}
