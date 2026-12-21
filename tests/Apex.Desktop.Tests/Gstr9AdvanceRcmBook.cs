using System;
using System.Collections.Generic;
using System.Linq;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Services;
using DomainLedger = Apex.Ledger.Domain.Ledger;

namespace Apex.Desktop.Tests;

/// <summary>
/// Wave 18 track nd (census 6.12, T2-211) — an odd-paisa book whose FY 2025-26 holds GST on advances and outward supplies
/// on which the recipient pays reverse charge, the two things GSTR-9 Tables 4F and 5C carry.
///
/// <para><b>Maharashtra (primary).</b> Advances, each with its Rule 50 tax pair: (A) 15-Apr 10,000.01 @ 18% intra from
/// Pune, adjusted on 10-Jun against a 12,345.67 consulting invoice (release journal the same day); (B) 07-Jul 5,555.55
/// @ 18% inter, place of supply Gujarat, never adjusted; (C) 08-Aug 1,111.11 @ 12% intra, refunded 09-Sep; (G) 20-Aug a
/// goods advance of 777.77, de-taxed. Reverse charge: 10-Oct a GTA freight supply of 8,888.89 to a Surat company, and
/// 11-Nov a credit note of 1,234.56 against it. Books turnover is therefore 12,345.67 + 8,888.89 − 1,234.56 = 20,000.00.</para>
///
/// <para><b>Gujarat (branch, only when asked for).</b> 12-Jul an advance of 4,444.44 @ 18% intra, never adjusted; it must
/// appear in the branch's 4F and nowhere in the primary's.</para>
/// </summary>
internal static class Gstr9AdvanceRcmBook
{
    public const string Maharashtra = "27";
    public const string Gujarat = "24";
    public static readonly DateOnly FyFrom = new(2025, 4, 1);
    public static readonly DateOnly FyTo = new(2026, 3, 31);

    public static string GstinFor(string stateCode, string pan)
    {
        var body = stateCode + pan + "1Z";
        return body + Gstin.ComputeCheckDigit(body + "0");
    }

