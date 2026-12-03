using System.Text;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Services;

namespace Apex.Ledger.Io.Tests;

/// <summary>
/// Census 6.28 clause (ii) and 6.36 (wave 14, track jc; store schema v72) — the <b>dated rate lines</b> of a Nature
/// of Payment and a Nature of Goods ride the canonical JSON and XML, both byte-stable, and land on the TARGET
/// company's own re-minted natures on import, where they drive the deduction. A nature WITHOUT lines emits no key and
/// no element at all, so every existing export is byte-identical (ER-13).
///
/// <para>Vendor ground: help.tallysolutions.com/create-tds-masters/ — <i>"To view the history of Rate and Exemption
/// Limit Details provided for different dates, press Ctrl+I (More Details) &gt; type or select TDS Details
/// (History)"</i>; help.tallysolutions.com/tcs-faq-tally/ — <i>"Press Ctrl+I (More Details) &gt; TCS Details
/// (History)."</i> (both opened by content 2026-12-02).</para>
///
/// <para><b>Mutations (each reddens a named test):</b> M14 <c>RateHistory = null</c> in
/// <c>CanonicalMapper.MapNatureOfPayment</c> → the JSON test; M15 the XML <c>rateHistory</c> element dropped in
/// <c>CanonicalXml.BuildNatureOfPayment</c> → the XML test; M16 <c>rateHistory:</c> dropped from the Nature-of-Goods
/// <c>ImportPlan</c> constructor → the JSON test's TCS half.</para>
/// </summary>
public class CanonicalDatedRateHistoryRoundTripTests
{
    private static readonly DateOnly Fy = new(2025, 4, 1);

    private static Company Build(bool withLines)
    {
        var c = CompanyFactory.CreateSeeded("Dated Rate Traders", Fy, Fy);
        new TdsTcsService(c).EnableTds(new TdsConfig { Tan = "MUMA12345B" });
        new TdsTcsService(c).EnableTcs(new TcsConfig { Tan = "MUMA12345B" });
        if (withLines)
        {
            var j = c.FindNatureOfPaymentByCode("194J(b)")!;
            c.Tds!.ReplaceNatureOfPayment(j.WithRateLine(new NatureOfPaymentRateLine(new DateOnly(2025, 10, 1), 200, 2000,
                Money.FromRupees(30_000m), j.CumulativeThreshold)));
            var scrap = c.FindNatureOfGoodsByCode("6CE")!;
            c.Tcs!.ReplaceNatureOfGoods(scrap.WithRateLine(new NatureOfGoodsRateLine(new DateOnly(2026, 4, 1), 200, 500,
                Money.FromRupees(1_000m))));
        }
        return c;
    }

    private static Company Import(CanonicalModel model)
    {
        var fresh = CompanyFactory.CreateSeeded("Fresh Dated Co", Fy, Fy);
        var result = new CompanyImportService(fresh).Apply(model);
        Assert.True(result.Applied, string.Join("; ", result.Errors));
        return fresh;
    }

    private static void AssertLandedAndDrives(Company source, Company target)
    {
        var j = target.FindNatureOfPaymentByCode("194J(b)")!;
        Assert.NotEqual(source.FindNatureOfPaymentByCode("194J(b)")!.Id, j.Id);   // the target's own nature
        var line = Assert.Single(j.RateHistory);
        Assert.Equal(new DateOnly(2025, 10, 1), line.ApplicableFrom);
        Assert.Equal(200, line.RateWithPanBp);
        Assert.Equal(Money.FromRupees(30_000m), line.SingleTransactionThreshold);
        Assert.Equal(source.FindNatureOfPaymentByCode("194J(b)")!.CumulativeThreshold, line.CumulativeThreshold);
        Assert.Equal(200, j.AsOf(new DateOnly(2025, 10, 1)).RateWithPanBp);
        Assert.Equal(1000, j.AsOf(new DateOnly(2025, 9, 30)).RateWithPanBp);

        var g = Assert.Single(target.FindNatureOfGoodsByCode("6CE")!.RateHistory);
        Assert.Equal(new DateOnly(2026, 4, 1), g.ApplicableFrom);
        Assert.Equal(200, g.RateWithPanBp);
        Assert.Equal(Money.FromRupees(1_000m), g.Threshold);
        Assert.All(target.NaturesOfPayment.Where(n => n.SectionCode != "194J(b)"), n => Assert.Empty(n.RateHistory));
    }

    [Fact]
    public void Json_carries_the_dated_lines_and_import_lands_them_on_the_target_natures()
    {
        var source = Build(withLines: true);
        var bytes = CanonicalJson.Export(source);
        var text = Encoding.UTF8.GetString(bytes);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(text, "\"rateHistory\":").Count);
        Assert.Contains("\"applicableFrom\": \"2025-10-01\"", text, StringComparison.Ordinal);

        var (model, errors) = CanonicalJson.Parse(bytes);
        Assert.Empty(errors);
        Assert.Equal(bytes, CanonicalJson.Export(model!));   // byte-stable
        AssertLandedAndDrives(source, Import(model!));
    }

    [Fact]
    public void Xml_carries_the_dated_lines_and_import_lands_them_on_the_target_natures()
    {
        var source = Build(withLines: true);
        var bytes = CanonicalXml.Export(source);
        var text = Encoding.UTF8.GetString(bytes);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(text, "<rateHistory>").Count);
        Assert.Contains("applicableFrom=\"2026-04-01\"", text, StringComparison.Ordinal);

        var (model, errors) = CanonicalXml.Parse(bytes);
        Assert.Empty(errors);
        Assert.Equal(bytes, CanonicalXml.Export(model!));
        AssertLandedAndDrives(source, Import(model!));
    }

    /// <summary>ER-13: a book with no dated line exports no key and no element — existing exports are byte-identical.
    /// <para><b>Mutation M17:</b> <c>RateHistory = n.RateHistory.Select(...).ToList()</c> unconditionally (an empty list
    /// instead of null) in <c>MapNatureOfGoods</c> → an empty <c>"rateHistory": []</c> key appears (red).</para></summary>
    [Fact]
    public void A_book_without_dated_lines_emits_no_key_or_element()
    {
        var c = Build(withLines: false);
        Assert.DoesNotContain("rateHistory", Encoding.UTF8.GetString(CanonicalJson.Export(c)));
        Assert.DoesNotContain("rateHistory", Encoding.UTF8.GetString(CanonicalXml.Export(c)));
    }
}
