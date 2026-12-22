using Apex.Ledger.Domain;
using Apex.Ledger.Reports;

namespace Apex.Ledger.Services;

/// <summary>The Nature of Adjustment of a GST liability adjustment (wave 19 pd, T2-212 (6)), in the vendor's words.</summary>
public enum GstLiabilityNature
{
    /// <summary>"Increase of Tax Liability" — the reverse-charge liability alone; the counterpart ledger is debited.</summary>
    IncreaseOfTaxLiability = 0,

    /// <summary>"Increase of Tax Liability &amp; Input Tax Credit" — the liability and the matching ITC.</summary>
    IncreaseOfTaxLiabilityAndItc = 1,
}

/// <summary>The Additional Nature of Adjustment of a GST liability adjustment (T2-212 (6)), in the vendor's words.</summary>
public enum GstLiabilityAdditionalNature
{
    /// <summary>"Purchase under reverse charge".</summary>
    PurchaseUnderReverseCharge = 0,

    /// <summary>"Purchase from Unregistered dealer".</summary>
    PurchaseFromUnregisteredDealer = 1,

    /// <summary>"Import of services" — IGST only; its ITC is GSTR-3B 4(A)(2).</summary>
    ImportOfServices = 2,
}

/// <summary>
/// Wave 19 pd (census 6.12, T2-212 (6)) — posts a <b>GST liability adjustment</b>, the stat adjustment the vendor's GST
/// Annual Computation offers from Alt+J: <i>"You can press Alt+J (Stat Adjustment) from the report to record adjustment
/// entries for GST liability or input tax credit."</i> (<c>help.tallysolutions.com/tally-prime/india-gst/gst-annual-computation-tally/</c>,
/// last updated 2026-04-15, read by content 2026-12-22).
///
/// <para><b>Which natures, and why these.</b> The same page lists, under <i>"Inward supplies on which tax is to be paid
/// based on reverse charge"</i>, journals recorded with <i>"Increase of Tax Liability with: Purchase from Unregistered
/// dealer"</i> and <i>"Increase of Tax Liability &amp; Input Tax Credit with: Purchase under reverse charge / Import of
/// services"</i>, whose <i>"tax values from the journal are considered for tax computation"</i>. Those are built: the
/// liability is posted to the RCM Output ledgers tagged reverse charge, so GSTR-3B 3.1(d), GSTR-9 4G and the annual
/// computation's 4G read it through the one reverse-charge reader (<see cref="GstReportSupport.RcmLines"/>), and the ITC
/// leg (the second nature) feeds 4(A)(2) / 4(A)(3) and Table 6 the same way an RCM purchase does.</para>
///
/// <para>🔴 <b>NOT BUILT, AND WHY (IV-614):</b> the <i>Decrease of Tax Liability</i> natures, and the advance natures of
/// Table 4F. The reverse-charge reader sums a tagged line's amount whatever its side, so a decrease posted here would be
/// ADDED to 3.1(d) and 4G; and an advance's tax is taken on the Receipt voucher (GSTR-1 11A / 11B feed 4F), so a journal
/// would count it twice. Both are refused by not being offered. <b>Ours:</b> the head amounts are typed (rate 0 on the tag,
/// the taxable value as typed); the counterpart is debited on the liability-only nature; the voucher is the company's GST
/// stat-adjustment Journal, stamped with its registration as every other adjustment is.</para>
/// </summary>
public sealed class GstLiabilityAdjustmentService
{
    private readonly Company _company;

    /// <summary>Creates the service over <paramref name="company"/>.</summary>
    public GstLiabilityAdjustmentService(Company company)
    {
        ArgumentNullException.ThrowIfNull(company);
        _company = company;
    }

    /// <summary>The per-head tax, in integer paisa (cess its own head, ER-2).</summary>
    public readonly record struct LiabilityAmount(long CgstPaisa, long SgstPaisa, long IgstPaisa, long CessPaisa)
    {
        /// <summary>Σ across the four heads, in paisa.</summary>
        public long TotalPaisa => CgstPaisa + SgstPaisa + IgstPaisa + CessPaisa;
    }

    /// <summary>The vendor's caption of a nature.</summary>
    public static string CaptionOf(GstLiabilityNature nature) => nature switch
    {
        GstLiabilityNature.IncreaseOfTaxLiabilityAndItc => "Increase of Tax Liability & Input Tax Credit",
        _ => "Increase of Tax Liability",
    };

    /// <summary>The vendor's caption of an additional nature.</summary>
    public static string CaptionOf(GstLiabilityAdditionalNature additional) => additional switch
    {
        GstLiabilityAdditionalNature.PurchaseFromUnregisteredDealer => "Purchase from Unregistered dealer",
        GstLiabilityAdditionalNature.ImportOfServices => "Import of services",
        _ => "Purchase under reverse charge",
    };

