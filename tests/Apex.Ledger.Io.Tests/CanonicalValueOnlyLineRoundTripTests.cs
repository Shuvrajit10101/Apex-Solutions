using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Services;
using Domain = Apex.Ledger.Domain;

namespace Apex.Ledger.Io.Tests;

/// <summary>
/// T2-176 (wave 16, track ld) — a VALUE-ONLY item line (no quantity; the §34 price-revision debit note) survives the
/// canonical JSON and XML export -> parse -> import round trip as a value-only line: quantity 0, value ₹1,234.57,
/// and no stock moved on the imported book. No schema or canonical-model change was needed: the line rides on the
/// existing quantity / rate fields, and this pins that it does.
/// </summary>
public sealed class CanonicalValueOnlyLineRoundTripTests
{
    private static readonly DateOnly FyStart = new(2025, 4, 1);
    private const string Narration = "Price revision on INV-77";

    private static Company Build()
    {
        var c = CompanyFactory.CreateSeeded("Value Only Io Co", FyStart);
        var inv = new InventoryService(c);
        var nos = inv.CreateSimpleUnit("Nos", "Numbers");
        var widget = inv.CreateStockItem("Widget", inv.CreateStockGroup("Goods").Id, nos.Id);
        inv.AddOpeningBalance(widget.Id, c.MainLocation!.Id, 40m, Money.FromRupees(25m));
        var sales = new Domain.Ledger(Guid.NewGuid(), "Sales", c.FindGroupByName("Sales Accounts")!.Id, Money.Zero, false);
        var customer = new Domain.Ledger(Guid.NewGuid(), "Beta Buyers", c.FindGroupByName("Sundry Debtors")!.Id, Money.Zero, true);
        c.AddLedger(sales);
        c.AddLedger(customer);
        var amount = new Money(1234.57m);
        new LedgerService(c).Post(new Voucher(Guid.NewGuid(),
            c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.DebitNote).Id, new DateOnly(2025, 5, 2),
            new[] { new EntryLine(customer.Id, amount, DrCr.Debit), new EntryLine(sales.Id, amount, DrCr.Credit) },
            partyId: customer.Id, narration: Narration,
            inventoryLines: new[] { new VoucherInventoryLine(widget.Id, c.MainLocation!.Id, 0m, amount) }));
        return c;
    }

    private static void AssertValueOnly(Company target)
    {
        var note = target.Vouchers.Single(v => v.Narration == Narration);
        var il = Assert.Single(note.InventoryLines);
        Assert.True(il.IsValueOnly);
        Assert.Equal(0m, il.Quantity);
        Assert.Equal(1234.57m, il.Value.Amount);
        var widget = target.StockItems.Single(i => i.Name == "Widget");
        Assert.Equal(40m, new InventoryLedger(target).OnHand(widget.Id, FyStart.AddYears(1).AddDays(-1)));
    }

    private static Company ImportInto(CanonicalModel model)
    {
        var target = CompanyFactory.CreateSeeded("Fresh Value Only Co", FyStart);
        Assert.True(new CompanyImportService(target).Apply(model, DuplicatePolicy.Skip).Applied);
        return target;
    }

    [Fact]
    public void Value_only_line_round_trips_json_and_xml()
    {
        var c = Build();

        var json = CanonicalJson.Export(c);
        var (jsonModel, jsonErrors) = CanonicalJson.Parse(json);
        Assert.Empty(jsonErrors);
        Assert.Equal(json, CanonicalJson.Export(jsonModel!));
        AssertValueOnly(ImportInto(jsonModel!));

        var xml = CanonicalXml.Export(c);
        var (xmlModel, xmlErrors) = CanonicalXml.Parse(xml);
        Assert.Empty(xmlErrors);
        Assert.Equal(xml, CanonicalXml.Export(xmlModel!));
        AssertValueOnly(ImportInto(xmlModel!));
    }
}
