using System;
using System.Collections.ObjectModel;
using System.Globalization;
using Apex.Ledger;
using Apex.Ledger.Reports;
using Apex.Desktop.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Apex.Desktop.ViewModels;

/// <summary>
/// The Alt+F12 report Sort/Filter panel (RQ-3), hosted as its own cascading Miller-column page column to the
/// right of the report it views — never a stacked overlay, mirroring the F12 <see cref="ReportConfigViewModel"/>.
/// It edits a pending <see cref="ReportSortFilter"/> VIEW and, on <see cref="Apply"/>, pushes it into the live
/// <see cref="ReportsViewModel"/> which re-projects the same report through the engine. The view is a pure
/// row-level lens: sort re-orders the row-bearing sections, filter hides out-of-range/name-mismatched rows,
/// and neither recomputes a figure nor touches the report's Grand Total (which stays computed over the full,
/// unfiltered set). Clearing resets to <see cref="ReportSortFilter.None"/>.
///
/// <para>Amounts are entered as rupees (integers or decimals) and parsed to integer-paisa <see cref="Money"/>
/// via <see cref="Money.FromRupees(decimal)"/>; a blank bound means "unbounded" (null). A non-blank but
/// unparseable amount is rejected with a validation status — the panel never falsely claims it applied.
/// The panel opens seeded from the report's current view, so opening → applying with no edits is a no-op that
/// preserves the default output exactly.</para>
/// </summary>
public sealed partial class ReportSortFilterViewModel : ViewModelBase
{
    private readonly ReportsViewModel _report;

    /// <summary>The column title / heading for the sort-filter panel.</summary>
    public string Title => IsBillRange ? "Range Filter — Alt+F12" : "Sort & Filter — Alt+F12";

    /// <summary>The report this panel views (its title, for the heading line).</summary>
    public string ReportTitle => _report.Title;

    /// <summary>True when the current report kind actually honours the sort/filter view (else the panel is inert).</summary>
    public bool SupportsSortFilter => _report.SupportsSortFilter;

    /// <summary>
    /// The inverse of <see cref="SupportsSortFilter"/>, in positive sense so the panel can bind a banner's
    /// <c>IsVisible</c> to it without a converter.
    ///
    /// <para>🔴 <b>THIS PROPERTY EXISTS BECAUSE THE PANEL USED TO CLAIM SUCCESS ON REPORTS IT CANNOT TOUCH.</b>
    /// <see cref="SupportsSortFilter"/> shipped on this class and was never bound anywhere in
    /// <c>MainWindow.axaml</c>, so Alt+F12 rendered its full control set on every report kind and
    /// <see cref="Apply"/> answered "Applied — view updated" unconditionally. An operator on Bills Receivable
    /// could type a name filter, apply it, be told it worked, and see the report unchanged — which is worse
    /// than the feature being absent, because the operator now believes the list in front of them is filtered.
    /// The banner says so, and <see cref="Apply"/> below refuses instead of lying.</para>
    /// </summary>
    public bool CannotSortOrFilter => !SupportsSortFilter && !IsBillRange;

    // ---- Census 11.9 (wave 17, track mb; IV-512): the RANGE FILTER of the outstandings views ----

    /// <summary>
    /// True on the six outstandings views, where Alt+F12 is the vendor's <b>Range</b>: <i>"Press Alt+F12 (Range): to use
    /// the Range Filter option to search the specific Vouchers"</i> (TallyPrime, help.tallysolutions.com/
    /// outstandings-tally/, by content 2026-12-20). The panel then offers the bill fields the vendor's Tally.ERP 9 page
    /// names — Date, Original Amount, Pending Amount, Ledger, Reference number — instead of sort and name.
    /// </summary>
    public bool IsBillRange => _report.SupportsOutstandingsOptions;

    /// <summary>The sort-and-filter section is shown everywhere else.</summary>
    public bool IsSortFilterMode => !IsBillRange;

    /// <summary>True when Apply can act at all (the gate on the Apply button).</summary>
    public bool CanApply => SupportsSortFilter || IsBillRange;

    /// <summary>True where the rows are bills, so date, original amount and reference can be tested.</summary>
    public bool ShowBillFields => IsBillRange && _report.ListsOutstandingBills;

    /// <summary>True where more than one party can be listed.</summary>
    public bool ShowLedgerField => IsBillRange && _report.RangeCanNameLedger;

    [ObservableProperty] private string _dateFromText = string.Empty;
    [ObservableProperty] private string _dateToText = string.Empty;
    [ObservableProperty] private string _originalMinText = string.Empty;
    [ObservableProperty] private string _originalMaxText = string.Empty;
    [ObservableProperty] private string _pendingMinText = string.Empty;
    [ObservableProperty] private string _pendingMaxText = string.Empty;
    [ObservableProperty] private string _ledgerContains = string.Empty;
    [ObservableProperty] private string _referenceContains = string.Empty;

