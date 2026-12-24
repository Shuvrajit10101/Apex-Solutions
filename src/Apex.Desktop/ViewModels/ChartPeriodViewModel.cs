using System;
using Apex.Desktop.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Apex.Desktop.ViewModels;

/// <summary>
/// <b>F2 (Period)</b> over the unused stock-item list (wave 20 qd, census 2.13): its own cascading column beside the
/// chart, like the Ctrl+J panel it follows.
///
/// <para><b>Fidelity (ruling 14).</b> help.tallysolutions.com/stock-items-faq/, "How to view unused stock items",
/// read by content 2026-12-24: <i>"Press F2 (Period) to set the period for which you want to view the unused stock
/// items."</i> The page does not say how the period is keyed or what it does to an item with an opening balance;
/// ours is IV-650. It narrows the LIST only: Alt+D still asks the whole book.</para>
/// </summary>
public sealed partial class ChartPeriodViewModel : ViewModelBase
{
    private readonly ChartOfAccountsViewModel _chart;

    /// <summary>The column title / heading.</summary>
    public string Title => "Period — F2";

    /// <summary>The list this period narrows.</summary>
    public string ScreenTitle => _chart.Title;

    [ObservableProperty] private string _fromText;
    [ObservableProperty] private string _toText;

    /// <summary>The refusal shown when the period is not accepted.</summary>
    [ObservableProperty] private string _status = string.Empty;

    public ChartPeriodViewModel(ChartOfAccountsViewModel chart)
    {
        _chart = chart ?? throw new ArgumentNullException(nameof(chart));
        var (from, to) = chart.Period ?? chart.WholeBookPeriod;
        _fromText = ApexDate.Format(from);
        _toText = ApexDate.Format(to);
    }

    /// <summary>Enter / Ctrl+A. Two blank boxes restore the whole book. False, with <see cref="Status"/> set and the
    /// list untouched, when the dates do not read as a period.</summary>
    public bool Accept()
    {
        Status = string.Empty;
        if (string.IsNullOrWhiteSpace(FromText) && string.IsNullOrWhiteSpace(ToText))
        {
            _chart.SetPeriod(null);
            return true;
        }

        var context = _chart.WholeBookPeriod.From;
        if (!ApexDate.TryParse(FromText, context, out var from) || !ApexDate.TryParse(ToText, context, out var to))
        {
            Status = "Enter both dates as dd-MMM-yyyy, or clear both for the whole book.";
            return false;
        }

        if (to < from)
        {
            Status = "The period cannot end before it starts.";
            return false;
        }

        _chart.SetPeriod((from, to));
        return true;
    }
}
