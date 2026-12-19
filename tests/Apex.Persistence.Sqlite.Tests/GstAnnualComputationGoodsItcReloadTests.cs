using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Reports;
using Apex.Ledger.Services;
using Apex.Persistence.Sqlite;
using Xunit;
using Domain = Apex.Ledger.Domain;

namespace Apex.Persistence.Sqlite.Tests;

/// <summary>
/// Wave 16 track la, REVIEWER's test (census 6.12 O1 / O4, IV-459 / IV-460). The branch's own books are services-only and
/// hold no purchase return, no reverse-charge purchase and no ISD receipt, so the GOODS arm of the per-rate HSN key
/// (<c>Gstr1.AddHsnRow</c>) and three of the voucher-register readers (4G, and Table 6's purchase-return sign, RCM and
/// ISD legs) were claimed in IV-459 but reddened by no test. This book holds each of them.
///
/// <para>The book (odd paisa, Maharashtra, monthly, every figure read off the book saved and re-loaded through a fresh
/// <see cref="SqliteCompanyStore"/>): HSN 847130 Widget Std @ 18% and Widget Lite @ 12%, Milk HSN 0401 exempt.
/// 10-Apr intra sale, ONE invoice at two rates: 3 Std @ 333.33 (999.99, CGST 90.00) + 7 Lite @ 111.11 (777.77, CGST
/// 46.67 / SGST 46.66). 20-Apr inter-state sale 2 Std @ 456.78 (913.56, IGST 164.44). 05-May mixed sale 1 Std @ 1,000.01
/// (CGST 90.00) + 5 Milk @ 54.32 (271.60 exempt). 03-Jun credit note §34-LINKED to the 20-Apr sale, 1 Std @ 456.78
/// (IGST 82.22). 12-Jun UNLINKED credit note 2 Lite @ 111.11 (222.22, CGST 13.34 / SGST 13.33). 25-Apr purchase 10 Std
/// @ 250.05 (2,500.50, CGST 225.05 / SGST 225.04). 02-Jul purchase return (debit note) 1 Std @ 250.05 (CGST 22.51 /
/// SGST 22.50). 04-Aug reverse-charge legal fees SAC 998211 10,000.01 @ 18% (CGST 900.00 / SGST 900.00 both legs).
/// 10-Sep ISD receipt CGST 1,500.01 / SGST 1,500.01 / cess 50.05.</para>
/// </summary>
public sealed class GstAnnualComputationGoodsItcReloadTests
{
    private static readonly DateOnly FyFrom = new(2025, 4, 1);
    private static readonly DateOnly FyTo = new(2026, 3, 31);

    /// <summary>Every section foots month by month and voucher by voucher, nothing unattributed, and the 4G and Table-6
    /// registers carry the purchase return NEGATIVE, the RCM purchase and the ISD receipt at their hand-computed figures.</summary>
    [Fact]
    public void Goods_book_with_purchase_return_rcm_and_isd_foots_every_register_to_gstr9()
    {
        var c = Reload(Book());
        var ret = Gstr9.Build(c, FyFrom, FyTo);
        Assert.Equal("3012.33|82.22|213.33|213.33", $"{F(ret.Table4TaxableValue)}|{F(ret.Table4Igst)}|{F(ret.Table4Cgst)}|{F(ret.Table4Sgst)}");
        Assert.Equal("900.00|900.00", $"{F(ret.Table4RcmCgst)}|{F(ret.Table4RcmSgst)}");
        Assert.Equal(271.60m, ret.Table5ExemptNilNonGst.Amount);
        // 225.05 − 22.51 + 900.00 + 1,500.01 = 2,602.55; cess is the ISD receipt's 50.05.
        Assert.Equal("2602.55|2602.55|50.05", $"{F(ret.Table6Cgst)}|{F(ret.Table6Sgst)}|{F(ret.Table6Cess)}");

        foreach (var section in Enum.GetValues<GstAnnualSection>())
        {
            var annual = GstAnnualComputation.AnnualFigures(ret, section);
            var months = GstAnnualComputation.MonthlySummary(c, FyFrom, null, section);
            Assert.Equal(annual, months.Aggregate(GstAnnualFigures.Zero, (s, m) => s.Plus(m.Figures)));
            var registers = GstAnnualFigures.Zero;
            foreach (var m in months)
            {
                var register = GstAnnualComputation.Register(c, m.From, m.To, null, section);
                Assert.True(register.Unattributed.IsZero, $"{section} {m.From}: unattributed {register.Unattributed}");
                registers = register.Rows.Aggregate(registers, (s, r) => s.Plus(r.Figures));
            }
            Assert.Equal(annual, registers);
        }

        string Row(GstAnnualSection s, int year, int month) => string.Join(" ; ",
            GstAnnualComputation.Register(c, new DateOnly(year, month, 1), new DateOnly(year, month, 1).AddMonths(1).AddDays(-1), null, s)
                .Rows.Select(r => $"{r.VoucherType}:{F(r.Figures.Cgst)}/{F(r.Figures.Sgst)}/{F(r.Figures.Cess)}"));
        Assert.Equal("Debit Note:-22.51/-22.50/0.00", Row(GstAnnualSection.ItcAvailed, 2025, 7));
        Assert.Equal("Purchase:900.00/900.00/0.00", Row(GstAnnualSection.ItcAvailed, 2025, 8));
        Assert.Equal("Purchase:900.00/900.00/0.00", Row(GstAnnualSection.InwardReverseCharge, 2025, 8));
        Assert.Equal("GST Stat Adjustment:1500.01/1500.01/50.05", Row(GstAnnualSection.ItcAvailed, 2025, 9));
    }

