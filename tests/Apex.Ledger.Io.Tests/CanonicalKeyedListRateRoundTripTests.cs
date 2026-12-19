using System.Text;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Services;

namespace Apex.Ledger.Io.Tests;

/// <summary>
/// T2-11 (wave 17, track ma; store schema v74) — the keyed list rate and discount of an item-invoice line ride the
/// canonical JSON and XML and land on the imported voucher. A line with no recorded terms emits neither key (ER-13), and
/// a file whose terms do not produce the line's rate is refused before anything is applied.
/// </summary>
public class CanonicalKeyedListRateRoundTripTests
{
    private static Company Build(decimal? listRate)
    {
        var start = new DateOnly(2025, 4, 1);
        var c = CompanyFactory.CreateSeeded("Discount Traders", start, start);
        var masters = new InventoryService(c);
        var nos = masters.CreateSimpleUnit("Nos", "Numbers");
        var bolt = masters.CreateStockItem("Bolt", masters.CreateStockGroup("Goods").Id, nos.Id);
        var customer = new Ledger.Domain.Ledger(Guid.NewGuid(), "Orbit", c.FindGroupByName("Sundry Debtors")!.Id, Money.Zero, true);
        var sales = new Ledger.Domain.Ledger(Guid.NewGuid(), "Sales", c.FindGroupByName("Sales Accounts")!.Id, Money.Zero, false);
        c.AddLedger(customer);
        c.AddLedger(sales);
        var line = new VoucherInventoryLine(bolt.Id, c.MainLocation!.Id, 3m, Money.FromRupees(1_141.98m),
            StockDirection.Outward, listRate: listRate is { } l ? Money.FromRupees(l) : null,
            discountPercent: listRate is null ? null : 7.50m);
        new LedgerService(c).Post(new Voucher(Guid.NewGuid(),
            c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Sales).Id, new DateOnly(2025, 5, 10),
            new[] { new EntryLine(customer.Id, line.Value, DrCr.Debit), new EntryLine(sales.Id, line.Value, DrCr.Credit) },
            inventoryLines: new[] { line }));
        return c;
    }

    private static (Company Target, bool Applied, string Errors) Import(CanonicalModel model)
    {
        var fresh = CompanyFactory.CreateSeeded("Fresh Discount Co", new DateOnly(2025, 4, 1), new DateOnly(2025, 4, 1));
        var result = new CompanyImportService(fresh).Apply(model);
        return (fresh, result.Applied, string.Join("; ", result.Errors));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_keyed_terms_are_exported_and_land_on_the_imported_line(bool xml)
    {
        var c = Build(1_234.57m);
        var bytes = xml ? CanonicalXml.Export(c) : CanonicalJson.Export(c);
        var text = Encoding.UTF8.GetString(bytes);
        Assert.Contains(xml ? "listRatePaisa=\"123457\" discountPercent=\"7.5\"" : "\"listRatePaisa\": 123457", text);

        var (model, errors) = xml ? CanonicalXml.Parse(bytes) : CanonicalJson.Parse(bytes);
        Assert.Empty(errors);
        Assert.Equal(bytes, xml ? CanonicalXml.Export(model!) : CanonicalJson.Export(model!));
        var (target, applied, why) = Import(model!);
        Assert.True(applied, why);
        var line = target.Vouchers.Single().InventoryLines.Single();
        Assert.Equal((1_141.98m, 1_234.57m, 7.5m), (line.Rate.Amount, line.ListRate!.Value.Amount, line.DiscountPercent!.Value));
    }

    [Fact]
    public void A_line_with_no_recorded_terms_emits_neither_key()
    {
        var c = Build(null);
        foreach (var text in new[] { Encoding.UTF8.GetString(CanonicalJson.Export(c)), Encoding.UTF8.GetString(CanonicalXml.Export(c)) })
            Assert.DoesNotContain("listRatePaisa", text);
        Assert.DoesNotContain("discountPercent", Encoding.UTF8.GetString(CanonicalXml.Export(c)));
    }

    [Theory]
    [InlineData("discountPercent=\"7.5\"", "discountPercent=\"9\"")]
    [InlineData(" discountPercent=\"7.5\"", "")]
    public void A_file_whose_terms_do_not_produce_the_rate_is_refused_and_nothing_is_applied(string from, string to)
    {
        var text = Encoding.UTF8.GetString(CanonicalXml.Export(Build(1_234.57m)));
        Assert.Contains(from, text);
        var (model, errors) = CanonicalXml.Parse(Encoding.UTF8.GetBytes(text.Replace(from, to)));
        Assert.Empty(errors);
        var (target, applied, why) = Import(model!);
        Assert.False(applied);
        Assert.Contains("list rate and discount do not produce its rate", why);
        Assert.Empty(target.Vouchers);
    }
}
