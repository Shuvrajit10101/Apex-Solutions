using Apex.Ledger.Domain;
using Apex.Ledger.Services;

namespace Apex.Ledger.Reports;

/// <summary>
/// The charges on an item invoice that are no supply for GST: freight on a ledger with no GST block, say (T2-238 (4), wave
/// 20, track qb; IV-632). They are in what the party owes, so the printed invoice has to state them; without them its Grand
/// Total fell short of the party leg and the document printed as a plain voucher.
/// </summary>
public static class ItemInvoiceUntaxedCharges
{
    /// <summary>
    /// The income or expense legs, in posted order, on the side that adds to the document, that no other part of the invoice
    /// states: not the party, the stock value, tax, TDS or TCS, a service ledger's row, an additional cost of purchase or the
    /// round-off. Empty for a voucher with no stock lines.
    /// </summary>
    public static IEnumerable<(Domain.Ledger Ledger, Money Amount)> Of(Company company, Voucher voucher)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(voucher);
        if (!voucher.HasInventoryLines) yield break;

        var natural = Gstr1.NaturalServiceLegSide(company, voucher);
        var stated = ItemInvoiceTaxSplit.ServiceLedgerLegs(company, voucher).Select(l => l.Ledger.Id)
            .Concat(AdditionalCostApportionment.TrackedCostLegs(company, voucher).Select(l => l.Ledger.Id))
            .Concat(VoucherClassPosting.RoundOffLedgerIds(company, company.FindVoucherType(voucher.TypeId)))
            .ToHashSet();

        foreach (var line in voucher.Lines)
        {
            if (line.Side != natural || line.LedgerId == voucher.PartyId || line.HasGst || line.HasTds || line.HasTcs) continue;
            if (stated.Contains(line.LedgerId) || company.FindLedger(line.LedgerId) is not { } ledger) continue;
            if (company.FindGroup(ledger.GroupId) is not { } group || ItemInvoiceTaxSplit.IsStockLeg(company, ledger)) continue;
            if (!ClassificationRules.IsProfitAndLossGroup(group, company)) continue;
            yield return (ledger, line.Amount);
        }
    }
}
