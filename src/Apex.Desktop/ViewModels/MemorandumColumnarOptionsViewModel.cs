using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Apex.Ledger.Domain;
using Apex.Ledger.Reports;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Apex.Desktop.ViewModels;

/// <summary>What one line of the options step asks for.</summary>
public enum ColumnarOptionKind
{
    /// <summary>A "Show …" Yes / No.</summary>
    Switch,

    /// <summary>Type of Column.</summary>
    TypeOfColumn,

    /// <summary>Name of Account (the group or the ledger of the Type of Column above it).</summary>
    NameOfAccount,
}

/// <summary>One line of the options step: its caption, its value as shown, and whether the highlight is on it.</summary>
public sealed partial class ColumnarOptionLine : ViewModelBase
{
    public ColumnarOptionLine(ColumnarOptionKind kind, int index, string label)
    {
        Kind = kind;
        Index = index;
        Label = label;
    }

    public ColumnarOptionKind Kind { get; }

    /// <summary>The switch's position, or the account column's.</summary>
    public int Index { get; }

    public string Label { get; }

    [ObservableProperty] private string _value = string.Empty;

    [ObservableProperty] private bool _isSelected;
}

/// <summary>One group or ledger the Name of Account line offers.</summary>
public sealed partial class ColumnarAccountChoice : ViewModelBase
{
    public ColumnarAccountChoice(Guid id, string name) { Id = id; Name = name; }

    public Guid Id { get; }

    public string Name { get; }

    [ObservableProperty] private bool _isSelected;
}

/// <summary>
/// <b>Columnar Register Alteration</b> — the step F8 (Columnar) opens on the Memorandum Register (census 4.17, wave 17
/// track md, T2-198). Vendor, both opened by content 2026-12-20:
/// <list type="bullet">
/// <item><c>help.tallysolutions.com/memorandum-voucher/</c> (last updated 2026-10-22): <i>"press F8 (Columnar) and
/// enable the options you want to view."</i></item>
/// <item><c>…/tally-prime/sales-process/how-to-work-with-sales-register-in-tallyprime/</c> (last updated 2026-11-04):
/// <i>"In the Columnar Register Alteration screen, configure the details to be displayed."</i> and <i>"Select the
/// required Type of Column and Name of Account."</i>, the types being All items (automatic columns), All items (in one
/// column), Group and Ledger.</item>
/// </list>
/// The screen, its name and the four types are the vendor's; the switches offered to a memorandum, the keys and the
/// layout are ours (IV-528).
/// </summary>
public sealed partial class MemorandumColumnarOptionsViewModel : ViewModelBase
{
    /// <summary>The switches, in order. A memorandum has a party but no buyer, no order and no port, so the vendor's
    /// two examples (buyer name, order details) have only the first's equivalent here (IV-528).</summary>
    private static readonly string[] SwitchLabels =
        { "Show party name", "Show party address", "Show GSTIN/UIN", "Show PAN", "Show narration" };

    private const string EndOfList = "End of List";

    private sealed class Entry
    {
        public MemorandumColumnType? Type;   // null = End of List
        public Guid GroupId;
        public Guid LedgerId;
        public bool IsAccount => Type is MemorandumColumnType.Group or MemorandumColumnType.Ledger;
        public Guid AccountId => Type == MemorandumColumnType.Group ? GroupId : LedgerId;
    }

    private readonly Company _company;
    private readonly bool[] _switches;
    private readonly List<Entry> _entries = new();
    private int _selectedIndex;
    private bool _settingText;

    public MemorandumColumnarOptionsViewModel(Company company, ReportsViewModel report)
    {
        _company = company ?? throw new ArgumentNullException(nameof(company));
        Report = report ?? throw new ArgumentNullException(nameof(report));
        var current = report.MemoColumnarOptions;
        _switches = new[]
        {
            current.ShowPartyName, current.ShowPartyAddress, current.ShowPartyGstin, current.ShowPartyPan,
            current.ShowNarration,
        };
        foreach (var c in current.Columns)
            _entries.Add(new Entry
            {
                Type = c.Type,
                GroupId = c.Type == MemorandumColumnType.Group ? c.AccountId : Guid.Empty,
                LedgerId = c.Type == MemorandumColumnType.Ledger ? c.AccountId : Guid.Empty,
            });
        if (_entries.Count == 0) _entries.Add(new Entry { Type = MemorandumColumnType.AllItemsAutomatic });
        RebuildLines(0);
    }

    /// <summary>The register the step was opened over; accepting applies to it and to nothing else.</summary>
    public ReportsViewModel Report { get; }

    public ObservableCollection<ColumnarOptionLine> Lines { get; } = new();

