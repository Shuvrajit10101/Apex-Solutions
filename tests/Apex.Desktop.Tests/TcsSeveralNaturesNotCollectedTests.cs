using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Io;
using Apex.Ledger.Reports;
using Apex.Ledger.Services;
using Apex.Desktop.ViewModels;
using Xunit;

namespace Apex.Desktop.Tests;

/// <summary>
/// T2-245 and T2-246 (wave 21, track ra; census 6.5; IV-658..IV-661): a Sales item invoice keeps a TCS record for EVERY
/// nature of goods on which nothing is collected, not the first one. An entry line holds one detail, so the first rides the
/// customer's leg and the rest the value legs.
/// <para>Financial year 2024-25, so s.206C(1H) is in force. Bolt (GST 18%) is scrap, 6CE, 1% with no threshold: 1 at 30 is
/// 35.40 with GST and its 0.35 of TCS is nil to the rupee. Nut (GST 12%) is 6CR, 0.1% of the year's receipts over 50,00,000.
/// Washer (GST 18%) is 6CL, 1% above 10,00,000 a sale. Every figure is read off a book loaded by a fresh store.</para>
/// </summary>
public sealed class TcsSeveralNaturesNotCollectedTests
{
    private sealed class Book : IDisposable
    {
        public NcBook N { get; }
        public MaBook K => N.K;
        public Company Company => N.Company;
        public Guid WasherId { get; }

        public Book(string tag, bool year2024 = true, string nutNature = "6CR", bool collectee = true)
        {
            N = new NcBook("ra" + tag);
            var c = Company;
            if (year2024)
            {
                var start = new DateOnly(2024, 4, 1);
                (c.FinancialYearStart, c.BooksBeginFrom, c.Gst!.ApplicableFrom) = (start, start, start);
            }
            new TdsTcsService(c).EnableTcs(new TcsConfig { Tan = "MUMA12345B" });
            var bolt = c.FindStockItem(K.BoltId)!;
            bolt.TcsNatureOfGoodsId = Nature("6CE");
            c.FindStockItem(K.NutId)!.TcsNatureOfGoodsId = Nature(nutNature);
            var washer = new InventoryService(c).CreateStockItem("Washer", bolt.StockGroupId, bolt.BaseUnitId);
            washer.Gst = new StockItemGstDetails { HsnSac = "731815", Taxability = GstTaxability.Taxable, RateBasisPoints = 1800 };
            washer.TcsNatureOfGoodsId = Nature("6CL");
            WasherId = washer.Id;
            var buyer = c.FindLedger(K.CustomerId)!;
            if (collectee)
                (buyer.TcsApplicable, buyer.CollecteeType, buyer.PartyPan) = (true, CollecteeType.Individual, "AAPFU0939F");
            K.Save();
        }

        public Guid Nature(string code) => Company.FindNatureOfGoodsByCode(code)!.Id;

        public (Guid Item, string Qty, string Rate) Row(string what) => what switch
        {
            "nil bolt" => (K.BoltId, "1", "30"),
            "washer" => (WasherId, "1", "3000"),
            "nuts" => (K.NutId, "500", "7777.77"),
            _ => throw new ArgumentOutOfRangeException(nameof(what), what, null),
        };

        public VoucherEntryViewModel Screen(string bill, params (Guid Item, string Qty, string Rate)[] rows)
        {
            var entry = K.NewInvoice(VoucherBaseType.Sales);
            for (var i = 0; i < rows.Length; i++) MaBook.Key(entry, i, rows[i].Item, rows[i].Qty, rows[i].Rate);
            var allocation = entry.InvoiceBillAllocations.Single();
            (allocation.Name, allocation.DueDateText) = (bill, Apex.Desktop.Services.ApexDate.Format(K.Book.On(20)));
            return entry;
        }

        public Guid Post(string bill, params (Guid Item, string Qty, string Rate)[] rows) => K.Accept(Screen(bill, rows));

        public Guid Post(string bill, string rows) => Post(bill, rows.Split(", ").Select(Row).ToArray());

        public Company Reload() => N.Reload();

        public string[] Q1() => Form27EQ.Build(Reload(), Company.FinancialYearStart.Year, 1).Collectees
            .Select(r => $"{r.CollecteeName} {r.CollectionCode} {r.AmountReceived.Amount} {r.TcsAmount.Amount}").ToArray();

