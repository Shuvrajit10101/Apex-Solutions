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
using SetOff = Apex.Ledger.Services.GstSetOffService;

namespace Apex.Desktop.ViewModels;

/// <summary>One Table-6.1 credit-utilisation line of the ITC set-off (creditHead → liabilityHead + amount).</summary>
public sealed class ItcSetOffLineRowVm
{
    public string CreditHead { get; init; } = string.Empty;
    public string LiabilityHead { get; init; } = string.Empty;
    public string Amount { get; init; } = string.Empty;
}

/// <summary>
/// The <b>Rule-88A / §49A ITC set-off</b> report page — <b>display only</b> (Reports → Statutory Reports → GST Returns
/// (Advanced) → ITC Set-Off; Phase 9 UI-1; RQ-21). Projects the pure <see cref="SetOff.Allocate"/> allocator over a
/// demand whose liability side is <see cref="GstOutputLiability"/> (the tax GSTR-3B files in 3.1(a) and 3.1(b), net
/// advances included; RCM output, incl. its ring-fenced cess, = cash-only) and whose <b>credit side is the real Input-ledger pool</b> read from
/// <see cref="ElectronicLedgersView"/> — the same pool the Electronic Ledgers screen shows, net of reversals and prior
/// set-off and inclusive of the opening balance, so the two screens agree by construction. It shows the compliant
/// default per-head Table-6.1 utilisation, the residual cash payable and the carried-forward credit.
/// <b>It posts nothing</b> — this is a read-only what-if projection; the actual set-off is
/// posted by the S7 engine, not here. Gated: Regular GST company (ER-13). MVVM boundary: engine only; deterministic.
/// </summary>
public sealed partial class ItcSetOffReportViewModel : ViewModelBase, IFyScopedGstReportPage
{
    private readonly Company _company;

    [ObservableProperty] private string _title = "ITC Set-Off (Rule 88A) — projection";
    [ObservableProperty] private string _subtitle = string.Empty;

    // Demand — liability + credit per head (the set-off inputs, derived from GSTR-3B).
    [ObservableProperty] private string _liabCgstText = "0.00";
    [ObservableProperty] private string _liabSgstText = "0.00";
    [ObservableProperty] private string _liabIgstText = "0.00";
    [ObservableProperty] private string _liabRcmCashText = "0.00";
    [ObservableProperty] private string _creditCgstText = "0.00";
    [ObservableProperty] private string _creditSgstText = "0.00";
    [ObservableProperty] private string _creditIgstText = "0.00";
    [ObservableProperty] private string _creditCessText = "0.00";

    // Residual cash payable per head + closing credit per head.
    [ObservableProperty] private string _cashCgstText = "0.00";
    [ObservableProperty] private string _cashSgstText = "0.00";
    [ObservableProperty] private string _cashIgstText = "0.00";
    [ObservableProperty] private string _cashCessText = "0.00";
    [ObservableProperty] private string _cashRcmText = "0.00";
    [ObservableProperty] private string _totalCashText = "0.00";
    [ObservableProperty] private string _totalCreditUtilisedText = "0.00";
    [ObservableProperty] private string _closingCgstText = "0.00";
    [ObservableProperty] private string _closingSgstText = "0.00";
    [ObservableProperty] private string _closingIgstText = "0.00";
    [ObservableProperty] private string _closingCessText = "0.00";

    [ObservableProperty] private string _statusText = string.Empty;

    /// <summary>The liability the demand was built from; its brought / carried forward parts are exported when present.</summary>
    private GstOutputLiability? _liability;

    private GstAdvFyOption? _selectedYear;

    /// <summary>The financial years the set-off can be projected for (the company FY + the two prior).</summary>
    public ObservableCollection<GstAdvFyOption> FinancialYears { get; } = new();

    /// <summary>The Table-6.1 credit-utilisation lines of the compliant default allocation.</summary>
    public ObservableCollection<ItcSetOffLineRowVm> Lines { get; } = new();

