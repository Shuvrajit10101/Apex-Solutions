using System.Collections.Generic;
using System.Text;
using Apex.Desktop.ViewModels;
using Apex.Ledger.Io;

namespace Apex.Desktop.Services;

/// <summary>
/// Projects the on-screen report held by a <see cref="ReportsViewModel"/> into a framework-agnostic
/// <see cref="PrintReport"/> for the <see cref="ReportPdf"/> renderer (RQ-9). The mapping is pure and
/// Avalonia-free apart from reading the VM's already-built rows, so the whole IO path stays in
/// <c>Apex.Ledger.Io</c> (ER-12): this class only shapes the columns/rows, it never touches disk,
/// dialogs, OS-print or the clock.
///
/// <para>The report's amounts are already <c>IndianFormat</c>-formatted on the <see cref="ReportRow"/>,
/// so they pass through verbatim and the PDF shows exactly the grid figures. Non-ASCII glyphs the PDF
/// writer would render as '?' (the em-dash in a subtitle, the ₹ sign) are folded to ASCII here so the
/// output is clean and de-branded — never a stray '?'. No brand text is ever introduced.</para>
/// </summary>
public static class ReportPrintProjector
{
    /// <summary>Builds the print model for the report currently shown by <paramref name="vm"/>.</summary>
    public static PrintReport Project(ReportsViewModel vm)
    {
        System.ArgumentNullException.ThrowIfNull(vm);

        // Phase 8 slice 8 payroll reports carry their data in dedicated collections, not the generic Col1..Col8
        // rows: a wide tabular payroll report (Pay Sheet / Payroll Register / Attendance / Payment Advice) projects
        // its dynamic matrix; the Payslip projects its earning/deduction detail (its Print path also renders the
        // dedicated PayslipPdf, but a plain report projection keeps Export working).
        if (vm.IsPayrollMatrix) return ProjectPayrollMatrix(vm);
        if (vm.IsPayslipReport) return ProjectPayslip(vm);

        // 🔴 THE COMPARATIVE GRID COMES BEFORE EVERYTHING, BECAUSE WHEN IT IS SHOWING IT IS THE REPORT.
        // The same hole the export carried: in comparative mode this projector read `vm.Rows`, the single-column
        // rows the view model keeps intact underneath, so the PDF of a five-column comparison was a one-column
        // report under the same title. Print and export now take the same branch and agree by construction.
        if (vm.IsComparative) return ProjectComparative(vm);

        // 🔴 THE DECLARED COLUMN BAND COMES FIRST — the same ReportColumnBands entry the export reads, so a
        // printed page and a spreadsheet of one report carry identical headings by construction. Before this,
        // THIS projector had no per-kind caption table at all and printed an empty caption for every column
        // after the first, on every non-accounting, non-payroll report.
        var band = ReportColumnBands.For(vm);
        if (band.Count > 0) return ProjectBanded(vm, band);

        var columns = BuildColumns(vm);
        var rows = new List<PrintRow>(vm.Rows.Count);
        foreach (var r in vm.Rows)
            rows.Add(ProjectRow(vm, r));

        return new PrintReport
        {
            Title = Ascii(vm.Title),
            // 🔴 RULING 18: carry the producer's provenance, do not re-decide it here. The view model built the
            // heading and is the only party that knows whether a master name is inside it.
            TitleCarriesMasterName = vm.TitleCarriesMasterName,
            Subtitle = Ascii(vm.Subtitle),
            Columns = columns,
            Rows = rows,
        };
    }