    /// <summary>The groups, or the ledgers, whose name begins with what is typed. Empty off a Name of Account line.</summary>
    public ObservableCollection<ColumnarAccountChoice> Accounts { get; } = new();

    /// <summary>What is typed in the account box: a name prefix.</summary>
    [ObservableProperty] private string _accountText = string.Empty;

    /// <summary>Why the last Enter or Ctrl+A was refused; empty otherwise.</summary>
    [ObservableProperty] private string _error = string.Empty;

    public ColumnarOptionLine Selected => Lines[_selectedIndex];

    public bool IsOnAccountLine => Selected.Kind == ColumnarOptionKind.NameOfAccount;

    public int AccountIndex { get; private set; } = -1;

    private Entry SelectedEntry => _entries[Selected.Index];

    partial void OnAccountTextChanged(string value)
    {
        if (!_settingText) RefreshAccounts(keep: Guid.Empty);
    }

    // ---------------------------------------------------------------------------------------------- moving

    /// <summary>Down: the next account while the caret is in the account list, else the next line.</summary>
    public void MoveDown()
    {
        if (IsOnAccountLine) SelectAccount(AccountIndex + 1);
        else MoveTo(_selectedIndex + 1);
    }

    /// <summary>Up: the previous account, and from the first one the previous line.</summary>
    public void MoveUp()
    {
        if (IsOnAccountLine && AccountIndex > 0) SelectAccount(AccountIndex - 1);
        else MoveTo(_selectedIndex - 1);
    }

    /// <summary>Shift+Tab: the previous line, taking nothing.</summary>
    public void MoveBack() => MoveTo(_selectedIndex - 1);

    /// <summary>Enter and Tab: takes the highlighted account on a Name of Account line and goes to the next line.
    /// Returns true when there is no next line, i.e. the step is complete and Enter accepts it.</summary>
    public bool Advance()
    {
        if (IsOnAccountLine && !TakeHighlightedAccount()) return false;
        if (_selectedIndex == Lines.Count - 1) return true;
        MoveTo(_selectedIndex + 1);
        return false;
    }

    private void MoveTo(int index)
    {
        Error = string.Empty;
        _selectedIndex = Math.Clamp(index, 0, Lines.Count - 1);
        for (var i = 0; i < Lines.Count; i++) Lines[i].IsSelected = i == _selectedIndex;
        _settingText = true;
        AccountText = string.Empty;
        _settingText = false;
        RefreshAccounts(keep: IsOnAccountLine ? SelectedEntry.AccountId : Guid.Empty);
        OnPropertyChanged(nameof(Selected));
        OnPropertyChanged(nameof(IsOnAccountLine));
    }

    // ---------------------------------------------------------------------------------------------- values

    /// <summary>Y / N on a switch. False on any other line, so the letter is not taken.</summary>
    public bool SetSwitch(bool on)
    {
        if (Selected.Kind != ColumnarOptionKind.Switch) return false;
        _switches[Selected.Index] = on;
        Selected.Value = YesNo(on);
        return true;
    }

    /// <summary>Space, Left and Right: flips a switch, steps a Type of Column. False on a Name of Account line, where
    /// those keys belong to the text box.</summary>
    public bool Step(int direction)
    {
        switch (Selected.Kind)
        {
            case ColumnarOptionKind.Switch:
                return SetSwitch(!_switches[Selected.Index]);
            case ColumnarOptionKind.TypeOfColumn:
                var choices = TypesFor(Selected.Index);
                var at = Array.IndexOf(choices, SelectedEntry.Type);
                SelectedEntry.Type = choices[(at + direction + choices.Length) % choices.Length];
                RebuildLines(_selectedIndex);
                return true;
            default:
                return false;
        }
    }

    /// <summary>The "All items" types stand alone, so only the first column offers them; every later one offers a way
    /// to end the list instead.</summary>
    private static MemorandumColumnType?[] TypesFor(int entry) => entry == 0
        ? new MemorandumColumnType?[]
        {
            MemorandumColumnType.AllItemsAutomatic, MemorandumColumnType.AllItemsInOneColumn,
            MemorandumColumnType.Group, MemorandumColumnType.Ledger,
        }
        : new MemorandumColumnType?[] { null, MemorandumColumnType.Group, MemorandumColumnType.Ledger };

    private static string NameOf(MemorandumColumnType? type) => type switch
    {
        MemorandumColumnType.AllItemsAutomatic => "All items (automatic columns)",
        MemorandumColumnType.AllItemsInOneColumn => "All items (in one column)",
        MemorandumColumnType.Group => "Group",
        MemorandumColumnType.Ledger => "Ledger",
        _ => EndOfList,
    };

    private static string YesNo(bool on) => on ? "Yes" : "No";

