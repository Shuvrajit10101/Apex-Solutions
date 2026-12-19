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
    int RateBasisPoints = 0);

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
            GstAnnualComputationLevel.SectionMonths => $"{root} — {GstAnnualComputation.CaptionOf(d.Section)}",
            GstAnnualComputationLevel.SectionRegister =>
                $"{root} — Voucher Register — {MonthLabel(d.From!.Value)}",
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

        GacHeader("Liability");
        foreach (var s in new[] { GstAnnualSection.OutwardTaxable, GstAnnualSection.InwardReverseCharge,
                     GstAnnualSection.OutwardNotTaxable })
            GacRow(GstAnnualComputation.CaptionOf(s), GstAnnualComputation.AnnualFigures(ret, s),
                d with { Level = GstAnnualComputationLevel.SectionMonths, Section = s }, Window(d));

        GacHeader("Input Tax Credit");
        GacRow(GstAnnualComputation.CaptionOf(GstAnnualSection.ItcAvailed),
            GstAnnualComputation.AnnualFigures(ret, GstAnnualSection.ItcAvailed),
            d with { Level = GstAnnualComputationLevel.SectionMonths, Section = GstAnnualSection.ItcAvailed }, Window(d));
        GacRow("7  ITC reversed and ineligible ITC declared", new GstAnnualFigures(Money.Zero, Money.Zero, Money.Zero,
            Money.Zero, ret.Table7Cess), next: null, window: null, totalTaxOverride: ret.Table7ItcReversed);

        GacHeader("HSN/SAC Summary");
        GacRow("17  HSN/SAC summary of outward supplies", HsnTotal(ret.Table17Hsn),
            HsnEntry(d, inward: false), Window(d));
        GacRow("18  HSN/SAC summary of inward supplies", HsnTotal(ret.Table18InwardHsn),
            HsnEntry(d, inward: true), Window(d));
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
        var months = GstAnnualComputation.MonthlySummary(_company, d.FyFrom, d.RegistrationId, d.Section);
        foreach (var m in months)
            GacRow(MonthLabel(m.From), m.Figures,
                d with { Level = GstAnnualComputationLevel.SectionRegister, From = m.From, To = m.To },
                new PeriodRange(m.From, m.To));
        var total = months.Aggregate(GstAnnualFigures.Zero, (s, m) => s.Plus(m.Figures));
        GacTotal("Grand Total", total);
        // Every month is one GSTR-3B and GSTR-9 is their sum, so this never shows; if it ever does, the operator
        // sees the gap here instead of a total that silently disagrees with the return.
        var annual = GstAnnualComputation.AnnualFigures(Gstr9.Build(_company, d.FyFrom, d.FyTo, d.RegistrationId), d.Section);
        var gap = annual.Minus(total);
        if (!gap.IsZero) GacTotal("Difference from the annual return", gap);
    }

    private void GacSectionRegister(GstAnnualComputationDrill d)
    {
        GacScopeNote(d);
        var reg = GstAnnualComputation.Register(_company, d.From!.Value, d.To!.Value, d.RegistrationId, d.Section);
        foreach (var r in reg.Rows)
            GacVoucherRow(r.Date, r.Number, r.Party, r.VoucherType, r.Figures, r.VoucherId);
        if (!reg.Unattributed.IsZero)
            GacRow("Not attributed to a voucher", reg.Unattributed, next: null, window: null);
        if (reg.Rows.Count == 0 && reg.Unattributed.IsZero)
            GacNote("No vouchers in this month for this section.");
        GacTotal("Total (as on GSTR-3B for the month)", reg.MonthFigure);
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
            GacRow(HsnLabel(h.HsnSac, h.Description, h.RateBasisPoints, h.Uqc, h.Quantity), h.Figures,
                d with
                {
                    Level = GstAnnualComputationLevel.HsnTransactions, From = from, To = to,
                    HsnSac = h.HsnSac, RateBasisPoints = h.RateBasisPoints,
                },
                new PeriodRange(from, to));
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
            GacVoucherRow(r.Date, r.Number, r.Party,
                r.VoucherType + (string.IsNullOrEmpty(r.Uqc) ? string.Empty : $", {Qty(r.Quantity)} {r.Uqc}"),
                r.Figures, r.VoucherId);
        if (rows.Count == 0) GacNote("No vouchers for this HSN/SAC and rate in the period.");
        GacTotal("Grand Total", rows.Aggregate(GstAnnualFigures.Zero, (s, r) => s.Plus(r.Figures)));
    }

    // ------------------------------------------------------------------------------------------ rows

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
        Money? totalTaxOverride = null)
    {
        var row = new ReportRow
        {
            Col1 = label,
            Col2 = IndianFormat.Amount(f.Taxable),
            Col3 = IndianFormat.Amount(f.Igst),
            Col4 = IndianFormat.Amount(f.Cgst),
            Col5 = IndianFormat.Amount(f.Sgst),
            Col6 = IndianFormat.Amount(f.Cess),
            Col7 = IndianFormat.Amount(totalTaxOverride ?? f.TotalTax),
            // The drill key that makes the row drillable (ReportRow.CanDrill) is the window it stands for.
            DrillPeriod = next is null ? null : window,
        };
        if (next is not null) _gacNextByRow[row] = next;
        Rows.Add(row);
    }

    private void GacVoucherRow(DateOnly date, string number, string party, string type, GstAnnualFigures f, Guid voucherId) =>
        Rows.Add(new ReportRow
        {
            Col1 = $"{FormatDate(date)}  {number}  {party}  ({type})",
            Col2 = IndianFormat.Amount(f.Taxable),
            Col3 = IndianFormat.Amount(f.Igst),
            Col4 = IndianFormat.Amount(f.Cgst),
            Col5 = IndianFormat.Amount(f.Sgst),
            Col6 = IndianFormat.Amount(f.Cess),
            Col7 = IndianFormat.Amount(f.TotalTax),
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

    private static string HsnLabel(string hsn, string description, int rate, string? uqc, decimal quantity) =>
        $"{hsn}  {description}  @ {RateLabel(rate)}"
        + (string.IsNullOrEmpty(uqc) ? string.Empty : $"  ·  {Qty(quantity)} {uqc}");
}
