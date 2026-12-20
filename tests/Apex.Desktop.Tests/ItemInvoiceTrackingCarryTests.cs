using System;
using System.Linq;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Io;
using Apex.Ledger.Reports;
using Apex.Ledger.Services;
using Apex.Desktop.Services;
using Apex.Desktop.ViewModels;
using Xunit;

namespace Apex.Desktop.Tests;

/// <summary>An odd-paisa GST book with tracking numbers and cost tracking on, whose every item invoice is keyed
/// through the real entry screen and whose every reading is taken off a book loaded by a FRESH store.</summary>
internal sealed class MaBook : IDisposable
{
    public AlterationBook Book { get; }
    public Guid BoltId { get; }
    public Guid NutId { get; }
    public Guid CustomerId { get; }
    public Guid SupplierId { get; }
    public DateOnly AsOf { get; }

    public MaBook(string tag)
    {
        Book = AlterationBook.New(tag);
        Book.EnableGst();
        var c = Book.Company;
        c.UseTrackingNumbers = true;
        c.EnableCostTracking = true;
        AsOf = Book.On(90);

        var masters = new InventoryService(c);
        var group = masters.CreateStockGroup("Fasteners");
        var nos = masters.CreateSimpleUnit("Nos", "Numbers", decimalPlaces: 3);
        StockItem Item(string name, int bp)
        {
            var item = masters.CreateStockItem(name, group.Id, nos.Id);
            item.Gst = new StockItemGstDetails { HsnSac = "731815", Taxability = GstTaxability.Taxable, RateBasisPoints = bp };
            return item;
        }
        BoltId = Item("Bolt", 1800).Id;
        NutId = Item("Nut", 1200).Id;
        CustomerId = Book.Ledger("Orbit Traders", "Sundry Debtors", billWise: true).Id;
        SupplierId = Book.Ledger("Nova Mills", "Sundry Creditors", billWise: true).Id;
        Book.Ledger("Purchases", "Purchase Accounts");
        Book.Ledger("Sales", "Sales Accounts");
        Save();
    }

    public void Save() => Book.Storage.Save(Book.Company);

    /// <summary>A fresh entry screen in item-invoice mode with its party and its value ledger picked.</summary>
    public VoucherEntryViewModel NewInvoice(VoucherBaseType baseType, int day = 5)
    {
        var entry = new VoucherEntryViewModel(Book.Company, Book.Type(baseType), Book.Storage,
            onSaved: () => { }, onCancelled: () => { }, Book.On(day))
        {
            Mode = VoucherEntryMode.ItemInvoice,
        };
        var partyId = baseType is VoucherBaseType.Sales or VoucherBaseType.CreditNote ? CustomerId : SupplierId;
        entry.SelectedParty = entry.Parties.Single(p => p.Ledger?.Id == partyId);
        return entry;
    }

    public static InventoryVoucherLineViewModel Key(
        VoucherEntryViewModel entry, int row, Guid itemId, string qty, string? rate,
        string? tracking = null, string? lot = null)
    {
        while (entry.InventoryLines.Count <= row) entry.AddInventoryLine();
        var line = entry.InventoryLines[row];
        line.SelectedItem = entry.StockItems.Single(i => i.Id == itemId);
        line.QuantityText = qty;
        if (rate is not null) line.RateText = rate;   // null: leave it to the price list
        if (tracking is not null) line.TrackingNumber = tracking;
        if (lot is not null) line.CostTrackingNumber = lot;
        return line;
    }

    public Guid Accept(VoucherEntryViewModel entry)
    {
        Assert.True(entry.Accept(), entry.Message);
        return entry.SavedVoucherId;
    }

    /// <summary>The book as a fresh store reads it — never the in-memory one the test just wrote.</summary>
    public (Company Company, CompanyStorage Storage) Reload()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var fresh = new CompanyStorage(Book.Dir);
        return (fresh.Load(fresh.ListCompanies().Single(e => e.Name == Book.Company.Name)), fresh);
    }

    /// <summary>Opens the voucher for alteration on a freshly loaded book.</summary>
    public (VoucherAlterationOpen Open, Company Company) Alter(Guid id)
    {
        var (c, storage) = Reload();
        return (VoucherEntryViewModel.ForAlter(c, id, storage, onSaved: () => { }, onCancelled: () => { }), c);
    }

    public string Costs(Company c) => string.Join("\n", ItemCostAnalysis.BuildItems(c, AsOf)
        .SelectMany(i => ItemCostAnalysis.BuildBreakup(c, AsOf, i.Key)).Select(r => r.ToString()));

    public string BillsPendingOf(Company c) => string.Join("\n",
        BillsPending.BuildPurchase(c, AsOf).Concat(BillsPending.BuildSales(c, AsOf)).Select(r => r.ToString()));

    public void Dispose() => Book.Dispose();
}

