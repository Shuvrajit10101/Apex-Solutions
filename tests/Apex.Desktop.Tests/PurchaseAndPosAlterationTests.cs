using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Reports;
using Apex.Ledger.Services;
using Apex.Desktop.Services;
using Apex.Desktop.ViewModels;
using Xunit;
using DomainLedger = Apex.Ledger.Domain.Ledger;

namespace Apex.Desktop.Tests;

/// <summary>
/// 🔴 <b>Phase 10.11 S5e — altering a PURCHASE item invoice and a POS bill.</b>
///
/// <para><b>The finding the slice rests on, pinned here rather than asserted in prose.</b>
/// <c>ShowPriceLevelSelector</c> is <c>IsItemInvoice &amp;&amp; CanBeItemInvoice &amp;&amp; !IsPurchaseInvoice
/// &amp;&amp; EnableMultiplePriceLevels</c>, and it is the SOLE writer of
/// <c>InventoryVoucherLineViewModel.ShowDiscount</c>; <c>ParsedDiscountPercent</c> returns 0 whenever
/// <c>ShowDiscount</c> is false. So on a Purchase item invoice and on a POS bill the posted <c>Rate</c> IS the
/// keyed rate, unconditionally — which is what makes the inverse possible at all. Sales item invoices opened with
/// T2-11 (schema v74), which stores the list rate and discount: see <c>SalesItemInvoiceAlterationTests</c>.</para>
///
/// <para><b>Every fixture figure is a NONCE, not a constant.</b> Each quantity, rate, cost and tender carries its
/// own distinctive paise, so a before/after comparison can actually discriminate: a rehydration that cross-wired
/// two lines, echoed one line's rate onto another, or dropped a field and re-derived it from a neighbour would
/// still be self-consistent under round figures and is caught here.</para>
/// </summary>
public sealed class PurchaseAndPosAlterationTests
{
    // ---------------------------------------------------------------- the purchase fixture

    private sealed class PurchaseKit
    {
        public required AlterationBook Book { get; init; }
        public required StockItem Widget { get; init; }
        public required StockItem Gadget { get; init; }

        /// <summary>The COMPENSATION-CESS specimen — see <see cref="CoalCessPerUnit"/> for why it exists.</summary>
        public required StockItem Coal { get; init; }

        public required Godown Main { get; init; }
        public required Unit Nos { get; init; }
        public required Unit BoxOfNos { get; init; }
        public required DomainLedger Supplier { get; init; }
        public required DomainLedger Purchases { get; init; }
        public required DomainLedger Freight { get; init; }
        public required VoucherType PurchaseType { get; init; }
    }

    // The nonce set. Nothing repeats, nothing is round, and no two fields share a value.
    private const string WidgetRate = "1234.57";
    private const string WidgetActualQty = "3.5";
    private const string WidgetBilledQty = "3.25";
    private const string GadgetRate = "987.61";
    private const string GadgetQty = "4";
    private const decimal GadgetBatchA = 1m;
    private const decimal GadgetBatchB = 3m;
    private const string FreightAmount = "555.53";

    // ---- the COMPENSATION-CESS nonce set (Phase 10.11 review, must-fix 8b) ---------------------------------
    //
    // 🔴 WHY THIS EXISTS AT ALL. The 1,067-line S5e fixture set carried no Compensation Cess anywhere, and that
    // single absence hid TWO wrong-money defects at once: a moved cess master restating the cess on a
    // narration-only alteration (the tax-shape signature cannot see it), and a no-op alteration of a batch-split
    // line drifting the cess by a paisa (the cess was rounded per grid row where the GST heads are rounded on the
    // rate-group subtotal). One specimen covers both, and it has to be shaped deliberately to do so:
    //
    //   · a SPECIFIC (per-unit) cess, because that is the mode whose stamped rate on the posted Cess tax leg is
    //     the constant sentinel 0 — the mode the signature is blind to;
    //   · keyed as ONE grid row and ALLOCATED ACROSS TWO BATCH LOTS, because that is what makes the posted line
    //     set (two rows) differ from the keyed line set (one row) and so exposes the rounding boundary;
    //   · with lots (1.5 / 3.5) that do NOT divide the per-unit tail evenly, because equal or whole lots round
    //     identically either way and would prove nothing.
    //
    // 🔴 EVERY FIGURE BELOW IS A FIXTURE NONCE. None is a statutory rate, threshold or per-unit cess amount, and
    // none is read from any rate table — so no R7 rate claim arises from this fixture and none should be inferred
    // from it. The item name is likewise a nonce; the cess is declared as a PER-ITEM override, which is one of the
    // two routes GstService.ResolveCess takes (the other being a dated HSN cess row) and the cheaper one to move.
    private const string CoalRate = "100.06";
    private const string CoalQty = "5";
    private const decimal CoalBatchA = 1.5m;
    private const decimal CoalBatchB = 3.5m;
    private const decimal CoalCessPerUnit = 40.05m;
    private const decimal CoalCessMovedPerUnit = 90.05m;

    private static PurchaseKit SeedPurchaseKit(AlterationBook book)
    {
        var c = book.Company;
        book.EnableGst();
        c.MaintainBatchwiseDetails = true;

        var masters = new InventoryService(c);
        var group = masters.CreateStockGroup("Goods");
        var nos = masters.CreateSimpleUnit("Nos", "Numbers", decimalPlaces: 3);
        var box = masters.CreateSimpleUnit("Box", "Box");
        var boxOfNos = masters.CreateCompoundUnit("Box-Nos", "Box of 12 Nos", box.Id, nos.Id, 12);

        var widget = masters.CreateStockItem("Widget", group.Id, nos.Id);
        widget.Gst = new StockItemGstDetails { Taxability = GstTaxability.Taxable, RateBasisPoints = 1800 };

        var gadget = masters.CreateStockItem("Gadget", group.Id, nos.Id);
        gadget.Gst = new StockItemGstDetails { Taxability = GstTaxability.Taxable, RateBasisPoints = 1200 };
        gadget.MaintainInBatches = true;

        // The Compensation-Cess specimen. Its GST rate is a THIRD distinct slab so its cess sits in its own rate
        // group, where the group's rounding boundary is the only thing that can move it.
        var coal = masters.CreateStockItem("Coal", group.Id, nos.Id);
        coal.Gst = new StockItemGstDetails
        {
            Taxability = GstTaxability.Taxable,
            RateBasisPoints = 500,
            CessApplicable = true,
            CessValuationMode = CessValuationMode.Specific,
            CessPerUnit = new Money(CoalCessPerUnit),
        };
        coal.MaintainInBatches = true;

        var supplier = book.Ledger("Nonce Suppliers", "Sundry Creditors", billWise: true);
        var purchases = book.Ledger("Purchases", "Purchase Accounts");

        // The additional-cost ledger must exist BEFORE the entry screen is constructed: AdditionalCostLedgers is
        // built once, in the constructor, from Ledger.IsAdditionalCostLedger.
        var freight = new DomainLedger(
            Guid.NewGuid(), "Inward Freight", c.FindGroupByName("Direct Expenses")!.Id, Money.Zero,
            openingIsDebit: true, methodOfAppropriation: MethodOfAppropriation.ByValue);
        c.AddLedger(freight);

        var type = book.Type(VoucherBaseType.Purchase);
        book.Storage.Save(c);

        return new PurchaseKit
        {
            Book = book, Widget = widget, Gadget = gadget, Coal = coal, Main = c.MainLocation!,
            Nos = nos, BoxOfNos = boxOfNos, Supplier = supplier, Purchases = purchases,
            Freight = freight, PurchaseType = type,
        };
    }

    /// <summary>
    /// Posts the full-fat purchase item invoice through the REAL screen: two items, one of them split across two
    /// batches, one of them stated in a compound unit with Actual != Billed, an additional-cost leg, GST at two
    /// different rates, and a bill-wise party. Returns the posted voucher.
    /// </summary>
    private static Voucher PostFatPurchaseInvoice(PurchaseKit kit, string narration = "Nonce narration ONE")
    {
        var entry = NewPurchaseEntry(kit);

        entry.SelectedParty = entry.Parties.Single(p => p.Ledger?.Id == kit.Supplier.Id);
        entry.SelectedStockLedger = entry.StockLedgers.Single(l => l.Id == kit.Purchases.Id);
        entry.Narration = narration;
        entry.ReferenceNo = "SUP/NONCE/41";
        entry.ReferenceDateText = ApexDate.Format(kit.Book.On(3));

        // Line 1 — Widget, in the COMPOUND unit, with Actual != Billed.
        var widgetLine = entry.InventoryLines[0];
        widgetLine.SelectedItem = entry.StockItems.Single(i => i.Id == kit.Widget.Id);
        widgetLine.SelectedGodown = entry.Godowns.Single(g => g.Id == kit.Main.Id);
        Assert.True(widgetLine.ShowUnit);   // the compound unit really does reduce to the item's base unit
        widgetLine.SelectedUnit = widgetLine.UnitOptions.Single(u => u.Id == kit.BoxOfNos.Id);
        widgetLine.QuantityText = WidgetActualQty;
        widgetLine.BilledQuantityText = WidgetBilledQty;
        widgetLine.RateText = WidgetRate;

        // Line 2 — Gadget, allocated across TWO batches (so it posts TWO item lines).
        var gadgetLine = entry.AddInventoryLine();
        gadgetLine.SelectedItem = entry.StockItems.Single(i => i.Id == kit.Gadget.Id);
        gadgetLine.SelectedGodown = entry.Godowns.Single(g => g.Id == kit.Main.Id);
        gadgetLine.QuantityText = GadgetQty;
        gadgetLine.RateText = GadgetRate;
        gadgetLine.SetBatchAllocations(new[]
        {
            new BatchAllocation("BN-77", GadgetBatchA, null, IsNewBatch: true),
            new BatchAllocation("BN-88", GadgetBatchB, null, IsNewBatch: true),
        });
        Assert.True(gadgetLine.HasBatchSplit);

        entry.AdditionalCosts[0].SelectedLedger = kit.Freight;
        entry.AdditionalCosts[0].AmountText = FreightAmount;

        Assert.True(entry.Accept(), entry.Message);
        return kit.Book.Company.Vouchers.Last(v => v.TypeId == kit.PurchaseType.Id);
    }

    /// <summary>
    /// Posts the COMPENSATION-CESS purchase item invoice through the REAL screen: ONE keyed grid row of
    /// <see cref="CoalQty"/> units, allocated across two batch lots, bearing a per-unit cess. It posts TWO
    /// inventory lines out of one keyed row, which is the whole point.
    ///
    /// <para><b>The figures, derived by hand from the fixture constants — never read off the engine.</b>
    /// Line value = round(5 × 100.06) = 500.30, and the two lots foot to it exactly
    /// (round(1.5 × 100.06) = 150.09, round(3.5 × 100.06) = 350.21, Σ = 500.30). GST at 5% on the group subtotal:
    /// round(500.30 × 500/10000) = round(25.015) = 25.02, split CGST = round(25.02/2) = 12.51 and
    /// SGST = 25.02 − 12.51 = 12.51. Cess = round(5 × 40.05) = round(200.25) = 200.25. Party credit =
    /// 500.30 + 12.51 + 12.51 + 200.25 = 725.57.</para>
    /// </summary>
    private static Voucher PostCessPurchaseInvoice(PurchaseKit kit, string narration = "Cess nonce ONE")
    {
        var entry = NewPurchaseEntry(kit);

        entry.SelectedParty = entry.Parties.Single(p => p.Ledger?.Id == kit.Supplier.Id);
        entry.SelectedStockLedger = entry.StockLedgers.Single(l => l.Id == kit.Purchases.Id);
        entry.Narration = narration;

        var row = entry.InventoryLines[0];
        row.SelectedItem = entry.StockItems.Single(i => i.Id == kit.Coal.Id);
        row.SelectedGodown = entry.Godowns.Single(g => g.Id == kit.Main.Id);
        row.QuantityText = CoalQty;
        row.RateText = CoalRate;
        row.SetBatchAllocations(new[]
        {
            new BatchAllocation("BN-91", CoalBatchA, null, IsNewBatch: true),
            new BatchAllocation("BN-92", CoalBatchB, null, IsNewBatch: true),
        });
        Assert.True(row.HasBatchSplit);

        Assert.True(entry.Accept(), entry.Message);
        return kit.Book.Company.Vouchers.Last(v => v.TypeId == kit.PurchaseType.Id);
    }

    /// <summary>Σ of the engine-stamped Compensation-Cess legs on <paramref name="v"/>, to the paisa.</summary>
    private static decimal CessOn(Voucher v) =>
        v.Lines.Where(l => l.Gst is { TaxHead: GstTaxHead.Cess }).Sum(l => l.Amount.Amount);

    /// <summary>Σ of the engine-stamped legs of one GST head on <paramref name="v"/>, to the paisa.</summary>
    private static decimal HeadOn(Voucher v, GstTaxHead head) =>
        v.Lines.Where(l => l.Gst is { } g && g.TaxHead == head).Sum(l => l.Amount.Amount);

    /// <summary>The taxable (assessable) value STAMPED on the single Central leg — the figure GSTR-1 reads.</summary>
    private static decimal StampedCentralBase(Voucher v) =>
        v.Lines.Single(l => l.Gst is { TaxHead: GstTaxHead.Central }).Gst!.TaxableValue.Amount;

    private static VoucherEntryViewModel NewPurchaseEntry(PurchaseKit kit)
    {
        var entry = new VoucherEntryViewModel(
            kit.Book.Company, kit.PurchaseType, kit.Book.Storage,
            onSaved: () => { }, onCancelled: () => { }, kit.Book.On());
        entry.Mode = VoucherEntryMode.ItemInvoice;
        entry.TrackAdditionalCosts = true;
        entry.UseSeparateActualBilledQuantity = true;
        return entry;
    }

    // ================================================================ (A) the round trip

    /// <summary>
    /// 🔴 <b>THE HEART OF THE SLICE.</b> The fat purchase item invoice — multi-line, batch-split, additional cost,
    /// Actual != Billed, compound unit, two GST rates, bill-wise party — re-opens and re-accepts with NOTHING
    /// changed, and the canonical export is BYTE-IDENTICAL, in memory and on disk.
    /// </summary>
    [Fact]
    public void A_purchase_item_invoice_re_accepted_unchanged_is_byte_identical()
    {
        using var book = AlterationBook.New("purchasealter");
        var kit = SeedPurchaseKit(book);
        var posted = PostFatPurchaseInvoice(kit);

        // The posted shape really is the hard one: three item rows out of two keyed rows.
        Assert.Equal(3, posted.InventoryLines.Count);

        var before = book.Export();
        var beforeOnDisk = book.ExportReloaded();

        var open = book.ForAlter(posted.Id);
        Assert.False(open.IsRefused, open.Refusal);
        var entry = open.Entry!;
        Assert.True(entry.IsItemInvoice);
        Assert.True(entry.AcceptAlteration(), entry.Message);

        Assert.Equal(before, book.Export());
        Assert.Equal(beforeOnDisk, book.ExportReloaded());
    }

    /// <summary>
    /// The item detail survives FIELD BY FIELD, not merely "lines are present". Each assertion names one field of
    /// one posted row, and every value is a distinct nonce, so a rehydration that carried a neighbour's figure
    /// across would fail here rather than pass a count check.
    /// </summary>
    [Fact]
    public void A_purchase_item_invoice_rehydrates_every_field_of_every_row()
    {
        using var book = AlterationBook.New("purchasefields");
        var kit = SeedPurchaseKit(book);
        var posted = PostFatPurchaseInvoice(kit);

        var open = book.ForAlter(posted.Id);
        Assert.False(open.IsRefused, open.Refusal);
        var entry = open.Entry!;

        // Header.
        Assert.Equal(posted.Number, entry.VoucherNumber);
        Assert.Equal(posted.Date, entry.Date);
        Assert.Equal("Nonce narration ONE", entry.Narration);
        Assert.Equal("SUP/NONCE/41", entry.ReferenceNo);
        Assert.Equal(kit.Supplier.Id, entry.SelectedParty!.Ledger!.Id);
        Assert.Equal(kit.Purchases.Id, entry.SelectedStockLedger!.Id);

        // 🔴 FLAT: one grid row per POSTED line (never a reconstructed split), plus one blank trailing row.
        var rows = entry.InventoryLines.Where(l => !l.IsBlank).ToList();
        Assert.Equal(3, rows.Count);
        Assert.True(entry.InventoryLines[^1].IsBlank);

        // Row 1 — Widget, compound unit, Actual != Billed.
        Assert.Equal(kit.Widget.Id, rows[0].SelectedItem!.Id);
        Assert.Equal(kit.Main.Id, rows[0].SelectedGodown!.Id);
        Assert.Equal(kit.BoxOfNos.Id, rows[0].UnitId);
        Assert.Equal(3.5m, rows[0].ParsedQuantity);
        Assert.Equal(3.25m, rows[0].ParsedBilledQuantity);
        Assert.Equal(1234.57m, rows[0].EffectiveRate!.Value.Amount);
        Assert.Null(rows[0].Batch);

        // Rows 2 and 3 — the two batch lots, each carrying its OWN quantity and its own batch number.
        Assert.Equal(kit.Gadget.Id, rows[1].SelectedItem!.Id);
        Assert.Equal("BN-77", rows[1].Batch);
        Assert.Equal(GadgetBatchA, rows[1].ParsedQuantity);
        Assert.Equal(GadgetBatchA, rows[1].ParsedBilledQuantity);
        Assert.Equal(987.61m, rows[1].EffectiveRate!.Value.Amount);
        Assert.Null(rows[1].UnitId);

        Assert.Equal(kit.Gadget.Id, rows[2].SelectedItem!.Id);
        Assert.Equal("BN-88", rows[2].Batch);
        Assert.Equal(GadgetBatchB, rows[2].ParsedQuantity);
        Assert.Equal(987.61m, rows[2].EffectiveRate!.Value.Amount);

        // …and the rehydrated rows are NOT split objects: a split is never reconstructed.
        Assert.All(rows, r => Assert.False(r.HasBatchSplit));

        // The additional-cost leg, recovered by the same predicate the valuation engine classifies it with.
        var costs = entry.AdditionalCosts.Where(r => !r.IsBlank).ToList();
        var cost = Assert.Single(costs);
        Assert.Equal(kit.Freight.Id, cost.SelectedLedger!.Id);
        Assert.Equal(555.53m, cost.ParsedAmount);

        // The derived party leg's bill-wise split, re-keyed off the posted allocation.
        var postedParty = posted.Lines.Single(l => l.LedgerId == kit.Supplier.Id);
        var postedBill = Assert.Single(postedParty.BillAllocations);
        var billRow = Assert.Single(entry.InvoiceBillAllocations);
        Assert.Equal(postedBill.Name, billRow.Name);
        Assert.Equal(postedBill.Amount.Amount, billRow.ParsedAmount);
        Assert.Equal(postedBill.RefType, billRow.RefType);
    }