    /// <summary>The narration prefix of every liability adjustment this service posts.</summary>
    public const string NarrationPrefix = "GST liability adjustment — ";

    /// <summary>
    /// Posts the adjustment as a balanced stat-adjustment Journal: <c>Cr RCM Output {head}</c> per non-zero head, tagged
    /// reverse charge; against it either <c>Dr Input {head}</c> tagged reverse charge (the ITC nature) or one
    /// <c>Dr <paramref name="counterpartLedgerId"/></c> for the total (the liability-only nature). Returns the posted voucher.
    /// </summary>
    /// <exception cref="ArgumentException">A head is negative, every head is zero, IGST is mixed with CGST / SGST, an import
    /// of services carries CGST / SGST, the taxable value is negative, or the counterpart is missing.</exception>
    /// <exception cref="InvalidOperationException">GST is not enabled.</exception>
    public Voucher Post(
        GstLiabilityNature nature, GstLiabilityAdditionalNature additional, LiabilityAmount amount, Money taxableValue,
        Guid? counterpartLedgerId, DateOnly date, string? reference = null, Guid? registrationId = null)
    {
        if (amount.CgstPaisa < 0 || amount.SgstPaisa < 0 || amount.IgstPaisa < 0 || amount.CessPaisa < 0)
            throw new ArgumentException("A liability adjustment amount must be ≥ 0 paisa.", nameof(amount));
        if (amount.TotalPaisa == 0)
            throw new ArgumentException("A liability adjustment must carry tax in at least one head.", nameof(amount));
        if (amount.IgstPaisa > 0 && (amount.CgstPaisa > 0 || amount.SgstPaisa > 0))
            throw new ArgumentException(
                "A liability adjustment is either inter-State (IGST) or intra-State (CGST and SGST), not both.", nameof(amount));
        if (additional == GstLiabilityAdditionalNature.ImportOfServices && (amount.CgstPaisa > 0 || amount.SgstPaisa > 0))
            throw new ArgumentException("An import of services carries IGST only.", nameof(amount));
        if (taxableValue.Amount < 0m)
            throw new ArgumentException("The taxable value cannot be negative.", nameof(taxableValue));
        if (!_company.GstEnabled)
            throw new InvalidOperationException("GST is not enabled for this company, so there is no GST liability to adjust.");

        var withItc = nature == GstLiabilityNature.IncreaseOfTaxLiabilityAndItc;
        Domain.Ledger? counterpart = null;
        if (!withItc)
            counterpart = (counterpartLedgerId is { } cid ? _company.FindLedger(cid) : null)
                ?? throw new ArgumentException(
                    "Select the purchase or expense ledger the liability is taken against.", nameof(counterpartLedgerId));

        var gst = new GstService(_company);
        var type = new GstSetOffService(_company).EnsureStatAdjustmentType();
        var scheme = additional == GstLiabilityAdditionalNature.ImportOfServices
            ? RcmItcScheme.ImportOfServices
            : RcmItcScheme.OtherRcm;
        var lines = new List<EntryLine>();

        void Head(GstTaxHead head, long paisa)
        {
            if (paisa <= 0) return;
            var money = new Money(paisa / 100m);
            lines.Add(new EntryLine(gst.EnsureRcmOutputLedger(head).Id, money, DrCr.Credit,
                gst: new GstLineTax(head, 0, taxableValue, isReverseCharge: true)));
            if (!withItc) return;
            if (head == GstTaxHead.Cess) gst.EnsureCessLedgers();
            var input = gst.FindTaxLedger(head, GstTaxDirection.Input)
                ?? throw new InvalidOperationException($"Input {head} ledger not found — enable GST first.");
            lines.Add(new EntryLine(input.Id, money, DrCr.Debit,
                gst: new GstLineTax(head, 0, taxableValue, isReverseCharge: true, rcmScheme: scheme)));
        }

        Head(GstTaxHead.Central, amount.CgstPaisa);
        Head(GstTaxHead.State, amount.SgstPaisa);
        Head(GstTaxHead.Integrated, amount.IgstPaisa);
        Head(GstTaxHead.Cess, amount.CessPaisa);
        if (counterpart is not null)
            lines.Insert(0, new EntryLine(counterpart.Id, new Money(amount.TotalPaisa / 100m), DrCr.Debit));

        var tail = string.IsNullOrWhiteSpace(reference) ? string.Empty : " — " + reference.Trim();
        var voucher = new Voucher(Guid.NewGuid(), type.Id, date, lines,
            narration: $"{NarrationPrefix}{CaptionOf(nature)} with {CaptionOf(additional)}{tail}");
        var scope = registrationId is { } req && req != Guid.Empty ? req : GstRegistration.PrimaryId;
        if (scope != GstRegistration.PrimaryId) voucher.GstRegistrationId = scope;
        return new LedgerService(_company).Post(voucher);
    }
}
