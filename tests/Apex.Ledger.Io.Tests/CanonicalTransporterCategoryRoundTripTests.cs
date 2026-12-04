using System.Text;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Reports;
using Apex.Ledger.Services;

namespace Apex.Ledger.Io.Tests;

/// <summary>
/// T2-188 (wave 15, track kb; store schema v73) — the Nature of Payment's F12 <i>Allow transporter category</i>, the
/// party's transporter flag and a posted line's <i>Exempt in lieu of PAN</i> stamp ride the canonical JSON and XML,
/// byte-stable, and land on the TARGET company's re-minted masters and vouchers on import, so Form 26Q built from the
/// imported book reports the exemption. A book with none of them emits no key and no attribute (ER-13).
///
/// <para>Vendor ground: help.tallysolutions.com/create-tds-masters/ (last updated 2026-11-18), opened by content
/// 2026-12-03: <i>"Set Allow transporter category to Yes, to capture the value of transaction recorded with party having
/// PAN, under Exempt in lieu of PAN available in Form 26Q."</i></para>
///
/// <para><b>Mutations (each reddens a named test):</b> K17 dropping <c>AllowTransporterCategory = …</c> in
/// <c>CanonicalMapper</c>; K18 dropping <c>OptTrue("isTransporter", …)</c> in <c>CanonicalXml</c>; K19 dropping
/// <c>d.ExemptInLieuOfPan</c> from <c>ImportPlan</c>'s TDS-line rebuild.</para>
/// </summary>
public class CanonicalTransporterCategoryRoundTripTests
{
    private const string Pan = "AAPFU0939F";

    private static Company Build(bool on)
    {
        var c = CompanyFactory.CreateSeeded("Transport Traders", new DateOnly(2025, 4, 1), new DateOnly(2025, 4, 1));
        new TdsTcsService(c).EnableTds(new TdsConfig { Tan = "MUMA12345B", DeductorType = DeductorType.Company });
        var nop = c.FindNatureOfPaymentByCode("194C")!;
        if (on) c.Tds!.ReplaceNatureOfPayment(nop.WithAllowTransporterCategory(true));
        var party = new Ledger.Domain.Ledger(Guid.NewGuid(), "Road Carriers", c.FindGroupByName("Sundry Creditors")!.Id, Money.Zero, false)
        {
            TdsApplicable = true, TdsNatureOfPaymentId = nop.Id, DeducteeType = DeducteeType.Firm, PartyPan = Pan,
            IsTransporter = on,
        };
        c.AddLedger(party);
        var freight = new Ledger.Domain.Ledger(Guid.NewGuid(), "Freight", c.FindGroupByName("Indirect Expenses")!.Id, Money.Zero, true);
        c.AddLedger(freight);
        var gross = Money.FromRupees(2_00_000m);
        var on1 = new DateOnly(2025, 5, 10);
        var carve = new TdsService(c).BuildCarveOut(gross, gross, c.FindNatureOfPaymentByCode("194C")!, party, on1);
        var lines = new List<EntryLine> { new(freight.Id, gross, DrCr.Debit), carve.PartyLine };
        if (carve.TdsPayableLine is { } p) lines.Add(p);
        new LedgerService(c).Post(new Voucher(Guid.NewGuid(), c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Journal).Id,
            on1, lines));
        return c;
    }

    private static Company Import(CanonicalModel model)
    {
        var fresh = CompanyFactory.CreateSeeded("Fresh Transport Co", new DateOnly(2025, 4, 1), new DateOnly(2025, 4, 1));
        var result = new CompanyImportService(fresh).Apply(model);
        Assert.True(result.Applied, string.Join("; ", result.Errors));
        return fresh;
    }

    private static void AssertLanded(Company target)
    {
        Assert.True(target.FindNatureOfPaymentByCode("194C")!.AllowTransporterCategory);
        Assert.All(target.NaturesOfPayment.Where(n => n.SectionCode != "194C"), n => Assert.False(n.AllowTransporterCategory));
        Assert.True(target.FindLedgerByName("Road Carriers")!.IsTransporter);
        var t = target.Vouchers.SelectMany(v => v.Lines).Select(l => l.Tds).OfType<TdsLineTax>().Single();
        Assert.True(t.ExemptInLieuOfPan);
        Assert.Equal(Money.Zero, t.TdsAmount);
        var q = Form26Q.Build(target, 2025, 1);
        Assert.Equal("Road Carriers", Assert.Single(q.ExemptInLieuOfPan).DeducteeName);
        Assert.Empty(q.Deductees);
    }

    [Fact]
    public void Json_carries_the_option_flag_and_stamp_and_import_lands_them()
    {
        var bytes = CanonicalJson.Export(Build(on: true));
        var text = Encoding.UTF8.GetString(bytes);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(text, "\"allowTransporterCategory\": true"));
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(text, "\"isTransporter\": true"));
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(text, "\"exemptInLieuOfPan\": true"));

        var (model, errors) = CanonicalJson.Parse(bytes);
        Assert.Empty(errors);
        Assert.Equal(bytes, CanonicalJson.Export(model!));   // byte-stable
        AssertLanded(Import(model!));
    }

    [Fact]
    public void Xml_carries_the_option_flag_and_stamp_and_import_lands_them()
    {
        var bytes = CanonicalXml.Export(Build(on: true));
        var text = Encoding.UTF8.GetString(bytes);
        Assert.Contains("allowTransporterCategory=\"true\"", text);
        Assert.Contains("isTransporter=\"true\"", text);
        Assert.Contains("exemptInLieuOfPan=\"true\"", text);

        var (model, errors) = CanonicalXml.Parse(bytes);
        Assert.Empty(errors);
        Assert.Equal(bytes, CanonicalXml.Export(model!));
        AssertLanded(Import(model!));
    }

    /// <summary>ER-13: a book without the option, the flag or the stamp emits none of the three keys or attributes.
    /// <para>Mutation K20: removing <c>WhenWritingDefault</c> from <c>TdsLineTaxDto.ExemptInLieuOfPan</c> reddens this.</para></summary>
    [Fact]
    public void A_book_without_the_option_emits_no_key_or_attribute()
    {
        var c = Build(on: false);
        foreach (var text in new[] { Encoding.UTF8.GetString(CanonicalJson.Export(c)), Encoding.UTF8.GetString(CanonicalXml.Export(c)) })
        {
            Assert.DoesNotContain("allowTransporterCategory", text);
            Assert.DoesNotContain("isTransporter", text);
            Assert.DoesNotContain("exemptInLieuOfPan", text);
        }
    }
}