    /// <summary>Fills a seeded company whose books start on <see cref="FyFrom"/>; returns the branch id, or null.</summary>
    public static Guid? Fill(Company c, bool withBranch, bool withAdvances = true, bool withReverseCharge = true)
    {
        var gst = new GstService(c);
        gst.EnableGst(new GstConfig
        {
            HomeStateCode = Maharashtra, Gstin = GstinFor(Maharashtra, "AAPFU0939F"),
            RegistrationType = GstRegistrationType.Regular, ApplicableFrom = FyFrom, Periodicity = GstReturnPeriodicity.Monthly,
        });
        GstRegistration? branch = null;
        if (withBranch)
        {
            branch = new GstRegistration(Guid.NewGuid(), "Gujarat Registration", Gujarat,
                GstinFor(Gujarat, "AABCC1206D"), GstRegistrationType.Regular, FyFrom);
            c.Gst!.AddRegistration(branch);
            c.Gst!.EnsureValid();
        }

        DomainLedger Add(string name, string group, bool dr)
        {
            var l = new DomainLedger(Guid.NewGuid(), name, c.FindGroupByName(group)!.Id, Money.Zero, dr);
            c.AddLedger(l);
            return l;
        }
        DomainLedger Party(string name, string state, string pan)
        {
            var l = Add(name, "Sundry Debtors", true);
            l.PartyGst = new PartyGstDetails
            { RegistrationType = GstRegistrationType.Regular, Gstin = GstinFor(state, pan), StateCode = state };
            return l;
        }

        var consulting = Add("Consulting", "Sales Accounts", false);
        consulting.SalesPurchaseGst = new StockItemGstDetails
        { HsnSac = "998313", Taxability = GstTaxability.Taxable, RateBasisPoints = 1800, SupplyType = GstSupplyType.Services };
        var freight = Add("GTA Freight", "Sales Accounts", false);
        freight.SalesPurchaseGst = new StockItemGstDetails
        {
            HsnSac = "996511", Taxability = GstTaxability.Taxable, RateBasisPoints = 500, SupplyType = GstSupplyType.Services,
            ReverseChargeApplicable = true,
        };
        var pune = Party("Pune Buyer", Maharashtra, "AAACR5055K");
        var surat = Party("Surat Buyer", Gujarat, "AAACC1206D");
        var bank = Add("Bank", "Bank Accounts", true);

        var ledgers = new LedgerService(c);
        var advances = new AdvanceReceiptService(c);
        Guid TypeOf(VoucherBaseType b) => c.VoucherTypes.First(t => t.BaseType == b).Id;
        var number = 0;

        Voucher Post(VoucherBaseType type, DateOnly date, IEnumerable<EntryLine> lines, Guid? id = null, Guid? party = null,
            Guid? reg = null)
        {
            var v = new Voucher(id ?? Guid.NewGuid(), TypeOf(type), date, lines.ToList(), number: ++number, partyId: party);
            if (reg is { } r) v.GstRegistrationId = r;
            return ledgers.Post(v);
        }

        GstAdvanceReceipt Advance(DateOnly date, DomainLedger from, decimal net, int bp, bool inter, string? pos,
            Guid? reg = null, bool service = true)
        {
            var id = Guid.NewGuid();
            var posting = advances.BuildAdvanceReceipt(id, service, new Money(net), bp, inter, pos);
            var gross = net + posting.AdvanceTax.Amount;
            Post(VoucherBaseType.Receipt, date, new List<EntryLine>
            {
                new(bank.Id, new Money(gross), DrCr.Debit), new(from.Id, new Money(gross), DrCr.Credit),
            }.Concat(posting.TaxLines), id, from.Id, reg);
            return posting.Receipt;
        }

        if (withAdvances)
        {
            var a = Advance(new DateOnly(2025, 4, 15), pune, 10_000.01m, 1800, false, Maharashtra);
            // The invoice the advance is adjusted against: consulting 12,345.67 @ 18% intra, then the release journal.
            var tax = gst.ComputeInvoiceTax([new GstService.TaxableLine(new Money(12_345.67m), 1800)], false, GstTaxDirection.Output);
            var invoice = Post(VoucherBaseType.Sales, new DateOnly(2025, 6, 10), new List<EntryLine>
            {
                new(pune.Id, new Money(12_345.67m + tax.TotalTax.Amount), DrCr.Debit),
                new(consulting.Id, new Money(12_345.67m), DrCr.Credit),
            }.Concat(tax.TaxLines), party: pune.Id);
            Post(VoucherBaseType.Journal, new DateOnly(2025, 6, 10),
                advances.AdjustAgainstInvoice(c.FindAdvanceReceipt(a.Id)!, invoice.Id));

            Advance(new DateOnly(2025, 7, 7), surat, 5_555.55m, 1800, true, Gujarat);

            var refundable = Advance(new DateOnly(2025, 8, 8), pune, 1_111.11m, 1200, false, null);
            var refundId = Guid.NewGuid();
            var gross = 1_111.11m + refundable.AdvanceTax.Amount;
            Post(VoucherBaseType.Payment, new DateOnly(2025, 9, 9), new List<EntryLine>
            {
                new(pune.Id, new Money(gross), DrCr.Debit), new(bank.Id, new Money(gross), DrCr.Credit),
            }.Concat(advances.Refund(c.FindAdvanceReceipt(refundable.Id)!, refundId)), refundId, pune.Id);

            Advance(new DateOnly(2025, 8, 20), pune, 777.77m, 0, false, null, service: false);

            if (branch is not null)
                Advance(new DateOnly(2025, 7, 12), surat, 4_444.44m, 1800, false, Gujarat, branch.Id);
        }

        if (withReverseCharge)
        {
            Post(VoucherBaseType.Sales, new DateOnly(2025, 10, 10), new List<EntryLine>
            {
                new(surat.Id, new Money(8_888.89m), DrCr.Debit), new(freight.Id, new Money(8_888.89m), DrCr.Credit),
            }, party: surat.Id);
            Post(VoucherBaseType.CreditNote, new DateOnly(2025, 11, 11), new List<EntryLine>
            {
                new(freight.Id, new Money(1_234.56m), DrCr.Debit), new(surat.Id, new Money(1_234.56m), DrCr.Credit),
            }, party: surat.Id);
        }

        return branch?.Id;
    }
}