    private void SeedBillRange(BillRangeFilter r)
    {
        DateFromText = r.DateFrom is { } from ? ApexDate.Format(from) : string.Empty;
        DateToText = r.DateTo is { } to ? ApexDate.Format(to) : string.Empty;
        OriginalMinText = Text(r.OriginalMin);
        OriginalMaxText = Text(r.OriginalMax);
        PendingMinText = Text(r.PendingMin);
        PendingMaxText = Text(r.PendingMax);
        LedgerContains = r.LedgerContains ?? string.Empty;
        ReferenceContains = r.ReferenceContains ?? string.Empty;

        static string Text(decimal? v) => v is { } x ? x.ToString("0.##", CultureInfo.InvariantCulture) : string.Empty;
    }

    /// <summary>Validates every bound before anything is set; a refused value leaves the report as it was.</summary>
    private void ApplyBillRange()
    {
        if (!Date(DateFromText, out var dateFrom) || !Date(DateToText, out var dateTo)) return;
        if (dateFrom is { } f && dateTo is { } t && f > t)
        {
            Status = "Invalid range: the From date must be on/before the To date.";
            return;
        }
        if (!Bounds("Original", OriginalMinText, OriginalMaxText, out var originalMin, out var originalMax)) return;
        if (!Bounds("Pending", PendingMinText, PendingMaxText, out var pendingMin, out var pendingMax)) return;

        var range = new BillRangeFilter
        {
            DateFrom = dateFrom,
            DateTo = dateTo,
            OriginalMin = originalMin,
            OriginalMax = originalMax,
            PendingMin = pendingMin,
            PendingMax = pendingMax,
            LedgerContains = string.IsNullOrWhiteSpace(LedgerContains) ? null : LedgerContains.Trim(),
            ReferenceContains = string.IsNullOrWhiteSpace(ReferenceContains) ? null : ReferenceContains.Trim(),
        };
        _report.SetBillRange(range);
        Status = range.IsEmpty ? "Cleared — showing every row." : "Applied — view updated.";

        bool Date(string text, out DateOnly? value)
        {
            value = null;
            if (string.IsNullOrWhiteSpace(text)) return true;
            if (!ApexDate.TryParse(text, out var d))
            {
                Status = ApexDate.ErrorFor(text);
                return false;
            }
            value = d;
            return true;
        }

        bool Bounds(string name, string minText, string maxText, out decimal? min, out decimal? max)
        {
            max = null;
            min = null;
            if (!TryParseRupees(minText, out var lo) || !TryParseRupees(maxText, out var hi))
            {
                Status = $"Unrecognized {name} amount. Enter rupees (e.g. 1000 or 1000.50), or leave it blank.";
                return false;
            }
            if (lo is { } l && hi is { } h && l.Amount > h.Amount)
            {
                Status = $"Invalid range: the {name} minimum must be less than or equal to the maximum.";
                return false;
            }
            min = lo?.Amount;
            max = hi?.Amount;
            return true;
        }
    }

    /// <summary>The banner text shown when this report cannot be sorted or filtered.</summary>
    public string CannotSortOrFilterNote =>
        "Sort & filter does not act on this report — its rows are not a sortable list. "
      + "Use F2 / Alt+F2 to change the period, or Ctrl+E to export and sort there.";

    // ---- sort ----

    /// <summary>The sort-key options offered by the panel (None / Name / Amount).</summary>
    public ObservableCollection<SortKeyOption> SortKeys { get; } = new();

    /// <summary>The chosen sort key (defaults to <see cref="ReportSortKey.None"/> = source order).</summary>
    [ObservableProperty] private SortKeyOption? _selectedSortKey;

    /// <summary>Ascending when true (the default), descending when false. Ignored when the key is None.</summary>
    [ObservableProperty] private bool _ascending = true;

    // ---- value/range + name filter ----

    /// <summary>The minimum amount (rupees) as text; blank = no lower bound.</summary>
    [ObservableProperty] private string _minText = string.Empty;

    /// <summary>The maximum amount (rupees) as text; blank = no upper bound.</summary>
    [ObservableProperty] private string _maxText = string.Empty;

    /// <summary>Keep only rows whose name contains this substring (case-insensitive); blank = no name filter.</summary>
    [ObservableProperty] private string _nameContains = string.Empty;

    /// <summary>A short status line shown after applying / clearing (feedback that the view re-ran).</summary>
    [ObservableProperty] private string _status = string.Empty;

    public ReportSortFilterViewModel(ReportsViewModel report)
    {
        _report = report ?? throw new ArgumentNullException(nameof(report));

        foreach (var key in new[] { ReportSortKey.None, ReportSortKey.Name, ReportSortKey.Amount })
            SortKeys.Add(new SortKeyOption(key));

        SeedFromReport();
    }

