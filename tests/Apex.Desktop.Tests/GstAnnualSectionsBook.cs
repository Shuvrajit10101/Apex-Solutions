using System;
using System.Collections.Generic;
using System.Linq;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Services;
using DomainLedger = Apex.Ledger.Domain.Ledger;

namespace Apex.Desktop.Tests;

/// <summary>
/// Wave 17 track mc (census 6.12, T2-200 / T2-201) — the two-registration, odd-paisa book the annual computation's
/// sections are tested on. It holds one document of every kind a section row stands for, in FY 2025-26:
///
/// <para><b>Maharashtra (primary).</b> Sales: 10-Apr B2B local, 3 Widget Std @ 333.33 (18%) + 7 Widget Lite @ 111.11 (12%);
/// 20-Apr B2B to Surat, 2 Std @ 456.78; 05-May B2B local, 1 Std @ 1,000.01 + 5 Milk (exempt) @ 54.32; 08-May B2C
/// consulting 1,234.57 @ 18%; 07-Jun export of consulting 2,222.23 with IGST; 09-Jun export of 2 Std @ 500.05 without tax;
/// 03-Jul nil-rated 345.67; 04-Jul non-GST 456.79; 01-Sep 3 Odd Part (no HSN) @ 107.03 @ 18%. Notes: 03-Jun credit note
/// linked to the 20-Apr sale, 1 Std; 12-Jun unlinked credit note, 2 Lite; 02-Aug debit note linked to the 20-Apr sale,
/// 1 Std @ 100.03; 09-Aug unlinked credit note, 1 Milk. Inward: 25-Apr purchase 10 Std @ 250.05; 02-Jul purchase return
/// 1 Std; 04-Aug legal fees 10,000.01 on reverse charge; 10-Sep ISD credit. Reversals: Rule 37 (and its reclaim), 42, 43,
/// 17(5) with cess, ineligible, credit note. Not on the return: a sale through a ledger with no GST details, a journal on
/// the Output CGST ledger with no GST details, a cancelled sale, an optional sale, a payment, a delivery note.</para>
///
/// <para><b>Gujarat (branch).</b> 24-Apr B2B local consulting 4,567.89 @ 18%; 02-Jun B2C consulting 567.81 @ 18%; 12-May
/// purchase of consulting 1,111.11 @ 18%; 30-Sep a Rule 42 reversal.</para>
/// </summary>
internal static class GstAnnualSectionsBook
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

    /// <summary>Fills a seeded company whose financial year starts on <see cref="FyFrom"/>; returns the branch's id.
    /// <paramref name="withBranch"/> false leaves the Gujarat registration and its documents out.</summary>
    public static Guid Fill(Company c, bool withBranch = true)
    {
        var gst = new GstService(c);
        gst.EnableGst(new GstConfig
        {
            HomeStateCode = Maharashtra, Gstin = GstinFor(Maharashtra, "AAPFU0939F"),
            RegistrationType = GstRegistrationType.Regular, ApplicableFrom = FyFrom, Periodicity = GstReturnPeriodicity.Monthly,
        });
        gst.SeedAdvancedGst();
        var branch = new GstRegistration(Guid.NewGuid(), "Gujarat Registration", Gujarat,
            GstinFor(Gujarat, "AABCC1206D"), GstRegistrationType.Regular, FyFrom);
        if (withBranch) c.Gst!.AddRegistration(branch);
        c.Gst!.EnsureValid();

        var inv = new InventoryService(c);
        var goods = inv.CreateStockGroup("Goods");
        var nos = inv.CreateSimpleUnit("Nos", "Numbers", unitQuantityCode: "NOS");
        StockItem Item(string name, string? hsn, GstTaxability taxability, int? rate)
        {
            var item = inv.CreateStockItem(name, goods.Id, nos.Id);
            item.Gst = new StockItemGstDetails
            { HsnSac = hsn, Taxability = taxability, RateBasisPoints = rate, SupplyType = GstSupplyType.Goods };
            inv.AddOpeningBalance(item.Id, c.MainLocation!.Id, 100m, Money.FromRupees(5_000m));
            return item;
        }
        var std = Item("Widget Std", "847130", GstTaxability.Taxable, 1800);
        var lite = Item("Widget Lite", "847130", GstTaxability.Taxable, 1200);
        var milk = Item("Milk", "0401", GstTaxability.Exempt, null);
        var odd = Item("Odd Part", null, GstTaxability.Taxable, 1800);

        DomainLedger Add(string name, string group, bool dr)
        {
            var l = new DomainLedger(Guid.NewGuid(), name, c.FindGroupByName(group)!.Id, Money.Zero, dr);
            c.AddLedger(l);
            return l;
        }
        DomainLedger Service(string name, string group, bool dr, string sac, GstTaxability taxability, int? rate)
        {
            var l = Add(name, group, dr);
            l.SalesPurchaseGst = new StockItemGstDetails
            { HsnSac = sac, Taxability = taxability, RateBasisPoints = rate, SupplyType = GstSupplyType.Services };
            return l;
        }
        DomainLedger Party(string name, bool debtor, string? state, string? pan)
        {
            var l = Add(name, debtor ? "Sundry Debtors" : "Sundry Creditors", debtor);
            if (state is not null)
                l.PartyGst = new PartyGstDetails
                {
                    RegistrationType = pan is null ? GstRegistrationType.Unregistered : GstRegistrationType.Regular,
                    Gstin = pan is null ? null : GstinFor(state, pan), StateCode = state,
                };
            return l;
        }

        var sales = Add("Goods Sales", "Sales Accounts", false);
        var plainSales = Add("Scrap Sales", "Sales Accounts", false);
        var consulting = Service("Consulting", "Sales Accounts", false, "998313", GstTaxability.Taxable, 1800);
        var nil = Service("Nil Rated Services", "Sales Accounts", false, "999112", GstTaxability.NilRated, null);
        var nonGst = Service("Non GST Services", "Sales Accounts", false, "999299", GstTaxability.NonGst, null);
        var purchases = Add("Goods Purchases", "Purchase Accounts", true);
        var boughtConsulting = Service("Consulting Bought", "Purchase Accounts", true, "998314", GstTaxability.Taxable, 1800);
        var pune = Party("Pune Buyer", true, Maharashtra, "AAACR5055K");
        var surat = Party("Surat Buyer", true, Gujarat, "AAACC1206D");
        var walkIn = Party("Walk In", true, null, null);
        var dubai = Party("Dubai Buyer", true, "96", null);
        var vendor = Party("Nashik Vendor", false, Maharashtra, "AAECS1206D");
        var suratVendor = Party("Surat Vendor", false, Gujarat, "AADCS1206D");
        var bank = Add("Bank", "Bank Accounts", true);
        var rent = Add("Rent", "Indirect Expenses", true);

        var ledgers = new LedgerService(c);
        Guid TypeOf(VoucherBaseType b) => c.VoucherTypes.First(t => t.BaseType == b).Id;
        var number = 0;

        Voucher Doc(VoucherBaseType type, DomainLedger party, DomainLedger value, DateOnly date, bool inter,
            (StockItem? Item, decimal Qty, decimal Rate, int Bp)[] lines, Guid? id = null, Guid? reg = null,
            bool outwardDebitNote = false, bool optional = false)
        {
            var outward = type is VoucherBaseType.Sales or VoucherBaseType.CreditNote || outwardDebitNote;
            var reverse = type == VoucherBaseType.CreditNote || (type == VoucherBaseType.DebitNote && !outwardDebitNote);
            var taxed = lines.Where(l => l.Bp > 0).Select(l => new GstService.TaxableLine(new Money(l.Qty * l.Rate), l.Bp)).ToArray();
            var total = lines.Sum(l => l.Qty * l.Rate);
            var entry = new List<EntryLine>();
            var tax = 0m;
            if (taxed.Length > 0)
            {
                var t = gst.ComputeInvoiceTax(taxed, inter, outward ? GstTaxDirection.Output : GstTaxDirection.Input, reverseSides: reverse);
                entry.AddRange(t.TaxLines);
                tax = t.TotalTax.Amount;
            }
            var partyDebit = outward ? !reverse : reverse;
            entry.Insert(0, new EntryLine(value.Id, new Money(total), partyDebit ? DrCr.Credit : DrCr.Debit));
            entry.Insert(0, new EntryLine(party.Id, new Money(total + tax), partyDebit ? DrCr.Debit : DrCr.Credit));
            var v = new Voucher(id ?? Guid.NewGuid(), TypeOf(type), date, entry, number: ++number, partyId: party.Id, optional: optional,
                inventoryLines: lines.Where(l => l.Item is not null)
                    .Select(l => new VoucherInventoryLine(l.Item!.Id, c.MainLocation!.Id, l.Qty, new Money(l.Rate))).ToArray());
            if (reg is { } r) v.GstRegistrationId = r;
            return ledgers.Post(v);
        }
        void Link(Guid note, CdnType kind, Voucher original) => c.AddCreditDebitNoteLink(new GstCreditDebitNoteLink(
            Guid.NewGuid(), note, kind, original.Id, "2", original.Date, kind == CdnType.Credit ? "01 Sales return" : "03 Revision"));

        const VoucherBaseType sale = VoucherBaseType.Sales;
        Doc(sale, pune, sales, new(2025, 4, 10), false, [(std, 3m, 333.33m, 1800), (lite, 7m, 111.11m, 1200)]);
        var interState = Doc(sale, surat, sales, new(2025, 4, 20), true, [(std, 2m, 456.78m, 1800)]);
        Doc(sale, pune, sales, new(2025, 5, 5), false, [(std, 1m, 1_000.01m, 1800), (milk, 5m, 54.32m, 0)]);
        Doc(sale, walkIn, consulting, new(2025, 5, 8), false, [(null, 1m, 1_234.57m, 1800)]);
        Doc(sale, dubai, consulting, new(2025, 6, 7), true, [(null, 1m, 2_222.23m, 1800)]);
        Doc(sale, dubai, sales, new(2025, 6, 9), true, [(std, 2m, 500.05m, 0)]);
        Doc(sale, pune, nil, new(2025, 7, 3), false, [(null, 1m, 345.67m, 0)]);
        Doc(sale, pune, nonGst, new(2025, 7, 4), false, [(null, 1m, 456.79m, 0)]);
        Doc(sale, pune, sales, new(2025, 9, 1), false, [(odd, 3m, 107.03m, 1800)]);

        var linkedCredit = Guid.NewGuid();
        Link(linkedCredit, CdnType.Credit, interState);
        Doc(VoucherBaseType.CreditNote, surat, sales, new(2025, 6, 3), true, [(std, 1m, 456.78m, 1800)], linkedCredit);
        Doc(VoucherBaseType.CreditNote, pune, sales, new(2025, 6, 12), false, [(lite, 2m, 111.11m, 1200)]);
        var linkedDebit = Guid.NewGuid();
        Link(linkedDebit, CdnType.Debit, interState);
        Doc(VoucherBaseType.DebitNote, surat, sales, new(2025, 8, 2), true, [(std, 1m, 100.03m, 1800)], linkedDebit, outwardDebitNote: true);
        Doc(VoucherBaseType.CreditNote, pune, sales, new(2025, 8, 9), false, [(milk, 1m, 54.32m, 0)]);

        var purchase = Doc(VoucherBaseType.Purchase, vendor, purchases, new(2025, 4, 25), false, [(std, 10m, 250.05m, 1800)]);
        Doc(VoucherBaseType.DebitNote, vendor, purchases, new(2025, 7, 2), false, [(std, 1m, 250.05m, 1800)]);
        var legal = Service("Legal Fees", "Indirect Expenses", true, "998211", GstTaxability.Taxable, 1800);
        legal.SalesPurchaseGst!.ReverseChargeApplicable = true;
        legal.SalesPurchaseGst.RcmCategoryId = c.Gst!.RcmCategories.First(x => x.SupplyNature == "Legal").Id;
        var advocate = Party("Advocate", false, Maharashtra, "AAHCS1206D");
        var rcm = new RcmService(c).BuildReverseCharge(Money.FromRupees(10_000.01m), null, legal, advocate.PartyGst,
            new DateOnly(2025, 8, 4), RcmService.SupplyKind.Domestic);
        ledgers.Post(new Voucher(Guid.NewGuid(), TypeOf(VoucherBaseType.Purchase), new DateOnly(2025, 8, 4),
            new List<EntryLine>
            {
                new(legal.Id, Money.FromRupees(10_000.01m), DrCr.Debit), new(advocate.Id, Money.FromRupees(10_000.01m), DrCr.Credit),
            }.Concat(rcm.Lines), number: ++number, partyId: advocate.Id));
        var headOffice = Add("Head Office Account", "Indirect Expenses", true);
        new GstIsdCreditService(c).Post("ISD/1", new DateOnly(2025, 9, 8),
            new GstIsdCreditService.IsdCreditAmount(150_001L, 150_001L, 0L, 5_005L), headOffice.Id, new DateOnly(2025, 9, 10), null);

        var reversals = new GstReversalService(c);
        GstReversalService.ReversalAmount Paisa(long cgst, long sgst, long igst = 0, long cess = 0) => new(cgst, sgst, igst, cess);
        var rule37 = reversals.PostRule37(purchase.Id, "2025-11", new DateOnly(2025, 11, 5), Paisa(1_234, 1_233));
        reversals.Reclaim(rule37.Id, "2025-12", new DateOnly(2025, 12, 5), Paisa(1_001, 1_000));
        reversals.PostReversal(ItcReversalRule.Rule42, "2025-09", Paisa(10_101, 10_102), new DateOnly(2025, 9, 30));
        reversals.PostReversal(ItcReversalRule.Rule43, "2025-09", Paisa(333, 334), new DateOnly(2025, 9, 30));
        reversals.PostReversal(ItcReversalRule.Section17_5, "2025-10", Paisa(0, 0, 4_567, 111), new DateOnly(2025, 10, 31));
        reversals.PostReversal(ItcReversalRule.Ineligible, "2025-10", Paisa(707, 707), new DateOnly(2025, 10, 31));
        reversals.PostReversal(ItcReversalRule.CreditNote, "2025-10", Paisa(0, 0, 808), new DateOnly(2025, 10, 31));

        // ---- vouchers the return does not read
        Doc(sale, walkIn, plainSales, new(2025, 9, 2), false, [(null, 1m, 777.07m, 0)]);
        var outputCgst = c.Ledgers.First(l => l.GstClassification is
            { Direction: GstTaxDirection.Output, TaxHead: GstTaxHead.Central, IsReverseCharge: false });
        ledgers.Post(new Voucher(Guid.NewGuid(), TypeOf(VoucherBaseType.Journal), new DateOnly(2025, 9, 3),
            new[] { new EntryLine(rent.Id, new Money(11.11m), DrCr.Debit), new EntryLine(outputCgst.Id, new Money(11.11m), DrCr.Credit) },
            number: ++number));
        ledgers.Cancel(Doc(sale, pune, consulting, new(2025, 9, 4), false, [(null, 1m, 999.99m, 1800)]).Id);
        Doc(sale, pune, consulting, new(2025, 9, 5), false, [(null, 1m, 888.88m, 1800)], optional: true);
        ledgers.Post(new Voucher(Guid.NewGuid(), TypeOf(VoucherBaseType.Payment), new DateOnly(2025, 9, 6),
            new[] { new EntryLine(rent.Id, new Money(5_000.05m), DrCr.Debit), new EntryLine(bank.Id, new Money(5_000.05m), DrCr.Credit) },
            number: ++number));
        new InventoryPostingService(c).Post(new InventoryVoucher(Guid.NewGuid(), TypeOf(VoucherBaseType.DeliveryNote),
            new DateOnly(2025, 9, 7), new[] { new InventoryAllocation(std.Id, c.MainLocation!.Id, 1m, StockDirection.Outward) },
            partyId: pune.Id));

        // ---- the branch
        if (!withBranch) return Guid.Empty;
        Doc(sale, surat, consulting, new(2025, 4, 24), false, [(null, 1m, 4_567.89m, 1800)], reg: branch.Id);
        Doc(sale, walkIn, consulting, new(2025, 6, 2), false, [(null, 1m, 567.81m, 1800)], reg: branch.Id);
        Doc(VoucherBaseType.Purchase, suratVendor, boughtConsulting, new(2025, 5, 12), false, [(null, 1m, 1_111.11m, 1800)], reg: branch.Id);
        reversals.PostReversal(ItcReversalRule.Rule42, "2025-09", Paisa(5_555, 5_556), new DateOnly(2025, 9, 30), registrationId: branch.Id);
        return branch.Id;
    }
}