    /// <summary>
    /// Altering ONE unrelated field moves ONLY that field. The instrument is the whole canonical export with the
    /// old narration textually swapped for the new one: if any other figure had moved — a rate, a batch quantity,
    /// the apportioned freight, a tax leg, the bill reference — the two documents would still differ.
    /// </summary>
    [Fact]
    public void Altering_one_unrelated_field_on_a_purchase_item_invoice_moves_only_that_field()
    {
        using var book = AlterationBook.New("purchaseonefield");
        var kit = SeedPurchaseKit(book);
        var posted = PostFatPurchaseInvoice(kit);

        var before = System.Text.Encoding.UTF8.GetString(book.Export());

        var open = book.ForAlter(posted.Id);
        Assert.False(open.IsRefused, open.Refusal);
        var entry = open.Entry!;
        entry.Narration = "Nonce narration TWO";
        Assert.True(entry.AcceptAlteration(), entry.Message);

        var after = System.Text.Encoding.UTF8.GetString(book.Export());
        Assert.Contains("Nonce narration ONE", before, StringComparison.Ordinal);
        Assert.Equal(before.Replace("Nonce narration ONE", "Nonce narration TWO", StringComparison.Ordinal), after);
    }

    /// <summary>An amount really does move when the operator moves it — the round-trip tests above would pass on a
    /// screen that ignored every edit, so the opposite direction is pinned too.</summary>
    [Fact]
    public void Altering_an_item_quantity_moves_the_posted_invoice()
    {
        using var book = AlterationBook.New("purchaseqty");
        var kit = SeedPurchaseKit(book);
        var posted = PostFatPurchaseInvoice(kit);
        var supplierBefore = posted.Lines.Single(l => l.LedgerId == kit.Supplier.Id).Amount.Amount;

        var open = book.ForAlter(posted.Id);
        var entry = open.Entry!;
        entry.InventoryLines[0].BilledQuantityText = "3.75";
        Assert.True(entry.AcceptAlteration(), entry.Message);

        var altered = book.Company.FindVoucher(posted.Id)!;
        Assert.NotEqual(supplierBefore, altered.Lines.Single(l => l.LedgerId == kit.Supplier.Id).Amount.Amount);
        Assert.Equal(3, altered.InventoryLines.Count);
        Assert.Equal(3.75m, altered.InventoryLines[0].BilledQuantity);
        Assert.Equal(3.5m, altered.InventoryLines[0].Quantity);      // Actual is untouched
    }

    /// <summary>
    /// 🔴 <b>THE BILL-WISE DIRTINESS RULE, BOTH DIRECTIONS — and it is a MEASURED defect, not a nicety.</b>
    ///
    /// <para>The first cut of the rehydration marked the invoice bill-wise panel dirty unconditionally ("the
    /// posted split is the operator's, whatever produced it"). That FROZE the default single New-Ref row at the
    /// total the invoice had WHEN IT WAS POSTED, so amending any quantity was then refused with "the bill-wise
    /// allocation must total X … currently allocated Y" — a refusal about a split the operator had never touched
    /// and, with the panel hidden by its shipped default, could not even see. Two tests in this file reddened on
    /// it, which is how it was found.</para>
    ///
    /// <para>This test pins the OTHER direction, which the fix must not break: a split the operator really did cut
    /// by hand must survive the round trip untouched, and must NOT be restamped back to one full-total row.</para>
    /// </summary>
    [Fact]
    public void A_hand_cut_bill_wise_split_survives_the_round_trip_untouched()
    {
        using var book = AlterationBook.New("handsplit");
        var kit = SeedPurchaseKit(book);

        var entry = NewPurchaseEntry(kit);
        entry.SelectedParty = entry.Parties.Single(p => p.Ledger?.Id == kit.Supplier.Id);
        entry.SelectedStockLedger = entry.StockLedgers.Single(l => l.Id == kit.Purchases.Id);
        var line = entry.InventoryLines[0];
        line.SelectedItem = entry.StockItems.Single(i => i.Id == kit.Gadget.Id);
        line.SelectedGodown = entry.Godowns.Single(g => g.Id == kit.Main.Id);
        line.QuantityText = "7";
        line.RateText = "531.79";

        entry.UseDefaultBillWiseAllocation = false;   // reveal the panel (SG p.81 step 6)
        Assert.True(entry.ShowInvoiceBillWise);
        var total = entry.InvoicePartyTotal;
        Assert.True(total > 1000m);

        entry.InvoiceBillAllocations[0].Name = "SPLIT-A";
        entry.InvoiceBillAllocations[0].AmountText = "1000.00";
        var second = entry.AddInvoiceBillAllocation(BillRefType.NewRef);
        second.Name = "SPLIT-B";
        second.AmountText = (total - 1000m).ToString("0.00", CultureInfo.InvariantCulture);
        Assert.True(entry.InvoiceBillSplitOk);
        Assert.True(entry.Accept(), entry.Message);

        var posted = book.Company.Vouchers.Last(v => v.TypeId == kit.PurchaseType.Id);
        Assert.Equal(2, posted.Lines.Single(l => l.LedgerId == kit.Supplier.Id).BillAllocations.Count);
        var before = book.Export();

        var open = book.ForAlter(posted.Id);
        Assert.False(open.IsRefused, open.Refusal);
        var altering = open.Entry!;

        // Both rows came back, in order, with their own names and their own nonce amounts…
        Assert.Equal(2, altering.InvoiceBillAllocations.Count);
        Assert.Equal("SPLIT-A", altering.InvoiceBillAllocations[0].Name);
        Assert.Equal(1000m, altering.InvoiceBillAllocations[0].ParsedAmount);
        Assert.Equal("SPLIT-B", altering.InvoiceBillAllocations[1].Name);
        Assert.Equal(total - 1000m, altering.InvoiceBillAllocations[1].ParsedAmount);

        // …and re-accepting does not collapse them back to one auto row.
        Assert.True(altering.AcceptAlteration(), altering.Message);
        Assert.Equal(before, book.Export());
    }

    // ================================================================ (B) what still refuses, and why

    /// <summary>T2-11 lifted the SALES arm: an undiscounted sale of the same goods opens and an unchanged accept is
    /// byte-identical, in memory and on disk. (The discounted cases are in <c>SalesItemInvoiceAlterationTests</c>.)</summary>
    [Fact]
    public void A_sales_item_invoice_is_not_refused_and_re_accepts_byte_identically()
    {
        using var book = AlterationBook.New("salesstillrefused");
        var kit = SeedPurchaseKit(book);
        var sales = book.Type(VoucherBaseType.Sales);
        var customer = book.Ledger("Nonce Buyers", "Sundry Debtors");
        var salesLedger = book.Ledger("Sales", "Sales Accounts");

        var entry = new VoucherEntryViewModel(
            book.Company, sales, book.Storage, onSaved: () => { }, onCancelled: () => { }, book.On());
        entry.Mode = VoucherEntryMode.ItemInvoice;
        entry.SelectedParty = entry.Parties.Single(p => p.Ledger?.Id == customer.Id);
        entry.SelectedStockLedger = entry.StockLedgers.Single(l => l.Id == salesLedger.Id);
        var line = entry.InventoryLines[0];
        line.SelectedItem = entry.StockItems.Single(i => i.Id == kit.Widget.Id);
        line.SelectedGodown = entry.Godowns.Single(g => g.Id == kit.Main.Id);
        line.QuantityText = "2";
        line.RateText = "4321.09";
        Assert.True(entry.Accept(), entry.Message);
        var invoice = book.Company.Vouchers.Last(v => v.TypeId == sales.Id);

        Assert.Null(VoucherAlterationEligibility.RefusalFor(book.Company, invoice.Id));
        var before = book.Export();
        var beforeOnDisk = book.ExportReloaded();
        var open = book.ForAlter(invoice.Id);
        Assert.False(open.IsRefused, open.Refusal);
        Assert.Equal("4321.09", open.Entry!.InventoryLines[0].RateText);
        Assert.True(open.Entry.AcceptAlteration(), open.Entry.Message);
        Assert.Equal(before, book.Export());
        Assert.Equal(beforeOnDisk, book.ExportReloaded());
    }

    /// <summary>Whether a sale opens does not depend on the LIVE price-level flag — reading it would be the
    /// master-drift trap: the flag says what the company does today, not what the voucher was posted with.</summary>
    [Fact]
    public void Whether_a_sale_opens_does_not_read_the_live_price_level_flag()
    {
        using var book = AlterationBook.New("salesflag");
        var kit = SeedPurchaseKit(book);
        var sales = book.Type(VoucherBaseType.Sales);
        var voucher = new Voucher(
            Guid.NewGuid(), sales.Id, book.On(),
            new[]
            {
                new EntryLine(book.Ledger("Flag Dr", "Sundry Debtors").Id, Money.FromRupees(100m), DrCr.Debit),
                new EntryLine(book.Ledger("Flag Cr", "Sales Accounts").Id, Money.FromRupees(100m), DrCr.Credit),
            },
            inventoryLines: new[] { new VoucherInventoryLine(kit.Widget.Id, kit.Main.Id, 2m, Money.FromRupees(50m)) });

        book.Company.EnableMultiplePriceLevels = false;
        var off = VoucherAlterationEligibility.RefusalFor(book.Company, voucher, sales);
        book.Company.EnableMultiplePriceLevels = true;
        var on = VoucherAlterationEligibility.RefusalFor(book.Company, voucher, sales);

        Assert.Null(off);
        Assert.Null(on);
    }

    /// <summary>A Purchase item invoice is NOT refused — the predicate's own answer, so the door and the sentence
    /// can never disagree.</summary>
    [Fact]
    public void A_purchase_item_invoice_is_not_refused()
    {
        using var book = AlterationBook.New("purchaseopens");
        var kit = SeedPurchaseKit(book);
        var posted = PostFatPurchaseInvoice(kit);
        Assert.Null(VoucherAlterationEligibility.RefusalFor(book.Company, posted.Id));
    }

    /// <summary>
    /// 🔴 The Actual/Billed company flag turned OFF after posting is REFUSED BY NAME. Without this the rehydrated
    /// line's Billed column would be hidden, <c>ParsedBilledQuantity</c> would fall back to Actual, and the
    /// re-accept would silently re-bill the invoice at the actual quantity.
    /// </summary>
    [Fact]
    public void Turning_the_actual_billed_columns_off_after_posting_is_refused_by_name()
    {
        using var book = AlterationBook.New("abdrift");
        var kit = SeedPurchaseKit(book);
        var posted = PostFatPurchaseInvoice(kit);

        book.Company.UseSeparateActualBilledQuantity = false;

        var open = book.ForAlter(posted.Id);
        Assert.True(open.IsRefused);
        Assert.Contains("Actual/Billed", open.Refusal!, StringComparison.Ordinal);
    }

    /// <summary>Turning additional-cost tracking off after posting is refused by name — the legs would drop out of
    /// the supplier's total and out of the item landed rates.</summary>
    [Fact]
    public void Turning_additional_cost_tracking_off_after_posting_is_refused_by_name()
    {
        using var book = AlterationBook.New("costdrift");
        var kit = SeedPurchaseKit(book);
        var posted = PostFatPurchaseInvoice(kit);

        kit.PurchaseType.TrackAdditionalCosts = false;

        var open = book.ForAlter(posted.Id);
        Assert.True(open.IsRefused);
        Assert.Contains("Track Additional Costs", open.Refusal!, StringComparison.Ordinal);
    }

    /// <summary>Clearing the additional-cost ledger's Method of Appropriation is refused by name: the valuation
    /// engine classifies the leg by exactly that predicate, so the landed rates would move with no figure on the
    /// screen changing.</summary>
    [Fact]
    public void Clearing_the_cost_ledgers_method_of_appropriation_is_refused_by_name()
    {
        using var book = AlterationBook.New("methoddrift");
        var kit = SeedPurchaseKit(book);
        var posted = PostFatPurchaseInvoice(kit);

        kit.Freight.MethodOfAppropriation = null;

        var open = book.ForAlter(posted.Id);
        Assert.True(open.IsRefused);
        Assert.Contains("Method of Appropriation", open.Refusal!, StringComparison.Ordinal);
    }

    /// <summary>Turning the party's bill-by-bill flag off after posting is refused by name — the posted allocation
    /// would silently vanish from the replacement.</summary>
    [Fact]
    public void Turning_the_partys_bill_wise_flag_off_after_posting_is_refused_by_name()
    {
        using var book = AlterationBook.New("billwisedrift");
        var kit = SeedPurchaseKit(book);
        var posted = PostFatPurchaseInvoice(kit);

        kit.Supplier.MaintainBillByBill = false;

        var open = book.ForAlter(posted.Id);
        Assert.True(open.IsRefused);
        Assert.Contains("bill-by-bill", open.Refusal!, StringComparison.Ordinal);
    }

    /// <summary>
    /// 🔴 A GST RATE MASTER MOVED SINCE POSTING IS REFUSED AT ACCEPT, by name. The alteration re-derives the tax
    /// (it must — GSTR-1 and GSTR-3B read the STAMPED figure, so echoing it would let a return declare something
    /// the book does not hold), and re-deriving under a moved master would silently restate a filed figure.
    /// </summary>
    [Fact]
    public void A_moved_gst_rate_master_is_refused_at_accept_by_name()
    {
        using var book = AlterationBook.New("gstdrift");
        var kit = SeedPurchaseKit(book);
        var posted = PostFatPurchaseInvoice(kit);
        var before = book.Export();

        var open = book.ForAlter(posted.Id);
        Assert.False(open.IsRefused, open.Refusal);
        var entry = open.Entry!;

        kit.Widget.Gst!.RateBasisPoints = 500;   // 18% → 5% after the screen opened

        Assert.False(entry.AcceptAlteration());
        Assert.Contains("not the shape it was posted with", entry.Message!, StringComparison.Ordinal);

        // …and the refused alteration left the book exactly as it found it.
        kit.Widget.Gst!.RateBasisPoints = 1800;
        Assert.Equal(before, book.Export());
    }

    // ================================================================ (B2) COMPENSATION CESS

    /// <summary>
    /// 🔴 <b>A CESS-BEARING BATCH-SPLIT INVOICE, RE-ACCEPTED WITH NOTHING CHANGED, IS BYTE-IDENTICAL.</b>
    ///
    /// <para>Cess used to be rounded ONCE PER GRID ROW while the GST heads are rounded on the rate-GROUP subtotal.
    /// A batch-split line posts N inventory lines out of ONE keyed row and the alteration screen rebuilds the grid
    /// FLAT — one row per POSTED line — so the re-derivation replaced round(Σ line) with Σ round(line) and the
    /// cess, and the supplier's credit with it, moved on an alteration where the operator touched nothing.</para>
    ///
    /// <para><b>The arithmetic, derived from the defect and not from the code.</b> Posted from one row of 5 units:
    /// cess = round(5 × 40.05) = round(200.25) = <b>200.25</b>. Rehydrated flat into lots of 1.5 and 3.5 and
    /// rounded per row: round(1.5 × 40.05) + round(3.5 × 40.05) = round(60.075) + round(140.175) = 60.08 + 140.18 =
    /// <b>200.26</b> — one paisa of Input Cess and one paisa of supplier credit conjured out of a no-op. The GST
    /// heads do NOT move (both sides compute on the same 500.30 group subtotal), which is exactly why nothing
    /// downstream reports it: the voucher still balances.</para>
    /// </summary>
    [Fact]
    public void A_cess_bearing_batch_split_invoice_re_accepted_unchanged_is_byte_identical()
    {
        using var book = AlterationBook.New("cessroundtrip");
        var kit = SeedPurchaseKit(book);
        var posted = PostCessPurchaseInvoice(kit);

        // The posted shape really is the one that exposes the boundary: TWO inventory lines from ONE keyed row.
        Assert.Equal(2, posted.InventoryLines.Count);

        // The posted figures, to the paisa, every one derived by hand above.
        Assert.Equal(500.30m, posted.Lines.Single(l => l.LedgerId == kit.Purchases.Id).Amount.Amount);
        Assert.Equal(200.25m, CessOn(posted));
        Assert.Equal(725.57m, posted.Lines.Single(l => l.LedgerId == kit.Supplier.Id).Amount.Amount);

        var before = book.Export();
        var beforeOnDisk = book.ExportReloaded();

        var open = book.ForAlter(posted.Id);
        Assert.False(open.IsRefused, open.Refusal);
        var entry = open.Entry!;

        // FLAT: one grid row per posted lot, which is the partition the re-derivation now sees.
        Assert.Equal(2, entry.InventoryLines.Count(l => !l.IsBlank));

        Assert.True(entry.AcceptAlteration(), entry.Message);

        var after = book.Company.FindVoucher(posted.Id)!;
        Assert.Equal(200.25m, CessOn(after));                                                     // NOT 200.26
        Assert.Equal(725.57m, after.Lines.Single(l => l.LedgerId == kit.Supplier.Id).Amount.Amount); // NOT 725.58

        Assert.Equal(before, book.Export());
        Assert.Equal(beforeOnDisk, book.ExportReloaded());
    }

