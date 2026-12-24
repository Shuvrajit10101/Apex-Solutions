using System.Text;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Services;

namespace Apex.Ledger.Io.Tests;

/// <summary>
/// T2-212 (5) (wave 19, track pd; store schema v76) — a voucher's GST Annual Computation mark (accepted as valid / ignored
/// with conflicts) rides the canonical JSON and XML by name and lands on the imported voucher. An unmarked voucher emits no
/// key (ER-13).
/// </summary>
public class CanonicalAnnualMarkRoundTripTests
{
    private static Company Build(GstAnnualOverride first, GstAnnualOverride second)
    {
        var start = new DateOnly(2025, 4, 1);
        var c = CompanyFactory.CreateSeeded("Mark Traders", start, start);
        var rent = new Ledger.Domain.Ledger(Guid.NewGuid(), "Rent", c.FindGroupByName("Indirect Expenses")!.Id, Money.Zero, true);
        var owner = new Ledger.Domain.Ledger(Guid.NewGuid(), "Owner", c.FindGroupByName("Capital Account")!.Id, Money.Zero, false);
        c.AddLedger(rent);
        c.AddLedger(owner);
        var type = c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Journal).Id;
        foreach (var (amount, mark) in new[] { (987.65m, first), (12.35m, second) })
        {
            var v = new LedgerService(c).Post(new Voucher(Guid.NewGuid(), type, new DateOnly(2025, 5, 10),
                new[] { new EntryLine(rent.Id, new Money(amount), DrCr.Debit), new EntryLine(owner.Id, new Money(amount), DrCr.Credit) }));
            v.GstAnnualOverride = mark;
        }
        return c;
    }

    private static (Company Target, bool Applied, string Errors) Import(CanonicalModel model)
    {
        var fresh = CompanyFactory.CreateSeeded("Fresh Mark Co", new DateOnly(2025, 4, 1), new DateOnly(2025, 4, 1));
        var result = new CompanyImportService(fresh).Apply(model);
        return (fresh, result.Applied, string.Join("; ", result.Errors));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Both_marks_are_exported_by_name_and_land_on_the_import(bool xml)
    {
        var c = Build(GstAnnualOverride.AcceptedAsValid, GstAnnualOverride.Ignored);
        var bytes = xml ? CanonicalXml.Export(c) : CanonicalJson.Export(c);
        var text = Encoding.UTF8.GetString(bytes);
        Assert.Contains(xml ? "gstAnnualOverride=\"AcceptedAsValid\"" : "\"gstAnnualOverride\": \"AcceptedAsValid\"", text);
        Assert.Contains(xml ? "gstAnnualOverride=\"Ignored\"" : "\"gstAnnualOverride\": \"Ignored\"", text);

        var (model, errors) = xml ? CanonicalXml.Parse(bytes) : CanonicalJson.Parse(bytes);
        Assert.Empty(errors);
        Assert.Equal(bytes, xml ? CanonicalXml.Export(model!) : CanonicalJson.Export(model!));
        var (target, applied, why) = Import(model!);
        Assert.True(applied, why);
        Assert.Equal(GstAnnualOverride.AcceptedAsValid, target.Vouchers.Single(v => v.Lines[0].Amount.Amount == 987.65m).GstAnnualOverride);
        Assert.Equal(GstAnnualOverride.Ignored, target.Vouchers.Single(v => v.Lines[0].Amount.Amount == 12.35m).GstAnnualOverride);
    }

    [Fact]
    public void An_unmarked_voucher_emits_no_key()
    {
        var c = Build(GstAnnualOverride.None, GstAnnualOverride.None);
        foreach (var text in new[] { Encoding.UTF8.GetString(CanonicalJson.Export(c)), Encoding.UTF8.GetString(CanonicalXml.Export(c)) })
            Assert.DoesNotContain("gstAnnualOverride", text);
    }
}
