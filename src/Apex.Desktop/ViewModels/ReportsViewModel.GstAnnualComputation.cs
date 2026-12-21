using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Reports;
using Apex.Desktop.Services;

namespace Apex.Desktop.ViewModels;

/// <summary>The level a GST Annual Computation column shows (census 6.12 O1-O3, wave 16 track la).</summary>
public enum GstAnnualComputationLevel
{
    /// <summary>The overall summary — every section with its annual figure.</summary>
    Summary,
    /// <summary>A section's monthly summary.</summary>
    SectionMonths,
    /// <summary>A section's voucher register for one month.</summary>
    SectionRegister,
    /// <summary>The GST registration to draw the HSN/SAC summary for (a book with more than one).</summary>
    HsnRegistrations,
    /// <summary>The HSN/SAC Summary View — one row per HSN/SAC and rate for the year.</summary>
    HsnSummaryView,
    /// <summary>The HSN/SAC Registration Period View — the period-wise view.</summary>
    HsnPeriodView,
    /// <summary>The HSN/SAC rows of one period, after a period is chosen in the Registration Period View.</summary>
    HsnPeriod,
    /// <summary>The vouchers behind one HSN/SAC row at one rate.</summary>
    HsnTransactions,
    /// <summary>The voucher types behind Total Vouchers or Included in Return, with their counts (wave 17 mc, T2-200 (1)).</summary>
    VoucherTypes,
    /// <summary>The vouchers behind one line of the Total Vouchers section (wave 17 mc, T2-200 (1)).</summary>
    VoucherList,
}

/// <summary>Everything a GST Annual Computation column needs to rebuild its level: the level, the financial year,
/// the registration, and the section / window / side / HSN / rate it was drilled to.</summary>
public sealed record GstAnnualComputationDrill(
    GstAnnualComputationLevel Level,
    DateOnly FyFrom,
    DateOnly FyTo,
    Guid RegistrationId,
    GstAnnualSection Section = GstAnnualSection.OutwardTaxable,
    DateOnly? From = null,
    DateOnly? To = null,
    bool Inward = false,
    string? HsnSac = null,
    int RateBasisPoints = 0,
    GstAnnualCategory? Category = null,
    GstAnnualDocumentKind? DocumentKind = null,
    string? BreakupKey = null,
    GstAnnualVoucherLine Line = GstAnnualVoucherLine.Total,
    Guid? VoucherTypeId = null);

public sealed partial class ReportsViewModel
{
    /// <summary>Wave 16 la (census 6.12 O1-O4, IV-458..IV-462) — the level this column shows. <c>null</c> until a drill
    /// sets one, which means the overall summary for the report's financial year and primary registration.</summary>
    private GstAnnualComputationDrill? _gac;

    /// <summary>Which level each drillable row of the current level opens.</summary>
    private readonly Dictionary<ReportRow, GstAnnualComputationDrill> _gacNextByRow = new();

    /// <summary>Raised when a GST Annual Computation row is drilled to its next level (not a voucher): the shell opens
    /// that level as its own cascade column, so Esc returns to this one.</summary>
    public event Action<GstAnnualComputationDrill>? DrillToGstAnnualComputationRequested;

    /// <summary>True on any level of the GST Annual Computation — drives its own grid.</summary>
    public bool IsGstAnnualComputation => Kind == ReportKind.GstAnnualComputation;

    /// <summary>True on the HSN/SAC Summary View or Registration Period View — the two levels F5 switches between.</summary>
    public bool IsGstAnnualComputationHsnView =>
        IsGstAnnualComputation
        && _gac?.Level is GstAnnualComputationLevel.HsnSummaryView or GstAnnualComputationLevel.HsnPeriodView;

    /// <summary>True on the levels whose rows are HSN/SAC rows — they draw Type of Supply, UQC and Quantity in their own
    /// columns (wave 17 mc, T2-201); every other level draws a Vouchers count instead.</summary>
    public bool IsGstAnnualComputationHsnRows =>
        IsGstAnnualComputation
        && _gac?.Level is GstAnnualComputationLevel.HsnSummaryView or GstAnnualComputationLevel.HsnPeriod
            or GstAnnualComputationLevel.HsnTransactions;

