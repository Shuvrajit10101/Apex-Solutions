using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Apex.Ledger.Io;
using Apex.Desktop.Services;
using Apex.Desktop.ViewModels;
using Apex.Desktop.Views;
using Xunit;

namespace Apex.Desktop.Tests;

/// <summary>
/// Wave 18 nb — <c>T2-217</c> (1), IV-555: the on-screen print preview drew a FULL-WIDTH prose row
/// (<c>PrintRow.FullWidth</c>) in its first column only, so a footnote the projector had wrapped to the page width
/// showed as several pieces each clipped to that column (wave 17 mb verifier V4), while the PDF drew each piece across
/// the whole content width. Bills Receivable on the wave-17 odd-paisa book (<see cref="MbOutstandingsBook"/>), opened
/// by keys through a fresh store; Ctrl+P opens the preview; the artefact is the realised preview text blocks.
/// </summary>
public sealed class NbPrintPreviewFullWidthTests : IDisposable
{
    private readonly MbOutstandingsBook _book = new();

    public void Dispose() => _book.Dispose();

    /// <summary>
    /// Every full-width row of the printed document (the ageing-basis footnote, wrapped into pieces) is realised on the
    /// preview sheet as ONE text block holding the whole piece, as wide as the sheet's whole header band, alone on its
    /// line — not a column-0 cell beside empty ones.
    /// <para>Mutation N10 (the preview lays a FullWidth row out column by column again) reddens it.</para>
    /// </summary>
    [AvaloniaFact]
    public void A_wrapped_footnote_is_previewed_across_the_whole_line_piece_by_piece()
    {
        var (w, vm) = _book.OpenInWindow();
        try
        {
            foreach (var step in new[] { "Statements of Accounts", "Outstandings", "Receivables" })
                KdKeys.ArrowToAndEnter(w, vm, step);
            Assert.NotNull(vm.Reports);
            var prose = ReportPrintProjector.Project(vm.Reports!).Rows
                .Where(r => r.FullWidth && r.Cells.Count > 0 && !string.IsNullOrEmpty(r.Cells[0]))
                .Select(r => r.Cells[0]!)
                .ToList();
            Assert.True(prose.Count >= 2, "the ageing footnote is expected to wrap into more than one piece");
            Assert.Contains(prose, p => p.StartsWith("Ageing is measured", StringComparison.Ordinal));

            KdKeys.Press(w, PhysicalKey.P, RawInputModifiers.Control);
            Assert.Equal(Screen.PrintPreview, vm.CurrentScreen);
            var preview = vm.PrintPreview!;

            foreach (var piece in prose)
            {
                var blocks = w.GetVisualDescendants().OfType<TextBlock>().Where(t => t.Text == piece).ToList();
                Assert.NotEmpty(blocks);
                foreach (var block in blocks)
                {
                    var page = preview.Pages.Single(p => p.Lines.Any(l => l.Cells.Contains(piece)));
                    var lineWidth = page.HeaderColumns.Sum(c => c.Width);
                    Assert.Equal(lineWidth, block.Width);                          // N10 reddens here
                    var row = block.GetVisualAncestors().OfType<StackPanel>().First();
                    Assert.Single(row.GetVisualDescendants().OfType<TextBlock>());
                }
            }
        }
        finally { w.Close(); }
    }
}
