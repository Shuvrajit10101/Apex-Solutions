using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Reports;
using Apex.Ledger.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using DomainLedger = Apex.Ledger.Domain.Ledger;

namespace Apex.Desktop.ViewModels;

/// <summary>
/// <b>Additional ledgers under the items of a Sales item invoice</b> (T2-238 (2), wave 20, track qb; census 6.5; IV-631).
/// </summary>
/// <remarks>
/// <para><b>Vendor, opened by content 2026-12-24.</b> <c>help.tallysolutions.com/tcs-transactions-tally/</c> (last updated
/// November 18, 2026), "Record GST Sales with TCS Using Additional Ledgers": "Use additional ledgers when you need to record
/// items such as discounts or freight charges and calculate GST and TCS on them", then "Enter the Stock Item details" and
/// "Select the required income ledgers". <c>help.tallysolutions.com/sales-of-goods-services/</c> (last updated December 3,
/// 2026), item invoice: "Select the additional charges ledger created under Indirect Expenses, if any."</para>
/// <para><b>One rule for every charge.</b> A keyed row and a voucher class's Additional Accounting Entry are the same supply,
/// so both reach the GST and the TCS computation through <see cref="ItemInvoiceCharges"/>.</para>
/// <para><b>Ours (IV-631).</b> The rows are offered on a Sales voucher only; a row is a charge, so its amount is greater than
/// zero (a discount is refused by name, not posted untaxed); and the tax ledgers are derived, never picked.</para>
/// </remarks>
public sealed partial class VoucherEntryViewModel
{
    /// <summary>True where the additional-ledger rows are offered: a Sales voucher entered as an item invoice.</summary>
    public bool ShowItemLedgers => IsItemInvoice && _type.BaseType == VoucherBaseType.Sales;

    /// <summary>The ledgers a row picks from. One live list shared by every row, so a ledger created with Alt+C appears.</summary>
    public ObservableCollection<DomainLedger> ItemLedgerChoices { get; } = new();

    /// <summary>The additional-ledger rows (ledger and amount); always one blank row at the end.</summary>
    public ObservableCollection<AdditionalCostRowViewModel> ItemLedgers { get; } = new();

    /// <summary>The total of the complete additional-ledger rows.</summary>
    [ObservableProperty] private string _itemLedgerTotalText = "0.00";

    /// <summary>
    /// Whether a ledger can stand under the items: an income or expense ledger that is not the stock value itself (Sales
    /// Accounts, Purchase Accounts, Stock-in-Hand), not a tax ledger, and not one the invoice round-off posts to.
    /// </summary>
    private bool IsItemLedgerChoice(DomainLedger ledger)
    {
        if (ledger.GstClassification is not null || ledger.TdsTcsClassification is not null) return false;
        if (_company.FindGroup(ledger.GroupId) is not { } group) return false;
        if (!ClassificationRules.IsProfitAndLossGroup(group, _company)
            || ClassificationRules.IsDutiesAndTaxesLedger(ledger, _company)
            || IsStockLegLedgerOfFamily(ledger, purchaseFamily: false)
            || IsStockLegLedgerOfFamily(ledger, purchaseFamily: true)) return false;
        return !VoucherClassPosting.RoundOffLedgerIds(_company, _type).Contains(ledger.Id);
    }

    /// <summary>Brings <see cref="ItemLedgerChoices"/> in line with the company's ledgers without clearing it: a cleared
    /// source would make every bound picker write a null selection back into its row.</summary>
    private void RefreshItemLedgerChoices()
    {
        var wanted = _company.Ledgers.Where(IsItemLedgerChoice)
            .OrderBy(l => l.Name, StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var gone in ItemLedgerChoices.Except(wanted).ToList()) ItemLedgerChoices.Remove(gone);
        for (var i = 0; i < wanted.Count; i++)
        {
            if (i < ItemLedgerChoices.Count && ReferenceEquals(ItemLedgerChoices[i], wanted[i])) continue;
            var at = ItemLedgerChoices.IndexOf(wanted[i]);
            if (at >= 0) ItemLedgerChoices.Move(at, i);
            else ItemLedgerChoices.Insert(i, wanted[i]);
        }
    }