    /// <summary>True on every level of the report that is not one of the HSN/SAC row levels.</summary>
    public bool IsGstAnnualComputationFigureRows => IsGstAnnualComputation && !IsGstAnnualComputationHsnRows;

    /// <summary>What this column is drawn for — the context Ctrl+J opens its exception lists in.</summary>
    public GstAnnualComputationDrill GstAnnualComputationContext => GacCurrent();

    /// <summary>Rebuilds this column in place, at its level, after a posting made over it (Alt+J).</summary>
    public void RefreshGstAnnualComputation()
    {
        if (IsGstAnnualComputation) Show(ReportKind.GstAnnualComputation);
    }

    /// <summary>The level this column is showing (the overall summary until a drill sets another).</summary>
    public GstAnnualComputationLevel GstAnnualComputationLevel =>
        _gac?.Level ?? ViewModels.GstAnnualComputationLevel.Summary;

    /// <summary>Shows <paramref name="drill"/>'s level in this column.</summary>
    public void ShowGstAnnualComputationLevel(GstAnnualComputationDrill drill)
    {
        _gac = drill ?? throw new ArgumentNullException(nameof(drill));
        Show(ReportKind.GstAnnualComputation);
    }

    /// <summary>
    /// <b>F5</b> on the HSN/SAC summary — the vendor's <i>"Press F5 to switch between Summary View and Registration
    /// Period View."</i> Switches this column between the two and rebuilds. False (and nothing changes) on any other
    /// level or report.
    /// </summary>
    public bool ToggleGstAnnualComputationHsnView()
    {
        if (!IsGstAnnualComputationHsnView || _gac is not { } d) return false;
        _gac = d with
        {
            Level = d.Level == GstAnnualComputationLevel.HsnSummaryView
                ? GstAnnualComputationLevel.HsnPeriodView
                : GstAnnualComputationLevel.HsnSummaryView,
        };
        Show(ReportKind.GstAnnualComputation);
        return true;
    }

    /// <summary>
    /// Up / Down on the GST Annual Computation move the row highlight Enter drills, over the drillable rows only,
    /// clamped at either end — the same rule as the Memorandum Register's mover (IV-451). Scoped to this report.
    /// </summary>
    public void MoveGstAnnualComputationHighlight(int direction)
    {
        if (!IsGstAnnualComputation || direction == 0) return;
        var drillable = Rows.Where(r => r.CanDrill).ToList();
        if (drillable.Count == 0) return;
        var at = SelectedRow is { } current ? drillable.IndexOf(current) : -1;
        var next = at < 0
            ? (direction > 0 ? 0 : drillable.Count - 1)
            : Math.Clamp(at + Math.Sign(direction), 0, drillable.Count - 1);
        SelectedRow = drillable[next];
    }

    /// <summary>The level to build: the drill this column was opened with, or the overall summary for the report's
    /// own financial year (F2 / Alt+F2) and the primary registration.</summary>
    private GstAnnualComputationDrill GacCurrent()
    {
        if (_gac is { } d) return d;
        var (from, to) = GstAnnualReturnWindow();
        return new GstAnnualComputationDrill(GstAnnualComputationLevel.Summary, from, to, GstScopedRegistrationId);
    }