    /// <summary>
    /// Projects the comparative (Alt+C / Alt+N) grid for print: a wide Particulars column, then one
    /// right-aligned column per comparison column, captioned exactly as the screen captions it, with the
    /// per-column totals as leading total rows — <b>one row per METRIC</b>.
    ///
    /// <para>🔴 <b>ONE ROW PER METRIC, NOT ONE ROW OF JOINED SENTENCES — AND THAT IS THE WHOLE DIFFERENCE
    /// BETWEEN A READABLE PAGE AND AN UNREADABLE ONE, MEASURED ON THE EMITTED PDF.</b> This method used to emit
    /// <c>ComparativeColumnVM.TotalText</c> — the screen's joined reconciliation line,
    /// <c>"Open 1,00,000.00 · Net 45,000.00 · Close 55,000.00"</c>, fifty-odd characters — as a data row inside
    /// the comparison columns. Those columns are right-aligned, <c>ReportPdf.IsFigureColumn</c> is
    /// <c>Align == Right</c>, and a figure column's width FLOOR is its full requirement, so every column's floor
    /// was set by that sentence instead of by a money figure. At the default Alt+N monthly Cash Flow (14 print
    /// columns) the floors alone exceeded any sheet, the renderer took its own documented "nothing can be printed
    /// whole" branch, every Particulars cell drew as <c>"..."</c> and every figure as <c>"37,000...."</c> — with
    /// the <c>In</c>/<c>Out</c> suffix clipped off, so <b>a clipped outflow printed identically to an
    /// inflow</b>. A comparative Trial Balance drew 0 of 12 labels and 0 of 12 figures. Emitting
    /// <c>Open</c> / <c>Net</c> / <c>Close</c> as three short money rows puts money-width figures in
    /// money-width columns, which is the only shape a page can hold.</para>
    ///
    /// <para>The metric names the ROW; the cell carries the figure alone. When one kind's metric differs from
    /// column to column — Profit &amp; Loss captions a column "Net Profit" or "Net Loss" by its sign, and the
    /// figure is a magnitude — the cell carries its own metric so a loss can never read as a profit, and the row
    /// is captioned with every metric it holds.</para>
    ///
    /// <para>Data cells keep the sign-bearing suffix the grid shows, for the same reason the export keeps it: an
    /// outflow printed as a bare magnitude reads as an inflow.</para>
    /// </summary>
    private static PrintReport ProjectComparative(ReportsViewModel vm)
    {
        var columns = new List<PrintColumn>(vm.ComparativeColumns.Count + 1)
        {
            // 🔴 Weight 6, not the 3 a two-column accounting report uses. On a comparative grid Particulars is
            // the ONLY prose column on a page of money, and ReportPdf hands the width left over after every
            // figure column reaches its need back out BY WEIGHT — so the weight is what decides how much of a
            // ledger name survives. At 3 it was taking a fifth of the residue against seven money columns.
            new(Ascii("Particulars"), 6, CellAlign.Left),
        };
        foreach (var c in vm.ComparativeColumns)
            columns.Add(new PrintColumn(Ascii(c.Label), 1.6, CellAlign.Right));

        var rows = new List<PrintRow>(vm.ComparativeRows.Count + 3);
        rows.AddRange(ComparativeTotalRows(vm, columns.Count));

        foreach (var r in vm.ComparativeRows)
        {
            var cells = new string[columns.Count];
            cells[0] = Ascii(string.IsNullOrEmpty(r.GroupName) ? r.Label : $"{r.Label} ({r.GroupName})");
            for (int i = 0; i < vm.ComparativeColumns.Count; i++)
                cells[i + 1] = Ascii(i < r.Cells.Count ? r.Cells[i] : string.Empty);
            rows.Add(new PrintRow { Cells = cells });
        }

        return new PrintReport
        {
            Title = Ascii(vm.Title),
            TitleCarriesMasterName = vm.TitleCarriesMasterName, // 🔴 RULING 18 — carry, never re-decide.
            Subtitle = Ascii(vm.Subtitle),
            Columns = columns,
            Rows = rows,
        };
    }

