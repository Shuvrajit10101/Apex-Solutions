using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Io;
using Apex.Ledger.Reports;
using Apex.Desktop.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Apex.Desktop.ViewModels;

/// <summary>The GST returns this application can write as an offline JSON file.</summary>
public enum GstOfflineReturnKind
{
    /// <summary>Form GSTR-1 — outward supplies (monthly / quarterly). Regular dealer.</summary>
    Gstr1,
    /// <summary>Form GSTR-3B — the summary return (monthly / quarterly). Regular dealer.</summary>
    Gstr3b,
    /// <summary>Form GSTR-9 — the annual return. Regular dealer.</summary>
    Gstr9,
    /// <summary>Form GSTR-9C — the annual reconciliation statement. Regular dealer.</summary>
    Gstr9c,
    /// <summary>Form CMP-08 — the composition quarterly self-assessed statement.</summary>
    Cmp08,
    /// <summary>Form GSTR-4 — the composition annual return.</summary>
    Gstr4,
    /// <summary>Form GSTR-9A — the composition annual return (the older annual form).</summary>
    Gstr9a,
}

/// <summary>One selectable return on the offline-returns page (its kind + the form label shown in the picker).</summary>
public sealed class GstOfflineReturnOption
{
    public GstOfflineReturnKind Kind { get; init; }
    public string Label { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public override string ToString() => Label;
}

/// <summary>One selectable filing period on the offline-returns page (a month, a quarter, or the whole year).</summary>
public sealed class GstReturnPeriodOption
{
    public DateOnly From { get; init; }
    public DateOnly To { get; init; }
    public string Label { get; init; } = string.Empty;
    public override string ToString() => Label;
}

/// <summary>One label/value line of the selected return's figure summary (already formatted for display).</summary>
public sealed class GstReturnFigureRow
{
    public string Label { get; init; } = string.Empty;
    public string Value { get; init; } = string.Empty;
}

/// <summary>
/// The <b>GST offline return files</b> page (Reports → Statutory Reports → GST Returns (Advanced) → Offline Return
/// Files (JSON), and → Composition Returns → Offline Return Files (JSON)). Pick a return form, a financial year and a
/// filing period; the page projects that return's figures from the pure engines and writes the offline JSON file
/// through <see cref="GstReturnJson"/>.
///
/// <para><b>Why this page exists (census row 6.10 / T1-11).</b> <see cref="GstReturnJson"/> shipped with five writers
/// and <b>zero production callers</b> — no screen, no menu, no keystroke reached any of them, so the return files a
/// dealer actually uploads could not be produced at all. This page is the route: it wires <b>all seven</b> writers
/// (the five that existed plus GSTR-1 and GSTR-3B) to one keyboard-first screen.</para>
///
/// <para><b>Gated by registration type (ER-13).</b> A Regular dealer is offered GSTR-1 / 3B / 9 / 9C; a Composition
/// dealer CMP-08 / GSTR-4 / GSTR-9A; a company with GST off is offered nothing and the page never opens.</para>
///
/// <para>🔴 <b>R7 / RULING 9.</b> The GSTN upload-payload schema for these forms is published only behind the
/// authenticated GST developer portal, so the JSON key names are <b>ours</b>, flagged in every file by its
/// <c>schemaStatus</c> field, and must not be recorded as source-verified. The <i>figures</i> come straight off the
/// pure engines and are locked by test.</para>
///
/// <para>MVVM boundary: engine + IO only, no Avalonia types (headlessly testable); deterministic (no clock/RNG beyond
/// the default financial year). Opening the page writes nothing — only <see cref="ExportJson"/> touches disk.</para>
/// </summary>
public sealed partial class GstOfflineReturnsViewModel : ViewModelBase
{
    /// <summary>
    /// 🔴 <b>THE FIDELITY CONTENT OF CENSUS ROW 6.13, AND IT IS RENDERED ON THE PAGE — NOT LEFT IN A COMMENT.</b>
    /// The GSTR-9A row reaches this shared page and this page is headed <i>"GST Offline Return Files"</i>; a
    /// composition dealer who read that heading and filed what the page showed would <b>file the wrong form</b>. The
    /// operative annual return for a person paying tax under section 10 is <b>GSTR-4</b> — which this page offers one
    /// row above — and GSTR-9A is a form the portal will no longer accept for the only two years it was ever relaxed
    /// for. So the page states, on its face, that the 9A figures are a computation for reconciliation and for prior
    /// years, never a filing artefact.
    ///
    /// <para><b>Sources</b> (Ruling 14 tier 2 — the statutory text itself, from CBIC's own consolidation
    /// <c>https://cbic-gst.gov.in/pdf/amended-01012022-CGST-Rules-2017-Part-A.pdf</c>, the CGST Rules as amended to
    /// 01.01.2022, page 83 of 170, text-extracted with <c>pdftotext -raw</c>):
    /// <list type="bullet">
    /// <item><b>Rule 80(1) proviso</b> (as substituted w.e.f. 01.08.2021 by Notification 30/2021-CT dt. 30.07.2021),
    /// verbatim: <i>"Provided that a person paying tax under section 10 shall furnish the annual return in FORM
    /// GSTR-9A."</i> The form is therefore <b>still prescribed</b> — it has not been deleted from the Rules, which is
    /// not what the popular guides say.</item>
    /// <item><b>Rule 62(1)(ii)</b> (as substituted by Notification 20/2019-CT dt. 23.04.2019), verbatim: a person
    /// paying tax under section 10 shall <i>"furnish a return for every financial year … in FORM GSTR-4, till the
    /// thirtieth day of April following the end of such financial year."</i></item>
    /// <item><b>Circular 124/43/2019-GST dt. 18.11.2019</b>, CBIC's own PDF at
    /// <c>https://cbic-gst.gov.in/pdf/circular-cgst-124.pdf</c> (retrieved 2026-09-06, text-extracted with
    /// <c>pdftotext -raw</c>), paragraph 2(a), verbatim: <i>"Since the said notification has made it optional to
    /// furnish the annual return for FY 2017-18 and 2018-19 for those registered persons whose aggregate turnover in
    /// a financial year does not exceed two crore rupees, it is clarified that the tax payers under composition
    /// scheme, may, at their own option file FORM GSTR-9A for the said financial years before the due date. After
    /// the due date of furnishing the annual return for the year 2017-18 and 2018-19, the common portal shall not
    /// permit furnishing of FORM GSTR-9A for the said period."</i> The circular's own subject line names <b>the said
    /// notification</b> as <b>Notification 47/2019-Central Tax dt. 09.10.2019</b>, issued under section 148.</item>
    /// </list>
    /// 🔴 <b>THIS PARAGRAPH RECORDS A CORRECTION, NOT A STYLE CHANGE. The string used to say GSTR-9A had "been
    /// waived by notification for years after FY 2018-19", and a test pinned that wording verbatim. It is wrong
    /// twice over</b> and the circular above is the source that refutes it: the relaxation was <b>optional filing,
    /// not a waiver</b>; it applied to <b>FY 2017-18 and FY 2018-19 — the years BEFORE the cut-off the sentence
    /// named, not the years after</b>; and it was conditional on aggregate turnover not exceeding two crore rupees,
    /// a limit the sentence omitted entirely.</para>
    ///
    /// <para>🔴 <b>What is still NOT claimed.</b> No notification waiving or dispensing with GSTR-9A for <b>FY
    /// 2019-20 or any later year</b> has been retrieved here — <c>cbic-gst.gov.in/pdf/notification-47-2019-central-
    /// tax-english.pdf</c> 404s and the CGST-Rules consolidation cited above is the Rules, not the notification
    /// series — and the rule 80(1) proviso quoted above is still live in that consolidation. So the statement names
    /// only the two instruments actually read (20/2019-CT and 47/2019-CT, the latter through the circular that
    /// quotes it) and says in words that no later-year waiver was retrieved. Naming a notification nobody here read
    /// is precisely the <c>SeedTdsTcsRates</c> mistake this project has already had to strip out of shipped code.
    /// <b>Do not add a number to this string that is not quoted somewhere above.</b></para>
    /// </summary>
    public const string Gstr9aApplicabilityText =
        "Rule 80(1) proviso (CGST Rules, as amended to 01.01.2022) prescribes FORM GSTR-9A as the annual return for " +
        "a person paying tax under section 10. Rule 62(1)(ii), as substituted by Notification 20/2019-CT dt. " +
        "23.04.2019, requires a composition taxpayer to furnish GSTR-4 annually by 30 April. For FY 2017-18 and " +
        "FY 2018-19 only, Notification 47/2019-CT dt. 09.10.2019 made that annual return optional where aggregate " +
        "turnover did not exceed two crore rupees, and Circular 124/43/2019-GST dt. 18.11.2019 states that after " +
        "those years' due dates the common portal no longer permits GSTR-9A to be furnished for them. No waiver of " +
        "GSTR-9A for any later year was retrieved, and none is claimed here. This computation is provided for " +
        "reconciliation and for prior years; it is not a filing artefact.";