        /// <summary>The TCS rows the voucher stores, in leg order: the value leg first, then the customer's.</summary>
        public static string[] Stamps(Company c, Guid id) => c.FindVoucher(id)!.Lines.Where(l => l.HasTcs)
            .Select(l => $"{c.FindLedger(l.LedgerId)!.Name}: {l.Tcs!.CollectionCode} {l.Tcs.AssessableValue.Amount} = {l.Tcs.TcsAmount.Amount}")
            .ToArray();

        public void Dispose() => N.Dispose();
    }

    private const string Nuts = "6CR 4355551.2 = 0";   // 500 at 7,777.77 is 38,88,885.00; GST 4,66,666.20

    // ================================================================ the next sale's TCS, both line orders

    /// <summary>
    /// 🔴 T2-245, and the same shape with a below-threshold line. S-1 has a line on which nothing is collected beside 500
    /// Nuts; both records are stored, whichever line is keyed first. S-2 is 200 Nuts, 17,42,220.48: the year stands at
    /// 60,97,771.68, which is 10,97,771.68 over, and 0.1% of that is 1,098. With one record kept, the Nuts' receipt was lost
    /// whenever the other line came first and S-2 collected nothing.
    /// </summary>
    [Theory]
    [InlineData("nil bolt, nuts", "Sales: " + Nuts + "|Orbit Traders: 6CE 35.4 = 0")]
    [InlineData("nuts, nil bolt", "Sales: 6CE 35.4 = 0|Orbit Traders: " + Nuts)]
    [InlineData("washer, nuts", "Sales: " + Nuts + "|Orbit Traders: 6CL 3540 = 0")]
    [InlineData("nuts, washer", "Sales: 6CL 3540 = 0|Orbit Traders: " + Nuts)]
    public void Every_nature_on_which_nothing_is_collected_keeps_its_record_and_the_next_sale_collects(string rows, string stored)
    {
        using var k = new Book("next" + string.Concat(rows.Where(char.IsLetter)));
        var first = k.Post("S-1", rows);
        var second = k.Post("S-2", (k.K.NutId, "200", "7777.77"));

        var c = k.Reload();
        Assert.Equal(stored.Split('|'), Book.Stamps(c, first));
        Assert.Equal(new[] { "TCS Payable: 6CR 1742220.48 = 1098" }, Book.Stamps(c, second));
        Assert.Equal(new[] { "Orbit Traders 6CR 1742220.48 1098" }, k.Q1());
        Assert.Contains("Orbit Traders Debit 1743318.48", NcBook.Legs(c, second));   // 17,42,220.48 and the 1,098
    }

    /// <summary>The records move no amount: the legs of such a sale are, leg for leg, those of the same sale to a customer
    /// who is no collectee, which carries no TCS at all. The customer owes 43,55,586.60 for 38,88,915.00 of goods.</summary>
    [Fact]
    public void The_records_move_no_leg()
    {
        using var k = new Book("legs");
        using var plain = new Book("legsplain", collectee: false);
        var id = k.Post("S-1", "nil bolt, nuts");
        var same = plain.Post("S-1", "nil bolt, nuts");
        var legs = NcBook.Legs(k.Reload(), id);
        Assert.Empty(Book.Stamps(plain.Reload(), same));
        Assert.Equal(NcBook.Legs(plain.Reload(), same), legs);
        Assert.Contains("Sales Credit 3888915", legs);
        Assert.Contains("Orbit Traders Debit 4355586.6", legs);
    }

    /// <summary>Both records survive the canonical export and an import into another company (XML and JSON): the value
    /// leg's record is read back, and the year's receipts the next sale is tested against are still 43,55,551.20.</summary>
    [Theory]
    [InlineData("xml")]
    [InlineData("json")]
    public void Both_records_survive_export_and_import(string format)
    {
        using var k = new Book("io" + format);
        k.Post("S-1", "nil bolt, nuts");
        var source = k.Reload();
        var (model, errors) = format == "json" ? CanonicalJson.Parse(CanonicalJson.Export(source)) : CanonicalXml.Parse(CanonicalXml.Export(source));
        Assert.Empty(errors);
        var target = CompanyFactory.CreateSeeded("Ra Import " + format, source.BooksBeginFrom);
        var result = new CompanyImportService(target).Apply(model!, DuplicatePolicy.Skip);
        Assert.True(result.Applied, string.Join(" | ", result.Errors));

        var sale = target.Vouchers.Single(v => v.Lines.Any(l => l.HasTcs));
        Assert.Equal(new[] { "Sales: " + Nuts, "Orbit Traders: 6CE 35.4 = 0" }, Book.Stamps(target, sale.Id));
        Assert.Equal(4_355_551.20m, new TcsService(target).ProjectPriorCumulative(
            sale.PartyId!.Value, target.FindNatureOfGoodsByCode("6CR")!.Id, sale.Date).Amount);
    }