    public ItcSetOffReportViewModel(Company company)
    {
        _company = company ?? throw new ArgumentNullException(nameof(company));

        var fyStart = company.FinancialYearStart.Year;
        for (var y = fyStart; y >= fyStart - 2; y--)
            FinancialYears.Add(new GstAdvFyOption { StartYear = y });

        _selectedYear = FinancialYears.FirstOrDefault();
        Rebuild();
    }

    /// <summary>The selected financial year; changing it re-projects the set-off.</summary>
    public GstAdvFyOption? SelectedYear
    {
        get => _selectedYear;
        set { if (SetProperty(ref _selectedYear, value)) Rebuild(); }
    }

    /// <summary>The currently-projected allocation (rebuilt on selection change).</summary>
    public SetOff.SetOffAllocation Allocation { get; private set; } = default!;

    /// <summary>(Re)projects the Rule-88A set-off for the selected financial year's GSTR-3B.</summary>
    public void Rebuild()
    {
        var startYear = SelectedYear?.StartYear ?? _company.FinancialYearStart.Year;
        var fyFrom = new DateOnly(startYear, _company.FinancialYearStart.Month, 1);
        var fyTo = fyFrom.AddYears(1).AddDays(-1);
        Lines.Clear();
        _liability = null;

        // v61 (census 6.23): GSTR-3B REFUSES an unscoped build on a multi-registration company — a set-off run on
        // a liability folded over two GSTINs would offset one registration's credit against another's tax. This
        // screen does not yet carry a registration selector, so the refusal is surfaced as the page's own status
        // rather than reaching the shell. See the sequenced-behind note on census row 6.23.
        Gstr3b g3b;
        GstOutputLiability liability;
        try
        {
            g3b = Gstr3b.Build(_company, fyFrom, fyTo);
            liability = GstOutputLiability.Build(_company, fyFrom, fyTo);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            StatusText = ex.Message;
            return;
        }

        // The credit side is the REAL Input-ledger pool, read from the same ElectronicLedgersView the Electronic
        // Ledgers screen projects — so the two screens agree on the available credit BY CONSTRUCTION. This is what the
        // portal's Table 6.1 set-off actually draws on: net of the Rule-42/43/37/37A reversals AND of any prior
        // set-off, and inclusive of the credit carried forward from the prior FY. It must NOT be built from
        // g3b.Itc* (Table 4(A)), which is GROSS availment: the reversals post on a Journal-base stat-adjustment that
        // Gstr3b.ReadSide(Input) deliberately excludes (they surface in 4(B)(1)/(2) instead), so a gross credit side
        // counts already-reversed ITC as still available — projecting "cash payable 0.00" when cash IS owed — and
        // silently drops the opening balance. The forward + RCM ITC additions are already inside these pools (the
        // RCM dual leg debits Input {head}), so they are NOT added again here.
        var pools = ElectronicLedgersView.Build(_company, fyFrom, fyTo);

        var demand = new SetOff.SetOffDemand(
            // T2-237: the filed 3.1(a) + 3.1(b) tax, net advances included, never below zero on a head (IV-638).
            LiabCgst: P(new Money(liability.Payable.Cgst)), LiabSgst: P(new Money(liability.Payable.Sgst)),
            LiabIgst: P(new Money(liability.Payable.Igst)), LiabCess: 0,
            // RCM output is cash-only (ER-3) and never enters the credit steps. TotalRcmOutward covers only the
            // CGST/SGST/IGST heads, so the ring-fenced RCM cess (ER-2) is added explicitly — without it a cess-bearing
            // RCM supply showed its cess ITC as credit while its matching cash liability stayed invisible.
            LiabRcmCash: P(g3b.TotalRcmOutward) + P(g3b.RcmOutwardCess),
            CreditCgst: P(pools.CreditCgst),
            CreditSgst: P(pools.CreditSgst),
            CreditIgst: P(pools.CreditIgst),
            CreditCess: P(pools.CreditCess));

        var alloc = SetOff.Allocate(demand);
        Allocation = alloc;
        _liability = liability;

        Subtitle = $"{_company.Name}  —  FY {startYear}-{(startYear + 1) % 100:00}  " +
                   $"({ApexDate.Format(fyFrom)} to {ApexDate.Format(fyTo)})  —  projection only, posts nothing";

        LiabCgstText = R(demand.LiabCgst); LiabSgstText = R(demand.LiabSgst); LiabIgstText = R(demand.LiabIgst);
        LiabRcmCashText = R(demand.LiabRcmCash);
        CreditCgstText = R(demand.CreditCgst); CreditSgstText = R(demand.CreditSgst);
        CreditIgstText = R(demand.CreditIgst); CreditCessText = R(demand.CreditCess);

        foreach (var l in alloc.Lines)
            Lines.Add(new ItcSetOffLineRowVm
            {
                CreditHead = HeadName(l.CreditHead),
                LiabilityHead = HeadName(l.LiabilityHead),
                Amount = R(l.AmountPaisa),
            });

        CashCgstText = R(alloc.CashCgst); CashSgstText = R(alloc.CashSgst); CashIgstText = R(alloc.CashIgst);
        CashCessText = R(alloc.CashCess); CashRcmText = R(alloc.CashRcm);
        TotalCashText = R(alloc.TotalCash);
        TotalCreditUtilisedText = R(alloc.TotalCreditUtilised);
        ClosingCgstText = R(alloc.ClosingCgst); ClosingSgstText = R(alloc.ClosingSgst);
        ClosingIgstText = R(alloc.ClosingIgst); ClosingCessText = R(alloc.ClosingCess);

        StatusText = $"Credit utilised ₹{TotalCreditUtilisedText}  ·  residual cash payable ₹{TotalCashText} " +
                     $"(incl. cash-only RCM ₹{CashRcmText})  ·  credit carried forward ₹{R(alloc.ClosingCgst + alloc.ClosingSgst + alloc.ClosingIgst + alloc.ClosingCess)}." +
                     NegativeLiabilityNote(liability);
    }