    private readonly Company _company;

    [ObservableProperty] private string _title = "GST Offline Return Files";
    [ObservableProperty] private string _subtitle = string.Empty;
    [ObservableProperty] private string _gstinText = string.Empty;
    [ObservableProperty] private string _statusText = string.Empty;
    [ObservableProperty] private string _schemaNoteText =
        "The portal upload schema for these forms is published only behind the authenticated GST developer portal, " +
        "so these files use this application's own key names and every file states that in its schemaStatus field.";

    /// <summary>
    /// The applicability statement for the currently selected form — <b>empty for every form that has a live,
    /// unambiguous filing obligation</b>, and non-empty only where reading the page as a "file this" surface would
    /// make the operator file the wrong thing. Today exactly one form is in that position: <b>GSTR-9A</b>. See
    /// <see cref="Gstr9aApplicabilityText"/>. Cleared on every path through <see cref="Rebuild"/> so it can never
    /// linger over a different form.
    /// </summary>
    [ObservableProperty] private string _applicabilityNoteText = string.Empty;
    [ObservableProperty] private string _exportFolder = string.Empty;
    [ObservableProperty] private string _exportStatus = string.Empty;

    private GstOfflineReturnOption? _selectedReturn;
    private GstAdvFyOption? _selectedYear;
    private GstReturnPeriodOption? _selectedPeriod;