    /// <summary>Adds a blank additional-ledger row.</summary>
    public AdditionalCostRowViewModel AddItemLedgerRow()
    {
        var row = new AdditionalCostRowViewModel(ItemLedgerChoices, OnItemLedgerChanged)
        {
            ShowLineNarration = InvoiceLegNarrationFieldsOn,   // census 5.11 wave 8 (IV-235)
        };
        ItemLedgers.Add(row);
        return row;
    }

    /// <summary>Removes one additional-ledger row (a blank one always remains) and recomputes the invoice.</summary>
    public void RemoveItemLedgerRow(AdditionalCostRowViewModel row)
    {
        ItemLedgers.Remove(row);
        OnItemLedgerChanged();
    }

    private void OnItemLedgerChanged()
    {
        if (ItemLedgers.Count == 0 || !ItemLedgers[^1].IsBlank) AddItemLedgerRow();
        RecalculateItemInvoice();
    }

    /// <summary>The complete additional-ledger rows; none where the rows are not offered.</summary>
    private IEnumerable<(DomainLedger Ledger, Money Amount, string? Narration)> KeyedItemLedgers() =>
        ShowItemLedgers
            ? ItemLedgers.Where(r => r.IsComplete)
                .Select(r => (r.SelectedLedger!, new Money(r.ParsedAmount!.Value), r.ToLineNarration()))
            : [];

    private decimal ItemLedgersTotal() => KeyedItemLedgers().Sum(r => r.Amount.Amount);

    /// <summary>
    /// Every charge on this item invoice besides the goods: the voucher class's charge legs (never its round-off, which is
    /// taken after the tax), then the keyed additional-ledger rows. The one list the GST and the TCS are computed over.
    /// </summary>
    private IEnumerable<(DomainLedger Ledger, Money Amount)> ItemInvoiceCharges()
    {
        foreach (var leg in ClassChargeLegsOnScreen())
            if (_company.FindLedger(leg.LedgerId) is { } ledger)
                yield return (ledger, leg.Amount);
        foreach (var row in KeyedItemLedgers()) yield return (row.Ledger, row.Amount);
    }

    /// <summary>
    /// Whether a charge on this ledger bears GST: it has a GST block of its own, or (T2-238 (3), IV-630) it has none and its
    /// group or the company declares a service SAC for it, which is the ledger the accounting invoice taxes and GSTR-1
    /// files (<see cref="Gstr1.IsNoBlockServiceLedger"/>, IV-368). Any other ledger was not enabled for GST and stays untaxed.
    /// </summary>
    private bool ChargeBearsGst(DomainLedger ledger) =>
        ledger.SalesPurchaseGst is not null || Gstr1.IsNoBlockServiceLedger(_company, ledger);

    /// <summary>
    /// The sales ledger(s) an item line's value posts to, for the TCS nature a ledger declares (IV-629): the one value
    /// ledger, or, under a class that splits the value across several, each of them with its share. Without this a split
    /// class on TCS sales ledgers has no single ledger to ask (<see cref="GstAnchorLedger"/> is null) and collects nothing.
    /// <para>The class posts one split of the invoice's whole item value, so a line's share is what it adds to that split
    /// after the <paramref name="before"/> already on the lines above it: the shares then add up to the posted legs, which
    /// shares rounded line by line do not (a paisa over can be a rupee of TCS).</para>
    /// </summary>
    private IEnumerable<(DomainLedger? Ledger, Money Value)> TcsValueShares(Money before, Money lineValue)
    {
        if (ActiveVoucherClass is not { LedgerAllocations.Count: > 1 } split) return [(GstAnchorLedger, lineValue)];
        var above = VoucherClassPosting.Allocate(split, before).ToLookup(a => a.LedgerId, a => a.Amount.Amount);
        return VoucherClassPosting.Allocate(split, new Money(before.Amount + lineValue.Amount))
            .GroupBy(a => a.LedgerId, a => a.Amount.Amount)
            .Select(g => (_company.FindLedger(g.Key), new Money(g.Sum() - above[g.Key].Sum())))
            .Where(s => s.Item2 != Money.Zero);
    }

