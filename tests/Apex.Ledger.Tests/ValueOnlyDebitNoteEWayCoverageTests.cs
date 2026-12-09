using Apex.Ledger.Domain;
using Apex.Ledger.Services;
using Xunit;

namespace Apex.Ledger.Tests;

/// <summary>
/// <b>T2-176 follow-on (wave 16, track ld, IV-493) — a value-only price-revision debit note is not a movement of
/// goods.</b> The value-only line (no Quantity, no Rate; help.tallysolutions.com/increase-in-sale-value/: "Do not
/// specify Quantity and Rate.") moves no stock, yet it is an item line on a Debit Note, which
/// <see cref="EWayBillService.CoverageOf"/> counts as a goods-movement document. Before the fix a ₹59,374.80
/// inter-state price revision read <see cref="EWayCoverage.Required"/>, demanding an e-Way Bill for a truck that
/// never left. The control: the SAME note with the line keyed as one unit of goods is still Required, so the test
/// measures the value-only arm and not some other exclusion.
///
/// <para>Odd to the paisa: ₹50,317.63 @ 18% IGST = ₹9,057.17, a ₹59,374.80 consignment, over the flat ₹50,000.</para>
/// </summary>
public sealed class ValueOnlyDebitNoteEWayCoverageTests
{
    private static readonly DateOnly FyStart = new(2025, 4, 1);
    private static readonly DateOnly NoteDate = new(2025, 5, 7);
    private const decimal Taxable = 50_317.63m;
    private const decimal Igst = 9_057.17m;

    private sealed record Fx(Company C, Guid DebitNoteTypeId, Guid SalesId, Guid PartyId, Guid WidgetId, Guid GodownId);

    private static Domain.Ledger Add(Company c, string name, string group, bool dr)
    {
        var l = new Domain.Ledger(Guid.NewGuid(), name, c.FindGroupByName(group)!.Id, Money.Zero, dr);
        c.AddLedger(l);
        return l;
    }

    private static Fx Build()
    {
        var c = CompanyFactory.CreateSeeded("Value Only e-Way Co", FyStart);
        new GstService(c).EnableGst(new GstConfig
        {
            HomeStateCode = "27", Gstin = "27AAPFU0939F1ZV", RegistrationType = GstRegistrationType.Regular,
            ApplicableFrom = FyStart, Periodicity = GstReturnPeriodicity.Monthly,
            EWayBillEnabled = true, EWayApplicableFrom = FyStart,
        });
        var inv = new InventoryService(c);
        var widget = inv.CreateStockItem(
            "Widget", inv.CreateStockGroup("Goods").Id, inv.CreateSimpleUnit("Nos", "Numbers", unitQuantityCode: "NOS").Id);
        widget.Gst = new StockItemGstDetails { HsnSac = "847130", Taxability = GstTaxability.Taxable, RateBasisPoints = 1800 };
        var sales = Add(c, "Sales", "Sales Accounts", false);
        var party = Add(c, "Gujarat Buyer", "Sundry Debtors", true);
        party.PartyGst = new PartyGstDetails
        { RegistrationType = GstRegistrationType.Regular, Gstin = "24AAACR5055K1Z5", StateCode = "24" };
        return new Fx(c, c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.DebitNote).Id, sales.Id, party.Id,
            widget.Id, c.MainLocation!.Id);
    }

    private static Voucher Note(Fx f, decimal quantity) =>
        new(Guid.NewGuid(), f.DebitNoteTypeId, NoteDate,
            new[]
            {
                new EntryLine(f.PartyId, new Money(Taxable + Igst), DrCr.Debit),
                new EntryLine(f.SalesId, new Money(Taxable), DrCr.Credit),
                new EntryLine(f.SalesId, new Money(Igst), DrCr.Credit,
                    gst: new GstLineTax(GstTaxHead.Integrated, 1800, new Money(Taxable), isReverseCharge: false)),
            },
            partyId: f.PartyId,
            inventoryLines: new[] { new VoucherInventoryLine(f.WidgetId, f.GodownId, quantity, new Money(Taxable)) });

    [Fact]
    public void A_value_only_price_revision_debit_note_needs_no_e_way_bill()
    {
        var f = Build();
        var note = Note(f, 0m);
        Assert.True(Assert.Single(note.InventoryLines).IsValueOnly);
        Assert.Equal(EWayCoverage.NotApplicable, new EWayBillService(f.C).CoverageOf(note));
    }

    [Fact]
    public void Control_the_same_debit_note_carrying_one_unit_of_goods_still_needs_an_e_way_bill()
    {
        var f = Build();
        var note = Note(f, 1m);
        Assert.False(Assert.Single(note.InventoryLines).IsValueOnly);
        Assert.Equal(EWayCoverage.Required, new EWayBillService(f.C).CoverageOf(note));
    }
}