    /// <summary>The return forms this company may file (empty when GST is off).</summary>
    public ObservableCollection<GstOfflineReturnOption> Returns { get; } = new();

    /// <summary>The financial years a return can be built for (the company FY + the two prior).</summary>
    public ObservableCollection<GstAdvFyOption> FinancialYears { get; } = new();

    /// <summary>The filing periods valid for the selected return within the selected year.</summary>
    public ObservableCollection<GstReturnPeriodOption> Periods { get; } = new();

    /// <summary>The selected return's figure summary (label + already-formatted value).</summary>
    public ObservableCollection<GstReturnFigureRow> Figures { get; } = new();

    public GstOfflineReturnsViewModel(Company company, GstOfflineReturnKind? preselect = null)
    {
        _company = company ?? throw new ArgumentNullException(nameof(company));

        foreach (var option in ApplicableReturns(company))
            Returns.Add(option);

        var fyStart = company.FinancialYearStart.Year;
        for (var y = fyStart; y >= fyStart - 2; y--)
            FinancialYears.Add(new GstAdvFyOption { StartYear = y });

        // v61 (census 6.23): the registrations this company files under, the company's own first. On a
        // single-GSTIN book this is exactly one entry and the picker stays hidden — the byte-identical v60 view.
        foreach (var registration in company.Gst?.AllRegistrations ?? [])
            Registrations.Add(registration);
        _selectedRegistration = Registrations.FirstOrDefault();

        _selectedYear = FinancialYears.FirstOrDefault();
        _selectedReturn = (preselect is { } k ? Returns.FirstOrDefault(r => r.Kind == k) : null)
                          ?? Returns.FirstOrDefault();

        // Seed a real, findable export destination, exactly as every other shipped export page on this app does
        // (Form 16 / 16A / 24Q / 26Q, the ESI contribution report). Left empty, Path.Combine collapses to a bare file
        // name and File.WriteAllBytes drops the return file into the process working directory with no picker and no
        // way for the user to find it again. ExportFolderDefault is the one rule that guarantees a non-empty result
        // on every platform — My Documents resolves to "" on Linux when XDG user dirs are unconfigured.
        ExportFolder = Apex.Desktop.Services.ExportFolderDefault.Resolve();

        RebuildPeriods();
        Rebuild();
    }

    /// <summary>The return forms a company of this registration type actually files (ER-13).</summary>
    private static GstOfflineReturnOption[] ApplicableReturns(Company company) =>
        company.Gst switch
        {
            { Enabled: true, RegistrationType: GstRegistrationType.Regular } =>
            [
                new() { Kind = GstOfflineReturnKind.Gstr1, Label = "GSTR-1", Description = "Outward supplies" },
                new() { Kind = GstOfflineReturnKind.Gstr3b, Label = "GSTR-3B", Description = "Summary return" },
                new() { Kind = GstOfflineReturnKind.Gstr9, Label = "GSTR-9", Description = "Annual return" },
                new() { Kind = GstOfflineReturnKind.Gstr9c, Label = "GSTR-9C", Description = "Reconciliation statement" },
            ],
            { Enabled: true, RegistrationType: GstRegistrationType.Composition } =>
            [
                new() { Kind = GstOfflineReturnKind.Cmp08, Label = "CMP-08", Description = "Quarterly statement" },
                // 🔴 These two descriptions must not read alike. GSTR-4 is the return a composition dealer actually
                // files (rule 62(1)(ii)); GSTR-9A is the rule 80(1) annual return the portal no longer accepts. They
                // were both "Composition annual return", which is exactly the confusion ApplicabilityNoteText exists
                // to prevent — a picker that describes the wrong form identically to the right one hands the operator
                // the mistake. Gstr9aApplicabilityTests.Every_offered_return_describes_itself_distinctly pins that
                // every description in every registration arm is distinct.
                // ⚠️ STATED PLAINLY: no view binds Description on THIS page today — the picker's item template shows
                // Label only — so this fix corrects the model, not a visible string. It is still worth making: the
                // property is public, is what a description column would render, and two forms carrying the same
                // self-description is a defect stored up for the moment one is shown.
                new() { Kind = GstOfflineReturnKind.Gstr4, Label = "GSTR-4", Description = "Composition annual return (rule 62(1)(ii)) — the one to file" },
                new() { Kind = GstOfflineReturnKind.Gstr9a, Label = "GSTR-9A", Description = "Rule 80(1) annual return — reconciliation only, see the note" },
            ],
            _ => [],
        };

    /// <summary>The selected return form; changing it re-derives the valid periods and re-projects the figures.</summary>
    public GstOfflineReturnOption? SelectedReturn
    {
        get => _selectedReturn;
        set
        {
            if (!SetProperty(ref _selectedReturn, value)) return;
            RebuildPeriods();
            Rebuild();
        }
    }

    /// <summary>The selected financial year; changing it re-derives the periods and re-projects the figures.</summary>
    public GstAdvFyOption? SelectedYear
    {
        get => _selectedYear;
        set
        {
            if (!SetProperty(ref _selectedYear, value)) return;
            RebuildPeriods();
            Rebuild();
        }
    }

