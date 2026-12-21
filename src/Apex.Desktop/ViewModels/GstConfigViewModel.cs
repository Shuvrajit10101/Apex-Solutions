using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Data.Common;
using System.Globalization;
using System.IO;
using System.Linq;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Services;
using Apex.Desktop.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Apex.Desktop.ViewModels;

/// <summary>A Home State/UT picker option (the 2-digit GST code + the State/UT name).</summary>
public sealed class IndianStateOption
{
    public IndianState State { get; init; } = null!;
    public string Display => $"{State.Code} — {State.Name}";
    public string Code => State.Code;
}

/// <summary>A GST registration-type picker option (label + the enum value).</summary>
public sealed class GstRegistrationTypeOption
{
    public GstRegistrationType Value { get; init; }
    public string Display { get; init; } = string.Empty;
}

/// <summary>A GST party-type picker option (label + the enum value) — wave 18 nd, T2-212.</summary>
public sealed class GstPartyTypeOption
{
    public GstPartyType Value { get; init; }
    public string Display { get; init; } = string.Empty;
}

/// <summary>A GST return-periodicity picker option (label + the enum value).</summary>
public sealed class GstPeriodicityOption
{
    public GstReturnPeriodicity Value { get; init; }
    public string Display { get; init; } = string.Empty;
}

/// <summary>A created GST tax-ledger row shown after Enable (the confirmation list).</summary>
public sealed class GstTaxLedgerRow
{
    public string Name { get; init; } = string.Empty;
    public string Under { get; init; } = string.Empty;
}

/// <summary>A Professional-Tax state picker option (Phase 8 slice 6): the 2-digit GST state code the seeded slab table
/// belongs to (<c>null</c> = "None", no PT levied) + the display label.</summary>
public sealed class PtStateOption
{
    /// <summary>The 2-digit GST state code (e.g. "27" Maharashtra); <c>null</c> for the "None" option.</summary>
    public string? Code { get; init; }
    public string Display { get; init; } = string.Empty;
}

/// <summary>One band row of the seeded Professional-Tax slab table for the active state (Phase 8 slice 6; read-only
/// view): who it applies to (all / men / women), the monthly PT-wage range, the flat monthly PT and any February
/// over-charge. All figures whole rupees (PT carries no paisa).</summary>
public sealed class PtSlabRow
{
    public string AppliesTo { get; init; } = string.Empty;
    public string FromText { get; init; } = string.Empty;
    public string ToText { get; init; } = string.Empty;
    public string MonthlyText { get; init; } = string.Empty;
    public string FebText { get; init; } = string.Empty;
}

/// <summary>One read-back row of this establishment's own dated Health &amp; Education Cess rates (v64; defect T1-26 /
/// the 4% cess ruling): the effective-from date and the rate. Empty for every company that has not set one, which
/// is what leaves the statutory rate in force.</summary>
public sealed class IncomeTaxCessRateRow
{
    /// <summary>The effective-from date, dd-MM-yyyy.</summary>
    public string EffectiveFromText { get; }

    /// <summary>The rate as a percent with a trailing sign, e.g. "4%".</summary>
    public string RateText { get; }

    /// <summary>Creates a read-back row.</summary>
    public IncomeTaxCessRateRow(string effectiveFromText, string rateText)
    {
        EffectiveFromText = effectiveFromText;
        RateText = rateText;
    }
}

/// <summary>A VAT <i>"Type of Dealer"</i> picker option (census 15.1): the vendor's value + its label. Only
/// Regular and Composite exist — see <see cref="VatDealerType"/> for why no other value ships.</summary>
public sealed class VatDealerTypeOption
{
    public VatDealerType Value { get; init; }
    public string Display { get; init; } = string.Empty;
}

/// <summary>A VAT return-periodicity picker option (census 15.1): the vendor's "Monthly or Quarterly".</summary>
public sealed class VatPeriodicityOption
{
    public VatReturnPeriodicity Value { get; init; }
    public string Display { get; init; } = string.Empty;
}

/// <summary>A gratuity provision-population picker option (Phase 8 slice 9): which employees a provision run accrues
/// for — all active (the recommended default, liability builds pre-vesting) or vested-only (≥ 5 years).</summary>
public sealed class GratuityPopulationOption
{
    public GratuityProvisionPopulation Value { get; init; }
    public string Display { get; init; } = string.Empty;
}

/// <summary>A composition sub-type picker option (Phase 9 slice 3; RQ-4): the §10 / Rule 7 dealer kind that drives the
/// tax-on-turnover rate + turnover base (Manufacturer / Trader / Restaurant / §10(2A) Service Provider) + its label.</summary>
public sealed class CompositionSubTypeOption
{
    public CompositionSubType Value { get; init; }
    public string Display { get; init; } = string.Empty;
}

/// <summary>
/// The company-level GST configuration screen ("F11 Features → GST"; Statutory → GST; catalog §12; phase4
/// slice 4c). Toggles GST on/off for the current company and, when enabling, captures the GSTIN (validated
/// via <see cref="Gstin"/>), the Home State/UT (auto-filled from the GSTIN's first two digits), the
/// registration type (Regular in Phase 4) and the return periodicity, then calls
/// <see cref="GstService.EnableGst"/> — which seeds the 0/5/18/40 rate slabs and auto-creates the six
/// Output/Input tax ledgers (+ Round-Off) under Duties &amp; Taxes — and persists the company via
/// <see cref="CompanyStorage.Save"/>.
///
/// <para>Pre-validates BEFORE touching the engine: a valid GSTIN (Luhn-mod-36) and a Home State are required
/// to enable; a bad value is surfaced to <see cref="Message"/> and the company stays unchanged (the engine's
/// own validators are the backstop). Toggling off clears <see cref="GstConfig.Enabled"/> and persists; the
/// already-seeded tax ledgers/slabs are left in place (harmless — they simply go unused) so re-enabling never
/// duplicates them.</para>
///
/// <para>MVVM boundary: domain + persistence only, no Avalonia types, so it is headlessly unit-testable.</para>
/// </summary>
public sealed partial class GstConfigViewModel : ViewModelBase
{
    private readonly Company _company;
    private readonly CompanyStorage _storage;
    private readonly Action _onChanged;

    /// <summary>Whether GST is enabled for the company (the "Enable GST" toggle).</summary>
    [ObservableProperty] private bool _gstEnabled;

    // ---- F11 Company Features → ACCOUNTING (census row 1.7) ----------------------------------------------
    // The vendor's Accounting group, in the vendor's order, with the vendor's captions
    // (help.tallysolutions.com/company-features-f11-tally/). Three of its four options; "Maintain Accounts"
    // is deliberately NOT here — see the note on Company.EnableBillWiseEntry for why a switch that could only
    // ever read Yes is a dead knob rather than a shipped feature.

    /// <summary>
    /// F11 → Accounting: <b>"Enable Bill-wise entry"</b>. The company-wide gate above the per-ledger
    /// "Maintain balances bill-by-bill" switch. Applied to the live company the moment it changes by
    /// <see cref="OnEnableBillWiseEntryChanged"/>; in-memory (no schema column).
    /// </summary>
    [ObservableProperty] private bool _enableBillWiseEntry;

    /// <summary>
    /// F11 → Accounting: <b>"Enable Cost Centres"</b>. The master gate for the Cost Category / Cost Centre
    /// masters, the Cost Centres report group and the voucher-line cost-allocation panel. Applied by
    /// <see cref="OnEnableCostCentresChanged"/>; in-memory (no schema column).
    /// </summary>
    [ObservableProperty] private bool _enableCostCentres;

    /// <summary>
    /// F11 → Accounting: <b>"Enable Interest Calculation"</b>. The master gate for the ledger master's
    /// "Activate Interest Calculation" block and the Interest Calculation report. Applied by
    /// <see cref="OnEnableInterestCalculationChanged"/>; in-memory (no schema column).
    /// </summary>
    [ObservableProperty] private bool _enableInterestCalculation;

    /// <summary>
    /// The company feature flag <b>"Maintain Batch-wise details"</b> (F11 Company Features; Phase 6 Cluster 1;
    /// requirements RQ-2/RQ-52). The master gate for the whole batch/expiry feature — the per-item batch
    /// switches, the Batch master, the batch-allocation sub-screen and the batch reports are all hidden/inert
    /// when it is off. Applied to the live company by <see cref="ApplyBatchFeature"/> (and by
    /// <see cref="Apply"/>) and persisted; turning it off deletes no batch data (harmless, the UI simply hides).
    /// </summary>
    [ObservableProperty] private bool _maintainBatchwiseDetails;

    /// <summary>
    /// The F12-configuration flag <b>"Set Components (BOM)"</b> (Phase 6 Cluster 2; requirements
    /// RQ-9/RQ-10/RQ-52). The master gate for the whole Bill-of-Materials / Manufacturing feature — the per-item
    /// "Set Components (BOM)" switch, the BOM master, and the Manufacturing-Journal voucher are all hidden/inert
    /// when it is off. Applied to the live company the moment it changes and persisted; turning it off deletes no
    /// BOM data (harmless, the UI simply hides).
    /// </summary>
    [ObservableProperty] private bool _setComponentsBom;

    /// <summary>
    /// The F12-configuration flag <b>"Define type of component for BOM"</b> (Phase 6 Cluster 2; requirement
    /// RQ-10). When on, a BOM line may be typed as a By-Product / Co-Product / Scrap carve-out (the type picker
    /// is surfaced); only meaningful while <see cref="SetComponentsBom"/> is on.
    /// </summary>
    [ObservableProperty] private bool _defineBomComponentType;

    /// <summary>
    /// v67 census 3.7 — the vendor's <b>F12 (Configure)</b> switch <i>"Allow storage of materials"</i> on the
    /// Godown/Location master. While it is on, the Godown Creation and Alteration screens draw the
    /// <i>Allow storage of materials</i> field; while it is off they hide it AND write the vendor default
    /// (<c>true</c>), so a hidden control can never put a value in the book.
    ///
    /// <para>🔴 <b>WHY IT IS HERE AT ALL (BF-4).</b> v67 built the gate and the gated field and shipped them
    /// with <b>no writer anywhere in <c>src/</c></b> — 29 occurrences, zero assignments — so
    /// <c>GodownMasterViewModel.ShowAllowStorageOfMaterials</c> could only ever be <c>false</c> and the field
    /// was permanently invisible to every user. The divergence register meanwhile read "Both fields ship, and
    /// each is behind its own F12 switch", which a reader would take as reachable. The gate design was right;
    /// the surface did not exist. <b>A capability nobody can reach is not built.</b></para>
    ///
    /// <para><b>Vendor:</b> help.tallysolutions.com/inventory-storage-using-godowns-locations-tally/ —
    /// "By default, each godown can store materials. However, you can set a godown to not store any materials.
    /// To do so, setting this option to Yes to displays the Allow storage of materials option on the Godown
    /// Creation screen", under that page's own rule "Press F12 (Configure) to change the options."
    /// ⚠️ This product surfaces the switch on the company Configuration screen rather than behind an F12 key
    /// on the Godown screen itself — the same placement the BOM F12 switches above already use (IV-80).</para>
    /// </summary>
    [ObservableProperty] private bool _configAllowStorageOfMaterials;

    /// <summary>
    /// v67 census 3.7 — the vendor's <b>F12 (Configure)</b> switch <i>"Use address for Locations"</i>. While it
    /// is on, the Godown master draws the Address box; while it is off it hides the box and writes no address.
    /// Same contract, same reason and same BF-4 history as <see cref="ConfigAllowStorageOfMaterials"/>.
    ///
    /// <para><b>Vendor:</b> same page — "You can add the Locations address by enabling this option. The
    /// Locations address can be printed in your invoices by configuring invoice printing." ⚠️ We ship ONE
    /// free-text box rather than the vendor's multi-line address block, and the invoice-printing half is not
    /// built; both remain divergences of ours (IV-80).</para>
    /// </summary>
    [ObservableProperty] private bool _configUseAddressForLocations;

    /// <summary>
    /// The company feature flag <b>"Enable multiple Price Levels"</b> (F11 Company Features → Inventory; Phase 6
    /// slice 5; RQ-26/RQ-52). The master gate for the whole Price-Levels/Price-Lists feature — the Price Level
    /// master, the Price List master, the party-default-level picker, the Sales Price-Level header + discount
    /// column and the Price List report are all hidden/inert when it is off (ER-13). A pure user toggle (it
    /// cannot be inferred from data — a company may enable it before defining any level), applied to the live
    /// company by <see cref="OnEnableMultiplePriceLevelsChanged"/> and persisted; turning it off deletes no
    /// price data (harmless, the UI simply hides).
    /// </summary>
    [ObservableProperty] private bool _enableMultiplePriceLevels;

    /// <summary>
    /// The company feature flag <b>"Enable Job Order Processing"</b> (F11 Company Features; Phase 6 slice 8;
    /// RQ-45/RQ-52). The master gate for the whole Job-Work feature. Turning it <b>on</b> also activates the four
    /// seeded-but-inactive Job-Work voucher types (Job Work In/Out Order, Material In/Out) and stamps their
    /// per-type flags ("Use for Job Work" on both Material types, "Allow Consumption" on Material In) — the one
    /// side-effect that is more than a plain flag set, driven through <see cref="JobWorkService.SetEnabled"/>.
    /// When off the four types re-hide and every non-job-work screen is byte-identical (ER-13). A pure user
    /// toggle (it cannot be inferred from data — a company may enable it before entering any order), applied to
    /// the live company by <see cref="OnEnableJobOrderProcessingChanged"/> and persisted.
    /// </summary>
    [ObservableProperty] private bool _enableJobOrderProcessing;

    /// <summary>
    /// The company feature flag <b>"Use tracking numbers (enables delivery and receipt notes)"</b> (F11 Company
    /// Features → Inventory; census 9.8). The master gate for Tracking Numbers: the Tracking No. field on a
    /// stock line and the two Bills Pending reports are hidden/inert when it is off. A pure user toggle applied
    /// by <see cref="OnUseTrackingNumbersChanged"/> and persisted.
    /// </summary>
    [ObservableProperty] private bool _useTrackingNumbers;

    /// <summary>
    /// The company feature flag <b>"Enable Cost Tracking"</b> (F11 Company Features; census 9.7). The master
    /// gate for Item Cost Tracking: the Cost Tracking Number field and the three Item Cost Analysis reports.
    /// Applied by <see cref="OnEnableCostTrackingChanged"/> and persisted.
    /// </summary>
    [ObservableProperty] private bool _enableCostTracking;

    /// <summary>
    /// The company feature flag <b>"Enable Job Costing"</b> (F11 Company Features; census 9.6). The master gate
    /// for Job Costing: the godown master's "Set job/project for job costing" field and the Job Work Analysis
    /// report. Applied by <see cref="OnEnableJobCostingChanged"/> and persisted.
    /// </summary>
    [ObservableProperty] private bool _enableJobCosting;

    /// <summary>
    /// The company feature flag <b>"Maintain Payroll"</b> (F11 Company Features; Phase 8 slice 1; RQ-1). The
    /// master gate for the whole Payroll module — the Payroll Masters section (Employee Category / Group /
    /// Employee, Payroll Unit, Attendance type) and, in later slices, the Attendance/Payroll voucher types and
    /// payroll reports are all hidden/inert when it is off. Applied to the live company by
    /// <see cref="OnPayrollEnabledChanged"/> through <see cref="PayrollService.EnablePayroll"/> /
    /// <see cref="PayrollService.DisablePayroll"/> and persisted; a company that never enables it is byte-identical
    /// and carries no payroll masters (ER-13). Turning it off never deletes payroll data — the UI simply hides.
    /// </summary>
    [ObservableProperty] private bool _payrollEnabled;

    /// <summary>
    /// The company feature flag <b>"Enable Payroll Statutory"</b> (F11 Company Features; Phase 8 slice 1; RQ-1) —
    /// surfaces the Company Payroll Statutory Details (PF/ESI/NPS/IT codes) captured in the later statutory slices.
    /// Only meaningful (and only shown) while <see cref="PayrollEnabled"/> is on; applied by
    /// <see cref="OnPayrollStatutoryEnabledChanged"/> and persisted. Defaults to <c>false</c> (ER-13).
    /// </summary>
    [ObservableProperty] private bool _payrollStatutoryEnabled;

    // ---- Provident Fund (Phase 8 slice 4; F11 Payroll Statutory → PF; RQ-9) --------------------------------
    // The establishment's EPFO enrolment facts the PF computation reads. Only meaningful (and only shown) while
    // PayrollStatutoryEnabled is on; enrolling sets Company.PfConfig via the engine, disabling clears it. Every
    // field is gated: a company that never enrols for PF is byte-identical to a pre-v33 company (ER-13).

    /// <summary>Whether the establishment is enrolled for Provident Fund (the "Enable Provident Fund" toggle;
    /// applied via <see cref="ApplyPf"/>). Non-<c>null</c> <see cref="Company.PfConfig"/> ⇔ enrolled.</summary>
    [ObservableProperty] private bool _pfEnabled;

    /// <summary>Whether the reduced <b>10%</b> EPF rate applies (a special establishment — &lt;20 employees / sick /
    /// jute-beedi-brick-coir-guar-gum). Off ⇒ the 12% default. Only the EPF rate varies; EPS 8.33% / EDLI 0.5% /
    /// admin 0.5% are fixed.</summary>
    [ObservableProperty] private bool _pfReducedRate;

    /// <summary>The EPFO <b>establishment / PF code</b> printed on the ECR and challan; optional.</summary>
    [ObservableProperty] private string _pfEstablishmentCode = string.Empty;

    /// <summary>Whether EPF wages are capped at the ₹15,000 statutory ceiling by default (the recommended default);
    /// a per-employee "contribute on higher wages" opt-in overrides it for that member.</summary>
    [ObservableProperty] private bool _pfCapWagesAtCeiling = true;

    /// <summary>The PF Enable/disable result message (kept separate from the GST/TDS/TCS messages).</summary>
    [ObservableProperty] private string? _pfMessage;

    /// <summary>True iff the PF configuration block should render — only while Payroll Statutory is on (PF lives
    /// under it). A payroll-off / statutory-off company never sees the PF fields (ER-13).</summary>
    public bool ShowPfConfig => PayrollStatutoryEnabled;

    // ---- Employees' State Insurance (Phase 8 slice 5; F11 Payroll Statutory → ESI; RQ-10) -------------------
    // The establishment's ESIC enrolment facts the ESI computation reads. Only meaningful (and only shown) while
    // PayrollStatutoryEnabled is on; enrolling sets Company.EsiConfig via the engine, disabling clears it. Every
    // field is gated: a company that never enrols for ESI is byte-identical to a pre-v34 company (ER-13).

    /// <summary>Whether the establishment is enrolled for Employees' State Insurance (the "Enable ESI" toggle;
    /// applied via <see cref="ApplyEsi"/>). Non-<c>null</c> <see cref="Company.EsiConfig"/> ⇔ enrolled.</summary>
    [ObservableProperty] private bool _esiEnabled;

    /// <summary>The ESIC <b>establishment / employer code</b> (17 digits) printed on the challan and monthly file;
    /// optional (may be captured later). Distinct from the per-employee 10-digit IP number.</summary>
    [ObservableProperty] private string _esiEmployerCode = string.Empty;

    /// <summary>The ESI Enable/disable result message (kept separate from the GST/TDS/TCS/PF messages).</summary>
    [ObservableProperty] private string? _esiMessage;

    /// <summary>True iff the ESI configuration block should render — only while Payroll Statutory is on (ESI lives
    /// under it). A payroll-off / statutory-off company never sees the ESI fields (ER-13).</summary>
    public bool ShowEsiConfig => PayrollStatutoryEnabled;

    // ---- Professional Tax (Phase 8 slice 6; F11 Payroll Statutory → PT; RQ-11) ------------------------------
    // A state slab deduction on the monthly PT-wages. Only meaningful (and only shown) while PayrollStatutoryEnabled
    // is on; enrolling sets Company.PtConfig via the engine (seeding the editable state slab tables), disabling clears
    // it. Every field is gated: a company that never enrols for PT is byte-identical to a pre-v35 company (ER-13).