/// <summary>
/// 🔴 <b>T2-203 (wave 17, track ma) — altering an item invoice must not blank its Tracking No. or its Cost Tracking
/// No.</b> The re-open never set either and the closing round-trip check never compared either, so an unchanged
/// accept took the line out of its lot and unlinked it from its note, with no message.
/// </summary>
public sealed class ItemInvoiceTrackingCarryTests
{
    /// <summary>Every item-invoice type that can be altered. A return note has no Tracking No. column, so only the
    /// lot is keyed there.</summary>
    [Theory]
    [InlineData(VoucherBaseType.Purchase, true)]
    [InlineData(VoucherBaseType.Sales, true)]
    [InlineData(VoucherBaseType.CreditNote, false)]
    [InlineData(VoucherBaseType.DebitNote, false)]
    public void An_item_invoice_accepted_unchanged_keeps_both_numbers_on_the_reloaded_book(
        VoucherBaseType baseType, bool hasTracking)
    {
        using var k = new MaBook("trk" + baseType);
        var entry = k.NewInvoice(baseType);
        MaBook.Key(entry, 0, k.BoltId, "3", "411.17", hasTracking ? "NOTE/7" : null, "LOT/A");
        MaBook.Key(entry, 1, k.NutId, "7", "19.93", hasTracking ? "NOTE/8" : null, "LOT/B");
        var id = k.Accept(entry);

        var (before, _) = k.Reload();
        var export = CanonicalXml.Export(before);
        var costs = k.Costs(before);
        var pending = k.BillsPendingOf(before);
        Assert.Contains("LOT/A", costs, StringComparison.Ordinal);
        if (hasTracking) Assert.Contains("NOTE/7", pending, StringComparison.Ordinal);

        var (open, _) = k.Alter(id);
        Assert.False(open.IsRefused, open.Refusal);
        var screen = open.Entry!;
        Assert.Equal("LOT/A", screen.InventoryLines[0].CostTrackingNumber);
        Assert.Equal("LOT/B", screen.InventoryLines[1].CostTrackingNumber);
        Assert.Equal(hasTracking ? "NOTE/7" : "", screen.InventoryLines[0].TrackingNumber);
        Assert.Equal(hasTracking ? "NOTE/8" : "", screen.InventoryLines[1].TrackingNumber);
        Assert.True(screen.AcceptAlteration(), screen.Message);

        var (after, _) = k.Reload();
        var rows = after.FindVoucher(id)!.InventoryLines;
        Assert.Equal(new[] { "LOT/A", "LOT/B" }, rows.Select(l => l.CostTrackingNumber));
        Assert.Equal(hasTracking ? new[] { "NOTE/7", "NOTE/8" } : new string?[] { null, null },
            rows.Select(l => l.TrackingNumber));
        Assert.Equal(export, CanonicalXml.Export(after));
        Assert.Equal(costs, k.Costs(after));
        Assert.Equal(pending, k.BillsPendingOf(after));
    }

    /// <summary>The operator can still clear or change a number on the alteration screen: it is carried, not frozen.</summary>
    [Fact]
    public void A_number_the_operator_changes_is_the_number_that_posts()
    {
        using var k = new MaBook("trkedit");
        var entry = k.NewInvoice(VoucherBaseType.Purchase);
        MaBook.Key(entry, 0, k.BoltId, "3", "411.17", "NOTE/7", "LOT/A");
        var id = k.Accept(entry);

        var (open, _) = k.Alter(id);
        open.Entry!.InventoryLines[0].TrackingNumber = "";
        open.Entry.InventoryLines[0].CostTrackingNumber = "LOT/Z";
        Assert.True(open.Entry.AcceptAlteration(), open.Entry.Message);

        var row = k.Reload().Company.FindVoucher(id)!.InventoryLines.Single();
        Assert.Null(row.TrackingNumber);
        Assert.Equal("LOT/Z", row.CostTrackingNumber);
    }