    /// <summary>The selected filing period; changing it re-projects the figures.</summary>
    public GstReturnPeriodOption? SelectedPeriod
    {
        get => _selectedPeriod;
        set { if (SetProperty(ref _selectedPeriod, value)) Rebuild(); }
    }

    // --- v61 (census 6.23): WHICH REGISTRATION this return is filed for. ---

    /// <summary>
    /// The registrations this company can file under (census 6.23) — the company's own first, then any
    /// additional ones. A company with a single GSTIN gets exactly one entry, so the picker is a statement of
    /// fact rather than a choice, and <see cref="ShowsRegistrationPicker"/> hides it.
    /// </summary>
    public ObservableCollection<GstRegistration> Registrations { get; } = new();

    /// <summary>Whether the registration picker is worth showing — only once the company holds more than one.</summary>
    public bool ShowsRegistrationPicker => Registrations.Count > 1;

    private GstRegistration? _selectedRegistration;

    /// <summary>
    /// 🔴 <b>The registration this return is filed for.</b> GST returns are filed per registration, so the
    /// projection is scoped to this one; changing it re-projects. Never null on a GST company — the company's own
    /// registration is the default — because an unscoped projection on a multi-registration company is REFUSED by
    /// the engine rather than quietly aggregating two States into one filed document.
    /// </summary>
    public GstRegistration? SelectedRegistration
    {
        get => _selectedRegistration;
        set { if (SetProperty(ref _selectedRegistration, value)) Rebuild(); }
    }

    /// <summary>The id to scope every projection on this screen by. Falls back to the primary rather than to
    /// <c>null</c>, so the screen never asks the engine for the return the engine refuses to build.</summary>
    private Guid ScopedRegistrationId => _selectedRegistration?.Id ?? GstRegistration.PrimaryId;

    /// <summary>The financial year's first day for the selected year (the company's FY start month, that year).</summary>
    private DateOnly FyFrom =>
        new(SelectedYear?.StartYear ?? _company.FinancialYearStart.Year, _company.FinancialYearStart.Month, 1);

    /// <summary>Re-derives <see cref="Periods"/> for the selected return: the annual forms take the whole year, CMP-08
    /// the four quarters, GSTR-1 / GSTR-3B the twelve months.</summary>
    private void RebuildPeriods()
    {
        var previous = _selectedPeriod?.Label;
        Periods.Clear();
        var fyFrom = FyFrom;
        var fyTo = fyFrom.AddYears(1).AddDays(-1);

        switch (SelectedReturn?.Kind)
        {
            case GstOfflineReturnKind.Gstr1:
            case GstOfflineReturnKind.Gstr3b:
                for (var i = 0; i < 12; i++)
                {
                    var from = fyFrom.AddMonths(i);
                    Periods.Add(new GstReturnPeriodOption
                    {
                        From = from,
                        To = from.AddMonths(1).AddDays(-1),
                        Label = from.ToString("MMMM yyyy", CultureInfo.InvariantCulture),
                    });
                }
                break;

            case GstOfflineReturnKind.Cmp08:
                for (var i = 0; i < 4; i++)
                {
                    var from = fyFrom.AddMonths(3 * i);
                    var to = fyFrom.AddMonths(3 * (i + 1)).AddDays(-1);
                    Periods.Add(new GstReturnPeriodOption
                    {
                        From = from,
                        To = to,
                        Label = $"Q{i + 1} ({from.ToString("MMM", CultureInfo.InvariantCulture)}-" +
                                $"{to.ToString("MMM", CultureInfo.InvariantCulture)} {to.Year})",
                    });
                }
                break;

            default:
                Periods.Add(new GstReturnPeriodOption { From = fyFrom, To = fyTo, Label = "Full year" });
                break;
        }

        _selectedPeriod = Periods.FirstOrDefault(p => p.Label == previous) ?? Periods.FirstOrDefault();
        OnPropertyChanged(nameof(SelectedPeriod));
    }

    /// <summary>(Re)projects the selected return's figure summary. Never posts, never writes.</summary>
    public void Rebuild()
    {
        Figures.Clear();
        ExportStatus = string.Empty;
        // Cleared FIRST, on every path, so an applicability statement can never linger over a form it does not
        // describe. Only ProjectGstr9a re-raises it.
        ApplicabilityNoteText = string.Empty;
        // 🔴 A11 review: the header names the registration the figures below BELONG TO. It read
        // `_company.Gst!.Gstin` — always the PRIMARY — so selecting the Tamil Nadu registration projected Tamil
        // Nadu's figures under the Maharashtra GSTIN on screen. Same wrong-taxpayer shape as the export file name.
        GstinText = string.IsNullOrWhiteSpace(FiledGstin) ? "GSTIN —" : $"GSTIN {FiledGstin}";

        // Both are computed from the selected form + period and are BOUND in the view (the file-name placeholder).
        // Raised here — on every path, including the no-return-applies early return below — so the placeholder can
        // never keep naming a file the Export button is no longer going to write.
        OnPropertyChanged(nameof(FinancialPeriodCode));
        OnPropertyChanged(nameof(ExportFileName));

        if (SelectedReturn is null || SelectedPeriod is null)
        {
            Subtitle = _company.Name;
            StatusText = "No GST return applies — enable GST for this company first.";
            return;
        }

        var from = SelectedPeriod.From;
        var to = SelectedPeriod.To;
        Subtitle = $"{_company.Name}  —  Form {SelectedReturn.Label} ({SelectedReturn.Description})  —  " +
                   $"{ApexDate.Format(from)} to {ApexDate.Format(to)}";

        // v61 (census 6.23): the projections REFUSE an unscoped build on a multi-registration company, and the
        // engines also throw for a company whose config cannot support the selected form. Surfacing that as the
        // page's own status is the difference between a readable screen and an unhandled exception reaching the
        // shell — the same treatment the GSTR-4 / ITC-gate pages already give it.
        try
        {
            ProjectSelected(from, to);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            Figures.Clear();
            StatusText = ex.Message;
        }
    }