    /// <summary>Whether the establishment is enrolled for Professional Tax (the "Enable Professional Tax" toggle;
    /// applied via <see cref="ApplyPt"/>). Non-<c>null</c> <see cref="Company.PtConfig"/> ⇔ enrolled.</summary>
    [ObservableProperty] private bool _ptEnabled;

    /// <summary>The PT <b>enrolment / registration number</b> (the PTEC/PTRC number printed on the challan); optional.</summary>
    [ObservableProperty] private string _ptRegistrationNumber = string.Empty;

    /// <summary>The active PT state (whose seeded slab table drives the deduction); "None" ⇒ no PT levied.</summary>
    [ObservableProperty] private PtStateOption? _selectedPtState;

    /// <summary>The PT Enable/disable result message (kept separate from the GST/TDS/TCS/PF/ESI messages).</summary>
    [ObservableProperty] private string? _ptMessage;

    /// <summary>True iff the PT configuration block should render — only while Payroll Statutory is on (PT lives
    /// under it). A payroll-off / statutory-off company never sees the PT fields (ER-13).</summary>
    public bool ShowPtConfig => PayrollStatutoryEnabled;

    /// <summary>The read-only display of the PT wage basis (only <see cref="PtWageBasis.GrossEarnings"/> today).</summary>
    public string PtWageBasisText => "Gross monthly earnings";

    /// <summary>The PT state picker options (None + the seeded states Maharashtra / Karnataka / West Bengal).</summary>
    public ObservableCollection<PtStateOption> PtStateOptions { get; } = new();

    /// <summary>The seeded slab bands of the currently-selected PT state (read-only view; rebuilt as the state
    /// changes). Empty for "None".</summary>
    public ObservableCollection<PtSlabRow> PtSlabBands { get; } = new();

    /// <summary>True when the selected PT state has seeded slab bands to show (drives the slab grid's visibility).</summary>
    public bool HasPtSlabBands => PtSlabBands.Count > 0;

    /// <summary>True when the selected PT state levies no PT (no slab bands) — drives the "None" note.</summary>
    public bool PtStateHasNoSlab => PtSlabBands.Count == 0;

    // ---- §192 Salary TDS (Phase 8 slice 7; F11 Payroll Statutory → Income-Tax; RQ-12) -----------------------
    // The establishment's §192 salary-TDS switch + the salary deductor category. Only meaningful (and only shown)
    // while PayrollStatutoryEnabled is on; enabling flips Company.SalaryTdsEnabled via the engine, disabling clears
    // it. The deductor IDENTITY (TAN / responsible person) is the SHARED Phase-7 deductor config — no parallel one.
    // Gated: a company that never enables salary-TDS is byte-identical to a pre-v36 company (ER-13).

    /// <summary>Whether the establishment deducts <b>§192 salary TDS</b> (the "Enable Salary TDS" toggle; applied via
    /// <see cref="ApplySalaryTds"/>). Mirrors <see cref="Company.SalaryTdsEnabled"/>.</summary>
    [ObservableProperty] private bool _salaryTdsEnabled;

    /// <summary>The salary <b>deductor category</b> = the Form-24Q section code (92B private default / 92A govt /
    /// 92C union-govt). Surfaced here for the establishment; the Form 24Q / Form 16 screens carry the same picker.</summary>
    [ObservableProperty] private SalarySectionCodeOption? _selectedSalarySectionCode;

    /// <summary>The §192 Enable/disable result message (kept separate from the GST/TDS/TCS/PF/ESI/PT messages).</summary>
    [ObservableProperty] private string? _salaryTdsMessage;

    /// <summary>True iff the §192 salary-TDS block should render — only while Payroll Statutory is on (it lives under
    /// it). A payroll-off / statutory-off company never sees the salary-TDS fields (ER-13).</summary>
    public bool ShowSalaryTdsConfig => PayrollStatutoryEnabled;

    /// <summary>The financial-year label the salary-TDS estimate runs for (e.g. "2025-26").</summary>
    public string SalaryTdsFinancialYearLabel => FyLabel(_company.FinancialYearStart.Year);

    /// <summary>The period label the §192 return is filed for — the assessment year (FY + 1, e.g. "2026-27") under the
    /// 1961 Act, or the tax year (== the financial year) from FY 2026-27 onward under the 2025 Act. Always render it
    /// beside <see cref="SalaryTdsPeriodCaption"/>: the two vocabularies collide numerically (CA S9).</summary>
    public string SalaryTdsAssessmentYearLabel => StatuteVocabulary.PeriodLabel(_company.FinancialYearStart.Year);

    /// <summary>The FY-gated caption for <see cref="SalaryTdsAssessmentYearLabel"/> — "Assessment Year" / "Tax Year".</summary>
    public string SalaryTdsPeriodCaption => StatuteVocabulary.PeriodCaption(_company.FinancialYearStart.Year);

    /// <summary>The abbreviated caption ("AY" / "Tax Year") for the enable/disable confirmation message.</summary>
    public string SalaryTdsPeriodCaptionShort => StatuteVocabulary.PeriodCaptionShort(_company.FinancialYearStart.Year);

    /// <summary>The reused Phase-7 deductor identity the Form 24Q / Form 16 print (TAN + responsible person), or a
    /// prompt to enable TDS when no TAN is captured yet — §192 does not fork a parallel deductor config.</summary>
    public string SalaryTdsDeductorText
    {
        get
        {
            var tds = _company.Tds;
            if (tds is null || string.IsNullOrWhiteSpace(tds.Tan))
                return "No TAN captured yet — enable TDS above to file Form 24Q / issue Form 16.";
            var who = string.IsNullOrWhiteSpace(tds.ResponsiblePersonName) ? "—" : tds.ResponsiblePersonName!;
            return $"TAN {tds.Tan}  ·  {who}";
        }
    }

    /// <summary>The salary deductor-category options (92B private / 92A govt / 92C union-govt), shared with the reports.</summary>
    public ObservableCollection<SalarySectionCodeOption> SalarySectionCodes { get; } = new();

    // ---- Health & Education Cess (v64; defect T1-26 / the user's ruling on the 4% cess) ---------------------
    // The ruling: the cess ships DATED, PER-COMPANY EDITABLE, and DEFAULTING TO 4%. This is the editability half.
    // It deliberately lives INSIDE the existing §192 block and is committed by the existing "Apply Salary TDS"
    // button, so it inherits the F11 → Payroll Statutory keyboard route rather than inventing a second one: Tab
    // reaches both fields in order and the same accept commits them.

    /// <summary>The Health &amp; Education Cess rate to apply, as a percent (e.g. "4"). Blank leaves the company's
    /// existing rates untouched — it is NOT read as 0%, because a blank field must never silently zero a statutory
    /// deduction.</summary>
    [ObservableProperty] private string _salaryTdsCessPercentText = string.Empty;

    /// <summary>The date the entered cess rate takes effect, dd-MM-yyyy. Blank ⇒ the start of the company's current
    /// financial year, so the ordinary case ("this rate, this year") needs no typing.</summary>
    [ObservableProperty] private string _salaryTdsCessEffectiveFromText = string.Empty;

    /// <summary>
    /// What the book will actually charge, in words — either the statutory rate for the current FY or this
    /// establishment's own dated override. Rendered beside the fields so the operator can see which of the two is in
    /// force <b>before</b> changing anything.
    /// </summary>
    public string SalaryTdsCessStatusText
    {
        get
        {
            var fyEnd = new DateOnly(_company.FinancialYearStart.Year + 1, 3, 31);
            var rates = SalaryTaxRates.ForCompanyPeriod(_company, fyEnd);
            var pct = (rates.CessRate * 100m).ToString("0.##", CultureInfo.InvariantCulture);
            var basis = rates.CessRateIsCompanyOverride
                ? "set by this company"
                : "the statutory rate — this company has set none";
            var note = rates.IsProvisional
                ? $"  ·  ⚠ FY {rates.FinancialYearStartYear}-{(rates.FinancialYearStartYear + 1) % 100:00} rates are not "
                  + $"notified in this build; FY {rates.NotifiedFinancialYearStartYear}-{(rates.NotifiedFinancialYearStartYear + 1) % 100:00} "
                  + "figures are being applied and the computation is provisional."
                : string.Empty;
            return $"Currently charging {pct}% ({basis}).{note}";
        }
    }

    /// <summary>The establishment's own dated cess rates, oldest first, for the read-back grid. Empty for a company
    /// that has never set one — which is the overwhelming majority, and is what keeps the statutory 4% in force.</summary>
    public ObservableCollection<IncomeTaxCessRateRow> SalaryTdsCessRates { get; } = new();

    /// <summary>True when this establishment has set at least one of its own cess rates (drives the grid's visibility).</summary>
    public bool HasSalaryTdsCessRates => SalaryTdsCessRates.Count > 0;

    // ---- Gratuity (Phase 8 slice 9; F11 Payroll Statutory → Gratuity; RQ-14) --------------------------------
    // The establishment's gratuity-provision policy the deterministic accrual reads (Payment of Gratuity Act 1972):
    // the ₹20,00,000 §4(3) cap, the Basic + DA wage basis and which employees a run accrues for. Only meaningful
    // (and only shown) while PayrollStatutoryEnabled is on; enrolling sets Company.GratuityConfig via the engine,
    // disabling clears it. A company that never enrols for gratuity is byte-identical to a pre-v37 company (ER-13).

    /// <summary>Whether the establishment provisions for Gratuity (the "Enable Gratuity" toggle; applied via
    /// <see cref="ApplyGratuity"/>). Non-<c>null</c> <see cref="Company.GratuityConfig"/> ⇔ enrolled.</summary>
    [ObservableProperty] private bool _gratuityEnabled;

    /// <summary>The statutory gratuity ceiling in whole rupees (§4(3); default ₹20,00,000). Configurable so a revised
    /// government notification is a data change, not a code change.</summary>
    [ObservableProperty] private string _gratuityCapText = "2000000";

    /// <summary>Which employees a provision run accrues for (all active [default] / vested-only ≥ 5 years).</summary>
    [ObservableProperty] private GratuityPopulationOption? _selectedGratuityPopulation;

    /// <summary>The Gratuity Enable/disable result message (kept separate from the other statutory messages).</summary>
    [ObservableProperty] private string? _gratuityMessage;

    /// <summary>True iff the Gratuity configuration block should render — only while Payroll Statutory is on (gratuity
    /// lives under it). A payroll-off / statutory-off company never sees the Gratuity fields (ER-13).</summary>
    public bool ShowGratuityConfig => PayrollStatutoryEnabled;

    /// <summary>The read-only display of the gratuity wage basis (only Basic + DA today).</summary>
    public string GratuityWageBasisText => "Last-drawn Basic + Dearness Allowance (15 / 26 formula)";

    /// <summary>The provision-population picker options (all active / vested-only).</summary>
    public ObservableCollection<GratuityPopulationOption> GratuityPopulations { get; } = new();

    // ---- Statutory Bonus (Phase 8 slice 9; F11 Payroll Statutory → Bonus; RQ-15) ----------------------------
    // The establishment's statutory-bonus policy the deterministic computation reads (Payment of Bonus Act 1965):
    // the §10–§11 rate (8.33%–20%; default 8.33%), the §12 ₹7,000 calc ceiling, the state minimum wage and whether a
    // mid-year joiner's bonus is prorated. Only meaningful (and only shown) while PayrollStatutoryEnabled is on;
    // enrolling sets Company.BonusConfig via the engine, disabling clears it. Byte-identical when never enrolled (ER-13).

    /// <summary>Whether the establishment computes statutory Bonus (the "Enable Bonus" toggle; applied via
    /// <see cref="ApplyBonus"/>). Non-<c>null</c> <see cref="Company.BonusConfig"/> ⇔ enrolled.</summary>
    [ObservableProperty] private bool _bonusEnabled;

    /// <summary>The bonus rate as a percent (clamped to the §10–§11 8.33%–20% band on Apply; default 8.33%).</summary>
    [ObservableProperty] private string _bonusRatePercentText = "8.33";

    /// <summary>The §12 monthly calculation ceiling in whole rupees (default ₹7,000).</summary>
    [ObservableProperty] private string _bonusCalculationCeilingText = "7000";

    /// <summary>The applicable state minimum wage per month, in whole rupees (default ₹0 ⇒ the ceiling falls back
    /// to ₹7,000). The whole-rupee constraint is the screen's, enforced in <see cref="TryStatutoryRupees"/>; the
    /// domain's <see cref="BonusConfig.MinimumWage"/> itself validates only that the amount is non-negative.</summary>
    [ObservableProperty] private string _bonusMinimumWageText = "0";

    /// <summary>Whether a mid-year joiner's annual bonus is prorated by the months actually worked (default true).</summary>
    [ObservableProperty] private bool _bonusProrate = true;

    /// <summary>The Bonus Enable/disable result message (kept separate from the other statutory messages).</summary>
    [ObservableProperty] private string? _bonusMessage;

    /// <summary>True iff the Bonus configuration block should render — only while Payroll Statutory is on (bonus lives
    /// under it). A payroll-off / statutory-off company never sees the Bonus fields (ER-13).</summary>
    public bool ShowBonusConfig => PayrollStatutoryEnabled;

    private static string FyLabel(int startYear) => $"{startYear}-{(startYear + 1) % 100:00}";

    /// <summary>The company GSTIN/UIN (validated on Enable); blank ⇒ unset.</summary>
    [ObservableProperty] private string _gstin = string.Empty;

    /// <summary>The chosen Home State/UT (supplier place-of-supply); required on Enable.</summary>
    [ObservableProperty] private IndianStateOption? _homeState;

    /// <summary>The chosen registration type (Regular is the working type in Phase 4; Composition works from Phase 9).</summary>
    [ObservableProperty] private GstRegistrationTypeOption? _registrationType;

    /// <summary>The chosen GSTR-1 (and paired 3B) return periodicity.</summary>
    [ObservableProperty] private GstPeriodicityOption? _periodicity;

    // ---- Composition scheme (Phase 9 slice 3; §10 + Rule 7; RQ-4) --------------------------------------------
    // Only meaningful (and only shown) while RegistrationType is Composition. The sub-type drives the tax-on-turnover
    // rate + turnover base; the opt-in date (CMP-02) is advisory. Persisted onto GstConfig by Apply(); a Regular
    // company leaves both null and is byte-identical (ER-13).

    /// <summary>The composition sub-type (Manufacturer / Trader / Restaurant / §10(2A) Service Provider). Non-null once
    /// GST is enabled; only written to the config when <see cref="IsComposition"/>.</summary>
    [ObservableProperty] private CompositionSubTypeOption? _selectedCompositionSubType;

    /// <summary>The date the dealer opted into composition (CMP-02; advisory) — ISO yyyy-MM-dd; blank ⇒ unset.</summary>
    [ObservableProperty] private string _compositionOptInDateText = string.Empty;

    /// <summary>The composition sub-type options (Manufacturer / Trader / Restaurant / §10(2A) Service Provider).</summary>
    public ObservableCollection<CompositionSubTypeOption> CompositionSubTypes { get; } = new();

    /// <summary>True iff the chosen registration type is Composition — drives the composition block's visibility.</summary>
    public bool IsComposition => RegistrationType?.Value == GstRegistrationType.Composition;

    /// <summary>
    /// Census 3.13 — <b>THE COMPANY RUNG OF THE GST RATE HIERARCHY</b>, the fifth and LAST level of both
    /// resolution orders (<c>GstService.LedgerFirstWalk</c> / <c>StockItemFirstWalk</c> both end
    /// <c>… → Company</c>). Backed by <see cref="GstConfig.DefaultGst"/>.
    ///
    /// <para>🔴 <b>THE DEFECT THIS CLOSES, and it is the same shape as the one <see cref="MasterGstBlockEditor"/>
    /// itself was built for.</b> The storage shipped at schema v51, <see cref="GstConfig.EnsureValid"/> has
    /// validated it since, and <c>GstService.Hierarchy</c> has READ it since T0-4 S2a — but
    /// <c>grep -rn "DefaultGst" src/Apex.Desktop/</c> returned <b>zero</b>: the canonical importer was the only
    /// writer in the product. So an IMPORTED book resolved rates from a rung a hand-keyed book could never
    /// populate, and a company that sets its rate where the vendor's own documentation tells it to found the
    /// value unreachable. This property is what makes the two kinds of book behave the same.</para>
    ///
    /// <para>🔴 <b>THIS ADDS A RUNG; IT DOES NOT RE-ORDER ONE.</b> The precedence is the resolver's and is
    /// untouched: ledger → accounting group → stock item → stock group → <b>company</b> (or the stock-item-first
    /// permutation), company LAST in both. A company default therefore can never outrank a rate declared on a
    /// ledger, a stock item or either group — it is only ever consulted when no other rung declared anything.
    /// Pinned by <c>CompanyGstRungTests.Company_default_never_outranks_a_ledger_rate</c>; if that test ever has to
    /// change to accommodate an edit here, the edit is wrong.</para>
    ///
    /// <para>Shares the one editor with the Stock Group and accounting Group screens, so the three rungs cannot
    /// drift into offering different fields or different validation.</para>
    /// </summary>
    public MasterGstBlockEditor CompanyGst { get; } = new();

    /// <summary>The advisory resolved tax-on-turnover rate + turnover base for the selected sub-type (never a posting
    /// gate — a composition dealer posts no tax; this is guidance only).</summary>
    public string CompositionRateText
    {
        get
        {
            if (SelectedCompositionSubType?.Value is not { } st) return "Select a composition sub-type to see the rate.";
            var bp = CompositionThreshold.RateBasisPoints(st);
            var basis = CompositionThreshold.TaxesTotalTurnover(st)
                ? "total turnover in State/UT (incl. exempt)"
                : "taxable supplies only";
            return $"Tax on turnover {bp / 100m:0.##}%  (CGST {bp / 200m:0.##}% + SGST {bp / 200m:0.##}%) on {basis}.";
        }
    }

    /// <summary>The advisory preceding-FY aggregate-turnover eligibility threshold for the selected sub-type + home state.</summary>
    public string CompositionThresholdText
    {
        get
        {
            if (SelectedCompositionSubType?.Value is not { } st) return string.Empty;
            var t = CompositionThreshold.Threshold(st, HomeState?.Code);
            return $"Eligibility ≤ ₹{IndianFormat.RupeesAlways(t.Amount)} aggregate turnover (preceding FY).";
        }
    }

    [ObservableProperty] private string? _message;

    // ---- TDS / TCS (Phase 7 slice 1; F11 "Enable TDS" / "Enable TCS" + shared deductor identity) ----
    // A company files Form 26Q (TDS) and 27EQ (TCS) under the SAME TAN/responsible-person, so the deductor
    // identity fields below are shared and written to whichever of TdsConfig/TcsConfig is enabled. Every field is
    // gated: a company that enables neither is byte-for-byte unchanged (ER-13).

    /// <summary>Whether TDS is enabled for the company (the "Enable TDS" toggle; applied via <see cref="ApplyTds"/>).</summary>
    [ObservableProperty] private bool _tdsEnabled;

    /// <summary>Whether TCS is enabled for the company (the "Enable TCS" toggle; applied via <see cref="ApplyTcs"/>).</summary>
    [ObservableProperty] private bool _tcsEnabled;

    /// <summary>The deductor/collector TAN (validated on Enable via <see cref="Tan"/>); blank ⇒ unset.</summary>
    [ObservableProperty] private string _tan = string.Empty;

    /// <summary>The deductor/collector legal status (drives the 26Q/27EQ deductor block).</summary>
    [ObservableProperty] private DeductorTypeOption? _deductorType;

    /// <summary>The person responsible for deduction/collection; blank ⇒ unset.</summary>
    [ObservableProperty] private string _responsiblePersonName = string.Empty;

    /// <summary>The responsible person's PAN (validated on Enable when set); blank ⇒ unset.</summary>
    [ObservableProperty] private string _responsiblePersonPan = string.Empty;