    /// <summary>Seeds every field from the report's current view (so a no-op apply changes nothing).</summary>
    private void SeedFromReport()
    {
        var v = _report.SortFilter;

        foreach (var opt in SortKeys)
            if (opt.Key == v.SortKey)
            {
                SelectedSortKey = opt;
                break;
            }

        Ascending = v.Ascending;
        MinText = v.Min is { } lo ? FmtRupees(lo) : string.Empty;
        MaxText = v.Max is { } hi ? FmtRupees(hi) : string.Empty;
        NameContains = v.NameContains ?? string.Empty;

        if (IsBillRange) SeedBillRange(_report.BillRange);
    }

    /// <summary>
    /// Applies the panel's sort/filter to the live report and re-projects it (RQ-3). Amount bounds are
    /// validated FIRST: a non-blank but unparseable Min/Max, or an inverted [Min &gt; Max] range, is rejected
    /// with a clear status and the report's view is left untouched (no false "applied"). A blank bound is a
    /// null (unbounded) bound. On success the composed <see cref="ReportSortFilter"/> is pushed to the report.
    /// </summary>
    public void Apply()
    {
        if (IsBillRange)
        {
            ApplyBillRange();
            return;
        }

        // 🔴 REFUSE BEFORE PARSING, NOT AFTER APPLYING. On a report kind the view does not act on, every line
        // below runs, ApplySortFilter passes the rows through unchanged, and the operator is told "Applied —
        // view updated". Saying nothing happened is the whole fix; see CannotSortOrFilter.
        if (!SupportsSortFilter)
        {
            Status = CannotSortOrFilterNote;
            return;
        }

        if (!TryParseRupees(MinText, out var min))
        {
            Status = "Unrecognized minimum amount. Enter rupees (e.g. 1000 or 1000.50), or leave it blank.";
            return;
        }
        if (!TryParseRupees(MaxText, out var max))
        {
            Status = "Unrecognized maximum amount. Enter rupees (e.g. 5000 or 5000.75), or leave it blank.";
            return;
        }
        if (min is { } lo && max is { } hi && lo.Amount > hi.Amount)
        {
            Status = "Invalid range: minimum must be less than or equal to maximum.";
            return;
        }

        var key = SelectedSortKey?.Key ?? ReportSortKey.None;
        var name = string.IsNullOrWhiteSpace(NameContains) ? null : NameContains.Trim();

        var view = ReportSortFilter.None
            .WithSort(key, Ascending)
            .WithRange(min, max)
            .WithNameContains(name);

        _report.ApplySortFilter(view);
        Status = view.IsIdentity ? "Cleared — showing all rows in source order." : "Applied — view updated.";
    }

    /// <summary>Clears the panel back to the identity view (no sort, no filter) and re-projects the report.</summary>
    public void Clear()
    {
        if (IsBillRange)
        {
            SeedBillRange(BillRangeFilter.None);
            ApplyBillRange();
            return;
        }

        SelectedSortKey = FindKey(ReportSortKey.None);
        Ascending = true;
        MinText = string.Empty;
        MaxText = string.Empty;
        NameContains = string.Empty;

        _report.ClearSortFilter();
        Status = "Cleared — showing all rows in source order.";
    }

    private SortKeyOption? FindKey(ReportSortKey key)
    {
        foreach (var opt in SortKeys)
            if (opt.Key == key) return opt;
        return null;
    }

    // Money.Amount is the rupee value as an exact decimal (paisa-exact, ≤ 2 dp), not integer paisa; a bound
    // therefore round-trips as plain rupees text.
    private static string FmtRupees(Money m) =>
        m.Amount.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>
    /// Parses a rupees amount to integer-paisa <see cref="Money"/>. A blank/whitespace value is a valid
    /// "unbounded" bound (returns <c>true</c> with <paramref name="value"/> null). A non-blank but
    /// unparseable or negative value returns <c>false</c> (rejected — magnitudes are non-negative).
    /// </summary>
    private static bool TryParseRupees(string? text, out Money? value)
    {
        value = null;
        var t = (text ?? string.Empty).Trim();
        if (t.Length == 0) return true; // blank = unbounded

        if (!decimal.TryParse(t, NumberStyles.Number, CultureInfo.InvariantCulture, out var rupees))
            return false;
        if (rupees < 0m) return false; // magnitude bounds are non-negative

        value = Money.FromRupees(rupees);
        return true;
    }
}

/// <summary>One sort-key option for the Alt+F12 panel combo (label + engine key).</summary>
public sealed class SortKeyOption
{
    public ReportSortKey Key { get; }
    public string Display { get; }

    public SortKeyOption(ReportSortKey key)
    {
        Key = key;
        Display = key switch
        {
            ReportSortKey.None => "None (source order)",
            ReportSortKey.Name => "Name (alphabetical)",
            ReportSortKey.Amount => "Amount (magnitude)",
            _ => key.ToString(),
        };
    }
}