    /// <summary>
    /// The leading total rows of a printed comparative grid: one row per metric of the columns' totals, the
    /// metric naming the row and the figure alone in each cell.
    ///
    /// <para>The metric count is taken from the WIDEST column rather than the first, so a column that somehow
    /// carries fewer metrics cannot silently drop a metric from the page; a column with nothing for that metric
    /// prints a blank cell, which is what the renderer already does for a missing cell everywhere else.</para>
    /// </summary>
    private static List<PrintRow> ComparativeTotalRows(ReportsViewModel vm, int columnCount)
    {
        int metrics = 0;
        foreach (var c in vm.ComparativeColumns)
            if (c.TotalLines.Count > metrics) metrics = c.TotalLines.Count;

        var rows = new List<PrintRow>(metrics);
        for (int m = 0; m < metrics; m++)
        {
            // Does every column agree on what this metric is called? P&L does not (its caption carries the sign),
            // and there the cell must say which it is or a loss reads as a profit.
            var names = new List<string>();
            foreach (var c in vm.ComparativeColumns)
            {
                if (m >= c.TotalLines.Count) continue;
                string name = c.TotalLines[m].Metric;
                if (!names.Contains(name)) names.Add(name);
            }
            bool uniform = names.Count <= 1;

            var cells = new string[columnCount];
            // A kind whose total is a single unnamed figure (Stock Summary) still needs a row caption, or the
            // printed page carries a bold row of money with nothing saying what it totals.
            string caption = names.Count == 0 || (uniform && names[0].Length == 0)
                ? "Column total"
                : string.Join(" / ", names);
            cells[0] = Ascii(caption);

            for (int i = 0; i < vm.ComparativeColumns.Count && i + 1 < columnCount; i++)
            {
                var lines = vm.ComparativeColumns[i].TotalLines;
                cells[i + 1] = m < lines.Count
                    ? Ascii(uniform ? lines[m].Figure : lines[m].Phrase)
                    : string.Empty;
            }

            rows.Add(new PrintRow { Cells = cells, IsTotal = true });
        }

        return rows;
    }

    /// <summary>
    /// Projects a report that declares a column band: one printed column per band entry, captioned from the band
    /// and filled from the cell that entry names. Figure columns are right-aligned and narrow, label columns left
    /// and wide, which is the same rule the payroll matrix already prints by.
    /// </summary>
    private static PrintReport ProjectBanded(ReportsViewModel vm, IReadOnlyList<ReportColumnBands.Spec> band)
    {
        var columns = new List<PrintColumn>(band.Count);
        for (int i = 0; i < band.Count; i++)
        {
            var c = band[i];
            // The leading label column carries the widest content (an item, party or particulars caption), so it
            // gets the wide share the accounting Particulars column has always had.
            double width = c.IsNumeric ? 1.5 : (i == 0 ? 3 : 2.2);
            columns.Add(new PrintColumn(Ascii(c.Caption), width, c.IsNumeric ? CellAlign.Right : CellAlign.Left));
        }

        var rows = new List<PrintRow>(vm.Rows.Count);
        foreach (var r in vm.Rows)
        {
            var cells = new string[band.Count];
            for (int i = 0; i < band.Count; i++) cells[i] = Ascii(band[i].Cell(r));
            rows.Add(new PrintRow
            {
                Cells = cells,
                IsHeader = r.IsHeader,
                IsTotal = r.IsTotal,
                // ReportRow.Indent is in pixels (~8 px per nesting level); convert to a small space count.
                Indent = (int)(r.Indent / 8),
            });
        }

        return new PrintReport
        {
            Title = Ascii(vm.Title),
            TitleCarriesMasterName = vm.TitleCarriesMasterName, // 🔴 RULING 18 — carry, never re-decide.
            Subtitle = Ascii(vm.Subtitle),
            Columns = columns,
            Rows = rows,
        };
    }