    private void ProjectSelected(DateOnly from, DateOnly to)
    {
        switch (SelectedReturn!.Kind)
        {
            case GstOfflineReturnKind.Gstr1: ProjectGstr1(from, to); break;
            case GstOfflineReturnKind.Gstr3b: ProjectGstr3b(from, to); break;
            case GstOfflineReturnKind.Gstr9: ProjectGstr9(from, to); break;
            case GstOfflineReturnKind.Gstr9c: ProjectGstr9c(from, to); break;
            case GstOfflineReturnKind.Cmp08: ProjectCmp08(from, to); break;
            case GstOfflineReturnKind.Gstr4: ProjectGstr4(from, to); break;
            case GstOfflineReturnKind.Gstr9a: ProjectGstr9a(from, to); break;
        }
    }

    private void Add(string label, Money value) => Figures.Add(new GstReturnFigureRow
    {
        Label = label,
        Value = IndianFormat.AmountAlways(value),
    });

    private void AddCount(string label, int count) => Figures.Add(new GstReturnFigureRow
    {
        Label = label,
        Value = count.ToString(CultureInfo.InvariantCulture),
    });

    private void ProjectGstr1(DateOnly from, DateOnly to)
    {
        var r = Gstr1.Build(_company, from, to, ScopedRegistrationId);
        AddCount("B2B invoices", r.Table4A.Count);
        Add("B2B taxable value", new Money(r.Table4A.Sum(b => b.TaxableValue.Amount)));
        // Wave 20 qa (T2-239): Table 6, as the emitted file carries it.
        Add("Exports (6A) taxable value", new Money(r.Table6A.Sum(z => z.TaxableValue.Amount)));
        Add("Exports (6A) IGST", new Money(r.Table6A.Sum(z => z.Igst.Amount)));
        Add("SEZ supplies (6B) taxable value", new Money(r.Table6B.Sum(z => z.TaxableValue.Amount)));
        Add("SEZ supplies (6B) IGST", new Money(r.Table6B.Sum(z => z.Igst.Amount)));
        AddCount("B2C rate rows", r.B2C.Count);
        Add("B2C taxable value", new Money(r.B2C.Sum(b => b.TaxableValue.Amount)));
        AddCount("Credit / debit notes (9B)", r.Table9B.Count);
        Add("Exempt / nil / non-GST value", r.ExemptNilNonGstValue);
        Add("Advance tax received (11A)", r.AdvanceTaxReceived);
        Add("Advance tax adjusted (11B)", r.AdvanceTaxAdjusted);
        AddCount("HSN summary rows (12)", r.HsnSummary.Count);
        Add("Total CGST", r.TotalCgst);
        Add("Total SGST", r.TotalSgst);
        Add("Total IGST", r.TotalIgst);
        Add("Total tax", r.TotalTax);
        StatusText = $"GSTR-1 ready — {r.Table4A.Count} B2B invoice(s), total tax ₹{IndianFormat.AmountAlways(r.TotalTax)}.";
    }

