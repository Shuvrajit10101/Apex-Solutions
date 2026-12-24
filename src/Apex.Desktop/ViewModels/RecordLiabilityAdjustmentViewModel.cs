using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Reports;
using Apex.Ledger.Services;
using Apex.Desktop.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using DomainLedger = Apex.Ledger.Domain.Ledger;

namespace Apex.Desktop.ViewModels;

/// <summary>
/// Wave 19 pd (census 6.12, T2-212 (6)) — the <b>GST liability adjustment</b> screen Alt+J opens beside the GST Annual
/// Computation, the front end of <see cref="GstLiabilityAdjustmentService"/>. Vendor
/// (<c>help.tallysolutions.com/tally-prime/india-gst/gst-annual-computation-tally/</c>, read by content 2026-12-22):
/// <i>"You can press Alt+J (Stat Adjustment) from the report to record adjustment entries for GST liability or input tax
/// credit."</i> The natures offered are the reverse-charge increases that page lists; the decrease and advance natures are
/// not offered, and the screen says why on its face (<see cref="DivergenceText"/>). Opening it posts nothing; Ctrl+A is the
/// only mutator.
/// </summary>
public sealed partial class RecordLiabilityAdjustmentViewModel : ViewModelBase
{
    private readonly Company _company;
    private readonly CompanyStorage _storage;
    private readonly Action _onChanged;

