using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Services;
using Apex.Desktop.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using DomainLedger = Apex.Ledger.Domain.Ledger;

namespace Apex.Desktop.ViewModels;

/// <summary>The kind of node a <see cref="ChartRow"/> represents (drives indent + styling).</summary>
public enum ChartNodeKind
{
    /// <summary>One of the 15 primary heads (no parent).</summary>
    Primary,
    /// <summary>A sub-group nested under a primary (or deeper).</summary>
    SubGroup,
    /// <summary>A ledger sitting directly under its group.</summary>
    Ledger,
    /// <summary>A stock item sitting directly under its stock group (the Stock Items chart).</summary>
    StockItem,
}

/// <summary>
/// Which master the Chart of Accounts lists. Vendor (help.tallysolutions.com/tally-prime/charts-of-accounts-tally/,
/// read by content 2026-12-24): <i>"To view Chart of Accounts for another master, press F10 (Other Master) &gt; select
/// the master and press Enter."</i> Only the three masters that page says can be identified as unused are offered.
/// </summary>
public enum ChartMasterKind
{
    /// <summary>The group tree with every ledger under its group. The screen's own opening state.</summary>
    Ledgers,

    /// <summary>The group tree alone.</summary>
    Groups,

    /// <summary>The stock-group tree with every stock item under its group.</summary>
    StockItems,
}

/// <summary>
/// One presentation row in the Chart-of-Accounts tree: a name, its <see cref="ChartNodeKind"/>,
/// an indent <see cref="Depth"/> (0 = primary head), and an optional right-aligned detail
/// (nature for groups, opening balance for ledgers). Purely display data — no engine types leak.
/// </summary>
public sealed partial class ChartRow : ObservableObject
{
    public string Name { get; init; } = string.Empty;
    public ChartNodeKind Kind { get; init; }
    public int Depth { get; init; }
    public string Detail { get; init; } = string.Empty;

    /// <summary>
    /// The <b>stable identity</b> of the master this row represents — the ledger's Guid on a ledger row, the
    /// group's Guid on a group row (WI-3). Before this the tree was ID-less, so a row could not be resolved back to
    /// the master it displayed and Enter had nothing to open. Additive: the export projector and its tests read
    /// only Name/Kind/Depth/Detail and are unaffected.
    /// </summary>
    public Guid? LedgerId { get; init; }

    /// <summary>The group's stable id on a group row; <c>null</c> on a ledger row. See <see cref="LedgerId"/>.</summary>
    public Guid? GroupId { get; init; }

    /// <summary>The stock item's stable id on a stock-item row of the Stock Items chart; <c>null</c> elsewhere.</summary>
    public Guid? StockItemId { get; init; }

    /// <summary>The stock group's stable id on a stock-group row of the Stock Items chart; <c>null</c> elsewhere.</summary>
    public Guid? StockGroupId { get; init; }

    /// <summary>The id of the master this row stands for, whichever kind it is.</summary>
    public Guid? MasterId => LedgerId ?? GroupId ?? StockItemId ?? StockGroupId;

    /// <summary>True on a row Spacebar may select: a row of the master the chart LISTS, never one of the heads it
    /// is drawn under.</summary>
    public bool IsSelectable { get; init; }

    /// <summary>True while this row is Spacebar-selected for the bulk delete.</summary>
    [ObservableProperty] private bool _isSelected;

    /// <summary>True on every row while the Stock Item View's extra columns are shown.</summary>
    public bool ShowsStockDetails { get; init; }

    /// <summary>Stock Item View: the stock group the item is under.</summary>
    public string UnderName { get; init; } = string.Empty;

    /// <summary>Stock Item View: the base unit's symbol.</summary>
    public string UnitText { get; init; } = string.Empty;

    /// <summary>Stock Item View: the opening quantity over every godown and batch.</summary>
    public string OpeningQuantityText { get; init; } = string.Empty;

    /// <summary>Stock Item View: the opening value over the opening quantity.</summary>
    public string OpeningRateText { get; init; } = string.Empty;

    /// <summary>True while this row carries the keyboard highlight (arrow keys move it, Enter opens it for Alter).</summary>
    [ObservableProperty] private bool _isHighlighted;

    public bool IsGroup => Kind is ChartNodeKind.Primary or ChartNodeKind.SubGroup;
    public bool IsPrimary => Kind == ChartNodeKind.Primary;

