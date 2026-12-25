using System;
using System.Collections.Generic;
using System.Linq;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Services;
using DomainLedger = Apex.Ledger.Domain.Ledger;

namespace Apex.Desktop.Tests;

/// <summary>
/// Wave 20 track qc (T2-237) — an odd-paisa FY 2025-26 book for a Maharashtra dealer whose GSTR-3B 3.1(a) carries advances
/// received, adjusted and refunded. Net output tax per month (CGST / SGST / IGST), advances included:
/// <list type="bullet">
///   <item>Apr: advance A 10,000.01 @ 18% = <b>900.00 / 900.00</b>; purchase 5,000.05 = ITC 450.01 / 450.00.</item>
///   <item>May: purchase 30,000.05 = ITC 2,700.01 / 2,700.00.</item>
///   <item>Jun: sale 12,345.67 = 1,111.11 / 1,111.11, less A adjusted = <b>211.11 / 211.11</b>.</item>
///   <item>Jul: advance B 5,555.55 inter = <b>IGST 1,000.00</b>.</item>
///   <item>Aug: advance C 1,111.11 @ 12% = <b>66.67 / 66.66</b>. Sep: C refunded = <b>−66.67 / −66.66</b>.</item>
///   <item>Oct: sale 1,001.01 = <b>90.09 / 90.09</b>.</item>
///   <item>Dec: sale 2,000.05 = <b>180.01 / 180.00</b>, and B refunded = <b>IGST −1,000.00</b>.</item>
///   <item>Jan: inter sale 7,777.77 = <b>IGST 1,400.00</b>.</item>
///   <item>Feb: advance D 3,333.33 = <b>300.00 / 300.00</b>. Mar: D refunded = <b>−300.00 / −300.00</b>.</item>
/// </list>
/// With <c>withAdvances: false</c> the same sales and purchases stand alone.
/// </summary>
internal static class AdvanceSetOffBook
{
    public static readonly DateOnly FyFrom = new(2025, 4, 1);
    public static readonly DateOnly FyTo = new(2026, 3, 31);