    /// <summary>The responsible person's designation; blank ⇒ unset.</summary>
    [ObservableProperty] private string _responsiblePersonDesignation = string.Empty;

    /// <summary>The responsible person's address; blank ⇒ unset.</summary>
    [ObservableProperty] private string _responsiblePersonAddress = string.Empty;

    /// <summary>Whether surcharge applies to the deductor's computations (forward-compat seam for slice 2/5).</summary>
    [ObservableProperty] private bool _surchargeApplicable;

    /// <summary>Whether health &amp; education cess applies (forward-compat seam).</summary>
    [ObservableProperty] private bool _cessApplicable;

    /// <summary>The TDS Enable/disable result message (kept separate from the GST/TCS messages).</summary>
    [ObservableProperty] private string? _tdsMessage;

    /// <summary>The TCS Enable/disable result message.</summary>
    [ObservableProperty] private string? _tcsMessage;

    /// <summary>True iff the shared deductor-details block should render (either TDS or TCS is toggled on).</summary>
    public bool ShowDeductorDetails => TdsEnabled || TcsEnabled;

    partial void OnTdsEnabledChanged(bool value) => OnPropertyChanged(nameof(ShowDeductorDetails));
    partial void OnTcsEnabledChanged(bool value) => OnPropertyChanged(nameof(ShowDeductorDetails));

    /// <summary>The Home State/UT options (the official GST state-code list).</summary>
    public ObservableCollection<IndianStateOption> HomeStates { get; } = new();

    /// <summary>The registration-type options (Regular working; others stored but inert in Phase 4).</summary>
    public ObservableCollection<GstRegistrationTypeOption> RegistrationTypes { get; } = new();

    /// <summary>The return-periodicity options (Monthly / Quarterly).</summary>
    public ObservableCollection<GstPeriodicityOption> Periodicities { get; } = new();

    /// <summary>The tax ledgers created on Enable (Output/Input CGST/SGST/IGST + Round-Off), for confirmation.</summary>
    public ObservableCollection<GstTaxLedgerRow> TaxLedgers { get; } = new();

    /// <summary>The deductor/collector legal-status options (Company / Individual / HUF / Firm …).</summary>
    public ObservableCollection<DeductorTypeOption> DeductorTypes { get; } = new();

    /// <summary>The TDS/TCS payable ledgers auto-created on Enable (TDS Payable / TCS Payable), for confirmation.</summary>
    public ObservableCollection<GstTaxLedgerRow> TdsTcsLedgers { get; } = new();

    public GstConfigViewModel(Company company, CompanyStorage storage, Action onChanged)
    {
        _company = company ?? throw new ArgumentNullException(nameof(company));
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _onChanged = onChanged ?? throw new ArgumentNullException(nameof(onChanged));

        foreach (var s in IndianState.All)
            HomeStates.Add(new IndianStateOption { State = s });

        RegistrationTypes.Add(new GstRegistrationTypeOption { Value = GstRegistrationType.Regular, Display = "Regular" });
        RegistrationTypes.Add(new GstRegistrationTypeOption { Value = GstRegistrationType.Composition, Display = "Composition" });
        RegistrationTypes.Add(new GstRegistrationTypeOption { Value = GstRegistrationType.Unregistered, Display = "Unregistered" });
        RegistrationTypes.Add(new GstRegistrationTypeOption { Value = GstRegistrationType.Consumer, Display = "Consumer" });

        Periodicities.Add(new GstPeriodicityOption { Value = GstReturnPeriodicity.Monthly, Display = "Monthly" });
        Periodicities.Add(new GstPeriodicityOption { Value = GstReturnPeriodicity.Quarterly, Display = "Quarterly (QRMP)" });

        foreach (var opt in TdsTcsDisplay.DeductorTypeOptions())
            DeductorTypes.Add(opt);

        // PT state picker: None + the seeded states (Maharashtra 27 / Karnataka 29 / West Bengal 19). PT is
        // state-configurable; the seeded set is the DP default (any state is addable via its own slab table).
        PtStateOptions.Add(new PtStateOption { Code = null, Display = "None (no Professional Tax)" });
        foreach (var code in new[] { "27", "29", "19" })
        {
            var st = IndianState.FromCode(code);
            if (st is not null) PtStateOptions.Add(new PtStateOption { Code = st.Code, Display = $"{st.Code} — {st.Name}" });
        }

        // §192 salary deductor category (92B private default / 92A govt / 92C union-govt) — shared with the reports.
        foreach (var opt in SalarySectionCodeOption.All) SalarySectionCodes.Add(opt);

        // Gratuity provision-population picker (all active [default] / vested-only).
        GratuityPopulations.Add(new GratuityPopulationOption { Value = GratuityProvisionPopulation.AllActiveEmployees, Display = "All active employees (accrue pre-vesting)" });
        GratuityPopulations.Add(new GratuityPopulationOption { Value = GratuityProvisionPopulation.VestedOnly, Display = "Vested only (≥ 5 years' service)" });

        // Composition sub-type picker (Phase 9 slice 3; §10 + Rule 7) — the four dealer kinds + their rate/base.
        CompositionSubTypes.Add(new CompositionSubTypeOption { Value = CompositionSubType.Manufacturer, Display = "Manufacturer — 1% on total turnover" });
        CompositionSubTypes.Add(new CompositionSubTypeOption { Value = CompositionSubType.Trader, Display = "Trader / other goods — 1% on taxable supplies" });
        CompositionSubTypes.Add(new CompositionSubTypeOption { Value = CompositionSubType.Restaurant, Display = "Restaurant (non-alcohol) — 5% on total turnover" });
        CompositionSubTypes.Add(new CompositionSubTypeOption { Value = CompositionSubType.ServiceProvider, Display = "§10(2A) Service Provider — 6% on taxable supplies" });

        LoadFromCompany();
    }

    /// <summary>Seeds the form from the company's current GST config (defaults for an off/never-set company).</summary>
    private void LoadFromCompany()
    {
        var cfg = _company.Gst;
        GstEnabled = cfg is { Enabled: true };
        // 🔴 SEEDED THROUGH THE BACKING FIELDS, DELIBERATELY UNLIKE THE LINES AROUND THEM. Assigning the
        // generated property would fire OnEnable…Changed, and those handlers call _storage.Save — so merely
        // OPENING the Features page would rewrite the company file. That is already latently true on this page
        // for any company whose payroll/batch flags are on, but these three default to TRUE, which would make a
        // write-on-open universal: a side effect on a screen the operator only came to LOOK at. Seeding the
        // field and raising the notification by hand loads the value with no write; the first actual tick still
        // goes through the handler and still persists. (The rest of the page carries the same latent behaviour
        // and is left alone — that is a page-wide cleanup, not a one-off to bolt on here.)
        _enableBillWiseEntry = _company.EnableBillWiseEntry;
        OnPropertyChanged(nameof(EnableBillWiseEntry));
        _enableCostCentres = _company.EnableCostCentres;
        OnPropertyChanged(nameof(EnableCostCentres));
        _enableInterestCalculation = _company.EnableInterestCalculation;
        OnPropertyChanged(nameof(EnableInterestCalculation));
        MaintainBatchwiseDetails = _company.MaintainBatchwiseDetails;
        SetComponentsBom = _company.SetComponentsBom;
        DefineBomComponentType = _company.DefineBomComponentType;
        EnableMultiplePriceLevels = _company.EnableMultiplePriceLevels;
        EnableJobOrderProcessing = _company.EnableJobOrderProcessing;
        // W-K1 (census 9.8 / 9.7 / 9.6). 🔴 Loading these HERE is what makes the three checkboxes reflect the
        // saved company rather than showing "off" on every re-entry — an omission here would leave the operator
        // able to turn a feature ON and find it apparently off the next time they opened F11, and would then
        // turn it OFF for real on the next toggle.
        UseTrackingNumbers = _company.UseTrackingNumbers;
        EnableCostTracking = _company.EnableCostTracking;
        EnableJobCosting = _company.EnableJobCosting;
        // v67 census 3.7 (BF-4). Same reason as the note immediately above, and it is the reason the two
        // godown fields were UNREACHABLE when they first shipped: they were gated on these two switches and
        // NOTHING in src/ ever assigned either one — 29 occurrences, zero writers.
        ConfigAllowStorageOfMaterials = _company.ConfigAllowStorageOfMaterials;
        ConfigUseAddressForLocations = _company.ConfigUseAddressForLocations;
        PayrollEnabled = _company.PayrollEnabled;
        PayrollStatutoryEnabled = _company.PayrollStatutoryEnabled;
        LoadPfFromCompany();
        LoadEsiFromCompany();
        LoadPtFromCompany();
        LoadSalaryTdsFromCompany();
        LoadGratuityFromCompany();
        LoadBonusFromCompany();
        // Census 15.1 / 15.6 — the State VAT registration. Same reason as the tracking flags above: without this
        // the section shows "off" on every re-entry.
        LoadVatFromCompany();
        Gstin = cfg?.Gstin ?? string.Empty;
        HomeState = HomeStates.FirstOrDefault(o => o.Code == cfg?.HomeStateCode);
        // INHERIT — with no GST State recorded yet, DISPLAY the company's postal State as the default, which is
        // what the reference product does ("by default SHOWS the State name as selected in the Company Creation
        // screen"). Shows, not stores: nothing is persisted until the operator applies this screen.
        //
        // 🔴 THE SEED MUST NOT BE A CREATION-TIME STAMP, and the reason is a silent data loss in the store. The
        // write binds gst_home_state whenever a GstConfig object exists, regardless of Enabled; the READ
        // reconstructs GstConfig only when gst_enabled = 1. So a HomeStateCode stamped onto a GST-off company
        // is discarded by the very next load, and then overwritten with NULL by the following save — the same
        // shape as the migration back-fill that the ordinary save path was erasing, one column across. Seeding
        // HERE, as a display default, means this slice adds NO new writer of gst_home_state: the single writer
        // is still Apply, behind the GSTIN validation and the null-State refusal.
        //
        // `??=` and the placement after the two lines above are the precedence ladder, highest first:
        //   1. a STORED HomeStateCode  — the company's recorded registration;
        //   2. the GSTIN just typed    — its leading two digits ARE the registration State (OnGstinChanged
        //                                fires from the Gstin assignment above, so it has already run);
        //   3. the postal State        — this line, reached only when 1 and 2 left it null.
        // Turning `??=` into `=` would make a postal field silently overwrite a statutory one, which flips
        // intra- vs inter-state supply on every subsequent invoice.
        HomeState ??= HomeStates.FirstOrDefault(o => o.Code == IndianState.FromName(_company.State)?.Code);
        RegistrationType = RegistrationTypes.FirstOrDefault(o => o.Value == (cfg?.RegistrationType ?? GstRegistrationType.Regular))
                           ?? RegistrationTypes.First();
        Periodicity = Periodicities.FirstOrDefault(o => o.Value == (cfg?.Periodicity ?? GstReturnPeriodicity.Monthly))
                      ?? Periodicities.First();
        // Composition (Phase 9 slice 3): seed the sub-type (default Manufacturer for a not-yet-composition company) + the
        // advisory opt-in date. Both are only written back to the config when RegistrationType is Composition.
        SelectedCompositionSubType = CompositionSubTypes.FirstOrDefault(o => o.Value == cfg?.CompositionSubType)
                                     ?? CompositionSubTypes.First();
        CompositionOptInDateText = cfg?.CompositionOptInDate is { } optIn ? ApexDate.Format(optIn) : string.Empty;
        // Census 3.13 — the company rung. Same reason as the tracking flags and the VAT block above: without this
        // line the block shows "off" on every re-entry, so an operator who set a company default would find it
        // apparently unset the next time they opened F11 — and would then clear it for real on the next Apply.
        // LoadFrom(null) is the correct reading of a company that declares no default: the block is OFF and every
        // field is blanked, never a previous company's values left on screen after a company switch.
        CompanyGst.LoadFrom(cfg?.DefaultGst);
        // Census 6.4 (iii): the two source orders. Same re-entry reason as the company rung above — a picker that
        // re-opened on the default would silently flip a book back to ledger-first on its next Apply.
        LoadSourceOrders(cfg);
        LoadTdsTcsFromCompany();
        RefreshTaxLedgers();
    }

    /// <summary>
    /// Seeds the TDS/TCS form from the company's current config. The deductor identity (TAN, type, responsible
    /// person, surcharge/cess) is shared, so it is read from whichever of <see cref="Company.Tds"/>/<see cref="Company.Tcs"/>
    /// carries it (TDS first). An off/never-set company loads defaults (blank TAN, Company type).
    /// </summary>
    private void LoadTdsTcsFromCompany()
    {
        var tds = _company.Tds;
        var tcs = _company.Tcs;
        TdsEnabled = _company.TdsEnabled;
        TcsEnabled = _company.TcsEnabled;

        Tan = tds?.Tan ?? tcs?.Tan ?? string.Empty;
        var dtype = tds?.DeductorType ?? tcs?.CollectorType ?? Apex.Ledger.Domain.DeductorType.Company;
        DeductorType = DeductorTypes.FirstOrDefault(o => o.Value == dtype) ?? DeductorTypes.First();
        ResponsiblePersonName = tds?.ResponsiblePersonName ?? tcs?.ResponsiblePersonName ?? string.Empty;
        ResponsiblePersonPan = tds?.ResponsiblePersonPan ?? tcs?.ResponsiblePersonPan ?? string.Empty;
        ResponsiblePersonDesignation = tds?.ResponsiblePersonDesignation ?? tcs?.ResponsiblePersonDesignation ?? string.Empty;
        ResponsiblePersonAddress = tds?.ResponsiblePersonAddress ?? tcs?.ResponsiblePersonAddress ?? string.Empty;
        SurchargeApplicable = tds?.SurchargeApplicable ?? tcs?.SurchargeApplicable ?? false;
        CessApplicable = tds?.CessApplicable ?? tcs?.CessApplicable ?? false;
        RefreshTdsTcsLedgers();
        OnPropertyChanged(nameof(SalaryTdsDeductorText)); // §192 reuses the just-loaded deductor identity
    }

    /// <summary>
    /// When the GSTIN's first two digits are a valid state code and no Home State is chosen yet (or it
    /// disagrees), auto-fill/keep the Home State in sync with the GSTIN — the supplier state is embedded in
    /// the GSTIN, so this saves a redundant second entry (RQ-2).
    /// </summary>
    partial void OnGstinChanged(string value)
    {
        var normalized = Domain_Normalize(value);
        if (normalized.Length >= 2)
        {
            var code = normalized.Substring(0, 2);
            var match = HomeStates.FirstOrDefault(o => o.Code == code);
            if (match is not null && !ReferenceEquals(HomeState, match))
                HomeState = match;
        }
    }

    private static string Domain_Normalize(string? gstin) => (gstin ?? string.Empty).Trim().ToUpperInvariant();

    /// <summary>The registration type changed — surface/hide the composition block and refresh its advisory text.</summary>
    partial void OnRegistrationTypeChanged(GstRegistrationTypeOption? value)
    {
        OnPropertyChanged(nameof(IsComposition));
        RefreshCompositionAdvisory();
    }

    /// <summary>The composition sub-type changed — refresh the advisory rate/threshold display.</summary>
    partial void OnSelectedCompositionSubTypeChanged(CompositionSubTypeOption? value) => RefreshCompositionAdvisory();

    /// <summary>The home state changed — refresh the advisory threshold (the special-category states carry ₹75 L)
    /// and the postal-State divergence advisory below.</summary>
    partial void OnHomeStateChanged(IndianStateOption? value)
    {
        RefreshCompositionAdvisory();
        OnPropertyChanged(nameof(PostalStateAdvisory));
    }

    /// <summary>
    /// The postal-State / GST-registration-State advisory, or empty when there is nothing to say —
    /// <b>the same computation the company profile screen shows, from the same shared helper</b>.
    ///
    /// <para><b>Why this half exists.</b> Either screen can create the divergence: the profile screen by moving
    /// the postal State, this one by moving the Home State away from it. Warning on only one of them would
    /// announce the divergence when it is created from the advisory side and stay silent when it is created
    /// from the STATUTORY side — which is the side that decides the tax head. It is computed against the
    /// picker's current value, not the stored config, so it appears while the operator is still choosing.</para>
    ///
    /// <para>Silent while the GST toggle is off, for the same reason the profile screen is silent on a GST-off
    /// company: with no registration there is no second State to disagree with, and a warning on every book
    /// that does not use GST would be noise on most of them.</para>
    /// </summary>
    public string PostalStateAdvisory =>
        GstEnabled ? CompanyStateConsistency.Advisory(_company.State, HomeState?.Code) : string.Empty;

    /// <summary>The GST toggle moved — the divergence advisory is scoped to GST being on.</summary>
    partial void OnGstEnabledChanged(bool value) => OnPropertyChanged(nameof(PostalStateAdvisory));

    /// <summary>Raises change notifications for the advisory composition rate + threshold text.</summary>
    private void RefreshCompositionAdvisory()
    {
        OnPropertyChanged(nameof(CompositionRateText));
        OnPropertyChanged(nameof(CompositionThresholdText));
    }

    /// <summary>
    /// Applies the "Maintain Batch-wise details" toggle to the live company the moment it changes (RQ-52), so the
    /// per-item batch switches / Batch master / batch reports surface (or hide) immediately, and persists the
    /// company. Errors are surfaced without crashing and the toggle reverts to the company's real state. Kept
    /// independent of the GST <see cref="Apply"/> so flipping the batch feature does not require enabling GST.
    /// </summary>
    partial void OnMaintainBatchwiseDetailsChanged(bool value)
    {
        var previous = _company.MaintainBatchwiseDetails;
        try
        {
            _company.MaintainBatchwiseDetails = value;
            _storage.Save(_company);
        }
        catch (Exception ex)
        {
            // Restore FIRST — see the note in OnPayrollEnabledChanged. The re-sync below compares the VM property
            // against a company field that was just set to `value`, so without this it can never be true.
            _company.MaintainBatchwiseDetails = previous;
            if (!IsReportableSaveFailure(ex)) throw;
            Message = ex.Message;
            // Reflect the company's real (persisted) state on failure.
            if (MaintainBatchwiseDetails != _company.MaintainBatchwiseDetails)
                MaintainBatchwiseDetails = _company.MaintainBatchwiseDetails;
            return;
        }
        _onChanged();
    }

    /// <summary>
    /// Applies the F11 → Accounting <b>"Enable Bill-wise entry"</b> toggle to the live company the moment it
    /// changes, so the ledger master's "Maintain balances bill-by-bill" switch and the voucher line's
    /// bill-allocation panel surface (or hide) immediately. Persists, and reverts the toggle to the company's
    /// real state on a reportable save failure — the same shape as
    /// <see cref="OnMaintainBatchwiseDetailsChanged"/>.
    /// </summary>
    partial void OnEnableBillWiseEntryChanged(bool value)
    {
        var previous = _company.EnableBillWiseEntry;
        try
        {
            _company.EnableBillWiseEntry = value;
            _storage.Save(_company);
        }
        catch (Exception ex)
        {
            _company.EnableBillWiseEntry = previous;   // restore first — see OnMaintainBatchwiseDetailsChanged
            if (!IsReportableSaveFailure(ex)) throw;
            Message = ex.Message;
            if (EnableBillWiseEntry != _company.EnableBillWiseEntry)
                EnableBillWiseEntry = _company.EnableBillWiseEntry;
            return;
        }
        _onChanged();
    }

    /// <summary>
    /// Applies the F11 → Accounting <b>"Enable Cost Centres"</b> toggle to the live company the moment it
    /// changes, so the Cost Category / Cost Centre masters, the Reports → Statements of Accounts → Cost Centres
    /// group and the voucher line's cost-allocation panel surface (or hide) immediately. Persists, and reverts
    /// on a reportable save failure.
    /// </summary>
    partial void OnEnableCostCentresChanged(bool value)
    {
        var previous = _company.EnableCostCentres;
        try
        {
            _company.EnableCostCentres = value;
            _storage.Save(_company);
        }
        catch (Exception ex)
        {
            _company.EnableCostCentres = previous;   // restore first — see OnMaintainBatchwiseDetailsChanged
            if (!IsReportableSaveFailure(ex)) throw;
            Message = ex.Message;
            if (EnableCostCentres != _company.EnableCostCentres)
                EnableCostCentres = _company.EnableCostCentres;
            return;
        }
        _onChanged();
    }