    private void ProjectGstr3b(DateOnly from, DateOnly to)
    {
        var r = Gstr3b.Build(_company, from, to, ScopedRegistrationId);
        // Wave 19 pa: the figures the emitted file carries (GstReturnJson.Gstr3b reads the same Filed31* members).
        Add("3.1(a) Taxable outward value", r.Filed31aTaxableValue);
        Add("3.1(a) CGST", r.Filed31aCgst);
        Add("3.1(a) SGST", r.Filed31aSgst);
        Add("3.1(a) IGST", r.Filed31aIgst);
        Add("3.1(b) Zero-rated taxable value", r.Filed31bTaxableValue);
        Add("3.1(b) IGST", r.Filed31bIgst);
        Add("3.1(c) Nil / exempt / non-GST", r.Filed31cValue);
        Add("3.1(d) Reverse-charge CGST", r.RcmOutwardCgst);
        Add("3.1(d) Reverse-charge SGST", r.RcmOutwardSgst);
        Add("3.1(d) Reverse-charge IGST", r.RcmOutwardIgst);
        Add("3.1(d) Reverse-charge Cess", r.RcmOutwardCess);
        Add("4(A)(2) ITC on import of services", r.RcmItcImportIgst);
        // 4(A)(3) is expressly "other than 1 & 2 above" (CBIC Circular No. 170/02/2022-GST, Table 2, table 4(A) row 3),
        // so it must NOT re-count the import-of-services IGST shown on the 4(A)(2) row above. TotalRcmItc spans BOTH
        // rows and is the wrong source here — TotalRcmItcOther is 4(A)(3) alone.
        Add("4(A)(3) ITC on other reverse-charge inward", r.TotalRcmItcOther);
        // 4(A)(4) is the ISD term. It was absent from this preview while the emitter beside it (GstReturnJson.Gstr3b)
        // was also dropping it, so the operator could neither see the credit here nor find it in the exported file.
        // Vendor, read by content — help.tallysolutions.com/tally-prime/india-gst/isd-credit/: "The voucher will be
        // included in GSTR-3B and appear under 4A: Input Tax Credit Available (either in part or in full) > Inward
        // supplies from ISD." Shown per head, like 4(A)(5) below, because the four heads are filed separately.
        Add("4(A)(1) ITC on import of goods IGST", r.Itc4A1ImportOfGoodsIgst);   // wave 19 pa, T2-230 (1)
        Add("4(A)(4) ITC from ISD CGST", r.Itc4A4IsdCgst);
        Add("4(A)(4) ITC from ISD SGST", r.Itc4A4IsdSgst);
        Add("4(A)(4) ITC from ISD IGST", r.Itc4A4IsdIgst);
        Add("4(A)(4) ITC from ISD Cess", r.Itc4A4IsdCess);
        // 4(A)(5) carries the RECLAIM of an earlier Rule-37/37A reversal as well as the ordinary input credit. This
        // preview showed the bare Itc*, so it disagreed with the 3B screen (which renders ItcReportedAllOther*) and
        // with the bytes this very screen exports. CBIC Circular No. 170/02/2022-GST (cbic-gst.gov.in), para 4.3(C),
        // by content: "Such ITC may be reclaimed in Table 4(A)(5) on fulfilment of necessary conditions. Further,
        // all such reclaimed ITC shall also be shown in Table 4(D)(1)" — twice on purpose, so 4(D)(1) stays below.
        Add("4(A)(5) ITC CGST", r.ItcReportedAllOtherCgst);
        Add("4(A)(5) ITC SGST", r.ItcReportedAllOtherSgst);
        Add("4(A)(5) ITC IGST", r.ItcReportedAllOtherIgst);
        // 4(B) is split on the form and in the exported bytes; a single merged total here was the odd one out.
        Add("4(B)(1) ITC reversed — rules 38, 42, 43 and section 17(5)", r.TotalItcReversed4B1);
        Add("4(B)(2) ITC reversed — others (rule 37 / 37A)", r.TotalItcReversed4B2);
        // 4(C) is the figure credited to the electronic credit ledger (ibid. para 4.2; formula at para 4.3(D),
        // "(4A - [4B (1) + 4B (2)])"). The 3B screen shows it and the preview did not.
        Add("4(C) Net ITC available (A) − (B) CGST", r.NetItcAvailableCgst);
        Add("4(C) Net ITC available (A) − (B) SGST", r.NetItcAvailableSgst);
        Add("4(C) Net ITC available (A) − (B) IGST", r.NetItcAvailableIgst);
        Add("4(D)(1) ITC reclaimed", r.TotalItcReclaimed);
        // 🔴 THE "6.1 Net" ROWS ARE GONE. They showed Outward − ItcCgst, which nets the WRONG credit (not 4(C)) and
        // silently drops the cash-only 3.1(d) reverse-charge leg (CGST Act §2(82) + §49(4)). The vendor's own 3B
        // leaves this table empty — help.tallysolutions.com/tally-prime/india-gst/gstr-3b-report-tally/, by content:
        // "6.1 Payment of tax This section will be left blank." The exported bytes drop the matching keys.
        StatusText = "GSTR-3B ready — 6.1 Payment of tax is left to the portal, which holds the cash and credit ledgers.";
    }

    private void ProjectGstr9(DateOnly from, DateOnly to)
    {
        var r = Gstr9.Build(_company, from, to, ScopedRegistrationId);
        Add("Table 4 taxable value", r.Table4TaxableValue);
        Add("Table 4 total tax", r.Table4TotalTax);
        Add("Table 5 exempt / nil / non-GST", r.Table5ExemptNilNonGst);
        Add("Table 5N total turnover", r.Table5NTurnover);
        Add("Table 6 ITC availed", r.Table6ItcAvailed);
        Add("Table 7 ITC reversed", r.Table7ItcReversed);
        Add("Table 8A ITC as per GSTR-2B", r.Table8A);
        Add("Table 8B ITC availed", r.Table8B);
        Add("Table 8D difference (8A − 8B)", r.Table8D);
        Add("Table 9 paid through ITC", r.Table9PaidThroughItc);
        Add("Table 9 paid in cash", r.Table9PaidInCash);
        AddCount("Table 17 HSN rows", r.Table17Hsn.Count);
        StatusText = r.Applicable
            ? "GSTR-9 ready."
            : "Not applicable — GSTR-9 is filed only by a Regular GST taxpayer.";
    }

