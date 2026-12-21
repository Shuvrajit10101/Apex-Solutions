using System;
using System.Collections.ObjectModel;
using System.Globalization;
using Apex.Ledger.Reports;
using CommunityToolkit.Mvvm.ComponentModel;
using Apex.Desktop.Services;

namespace Apex.Desktop.ViewModels;

/// <summary>
/// The F12 report Configuration panel (RQ-1 / RQ-2 / RQ-6), hosted as its own cascading Miller-column
/// page column to the right of the report it configures — never a stacked overlay. It edits the display
/// options of the live <see cref="ReportsViewModel"/> and, on <see cref="Apply"/>, pushes them back so the
/// projection re-runs through the engine's <see cref="ReportOptions"/> (figures stay engine-computed and
/// are never mutated here).
///
/// <para>It carries the RQ-1 period/as-of fields (F2 sets the as-of; Alt+F2 sets the window), the RQ-2
/// detailed↔summary flag, and the RQ-6 hide-zero / percentages / closing-stock-basis flags, so the whole
/// report-parameter surface is keyboard-editable in one column. Dates use the app-wide <c>dd-MMM-yyyy</c>
/// text convention (a <see cref="Avalonia.Controls.TextBox"/> bound to a string), parsed on
/// <see cref="Apply"/>; an unparseable date leaves that value unchanged. The panel opens seeded from the
/// report's current state, so opening → applying with no edits is a no-op that preserves the default
/// behaviour exactly.</para>
/// </summary>
public sealed partial class ReportConfigViewModel : ViewModelBase
{

    private readonly ReportsViewModel _report;

    /// <summary>The column title / heading for the config panel.</summary>
    public string Title => "Configure — F12";

    /// <summary>The report this panel configures (its title, for the heading line).</summary>
    public string ReportTitle => _report.Title;

    // ---- RQ-1: period / as-of ----

    /// <summary>The as-of date (F2), as <c>dd-MMM-yyyy</c> text; applied on <see cref="Apply"/>.</summary>
    [ObservableProperty] private string _asOfText = string.Empty;

    /// <summary>Whether an explicit reporting window is used (Alt+F2). When false, books-begin → as-of.</summary>
    [ObservableProperty] private bool _usePeriod;

    /// <summary>The window start as <c>dd-MMM-yyyy</c> text (only applied when <see cref="UsePeriod"/>).</summary>
    [ObservableProperty] private string _periodFromText = string.Empty;

    /// <summary>The window end as <c>dd-MMM-yyyy</c> text (only applied when <see cref="UsePeriod"/>).</summary>
    [ObservableProperty] private string _periodToText = string.Empty;

    // ---- RQ-2: detailed / summary ----

    /// <summary>Detailed (ledger/item-level) vs summary (group roll-up). Ignored on reports that do not roll up.</summary>
    [ObservableProperty] private bool _detailed;

    /// <summary>True when the configured report supports the detailed↔summary toggle (TB / BS / P&amp;L / Stock Summary).</summary>
    public bool SupportsDetailToggle => _report.SupportsDetailToggle;

    /// <summary>True when AT LEAST ONE of the three RQ-6 display knobs acts on this report — the gate on the
    /// "Display" section HEADING only. See <see cref="ReportsViewModel.SupportsDisplayOptions"/> for why an inert
    /// knob that answers "Applied — view updated" is a defect and not a tidiness point.</summary>
    public bool SupportsDisplayOptions => _report.SupportsDisplayOptions;

    /// <summary>True when F12's <b>Hide zero balances</b> acts on this report. Each knob is gated on its OWN
    /// predicate: an earlier pass gated all three on one flag, which both showed them on ~80 kinds that ignore
    /// them and HID hide-zero on the Attendance Sheet, which honours it.</summary>
    public bool SupportsHideZeroBalances => _report.SupportsHideZeroBalances;

    /// <summary>True when F12's <b>Show percentages</b> acts on this report.</summary>
    public bool SupportsPercentages => _report.SupportsPercentages;

