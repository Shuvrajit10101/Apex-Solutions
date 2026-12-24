using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Io;
using Apex.Ledger.Services;
using Apex.Persistence.Sqlite;
using Apex.Desktop.Services;
using Apex.Desktop.ViewModels;
using Apex.Desktop.Views;
using Xunit;

namespace Apex.Desktop.Tests;

/// <summary>
/// T2-11 and the sales half of T2-199 (wave 17, track ma; census 5.1, 11.13): a SALES ITEM INVOICE re-opens in alteration
/// on the rate and discount that were keyed, and an unchanged accept changes nothing.
/// <para>Vendor, opened by content 2026-12-19 (help.tallysolutions.com/manage-receivables-outstanding-tally/):
/// <i>"Press Enter on the transaction details to view the voucher in alteration mode."</i></para>
/// </summary>
public sealed class SalesItemInvoiceAlterationTests
{
    private const string BoltList = "1234.57";
    private const decimal BoltNet = 1_141.98m;   // 1,234.57 less 7.5% = 1,141.97725

    /// <summary>Turns price levels on: the customer defaults to Retail, whose Bolt list is 1,234.57 less 7.5%.</summary>
    private static void SeedPriceList(MaBook k)
    {
        var c = k.Book.Company;
        c.EnableMultiplePriceLevels = true;
        var lists = new PriceListService(c);
        var retail = lists.CreateLevel("Retail");
        lists.AddOrReviseList(retail.Id, k.BoltId, c.BooksBeginFrom,
            new[] { new PriceListSlab(0m, null, Money.FromRupees(1_234.57m), 7.5m) });
        c.FindLedger(k.CustomerId)!.DefaultPriceLevelId = retail.Id;
        k.Save();
    }

    /// <summary>Three Bolts priced by the list (nothing typed in Rate or Discount) and seven Nuts at a keyed 19.93.
    /// Value 3,425.94 + 139.51; GST 18% and 12%. One bill, ORB-1, due on day 20.</summary>
    private static Guid PostDiscountedSale(MaBook k)
    {
        var entry = k.NewInvoice(VoucherBaseType.Sales);
        var bolt = MaBook.Key(entry, 0, k.BoltId, "3", null, "DN/7", "LOT/A");
        Assert.Equal("1,234.57", bolt.RateText);
        Assert.Equal("7.5", bolt.DiscountText);
        MaBook.Key(entry, 1, k.NutId, "7", "19.93", "DN/8", "LOT/B");
        entry.Narration = "First";
        var bill = entry.InvoiceBillAllocations.Single();
        bill.Name = "ORB-1";
        bill.DueDateText = ApexDate.Format(k.Book.On(20));
        return k.Accept(entry);
    }

    private static string?[] Terms(Company c, Guid id) => c.FindVoucher(id)!.InventoryLines
        .Select(l => $"{l.BilledQuantity:0.###} @ {l.Rate.Amount} ({l.ListRate?.Amount.ToString() ?? "-"} less {l.DiscountPercent?.ToString() ?? "-"})")
        .ToArray();

    // ================================================================ the round trip