    /// <summary>O4 on GOODS: HSN 847130 is two rows (12% and 18%, one of them split off a two-rate invoice), their money
    /// and quantity sum to the Table-17 row, and each rate row's vouchers sum to it with the notes negative. Inward
    /// likewise against Table 18, the purchase return netting its rate row.</summary>
    [Fact]
    public void Goods_hsn_rows_split_by_rate_and_foot_to_tables_17_and_18()
    {
        var c = Reload(Book());
        var ret = Gstr9.Build(c, FyFrom, FyTo);

        var outward = GstAnnualComputation.HsnSummary(c, FyFrom, FyTo, null, inward: false);
        Assert.Equal(
            new[] { "0401@0=271.60/0.00/0.00 q5", "847130@1200=555.55/0.00/33.33 q5", "847130@1800=2456.78/82.22/180.00 q5" },
            outward.Select(r => $"{r.HsnSac}@{r.RateBasisPoints}={F(r.Figures.Taxable)}/{F(r.Figures.Igst)}/{F(r.Figures.Cgst)} q{Q(r.Quantity)}").ToArray());

        var inward = GstAnnualComputation.HsnSummary(c, FyFrom, FyTo, null, inward: true);
        Assert.Equal(
            new[] { "847130@1800=2250.45/202.54 q9", "998211@1800=10000.01/900.00 q0" },
            inward.Select(r => $"{r.HsnSac}@{r.RateBasisPoints}={F(r.Figures.Taxable)}/{F(r.Figures.Cgst)} q{Q(r.Quantity)}").ToArray());

        foreach (var (rows, table, isInward) in new[] { (outward, ret.Table17Hsn, false), (inward, ret.Table18InwardHsn, true) })
        {
            Assert.Equal(table.Count, rows.Select(r => r.HsnSac).Distinct().Count());
            foreach (var h in table)
            {
                var byRate = rows.Where(r => r.HsnSac == h.HsnSac).ToList();
                Assert.Equal(new GstAnnualFigures(h.TaxableValue, h.Igst, h.Cgst, h.Sgst, h.Cess),
                    byRate.Aggregate(GstAnnualFigures.Zero, (s, r) => s.Plus(r.Figures)));
                Assert.Equal(h.Quantity, byRate.Sum(r => r.Quantity));
            }
            foreach (var r in rows)
                Assert.Equal(r.Figures, GstAnnualComputation.HsnTransactions(c, FyFrom, FyTo, null, isInward, r.HsnSac, r.RateBasisPoints)
                    .Aggregate(GstAnnualFigures.Zero, (s, t) => s.Plus(t.Figures)));
            Assert.Equal(rows.Aggregate(GstAnnualFigures.Zero, (s, r) => s.Plus(r.Figures)),
                GstAnnualComputation.HsnPeriods(c, FyFrom, null, isInward).Aggregate(GstAnnualFigures.Zero, (s, m) => s.Plus(m.Figures)));
        }

        Assert.Equal(new[] { "Sales 7 777.77", "Credit Note -2 -222.22" },
            GstAnnualComputation.HsnTransactions(c, FyFrom, FyTo, null, false, "847130", 1200)
                .Select(t => $"{t.VoucherType} {Q(t.Quantity)} {F(t.Figures.Taxable)}").ToArray());
        Assert.Equal(new[] { "Purchase 10 2500.50", "Debit Note -1 -250.05" },
            GstAnnualComputation.HsnTransactions(c, FyFrom, FyTo, null, true, "847130", 1800)
                .Select(t => $"{t.VoucherType} {Q(t.Quantity)} {F(t.Figures.Taxable)}").ToArray());
    }