    /// <summary>Projects a wide tabular payroll report from its dynamic matrix: one column per
    /// <see cref="ReportsViewModel.PayrollColumns"/> entry (numeric columns right-aligned, the label column left),
    /// one row per <see cref="ReportsViewModel.PayrollRows"/> entry. Figures are already formatted on the cells.</summary>
    private static PrintReport ProjectPayrollMatrix(ReportsViewModel vm)
    {
        // 🔴 The band is the MERGE of section 1 and section 2, not section 1 alone — see ReportMatrixEgressBand.
        // PrintReport carries one band and ReportPdf clamps every row with Math.Min(Columns.Count, Cells.Count),
        // so a section-2 row wider than section 1 was truncated on the printed page. GSTR-9 Table 17 printed
        // "17  Total" with nothing beside it.
        var band = ReportMatrixEgressBand.For(vm);
        var columns = new List<PrintColumn>(band.Count);
        foreach (var c in band)
            columns.Add(new PrintColumn(Ascii(c.Header), c.IsNumeric ? 1.3 : 2.4,
                c.IsNumeric ? CellAlign.Right : CellAlign.Left));

        var rows = new List<PrintRow>(vm.PayrollRows.Count);
        foreach (var r in vm.PayrollRows)
        {
            var cells = new string[r.Cells.Count];
            for (int i = 0; i < r.Cells.Count; i++) cells[i] = Ascii(r.Cells[i].Text);
            rows.Add(new PrintRow { Cells = cells, IsTotal = r.IsTotal });
        }

        // ---- The matrix's optional SECOND section (W7-D2): PF Form 6A page 2, the twelve monthly challan
        // remittances. PrintReport carries ONE column band, so page 2 is appended as a captioned block: its own
        // heading row, then its own column headings as a header row, then its rows. ReportPdf tolerates a row with
        // fewer cells than the band has columns (ReportPdf.cs:244 pads with blanks), so page 2's narrower row does
        // not corrupt page 1's band. Dropping it instead — which is what this projector did before — made 6A's
        // challan reconciliation, the whole point of the second page, unprintable.
        if (vm.PayrollRows2.Count > 0)
        {
            rows.Add(PrintRow.Header(Ascii(vm.PayrollSection2Title)));
            var headings = new string[vm.PayrollColumns2.Count];
            for (int i = 0; i < vm.PayrollColumns2.Count; i++) headings[i] = Ascii(vm.PayrollColumns2[i].Header);
            rows.Add(PrintRow.Header(headings));
            foreach (var r in vm.PayrollRows2)
            {
                var cells = new string[r.Cells.Count];
                for (int i = 0; i < r.Cells.Count; i++) cells[i] = Ascii(r.Cells[i].Text);
                rows.Add(new PrintRow { Cells = cells, IsTotal = r.IsTotal });
            }
        }

        // ---- The statutory footnotes. A PF/ESI form prints columns that are deliberately blank because this book
        // does not maintain their source; the footnote is what distinguishes that from a bug. A printed form whose
        // footnotes were left on screen is a printed form that misrepresents itself.
        // FullWidth: a note is prose. Drawn in column 0 it was cut to a few words ("Post-dated, not on a b..."), losing
        // the figure some notes carry (wave 17 mb review, F1). Wrapped, because a full-width row is still cut at the
        // page edge and most of these notes are longer than one line.
        foreach (var note in vm.PayrollFootnotes)
            foreach (var part in PdfWriter.WrapToWidth(Ascii(note), DeliveryChallanPrintProjector.DescriptionWidth,
                         DeliveryChallanPrintProjector.DescriptionFontSize))
                rows.Add(PrintRow.FullWidthText(part));

        return new PrintReport
        {
            Title = Ascii(vm.Title),
            TitleCarriesMasterName = vm.TitleCarriesMasterName, // 🔴 RULING 18 — carry, never re-decide.
            Subtitle = Ascii(vm.Subtitle),
            Columns = columns,
            Rows = rows,
        };
    }

    /// <summary>Projects the Payslip as a two-column Particulars | Amount report (earnings, gross, deductions, net,
    /// employer contributions) — used for the Export path; Print renders the dedicated PayslipPdf.</summary>
    private static PrintReport ProjectPayslip(ReportsViewModel vm)
    {
        var rows = new List<PrintRow>();
        rows.Add(PrintRow.Header(Ascii(vm.PayslipEmployee), string.Empty));
        rows.Add(PrintRow.Header("Earnings", string.Empty));
        foreach (var e in vm.PayslipEarnings) rows.Add(new PrintRow(Ascii(e.Name), Ascii(e.Amount)));
        rows.Add(PrintRow.Total("Gross Earnings", Ascii(vm.PayslipGross)));
        rows.Add(PrintRow.Header("Deductions", string.Empty));
        foreach (var d in vm.PayslipDeductions) rows.Add(new PrintRow(Ascii(d.Name), Ascii(d.Amount)));
        rows.Add(PrintRow.Total("Total Deductions", Ascii(vm.PayslipTotalDeductions)));
        rows.Add(PrintRow.Total("Net Pay", Ascii(vm.PayslipNet)));
        if (vm.PayslipEmployerContributions.Count > 0)
        {
            rows.Add(PrintRow.Header("Employer Contributions (not part of net pay)", string.Empty));
            foreach (var c in vm.PayslipEmployerContributions) rows.Add(new PrintRow(Ascii(c.Name), Ascii(c.Amount)));
        }

        return new PrintReport
        {
            Title = Ascii(vm.Title),
            TitleCarriesMasterName = vm.TitleCarriesMasterName, // 🔴 RULING 18 — carry, never re-decide.
            Subtitle = Ascii(vm.Subtitle),
            Columns = new[]
            {
                new PrintColumn("Particulars", 3, CellAlign.Left),
                new PrintColumn("Amount", 1.5, CellAlign.Right),
            },
            Rows = rows,
        };
    }

