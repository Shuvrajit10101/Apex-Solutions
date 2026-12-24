using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Reports;
using Apex.Desktop.Services;

namespace Apex.Desktop.ViewModels;

/// <summary>
/// Wave 17 (track mb, census 11.13 / 11.9, T2-206) — the F12 (Configure) values, the Alt+F12 (Range) filter and the
/// F5 / Ctrl+F8 levels of the six outstandings views: Bills Receivable / Payable, Overdue Receivables / Payables,
/// Ledger Outstandings and Group Outstandings. The builders themselves are in the main file.
/// <para>Everything here is display state. The bills, their pending amounts and the ledger closings stay the engine's;
/// an untouched view is byte-identical to what it was before these options existed.</para>
/// </summary>
public sealed partial class ReportsViewModel
{
    private OutstandingsConfiguration _billConfig = OutstandingsConfiguration.Default;
    private BillRangeFilter _billRange = BillRangeFilter.None;
    private bool _groupBillWise;

    /// <summary>The kind the state above belongs to; a change of kind resets it.</summary>
    private ReportKind? _billStateKind;

    private IReadOnlyDictionary<(Guid LedgerId, string Reference), decimal> _postDated =
        new Dictionary<(Guid, string), decimal>();
    private IReadOnlyDictionary<(Guid LedgerId, string Reference), ForeignPending> _foreign =
        new Dictionary<(Guid, string), ForeignPending>();

    // ================================================================ what acts where

    /// <summary>True on the six views F12 (Configure) has outstandings values for — the same six F6 acts on.</summary>
    public bool SupportsOutstandingsOptions => SupportsAgeingMethod;

    /// <summary>True on either side of the Overdue exception report.</summary>
    private bool IsOverdueReport => Kind is ReportKind.OverdueReceivables or ReportKind.OverduePayables;

    /// <summary>True when the view lists BILLS, so the per-bill values and filters act. False on the ledger-wise level
    /// of Group Outstandings, whose rows are whole ledgers.</summary>
    public bool ListsOutstandingBills =>
        SupportsOutstandingsOptions && (Kind != ReportKind.GroupOutstandings || _groupBillWise);

    /// <summary>True where F12's <b>Range of Bills to show</b> acts. Not on the Overdue reports: they are overdue-only
    /// by definition.</summary>
    public bool SupportsRangeOfBills => ListsOutstandingBills && !IsOverdueReport;

    /// <summary>True where the Alt+F12 range can name a party — everywhere but a single ledger's own view.</summary>
    public bool RangeCanNameLedger => SupportsOutstandingsOptions && Kind != ReportKind.LedgerOutstandings;

    /// <summary>The F12 values in force.</summary>
    public OutstandingsConfiguration BillConfiguration => _billConfig;

    /// <summary>The Alt+F12 range in force.</summary>
    public BillRangeFilter BillRange => _billRange;

    /// <summary>True while Group Outstandings is on its bill-wise (Ctrl+F8) level.</summary>
    public bool IsGroupBillWise => Kind == ReportKind.GroupOutstandings && _groupBillWise;

    /// <summary>Run by <see cref="Show"/>: a view never inherits another kind's values, range or level.</summary>
    private void ResetBillStateOnKindChange(ReportKind kind)
    {
        if (_billStateKind != kind)
        {
            if (!SupportsTypeOfBills && _typeOfBills != TypeOfBills.AllBills)
            {
                _typeOfBills = TypeOfBills.AllBills;
                OnPropertyChanged(nameof(TypeOfBills));
            }
            _billStateKind = kind;
            _billConfig = IsOverdueReport ? OutstandingsConfiguration.OverdueDefault : OutstandingsConfiguration.Default;
            _billRange = BillRangeFilter.None;
            _groupBillWise = false;
        }
        NotifyBillState();
    }