    private void BuildGstAnnualComputation()
    {
        _gacNextByRow.Clear();
        IsTwoColumn = false;
        // The level decides which of the two grids draws; the kind has not changed on a drill or a refresh.
        OnPropertyChanged(nameof(IsGstAnnualComputationHsnRows));
        OnPropertyChanged(nameof(IsGstAnnualComputationFigureRows));
        var d = GacCurrent();
        Title = GacTitle(d);
        var gstin = _company.Gst?.FindRegistration(d.RegistrationId)?.Gstin ?? _company.Gst?.Gstin;
        Subtitle = $"{CompanyName}  —  FY {FormatDate(d.FyFrom)} to {FormatDate(d.FyTo)}  ·  "
                   + (string.IsNullOrWhiteSpace(gstin) ? "GSTIN —" : $"GSTIN {gstin}");

        if (!_company.GstEnabled)
        {
            GacNote("GST is not enabled. Enable it under F11 Features → GST.");
            return;
        }
        if (_company.Gst?.RegistrationType == GstRegistrationType.Composition)
        {
            GacNote("Not applicable — the GST annual computation feeds GSTR-9, filed only by a Regular GST taxpayer.");
            return;
        }

        try
        {
            switch (d.Level)
            {
                case GstAnnualComputationLevel.Summary: GacSummary(d); break;
                case GstAnnualComputationLevel.SectionMonths: GacSectionMonths(d); break;
                case GstAnnualComputationLevel.SectionRegister: GacSectionRegister(d); break;
                case GstAnnualComputationLevel.HsnRegistrations: GacHsnRegistrations(d); break;
                case GstAnnualComputationLevel.HsnSummaryView: GacHsnSummaryView(d); break;
                case GstAnnualComputationLevel.HsnPeriodView: GacHsnPeriodView(d); break;
                case GstAnnualComputationLevel.HsnPeriod: GacHsnPeriod(d); break;
                case GstAnnualComputationLevel.HsnTransactions: GacHsnTransactions(d); break;
                case GstAnnualComputationLevel.VoucherTypes: GacVoucherTypes(d); break;
                case GstAnnualComputationLevel.VoucherList: GacVoucherList(d); break;
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            // The engines refuse an inconsistent book by throwing; say so on the grid rather than crash the shell.
            GacNote("This report could not be built: " + ex.Message);
        }
    }

    private string GacTitle(GstAnnualComputationDrill d)
    {
        const string root = "GST Annual Computation";
        var side = d.Inward ? "Inward" : "Outward";
        return d.Level switch
        {
            GstAnnualComputationLevel.Summary => root,
            GstAnnualComputationLevel.SectionMonths => $"{root} — {GacSectionLabel(d)}",
            // A breakup row's register covers the year and is named by its place; a month's by the month.
            GstAnnualComputationLevel.SectionRegister => d.BreakupKey is { } key
                ? $"{root} — Voucher Register — {GstAnnualComputation.BreakupCaptionOf(key)}"
                : $"{root} — Voucher Register — {MonthLabel(d.From!.Value)}",
            GstAnnualComputationLevel.VoucherTypes =>
                $"{root} — {GstAnnualComputation.CaptionOf(d.Line)} — Voucher Types",
            GstAnnualComputationLevel.VoucherList => $"{root} — {GstAnnualComputation.CaptionOf(d.Line)}"
                + (d.VoucherTypeId is { } t ? $" — {_company.FindVoucherType(t)?.Name}" : string.Empty),
            GstAnnualComputationLevel.HsnRegistrations => $"{root} — HSN/SAC Summary ({side}) — Select GST Registration",
            GstAnnualComputationLevel.HsnSummaryView => $"{root} — HSN/SAC Summary ({side}) — Summary View",
            GstAnnualComputationLevel.HsnPeriodView =>
                $"{root} — HSN/SAC Summary ({side}) — Registration Period View",
            GstAnnualComputationLevel.HsnPeriod => $"{root} — HSN/SAC Summary ({side}) — {MonthLabel(d.From!.Value)}",
            GstAnnualComputationLevel.HsnTransactions =>
                $"{root} — HSN/SAC {d.HsnSac} @ {RateLabel(d.RateBasisPoints)} ({side}) — Transactions",
            _ => root,
        };
    }

    // ------------------------------------------------------------------------------------------ levels

    private void GacSummary(GstAnnualComputationDrill d)
    {
        var ret = Gstr9.Build(_company, d.FyFrom, d.FyTo, d.RegistrationId);
        GacScopeNote(d);
        GacTotalVouchers(d);

        GacHeader("Liability");
        // Wave 18 nd (T2-211): 4F and 5C are rows of their own, in the form's order.
        foreach (var s in new[] { GstAnnualSection.OutwardTaxable, GstAnnualSection.Advances,
                     GstAnnualSection.InwardReverseCharge, GstAnnualSection.OutwardNotTaxable,
                     GstAnnualSection.OutwardReverseCharge })
            GacSection(d, ret, s);

        GacHeader("Input Tax Credit");
        GacSection(d, ret, GstAnnualSection.ItcAvailed);
        GacSection(d, ret, GstAnnualSection.ItcReclaimed);

        GacHeader("ITC Reversal and Ineligible ITC Declared");
        GacSection(d, ret, GstAnnualSection.ItcReversed);

        GacHeader("HSN/SAC Summary");
        GacRow("17  HSN/SAC summary of outward supplies", HsnTotal(ret.Table17Hsn),
            HsnEntry(d, inward: false), Window(d));
        GacRow("18  HSN/SAC summary of inward supplies", HsnTotal(ret.Table18InwardHsn),
            HsnEntry(d, inward: true), Window(d));

        GacOtherRegistrations(d);
    }

    /// <summary>
    /// The Total Vouchers section (wave 17 mc, T2-200 (1), IV-518). Included in Return + Not relevant + Uncertain is the
    /// total, and the three lines under Included in Return are its own split by HSN/SAC. Total and Included in Return
    /// open their voucher types first (the vendor's "voucher-type breakup"); the others open their vouchers.
    /// </summary>
    private void GacTotalVouchers(GstAnnualComputationDrill d)
    {
        var entries = GstAnnualComputation.Vouchers(_company, d.FyFrom, d.FyTo, d.RegistrationId);
        foreach (var (line, depth) in new[]
                 {
                     (GstAnnualVoucherLine.Total, 0), (GstAnnualVoucherLine.IncludedInReturn, 1),
                     (GstAnnualVoucherLine.IncludedInHsn, 2), (GstAnnualVoucherLine.IncompleteHsn, 2),
                     (GstAnnualVoucherLine.HsnNotApplicable, 2), (GstAnnualVoucherLine.NotRelevant, 1),
                     (GstAnnualVoucherLine.Uncertain, 1),
                 })
            GacCountRow(Under(depth, GstAnnualComputation.CaptionOf(line)),
                GstAnnualComputation.VouchersOf(entries, line).Count,
                d with
                {
                    Level = line is GstAnnualVoucherLine.Total or GstAnnualVoucherLine.IncludedInReturn
                        ? GstAnnualComputationLevel.VoucherTypes
                        : GstAnnualComputationLevel.VoucherList,
                    Line = line,
                });
    }

    /// <summary>One section: its GSTR-9 figure, then its category rows (T2-200 (3)/(4), IV-519/IV-521). Every row opens the
    /// same levels for its own part of the section. If the categories ever fall short of the return the gap is shown.</summary>
    private void GacSection(GstAnnualComputationDrill d, Gstr9 ret, GstAnnualSection section)
    {
        var next = d with { Level = GstAnnualComputationLevel.SectionMonths, Section = section };
        var annual = GstAnnualComputation.AnnualFigures(ret, section);
        GacRow(GstAnnualComputation.CaptionOf(section), annual, next, Window(d));

        var contributions = GstAnnualComputation.Contributions(_company, d.FyFrom, d.FyTo, d.RegistrationId, section);
        // 4G and 6H are one category each, the section itself: a second, identical row would say nothing. A
        // one-category section still shows the supply / credit-note / debit-note rows that make it up (5C's 5H / 5I).
        var single = GstAnnualComputation.CategoriesOf(section).Count == 1;
        foreach (var c in GstAnnualComputation.CategoryRows(section, contributions))
        {
            if (single && c.Kind is null) continue;
            GacRow(Under(single || c.Kind is null ? 1 : 2, c.Caption), c.Figures,
                next with { Category = c.Category, DocumentKind = c.Kind }, Window(d));
        }
        var gap = annual.Minus(GstAnnualComputation.Sum(contributions));
        if (!gap.IsZero) GacRow(Under(1, "Not attributed to a category"), gap, next: null, window: null);
    }

    /// <summary>On a book with more than one registration, a row per OTHER registration that opens this same summary for
    /// it, so a branch's sections are reached by the same keys (IV-522, closing IV-461's gap).</summary>
    private void GacOtherRegistrations(GstAnnualComputationDrill d)
    {
        var current = _company.Gst?.FindRegistration(d.RegistrationId)?.Id;
        var others = GstAnnualComputation.Registrations(_company).Where(r => r.Id != current).ToList();
        if (others.Count == 0) return;
        GacHeader("Other GST Registrations");
        foreach (var r in others)
            GacLinkRow($"{r.Name}  ·  GSTIN {r.Gstin ?? "—"}",
                d with { Level = GstAnnualComputationLevel.Summary, RegistrationId = r.Id });
    }

    /// <summary>The level Enter on an HSN/SAC summary row opens: the registration list when the book holds more than
    /// one registration this report can be drawn for (vendor: "Drill down from Outward or Inward Supplies, and then
    /// select the required GST registration."), otherwise the Summary View directly.</summary>
    private GstAnnualComputationDrill HsnEntry(GstAnnualComputationDrill d, bool inward) =>
        GstAnnualComputation.Registrations(_company).Count > 1
            ? d with { Level = GstAnnualComputationLevel.HsnRegistrations, Inward = inward }
            : d with { Level = GstAnnualComputationLevel.HsnSummaryView, Inward = inward };

    private void GacSectionMonths(GstAnnualComputationDrill d)
    {
        GacScopeNote(d);
        var contributions = GstAnnualComputation.Select(
            GstAnnualComputation.Contributions(_company, d.FyFrom, d.FyTo, d.RegistrationId, d.Section),
            d.Category, d.DocumentKind, breakupKey: null);
        // A whole section's month is that month's GSTR-3B; a category has no line of its own there, so its month is the
        // sum of its vouchers.
        var months = d.Category is null
            ? GstAnnualComputation.MonthlySummary(_company, d.FyFrom, d.RegistrationId, d.Section)
            : GstAnnualComputation.Months(d.FyFrom)
                .Select(m => new GstAnnualMonthRow(m.From, m.To,
                    GstAnnualComputation.Sum(contributions.Where(c => c.Date >= m.From && c.Date <= m.To))))
                .ToList();
        foreach (var m in months)
            GacRow(MonthLabel(m.From), m.Figures,
                d with { Level = GstAnnualComputationLevel.SectionRegister, From = m.From, To = m.To },
                new PeriodRange(m.From, m.To));
        var total = months.Aggregate(GstAnnualFigures.Zero, (s, m) => s.Plus(m.Figures));
        GacTotal("Grand Total", total);
        // Every month is one GSTR-3B and GSTR-9 is their sum, so this never shows; if it ever does, the operator
        // sees the gap here instead of a total that silently disagrees with the return.
        var annual = d.Category is null
            ? GstAnnualComputation.AnnualFigures(Gstr9.Build(_company, d.FyFrom, d.FyTo, d.RegistrationId), d.Section)
            : GstAnnualComputation.Sum(contributions);
        var gap = annual.Minus(total);
        if (!gap.IsZero) GacTotal("Difference from the annual return", gap);

        // T2-200 (2), IV-520: the same year by place of supply (or, for reverse charge, by supply type).
        var breakup = GstAnnualComputation.Breakup(d.Section, contributions);
        if (breakup.Count == 0) return;
        GacHeader(GstAnnualComputation.BreakupHeadingOf(d.Section));
        foreach (var b in breakup)
            GacRow(b.Caption, b.Figures,
                d with { Level = GstAnnualComputationLevel.SectionRegister, From = d.FyFrom, To = d.FyTo, BreakupKey = b.Key },
                Window(d));
        var unplaced = annual.Minus(breakup.Aggregate(GstAnnualFigures.Zero, (s, b) => s.Plus(b.Figures)));
        if (!unplaced.IsZero) GacRow("Not attributed to a voucher", unplaced, next: null, window: null);
    }

    private void GacSectionRegister(GstAnnualComputationDrill d)
    {
        GacScopeNote(d);
        if (d.Category is not null || d.BreakupKey is not null)
        {
            // Part of a section: a category, a breakup row, or both. Its total is its own vouchers'.
            GacNote(GacSectionLabel(d));
            var rows = GstAnnualComputation.VoucherRows(_company, GstAnnualComputation.Select(
                GstAnnualComputation.Contributions(_company, d.From!.Value, d.To!.Value, d.RegistrationId, d.Section),
                d.Category, d.DocumentKind, d.BreakupKey));
            foreach (var r in rows)
                GacVoucherRow(r.Date, r.Number, r.Party, r.VoucherType, r.Figures, r.VoucherId);
            if (rows.Count == 0) GacNote("No vouchers in this period for this category.");
            GacTotal("Grand Total", rows.Aggregate(GstAnnualFigures.Zero, (s, r) => s.Plus(r.Figures)));
            return;
        }
        var reg = GstAnnualComputation.Register(_company, d.From!.Value, d.To!.Value, d.RegistrationId, d.Section);
        foreach (var r in reg.Rows)
            GacVoucherRow(r.Date, r.Number, r.Party, r.VoucherType, r.Figures, r.VoucherId);
        if (!reg.Unattributed.IsZero)
            GacRow("Not attributed to a voucher", reg.Unattributed, next: null, window: null);
        if (reg.Rows.Count == 0 && reg.Unattributed.IsZero)
            GacNote("No vouchers in this month for this section.");
        GacTotal(GstAnnualComputation.IsReadOffGstr1(d.Section)
            ? "Total (as on GSTR-1 for the month)" : "Total (as on GSTR-3B for the month)", reg.MonthFigure);
    }

    private void GacHsnRegistrations(GstAnnualComputationDrill d)
    {
        foreach (var r in GstAnnualComputation.Registrations(_company))
        {
            var rows = GstAnnualComputation.HsnSummary(_company, d.FyFrom, d.FyTo, r.Id, d.Inward);
            GacRow($"{r.Name}  ·  GSTIN {r.Gstin ?? "—"}",
                rows.Aggregate(GstAnnualFigures.Zero, (s, h) => s.Plus(h.Figures)),
                d with { Level = GstAnnualComputationLevel.HsnSummaryView, RegistrationId = r.Id }, Window(d));
        }
    }

    private void GacHsnSummaryView(GstAnnualComputationDrill d)
    {
        GacScopeNote(d);
        GacNote("Summary View  ·  F5: Registration Period View");
        var rows = GstAnnualComputation.HsnSummary(_company, d.FyFrom, d.FyTo, d.RegistrationId, d.Inward);
        GacHsnRows(rows, d, d.FyFrom, d.FyTo);
    }

    private void GacHsnPeriodView(GstAnnualComputationDrill d)
    {
        GacScopeNote(d);
        GacNote("Registration Period View  ·  F5: Summary View");
        var months = GstAnnualComputation.HsnPeriods(_company, d.FyFrom, d.RegistrationId, d.Inward);
        foreach (var m in months)
            GacRow(MonthLabel(m.From), m.Figures,
                d with { Level = GstAnnualComputationLevel.HsnPeriod, From = m.From, To = m.To },
                new PeriodRange(m.From, m.To));
        GacTotal("Grand Total", months.Aggregate(GstAnnualFigures.Zero, (s, m) => s.Plus(m.Figures)));
    }

    private void GacHsnPeriod(GstAnnualComputationDrill d)
    {
        GacScopeNote(d);
        var rows = GstAnnualComputation.HsnForPeriod(_company, d.From!.Value, d.To!.Value, d.RegistrationId, d.Inward);
        GacHsnRows(rows, d, d.From!.Value, d.To!.Value);
    }

    private void GacHsnRows(IReadOnlyList<GstAnnualHsnRow> rows, GstAnnualComputationDrill d, DateOnly from, DateOnly to)
    {
        foreach (var h in rows)
            GacRow(HsnLabel(h.HsnSac, h.Description, h.RateBasisPoints), h.Figures,
                d with
                {
                    Level = GstAnnualComputationLevel.HsnTransactions, From = from, To = to,
                    HsnSac = h.HsnSac, RateBasisPoints = h.RateBasisPoints,
                },
                new PeriodRange(from, to), new HsnCells(h.TypeOfSupply, h.Uqc, h.Quantity));
        if (rows.Count == 0) GacNote("No HSN/SAC rows for this period.");
        GacTotal("Grand Total", rows.Aggregate(GstAnnualFigures.Zero, (s, h) => s.Plus(h.Figures)));
    }

    private void GacHsnTransactions(GstAnnualComputationDrill d)
    {
        GacScopeNote(d);
        var from = d.From ?? d.FyFrom;
        var to = d.To ?? d.FyTo;
        var rows = GstAnnualComputation.HsnTransactions(_company, from, to, d.RegistrationId, d.Inward,
            d.HsnSac ?? string.Empty, d.RateBasisPoints);
        foreach (var r in rows)
            GacVoucherRow(r.Date, r.Number, r.Party, r.VoucherType, r.Figures, r.VoucherId,
                new HsnCells(r.TypeOfSupply, r.Uqc, r.Quantity));
        if (rows.Count == 0) GacNote("No vouchers for this HSN/SAC and rate in the period.");
        GacTotal("Grand Total", rows.Aggregate(GstAnnualFigures.Zero, (s, r) => s.Plus(r.Figures)));
    }

    // ------------------------------------------------------------------------------------------ Total Vouchers levels

    private IReadOnlyList<GstAnnualVoucherEntry> GacEntries(GstAnnualComputationDrill d) =>
        GstAnnualComputation.VouchersOf(
            GstAnnualComputation.Vouchers(_company, d.FyFrom, d.FyTo, d.RegistrationId), d.Line);

    private void GacVoucherTypes(GstAnnualComputationDrill d)
    {
        GacScopeNote(d);
        var entries = GacEntries(d);
        foreach (var g in entries.GroupBy(e => (e.VoucherTypeId, e.VoucherType)).OrderBy(g => g.Key.VoucherType, StringComparer.Ordinal))
            GacCountRow(g.Key.VoucherType, g.Count(),
                d with { Level = GstAnnualComputationLevel.VoucherList, VoucherTypeId = g.Key.VoucherTypeId });
        if (entries.Count == 0) GacNote("No vouchers.");
        Rows.Add(new ReportRow { Col1 = GstAnnualComputation.CaptionOf(d.Line), Col8 = Count(entries.Count), IsTotal = true });
    }

    private void GacVoucherList(GstAnnualComputationDrill d)
    {
        GacScopeNote(d);
        var entries = GacEntries(d).Where(e => d.VoucherTypeId is null || e.VoucherTypeId == d.VoucherTypeId).ToList();
        foreach (var e in entries)
            Rows.Add(new ReportRow
            {
                Col1 = $"{FormatDate(e.Date)}  {e.Number}  {e.Party}  ({e.VoucherType})"
                       + (e.Reason.Length == 0 ? string.Empty : $"  —  {e.Reason}"),
                DrillVoucherId = e.IsStockVoucher ? Guid.Empty : e.VoucherId,
                DrillInventoryVoucherId = e.IsStockVoucher ? e.VoucherId : Guid.Empty,
            });
        if (entries.Count == 0) GacNote("No vouchers.");
        Rows.Add(new ReportRow { Col1 = "Number of vouchers", Col8 = Count(entries.Count), IsTotal = true });
    }

    // ------------------------------------------------------------------------------------------ rows

    /// <summary>The three cells only an HSN/SAC row has (T2-201).</summary>
    private sealed record HsnCells(string TypeOfSupply, string? Uqc, decimal Quantity)
    {
        /// <summary>A service states no unit and no quantity, so its cell is blank rather than zero.</summary>
        public string QuantityText => string.IsNullOrEmpty(Uqc) && Quantity == 0m ? string.Empty : Qty(Quantity);
    }

    /// <summary>The label of a row that is part of the row above it.</summary>
    private static string Under(int depth, string label) => new string(' ', depth * 4) + label;

    private static string Count(int n) => n.ToString(CultureInfo.InvariantCulture);

    /// <summary>The section, or the category of it, that a drill stands for.</summary>
    private static string GacSectionLabel(GstAnnualComputationDrill d) => d.Category is { } c
        ? GstAnnualComputation.CaptionOf(c, d.DocumentKind)
        : GstAnnualComputation.CaptionOf(d.Section);

    private void GacCountRow(string label, int count, GstAnnualComputationDrill next)
    {
        var row = new ReportRow { Col1 = label, Col8 = Count(count), DrillPeriod = Window(next) };
        _gacNextByRow[row] = next;
        Rows.Add(row);
    }

    private void GacLinkRow(string label, GstAnnualComputationDrill next)
    {
        var row = new ReportRow { Col1 = label, DrillPeriod = Window(next) };
        _gacNextByRow[row] = next;
        Rows.Add(row);
    }

    private static PeriodRange Window(GstAnnualComputationDrill d) => new(d.FyFrom, d.FyTo);

    /// <summary>On a book with more than one registration, names the one this level is drawn for.</summary>
    private void GacScopeNote(GstAnnualComputationDrill d)
    {
        if (_company.Gst is not { IsMultiRegistration: true } gst) return;
        var r = gst.FindRegistration(d.RegistrationId);
        GacNote($"GST Registration: {r?.Name ?? "—"}  ·  GSTIN {r?.Gstin ?? "—"}");
    }

    private void GacHeader(string text) => Rows.Add(new ReportRow { Col1 = text, IsHeader = true });

    private void GacNote(string text) => Rows.Add(new ReportRow { Col1 = text, IsHeader = true });

    private void GacRow(string label, GstAnnualFigures f, GstAnnualComputationDrill? next, PeriodRange? window,
        HsnCells? hsn = null)
    {
        var row = new ReportRow
        {
            Col1 = label,
            Col2 = IndianFormat.Amount(f.Taxable),
            Col3 = IndianFormat.Amount(f.Igst),
            Col4 = IndianFormat.Amount(f.Cgst),
            Col5 = IndianFormat.Amount(f.Sgst),
            Col6 = IndianFormat.Amount(f.Cess),
            Col7 = IndianFormat.Amount(f.TotalTax),
            Secondary = hsn?.TypeOfSupply ?? string.Empty,
            Col8 = hsn?.Uqc ?? string.Empty,
            Amount = hsn?.QuantityText ?? string.Empty,
            // The drill key that makes the row drillable (ReportRow.CanDrill) is the window it stands for.
            DrillPeriod = next is null ? null : window,
        };
        if (next is not null) _gacNextByRow[row] = next;
        Rows.Add(row);
    }

    private void GacVoucherRow(DateOnly date, string number, string party, string type, GstAnnualFigures f, Guid voucherId,
        HsnCells? hsn = null) =>
        Rows.Add(new ReportRow
        {
            Col1 = $"{FormatDate(date)}  {number}  {party}  ({type})",
            Col2 = IndianFormat.Amount(f.Taxable),
            Col3 = IndianFormat.Amount(f.Igst),
            Col4 = IndianFormat.Amount(f.Cgst),
            Col5 = IndianFormat.Amount(f.Sgst),
            Col6 = IndianFormat.Amount(f.Cess),
            Col7 = IndianFormat.Amount(f.TotalTax),
            Secondary = hsn?.TypeOfSupply ?? string.Empty,
            Col8 = hsn?.Uqc ?? string.Empty,
            Amount = hsn?.QuantityText ?? string.Empty,
            DrillVoucherId = voucherId,
        });

    private void GacTotal(string label, GstAnnualFigures f) =>
        Rows.Add(new ReportRow
        {
            Col1 = label,
            Col2 = IndianFormat.AmountAlways(f.Taxable),
            Col3 = IndianFormat.AmountAlways(f.Igst),
            Col4 = IndianFormat.AmountAlways(f.Cgst),
            Col5 = IndianFormat.AmountAlways(f.Sgst),
            Col6 = IndianFormat.AmountAlways(f.Cess),
            Col7 = IndianFormat.AmountAlways(f.TotalTax),
            IsTotal = true,
        });

    private static GstAnnualFigures HsnTotal(IEnumerable<Gstr1HsnRow> rows) =>
        rows.Aggregate(GstAnnualFigures.Zero, (s, h) => s.Plus(new GstAnnualFigures(h.TaxableValue, h.Igst, h.Cgst, h.Sgst, h.Cess)));

    private static string MonthLabel(DateOnly d) => d.ToString("MMMM yyyy", CultureInfo.InvariantCulture);

    /// <summary>"18%", "2.5%", "0%" from basis points.</summary>
    internal static string RateLabel(int basisPoints) =>
        (basisPoints / 100m).ToString("0.##", CultureInfo.InvariantCulture) + "%";

    private static string Qty(decimal q) => q.ToString("0.###", CultureInfo.InvariantCulture);

    private static string HsnLabel(string hsn, string description, int rate) =>
        $"{hsn}  {description}  @ {RateLabel(rate)}";
}