    /// <summary>The F11 feature switched off after posting hides the column, so the number could not be written back:
    /// refused by name, and the book untouched.</summary>
    [Theory]
    [InlineData(true, "Cost Tracking No. 'LOT/A'")]
    [InlineData(false, "Tracking No. 'NOTE/7'")]
    public void With_its_feature_switched_off_the_invoice_is_refused_by_name(bool costOff, string named)
    {
        using var k = new MaBook("trkoff" + costOff);
        var entry = k.NewInvoice(VoucherBaseType.Purchase);
        MaBook.Key(entry, 0, k.BoltId, "3", "411.17", "NOTE/7", "LOT/A");
        var id = k.Accept(entry);
        if (costOff) k.Book.Company.EnableCostTracking = false;
        else k.Book.Company.UseTrackingNumbers = false;
        k.Save();

        var (open, _) = k.Alter(id);
        Assert.True(open.IsRefused);
        Assert.Contains(named, open.Refusal!, StringComparison.Ordinal);
        Assert.Contains("F11", open.Refusal!, StringComparison.Ordinal);

        // A duplicate (Alt+2) is a new document: it opens without the hidden number instead of being refused.
        var (c, storage) = k.Reload();
        var copy = VoucherEntryViewModel.ForDuplicate(c, id, storage, () => { }, () => { });
        Assert.False(copy.IsRefused, copy.Refusal);
    }

    /// <summary>A duplicate keeps the lot but not the Tracking No.: the original already bills that note.</summary>
    [Fact]
    public void A_duplicate_keeps_the_lot_and_drops_the_tracking_number_so_the_note_is_not_billed_twice()
    {
        using var k = new MaBook("trkdup");
        var entry = k.NewInvoice(VoucherBaseType.Purchase);
        MaBook.Key(entry, 0, k.BoltId, "3", "411.17", "NOTE/7", "LOT/A");
        var id = k.Accept(entry);
        var (c, storage) = k.Reload();
        var pending = k.BillsPendingOf(c);

        var copy = VoucherEntryViewModel.ForDuplicate(c, id, storage, () => { }, () => { });
        Assert.False(copy.IsRefused, copy.Refusal);
        Assert.Equal("", copy.Entry!.InventoryLines[0].TrackingNumber);
        Assert.Equal("LOT/A", copy.Entry.InventoryLines[0].CostTrackingNumber);
        Assert.True(copy.Entry.Accept(), copy.Entry.Message);
        Assert.Equal(pending, k.BillsPendingOf(k.Reload().Company));
    }

    /// <summary>The POS grid shows neither column, nor a discount, so a bill that carries one (an import) is refused by
    /// name. The last row carries a list rate of 444.51 less 7.5%.</summary>
    [Theory]
    [InlineData("NOTE/7", null, "Tracking No. 'NOTE/7'")]
    [InlineData(null, "LOT/A", "Cost Tracking No. 'LOT/A'")]
    [InlineData(null, null, "7.5% discount off a list rate")]
    public void A_pos_bill_carrying_a_number_its_grid_cannot_show_is_refused_by_name(
        string? tracking, string? lot, string named)
    {
        using var k = new MaBook("trkpos" + (lot ?? "t").Replace("/", ""));
        var discounted = tracking is null && lot is null;
        var c = k.Book.Company;
        var pos = new VoucherType(Guid.NewGuid(), "Sales (POS)", VoucherBaseType.Sales, useForPos: true,
            posConfig: new PosConfig());
        c.AddVoucherType(pos);
        var till = k.Book.Ledger("Till", "Cash-in-Hand");
        var amount = Money.FromRupees(1233.51m);
        var bill = new LedgerService(c).Post(new Voucher(Guid.NewGuid(), pos.Id, k.Book.On(4),
            new[]
            {
                new EntryLine(till.Id, amount, DrCr.Debit),
                new EntryLine(c.FindLedgerByName("Sales")!.Id, amount, DrCr.Credit),
            },
            inventoryLines: new[]
            {
                new VoucherInventoryLine(k.BoltId, c.MainLocation!.Id, 3m, Money.FromRupees(411.17m),
                    StockDirection.Outward, trackingNumber: tracking, costTrackingNumber: lot,
                    listRate: discounted ? Money.FromRupees(444.51m) : null, discountPercent: discounted ? 7.5m : null),
            },
            posTenders: new[] { new PosTender(PosTenderType.Cash, till.Id, amount, Tendered: amount, Change: Money.Zero) }));
        k.Save();

        var (reloaded, storage) = k.Reload();
        var open = PosBillingViewModel.ForAlter(reloaded, bill.Id, storage, () => { }, () => { });
        Assert.True(open.IsRefused);
        Assert.Contains(named, open.Refusal!, StringComparison.Ordinal);
    }
}
