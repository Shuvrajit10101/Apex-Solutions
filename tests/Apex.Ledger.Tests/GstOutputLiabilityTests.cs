using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Reports;
using Apex.Ledger.Services;
using Xunit;

namespace Apex.Ledger.Tests;

/// <summary>
/// Wave 20 track qc (T2-237, IV-638) — the shapes of <see cref="GstOutputLiability"/> the reloaded set-off books do not
/// isolate: a refund as the only reducing event, an advance taxed on one routing and invoiced on the other, and reverse
/// charge beside an advance.
/// </summary>
public sealed class GstOutputLiabilityTests
{
    private static readonly DateOnly Fy = new(2025, 4, 1);

    private static Company Book()
    {
        var c = CompanyFactory.CreateSeeded("Liability Co", Fy);
        new GstService(c).EnableGst(new GstConfig
        {
            HomeStateCode = "27", Gstin = "27AAPFU0939F1ZV", RegistrationType = GstRegistrationType.Regular,
            ApplicableFrom = Fy, Periodicity = GstReturnPeriodicity.Monthly,
        });
        Add(c, "Bank", "Bank Accounts");
        Add(c, "Buyer", "Sundry Debtors");
        Add(c, "Consulting", "Sales Accounts");
        return c;
    }

    private static Domain.Ledger Add(Company c, string name, string group)
    {
        var l = new Domain.Ledger(Guid.NewGuid(), name, c.FindGroupByName(group)!.Id, Money.Zero, true);
        c.AddLedger(l);
        return l;
    }

    private static Voucher Post(Company c, VoucherBaseType type, DateOnly date, string dr, string cr, decimal amount,
        IEnumerable<EntryLine> more, Guid? id = null) =>
        new LedgerService(c).Post(new Voucher(id ?? Guid.NewGuid(), c.VoucherTypes.First(t => t.BaseType == type).Id, date,
            new List<EntryLine>
            {
                new(c.FindLedgerByName(dr)!.Id, new Money(amount), DrCr.Debit),
                new(c.FindLedgerByName(cr)!.Id, new Money(amount), DrCr.Credit),
            }.Concat(more).ToList()));

    /// <summary>10,000.01 @ 18% within the State on 15 April: 900.00 + 900.00.</summary>
    private static GstAdvanceReceipt Advance(Company c)
    {
        var id = Guid.NewGuid();
        var posting = new AdvanceReceiptService(c).BuildAdvanceReceipt(id, true, new Money(10_000.01m), 1800, false);
        Post(c, VoucherBaseType.Receipt, new DateOnly(2025, 4, 15), "Bank", "Buyer", 11_800.01m, posting.TaxLines, id);
        return posting.Receipt;
    }

    private static GstOutputLiability Month(Company c, int month) =>
        GstOutputLiability.Build(c, new DateOnly(2025, month, 1), new DateOnly(2025, month, 1).AddMonths(1).AddDays(-1));

    [Fact]
    public void A_refund_alone_is_carried_forward_until_there_is_tax_to_take_it()
    {
        var c = Book();
        var advance = Advance(c);
        var refund = Guid.NewGuid();
        Post(c, VoucherBaseType.Payment, new DateOnly(2025, 6, 9), "Buyer", "Bank", 11_800.01m,
            new AdvanceReceiptService(c).Refund(advance, refund), refund);

        Assert.Equal(new GstHeadAmounts(900m, 900m, 0m), Month(c, 4).Payable);
        Assert.Equal(new GstHeadAmounts(-900m, -900m, 0m), Month(c, 6).Filed);
        Assert.Equal(default, Month(c, 6).Payable);
        Assert.Equal(new GstHeadAmounts(900m, 900m, 0m), Month(c, 6).CarriedForward);
        Assert.Equal(new GstHeadAmounts(900m, 900m, 0m), Month(c, 8).BroughtForward);
        Assert.Equal(new GstHeadAmounts(900m, 900m, 0m), Month(c, 8).CarriedForward);
    }

