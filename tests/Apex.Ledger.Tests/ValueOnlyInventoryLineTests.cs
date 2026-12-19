using System;
using System.Linq;
using Apex.Ledger.Domain;
using Apex.Ledger.Reports;
using Apex.Ledger.Services;
using Xunit;

namespace Apex.Ledger.Tests;

/// <summary>
/// <b>T2-176 (wave 16, track ld) — the VALUE-ONLY item line at the engine.</b> A zero-quantity
/// <see cref="VoucherInventoryLine"/> is the vendor's "Do not specify Quantity and Rate." line
/// (help.tallysolutions.com/increase-in-sale-value/): it carries the item and a value, and moves NO stock. The engine
/// accepts it on a Debit Note only. Odd-paisa amount (₹1,234.57) so a rounding or a double count shows.
/// </summary>
public sealed class ValueOnlyInventoryLineTests
{
    private static readonly DateOnly FyStart = new(2025, 4, 1);
    private static readonly DateOnly D1 = new(2025, 5, 2);

    private sealed record Fx(Company C, StockItem Widget, Domain.Ledger Sales, Domain.Ledger Customer);

    private static Domain.Ledger Add(Company c, string name, string group, bool dr)
    {
        var l = new Domain.Ledger(Guid.NewGuid(), name, c.FindGroupByName(group)!.Id, Money.Zero, dr);
        c.AddLedger(l);
        return l;
    }

    private static Fx Build()
    {
        var c = CompanyFactory.CreateSeeded("Value Only Engine Co", FyStart);
        var inv = new InventoryService(c);
        var nos = inv.CreateSimpleUnit("Nos", "Numbers");
        var widget = inv.CreateStockItem("Widget", inv.CreateStockGroup("Goods").Id, nos.Id);
        inv.AddOpeningBalance(widget.Id, c.MainLocation!.Id, 40m, Money.FromRupees(25m));
        return new Fx(c, widget, Add(c, "Sales", "Sales Accounts", false), Add(c, "Beta Buyers", "Sundry Debtors", true));
    }

    private static Voucher Note(Fx f, VoucherBaseType nature)
    {
        var type = f.C.VoucherTypes.First(t => t.BaseType == nature).Id;
        var amount = new Money(1234.57m);
        var outward = VoucherEffects.ItemInvoiceStockDirection(nature) == StockDirection.Outward;
        return new Voucher(Guid.NewGuid(), type, D1,
            new[]
            {
                new EntryLine(f.Customer.Id, amount, outward ? DrCr.Debit : DrCr.Credit),
                new EntryLine(f.Sales.Id, amount, outward ? DrCr.Credit : DrCr.Debit),
            },
            partyId: f.Customer.Id,
            inventoryLines: new[] { new VoucherInventoryLine(f.Widget.Id, f.C.MainLocation!.Id, 0m, amount) });
    }

    [Fact]
    public void A_zero_quantity_line_is_value_only_and_its_value_is_the_amount()
    {
        var line = new VoucherInventoryLine(Guid.NewGuid(), Guid.NewGuid(), 0m, new Money(1234.57m));
        Assert.True(line.IsValueOnly);
        Assert.Equal(0m, line.BilledQuantity);
        Assert.Equal(1234.57m, line.Value.Amount);
        Assert.True(line.WithDirection(StockDirection.Outward).IsValueOnly);
        Assert.Equal(1234.57m, line.WithDirection(StockDirection.Outward).Value.Amount);
    }

    [Fact]
    public void A_zero_quantity_line_needs_a_positive_amount_and_no_billed_quantity()
    {
        Assert.Throws<ArgumentException>(() => new VoucherInventoryLine(Guid.NewGuid(), Guid.NewGuid(), 0m, Money.Zero));
        Assert.Throws<ArgumentException>(() =>
            new VoucherInventoryLine(Guid.NewGuid(), Guid.NewGuid(), 0m, new Money(5m), billedQuantity: 1m));
        Assert.Throws<ArgumentException>(() => new VoucherInventoryLine(Guid.NewGuid(), Guid.NewGuid(), -1m, new Money(5m)));
    }

    /// <summary>On a Debit Note the value-only line posts, and on-hand is UNCHANGED (40 before, 40 after), and the
    /// stock movement register shows no row for it.</summary>
    [Fact]
    public void A_value_only_debit_note_posts_and_moves_no_stock()
    {
        var f = Build();
        var asOf = FyStart.AddYears(1).AddDays(-1);
        Assert.Equal(40m, new InventoryLedger(f.C).OnHand(f.Widget.Id, asOf));

        var posted = new LedgerService(f.C).Post(Note(f, VoucherBaseType.DebitNote));

        Assert.True(Assert.Single(posted.InventoryLines).IsValueOnly);
        Assert.Equal(40m, new InventoryLedger(f.C).OnHand(f.Widget.Id, asOf));
        Assert.DoesNotContain(InventoryMovements.Between(f.C, FyStart, asOf), m => m.VoucherId == posted.Id);
    }

    /// <summary>On a Sales invoice the same line is REFUSED by name: a bill for goods that never moved.</summary>
    [Fact]
    public void A_value_only_line_on_a_sales_invoice_is_refused_by_name()
    {
        var f = Build();
        var ex = Assert.Throws<InvalidVoucherException>(() => new LedgerService(f.C).Post(Note(f, VoucherBaseType.Sales)));
        Assert.Contains("Debit Note only", ex.Message, StringComparison.Ordinal);
        Assert.Empty(f.C.Vouchers);
    }
}
