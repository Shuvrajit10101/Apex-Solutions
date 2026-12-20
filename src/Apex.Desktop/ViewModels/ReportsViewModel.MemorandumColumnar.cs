using System;
using System.Collections.Generic;
using System.Linq;
using Apex.Desktop.Services;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Reports;

namespace Apex.Desktop.ViewModels;

/// <summary>
/// Census 4.17 (T2-198) — the Memorandum Register's COLUMNAR view: Date | Vch No. | Particulars | Amount, then the
/// details and the account columns chosen on the <see cref="MemorandumColumnarOptionsViewModel"/> step.
/// </summary>
public sealed partial class ReportsViewModel
{
    /// <summary>Width of a switched-on detail column (party name, address, GSTIN, PAN, narration).</summary>
    private const double MemoDetailWidth = 170;

    /// <summary>Width of an account column: "99,99,99,999.99 Dr" at the 11.5pt cell advance plus its 8px margins.</summary>
    internal const double MemoAccountWidth = 130;

    /// <summary>The fixed tracks of the grid: 90 + 90 + 150 (the least Particulars may have) + 110.</summary>
    private const double MemoFixedWidth = 440;

    /// <summary>The options this register's Columnar view is drawn with. Kept while the report is open, so the next
    /// F8 proposes them again; never stored (IV-528).</summary>
    public MemorandumColumnarOptions MemoColumnarOptions { get; private set; } = MemorandumColumnarOptions.Default;

    /// <summary>The columns after Amount, in order. The screen, the printed page and the export all read this.</summary>
    public IReadOnlyList<PayrollMatrixColumnVm> MemoColumnarColumns { get; private set; } =
        Array.Empty<PayrollMatrixColumnVm>();

    /// <summary>The least width the grid may be drawn at; in a narrower pane it scrolls sideways.</summary>
    public double MemoColumnarMinWidth => MemoFixedWidth + MemoColumnarColumns.Sum(c => c.Width);

    /// <summary>Accepting the options step: remembers <paramref name="options"/> and shows the Columnar view.</summary>
    public void ShowMemorandumColumnar(MemorandumColumnarOptions options)
    {
        MemoColumnarOptions = options ?? throw new ArgumentNullException(nameof(options));
        SetMemorandumView(MemorandumRegisterView.Columnar);
    }

    private static string SignedMemoCell(decimal signed) =>
        signed == 0m ? string.Empty
            : IndianFormat.SignedAlways(Math.Abs(signed), signed < 0m ? DrCr.Credit : DrCr.Debit);

    private void BuildMemorandumColumnar(PeriodRange period)
    {
        var options = MemoColumnarOptions;
        var columnar = MemorandumColumnarBuilder.Build(_company, period.From, period.To, options);
        Title = "Memorandum Register (Columnar)";
        Subtitle = $"{CompanyName}  —  for the period {FormatDate(period.From)} to {FormatDate(period.To)}";

        var details = new List<(string Caption, Func<MemorandumColumnarRow, string?> Read)>();
        if (options.ShowPartyName) details.Add(("Party Name", r => r.Party?.Name));
        if (options.ShowPartyAddress)
            details.Add(("Address", r => r.Party?.Mailing is { } m ? string.Join(", ", m.AddressLines) : null));
        if (options.ShowPartyGstin) details.Add(("GSTIN/UIN", r => r.Party?.PartyGst?.Gstin));
        if (options.ShowPartyPan) details.Add(("PAN", r => r.Party?.PartyPan));
        if (options.ShowNarration) details.Add(("Narration", r => r.Narration));

        var columns = details.Select(d => Column(d.Caption, MemoDetailWidth, numeric: false)).ToList();
        if (options.IsOneColumn)
        {
            columns.Add(Column("Ledger Account", MemoDetailWidth, numeric: false));
            columns.Add(Column("Ledger Amount", MemoAccountWidth, numeric: true));
        }
        else
            columns.AddRange(columnar.Columns.Select(c => Column(c, MemoAccountWidth, numeric: true)));

        // Notified on every build, not only on a view switch: F2, Alt+F2 and the rebuild after an alteration or a
        // conversion change the ledgers too, and a kept caption would stand over another ledger's figures.
        MemoColumnarColumns = columns;
        OnPropertyChanged(nameof(MemoColumnarColumns));
        OnPropertyChanged(nameof(MemoColumnarMinWidth));

        if (columnar.Rows.Count == 0)
        {
            Rows.Add(new ReportRow
            {
                Particulars = "No memorandum vouchers in this period.",
                Col1 = "No memorandum vouchers in this period.",
                IsHeader = true,
            });
            return;
        }

        IReadOnlyList<PayrollMatrixCellVm> Cells(IEnumerable<string> texts) => texts
            .Select((text, i) => new PayrollMatrixCellVm
                { Text = text, Width = columns[i].Width, IsNumeric = columns[i].IsNumeric })
            .ToList();
        static string Entry(MemorandumColumnarEntry e) => IndianFormat.SignedAlways(e.Amount.Amount, e.Side);
        var blank = details.Select(_ => string.Empty).ToList();

        foreach (var r in columnar.Rows)
        {
            var leading = details.Select(d => d.Read(r) ?? string.Empty).ToList();
            var first = options.IsOneColumn
                ? new[] { r.Entries[0].LedgerName, Entry(r.Entries[0]) }
                : r.Signed.Select(SignedMemoCell);
            Rows.Add(new ReportRow
            {
                Col1 = FormatDate(r.Voucher.Date),
                Col2 = r.Voucher.FormattedNumber,
                Col3 = r.Voucher.PartyOrParticulars ?? string.Empty,
                Col4 = IndianFormat.Amount(r.Voucher.Amount),
                MemoCells = Cells(leading.Concat(first)),
                // Same handle as the list level: Enter alters, bare C converts (the convert verb reads this id).
                DrillVoucherId = r.Voucher.VoucherId,
            });

            // One column: the memo's other ledgers go under its first one, on lines that are part of the same memo and
            // so are not stops for the arrows.
            foreach (var e in r.Entries.Skip(1))
                Rows.Add(new ReportRow { MemoCells = Cells(blank.Concat(new[] { e.LedgerName, Entry(e) })) });
        }

        decimal Side(DrCr side) => columnar.Rows.SelectMany(r => r.Entries).Where(e => e.Side == side).Sum(e => e.Amount.Amount);
        var totals = options.IsOneColumn
            ? new[] { "Total Debit", IndianFormat.SignedAlways(Side(DrCr.Debit), DrCr.Debit) }
            : Enumerable.Range(0, columnar.Columns.Count).Select(i => SignedMemoCell(columnar.Rows.Sum(r => r.Signed[i])));
        Rows.Add(new ReportRow
        {
            Col3 = "Total",
            Col4 = IndianFormat.AmountAlways(columnar.Total),
            MemoCells = Cells(blank.Concat(totals)),
            IsTotal = true,
        });
        if (options.IsOneColumn)
            Rows.Add(new ReportRow
            {
                MemoCells = Cells(blank.Concat(new[]
                    { "Total Credit", IndianFormat.SignedAlways(Side(DrCr.Credit), DrCr.Credit) })),
                IsTotal = true,
            });
    }

    private static PayrollMatrixColumnVm Column(string caption, double width, bool numeric) =>
        new() { Header = caption, Width = width, IsNumeric = numeric };
}