    /// <summary>🔴 The re-opened rows show what was keyed, and an unchanged accept exports byte-identically off a fresh
    /// store: voucher, lot, Tracking No., bill and tax. The second theory row switches the price-level feature off after
    /// posting — the posted line decides what opens, not today's flag.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_discounted_sale_re_opens_on_its_keyed_terms_and_an_unchanged_accept_is_byte_identical(bool flagStillOn)
    {
        using var k = new MaBook("salert" + flagStillOn);
        SeedPriceList(k);
        var id = PostDiscountedSale(k);
        k.Book.Company.EnableMultiplePriceLevels = flagStillOn;
        k.Save();
        var (before, _) = k.Reload();
        Assert.Equal(new[] { "3 @ 1141.98 (1234.57 less 7.5)", "7 @ 19.93 (- less -)" }, Terms(before, id));
        var export = CanonicalXml.Export(before);

        var (open, _) = k.Alter(id);
        Assert.False(open.IsRefused, open.Refusal);
        var screen = open.Entry!;
        Assert.True(screen.IsItemInvoice);
        var bolt = screen.InventoryLines[0];
        Assert.Equal((BoltList, "7.5", true), (bolt.RateText, bolt.DiscountText, bolt.ShowDiscount));
        Assert.Equal(BoltNet, bolt.EffectiveRate!.Value.Amount);
        Assert.Equal(("19.93", ""), (screen.InventoryLines[1].RateText, screen.InventoryLines[1].DiscountText));
        Assert.True(screen.ShowDiscountColumn);
        Assert.Equal(flagStillOn, screen.InventoryLines[1].ShowDiscount);
        Assert.True(screen.AcceptAlteration(), screen.Message);

        var (after, _) = k.Reload();
        Assert.Equal(export, CanonicalXml.Export(after));
        Assert.Equal(k.Costs(before), k.Costs(after));
        Assert.Equal(k.BillsPendingOf(before), k.BillsPendingOf(after));
        Assert.Contains("LOT/A", k.Costs(after), StringComparison.Ordinal);
        Assert.Contains("DN/7", k.BillsPendingOf(after), StringComparison.Ordinal);
    }

    /// <summary>🔴 The price list moved to 2,000.00 less 10% after the sale. Changing the quantity keeps the rate and the
    /// discount that were agreed, discounts once, and moves the value by the quantity alone.</summary>
    [Fact]
    public void Changing_the_quantity_keeps_the_agreed_terms_although_the_price_list_has_moved()
    {
        using var k = new MaBook("salemoved");
        SeedPriceList(k);
        var id = PostDiscountedSale(k);
        var c = k.Book.Company;
        new PriceListService(c).AddOrReviseList(c.PriceLevels.Single().Id, k.BoltId, c.BooksBeginFrom.AddDays(1),
            new[] { new PriceListSlab(0m, null, Money.FromRupees(2_000m), 10m) });
        k.Save();

        var (open, _) = k.Alter(id);
        var screen = open.Entry!;
        screen.InventoryLines[0].QuantityText = "5";
        Assert.Equal((BoltList, "7.5"), (screen.InventoryLines[0].RateText, screen.InventoryLines[0].DiscountText));
        Assert.True(screen.AcceptAlteration(), screen.Message);

        var v = k.Reload().Company.FindVoucher(id)!;
        Assert.Equal("5 @ 1141.98 (1234.57 less 7.5)", Terms(k.Reload().Company, id)[0]);
        // 5 × 1,141.98 = 5,709.90; + 139.51 = 5,849.41 on the Sales leg. GST 1,027.78 (18%) + 16.74 (12%).
        Assert.Equal(5_849.41m, v.Lines.Single(l => l.Side == DrCr.Credit && !l.HasGst).Amount.Amount);
        Assert.Equal(6_893.93m, v.Lines.Single(l => l.Side == DrCr.Debit).Amount.Amount);
    }

    /// <summary>The operator can change the discount, or clear it, and what is recorded follows.</summary>
    [Theory]
    [InlineData("10", "3 @ 1111.11 (1234.57 less 10)")]
    [InlineData("", "3 @ 1234.57 (- less -)")]
    public void A_changed_discount_is_the_one_recorded(string typed, string expected)
    {
        using var k = new MaBook("saledisc" + typed);
        SeedPriceList(k);
        var id = PostDiscountedSale(k);
        var (open, _) = k.Alter(id);
        open.Entry!.InventoryLines[0].DiscountText = typed;
        Assert.True(open.Entry.AcceptAlteration(), open.Entry.Message);
        Assert.Equal(expected, Terms(k.Reload().Company, id)[0]);
    }

