using System.Text;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Services;

namespace Apex.Ledger.Io.Tests;

/// <summary>
/// T2-212 (wave 18, track nd; store schema v75) — a party's GST party type (SEZ / deemed export) and a purchase's
/// import-of-goods flag ride the canonical JSON and XML and land on the imported masters and voucher. An ordinary party and
/// an ordinary purchase emit neither key (ER-13).
/// </summary>
public class CanonicalPartyTypeImportFlagRoundTripTests
{
    private static string GstinFor(string stateCode, string pan)
    {
        var body = stateCode + pan + "1Z";
        return body + Gstin.ComputeCheckDigit(body + "0");
    }

    private static Company Build(bool typed)
    {
        var start = new DateOnly(2025, 4, 1);
        var c = CompanyFactory.CreateSeeded("Sez Traders", start, start);
        new GstService(c).EnableGst(new GstConfig
        {
            HomeStateCode = "27", Gstin = GstinFor("27", "AAPFU0939F"), RegistrationType = GstRegistrationType.Regular,
            ApplicableFrom = start, Periodicity = GstReturnPeriodicity.Monthly,
        });
        var sez = new Ledger.Domain.Ledger(Guid.NewGuid(), "Sez Unit", c.FindGroupByName("Sundry Debtors")!.Id, Money.Zero, true)
        {
            PartyGst = new PartyGstDetails
            {
                RegistrationType = GstRegistrationType.Regular, Gstin = GstinFor("27", "AAACR5055K"), StateCode = "27",
                PartyType = typed ? GstPartyType.Sez : GstPartyType.NotApplicable,
            },
        };
        var supplier = new Ledger.Domain.Ledger(Guid.NewGuid(), "Supplier", c.FindGroupByName("Sundry Creditors")!.Id, Money.Zero, false);
        var purchases = new Ledger.Domain.Ledger(Guid.NewGuid(), "Purchases", c.FindGroupByName("Purchase Accounts")!.Id, Money.Zero, true);
        c.AddLedger(sez);
        c.AddLedger(supplier);
        c.AddLedger(purchases);
        var v = new Voucher(Guid.NewGuid(), c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Purchase).Id,
            new DateOnly(2025, 5, 10),
            new[] { new EntryLine(purchases.Id, new Money(987.65m), DrCr.Debit), new EntryLine(supplier.Id, new Money(987.65m), DrCr.Credit) },
            partyId: supplier.Id);
        v.IsImportOfGoods = typed;
        new LedgerService(c).Post(v);
        return c;
    }

    private static (Company Target, bool Applied, string Errors) Import(CanonicalModel model)
    {
        var fresh = CompanyFactory.CreateSeeded("Fresh Sez Co", new DateOnly(2025, 4, 1), new DateOnly(2025, 4, 1));
        var result = new CompanyImportService(fresh).Apply(model);
        return (fresh, result.Applied, string.Join("; ", result.Errors));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_party_type_and_import_flag_are_exported_and_land_on_the_import(bool xml)
    {
        var c = Build(typed: true);
        var bytes = xml ? CanonicalXml.Export(c) : CanonicalJson.Export(c);
        var text = Encoding.UTF8.GetString(bytes);
        Assert.Contains(xml ? "partyType=\"Sez\"" : "\"partyType\": \"Sez\"", text);
        Assert.Contains(xml ? "isImportOfGoods=\"true\"" : "\"isImportOfGoods\": true", text);

        var (model, errors) = xml ? CanonicalXml.Parse(bytes) : CanonicalJson.Parse(bytes);
        Assert.Empty(errors);
        Assert.Equal(bytes, xml ? CanonicalXml.Export(model!) : CanonicalJson.Export(model!));
        var (target, applied, why) = Import(model!);
        Assert.True(applied, why);
        Assert.Equal(GstPartyType.Sez, target.Ledgers.Single(l => l.Name == "Sez Unit").PartyGst!.PartyType);
        Assert.True(target.Vouchers.Single().IsImportOfGoods);
    }

    [Fact]
    public void An_ordinary_party_and_purchase_emit_neither_key()
    {
        var c = Build(typed: false);
        foreach (var text in new[] { Encoding.UTF8.GetString(CanonicalJson.Export(c)), Encoding.UTF8.GetString(CanonicalXml.Export(c)) })
        {
            Assert.DoesNotContain("partyType", text);
            Assert.DoesNotContain("isImportOfGoods", text);
        }
    }
}