    private void ProjectGstr9c(DateOnly from, DateOnly to)
    {
        var r = Gstr9c.Build(_company, from, to, ScopedRegistrationId);
        Add("5A Turnover as per books", r.Table5ABooksTurnover);
        Add("5Q Turnover as per annual return", r.Table5QReturnTurnover);
        Add("5R Unreconciled turnover", r.Table5RUnreconciledTurnover);
        Add("9 Tax payable as per return", r.Table9TaxPerReturn);
        Add("9 Tax payable as per books", r.Table9TaxPerBooks);
        Add("11 Unreconciled tax", r.Table11UnreconciledTax);
        Add("12A ITC as per books", r.Table12ABooksItc);
        Add("12E Net ITC as per annual return", r.Table12EReturnItc);
        Add("12F Unreconciled ITC", r.Table12FUnreconciledItc);
        StatusText = r.Applicable
            ? "GSTR-9C ready — the unreconciled lines are reported as they stand, never forced to zero."
            : "Not applicable — GSTR-9C is filed only by a Regular GST taxpayer.";
    }

    private void ProjectCmp08(DateOnly from, DateOnly to)
    {
        var r = Cmp08.Build(_company, from, to, ScopedRegistrationId);
        Add("Turnover base", r.TurnoverBase);
        Add("Outward turnover CGST", r.OutwardCgst);
        Add("Outward turnover SGST", r.OutwardSgst);
        Add("Inward reverse-charge CGST", r.InwardRcmCgst);
        Add("Inward reverse-charge SGST", r.InwardRcmSgst);
        Add("Inward reverse-charge IGST", r.InwardRcmIgst);
        Add("Inward reverse-charge Cess", r.InwardRcmCess);
        Add("3(iii) Payable CGST", r.PayableCgst);
        Add("3(iii) Payable SGST", r.PayableSgst);
        Add("3(iii) Payable IGST", r.PayableIgst);
        Add("3(iii) Payable Cess", r.PayableCess);
        Add("3(iv) Interest", r.Interest);
        StatusText = r.Applicable
            ? $"CMP-08 ready — composition rate {r.RateBasisPoints / 100m:0.##}%."
            : "Not applicable — CMP-08 is filed only by a Composition dealer.";
    }

    private void ProjectGstr4(DateOnly from, DateOnly to)
    {
        var r = Gstr4.Build(_company, from, to, ScopedRegistrationId);
        AddCount("Table 5 quarters", r.Quarters.Count);
        Add("4A Registered inward value", r.Inward.RegisteredValue);
        Add("4B Reverse-charge inward value", r.Inward.ReverseChargeValue);
        Add("4B Reverse-charge inward tax", r.Inward.ReverseChargeTax);
        Add("4C Unregistered inward value", r.Inward.UnregisteredValue);
        Add("4D Import-of-services value", r.Inward.ImportServiceValue);
        Add("Table 6 annual composition tax", r.AnnualCompositionTax);
        Add("Table 6 annual reverse-charge tax", r.AnnualRcmTax);
        StatusText = r.Applicable
            ? "GSTR-4 ready — Table 6 is the sum of the four quarterly CMP-08 figures by construction."
            : "Not applicable — GSTR-4 is filed only by a Composition dealer.";
    }

    private void ProjectGstr9a(DateOnly from, DateOnly to)
    {
        var r = Gstr9a.Build(_company, from, to, ScopedRegistrationId);
        Add("Total turnover", r.TotalTurnover);
        Add("Taxable turnover", r.TaxableTurnover);
        Add("Tax paid CGST", r.TaxPaidCgst);
        Add("Tax paid SGST", r.TaxPaidSgst);
        Add("Composition tax paid", r.CompositionTaxPaid);
        Add("Reverse-charge inward tax", r.RcmInwardTax);
        Add("Late fee", r.LateFee);

        // 🔴 Census row 6.13. This runs for a COMPOSITION dealer only, and that is not a limitation to work around —
        // it is the shape of ApplicableReturns: GSTR-9A is offered in the Composition arm alone, OpenGstOfflineReturns
        // bails when Returns is empty, and `preselect` can only select a form the arm already contains, so there is
        // no reachable state in which a Regular company projects GSTR-9A. (An earlier comment here claimed the
        // statement was raised "for a Regular one" as well; it never was, and could not be.
        // Gstr9aApplicabilityTests.A_regular_dealer_has_no_path_to_the_gstr9a_projection_at_all now pins that, so
        // the claim cannot silently come back.) The note still says something the not-applicable
        // status line does not: the status line answers "does THIS company file it", while the note answers "is this
        // form filed at all, and which form is the operative one" — and only the second stops a composition dealer
        // filing 9A instead of GSTR-4. See Gstr9aApplicabilityText for the sources.
        ApplicabilityNoteText = Gstr9aApplicabilityText;

        StatusText = r.Applicable
            ? "GSTR-9A computed — the tax paid is the sum of the four quarterly CMP-08 figures by construction. " +
              "The annual return a composition taxpayer files is GSTR-4; read the note above before filing anything."
            : "Not applicable — GSTR-9A is filed only by a Composition dealer.";
    }