    // ================================================================ more natures than legs

    /// <summary>🔴 Three natures on which nothing is collected and one value leg: the invoice is refused by name and nothing
    /// posts. Two of them on separate invoices post.</summary>
    [Fact]
    public void More_such_natures_than_legs_are_refused_by_name()
    {
        using var k = new Book("three");
        var before = k.Reload().Vouchers.Count;
        var entry = k.Screen("S-1", k.Row("nil bolt"), k.Row("washer"), k.Row("nuts"));
        Assert.False(entry.Accept());
        Assert.Contains("3 natures of goods on which no TCS is collected (6CE, 6CL, 6CR) and can record 2 of them",
            entry.Message!, StringComparison.Ordinal);
        Assert.Equal(before, k.Reload().Vouchers.Count);

        entry.RemoveInventoryLine(entry.InventoryLines[1]);
        Assert.True(entry.Accept(), entry.Message);
        Assert.Equal(new[] { "Sales: " + Nuts, "Orbit Traders: 6CE 35.4 = 0" }, Book.Stamps(k.Reload(), entry.SavedVoucherId));
    }

    // ================================================================ alteration

    /// <summary>🔴 A sale with two such records opens in alteration; accepted unchanged, the reloaded book is the same to
    /// the byte. With 400 Nuts instead of 500 its own receipt is restated (34,84,440.96) and both records stay.</summary>
    [Theory]
    [InlineData("nil bolt, nuts", 1, "Sales: 6CR 3484440.96 = 0|Orbit Traders: 6CE 35.4 = 0")]
    [InlineData("nuts, nil bolt", 0, "Sales: 6CE 35.4 = 0|Orbit Traders: 6CR 3484440.96 = 0")]
    public void A_sale_with_two_records_alters(string rows, int nutRow, string restated)
    {
        using var k = new Book("alter" + nutRow);
        var id = k.Post("S-1", rows);
        var export = CanonicalXml.Export(k.Reload());

        var (open, _) = k.K.Alter(id);
        Assert.False(open.IsRefused, open.Refusal);
        Assert.True(open.Entry!.AcceptAlteration(), open.Entry.Message);
        Assert.Equal(export, CanonicalXml.Export(k.Reload()));

        (open, _) = k.K.Alter(id);
        open.Entry!.InventoryLines[nutRow].QuantityText = "400";
        Assert.True(open.Entry.AcceptAlteration(), open.Entry.Message);
        Assert.Equal(restated.Split('|'), Book.Stamps(k.Reload(), id));
    }

    /// <summary>🔴 By real keys: Alt+G &gt; Overdue Receivables, Enter on the bill, Enter on its transaction; the quantity
    /// is retyped in its own cell and Ctrl+A saves. 501 Nuts are 38,96,662.77; the invoice charges 4,67,599.53 of GST on
    /// them (12% is 4,67,599.5324), so the receipt is 43,64,262.30 and the customer owes that and the Bolt's 35.40.</summary>
    [AvaloniaFact]
    public void Ctrl_A_on_the_altered_sale_stores_both_records()
    {
        using var k = new Book("keys");
        var id = k.Post("S-1", "nil bolt, nuts");
        NcKeys.PushTheBookLater(k.N);
        var (w, _) = NcKeys.OpenInAlteration(k.N, "Overdue Receivables", "S-1", id);
        try
        {
            NcKeys.Retype(w, "500", "501");
            LcKeys.Press(w, PhysicalKey.A, RawInputModifiers.Control);
        }
        finally { w.Close(); }

        var c = k.Reload();
        Assert.Equal(new[] { "Sales: 6CR 4364262.3 = 0", "Orbit Traders: 6CE 35.4 = 0" }, Book.Stamps(c, id));
        Assert.Contains("Orbit Traders Debit 4364297.7", NcBook.Legs(c, id));
    }

