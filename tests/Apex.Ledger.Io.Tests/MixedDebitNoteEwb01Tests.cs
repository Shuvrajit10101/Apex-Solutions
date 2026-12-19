using System.Text.Json;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Services;

namespace Apex.Ledger.Io.Tests;

/// <summary>
/// <b>IV-496 (wave 16, track ld) — the EWB-01 of a debit note that mixes goods with a value-only price revision.</b>
/// The e-Way Bill covers the goods on the truck (CGST Rule 138(1) and Explanation 2; the e-Way Bill portal's FAQ:
/// "Consignment value and HSN needs to be determined for goods only not for services as only the goods are in
/// movement"). Before the fix the revision went out as a second item of <c>quantity 0</c> and its value and tax inflated
/// every head total. Read off the emitted bytes.
///
/// <para>2 Pumps at ₹27,345.67 = ₹54,691.34, IGST 18% ₹9,844.44, ₹64,535.78 in all, beside a ₹41,003.47 revision of the
/// same Pump (the note posts one ₹17,225.07 IGST leg on ₹95,694.81).</para>
/// </summary>
public sealed class MixedDebitNoteEwb01Tests
{
    private static readonly DateOnly FyStart = new(2025, 4, 1);
    private static readonly DateOnly NoteDate = new(2025, 6, 3);

    private static Domain.Ledger Add(Company c, string name, string group, bool dr)
    {
        var l = new Domain.Ledger(Guid.NewGuid(), name, c.FindGroupByName(group)!.Id, Money.Zero, dr);
        c.AddLedger(l);
        return l;
    }

    private static JsonElement Ewb01(bool interState, bool withRevision)
    {
        var c = CompanyFactory.CreateSeeded("Mixed Note EWB Co", FyStart);
        new GstService(c).EnableGst(new GstConfig
        {
            HomeStateCode = "27", Gstin = "27AAPFU0939F1ZV", RegistrationType = GstRegistrationType.Regular,
            ApplicableFrom = FyStart, Periodicity = GstReturnPeriodicity.Monthly,
            EWayBillEnabled = true, EWayApplicableFrom = FyStart, EWayIntraStateApplicable = true,
        });
        var inv = new InventoryService(c);
        var pump = inv.CreateStockItem(
            "Pump", inv.CreateStockGroup("Goods").Id, inv.CreateSimpleUnit("Nos", "Numbers", unitQuantityCode: "NOS").Id);
        pump.Gst = new StockItemGstDetails { HsnSac = "841370", Taxability = GstTaxability.Taxable, RateBasisPoints = 1800 };
        inv.AddOpeningBalance(pump.Id, c.MainLocation!.Id, 7m, Money.FromRupees(8_113.29m));
        var sales = Add(c, "Sales", "Sales Accounts", false);
        var party = Add(c, "Buyer", "Sundry Debtors", true);
        var state = interState ? "24" : "27";
        party.PartyGst = new PartyGstDetails
        { RegistrationType = GstRegistrationType.Regular, Gstin = state + "AAACR5055K1Z5", StateCode = state };

        var rows = new List<VoucherInventoryLine>
        { new(pump.Id, c.MainLocation!.Id, 2m, new Money(27_345.67m), StockDirection.Outward) };
        if (withRevision)
            rows.Add(new(pump.Id, c.MainLocation!.Id, 0m, new Money(41_003.47m), StockDirection.Outward));
        var value = new Money(rows.Sum(r => r.Value.Amount));
        var tax = new GstService(c).ComputeInvoiceTax(
            rows.Select(r => new GstService.TaxableLine(r.Value, 1800)).ToList(), interState, GstTaxDirection.Output);
        var lines = new List<EntryLine>
        { new(party.Id, value + tax.TotalTax, DrCr.Debit), new(sales.Id, value, DrCr.Credit) };
        lines.AddRange(tax.TaxLines);
        var note = new LedgerService(c).Post(new Voucher(Guid.NewGuid(),
            c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.DebitNote).Id, NoteDate, lines,
            partyId: party.Id, inventoryLines: rows));

        var record = new EWayBillService(c).PrepareRecord(note, NoteDate);
        using var json = JsonDocument.Parse(EWayBillJson.BuildEwb01(c, note, record));
        return json.RootElement.Clone();
    }

    [Fact]
    public void The_revision_is_neither_an_item_nor_part_of_any_total()
    {
        var root = Ewb01(interState: true, withRevision: true);

        var item = Assert.Single(root.GetProperty("itemList").EnumerateArray().ToList());
        Assert.Equal(2m, item.GetProperty("quantity").GetDecimal());
        Assert.Equal("NOS", item.GetProperty("qtyUnit").GetString());
        Assert.Equal(54_691.34m, item.GetProperty("taxableAmount").GetDecimal());
        Assert.Equal(18m, item.GetProperty("igstRate").GetDecimal());

        Assert.Equal(54_691.34m, root.GetProperty("totalValue").GetDecimal());
        Assert.Equal(9_844.44m, root.GetProperty("igstValue").GetDecimal());
        Assert.Equal(0m, root.GetProperty("otherValue").GetDecimal());
        Assert.Equal(64_535.78m, root.GetProperty("totInvValue").GetDecimal());
    }

    /// <summary>The whole payload, both ways round, is what the goods alone would have declared.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_payload_is_the_one_the_goods_alone_would_declare(bool interState) =>
        Assert.Equal(
            Ewb01(interState, withRevision: false).GetRawText(),
            Ewb01(interState, withRevision: true).GetRawText());
}
