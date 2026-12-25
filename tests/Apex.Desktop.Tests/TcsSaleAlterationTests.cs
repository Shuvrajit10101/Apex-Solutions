using System;
using System.Linq;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Io;
using Apex.Ledger.Reports;
using Apex.Ledger.Services;
using Apex.Desktop.ViewModels;
using Xunit;

namespace Apex.Desktop.Tests;

/// <summary>
/// T2-214 with T2-199 (wave 18, track nc; census 11.13, 5.1): a SALES ITEM INVOICE CARRYING TCS opens in alteration, and its
/// collection and assessable value are re-derived from the rows. Before this it was refused at the door, a below-threshold
/// assessment included.
/// <para>Items: Bolt (GST 18%) is scrap, 6CE, 1% with no threshold. Nut (GST 12%) is 6CL, 1% above 10,00,000 a sale. Washer
/// (GST 18%) carries no TCS. The base includes GST.</para>
/// </summary>
public sealed class TcsSaleAlterationTests
{
    private sealed class TcsBook : IDisposable
    {
        public NcBook N { get; }
        public MaBook K => N.K;
        public Company Company => N.Company;
        public Guid WasherId { get; }

        public TcsBook(string tag, DateOnly? yearStart = null, string boltNature = "6CE")
        {
            N = new NcBook("tcs" + tag);
            var c = Company;
            if (yearStart is { } start) (c.FinancialYearStart, c.BooksBeginFrom, c.Gst!.ApplicableFrom) = (start, start, start);
            new TdsTcsService(c).EnableTcs(new TcsConfig { Tan = "MUMA12345B" });
            var bolt = c.FindStockItem(K.BoltId)!;
            bolt.TcsNatureOfGoodsId = Nature(boltNature);
            c.FindStockItem(K.NutId)!.TcsNatureOfGoodsId = Nature("6CL");
            var washer = new InventoryService(c).CreateStockItem("Washer", bolt.StockGroupId, bolt.BaseUnitId);
            washer.Gst = new StockItemGstDetails { HsnSac = "731815", Taxability = GstTaxability.Taxable, RateBasisPoints = 1800 };
            WasherId = washer.Id;
            MakeCollectee(c.FindLedger(K.CustomerId)!);
            K.Save();
        }

        public Guid Nature(string code) => Company.FindNatureOfGoodsByCode(code)!.Id;

        public static void MakeCollectee(Apex.Ledger.Domain.Ledger buyer)
        {
            buyer.TcsApplicable = true;
            buyer.CollecteeType = CollecteeType.Individual;
            buyer.PartyPan = "AAPFU0939F";
        }

        public Guid Post(string bill, params (Guid Item, string Qty, string Rate)[] rows)
        {
            var entry = K.NewInvoice(VoucherBaseType.Sales);
            for (var i = 0; i < rows.Length; i++) MaBook.Key(entry, i, rows[i].Item, rows[i].Qty, rows[i].Rate);
            var allocation = entry.InvoiceBillAllocations.Single();
            (allocation.Name, allocation.DueDateText) = (bill, Apex.Desktop.Services.ApexDate.Format(K.Book.On(20)));
            return K.Accept(entry);
        }

        public Company Reload() => N.Reload();

        public string[] Q1() => Form27EQ.Build(Reload(), Company.FinancialYearStart.Year, 1).Collectees
            .Select(r => $"{r.CollecteeName} {r.CollectionCode} {r.AmountReceived.Amount} {r.TcsAmount.Amount}").ToArray();

        public static string[] Stamps(Company c, Guid id) => c.FindVoucher(id)!.Lines.Where(l => l.HasTcs)
            .Select(l => $"{c.FindLedger(l.LedgerId)!.Name}: {l.Tcs!.CollectionCode} {l.Tcs.AssessableValue.Amount} = {l.Tcs.TcsAmount.Amount}")
            .ToArray();

        public void Dispose() => N.Dispose();
    }

    // ================================================================ the round trip

