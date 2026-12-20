using System;
using CommunityToolkit.Mvvm.ComponentModel;
using Apex.Ledger;
using Apex.Desktop.Services;

namespace Apex.Desktop.ViewModels;

/// <summary>A report line the arrows can stop on (T2-195). <see cref="IsSelected"/> is set by the report's view model as
/// the highlight moves, and a row template with no selection of its own paints it.</summary>
public abstract partial class HighlightableRow : ObservableObject
{
    [ObservableProperty] private bool _isSelected;
}

/// <summary>
/// A single presentation row for the report grids. Carries a particulars label,
/// an optional secondary label (group), and up to two amount columns (debit/credit or a single
/// amount). <see cref="IsTotal"/> and <see cref="IsHeader"/> drive bold/underlined styling.
/// <see cref="IsTwoColumn"/> tells the grid which value cell(s) to show — Debit+Credit for a
/// two-column (Trial Balance) row, or the single Amount cell otherwise — so the Credit and Amount
/// cells (which share the same grid column) never render on top of each other.
/// </summary>
public sealed class ReportRow : HighlightableRow
{
    public string Particulars { get; init; } = string.Empty;
    public string Secondary { get; init; } = string.Empty;
    public string Debit { get; init; } = string.Empty;
    public string Credit { get; init; } = string.Empty;
    public string Amount { get; init; } = string.Empty;
    public bool IsTotal { get; init; }
    public bool IsHeader { get; init; }

    /// <summary>
    /// Left-indent (pixels) for a hierarchical particulars label — 0 for a flat row, deeper for a
    /// nested one (e.g. a child cost centre under its parent in the Cost Centre Break-up). Bound via the
    /// account tree's <c>IndentToThicknessConverter</c> so nesting reads visually.
    /// </summary>
    public double Indent { get; init; }

    /// <summary>
    /// True for a Dr/Cr row (Debit + Credit cells shown); false for a single-amount row
    /// (only the Amount cell shown). Drives per-cell visibility so the Credit and Amount cells,
    /// which occupy the same grid column, are mutually exclusive.
    /// </summary>
    public bool IsTwoColumn { get; init; }

    // ---------------------------------------------------------------- inventory-report columns (slice 3.4b)
    // The accounting reports (TB/BS/P&L/Day Book) use Particulars/Secondary/Debit/Credit/Amount above. The
    // inventory reports need wider, per-report column sets (e.g. Stock Summary = Item | Closing Qty | Rate |
    // Value; a register = Date | No. | Party | Item | Godown | Qty | Rate | Value | Batch). Rather than a
    // second row model, these generic string cells carry each inventory report's columns, projected by the
    // ReportsViewModel Build* methods and rendered by the per-ReportKind inventory DataTemplates in the view.

    /// <summary>Inventory column 1 (e.g. Godown / Date / Item, per report).</summary>
    public string Col1 { get; init; } = string.Empty;

    /// <summary>Inventory column 2.</summary>
    public string Col2 { get; init; } = string.Empty;

    /// <summary>Inventory column 3.</summary>
    public string Col3 { get; init; } = string.Empty;

    /// <summary>Inventory column 4.</summary>
    public string Col4 { get; init; } = string.Empty;

    /// <summary>Inventory column 5.</summary>
    public string Col5 { get; init; } = string.Empty;

    /// <summary>Inventory column 6.</summary>
    public string Col6 { get; init; } = string.Empty;

    /// <summary>Inventory column 7.</summary>
    public string Col7 { get; init; } = string.Empty;

    /// <summary>Inventory column 8.</summary>
    public string Col8 { get; init; } = string.Empty;

    /// <summary>Inventory column 9. Added for the GSTR-1 Table-12 <b>Cess</b> cell, which the eight columns above
    /// had no room for — the HSN row occupied all of them, so the statutory cess column could not be shown at all
    /// (see <c>Gstr1HsnRow.Cess</c>).</summary>
    public string Col9 { get; init; } = string.Empty;

    /// <summary>The cells after the four fixed ones on the Memorandum Register's Columnar view (census 4.17, wave 17
    /// md): the switched-on details, then the account columns. Their number is the operator's choice, so they cannot be
    /// <c>Col5..Col9</c>. Empty on every other report.</summary>
    public System.Collections.Generic.IReadOnlyList<PayrollMatrixCellVm> MemoCells { get; init; }
        = Array.Empty<PayrollMatrixCellVm>();

    /// <summary>
    /// True for a past-expiry batch row (Batch Age Analysis, RQ-8): the row is flagged <b>distinctly</b> (a red
    /// foreground) so an already-expired batch reads apart from a merely near-expiry one. False on every other
    /// row, so all existing reports render unchanged.
    /// </summary>
    public bool IsExpired { get; init; }

