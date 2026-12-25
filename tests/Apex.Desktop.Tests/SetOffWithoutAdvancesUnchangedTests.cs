using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Services;
using Apex.Desktop.Services;
using Apex.Desktop.ViewModels;
using Xunit;

namespace Apex.Desktop.Tests;

/// <summary>
/// Wave 20 track qc (T2-237) — a book without advances states what it stated before. The hashes were taken by running this
/// file against the base commit 8fe8dc6e, over every row of the yearly ITC Set-Off and QRMP exports and every month's Run
/// Set-Off figures of the reloaded book.
/// </summary>
public sealed class SetOffWithoutAdvancesUnchangedTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ApexNoAdv_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16];

    [Fact]
    public void Every_set_off_and_qrmp_figure_of_a_book_without_advances_is_unchanged()
    {
        var c = CompanyFactory.CreateSeeded("Plain Set-Off Co", AdvanceSetOffBook.FyFrom);
        AdvanceSetOffBook.Fill(c, withAdvances: false, GstReturnPeriodicity.Quarterly);
        new CompanyStorage(_dir).Save(c);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var storage = new CompanyStorage(_dir);
        c = storage.Load(storage.ListCompanies().Single());

        var itc = string.Join("\n", new ItcSetOffReportViewModel(c).ToMasterListSnapshot().Rows.Select(r => string.Join("|", r)));
        var qrmp = string.Join("\n", new QrmpReportViewModel(c).ToMasterListSnapshot().Rows.Select(r => string.Join("|", r)));
        var run = new RunSetOffViewModel(c, storage);
        var months = new StringBuilder();
        foreach (var p in run.Periods.ToList())
        {
            run.SelectedPeriod = p;
            months.Append(p.Period).Append(' ').Append(run.Demand).Append(' ').Append(run.StatusText).Append('\n');
        }
        Assert.Contains("CGST||1,381.21", itc);
        Assert.Contains("₹", months.ToString());
        Assert.Equal(("4EFF64FFAF884201", "195A0A04DC81E582", "861D290AE8293669"), (Hash(itc), Hash(qrmp), Hash(months.ToString())));
    }
}