    /// <summary>30 Bolts at 4,111.17 are 1,23,335.10; with GST 1,45,535.42; TCS 1,455. 100 Nuts at 7,777.77 with GST are
    /// 8,71,110.24, below the threshold, so that detail is zero and rides the customer's leg.</summary>
    [Theory]
    [InlineData("collected", "TCS Payable: 6CE 145535.42 = 1455")]
    [InlineData("below threshold", "Orbit Traders: 6CL 871110.24 = 0")]
    [InlineData("rounds to nil", "Orbit Traders: 6CE 35.4 = 0")]   // 1 Bolt at 30 with GST: 1% of 35.40 is under half a rupee
    [InlineData("both", "Orbit Traders: 6CL 871110.24 = 0|TCS Payable: 6CE 145535.42 = 1455")]
    public void An_unchanged_accept_is_byte_identical_on_the_reloaded_book(string shape, string stamps)
    {
        using var k = new TcsBook("same" + shape.Length);
        var bolt = (k.K.BoltId, "30", "4111.17");
        var nut = (k.K.NutId, "100", "7777.77");
        var id = k.Post("S-1", shape switch { "collected" => [bolt], "both" => [bolt, nut], "rounds to nil" => [(k.K.BoltId, "1", "30")], _ => [nut] });
        var before = k.Reload();
        Assert.Equal(stamps.Split('|'), TcsBook.Stamps(before, id));

        var (open, _) = k.K.Alter(id);
        Assert.False(open.IsRefused, open.Refusal);
        Assert.True(open.Entry!.ShowTcs);
        Assert.True(open.Entry.AcceptAlteration(), open.Entry.Message);
        Assert.Equal(CanonicalXml.Export(before), CanonicalXml.Export(k.Reload()));
    }

    // ================================================================ changed, and read back off Form 27EQ

    /// <summary>🔴 41 Bolts instead of 30: value 1,68,557.97, GST 30,340.43, so the base is 1,98,898.40 and TCS 1,989. The
    /// customer owes 2,00,887.40, on the bill too.</summary>
    [Fact]
    public void A_changed_quantity_restates_the_collection_and_its_assessable_value()
    {
        using var k = new TcsBook("qty");
        var id = k.Post("S-1", (k.K.BoltId, "30", "4111.17"));
        Assert.Equal(new[] { "Orbit Traders 6CE 145535.42 1455" }, k.Q1());
        var (open, _) = k.K.Alter(id);
        open.Entry!.InventoryLines[0].QuantityText = "41";
        Assert.Equal("1,989.00", open.Entry.TcsAmountText);
        Assert.True(open.Entry.AcceptAlteration(), open.Entry.Message);

        Assert.Equal(new[] { "Orbit Traders 6CE 198898.4 1989" }, k.Q1());
        var c = k.Reload();
        Assert.Contains("Orbit Traders Debit 200887.4", NcBook.Legs(c, id));
        Assert.Equal(200_887.40m, Outstandings.Build(c, k.K.Book.On(60)).Receivables.Single().Pending.Amount);
    }

    /// <summary>🔴 A below-threshold sale raised over it collects (130 Nuts: base 11,32,443.31, TCS 11,324), and lowered
    /// again it goes back to a zero detail.</summary>
    [Fact]
    public void A_sale_moved_across_its_threshold_gains_and_loses_the_collection()
    {
        using var k = new TcsBook("cross");
        var id = k.Post("S-1", (k.K.NutId, "100", "7777.77"));
        Assert.Empty(k.Q1());
        void Alter(string quantity)
        {
            var (open, _) = k.K.Alter(id);
            open.Entry!.InventoryLines[0].QuantityText = quantity;
            Assert.True(open.Entry.AcceptAlteration(), open.Entry.Message);
        }
        Alter("130");
        Assert.Equal(new[] { "Orbit Traders 6CL 1132443.31 11324" }, k.Q1());
        Alter("100");
        Assert.Empty(k.Q1());
        Assert.Equal(new[] { "Orbit Traders: 6CL 871110.24 = 0" }, TcsBook.Stamps(k.Reload(), id));
    }

    /// <summary>🔴 The yearly threshold of 206C(1H) is tested without this sale and without what was posted after it. Two
    /// sales of 29,10,708.36: the first is below 50,00,000, the second collects 0.1% of the 8,21,416.72 over it.</summary>
    [Fact]
    public void The_years_receipts_are_those_before_the_sale_was_posted()
    {
        using var k = new TcsBook("year", new DateOnly(2024, 4, 1), "6CR");
        var first = k.Post("S-1", (k.K.BoltId, "600", "4111.17"));
        var second = k.Post("S-2", (k.K.BoltId, "600", "4111.17"));
        Assert.Equal(new[] { "Orbit Traders 6CR 2910708.36 821" }, k.Q1());
        var export = CanonicalXml.Export(k.Reload());
        foreach (var id in new[] { first, second })
        {
            var (open, _) = k.K.Alter(id);
            Assert.Equal(id == first ? "0.00" : "821.00", open.Entry!.TcsAmountText);
            Assert.True(open.Entry.AcceptAlteration(), open.Entry.Message);
        }
        Assert.Equal(export, CanonicalXml.Export(k.Reload()));

        // The first sale shrinks by 100 Bolts (4,85,118.06 with GST). The second was collected on the old total, so it is
        // not restated by a narration; amended itself, it is assessed on today's: 3,41,149.84 over, 341.
        var (shrink, _) = k.K.Alter(first);
        shrink.Entry!.InventoryLines[0].QuantityText = "500";
        Assert.True(shrink.Entry.AcceptAlteration(), shrink.Entry.Message);
        var (later, _) = k.K.Alter(second);
        later.Entry!.Narration = "Second";
        Assert.False(later.Entry.AcceptAlteration());
        Assert.Contains("another sale to this customer has been altered", later.Entry.Message!, StringComparison.Ordinal);
        later.Entry.InventoryLines[0].QuantityText = "601";
        Assert.True(later.Entry.AcceptAlteration(), later.Entry.Message);
        Assert.Equal(new[] { "Orbit Traders 6CR 2915559.54 341" }, k.Q1());
    }