    /// <summary>
    /// 🔴 <b>A MOVED COMPENSATION-CESS MASTER IS REFUSED AT ACCEPT, BY NAME</b> — the axis the tax-shape signature
    /// is structurally blind to.
    ///
    /// <para>A Cess tax leg's stamped <c>RateBasisPoints</c> is a REPRESENTATIVE ad-valorem figure and the constant
    /// sentinel <b>0</b> for a Specific (per-unit) cess, an RSP-factor cess and any mixed ad-valorem group. So
    /// moving the cess master leaves <c>TaxHeadSignature</c> byte-identical — <c>[Central@250, Cess@0, State@250]</c>
    /// before and after — while the re-derived cess, and the supplier's credit with it, move by the difference. The
    /// alteration below touches NOTHING but the narration.</para>
    ///
    /// <para><b>The money that would move, derived by hand:</b> per-unit 40.05 → 90.05 re-values the same five
    /// units at round(5 × 90.05) = 450.25, so Input Cess would go 200.25 → 450.25 and the supplier's credit
    /// 725.57 → 975.57 — ₹250.00 on each side of a narration edit.</para>
    /// </summary>
    [Fact]
    public void A_moved_compensation_cess_master_is_refused_at_accept_by_name()
    {
        using var book = AlterationBook.New("cessdrift");
        var kit = SeedPurchaseKit(book);
        var posted = PostCessPurchaseInvoice(kit);
        Assert.Equal(200.25m, CessOn(posted));
        var before = book.Export();

        var open = book.ForAlter(posted.Id);
        Assert.False(open.IsRefused, open.Refusal);
        var entry = open.Entry!;
        entry.Narration = "Cess nonce TWO";          // the ONLY thing the operator changes

        kit.Coal.Gst!.CessPerUnit = new Money(CoalCessMovedPerUnit);   // ₹40.05/unit → ₹90.05/unit

        // The signature the old guard compares is IDENTICAL across the move — that is the defect, pinned.
        Assert.Equal(
            VoucherAlterationDerivedLegs.TaxHeadSignature(posted.Lines),
            VoucherAlterationDerivedLegs.TaxHeadSignature(book.Company.FindVoucher(posted.Id)!.Lines));

        Assert.False(entry.AcceptAlteration());
        Assert.Contains("Compensation Cess", entry.Message!, StringComparison.Ordinal);
        Assert.Contains("450.25", entry.Message!, StringComparison.Ordinal);
        Assert.Contains("200.25", entry.Message!, StringComparison.Ordinal);

        // …and the refused alteration left the book exactly as it found it — including the narration.
        kit.Coal.Gst!.CessPerUnit = new Money(CoalCessPerUnit);
        Assert.Equal(before, book.Export());
    }

    /// <summary>
    /// 🔴 <b>THE OTHER HALF OF THE PIN — the guard must not refuse an ORDINARY amendment.</b> Comparing the cess by
    /// AMOUNT is only safe because the comparison re-prices the <b>POSTED</b> rows, never the amended ones; a guard
    /// that compared the amended cess against the stamped one would refuse every real quantity change. This drives
    /// exactly that: the master is left alone, one lot's quantity moves 1.5 → 2.5, and the cess IS allowed to move.
    ///
    /// <para><b>Derived by hand:</b> the two lots become 2.5 and 3.5, so the group's value is
    /// round(2.5 × 100.06) + round(3.5 × 100.06) = 250.15 + 350.21 = 600.36 and the cess is
    /// round(2.5 × 40.05 + 3.5 × 40.05) = round(100.125 + 140.175) = round(240.30) = 240.30. GST:
    /// round(600.36 × 500/10000) = round(30.018) = 30.02 ⇒ CGST 15.01, SGST 15.01. Party credit =
    /// 600.36 + 15.01 + 15.01 + 240.30 = 870.68.</para>
    /// </summary>
    [Fact]
    public void An_ordinary_amendment_of_a_cess_bearing_invoice_still_moves_the_cess()
    {
        using var book = AlterationBook.New("cessamend");
        var kit = SeedPurchaseKit(book);
        var posted = PostCessPurchaseInvoice(kit);

        var entry = book.ForAlter(posted.Id).Entry!;
        var rows = entry.InventoryLines.Where(l => !l.IsBlank).ToList();
        Assert.Equal(CoalBatchA, rows[0].ParsedQuantity);
        rows[0].QuantityText = "2.5";

        Assert.True(entry.AcceptAlteration(), entry.Message);

        var after = book.Company.FindVoucher(posted.Id)!;
        Assert.Equal(600.36m, after.Lines.Single(l => l.LedgerId == kit.Purchases.Id).Amount.Amount);
        Assert.Equal(240.30m, CessOn(after));
        Assert.Equal(870.68m, after.Lines.Single(l => l.LedgerId == kit.Supplier.Id).Amount.Amount);
    }

    // ================================================================ (B3) the two SHAPE-BLIND axes (T0-14/T0-15)

    // 🔴 WHY A SECOND SPECIMEN SET EXISTS. TaxHeadSignature compares ledger · side · head · rate and nothing else,
    // and its own enumeration records two further axes it cannot see. Neither is reachable with the fixtures above:
    //
    //   · T0-14 needs an INTRA-state invoice whose WHOLE rate group moves between an even bp and the odd bp above
    //     it, because the CGST/SGST legs are stamped with integratedBp / 2 — an INTEGER division — so 1800 and 1801
    //     both stamp 900. A group that only PARTLY moves splits into two groups and the signature sees that, so the
    //     specimen has to be a SINGLE-ITEM invoice (Alloy alone).
    //   · T0-15 needs TWO items in ONE rate group, because a taxability flip is only masked while a same-rate
    //     sibling keeps the leg alive; a flip that empties the group drops the leg and the signature sees it.
    //
    // 🔴 EVERY FIGURE IS A FIXTURE NONCE — no rate, threshold or amount below is a statutory figure, and 1801 bp
    // (18.01%) is deliberately not a real slab: what is under test is the integer halving, not any tax law.
    private const string AlloyRate = "300.07";
    private const string AlloyQty = "7";
    private const string ResinRate = "150.11";
    private const string ResinQty = "9";

    private sealed record ShapeBlindItems(StockItem Alloy, StockItem Resin);

    /// <summary>Two items sharing ONE 18% rate group, on their own group and unit so nothing above moves.</summary>
    private static ShapeBlindItems SeedShapeBlindItems(PurchaseKit kit)
    {
        var masters = new InventoryService(kit.Book.Company);
        var group = masters.CreateStockGroup("Shape-Blind Goods");
        var kgs = masters.CreateSimpleUnit("Kgs", "Kilograms", decimalPlaces: 3);

        var alloy = masters.CreateStockItem("Alloy", group.Id, kgs.Id);
        alloy.Gst = new StockItemGstDetails { Taxability = GstTaxability.Taxable, RateBasisPoints = 1800 };

        var resin = masters.CreateStockItem("Resin", group.Id, kgs.Id);
        resin.Gst = new StockItemGstDetails { Taxability = GstTaxability.Taxable, RateBasisPoints = 1800 };

        kit.Book.Storage.Save(kit.Book.Company);
        return new ShapeBlindItems(alloy, resin);
    }

    /// <summary>Posts a plain purchase item invoice over <paramref name="rows"/> — no batch, no additional cost,
    /// no compound unit, so every figure below is a two-step hand derivation.</summary>
    private static Voucher PostShapeBlindInvoice(
        PurchaseKit kit, IEnumerable<(StockItem Item, string Qty, string Rate)> rows, string narration)
    {
        var entry = NewPurchaseEntry(kit);
        entry.SelectedParty = entry.Parties.Single(p => p.Ledger?.Id == kit.Supplier.Id);
        entry.SelectedStockLedger = entry.StockLedgers.Single(l => l.Id == kit.Purchases.Id);
        entry.Narration = narration;

        var first = true;
        foreach (var r in rows)
        {
            var row = first ? entry.InventoryLines[0] : entry.AddInventoryLine();
            first = false;
            row.SelectedItem = entry.StockItems.Single(i => i.Id == r.Item.Id);
            row.SelectedGodown = entry.Godowns.Single(g => g.Id == kit.Main.Id);
            row.QuantityText = r.Qty;
            row.RateText = r.Rate;
        }

        Assert.True(entry.Accept(), entry.Message);
        return kit.Book.Company.Vouchers.Last(v => v.TypeId == kit.PurchaseType.Id);
    }

    /// <summary>
    /// 🔴 <b>T0-14 — AN INTRA-STATE RATE MASTER MOVED TO THE ODD BASIS POINT ABOVE IS REFUSED AT ACCEPT.</b>
    /// <c>ComputeInvoiceTax</c> stamps the CGST and SGST legs with <c>integratedBp / 2</c>, an INTEGER division, so
    /// 1800 and 1801 both stamp <b>900</b> and <c>TaxHeadSignature</c> is byte-identical across the move — while the
    /// tax, and the supplier's credit with it, move. An INTER-state invoice is safe: the IGST leg carries the full bp.
    ///
    /// <para><b>The money, derived by hand from the fixture constants — never read off the engine.</b>
    /// Line value = round(7 × 300.07) = <b>2,100.49</b>.
    /// Posted at 1800 bp: tax = round(2,100.49 × 1800/10000) = round(378.0882) = 378.09, split
    /// CGST = round(378.09 / 2) = round(189.045) = <b>189.05</b> and SGST = 378.09 − 189.05 = <b>189.04</b>;
    /// supplier credit = 2,100.49 + 189.05 + 189.04 = <b>2,478.58</b>.
    /// Re-derived at 1801 bp: tax = round(2,100.49 × 1801/10000) = round(378.298249) = 378.30, split
    /// CGST = round(189.15) = 189.15 and SGST = 378.30 − 189.15 = 189.15; the supplier credit would become
    /// 2,100.49 + 189.15 + 189.15 = 2,478.79 — ₹0.21 on an alteration that touched only the narration.</para>
    /// </summary>
    [Fact]
    public void An_intra_state_rate_moved_to_the_odd_bp_above_is_refused_at_accept_by_name()
    {
        using var book = AlterationBook.New("halfratedrift");
        var kit = SeedPurchaseKit(book);
        var items = SeedShapeBlindItems(kit);
        var posted = PostShapeBlindInvoice(
            kit, new[] { (items.Alloy, AlloyQty, AlloyRate) }, "Half-rate nonce ONE");

        // The posted figures, to the paisa, every one derived by hand above.
        Assert.Equal(2100.49m, posted.Lines.Single(l => l.LedgerId == kit.Purchases.Id).Amount.Amount);
        Assert.Equal(189.05m, HeadOn(posted, GstTaxHead.Central));
        Assert.Equal(189.04m, HeadOn(posted, GstTaxHead.State));
        Assert.Equal(2478.58m, posted.Lines.Single(l => l.LedgerId == kit.Supplier.Id).Amount.Amount);

        // 🔴 THE BLINDNESS ITSELF, PINNED: the leg carries the HALVED rate, and 1801 / 2 is the same 900.
        Assert.Equal(900, posted.Lines.Single(l => l.Gst is { TaxHead: GstTaxHead.Central }).Gst!.RateBasisPoints);

        var before = book.Export();

        var open = book.ForAlter(posted.Id);
        Assert.False(open.IsRefused, open.Refusal);
        var entry = open.Entry!;
        entry.Narration = "Half-rate nonce TWO";          // the ONLY thing the operator changes

        items.Alloy.Gst!.RateBasisPoints = 1801;          // 18.00% → 18.01% after the screen opened

        Assert.False(entry.AcceptAlteration());
        // …and it is NOT the shape guard that caught it — the shape is identical, which is the whole point.
        Assert.DoesNotContain("not the shape it was posted with", entry.Message!, StringComparison.Ordinal);
        Assert.Contains("378.30", entry.Message!, StringComparison.Ordinal);   // today's masters on the posted rows
        Assert.Contains("378.09", entry.Message!, StringComparison.Ordinal);   // what is stamped

        // …and the refused alteration left the book exactly as it found it — including the narration.
        items.Alloy.Gst!.RateBasisPoints = 1800;
        Assert.Equal(before, book.Export());
    }

    /// <summary>
    /// 🔴 <b>T0-15 — A TAXABILITY FLIP MASKED BY A SAME-RATE SIBLING IS REFUSED AT ACCEPT.</b> The shape signature
    /// excludes the stamped <c>GstLineTax.TaxableValue</c> — right for an ordinary amendment, which moves bases —
    /// but that also hides a MOVED MASTER: with two items in one 18% group, flipping ONE of them Taxable → Exempt
    /// leaves both legs standing at the same rate, so the signature is identical while the stamped taxable base and
    /// the tax both collapse. Only a flip that empties the WHOLE group is caught today, because only then does a
    /// leg disappear.
    ///
    /// <para><b>The money, derived by hand.</b> Alloy = round(7 × 300.07) = 2,100.49, Resin = round(9 × 150.11) =
    /// 1,350.99, so the group's taxable base = <b>3,451.48</b> and the tax = round(3,451.48 × 1800/10000) =
    /// round(621.2664) = 621.27, split CGST = round(310.635) = <b>310.64</b>, SGST = 621.27 − 310.64 =
    /// <b>310.63</b>; supplier credit = 3,451.48 + 621.27 = <b>4,072.75</b>.
    /// With Resin exempt the SAME rows value at a base of 2,100.49 and a tax of round(378.0882) = 378.09
    /// (CGST 189.05, SGST 189.04) — the goods are still bought, so the value leg stays 3,451.48 and the supplier's
    /// credit would fall 4,072.75 → 3,451.48 + 378.09 = 3,829.57: <b>₹243.18</b> on a narration edit.</para>
    /// </summary>
    [Fact]
    public void A_taxability_flip_masked_by_a_same_rate_sibling_is_refused_at_accept_by_name()
    {
        using var book = AlterationBook.New("maskedflip");
        var kit = SeedPurchaseKit(book);
        var items = SeedShapeBlindItems(kit);
        var posted = PostShapeBlindInvoice(
            kit,
            new[] { (items.Alloy, AlloyQty, AlloyRate), (items.Resin, ResinQty, ResinRate) },
            "Masked-flip nonce ONE");

        Assert.Equal(3451.48m, posted.Lines.Single(l => l.LedgerId == kit.Purchases.Id).Amount.Amount);
        Assert.Equal(3451.48m, StampedCentralBase(posted));
        Assert.Equal(310.64m, HeadOn(posted, GstTaxHead.Central));
        Assert.Equal(310.63m, HeadOn(posted, GstTaxHead.State));
        Assert.Equal(4072.75m, posted.Lines.Single(l => l.LedgerId == kit.Supplier.Id).Amount.Amount);

        var before = book.Export();

        var open = book.ForAlter(posted.Id);
        Assert.False(open.IsRefused, open.Refusal);
        var entry = open.Entry!;
        entry.Narration = "Masked-flip nonce TWO";        // the ONLY thing the operator changes

        items.Resin.Gst!.Taxability = GstTaxability.Exempt;   // ONE of the two items leaves the tax base

        Assert.False(entry.AcceptAlteration());
        Assert.DoesNotContain("not the shape it was posted with", entry.Message!, StringComparison.Ordinal);
        Assert.Contains("378.09", entry.Message!, StringComparison.Ordinal);      // re-derived tax
        Assert.Contains("621.27", entry.Message!, StringComparison.Ordinal);      // stamped tax
        Assert.Contains("2,100.49", entry.Message!, StringComparison.Ordinal);    // re-derived base
        Assert.Contains("3,451.48", entry.Message!, StringComparison.Ordinal);    // stamped base

        items.Resin.Gst!.Taxability = GstTaxability.Taxable;
        Assert.Equal(before, book.Export());
    }