    /// <summary>True when F12's <b>closing-stock basis</b> acts on this report (Balance Sheet / P&amp;L only).</summary>
    public bool SupportsClosingStockBasis => _report.SupportsClosingStockBasis;

    /// <summary>
    /// True when F12's <b>Show narration</b> acts on this report — the Day Book and its three Ctrl+J exception
    /// registers (census 11.4 gap (a)). Vendor, verbatim, opened by content on 2026-10-09
    /// (<c>help.tallysolutions.com/tally-prime/accounting-financial-reports/day-book-tally/</c>): <i>"If you want
    /// to view more details of the transactions such as narration and cost centre, press <b>F12</b> (Configure)
    /// and enable the configurations as required."</i>
    /// <para>Its OWN predicate, like the three knobs above it and for the reason recorded there: one shared flag
    /// both showed knobs on ~80 kinds that ignore them and HID a knob on a report that honours it.</para>
    /// </summary>
    public bool SupportsNarration => _report.SupportsNarration;

    /// <summary>
    /// True when F12's <b>Show Vertical Profit &amp; Loss</b> acts on this report (the Profit &amp; Loss A/c with no
    /// comparative column open). Census 11.2, IV-330. Vendor, help.tallysolutions.com/profit-and-loss-statement-tally/:
    /// <i>"If your business prefers the vertical format, then you can set the option Show Vertical Profit &amp; Loss
    /// to Yes."</i>
    /// </summary>
    public bool SupportsVerticalProfitAndLoss => _report.SupportsVerticalProfitAndLoss;

    /// <summary>
    /// True when F12's <b>Show with Gross Profit</b> acts: the P&amp;L with no comparative column AND the panel's own
    /// <i>Show Vertical Profit &amp; Loss</i> box clear. Census 11.2, IV-360. Vendor,
    /// help.tallysolutions.com/profit-and-loss-statement-tally/: <i>"This option is available only in the horizontal
    /// form of the Profit &amp; Loss A/c."</i> Keyed on the panel's box, so ticking Vertical hides it at once.
    /// </summary>
    public bool SupportsShowWithGrossProfit => _report.SupportsVerticalProfitAndLoss && !ShowVerticalProfitAndLoss;

    // ---- Census 11.13 / 11.9 (wave 17, track mb, T2-206; IV-508): the values of the outstandings views ----

    /// <summary>
    /// True on the six outstandings views. Vendor (TallyPrime, help.tallysolutions.com/manage-receivables-outstanding-tally/,
    /// last updated 2026-12-16, by content 2026-12-20): <i>"Press F12 (Configure) to set the values you want to
    /// view."</i> The values and their captions are from the vendor's Tally.ERP 9 page (docs/te9rel61/Reports/
    /// MIS_Reports/display_receivables.htm); the TallyPrime page does not list them.
    /// </summary>
    public bool SupportsOutstandingsOptions => _report.SupportsOutstandingsOptions;

    /// <summary>True when the view lists bills. Group Outstandings ledger-wise lists whole ledgers, so there the
    /// per-bill values are hidden rather than offered and ignored.</summary>
    public bool ShowBillValues => _report.ListsOutstandingBills;

    /// <summary>The line shown in place of the per-bill values on the ledger-wise level.</summary>
    public bool ShowBillValuesHint => SupportsOutstandingsOptions && !ShowBillValues;

    /// <summary>Wave 18 nb (census 11.9, <c>T2-216</c> (5)): the note under <i>Include Post-Dated Transactions</i> when
    /// post-dated vouchers are already inside the view's figures at its date, so the option has nothing to list
    /// (<see cref="ReportsViewModel.PostDatedAsOfNote"/>). Null otherwise.</summary>
    public string? PostDatedNote => _report.PostDatedAsOfNote;

    /// <summary>True while <see cref="PostDatedNote"/> has something to say.</summary>
    public bool HasPostDatedNote => PostDatedNote is not null;

    /// <summary>True where <i>Range of Bills to show</i> acts (the Overdue reports are overdue-only already).</summary>
    public bool ShowRangeOfBills => _report.SupportsRangeOfBills;