    /// <summary>True iff Enter on this row can open a master for alteration — every row does, since a ledger row
    /// carries its own master's id.</summary>
    public bool IsAlterable => MasterId is not null;

    /// <summary>True on a list whose rows can start at the left edge, so the Spacebar tick needs its own room.</summary>
    public bool HasTickGutter { get; init; }

    /// <summary>Left indent in device pixels — 18 px per level, deepened for ledgers.</summary>
    public double Indent => Depth * 18.0 + (HasTickGutter ? 14.0 : 0.0);
}

/// <summary>
/// A read-only Chart-of-Accounts tree for the current company. Renders the 15 primary heads with
/// their sub-groups nested/indented under their parent (via <see cref="Group.ParentId"/>) and every
/// ledger indented under its group. The reserved Profit &amp; Loss head (and its ledger) appear last.
/// Kept UI-toolkit-free so it can be asserted headlessly: a test walks <see cref="Rows"/> and checks
/// each sub-group's row sits deeper than — and after — its primary parent's row.
/// </summary>
public sealed partial class ChartOfAccountsViewModel : ViewModelBase, IMasterListExportSource
{
    private readonly Company _company;

    [ObservableProperty] private string _title = "Chart of Accounts";
    [ObservableProperty] private string _subtitle = string.Empty;

    public ObservableCollection<ChartRow> Rows { get; } = new();

    /// <inheritdoc/>
    /// <remarks>Chart of Accounts normally exports through its bespoke tree projector
    /// (<see cref="Services.MasterListTabularProjector.ProjectChartOfAccounts"/>); this snapshot exists so the
    /// shell can DETECT the screen as a master-list export source uniformly. It carries the same columns —
    /// indented Name, Type, Nature, Opening (numeric), Dr/Cr — reading only the already-built tree rows. The Stock
    /// Items chart exports its own columns through this snapshot.</remarks>
    public MasterListSnapshot ToMasterListSnapshot() => MasterKind == ChartMasterKind.StockItems ? new(
        Title,
        new[]
        {
            MasterListColumn.Text("Name"), MasterListColumn.Text("Type"), MasterListColumn.Text("Under"),
            MasterListColumn.Text("Units"), MasterListColumn.Number("Opening Qty"), MasterListColumn.Number("Rate"),
            MasterListColumn.Number("Opening Value"),
        },
        Rows.Select(r => (IReadOnlyList<string>)new[]
        {
            (r.Depth <= 0 ? string.Empty : new string(' ', r.Depth * 2)) + r.Name,
            r.IsGroup ? "Stock Group" : "Stock Item",
            r.UnderName, r.UnitText, r.OpeningQuantityText, r.OpeningRateText, r.Detail,
        }).ToList()) : new(
        Title,
        new[]
        {
            MasterListColumn.Text("Name"), MasterListColumn.Text("Type"), MasterListColumn.Text("Nature"),
            MasterListColumn.Number("Opening"), MasterListColumn.Text("Dr/Cr"),
        },
        Rows.Select(r =>
        {
            string indent = r.Depth <= 0 ? string.Empty : new string(' ', r.Depth * 2);
            string type = r.Kind switch
            {
                ChartNodeKind.Primary => "Primary",
                ChartNodeKind.SubGroup => "Sub-Group",
                _ => "Ledger",
            };
            // A group row carries its nature (Detail) and no opening; a ledger row carries "<amount> Dr/Cr".
            string nature = r.IsGroup ? r.Detail : string.Empty;
            string opening = r.IsGroup ? string.Empty : r.Detail;     // "1,05,000.00 Dr" (side stripped by the projector)
            string side = opening.EndsWith(" Dr", StringComparison.OrdinalIgnoreCase) ? "Dr"
                        : opening.EndsWith(" Cr", StringComparison.OrdinalIgnoreCase) ? "Cr" : string.Empty;
            return (IReadOnlyList<string>)new[] { indent + r.Name, type, nature, opening, side };
        }).ToList());

    public ChartOfAccountsViewModel(Company company)
    {
        _company = company ?? throw new ArgumentNullException(nameof(company));
        Recaption();
        Build();
    }

    // -------------------------------------------------- wave 20 qd: which master, and how it is drawn

    /// <summary>The master this chart lists. Set by F10 (Other Master). Changing it drops the period and the
    /// Spacebar selection: neither means anything on the new list.</summary>
    [ObservableProperty] private ChartMasterKind _masterKind;