    /// <summary>
    /// 🔴 <b>THE NEGATIVE CONTROL — an ORDINARY amendment with the masters untouched is still ACCEPTED, and the
    /// tax still moves.</b> A drift detector that compares AMOUNTS is only safe because it re-prices the
    /// <b>POSTED</b> rows; one that compared the amended tax against the stamped tax would refuse every real
    /// quantity change and become a blanket refusal wearing the costume of a guard. This drives exactly that path.
    ///
    /// <para><b>Derived by hand.</b> Alloy 7 → 8 units: round(8 × 300.07) = 2,400.56, so the group's base becomes
    /// 2,400.56 + 1,350.99 = <b>3,751.55</b> and the tax round(3,751.55 × 1800/10000) = round(675.279) = 675.28,
    /// split CGST = round(337.64) = <b>337.64</b> and SGST = 675.28 − 337.64 = <b>337.64</b>; supplier credit =
    /// 3,751.55 + 675.28 = <b>4,426.83</b>.</para>
    /// </summary>
    [Fact]
    public void An_ordinary_quantity_amendment_of_a_same_rate_invoice_is_still_accepted()
    {
        using var book = AlterationBook.New("maskedflipok");
        var kit = SeedPurchaseKit(book);
        var items = SeedShapeBlindItems(kit);
        var posted = PostShapeBlindInvoice(
            kit,
            new[] { (items.Alloy, AlloyQty, AlloyRate), (items.Resin, ResinQty, ResinRate) },
            "Masked-flip nonce ONE");
        Assert.Equal(4072.75m, posted.Lines.Single(l => l.LedgerId == kit.Supplier.Id).Amount.Amount);

        var entry = book.ForAlter(posted.Id).Entry!;
        var rows = entry.InventoryLines.Where(l => !l.IsBlank).ToList();
        Assert.Equal(2, rows.Count);
        rows[0].QuantityText = "8";                       // 7 → 8, and NO master is touched

        Assert.True(entry.AcceptAlteration(), entry.Message);

        var after = book.Company.FindVoucher(posted.Id)!;
        Assert.Equal(3751.55m, after.Lines.Single(l => l.LedgerId == kit.Purchases.Id).Amount.Amount);
        Assert.Equal(3751.55m, StampedCentralBase(after));
        Assert.Equal(337.64m, HeadOn(after, GstTaxHead.Central));
        Assert.Equal(337.64m, HeadOn(after, GstTaxHead.State));
        Assert.Equal(4426.83m, after.Lines.Single(l => l.LedgerId == kit.Supplier.Id).Amount.Amount);
    }

    /// <summary>
    /// 🔴 Ctrl+H on an altering item invoice must not become a back door to the plain grid, which does not hold
    /// the stock lines at all — accepting there would replace the invoice with a stock-free pair of rows.
    /// </summary>
    [Fact]
    public void Accepting_a_posted_item_invoice_from_the_plain_grid_is_refused_by_name()
    {
        using var book = AlterationBook.New("modeflip");
        var kit = SeedPurchaseKit(book);
        var posted = PostFatPurchaseInvoice(kit);
        var before = book.Export();

        var entry = book.ForAlter(posted.Id).Entry!;
        entry.Mode = VoucherEntryMode.AsVoucher;

        Assert.False(entry.AcceptAlteration());
        Assert.Contains("ITEM INVOICE", entry.Message!, StringComparison.Ordinal);
        Assert.Equal(before, book.Export());
    }

    /// <summary>
    /// 🔴 A line stated in a COMPOUND unit that the item no longer offers is refused by name. Falling back to the
    /// base unit silently would restate "3.5 Box @ 1,234.57" as "3.5 Nos @ 1,234.57" — the value leg would still
    /// foot, so nothing downstream would catch it; only the stock quantity would move, by the conversion factor.
    /// </summary>
    [Fact]
    public void A_line_unit_the_item_no_longer_offers_is_refused_by_name()
    {
        using var book = AlterationBook.New("unitdrift");
        var kit = SeedPurchaseKit(book);
        var posted = PostFatPurchaseInvoice(kit);
        Assert.Equal(kit.BoxOfNos.Id, posted.InventoryLines[0].UnitId);

        // Repoint the item's base unit: "Box-Nos" no longer reduces to it, so the picker stops offering it.
        kit.Widget.BaseUnitId = book.Company.Units.Single(u => u.Symbol == "Box").Id;

        var open = book.ForAlter(posted.Id);
        Assert.True(open.IsRefused);
        Assert.Contains("a unit this item no longer offers", open.Refusal!, StringComparison.Ordinal);
    }

    /// <summary>
    /// 🔴 A posted leg that is NONE of the four an item invoice builds is refused by name. Silently ignoring it
    /// would drop it from the replacement AND the voucher would still balance — the party leg is derived from the
    /// item rows, so it re-foots without the missing leg and nothing downstream would report the loss.
    /// </summary>
    [Fact]
    public void An_item_invoice_carrying_a_leg_the_screen_does_not_build_is_refused_by_name()
    {
        using var book = AlterationBook.New("strayleg");
        var kit = SeedPurchaseKit(book);
        var other = book.Ledger("Retention Payable", "Sundry Creditors");
        var voucher = new Voucher(
            Guid.NewGuid(), kit.PurchaseType.Id, book.On(),
            new[]
            {
                new EntryLine(kit.Purchases.Id, new Money(100m), DrCr.Debit),
                new EntryLine(kit.Supplier.Id, new Money(60m), DrCr.Credit),
                new EntryLine(other.Id, new Money(40m), DrCr.Credit),
            },
            partyId: kit.Supplier.Id,
            inventoryLines: new[] { new VoucherInventoryLine(kit.Widget.Id, kit.Main.Id, 2m, new Money(50m)) });
        new LedgerService(book.Company).Post(voucher);

        var open = book.ForAlter(voucher.Id);
        Assert.True(open.IsRefused);
        Assert.Contains("Retention Payable", open.Refusal!, StringComparison.Ordinal);
        Assert.Contains("none of the four", open.Refusal!, StringComparison.Ordinal);
    }

    // ---------------------------------------------------------------- the item grid's own derived-leg arms
    //
    // Each of these shapes is UNREACHABLE from the screen — the item grid runs no withholding, collects no TCS and
    // stamps no reverse charge — so each can only arrive from an import. They are asserted on the PREDICATE, over a
    // hand-built voucher, for the same reason An_item_invoice_is_refused_by_name is: the refusal is about what the
    // screen cannot re-derive, not about what a posting path can produce. Without these the four arms would be
    // guards no test can fail, which is dead code wearing the costume of safety.

    private static Voucher HandBuiltPurchaseItemInvoice(
        AlterationBook book, PurchaseKit kit, Func<Guid, Guid, EntryLine[]> legs)
    {
        var dr = book.Ledger("HB Dr", "Purchase Accounts");
        var cr = book.Ledger("HB Cr", "Sundry Creditors");
        return new Voucher(
            Guid.NewGuid(), kit.PurchaseType.Id, book.On(), legs(dr.Id, cr.Id),
            inventoryLines: new[] { new VoucherInventoryLine(kit.Widget.Id, kit.Main.Id, 2m, new Money(50m)) });
    }

    [Fact]
    public void An_item_invoice_carrying_a_withholding_is_refused_by_name()
    {
        using var book = AlterationBook.New("itemtds");
        var kit = SeedPurchaseKit(book);
        var voucher = HandBuiltPurchaseItemInvoice(book, kit, (dr, cr) => new[]
        {
            new EntryLine(dr, new Money(100m), DrCr.Debit),
            new EntryLine(cr, new Money(100m), DrCr.Credit,
                tds: new TdsLineTax(Guid.NewGuid(), "194J(b)", new Money(100m), 1000, new Money(10m), cr, true)),
        });

        var refusal = VoucherAlterationEligibility.RefusalFor(book.Company, voucher, kit.PurchaseType);
        Assert.False(string.IsNullOrWhiteSpace(refusal));
        Assert.Contains("194J(b)", refusal!, StringComparison.Ordinal);
        Assert.Contains("computes no withholding", refusal!, StringComparison.Ordinal);
    }

    [Fact]
    public void A_purchase_item_invoice_carrying_a_TCS_collection_is_refused_by_name()
    {
        using var book = AlterationBook.New("itemtcs");
        var kit = SeedPurchaseKit(book);
        var voucher = HandBuiltPurchaseItemInvoice(book, kit, (dr, cr) => new[]
        {
            new EntryLine(dr, new Money(100m), DrCr.Debit,
                tcs: new TcsLineTax(Guid.NewGuid(), "206C(1H)", new Money(100m), 10, new Money(1m), dr, true)),
            new EntryLine(cr, new Money(100m), DrCr.Credit),
        });

        var refusal = VoucherAlterationEligibility.RefusalFor(book.Company, voucher, kit.PurchaseType);
        Assert.False(string.IsNullOrWhiteSpace(refusal));
        Assert.Contains("206C(1H)", refusal!, StringComparison.Ordinal);
        Assert.Contains("Form 27EQ", refusal!, StringComparison.Ordinal);
        Assert.Contains("only a Sales item invoice computes them", refusal!, StringComparison.Ordinal);
    }

    [Fact]
    public void An_item_invoice_carrying_a_reverse_charge_pair_is_refused_by_name()
    {
        using var book = AlterationBook.New("itemrcm");
        var kit = SeedPurchaseKit(book);
        var voucher = HandBuiltPurchaseItemInvoice(book, kit, (dr, cr) => new[]
        {
            new EntryLine(dr, new Money(100m), DrCr.Debit),
            new EntryLine(cr, new Money(100m), DrCr.Credit,
                gst: new GstLineTax(GstTaxHead.Integrated, 1800, new Money(100m), isReverseCharge: true)),
        });

        var refusal = VoucherAlterationEligibility.RefusalFor(book.Company, voucher, kit.PurchaseType);
        Assert.False(string.IsNullOrWhiteSpace(refusal));
        Assert.Contains("reverse-charge", refusal!, StringComparison.Ordinal);
    }

    /// <summary>
    /// 🔴 And the routing that makes the four arms above the RIGHT question for this family: an ORDINARY GST stamp
    /// on an item invoice must NOT be refused. <c>VoucherAlterationDerivedLegs.Invert</c> refuses exactly that
    /// shape — correctly, for the Dr/Cr grid, which has no engine that writes one — so routing an item invoice
    /// through it would refuse every GST-bearing purchase invoice in existence.
    /// </summary>
    [Fact]
    public void An_ordinary_gst_stamp_on_an_item_invoice_is_not_refused_although_the_plain_grid_refuses_it()
    {
        using var book = AlterationBook.New("itemgstok");
        var kit = SeedPurchaseKit(book);
        var posted = PostFatPurchaseInvoice(kit);

        // The invoice really does carry engine-stamped GST…
        Assert.Contains(posted.Lines, l => l.HasGst);
        // …the plain-grid inverse really does refuse that shape…
        Assert.NotNull(VoucherAlterationDerivedLegs.Invert(book.Company, posted, out _));
        // …and the item grid opens it anyway, because ComputeItemInvoiceGst re-derives it.
        Assert.Null(VoucherAlterationEligibility.RefusalFor(book.Company, posted.Id));
    }

    /// <summary>An item invoice with no party recorded cannot derive its party leg, and is refused by name rather
    /// than opened over a party field the screen would then fill with "(none)".</summary>
    [Fact]
    public void An_item_invoice_with_no_party_is_refused_by_name()
    {
        using var book = AlterationBook.New("itemnoparty");
        var kit = SeedPurchaseKit(book);
        var dr = book.Ledger("NP Dr", "Purchase Accounts");
        var cr = book.Ledger("NP Cr", "Sundry Creditors");
        var voucher = new Voucher(
            Guid.NewGuid(), kit.PurchaseType.Id, book.On(),
            new[]
            {
                new EntryLine(dr.Id, new Money(100m), DrCr.Debit),
                new EntryLine(cr.Id, new Money(100m), DrCr.Credit),
            },
            inventoryLines: new[] { new VoucherInventoryLine(kit.Widget.Id, kit.Main.Id, 2m, new Money(50m)) });
        new LedgerService(book.Company).Post(voucher);

        var open = book.ForAlter(voucher.Id);
        Assert.True(open.IsRefused);
        Assert.Contains("no party ledger", open.Refusal!, StringComparison.Ordinal);
    }

    // ================================================================ (C) POS

    private sealed class PosKit
    {
        public required AlterationBook Book { get; init; }
        public required VoucherType PosType { get; init; }
        public required StockItem Widget { get; init; }
        public required Godown Main { get; init; }
        public required DomainLedger Sales { get; init; }
        public required DomainLedger Gift { get; init; }
        public required DomainLedger Card { get; init; }
        public required DomainLedger Cheque { get; init; }
        public required DomainLedger Cash { get; init; }
        public required DomainLedger Customer { get; init; }
    }

    private static PosKit SeedPosKit(AlterationBook book)
    {
        var c = book.Company;
        book.EnableGst();

        var masters = new InventoryService(c);
        var group = masters.CreateStockGroup("Retail Goods");
        var nos = masters.CreateSimpleUnit("Nos", "Numbers", decimalPlaces: 3);
        var widget = masters.CreateStockItem("Shelf Widget", group.Id, nos.Id);
        widget.Gst = new StockItemGstDetails { Taxability = GstTaxability.Taxable, RateBasisPoints = 1800 };

        var kit = new PosKit
        {
            Book = book,
            PosType = new VoucherType(Guid.NewGuid(), "Sales (POS)", VoucherBaseType.Sales, useForPos: true,
                posConfig: new PosConfig()),
            Widget = widget,
            Main = c.MainLocation!,
            Sales = book.Ledger("Retail Sales", "Sales Accounts"),
            Gift = book.Ledger("Gift Vouchers Issued", "Sundry Debtors"),
            Card = book.Ledger("Card Settlement A/c", "Bank Accounts"),
            Cheque = book.Ledger("Cheque Collection A/c", "Bank Accounts"),
            Cash = book.Ledger("Till Cash", "Cash-in-Hand"),
            Customer = book.Ledger("Loyalty Customer", "Sundry Debtors"),
        };
        c.AddVoucherType(kit.PosType);
        book.Storage.Save(c);
        return kit;
    }

    private static PosBillingViewModel NewPos(PosKit kit) =>
        new(kit.Book.Company, kit.PosType, kit.Book.Storage, onSaved: () => { }, onCancelled: () => { });

    /// <summary>
    /// Posts a MULTI-TENDER POS bill through the real screen: two item rows, a gift + card + cheque split with the
    /// residual in cash, an over-tender producing change, and the card/bank/cheque references filled. Every figure
    /// is a distinct nonce.
    /// </summary>
    private static Voucher PostFatPosBill(PosKit kit, string narration = "POS nonce ONE")
    {
        var vm = NewPos(kit);
        vm.Date = kit.Book.On(4);
        vm.Narration = narration;
        vm.SelectedParty = vm.Parties.Single(p => p.Ledger?.Id == kit.Customer.Id);
        vm.SelectedSalesLedger = vm.SalesLedgers.Single(l => l.Id == kit.Sales.Id);
        vm.SelectedGodown = vm.Godowns.Single(g => g.Id == kit.Main.Id);

        var first = vm.Items[0];
        first.SelectedItem = vm.StockItems.Single(i => i.Id == kit.Widget.Id);
        first.QuantityText = "2";
        first.RateText = "1111.13";

        var second = vm.AddItemLine();
        second.SelectedItem = vm.StockItems.Single(i => i.Id == kit.Widget.Id);
        second.SelectedGodown = vm.Godowns.Single(g => g.Id == kit.Main.Id);
        second.QuantityText = "3";
        second.RateText = "222.27";

        vm.IsMultiTender = true;
        vm.Tenders[0].SelectedLedger = kit.Gift;
        vm.Tenders[0].AmountText = "101.03";
        vm.Tenders[1].SelectedLedger = kit.Card;
        vm.Tenders[1].AmountText = "1007.09";
        vm.Tenders[1].CardNo = "XXXX-4417";
        vm.Tenders[2].SelectedLedger = kit.Cheque;
        vm.Tenders[2].AmountText = "503.11";
        vm.Tenders[2].BankName = "Nonce Bank";
        vm.Tenders[2].ChequeNo = "CHQ-90213";
        vm.Tenders[3].SelectedLedger = kit.Cash;
        vm.Tenders[3].CashTenderedText = "2500";

        Assert.True(vm.Accept(), vm.Message);
        return kit.Book.Company.Vouchers.Last(v => v.TypeId == kit.PosType.Id);
    }

    /// <summary>🔴 The POS round trip: re-opened and re-accepted with nothing changed, the canonical export is
    /// BYTE-IDENTICAL, in memory and on disk — tender split, change, card/cheque references and all.</summary>
    [Fact]
    public void A_pos_bill_re_accepted_unchanged_is_byte_identical()
    {
        using var book = AlterationBook.New("posalter");
        var kit = SeedPosKit(book);
        var posted = PostFatPosBill(kit);
        Assert.Equal(4, posted.PosTenders.Count);

        var before = book.Export();
        var beforeOnDisk = book.ExportReloaded();

        var open = PosBillingViewModel.ForAlter(
            book.Company, posted.Id, book.Storage, onSaved: () => { }, onCancelled: () => { });
        Assert.False(open.IsRefused, open.Refusal);
        var vm = open.Entry!;
        Assert.True(vm.IsAltering);
        Assert.True(vm.AcceptAlteration(), vm.Message);

        Assert.Equal(before, book.Export());
        Assert.Equal(beforeOnDisk, book.ExportReloaded());
    }