    /// <summary>A record of nil on a leg that is neither the customer's nor the value leg can only be imported, and is
    /// refused at the door by name.</summary>
    [Fact]
    public void A_record_of_nil_on_any_other_leg_is_refused_at_the_door()
    {
        using var k = new Book("door");
        var id = k.Post("S-1", "nil bolt, nuts");
        var v = k.Company.FindVoucher(id)!;
        var record = v.Lines.Single(l => l.HasTcs && l.LedgerId != v.PartyId).Tcs!;
        var taxLeg = v.Lines.First(l => l.HasGst);
        var lines = v.Lines.Select(l =>
            ReferenceEquals(l, taxLeg) ? new EntryLine(l.LedgerId, l.Amount, l.Side, gst: l.Gst, tcs: record)
            : l.HasTcs && l.LedgerId != v.PartyId ? new EntryLine(l.LedgerId, l.Amount, l.Side)
            : l).ToList();
        new LedgerService(k.Company).Replace(id, new Voucher(v.Id, v.TypeId, v.Date, lines, number: v.Number,
            partyId: v.PartyId, inventoryLines: v.InventoryLines));
        Assert.Contains("a TCS record of nil (6CR) on '" + k.Company.FindLedger(taxLeg.LedgerId)!.Name
            + "', which is neither the customer's leg nor the Sales leg", k.K.Book.ForAlter(id).Refusal!, StringComparison.Ordinal);
    }

    /// <summary>A sale posted when an invoice kept one such record (here made by taking the second off) is refused on
    /// accept in words that name the missing record, and the book keeps its figures.</summary>
    [Fact]
    public void A_sale_posted_with_one_record_names_the_missing_one()
    {
        using var k = new Book("lost");
        var id = k.Post("S-1", "nil bolt, nuts");
        var v = k.Company.FindVoucher(id)!;
        var lines = v.Lines.Select(l => l.HasTcs && l.LedgerId != v.PartyId ? new EntryLine(l.LedgerId, l.Amount, l.Side) : l).ToList();
        new LedgerService(k.Company).Replace(id, new Voucher(v.Id, v.TypeId, v.Date, lines, number: v.Number,
            partyId: v.PartyId, inventoryLines: v.InventoryLines));
        k.K.Save();
        var export = CanonicalXml.Export(k.Reload());
        Assert.Equal(new[] { "Orbit Traders: 6CE 35.4 = 0" }, Book.Stamps(k.Reload(), id));

        var (open, _) = k.K.Alter(id);
        Assert.False(open.IsRefused, open.Refusal);
        open.Entry!.Narration = "Second";
        Assert.False(open.Entry.AcceptAlteration());
        Assert.Contains("than it records: 6CR is not on it", open.Entry.Message!, StringComparison.Ordinal);
        Assert.Equal(export, CanonicalXml.Export(k.Reload()));
    }

    // ================================================================ T2-246: a zero-value assessment

    /// <summary>
    /// 🔴 T2-246. A free line (billed quantity 0) on a type that allows zero value is an assessment of nil: the sale posts
    /// "6CL 0 = 0", as it did before wave 20, and re-opens. Accepted unchanged the book is the same to the byte; with a
    /// narration it alters and keeps the record.
    /// </summary>
    [Fact]
    public void A_zero_value_assessment_is_stored_and_the_sale_alters()
    {
        using var k = new Book("zero", year2024: false, nutNature: "6CL");
        k.Company.UseSeparateActualBilledQuantity = true;
        k.K.Book.Type(VoucherBaseType.Sales).AllowZeroValuedTransactions = true;
        k.Company.FindStockItem(k.WasherId)!.TcsNatureOfGoodsId = null;
        k.K.Save();

        var entry = k.Screen("S-1", (k.WasherId, "7", "19.93"), (k.K.NutId, "10", "7777.77"));
        entry.InventoryLines[1].BilledQuantityText = "0";
        var id = k.K.Accept(entry);
        var export = CanonicalXml.Export(k.Reload());
        Assert.Equal(new[] { "Orbit Traders: 6CL 0 = 0" }, Book.Stamps(k.Reload(), id));

        var (open, _) = k.K.Alter(id);
        Assert.False(open.IsRefused, open.Refusal);
        Assert.True(open.Entry!.AcceptAlteration(), open.Entry.Message);
        Assert.Equal(export, CanonicalXml.Export(k.Reload()));

        (open, _) = k.K.Alter(id);
        open.Entry!.Narration = "Second";
        Assert.True(open.Entry.AcceptAlteration(), open.Entry.Message);
        var c = k.Reload();
        Assert.Equal("Second", c.FindVoucher(id)!.Narration);
        Assert.Equal(new[] { "Orbit Traders: 6CL 0 = 0" }, Book.Stamps(c, id));
    }

    // ================================================================ T2-246 (3): the words for a tax that rounds to nil