    /// <summary>The sentence a set-off screen adds when a head's output tax went below zero: what was brought in to reduce
    /// this period, and what is carried on. Empty when neither happened, so an ordinary book's text is unchanged.</summary>
    internal static string NegativeLiabilityNote(GstOutputLiability liability)
    {
        static string Heads(GstHeadAmounts a) => string.Join(", ", new[]
            {
                (Head: GstTaxHead.Central, Amount: a.Cgst), (Head: GstTaxHead.State, Amount: a.Sgst),
                (Head: GstTaxHead.Integrated, Amount: a.Igst),
            }
            .Where(x => x.Amount != 0m)
            .Select(x => $"{HeadName(x.Head)} ₹{IndianFormat.AmountAlways(new Money(x.Amount))}"));

        var note = string.Empty;
        if (liability.BroughtForward.Total != 0m)
            note += $" The liability is after negative output tax brought forward: {Heads(liability.BroughtForward)}.";
        if (liability.CarriedForward.Total != 0m)
            note += $" Output tax below zero is not payable and is carried forward to the next period: {Heads(liability.CarriedForward)}.";
        return note;
    }

    private static string HeadName(GstTaxHead head) => head switch
    {
        GstTaxHead.Central => "CGST",
        GstTaxHead.State => "SGST/UTGST",
        GstTaxHead.Integrated => "IGST",
        GstTaxHead.Cess => "Cess",
        _ => head.ToString(),
    };