    /// <summary>
    /// 🔴🔴 <b>A FAILED SAVE ON A POS ALTERATION MUST NOT FALSIFY THE AUDIT LOG.</b> Found by sweeping the class
    /// behind the inventory door's blocking finding rather than the instance: this arm already caught on
    /// <c>SaveFailure.IsReportable</c>, reported, and rolled the swap back, so the OPERATOR was told — but it never
    /// discarded the two <c>Alter</c> edit-log entries the failed <c>Replace</c> and the rollback <c>Replace</c>
    /// appended. The whole-window rollback in <c>AcceptAlteration</c> unwinds LEDGERS an engine created and knows
    /// nothing about the log, so nothing else was going to catch them.
    ///
    /// <para><b>The exposure is the later save, not this one.</b> A throwing save persists nothing, so the bogus
    /// entries do not reach disk here — they sit in the in-memory <c>Company</c> until the next SUCCESSFUL save on
    /// any screen writes them out as two alterations of a bill nobody altered.</para>
    ///
    /// <para><b>Provoked as the accounting door's own save-failure test provokes it:</b> <c>CompanyStorage.Save</c>
    /// opens with <c>Company.EnsureValid()</c>, which throws <c>ArgumentException</c> on a bad PIN.</para>
    ///
    /// <para><b>Fails without the fix</b> at the final assertion with THREE <c>Alter</c> entries where one is
    /// owed.</para>
    /// </summary>
    [Fact]
    public void A_failed_save_on_a_pos_alteration_leaves_the_audit_log_byte_identical()
    {
        using var book = AlterationBook.New("possavefail");
        var kit = SeedPosKit(book);
        var posted = PostFatPosBill(kit);
        var logBefore = book.Company.VoucherEditLog.Select(e => e.Id).ToList();

        var open = PosBillingViewModel.ForAlter(
            book.Company, posted.Id, book.Storage, onSaved: () => { }, onCancelled: () => { });
        Assert.False(open.IsRefused, open.Refusal);
        var vm = open.Entry!;
        vm.Narration = "POS nonce TWO";

        book.Company.Pin = "NOT-A-PIN";               // the next Save throws ArgumentException out of EnsureValid

        Assert.False(vm.AcceptAlteration());
        Assert.Contains("Could not save the company", vm.Message!, StringComparison.Ordinal);
        Assert.Contains("nothing was changed", vm.Message!, StringComparison.OrdinalIgnoreCase);

        // THE LOG IS BYTE-IDENTICAL — by entry identity, not merely by count.
        Assert.Equal(logBefore, book.Company.VoucherEditLog.Select(e => e.Id).ToList());

        // 🔴 And a LATER SUCCESSFUL alteration persists exactly ONE Alter entry, not three.
        book.Company.Pin = null;
        vm.Narration = "POS nonce THREE";
        Assert.True(vm.AcceptAlteration(), vm.Message);

        var alters = book.Company.VoucherEditLog
            .Where(e => e.Verb == VoucherEditVerb.Alter && e.VoucherId == posted.Id).ToList();
        Assert.Single(alters);
        Assert.Equal("POS nonce THREE", book.Company.FindVoucher(posted.Id)!.Narration);
    }

    /// <summary>
    /// 🔴🔴 <b>THE SAME UNPINNED DIRECTION ON THE POS DOOR: the discard must take the TWO entries this failure
    /// appended and NOT ONE MORE.</b> The sibling test above captures its <c>logBefore</c> from an <b>empty</b>
    /// log, so raising the discard loop's bound leaves it green — the extra iteration finds nothing to pop. With
    /// committed history underneath, that same extra iteration deletes a REAL alteration entry: the loop pops by
    /// POSITION and <c>DiscardUncommittedEditLogEntry</c>'s only bound is "must be the last entry", which a
    /// committed entry satisfies perfectly once the two fictitious ones are off.
    ///
    /// <para><b>Fixture: one real alteration saved first</b> (nonce TWO, committed and on disk), then the failing
    /// attempt over the top of it. What survives is matched BY IDENTITY, and the closing assertion is read from
    /// the company <b>reloaded from the <c>.db</c></b> — the audit trail as the operator would actually find
    /// it — because the exposure was always the NEXT successful save, never the throwing one.</para>
    ///
    /// <para><b>Fails with the loop at 3</b> at the surviving-entry assertion: the committed entry is gone.</para>
    /// </summary>
    [Fact]
    public void A_failed_save_on_a_pos_alteration_leaves_committed_history_standing()
    {
        using var book = AlterationBook.New("poshistory");
        var kit = SeedPosKit(book);
        var posted = PostFatPosBill(kit);

        // (1) ONE REAL ALTERATION, SAVED — the committed history the failure arm must not touch.
        var first = PosBillingViewModel.ForAlter(
            book.Company, posted.Id, book.Storage, onSaved: () => { }, onCancelled: () => { });
        Assert.False(first.IsRefused, first.Refusal);
        first.Entry!.Narration = "POS nonce TWO";
        Assert.True(first.Entry!.AcceptAlteration(), first.Entry!.Message);

        // The log is NOT empty when the next save fails — which is the whole point of this fixture.
        var committedId = Assert.Single(book.Company.VoucherEditLog).Id;

        // (2) THE FAILING ATTEMPT, on top of that history.
        var open = PosBillingViewModel.ForAlter(
            book.Company, posted.Id, book.Storage, onSaved: () => { }, onCancelled: () => { });
        Assert.False(open.IsRefused, open.Refusal);
        var vm = open.Entry!;
        vm.Narration = "POS nonce THREE";
        book.Company.Pin = "NOT-A-PIN";               // the next Save throws ArgumentException out of EnsureValid

        Assert.False(vm.AcceptAlteration());
        Assert.Contains("Could not save the company", vm.Message!, StringComparison.Ordinal);

        // (3) 🔴 THE COMMITTED ENTRY STILL STANDS. With the discard loop at 3 this log is EMPTY.
        Assert.Equal(committedId, Assert.Single(book.Company.VoucherEditLog).Id);
        Assert.Equal("POS nonce TWO", book.Company.FindVoucher(posted.Id)!.Narration);

        // (4) THE EMITTED ARTEFACT — the next successful save writes the real history and nothing else.
        book.Company.Pin = null;
        vm.Narration = "POS nonce FOUR";
        Assert.True(vm.AcceptAlteration(), vm.Message);

        var onDisk = book.Storage.Load(book.Storage.ListCompanies().Single(e => e.Name == book.Company.Name));
        var altersOnDisk = onDisk.VoucherEditLog
            .Where(e => e.Verb == VoucherEditVerb.Alter && e.VoucherId == posted.Id).ToList();
        Assert.Equal(2, altersOnDisk.Count);
        Assert.Contains(committedId, altersOnDisk.Select(e => e.Id));
        Assert.Equal("POS nonce FOUR", onDisk.FindVoucher(posted.Id)!.Narration);
    }

    /// <summary>The POS detail survives FIELD BY FIELD — every tender's ledger, amount, reference and the cash
    /// tendered/change, plus both item rows.</summary>
    [Fact]
    public void A_pos_bill_rehydrates_every_tender_and_item_field()
    {
        using var book = AlterationBook.New("posfields");
        var kit = SeedPosKit(book);
        var posted = PostFatPosBill(kit);

        var open = PosBillingViewModel.ForAlter(
            book.Company, posted.Id, book.Storage, onSaved: () => { }, onCancelled: () => { });
        Assert.False(open.IsRefused, open.Refusal);
        var vm = open.Entry!;

        Assert.Equal(posted.Date, vm.Date);
        Assert.Equal("POS nonce ONE", vm.Narration);
        Assert.Equal(kit.Customer.Id, vm.SelectedParty!.Ledger!.Id);
        Assert.Equal(kit.Sales.Id, vm.SelectedSalesLedger!.Id);
        Assert.True(vm.IsMultiTender);

        var rows = vm.Items.Where(l => !l.IsBlank).ToList();
        Assert.Equal(2, rows.Count);
        Assert.Equal(2m, rows[0].ParsedQuantity);
        Assert.Equal(1111.13m, rows[0].EffectiveRate!.Value.Amount);
        Assert.Equal(3m, rows[1].ParsedQuantity);
        Assert.Equal(222.27m, rows[1].EffectiveRate!.Value.Amount);
        Assert.Equal(kit.Main.Id, rows[1].SelectedGodown!.Id);

        Assert.Equal(kit.Gift.Id, vm.Tenders[0].SelectedLedger!.Id);
        Assert.Equal(101.03m, vm.Tenders[0].ParsedAmount);
        Assert.Equal(kit.Card.Id, vm.Tenders[1].SelectedLedger!.Id);
        Assert.Equal(1007.09m, vm.Tenders[1].ParsedAmount);
        Assert.Equal("XXXX-4417", vm.Tenders[1].CardNo);
        Assert.Equal(kit.Cheque.Id, vm.Tenders[2].SelectedLedger!.Id);
        Assert.Equal(503.11m, vm.Tenders[2].ParsedAmount);
        Assert.Equal("Nonce Bank", vm.Tenders[2].BankName);
        Assert.Equal("CHQ-90213", vm.Tenders[2].ChequeNo);
        Assert.Equal(kit.Cash.Id, vm.CashRow.SelectedLedger!.Id);
        Assert.Equal(2500m, vm.CashRow.ParsedCashTendered);

        var postedCash = posted.PosTenders.Single(t => t.Type == PosTenderType.Cash);
        Assert.Equal(postedCash.Amount.Amount, vm.CashRow.ParsedAmount);
        Assert.Equal(IndianFormat.AmountAlways(postedCash.Change!.Value.Amount), vm.ChangeText);
    }

    /// <summary>Altering ONE unrelated field on a POS bill moves ONLY that field.</summary>
    [Fact]
    public void Altering_one_unrelated_field_on_a_pos_bill_moves_only_that_field()
    {
        using var book = AlterationBook.New("posonefield");
        var kit = SeedPosKit(book);
        var posted = PostFatPosBill(kit);
        var before = System.Text.Encoding.UTF8.GetString(book.Export());

        var vm = PosBillingViewModel.ForAlter(
            book.Company, posted.Id, book.Storage, onSaved: () => { }, onCancelled: () => { }).Entry!;
        vm.Narration = "POS nonce TWO";
        Assert.True(vm.AcceptAlteration(), vm.Message);

        var after = System.Text.Encoding.UTF8.GetString(book.Export());
        Assert.Contains("POS nonce ONE", before, StringComparison.Ordinal);
        Assert.Equal(before.Replace("POS nonce ONE", "POS nonce TWO", StringComparison.Ordinal), after);
    }