    [ObservableProperty] private bool _includePostDated;
    [ObservableProperty] private bool _showForeignExchange;
    [ObservableProperty] private bool _showOpeningAmount;
    [ObservableProperty] private bool _showDueOn;
    [ObservableProperty] private bool _showOverdueDays;
    [ObservableProperty] private bool _showQuantityInfo;
    [ObservableProperty] private bool _showBillNarrations;

    /// <summary>"Range of Bills to show": Pending Bills or Overdue Bills — the state Ctrl+B Type of Bills also sets.</summary>
    public ObservableCollection<ConfigChoice<TypeOfBills>> RangeOfBillsOptions { get; } = new();
    [ObservableProperty] private ConfigChoice<TypeOfBills>? _selectedRangeOfBills;

    /// <summary>"Appearance of Names", in the four styles Tally.ERP 9 lists (IV-509).</summary>
    public ObservableCollection<ConfigChoice<LedgerNameStyle>> NameStyleOptions { get; } = new();
    [ObservableProperty] private ConfigChoice<LedgerNameStyle>? _selectedNameStyle;

    /// <summary>"Sorting Method", part of the Tally.ERP 9 list (IV-509); the two by date need bills to sort.</summary>
    public ObservableCollection<ConfigChoice<BillSorting>> SortingOptions { get; } = new();
    [ObservableProperty] private ConfigChoice<BillSorting>? _selectedSorting;

    private void SeedOutstandingsOptions()
    {
        if (!SupportsOutstandingsOptions) return;
        var c = _report.BillConfiguration;
        IncludePostDated = c.IncludePostDated;
        ShowForeignExchange = c.ShowForeignExchange;
        ShowOpeningAmount = c.ShowOpeningAmount;
        ShowDueOn = c.ShowDueOn;
        ShowOverdueDays = c.ShowOverdueDays;
        ShowQuantityInfo = c.ShowQuantityInfo;
        ShowBillNarrations = c.ShowNarrations;

        RangeOfBillsOptions.Add(new(TypeOfBills.AllBills, "Pending Bills"));
        RangeOfBillsOptions.Add(new(TypeOfBills.OverdueBills, "Overdue Bills"));
        SelectedRangeOfBills = Choose(RangeOfBillsOptions, _report.TypeOfBills);

        NameStyleOptions.Add(new(LedgerNameStyle.NameOnly, "Name Only"));
        NameStyleOptions.Add(new(LedgerNameStyle.AliasOnly, "Alias Only"));
        NameStyleOptions.Add(new(LedgerNameStyle.NameAndAlias, "Name (Alias)"));
        NameStyleOptions.Add(new(LedgerNameStyle.AliasAndName, "Alias (Name)"));
        SelectedNameStyle = Choose(NameStyleOptions, c.NameStyle);

        SortingOptions.Add(new(BillSorting.Default, "Default"));
        SortingOptions.Add(new(BillSorting.AlphabeticalIncreasing, "Alphabetical (Increasing)"));
        SortingOptions.Add(new(BillSorting.AlphabeticalDecreasing, "Alphabetical (Decreasing)"));
        SortingOptions.Add(new(BillSorting.AmountIncreasing, "Amount (Increasing)"));
        SortingOptions.Add(new(BillSorting.AmountDecreasing, "Amount (Decreasing)"));
        if (ShowBillValues)
        {
            SortingOptions.Add(new(BillSorting.BillDate, "Bill Date"));
            SortingOptions.Add(new(BillSorting.DueDate, "Due Date"));
        }
        SelectedSorting = Choose(SortingOptions, c.Sorting);

        static ConfigChoice<T>? Choose<T>(ObservableCollection<ConfigChoice<T>> options, T value)
        {
            foreach (var o in options)
                if (System.Collections.Generic.EqualityComparer<T>.Default.Equals(o.Value, value)) return o;
            return options[0];
        }
    }

