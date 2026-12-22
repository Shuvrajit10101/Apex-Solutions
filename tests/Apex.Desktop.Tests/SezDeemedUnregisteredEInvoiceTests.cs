using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Io;
using Apex.Ledger.Reports;
using Apex.Ledger.Services;
using Apex.Desktop.Services;
using Xunit;
using DomainLedger = Apex.Ledger.Domain.Ledger;

namespace Apex.Desktop.Tests;

/// <summary>
/// Wave 18 nd REVIEW (census 6.12, T2-212, schema v75): the party type decides the e-invoice supply type only for a
/// REGISTERED recipient. An SEZ / deemed-export party with no GSTIN cannot be named in INV-01 <c>BuyerDtls.Gstin</c>
/// (schema-required; <c>URP</c> is for an export only), so its supply stays outside e-invoicing as it was before v75,
/// and (verifier fix, wave 18 nd verify) GSTR-9 states an Unregistered one as B2C, never 4D / 4E / 5B. Every figure is read off the book RELOADED through a fresh store.
/// </summary>
public sealed class SezDeemedUnregisteredEInvoiceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ApexSezUnreg_" + Guid.NewGuid().ToString("N"));
    private const string Name = "Sez Unregistered Co";
    private static readonly DateOnly FyFrom = new(2025, 4, 1);
    private static readonly DateOnly FyTo = new(2026, 3, 31);
    private readonly Dictionary<string, Guid> _ids = new();

    public SezDeemedUnregisteredEInvoiceTests()
    {
        var c = CompanyFactory.CreateSeeded(Name, FyFrom);
        var gst = new GstService(c);
        gst.EnableGst(new GstConfig
        {
            HomeStateCode = "27", Gstin = Gstr9AdvanceRcmBook.GstinFor("27", "AAPFU0939F"),
            RegistrationType = GstRegistrationType.Regular, ApplicableFrom = FyFrom, Periodicity = GstReturnPeriodicity.Monthly,
        });
        DomainLedger Add(string n, string g, bool dr)
        {
            var l = new DomainLedger(Guid.NewGuid(), n, c.FindGroupByName(g)!.Id, Money.Zero, dr);
            c.AddLedger(l);
            return l;
        }
        var consulting = Add("Consulting", "Sales Accounts", false);
        consulting.SalesPurchaseGst = new StockItemGstDetails
        { HsnSac = "998313", Taxability = GstTaxability.Taxable, RateBasisPoints = 1800, SupplyType = GstSupplyType.Services };
        var sez = Add("Blr Sez", "Sundry Debtors", true);
        sez.PartyGst = new PartyGstDetails
        {
            RegistrationType = GstRegistrationType.Regular, Gstin = Gstr9AdvanceRcmBook.GstinFor("29", "AAACR5055K"),
            StateCode = "29", PartyType = GstPartyType.Sez,
        };
        var unregSez = Add("Unreg Sez", "Sundry Debtors", true);
        unregSez.PartyGst = new PartyGstDetails
        { RegistrationType = GstRegistrationType.Unregistered, StateCode = "29", PartyType = GstPartyType.Sez };
        var unregDexp = Add("Unreg Dexp", "Sundry Debtors", true);
        unregDexp.PartyGst = new PartyGstDetails
        { RegistrationType = GstRegistrationType.Unregistered, StateCode = "27", PartyType = GstPartyType.DeemedExport };
        var ledgers = new LedgerService(c);
        var n = 0;
        Guid Post(string key, VoucherBaseType type, DateOnly d, DomainLedger party, decimal amt, bool inter)
        {
            var t = gst.ComputeInvoiceTax([new GstService.TaxableLine(new Money(amt), 1800)], inter, GstTaxDirection.Output,
                reverseSides: type == VoucherBaseType.CreditNote);
            var outward = type == VoucherBaseType.Sales;
            var lines = new List<EntryLine>
            {
                new(party.Id, new Money(amt + t.TotalTax.Amount), outward ? DrCr.Debit : DrCr.Credit),
                new(consulting.Id, new Money(amt), outward ? DrCr.Credit : DrCr.Debit),
            };
            lines.AddRange(t.TaxLines);
            var v = new Voucher(Guid.NewGuid(), c.VoucherTypes.First(x => x.BaseType == type).Id, d, lines, number: ++n, partyId: party.Id);
            _ids[key] = ledgers.Post(v).Id;
            return v.Id;
        }
        Post("S1", VoucherBaseType.Sales, new(2025, 5, 5), sez, 7_777.77m, true);
        Post("C1", VoucherBaseType.CreditNote, new(2025, 6, 6), sez, 1_111.11m, true);
        Post("U1", VoucherBaseType.Sales, new(2025, 7, 7), unregSez, 2_222.22m, true);
        Post("D1", VoucherBaseType.Sales, new(2025, 8, 8), unregDexp, 3_333.33m, false);

        // Verifier (wave 18 nd verify): one Widget each under LUT (no tax posted) — S2 to the Regular SEZ, U2 to the
        // Unregistered one. GOODS, because a zero-tax SERVICE reaches no GSTR-3B bucket (IV-576).
        var goodsSales = Add("Goods Sales", "Sales Accounts", false);
        var inv = new InventoryService(c);
        var widget = inv.CreateStockItem("Widget", inv.CreateStockGroup("Goods").Id,
            inv.CreateSimpleUnit("Nos", "Numbers", unitQuantityCode: "NOS").Id);
        widget.Gst = new StockItemGstDetails
        { HsnSac = "847130", Taxability = GstTaxability.Taxable, RateBasisPoints = 1800, SupplyType = GstSupplyType.Goods };
        inv.AddOpeningBalance(widget.Id, c.MainLocation!.Id, 100m, Money.FromRupees(5_000m));
        void PostLut(string key, DateOnly d, DomainLedger party, decimal amt)
        {
            var v = new Voucher(Guid.NewGuid(), c.VoucherTypes.First(x => x.BaseType == VoucherBaseType.Sales).Id, d,
                [new(party.Id, new Money(amt), DrCr.Debit), new(goodsSales.Id, new Money(amt), DrCr.Credit)],
                number: ++n, partyId: party.Id,
                inventoryLines: [new VoucherInventoryLine(widget.Id, c.MainLocation!.Id, 1m, new Money(amt))]);
            _ids[key] = ledgers.Post(v).Id;
        }
        PostLut("S2", new(2025, 9, 9), sez, 1_234.57m);
        PostLut("U2", new(2025, 10, 10), unregSez, 987.65m);
        new CompanyStorage(_dir).Save(c);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
    }

    public void Dispose()
    {
        try { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); Directory.Delete(_dir, true); } catch { }
    }

    private Company Reload()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var s = new CompanyStorage(_dir);
        return s.Load(s.ListCompanies().Single(e => e.Name == Name));
    }

    /// <summary>A registered SEZ keeps SEZWP with its real GSTIN; an unregistered SEZ or deemed-export party resolves to no
    /// e-invoice category and no INV-01 is minted for it (it used to emit <c>"Gstin": null</c>).</summary>
    [Fact]
    public void An_unregistered_party_typed_SEZ_or_deemed_export_is_not_minted_an_INV01()
    {
        var c = Reload();
        var svc = new EInvoiceService(c);
        Assert.Equal(EInvoiceSupplyCategory.SezWithPayment, svc.ResolveSupplyCategory(c.FindVoucher(_ids["S1"])!));
        Assert.Equal(EInvoiceSupplyCategory.SezWithPayment, svc.ResolveSupplyCategory(c.FindVoucher(_ids["C1"])!));
        Assert.Null(svc.ResolveSupplyCategory(c.FindVoucher(_ids["U1"])!));
        Assert.Null(svc.ResolveSupplyCategory(c.FindVoucher(_ids["D1"])!));

        var s1 = Encoding.UTF8.GetString(EInvoiceJson.BuildInv01(c, c.FindVoucher(_ids["S1"])!));
        Assert.Contains("\"SupTyp\": \"SEZWP\"", s1);
        Assert.Contains("\"Gstin\": \"" + Gstr9AdvanceRcmBook.GstinFor("29", "AAACR5055K") + "\"", s1);
        foreach (var k in new[] { "U1", "D1" })
            Assert.Throws<InvalidOperationException>(() => EInvoiceJson.BuildInv01(c, c.FindVoucher(_ids[k])!));
    }

    /// <summary>Verifier fix (wave 18 nd verify) — this test used to pin the OPPOSITE (U1 in 4D, D1 in 4E). The vendor page
    /// (<c>help.tallysolutions.com/tally-prime/india-gst/gst-annual-computation-tally/</c>, read by content 2026-12-21)
    /// draws <i>B2C supplies to unregistered persons</i> from "Unregistered or Consumer or Unknown (without GSTIN)", and
    /// 4D / 4E / 5B only from a party registered Regular (or Unknown, which we do not have). So: 4D = 7,777.77 − 1,111.11
    /// (the SEZ credit note) = 6,666.66 with IGST 1,400.00 − 200.00; 4E = 0; 5B = the Regular SEZ's LUT Widget alone
    /// (1,234.57, never U2's 987.65); U1 + D1 = 5,555.55 are B2C. Table 4's total is unchanged by the split.</summary>
    [Fact]
    public void Gstr9_states_an_unregistered_party_typed_SEZ_or_deemed_export_as_B2C_not_4D_4E_or_5B()
    {
        var c = Reload();
        var g9 = Gstr9.Build(c, FyFrom, FyTo);
        Assert.Equal(6_666.66m, g9.Table4DSezValue.Amount);
        Assert.Equal(1_200.00m, g9.Table4DSezIgst.Amount);
        Assert.Equal(0m, g9.Table4EDeemedExportValue.Amount);
        Assert.Equal(0m, g9.Table4EDeemedExportCgst.Amount);
        Assert.Equal(1_234.57m, g9.Table5BSezValue.Amount);
        Assert.Equal(12_222.21m, g9.Table4TaxableValue.Amount);

        var b2c = GstAnnualComputation.Contributions(c, FyFrom, FyTo, null, GstAnnualSection.OutwardTaxable)
            .Where(x => x.Category == GstAnnualCategory.B2C).ToList();
        Assert.Equal(new[] { _ids["U1"], _ids["D1"] }.OrderBy(g => g), b2c.Select(x => x.VoucherId).OrderBy(g => g));
        Assert.Equal(5_555.55m, b2c.Sum(x => x.Figures.Taxable.Amount));
    }
}