    /// <summary>The accounting entry screen still refuses a POS bill, by name — its grids have no tender panel —
    /// and the sentence now points at the screen that DOES open it.</summary>
    [Fact]
    public void The_accounting_entry_screen_still_refuses_a_pos_bill_and_names_the_pos_screen()
    {
        using var book = AlterationBook.New("posrefused");
        var kit = SeedPosKit(book);
        var posted = PostFatPosBill(kit);

        var refusal = VoucherAlterationEligibility.RefusalFor(book.Company, posted.Id);
        Assert.False(string.IsNullOrWhiteSpace(refusal));
        Assert.Contains("POS bill", refusal!, StringComparison.Ordinal);
        Assert.Contains("tender", refusal!, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("POS billing screen", refusal!, StringComparison.Ordinal);

        // …and the POS door does open it.
        Assert.Null(PosAlterationEligibility.RefusalFor(book.Company, posted.Id));
    }

    /// <summary>The POS door refuses a voucher that is not a POS bill, by name, rather than opening a tender panel
    /// over a voucher that has no tenders.</summary>
    [Fact]
    public void The_pos_door_refuses_a_non_pos_voucher_by_name()
    {
        using var book = AlterationBook.New("posdoor");
        var journal = book.PostPlainPair(VoucherBaseType.Journal);

        var refusal = PosAlterationEligibility.RefusalFor(book.Company, journal.Id);
        Assert.False(string.IsNullOrWhiteSpace(refusal));
        Assert.Contains("not a POS voucher type", refusal!, StringComparison.Ordinal);
    }

    /// <summary>A tender ledger moved out of its required group after posting is refused by name — re-accepting
    /// would move the payment to another ledger, or be refused by the engine in words the operator never saw.</summary>
    [Fact]
    public void A_tender_ledger_moved_out_of_its_group_is_refused_by_name()
    {
        using var book = AlterationBook.New("tenderdrift");
        var kit = SeedPosKit(book);
        var posted = PostFatPosBill(kit);

        kit.Card.GroupId = book.Company.FindGroupByName("Indirect Expenses")!.Id;

        var open = PosBillingViewModel.ForAlter(
            book.Company, posted.Id, book.Storage, onSaved: () => { }, onCancelled: () => { });
        Assert.True(open.IsRefused);
        Assert.Contains("tender debits is no longer", open.Refusal!, StringComparison.Ordinal);
    }

    /// <summary>
    /// Editing a POS bill really does move it: dropping an item quantity lowers the bill, the cash residual is
    /// re-cut against the unchanged non-cash tenders, and the change rises. The round-trip tests above would pass
    /// on a screen that silently ignored every edit, so this is the opposite direction.
    /// </summary>
    [Fact]
    public void Altering_a_pos_item_quantity_re_cuts_the_cash_residual()
    {
        using var book = AlterationBook.New("posqty");
        var kit = SeedPosKit(book);
        var posted = PostFatPosBill(kit);
        var cashBefore = posted.PosTenders.Single(t => t.Type == PosTenderType.Cash).Amount.Amount;
        var cardBefore = posted.PosTenders.Single(t => t.Type == PosTenderType.Card).Amount.Amount;

        var vm = PosBillingViewModel.ForAlter(
            book.Company, posted.Id, book.Storage, onSaved: () => { }, onCancelled: () => { }).Entry!;
        vm.Items[0].QuantityText = "1";        // was 2
        Assert.True(vm.AcceptAlteration(), vm.Message);

        var altered = book.Company.FindVoucher(posted.Id)!;
        Assert.Equal(posted.Id, altered.Id);
        Assert.Equal(1m, altered.InventoryLines[0].Quantity);

        var cashAfter = altered.PosTenders.Single(t => t.Type == PosTenderType.Cash);
        Assert.True(cashAfter.Amount.Amount < cashBefore);                       // the residual fell…
        Assert.Equal(cardBefore, altered.PosTenders.Single(t => t.Type == PosTenderType.Card).Amount.Amount);
        Assert.Equal(2500m, cashAfter.Tendered!.Value.Amount);                   // …the tendered cash did not…
        Assert.Equal(2500m - cashAfter.Amount.Amount, cashAfter.Change!.Value.Amount);  // …so the change rose.

        // The tender split still foots to the bill, which is what the engine enforces.
        Assert.Equal(altered.TotalDebit.Amount, altered.PosTenders.Sum(t => t.Amount.Amount));
    }

    /// <summary>A POS bill crediting two separate value legs cannot be re-keyed — the screen derives exactly one —
    /// so it is refused by name rather than silently collapsing the two into the picked Sales ledger.</summary>
    [Fact]
    public void A_pos_bill_with_two_value_legs_is_refused_by_name()
    {
        using var book = AlterationBook.New("postwolegs");
        var kit = SeedPosKit(book);
        var other = book.Ledger("Second Sales", "Sales Accounts");
        var voucher = new Voucher(
            Guid.NewGuid(), kit.PosType.Id, book.On(),
            new[]
            {
                new EntryLine(kit.Cash.Id, new Money(100m), DrCr.Debit),
                new EntryLine(kit.Sales.Id, new Money(60m), DrCr.Credit),
                new EntryLine(other.Id, new Money(40m), DrCr.Credit),
            },
            inventoryLines: new[] { new VoucherInventoryLine(kit.Widget.Id, kit.Main.Id, 2m, new Money(50m)) },
            posTenders: new[]
            {
                new PosTender(PosTenderType.Cash, kit.Cash.Id, new Money(100m),
                    Tendered: new Money(100m), Change: Money.Zero),
            });
        new LedgerService(book.Company).Post(voucher);

        var open = PosBillingViewModel.ForAlter(
            book.Company, voucher.Id, book.Storage, onSaved: () => { }, onCancelled: () => { });
        Assert.True(open.IsRefused);
        Assert.Contains("2 separate value legs", open.Refusal!, StringComparison.Ordinal);
    }

    /// <summary>A POS-typed voucher carrying NO tender records is refused by name — the payment panel would have to
    /// invent a split the bill never had.</summary>
    [Fact]
    public void A_pos_typed_voucher_with_no_tenders_is_refused_by_name()
    {
        using var book = AlterationBook.New("postenderless");
        var kit = SeedPosKit(book);
        var voucher = new Voucher(
            Guid.NewGuid(), kit.PosType.Id, book.On(),
            new[]
            {
                new EntryLine(kit.Customer.Id, new Money(100m), DrCr.Debit),
                new EntryLine(kit.Sales.Id, new Money(100m), DrCr.Credit),
            },
            partyId: kit.Customer.Id,
            inventoryLines: new[] { new VoucherInventoryLine(kit.Widget.Id, kit.Main.Id, 2m, new Money(50m)) });
        new LedgerService(book.Company).Post(voucher);

        var refusal = PosAlterationEligibility.RefusalFor(book.Company, voucher.Id);
        Assert.False(string.IsNullOrWhiteSpace(refusal));
        Assert.Contains("no tender records", refusal!, StringComparison.Ordinal);
    }

    /// <summary>
    /// 🔴 <b>THE SAME CESS PIN ON THE POS DOOR.</b> Both accept paths consume the tax-shape signature, and both
    /// are equally blind to a cess magnitude; a fix on one alone rebuilds the asymmetry between these two screens
    /// that this pair has already been criticised for. This is the POS half, driven on a bill this screen CANNOT
    /// re-derive: <c>PosBillingViewModel.ComputeGst</c> resolves no Compensation Cess at all, so a posted bill
    /// carrying a cess leg would be re-accepted with that leg silently dropped and the tender split re-derived
    /// against a smaller bill.
    ///
    /// <para>The bill is hand-built because no screen in the app can key one — which is precisely the point: this
    /// shape arrives by import, and <c>pos_tender_allocations</c> / the POS validator impose nothing that would
    /// stop it. Figures: taxable 1,000.00 at 18% ⇒ CGST 90.00 + SGST 90.00, plus a stamped cess of 120.00, settled
    /// by a single cash tender of 1,300.00.</para>
    /// </summary>
    [Fact]
    public void A_pos_bill_carrying_a_cess_leg_this_screen_cannot_re_derive_is_refused_at_accept_by_name()
    {
        using var book = AlterationBook.New("poscess");
        var kit = SeedPosKit(book);
        PostFatPosBill(kit);                       // through the real screen, so the Output tax ledgers exist

        var gst = new GstService(book.Company);
        gst.EnsureCessLedgers();
        var cessLedger = gst.FindTaxLedger(GstTaxHead.Cess, GstTaxDirection.Output)!;
        var cgstLedger = gst.FindTaxLedger(GstTaxHead.Central, GstTaxDirection.Output)!;
        var sgstLedger = gst.FindTaxLedger(GstTaxHead.State, GstTaxDirection.Output)!;

        var taxable = new Money(1000m);
        var withCess = new Voucher(
            Guid.NewGuid(), kit.PosType.Id, book.On(4),
            new[]
            {
                new EntryLine(kit.Cash.Id, new Money(1300m), DrCr.Debit),
                new EntryLine(kit.Sales.Id, taxable, DrCr.Credit),
                new EntryLine(cgstLedger.Id, new Money(90m), DrCr.Credit,
                    gst: new GstLineTax(GstTaxHead.Central, 900, taxable)),
                new EntryLine(sgstLedger.Id, new Money(90m), DrCr.Credit,
                    gst: new GstLineTax(GstTaxHead.State, 900, taxable)),
                new EntryLine(cessLedger.Id, new Money(120m), DrCr.Credit,
                    gst: new GstLineTax(GstTaxHead.Cess, 0, taxable)),
            },
            partyId: kit.Customer.Id,
            inventoryLines: new[] { new VoucherInventoryLine(kit.Widget.Id, kit.Main.Id, 1m, taxable) },
            posTenders: new[]
            {
                new PosTender(PosTenderType.Cash, kit.Cash.Id, new Money(1300m),
                    Tendered: new Money(1300m), Change: Money.Zero),
            });
        new LedgerService(book.Company).Post(withCess);

        var before = book.Export();

        var open = PosBillingViewModel.ForAlter(
            book.Company, withCess.Id, book.Storage, onSaved: () => { }, onCancelled: () => { });
        Assert.False(open.IsRefused, open.Refusal);

        Assert.False(open.Entry!.AcceptAlteration());
        Assert.Contains("Compensation Cess", open.Entry!.Message!, StringComparison.Ordinal);
        Assert.Contains("120.00", open.Entry!.Message!, StringComparison.Ordinal);

        Assert.Equal(before, book.Export());
    }

    /// <summary>
    /// 🔴 <b>THE POS ITEM-LINE HALF OF THE REHYDRATION, which nobody had exercised.</b> The POS rehydration
    /// rebuilds the item grid FLAT — one row per posted line — exactly as the accounting item grid does, and that
    /// is the partition the accounting side's Compensation-Cess drift came out of. This bill posts TWO lots of one
    /// item, each carrying its own batch label, and re-accepts with nothing changed.
    ///
    /// <para><b>Why flat is a true inverse HERE, stated so the claim can be checked rather than trusted.</b> The
    /// GST heads are computed on the rate-GROUP subtotal, so 0.75 + 1.25 lots of the same 18% item foot to the same
    /// Rs 1,180.00 group whether they arrive as one row or two — and the cess boundary that used to differ is now
    /// rounded per group too. On this screen the cess axis cannot arise at all: <c>ComputeGst</c> resolves no
    /// Compensation Cess, and a posted bill that carries a cess leg is refused at accept by name (see
    /// <see cref="A_pos_bill_carrying_a_cess_leg_this_screen_cannot_re_derive_is_refused_at_accept_by_name"/>).
    /// What is left for the flat rehydration to lose is the per-line detail — quantity, rate, godown, unit and the
    /// BATCH LABEL — and the export comparison below is what proves it does not.</para>
    /// </summary>
    [Fact]
    public void A_pos_bill_whose_item_lines_carry_batch_labels_is_byte_identical_after_a_no_op_alteration()
    {
        using var book = AlterationBook.New("posbatchrows");
        var kit = SeedPosKit(book);

        var vm = NewPos(kit);
        vm.Date = book.On(4);
        vm.Narration = "POS batch nonce";
        vm.SelectedParty = vm.Parties.Single(p => p.Ledger?.Id == kit.Customer.Id);
        vm.SelectedSalesLedger = vm.SalesLedgers.Single(l => l.Id == kit.Sales.Id);
        vm.SelectedGodown = vm.Godowns.Single(g => g.Id == kit.Main.Id);

        var first = vm.Items[0];
        first.SelectedItem = vm.StockItems.Single(i => i.Id == kit.Widget.Id);
        first.QuantityText = "0.75";
        first.RateText = "590.00";
        first.BatchLabel = "BN-77";

        var second = vm.AddItemLine();
        second.SelectedItem = vm.StockItems.Single(i => i.Id == kit.Widget.Id);
        second.SelectedGodown = vm.Godowns.Single(g => g.Id == kit.Main.Id);
        second.QuantityText = "1.25";
        second.RateText = "590.00";
        second.BatchLabel = "BN-88";

        vm.Tenders[3].SelectedLedger = kit.Cash;      // single mode: the cash row takes the whole bill
        Assert.True(vm.Accept(), vm.Message);

        var posted = book.Company.Vouchers.Last(v => v.TypeId == kit.PosType.Id);
        Assert.Equal(2, posted.InventoryLines.Count);
        Assert.Equal(new[] { "BN-77", "BN-88" }, posted.InventoryLines.Select(l => l.BatchLabel).ToArray());

        var before = book.Export();
        var beforeOnDisk = book.ExportReloaded();

        var open = PosBillingViewModel.ForAlter(
            book.Company, posted.Id, book.Storage, onSaved: () => { }, onCancelled: () => { });
        Assert.False(open.IsRefused, open.Refusal);

        // FLAT: one grid row per POSTED lot, which is the partition the re-derivation sees.
        Assert.Equal(2, open.Entry!.Items.Count(l => !l.IsBlank));
        Assert.True(open.Entry!.AcceptAlteration(), open.Entry!.Message);

        Assert.Equal(before, book.Export());
        Assert.Equal(beforeOnDisk, book.ExportReloaded());
    }

    // ---- the HAND-CUT POS shapes (review findings L1-pos-duplicate-tender-collapse and C12) ----------------
    //
    // Every bill below is hand-cut because no screen in the app can key one, which is exactly the point: these
    // shapes arrive by IMPORT. Neither the POS validator (EnsurePosTendersValid → EnsureBalanced + EnsureGrouping,
    // which check Σ tenders == total debit and each tender's ledger group, and nothing else) nor the store
    // (pos_tender_allocations keys on an AUTOINCREMENT surrogate, with no unique index on (voucher_id,
    // tender_type)) forbids two tenders of one kind, so a book really can hold one — proved on disk below.

    /// <summary>The hand-cut bill's one size: 2 Nos @ Rs 590.00 = Rs 1,180.00, credited to Retail Sales.</summary>
    private const decimal HandCutRate = 590m;
    private const decimal HandCutBillTotal = 1180m;      // 2 × 590.00

    /// <summary>
    /// Posts a HAND-CUT POS bill of the fixed size above and SAVES, so the shape is on disk as well as in memory.
    /// What varies per caller is the tender split and the debits that settle it — the two are handed in separately
    /// on purpose, so a caller can post the shape the screen would never build (two debits on one ledger, two
    /// tenders of one kind) without this helper deriving either from the other and hiding the thing under test.
    /// </summary>
    private static Voucher PostHandCutPosBill(
        PosKit kit,
        IEnumerable<(DomainLedger Ledger, decimal Amount)> tenderDebits,
        IEnumerable<PosTender> tenders,
        DateOnly? applicableUpto = null)
    {
        var lines = tenderDebits
            .Select(d => new EntryLine(d.Ledger.Id, new Money(d.Amount), DrCr.Debit))
            .Append(new EntryLine(kit.Sales.Id, new Money(HandCutBillTotal), DrCr.Credit))
            .ToList();

        var voucher = new Voucher(
            Guid.NewGuid(), kit.PosType.Id, kit.Book.On(4), lines,
            partyId: kit.Customer.Id,
            applicableUpto: applicableUpto,
            inventoryLines: new[]
            {
                new VoucherInventoryLine(kit.Widget.Id, kit.Main.Id, 2m, new Money(HandCutRate),
                    direction: StockDirection.Outward),
            },
            posTenders: tenders.ToArray());

        var posted = new LedgerService(kit.Book.Company).Post(voucher);
        kit.Book.Storage.Save(kit.Book.Company);
        return posted;
    }

    /// <summary>
    /// 🔴 <b>TWO TENDERS OF ONE KIND ARE REFUSED BY NAME — they used to be COLLAPSED, and the difference walked
    /// out of the bank and into the cash drawer.</b> The payment panel has four fixed rows, one per tender kind,
    /// and <c>RehydrateTenders</c> writes each posted tender into the row its TYPE selects, so the second of two
    /// Card tenders overwrote the first — amount, ledger and card reference alike.
    ///
    /// <para><b>The arithmetic of the defect, derived from the split below and not read off the screen.</b> Bill
    /// Rs 1,180.00, settled Card 600.00 + Card 400.00 + Cash 180.00. The one Card row is written 600.00 and then
    /// 400.00, so it holds 400.00; <c>Recalculate</c> re-cuts the cash residual as 1,180.00 − 400.00 = 780.00 and
    /// Σ tenders is 400.00 + 780.00 = 1,180.00 again, so the bill still foots and the screen still reports
    /// Balanced. Re-accepting posts Dr Card 400.00 + Dr Cash 780.00: the bank is Rs 600.00 short of the
    /// Rs 1,000.00 it was posted with and the drawer is Rs 600.00 over the Rs 180.00 it was posted with, on a
    /// bill the operator did not touch.</para>
    /// </summary>
    [Fact]
    public void A_pos_bill_settled_with_two_tenders_of_one_kind_is_refused_by_name()
    {
        using var book = AlterationBook.New("posdupetender");
        var kit = SeedPosKit(book);

        var posted = PostHandCutPosBill(
            kit,
            new[] { (kit.Card, 600m), (kit.Card, 400m), (kit.Cash, 180m) },
            new[]
            {
                new PosTender(PosTenderType.Card, kit.Card.Id, new Money(600m), CardNo: "XXXX-1111"),
                new PosTender(PosTenderType.Card, kit.Card.Id, new Money(400m), CardNo: "XXXX-2222"),
                new PosTender(PosTenderType.Cash, kit.Cash.Id, new Money(180m),
                    Tendered: new Money(1000m), Change: new Money(820m)),
            });

        // It really is a persisted, reloadable shape — not one only this process can hold.
        Assert.Equal(3, posted.PosTenders.Count);
        var entry = book.Storage.ListCompanies().Single(e => e.Name == book.Company.Name);
        Assert.Equal(2, book.Storage.Load(entry).Vouchers.Single(v => v.Id == posted.Id)
                            .PosTenders.Count(t => t.Type == PosTenderType.Card));

        var before = book.Export();

        var open = PosBillingViewModel.ForAlter(
            book.Company, posted.Id, book.Storage, onSaved: () => { }, onCancelled: () => { });

        Assert.True(open.IsRefused);
        Assert.Contains("2 Card tenders", open.Refusal!, StringComparison.Ordinal);
        Assert.Contains("one row per tender kind", open.Refusal!, StringComparison.Ordinal);

        // The Rs 600.00 the collapse moved is still where it was posted: bank Dr 1,000.00, drawer Dr 180.00.
        Assert.Equal(1000m, LedgerBalances.SignedClosing(book.Company, kit.Card, book.On(30)));
        Assert.Equal(180m, LedgerBalances.SignedClosing(book.Company, kit.Cash, book.On(30)));
        Assert.Equal(before, book.Export());
    }

    /// <summary>
    /// 🔴 <b>The same refusal on the CASH limb — the guard is keyed on the tender KIND, not on Card.</b> Two Cash
    /// tenders drawn on two different drawers collapse the same way, and worse: only the cash TENDERED is
    /// rehydrated (the amount is derived), so the survivor takes the whole bill on the SECOND drawer's ledger.
    ///
    /// <para><b>Derived from the split below.</b> Bill Rs 1,180.00, settled Till Cash 700.00 + Second Till 480.00.
    /// The one Cash row is written (Till Cash, tendered 700.00) and then (Second Till, tendered 1,200.00), so it
    /// holds the SECOND drawer and 1,200.00 tendered; single mode gives that row the whole bill, and re-accepting
    /// posts Dr Second Till 1,180.00 — Till Cash loses its Rs 700.00 outright and Second Till gains it. A guard
    /// written against the Card panel alone would leave this open, which is why this test stands beside the other
    /// one rather than as a variant of it.</para>
    /// </summary>
    [Fact]
    public void A_pos_bill_settled_with_two_cash_tenders_on_two_drawers_is_refused_by_name()
    {
        using var book = AlterationBook.New("posdupecash");
        var kit = SeedPosKit(book);
        var secondTill = book.Ledger("Second Till", "Cash-in-Hand");

        var posted = PostHandCutPosBill(
            kit,
            new[] { (kit.Cash, 700m), (secondTill, 480m) },
            new[]
            {
                new PosTender(PosTenderType.Cash, kit.Cash.Id, new Money(700m),
                    Tendered: new Money(700m), Change: Money.Zero),
                new PosTender(PosTenderType.Cash, secondTill.Id, new Money(480m),
                    Tendered: new Money(1200m), Change: new Money(720m)),
            });

        var before = book.Export();

        var open = PosBillingViewModel.ForAlter(
            book.Company, posted.Id, book.Storage, onSaved: () => { }, onCancelled: () => { });

        Assert.True(open.IsRefused);
        Assert.Contains("2 Cash tenders", open.Refusal!, StringComparison.Ordinal);

        Assert.Equal(700m, LedgerBalances.SignedClosing(book.Company, kit.Cash, book.On(30)));
        Assert.Equal(480m, LedgerBalances.SignedClosing(book.Company, secondTill, book.On(30)));
        Assert.Equal(before, book.Export());
    }

    // ---- the BOOK-LEVEL arms, asked through the POS door (review finding C12) -----------------------------
    //
    // 🔴 These three pin PosAlterationEligibility's single call to VoucherAlterationEligibility.BookLevelRefusalFor.
    // Before they existed that call was UNPINNED: on the one POS shape every other test builds it returns null, so
    // deleting the call reddened nothing — while a live-IRN, §34-linked or ApplicableUpto-bearing bill would then
    // have OPENED, and LedgerService.Replace only WARNS on a divergent statutory record, so nothing downstream
    // would have caught it. Each test names one arm; delete the call and all three redden.

    /// <summary>A POS bill whose IRN is live at the portal is refused at the POS door, in the accounting door's
    /// own words — the IRN was signed over the document as it stands and cannot be re-derived.</summary>
    [Fact]
    public void A_pos_bill_carrying_a_live_IRN_is_refused_at_the_pos_door_by_name()
    {
        using var book = AlterationBook.New("posirn");
        var kit = SeedPosKit(book);
        var posted = PostFatPosBill(kit);

        book.Company.AddEInvoiceRecord(EInvoiceRecord.Rehydrate(
            Guid.NewGuid(), posted.Id, "POS/1", EInvoiceStatus.Generated,
            irn: new string('b', 64), ackNo: "445566", ackDate: book.On(5),
            signedQr: null, signedJson: null, cancelledOn: null, cancelReasonCode: null));

        var open = PosBillingViewModel.ForAlter(
            book.Company, posted.Id, book.Storage, onSaved: () => { }, onCancelled: () => { });

        Assert.True(open.IsRefused);
        Assert.Contains("live IRN", open.Refusal!, StringComparison.Ordinal);
        Assert.Contains("Cancel the IRN", open.Refusal!, StringComparison.Ordinal);
    }

    /// <summary>A POS bill carrying a §34 credit/debit-note link is refused at the POS door: the entry path mints
    /// a fresh link on every accept, so re-accepting would leave the note carrying two.</summary>
    [Fact]
    public void A_pos_bill_carrying_a_section_34_link_is_refused_at_the_pos_door_by_name()
    {
        using var book = AlterationBook.New("poscdn");
        var kit = SeedPosKit(book);
        var posted = PostFatPosBill(kit);

        book.Company.AddCreditDebitNoteLink(new GstCreditDebitNoteLink(
            Guid.NewGuid(), posted.Id, CdnType.Credit, originalInvoiceVoucherId: null,
            originalInvoiceNumber: "POS-INV-9", originalInvoiceDate: book.On(1), reasonCode: "01"));

        var open = PosBillingViewModel.ForAlter(
            book.Company, posted.Id, book.Storage, onSaved: () => { }, onCancelled: () => { });

        Assert.True(open.IsRefused);
        Assert.Contains("§34 credit/debit-note link", open.Refusal!, StringComparison.Ordinal);
    }

    /// <summary>A POS bill carrying an 'Applicable Upto' date is refused at the POS door — the POS screen has no
    /// field that can state one, so re-accepting would drop it and change when the entry lapses.</summary>
    [Fact]
    public void A_pos_bill_carrying_an_applicable_upto_is_refused_at_the_pos_door_by_name()
    {
        using var book = AlterationBook.New("posupto");
        var kit = SeedPosKit(book);

        var posted = PostHandCutPosBill(
            kit,
            new[] { (kit.Cash, HandCutBillTotal) },
            new[]
            {
                new PosTender(PosTenderType.Cash, kit.Cash.Id, new Money(HandCutBillTotal),
                    Tendered: new Money(HandCutBillTotal), Change: Money.Zero),
            },
            applicableUpto: book.On(40));

        var open = PosBillingViewModel.ForAlter(
            book.Company, posted.Id, book.Storage, onSaved: () => { }, onCancelled: () => { });

        Assert.True(open.IsRefused);
        Assert.Contains("'Applicable Upto' date", open.Refusal!, StringComparison.Ordinal);
    }

    /// <summary>
    /// 🔴 <b><c>Accept()</c> on an ALTERING POS screen is hard-refused</b> (review finding
    /// L1-pos-accept-missing-altering-guard), mirroring <c>VoucherEntryViewModel.Accept</c>. Without the guard this
    /// method mints a fresh <see cref="Guid"/> and Posts a SECOND bill beside the original — doubling the day's
    /// turnover, the output GST and the units issued — which is the half of the two-verb contract this screen
    /// asserted in one direction (<c>AcceptAlterationCore</c> refuses a NON-altering screen) and omitted in the
    /// other.
    ///
    /// <para>No route reaches it today (the shell branches on <c>IsAltering</c>), so this pins a LATENT hole: the
    /// guard is in-method precisely so a later caller cannot re-open it.</para>
    /// </summary>
    [Fact]
    public void Accept_on_an_altering_pos_screen_is_refused_and_posts_no_second_bill()
    {
        using var book = AlterationBook.New("posacceptguard");
        var kit = SeedPosKit(book);
        PostFatPosBill(kit);
        var posted = book.Company.Vouchers.Single(v => v.TypeId == kit.PosType.Id);
        var before = book.Export();

        var open = PosBillingViewModel.ForAlter(
            book.Company, posted.Id, book.Storage, onSaved: () => { }, onCancelled: () => { });
        Assert.False(open.IsRefused, open.Refusal);
        var vm = open.Entry!;
        Assert.True(vm.IsAltering);

        Assert.False(vm.Accept());
        Assert.Contains("altering a posted bill", vm.Message!, StringComparison.Ordinal);

        Assert.Single(book.Company.Vouchers, v => v.TypeId == kit.PosType.Id);
        Assert.Equal(before, book.Export());
    }

    // ---------------------------------------------------------------- (C2) the two SHAPE-BLIND axes, POS door

    // 🔴 THE SAME TWO AXES, ON THE OTHER DOOR. Both accept paths rest on ONE TaxHeadSignature, and the measured
    // history of this pair is that a guard added to one door and not the other diverges silently. So the POS
    // specimens mirror the purchase ones limb for limb — a single-item bill for the integer half-rate collapse, a
    // two-item single-rate-group bill for the masked taxability flip — with their OWN nonces so a cross-wired
    // fixture cannot pass by borrowing the other door's figures.
    private const string CounterAlloyRate = "410.03";
    private const string CounterAlloyQty = "6";
    private const string CounterResinRate = "90.13";
    private const string CounterResinQty = "4";

    private static ShapeBlindItems SeedShapeBlindPosItems(PosKit kit)
    {
        var masters = new InventoryService(kit.Book.Company);
        var group = masters.CreateStockGroup("Counter Goods");
        var pcs = masters.CreateSimpleUnit("Pcs", "Pieces", decimalPlaces: 3);

        var alloy = masters.CreateStockItem("Counter Alloy", group.Id, pcs.Id);
        alloy.Gst = new StockItemGstDetails { Taxability = GstTaxability.Taxable, RateBasisPoints = 1800 };

        var resin = masters.CreateStockItem("Counter Resin", group.Id, pcs.Id);
        resin.Gst = new StockItemGstDetails { Taxability = GstTaxability.Taxable, RateBasisPoints = 1800 };

        kit.Book.Storage.Save(kit.Book.Company);
        return new ShapeBlindItems(alloy, resin);
    }

    /// <summary>Posts a SINGLE-TENDER POS bill over <paramref name="rows"/> — the cash row auto-fills to the bill
    /// total, so an amendment that moves the tax still reconciles and the tender split cannot mask the thing under
    /// test.</summary>
    private static Voucher PostCounterBill(
        PosKit kit, IEnumerable<(StockItem Item, string Qty, string Rate)> rows, string narration)
    {
        var vm = NewPos(kit);
        vm.Date = kit.Book.On(4);
        vm.Narration = narration;
        vm.SelectedParty = vm.Parties.Single(p => p.Ledger?.Id == kit.Customer.Id);
        vm.SelectedSalesLedger = vm.SalesLedgers.Single(l => l.Id == kit.Sales.Id);
        vm.SelectedGodown = vm.Godowns.Single(g => g.Id == kit.Main.Id);

        var first = true;
        foreach (var r in rows)
        {
            var row = first ? vm.Items[0] : vm.AddItemLine();
            first = false;
            row.SelectedItem = vm.StockItems.Single(i => i.Id == r.Item.Id);
            row.SelectedGodown = vm.Godowns.Single(g => g.Id == kit.Main.Id);
            row.QuantityText = r.Qty;
            row.RateText = r.Rate;
        }

        Assert.False(vm.IsMultiTender);            // single is the default; the cash row carries the whole bill
        vm.CashRow.SelectedLedger = kit.Cash;
        // 🔴 A DELIBERATE OVER-TENDER, and it is fixture mechanics rather than decoration: the rehydrated screen
        // carries the POSTED 'tendered' figure, so a bill whose tax legitimately RISES under an amendment would
        // otherwise be refused with "Cash tendered is less than the cash payable" before it ever reached the guard
        // under test — a wrong-reason refusal that would make the negative control prove nothing. The cash DEBIT
        // still posts the payable, never the tendered, so no posted figure below depends on this nonce.
        vm.CashRow.CashTenderedText = "9999";

        Assert.True(vm.Accept(), vm.Message);
        return kit.Book.Company.Vouchers.Last(v => v.TypeId == kit.PosType.Id);
    }

    private static PosBillingViewModel AlterCounterBill(AlterationBook book, Voucher posted)
    {
        var open = PosBillingViewModel.ForAlter(
            book.Company, posted.Id, book.Storage, onSaved: () => { }, onCancelled: () => { });
        Assert.False(open.IsRefused, open.Refusal);
        return open.Entry!;
    }

    /// <summary>
    /// 🔴 <b>T0-14 ON THE POS DOOR.</b> Same defect, same shape of proof.
    ///
    /// <para><b>Derived by hand.</b> Value = round(6 × 410.03) = <b>2,460.18</b>. Posted at 1800 bp:
    /// tax = round(2,460.18 × 1800/10000) = round(442.8324) = 442.83, CGST = round(221.415) = <b>221.42</b>,
    /// SGST = 442.83 − 221.42 = <b>221.41</b>, cash taken = 2,460.18 + 442.83 = <b>2,903.01</b>. Re-derived at
    /// 1801 bp: round(2,460.18 × 1801/10000) = round(443.078418) = 443.08, CGST = round(221.54) = 221.54,
    /// SGST = 443.08 − 221.54 = 221.54, and the drawer would take 2,903.26 — ₹0.25 on a narration edit.</para>
    /// </summary>
    [Fact]
    public void A_pos_intra_state_rate_moved_to_the_odd_bp_above_is_refused_at_accept_by_name()
    {
        using var book = AlterationBook.New("poshalfrate");
        var kit = SeedPosKit(book);
        var items = SeedShapeBlindPosItems(kit);
        var posted = PostCounterBill(
            kit, new[] { (items.Alloy, CounterAlloyQty, CounterAlloyRate) }, "Counter nonce ONE");

        Assert.Equal(2460.18m, posted.Lines.Single(l => l.LedgerId == kit.Sales.Id).Amount.Amount);
        Assert.Equal(221.42m, HeadOn(posted, GstTaxHead.Central));
        Assert.Equal(221.41m, HeadOn(posted, GstTaxHead.State));
        Assert.Equal(2903.01m, posted.Lines.Single(l => l.LedgerId == kit.Cash.Id).Amount.Amount);
        Assert.Equal(900, posted.Lines.Single(l => l.Gst is { TaxHead: GstTaxHead.Central }).Gst!.RateBasisPoints);

        var before = book.Export();

        var vm = AlterCounterBill(book, posted);
        vm.Narration = "Counter nonce TWO";
        items.Alloy.Gst!.RateBasisPoints = 1801;

        Assert.False(vm.AcceptAlteration());
        Assert.DoesNotContain("not the shape it was posted with", vm.Message!, StringComparison.Ordinal);
        Assert.Contains("443.08", vm.Message!, StringComparison.Ordinal);
        Assert.Contains("442.83", vm.Message!, StringComparison.Ordinal);

        items.Alloy.Gst!.RateBasisPoints = 1800;
        Assert.Equal(before, book.Export());
    }

    /// <summary>T2-213 on the POS door: the bill moved to a customer in another State posts IGST instead of CGST and SGST,
    /// and the cash taken is unchanged.</summary>
    [Fact]
    public void A_pos_bill_moved_to_a_party_in_another_state_posts_igst()
    {
        using var book = AlterationBook.New("posotherstate");
        var kit = SeedPosKit(book);
        var items = SeedShapeBlindPosItems(kit);
        var delhi = book.Ledger("Delhi Customer", "Sundry Debtors");
        delhi.PartyGst = new PartyGstDetails { RegistrationType = GstRegistrationType.Unregistered, StateCode = "07" };
        var posted = PostCounterBill(
            kit, new[] { (items.Alloy, CounterAlloyQty, CounterAlloyRate) }, "Counter nonce ONE");
        var before = posted.Lines.Where(l => l.HasGst).Sum(l => l.Amount.Amount);
        var cash = posted.Lines.Single(l => l.LedgerId == kit.Cash.Id).Amount;

        var vm = AlterCounterBill(book, posted);
        vm.SelectedParty = vm.Parties.Single(p => p.Ledger?.Id == delhi.Id);
        Assert.True(vm.AcceptAlteration(), vm.Message);
        var after = book.Storage.Load(book.Storage.ListCompanies().Single(e => e.Name == book.Company.Name)).FindVoucher(posted.Id)!;
        var igst = after.Lines.Single(l => l.HasGst);
        Assert.Equal((GstTaxHead.Integrated, 1800, before), (igst.Gst!.TaxHead, igst.Gst.RateBasisPoints, igst.Amount.Amount));
        Assert.Equal(cash, after.Lines.Single(l => l.LedgerId == kit.Cash.Id).Amount);
        Assert.Equal(delhi.Id, after.PartyId);
    }

    /// <summary>
    /// 🔴 <b>T0-15 ON THE POS DOOR.</b>
    ///
    /// <para><b>Derived by hand.</b> Alloy = round(6 × 410.03) = 2,460.18, Resin = round(4 × 90.13) = 360.52, so
    /// the base = <b>2,820.70</b> and the tax = round(2,820.70 × 1800/10000) = round(507.726) = 507.73,
    /// CGST = round(253.865) = <b>253.87</b>, SGST = 507.73 − 253.87 = <b>253.86</b>, cash taken =
    /// 2,820.70 + 507.73 = <b>3,328.43</b>. With Resin exempt the SAME rows value at a base of 2,460.18 and a tax
    /// of 442.83, so the drawer would take 2,820.70 + 442.83 = 3,263.53 — <b>₹64.90</b> on a narration edit.</para>
    /// </summary>
    [Fact]
    public void A_pos_taxability_flip_masked_by_a_same_rate_sibling_is_refused_at_accept_by_name()
    {
        using var book = AlterationBook.New("posmaskedflip");
        var kit = SeedPosKit(book);
        var items = SeedShapeBlindPosItems(kit);
        var posted = PostCounterBill(
            kit,
            new[] { (items.Alloy, CounterAlloyQty, CounterAlloyRate), (items.Resin, CounterResinQty, CounterResinRate) },
            "Counter flip nonce ONE");

        Assert.Equal(2820.70m, posted.Lines.Single(l => l.LedgerId == kit.Sales.Id).Amount.Amount);
        Assert.Equal(2820.70m, StampedCentralBase(posted));
        Assert.Equal(253.87m, HeadOn(posted, GstTaxHead.Central));
        Assert.Equal(253.86m, HeadOn(posted, GstTaxHead.State));
        Assert.Equal(3328.43m, posted.Lines.Single(l => l.LedgerId == kit.Cash.Id).Amount.Amount);

        var before = book.Export();

        var vm = AlterCounterBill(book, posted);
        vm.Narration = "Counter flip nonce TWO";
        items.Resin.Gst!.Taxability = GstTaxability.Exempt;

        Assert.False(vm.AcceptAlteration());
        Assert.DoesNotContain("not the shape it was posted with", vm.Message!, StringComparison.Ordinal);
        Assert.Contains("442.83", vm.Message!, StringComparison.Ordinal);     // re-derived tax
        Assert.Contains("507.73", vm.Message!, StringComparison.Ordinal);     // stamped tax
        Assert.Contains("2,460.18", vm.Message!, StringComparison.Ordinal);   // re-derived base
        Assert.Contains("2,820.70", vm.Message!, StringComparison.Ordinal);   // stamped base

        items.Resin.Gst!.Taxability = GstTaxability.Taxable;
        Assert.Equal(before, book.Export());
    }

    /// <summary>
    /// 🔴 <b>THE POS NEGATIVE CONTROL</b> — the other door's half of the dead-guard proof.
    ///
    /// <para><b>Derived by hand.</b> Alloy 6 → 7: round(7 × 410.03) = 2,870.21, base = 2,870.21 + 360.52 =
    /// <b>3,230.73</b>, tax = round(3,230.73 × 1800/10000) = round(581.5314) = 581.53, CGST = round(290.765) =
    /// <b>290.77</b>, SGST = 581.53 − 290.77 = <b>290.76</b>, cash taken = 3,230.73 + 581.53 = <b>3,812.26</b>.</para>
    /// </summary>
    [Fact]
    public void An_ordinary_quantity_amendment_of_a_pos_bill_is_still_accepted()
    {
        using var book = AlterationBook.New("posmaskedflipok");
        var kit = SeedPosKit(book);
        var items = SeedShapeBlindPosItems(kit);
        var posted = PostCounterBill(
            kit,
            new[] { (items.Alloy, CounterAlloyQty, CounterAlloyRate), (items.Resin, CounterResinQty, CounterResinRate) },
            "Counter flip nonce ONE");
        Assert.Equal(3328.43m, posted.Lines.Single(l => l.LedgerId == kit.Cash.Id).Amount.Amount);

        var vm = AlterCounterBill(book, posted);
        var rows = vm.Items.Where(l => !l.IsBlank).ToList();
        Assert.Equal(2, rows.Count);
        rows[0].QuantityText = "7";                       // and NO master is touched

        Assert.True(vm.AcceptAlteration(), vm.Message);

        var after = book.Company.FindVoucher(posted.Id)!;
        Assert.Equal(3230.73m, after.Lines.Single(l => l.LedgerId == kit.Sales.Id).Amount.Amount);
        Assert.Equal(3230.73m, StampedCentralBase(after));
        Assert.Equal(290.77m, HeadOn(after, GstTaxHead.Central));
        Assert.Equal(290.76m, HeadOn(after, GstTaxHead.State));
        Assert.Equal(3812.26m, after.Lines.Single(l => l.LedgerId == kit.Cash.Id).Amount.Amount);
    }

    // ================================================================ (D) ER-13

    /// <summary>
    /// 🔴 <b>ER-13.</b> A book with NO item invoices and no POS bills is untouched by this slice: a plain Dr/Cr
    /// voucher still re-opens on the plain grid, still re-accepts, and the canonical export is byte-identical —
    /// in memory and on disk.
    /// </summary>
    [Fact]
    public void A_book_with_no_item_invoices_is_byte_identical_after_an_alteration()
    {
        using var book = AlterationBook.New("er13");
        var rent = book.Ledger("Rent", "Indirect Expenses");
        var bank = book.Ledger("Cheque Bank", "Bank Accounts");
        var journal = book.Post(VoucherBaseType.Journal, book.On(),
            new[] { (rent, DrCr.Debit, "9876.51"), (bank, DrCr.Credit, "9876.51") },
            narration: "ER13 nonce");
        book.PostPlainPair(VoucherBaseType.Payment, 4321.09m);
        book.PostPlainPair(VoucherBaseType.Receipt, 1357.91m);

        var before = book.Export();
        var beforeOnDisk = book.ExportReloaded();

        var open = book.ForAlter(journal.Id);
        Assert.False(open.IsRefused, open.Refusal);
        Assert.True(open.Entry!.IsAsVoucherMode);
        Assert.True(open.Entry!.AcceptAlteration(), open.Entry!.Message);

        Assert.Equal(before, book.Export());
        Assert.Equal(beforeOnDisk, book.ExportReloaded());
    }

    // ================================================================ (E) the OPTIONAL PAYLOAD on the derived legs

    // ---- the child-bearing nonce set (review finding L1-item-inverse-drops-line-children) ------------------
    //
    // 🔴 WHY THIS FIXTURE EXISTS. The three DERIVED legs of an item invoice — the value leg, the party leg and the
    // additional-cost legs — are rebuilt from scratch by BuildItemInvoice on every accept, and the item grid has
    // no cost-centre panel and no forex pair to key them from. An imported (or later-annotated) invoice CAN carry
    // both, so every child collection on those legs has to survive a re-accept or the alteration destroys posted
    // data under the message "altered.". No fixture in this file carried one, which is exactly why nothing failed.
    //
    // 🔴 THE FIGURES ARE DERIVED BY HAND HERE AND NOWHERE ELSE, and unlike the rest of this file's nonces two of
    // them are deliberately round: a cost allocation must foot its own leg EXACTLY (per category), and a forex
    // line's base must be forex × rate to the paisa, so a fixture whose derived totals could not be hit exactly
    // could not carry the children it exists to carry. Every figure below is a fixture nonce; none is a rate, a
    // threshold or any statutory constant.
    //
    //   value leg   = round(3 × 1111.11)                        = 3,333.33
    //   GST 18%, ONE rate group: round(3333.33 × 1800/10000) = round(599.9994) = 600.00
    //                            ⇒ CGST round(600.00/2) = 300.00, SGST 600.00 − 300.00 = 300.00
    //   freight (an additional cost — outside the taxable base) =   466.67
    //   party leg   = 3333.33 + 466.67 + 600.00                 = 4,400.00
    //   forex on the party leg: 50.00 @ 88.00 = 4,400.00 exactly, so EnsureForexValid holds to the paisa
    //
    //   cost allocations — one category, two centres, each AXIS footing its own leg in full:
    //     value leg   3,333.33 = Project A 2,000.00 + Project B 1,333.33
    //     freight leg   466.67 = Project A   466.67
    //     party leg   4,400.00 = Project B 4,400.00
    //
    //   and the amendment the pin below makes, derived the same way:
    //     qty 3 ⇒ 4 gives a value leg of round(4 × 1111.11) = 4,444.44 (party 4444.44 + 466.67 + 800.00 = 5,711.11)
    private const string ChildQty = "3";
    private const string ChildRate = "1111.11";
    private const string ChildFreight = "466.67";
    private const decimal ChildValueLeg = 3333.33m;
    private const decimal ChildPartyLeg = 4400.00m;
    private const decimal ChildValueA = 2000.00m;
    private const decimal ChildValueB = 1333.33m;
    private const decimal ChildFreightA = 466.67m;
    private const decimal ChildPartyB = 4400.00m;
    private const decimal ChildForexAmount = 50.00m;
    private const decimal ChildForexRate = 88.00m;
    private const string ChildAmendedQty = "4";
    private const decimal ChildAmendedValueLeg = 4444.44m;

    private sealed record ChildBearingInvoice(
        Voucher Posted, CostCategory Category, CostCentre ProjectA, CostCentre ProjectB, Currency Usd);

    /// <summary>
    /// Posts a purchase item invoice through the REAL screen, then stamps onto its DERIVED legs the child
    /// collections the screen has no field for — cost-centre allocations on the value leg, on the additional-cost
    /// leg and on the party leg, plus a forex pair on the party leg. The stamp goes through
    /// <c>LedgerService.Replace</c>, i.e. the same door a canonical-XML import comes through, because that is the
    /// only way this shape can arise; the engine validates it exactly as it validates an import.
    /// </summary>
    private static ChildBearingInvoice PostChildBearingPurchaseInvoice(PurchaseKit kit)
    {
        var book = kit.Book;
        var (category, projectA) = book.CostAxis("Projects", "Project A");
        var projectB = new CostCentre(Guid.NewGuid(), "Project B", category.Id);
        book.Company.AddCostCentre(projectB);
        var usd = book.ForeignCurrency();

        // The party is the one derived leg whose ledger is not a P&L ledger, so cost centres are not applicable to
        // it BY NATURE; the explicit flag is what an operator sets on a creditor they cost-attribute.
        kit.Supplier.CostCentresApplicable = true;

        var entry = NewPurchaseEntry(kit);
        entry.SelectedParty = entry.Parties.Single(p => p.Ledger?.Id == kit.Supplier.Id);
        entry.SelectedStockLedger = entry.StockLedgers.Single(l => l.Id == kit.Purchases.Id);
        entry.Narration = "Child nonce ONE";

        var row = entry.InventoryLines[0];
        row.SelectedItem = entry.StockItems.Single(i => i.Id == kit.Widget.Id);
        row.SelectedGodown = entry.Godowns.Single(g => g.Id == kit.Main.Id);
        row.QuantityText = ChildQty;
        row.RateText = ChildRate;

        entry.AdditionalCosts[0].SelectedLedger = kit.Freight;
        entry.AdditionalCosts[0].AmountText = ChildFreight;

        Assert.True(entry.Accept(), entry.Message);
        var posted = book.Company.Vouchers.Last(v => v.TypeId == kit.PurchaseType.Id);

        // The hand-derived totals, asserted BEFORE anything is stamped on — so the allocations below really do
        // foot their legs, and an engine change that moved either figure fails here rather than silently leaving
        // the fixture unable to carry the children it exists to carry.
        Assert.Equal(ChildValueLeg, posted.Lines.Single(l => l.LedgerId == kit.Purchases.Id).Amount.Amount);
        Assert.Equal(ChildPartyLeg, posted.Lines.Single(l => l.LedgerId == kit.Supplier.Id).Amount.Amount);

        var stampedLines = posted.Lines.Select(l =>
        {
            if (l.LedgerId == kit.Purchases.Id)
                return new EntryLine(l.LedgerId, l.Amount, l.Side, costAllocations: new[]
                {
                    new CostAllocation(category.Id, projectA.Id, new Money(ChildValueA)),
                    new CostAllocation(category.Id, projectB.Id, new Money(ChildValueB)),
                });
            if (l.LedgerId == kit.Freight.Id)
                return new EntryLine(l.LedgerId, l.Amount, l.Side, costAllocations: new[]
                {
                    new CostAllocation(category.Id, projectA.Id, new Money(ChildFreightA)),
                });
            if (l.LedgerId == kit.Supplier.Id)
                return new EntryLine(
                    l.LedgerId, l.Amount, l.Side,
                    billAllocations: l.BillAllocations,
                    costAllocations: new[] { new CostAllocation(category.Id, projectB.Id, new Money(ChildPartyB)) },
                    forex: new ForexInfo(usd.Id, new Money(ChildForexAmount), ChildForexRate));
            return l;   // the engine's own tax legs, carried verbatim
        }).ToList();

        var stamped = new Voucher(
            posted.Id, posted.TypeId, posted.Date, stampedLines,
            number: posted.Number, narration: posted.Narration, partyId: posted.PartyId,
            inventoryLines: posted.InventoryLines,
            referenceNo: posted.ReferenceNo, referenceDate: posted.ReferenceDate);
        new LedgerService(book.Company).Replace(posted.Id, stamped);
        book.Storage.Save(book.Company);

        return new ChildBearingInvoice(
            book.Company.FindVoucher(posted.Id)!, category, projectA, projectB, usd);
    }

    /// <summary>
    /// 🔴 <b>The measured data loss.</b> Re-accepting the invoice with NOTHING changed used to rebuild all three
    /// derived legs bare: ₹3,333.33 + ₹466.67 + ₹4,400.00 of cost-centre attribution and a 50.00 @ 88.00 forex
    /// stamp all vanished, under the message "Purchase No. 1 altered." Every figure here is asserted to the paisa
    /// against the hand derivation above AND against the centre it belongs to, so a fix that carried the totals
    /// but cross-wired the centres would still fail.
    /// </summary>
    [Fact]
    public void A_purchase_item_invoice_keeps_the_cost_and_forex_children_on_its_derived_legs()
    {
        using var book = AlterationBook.New("itemchildren");
        var kit = SeedPurchaseKit(book);
        var fixture = PostChildBearingPurchaseInvoice(kit);

        var open = book.ForAlter(fixture.Posted.Id);
        Assert.False(open.IsRefused, open.Refusal);
        Assert.True(open.Entry!.AcceptAlteration(), open.Entry!.Message);

        var altered = book.Company.FindVoucher(fixture.Posted.Id)!;

        var value = altered.Lines.Single(l => l.LedgerId == kit.Purchases.Id);
        Assert.Equal(ChildValueLeg, value.Amount.Amount);
        Assert.Equal(2, value.CostAllocations.Count);
        Assert.Equal(ChildValueA, value.CostAllocations.Single(a => a.CentreId == fixture.ProjectA.Id).Amount.Amount);
        Assert.Equal(ChildValueB, value.CostAllocations.Single(a => a.CentreId == fixture.ProjectB.Id).Amount.Amount);

        var freight = altered.Lines.Single(l => l.LedgerId == kit.Freight.Id);
        var freightAllocation = Assert.Single(freight.CostAllocations);
        Assert.Equal(fixture.ProjectA.Id, freightAllocation.CentreId);
        Assert.Equal(ChildFreightA, freightAllocation.Amount.Amount);

        var party = altered.Lines.Single(l => l.LedgerId == kit.Supplier.Id);
        var partyAllocation = Assert.Single(party.CostAllocations);
        Assert.Equal(fixture.ProjectB.Id, partyAllocation.CentreId);
        Assert.Equal(ChildPartyB, partyAllocation.Amount.Amount);
        Assert.Equal(fixture.Usd.Id, party.Forex!.CurrencyId);
        Assert.Equal(ChildForexAmount, party.Forex!.ForexAmount.Amount);
        Assert.Equal(ChildForexRate, party.Forex!.Rate);

        // …and the bill-wise split the screen DOES key is still there beside them, so the carry did not displace it.
        Assert.Equal(ChildPartyLeg, Assert.Single(party.BillAllocations).Amount.Amount);
    }

    /// <summary>
    /// 🔴 <b>THE COMPLEMENT CHECK — the instrument that stops the NEXT optional field being dropped silently.</b>
    ///
    /// <para>The item-invoice inverse is written against what the SCREEN can express, not against what the
    /// VOUCHER carries, and until this test existed nothing compared the two: the byte-identical round trip was
    /// pointed only at a fixture that happens to carry none of the droppable structures. This one carries the
    /// full optional payload those derived legs can hold, so a child collection a future field adds — or an
    /// existing one a refactor stops carrying — reddens here instead of vanishing under "altered."</para>
    /// </summary>
    [Fact]
    public void A_purchase_item_invoice_carrying_the_full_optional_payload_round_trips_byte_identically()
    {
        using var book = AlterationBook.New("itemchildbytes");
        var kit = SeedPurchaseKit(book);
        var fixture = PostChildBearingPurchaseInvoice(kit);

        var before = book.Export();
        var beforeOnDisk = book.ExportReloaded();

        var open = book.ForAlter(fixture.Posted.Id);
        Assert.False(open.IsRefused, open.Refusal);
        Assert.True(open.Entry!.AcceptAlteration(), open.Entry!.Message);

        Assert.Equal(before, book.Export());
        Assert.Equal(beforeOnDisk, book.ExportReloaded());
    }

    /// <summary>
    /// 🔴 <b>The other half of the fix, and the reason it is not simply "copy the children forward".</b> A cost
    /// allocation must foot the leg it hangs on, and a forex pair must reproduce that leg's base to the paisa —
    /// so a carried child is sound only while the leg it was stamped against has not moved. Amend the quantity
    /// and the value leg moves ₹3,333.33 ⇒ ₹4,444.44: there is no cost-centre panel on this screen to re-cut the
    /// split on, so the amendment is REFUSED BY NAME rather than dropping ₹3,333.33 of attribution, and the book
    /// is left byte-identical.
    /// </summary>
    [Fact]
    public void An_amendment_that_moves_a_child_bearing_derived_leg_is_refused_by_name()
    {
        using var book = AlterationBook.New("itemchildpin");
        var kit = SeedPurchaseKit(book);
        var fixture = PostChildBearingPurchaseInvoice(kit);

        var before = book.Export();

        var open = book.ForAlter(fixture.Posted.Id);
        Assert.False(open.IsRefused, open.Refusal);
        open.Entry!.InventoryLines[0].QuantityText = ChildAmendedQty;

        Assert.False(open.Entry!.AcceptAlteration());
        var message = open.Entry!.Message!;
        Assert.Contains("Purchases", message, StringComparison.Ordinal);
        Assert.Contains("cost-centre allocation", message, StringComparison.Ordinal);
        Assert.Contains(
            ChildValueLeg.ToString("0.00", CultureInfo.InvariantCulture), message, StringComparison.Ordinal);
        Assert.Contains(
            ChildAmendedValueLeg.ToString("0.00", CultureInfo.InvariantCulture), message, StringComparison.Ordinal);

        Assert.Equal(before, book.Export());
    }

    /// <summary>
    /// 🔴 <b>The guard's SECOND axis, which the amendment test above does not reach.</b> The carry rule is "same
    /// ledger at the same amount"; the test above moves the amount, and this one moves the LEDGER with the amount
    /// held still. Without it the ledger arm would be a clause no test can fail — the dead-guard class this
    /// review's own root-cause B names — and re-pointing the invoice to a second supplier would carry Project B's
    /// ₹4,400.00 and the 50.00 @ 88.00 forex stamp onto a party that was never denominated in it.
    /// </summary>
    [Fact]
    public void Re_pointing_a_child_bearing_party_leg_to_another_ledger_is_refused_by_name()
    {
        using var book = AlterationBook.New("itemchildledger");
        var kit = SeedPurchaseKit(book);
        var fixture = PostChildBearingPurchaseInvoice(kit);

        // A second creditor with the SAME bill-wise flag, so the only thing this alteration moves is the identity
        // of the ledger the children were stamped against.
        var other = book.Ledger("Other Nonce Suppliers", "Sundry Creditors", billWise: true);
        var before = book.Export();

        var open = book.ForAlter(fixture.Posted.Id);
        Assert.False(open.IsRefused, open.Refusal);
        open.Entry!.SelectedParty = open.Entry!.Parties.Single(p => p.Ledger?.Id == other.Id);

        Assert.False(open.Entry!.AcceptAlteration());
        var message = open.Entry!.Message!;
        Assert.Contains("Nonce Suppliers", message, StringComparison.Ordinal);
        Assert.Contains("Other Nonce Suppliers", message, StringComparison.Ordinal);
        Assert.Contains("cost-centre allocation", message, StringComparison.Ordinal);
        Assert.Contains("foreign-currency amount and rate", message, StringComparison.Ordinal);

        Assert.Equal(before, book.Export());
    }

    /// <summary>
    /// 🔴 <b>The guard's THIRD site, and it is a different mechanism from the two above.</b> The additional-cost
    /// legs are a LIST, matched off one at a time by ledger and amount, so what it detects is not a moved leg but
    /// a posted leg whose children found nothing to land on. Re-key the freight and the leg carrying Project A's
    /// ₹466.67 no longer matches: refused by name, rather than the additional-cost leg being re-posted bare.
    /// </summary>
    [Fact]
    public void Re_keying_a_child_bearing_additional_cost_leg_is_refused_by_name()
    {
        using var book = AlterationBook.New("itemchildcost");
        var kit = SeedPurchaseKit(book);
        var fixture = PostChildBearingPurchaseInvoice(kit);

        var before = book.Export();

        var open = book.ForAlter(fixture.Posted.Id);
        Assert.False(open.IsRefused, open.Refusal);
        var costRow = open.Entry!.AdditionalCosts.Single(r => !r.IsBlank);
        Assert.Equal(ChildFreightA, costRow.ParsedAmount);
        costRow.AmountText = "512.89";

        Assert.False(open.Entry!.AcceptAlteration());
        var message = open.Entry!.Message!;
        Assert.Contains("Inward Freight", message, StringComparison.Ordinal);
        Assert.Contains("cost-centre allocation", message, StringComparison.Ordinal);
        Assert.Contains(
            ChildFreightA.ToString("0.00", CultureInfo.InvariantCulture), message, StringComparison.Ordinal);

        Assert.Equal(before, book.Export());
    }
}