    partial void OnMasterKindChanged(ChartMasterKind value)
    {
        _periodFrom = _periodTo = null;
        _isFlatView = false;
        _selected.Clear();
        HighlightedIndex = -1;
        Reproject();
    }

    private bool _isFlatView;

    /// <summary>
    /// F5 — the flat list: the vendor's <i>"To change to Ledger View from Group View, press F5 (Ledger View)"</i> and,
    /// on stock items, <i>"Press F5 (Stock Item View) to view the additional details about the stock items such as
    /// group, units, opening quantity, rate, opening balance, and so on"</i>.
    /// </summary>
    public bool IsFlatView => _isFlatView;

    /// <summary>True where F5 has two views to switch between. A chart of groups IS the group view.</summary>
    public bool SupportsFlatView => MasterKind != ChartMasterKind.Groups;

    /// <summary>The caption of the view F5 switches TO.</summary>
    public string FlatViewCaption => IsFlatView ? "Group View"
        : MasterKind == ChartMasterKind.StockItems ? "Stock Item View" : "Ledger View";

    /// <summary>F5 — switches between the tree and the flat list. The highlight stays on the same master.</summary>
    public void ToggleFlatView()
    {
        if (!SupportsFlatView) return;
        _isFlatView = !_isFlatView;
        Reproject();
    }

    private DateOnly? _periodFrom;
    private DateOnly? _periodTo;

    /// <summary>The F2 period of the unused stock-item list, or null for the whole book.</summary>
    public (DateOnly From, DateOnly To)? Period =>
        _periodFrom is { } f && _periodTo is { } t ? (f, t) : null;

    /// <summary>True where F2 sets a period: the unused stock-item list, which is where the vendor documents it.</summary>
    public bool SupportsPeriod => MasterKind == ChartMasterKind.StockItems && ShowUnusedOnly;

    /// <summary>F2 (Period) — lists stock items with no entry dated in the period; null restores the whole book.</summary>
    public void SetPeriod((DateOnly From, DateOnly To)? period)
    {
        _periodFrom = period?.From;
        _periodTo = period?.To;
        Reproject();
    }

    /// <summary>The company's books-begin date and last entry date: what the F2 panel opens on.</summary>
    public (DateOnly From, DateOnly To) WholeBookPeriod
    {
        get
        {
            var last = _company.Vouchers.Select(v => v.Date).Concat(_company.InventoryVouchers.Select(v => v.Date))
                .DefaultIfEmpty(_company.BooksBeginFrom).Max();
            return (_company.BooksBeginFrom, last < _company.BooksBeginFrom ? _company.BooksBeginFrom : last);
        }
    }

    /// <summary>True while the Stock Item View's extra columns are shown.</summary>
    public bool ShowsStockDetails => MasterKind == ChartMasterKind.StockItems && IsFlatView;

    /// <summary>The first column's heading.</summary>
    public string NameHeader => (MasterKind, IsFlatView) switch
    {
        (ChartMasterKind.StockItems, true) => "Stock Item",
        (ChartMasterKind.StockItems, false) => "Stock Group / Item",
        (ChartMasterKind.Groups, _) => "Group",
        (_, true) => "Ledger",
        _ => "Group / Ledger",
    };

    /// <summary>The last column's heading.</summary>
    public string DetailHeader => (MasterKind, IsFlatView) switch
    {
        (ChartMasterKind.StockItems, _) => "Opening Balance",
        (ChartMasterKind.Groups, _) => "Nature",
        (_, true) => "Opening",
        _ => "Nature / Opening",
    };

    /// <summary>"ledgers" / "groups" / "stock items": the plural of the master this chart lists.</summary>
    public string PluralNoun => MasterKind switch
    {
        ChartMasterKind.StockItems => "stock items",
        ChartMasterKind.Groups => "groups",
        _ => "ledgers",
    };

    /// <summary>"ledger" / "group" / "stock item".</summary>
    public string SingularNoun => PluralNoun[..^1];

    /// <summary>Re-captions the pane, rebuilds it, and tells the view every caption-shaped property moved.</summary>
    private void Reproject()
    {
        Recaption();
        Refresh();
        foreach (var name in new[]
                 {
                     nameof(IsFlatView), nameof(SupportsFlatView), nameof(FlatViewCaption), nameof(Period),
                     nameof(SupportsPeriod), nameof(ShowsStockDetails), nameof(NameHeader), nameof(DetailHeader),
                     nameof(ShowsEmptyUnusedNotice), nameof(EmptyUnusedText),
                 })
            OnPropertyChanged(name);
    }