    /// <summary>
    /// Applies the F11 → Accounting <b>"Enable Interest Calculation"</b> toggle to the live company the moment
    /// it changes, so the ledger master's "Activate Interest Calculation" block and the Interest Calculation
    /// report surface (or hide) immediately. Persists, and reverts on a reportable save failure.
    /// </summary>
    partial void OnEnableInterestCalculationChanged(bool value)
    {
        var previous = _company.EnableInterestCalculation;
        try
        {
            _company.EnableInterestCalculation = value;
            _storage.Save(_company);
        }
        catch (Exception ex)
        {
            _company.EnableInterestCalculation = previous;   // restore first — see OnMaintainBatchwiseDetailsChanged
            if (!IsReportableSaveFailure(ex)) throw;
            Message = ex.Message;
            if (EnableInterestCalculation != _company.EnableInterestCalculation)
                EnableInterestCalculation = _company.EnableInterestCalculation;
            return;
        }
        _onChanged();
    }

    /// <summary>
    /// Applies the "Set Components (BOM)" F12 toggle to the live company the moment it changes (RQ-52), so the
    /// per-item BOM switch / BOM master / Manufacturing-Journal voucher surface (or hide) immediately, and
    /// persists the company. Errors are surfaced without crashing and the toggle reverts to the company's real
    /// state. Independent of GST — flipping the BOM feature does not require enabling GST.
    /// </summary>
    partial void OnSetComponentsBomChanged(bool value)
    {
        var previous = _company.SetComponentsBom;
        try
        {
            _company.SetComponentsBom = value;
            _storage.Save(_company);
        }
        catch (Exception ex)
        {
            _company.SetComponentsBom = previous;   // restore first — see OnMaintainBatchwiseDetailsChanged
            if (!IsReportableSaveFailure(ex)) throw;
            Message = ex.Message;
            if (SetComponentsBom != _company.SetComponentsBom)
                SetComponentsBom = _company.SetComponentsBom;
            return;
        }
        _onChanged();
    }

    /// <summary>
    /// Applies the "Enable multiple Price Levels" F11 toggle to the live company the moment it changes (RQ-26/RQ-52),
    /// so the Price Level / Price List masters, the party-default-level picker, the Sales Price-Level header + discount
    /// column and the Price List report surface (or hide) immediately, and persists the company. Errors are surfaced
    /// without crashing and the toggle reverts to the company's real state. Independent of GST.
    /// </summary>
    partial void OnEnableMultiplePriceLevelsChanged(bool value)
    {
        var previous = _company.EnableMultiplePriceLevels;
        try
        {
            _company.EnableMultiplePriceLevels = value;
            _storage.Save(_company);
        }
        catch (Exception ex)
        {
            _company.EnableMultiplePriceLevels = previous;   // restore first — see OnMaintainBatchwiseDetailsChanged
            if (!IsReportableSaveFailure(ex)) throw;
            Message = ex.Message;
            if (EnableMultiplePriceLevels != _company.EnableMultiplePriceLevels)
                EnableMultiplePriceLevels = _company.EnableMultiplePriceLevels;
            return;
        }
        _onChanged();
    }

    /// <summary>
    /// Applies the "Use tracking numbers" F11 toggle (census 9.8) to the live company the moment it changes, so
    /// the Tracking No. field and the two Bills Pending menu rows surface (or hide) immediately, and persists the
    /// company. Errors are surfaced without crashing and the toggle reverts to the company's real state.
    /// <para>Turning it OFF never erases a tracking number already keyed — hiding a field is not deleting data,
    /// and an operator who toggles a feature off by accident must be able to toggle it back on and find their
    /// references intact. The REPORTS return empty while it is off (see <see cref="BillsPending"/>), so no stale
    /// figure is on screen either way.</para>
    /// </summary>
    partial void OnUseTrackingNumbersChanged(bool value)
    {
        var previous = _company.UseTrackingNumbers;
        try
        {
            _company.UseTrackingNumbers = value;
            _storage.Save(_company);
        }
        catch (Exception ex)
        {
            _company.UseTrackingNumbers = previous;   // restore first — see OnMaintainBatchwiseDetailsChanged
            if (!IsReportableSaveFailure(ex)) throw;
            Message = ex.Message;
            if (UseTrackingNumbers != _company.UseTrackingNumbers)
                UseTrackingNumbers = _company.UseTrackingNumbers;
            return;
        }
        _onChanged();
    }

    /// <summary>
    /// Applies the "Enable Cost Tracking" F11 toggle (census 9.7) to the live company the moment it changes, so
    /// the Cost Tracking Number field and the three Item Cost Analysis menu rows surface (or hide) immediately.
    /// Same never-erase rule as <see cref="OnUseTrackingNumbersChanged"/>.
    /// </summary>
    partial void OnEnableCostTrackingChanged(bool value)
    {
        var previous = _company.EnableCostTracking;
        try
        {
            _company.EnableCostTracking = value;
            _storage.Save(_company);
        }
        catch (Exception ex)
        {
            _company.EnableCostTracking = previous;
            if (!IsReportableSaveFailure(ex)) throw;
            Message = ex.Message;
            if (EnableCostTracking != _company.EnableCostTracking)
                EnableCostTracking = _company.EnableCostTracking;
            return;
        }
        _onChanged();
    }

    /// <summary>
    /// Applies the "Enable Job Costing" F11 toggle (census 9.6) to the live company the moment it changes, so the
    /// godown master's "Set job/project for job costing" field and the Job Work Analysis menu row surface (or
    /// hide) immediately.
    /// <para>Turning it off does NOT clear any godown's <see cref="Godown.JobCostCentreId"/>, for the same reason
    /// as the two toggles above: hiding a field is not deleting data. It also could not safely do so — the link
    /// is the only record that a godown was ever a job, and clearing it would make the toggle destructive in a
    /// way an operator has no way to undo.</para>
    /// </summary>
    partial void OnEnableJobCostingChanged(bool value)
    {
        var previous = _company.EnableJobCosting;
        try
        {
            _company.EnableJobCosting = value;
            _storage.Save(_company);
        }
        catch (Exception ex)
        {
            _company.EnableJobCosting = previous;
            if (!IsReportableSaveFailure(ex)) throw;
            Message = ex.Message;
            if (EnableJobCosting != _company.EnableJobCosting)
                EnableJobCosting = _company.EnableJobCosting;
            return;
        }
        _onChanged();
    }

    /// <summary>
    /// Applies the "Enable Job Order Processing" F11 toggle to the live company the moment it changes (RQ-45/RQ-52).
    /// Beyond persisting the flag, turning it on activates the four seeded Job-Work voucher types and stamps their
    /// per-type flags (via <see cref="JobWorkService.SetEnabled"/>), so the Job Work In/Out Order + Material In/Out
    /// screens and the four registers surface (or hide) immediately. Errors are surfaced without crashing and the
    /// toggle reverts to the company's real state. Independent of GST.
    /// </summary>
    partial void OnEnableJobOrderProcessingChanged(bool value)
    {
        // Capture the WHOLE mutation, not just the company flag. JobWorkService.SetEnabled ALSO stamps IsActive on
        // the four seeded Job-Work voucher types and UseForJobWork / AllowConsumption on the two Material types, so
        // one bool is not the aggregate's state. And re-calling SetEnabled(previous) would not be a restore either:
        // it rewrites all four types UNIFORMLY, so a type activated on its own would be silently switched off BY the
        // rollback. The exact per-type triple is captured instead.
        var previousFlag = _company.EnableJobOrderProcessing;
        var previousTypes = _company.VoucherTypes
            .Where(t => t.BaseType is VoucherBaseType.JobWorkInOrder or VoucherBaseType.MaterialIn
                                   or VoucherBaseType.JobWorkOutOrder or VoucherBaseType.MaterialOut)
            .Select(t => (Type: t, t.IsActive, t.UseForJobWork, t.AllowConsumption))
            .ToList();
        try
        {
            new JobWorkService(_company).SetEnabled(value);
            _storage.Save(_company);
        }
        catch (Exception ex)
        {
            // Restore FIRST — see the matching note in OnPayrollEnabledChanged: the re-sync below compares the VM
            // property against the very field SetEnabled has just written, so without this it can never be true.
            _company.EnableJobOrderProcessing = previousFlag;
            foreach (var (type, isActive, useForJobWork, allowConsumption) in previousTypes)
            {
                type.IsActive = isActive;
                type.UseForJobWork = useForJobWork;
                type.AllowConsumption = allowConsumption;
            }
            if (!IsReportableSaveFailure(ex)) throw;
            Message = ex.Message;
            if (EnableJobOrderProcessing != _company.EnableJobOrderProcessing)
                EnableJobOrderProcessing = _company.EnableJobOrderProcessing;
            return;
        }
        _onChanged();
    }

    /// <summary>
    /// Applies the "Maintain Payroll" F11 toggle to the live company the moment it changes (Phase 8 slice 1; RQ-1),
    /// through the engine's idempotent <see cref="PayrollService.EnablePayroll"/> /
    /// <see cref="PayrollService.DisablePayroll"/>, so the Payroll Masters section surfaces (or hides) immediately,
    /// and persists the company. Enabling preserves the current statutory sub-toggle; disabling also clears
    /// statutory (it is meaningless without Payroll) and reflects that in the UI. Errors are surfaced without
    /// crashing and the toggle reverts to the company's real state. Independent of GST.
    /// </summary>
    partial void OnPayrollEnabledChanged(bool value)
    {
        // Capture BOTH fields: DisablePayroll clears PayrollStatutoryEnabled as well as PayrollEnabled.
        var previousPayroll = _company.PayrollEnabled;
        var previousStatutory = _company.PayrollStatutoryEnabled;
        try
        {
            var service = new PayrollService(_company);
            if (value) service.EnablePayroll(enableStatutory: PayrollStatutoryEnabled);
            else service.DisablePayroll();
            _storage.Save(_company);
        }
        catch (Exception ex)
        {
            // Restore FIRST: the re-sync below compares the VM property against _company.PayrollEnabled, which the
            // Enable/DisablePayroll call above has just set to `value` — so without this the comparison is
            // guaranteed false, the revert is a guaranteed no-op, and memory keeps an unpersisted value.
            _company.PayrollEnabled = previousPayroll;
            _company.PayrollStatutoryEnabled = previousStatutory;
            if (!IsReportableSaveFailure(ex)) throw;
            Message = ex.Message;
            // Assigning the property re-enters this handler once with the restored value; that pass finds the two
            // sides already equal and returns, so the re-entry is bounded at one level.
            if (PayrollEnabled != _company.PayrollEnabled)
                PayrollEnabled = _company.PayrollEnabled;
            return;
        }
        // DisablePayroll turns statutory off too — keep the sub-toggle in sync with the persisted state.
        if (PayrollStatutoryEnabled != _company.PayrollStatutoryEnabled)
            PayrollStatutoryEnabled = _company.PayrollStatutoryEnabled;
        OnPropertyChanged(nameof(ShowPfConfig));
        OnPropertyChanged(nameof(ShowEsiConfig));
        OnPropertyChanged(nameof(ShowPtConfig));
        OnPropertyChanged(nameof(ShowSalaryTdsConfig));
        OnPropertyChanged(nameof(ShowGratuityConfig));
        OnPropertyChanged(nameof(ShowBonusConfig));
        _onChanged();
    }

    /// <summary>
    /// Applies the "Enable Payroll Statutory" F11 sub-toggle to the live company (Phase 8 slice 1; RQ-1) and
    /// persists. Only shown while <see cref="PayrollEnabled"/> is on; surfaces the Company Payroll Statutory
    /// Details in the later statutory slices. Errors are surfaced without crashing and the toggle reverts.
    /// </summary>
    partial void OnPayrollStatutoryEnabledChanged(bool value)
    {
        var previousStatutory = _company.PayrollStatutoryEnabled;
        _company.PayrollStatutoryEnabled = value;
        try
        {
            _storage.Save(_company);
        }
        catch (Exception ex)
        {
            // Restore FIRST — see the matching note in OnPayrollEnabledChanged. Without it the company field holds
            // `value`, the VM property IS `value`, the comparison below can never be true, and the aggregate keeps
            // a statutory flag the .db does not have — the same flag ApplyGratuity/ApplyBonus later capture as
            // their own rollback baseline, so a divergence here quietly propagates into theirs.
            _company.PayrollStatutoryEnabled = previousStatutory;
            if (!IsReportableSaveFailure(ex)) throw;
            Message = ex.Message;
            if (PayrollStatutoryEnabled != _company.PayrollStatutoryEnabled)
                PayrollStatutoryEnabled = _company.PayrollStatutoryEnabled;
            return;
        }
        OnPropertyChanged(nameof(ShowPfConfig)); // the PF block appears/hides with the statutory sub-toggle
        OnPropertyChanged(nameof(ShowEsiConfig)); // the ESI block appears/hides with the statutory sub-toggle
        OnPropertyChanged(nameof(ShowPtConfig)); // the PT block appears/hides with the statutory sub-toggle
        OnPropertyChanged(nameof(ShowSalaryTdsConfig)); // the §192 salary-TDS block appears/hides with the sub-toggle
        OnPropertyChanged(nameof(ShowGratuityConfig)); // the Gratuity block appears/hides with the sub-toggle
        OnPropertyChanged(nameof(ShowBonusConfig)); // the Bonus block appears/hides with the sub-toggle
        _onChanged();
    }

    /// <summary>Seeds the PF form from the company's current <see cref="Company.PfConfig"/> (defaults for a
    /// never-enrolled company: 12% rate, no code, cap-at-ceiling on).</summary>
    private void LoadPfFromCompany()
    {
        var pf = _company.PfConfig;
        PfEnabled = pf is not null;
        PfReducedRate = pf?.EpfRateBasisPoints == PfConfig.ReducedEpfRateBasisPoints;
        PfEstablishmentCode = pf?.EstablishmentCode ?? string.Empty;
        PfCapWagesAtCeiling = pf?.CapWagesAtCeiling ?? true;
    }

    /// <summary>
    /// Applies the "Enable Provident Fund" toggle (F11 → Payroll Statutory; Phase 8 slice 4; RQ-9), mirroring
    /// <see cref="Apply"/>/<see cref="ApplyTds"/>. On enable: enrol the establishment via the engine's idempotent
    /// <see cref="PayrollService.EnableProvidentFund"/> (EPF 12% / 10%, the establishment code and the cap flag) —
    /// which also turns Payroll Statutory on — and persist. On disable: clear <see cref="Company.PfConfig"/> and
    /// persist (per-employee PF details are retained, inert). Any domain error is surfaced to
    /// <see cref="PfMessage"/> without crashing, and the toggle reverts to the real company state.
    /// </summary>
    public bool ApplyPf()
    {
        PfMessage = null;

        if (!PfEnabled)
        {
            var configBeforeClear = _company.PfConfig;
            _company.PfConfig = null; // enrolment cleared; per-employee PF details retained (harmless, inert)
            // Save is transactional, so a failure leaves the enrolment on disk — memory must not silently lose it,
            // and the restore must land before RevertPfToggle re-derives the toggle from this very field.
            if (!TrySave(m => PfMessage = m, () => _company.PfConfig = configBeforeClear))
            { RevertPfToggle(); return false; }
            PfMessage = "Provident Fund is now OFF for this company. Employee PF details are unchanged.";
            _onChanged();
            return true;
        }

        var rate = PfReducedRate ? PfConfig.ReducedEpfRateBasisPoints : PfConfig.DefaultEpfRateBasisPoints;
        var code = BlankToNull(PfEstablishmentCode);
        var previousConfig = _company.PfConfig;
        var previousStatutory = _company.PayrollStatutoryEnabled;
        try
        {
            new PayrollService(_company).EnableProvidentFund(rate, code, PfCapWagesAtCeiling);
            _storage.Save(_company);
        }
        catch (Exception ex)
        {
            // EnableProvidentFund writes PayrollStatutoryEnabled and PfConfig on the SHARED aggregate before the
            // store is reached, so a failed save otherwise leaves memory holding an enrolment the rolled-back .db
            // does not have — and RevertPfToggle, which reads PfConfig, would latch the toggle ON over it.
            _company.PfConfig = previousConfig;
            _company.PayrollStatutoryEnabled = previousStatutory;
            if (!IsReportableSaveFailure(ex)) throw;
            PfMessage = ex.Message;
            RevertPfToggle();
            return false;
        }

        // EnableProvidentFund flips Payroll Statutory on — keep the sibling toggle + the PF block in sync.
        if (PayrollStatutoryEnabled != _company.PayrollStatutoryEnabled)
            PayrollStatutoryEnabled = _company.PayrollStatutoryEnabled;
        var rateLabel = PfReducedRate ? "10%" : "12%";
        PfMessage = $"Provident Fund enabled for {_company.Name} (EPF {rateLabel}; EPS 8.33% / EDLI 0.5% / admin 0.5%).";
        _onChanged();
        return true;
    }

    /// <summary>Reverts the <see cref="PfEnabled"/> toggle to reflect the company's real (unchanged) state.</summary>
    private void RevertPfToggle()
    {
        var real = _company.PfConfig is not null;
        if (PfEnabled != real) PfEnabled = real;
    }

    /// <summary>Seeds the ESI form from the company's current <see cref="Company.EsiConfig"/> (defaults for a
    /// never-enrolled company: 0.75%/3.25% rates, no employer code).</summary>
    private void LoadEsiFromCompany()
    {
        var esi = _company.EsiConfig;
        EsiEnabled = esi is not null;
        EsiEmployerCode = esi?.EmployerCode ?? string.Empty;
    }

    /// <summary>
    /// Applies the "Enable ESI" toggle (F11 → Payroll Statutory; Phase 8 slice 5; RQ-10), mirroring
    /// <see cref="ApplyPf"/>. On enable: enrol the establishment via the engine's idempotent
    /// <see cref="PayrollService.EnableEsi"/> (EE 0.75% / ER 3.25% defaults + the optional 17-digit ESIC employer
    /// code, structurally validated) — which also turns Payroll Statutory on — and persist. On disable: clear
    /// <see cref="Company.EsiConfig"/> and persist (per-employee ESI details are retained, inert). Any domain error
    /// is surfaced to <see cref="EsiMessage"/> without crashing, and the toggle reverts to the real company state.
    /// </summary>
    public bool ApplyEsi()
    {
        EsiMessage = null;

        if (!EsiEnabled)
        {
            var configBeforeClear = _company.EsiConfig;
            _company.EsiConfig = null; // enrolment cleared; per-employee ESI details retained (harmless, inert)
            // Restore the cleared enrolment on a failed save — see the matching branch in ApplyPf.
            if (!TrySave(m => EsiMessage = m, () => _company.EsiConfig = configBeforeClear))
            { RevertEsiToggle(); return false; }
            EsiMessage = "Employees' State Insurance is now OFF for this company. Employee ESI details are unchanged.";
            _onChanged();
            return true;
        }

        var code = BlankToNull(EsiEmployerCode);
        var previousConfig = _company.EsiConfig;
        var previousStatutory = _company.PayrollStatutoryEnabled;
        try
        {
            new PayrollService(_company).EnableEsi(employerCode: code);
            _storage.Save(_company);
        }
        catch (Exception ex)
        {
            // Restore the aggregate before reverting the toggle — see the matching catch in ApplyPf.
            _company.EsiConfig = previousConfig;
            _company.PayrollStatutoryEnabled = previousStatutory;
            if (!IsReportableSaveFailure(ex)) throw;
            EsiMessage = ex.Message;
            RevertEsiToggle();
            return false;
        }

        // EnableEsi flips Payroll Statutory on — keep the sibling toggle + the config blocks in sync.
        if (PayrollStatutoryEnabled != _company.PayrollStatutoryEnabled)
            PayrollStatutoryEnabled = _company.PayrollStatutoryEnabled;
        EsiMessage = $"Employees' State Insurance enabled for {_company.Name} (employee 0.75% / employer 3.25%; "
                     + "coverage ceiling ₹21,000 gross, ₹25,000 for a person with disability).";
        _onChanged();
        return true;
    }