    private void ApplyOutstandingsOptions() => _report.SetBillConfiguration(
        new OutstandingsConfiguration
        {
            IncludePostDated = IncludePostDated,
            ShowForeignExchange = ShowForeignExchange,
            ShowOpeningAmount = ShowOpeningAmount,
            ShowDueOn = ShowDueOn,
            ShowOverdueDays = ShowOverdueDays,
            ShowQuantityInfo = ShowQuantityInfo,
            ShowNarrations = ShowBillNarrations,
            NameStyle = SelectedNameStyle?.Value ?? LedgerNameStyle.NameOnly,
            Sorting = SelectedSorting?.Value ?? BillSorting.Default,
        },
        SelectedRangeOfBills?.Value ?? TypeOfBills.AllBills);

    // ---- RQ-6: F12 display config ----

    /// <summary>Hide rows whose balance is exactly zero.</summary>
    [ObservableProperty] private bool _hideZeroBalances;

    /// <summary>Show each row's percentage of its section/column total.</summary>
    [ObservableProperty] private bool _showPercentages;

    /// <summary>Show each voucher's narration beside its party (Day-Book family only — see <see cref="SupportsNarration"/>).</summary>
    [ObservableProperty] private bool _showNarration;

    /// <summary>Show the Profit &amp; Loss A/c in its vertical form (default No: the horizontal form).</summary>
    [ObservableProperty] private bool _showVerticalProfitAndLoss;

    /// <summary>Split the horizontal P&amp;L at the Gross Profit line (default No).</summary>
    [ObservableProperty] private bool _showWithGrossProfit;

    partial void OnShowVerticalProfitAndLossChanged(bool value) => OnPropertyChanged(nameof(SupportsShowWithGrossProfit));

    /// <summary>The closing-stock valuation basis passed through to the P&amp;L / Balance-Sheet build.</summary>
    [ObservableProperty] private ClosingStockOption? _selectedClosingStock;

    /// <summary>The closing-stock basis options offered by the panel.</summary>
    public ObservableCollection<ClosingStockOption> ClosingStockOptions { get; } = new();

    /// <summary>A short status line shown after applying (feedback that the projection re-ran).</summary>
    [ObservableProperty] private string _status = string.Empty;

    public ReportConfigViewModel(ReportsViewModel report)
    {
        _report = report ?? throw new ArgumentNullException(nameof(report));

        foreach (var mode in new[] { ClosingStockMode.AsPostedLedger, ClosingStockMode.InventoryDerived })
            ClosingStockOptions.Add(new ClosingStockOption(mode));

        SeedFromReport();
    }

    /// <summary>Seeds every field from the report's current state (so a no-op apply changes nothing).</summary>
    private void SeedFromReport()
    {
        AsOfText = Fmt(_report.AsOf);

        if (_report.Period is { } p)
        {
            UsePeriod = true;
            PeriodFromText = Fmt(p.From);
            PeriodToText = Fmt(p.To);
        }
        else
        {
            UsePeriod = false;
            PeriodFromText = Fmt(_report.AsOf);
            PeriodToText = Fmt(_report.AsOf);
        }

        Detailed = _report.Detailed;
        HideZeroBalances = _report.HideZeroBalances;
        ShowPercentages = _report.ShowPercentages;
        ShowNarration = _report.ShowNarration;
        ShowVerticalProfitAndLoss = _report.ShowVerticalProfitAndLoss;
        ShowWithGrossProfit = _report.ShowWithGrossProfit;

        foreach (var opt in ClosingStockOptions)
            if (opt.Mode == _report.ClosingStock)
            {
                SelectedClosingStock = opt;
                break;
            }

        SeedOutstandingsOptions();
    }