    private void Recaption()
    {
        Title = (MasterKind, ShowUnusedOnly) switch
        {
            (ChartMasterKind.Ledgers, true) => UnusedMasters.UnusedLedgersCaption,
            (ChartMasterKind.Groups, true) => UnusedMasters.UnusedGroupsCaption,
            (ChartMasterKind.StockItems, true) => UnusedMasters.UnusedStockItemsCaption,
            (ChartMasterKind.Groups, false) => "Chart of Accounts: Groups",
            (ChartMasterKind.StockItems, false) => "Chart of Accounts: Stock Items",
            _ => "Chart of Accounts",
        };

        var what = (MasterKind, ShowUnusedOnly) switch
        {
            (ChartMasterKind.Ledgers, true) => "ledgers with no recorded transactions",
            (ChartMasterKind.Groups, true) => "groups with nothing under them",
            (ChartMasterKind.StockItems, true) => Period is { } p
                ? $"stock items with no entries from {ApexDate.Format(p.From)} to {ApexDate.Format(p.To)}"
                : "stock items with no recorded entries",
            (ChartMasterKind.Groups, false) => "Groups",
            (ChartMasterKind.StockItems, false) => "Stock Groups & Items",
            _ => "Groups & Ledgers",
        };
        Subtitle = $"{_company.Name}  —  {what}";
    }

    // ------------------------------------------------------- wave 20 qd: Spacebar selection (census 2.13)

    /// <summary>
    /// The Spacebar-selected masters, by stable id. Vendor: <i>"In the List of Ledgers (Unused) screen, select one or
    /// more ledgers using Spacebar and press Alt+D (Delete). Press Y to accept deletion."</i>
    ///
    /// <para>🔴 <see cref="Build"/> drops every id that no longer has a row on screen, so a master hidden by a filter
    /// or a view change can never be deleted by an Alt+D aimed at the list the operator is looking at.</para>
    /// </summary>
    private readonly HashSet<Guid> _selected = new();

    /// <summary>The selected rows, in the order they are shown.</summary>
    public IReadOnlyList<ChartRow> SelectedRows => Rows.Where(r => r.IsSelected).ToList();

    /// <summary>What is selected and what Alt+D will do with it, or empty when nothing is.</summary>
    public string SelectionText => _selected.Count == 0
        ? string.Empty
        : $"{_selected.Count} {(_selected.Count == 1 ? SingularNoun : PluralNoun)} selected. Alt+D deletes "
          + (_selected.Count == 1 ? "it." : "them.");

    /// <summary>Spacebar — selects or clears the highlighted row. False when nothing is highlighted or the row is only
    /// a head the listed masters sit under.</summary>
    public bool ToggleSelectHighlighted()
    {
        if (HighlightedRow is not { IsSelectable: true, MasterId: { } id } row) return false;
        if (!_selected.Remove(id)) _selected.Add(id);
        row.IsSelected = _selected.Contains(id);
        OnPropertyChanged(nameof(SelectionText));
        return true;
    }

    // ------------------------------------------------- census 2.13: the derived "Unused" view (Ctrl+J)

    /// <summary>
    /// <b>Census 2.13 — the Ctrl+J "Show Unused" filter.</b> While true the tree shows only ledgers that
    /// <see cref="UnusedMasters.IsLedgerUnused"/> reports unused, with every group that has nothing unused beneath
    /// it pruned away, and the heading becomes the vendor's own caption
    /// <see cref="UnusedMasters.UnusedLedgersCaption"/>.
    ///
    /// <para>Nothing is stored. The answer is derived from the vouchers on every rebuild, so posting against a
    /// listed ledger and pressing Ctrl+J again drops it out of the list with no master edit anywhere.</para>
    ///
    /// <para><b>Groups are pruned, not flattened</b> (OURS, ruling 9). The vendor's caption says "List of
    /// Ledgers", but this screen IS a tree and the operator needs to know which head an unused ledger sits under
    /// before deciding anything about it. So the surviving ledgers keep their parents; a head with nothing unused
    /// under it disappears entirely rather than standing empty.</para>
    /// </summary>
    [ObservableProperty] private bool _showUnusedOnly;

    partial void OnShowUnusedOnlyChanged(bool value)
    {
        if (!value) _periodFrom = _periodTo = null;   // the F2 period belongs to the unused list
        Reproject();
    }