    private void NotifyBillState()
    {
        OnPropertyChanged(nameof(SupportsOutstandingsOptions));
        OnPropertyChanged(nameof(ListsOutstandingBills));
        OnPropertyChanged(nameof(SupportsRangeOfBills));
        OnPropertyChanged(nameof(RangeCanNameLedger));
        OnPropertyChanged(nameof(BillConfiguration));
        OnPropertyChanged(nameof(BillRange));
        OnPropertyChanged(nameof(IsGroupBillWise));
    }

    // ================================================================ setters

    /// <summary>F12 — sets the outstandings values and the Range of Bills, then re-projects.</summary>
    public void SetBillConfiguration(OutstandingsConfiguration configuration, TypeOfBills rangeOfBills)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (!SupportsOutstandingsOptions) return;
        _billConfig = configuration;
        if (SupportsRangeOfBills && _typeOfBills != rangeOfBills)
        {
            _typeOfBills = rangeOfBills;
            OnPropertyChanged(nameof(TypeOfBills));
        }
        Show(Kind);
    }

    /// <summary>Alt+F12 — sets the range and re-projects.</summary>
    public void SetBillRange(BillRangeFilter range)
    {
        if (!SupportsOutstandingsOptions) return;
        _billRange = range ?? BillRangeFilter.None;
        Show(Kind);
    }

    /// <summary>
    /// F5 (Ledger-wise) / Ctrl+F8 (Bill-wise) on Group Outstandings. Vendor (TallyPrime, help.tallysolutions.com/
    /// manage-receivables-outstanding-tally/, last updated 2026-12-16, by content 2026-12-20): <i>"Press F5
    /// (Ledger-wise) to view the outstanding amount for each customer/supplier."</i> and <i>"Press Ctrl+F8 (Bill-wise)
    /// to view the due date, number of days overdue, and so on for each bill."</i> A range set on one level does not
    /// fit the other level's rows, so a change of level clears it.
    /// </summary>
    public void SetGroupBillWise(bool billWise)
    {
        if (Kind != ReportKind.GroupOutstandings || _groupBillWise == billWise) return;
        _groupBillWise = billWise;
        _billRange = BillRangeFilter.None;
        Show(Kind);
    }

    /// <summary>The party a Ledger Outstandings view is showing, or <see cref="Guid.Empty"/> on any other view.</summary>
    public Guid LedgerOutstandingsLedgerId => Kind == ReportKind.LedgerOutstandings ? _scopeMasterId : Guid.Empty;

    /// <summary>
    /// Wave 18 nb (census 11.9, <c>T2-216</c> (6)) — <b>F4 (Ledger)</b> on Ledger Outstandings. Vendor, by content
    /// (<c>help.tallysolutions.com/outstandings-tally/</c>, last updated December 14, 2022, "Button options in Ledger
    /// Outstanding report"): <i>"Press F4 (Ledger): change the party to view the Outstanding details for a different
    /// Party."</i> The same view is re-projected for <paramref name="ledgerId"/>: its as-at date, F6 basis and windows
    /// and F12 values stay as the operator set them. An Alt+F12 range is cleared, because it was set on the other
    /// party's bills (the rule <see cref="SetGroupBillWise"/> follows for a change of level). Returns false, changing
    /// nothing, off a Ledger Outstandings view or for a ledger not on the book.
    /// </summary>
    public bool SetLedgerOutstandingsScope(Guid ledgerId)
    {
        if (Kind != ReportKind.LedgerOutstandings || _company.FindLedger(ledgerId) is null) return false;
        if (_scopeMasterId == ledgerId) return true;
        _scopeMasterId = ledgerId;
        _billRange = BillRangeFilter.None;
        Show(Kind);
        return true;
    }

    /// <summary>
    /// Wave 18 nb (census 11.9, <c>T2-216</c> (5)) — what F12's <b>Include Post-Dated Transactions</b> cannot show at
    /// this view's date, said on the panel, or null. A post-dated voucher is listed as post-dated only while it is dated
    /// AFTER the report's as-at date (<see cref="OutstandingsDisplay.IsPostDatedAfter"/>); a report opens as at the
    /// last voucher's date, post-dated ones included, so on opening every post-dated voucher is already inside the
    /// figures and the option lists nothing. The note names how many and the date to set with F2 to see them.
    /// Null on a view without the option and on a book with no post-dated voucher on or before the date.
    /// </summary>
    public string? PostDatedAsOfNote
    {
        get
        {
            if (!SupportsOutstandingsOptions) return null;
            var asOf = _asOf;
            // Wave 19 pc (T2-232 (4)): only the post-dated vouchers that touch a ledger THIS view reports on — Ledger
            // Outstandings for one party no longer counts another party's post-dated cheque, nor names its date.
            var ledgers = _outstandingsLedgerIds;
            var inFigures = _company.Vouchers
                .Where(v => v.Date <= asOf && OutstandingsDisplay.IsPostDatedAfter(_company, v, DateOnly.MinValue)
                            && v.Lines.Any(l => ledgers.Contains(l.LedgerId)))
                .Select(v => v.Date)
                .ToList();
            if (inFigures.Count == 0) return null;
            var earliest = inFigures.Min();
            var one = inFigures.Count == 1;
            return (one ? "1 post-dated voucher for this report's ledgers is"
                        : $"{inFigures.Count} post-dated vouchers for this report's ledgers are")
                 + $" dated on or before this report's date ({ApexDate.Format(asOf)}), so "
                 + (one ? "it is" : "they are") + " counted as ordinary entries and Include Post-Dated Transactions "
                 + "does not list " + (one ? "it" : "them") + ". To see post-dated vouchers listed, press F2 and set a "
                 + $"date before {ApexDate.Format(earliest)}.";
        }
    }

    // ================================================================ builder helpers

    /// <summary>Wave 19 pc (<c>T2-232</c> (4)) — the ledgers the open outstandings view reports on, set by
    /// <see cref="LoadBillLookups"/> (every outstandings builder calls it with its own set), so
    /// <see cref="PostDatedAsOfNote"/> counts only the post-dated vouchers that touch them.</summary>
    private IReadOnlySet<Guid> _outstandingsLedgerIds = new HashSet<Guid>();

    private void LoadBillLookups(IEnumerable<Guid> ledgerIds)
    {
        var ids = ledgerIds.ToHashSet();
        _outstandingsLedgerIds = ids;
        _postDated = _billConfig.IncludePostDated
            ? OutstandingsDisplay.PostDated(_company, ids, _asOf)
            : new Dictionary<(Guid, string), decimal>();
        _foreign = _billConfig.ShowForeignExchange && ListsOutstandingBills
            ? OutstandingsDisplay.ForeignPendings(_company, ids, _asOf)
            : new Dictionary<(Guid, string), ForeignPending>();
    }

    /// <summary>The bill-wise ledgers on one side — the ledgers Bills Receivable / Payable and Overdue read.</summary>
    private IEnumerable<Guid> BillWiseLedgers(OutstandingKind side) => _company.Ledgers
        .Where(l => l.MaintainBillByBill && Outstandings.KindOf(_company, l) == side).Select(l => l.Id);

    private string PartyName(Guid ledgerId, string fallback) =>
        _company.FindLedger(ledgerId) is { } l ? OutstandingsDisplay.NameOf(l, _billConfig.NameStyle) : fallback;

    private string PartyName(OutstandingBill b) => PartyName(b.LedgerId, b.LedgerName);

    /// <summary>The bills the view lists: the engine's, less those outside the Alt+F12 range, in the F12 order.</summary>
    private IReadOnlyList<OutstandingBill> Listed(IReadOnlyList<OutstandingBill> bills)
    {
        var kept = _billRange.IsEmpty
            ? bills
            : bills.Where(b => _billRange.Keeps(b, _company.FindLedger(b.LedgerId))).ToList();
        return OutstandingsDisplay.Sort(kept, _billConfig.Sorting, PartyName);
    }

    /// <summary>A total's caption. While a range is in force it says so, because the figure is only the listed bills'
    /// and neither the CSV nor a copied row carries the subtitle.</summary>
    private string RangedLabel(string label) => _billRange.IsEmpty ? label : label + " (range filtered)";

    private string BillRangeSuffix => _billRange.IsEmpty ? string.Empty : "  —  " + DescribeRange(_billRange);

    /// <summary>The range in words, e.g. "Range: Date from 01-Apr-2025, Pending up to 5,000.00".</summary>
    internal string DescribeRange(BillRangeFilter r)
    {
        var parts = new List<string>();
        void Add(string name, string? from, string? to)
        {
            if (from is not null && to is not null) parts.Add($"{name} {from} to {to}");
            else if (from is not null) parts.Add($"{name} from {from}");
            else if (to is not null) parts.Add($"{name} up to {to}");
        }
        Add("Date", r.DateFrom is { } df ? FormatDate(df) : null, r.DateTo is { } dt ? FormatDate(dt) : null);
        Add("Original", Amt(r.OriginalMin), Amt(r.OriginalMax));
        Add("Pending", Amt(r.PendingMin), Amt(r.PendingMax));
        if (!string.IsNullOrWhiteSpace(r.LedgerContains)) parts.Add($"Ledger has \"{r.LedgerContains.Trim()}\"");
        if (!string.IsNullOrWhiteSpace(r.ReferenceContains)) parts.Add($"Reference has \"{r.ReferenceContains.Trim()}\"");
        return "Range: " + string.Join(", ", parts);

        static string? Amt(decimal? v) => v is { } x ? IndianFormat.AmountAlways(x) : null;
    }

    private static string SignedText(decimal signed) =>
        IndianFormat.Signed(Math.Abs(signed), signed >= 0m ? DrCr.Debit : DrCr.Credit);

    private string PostDatedText(OutstandingBill b) =>
        SignedText(_postDated.GetValueOrDefault(OutstandingsDisplay.KeyOf(b.LedgerId, b.Reference)));

    private string ForeignText(OutstandingBill b)
    {
        if (!_foreign.TryGetValue(OutstandingsDisplay.KeyOf(b.LedgerId, b.Reference), out var f) || f.Signed == 0m)
            return string.Empty;
        var currency = _company.FindCurrency(f.CurrencyId);
        var amount = Math.Abs(f.Signed).ToString("N" + (currency?.DecimalPlaces ?? 2).ToString(CultureInfo.InvariantCulture),
            CultureInfo.InvariantCulture);
        return $"{currency?.FormalName} {amount} {(f.Signed >= 0m ? "Dr" : "Cr")}".TrimStart();
    }

    /// <summary>The post-dated money no listed bill shows — On Account, on a bill that is settled, out of range or not
    /// yet opened as of the date — or empty. Said rather than dropped, so "include post-dated" hides nothing.</summary>
    private string OtherPostDatedNote(IEnumerable<OutstandingBill> listed)
    {
        var shown = listed.Select(b => OutstandingsDisplay.KeyOf(b.LedgerId, b.Reference)).ToHashSet();
        return DrCrText(_postDated.Where(e => !shown.Contains(e.Key)).Select(e => e.Value)) is { Length: > 0 } text
            ? "Post-dated, not on a bill listed above: " + text
            : string.Empty;
    }

    /// <summary>"500.00 Dr, 300.00 Cr" — the two sides apart, so opposite amounts never cancel out of sight.</summary>
    private static string DrCrText(IEnumerable<decimal> signed)
    {
        decimal dr = 0m, cr = 0m;
        foreach (var s in signed)
            if (s > 0m) dr += s; else cr -= s;
        return string.Join(", ", new[] { IndianFormat.Signed(dr, DrCr.Debit), IndianFormat.Signed(cr, DrCr.Credit) }
            .Where(x => x.Length > 0));
    }

    /// <summary>The post-dated lines under the total of a Particulars-style view. They are outside the total: a
    /// post-dated voucher is not in the books as of the date.</summary>
    private void AddPostDatedNotes(IReadOnlyList<OutstandingBill> listed)
    {
        if (!_billConfig.IncludePostDated) return;
        var on = DrCrText(listed.Select(b => _postDated.GetValueOrDefault(OutstandingsDisplay.KeyOf(b.LedgerId, b.Reference))));
        if (on.Length > 0)
            Rows.Add(new ReportRow { Particulars = "Post-dated on the bills above: " + on, IsHeader = true, IsTwoColumn = IsTwoColumn });
        if (OtherPostDatedNote(listed) is { Length: > 0 } other)
            Rows.Add(new ReportRow { Particulars = other, IsHeader = true, IsTwoColumn = IsTwoColumn });
    }

    /// <summary>The grey text beside a bill in the Particulars-style views, one fact per F12 value. The values the
    /// operator switched ON come first, because the grid trims this line from its right-hand end.</summary>
    private string BillFacts(OutstandingBill b, bool openingLast, params string[] tail)
    {
        var facts = new List<string>();
        if (_billConfig.IncludePostDated && PostDatedText(b) is { Length: > 0 } pd) facts.Add("Post-dated " + pd);
        if (_billConfig.ShowForeignExchange && ForeignText(b) is { Length: > 0 } fx) facts.Add(fx);
        var opening = _billConfig.ShowOpeningAmount ? "Opening " + IndianFormat.AmountAlways(b.Original) : null;
        if (opening is not null && !openingLast) facts.Add(opening);
        if (_billConfig.ShowDueOn) facts.Add("Due " + FormatDate(b.DueDate));
        facts.AddRange(tail.Where(t => t.Length > 0));
        if (opening is not null && openingLast) facts.Insert(facts.Count - 1, opening);
        return string.Join("  ·  ", facts);
    }

    private string OverdueFact(OutstandingBill b)
    {
        if (!_billConfig.ShowOverdueDays) return string.Empty;
        var days = b.OverdueDays(_asOf);
        return days > 0
            ? $"{days.ToString(CultureInfo.InvariantCulture)} {(days == 1 ? "day" : "days")} overdue"
            : "not overdue";
    }

    /// <summary>One bill row of Ledger Outstandings, or of Group Outstandings bill-wise (which also names the party).</summary>
    private ReportRow TwoColumnBillRow(
        OutstandingBill b, IReadOnlyList<(string Label, int Lower, int? Upper)> windows, bool nameParty)
    {
        var pending = IndianFormat.Amount(b.Pending);
        return new ReportRow
        {
            Particulars = $"{FormatDate(b.Date)}  {Or(b.Reference)}" + (nameParty ? "  ·  " + PartyName(b) : string.Empty),
            // With the party in the label there is less room, so the two facts the vendor names for this level (due date,
            // days overdue) go before the opening amount.
            Secondary = BillFacts(b, openingLast: nameParty, OverdueFact(b),
                Outstandings.BucketLabel(b, _asOf, _ageingMethod, windows)),
            // Each bill on the side its OWN money sits on: a debtor's named Advance (or an over-settled bill) is a
            // credit row beside the debit invoices (census 11.9 review F1, IV-454).
            Debit = b.Side == DrCr.Debit ? pending : string.Empty,
            Credit = b.Side == DrCr.Credit ? pending : string.Empty,
            IsTwoColumn = true,
            Indent = 18,
            DrillVoucherId = b.OpeningVoucherId,
            // Wave 16 (lc): the bill's key — Enter shows / hides its transaction details in place.
            BillLedgerId = b.LedgerId,
            BillReference = b.Reference,
        };
    }

    private ReportRow OnAccountRow(Guid ledgerId, decimal signed, string? party) => new()
    {
        Particulars = party is null ? "On Account" : "On Account  ·  " + party,
        Secondary = "money no open bill carries",
        Debit = signed > 0m ? IndianFormat.Amount(signed) : string.Empty,
        Credit = signed < 0m ? IndianFormat.Amount(-signed) : string.Empty,
        IsTwoColumn = true,
        Indent = 18,
        DrillLedgerId = ledgerId,
    };

    /// <summary>True while the view lists only part of the money: the On Account rows and the ledger's closing do not
    /// belong to it then, and its total is the total of the listed bills.</summary>
    private bool ListsPartOfTheBills => !_billRange.IsEmpty || _typeOfBills == TypeOfBills.OverdueBills;

    private string PartTotalLabel =>
        RangedLabel(_typeOfBills == TypeOfBills.OverdueBills ? "Total Overdue Bills" : "Total");

    private string NoBillsText => _billRange.IsEmpty
        ? "No overdue bills as at this date."
        : "No bills match the range filter (Alt+F12).";

    /// <summary>An overdue bill is money owed toward the ledger's own side; an advance is not overdue (IV-454).</summary>
    private IReadOnlyList<OutstandingBill> OfType(IReadOnlyList<OutstandingBill> bills) =>
        _typeOfBills == TypeOfBills.OverdueBills ? bills.Where(b => !b.OppositeSide && b.IsOverdue(_asOf)).ToList() : bills;

    private void AddTwoSidedAgeing(AgeingMethod method, IReadOnlyList<AgeingBucket> debit, IReadOnlyList<AgeingBucket> credit)
    {
        Rows.Add(AgeingHeading(method));
        for (var i = 0; i < debit.Count; i++)
            Rows.Add(new ReportRow
            {
                Particulars = debit[i].Label,
                Debit = IndianFormat.AmountAlways(debit[i].Pending),
                Credit = IndianFormat.AmountAlways(credit[i].Pending),
                IsTwoColumn = true,
                Indent = 18,
            });
    }

    private IReadOnlyList<AgeingBucket> AgeingOfSide(
        IReadOnlyList<OutstandingBill> bills, DrCr side, AgeingMethod method,
        IReadOnlyList<(string Label, int Lower, int? Upper)> windows) =>
        Outstandings.AgeingOf(bills.Where(b => b.Side == side).ToList(), _asOf, method, windows);

    /// <summary>
    /// Group Outstandings, BILL-WISE (Ctrl+F8): every open bill under the group with its party, due date and overdue
    /// days; then each ledger's On Account money; the total; the ageing. The rows foot by column. The two column totals
    /// are gross — a party with bills on both sides is in both — so they can each exceed the ledger-wise totals, which
    /// net a party first; Debit less Credit is the same figure on both levels (IV-511).
    /// </summary>
    private void BuildGroupBillWise(GroupOutstandings go)
    {
        var bills = Listed(OfType(go.Bills));
        var onAccount = new List<ReportRow>();
        if (!ListsPartOfTheBills)
        {
            var carried = go.Bills.GroupBy(b => b.LedgerId).ToDictionary(g => g.Key, g => g.Sum(b => b.SignedPending));
            foreach (var r in go.Rows)
            {
                var rest = r.SignedClosing - carried.GetValueOrDefault(r.LedgerId);
                if (rest != 0m) onAccount.Add(OnAccountRow(r.LedgerId, rest, PartyName(r.LedgerId, r.LedgerName)));
            }
        }

        foreach (var b in bills) Rows.Add(TwoColumnBillRow(b, go.Windows, nameParty: true));
        foreach (var row in onAccount) Rows.Add(row);
        if (Rows.Count == 0)
        {
            Rows.Add(new ReportRow
            {
                Particulars = ListsPartOfTheBills ? NoBillsText : "Nothing outstanding under this group as at this date.",
                IsHeader = true,
            });
            AddPostDatedNotes(bills);
            return;
        }

        decimal debit = 0m, credit = 0m;
        foreach (var b in bills)
            if (b.Side == DrCr.Debit) debit += b.Pending.Amount; else credit += b.Pending.Amount;
        if (!ListsPartOfTheBills)
        {
            var rest = go.Rows.Select(r => r.SignedClosing
                - go.Bills.Where(b => b.LedgerId == r.LedgerId).Sum(b => b.SignedPending)).ToList();
            debit += rest.Where(x => x > 0m).Sum();
            credit -= rest.Where(x => x < 0m).Sum();
        }
        Rows.Add(ReportRow.DrCrTotal(PartTotalLabel, new Money(debit), new Money(credit)));
        AddPostDatedNotes(bills);
        AddTwoSidedAgeing(go.AgeingMethod,
            AgeingOfSide(bills, DrCr.Debit, go.AgeingMethod, go.Windows),
            AgeingOfSide(bills, DrCr.Credit, go.AgeingMethod, go.Windows));
    }

    // ================================================================ the matrix columns of Bills Receivable / Payable

    private enum BillColumn { Party, Reference, Date, DueDate, Original, Pending, PostDated, Foreign, OverdueDays, Ageing }

    private readonly List<BillColumn> _billColumns = new();

    /// <summary>The Post-Dated and Foreign columns are as wide as their longest text: the grid trims a cell from its
    /// right-hand end, which is where "2,22,222.22 Dr, 12,34,567.89 Cr" and a long currency name keep the figure.
    /// The body scrolls sideways, so a wider column costs nothing.</summary>
    private void DeclareBillColumns(IEnumerable<string> postDated, IEnumerable<string> foreign)
    {
        static double WidthFor(IEnumerable<string> texts, double floor) =>
            Math.Max(floor, texts.Max(t => t.Length) * 8.0 + 16);
        _billColumns.Clear();
        void Add(BillColumn column, string caption, double width, bool numeric)
        {
            _billColumns.Add(column);
            WideCol(caption, width, numeric);
        }
        Add(BillColumn.Party, "Party", WideNameWidth, false);
        Add(BillColumn.Reference, "Ref. No.", WideRefWidth, false);
        Add(BillColumn.Date, "Date", WideDateWidth, false);
        if (_billConfig.ShowDueOn) Add(BillColumn.DueDate, "Due Date", WideDateWidth, false);
        if (_billConfig.ShowOpeningAmount) Add(BillColumn.Original, "Original", WideMoneyWidth, true);
        Add(BillColumn.Pending, "Pending", WideMoneyWidth, true);
        if (_billConfig.IncludePostDated) Add(BillColumn.PostDated, "Post-Dated Amount", WidthFor(postDated, WideMoneyWidth), true);
        if (_billConfig.ShowForeignExchange) Add(BillColumn.Foreign, "Foreign Currency", WidthFor(foreign.Append(string.Empty), WideRefWidth), true);
        if (_billConfig.ShowOverdueDays) Add(BillColumn.OverdueDays, "Overdue Days", WideDaysWidth, true);
        Add(BillColumn.Ageing, "Ageing", WideRefWidth, false);
    }

    /// <summary>One matrix row; <paramref name="cell"/> answers by column, so a hidden column never shifts a figure.</summary>
    private PayrollMatrixRowVm BillMatrixRow(bool isTotal, Func<BillColumn, string> cell)
        => WideRow(isTotal, _billColumns.Select(cell).ToArray());

    // ================================================================ a bill's transaction details

    /// <summary>One row under an open bill: a transaction, or a quantity / narration line of it.</summary>
    private sealed record BillDetailLine(
        Guid VoucherId, string Label, string Note, DateOnly? Date, DrCr Side, Money Amount);

    private IReadOnlyList<BillDetailLine> DetailLinesOf(Guid ledgerId, string reference)
    {
        var lines = new List<BillDetailLine>();
        void AddAll(IEnumerable<BillTransaction> transactions, string suffix)
        {
            foreach (var t in transactions)
            {
                lines.Add(new BillDetailLine(t.VoucherId, VoucherIdentity(t), BillRefTypeLabel(t.RefType) + suffix,
                    t.Date, t.Side, t.Amount));
                if (_company.FindVoucher(t.VoucherId) is not { } v) continue;
                if (_billConfig.ShowQuantityInfo)
                    foreach (var line in v.InventoryLines)
                        lines.Add(new BillDetailLine(t.VoucherId, _company.FindStockItem(line.StockItemId)?.Name ?? "Item",
                            QuantityText(line), null, t.Side, Money.Zero));
                if (_billConfig.ShowNarrations && !string.IsNullOrWhiteSpace(v.Narration))
                    lines.Add(new BillDetailLine(t.VoucherId,
                        "Narration: " + string.Join(' ', v.Narration.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)),
                        string.Empty, null, t.Side, Money.Zero));
            }
        }
        AddAll(Outstandings.TransactionsOf(_company, ledgerId, reference, _asOf), string.Empty);
        if (_billConfig.IncludePostDated)
            AddAll(OutstandingsDisplay.PostDatedTransactionsOf(_company, ledgerId, reference, _asOf), " (post-dated)");
        return lines;
    }

    /// <summary>"10 Nos @ 100.00" — the billed quantity, its unit and the rate; a value-only line has no quantity.</summary>
    private string QuantityText(VoucherInventoryLine line)
    {
        if (line.IsValueOnly) return "value " + IndianFormat.AmountAlways(line.Rate);
        var unit = (line.UnitId ?? _company.FindStockItem(line.StockItemId)?.BaseUnitId) is { } id
            ? _company.FindUnit(id)?.Symbol : null;
        return $"{IndianFormat.Quantity(line.BilledQuantity)} {unit} @ {IndianFormat.AmountAlways(line.Rate)}".Replace("  ", " ");
    }

    /// <summary>The matrix Party column is one fixed-width line, so a narration is broken at spaces into rows that fit it.</summary>
    private static IEnumerable<string> WrapForPartyColumn(string text, int width)
    {
        var current = string.Empty;
        foreach (var word in text.Split(' '))
        {
            if (current.Length > 0 && current.Length + 1 + word.Length > width)
            {
                yield return current;
                current = word;
            }
            else current = current.Length == 0 ? word : current + " " + word;
        }
        if (current.Length > 0) yield return current;
    }

    /// <summary>The bills whose transaction details are showing, for <see cref="RestoreOpenBills"/>.</summary>
    internal IReadOnlySet<(Guid, string)> CaptureOpenBills()
    {
        var open = new HashSet<(Guid, string)>();
        for (var i = 0; i + 1 < Rows.Count; i++)
            if (Rows[i].IsBillLine && Rows[i + 1].IsBillTransaction)
                open.Add((Rows[i].BillLedgerId, Rows[i].BillReference));
        for (var i = 0; i + 1 < PayrollRows.Count; i++)
            if (PayrollRows[i].BillLedgerId != Guid.Empty && PayrollRows[i + 1].IsBillTransaction)
                open.Add((PayrollRows[i].BillLedgerId, PayrollRows[i].BillReference));
        return open;
    }

    /// <summary>Opens again the captured bills the view still lists.</summary>
    internal void RestoreOpenBills(IReadOnlySet<(Guid, string)> open)
    {
        if (open.Count == 0) return;
        foreach (var row in Rows.Where(r => r.IsBillLine && open.Contains((r.BillLedgerId, r.BillReference))).ToList())
            ToggleBillTransactions(row);
        foreach (var row in PayrollRows.Where(r => open.Contains((r.BillLedgerId, r.BillReference))).ToList())
            ToggleMatrixBillTransactions(row);
    }
}