    /// <summary>
    /// The column set for the report kind. The four accounting reports use Particulars + (Debit/Credit
    /// for a two-column Trial Balance, else a single Amount). The wider inventory/GST reports fall back to
    /// their generic Col1..Col8 cells (amount-looking columns right-aligned). Kept deliberately simple:
    /// the renderer only needs headers + alignment; the figures are already formatted on the rows.
    /// </summary>
    private static IReadOnlyList<PrintColumn> BuildColumns(ReportsViewModel vm)
    {
        if (vm.IsAccountingReport)
        {
            if (vm.IsTwoColumn)
                return new[]
                {
                    new PrintColumn("Particulars", 3, CellAlign.Left),
                    new PrintColumn("Debit", 1.5, CellAlign.Right),
                    new PrintColumn("Credit", 1.5, CellAlign.Right),
                };
            return new[]
            {
                new PrintColumn("Particulars", 3, CellAlign.Left),
                new PrintColumn("Amount", 1.5, CellAlign.Right),
            };
        }

        // Inventory / GST reports: project the populated generic cells. The first cell is a left label; any
        // trailing cells (quantities, rates, values, tax) are right-aligned so figures line up.
        int used = MaxUsedGenericCells(vm);
        if (used == 0)
            return new[] { new PrintColumn("Particulars", 3, CellAlign.Left) };

        // 🔴 THE LAST-RESORT PATH FOR A KIND THAT DECLARED NO BAND. Real captions come from ReportColumnBands
        // now — the single source this projector and ReportTabularProjector share. A kind reaching here was born
        // without a band, which is exactly what ReportColumnBandCoverageTests fails on; until that is satisfied
        // it prints blank captions rather than a meaningless "Col 2"/"Col 3" placeholder, because a stray
        // "Col N" word in a printed header band reads as a bug.
        var cols = new List<PrintColumn>(used);
        cols.Add(new PrintColumn("Particulars", 3, CellAlign.Left));
        for (int i = 1; i < used; i++)
            cols.Add(new PrintColumn(string.Empty, 1.5, CellAlign.Right));
        return cols;
    }

    private static PrintRow ProjectRow(ReportsViewModel vm, ReportRow r)
    {
        string[] cells;
        if (vm.IsAccountingReport)
        {
            // 🔴 Phase 10.11 S3 — THE CANCELLED FACT HAS TO TRAVEL. On screen a cancelled Day Book row carries it
            // two ways: the muted ink and the "(Cancelled)" tag in `ReportRow.Secondary`. This projection emits
            // Particulars + Amount and NOTHING else — `Secondary` has no cell to land in and ink does not survive a
            // projection — so the printed, print-previewed, PDF-exported, CSV/XLSX-exported and emailed Day Book
            // rendered a cancelled ₹50,000 receipt byte-for-byte identically to a live one, full amount, no marker
            // anywhere. The voucher/invoice print path got a "CANCELLED" over-print because it is "the one that
            // leaves the building"; the report egress leaves the building too. Same token the screen shows, ASCII
            // already. `ReportTabularProjector.ProjectRow` carries the twin — CSV/XLSX go through that one.
            // 🔴 Composed by ReportColumnBands.AccountingLabel — one composition shared with the export twin and
            // with the screen, replacing the hand-rolled cancelled-only append described above. That append
            // carried ONE fact out of Secondary; this carries the cell, so the reconciled counts, voucher
            // numbers and monthly opening/closing figures the screen shows reach the printed page as well.
            string particulars = Ascii(ReportColumnBands.AccountingLabel(r));
            cells = vm.IsTwoColumn
                ? new[] { particulars, Ascii(r.Debit), Ascii(r.Credit) }
                : new[] { particulars, Ascii(r.Amount) };
        }
        else
        {
            cells = new[]
            {
                Ascii(r.Col1), Ascii(r.Col2), Ascii(r.Col3), Ascii(r.Col4),
                Ascii(r.Col5), Ascii(r.Col6), Ascii(r.Col7), Ascii(r.Col8),
            };
        }

        return new PrintRow
        {
            Cells = cells,
            IsHeader = r.IsHeader,
            IsTotal = r.IsTotal,
            // ReportRow.Indent is in pixels (~8 px per nesting level); convert to a small space count.
            Indent = (int)(r.Indent / 8),
        };
    }

