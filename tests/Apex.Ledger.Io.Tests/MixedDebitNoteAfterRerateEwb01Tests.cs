using System.Text.Json;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Services;

namespace Apex.Ledger.Io.Tests;

/// <summary>
/// <b>T2-202 (wave 17, track md, IV-531) — what the e-Way Bill of a debit note mixing goods and a price revision states
/// when an item's GST details changed after posting, when only the revision bore cess, and when only the revision is
/// amended.</b> Read off the emitted EWB-01 bytes where a payload is written, and off the refusal where none may be.
/// </summary>
public sealed class MixedDebitNoteAfterRerateEwb01Tests
{
    private static readonly DateOnly FyStart = new(2025, 4, 1);
    private static readonly DateOnly NoteDate = new(2025, 6, 3);

    private readonly Company _c;
    private readonly Domain.Ledger _sales, _party;
    private readonly Guid _goods, _nos;

    public MixedDebitNoteAfterRerateEwb01Tests()
    {
        _c = CompanyFactory.CreateSeeded("Rerate EWB Co", FyStart);
        new GstService(_c).EnableGst(new GstConfig
        {
            HomeStateCode = "27", Gstin = "27AAPFU0939F1ZV", RegistrationType = GstRegistrationType.Regular,
            ApplicableFrom = FyStart, Periodicity = GstReturnPeriodicity.Monthly,
            EWayBillEnabled = true, EWayApplicableFrom = FyStart, EWayIntraStateApplicable = true,
        });
        var inv = new InventoryService(_c);
        _goods = inv.CreateStockGroup("Goods").Id;
        _nos = inv.CreateSimpleUnit("Nos", "Numbers", unitQuantityCode: "NOS").Id;
        _sales = Add("Sales", "Sales Accounts", false);
        _party = Add("Buyer", "Sundry Debtors", true);
        _party.PartyGst = new PartyGstDetails
        { RegistrationType = GstRegistrationType.Regular, Gstin = "24AAACR5055K1Z5", StateCode = "24" };
    }

    private Domain.Ledger Add(string name, string group, bool dr)
    {
        var l = new Domain.Ledger(Guid.NewGuid(), name, _c.FindGroupByName(group)!.Id, Money.Zero, dr);
        _c.AddLedger(l);
        return l;
    }

    private static StockItemGstDetails Rate(int bp, int? cessBp = null, GstTaxability taxability = GstTaxability.Taxable) => new()
    {
        HsnSac = "841370", Taxability = taxability, RateBasisPoints = bp, CessApplicable = cessBp is not null,
        CessValuationMode = cessBp is null ? null : CessValuationMode.AdValorem, CessRateBasisPoints = cessBp,
    };

    private StockItem Item(string name, StockItemGstDetails gst)
    {
        var item = new InventoryService(_c).CreateStockItem(name, _goods, _nos);
        item.Gst = gst;
        return item;
    }