    /// <summary>
    /// Applies the panel's settings to the live report and re-runs its projection through the engine
    /// (RQ-1/2/6). The period/as-of choice is set first (it clears/sets the window), then the display
    /// flags in one <see cref="ReportsViewModel.ApplyConfiguration"/> call. The figures stay engine-computed
    /// and are never mutated here. Unparseable dates leave that value unchanged.
    /// </summary>
    public void Apply()
    {
        // Wave 17 (mb): the re-projections below collapse every open bill, so the open ones are noted first and
        // reopened last — otherwise a detail value (quantity, narration) would apply to rows nobody can see.
        var openBills = _report.CaptureOpenBills();

        // RQ-1 (Defect D): validate the period/as-of FIRST and refuse to claim success on a rejected window.
        // An unparseable date or an inverted window (From > To, which SetPeriod silently ignores) must NOT
        // report "Applied" — that falsely tells the user the report recomputed against their dates. Validate
        // before mutating anything and surface a clear error, leaving the report's period untouched.
        if (UsePeriod)
        {
            if (!TryParse(PeriodFromText, out var from))
            {
                Status = ApexDate.ErrorFor(PeriodFromText);
                return;
            }
            if (!TryParse(PeriodToText, out var to))
            {
                Status = ApexDate.ErrorFor(PeriodToText);
                return;
            }
            if (from > to)
            {
                Status = "Invalid period: From must be on/before To.";
                return;
            }
            _report.SetPeriod(from, to);
        }
        else
        {
            if (!TryParse(AsOfText, out var asOf))
            {
                Status = ApexDate.ErrorFor(AsOfText);
                return;
            }
            _report.SetAsOf(asOf);
        }

        // RQ-2: align detailed/summary with the panel (only meaningful where the report rolls up).
        if (SupportsDetailToggle && _report.Detailed != Detailed)
            _report.ToggleDetailed();

        // census 11.4 gap (a): Show narration is applied BEFORE the re-projection below.
        // 🔴 CORRECTED 2026-10-09 (A12, wave 45). This comment used to claim the ordering makes "one Apply re-run
        // the projection once rather than twice". IT DOES NOT, in the one case the sentence is about: when the box
        // ACTUALLY CHANGED, SetShowNarration (ReportsViewModel.cs:1363) calls Show(Kind) and ApplyConfiguration
        // then calls Show(Kind) again at its tail — TWO re-projections, both read first-hand. What IS true is the
        // narrower half: SetShowNarration re-projects only when the value changed and only where the knob is live,
        // so an Apply with the box UNTOUCHED is a single build. The double build is a wasted projection, not a
        // wrong figure (the second build is over the same state), so it is recorded rather than fixed here.
        if (SupportsNarration) _report.SetShowNarration(ShowNarration);

        // Census 11.2 (IV-330): the vertical form, applied before the single re-projection below for the same reason.
        if (SupportsVerticalProfitAndLoss) _report.SetShowVerticalProfitAndLoss(ShowVerticalProfitAndLoss);
        // Census 11.2 (IV-360): after the form is settled, so it applies only to the horizontal form.
        if (SupportsShowWithGrossProfit) _report.SetShowWithGrossProfit(ShowWithGrossProfit);

        // RQ-6: hide-zero / percentages / closing-stock basis (a single re-projection).
        var closingStock = SelectedClosingStock?.Mode ?? _report.ClosingStock;
        _report.ApplyConfiguration(HideZeroBalances, ShowPercentages, closingStock);

        // Wave 17 (mb, T2-206): the outstandings values, on the six views that have them.
        if (SupportsOutstandingsOptions)
        {
            ApplyOutstandingsOptions();
            _report.RestoreOpenBills(openBills);
        }

        Status = "Applied — report recomputed.";
    }

    // WI-5: the ONE app-wide date contract (was a private format const + a strict dd-MMM-yyyy-only parse).
    private static string Fmt(DateOnly d) => ApexDate.Format(d);

    private static bool TryParse(string? text, out DateOnly date) => ApexDate.TryParse(text, out date);
}

/// <summary>One row of an F12 drop-down: the value and its caption.</summary>
public sealed record ConfigChoice<T>(T Value, string Display)
{
    /// <inheritdoc/>
    public override string ToString() => Display;
}

/// <summary>One closing-stock valuation-basis option for the F12 config combo (label + engine mode).</summary>
public sealed class ClosingStockOption
{
    public ClosingStockMode Mode { get; }
    public string Display { get; }

    public ClosingStockOption(ClosingStockMode mode)
    {
        Mode = mode;
        Display = mode switch
        {
            ClosingStockMode.AsPostedLedger => "As posted (Stock-in-Hand ledger)",
            ClosingStockMode.InventoryDerived => "Inventory-derived",
            _ => mode.ToString(),
        };
    }
}