    private static int MaxUsedGenericCells(ReportsViewModel vm)
    {
        int max = 0;
        foreach (var r in vm.Rows)
        {
            string[] c = { r.Col1, r.Col2, r.Col3, r.Col4, r.Col5, r.Col6, r.Col7, r.Col8 };
            for (int i = c.Length - 1; i >= 0; i--)
                if (!string.IsNullOrEmpty(c[i])) { if (i + 1 > max) max = i + 1; break; }
        }
        return max;
    }

    /// <summary>
    /// Prepares text for the PDF print path: applies the deliberate <b>editorial</b> folds the reports want
    /// (em/en dash, the rupee sign, curly quotes, the bullet), keeps every other character the PDF font can
    /// actually draw, and folds to '-' only what it cannot. It is the fold in front of the report, statement and
    /// voucher print paths — <c>MultiAccountPrintProjector</c> and <c>VoucherPrintProjector</c> both route their
    /// master names through here.
    ///
    /// <para>🔴 <b>IT IS NOT, HOWEVER, THE ONLY TEXT SINK IN THE PRODUCT, AND THE CENSUS AMENDMENT THAT LANDED
    /// THIS FIX CLAIMED IT WAS</b> — <i>"the single chokepoint for the entire printed surface"</i>, withdrawn
    /// 2026-10-22. <b>Four</b> printed documents reach <see cref="PdfWriter"/> without passing through here, so on
    /// those four an unrenderable character is still drawn as the writer's <c>'?'</c> fallback rather than as a
    /// hyphen: the <b>cheque</b> (<c>ChequePrintProjector</c> has zero <c>Ascii</c> call sites and
    /// <c>ChequePdf</c> inks <c>ChequePrintData.PayeeName</c> verbatim — deliberately, so the brand scrub cannot
    /// rewrite a payee's legal name on a negotiable instrument), the two <b>TDS/TCS certificates</b>
    /// (<c>Form16APdf</c> inks <c>cert.Deductee.Name</c> and <c>Form27DPdf</c> inks <c>cert.Collectee.Name</c>
    /// straight through <c>CertificatePdfSupport.KeyVal</c>), and the <b>POS receipt</b>
    /// (<c>PosBillingViewModel</c> fills <c>PosReceiptData.StoreName</c> and <c>.Party</c> from the book and
    /// <c>PosReceiptPdf</c> draws them unfolded). Measured on the emitted cheque bytes by the wave-47 reviewer: a
    /// Devanagari payee inks <c>?????</c>. That is a PRE-EXISTING gap, unchanged by this fix and recorded here
    /// rather than patched, because routing a counterparty's name through a fold is the same decision the cheque
    /// path already refused once for the brand scrub.</para>
    ///
    /// <para>🔴 <b>THIS USED TO END <c>if (c &lt;= 126) sb.Append(c); else sb.Append('-');</c>, AND THAT WAS A
    /// MEASURED DATA-LOSS DEFECT — census 12.1 clause (d).</b> Its own summary gave the reason, <i>"so the
    /// ASCII-only PDF writer never emits a '?'"</i>, and the premise had stopped being true:
    /// <see cref="PdfWriter"/> encodes <b>WinAnsi</b> (CP1252), declares both fonts
    /// <c>/Encoding /WinAnsiEncoding</c> and serialises content with <c>Encoding.Latin1</c> precisely so those
    /// bytes survive. So ~120 characters the writer renders correctly were being replaced by hyphens: a party
    /// ledger named <i>Müller &amp; Söhne</i> printed <i>M-ller &amp; S-hne</i> on its own statement of
    /// account.</para>
    ///
    /// <para>🔴 <b>AND THE REACH IS WIDER THAN THE FIRST READING OF IT.</b> An earlier draft of this note said
    /// the same name "printed correctly on an invoice, because <c>InvoicePdf</c> does not call this fold". That
    /// was <b>false</b>, and it was false because it was reasoned from a grep of <c>InvoicePdf.cs</c> — which
    /// indeed never calls <c>Ascii</c> — while the fold is applied UPSTREAM, in the projector that builds the
    /// print model: <c>VoucherPrintProjector.CounterpartyBlock</c> and <c>VoucherPrintProjector.SellerBlock</c>
    /// both fold the party name before <see cref="InvoicePdf"/> ever sees it. So the tax invoice mangled the
    /// name too, and the defect was uniform across the printed surface rather than inconsistent across it. The
    /// invoice path is asserted on its own emitted bytes by
    /// <c>PrintedNonAsciiNameFidelityTests.A_tax_invoice_also_names_the_party_as_the_book_holds_it</c>.</para>
    ///
    /// <para><b>Grounding.</b> Regional-language masters are a documented vendor capability, not our
    /// extension — help.tallysolutions.com, <i>"Use TallyPrime in your preferred language"</i>: "you can enter
    /// data in regional languages", "You can now create ledgers and stock items in your preferred language",
    /// "you can now view and print all your transactions and reports in your preferred language".</para>
    ///
    /// <para><b>Three things deliberately did NOT change, because changing them would have been collateral.</b>
    /// (1) The eight editorial cases below still fold: the dashes, curly quotes and bullet are all
    /// WinAnsi-representable, so a blanket "keep what the font can draw" would have passed them through and
    /// altered the bytes of every printed document we already ship. (2) The ASCII arm is byte-for-byte as it
    /// was, so tab/CR/LF keep reaching <see cref="PdfWriter"/> as the structural escapes it maps them to.
    /// (3) A character WinAnsi cannot represent still folds, because the writer carries the standard-14 faces
    /// with <b>no font embedding</b> — there is no glyph for ₹ U+20B9 or for any Indic script, and letting
    /// those through would put the writer's '?' fallback on a printed document. That residual is census 12.8;
    /// the widening seam is <see cref="PdfWriter.CanRender"/>, which is <i>asked</i> here rather than guessed
    /// at, because guessing it locally is what caused the defect above.</para>
    /// </summary>
    internal static string Ascii(string? s)
    {
        if (string.IsNullOrEmpty(s)) return string.Empty;
        var sb = new StringBuilder(s.Length);
        foreach (char c in s)
        {
            switch (c)
            {
                case '—': // em dash
                case '–': // en dash
                    sb.Append('-'); break;
                case '₹': // ₹ rupee sign
                    sb.Append("Rs."); break;
                case '‘': // ' left single quote
                case '’': // ' right single quote
                    sb.Append('\''); break;
                case '“': // " left double quote
                case '”': // " right double quote
                    sb.Append('"'); break;
                case '•': // • bullet
                    sb.Append('*'); break;
                default:
                    // ASCII arm unchanged, byte-for-byte: tab/CR/LF still reach the writer's structural escapes.
                    if (c <= 126) sb.Append(c);
                    // Above ASCII, ASK the writer instead of assuming. WinAnsi covers the Latin-1 letters and
                    // the CP1252 typographic block, so an accented master name now reaches paper as itself.
                    else if (PdfWriter.CanRender(c)) sb.Append(c);
                    // No glyph in a standard-14 face and no font embedded yet (census 12.8): fold
                    // deterministically rather than let the writer's '?' fallback onto a printed document.
                    else sb.Append('-');
                    break;
            }
        }
        return sb.ToString();
    }
}