    /// <summary>🔴 The operator's own rows may start or end a collection: a Bolt row added to a Washer sale is collected on,
    /// and removed again it is not.</summary>
    [Fact]
    public void A_row_the_operator_adds_or_removes_starts_or_ends_the_collection()
    {
        using var k = new TcsBook("rows");
        var id = k.Post("S-1", (k.WasherId, "7", "19.93"));
        Assert.Empty(TcsBook.Stamps(k.Reload(), id));
        var (open, _) = k.K.Alter(id);
        MaBook.Key(open.Entry!, 1, k.K.BoltId, "30", "4111.17");
        Assert.True(open.Entry!.AcceptAlteration(), open.Entry.Message);
        Assert.Equal(new[] { "Orbit Traders 6CE 145535.42 1455" }, k.Q1());

        (open, _) = k.K.Alter(id);
        open.Entry!.RemoveInventoryLine(open.Entry.InventoryLines[1]);
        Assert.True(open.Entry.AcceptAlteration(), open.Entry.Message);
        Assert.Empty(TcsBook.Stamps(k.Reload(), id));
        Assert.Empty(k.Q1());
    }

    /// <summary>Alt+2 on a sale with TCS posts a copy with its own collection.</summary>
    [Fact]
    public void A_duplicate_collects_on_its_own()
    {
        using var k = new TcsBook("dup");
        var id = k.Post("S-1", (k.K.BoltId, "30", "4111.17"));
        var (c, storage) = k.K.Reload();
        var copy = VoucherEntryViewModel.ForDuplicate(c, id, storage, () => { }, () => { });
        Assert.False(copy.IsRefused, copy.Refusal);
        Assert.True(copy.Entry!.Accept(), copy.Entry.Message);
        Assert.Equal(new[] { "Orbit Traders 6CE 145535.42 1455", "Orbit Traders 6CE 145535.42 1455" }, k.Q1());
    }

    // ================================================================ masters that moved

    /// <summary>A master that would restate, drop or add a collection is refused by name, whatever the operator changed, and
    /// the book keeps its figures.</summary>
    [Theory]
    [InlineData("PAN")]
    [InlineData("collectee type")]
    [InlineData("nature of the item")]
    [InlineData("rate of the nature")]
    [InlineData("TCS switched off")]
    [InlineData("nature added to an item")]
    public void A_moved_master_is_refused_by_name(string master)
    {
        using var k = new TcsBook("moved" + master.Length);
        var c = k.Company;
        var added = master == "nature added to an item";
        var id = k.Post("S-1", (added ? k.WasherId : k.K.BoltId, "30", "4111.17"));
        var buyer = c.FindLedger(k.K.CustomerId)!;
        switch (master)
        {
            case "PAN": buyer.PartyPan = null; break;
            case "collectee type": buyer.CollecteeType = null; break;
            case "nature of the item": c.FindStockItem(k.K.BoltId)!.TcsNatureOfGoodsId = k.Nature("6CA"); break;
            case "rate of the nature":
                var vm = NatureOfGoodsMasterViewModel.ForAlter(c, k.K.Book.Storage, k.Nature("6CE"), () => { })!;
                vm.RateWithPanText = "2";
                Assert.True(vm.Accept(), vm.Message);
                break;
            case "TCS switched off": c.Tcs!.Enabled = false; break;
            case "nature added to an item": c.FindStockItem(k.WasherId)!.TcsNatureOfGoodsId = k.Nature("6CE"); break;
        }
        k.K.Save();
        var export = CanonicalXml.Export(k.Reload());

        foreach (var quantity in new[] { "30", "31" })
        {
            var (open, _) = k.K.Alter(id);
            Assert.False(open.IsRefused, open.Refusal);
            (open.Entry!.Narration, open.Entry.InventoryLines[0].QuantityText) = ("Second", quantity);
            Assert.False(open.Entry.AcceptAlteration());
            Assert.Contains(added ? "was posted with no TCS" : "is not what today's masters collect on the same rows",
                open.Entry.Message!, StringComparison.Ordinal);
            Assert.Equal(export, CanonicalXml.Export(k.Reload()));
        }
    }

