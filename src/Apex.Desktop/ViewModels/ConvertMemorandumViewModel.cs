using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Apex.Desktop.ViewModels;

/// <summary>Census 4.17 clause (1) — one voucher type a memorandum can be converted into.</summary>
public sealed partial class ConvertMemorandumTarget : ViewModelBase
{
    public ConvertMemorandumTarget(VoucherType type) => Type = type ?? throw new ArgumentNullException(nameof(type));

    /// <summary>The company's own voucher type (identity, not a base kind — a second Payment series is its own row).</summary>
    public VoucherType Type { get; }

    /// <summary>The type's own name, exactly as every other screen shows it.</summary>
    public string Name => Type.Name;

    /// <summary>The painted highlight. Observable for the reason <c>GoToDestination.IsSelected</c> gives: the
    /// list never changes instance as the highlight moves, so only the row itself can repaint.</summary>
    [ObservableProperty] private bool _isSelected;
}

/// <summary>
/// <b>Census 4.17 clause (1) — the "Convert Memorandum" chooser.</b> The vendor's TallyPrime page
/// (<c>help.tallysolutions.com/memorandum-voucher/</c>, last updated 2026-10-22, read by content) converts a memo by
/// <i>"changing the voucher type and entering the required amount"</i>. Before this, the shell's convert verb
/// hard-coded the Journal base type, so a memo could never become the Payment the vendor's own worked example
/// shows. This overlay is where the operator CHOOSES the type (any active accounting voucher type, user series
/// included) and CONFIRMS or RE-ENTERS the amount; Enter then raises the existing Y/N confirmation, which names
/// the chosen type.
///
/// <para>🔴 <b>THE OVERLAY AND ITS KEYS ARE OURS</b> (IV-428): the vendor's route is "drill into the memo, change the
/// type, enter the amount" inside voucher alteration, which this build does not offer for a type change. The
/// capability (choose type + amount) is cloned; the surface is a documented divergence.</para>
/// </summary>
public sealed partial class ConvertMemorandumViewModel : ViewModelBase
{
    private int _selectedIndex;

    public ConvertMemorandumViewModel(Company company, Voucher memo, string memoLabel)
    {
        ArgumentNullException.ThrowIfNull(company);
        Memo = memo ?? throw new ArgumentNullException(nameof(memo));
        MemoLabel = memoLabel ?? string.Empty;
        CanEditAmount = LedgerService.AdmitsAmountChange(memo);
        _amountText = memo.TotalDebit.Amount.ToString("0.00", CultureInfo.InvariantCulture);

        foreach (var type in TargetTypes(company))
            Targets.Add(new ConvertMemorandumTarget(type));

        // The default highlight is the Journal series the verb converted into before the operator could choose —
        // so C, Enter, Y still does exactly what it always did, and choosing differently is one arrow away.
        var journal = VoucherTypeResolver.ResolveForEntry(company, VoucherBaseType.Journal);
        var start = Targets.ToList().FindIndex(t => ReferenceEquals(t.Type, journal));
        SelectedIndex = start < 0 ? 0 : start;
    }

    /// <summary>
    /// Every type a memorandum may become on <paramref name="company"/>: ACTIVE, not a specialised variant (a
    /// manufacturing journal or a POS till), of an accounting base kind
    /// (<see cref="LedgerService.IsConvertibleTargetBaseType"/>). An inactive type is never offered — the same
    /// rule every entry route applies — and the engine refuses one again if a caller bypasses this list.
    /// </summary>
    public static IReadOnlyList<VoucherType> TargetTypes(Company company)
    {
        ArgumentNullException.ThrowIfNull(company);
        return company.VoucherTypes
            .Where(t => t.IsActive && LedgerService.IsConvertibleTargetBaseType(t.BaseType)
                        && !VoucherTypeResolver.IsSpecialisedVariant(t))
            .OrderBy(t => (int)t.BaseType)
            .ThenBy(t => t.IsPredefined ? 0 : 1)
            .ThenBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>The memorandum being converted.</summary>
    public Voucher Memo { get; }

    /// <summary>"Memorandum No. 1 dated 01-Apr-2026" — the heading line.</summary>
    public string MemoLabel { get; }

    /// <summary>The offered target types, in base-kind order.</summary>
    public ObservableCollection<ConvertMemorandumTarget> Targets { get; } = new();

    /// <summary>The amount box. Pre-filled with the memo's own total; editable only when
    /// <see cref="CanEditAmount"/>.</summary>
    [ObservableProperty] private string _amountText;

    /// <summary>A reason Enter was refused (a bad amount), shown inside the overlay; empty otherwise.</summary>
    [ObservableProperty] private string _error = string.Empty;

    /// <summary>True when the memo is a plain two-line entry, so both legs can take a re-entered amount.</summary>
    public bool CanEditAmount { get; }

    /// <summary>Shown under the amount box when it is read-only, so a locked box is never a mystery.</summary>
    public string AmountNote => CanEditAmount
        ? "Enter the actual amount; both legs take it."
        : "This memorandum has more than two lines or carries allocations, so it converts at its own amount.";

    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            if (Targets.Count == 0) { _selectedIndex = -1; return; }
            var clamped = Math.Clamp(value, 0, Targets.Count - 1);
            _selectedIndex = clamped;
            for (var i = 0; i < Targets.Count; i++) Targets[i].IsSelected = i == clamped;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Selected));
        }
    }

    /// <summary>The highlighted target, or null when the company offers none.</summary>
    public ConvertMemorandumTarget? Selected =>
        _selectedIndex >= 0 && _selectedIndex < Targets.Count ? Targets[_selectedIndex] : null;

    public void MoveDown() => SelectedIndex = _selectedIndex + 1;

    public void MoveUp() => SelectedIndex = _selectedIndex - 1;

    /// <summary>
    /// Reads the amount box. Returns false (with a reason) for anything that is not a positive, paisa-exact rupee
    /// amount; a locked box always yields the memo's own total.
    /// </summary>
    public bool TryReadAmount(out Money amount, out string error)
    {
        error = string.Empty;
        if (!CanEditAmount)
        {
            amount = Memo.TotalDebit;
            return true;
        }

        if (!decimal.TryParse((AmountText ?? string.Empty).Trim(),
                NumberStyles.AllowDecimalPoint | NumberStyles.AllowThousands,
                CultureInfo.InvariantCulture, out var value))
        {
            amount = Money.Zero;
            error = "Enter the amount as a number, e.g. 2499.99.";
            return false;
        }

        amount = Money.FromRupees(value);
        if (value <= 0m)
        {
            error = "The amount must be greater than zero.";
            return false;
        }
        if (!amount.IsPaisaExact)
        {
            error = "The amount must be exact to the paisa (at most two decimals).";
            return false;
        }
        return true;
    }
}