    /// <summary>
    /// <b>Census 6.19 — the snapshot that gives this screen an exit.</b> One of the six view models 6.19 names
    /// as deriving from <see cref="ViewModelBase"/> alone, which is why the row stayed PARTIAL while its
    /// siblings moved. The general arm already exists in <c>IsExportablePage</c> / <c>IsPrintablePage</c>
    /// (<c>TopMasterExportSource()</c>); this method is the adoption it was waiting for.
    ///
    /// <para><b>The set-off LINES alone are not the report, so the three blocks all ride.</b> A Rule-88A
    /// projection is read for what must be paid in CASH after credit is utilised — the whole reason to run it —
    /// and that figure appears in none of the per-line rows: the lines say which credit head discharged which
    /// liability head, while liability, cash payable and closing credit are separate footings. An export of the
    /// lines alone would be a working, not an answer.</para>
    ///
    /// <para><b>It is labelled a projection in the exported title row.</b> This screen posts nothing; the cash
    /// figures are what WOULD be payable. A spreadsheet of them with no such marker is exactly the artefact
    /// someone reconciles against an actual challan.</para>
    /// </summary>
    public MasterListSnapshot ToMasterListSnapshot()
    {
        var rows = new List<IReadOnlyList<string>>(Lines.Count + 20);

        static IReadOnlyList<string> Row(string a, string b, string c) => new[] { a, b, c };
        static IReadOnlyList<string> Section(string label) => new[] { label, string.Empty, string.Empty };

        rows.Add(Section("Set-off lines (credit head → liability head)"));
        foreach (var l in Lines)
            rows.Add(Row(l.CreditHead, l.LiabilityHead, l.Amount));

        rows.Add(Section("Liability"));
        rows.Add(Row("CGST", string.Empty, LiabCgstText));
        rows.Add(Row("SGST", string.Empty, LiabSgstText));
        rows.Add(Row("IGST", string.Empty, LiabIgstText));
        rows.Add(Row("RCM (cash only)", string.Empty, LiabRcmCashText));
        if (_liability is { } l3b)
        {
            NegativeRows("Negative output tax brought forward (already deducted above)", l3b.BroughtForward);
            NegativeRows("Negative output tax carried forward (not payable)", l3b.CarriedForward);
        }
        void NegativeRows(string label, GstHeadAmounts a)
        {
            if (a.Total == 0m) return;   // an ordinary book exports exactly the rows it always did
            rows.Add(Section(label));
            rows.Add(Row("CGST", string.Empty, IndianFormat.AmountAlways(new Money(a.Cgst))));
            rows.Add(Row("SGST", string.Empty, IndianFormat.AmountAlways(new Money(a.Sgst))));
            rows.Add(Row("IGST", string.Empty, IndianFormat.AmountAlways(new Money(a.Igst))));
        }

        rows.Add(Section("Credit available"));
        rows.Add(Row("CGST", string.Empty, CreditCgstText));
        rows.Add(Row("SGST", string.Empty, CreditSgstText));
        rows.Add(Row("IGST", string.Empty, CreditIgstText));
        rows.Add(Row("Cess", string.Empty, CreditCessText));

        rows.Add(Section("Cash payable after set-off (projected — nothing posted)"));
        rows.Add(Row("CGST", string.Empty, CashCgstText));
        rows.Add(Row("SGST", string.Empty, CashSgstText));
        rows.Add(Row("IGST", string.Empty, CashIgstText));
        rows.Add(Row("Cess", string.Empty, CashCessText));
        rows.Add(Row("RCM", string.Empty, CashRcmText));
        rows.Add(Row("Total cash payable", string.Empty, TotalCashText));
        rows.Add(Row("Total credit utilised", string.Empty, TotalCreditUtilisedText));

        rows.Add(Section("Closing credit balance"));
        rows.Add(Row("CGST", string.Empty, ClosingCgstText));
        rows.Add(Row("SGST", string.Empty, ClosingSgstText));
        rows.Add(Row("IGST", string.Empty, ClosingIgstText));

        if (!string.IsNullOrWhiteSpace(StatusText))
            rows.Add(Section(StatusText));

        return new MasterListSnapshot(
            Title,
            new[]
            {
                MasterListColumn.Text("Credit Head / Particulars"),
                MasterListColumn.Text("Liability Head"),
                MasterListColumn.Number("Amount"),
            },
            rows);
    }

    /// <summary>Delegates to <see cref="Apex.Ledger.PaisaConversion.ToPaisaRounded(Money)"/> — the ONE
    /// rupees→paisa rule (drift lock D3), ROUNDED semantics: a set-off view quantises, it does not abort.</summary>
    private static long P(Money m) => Apex.Ledger.PaisaConversion.ToPaisaRounded(m);
    private static string R(long paisa) => IndianFormat.AmountAlways(new Money(paisa / 100m));
}
