using System;
using Apex.Ledger.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Apex.Desktop.ViewModels;

/// <summary>
/// <b>Ctrl+J — Exception Reports</b> over the open Chart of Accounts (census 2.13). A Miller-column page column to
/// the RIGHT of the tree it filters, never a stacked overlay, copying <see cref="BasisOfValuesViewModel"/>'s shape
/// exactly: seed from the live screen, offer the choice, apply, pop back onto the re-projected page.
///
/// <para><b>Fidelity (RULING 14 — help.tallysolutions.com).</b> The Chart of Accounts page
/// (<c>/tally-prime/charts-of-accounts-tally/</c>), section <b>"View and Delete Multiple Unused Masters"</b>, gives
/// the route verbatim: <b><c>Alt+G</c> (Go To) &gt; Chart of Accounts &gt; Ledgers</b>, then
/// <b><c>Ctrl+J</c> (Exception Reports) &gt; "Show Unused"</b>, after which <i>"The List of Ledgers (Unused)
/// appears"</i>. <c>Ctrl+J</c> was verified unbound in this application before it was taken (zero <c>Key.J</c> arms
/// in the window's tunnel handler), so the vendor's own chord was free.</para>
///
/// <para><b>What follows it (wave 20 qd).</b> The vendor's pane goes on Spacebar-to-select &gt; <c>Alt+D</c> &gt;
/// <c>Y</c>; those keys act on the filtered chart itself, not here. The same panel serves whichever master the chart
/// lists (F10): ledgers, groups or stock items.</para>
///
/// <para><b>🔴 WHAT THIS PANEL DELIBERATELY DOES NOT CARRY.</b> The page also puts <i>E-mail Validations</i> and
/// <i>Update Party GSTIN</i> under this chord; neither is an unused-master view and neither is built here.</para>
/// </summary>
public sealed partial class ExceptionReportsViewModel : ViewModelBase
{
    private readonly ChartOfAccountsViewModel _chart;

    /// <summary>The column title / heading for the panel.</summary>
    public string Title => "Exception Reports — Ctrl+J";

    /// <summary>The screen this panel filters, for the heading line beneath the title.</summary>
    public string ScreenTitle => _chart.Title;

    /// <summary>The "everything" radio's caption, naming the masters the chart lists.</summary>
    public string AllCaption => _chart.MasterKind switch
    {
        ChartMasterKind.StockItems => "All stock groups and items",
        ChartMasterKind.Groups => "All groups",
        _ => "All groups and ledgers",
    };

    /// <summary>What "unused" means for the masters the chart lists.</summary>
    public string Explanation => _chart.MasterKind switch
    {
        ChartMasterKind.StockItems => "An unused stock item is one no entry has ever moved, ordered or counted, with "
            + "no opening balance, that no other master names. The books are unchanged.",
        ChartMasterKind.Groups => "An unused group is one nothing is filed under and no other master names. The books "
            + "are unchanged.",
        _ => "An unused ledger is one no voucher has ever been posted against and no other master names. The books "
            + "are unchanged.",
    };

    /// <summary>Radio: show every master the chart lists — the screen's normal state.</summary>
    [ObservableProperty] private bool _isAllMasters;

    /// <summary>Radio: show only the unused masters — the vendor's "Show Unused".</summary>
    [ObservableProperty] private bool _isShowUnused;

    /// <summary>A short status line shown after applying (feedback that the tree re-projected).</summary>
    [ObservableProperty] private string _status = string.Empty;

    public ExceptionReportsViewModel(ChartOfAccountsViewModel chart)
    {
        _chart = chart ?? throw new ArgumentNullException(nameof(chart));

        // Seed from the live screen so opening the panel and applying it unchanged is a no-op.
        _isShowUnused = chart.ShowUnusedOnly;
        _isAllMasters = !chart.ShowUnusedOnly;
    }

    partial void OnIsShowUnusedChanged(bool value)
    {
        if (value) IsAllMasters = false;
    }

    partial void OnIsAllMastersChanged(bool value)
    {
        if (value) IsShowUnused = false;
    }

    /// <summary>Up / Down — moves to the other of the two views, so the choice needs no pointer and no Tab.</summary>
    public void Step() => (IsShowUnused, IsAllMasters) = (!IsShowUnused, IsShowUnused);

    /// <summary>
    /// Applies the chosen view to the live Chart of Accounts and re-projects it. Nothing is stored and no master is
    /// edited — "unused" is derived from the vouchers on every rebuild (see <see cref="UnusedMasters"/>), so this
    /// is a display change in the strictest sense.
    /// </summary>
    public void Apply()
    {
        _chart.ShowUnusedOnly = IsShowUnused;

        Status = IsShowUnused
            ? $"Showing {_chart.UnusedCount} unused {_chart.PluralNoun}."
            : $"Showing all {_chart.PluralNoun}.";

        OnPropertyChanged(nameof(ScreenTitle));
    }
}