    // ================================================================ fixture

    private static Company Book()
    {
        var c = CompanyFactory.CreateSeeded("Annual Computation Goods Co", FyFrom);
        var gst = new GstService(c);
        gst.EnableGst(new GstConfig
        {
            HomeStateCode = "27", Gstin = "27AAPFU0939F1ZV", RegistrationType = GstRegistrationType.Regular,
            ApplicableFrom = FyFrom, Periodicity = GstReturnPeriodicity.Monthly,
        });
        gst.SeedAdvancedGst();

        var inv = new InventoryService(c);
        var grp = inv.CreateStockGroup("Goods");
        var nos = inv.CreateSimpleUnit("Nos", "Numbers", unitQuantityCode: "NOS");
        var std = inv.CreateStockItem("Widget Std", grp.Id, nos.Id);
        std.Gst = new StockItemGstDetails { HsnSac = "847130", Taxability = GstTaxability.Taxable, RateBasisPoints = 1800, SupplyType = GstSupplyType.Goods };
        var lite = inv.CreateStockItem("Widget Lite", grp.Id, nos.Id);
        lite.Gst = new StockItemGstDetails { HsnSac = "847130", Taxability = GstTaxability.Taxable, RateBasisPoints = 1200, SupplyType = GstSupplyType.Goods };
        var milk = inv.CreateStockItem("Milk", grp.Id, nos.Id);
        milk.Gst = new StockItemGstDetails { HsnSac = "0401", Taxability = GstTaxability.Exempt, SupplyType = GstSupplyType.Goods };
        var loc = c.MainLocation!.Id;
        inv.AddOpeningBalance(std.Id, loc, 100m, Money.FromRupees(10_000m));
        inv.AddOpeningBalance(lite.Id, loc, 100m, Money.FromRupees(5_000m));
        inv.AddOpeningBalance(milk.Id, loc, 100m, Money.FromRupees(2_000m));

        var sales = Add(c, "Sales", "Sales Accounts", false);
        var purchases = Add(c, "Purchases", "Purchase Accounts", true);
        var pune = Add(c, "Pune Buyer", "Sundry Debtors", true);
        pune.PartyGst = new PartyGstDetails { RegistrationType = GstRegistrationType.Regular, Gstin = "27AAACR5055K1Z5", StateCode = "27" };
        var surat = Add(c, "Surat Buyer", "Sundry Debtors", true);
        surat.PartyGst = new PartyGstDetails { RegistrationType = GstRegistrationType.Regular, Gstin = "24AAACC1206D1ZM", StateCode = "24" };
        var vendor = Add(c, "Nashik Vendor", "Sundry Creditors", false);
        vendor.PartyGst = new PartyGstDetails { RegistrationType = GstRegistrationType.Regular, Gstin = "27AAECS1206D1Z1", StateCode = "27" };

        var ledgers = new LedgerService(c);
        Guid TypeOf(VoucherBaseType b) => c.VoucherTypes.First(t => t.BaseType == b).Id;
        var number = 0;

        Voucher Doc(VoucherBaseType type, Domain.Ledger party, Domain.Ledger value, bool inter, GstTaxDirection dir,
            DateOnly date, (StockItem Item, decimal Qty, decimal Rate, int Bp)[] lines, Guid? id = null)
        {
            var reverse = type is VoucherBaseType.CreditNote or VoucherBaseType.DebitNote;
            var taxable = lines.Where(l => l.Bp > 0)
                .Select(l => new GstService.TaxableLine(new Money(l.Qty * l.Rate), l.Bp)).ToArray();
            var total = lines.Sum(l => l.Qty * l.Rate);
            var entry = new List<EntryLine>();
            var tax = 0m;
            if (taxable.Length > 0)
            {
                var t = gst.ComputeInvoiceTax(taxable, inter, dir, reverseSides: reverse);
                entry.AddRange(t.TaxLines);
                tax = t.TotalTax.Amount;
            }
            // Party debited on a sale and on a purchase return; credited on a sales credit note and on a purchase.
            var partyDebit = dir == GstTaxDirection.Output ? !reverse : reverse;
            entry.Insert(0, new EntryLine(value.Id, new Money(total), partyDebit ? DrCr.Credit : DrCr.Debit));
            entry.Insert(0, new EntryLine(party.Id, new Money(total + tax), partyDebit ? DrCr.Debit : DrCr.Credit));
            return ledgers.Post(new Voucher(id ?? Guid.NewGuid(), TypeOf(type), date, entry, number: ++number,
                partyId: party.Id,
                inventoryLines: lines.Select(l => new VoucherInventoryLine(l.Item.Id, loc, l.Qty, new Money(l.Rate))).ToArray()));
        }

        Doc(VoucherBaseType.Sales, pune, sales, false, GstTaxDirection.Output, new(2025, 4, 10),
            new[] { (std, 3m, 333.33m, 1800), (lite, 7m, 111.11m, 1200) });
        var interState = Doc(VoucherBaseType.Sales, surat, sales, true, GstTaxDirection.Output, new(2025, 4, 20),
            new[] { (std, 2m, 456.78m, 1800) });
        Doc(VoucherBaseType.Sales, pune, sales, false, GstTaxDirection.Output, new(2025, 5, 5),
            new[] { (std, 1m, 1_000.01m, 1800), (milk, 5m, 54.32m, 0) });
        var linked = Guid.NewGuid();
        c.AddCreditDebitNoteLink(new GstCreditDebitNoteLink(
            Guid.NewGuid(), linked, CdnType.Credit, interState.Id, "2", interState.Date, "01 Sales return"));
        Doc(VoucherBaseType.CreditNote, surat, sales, true, GstTaxDirection.Output, new(2025, 6, 3),
            new[] { (std, 1m, 456.78m, 1800) }, linked);
        Doc(VoucherBaseType.CreditNote, pune, sales, false, GstTaxDirection.Output, new(2025, 6, 12),
            new[] { (lite, 2m, 111.11m, 1200) });
        Doc(VoucherBaseType.Purchase, vendor, purchases, false, GstTaxDirection.Input, new(2025, 4, 25),
            new[] { (std, 10m, 250.05m, 1800) });
        Doc(VoucherBaseType.DebitNote, vendor, purchases, false, GstTaxDirection.Input, new(2025, 7, 2),
            new[] { (std, 1m, 250.05m, 1800) });

        var legal = Add(c, "Legal Fees", "Indirect Expenses", true);
        legal.SalesPurchaseGst = new StockItemGstDetails
        {
            HsnSac = "998211", Taxability = GstTaxability.Taxable, RateBasisPoints = 1800, SupplyType = GstSupplyType.Services,
            ReverseChargeApplicable = true, RcmCategoryId = c.Gst!.RcmCategories.First(x => x.SupplyNature == "Legal").Id,
        };
        var advocate = Add(c, "Advocate", "Sundry Creditors", false);
        advocate.PartyGst = new PartyGstDetails { RegistrationType = GstRegistrationType.Regular, Gstin = "27AAHCS1206D1Z2", StateCode = "27" };
        var rcm = new RcmService(c).BuildReverseCharge(Money.FromRupees(10_000.01m), null, legal, advocate.PartyGst,
            new DateOnly(2025, 8, 4), RcmService.SupplyKind.Domestic);
        var rcmLines = new List<EntryLine>
        {
            new(legal.Id, Money.FromRupees(10_000.01m), DrCr.Debit),
            new(advocate.Id, Money.FromRupees(10_000.01m), DrCr.Credit),
        };
        rcmLines.AddRange(rcm.Lines);
        ledgers.Post(new Voucher(Guid.NewGuid(), TypeOf(VoucherBaseType.Purchase), new DateOnly(2025, 8, 4), rcmLines,
            number: ++number, partyId: advocate.Id));

        var headOffice = Add(c, "Head Office Account", "Indirect Expenses", true);
        new GstIsdCreditService(c).Post("ISD/1", new DateOnly(2025, 9, 8),
            new GstIsdCreditService.IsdCreditAmount(150_001L, 150_001L, 0L, 5_005L), headOffice.Id, new DateOnly(2025, 9, 10), null);
        return c;
    }

    private static Company Reload(Company original)
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"apex-gac-goods-{Guid.NewGuid():N}.db");
        try
        {
            using (var write = new SqliteCompanyStore(dbPath))
                write.Save(original);
            using var read = new SqliteCompanyStore(dbPath);
            return read.Load(original.Id)!;
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { File.Delete(dbPath); } catch (IOException) { }
        }
    }

    /// <summary>Two decimals, invariant culture — a <see cref="decimal"/> keeps its scale, so 900 and 900.00 differ.</summary>
    private static string F(Money m) => m.Amount.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

    private static string Q(decimal q) => q.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

    private static Domain.Ledger Add(Company c, string name, string groupName, bool openingIsDebit)
    {
        var l = new Domain.Ledger(Guid.NewGuid(), name, c.FindGroupByName(groupName)!.Id, Money.Zero, openingIsDebit);
        c.AddLedger(l);
        return l;
    }
}
