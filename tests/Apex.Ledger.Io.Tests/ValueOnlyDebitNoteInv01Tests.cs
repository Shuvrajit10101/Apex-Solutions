using System.Text.Json;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Services;

namespace Apex.Ledger.Io.Tests;

/// <summary>
/// <b>T2-176 follow-on (wave 16, track ld, reviewer finding R1, IV-495) — the INV-01 item of a value-only price-revision
/// debit note.</b> A value-only line (no Quantity, no Rate; help.tallysolutions.com/increase-in-sale-value/: "Do not
/// specify Quantity and Rate.") stores quantity 0 with the amount in its Rate field (IV-489). Before the fix the e-Invoice
/// writer declared it as <c>"Qty": 0</c> beside <c>UnitPrice</c> = <c>TotAmt</c> = the amount, so the schema's own
/// identity "Gross Amount of Item = Quantity X Selling Unit Price" was computable and FALSE by the whole line value —
/// the exact false declaration <see cref="EInvoiceJson"/> already refuses to make for a ledger leg (its remarks: "An
/// absent optional field is merely incomplete; a zero is a false declaration."). The line now follows that same rule:
/// <c>Qty</c>/<c>Unit</c> omitted, <c>UnitPrice</c> = <c>TotAmt</c> = <c>AssAmt</c> = the amount, and the money is
/// unchanged. The control keys the same note as one unit of goods and still declares <c>Qty</c> 1.
///
/// <para>Odd to the paisa: ₹50,317.63 @ 18% IGST = ₹9,057.17, a ₹59,374.80 note.</para>
/// </summary>
public sealed class ValueOnlyDebitNoteInv01Tests
{
    private static readonly DateOnly FyStart = new(2025, 4, 1);
    private static readonly DateOnly NoteDate = new(2025, 5, 7);
    private const decimal Taxable = 50_317.63m;
    private const decimal Igst = 9_057.17m;

    private static Domain.Ledger Add(Company c, string name, string group, bool dr)
    {
        var l = new Domain.Ledger(Guid.NewGuid(), name, c.FindGroupByName(group)!.Id, Money.Zero, dr);
        c.AddLedger(l);
        return l;
    }

