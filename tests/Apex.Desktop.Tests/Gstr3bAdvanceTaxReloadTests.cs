using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Io;
using Apex.Ledger.Reports;
using Apex.Ledger.Services;
using Apex.Desktop.Services;
using Xunit;
using static Apex.Desktop.Tests.Gstr9AdvanceRcmBook;

namespace Apex.Desktop.Tests;

/// <summary>
/// <b>Wave 19 track pa — T2-224 (census 6.9, 6.12): GSTR-3B 3.1(a) carries the tax on advances.</b> Before, 3.1(a) held no
/// advance at all while GSTR-9 Table 4F (Σ GSTR-1 11A − 11B) put it into Table 4 and so Table 9, so the annual return
/// declared more tax than the year's GSTR-3Bs (IV-572: 2,933.33 of advance tax on <see cref="Gstr9AdvanceRcmBook"/>).
/// Every figure is read off the EMITTED JSON of the book RELOADED through a fresh <see cref="CompanyStorage"/>.
///
/// <para><b>Grounding, read by content.</b> FORM GSTR-3B, CBIC "CGST Rules 2017 Part B forms"
/// (cbic-gst.gov.in/pdf/01062021-CGST-Rules-2017-Part-B-Forms.pdf, p.148), Instruction 1: "Value of Taxable Supplies =
/// Value of invoices + value of Debit Notes - value of credit notes + value of advances received for which invoices have
/// not been issued in the same month - value of advances adjusted against invoices"; Instruction 2: "Details of advances
/// as well as adjustment of same against invoices to be adjusted and not shown separately". Vendor,
/// help.tallysolutions.com/tally-prime/india-gst/gstr-3b-report-tally/ (last updated November 22, 2026): 3.1(a) takes the
/// journals "On Account of Advance Receipts" and "Sale against advance receipts".</para>
/// </summary>
public sealed class Gstr3bAdvanceTaxReloadTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ApexG3bAdv_" + Guid.NewGuid().ToString("N"));
    private const string Name = "Advance 3B Co";
    private const string PlainName = "Plain 3B Co";
    private readonly Guid _branch;

    public Gstr3bAdvanceTaxReloadTests()
    {
        var storage = new CompanyStorage(_dir);
        var c = CompanyFactory.CreateSeeded(Name, FyFrom);
        _branch = Fill(c, withBranch: true)!.Value;
        storage.Save(c);
        var p = CompanyFactory.CreateSeeded(PlainName, FyFrom);
        Fill(p, withBranch: false, withAdvances: false);
        storage.Save(p);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
    }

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

    private Company Reload(string name = Name)
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var fresh = new CompanyStorage(_dir);
        return fresh.Load(fresh.ListCompanies().Single(e => e.Name == name));
    }

    private static string R(long paisa) => (paisa / 100m).ToString("0.00", CultureInfo.InvariantCulture);

    private static (DateOnly From, DateOnly To) Month(int year, int month) =>
        (new DateOnly(year, month, 1), new DateOnly(year, month, DateTime.DaysInMonth(year, month)));

    /// <summary>One month's emitted 3.1(a): "taxable igst cgst sgst".</summary>
    private static string Filed31a(Company c, int year, int month, Guid? registration)
    {
        var (from, to) = Month(year, month);
        using var j = JsonDocument.Parse(GstReturnJson.Gstr3b(c, from, to, registration));
        var e = j.RootElement;
        return $"{R(e.GetProperty("tbl3_1a_txval_paisa").GetInt64())} {R(e.GetProperty("tbl3_1a_iamt_paisa").GetInt64())} "
            + $"{R(e.GetProperty("tbl3_1a_camt_paisa").GetInt64())} {R(e.GetProperty("tbl3_1a_samt_paisa").GetInt64())}";
    }

    /// <summary>Σ over the year's twelve emitted GSTR-3Bs of every tax Table 3.1 charges (3.1(a), 3.1(b) IGST, 3.1(d)).</summary>
    private static long YearOf31Tax(Company c, Guid? registration)
    {
        var total = 0L;
        for (var m = FyFrom; m <= FyTo; m = m.AddMonths(1))
        {
            using var j = JsonDocument.Parse(GstReturnJson.Gstr3b(c, m, m.AddMonths(1).AddDays(-1), registration));
            var e = j.RootElement;
            foreach (var key in new[]
                     {
                         "tbl3_1a_iamt_paisa", "tbl3_1a_camt_paisa", "tbl3_1a_samt_paisa", "tbl3_1b_iamt_paisa",
                         "tbl3_1d_rcm_iamt_paisa", "tbl3_1d_rcm_camt_paisa", "tbl3_1d_rcm_samt_paisa",
                     })
                if (e.TryGetProperty(key, out var p)) total += p.GetInt64();
        }
        return total;
    }

    private static long Table9Payable(Company c, Guid? registration)
    {
        using var j = JsonDocument.Parse(GstReturnJson.Gstr9(c, FyFrom, FyTo, registration));
        return j.RootElement.GetProperty("tbl4_total_tax_paisa").GetInt64();
    }

    /// <summary>
    /// Each month's 3.1(a) carries that month's net advance: April the 10,000.01 received (900.00 + 900.00); June the
    /// 12,345.67 invoice LESS the 10,000.01 adjusted against it (2,345.66; 1,111.11 − 900.00 = 211.11 a head); July the
    /// 5,555.55 inter-State advance (IGST 1,000.00); August the 1,111.11 advance at 12% (133.33, split 66.67 / 66.66 by GSTR-1's own total-then-split rule) and not the de-taxed
    /// goods advance; September its Rule-51 refund, negative. The Gujarat branch's 4,444.44 is in the branch's July only.
    /// </summary>
    [Fact]
    public void Each_month_3_1a_carries_its_net_advances_per_registration()
    {
        var c = Reload();
        var primary = GstRegistration.PrimaryId;
        Assert.Equal("10000.01 0.00 900.00 900.00", Filed31a(c, 2025, 4, primary));
        Assert.Equal("0.00 0.00 0.00 0.00", Filed31a(c, 2025, 5, primary));
        Assert.Equal("2345.66 0.00 211.11 211.11", Filed31a(c, 2025, 6, primary));
        Assert.Equal("5555.55 1000.00 0.00 0.00", Filed31a(c, 2025, 7, primary));
        Assert.Equal("1111.11 0.00 66.67 66.66", Filed31a(c, 2025, 8, primary));
        Assert.Equal("-1111.11 0.00 -66.67 -66.66", Filed31a(c, 2025, 9, primary));
        Assert.Equal("4444.44 0.00 400.00 400.00", Filed31a(c, 2025, 7, _branch));
        Assert.Equal("0.00 0.00 0.00 0.00", Filed31a(c, 2025, 4, _branch));
    }

    /// <summary>GSTR-9 Table 9's payable (its Table 4 total, 4F included) equals the year's Σ of the tax Table 3.1 of the
    /// twelve GSTR-3Bs charges, on each registration. Before, it exceeded it by the net 4F tax (1,000.00 on the primary:
    /// the July advance never adjusted).</summary>
    [Fact]
    public void Gstr9_table_9_equals_the_years_GSTR3B_on_each_registration()
    {
        var c = Reload();
        Assert.Equal(Table9Payable(c, GstRegistration.PrimaryId), YearOf31Tax(c, GstRegistration.PrimaryId));
        Assert.Equal(Table9Payable(c, _branch), YearOf31Tax(c, _branch));
        Assert.Equal(80_000, Table9Payable(c, _branch));   // 400.00 + 400.00, the branch's unadjusted advance
    }

    /// <summary>A book with no advance and no export or SEZ party emits no 3.1(b) key, and its 3.1(a) is the posted
    /// invoices alone.</summary>
    [Fact]
    public void A_book_without_advances_or_zero_rated_supplies_emits_the_invoices_alone()
    {
        var c = Reload(PlainName);
        using var j = JsonDocument.Parse(GstReturnJson.Gstr3b(c, FyFrom, FyTo));
        Assert.False(j.RootElement.TryGetProperty("tbl3_1b_txval_paisa", out _));
        Assert.False(j.RootElement.TryGetProperty("tbl3_1b_iamt_paisa", out _));
        Assert.Equal(Table9Payable(c, null), YearOf31Tax(c, null));
    }
}