    public static void Fill(Company c, bool withAdvances = true, GstReturnPeriodicity periodicity = GstReturnPeriodicity.Monthly)
    {
        var gst = new GstService(c);
        gst.EnableGst(new GstConfig
        {
            HomeStateCode = "27", Gstin = Gstr9AdvanceRcmBook.GstinFor("27", "AAPFU0939F"),
            RegistrationType = GstRegistrationType.Regular, ApplicableFrom = FyFrom, Periodicity = periodicity,
        });

        DomainLedger Add(string name, string group, bool dr)
        {
            var l = new DomainLedger(Guid.NewGuid(), name, c.FindGroupByName(group)!.Id, Money.Zero, dr);
            c.AddLedger(l);
            return l;
        }
        DomainLedger Party(string name, string group, string state, string pan)
        {
            var l = Add(name, group, group == "Sundry Debtors");
            l.PartyGst = new PartyGstDetails
            { RegistrationType = GstRegistrationType.Regular, Gstin = Gstr9AdvanceRcmBook.GstinFor(state, pan), StateCode = state };
            return l;
        }
        DomainLedger Service(string name, string group, bool dr)
        {
            var l = Add(name, group, dr);
            l.SalesPurchaseGst = new StockItemGstDetails
            { HsnSac = "998313", Taxability = GstTaxability.Taxable, RateBasisPoints = 1800, SupplyType = GstSupplyType.Services };
            return l;
        }

        var consulting = Service("Consulting", "Sales Accounts", false);
        var hired = Service("Hired Services", "Purchase Accounts", true);
        var pune = Party("Pune Buyer", "Sundry Debtors", "27", "AAACR5055K");
        var surat = Party("Surat Buyer", "Sundry Debtors", "24", "AAACC1206D");
        var vendor = Party("Pune Vendor", "Sundry Creditors", "27", "AAACV1206D");
        var bank = Add("HDFC Bank", "Bank Accounts", true);

        var ledgers = new LedgerService(c);
        var advances = new AdvanceReceiptService(c);
        var number = 0;
        Voucher Post(VoucherBaseType type, DateOnly date, IEnumerable<EntryLine> lines, Guid? party = null, Guid? id = null) =>
            ledgers.Post(new Voucher(id ?? Guid.NewGuid(), c.VoucherTypes.First(t => t.BaseType == type).Id, date,
                lines.ToList(), number: ++number, partyId: party));

        Voucher Sale(DateOnly date, DomainLedger to, decimal value, bool inter)
        {
            var tax = gst.ComputeInvoiceTax([new GstService.TaxableLine(new Money(value), 1800)], inter, GstTaxDirection.Output);
            return Post(VoucherBaseType.Sales, date, new List<EntryLine>
            {
                new(to.Id, new Money(value + tax.TotalTax.Amount), DrCr.Debit), new(consulting.Id, new Money(value), DrCr.Credit),
            }.Concat(tax.TaxLines), to.Id);
        }
        void Purchase(DateOnly date, decimal value)
        {
            var tax = gst.ComputeInvoiceTax([new GstService.TaxableLine(new Money(value), 1800)], false, GstTaxDirection.Input);
            Post(VoucherBaseType.Purchase, date, new List<EntryLine>
            {
                new(hired.Id, new Money(value), DrCr.Debit), new(vendor.Id, new Money(value + tax.TotalTax.Amount), DrCr.Credit),
            }.Concat(tax.TaxLines), vendor.Id);
        }
        Guid Advance(DateOnly date, DomainLedger from, decimal net, int bp, bool inter)
        {
            var id = Guid.NewGuid();
            var posting = advances.BuildAdvanceReceipt(id, true, new Money(net), bp, inter, from.PartyGst!.StateCode);
            var gross = new Money(net + posting.AdvanceTax.Amount);
            Post(VoucherBaseType.Receipt, date, new List<EntryLine>
            { new(bank.Id, gross, DrCr.Debit), new(from.Id, gross, DrCr.Credit) }.Concat(posting.TaxLines), from.Id, id);
            return posting.Receipt.Id;
        }
        void Refund(DateOnly date, DomainLedger to, Guid advanceId)
        {
            var a = c.FindAdvanceReceipt(advanceId)!;
            var id = Guid.NewGuid();
            var gross = new Money(a.AdvanceAmount.Amount + a.AdvanceTax.Amount);
            Post(VoucherBaseType.Payment, date, new List<EntryLine>
            { new(to.Id, gross, DrCr.Debit), new(bank.Id, gross, DrCr.Credit) }.Concat(advances.Refund(a, id)), to.Id, id);
        }

        Purchase(new DateOnly(2025, 4, 3), 5_000.05m);
        var advA = withAdvances ? Advance(new DateOnly(2025, 4, 15), pune, 10_000.01m, 1800, false) : default;
        Purchase(new DateOnly(2025, 5, 2), 30_000.05m);
        var june = Sale(new DateOnly(2025, 6, 10), pune, 12_345.67m, false);
        if (withAdvances)
        {
            Post(VoucherBaseType.Journal, new DateOnly(2025, 6, 10),
                advances.AdjustAgainstInvoice(c.FindAdvanceReceipt(advA)!, june.Id));
            var advB = Advance(new DateOnly(2025, 7, 7), surat, 5_555.55m, 1800, true);
            var advC = Advance(new DateOnly(2025, 8, 8), pune, 1_111.11m, 1200, false);
            Refund(new DateOnly(2025, 9, 9), pune, advC);
            Refund(new DateOnly(2025, 12, 12), surat, advB);
            var advD = Advance(new DateOnly(2026, 2, 5), pune, 3_333.33m, 1800, false);
            Refund(new DateOnly(2026, 3, 6), pune, advD);
        }
        Sale(new DateOnly(2025, 10, 20), pune, 1_001.01m, false);
        Sale(new DateOnly(2025, 12, 20), pune, 2_000.05m, false);
        Sale(new DateOnly(2026, 1, 15), surat, 7_777.77m, true);
    }
}