    private static (Company C, Voucher Note) Build(decimal quantity)
    {
        var c = CompanyFactory.CreateSeeded("Value Only INV-01 Co", FyStart);
        new GstService(c).EnableGst(new GstConfig
        {
            HomeStateCode = "27", Gstin = "27AAPFU0939F1ZV", RegistrationType = GstRegistrationType.Regular,
            ApplicableFrom = FyStart, Periodicity = GstReturnPeriodicity.Monthly,
            EInvoicingEnabled = true, EInvoiceApplicableFrom = FyStart,
        });
        var inv = new InventoryService(c);
        var widget = inv.CreateStockItem(
            "Widget", inv.CreateStockGroup("Goods").Id, inv.CreateSimpleUnit("Nos", "Numbers", unitQuantityCode: "NOS").Id);
        widget.Gst = new StockItemGstDetails { HsnSac = "847130", Taxability = GstTaxability.Taxable, RateBasisPoints = 1800 };
        inv.AddOpeningBalance(widget.Id, c.MainLocation!.Id, 10m, Money.FromRupees(100m));
        var sales = Add(c, "Sales", "Sales Accounts", false);
        var party = Add(c, "Gujarat Buyer", "Sundry Debtors", true);
        party.PartyGst = new PartyGstDetails
        { RegistrationType = GstRegistrationType.Regular, Gstin = "24AAACR5055K1Z5", StateCode = "24" };

        // The engine's own Output IGST leg (Duties & Taxes), so the note's Sales credit alone backs the item line.
        var tax = new GstService(c).ComputeInvoiceTax(
            new[] { new GstService.TaxableLine(new Money(Taxable), 1800) }, interState: true, GstTaxDirection.Output);
        Assert.Equal(Igst, tax.TotalTax.Amount);
        var lines = new List<EntryLine>
        {
            new(party.Id, new Money(Taxable + Igst), DrCr.Debit),
            new(sales.Id, new Money(Taxable), DrCr.Credit),
        };
        lines.AddRange(tax.TaxLines);
        var note = new LedgerService(c).Post(new Voucher(Guid.NewGuid(),
            c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.DebitNote).Id, NoteDate,
            lines,
            partyId: party.Id,
            inventoryLines: new[]
            {
                new VoucherInventoryLine(widget.Id, c.MainLocation!.Id, quantity,
                    new Money(quantity == 0m ? Taxable : Taxable / quantity)),
            }));
        return (c, note);
    }

    [Fact]
    public void A_value_only_debit_note_line_declares_no_quantity_and_its_unit_price_is_its_amount()
    {
        var (c, note) = Build(0m);
        Assert.True(Assert.Single(note.InventoryLines).IsValueOnly);

        using var payload = JsonDocument.Parse(EInvoiceJson.BuildInv01(c, note));
        Assert.Equal("DBN", payload.RootElement.GetProperty("DocDtls").GetProperty("Typ").GetString());
        var item = Assert.Single(payload.RootElement.GetProperty("ItemList").EnumerateArray().ToList());

        // No quantity is declared at all (absent, not 0), so no Qty x UnitPrice identity can be computed false.
        Assert.False(item.TryGetProperty("Qty", out _), "a value-only line must not declare a quantity");
        Assert.False(item.TryGetProperty("Unit", out _), "a value-only line must not declare a unit");
        Assert.Equal("847130", item.GetProperty("HsnCd").GetString());
        Assert.Equal(Taxable, item.GetProperty("UnitPrice").GetDecimal());
        Assert.Equal(Taxable, item.GetProperty("TotAmt").GetDecimal());
        Assert.Equal(Taxable, item.GetProperty("AssAmt").GetDecimal());
        Assert.Equal(Igst, item.GetProperty("IgstAmt").GetDecimal());
        Assert.Equal(Taxable, payload.RootElement.GetProperty("ValDtls").GetProperty("AssVal").GetDecimal());
    }

    /// <summary>The ledger side of the same note: Stock-in-Hand on the Balance Sheet is exactly what it is without
    /// the note (no goods moved), and the note adds nothing to the Balance Sheet's gap (it balances by itself) —
    /// measured by removing the note again from the same book.</summary>
    [Fact]
    public void A_value_only_debit_note_leaves_stock_in_hand_and_the_balance_sheet_gap_unchanged()
    {
        var (c, note) = Build(0m);
        var asOf = FyStart.AddYears(1).AddDays(-1);

        var with = Apex.Ledger.Reports.BalanceSheet.Build(c, asOf, Apex.Ledger.Reports.ClosingStockMode.InventoryDerived);
        c.RemoveVoucher(note);
        var without = Apex.Ledger.Reports.BalanceSheet.Build(c, asOf, Apex.Ledger.Reports.ClosingStockMode.InventoryDerived);

        Assert.Equal(without.Assets.Single(a => a.Name == "Stock-in-Hand").Amount,
            with.Assets.Single(a => a.Name == "Stock-in-Hand").Amount);
        Assert.Equal(without.TotalLiabilities - without.TotalAssets, with.TotalLiabilities - with.TotalAssets);
    }

    [Fact]
    public void Control_the_same_note_as_one_unit_of_goods_still_declares_its_quantity()
    {
        var (c, note) = Build(1m);
        Assert.False(Assert.Single(note.InventoryLines).IsValueOnly);

        using var payload = JsonDocument.Parse(EInvoiceJson.BuildInv01(c, note));
        var item = Assert.Single(payload.RootElement.GetProperty("ItemList").EnumerateArray().ToList());
        Assert.Equal(1m, item.GetProperty("Qty").GetDecimal());
        Assert.Equal("NOS", item.GetProperty("Unit").GetString());
        Assert.Equal(Taxable, item.GetProperty("UnitPrice").GetDecimal());
        Assert.Equal(Taxable, item.GetProperty("TotAmt").GetDecimal());
    }
}