    /// <summary>The government financial-period string <c>MMYYYY</c> for the selected period's end month.</summary>
    public string FinancialPeriodCode =>
        SelectedPeriod is { } p
            ? p.To.Month.ToString("D2", CultureInfo.InvariantCulture) + p.To.Year.ToString("D4", CultureInfo.InvariantCulture)
            : string.Empty;

    /// <summary>The file name the export writes, e.g. <c>GSTR-1_27AAPFU0939F1ZV_042024.json</c>.</summary>
    public string ExportFileName =>
        SelectedReturn is null || SelectedPeriod is null
            ? string.Empty
            : $"{SelectedReturn.Label}_{(string.IsNullOrWhiteSpace(FiledGstin) ? "NOGSTIN" : FiledGstin)}" +
              $"_{FinancialPeriodCode}.json";

    /// <summary>
    /// 🔴 <b>A11 review (T2-119 ii): the GSTIN THIS FILE IS FILED UNDER — the SELECTED registration's, not always
    /// the primary's.</b> Until the GSTR-1 payload took a registration, a multi-registration company's export threw
    /// <c>EnsureRegistrationScoped</c>'s refusal and no file was produced; now that it emits, the name mattered and
    /// was wrong. Measured on a Maharashtra primary + Tamil Nadu branch book with the branch selected: the payload
    /// correctly declared <c>gstin</c> 33AABCC1206D1ZM while the file was written as
    /// <c>GSTR-1_27AAPFU0939F1ZV_042024.json</c> — a return whose contents belong to one taxpayer, named after
    /// another. Falls back to the company GSTIN when the registration cannot be resolved, so a single-registration
    /// book's name is unchanged (ER-13).
    /// </summary>
    private string? FiledGstin =>
        _company.Gst?.FindRegistration(ScopedRegistrationId)?.Gstin ?? _company.Gst?.Gstin;

    /// <summary>Builds the offline JSON bytes for the selected return + period. Pure — writes nothing.</summary>
    public byte[] BuildJson()
    {
        if (SelectedReturn is null || SelectedPeriod is null) return [];
        var from = SelectedPeriod.From;
        var to = SelectedPeriod.To;
        return SelectedReturn.Kind switch
        {
            // 🔴 T2-119 (ii) / census 6.23: the GSTR-1 payload is emitted FOR THE SELECTED REGISTRATION, the same
            // ScopedRegistrationId the on-screen projection at ProjectGstr1 already uses. Vendor-attested: "If you
            // have multiple registrations, select the required GST Registration" (help.tallysolutions.com,
            // "Upload GSTR-1", opened by content). ⚠️ The six writers below still take none, so on a
            // multi-registration company each throws EnsureRegistrationScoped's refusal instead of emitting —
            // reported, not silently widened, because each needs its own projection scoped and tested.
            // 🔴 T2-123: GSTR-9 now takes it too, because its Table 7 (ITC reversed) was the one unscoped leg of
            // Gstr9.Build and the figure is emitted here. ~~Five writers still take none.~~ 🔴 GSTR-3B NOW TAKES IT
            // TOO: ProjectGstr3b already previewed the SELECTED registration while this line exported unscoped, so
            // on a multi-registration book the operator got a preview and then a refusal. FOUR still take none.
            GstOfflineReturnKind.Gstr1 => GstReturnJson.Gstr1(_company, from, to, ScopedRegistrationId),
            GstOfflineReturnKind.Gstr3b => GstReturnJson.Gstr3b(_company, from, to, ScopedRegistrationId),
            GstOfflineReturnKind.Gstr9 => GstReturnJson.Gstr9(_company, from, to, ScopedRegistrationId),
            GstOfflineReturnKind.Gstr9c => GstReturnJson.Gstr9c(_company, from, to),
            GstOfflineReturnKind.Cmp08 => GstReturnJson.Cmp08(_company, from, to),
            GstOfflineReturnKind.Gstr4 => GstReturnJson.Gstr4(_company, from, to),
            GstOfflineReturnKind.Gstr9a => GstReturnJson.Gstr9a(_company, from, to),
            _ => [],
        };
    }

    /// <summary>
    /// Ctrl+A / the Export button: writes the selected return's offline JSON to <see cref="ExportFolder"/> under
    /// <see cref="ExportFileName"/>. The bytes come straight off <see cref="BuildJson"/>; the write goes through the
    /// injectable <paramref name="writeBytes"/> seam (null ⇒ the real filesystem) so tests never touch disk. Returns
    /// true on success and sets <see cref="ExportStatus"/> either way.
    /// </summary>
    public bool ExportJson(Action<string, byte[]>? writeBytes = null)
    {
        if (SelectedReturn is null || SelectedPeriod is null)
        {
            ExportStatus = "Choose a return form and a filing period first.";
            return false;
        }

        try
        {
            var bytes = BuildJson();
            var folder = ExportFolder ?? string.Empty;
            var path = string.IsNullOrEmpty(folder) ? ExportFileName : Path.Combine(folder, ExportFileName);

            if (writeBytes is not null) writeBytes(path, bytes);
            else File.WriteAllBytes(path, bytes);

            ExportStatus = $"Exported {bytes.Length:#,0} bytes to {path}";
            return true;
        }
        catch (Exception ex)
        {
            ExportStatus = "Could not write the return file: " + ex.Message;
            return false;
        }
    }
}