    /// <summary>A collection whose leg and detail disagree can only be imported, and is refused at the door.</summary>
    [Fact]
    public void A_collection_that_disagrees_with_its_leg_is_refused_by_name()
    {
        using var k = new TcsBook("disagree");
        var id = k.Post("S-1", (k.K.BoltId, "30", "4111.17"));
        var v = k.Company.FindVoucher(id)!;
        var lines = v.Lines.Select(l => l.Tcs is not { } t ? l
            : new EntryLine(l.LedgerId, l.Amount, l.Side, tcs: new TcsLineTax(t.NatureId, t.CollectionCode, t.AssessableValue,
                t.RateBasisPoints, new Money(t.TcsAmount.Amount + 1m), t.CollecteeLedgerId, t.PanApplied))).ToList();
        new LedgerService(k.Company).Replace(id, new Voucher(v.Id, v.TypeId, v.Date, lines, number: v.Number,
            partyId: v.PartyId, inventoryLines: v.InventoryLines));
        Assert.Contains("does not agree with the leg it sits on", k.K.Book.ForAlter(id).Refusal!, StringComparison.Ordinal);
    }

    /// <summary>Opening a sale carrying TCS does not open the doors that stay shut for every invoice: a live IRN, a
    /// challan record pointing at the voucher, and an advance released against it are each still refused by name.</summary>
    [Theory]
    [InlineData("live IRN", "live IRN")]
    [InlineData("challan", "linked to a GST/TDS/TCS challan")]
    [InlineData("advance", "A GST advance was released against this invoice")]
    public void A_sale_carrying_tcs_keeps_the_refusals_every_invoice_has(string why, string named)
    {
        using var k = new TcsBook("door" + why.Length);
        var id = k.Post("S-1", (k.K.BoltId, "30", "4111.17"));
        var c = k.Company;
        Assert.Null(k.K.Book.ForAlter(id).Refusal);
        switch (why)
        {
            case "live IRN":
                c.AddEInvoiceRecord(EInvoiceRecord.Rehydrate(Guid.NewGuid(), id, "SL/1", EInvoiceStatus.Generated,
                    irn: new string('a', 64), ackNo: "112010000011474", ackDate: k.K.Book.On(5),
                    signedQr: null, signedJson: null, cancelledOn: null, cancelReasonCode: null));
                break;
            case "challan": c.LinkTcsChallanToVoucher(Guid.NewGuid(), id); break;
            case "advance":
                c.AddAdvanceReceipt(new GstAdvanceReceipt(Guid.NewGuid(), Guid.NewGuid(), isService: false,
                    new Money(50000.50m), rateBasisPoints: 0, interState: false, placeOfSupplyStateCode: "27",
                    advanceTax: Money.Zero, adjustedAgainstInvoiceVoucherId: id));
                break;
        }
        Assert.Contains(named, k.K.Book.ForAlter(id).Refusal!, StringComparison.Ordinal);
    }

    // ================================================================ the vendor's route, by real keys

    /// <summary>🔴 Alt+G &gt; Overdue Receivables, Enter on the bill, Enter on its transaction: the sale with TCS opens in
    /// alteration. The quantity is retyped in its own cell and Ctrl+A saves. Off a fresh store: the legs, Form 27EQ and the
    /// overdue bill.</summary>
    [AvaloniaFact]
    public void Enter_on_an_overdue_receivables_detail_alters_the_sale_with_tcs()
    {
        using var k = new TcsBook("keys");
        var id = k.Post("S-1", (k.K.BoltId, "30", "4111.17"));
        NcKeys.PushTheBookLater(k.N);
        var (w, vm) = NcKeys.OpenInAlteration(k.N, "Overdue Receivables", "S-1", id);
        try
        {
            Assert.True(vm.VoucherEntry!.ShowTcs);
            NcKeys.Retype(w, "30", "41");
            LcKeys.Press(w, PhysicalKey.A, RawInputModifiers.Control);
        }
        finally { w.Close(); }

        var c = k.Reload();
        Assert.Contains("Orbit Traders Debit 200887.4", NcBook.Legs(c, id));
        Assert.Equal(new[] { "Orbit Traders 6CE 198898.4 1989" }, k.Q1());
        Assert.Equal(200_887.40m, Outstandings.Build(c, k.K.Book.On(90)).Receivables.Single().Pending.Amount);
    }
}