    /// <summary>The first additional-ledger row that cannot post, in words; or null.</summary>
    private string? ItemLedgerRefusal()
    {
        if (!ShowItemLedgers) return null;
        foreach (var row in ItemLedgers.Where(r => !r.IsBlank))
        {
            if (row.SelectedLedger is { } picked && !IsItemLedgerChoice(picked))
                return $"'{picked.Name}' cannot be an additional ledger on an item invoice. Pick an income or expense ledger "
                     + "that is not a Sales, Purchase, tax or round-off ledger.";
            if (row.ParsedAmount is < 0m)
                return $"The additional ledger '{row.SelectedLedger?.Name ?? "(none)"}' has a negative amount. A row here is a "
                     + "charge; enter a discount in the item's Rate or Disc % so that the tax is computed on the reduced value.";
            if (!row.IsComplete)
                return "Every additional-ledger line needs a ledger and a paisa-exact amount greater than zero.";
        }
        return null;
    }

    /// <summary>
    /// Re-keys the additional-ledger rows of a posted Sales item invoice from the legs that are neither the value, the party
    /// nor the engine's tax. A leg that one of this type's voucher classes would post for this voucher's quantity (the same
    /// ledger, the same amount) is refused, as is a class round-off: the voucher does not record that a class wrote it, and a
    /// class charge follows the quantity where a keyed row does not.
    /// </summary>
    private string? RehydrateItemLedgers(Voucher voucher, List<EntryLine> legs)
    {
        if (legs.Count == 0) return null;
        var baseQuantity = voucher.InventoryLines.Sum(
            l => BaseQuantityOf(_company.FindStockItem(l.StockItemId), l.UnitId, l.BilledQuantity));
        var classLegs = _type.Classes.SelectMany(c => VoucherClassPosting.ChargeLegs(c, baseQuantity)).ToHashSet();
        var roundOff = VoucherClassPosting.RoundOffLedgerIds(_company, _type);
        ItemLedgers.Clear();
        AddItemLedgerRow();
        foreach (var leg in legs)
        {
            var name = _company.FindLedger(leg.LedgerId)?.Name ?? "an unknown ledger";
            if (roundOff.Contains(leg.LedgerId) || classLegs.Contains(new VoucherClassLeg(leg.LedgerId, leg.Amount)))
                return $"it carries a leg on '{name}' beside the sale, the party and the tax, which is the shape a voucher "
                     + "class's additional entry posts. This screen cannot re-key it and re-accepting would drop it; cancel and "
                     + "raise a fresh invoice under the same class.";
            if (ItemLedgerChoices.FirstOrDefault(l => l.Id == leg.LedgerId) is not { } ledger)
                return $"it carries a leg on '{name}', which is not a ledger the additional-ledger rows offer, so it cannot be "
                     + "re-keyed and re-accepting would drop it.";
            if (leg.BillAllocations.Count > 0 || leg.CostAllocations.Count > 0 || leg.BankAllocation is not null
                || leg.Forex is not null)
                return $"its leg on '{name}' carries a bill-wise, cost-centre, bank or currency detail the additional-ledger "
                     + "rows have no panel for, so re-accepting would drop it.";

            var row = ItemLedgers[^1];   // filling the blank row makes the change hook append the next one
            row.LineNarration = leg.Narration ?? string.Empty;
            row.AmountText = ExactDecimalText(leg.Amount.Amount);
            row.SelectedLedger = ledger;
        }
        return null;
    }
}