    private string AccountName(Entry e) =>
        (e.Type == MemorandumColumnType.Group
            ? _company.FindGroup(e.AccountId)?.Name
            : _company.FindLedger(e.AccountId)?.Name) ?? string.Empty;

    /// <summary>The entries in force: everything before the first End of List. An "All items" first entry is alone.</summary>
    private List<Entry> LiveEntries() =>
        _entries[0].IsAccount ? _entries.TakeWhile(e => e.Type is not null).ToList() : new List<Entry> { _entries[0] };

    private void RebuildLines(int select)
    {
        if (_entries[0].IsAccount && LiveEntries().Count == _entries.Count) _entries.Add(new Entry());

        Lines.Clear();
        for (var i = 0; i < SwitchLabels.Length; i++)
            Lines.Add(new ColumnarOptionLine(ColumnarOptionKind.Switch, i, SwitchLabels[i]) { Value = YesNo(_switches[i]) });
        var live = LiveEntries();
        for (var i = 0; i < live.Count; i++)
        {
            Lines.Add(new ColumnarOptionLine(ColumnarOptionKind.TypeOfColumn, i, "Type of Column") { Value = NameOf(live[i].Type) });
            if (live[i].IsAccount)
                Lines.Add(new ColumnarOptionLine(ColumnarOptionKind.NameOfAccount, i, "Name of Account") { Value = AccountName(live[i]) });
        }
        if (_entries[0].IsAccount)
            Lines.Add(new ColumnarOptionLine(ColumnarOptionKind.TypeOfColumn, live.Count, "Type of Column") { Value = EndOfList });
        MoveTo(select);
    }

    // ---------------------------------------------------------------------------------------------- accounts

    private void RefreshAccounts(Guid keep)
    {
        Accounts.Clear();
        if (IsOnAccountLine)
        {
            var all = SelectedEntry.Type == MemorandumColumnType.Group
                ? _company.Groups.Select(g => (g.Id, g.Name))
                : _company.Ledgers.Select(l => (l.Id, l.Name));
            foreach (var (id, name) in all
                         .Where(a => a.Name.StartsWith(AccountText.Trim(), StringComparison.OrdinalIgnoreCase))
                         .OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase))
                Accounts.Add(new ColumnarAccountChoice(id, name));
        }
        var at = Accounts.ToList().FindIndex(a => a.Id == keep);
        SelectAccount(Math.Max(at, 0));
    }

    private void SelectAccount(int index)
    {
        AccountIndex = Accounts.Count == 0 ? -1 : Math.Clamp(index, 0, Accounts.Count - 1);
        for (var i = 0; i < Accounts.Count; i++) Accounts[i].IsSelected = i == AccountIndex;
        OnPropertyChanged(nameof(AccountIndex));
    }

    private bool TakeHighlightedAccount()
    {
        var kind = SelectedEntry.Type == MemorandumColumnType.Group ? "group" : "ledger";
        if (AccountIndex < 0)
        {
            Error = $"No {kind} name begins with \"{AccountText.Trim()}\".";
            return false;
        }

        var account = Accounts[AccountIndex];
        var line = Selected.Index;
        for (var i = 0; i < LiveEntries().Count; i++)
            if (i != line && _entries[i].Type == _entries[line].Type && _entries[i].AccountId == account.Id)
            {
                Error = $"{account.Name} already has a column.";
                return false;
            }

        if (SelectedEntry.Type == MemorandumColumnType.Group) SelectedEntry.GroupId = account.Id;
        else SelectedEntry.LedgerId = account.Id;
        Selected.Value = account.Name;
        return true;
    }

    /// <summary>Ctrl+A, or Enter on the last line. False, with the highlight on the line at fault and the reason in
    /// <see cref="Error"/>, when a Group or Ledger column has no account.</summary>
    public bool TryRead(out MemorandumColumnarOptions options)
    {
        options = MemorandumColumnarOptions.Default;
        if (IsOnAccountLine && (AccountText.Trim().Length > 0 || SelectedEntry.AccountId == Guid.Empty)
            && !TakeHighlightedAccount()) return false;

        var live = LiveEntries();
        for (var i = 0; i < live.Count; i++)
        {
            if (!live[i].IsAccount || AccountName(live[i]).Length > 0) continue;
            var at = Lines.ToList().FindIndex(l => l.Kind == ColumnarOptionKind.NameOfAccount && l.Index == i);
            MoveTo(at);
            Error = live[i].Type == MemorandumColumnType.Group ? "Choose the group." : "Choose the ledger.";
            return false;
        }

        options = new MemorandumColumnarOptions(_switches[0], _switches[1], _switches[2], _switches[3], _switches[4],
            live.Select(e => new MemorandumColumnChoice(e.Type!.Value, e.IsAccount ? e.AccountId : Guid.Empty)).ToList());
        return true;
    }
}