    /// <summary>Reverts the <see cref="EsiEnabled"/> toggle to reflect the company's real (unchanged) state.</summary>
    private void RevertEsiToggle()
    {
        var real = _company.EsiConfig is not null;
        if (EsiEnabled != real) EsiEnabled = real;
    }

    // =========================================================== Professional Tax (Phase 8 slice 6)

    /// <summary>Seeds the PT form from the company's current <see cref="Company.PtConfig"/> (defaults for a
    /// never-enrolled company: not enabled, "None" state, blank enrolment number) and rebuilds the slab preview.</summary>
    private void LoadPtFromCompany()
    {
        var pt = _company.PtConfig;
        PtEnabled = pt is not null;
        PtRegistrationNumber = pt?.RegistrationNumber ?? string.Empty;
        SelectedPtState = PtStateOptions.FirstOrDefault(o => o.Code == pt?.StateCode) ?? PtStateOptions.FirstOrDefault();
        RebuildSlabBands();
    }

    /// <summary>The active PT state changed — refresh the read-only slab preview so the selected state's bands show.</summary>
    partial void OnSelectedPtStateChanged(PtStateOption? value) => RebuildSlabBands();

    /// <summary>
    /// Applies the "Enable Professional Tax" toggle (F11 → Payroll Statutory; Phase 8 slice 6; RQ-11), mirroring
    /// <see cref="ApplyEsi"/>. On enable: enrol the establishment via the engine's idempotent
    /// <see cref="PayrollService.EnableProfessionalTax"/> (seeds the editable state slab tables — Maharashtra
    /// men/women, Karnataka, West Bengal) when not yet enrolled, or update the active state + enrolment number on the
    /// existing config (preserving its slab tables) — which also turns Payroll Statutory on — and persist. On disable:
    /// clear <see cref="Company.PtConfig"/> and persist. Any domain error is surfaced to <see cref="PtMessage"/>
    /// without crashing, and the toggle reverts to the real company state.
    /// </summary>
    public bool ApplyPt()
    {
        PtMessage = null;

        if (!PtEnabled)
        {
            var configBeforeClear = _company.PtConfig;
            _company.PtConfig = null; // enrolment cleared; the company is byte-identical to a pre-v35 company (ER-13)
            // Restore the cleared enrolment on a failed save — see the matching branch in ApplyPf.
            if (!TrySave(m => PtMessage = m, () => _company.PtConfig = configBeforeClear))
            { RevertPtToggle(); return false; }
            PtMessage = "Professional Tax is now OFF for this company.";
            RebuildSlabBands();
            _onChanged();
            return true;
        }

        var stateCode = SelectedPtState?.Code;
        var registration = BlankToNull(PtRegistrationNumber);
        var previousConfig = _company.PtConfig;
        var previousStatutory = _company.PayrollStatutoryEnabled;
        // …and, for an ALREADY-ENROLLED company, the two fields the branch below edits IN PLACE on the existing
        // config object. Putting the reference back is not enough when the object itself was mutated: PT's
        // deduction slab is selected BY StateCode (PtConfig.ResolveSlab), so a state left switched in memory after
        // a failed save computes Professional Tax off a state the persisted book does not have.
        var previousStateCode = previousConfig?.StateCode;
        var previousRegistration = previousConfig?.RegistrationNumber;
        try
        {
            if (_company.PtConfig is { } existing)
            {
                // Already enrolled — switch the active state + enrolment number in place (keeps the slab tables the
                // company may have edited); mirror EnableProfessionalTax's Payroll-Statutory-on invariant.
                new PayrollService(_company).SetProfessionalTaxState(stateCode);
                existing.RegistrationNumber = registration;
                _company.PayrollStatutoryEnabled = true;
            }
            else
            {
                new PayrollService(_company).EnableProfessionalTax(stateCode, registration);
            }
            _storage.Save(_company);
        }
        catch (Exception ex)
        {
            _company.PtConfig = previousConfig;
            _company.PayrollStatutoryEnabled = previousStatutory;
            if (previousConfig is not null)
            {
                previousConfig.StateCode = previousStateCode;               // SetProfessionalTaxState edits in place
                previousConfig.RegistrationNumber = previousRegistration;   // …and so does the line beside it
            }
            if (!IsReportableSaveFailure(ex)) throw;
            PtMessage = ex.Message;
            RevertPtToggle();
            return false;
        }

        // EnableProfessionalTax flips Payroll Statutory on — keep the sibling toggle + the config blocks in sync.
        if (PayrollStatutoryEnabled != _company.PayrollStatutoryEnabled)
            PayrollStatutoryEnabled = _company.PayrollStatutoryEnabled;
        var stateName = stateCode is null ? "None" : (IndianState.FromCode(stateCode)?.Name ?? stateCode);
        PtMessage = $"Professional Tax enabled for {_company.Name} (state {stateName}; annual cap ₹2,500 per person).";
        RebuildSlabBands();
        _onChanged();
        return true;
    }

    /// <summary>Reverts the <see cref="PtEnabled"/> toggle to reflect the company's real (unchanged) state.</summary>
    private void RevertPtToggle()
    {
        var real = _company.PtConfig is not null;
        if (PtEnabled != real) PtEnabled = real;
    }

    /// <summary>Rebuilds the read-only slab preview for the selected PT state: the seeded bands of the active state's
    /// tables (Maharashtra shows its Men + Women tables; Karnataka / West Bengal one gender-agnostic table). Reads the
    /// company's live tables when enrolled, else the seed preview; "None" ⇒ empty.</summary>
    private void RebuildSlabBands()
    {
        PtSlabBands.Clear();
        var state = SelectedPtState?.Code;
        if (state is null) return;

        var tables = _company.PtConfig is { } cfg
            ? cfg.SlabTables
            : ProfessionalTax.SeedSlabTables();

        foreach (var table in tables.Where(t => string.Equals(t.StateCode, state, StringComparison.Ordinal))
                                     .OrderBy(t => (int)t.GenderScope))
        {
            foreach (var band in table.Bands)
            {
                var feb = band.MonthOverrides.FirstOrDefault(o => o.Month == ProfessionalTax.FebruaryOverrideMonth);
                PtSlabBands.Add(new PtSlabRow
                {
                    AppliesTo = GenderScopeLabel(table.GenderScope),
                    FromText = IndianFormat.RupeesAlways(band.FromWage.Amount),
                    ToText = band.ToWage is { } t ? IndianFormat.RupeesAlways(t.Amount) : "and above",
                    MonthlyText = IndianFormat.RupeesAlways(band.MonthlyAmount.Amount),
                    FebText = feb is null ? "—" : IndianFormat.RupeesAlways(feb.Amount.Amount),
                });
            }
        }
        OnPropertyChanged(nameof(HasPtSlabBands));
        OnPropertyChanged(nameof(PtStateHasNoSlab));
    }

    private static string GenderScopeLabel(PtGenderScope scope) => scope switch
    {
        PtGenderScope.Male => "Men",
        PtGenderScope.Female => "Women",
        _ => "All employees",
    };

    // =========================================================== §192 Salary TDS (Phase 8 slice 7)

    /// <summary>Seeds the §192 form from the company's current <see cref="Company.SalaryTdsEnabled"/> (defaults for a
    /// never-enabled company: not enabled, deductor category 92B private).</summary>
    private void LoadSalaryTdsFromCompany()
    {
        SalaryTdsEnabled = _company.SalaryTdsEnabled;
        SelectedSalarySectionCode ??= SalarySectionCodes.FirstOrDefault(o => o.Code == "92B")
                                      ?? SalarySectionCodes.FirstOrDefault();
        OnPropertyChanged(nameof(SalaryTdsDeductorText));
        RefreshSalaryTdsCess();
    }

