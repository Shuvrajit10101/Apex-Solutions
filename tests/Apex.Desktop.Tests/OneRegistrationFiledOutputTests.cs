using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Apex.Desktop.Services;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Io;
using Apex.Ledger.Reports;
using Apex.Ledger.Services;
using Xunit;
using static Apex.Desktop.Tests.GstAnnualSectionsBook;

namespace Apex.Desktop.Tests;

/// <summary>
/// Wave 18 track na (T2-208, T2-209, T2-210) — on a company with ONE registration and no 0% item or service ledger on an
/// item invoice, every filed document is byte for byte what the base commit afd4727f writes. The hashes were taken by
/// running this test on that commit's <c>src</c> (line ends normalised, since the writers indent with the platform's).
/// </summary>
public sealed class OneRegistrationFiledOutputTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ApexOneReg_" + Guid.NewGuid().ToString("N"));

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

    private Company Reloaded()
    {
        var c = CompanyFactory.CreateSeeded("One Registration Co", FyFrom);
        Fill(c, withBranch: false);
        c.Gst!.EInvoicingEnabled = true;
        c.Gst.EInvoiceApplicableFrom = FyFrom;
        c.Gst.EWayBillEnabled = true;
        c.Gst.EWayApplicableFrom = FyFrom;
        c.Gst.EWayThreshold = new Money(100m);
        new CompanyStorage(_dir).Save(c);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var fresh = new CompanyStorage(_dir);
        return fresh.Load(fresh.ListCompanies().Single());
    }

    private static string Hash(string text) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.Replace("\r\n", "\n"))))[..16];

    private static string Hash(byte[] bytes) => Hash(Encoding.UTF8.GetString(bytes));

    [Fact]
    public void Every_filed_document_of_a_one_registration_book_is_byte_identical_to_the_base_commit()
    {
        var c = Reloaded();
        var sales = c.Vouchers
            .Where(v => !v.Cancelled && !v.Optional && c.FindVoucherType(v.TypeId)!.BaseType == VoucherBaseType.Sales)
            .OrderBy(v => v.Date).ToList();
        var b2b = sales.Where(v => c.FindLedger(v.PartyId!.Value)!.PartyGst is { IsB2C: false }).ToList();
        var eway = new EWayBillService(c);
        var goods = sales.Where(v => v.Lines.Any(l => l.HasGst)
            && eway.CoverageOf(v) is EWayCoverage.Required or EWayCoverage.MandatoryIrrespectiveOfValue).ToList();

        Assert.Equal((10, 6, 4), (sales.Count, b2b.Count, goods.Count));
        // 🔴 WAVE 19 pa (T2-225): THE GSTR-3B HASH MOVED, ON PURPOSE, AND ONLY IT. This book holds an export of consulting
        // with IGST (2,222.23) and an export of goods without tax (2 Std @ 500.05) — exactly the zero-rated shape the
        // form files in 3.1(b), not 3.1(a) / 3.1(c). Base was 9094C13A6875E5BD. Measured (Apex-Review-Artifacts/w19/pa,
        // mut-log P0): with the writer's 3.1(a) / 3.1(c) keys pointed back at the positional members and the 3.1(b) keys
        // zeroed, this hash returns to 9094C13A6875E5BD — so no byte but those keys changed. GSTR-1 and GSTR-9 are unmoved.
        // 🔴 WAVE 20 qa (T2-239): THE GSTR-1 HASH MOVED FOR THE SAME TWO EXPORTS, AND ONLY IT. Base was 261511667D8F71B0. The two
        // files were diffed (Apex-Review-Artifacts/w20/qa/onereg-gstr1-{base,head}.json): the with-IGST export (2,222.23 /
        // 400.00) left the b2cs row, the one without tax (1,000.10) left nil_exempt_nongst_paisa, both are the new
        // tbl6a_exports key, and no other line differs.
        const string atBase =
            "GSTR-1 009935852006515F | GSTR-3B 02C6CFE08A17A645 | GSTR-9 BA64AC654EB5E111 | " +
            "INV-01 E6D841E8E545B3D7 | EWB-01 8C49456AD9B2F2E9 | print C70884DDD39F70F1";
        var now = string.Join(" | ", new[]
            {
                "GSTR-1 " + Hash(GstReturnJson.Gstr1(c, FyFrom, FyTo)),
                "GSTR-3B " + Hash(GstReturnJson.Gstr3b(c, FyFrom, FyTo)),
                "GSTR-9 " + Hash(GstReturnJson.Gstr9(c, FyFrom, FyTo)),
                "INV-01 " + Hash(string.Concat(b2b.Select(v => Encoding.UTF8.GetString(EInvoiceJson.BuildInv01(c, v))))),
                "EWB-01 " + Hash(string.Concat(goods.Select(v => Encoding.UTF8.GetString(
                    EWayBillJson.BuildEwb01(c, v, eway.PrepareRecord(v, v.Date, shipToGstin: GstinFor("27", "AAACR5055K"))))))),
                "print " + Hash(string.Concat(sales.Where(v => VoucherPrintProjector.IsTaxInvoice(c, v))
                    .Select(v => JsonSerializer.Serialize(VoucherPrintProjector.ProjectInvoice(c, v))))),
            });
        Assert.True(atBase == now, now);
    }
}