    /// <summary>
    /// True on a report row whose voucher has been CANCELLED (Phase 10.11 S3). Drives the muted foreground via
    /// <c>CancelledRowToBrushConverter</c> so a cancelled entry reads as present-but-void: it keeps its place and
    /// its number in the Day Book, and contributes nothing to any figure.
    ///
    /// <para><b>🔴 UNVERIFIED-BY-DESIGN — this presentation is OURS, and the corpus is silent.</b> The source
    /// corpus states only that Alt+X cancels a voucher; it describes no visual treatment at all, and returns zero
    /// hits for struck / strike-through. Greying is our choice, taken because it is the reading that cannot be
    /// mistaken for a live row, and it is recorded as ours rather than asserted as fidelity (R7).</para>
    ///
    /// <para>False on every other row and every other report, so nothing outside the Day Book changes.</para>
    /// </summary>
    public bool IsCancelled { get; init; }

    /// <summary>
    /// The stock item this row drills to (Stock Summary → Stock Item Movement). Non-null only on a
    /// selectable Stock-Summary item row; null for headers, totals and other reports. Drives whether
    /// Enter/double-click drills in.
    /// </summary>
    public Guid? DrillStockItemId { get; init; }

    /// <summary>
    /// The raw "Order to be Placed" quantity (Reorder Status, RQ-37) carried alongside the formatted
    /// <see cref="Col7"/> cell so Ctrl+F9 can pre-fill a Purchase Order for this row. 0 on every other report.
    /// </summary>
    public decimal ReorderOrderQuantity { get; init; }

    /// <summary>
    /// The ledger this row drills to (RQ-7 universal drill-down): Enter on a Trial-Balance / Balance-Sheet /
    /// Profit-&amp;-Loss ledger row opens that ledger's vouchers (a <c>LedgerBook</c>) for the report period.
    /// <see cref="Guid.Empty"/> on synthetic/total/heading rows (folded Net Profit, derived Stock-in-Hand,
    /// section headers) so Enter is a safe no-op there. Mirrors the engine row's <c>LedgerId</c>.
    /// </summary>
    public Guid DrillLedgerId { get; init; }

    /// <summary>
    /// The voucher this row drills to (RQ-7): Enter on a Day Book row — or on a ledger-vouchers row inside a
    /// drilled <c>LedgerBook</c> column — opens that voucher's read-only detail. <see cref="Guid.Empty"/> on
    /// header/total/no-voucher rows. Mirrors the engine row's <c>VoucherId</c>.
    /// </summary>
    public Guid DrillVoucherId { get; init; }

    /// <summary>
    /// The <b>pure-stock</b> voucher this row drills to (census rows 4.9–4.16): Enter on a Day Book row that
    /// stands for a Stock Journal, Physical Stock, Delivery/Receipt Note, Sales/Purchase Order or Rejection
    /// opens that voucher's read-only detail. <see cref="Guid.Empty"/> on every accounting row and on every
    /// header/total row. Mirrors the engine row's <c>VoucherId</c> when <c>DayBookRow.IsInventory</c> is set.
    ///
    /// <para>🔴 <b>ITS OWN SLOT RATHER THAN A FLAG BESIDE <see cref="DrillVoucherId"/>, AND THE REASON IS THE
    /// SAME ONE <see cref="DrillChequeBookId"/> STATES TWENTY LINES BELOW — with one addition that makes it
    /// stronger here.</b> Six existing routes read <see cref="DrillVoucherId"/> and hand it straight to
    /// <c>Company.FindVoucher</c>: the Enter drill, Alt+X cancel, Alt+D delete, Alt+2 duplicate, Alt+I insert
    /// and the Alt+A seed-date lookup. A pure-stock id placed in that slot resolves to <c>null</c> in every one
    /// of them, so each would become a SILENT no-op on an inventory row — a dead key with no message, which is
    /// exactly the defect class this project has filed three times. Kept apart, those six routes are provably
    /// unchanged (they see <see cref="Guid.Empty"/> and take the branch they already took for a header row), and
    /// each inventory-capable route opts in by name. Duplicate, Insert and Add are NOT wired to it in this slice
    /// and therefore stay honestly unavailable rather than half-working.</para>
    /// </summary>
    public Guid DrillInventoryVoucherId { get; init; }

    /// <summary>
    /// The accounting group this row drills to (W2-12, census 11.7): Enter on a Group-Summary sub-group row
    /// opens that sub-group's own Group Summary. <see cref="Guid.Empty"/> on every other row and every other
    /// report.
    /// </summary>
    public Guid DrillGroupId { get; init; }