    /// <summary>
    /// True when the filter is on but nothing survived it — the pane must SAY so rather than render an empty box
    /// the operator reads as a broken screen.
    ///
    /// <para>🔴 It depends on <see cref="Rows"/> as well as on <see cref="ShowUnusedOnly"/>, so notifying it only
    /// from <c>OnShowUnusedOnlyChanged</c> is NOT enough: a <see cref="Refresh"/> that empties the filtered tree —
    /// which is exactly what happens when the last unused ledger is transacted with while the pane is open — left
    /// the notice stale and the pane blank. <see cref="Build"/> raises it, so every path that rebuilds the rows
    /// re-evaluates it. Pinned by
    /// <c>ChartOfAccountsUnusedReachabilityTests.The_empty_notice_is_shown_only_when_the_filter_survives_nothing</c>,
    /// which found this by driving the real window rather than the flag.</para>
    /// </summary>
    public bool ShowsEmptyUnusedNotice => ShowUnusedOnly && Rows.Count == 0;

    /// <summary>The sentence the empty Unused pane shows.</summary>
    public string EmptyUnusedText => MasterKind == ChartMasterKind.StockItems && Period is not null
        ? "Every stock item in this company has been used in this period — nothing is unused."
        : $"Every {SingularNoun} in this company has been used — nothing is unused.";

    /// <summary>How many of the listed masters are unused right now, independent of whether the filter is on.
    /// Derived on every read; the Ctrl+J panel quotes it in its status line so the operator can see the answer
    /// before committing to the filtered view.</summary>
    public int UnusedCount => MasterKind switch
    {
        ChartMasterKind.StockItems => _company.StockItems.Count(IsUnused),
        ChartMasterKind.Groups => _company.Groups.Count(g => UnusedMasters.IsGroupUnused(_company, g)),
        _ => _company.Ledgers.Count(l => UnusedMasters.IsLedgerUnused(_company, l)),
    };

    private bool IsUnused(StockItem item) =>
        UnusedMasters.IsStockItemUnused(_company, item, _periodFrom, _periodTo);

    // --------------------------------------------------------------- keyboard selection + drill (WI-3)

    /// <summary>The index of the highlighted row, or -1 when nothing is highlighted.</summary>
    [ObservableProperty] private int _highlightedIndex = -1;

    /// <summary>The highlighted row, or <c>null</c>. Enter on it opens that master for alteration.</summary>
    public ChartRow? HighlightedRow =>
        HighlightedIndex >= 0 && HighlightedIndex < Rows.Count ? Rows[HighlightedIndex] : null;

    partial void OnHighlightedIndexChanged(int value)
    {
        for (var i = 0; i < Rows.Count; i++)
            Rows[i].IsHighlighted = i == value;
        OnPropertyChanged(nameof(HighlightedRow));
    }

    /// <summary>
    /// Moves the highlight by <paramref name="direction"/>, wrapping. Every row is a drillable master (group or
    /// ledger), so nothing is skipped — the CA asked to reach ledgers <i>and</i> groups from here (point 10:
    /// "alterations in all items, ledgers, and groups").
    /// </summary>
    public void MoveHighlight(int direction)
    {
        if (Rows.Count == 0) { HighlightedIndex = -1; return; }
        var i = HighlightedIndex < 0 ? (direction > 0 ? -1 : 0) : HighlightedIndex;
        HighlightedIndex = (i + direction + Rows.Count) % Rows.Count;
    }

    /// <summary>
    /// Rebuilds the tree from the (possibly altered) company, <b>preserving the highlight on the same master</b>
    /// by id rather than by position — a rename re-sorts the tree, so an index-based restore would silently land
    /// the highlight on a different account. Called after an alteration saves, so the user sees the new name
    /// immediately instead of a stale snapshot that looks like the save failed.
    /// </summary>
    public void Refresh()
    {
        var keep = HighlightedRow?.MasterId;

        Build();

        var index = keep is { } id ? IndexOfRow(r => r.MasterId == id) : -1;

        HighlightedIndex = index >= 0 ? index : (Rows.Count > 0 ? 0 : -1);
        // Build() replaced every row object, so re-stamp the highlight flag onto the new instances.
        OnHighlightedIndexChanged(HighlightedIndex);
    }

