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

    // ------------------------------------------------ IV-496: a note that mixes goods with a price revision

    /// <summary>Posts one inter-state debit note through the ledger engine, the tax computed by the GST engine over
    /// (item, quantity, rate-or-amount) rows; quantity 0 is a value-only row.</summary>
    private static Voucher PostMixed(Fx f, params (StockItem Item, decimal Qty, decimal Rate)[] rows)
    {
        var gst = new GstService(f.C);
        var inventory = rows.Select(r => new VoucherInventoryLine(
            r.Item.Id, f.GodownId, r.Qty, new Money(r.Rate), StockDirection.Outward)).ToList();
        var taxable = new List<GstService.TaxableLine>();
        for (var i = 0; i < rows.Length; i++)
        {
            var res = gst.ResolveRate(rows[i].Item, null, NoteDate);
            if (res.IsTaxable)
                taxable.Add(new(inventory[i].Value, res.RateBasisPoints,
                    gst.ResolveCess(rows[i].Item, null, NoteDate, rows[i].Qty)));
        }
        var tax = gst.ComputeInvoiceTax(taxable, interState: true, GstTaxDirection.Output);
        var value = new Money(inventory.Sum(l => l.Value.Amount));
        var taxTotal = new Money(tax.TaxLines.Sum(l => l.Amount.Amount));
        var lines = new List<EntryLine>
        {
            new(f.PartyId, value + taxTotal, DrCr.Debit),
            new(f.SalesId, value, DrCr.Credit),
        };
        lines.AddRange(tax.TaxLines);
        return new LedgerService(f.C).Post(new Voucher(Guid.NewGuid(), f.DebitNoteTypeId, NoteDate, lines,
            partyId: f.PartyId, inventoryLines: inventory));
    }

    private static StockItem Item(Fx f, string name, StockItemGstDetails gst)
    {
        var inv = new InventoryService(f.C);
        var item = inv.CreateStockItem(name, f.C.FindStockItem(f.WidgetId)!.StockGroupId,
            f.C.FindStockItem(f.WidgetId)!.BaseUnitId);
        item.Gst = gst;
        return item;
    }

    /// <summary>
    /// One Widget at ₹9,311.13 (₹10,987.13 with tax) beside a ₹41,003.47 price revision. Only the Widget travels, so the
    /// consignment is under ₹50,000 and no e-Way Bill is required; the whole note (₹59,371.23) used to be tested.
    /// </summary>
    [Fact]
    public void A_price_revision_beside_goods_does_not_push_the_consignment_over_the_threshold()
    {
        var f = Build();
        var widget = f.C.FindStockItem(f.WidgetId)!;
        var note = PostMixed(f, (widget, 1m, 9_311.13m), (widget, 0m, 41_003.47m));
        var svc = new EWayBillService(f.C);

        Assert.Equal(10_987.13m, svc.ConsignmentValue(note).Amount);
        Assert.Equal(EWayCoverage.NotRequired, svc.CoverageOf(note));
        Assert.Throws<InvalidOperationException>(() => svc.PrepareRecord(note, NoteDate));
    }

    /// <summary>
    /// Two rate groups and an ad-valorem cess. Goods: one Car ₹60,123.45 @ 28% + 12% cess. Revisions: the same Car
    /// ₹7,001.11 and a Widget ₹3,333.33 @ 18%. The record keeps 60,123.45 + 16,834.57 IGST + 7,214.81 cess (the Car's
    /// own 12%, of the posted ₹8,054.95) = ₹84,172.83; the 18% group leaves entirely.
    /// </summary>
    [Fact]
    public void Each_rate_group_and_its_cess_lose_only_what_the_price_revision_bore()
    {
        var f = Build();
        var widget = f.C.FindStockItem(f.WidgetId)!;
        var car = Item(f, "Car", new StockItemGstDetails
        {
            HsnSac = "870323", Taxability = GstTaxability.Taxable, RateBasisPoints = 2800,
            CessApplicable = true, CessValuationMode = CessValuationMode.AdValorem, CessRateBasisPoints = 1200,
        });
        var note = PostMixed(f, (car, 1m, 60_123.45m), (car, 0m, 7_001.11m), (widget, 0m, 3_333.33m));

        var record = new EWayBillService(f.C).PrepareRecord(note, NoteDate);
        Assert.Equal(8_417_283L, record.ConsignmentValuePaisa);
    }

    /// <summary>A per-unit cess follows quantity, so the revision bore none and the goods keep all of it: 3 × ₹18,333.52
    /// = ₹55,000.56, IGST ₹15,400.16 (28% of it; the posted ₹17,577.93 taken pro rata is ₹15,400.15) and 3 × ₹101.01 =
    /// ₹303.03.</summary>
    [Fact]
    public void A_per_unit_cess_stays_whole_on_the_goods()
    {
        var f = Build();
        var drum = Item(f, "Drum", new StockItemGstDetails
        {
            HsnSac = "240110", Taxability = GstTaxability.Taxable, RateBasisPoints = 2800,
            CessApplicable = true, CessValuationMode = CessValuationMode.Specific, CessPerUnit = new Money(101.01m),
        });
        var note = PostMixed(f, (drum, 3m, 18_333.52m), (drum, 0m, 7_777.77m));
        var value = new EWayBillService(f.C).ConsignmentValue(note).Amount;
        Assert.Equal(55_000.56m + 15_400.16m + 303.03m, value);
    }

    /// <summary>Exempt goods beside a taxable revision: the only tax on the note is the revision's, so the goods are
    /// valued off their own line, exactly as an exempt-only movement already is.</summary>
    [Fact]
    public void Exempt_goods_beside_a_taxable_revision_are_valued_as_the_goods_alone()
    {
        var f = Build();
        var milk = Item(f, "Milk", new StockItemGstDetails { HsnSac = "040110", Taxability = GstTaxability.Exempt });
        var widget = f.C.FindStockItem(f.WidgetId)!;
        var note = PostMixed(f, (milk, 3m, 20_370.37m), (widget, 0m, 5_000.01m));
        Assert.Equal(61_111.11m, new EWayBillService(f.C).ConsignmentValue(note).Amount);
    }

    /// <summary>The revision's GST rate is changed after a two-rate note is posted, so its share of the posted tax is no
    /// longer known. Nothing is guessed onto the document: preparing it is refused, naming the item.</summary>
    [Fact]
    public void A_revision_whose_rate_no_longer_matches_the_note_is_refused_by_name()
    {
        var f = Build();
        var widget = f.C.FindStockItem(f.WidgetId)!;
        var car = Item(f, "Car", new StockItemGstDetails
        { HsnSac = "870323", Taxability = GstTaxability.Taxable, RateBasisPoints = 2800 });
        var note = PostMixed(f, (car, 1m, 60_123.45m), (widget, 0m, 3_333.33m));
        widget.Gst = new StockItemGstDetails { HsnSac = "847130", Taxability = GstTaxability.Taxable, RateBasisPoints = 500 };

        var ex = Assert.Throws<InvalidOperationException>(
            () => new EWayBillService(f.C).PrepareRecord(note, NoteDate));
        Assert.Contains("'Widget' is a value-only price revision", ex.Message);
        Assert.Empty(f.C.EWayBillRecords);
    }
}