    /// <summary>
    /// Census 11.9 / 11.13 (wave 16, track lc) — the party ledger of the OUTSTANDING BILL this row stands for, set
    /// together with <see cref="BillReference"/> on a bill row of Overdue Receivables / Payables and Ledger
    /// Outstandings. Enter on such a row shows / hides the bill's transaction details IN PLACE (vendor,
    /// help.tallysolutions.com/manage-receivables-outstanding-tally/, by content, last updated 2026-11-23: <i>"Select
    /// any outstanding line and press Enter to show/hide the transaction details."</i>). <see cref="Guid.Empty"/> on
    /// every other row and report.
    /// </summary>
    public Guid BillLedgerId { get; init; }

    /// <summary>The bill reference paired with <see cref="BillLedgerId"/>; empty on every other row.</summary>
    public string BillReference { get; init; } = string.Empty;

    /// <summary>True when this row stands for an outstanding bill whose transaction details Enter shows / hides.</summary>
    public bool IsBillLine => BillLedgerId != Guid.Empty;

    /// <summary>
    /// Census 11.9 / 11.13 (wave 16, track lc) — true on a TRANSACTION-DETAIL row shown under an expanded bill. Its
    /// <see cref="DrillVoucherId"/> is the voucher behind the allocation, and Enter on it opens that voucher in
    /// ALTERATION (vendor, same page: <i>"Press Enter on the transaction details to view the voucher in alteration
    /// mode."</i>).
    /// </summary>
    public bool IsBillTransaction { get; init; }

    /// <summary>
    /// The month this row drills into (W2-12, census 11.6 / T1-32): Enter on a register month row opens that
    /// month's voucher-wise listing, and on a Ledger-Monthly-Summary month row opens that month's ledger
    /// vouchers. <c>null</c> on every other row — a month-less row never produces a windowed drill.
    /// </summary>
    public Apex.Ledger.Reports.PeriodRange? DrillPeriod { get; init; }

    /// <summary>
    /// The cheque book this row drills into (census 8.5): Enter on a Cheque Register summary row opens that
    /// book's leaf-by-leaf detail — the vendor's "View More Details in Cheque Register"
    /// (<c>help.tallysolutions.com/cheque-register/</c>). <see cref="Guid.Empty"/> on every other row and report.
    ///
    /// <para>It is its own key rather than a reuse of <see cref="DrillGroupId"/>: two different drills sharing
    /// one Guid slot means the drill handler has to guess which one a row meant from the report kind, and the
    /// first report that carries both would silently take the wrong branch.</para>
    /// </summary>
    public Guid DrillChequeBookId { get; init; }

    /// <summary>
    /// True when this row can be drilled into by any of the drill keys (a stock item, a ledger, a voucher, a
    /// group, a month, or a cheque book). Section headers, totals and computed/synthetic rows carry no drill key,
    /// so Enter is a safe no-op on them (it never calls the engine with <see cref="Guid.Empty"/>).
    /// </summary>
    public bool CanDrill => DrillStockItemId is not null
        || DrillLedgerId != Guid.Empty
        || DrillVoucherId != Guid.Empty
        || DrillInventoryVoucherId != Guid.Empty
        || DrillGroupId != Guid.Empty
        || DrillChequeBookId != Guid.Empty
        || DrillPeriod is not null
        || BillLedgerId != Guid.Empty;

    /// <summary>Alias of <see cref="CanDrill"/> for the RQ-7 accounting-report grid (Enter guard).</summary>
    public bool IsDrillable => CanDrill;

    public static ReportRow Line(string particulars, Money amount, string secondary = "")
        => new() { Particulars = particulars, Secondary = secondary, Amount = IndianFormat.Amount(amount) };

    public static ReportRow DrCrLine(string particulars, Money debit, Money credit, string secondary = "")
        => new()
        {
            Particulars = particulars,
            Secondary = secondary,
            Debit = IndianFormat.Amount(debit),
            Credit = IndianFormat.Amount(credit),
            IsTwoColumn = true,
        };

    public static ReportRow Total(string particulars, Money amount)
        => new() { Particulars = particulars, Amount = IndianFormat.AmountAlways(amount), IsTotal = true };

    public static ReportRow DrCrTotal(string particulars, Money debit, Money credit)
        => new()
        {
            Particulars = particulars,
            Debit = IndianFormat.AmountAlways(debit),
            Credit = IndianFormat.AmountAlways(credit),
            IsTotal = true,
            IsTwoColumn = true,
        };
}
