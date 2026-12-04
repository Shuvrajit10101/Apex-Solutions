using System.Text.Json;
using Apex.Ledger.Domain;
using Apex.Ledger.Io;
using Apex.Ledger.Reports;
using Apex.Persistence.Sqlite;
using Xunit;

namespace Apex.Persistence.Sqlite.Tests;

/// <summary>
/// <b>CENSUS 6.12 — T2-179 finder, the financial-year window (wave 15, track ka review, IV-439).</b> The finder claims
/// its Total row is the share of the FILED GSTR-9C 5R its notes account for, so it must read the SAME window 9C does.
/// No earlier test had a legacy note outside the window being reported, so dropping the lower date bound (a note from
/// an earlier year listed in a later year's finder, with a 5R effect the later 9C does not carry) survived every test
/// (reviewer mutation R-M4). The exempt legacy note of <see cref="CreditNotesAgainstPurchasesReloadTests"/> is dated
/// 10-Jun-2024; read off a book reloaded through a fresh <see cref="SqliteCompanyStore"/>, the next year's finder is
/// empty and that year's filed 9C 5R (JSON bytes) is 0, while its own year still lists it at −37,035 paisa.
/// </summary>
public sealed class CreditNotesAgainstPurchasesWindowTests
{
    [Fact]
    public void A_legacy_note_from_an_earlier_year_is_not_listed_in_a_later_years_finder()
    {
        var c = Reload(CreditNotesAgainstPurchasesReloadTests.Book(taxed: false));

        var (from, to) = (new DateOnly(2025, 4, 1), new DateOnly(2026, 3, 31));
        Assert.Empty(CreditNotesAgainstPurchases.Build(c, from, to));
        using (var g9c = JsonDocument.Parse(GstReturnJson.Gstr9c(c, from, to)))
            Assert.Equal(0L, g9c.RootElement.GetProperty("tbl5r_unreconciled_turnover_paisa").GetInt64());

        // Control: its own year still lists it, with the 5R that year's 9C files.
        var (ownFrom, ownTo) = (new DateOnly(2024, 4, 1), new DateOnly(2025, 3, 31));
        var row = Assert.Single(CreditNotesAgainstPurchases.Build(c, ownFrom, ownTo));
        using var own9c = JsonDocument.Parse(GstReturnJson.Gstr9c(c, ownFrom, ownTo));
        Assert.Equal(own9c.RootElement.GetProperty("tbl5r_unreconciled_turnover_paisa").GetInt64(),
            (long)(row.Gstr9c5REffect.Amount * 100m));
        Assert.Equal(-37_035L, (long)(row.Gstr9c5REffect.Amount * 100m));
    }

    /// <summary>The mirror of the test above, for the UPPER bound (verifier, w15 ka). The finder's <c>to</c> reaches it
    /// only through <c>LedgerBalances.CountsAsOf(note, to, …)</c>; replacing that <c>to</c> with
    /// <see cref="DateOnly.MaxValue"/> (verifier mutation V-M3) listed the 10-Jun-2024 note in the PREVIOUS year's
    /// finder with a −37,035 paisa 5R that year's 9C does not file, and survived every other finder test.</summary>
    [Fact]
    public void A_legacy_note_from_a_later_year_is_not_listed_in_an_earlier_years_finder()
    {
        var c = Reload(CreditNotesAgainstPurchasesReloadTests.Book(taxed: false));

        var (from, to) = (new DateOnly(2023, 4, 1), new DateOnly(2024, 3, 31));
        Assert.Empty(CreditNotesAgainstPurchases.Build(c, from, to));
        using (var g9c = JsonDocument.Parse(GstReturnJson.Gstr9c(c, from, to)))
            Assert.Equal(0L, g9c.RootElement.GetProperty("tbl5r_unreconciled_turnover_paisa").GetInt64());

        // Control: the note is in the book and its own year lists it.
        Assert.Single(CreditNotesAgainstPurchases.Build(c, new DateOnly(2024, 4, 1), new DateOnly(2025, 3, 31)));
    }

    private static Company Reload(Company original)
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"apex-cn-window-{Guid.NewGuid():N}.db");
        try
        {
            using (var write = new SqliteCompanyStore(dbPath))
                write.Save(original);
            using var read = new SqliteCompanyStore(dbPath);
            return read.Load(original.Id)!;
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { File.Delete(dbPath); } catch (IOException) { }
        }
    }
}