    private int IndexOfRow(Func<ChartRow, bool> match)
    {
        for (var i = 0; i < Rows.Count; i++)
            if (match(Rows[i])) return i;
        return -1;
    }

    private void Build()
    {
        Rows.Clear();

        if (MasterKind == ChartMasterKind.StockItems) BuildStockItems();
        else if (MasterKind == ChartMasterKind.Ledgers && IsFlatView)
        {
            foreach (var l in _company.Ledgers.OrderBy(l => l.Name, StringComparer.OrdinalIgnoreCase))
                if (!ShowUnusedOnly || UnusedMasters.IsLedgerUnused(_company, l))
                    Rows.Add(LedgerRow(l, depth: 0));
        }
        else BuildAccountsTree();

        // A selected master that is no longer on the list is no longer selected (see _selected).
        _selected.IntersectWith(Rows.Where(r => r.IsSelectable && r.MasterId is not null).Select(r => r.MasterId!.Value));
        foreach (var row in Rows)
            row.IsSelected = row.IsSelectable && row.MasterId is { } id && _selected.Contains(id);
        OnPropertyChanged(nameof(SelectionText));

        // Census 2.13: the empty-Unused notice reads Rows.Count, so EVERY rebuild must re-evaluate it — not just a
        // toggle of the filter. Without this line a Refresh that empties the filtered tree leaves the notice stale
        // and the operator staring at a blank pane. Raised last, once the rows are final.
        OnPropertyChanged(nameof(ShowsEmptyUnusedNotice));
    }

    private void BuildAccountsTree()
    {
        // Index children (sub-groups) and ledgers by parent for a stable, name-sorted walk.
        var childGroups = _company.Groups
            .Where(g => g.ParentId is not null)
            .GroupBy(g => g.ParentId!.Value)
            .ToDictionary(grp => grp.Key, grp => grp.OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ToList());

        var ledgersByGroup = _company.Ledgers
            .GroupBy(l => l.GroupId)
            .ToDictionary(grp => grp.Key, grp => grp.OrderBy(l => l.Name, StringComparer.OrdinalIgnoreCase).ToList());

        // Roots = the 15 primary heads (no parent), name-sorted.
        var primaries = _company.Groups
            .Where(g => g.ParentId is null)
            .OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase);

        foreach (var primary in primaries)
            foreach (var row in BuildGroup(primary, depth: 0, childGroups, ledgersByGroup))
                Rows.Add(row);