    /// <summary>🔴 <b>A sale posted before v74.</b> The book is walked down to a real v73 file and climbs back, so the list
    /// rate is gone. It opens at the POSTED 1,141.98 with a blank discount — while the live list still says 1,234.57 less
    /// 7.5% — and an unchanged accept re-posts 1,141.98, not 1,056.33.</summary>
    [Fact]
    public void A_pre_v74_discounted_sale_opens_at_its_posted_rate_and_is_not_discounted_again()
    {
        using var k = new MaBook("salev73");
        SeedPriceList(k);
        var id = PostDiscountedSale(k);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var db = new CompanyStorage(k.Book.Dir).ListCompanies().Single(e => e.Name == k.Book.Company.Name).DatabasePath;
        using (var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={db}"))
        {
            conn.Open();
            SchemaDowngrade.V76ToV75(conn); SchemaDowngrade.V75ToV74(conn); SchemaDowngrade.V74ToV73(conn);
        }
        var (before, _) = k.Reload();
        Assert.Equal("3 @ 1141.98 (- less -)", Terms(before, id)[0]);

        var (open, _) = k.Alter(id);
        Assert.False(open.IsRefused, open.Refusal);
        var bolt = open.Entry!.InventoryLines[0];
        Assert.True(bolt.ShowDiscount);   // the feature is on, so the column is there and the auto-fill is live
        Assert.Equal(("1141.98", ""), (bolt.RateText, bolt.DiscountText));
        Assert.True(open.Entry.AcceptAlteration(), open.Entry.Message);
        Assert.Equal(CanonicalXml.Export(before), CanonicalXml.Export(k.Reload().Company));
    }

    /// <summary>Alt+2: the copy is keyed on the same terms and discounts once, whatever the list says today.</summary>
    [Fact]
    public void A_duplicate_of_a_discounted_sale_is_posted_on_the_same_terms()
    {
        using var k = new MaBook("saledup");
        SeedPriceList(k);
        var id = PostDiscountedSale(k);
        var (c, storage) = k.Reload();
        var copy = VoucherEntryViewModel.ForDuplicate(c, id, storage, () => { }, () => { });
        Assert.False(copy.IsRefused, copy.Refusal);
        Assert.True(copy.Entry!.Accept(), copy.Entry.Message);
        Assert.Equal(Terms(c, id), Terms(k.Reload().Company, copy.Entry.SavedVoucherId));
    }

    /// <summary>A discount finer than the book can hold is refused at entry, by name, instead of failing the save.</summary>
    [Fact]
    public void A_discount_finer_than_three_decimals_is_refused_by_name()
    {
        using var k = new MaBook("salefine");
        SeedPriceList(k);
        var entry = k.NewInvoice(VoucherBaseType.Sales);
        MaBook.Key(entry, 0, k.BoltId, "3", "1234.57").DiscountText = "7.1234";
        Assert.False(entry.Accept());
        Assert.Contains("7.1234%", entry.Message!, StringComparison.Ordinal);
        Assert.Contains("3 decimal places", entry.Message!, StringComparison.Ordinal);
        Assert.Empty(k.Reload().Company.Vouchers);
    }

    /// <summary>A discounted line allocated across two lots posts one line per lot, and each lot keeps the keyed terms.</summary>
    [Fact]
    public void A_discounted_line_split_across_batches_keeps_its_terms_on_every_lot()
    {
        using var k = new MaBook("salesplitlots");
        SeedPriceList(k);
        var c = k.Book.Company;
        c.MaintainBatchwiseDetails = true;
        c.FindStockItem(k.BoltId)!.MaintainInBatches = true;
        foreach (var lot in new[] { "B-1", "B-2" })
            new BatchService(c).CreateBatch(k.BoltId, lot);
        var entry = k.NewInvoice(VoucherBaseType.Sales);
        MaBook.Key(entry, 0, k.BoltId, "3", null, "DN/7", "LOT/A").SetBatchAllocations(
            new[] { new BatchAllocation("B-1", 1m, null), new BatchAllocation("B-2", 2m, null) });
        var id = k.Accept(entry);
        var expected = new[] { "1 @ 1141.98 (1234.57 less 7.5)", "2 @ 1141.98 (1234.57 less 7.5)" };
        var before = k.Reload().Company;
        Assert.Equal(expected, Terms(before, id));

        var (open, _) = k.Alter(id);
        Assert.False(open.IsRefused, open.Refusal);
        Assert.True(open.Entry!.AcceptAlteration(), open.Entry.Message);
        Assert.Equal(CanonicalXml.Export(before), CanonicalXml.Export(k.Reload().Company));
    }

    // ================================================================ what stays refused

    /// <summary>🔴 T2-213: an edit that changes which GST legs the sale has is posted, and the tax follows it. The sale is 3
    /// Bolts at 411.17 (18%: 222.03) and 2 Nuts at 19.93 (12%: 4.78). Read off the reloaded book, with the GSTR-1 totals.</summary>
    [Theory]
    [InlineData("another rate added", "Central 900 1233.51 111.02|State 900 1233.51 111.01|Central 600 39.86 2.39|State 600 39.86 2.39")]
    [InlineData("last line at a rate removed", "Central 900 1233.51 111.02|State 900 1233.51 111.01")]
    [InlineData("party in another state", "Integrated 1800 1233.51 222.03|Integrated 1200 39.86 4.78")]
    [InlineData("date under another rate", "Central 250 1273.37 31.84|State 250 1273.37 31.83")]
    public void An_edit_that_changes_which_gst_legs_the_sale_has_is_posted(string edit, string legs)
    {
        using var k = new MaBook("saleshape" + edit.Replace(" ", ""));
        var c = k.Book.Company;
        k.Book.Ledger("Delhi Traders", "Sundry Debtors", billWise: true).PartyGst =
            new PartyGstDetails { RegistrationType = GstRegistrationType.Unregistered, StateCode = "07" };
        c.Gst!.AddRateHistory(new GstRateHistoryEntry(Guid.NewGuid(), "731815", 500, GstRateClass.Merit,
            k.Book.On(20), null, GstValuationBasis.TransactionValue, "5% from day 20"));
        k.Save();
        var entry = k.NewInvoice(VoucherBaseType.Sales);
        MaBook.Key(entry, 0, k.BoltId, "3", "411.17");
        if (edit != "another rate added") MaBook.Key(entry, 1, k.NutId, "2", "19.93");
        var id = k.Accept(entry);

        var (open, _) = k.Alter(id);
        var screen = open.Entry!;
        if (edit == "another rate added") MaBook.Key(screen, 1, k.NutId, "2", "19.93");
        if (edit == "last line at a rate removed") screen.RemoveInventoryLine(screen.InventoryLines[1]);
        if (edit == "party in another state") screen.SelectedParty = screen.Parties.Single(p => p.Ledger?.Name == "Delhi Traders");
        if (edit == "date under another rate") screen.Date = k.Book.On(25);
        Assert.True(screen.AcceptAlteration(), screen.Message);

        var after = k.Reload().Company;
        var v = after.FindVoucher(id)!;
        Assert.Equal(legs.Split('|').OrderBy(x => x), v.Lines.Where(l => l.HasGst)
            .Select(l => $"{l.Gst!.TaxHead} {l.Gst.RateBasisPoints} {l.Gst.TaxableValue.Amount} {l.Amount.Amount}").OrderBy(x => x));
        var tax = v.Lines.Where(l => l.HasGst).Sum(l => l.Amount.Amount);
        var returned = Apex.Ledger.Reports.Gstr3b.Build(after, after.FinancialYearStart, after.FinancialYearStart.AddDays(29));
        Assert.Equal(tax, returned.TotalOutwardTax.Amount);
        var party = v.Lines.Single(l => l.Side == DrCr.Debit);
        Assert.Equal(v.PartyId, party.LedgerId);
        Assert.Equal(v.InventoryLines.Sum(l => l.Value.Amount) + tax, party.Amount.Amount);
        Assert.Equal(party.Amount, party.BillAllocations.Single().Amount);
    }

    /// <summary>T2-213: a master that moved is still refused, by a sentence that names it, also when the operator changed
    /// something on the screen as well. The book keeps its figures.</summary>
    [Theory]
    [InlineData("party state", false)]
    [InlineData("party state", true)]
    [InlineData("rate", false)]
    [InlineData("rate", true)]
    public void A_moved_gst_master_is_refused_whatever_else_was_edited(string master, bool editedToo)
    {
        using var k = new MaBook("salemaster" + master.Length + editedToo);
        var c = k.Book.Company;
        var entry = k.NewInvoice(VoucherBaseType.Sales);
        MaBook.Key(entry, 0, k.BoltId, "3", "411.17");
        var id = k.Accept(entry);
        if (master == "party state")
            c.FindLedger(k.CustomerId)!.PartyGst =
                new PartyGstDetails { RegistrationType = GstRegistrationType.Unregistered, StateCode = "07" };
        else c.FindStockItem(k.BoltId)!.Gst!.RateBasisPoints = 1200;
        k.Save();
        var export = CanonicalXml.Export(k.Reload().Company);

        var (open, _) = k.Alter(id);
        Assert.False(open.IsRefused, open.Refusal);
        if (editedToo) MaBook.Key(open.Entry!, 1, k.NutId, "2", "19.93");
        else open.Entry!.Narration = "Second";
        Assert.False(open.Entry!.AcceptAlteration());
        Assert.Contains("not the shape it was posted with", open.Entry.Message!, StringComparison.Ordinal);
        Assert.Contains("a master moved after posting (a GST rate, an HSN or the party's State)", open.Entry.Message!,
            StringComparison.Ordinal);
        Assert.Equal(export, CanonicalXml.Export(k.Reload().Company));
    }

    [Fact]
    public void A_sale_with_a_live_irn_is_still_refused()
    {
        using var k = new MaBook("saleirn");
        SeedPriceList(k);
        var id = PostDiscountedSale(k);
        k.Book.Company.AddEInvoiceRecord(EInvoiceRecord.Rehydrate(Guid.NewGuid(), id, "SL/1", EInvoiceStatus.Generated,
            irn: new string('a', 64), ackNo: "112010000011474", ackDate: k.Book.On(5),
            signedQr: null, signedJson: null, cancelledOn: null, cancelReasonCode: null));
        Assert.Contains("live IRN", k.Book.ForAlter(id).Refusal!, StringComparison.Ordinal);
    }

    /// <summary>🔴 TCS in both directions. A sale posted WITH a collection opens since T2-214 and keeps it. A sale posted
    /// without one opens, and is refused on accept if today's masters would add a collection; the book keeps its figures.
    /// More in <see cref="TcsSaleAlterationTests"/>.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Alteration_keeps_a_tcs_collection_and_does_not_acquire_one(bool collectedAtPosting)
    {
        using var k = new MaBook("saletcs" + collectedAtPosting);
        SeedPriceList(k);
        var c = k.Book.Company;
        void TurnTcsOn()
        {
            new TdsTcsService(c).EnableTcs(new TcsConfig { Tan = "MUMA12345B" });
            c.FindStockItem(k.BoltId)!.TcsNatureOfGoodsId = c.FindNatureOfGoodsByCode("6CE")!.Id;
            var buyer = c.FindLedger(k.CustomerId)!;
            buyer.TcsApplicable = true;
            buyer.CollecteeType = CollecteeType.Individual;
            buyer.PartyPan = "AAPFU0939F";
            k.Save();
        }
        if (collectedAtPosting) TurnTcsOn();
        var id = PostDiscountedSale(k);
        Assert.Equal(collectedAtPosting, c.FindVoucher(id)!.Lines.Any(l => l.HasTcs));
        if (!collectedAtPosting) TurnTcsOn();
        var export = CanonicalXml.Export(k.Reload().Company);

        var (open, _) = k.Alter(id);
        if (collectedAtPosting)
        {
            Assert.False(open.IsRefused, open.Refusal);
            Assert.True(open.Entry!.AcceptAlteration(), open.Entry.Message);
        }
        else
        {
            Assert.False(open.IsRefused, open.Refusal);
            open.Entry!.Narration = "Second";
            Assert.False(open.Entry.AcceptAlteration());
            Assert.Contains("posted with no TCS", open.Entry.Message!, StringComparison.Ordinal);
        }
        Assert.Equal(export, CanonicalXml.Export(k.Reload().Company));
    }

    /// <summary>A sale carrying a leg the item grid does not build (the shape a voucher class's round-off posts) is refused
    /// with a sentence about a sale, not about a supplier's additional costs.</summary>
    [Fact]
    public void A_sale_with_a_class_round_off_leg_is_refused_by_name()
    {
        using var k = new MaBook("saleround");
        var c = k.Book.Company;
        var roundOff = k.Book.Ledger("Round Off", "Indirect Incomes");
        c.FindLedger(k.CustomerId)!.MaintainBillByBill = false;
        var v = new LedgerService(c).Post(new Voucher(Guid.NewGuid(), k.Book.Type(VoucherBaseType.Sales).Id, k.Book.On(5),
            new[]
            {
                new EntryLine(k.CustomerId, Money.FromRupees(20m), DrCr.Debit),
                new EntryLine(c.FindLedgerByName("Sales")!.Id, Money.FromRupees(19.93m), DrCr.Credit),
                new EntryLine(roundOff.Id, Money.FromRupees(0.07m), DrCr.Credit),
            },
            partyId: k.CustomerId,
            inventoryLines: new[] { new VoucherInventoryLine(k.NutId, c.MainLocation!.Id, 1m, Money.FromRupees(19.93m)) }));
        var refusal = k.Book.ForAlter(v.Id).Refusal!;
        Assert.Contains("Round Off", refusal, StringComparison.Ordinal);
        Assert.DoesNotContain("supplier", refusal, StringComparison.Ordinal);
    }

    /// <summary>The two-value-leg shape a class that pre-maps ledgers posts is refused on a sale too, naming the class.</summary>
    [Fact]
    public void A_sale_whose_value_is_split_across_sales_ledgers_is_refused_by_name()
    {
        using var k = new MaBook("salesplit");
        var c = k.Book.Company;
        var export = k.Book.Ledger("Export Sales", "Sales Accounts");
        c.FindLedger(k.CustomerId)!.MaintainBillByBill = false;
        var v = new LedgerService(c).Post(new Voucher(Guid.NewGuid(), k.Book.Type(VoucherBaseType.Sales).Id, k.Book.On(5),
            new[]
            {
                new EntryLine(k.CustomerId, Money.FromRupees(19.93m), DrCr.Debit),
                new EntryLine(c.FindLedgerByName("Sales")!.Id, Money.FromRupees(9.93m), DrCr.Credit),
                new EntryLine(export.Id, Money.FromRupees(10m), DrCr.Credit),
            },
            partyId: k.CustomerId,
            inventoryLines: new[] { new VoucherInventoryLine(k.NutId, c.MainLocation!.Id, 1m, Money.FromRupees(19.93m)) }));
        Assert.Contains("voucher class", k.Book.ForAlter(v.Id).Refusal!, StringComparison.Ordinal);
    }

    // ================================================================ the vendor's route, by real keys

    /// <summary>
    /// 🔴 Alt+G &gt; Overdue Receivables, Enter on the bill, Enter on its transaction: the sales item invoice opens in
    /// ALTERATION with the keyed rate and discount in the realised cells under a visible heading. A new narration and
    /// Ctrl+A save it; off a fresh store the narration moved and nothing else did.
    /// </summary>
    [AvaloniaFact]
    public void Enter_on_an_overdue_bills_detail_alters_the_sales_item_invoice()
    {
        using var k = new MaBook("salekeys");
        SeedPriceList(k);
        var id = PostDiscountedSale(k);
        k.Book.PostPlainPair(VoucherBaseType.Journal, 10.01m);
        k.Book.Post(VoucherBaseType.Journal, k.Book.On(90), new[]
        {
            (k.Book.Company.FindLedgerByName("Dr Leg Journal")!, DrCr.Debit, "10.01"),
            (k.Book.Company.FindLedgerByName("Cr Leg Journal")!, DrCr.Credit, "10.01"),
        });
        var (before, storage) = k.Reload();

        var vm = new MainWindowViewModel(storage);
        var w = new MainWindow { DataContext = vm, Width = 1920, Height = 1080 };
        w.Show();
        try
        {
            vm.ShowCompanySelect();
            LcKeys.Pump(w);
            for (var i = 0; i < vm.Menu.Count + 2 && vm.Menu[vm.SelectedIndex].Label != before.Name; i++)
                LcKeys.Press(w, PhysicalKey.ArrowDown);
            LcKeys.Press(w, PhysicalKey.Enter);
            LcKeys.GoTo(w, vm, "Overdue Receivables");
            LcKeys.DownToRow(w, vm, x => x.IsBillLine && x.BillReference == "ORB-1", "ORB-1");
            LcKeys.Press(w, PhysicalKey.Enter);
            LcKeys.DownToRow(w, vm, x => x.IsBillTransaction && x.DrillVoucherId == id, "the sale under ORB-1");
            LcKeys.Press(w, PhysicalKey.Enter);

            Assert.Equal(Screen.VoucherEntry, vm.CurrentScreen);
            Assert.True(vm.VoucherEntry!.IsAltering, vm.Notice);
            Assert.Equal(id, vm.VoucherEntry.AlteringVoucherId);

            var boxes = w.GetVisualDescendants().OfType<TextBox>().Where(b => b.IsEffectivelyVisible).ToList();
            Assert.Contains(boxes, b => b.Text == BoltList);
            Assert.Contains(boxes, b => b.Text == "7.5");
            Assert.Contains(w.GetVisualDescendants().OfType<TextBlock>(), b => b.Text == "Disc %" && b.IsEffectivelyVisible);

            vm.VoucherEntry.Narration = "Second";
            LcKeys.Press(w, PhysicalKey.A, RawInputModifiers.Control);
        }
        finally { w.Close(); }

        var (after, _) = k.Reload();
        Assert.Equal("Second", after.FindVoucher(id)!.Narration);
        Assert.Equal(Terms(before, id), Terms(after, id));
        Assert.Equal(k.Costs(before), k.Costs(after));
        Assert.Equal(k.BillsPendingOf(before), k.BillsPendingOf(after));
        var lines = (Company c) => c.FindVoucher(id)!.Lines.Select(l => $"{l.LedgerId} {l.Side} {l.Amount.Amount}").ToArray();
        Assert.Equal(lines(before), lines(after));
    }

    /// <summary>With the price-level feature off, a posted discount still shows its cell under its heading, and the Price
    /// Level picker stays away.</summary>
    [AvaloniaFact]
    public void A_posted_discount_shows_under_its_heading_with_the_feature_off()
    {
        using var k = new MaBook("saleheading");
        SeedPriceList(k);
        var id = PostDiscountedSale(k);
        k.Book.Company.EnableMultiplePriceLevels = false;
        k.Save();

        var vm = k.Book.Shell;
        var w = new MainWindow { DataContext = vm, Width = 1920, Height = 1080 };
        w.Show();
        try
        {
            vm.OpenReport(ReportKind.DayBook);
            LcKeys.Pump(w);
            LcKeys.DownToRow(w, vm, r => r.DrillVoucherId == id, "the sale");
            LcKeys.Press(w, PhysicalKey.Enter, RawInputModifiers.Control);
            Assert.True(vm.VoucherEntry!.IsAltering, vm.Notice);
            Assert.False(vm.VoucherEntry.ShowPriceLevelSelector);
            Assert.Contains(w.GetVisualDescendants().OfType<TextBlock>(), b => b.Text == "Disc %" && b.IsEffectivelyVisible);
            Assert.Contains(w.GetVisualDescendants().OfType<TextBox>(), b => b.Text == "7.5" && b.IsEffectivelyVisible);
        }
        finally { w.Close(); }
    }
}