    /// <summary>The advance was taxed CGST + SGST, the invoice turned out inter-State. June's IGST is payable in full: the
    /// 900.00 + 900.00 released from CGST and SGST is carried on those heads, never netted against IGST.</summary>
    [Fact]
    public void An_advance_released_on_other_heads_than_the_invoice_does_not_reduce_the_invoices_tax()
    {
        var c = Book();
        var advance = Advance(c);
        var tax = new GstService(c).ComputeInvoiceTax(
            [new GstService.TaxableLine(new Money(12_345.67m), 1800)], true, GstTaxDirection.Output);
        var invoice = new LedgerService(c).Post(new Voucher(
            Guid.NewGuid(), c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Sales).Id, new DateOnly(2025, 6, 10),
            new List<EntryLine>
            {
                new(c.FindLedgerByName("Buyer")!.Id, new Money(14_567.89m), DrCr.Debit),
                new(c.FindLedgerByName("Consulting")!.Id, new Money(12_345.67m), DrCr.Credit),
            }.Concat(tax.TaxLines).ToList()));
        new AdvanceReceiptService(c).AdjustAgainstInvoice(advance, invoice.Id);

        var june = Month(c, 6);
        Assert.Equal(new GstHeadAmounts(-900m, -900m, 2_222.22m), june.Filed);
        Assert.Equal(new GstHeadAmounts(0m, 0m, 2_222.22m), june.Payable);
        Assert.Equal(new GstHeadAmounts(900m, 900m, 0m), june.CarriedForward);
    }

    /// <summary>An export on payment of IGST is 3.1(b), not 3.1(a), and is as payable as the rest: 12,345.67 @ 18% = 2,222.22.</summary>
    [Fact]
    public void An_export_on_payment_of_igst_is_part_of_the_liability()
    {
        var c = Book();
        var buyer = c.FindLedgerByName("Buyer")!;
        buyer.PartyGst = new PartyGstDetails { RegistrationType = GstRegistrationType.Unregistered, StateCode = "96" };
        var tax = new GstService(c).ComputeInvoiceTax(
            [new GstService.TaxableLine(new Money(12_345.67m), 1800)], true, GstTaxDirection.Output);
        new LedgerService(c).Post(new Voucher(
            Guid.NewGuid(), c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Sales).Id, new DateOnly(2025, 6, 10),
            new List<EntryLine>
            {
                new(buyer.Id, new Money(14_567.89m), DrCr.Debit),
                new(c.FindLedgerByName("Consulting")!.Id, new Money(12_345.67m), DrCr.Credit),
            }.Concat(tax.TaxLines).ToList(), partyId: buyer.Id));

        var filed = Gstr3b.Build(c, new DateOnly(2025, 6, 1), new DateOnly(2025, 6, 30));
        Assert.Equal(2_222.22m, filed.ZeroRatedIgst.Amount);   // 3.1(b)
        Assert.Equal(0m, filed.Filed31aIgst.Amount);
        Assert.Equal(new GstHeadAmounts(0m, 0m, 2_222.22m), Month(c, 6).Payable);
    }

    /// <summary>Reverse charge (3.1(d)) is payable in cash and never enters this liability, which ITC may discharge.</summary>
    [Fact]
    public void Reverse_charge_is_left_out_of_the_liability()
    {
        var c = Book();
        Advance(c);
        Add(c, "Legal Fees", "Indirect Expenses");
        var gst = new GstService(c);
        GstLineTax Tag(GstTaxHead h, RcmItcScheme? scheme) =>
            new(h, 900, new Money(5_000m), isReverseCharge: true, rcmScheme: scheme);
        Post(c, VoucherBaseType.Purchase, new DateOnly(2025, 4, 20), "Legal Fees", "Buyer", 5_000m,
            new[] { GstTaxHead.Central, GstTaxHead.State }.SelectMany(h => new EntryLine[]
            {
                new(gst.EnsureRcmOutputLedger(h).Id, new Money(450m), DrCr.Credit, gst: Tag(h, null)),
                new(gst.FindTaxLedger(h, GstTaxDirection.Input)!.Id, new Money(450m), DrCr.Debit, gst: Tag(h, RcmItcScheme.OtherRcm)),
            }));

        Assert.Equal(450m, Gstr3b.Build(c, Fy, new DateOnly(2025, 4, 30)).RcmOutwardCgst.Amount);
        Assert.Equal(new GstHeadAmounts(900m, 900m, 0m), Month(c, 4).Payable);
    }
}