    /// <summary>Quantity 0 is a value-only row; the tax is the posting engine's.</summary>
    private Voucher Post(params (StockItem Item, decimal Qty, decimal Rate)[] rows)
    {
        var gst = new GstService(_c);
        var lines = rows.Select(r => new VoucherInventoryLine(r.Item.Id, _c.MainLocation!.Id, r.Qty, new Money(r.Rate),
            StockDirection.Outward)).ToList();
        var taxable = rows.Select((r, i) => (Line: lines[i], r.Item, r.Qty, Gst: gst.ResolveRate(r.Item, null, NoteDate)))
            .Where(r => r.Gst.IsTaxable)
            .Select(r => new GstService.TaxableLine(r.Line.Value, r.Gst.RateBasisPoints,
                gst.ResolveCess(r.Item, null, NoteDate, r.Qty))).ToList();
        var tax = gst.ComputeInvoiceTax(taxable, interState: true, GstTaxDirection.Output);
        var value = new Money(lines.Sum(l => l.Value.Amount));
        var entries = new List<EntryLine>
        {
            new(_party.Id, value + new Money(tax.TaxLines.Sum(l => l.Amount.Amount)), DrCr.Debit),
            new(_sales.Id, value, DrCr.Credit),
        };
        entries.AddRange(tax.TaxLines);
        return new LedgerService(_c).Post(new Voucher(Guid.NewGuid(),
            _c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.DebitNote).Id, NoteDate, entries,
            partyId: _party.Id, inventoryLines: lines));
    }

    private JsonElement Ewb01(Voucher note)
    {
        var record = new EWayBillService(_c).PrepareRecord(note, NoteDate);
        using var json = JsonDocument.Parse(EWayBillJson.BuildEwb01(_c, note, record));
        return json.RootElement.Clone();
    }

    private static (decimal Value, decimal Igst, decimal Total) Heads(JsonElement root) =>
        (root.GetProperty("totalValue").GetDecimal(), root.GetProperty("igstValue").GetDecimal(),
            root.GetProperty("totInvValue").GetDecimal());

    /// <summary>L1. One rate group, then the revision's item is made Exempt. The posted group is the whole note, so the
    /// goods are known: ₹51,311.13 + IGST ₹9,236.00. It used to state the revision's ₹41,003.47 too.</summary>
    [Fact]
    public void A_revision_exempted_after_posting_is_still_left_out()
    {
        var pump = Item("Pump", Rate(1800));
        var kit = Item("Kit", Rate(1800));
        var note = Post((pump, 1m, 51_311.13m), (kit, 0m, 41_003.47m));
        kit.Gst = Rate(0, taxability: GstTaxability.Exempt);

        Assert.Equal((51_311.13m, 9_236.00m, 60_547.13m), Heads(Ewb01(note)));
    }

    /// <summary>One rate group, then the revision's item is re-rated: a single posted group needs no rate to be found.</summary>
    [Fact]
    public void A_revision_re_rated_on_a_single_rate_note_is_still_left_out()
    {
        var pump = Item("Pump", Rate(1800));
        var kit = Item("Kit", Rate(1800));
        var note = Post((pump, 1m, 51_311.13m), (kit, 0m, 41_003.47m));
        kit.Gst = Rate(500);

        Assert.Equal((51_311.13m, 9_236.00m, 60_547.13m), Heads(Ewb01(note)));
    }

    /// <summary>One rate group with exempt goods beside it, then the revision's item is re-rated to 0%. The posted group is
    /// still the 18% lines, so the re-rated line is counted in it and the goods are known; it is not set aside as a line
    /// that posted no tax.</summary>
    [Fact]
    public void A_revision_re_rated_to_zero_beside_exempt_goods_is_still_left_out()
    {
        var pump = Item("Pump", Rate(1800));
        var milk = Item("Milk", Rate(0, taxability: GstTaxability.Exempt));
        var kit = Item("Kit", Rate(1800));
        var note = Post((pump, 1m, 51_311.13m), (milk, 1m, 10_203.07m), (kit, 0m, 41_003.47m));
        kit.Gst = Rate(0);

        Assert.Equal((51_311.13m, 9_236.00m, 60_547.13m), Heads(Ewb01(note)));
    }

    /// <summary>L1. Two rate groups, then the 18% revision's item is re-rated to 28%, a rate the note also carries. Its
    /// share was taken out of the wrong group and the bill under-stated; it is refused by name.</summary>
    [Fact]
    public void A_revision_re_rated_onto_another_posted_rate_is_refused_by_name()
    {
        var car = Item("Car", Rate(2800));
        var kit = Item("Kit", Rate(1800));
        var note = Post((car, 1m, 60_123.45m), (Item("Pump", Rate(1800)), 1m, 5_001.11m), (kit, 0m, 3_333.33m));
        kit.Gst = Rate(2800);

        var ex = Assert.Throws<InvalidOperationException>(() => new EWayBillService(_c).PrepareRecord(note, NoteDate));
        Assert.Contains("'Kit' is a value-only price revision", ex.Message);
        Assert.Empty(_c.EWayBillRecords);
        // The threshold test must not under-read while the figure is unknown: the whole note.
        Assert.Equal(60_123.45m + 16_834.57m + 8_334.44m + 1_500.20m, new EWayBillService(_c).ConsignmentValue(note).Amount);
    }

    /// <summary>The goods' own item made exempt after posting: the revision cannot be told apart either way.</summary>
    [Fact]
    public void Goods_exempted_after_posting_refuse_the_bill()
    {
        var pump = Item("Pump", Rate(1800));
        var kit = Item("Kit", Rate(1800));
        var note = Post((pump, 1m, 60_111.13m), (kit, 0m, 41_003.47m));
        pump.Gst = Rate(0, taxability: GstTaxability.Exempt);

        Assert.Throws<InvalidOperationException>(() => new EWayBillService(_c).PrepareRecord(note, NoteDate));
    }

    /// <summary>The revision's cess is changed after posting: its share of the posted cess is no longer known.</summary>
    [Fact]
    public void A_revision_whose_cess_changed_after_posting_is_refused_by_name()
    {
        var car = Item("Car", Rate(2800, 1200));
        var kit = Item("Kit", Rate(2800, 1200));
        var note = Post((car, 1m, 60_123.45m), (kit, 0m, 3_333.33m));
        kit.Gst = Rate(2800, 500);

        var ex = Assert.Throws<InvalidOperationException>(() => new EWayBillService(_c).PrepareRecord(note, NoteDate));
        Assert.Contains("'Kit' is a value-only price revision", ex.Message);
    }

    /// <summary>A bill prepared first and written after the re-rate is refused by the writer, not written wrong.</summary>
    [Fact]
    public void The_writer_refuses_a_note_re_rated_after_its_record_was_prepared()
    {
        var car = Item("Car", Rate(2800));
        var kit = Item("Kit", Rate(1800));
        var note = Post((car, 1m, 60_123.45m), (kit, 0m, 3_333.33m));
        var record = new EWayBillService(_c).PrepareRecord(note, NoteDate);
        kit.Gst = Rate(2800);

        var ex = Assert.Throws<InvalidOperationException>(() => EWayBillJson.BuildEwb01(_c, note, record));
        Assert.Contains("'Kit'", ex.Message);
    }

    /// <summary>L2. Goods without cess beside a revision with 12% cess at the same GST rate: the payload is the one the
    /// goods alone declare. It used to carry <c>cessRate</c> 12 and <c>cessValue</c> 0.</summary>
    [Fact]
    public void Goods_without_cess_declare_no_cess_rate_beside_a_revision_that_bore_one()
    {
        var pump = Item("Pump", Rate(2800));
        var car = Item("Car", Rate(2800, 1200));
        var root = Ewb01(Post((pump, 1m, 60_123.45m), (car, 0m, 7_001.11m)));

        var item = Assert.Single(root.GetProperty("itemList").EnumerateArray().ToList());
        Assert.Equal(0m, item.GetProperty("cessRate").GetDecimal());
        Assert.Equal(0m, root.GetProperty("cessValue").GetDecimal());
        Assert.Equal((60_123.45m, 16_834.57m, 76_958.02m), Heads(root));
    }

    /// <summary>L3. The goods' figures do not move by a paisa as the revision beside them is amended through 300 amounts,
    /// and equal the goods alone. Taken pro rata they drifted by up to two.</summary>
    [Fact]
    public void Amending_only_the_revision_never_moves_the_goods()
    {
        var car = Item("Car", Rate(1800, 100));
        var svc = new EWayBillService(_c);
        var alone = svc.ConsignmentValue(Post((car, 3m, 20_123.45m))).Amount;
        Assert.Equal(60_370.35m + 10_866.66m + 603.70m, alone);

        for (var i = 1; i <= 300; i++)
            Assert.Equal(alone, svc.ConsignmentValue(Post((car, 3m, 20_123.45m), (car, 0m, 7.01m * i))).Amount);
    }

    /// <summary>With the Taxable + Exempt basis the exempt goods are added, and the taxable revision is not mistaken for
    /// one of them: 10,203.07 exempt + 51,311.13 + 9,236.00.</summary>
    [Fact]
    public void The_taxable_plus_exempt_basis_adds_the_exempt_goods_and_not_the_revision()
    {
        _c.Gst!.ConsignmentBasis = EWayConsignmentBasis.TaxablePlusExempt;
        var pump = Item("Pump", Rate(1800));
        var milk = Item("Milk", Rate(0, taxability: GstTaxability.Exempt));
        var note = Post((pump, 1m, 51_311.13m), (milk, 1m, 10_203.07m), (pump, 0m, 41_003.47m));

        Assert.Equal(70_750.20m, new EWayBillService(_c).ConsignmentValue(note).Amount);
    }

    /// <summary>An item taxable at 0% posts no tax leg. Nothing on a master changed here, so the bill is neither refused
    /// nor over-stated: the goods at 18% alone, whether the 0% line is goods or is itself the revision, and whether the
    /// note posted one rate group or two.</summary>
    [Fact]
    public void A_zero_rated_taxable_line_does_not_stop_the_split()
    {
        var pump = Item("Pump", Rate(1800));
        var salt = Item("Salt", Rate(0));
        var kit = Item("Kit", Rate(1800));
        var pipe = Item("Pipe", Rate(500));

        var goodsAtZero = Post((pump, 1m, 51_311.13m), (salt, 1m, 1_000.07m), (kit, 0m, 41_003.47m));
        Assert.Equal((51_311.13m, 9_236.00m, 60_547.13m), Heads(Ewb01(goodsAtZero)));

        var revisionAtZero = Post((pump, 1m, 51_311.13m), (salt, 0m, 1_000.07m));
        Assert.Equal((51_311.13m, 9_236.00m, 60_547.13m), Heads(Ewb01(revisionAtZero)));

        var twoGroups = Post((pump, 1m, 51_311.13m), (pipe, 1m, 2_000.20m), (salt, 1m, 1_000.07m), (kit, 0m, 41_003.47m));
        Assert.Equal((53_311.33m, 9_336.01m, 62_647.34m), Heads(Ewb01(twoGroups)));
    }
}