        // The reserved P&L head is kept out of Groups; show it (and its ledger) at the end.
        if (_company.ProfitAndLossHead is { } plHead)
            foreach (var row in BuildGroup(plHead, depth: 0, childGroups, ledgersByGroup))
                Rows.Add(row);
    }

    private ChartRow LedgerRow(DomainLedger l, int depth) => new()
    {
        Name = l.Name,
        Kind = ChartNodeKind.Ledger,
        Depth = depth,
        Detail = OpeningText(l),
        LedgerId = l.Id,   // WI-3: Enter on this row opens the Ledger master for alteration.
        IsSelectable = true,
        HasTickGutter = IsFlatView,
    };

    // ------------------------------------------------------------------ the Stock Items chart (wave 20 qd)

    private void BuildStockItems()
    {
        var shown = _company.StockItems
            .Where(i => !ShowUnusedOnly || IsUnused(i))
            .OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (IsFlatView)
        {
            foreach (var item in shown) Rows.Add(StockItemRow(item, depth: 0));
            return;
        }

        var itemsByGroup = shown.ToLookup(i => i.StockGroupId);
        var childGroups = _company.StockGroups
            .Where(g => g.ParentId is not null)
            .OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase)
            .ToLookup(g => g.ParentId!.Value);

        foreach (var root in _company.StockGroups.Where(g => g.ParentId is null)
                     .OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase))
            foreach (var row in BuildStockGroup(root, 0, childGroups, itemsByGroup))
                Rows.Add(row);
    }

    /// <summary>One stock group's subtree, items before sub-groups, as the accounts tree draws ledgers before
    /// sub-groups; under Show Unused a group with nothing left beneath it is dropped.</summary>
    private List<ChartRow> BuildStockGroup(
        StockGroup group, int depth, ILookup<Guid, StockGroup> childGroups, ILookup<Guid, StockItem> itemsByGroup)
    {
        var below = itemsByGroup[group.Id].Select(i => StockItemRow(i, depth + 1)).ToList();
        foreach (var sub in childGroups[group.Id])
            below.AddRange(BuildStockGroup(sub, depth + 1, childGroups, itemsByGroup));
        if (ShowUnusedOnly && below.Count == 0) return below;

        below.Insert(0, new ChartRow
        {
            Name = group.Name,
            Kind = depth == 0 ? ChartNodeKind.Primary : ChartNodeKind.SubGroup,
            Depth = depth,
            StockGroupId = group.Id,
        });
        return below;
    }

    private ChartRow StockItemRow(StockItem item, int depth)
    {
        var openings = _company.StockOpeningBalances.Where(b => b.StockItemId == item.Id).ToList();
        var quantity = openings.Sum(b => b.Quantity);
        var value = openings.Aggregate(Money.Zero, (sum, b) => sum + b.Value);
        return new ChartRow
        {
            Name = item.Name,
            Kind = ChartNodeKind.StockItem,
            Depth = depth,
            StockItemId = item.Id,
            IsSelectable = true,
            HasTickGutter = IsFlatView,
            ShowsStockDetails = ShowsStockDetails,
            UnderName = _company.FindStockGroup(item.StockGroupId)?.Name ?? string.Empty,
            UnitText = _company.FindUnit(item.BaseUnitId)?.Symbol ?? string.Empty,
            OpeningQuantityText = quantity == 0m ? string.Empty : IndianFormat.Quantity(quantity),
            OpeningRateText = quantity == 0m
                ? string.Empty
                : IndianFormat.AmountAlways(Math.Round(value.Amount / quantity, 2, MidpointRounding.AwayFromZero)),
            Detail = value == Money.Zero ? string.Empty : IndianFormat.Amount(value),
        };
    }

    /// <summary>
    /// The rows for one group's whole subtree, in display order: the group, then its ledgers, then each sub-group's
    /// subtree — exactly the order the tree has always emitted.
    ///
    /// <para>Returning a list rather than appending straight to <see cref="Rows"/> is what makes the census-2.13
    /// filter possible: under <see cref="ShowUnusedOnly"/> a group is emitted <b>only when something survived
    /// beneath it</b>, and that is knowable only after its children have been built. With the filter OFF the
    /// method appends unconditionally, so the unfiltered tree is byte-identical to before.</para>
    /// </summary>
    private List<ChartRow> BuildGroup(
        Group group,
        int depth,
        IReadOnlyDictionary<Guid, List<Group>> childGroups,
        IReadOnlyDictionary<Guid, List<DomainLedger>> ledgersByGroup)
    {
        var below = new List<ChartRow>();

        // Ledgers sit directly under their group, one level deeper than the group.
        var listsGroups = MasterKind == ChartMasterKind.Groups;
        if (!listsGroups && ledgersByGroup.TryGetValue(group.Id, out var ledgers))
            foreach (var l in ledgers)
            {
                if (ShowUnusedOnly && !UnusedMasters.IsLedgerUnused(_company, l)) continue;
                below.Add(LedgerRow(l, depth + 1));
            }

        // Recurse into sub-groups (nested/indented under this parent).
        if (childGroups.TryGetValue(group.Id, out var subs))
            foreach (var sub in subs)
                below.AddRange(BuildGroup(sub, depth + 1, childGroups, ledgersByGroup));

        // Filtered: a head with nothing unused beneath it disappears rather than standing empty.
        // On the Groups chart the group IS the listed master, so an unused one is shown.
        var isUnusedGroup = listsGroups && UnusedMasters.IsGroupUnused(_company, group);
        if (ShowUnusedOnly && below.Count == 0 && !isUnusedGroup) return below;

        var rows = new List<ChartRow>(below.Count + 1)
        {
            new ChartRow
            {
                Name = group.Name,
                Kind = depth == 0 ? ChartNodeKind.Primary : ChartNodeKind.SubGroup,
                Depth = depth,
                Detail = group.Nature.ToString(),
                GroupId = group.Id,   // WI-3: Enter on this row opens the Group master for alteration.
                IsSelectable = listsGroups && (!ShowUnusedOnly || isUnusedGroup),
                HasTickGutter = listsGroups,
            },
        };
        rows.AddRange(below);
        return rows;
    }

    private static string OpeningText(DomainLedger l)
        => l.OpeningBalance == Money.Zero
            ? string.Empty
            : $"{IndianFormat.Amount(l.OpeningBalance)} {(l.OpeningIsDebit ? "Dr" : "Cr")}";
}