    [ObservableProperty] private string _title = "GST Liability Adjustment";
    [ObservableProperty] private string _statusText = string.Empty;
    [ObservableProperty] private string? _message;
    [ObservableProperty] private bool _lastActionSucceeded;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AdjustmentText))]
    [NotifyPropertyChangedFor(nameof(TakesCounterpart))]
    private int _selectedNatureIndex;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AdjustmentText))]
    private int _selectedAdditionalNatureIndex;

    [ObservableProperty] private string _referenceText = string.Empty;
    [ObservableProperty] private string _voucherDateText = string.Empty;
    [ObservableProperty] private string _taxableText = string.Empty;
    [ObservableProperty] private string _cgstText = string.Empty;
    [ObservableProperty] private string _sgstText = string.Empty;
    [ObservableProperty] private string _igstText = string.Empty;
    [ObservableProperty] private string _cessText = string.Empty;
    [ObservableProperty] private DomainLedger? _selectedCounterpart;

    /// <summary>The registration the adjustment is recorded under (set by the opener to the one on the report).</summary>
    public Guid RegistrationId { get; set; } = GstRegistration.PrimaryId;

    /// <summary>The vendor's Nature of Adjustment captions, in <see cref="GstLiabilityNature"/> order.</summary>
    public IReadOnlyList<string> Natures { get; } = Enum.GetValues<GstLiabilityNature>()
        .Select(GstLiabilityAdjustmentService.CaptionOf).ToArray();

    /// <summary>The vendor's Additional Nature of Adjustment captions, in <see cref="GstLiabilityAdditionalNature"/> order.</summary>
    public IReadOnlyList<string> AdditionalNatures { get; } = Enum.GetValues<GstLiabilityAdditionalNature>()
        .Select(GstLiabilityAdjustmentService.CaptionOf).ToArray();

    /// <summary>The purchase / expense ledgers the liability-only nature is taken against.</summary>
    public ObservableCollection<DomainLedger> CounterpartOptions { get; } = new();

    public RecordLiabilityAdjustmentViewModel(Company company, CompanyStorage storage, Action? onChanged = null)
    {
        _company = company ?? throw new ArgumentNullException(nameof(company));
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _onChanged = onChanged ?? (() => { });
        _voucherDateText = ApexDate.Format(company.FinancialYearStart);
        foreach (var l in company.Ledgers.Where(IsCounterpartCandidate).OrderBy(l => l.Name, StringComparer.OrdinalIgnoreCase))
            CounterpartOptions.Add(l);
        _selectedCounterpart = CounterpartOptions.FirstOrDefault();
        StatusText = "Records a reverse-charge GST liability (GSTR-3B 3.1(d), GSTR-9 4G); with Input Tax Credit it also "
                     + "records the matching credit (GSTR-3B 4(A)(2) / 4(A)(3), GSTR-9 Table 6).";
    }

    private GstLiabilityNature Nature => (GstLiabilityNature)Math.Clamp(SelectedNatureIndex, 0, Natures.Count - 1);

    private GstLiabilityAdditionalNature Additional =>
        (GstLiabilityAdditionalNature)Math.Clamp(SelectedAdditionalNatureIndex, 0, AdditionalNatures.Count - 1);

    /// <summary>True on the liability-only nature, which debits a purchase or expense ledger.</summary>
    public bool TakesCounterpart => Nature == GstLiabilityNature.IncreaseOfTaxLiability;

    /// <summary>The stat adjustment this posts under, in the vendor's words.</summary>
    public string AdjustmentText =>
        $"{GstLiabilityAdjustmentService.CaptionOf(Nature)}  >  {GstLiabilityAdjustmentService.CaptionOf(Additional)}";

    /// <summary>What this screen does not offer, and why, on its face (IV-614).</summary>
    public string DivergenceText =>
        "Decrease of Tax Liability and the advance-receipt natures are not offered: this book sums a reverse-charge line "
        + "whatever its side, and takes an advance's tax on its Receipt voucher. The head amounts are typed. Ours, not the vendor's.";

    /// <summary>Posts the adjustment (Ctrl+A). Every refusal is reported through <see cref="Message"/>.</summary>
    public bool Record()
    {
        if (!ApexDate.TryParse(VoucherDateText, out var date))
            return Fail($"'{VoucherDateText}' is not a valid voucher date.");
        string? error = null;
        if (!Paisa(TaxableText, "Taxable value", out var taxable, ref error)) return Fail(error!);
        if (!Paisa(CgstText, "CGST", out var cgst, ref error)) return Fail(error!);
        if (!Paisa(SgstText, "SGST/UTGST", out var sgst, ref error)) return Fail(error!);
        if (!Paisa(IgstText, "IGST", out var igst, ref error)) return Fail(error!);
        if (!Paisa(CessText, "Cess", out var cess, ref error)) return Fail(error!);

        Voucher posted;
        try
        {
            posted = new GstLiabilityAdjustmentService(_company).Post(
                Nature, Additional, new GstLiabilityAdjustmentService.LiabilityAmount(cgst, sgst, igst, cess),
                new Money(taxable / 100m), TakesCounterpart ? SelectedCounterpart?.Id : null, date, ReferenceText,
                RegistrationId);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return Fail(ex.Message);
        }

        _storage.Save(_company);
        TaxableText = CgstText = SgstText = IgstText = CessText = ReferenceText = string.Empty;
        LastActionSucceeded = true;
        var total = posted.Lines.Where(l => l.Side == DrCr.Credit).Sum(l => l.Amount.Amount);
        Message = $"Recorded {AdjustmentText} of {IndianFormat.AmountAlways(total)}.";
        _onChanged();
        return true;
    }

    private bool Fail(string message)
    {
        Message = message;
        LastActionSucceeded = false;
        return false;
    }

    private bool IsCounterpartCandidate(DomainLedger ledger)
    {
        if (ClassificationRules.IsCashOrBankLedger(ledger, _company)) return false;
        for (var group = _company.FindGroup(ledger.GroupId); group is not null;
             group = group.ParentId is { } pid ? _company.FindGroup(pid) : null)
        {
            if (string.Equals(group.Name, "Duties & Taxes", StringComparison.OrdinalIgnoreCase)) return false;
            if (group.Name is "Purchase Accounts" or "Direct Expenses" or "Indirect Expenses" or "Fixed Assets") return true;
        }
        return false;
    }

    private static bool Paisa(string text, string label, out long paisa, ref string? error)
    {
        paisa = 0;
        if (string.IsNullOrWhiteSpace(text)) return true;
        if (!decimal.TryParse(text.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var r) || r < 0)
        {
            error = $"{label}: '{text}' is not a valid rupee amount.";
            return false;
        }
        if (!PaisaConversion.TryToPaisaExact(r, out paisa))
        {
            error = $"{label}: '{text}' carries a fraction of a paisa.";
            return false;
        }
        return true;
    }
}
