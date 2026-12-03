namespace Apex.Ledger.Domain;

/// <summary>
/// Census 6.28 clause (ii) (wave 14, track jc, schema v72) — one <b>dated rate line</b> of a
/// <see cref="NatureOfPayment"/>'s <i>TDS Details (History)</i>: the with-PAN and without-PAN rates and the two
/// thresholds that apply to a deduction dated ON OR AFTER <see cref="ApplicableFrom"/>, until a later line takes over.
///
/// <para><b>Vendor ground (R7, ruling 14), opened by content 2026-12-02.</b>
/// <c>help.tallysolutions.com/create-tds-masters/</c> (last updated 2026-11-18): <i>"To view the history of Rate and
/// Exemption Limit Details provided for different dates, press Ctrl+I (More Details) &gt; type or select TDS Details
/// (History)"</i>, and <i>"The details will appear with the breakup of rate With PAN and Without PAN."</i></para>
///
/// <para>🔴 <b>The master's own rate and threshold fields are the FIRST line</b> — they apply from the start of the
/// books until the earliest dated line. A line here is a LATER revision; see docs/invented-vs-cloned.md IV-418.</para>
/// </summary>
public sealed record NatureOfPaymentRateLine
{
    /// <summary>The first date this line governs (a deduction dated on or after it).</summary>
    public DateOnly ApplicableFrom { get; }

    /// <summary>The with-PAN rate in basis points (100 bp = 1%). ≥ 0.</summary>
    public int RateWithPanBp { get; }

    /// <summary>The without-PAN (§206AA) rate in basis points. ≥ 0.</summary>
    public int RateWithoutPanBp { get; }

    /// <summary>The single-transaction threshold; <c>null</c> ⇒ none.</summary>
    public Money? SingleTransactionThreshold { get; }

    /// <summary>The cumulative (financial-year) threshold; <c>null</c> ⇒ none.</summary>
    public Money? CumulativeThreshold { get; }

    public NatureOfPaymentRateLine(
        DateOnly applicableFrom, int rateWithPanBp, int rateWithoutPanBp,
        Money? singleTransactionThreshold = null, Money? cumulativeThreshold = null)
    {
        if (rateWithPanBp < 0) throw new ArgumentException("Rate (with PAN) basis points must be ≥ 0.", nameof(rateWithPanBp));
        if (rateWithoutPanBp < 0) throw new ArgumentException("Rate (without PAN) basis points must be ≥ 0.", nameof(rateWithoutPanBp));
        if (singleTransactionThreshold is { Amount: < 0m })
            throw new ArgumentException("Single-transaction threshold must be ≥ 0 when set.", nameof(singleTransactionThreshold));
        if (cumulativeThreshold is { Amount: < 0m })
            throw new ArgumentException("Cumulative threshold must be ≥ 0 when set.", nameof(cumulativeThreshold));
        ApplicableFrom = applicableFrom;
        RateWithPanBp = rateWithPanBp;
        RateWithoutPanBp = rateWithoutPanBp;
        SingleTransactionThreshold = singleTransactionThreshold;
        CumulativeThreshold = cumulativeThreshold;
    }
}

/// <summary>
/// Census 6.36 (wave 14, track jc, schema v72) — one <b>dated rate line</b> of a <see cref="NatureOfGoods"/>'s
/// <i>TCS Details (History)</i>: the with-PAN and without-PAN rates and the threshold for a sale dated ON OR AFTER
/// <see cref="ApplicableFrom"/>.
///
/// <para><b>Vendor ground (R7, ruling 14), opened by content 2026-12-02.</b>
/// <c>help.tallysolutions.com/tcs-faq-tally/</c> (last updated 2026-11-24): <i>"Press Ctrl+I (More Details) &gt; TCS
/// Details (History)."</i>, <i>"Add a new line below the existing one."</i>, <i>"Do not remove or alter the existing
/// line, as it will affect the recorded transactions."</i>, and the worked example's <i>"Applicable from:
/// 01-Apr-2026."</i></para>
/// </summary>
public sealed record NatureOfGoodsRateLine
{
    /// <summary>The first date this line governs (a sale dated on or after it).</summary>
    public DateOnly ApplicableFrom { get; }

    /// <summary>The with-PAN rate in basis points. ≥ 0.</summary>
    public int RateWithPanBp { get; }

    /// <summary>The without-PAN (§206CC) rate in basis points. ≥ 0.</summary>
    public int RateWithoutPanBp { get; }

    /// <summary>The value threshold; <c>null</c> ⇒ none.</summary>
    public Money? Threshold { get; }

    public NatureOfGoodsRateLine(DateOnly applicableFrom, int rateWithPanBp, int rateWithoutPanBp, Money? threshold = null)
    {
        if (rateWithPanBp < 0) throw new ArgumentException("Rate (with PAN) basis points must be ≥ 0.", nameof(rateWithPanBp));
        if (rateWithoutPanBp < 0) throw new ArgumentException("Rate (without PAN) basis points must be ≥ 0.", nameof(rateWithoutPanBp));
        if (threshold is { Amount: < 0m })
            throw new ArgumentException("Threshold must be ≥ 0 when set.", nameof(threshold));
        ApplicableFrom = applicableFrom;
        RateWithPanBp = rateWithPanBp;
        RateWithoutPanBp = rateWithoutPanBp;
        Threshold = threshold;
    }
}

/// <summary>The one ordering and lookup rule both histories share.</summary>
internal static class RateLineHistory
{
    /// <summary>Sorts ascending by date and refuses two lines on one date (which one would govern is undefined).</summary>
    public static IReadOnlyList<T> Normalise<T>(IEnumerable<T>? lines, Func<T, DateOnly> dateOf, string what)
    {
        if (lines is null) return Array.Empty<T>();
        var sorted = lines.OrderBy(dateOf).ToList();
        for (var i = 1; i < sorted.Count; i++)
            if (dateOf(sorted[i]) == dateOf(sorted[i - 1]))
                throw new ArgumentException(
                    $"{what} already has a rate line applicable from "
                    + $"{dateOf(sorted[i]).ToString("dd-MMM-yyyy", System.Globalization.CultureInfo.InvariantCulture)}.");
        return sorted;
    }

    /// <summary>The last line whose date is on or before <paramref name="date"/>, or <c>default</c> when none is.</summary>
    public static T? InForceOn<T>(IReadOnlyList<T> sorted, Func<T, DateOnly> dateOf, DateOnly date) where T : class
    {
        T? hit = null;
        foreach (var line in sorted)
        {
            if (dateOf(line) > date) break;
            hit = line;
        }
        return hit;
    }
}