    /// <summary>The band under the items says why nothing is collected: below threshold, a tax that rounds to nil, or (two
    /// natures) some of each.</summary>
    [Theory]
    [InlineData("nil bolt", "6CE: the TCS rounds to nil — no TCS collected from Orbit Traders.")]
    [InlineData("nuts", "6CR: below threshold — no TCS collected from Orbit Traders.")]
    [InlineData("nil bolt, nuts", "Multiple (2): below threshold, or a TCS that rounds to nil — no TCS collected from Orbit Traders.")]
    public void The_band_says_why_nothing_is_collected(string rows, string summary)
    {
        using var k = new Book("band" + rows.Length);
        var entry = k.Screen("S-1", rows.Split(", ").Select(k.Row).ToArray());
        Assert.True(entry.ShowTcs);
        Assert.Equal(summary, entry.TcsSummary);
    }

    /// <summary>🔴 The same words on the realised screen: a sale of 1 Bolt at 30, opened in alteration by real keys, shows
    /// "the TCS rounds to nil" in the TCS band, not "below threshold" (scrap has no threshold).</summary>
    [AvaloniaFact]
    public void The_realised_band_reads_rounds_to_nil()
    {
        using var k = new Book("bandkeys");
        var id = k.Post("S-1", "nil bolt");
        NcKeys.PushTheBookLater(k.N);
        var (w, vm) = NcKeys.OpenInAlteration(k.N, "Overdue Receivables", "S-1", id);
        try
        {
            Assert.True(vm.VoucherEntry!.ShowTcs);
            var shown = w.GetVisualDescendants().OfType<TextBlock>()
                .Where(t => t.IsEffectivelyVisible && t.Text is { } text && text.Contains("no TCS collected", StringComparison.Ordinal))
                .Select(t => t.Text).ToArray();
            Assert.Equal(new[] { "6CE: the TCS rounds to nil — no TCS collected from Orbit Traders." }, shown);
        }
        finally { w.Close(); }
    }

    /// <summary>
    /// 🔴 TCS Not Collected and the Nature of Goods Summary, opened by Alt+G on the reloaded book. S-1 is 1 Bolt at 30 and
    /// 500 Nuts. The Bolt's row is a tax that rounds to nil and says so where a shortfall would be; the Nuts' row is short of
    /// 50,00,000 by 6,44,448.80. The summary counts the Nuts as below threshold and the Bolt as not.
    /// </summary>
    [AvaloniaFact]
    public void The_two_reports_tell_a_tax_that_rounds_to_nil_from_a_sale_below_threshold()
    {
        using var k = new Book("reports");
        k.Post("S-1", "nil bolt, nuts");
        NcKeys.PushTheBookLater(k.N);
        var (c, storage) = k.K.Reload();
        var vm = new MainWindowViewModel(storage);
        var w = new Apex.Desktop.Views.MainWindow { DataContext = vm, Width = 1920, Height = 1080 };
        w.Show();
        try
        {
            vm.ShowCompanySelect();
            LcKeys.Pump(w);
            for (var i = 0; i < vm.Menu.Count + 2 && vm.Menu[vm.SelectedIndex].Label != c.Name; i++)
                LcKeys.Press(w, PhysicalKey.ArrowDown);
            LcKeys.Press(w, PhysicalKey.Enter);

            LcKeys.GoTo(w, vm, "TCS Not Collected");
            var rows = vm.Reports!.Rows.Where(r => !r.IsTotal && !r.IsHeader)
                .Select(r => $"{r.Col2} | {r.Col3} | {r.Col4} | {r.Col6} | {r.Col7}").ToArray();
            Assert.Equal(2, rows.Length);
            Assert.EndsWith("| 35 |  | Rounds to nil", rows.Single(r => r.Contains("6CE", StringComparison.Ordinal)));
            Assert.EndsWith("| 43,55,551 | 50,00,000 | 6,44,449", rows.Single(r => r.Contains("6CR", StringComparison.Ordinal)));
            Assert.Contains("applicable, nothing collected", vm.Reports.Subtitle, StringComparison.Ordinal);
            Assert.Contains(w.GetVisualDescendants().OfType<TextBlock>(),
                t => t.IsEffectivelyVisible && t.Text == "Rounds to nil");

            LcKeys.GoTo(w, vm, "TCS Nature of Goods Summary");
            var summary = vm.Reports!.Rows.Where(r => !r.IsTotal && !r.IsHeader).ToDictionary(r => r.Col1, r => r.Col7);
            Assert.Equal("0", summary["6CE"]);
            Assert.Equal("1", summary["6CR"]);
        }
        finally { w.Close(); }
    }
}