    /// <summary>
    /// Rebuilds the cess read-back (the rate in force, and this company's own dated rows) from the live aggregate.
    /// The ENTRY fields are deliberately left blank rather than pre-filled with the current rate: a pre-filled rate
    /// plus a blank date is one careless Enter away from re-stamping today's rate onto a date it was never in force
    /// for, and this is a live payroll deduction.
    /// </summary>
    private void RefreshSalaryTdsCess()
    {
        SalaryTdsCessRates.Clear();
        foreach (var r in _company.IncomeTaxCessRates)
            SalaryTdsCessRates.Add(new IncomeTaxCessRateRow(
                r.EffectiveFrom.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture),
                (r.Rate * 100m).ToString("0.##", CultureInfo.InvariantCulture) + "%"));
        OnPropertyChanged(nameof(SalaryTdsCessStatusText));
        OnPropertyChanged(nameof(HasSalaryTdsCessRates));
    }

    /// <summary>
    /// Parses and applies the Health &amp; Education Cess fields onto the live aggregate (v64), returning
    /// <c>false</c> with <see cref="SalaryTdsMessage"/> set on a bad entry. A <b>blank</b> percent box means "leave
    /// the cess alone" and is the normal case — it is never read as 0%.
    /// </summary>
    private bool TryApplySalaryTdsCess()
    {
        var pctText = BlankToNull(SalaryTdsCessPercentText);
        if (pctText is null) return true; // nothing entered — the company's existing rates (or the statute) stand

        if (!TryParsePercent(pctText, out var percent) || percent < 0m || percent > 100m)
        {
            SalaryTdsMessage = "Health & Education Cess must be a percentage between 0 and 100, for example 4 — "
                               + "or left blank to leave the current rate unchanged.";
            return false;
        }

        // Basis points, exactly: 4% ⇒ 400. Rounded rather than truncated so "4.005" cannot silently become 4.00%.
        var basisPoints = (int)Math.Round(percent * 100m, MidpointRounding.AwayFromZero);

        DateOnly effectiveFrom;
        var fromText = BlankToNull(SalaryTdsCessEffectiveFromText);
        if (fromText is null)
        {
            effectiveFrom = _company.FinancialYearStart; // the ordinary case: "this rate, from this year"
        }
        else if (DateOnly.TryParseExact(fromText, "dd-MM-yyyy", CultureInfo.InvariantCulture,
                                        DateTimeStyles.None, out var parsed))
        {
            effectiveFrom = parsed;
        }
        else
        {
            SalaryTdsMessage = "Cess effective-from must be a date in dd-MM-yyyy form — or left blank for the "
                               + "start of the current financial year.";
            return false;
        }

        _company.AddIncomeTaxCessRate(new IncomeTaxCessRate(Guid.NewGuid(), effectiveFrom, basisPoints));
        return true;
    }

    /// <summary>
    /// Applies the "Enable Salary TDS" toggle (F11 → Payroll Statutory; Phase 8 slice 7; RQ-12), mirroring
    /// <see cref="ApplyPt"/>. On enable: turn on §192 salary-TDS via the engine's idempotent
    /// <see cref="PayrollService.EnableSalaryTds"/> (which also turns Payroll Statutory on) and persist. On disable:
    /// <see cref="PayrollService.DisableSalaryTds"/> + persist (per-employee tax declarations are retained, inert).
    /// Any domain error is surfaced to <see cref="SalaryTdsMessage"/> without crashing, and the toggle reverts.
    /// </summary>
    public bool ApplySalaryTds()
    {
        SalaryTdsMessage = null;

        var previousSalaryTds = _company.SalaryTdsEnabled;
        var previousStatutory = _company.PayrollStatutoryEnabled;
        // v64: snapshot the cess rows BEFORE touching them, so a failed Save restores the aggregate exactly. The
        // aggregate is shared, and a half-applied cess rate would be a wrong-money residual left behind by an error.
        var previousCess = _company.IncomeTaxCessRates.ToList();
        if (!TryApplySalaryTdsCess()) { RevertSalaryTdsCess(previousCess); return false; }
        try
        {
            var service = new PayrollService(_company);
            if (SalaryTdsEnabled) service.EnableSalaryTds();
            else service.DisableSalaryTds();
            _storage.Save(_company);
        }
        catch (Exception ex)
        {
            RevertSalaryTdsCess(previousCess);
            // Enable/DisableSalaryTds write the SHARED aggregate before the store is reached, and
            // RevertSalaryTdsToggle re-derives the toggle from Company.SalaryTdsEnabled — so the restore must
            // land first or the revert reads the unpersisted value and is a no-op. See ApplyPf.
            _company.SalaryTdsEnabled = previousSalaryTds;
            _company.PayrollStatutoryEnabled = previousStatutory;
            if (!IsReportableSaveFailure(ex)) throw;
            SalaryTdsMessage = ex.Message;
            RevertSalaryTdsToggle();
            return false;
        }

        // EnableSalaryTds flips Payroll Statutory on — keep the sibling toggle + the config blocks in sync.
        if (PayrollStatutoryEnabled != _company.PayrollStatutoryEnabled)
            PayrollStatutoryEnabled = _company.PayrollStatutoryEnabled;
        var category = SelectedSalarySectionCode?.Code ?? "92B";
        SalaryTdsMessage = SalaryTdsEnabled
            ? $"§192 salary TDS enabled for {_company.Name} (average-rate monthly withholding; deductor {category}; "
              + $"{SalaryTdsPeriodCaptionShort} {SalaryTdsAssessmentYearLabel})."
            : "§192 salary TDS is now OFF for this company. Employee tax declarations are unchanged.";
        OnPropertyChanged(nameof(SalaryTdsDeductorText));
        SalaryTdsCessPercentText = string.Empty;
        SalaryTdsCessEffectiveFromText = string.Empty;
        RefreshSalaryTdsCess();
        _onChanged();
        return true;
    }

    /// <summary>Reverts the <see cref="SalaryTdsEnabled"/> toggle to reflect the company's real (unchanged) state.</summary>
    private void RevertSalaryTdsToggle()
    {
        if (SalaryTdsEnabled != _company.SalaryTdsEnabled) SalaryTdsEnabled = _company.SalaryTdsEnabled;
    }

    /// <summary>Restores the company's dated cess rows to <paramref name="previous"/> after a rejected entry or a
    /// failed Save, so an error never leaves a half-applied rate on a live payroll deduction.</summary>
    private void RevertSalaryTdsCess(List<IncomeTaxCessRate> previous)
    {
        foreach (var r in _company.IncomeTaxCessRates.ToList()) _company.RemoveIncomeTaxCessRate(r);
        foreach (var r in previous) _company.AddIncomeTaxCessRate(r);
        RefreshSalaryTdsCess();
    }

    // =========================================================== Gratuity (Phase 8 slice 9)

    /// <summary>Seeds the Gratuity form from the company's current <see cref="Company.GratuityConfig"/> (defaults for a
    /// never-enrolled company: ₹20,00,000 cap, Basic + DA basis, all-active population).</summary>
    private void LoadGratuityFromCompany()
    {
        var g = _company.GratuityConfig;
        GratuityEnabled = g is not null;
        // "0.##", NOT a (long) cast: the cast TRUNCATES, so a stored ₹7,000.55 (which the paisa store carries fine,
        // and which import or a pre-guard book can leave behind) displayed as "7000" — and the next Ctrl+A accept
        // re-applied that truncated figure over the real one, with no message. "0.##" is lossless for every amount
        // the INTEGER-paisa store can hold (≤ 2 dp), renders a whole rupee with no ".00" tail, and lets the parser
        // refuse the fractional legacy value out loud instead of silently rewriting it.
        GratuityCapText = (g?.CapAmount.Amount ?? GratuityConfig.DefaultCapAmount).ToString("0.##", CultureInfo.InvariantCulture);
        var population = g?.Population ?? GratuityProvisionPopulation.AllActiveEmployees;
        SelectedGratuityPopulation = GratuityPopulations.FirstOrDefault(o => o.Value == population)
                                     ?? GratuityPopulations.FirstOrDefault();
    }

    /// <summary>
    /// Applies the "Enable Gratuity" toggle (F11 → Payroll Statutory; Phase 8 slice 9; RQ-14), mirroring
    /// <see cref="ApplyPf"/>. On enable: enrol the establishment via the engine's idempotent
    /// <see cref="PayrollService.EnableGratuity"/> (the ₹20,00,000 §4(3) cap, Basic + DA basis, the chosen population)
    /// — which also turns Payroll Statutory on — and persist. On disable: clear <see cref="Company.GratuityConfig"/>
    /// and persist (the company is byte-identical to a pre-v37 company, ER-13). A negative / non-numeric cap is
    /// surfaced to <see cref="GratuityMessage"/> without crashing and the toggle reverts to the real company state.
    /// </summary>
    public bool ApplyGratuity()
    {
        GratuityMessage = null;

        if (!GratuityEnabled)
        {
            var configBeforeClear = _company.GratuityConfig;
            _company.GratuityConfig = null; // enrolment cleared; byte-identical to a pre-v37 company (ER-13)
            // The mirror-image divergence: Save is transactional, so the .db still HAS the enrolment — memory must
            // not silently lose it. The restore is passed to TrySave rather than written after it, so it runs on
            // EVERY failure (a locked or read-only .db included), not only on the two types this screen reports;
            // and it lands before RevertGratuityToggle, which re-derives the toggle from _company.GratuityConfig.
            if (!TrySave(m => GratuityMessage = m, () => _company.GratuityConfig = configBeforeClear))
            {
                RevertGratuityToggle();
                return false;
            }
            GratuityMessage = "Gratuity provisioning is now OFF for this company.";
            _onChanged();
            return true;
        }

        if (!TryStatutoryRupees(GratuityCapText, "the gratuity cap",
                "The gratuity cap must be a non-negative whole-rupee amount (e.g. 2000000).",
                out var cap, out var capError))
        {
            GratuityMessage = capError;
            RevertGratuityToggle();
            return false;
        }
        var population = SelectedGratuityPopulation?.Value ?? GratuityProvisionPopulation.AllActiveEmployees;
        var previousConfig = _company.GratuityConfig;
        var previousStatutory = _company.PayrollStatutoryEnabled;
        try
        {
            new PayrollService(_company).EnableGratuity(new Money(cap),
                GratuityWageBasis.BasicAndDearnessAllowance, population);
            _storage.Save(_company);
        }
        catch (Exception ex)
        {
            // EnableGratuity mutates the SHARED aggregate before the store is reached, so a throw from Save (for
            // ANY reason — an unrelated sub-paisa amount elsewhere in the company, an imported config, a .db locked
            // by a second instance) would otherwise leave a config in memory that the rolled-back .db does not
            // have, and every later save of this Company instance would throw — including from the ~99 save sites
            // with no try/catch. The restore is therefore OUTSIDE any type filter (see IsReportableSaveFailure) and
            // BEFORE RevertGratuityToggle(): that helper re-derives the toggle from _company.GratuityConfig, so
            // reverting first would read the poisoned config and leave the toggle ON over it.
            _company.GratuityConfig = previousConfig;
            _company.PayrollStatutoryEnabled = previousStatutory;
            if (!IsReportableSaveFailure(ex)) throw;
            GratuityMessage = ex.Message;
            RevertGratuityToggle();
            return false;
        }

        // EnableGratuity flips Payroll Statutory on — keep the sibling toggle + the config blocks in sync.
        if (PayrollStatutoryEnabled != _company.PayrollStatutoryEnabled)
            PayrollStatutoryEnabled = _company.PayrollStatutoryEnabled;
        var popLabel = population == GratuityProvisionPopulation.VestedOnly ? "vested-only (≥ 5 years)" : "all active employees";
        GratuityMessage = $"Gratuity enabled for {_company.Name} (15 / 26 formula on Basic + DA; cap "
                          + $"₹{IndianFormat.RupeesAlways(cap)}; accrue for {popLabel}).";
        _onChanged();
        return true;
    }

    /// <summary>Reverts the <see cref="GratuityEnabled"/> toggle to reflect the company's real (unchanged) state.</summary>
    private void RevertGratuityToggle()
    {
        var real = _company.GratuityConfig is not null;
        if (GratuityEnabled != real) GratuityEnabled = real;
    }

    // =========================================================== Statutory Bonus (Phase 8 slice 9)

    /// <summary>Seeds the Bonus form from the company's current <see cref="Company.BonusConfig"/> (defaults for a
    /// never-enrolled company: 8.33% rate, ₹7,000 calc ceiling, ₹0 minimum wage, prorate on).</summary>
    private void LoadBonusFromCompany()
    {
        var b = _company.BonusConfig;
        BonusEnabled = b is not null;
        var bp = b?.RateBasisPoints ?? BonusConfig.DefaultRateBasisPoints;
        BonusRatePercentText = (bp / 100m).ToString("0.##", CultureInfo.InvariantCulture);
        // "0.##" rather than a truncating (long) cast — see the matching note in LoadGratuityFromCompany.
        BonusCalculationCeilingText = (b?.CalculationCeiling.Amount ?? BonusConfig.DefaultCalculationCeiling).ToString("0.##", CultureInfo.InvariantCulture);
        BonusMinimumWageText = (b?.MinimumWage.Amount ?? 0m).ToString("0.##", CultureInfo.InvariantCulture);
        BonusProrate = b?.Prorate ?? true;
    }

    /// <summary>
    /// Applies the "Enable Bonus" toggle (F11 → Payroll Statutory; Phase 8 slice 9; RQ-15), mirroring
    /// <see cref="ApplyGratuity"/>. On enable: enrol the establishment via the engine's idempotent
    /// <see cref="PayrollService.EnableStatutoryBonus"/> (the rate clamped to the §10–§11 8.33%–20% band, the §12
    /// ₹7,000 calc ceiling, the state minimum wage, the prorate flag) — which also turns Payroll Statutory on — and
    /// persist. On disable: clear <see cref="Company.BonusConfig"/> and persist (byte-identical, ER-13). A
    /// non-numeric rate / ceiling is surfaced to <see cref="BonusMessage"/> without crashing and the toggle reverts.
    /// </summary>
    public bool ApplyBonus()
    {
        BonusMessage = null;

        if (!BonusEnabled)
        {
            var configBeforeClear = _company.BonusConfig;
            _company.BonusConfig = null; // enrolment cleared; byte-identical to a pre-v37 company (ER-13)
            // The mirror-image divergence — see the matching branch in ApplyGratuity.
            if (!TrySave(m => BonusMessage = m, () => _company.BonusConfig = configBeforeClear))
            {
                RevertBonusToggle();
                return false;
            }
            BonusMessage = "Statutory Bonus is now OFF for this company.";
            _onChanged();
            return true;
        }

        if (!TryParsePercent(BonusRatePercentText, out var percent) || percent < 0m)
        {
            BonusMessage = "The bonus rate must be a percent between 8.33 and 20 (e.g. 8.33).";
            RevertBonusToggle();
            return false;
        }
        if (!TryStatutoryRupees(BonusCalculationCeilingText, "the calculation ceiling",
                "The calculation ceiling must be a non-negative whole-rupee amount (e.g. 7000).",
                out var ceiling, out var ceilingError))
        {
            BonusMessage = ceilingError;
            RevertBonusToggle();
            return false;
        }
        if (!TryStatutoryRupees(BonusMinimumWageText, "the minimum wage",
                "The minimum wage must be a non-negative whole-rupee amount (0 ⇒ ceiling ₹7,000).",
                out var minWage, out var minWageError))
        {
            BonusMessage = minWageError;
            RevertBonusToggle();
            return false;
        }

        // Percent → basis points (100 bp = 1%); the engine clamps to the §10–§11 band on construction.
        var basisPoints = (int)Math.Round(percent * 100m, 0, MidpointRounding.AwayFromZero);
        var previousConfig = _company.BonusConfig;
        var previousStatutory = _company.PayrollStatutoryEnabled;
        try
        {
            new PayrollService(_company).EnableStatutoryBonus(basisPoints, new Money(ceiling), new Money(minWage), BonusProrate);
            _storage.Save(_company);
        }
        catch (Exception ex)
        {
            // Restore the aggregate before reverting the toggle, outside any type filter — see ApplyGratuity.
            _company.BonusConfig = previousConfig;
            _company.PayrollStatutoryEnabled = previousStatutory;
            if (!IsReportableSaveFailure(ex)) throw;
            BonusMessage = ex.Message;
            RevertBonusToggle();
            return false;
        }

        // EnableStatutoryBonus flips Payroll Statutory on — keep the sibling toggle + the config blocks in sync.
        if (PayrollStatutoryEnabled != _company.PayrollStatutoryEnabled)
            PayrollStatutoryEnabled = _company.PayrollStatutoryEnabled;
        var appliedBp = _company.BonusConfig?.RateBasisPoints ?? basisPoints;
        BonusMessage = $"Statutory Bonus enabled for {_company.Name} (rate {(appliedBp / 100m).ToString("0.##", CultureInfo.InvariantCulture)}%; "
                       + $"eligibility ≤ ₹21,000 · calc ceiling ₹{IndianFormat.RupeesAlways(ceiling)}).";
        // Reflect the clamped rate back into the field so the user sees the applied value.
        BonusRatePercentText = (appliedBp / 100m).ToString("0.##", CultureInfo.InvariantCulture);
        _onChanged();
        return true;
    }

    /// <summary>Reverts the <see cref="BonusEnabled"/> toggle to reflect the company's real (unchanged) state.</summary>
    private void RevertBonusToggle()
    {
        var real = _company.BonusConfig is not null;
        if (BonusEnabled != real) BonusEnabled = real;
    }

    /// <summary>
    /// The largest amount these three fields accept: <c>long.MaxValue</c> paisa is ₹92,23,37,20,36,85,47,758.07,
    /// floored to the whole rupee this screen deals in. Anything above it cannot round-trip the INTEGER-paisa
    /// store — and, worse, would make the CONVERSION itself throw rather than the store refuse politely.
    ///
    /// <para><b>DERIVED, never re-typed</b> (drift lock D3). This shipped as the hand-written literal
    /// <c>92_233_720_368_547_758m</c>, which is <see cref="PaisaConversion.MaxStorableRupees"/> floored — the same
    /// value, re-derived by hand, in the very file whose guard <see cref="StorableAmount"/> was extracted from. A
    /// change to the store's carrier would move the shared constant and silently leave this screen behind. The
    /// FLOOR is the part that is genuinely this screen's own: these three fields are whole rupees.
    /// <c>static readonly</c> rather than <c>const</c> because the source is.</para>
    /// </summary>
    private static readonly decimal MaxStatutoryRupees = decimal.Floor(PaisaConversion.MaxStorableRupees);

    /// <summary>
    /// Parses one of the three establishment whole-rupee amounts — the gratuity cap, the bonus calculation ceiling
    /// and the bonus minimum wage — and refuses anything the INTEGER-paisa store could not carry, BEFORE the value
    /// reaches the shared <see cref="Company"/> aggregate. This is the front-line half of the division of labour
    /// <see cref="Money.IsPaisaExact"/> documents: a domain boundary rejects a sub-paisa amount up front with a
    /// clean message "instead of letting the paisa store raise a raw persistence exception" — the store writes all
    /// three through the throwing <c>Paisa.FromDecimal</c>.
    ///
    /// <para><b>It also makes the name honest.</b> The two cap/ceiling property docs
    /// (<see cref="GratuityCapText"/>, <see cref="BonusCalculationCeilingText"/>), the minimum-wage doc
    /// (<see cref="BonusMinimumWageText"/>) and all three error messages say <b>whole rupees</b>; the three XAML
    /// placeholders do NOT — they are example values ("2000000 (₹20,00,000 §4(3) default)" and friends), and the
    /// domain counterpart <see cref="BonusConfig.MinimumWage"/> validates only <c>&lt; 0m</c>, so a fractional
    /// minimum wage is domain-legal. The contract rests on the docs and the messages, not on the placeholders. A
    /// fractional figure is refused here rather than accepted, truncated on the next load, and silently re-applied
    /// at a different value by <see cref="AcceptStatutoryConfig"/>.</para>
    ///
    /// <para><paramref name="invalidMessage"/> is the field's own existing non-negative-whole-rupee message, reused
    /// verbatim so the non-numeric / negative / fractional wording is one and the same; the sub-paisa and
    /// too-large branches have their own text, naming the field the way the on-screen caption does.</para>
    /// </summary>
    private static bool TryStatutoryRupees(
        string? text, string fieldLabel, string invalidMessage, out decimal value, out string? error)
    {
        error = null;
        if (!TryParseWholeRupees(text, out value) || value < 0m)
        {
            error = invalidMessage;
            value = 0m;
            return false;
        }
        // MAGNITUDE FIRST, and above every other branch, because the branches below THEMSELVES throw on a big
        // enough decimal: the paisa predicate scales by a hundred (which overflows past decimal.MaxValue ÷ 100),
        // and the store's conversion then narrows to long (which overflows past long.MaxValue paisa — a 17-digit
        // rupee figure is enough). Both raise OverflowException, an ArithmeticException that no filter here treats
        // as a domain refusal, so without this branch a pasted 17-digit figure escaped the screen entirely: the
        // aggregate kept the enrolment and the accept crashed. A refusal has to be a message.
        if (value > MaxStatutoryRupees)
        {
            error = $"'{text}' is too large for {fieldLabel} (the most that can be stored is "
                  + $"₹{IndianFormat.RupeesAlways(MaxStatutoryRupees)}).";
            value = 0m;
            return false;
        }
        if (!new Money(value).IsPaisaExact)
        {
            error = $"'{text}' is finer than a paisa for {fieldLabel} (enter at most two decimal places).";
            value = 0m;
            return false;
        }
        // …and it must be a WHOLE rupee, which the three property docs and the three messages reused above already
        // say. A fractional-but-paisa-exact figure was accepted and stored, then rendered back through a truncating
        // cast, so the next keyboard accept re-applied the truncated value and silently rewrote the establishment's
        // own figure. NB this branch must stay BELOW the paisa branch: a sub-paisa amount deserves the specific
        // "finer than a paisa" message, not this one. The whole-rupee test is `% 1m` and the sub-paisa test is
        // Money.IsPaisaExact; do NOT re-implement either by scaling to paisa and testing for a truncation
        // remainder, which is what OneRuleDriftLockTests.PaisaScalingAndTheSubPaisaTestNeverCoexistOutsideTheOneHome
        // forbids outside PaisaConversion.cs — and this file already trips the first half of that lock.
        if (value % 1m != 0m)
        {
            error = invalidMessage;
            value = 0m;
            return false;
        }
        return true;
    }

    /// <summary>
    /// Parses a whole-rupee amount, tolerating <b>grouping</b> commas ("20,00,000"); false on a non-numeric value.
    ///
    /// <para><b>A comma that cannot be a grouping separator is REFUSED, not stripped.</b> Blanket-stripping every
    /// comma read a decimal comma as a group separator and multiplied the figure by a hundred without a word:
    /// "7000,55" became 700055 and the establishment's ₹7,000.55 was stored as ₹7,00,055.00. The group that
    /// follows the LAST comma is exactly three digits in every convention this app renders — Indian 2-2-3 and the
    /// invariant 3-3-3 alike — so a shorter trailing group is a decimal comma and the parse fails instead.</para>
    /// </summary>
    private static bool TryParseWholeRupees(string? text, out decimal value)
    {
        value = 0m;
        var trimmed = (text ?? string.Empty).Trim();
        var lastComma = trimmed.LastIndexOf(',');
        if (lastComma >= 0)
        {
            var stop = trimmed.IndexOf('.', lastComma + 1);
            var lastGroup = stop < 0 ? trimmed[(lastComma + 1)..] : trimmed[(lastComma + 1)..stop];
            if (lastGroup.Length != 3 || !lastGroup.All(char.IsAsciiDigit)) return false;
        }
        return decimal.TryParse(trimmed.Replace(",", string.Empty),
            NumberStyles.Number, CultureInfo.InvariantCulture, out value);
    }

    /// <summary>Parses a percent value (e.g. "8.33"); false on a non-numeric value.</summary>
    private static bool TryParsePercent(string? text, out decimal value) =>
        decimal.TryParse((text ?? string.Empty).Trim(),
            NumberStyles.Number, CultureInfo.InvariantCulture, out value);

    /// <summary>
    /// Applies the "Define type of component for BOM" F12 toggle to the live company (RQ-10) and persists, so the
    /// By-Product/Co-Product/Scrap line-type picker on the BOM master surfaces (or hides) immediately.
    /// </summary>
    partial void OnDefineBomComponentTypeChanged(bool value)
    {
        var previous = _company.DefineBomComponentType;
        _company.DefineBomComponentType = value;
        try
        {
            _storage.Save(_company);
        }
        catch (Exception ex)
        {
            // Restore FIRST — see the matching note in OnPayrollEnabledChanged; without it the comparison below
            // is a guaranteed no-op and the aggregate keeps a flag the .db does not have.
            _company.DefineBomComponentType = previous;
            if (!IsReportableSaveFailure(ex)) throw;
            Message = ex.Message;
            if (DefineBomComponentType != _company.DefineBomComponentType)
                DefineBomComponentType = _company.DefineBomComponentType;
            return;
        }
        _onChanged();
    }

    /// <summary>
    /// v67 census 3.7 (BF-4): applies the "Allow storage of materials" F12 switch to the live company and
    /// persists, so the Godown master's gated field appears (or disappears) the next time that screen is
    /// opened. 🔴 Without this handler the switch is decorative and the field it gates is unreachable, which
    /// is exactly the state v67 shipped in.
    /// </summary>
    partial void OnConfigAllowStorageOfMaterialsChanged(bool value)
    {
        var previous = _company.ConfigAllowStorageOfMaterials;
        _company.ConfigAllowStorageOfMaterials = value;
        try
        {
            _storage.Save(_company);
        }
        catch (Exception ex)
        {
            // Restore FIRST — see the matching note in OnDefineBomComponentTypeChanged; without it the
            // comparison below is a guaranteed no-op and the aggregate keeps a flag the .db does not have.
            _company.ConfigAllowStorageOfMaterials = previous;
            if (!IsReportableSaveFailure(ex)) throw;
            Message = ex.Message;
            if (ConfigAllowStorageOfMaterials != _company.ConfigAllowStorageOfMaterials)
                ConfigAllowStorageOfMaterials = _company.ConfigAllowStorageOfMaterials;
            return;
        }
        _onChanged();
    }

    /// <summary>
    /// v67 census 3.7 (BF-4): applies the "Use address for Locations" F12 switch to the live company and
    /// persists, so the Godown master's Address box appears (or disappears) the next time that screen is
    /// opened. Same contract as <see cref="OnConfigAllowStorageOfMaterialsChanged"/>.
    /// </summary>
    partial void OnConfigUseAddressForLocationsChanged(bool value)
    {
        var previous = _company.ConfigUseAddressForLocations;
        _company.ConfigUseAddressForLocations = value;
        try
        {
            _storage.Save(_company);
        }
        catch (Exception ex)
        {
            _company.ConfigUseAddressForLocations = previous;
            if (!IsReportableSaveFailure(ex)) throw;
            Message = ex.Message;
            if (ConfigUseAddressForLocations != _company.ConfigUseAddressForLocations)
                ConfigUseAddressForLocations = _company.ConfigUseAddressForLocations;
            return;
        }
        _onChanged();
    }

    /// <summary>
    /// Applies the toggle: on Enable, pre-validate the GSTIN + Home State, then call the engine's
    /// <see cref="GstService.EnableGst"/> (idempotent) and persist; on disable, clear
    /// <see cref="GstConfig.Enabled"/> and persist. Any domain error is surfaced to <see cref="Message"/>
    /// without crashing the UI, and the toggle reverts to reflect the real (unchanged) company state.
    /// </summary>
    public bool Apply()
    {
        Message = null;

        if (!GstEnabled)
        {
            // Turn GST off: keep the (already-seeded) config/tax ledgers but mark it disabled, and persist.
            if (_company.Gst is { } existing)
            {
                var previousEnabled = existing.Enabled;
                existing.Enabled = false;
                // The mirror-image divergence — see the matching branch in ApplyGratuity. Save is transactional, so
                // the .db still HAS the enrolment; memory must not silently lose it, or the rest of the session
                // computes with GST off over a book that has it on. The restore is passed to TrySave rather than
                // written after it, so it runs on EVERY failure (a locked or read-only .db included) and lands
                // before RevertToggle(), which re-derives the toggle from the very flag being restored.
                if (!TrySave(m => Message = m, () => existing.Enabled = previousEnabled))
                {
                    RevertToggle();
                    return false;
                }
            }
            RefreshTaxLedgers();
            Message = "GST is now OFF for this company. Existing masters are unchanged.";
            _onChanged();
            return true;
        }

        // Enabling — pre-validate BEFORE the engine so a bad value is a friendly message, not a crash.
        var gstin = Domain_Normalize(Gstin);
        var gstinOrNull = string.IsNullOrEmpty(gstin) ? null : gstin;

        if (gstinOrNull is null)
        {
            Message = "A GSTIN is required to enable GST (Regular registration).";
            RevertToggle();
            return false;
        }
        if (!Apex.Ledger.Domain.Gstin.IsValid(gstinOrNull))
        {
            Message = $"'{gstinOrNull}' is not a valid GSTIN (15 chars = state code + PAN + entity + 'Z' + checksum).";
            RevertToggle();
            return false;
        }
        if (HomeState is null)
        {
            Message = "Pick the Home State/UT (the supplier place of supply) to enable GST.";
            RevertToggle();
            return false;
        }

        // Census 3.13 — build the company rung HERE, with the other pre-validations, and BEFORE the first write to
        // `config` below. On an already-enabled company `config` IS _company.Gst, so a malformed rate discovered
        // after those writes would already have landed on the shared aggregate; refusing up here means a bad HSN or
        // a bad rate leaves the company byte-identical. MasterGstBlockEditor.TryBuild ends in
        // MasterGstDetails.EnsureValid, the same validator the canonical importer and GstConfig.EnsureValid use.
        if (!CompanyGst.TryBuild(out var companyDefaultGst, out var companyGstError))
        {
            Message = companyGstError;
            RevertToggle();
            return false;
        }

        var config = _company.Gst ?? new GstConfig();
        // Capture BEFORE the six in-place writes below. On an ALREADY-ENABLED company `config` IS _company.Gst, so
        // those writes land on the shared aggregate before the store is ever reached — the same shape as ApplyPt's
        // SetProfessionalTaxState. HomeStateCode is what makes this a wrong-FIGURES divergence rather than a stale
        // flag: it decides intra- vs inter-state supply, i.e. CGST+SGST versus IGST on every invoice for the rest
        // of the session, and a failed save otherwise left the session on a state the book does not have.
        var previousGst = _company.Gst;
        var previousGstFields = previousGst is null ? default : CaptureGstFields(previousGst);
        // EnableGst also AUTO-CREATES the six tax ledgers + Round Off — or re-tags and RELOCATES same-named ledgers
        // the user pre-created (GstService.EnsureTaxLedger). Putting the config reference back leaves all of that
        // behind, so the ledger collection is snapshotted too.
        var ledgersBefore = SnapshotLedgers();
        config.Gstin = gstinOrNull;
        config.HomeStateCode = HomeState.Code;
        config.RegistrationType = (RegistrationType ?? RegistrationTypes.First()).Value;
        config.Periodicity = (Periodicity ?? Periodicities.First()).Value;

        // Composition (Phase 9 slice 3; RQ-4): a Composition registration carries the sub-type (drives the tax-on-turnover
        // rate + base) + an advisory CMP-02 opt-in date. The engine's EnsureValid fails-fast when Composition has no
        // sub-type — the try/catch below surfaces it gracefully. A non-composition registration clears both (ER-13).
        if (config.RegistrationType == GstRegistrationType.Composition)
        {
            config.CompositionSubType = (SelectedCompositionSubType ?? CompositionSubTypes.First()).Value;
            config.CompositionOptInDate = TryParseIsoDate(CompositionOptInDateText);
        }
        else
        {
            config.CompositionSubType = null;
            config.CompositionOptInDate = null;
        }

        // Census 3.13 — the company rung. `null` when the operator left "Set/Alter GST Details" off, which is the
        // correct reading of "this company declares no default": a rung that is ABSENT from the walk, never an
        // empty block the resolver would stop at with nothing to say. It is also what every pre-v51 book reads as,
        // so a company that never touches this block stays byte-identical (ER-13).
        config.DefaultGst = companyDefaultGst;
        // Census 6.4 (iii): the two source orders. Written with the other in-place fields, so the capture above and
        // RestoreGstFields put them back on a failed save (a wrong order re-rates and re-classifies every new line).
        config.SourceOfGstRate = (SelectedSourceOfGstRate ?? SourceOptions[0]).Value;
        config.SourceOfHsnSacDetails = (SelectedSourceOfHsnSac ?? SourceOptions[0]).Value;

        try
        {
            var service = new GstService(_company);
            service.EnableGst(config);           // idempotent: seeds slabs + auto-creates the 6 tax ledgers
            _storage.Save(_company);
        }
        catch (Exception ex)
        {
            // EnableGst mutates the SHARED aggregate before the store is reached — see the matching note in
            // ApplyGratuity. The restore is OUTSIDE any type filter (see IsReportableSaveFailure) and BEFORE
            // RevertToggle(), which re-derives the toggle from _company.GstEnabled, i.e. from the config being
            // restored: reverting first would read the poisoned config and leave the toggle ON over it.
            _company.Gst = previousGst;
            if (previousGst is not null) RestoreGstFields(previousGst, previousGstFields);
            RestoreLedgers(ledgersBefore);
            if (!IsReportableSaveFailure(ex)) throw;
            Message = ex.Message;
            RevertToggle();
            return false;
        }

        RefreshTaxLedgers();
        Message = IsComposition
            ? $"GST enabled for {_company.Name} as a Composition dealer ({SelectedCompositionSubType?.Value}). "
              + "Sales issue a Bill of Supply (no tax collected); file CMP-08 (quarterly) + GSTR-4 (annual)."
            : $"GST enabled for {_company.Name}. {TaxLedgers.Count} tax ledgers ready; slabs 0/5/18/40 seeded.";
        _onChanged();
        return true;
    }

    /// <summary>Parses an ISO (yyyy-MM-dd) date; <c>null</c> for a blank or unparseable value (advisory only).</summary>
    private static DateOnly? TryParseIsoDate(string? text)
    {
        var s = (text ?? string.Empty).Trim();
        if (s.Length == 0) return null;
        // WI-5: shared DAY-FIRST parse (was a bare InvariantCulture parse — the MM/dd misread).
        return ApexDate.TryParse(s, out var d) ? d : null;
    }

    /// <summary>Reverts the <see cref="GstEnabled"/> toggle to reflect the company's real (unchanged) state.</summary>
    private void RevertToggle()
    {
        var real = _company.GstEnabled;
        if (GstEnabled != real) GstEnabled = real;
    }

    /// <summary>Rebuilds the created-tax-ledgers confirmation list from the company's Duties &amp; Taxes ledgers.</summary>
    private void RefreshTaxLedgers()
    {
        TaxLedgers.Clear();
        if (_company.Gst is null) return;

        // The six GST tax ledgers (tagged by classification) + the Round-Off ledger.
        var rows = new List<GstTaxLedgerRow>();
        foreach (var l in _company.Ledgers.Where(l => l.GstClassification is not null))
        {
            var under = _company.FindGroup(l.GroupId)?.Name ?? "—";
            rows.Add(new GstTaxLedgerRow { Name = l.Name, Under = under });
        }
        if (_company.FindLedgerByName(GstService.RoundOffLedgerName) is { } ro)
            rows.Add(new GstTaxLedgerRow { Name = ro.Name, Under = _company.FindGroup(ro.GroupId)?.Name ?? "—" });

        foreach (var r in rows.OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase))
            TaxLedgers.Add(r);
    }

    // =========================================================== TDS / TCS (Phase 7 slice 1)

    /// <summary>
    /// Applies the "Enable TDS" toggle (F11; Phase 7 slice 1), mirroring <see cref="Apply"/>. On enable:
    /// pre-validate the TAN (required, structural) and the responsible-person PAN (when set), then call the
    /// engine's <see cref="TdsTcsService.EnableTds"/> (idempotent — seeds the Nature-of-Payment masters +
    /// auto-creates "TDS Payable" under Duties &amp; Taxes) and persist. On disable: clear
    /// <see cref="TdsConfig.Enabled"/> and persist (masters retained, inert). Any domain error is surfaced to
    /// <see cref="TdsMessage"/> without crashing, and the toggle reverts to the real company state.
    /// </summary>
    public bool ApplyTds()
    {
        TdsMessage = null;

        if (!TdsEnabled)
        {
            if (_company.Tds is { } existing)
            {
                var previousEnabled = existing.Enabled;
                existing.Enabled = false;
                // TrySave already carried the widened filter here; what it never carried was the RESTORE, so a
                // failed disable left memory with TDS off over a book that still has it on. See ApplyGratuity.
                if (!TrySave(m => TdsMessage = m, () => existing.Enabled = previousEnabled))
                {
                    RevertTdsToggle();
                    return false;
                }
            }
            RefreshTdsTcsLedgers();
            TdsMessage = "TDS is now OFF for this company. Existing masters are unchanged.";
            _onChanged();
            return true;
        }

        var tan = Apex.Ledger.Domain.Tan.Normalize(Tan);
        if (string.IsNullOrEmpty(tan))
        {
            TdsMessage = "A TAN is required to enable TDS (10 chars, e.g. MUMA12345B).";
            RevertTdsToggle();
            return false;
        }
        if (!Apex.Ledger.Domain.Tan.IsValid(tan))
        {
            TdsMessage = $"'{tan}' is not a valid TAN (4 letters + 5 digits + 1 letter, e.g. MUMA12345B).";
            RevertTdsToggle();
            return false;
        }
        var pan = NormalizePanOrNull(ResponsiblePersonPan);
        if (pan is not null && !Pan.IsValid(pan))
        {
            TdsMessage = $"'{pan}' is not a valid PAN (5 letters + 4 digits + 1 letter, e.g. AAPFU0939F).";
            RevertTdsToggle();
            return false;
        }

        var config = _company.Tds ?? new TdsConfig();
        // Capture BEFORE WriteDeductorIdentity: on an already-enabled company `config` IS _company.Tds, so its eight
        // identity writes land on the shared aggregate before the store is reached (the ApplyPt shape again).
        var previousTds = _company.Tds;
        var previousTdsIdentity = previousTds is null ? default : CaptureIdentity(previousTds);
        // …and the COLLECTOR side with it. SyncSharedIdentityToTcs rewrites the live TcsConfig's TAN + responsible
        // person IN PLACE, so a failed TDS enable otherwise left the 27EQ side of the session filing under a TAN the
        // book does not hold — a silent wrong-identity divergence in a screen the user never touched.
        var previousTcs = _company.Tcs;
        var previousTcsIdentity = previousTcs is null ? default : CaptureIdentity(previousTcs);
        // EnableTds also auto-creates "TDS Payable" — or re-tags AND RELOCATES a same-named ledger the user
        // pre-created (TdsTcsService.EnsurePayableLedger moves it under Duties & Taxes unconditionally).
        var ledgersBefore = SnapshotLedgers();
        WriteDeductorIdentity(config, tan, pan);

        try
        {
            new TdsTcsService(_company).EnableTds(config);
            SyncSharedIdentityToTcs(tan, pan);   // keep 27EQ under the same TAN if TCS is already on
            _storage.Save(_company);
        }
        catch (Exception ex)
        {
            // Restore unconditionally and BEFORE RevertTdsToggle(), which re-derives the toggle from
            // _company.TdsEnabled — see the matching note in ApplyGratuity.
            _company.Tds = previousTds;
            if (previousTds is not null) RestoreIdentity(previousTds, previousTdsIdentity);
            if (previousTcs is not null) RestoreIdentity(previousTcs, previousTcsIdentity);
            RestoreLedgers(ledgersBefore);
            if (!IsReportableSaveFailure(ex)) throw;
            TdsMessage = ex.Message;
            RevertTdsToggle();
            return false;
        }

        RefreshTdsTcsLedgers();
        TdsMessage = $"TDS enabled for {_company.Name}. {_company.NaturesOfPayment.Count} Nature-of-Payment "
                     + "masters seeded; TDS Payable ledger ready under Duties & Taxes.";
        _onChanged();
        return true;
    }

    /// <summary>
    /// Applies the "Enable TCS" toggle (F11; Phase 7 slice 1), the TCS mirror of <see cref="ApplyTds"/>: on
    /// enable, pre-validate TAN + PAN, call <see cref="TdsTcsService.EnableTcs"/> (seeds Nature-of-Goods §206C
    /// masters + auto-creates "TCS Payable") and persist; on disable, clear <see cref="TcsConfig.Enabled"/>.
    /// </summary>
    public bool ApplyTcs()
    {
        TcsMessage = null;

        if (!TcsEnabled)
        {
            if (_company.Tcs is { } existing)
            {
                var previousEnabled = existing.Enabled;
                existing.Enabled = false;
                // The restore TrySave never received here either — see the matching branch in ApplyTds.
                if (!TrySave(m => TcsMessage = m, () => existing.Enabled = previousEnabled))
                {
                    RevertTcsToggle();
                    return false;
                }
            }
            RefreshTdsTcsLedgers();
            TcsMessage = "TCS is now OFF for this company. Existing masters are unchanged.";
            _onChanged();
            return true;
        }

        var tan = Apex.Ledger.Domain.Tan.Normalize(Tan);
        if (string.IsNullOrEmpty(tan))
        {
            TcsMessage = "A TAN is required to enable TCS (a collector uses the same TAN as a deductor).";
            RevertTcsToggle();
            return false;
        }
        if (!Apex.Ledger.Domain.Tan.IsValid(tan))
        {
            TcsMessage = $"'{tan}' is not a valid TAN (4 letters + 5 digits + 1 letter, e.g. MUMA12345B).";
            RevertTcsToggle();
            return false;
        }
        var pan = NormalizePanOrNull(ResponsiblePersonPan);
        if (pan is not null && !Pan.IsValid(pan))
        {
            TcsMessage = $"'{pan}' is not a valid PAN (5 letters + 4 digits + 1 letter, e.g. AAPFU0939F).";
            RevertTcsToggle();
            return false;
        }

        var config = _company.Tcs ?? new TcsConfig();
        // The exact mirror of ApplyTds's capture — including the DEDUCTOR side, because SyncSharedIdentityToTds
        // rewrites the live TdsConfig's identity in place. See the notes there.
        var previousTcs = _company.Tcs;
        var previousTcsIdentity = previousTcs is null ? default : CaptureIdentity(previousTcs);
        var previousTds = _company.Tds;
        var previousTdsIdentity = previousTds is null ? default : CaptureIdentity(previousTds);
        var ledgersBefore = SnapshotLedgers();
        WriteCollectorIdentity(config, tan, pan);

        try
        {
            new TdsTcsService(_company).EnableTcs(config);
            SyncSharedIdentityToTds(tan, pan);   // keep 26Q under the same TAN if TDS is already on
            _storage.Save(_company);
        }
        catch (Exception ex)
        {
            _company.Tcs = previousTcs;
            if (previousTcs is not null) RestoreIdentity(previousTcs, previousTcsIdentity);
            if (previousTds is not null) RestoreIdentity(previousTds, previousTdsIdentity);
            RestoreLedgers(ledgersBefore);
            if (!IsReportableSaveFailure(ex)) throw;
            TcsMessage = ex.Message;
            RevertTcsToggle();
            return false;
        }

        RefreshTdsTcsLedgers();
        TcsMessage = $"TCS enabled for {_company.Name}. {_company.NaturesOfGoods.Count} Nature-of-Goods (§206C) "
                     + "masters seeded; TCS Payable ledger ready under Duties & Taxes.";
        _onChanged();
        return true;
    }

    /// <summary>
    /// Commits the whole <b>Statutory Configuration</b> (F11) page from a single keyboard accept (Ctrl+A / Enter,
    /// both routed through <c>ActivateSelected</c>), mirroring Tally where F11 features are accepted via Ctrl+A/Enter.
    /// Applies the GST config (as before), then commits the "Enable TDS" / "Enable TCS" toggles whenever they differ
    /// from the company's persisted state — so a keyboard-driven user who toggles Enable TDS/TCS gets it applied
    /// without reaching for the mouse, matching the auto-applying sibling feature toggles on the same panel. An
    /// unchanged toggle is left untouched (no spurious re-seed, no message), so a neither-enabled company stays
    /// byte-identical (ER-13). Toggling on still reveals the TAN/deductor block first; the accept commits it (and
    /// <see cref="ApplyTds"/>/<see cref="ApplyTcs"/> revert the toggle on a bad TAN/PAN, exactly as the button does).
    /// </summary>
    public void AcceptStatutoryConfig()
    {
        Apply();
        if (TdsEnabled != _company.TdsEnabled)
            ApplyTds();
        if (TcsEnabled != _company.TcsEnabled)
            ApplyTcs();
        // Commit the PF enrolment whenever the toggle differs from the persisted state (or PF is on, to persist
        // edited rate/code/cap), mirroring the auto-applying sibling feature toggles on the same panel.
        if (ShowPfConfig && (PfEnabled != (_company.PfConfig is not null) || PfEnabled))
            ApplyPf();
        // Commit the ESI enrolment on the same rule (toggle changed, or ESI on to persist an edited employer code).
        if (ShowEsiConfig && (EsiEnabled != (_company.EsiConfig is not null) || EsiEnabled))
            ApplyEsi();
        // Commit the PT enrolment on the same rule (toggle changed, or PT on to persist an edited state / enrolment no.).
        if (ShowPtConfig && (PtEnabled != (_company.PtConfig is not null) || PtEnabled))
            ApplyPt();
        // Commit the §192 salary-TDS switch whenever the toggle differs from the persisted state.
        if (ShowSalaryTdsConfig && SalaryTdsEnabled != _company.SalaryTdsEnabled)
            ApplySalaryTds();
        // Commit the Gratuity enrolment (toggle changed, or gratuity on to persist an edited cap / population).
        if (ShowGratuityConfig && (GratuityEnabled != (_company.GratuityConfig is not null) || GratuityEnabled))
            ApplyGratuity();
        // Commit the Bonus enrolment (toggle changed, or bonus on to persist an edited rate / ceiling / prorate).
        if (ShowBonusConfig && (BonusEnabled != (_company.BonusConfig is not null) || BonusEnabled))
            ApplyBonus();
    }

    /// <summary>
    /// Persists the company, surfacing the failure via <paramref name="setMessage"/>; false on failure.
    ///
    /// <para><paramref name="restore"/> puts the shared aggregate back and runs on <b>every</b> failure, whatever
    /// type threw — see <see cref="IsReportableSaveFailure"/> for why a type filter must never be what decides
    /// whether the rollback happens. It runs BEFORE the message and before the caller's toggle-revert, because
    /// those revert helpers re-derive the toggle from the very field being restored.</para>
    /// </summary>
    private bool TrySave(Action<string> setMessage, Action? restore = null)
    {
        try
        {
            _storage.Save(_company);
            return true;
        }
        catch (Exception ex)
        {
            restore?.Invoke();
            if (!IsReportableSaveFailure(ex)) throw;
            setMessage(ex.Message);
            return false;
        }
    }

    /// <summary>
    /// Whether a failure raised while mutating-and-persisting the company is one this screen reports as a message
    /// rather than letting it crash the app.
    ///
    /// <para><b>Why this exists rather than an inline <c>when (ex is InvalidOperationException or
    /// ArgumentException)</c> filter.</b> That filter — the shape every Apply* method on this page used — decided
    /// two unrelated things at once: whether to show a message AND whether the rollback ran at all. Three ordinary
    /// operational failures fall outside it and so silently skipped the rollback: <see cref="DbException"/>
    /// (<c>SqliteException</c> — SQLITE_BUSY from a second instance holding the write lock, SQLITE_READONLY,
    /// SQLITE_FULL; <c>SqliteCompanyStore</c> contains no catch blocks of its own, so these propagate raw),
    /// <see cref="IOException"/> / <see cref="UnauthorizedAccessException"/> from opening the company file, and
    /// <see cref="OverflowException"/> from an amount past what INTEGER paisa can carry — an
    /// <see cref="ArithmeticException"/>, not an <see cref="ArgumentException"/>. The two concerns are now
    /// separated: the caller restores unconditionally, and only the message/crash decision consults this list.</para>
    /// </summary>
    /// <remarks>
    /// The list itself moved to <see cref="SaveFailure.IsReportable"/> when the Budget, Salary-Details and
    /// Pay-Head masters needed the same decision (slice S2b) — three more copies of a six-type list is the
    /// divergence this campaign removes. This name stays because eighteen call sites and this doc comment are
    /// what make the rule readable at each catch.
    /// </remarks>
    private static bool IsReportableSaveFailure(Exception ex) => SaveFailure.IsReportable(ex);

    // =========================================================== rollback capture (see TrySave / IsReportableSaveFailure)
    //
    // Three shapes of aggregate mutation on this screen cannot be undone by putting a reference back, because the
    // mutation is IN PLACE on an object the capture points at, or is an addition to a collection the capture does not
    // own. Each has its own capture/restore pair below, used by Apply / ApplyTds / ApplyTcs.
    //
    // ⚠️ ONE residue is deliberately NOT covered, and is recorded rather than papered over: EnableGst seeds
    // GstConfig.RateSlabs, and EnableTds/EnableTcs seed the Nature-of-Payment / Nature-of-Goods masters, both only
    // WHEN THE LIST IS EMPTY, and both collections are add-only (no public remove). It is unreachable as a
    // divergence: a company whose config is non-null was enabled through this same path and therefore already has
    // them (so nothing is added), and a company whose config was null has its config restored to null here — which
    // orphans the object the seeds went into. If a public remove ever appears, close it.

    /// <summary>The <see cref="GstConfig"/> fields <see cref="Apply"/> overwrites IN PLACE before persisting.</summary>
    private readonly record struct GstFields(
        bool Enabled, string? Gstin, string? HomeStateCode, GstRegistrationType Registration,
        GstReturnPeriodicity Periodicity, CompositionSubType? SubType, DateOnly? OptInDate,
        MasterGstDetails? DefaultGst, GstDetailSource RateSource, GstDetailSource HsnSource);

    private static GstFields CaptureGstFields(GstConfig c) => new(
        c.Enabled, c.Gstin, c.HomeStateCode, c.RegistrationType, c.Periodicity,
        c.CompositionSubType, c.CompositionOptInDate, c.DefaultGst, c.SourceOfGstRate, c.SourceOfHsnSacDetails);

    private static void RestoreGstFields(GstConfig c, GstFields f)
    {
        c.Enabled = f.Enabled;
        c.Gstin = f.Gstin;
        c.HomeStateCode = f.HomeStateCode;          // the wrong-FIGURES one: intra- vs inter-state supply
        c.RegistrationType = f.Registration;
        c.Periodicity = f.Periodicity;
        c.CompositionSubType = f.SubType;
        c.CompositionOptInDate = f.OptInDate;
        // Census 3.13 — the company rung is a wrong-FIGURES field too, for the same reason HomeStateCode is: it is
        // the last rung of the rate walk, so a default left live in memory after a FAILED save re-rates every new
        // line no other rung answered, for the rest of the session, over a book that does not have it. Capturing
        // and restoring the REFERENCE is sufficient and is the right granularity: Apply only ever ASSIGNS a freshly
        // built MasterGstDetails to config.DefaultGst (TryBuild constructs a new one every call) and never mutates
        // the existing instance in place, so the old object cannot have been touched.
        c.DefaultGst = f.DefaultGst;
        // Census 6.4 (iii): the two source orders are wrong-FIGURES fields as well — one picks the rate every new
        // line resolves, the other the HSN every document files.
        c.SourceOfGstRate = f.RateSource;
        c.SourceOfHsnSacDetails = f.HsnSource;
    }

    /// <summary>
    /// The shared deductor/collector identity <see cref="WriteDeductorIdentity"/> / <see cref="WriteCollectorIdentity"/>
    /// overwrite IN PLACE — captured as one record rather than nine hand-copied locals per call site, because a
    /// hand-copied field list is exactly where a field gets forgotten.
    /// </summary>
    private readonly record struct StatutoryIdentity(
        bool Enabled, string? Tan, DeductorType Party, string? Name, string? Pan,
        string? Designation, string? Address, bool Surcharge, bool Cess);

    private static StatutoryIdentity CaptureIdentity(TdsConfig c) => new(
        c.Enabled, c.Tan, c.DeductorType, c.ResponsiblePersonName, c.ResponsiblePersonPan,
        c.ResponsiblePersonDesignation, c.ResponsiblePersonAddress, c.SurchargeApplicable, c.CessApplicable);

    private static StatutoryIdentity CaptureIdentity(TcsConfig c) => new(
        c.Enabled, c.Tan, c.CollectorType, c.ResponsiblePersonName, c.ResponsiblePersonPan,
        c.ResponsiblePersonDesignation, c.ResponsiblePersonAddress, c.SurchargeApplicable, c.CessApplicable);

    private static void RestoreIdentity(TdsConfig c, StatutoryIdentity s)
    {
        c.Enabled = s.Enabled;
        c.Tan = s.Tan;
        c.DeductorType = s.Party;
        c.ResponsiblePersonName = s.Name;
        c.ResponsiblePersonPan = s.Pan;
        c.ResponsiblePersonDesignation = s.Designation;
        c.ResponsiblePersonAddress = s.Address;
        c.SurchargeApplicable = s.Surcharge;
        c.CessApplicable = s.Cess;
    }

    private static void RestoreIdentity(TcsConfig c, StatutoryIdentity s)
    {
        c.Enabled = s.Enabled;
        c.Tan = s.Tan;
        c.CollectorType = s.Party;
        c.ResponsiblePersonName = s.Name;
        c.ResponsiblePersonPan = s.Pan;
        c.ResponsiblePersonDesignation = s.Designation;
        c.ResponsiblePersonAddress = s.Address;
        c.SurchargeApplicable = s.Surcharge;
        c.CessApplicable = s.Cess;
    }

    /// <summary>What one ledger carried before an enable that can create, re-tag or relocate ledgers.</summary>
    private readonly record struct LedgerState(
        Apex.Ledger.Domain.Ledger Ledger, Guid GroupId,
        LedgerGstClassification? Gst, TdsTcsLedgerKind? TdsTcs);

    /// <summary>
    /// Snapshots the ledger collection ahead of <c>EnableGst</c> / <c>EnableTds</c> / <c>EnableTcs</c>, which
    /// auto-create the six GST tax ledgers + Round Off / the TDS/TCS payable — and, when a same-named ledger already
    /// exists, instead TAG it in place. All three are aggregate mutations a config-reference rollback would leave
    /// behind. <b>The two tag paths differ and both are covered:</b> <c>EnsureTaxLedger</c> stamps
    /// <c>GstClassification</c> and relocates only a ledger whose group is unset, while <c>EnsurePayableLedger</c>
    /// stamps <c>TdsTcsClassification</c> and relocates under Duties &amp; Taxes <i>unconditionally</i> — hence
    /// both the classification and the <c>GroupId</c> are captured.
    /// </summary>
    private List<LedgerState> SnapshotLedgers() => _company.Ledgers
        .Select(l => new LedgerState(l, l.GroupId, l.GstClassification, l.TdsTcsClassification))
        .ToList();

    /// <summary>Puts the group + classifications back on the ledgers that were edited, and drops the ones added.</summary>
    private void RestoreLedgers(List<LedgerState> snapshot)
    {
        foreach (var s in snapshot)
        {
            s.Ledger.GroupId = s.GroupId;
            s.Ledger.GstClassification = s.Gst;
            s.Ledger.TdsTcsClassification = s.TdsTcs;
        }

        // Identity, not value: an auto-created ledger is a brand-new object, and nothing has posted against it yet.
        var kept = new HashSet<Apex.Ledger.Domain.Ledger>(
            snapshot.Select(s => s.Ledger), ReferenceEqualityComparer.Instance);
        foreach (var added in _company.Ledgers.Where(l => !kept.Contains(l)).ToList())
            _company.RemoveLedger(added);
    }

    /// <summary>Writes the shared deductor identity from the form into a <see cref="TdsConfig"/>.</summary>
    private void WriteDeductorIdentity(TdsConfig config, string tan, string? pan)
    {
        config.Tan = tan;
        config.DeductorType = (DeductorType ?? DeductorTypes.First()).Value;
        config.ResponsiblePersonName = BlankToNull(ResponsiblePersonName);
        config.ResponsiblePersonPan = pan;
        config.ResponsiblePersonDesignation = BlankToNull(ResponsiblePersonDesignation);
        config.ResponsiblePersonAddress = BlankToNull(ResponsiblePersonAddress);
        config.SurchargeApplicable = SurchargeApplicable;
        config.CessApplicable = CessApplicable;
    }

    /// <summary>Writes the shared collector identity from the form into a <see cref="TcsConfig"/>.</summary>
    private void WriteCollectorIdentity(TcsConfig config, string tan, string? pan)
    {
        config.Tan = tan;
        config.CollectorType = (DeductorType ?? DeductorTypes.First()).Value;
        config.ResponsiblePersonName = BlankToNull(ResponsiblePersonName);
        config.ResponsiblePersonPan = pan;
        config.ResponsiblePersonDesignation = BlankToNull(ResponsiblePersonDesignation);
        config.ResponsiblePersonAddress = BlankToNull(ResponsiblePersonAddress);
        config.SurchargeApplicable = SurchargeApplicable;
        config.CessApplicable = CessApplicable;
    }

    /// <summary>If TCS is already enabled, mirror the just-saved TDS deductor identity onto it (same TAN).</summary>
    private void SyncSharedIdentityToTcs(string tan, string? pan)
    {
        if (_company.Tcs is { } tcs) WriteCollectorIdentity(tcs, tan, pan);
    }

    /// <summary>If TDS is already enabled, mirror the just-saved TCS collector identity onto it (same TAN).</summary>
    private void SyncSharedIdentityToTds(string tan, string? pan)
    {
        if (_company.Tds is { } tds) WriteDeductorIdentity(tds, tan, pan);
    }

    private void RevertTdsToggle()
    {
        if (TdsEnabled != _company.TdsEnabled) TdsEnabled = _company.TdsEnabled;
    }

    private void RevertTcsToggle()
    {
        if (TcsEnabled != _company.TcsEnabled) TcsEnabled = _company.TcsEnabled;
    }

    // =======================================================================================================
    // 15.1 / 15.6 — STATE VAT & CENTRAL SALES TAX. The vendor's Company VAT Details screen, reached exactly the
    // way the vendor reaches it: F11 (Features) > "Enable Value Added Tax (VAT)" > Yes opens the details
    // (help.tallysolutions.com/tally-prime/vat-masters/india-vat-enable-vat-tally/).
    //
    // THIS SECTION IS A HEADLINE WARNING FIRST AND A FORM SECOND, AND THE ORDER IS THE POINT. VAT and CST were
    // subsumed by GST for ordinary goods in 2017 and survive only for alcoholic liquor for human consumption
    // and the five petroleum products. An operator who finds a VAT switch on the statutory page and is told
    // nothing will reasonably conclude their trade should be using it. VatScopeNotice is rendered ABOVE the
    // switch for exactly that reason, and a test pins both its presence and its legibility.
    // =======================================================================================================

    /// <summary>
    /// The scope warning shown ABOVE the VAT switch. Not a footnote: it is the first thing in the section,
    /// because enabling a repealed tax on the wrong trade is this row's failure mode.
    ///
    /// <para>The wording names the two live classes in the words of the statute (CGST Act s.9(1) / s.9(2)) so an
    /// operator can match it against the Act. It is a constant, not a composed string, so the test that measures
    /// it reads the SAME text the screen renders.</para>
    /// </summary>
    public const string VatScopeNotice =
        "State VAT and CST apply only to goods outside GST — alcoholic liquor for human consumption and the "
        + "five petroleum products (petroleum crude, high speed diesel, motor spirit, natural gas, aviation "
        + "turbine fuel). Set each stock item's class of goods; ordinary items stay outside VAT.";

    /// <summary>
    /// <see cref="VatScopeNotice"/> as an INSTANCE property, because Avalonia's compiled bindings cannot bind a
    /// <c>const</c>. The screen binds this; the test that measures the notice reads the constant. They are the
    /// same string by construction, which is the whole reason the notice is a constant rather than literal XAML
    /// text — a warning that drifts between the screen and its test protects nobody.
    /// </summary>
    public string VatScopeNoticeText => VatScopeNotice;

    /// <summary>The vendor's F11 caption <i>"Enable Value Added Tax (VAT)"</i> (census 15.1). Applied by
    /// <see cref="ApplyVat"/> — deliberately NOT by a change handler, because the details below it must be
    /// keyed before anything is written.</summary>
    [ObservableProperty] private bool _vatEnabled;

    /// <summary>Vendor field <i>"TIN"</i>.</summary>
    [ObservableProperty] private string _vatTin = string.Empty;

    /// <summary>Vendor field <i>"Interstate sales tax number"</i> — the CST registration.</summary>
    [ObservableProperty] private string _vatInterstateSalesTaxNumber = string.Empty;

    /// <summary>Vendor field <i>"VAT applicable from"</i>, keyed as <c>dd-MM-yyyy</c>; blank = not set.</summary>
    [ObservableProperty] private string _vatApplicableFromText = string.Empty;

    /// <summary>Vendor field <i>"CST Rate Against Form C"</i>, keyed as a PERCENT; blank = not set.
    /// Blank is the default and stays blank — no statutory rate is pre-filled anywhere in this build. See
    /// <see cref="VatConfig.CstRateAgainstFormCBasisPoints"/>.</summary>
    [ObservableProperty] private string _vatCstRateAgainstFormCText = string.Empty;

    /// <summary>Vendor field <i>"Type of Dealer"</i>.</summary>
    [ObservableProperty] private VatDealerTypeOption? _selectedVatDealerType;

    /// <summary>The vendor's return <i>Periodicity</i>.</summary>
    [ObservableProperty] private VatPeriodicityOption? _selectedVatPeriodicity;

    /// <summary>Operator feedback for the VAT section (mirrors <see cref="PtMessage"/>).</summary>
    [ObservableProperty] private string? _vatMessage;

    /// <summary>The two attested "Type of Dealer" values.</summary>
    public IReadOnlyList<VatDealerTypeOption> VatDealerTypeOptions { get; } = new[]
    {
        new VatDealerTypeOption { Value = VatDealerType.Regular, Display = "Regular" },
        new VatDealerTypeOption { Value = VatDealerType.Composite, Display = "Composite" },
    };

    /// <summary>The two attested periodicities.</summary>
    public IReadOnlyList<VatPeriodicityOption> VatPeriodicityOptions { get; } = new[]
    {
        new VatPeriodicityOption { Value = VatReturnPeriodicity.Monthly, Display = "Monthly" },
        new VatPeriodicityOption { Value = VatReturnPeriodicity.Quarterly, Display = "Quarterly" },
    };

    /// <summary>
    /// Seeds the VAT section from the live company. Loading HERE is what makes the section reflect the saved
    /// registration rather than showing "off" on every re-entry — the omission that would let an operator enable
    /// VAT, come back, find it apparently off, and switch it off for real on the next apply.
    /// </summary>
    private void LoadVatFromCompany()
    {
        var vat = _company.Vat;
        VatEnabled = vat is { Enabled: true };
        VatTin = vat?.Tin ?? string.Empty;
        VatInterstateSalesTaxNumber = vat?.InterstateSalesTaxNumber ?? string.Empty;
        VatApplicableFromText = vat?.ApplicableFrom is { } d
            ? d.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture)
            : string.Empty;
        // InvariantCulture on BOTH the format and the parse. The gate runs on ubuntu and macos as well as
        // Windows, and a culture whose decimal separator is a comma would round-trip "12.5" into "125".
        VatCstRateAgainstFormCText = vat?.CstRateAgainstFormCBasisPoints is { } bp
            ? (bp / 100m).ToString("0.##", CultureInfo.InvariantCulture)
            : string.Empty;
        SelectedVatDealerType =
            VatDealerTypeOptions.FirstOrDefault(o => o.Value == (vat?.DealerType ?? VatDealerType.Regular));
        SelectedVatPeriodicity =
            VatPeriodicityOptions.FirstOrDefault(o => o.Value == (vat?.Periodicity ?? VatReturnPeriodicity.Monthly));
    }

    /// <summary>
    /// Applies the VAT section (census 15.1 / 15.6): on enable, records the registration through
    /// <see cref="VatService.EnableVat"/> and persists; on disable, flips the gate off and persists, KEEPING the
    /// registration so re-enabling does not make the operator re-key a TIN.
    ///
    /// <para>A blank Form-C rate is accepted and stays blank. It is not an error and it is not defaulted: no
    /// statutory rate is asserted anywhere in this build, and the VAT Computation report says the rate is unset
    /// rather than showing zero. A NON-blank value that will not parse IS an error, surfaced to
    /// <see cref="VatMessage"/> — silently ignoring a keyed rate would lose a figure the operator believes they
    /// saved.</para>
    ///
    /// <para>Returns true when the company was saved.</para>
    /// </summary>
    public bool ApplyVat()
    {
        VatMessage = null;

        if (!VatEnabled)
        {
            var wasEnabled = _company.Vat?.Enabled ?? false;
            new VatService(_company).DisableVat();
            if (!TrySave(m => VatMessage = m, () => { if (_company.Vat is { } v) v.Enabled = wasEnabled; }))
            { RevertVatToggle(); return false; }
            VatMessage = "State VAT is now OFF for this company.";
            _onChanged();
            return true;
        }

        int? cstRateBp;
        var rateText = BlankToNull(VatCstRateAgainstFormCText);
        if (rateText is null)
        {
            cstRateBp = null;
        }
        else if (decimal.TryParse(rateText, NumberStyles.Number, CultureInfo.InvariantCulture, out var pct)
                 && pct >= 0m)
        {
            cstRateBp = (int)Math.Round(pct * 100m, MidpointRounding.AwayFromZero);
        }
        else
        {
            VatMessage = "CST Rate Against Form C must be a percentage, for example 2 — or left blank.";
            return false;
        }

        DateOnly? applicableFrom;
        var fromText = BlankToNull(VatApplicableFromText);
        if (fromText is null)
        {
            applicableFrom = null;
        }
        else if (DateOnly.TryParseExact(fromText, "dd-MM-yyyy", CultureInfo.InvariantCulture,
                                        DateTimeStyles.None, out var parsed))
        {
            applicableFrom = parsed;
        }
        else
        {
            VatMessage = "VAT applicable from must be a date in dd-MM-yyyy form — or left blank.";
            return false;
        }

        var previous = _company.Vat;
        try
        {
            new VatService(_company).EnableVat(
                tin: BlankToNull(VatTin),
                interstateSalesTaxNumber: BlankToNull(VatInterstateSalesTaxNumber),
                applicableFrom: applicableFrom,
                dealerType: SelectedVatDealerType?.Value ?? VatDealerType.Regular,
                periodicity: SelectedVatPeriodicity?.Value ?? VatReturnPeriodicity.Monthly,
                cstRateAgainstFormCBasisPoints: cstRateBp);
            _storage.Save(_company);
        }
        catch (Exception ex)
        {
            _company.Vat = previous;
            if (!IsReportableSaveFailure(ex)) throw;
            VatMessage = ex.Message;
            RevertVatToggle();
            return false;
        }

        VatMessage = "State VAT is ON. Set each stock item's class of goods before VAT reaches any line.";
        _onChanged();
        return true;
    }

    private void RevertVatToggle()
    {
        var actual = _company.Vat is { Enabled: true };
        if (VatEnabled != actual) VatEnabled = actual;
    }

    private static string? BlankToNull(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static string? NormalizePanOrNull(string? pan)
    {
        var p = Pan.Normalize(pan ?? string.Empty);
        return string.IsNullOrEmpty(p) ? null : p;
    }

    /// <summary>Rebuilds the TDS/TCS payable-ledger confirmation list (ledgers tagged by classification).</summary>
    private void RefreshTdsTcsLedgers()
    {
        TdsTcsLedgers.Clear();
        foreach (var l in _company.Ledgers
                     .Where(l => l.TdsTcsClassification is not null)
                     .OrderBy(l => l.Name, StringComparer.OrdinalIgnoreCase))
            TdsTcsLedgers.Add(new GstTaxLedgerRow
            {
                Name = l.Name,
                Under = _company.FindGroup(l.GroupId)?.Name ?? "—",
            });
    }

    // =========================================================== census 6.4 (iii): the two source orders

    /// <summary>
    /// The two published walk orders, offered for both pickers. <b>VENDOR (R7, opened by content 2026-10-29,
    /// help.tallysolutions.com "HSN/SAC &amp; GST Rate Hierarchy in TallyPrime"):</b> "The Ledger hierarchy is the
    /// default option. You can change it from: F11 (Company Features) &gt; Set/Alter Company GST Rate and other
    /// details &gt; Additional Configurations, select the source of GST Rate &amp; HSN/SAC", and the worked example
    /// sets "Source of GST Rates in transactions as Stock Item". So the two values are <c>Ledger</c> (first, the
    /// default) and <c>Stock Item</c>. Offering the order as TWO pickers rather than one is ours (IV-252).
    /// </summary>
    public IReadOnlyList<GstDetailSourceOption> SourceOptions { get; } = new[]
    {
        new GstDetailSourceOption { Value = GstDetailSource.LedgerFirst, Display = "Ledger" },
        new GstDetailSourceOption { Value = GstDetailSource.StockItemFirst, Display = "Stock Item" },
    };

    /// <summary>"Source of GST Rates in transactions" — backs <see cref="GstConfig.SourceOfGstRate"/>, which
    /// <c>GstService.ResolveRate</c> walks. Until wave 9 no screen could write it; only the canonical importer and
    /// the v51 back-fill did.</summary>
    [ObservableProperty] private GstDetailSourceOption? _selectedSourceOfGstRate;

    /// <summary>"Source of HSN/SAC details in transactions" — backs <see cref="GstConfig.SourceOfHsnSacDetails"/>,
    /// which <c>GstService.ResolveDocumentHsnSac</c> walks for every document's HSN (GSTR-1 Table 12, GSTR-9 Tables
    /// 17/18, the printed invoice, INV-01, EWB-01).</summary>
    [ObservableProperty] private GstDetailSourceOption? _selectedSourceOfHsnSac;

    /// <summary>Seeds both pickers from the stored config; a company with no GST config reads the shipped default
    /// (<see cref="GstDetailSource.LedgerFirst"/>, the same constant <see cref="GstConfig"/> initialises to).</summary>
    private void LoadSourceOrders(GstConfig? cfg)
    {
        SelectedSourceOfGstRate = SourceOptions.First(o => o.Value == (cfg?.SourceOfGstRate ?? GstDetailSource.LedgerFirst));
        SelectedSourceOfHsnSac = SourceOptions.First(o => o.Value == (cfg?.SourceOfHsnSacDetails ?? GstDetailSource.LedgerFirst));
    }
}

/// <summary>Census 6.4 (iii): a "source of GST rate / HSN-SAC details" picker option — which end of the five-rung
/// hierarchy a lookup starts from (label + the enum value).</summary>
public sealed class GstDetailSourceOption
{
    public GstDetailSource Value { get; init; }
    public string Display { get; init; } = string.Empty;
}
