using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Services;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Apex.Persistence.Sqlite.Tests;

/// <summary>
/// Schema v71 → v72 (census row <b>6.28</b> clause (ii) <i>"no dated rate history"</i>, and row <b>6.36</b>'s dated TCS
/// history): two child tables, <c>nature_of_payment_rate_lines</c> and <c>nature_of_goods_rate_lines</c>.
///
/// <para><b>Fidelity (R7, ruling 14), opened by content 2026-12-02.</b> help.tallysolutions.com/create-tds-masters/:
/// <i>"To view the history of Rate and Exemption Limit Details provided for different dates, press Ctrl+I (More
/// Details) &gt; type or select TDS Details (History)"</i>; help.tallysolutions.com/tcs-faq-tally/: <i>"Press Ctrl+I
/// (More Details) &gt; TCS Details (History)."</i>, <i>"Add a new line below the existing one."</i></para>
///
/// <para>🔴 <b>What this file proves:</b> (1) a REAL v71 book (seeded natures, a custom nature, a ledger default and a
/// posted TDS voucher) climbs to v72 with every nature row, every TDS line and every figure intact and no line
/// invented; (2) the migrated tables equal the fresh ones and the migration's declarations are CreateV1's byte for
/// byte; (3) the downgrade drops exactly the two tables and the file climbs back; (4) THE ARTEFACT: dated lines saved
/// by the production store are read back off a FRESH store handle, and two vouchers posted on that reloaded book either
/// side of the Applicable-from date deduct (and collect) at different rates, read back again off another fresh
/// handle.</para>
/// </summary>
public sealed class DatedRateLinesV72SchemaTests
{
    private static readonly DateOnly FyStart = new(2025, 4, 1);
    private const string Pan = "AAPFU0939F";

    private sealed record Seeded(Company Company, Guid CustomId, Guid JId, Guid VoucherId);

    private static Seeded Seed(string name)
    {
        var c = CompanyFactory.CreateSeeded(name, FyStart);
        new TdsTcsService(c).EnableTds(new TdsConfig { Tan = "MUMA12345B" });
        new TdsTcsService(c).EnableTcs(new TcsConfig { Tan = "MUMA12345B" });
        var custom = new NatureOfPayment(Guid.NewGuid(), "195X", "Custom v72", 1000, 2000, "95X", effectiveFrom: FyStart);
        c.Tds!.AddNatureOfPayment(custom);

        var j = c.FindNatureOfPaymentByCode("194J(b)")!;
        var vendor = new Apex.Ledger.Domain.Ledger(Guid.NewGuid(), "V72 Consultant",
            c.FindGroupByName("Sundry Creditors")!.Id, Money.Zero, false)
        {
            TdsApplicable = true, TdsNatureOfPaymentId = j.Id, DeducteeType = DeducteeType.Firm,
            PartyPan = Pan, DeductTdsInSameVoucher = true,
        };
        c.AddLedger(vendor);
        c.AddLedger(new Apex.Ledger.Domain.Ledger(Guid.NewGuid(), "V72 Fees",
            c.FindGroupByName("Indirect Expenses")!.Id, Money.Zero, true));
        var buyer = new Apex.Ledger.Domain.Ledger(Guid.NewGuid(), "V72 Buyer",
            c.FindGroupByName("Sundry Debtors")!.Id, Money.Zero, true) { PartyPan = Pan };
        c.AddLedger(buyer);
        c.AddLedger(new Apex.Ledger.Domain.Ledger(Guid.NewGuid(), "V72 Scrap Sales",
            c.FindGroupByName("Sales Accounts")!.Id, Money.Zero, false));
        var voucher = PostTds(c, new DateOnly(2025, 5, 10));
        return new Seeded(c, custom.Id, j.Id, voucher.Id);
    }

    private static Voucher PostTds(Company c, DateOnly on)
    {
        var vendor = c.FindLedgerByName("V72 Consultant")!;
        var fees = c.FindLedgerByName("V72 Fees")!;
        var nature = c.FindNatureOfPayment(vendor.TdsNatureOfPaymentId!.Value)!;
        var gross = Money.FromRupees(1_00_000m);
        var carve = new TdsService(c).BuildCarveOut(gross, gross, nature, vendor, on);
        return new LedgerService(c).Post(new Voucher(Guid.NewGuid(),
            c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Journal).Id, on,
            new[] { new EntryLine(fees.Id, gross, DrCr.Debit), carve.PartyLine, carve.TdsPayableLine! }));
    }

    private static Voucher PostTcs(Company c, DateOnly on)
    {
        var buyer = c.FindLedgerByName("V72 Buyer")!;
        var sales = c.FindLedgerByName("V72 Scrap Sales")!;
        var nature = c.FindNatureOfGoodsByCode("6CE")!;
        var value = Money.FromRupees(1_00_000m);
        var col = new TcsService(c).BuildCollection(value, Money.Zero, nature, buyer, on);
        return new LedgerService(c).Post(new Voucher(Guid.NewGuid(),
            c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Journal).Id, on,
            new[] { new EntryLine(buyer.Id, value + col.TcsAmount, DrCr.Debit), new EntryLine(sales.Id, value, DrCr.Credit),
                    col.TcsPayableLine! }));
    }

    /// <summary>
    /// 🔴 <b>THE MIGRATION TEST ON A REAL v71 BOOK.</b> Walked down to v71 (proved: marker 71, tables absent), then
    /// re-opened by the production store: it climbs to v72 with every nature row, id, the ledger default and the posted
    /// TDS line intact, NO rate line invented, and the reloaded voucher's deduction unchanged.
    /// <para><b>Mutation M9:</b> deleting the <c>if (version == 71)</c> rung in <c>SqliteCompanyStore</c> → the store
    /// throws "schema version 71 is not supported" (red).</para>
    /// </summary>
    [Fact]
    [Trait("Category", "RoundTrip")]
    public void A_real_v71_book_climbs_to_v72_with_every_nature_and_tds_line_intact_and_no_line_invented()
    {
        var path = TempDbFile.NewPath("apex-v72-real");
        try
        {
            var s = Seed("Legacy Dated Rates Co");
            using (var store = new SqliteCompanyStore(path)) store.Save(s.Company);
            const string natureRows =
                "SELECT id || '|' || section_code || '|' || rate_with_pan_bp || '|' || rate_without_pan_bp || '|' || "
                + "IFNULL(cumulative_threshold_micro, 'n') FROM nature_of_payment ORDER BY rowid;";
            const string goodsRows =
                "SELECT id || '|' || collection_code || '|' || rate_with_pan_bp FROM nature_of_goods ORDER BY rowid;";
            const string tdsRows = "SELECT nature_id || '|' || rate_bp || '|' || tds_amount_micro FROM tds_lines ORDER BY rowid;";
            var nopBefore = Rows(path, natureRows);
            var nogBefore = Rows(path, goodsRows);
            var tdsBefore = Rows(path, tdsRows);
            Assert.NotEmpty(tdsBefore);
            Assert.Equal(s.Company.NaturesOfPayment.Count, nopBefore.Count);

            using (var conn = Open(path)) { SchemaDowngrade.V76ToV75(conn); SchemaDowngrade.V75ToV74(conn); SchemaDowngrade.V74ToV73(conn); SchemaDowngrade.V73ToV72(conn); SchemaDowngrade.V72ToV71(conn); SqliteConnection.ClearPool(conn); }
            Assert.Equal(71L, ReadScalar(path, "SELECT version FROM schema_version LIMIT 1;"));
            foreach (var t in Schema.V72Tables) Assert.Equal(0L, TableCount(path, t));

            Company reloaded;
            using (var store = new SqliteCompanyStore(path)) reloaded = store.Load(s.Company.Id)!;

            Assert.Equal((long)Schema.CurrentVersion, ReadScalar(path, "SELECT version FROM schema_version LIMIT 1;"));   // re-baselined 72 -> current (v73, T2-188)
            foreach (var t in Schema.V72Tables)
            {
                Assert.Equal(1L, TableCount(path, t));
                Assert.Equal(0L, ReadScalar(path, $"SELECT COUNT(*) FROM {t};"));
            }
            Assert.Equal(nopBefore, Rows(path, natureRows));
            Assert.Equal(nogBefore, Rows(path, goodsRows));
            Assert.Equal(tdsBefore, Rows(path, tdsRows));

            Assert.Equal(s.Company.NaturesOfPayment.Select(n => n.Id), reloaded.NaturesOfPayment.Select(n => n.Id));
            Assert.All(reloaded.NaturesOfPayment, n => Assert.Empty(n.RateHistory));
            Assert.All(reloaded.NaturesOfGoods, n => Assert.Empty(n.RateHistory));
            Assert.NotNull(reloaded.FindNatureOfPayment(s.CustomId));
            Assert.Equal(s.JId, reloaded.FindLedgerByName("V72 Consultant")!.TdsNatureOfPaymentId);
            var line = reloaded.FindVoucher(s.VoucherId)!.Lines.Select(l => l.Tds).OfType<TdsLineTax>().Single();
            Assert.Equal(Money.FromRupees(10_000m), line.TdsAmount);
        }
        finally { TempDbFile.Delete(path); }
    }

    /// <summary>The migrated tables equal the fresh ones column for column (and their indexes), and the migration's
    /// declarations are, byte for byte, the ones CreateV1 carries.</summary>
    [Fact]
    [Trait("Category", "RoundTrip")]
    public void Migration_v71_to_v72_matches_CreateV1()
    {
        var migratedPath = TempDbFile.NewPath("apex-v72-migrated");
        var freshPath = TempDbFile.NewPath("apex-v72-fresh");
        try
        {
            using (var store = new SqliteCompanyStore(freshPath)) store.Save(Seed("Fresh Dated Co").Company);
            using (var store = new SqliteCompanyStore(migratedPath)) store.Save(Seed("Migrated Dated Co").Company);
            using (var conn = Open(migratedPath)) { SchemaDowngrade.V76ToV75(conn); SchemaDowngrade.V75ToV74(conn); SchemaDowngrade.V74ToV73(conn); SchemaDowngrade.V73ToV72(conn); SchemaDowngrade.V72ToV71(conn); SqliteConnection.ClearPool(conn); }
            using (new SqliteCompanyStore(migratedPath)) { }

            foreach (var t in Schema.V72Tables)
            {
                Assert.Equal(TableInfo(freshPath, t), TableInfo(migratedPath, t));
                Assert.NotEmpty(TableInfo(freshPath, t));
            }
            foreach (var ix in Schema.V72Indexes)
            {
                var sql = $"SELECT sql FROM sqlite_master WHERE type = 'index' AND name = '{ix}';";
                Assert.Single(Rows(freshPath, sql));
                Assert.Equal(Rows(freshPath, sql), Rows(migratedPath, sql));
            }

            // Every statement the rung runs appears verbatim in CreateV1 (the two copies cannot drift).
            var create = Schema.CreateV1.Replace("\r\n", "\n");
            var body = Schema.MigrateV71ToV72.Replace("\r\n", "\n");
            var ddl = body[body.IndexOf("CREATE TABLE nature_of_payment_rate_lines", StringComparison.Ordinal)..];
            Assert.Contains(ddl.TrimEnd(), create, StringComparison.Ordinal);
            Assert.DoesNotContain("INSERT", body, StringComparison.Ordinal);
            Assert.DoesNotContain("UPDATE", body, StringComparison.Ordinal);
            Assert.Equal(76, Schema.CurrentVersion);   // re-baselined 75 -> 76 (T2-212 (5), wave 19: the annual-computation mark)
        }
        finally
        {
            TempDbFile.Delete(migratedPath);
            TempDbFile.Delete(freshPath);
        }
    }

    /// <summary>
    /// The downgrade drops exactly the two tables (and their indexes), stamps 71, leaves no foreign-key violation, and
    /// the file climbs back and saves again. What a downgrade means: the dated lines are lost, the natures are not.
    /// <para><b>Mutation M10:</b> removing the <c>DROP TABLE</c> loop in <c>SchemaDowngrade.V72ToV71</c> → the tables
    /// survive the downgrade (red).</para>
    /// </summary>
    [Fact]
    [Trait("Category", "RoundTrip")]
    public void The_v72_downgrade_drops_the_two_tables_and_the_book_climbs_back()
    {
        var path = TempDbFile.NewPath("apex-v72-down");
        try
        {
            var s = Seed("Down Dated Co");
            var j = s.Company.FindNatureOfPayment(s.JId)!;
            s.Company.Tds!.ReplaceNatureOfPayment(j.WithRateLine(new NatureOfPaymentRateLine(new DateOnly(2025, 10, 1), 200, 2000)));
            using (var store = new SqliteCompanyStore(path)) store.Save(s.Company);
            Assert.Equal(1L, ReadScalar(path, "SELECT COUNT(*) FROM nature_of_payment_rate_lines;"));
            var natures = ReadScalar(path, "SELECT COUNT(*) FROM nature_of_payment;");

            using (var conn = Open(path)) { SchemaDowngrade.V76ToV75(conn); SchemaDowngrade.V75ToV74(conn); SchemaDowngrade.V74ToV73(conn); SchemaDowngrade.V73ToV72(conn); SchemaDowngrade.V72ToV71(conn); SqliteConnection.ClearPool(conn); }
            Assert.Equal(71L, ReadScalar(path, "SELECT version FROM schema_version LIMIT 1;"));
            foreach (var t in Schema.V72Tables) Assert.Equal(0L, TableCount(path, t));
            foreach (var ix in Schema.V72Indexes)
                Assert.Equal(0L, ReadScalar(path, $"SELECT COUNT(*) FROM sqlite_master WHERE type = 'index' AND name = '{ix}';"));
            Assert.Equal(natures, ReadScalar(path, "SELECT COUNT(*) FROM nature_of_payment;"));
            Assert.Equal(0, ForeignKeyViolationCount(path));

            Company reloaded;
            using (var store = new SqliteCompanyStore(path)) reloaded = store.Load(s.Company.Id)!;
            Assert.Empty(reloaded.FindNatureOfPayment(s.JId)!.RateHistory);
            using (var store = new SqliteCompanyStore(path)) store.Save(reloaded);
            Assert.Equal(0, ForeignKeyViolationCount(path));
        }
        finally { TempDbFile.Delete(path); }
    }

    /// <summary>
    /// 🔴 <b>THE ARTEFACT.</b> A dated TDS line (194J(b): 2% from 01-Oct-2025) and a dated TCS line (6CE: 2% from
    /// 01-Apr-2026) are saved by the production store; the raw rows are in the two tables; a FRESH store handle reads
    /// both back; vouchers posted ON THE RELOADED BOOK either side of each date are saved, and a THIRD fresh handle reads
    /// back their stamped TDS/TCS: ₹10,000 vs ₹2,000 and ₹1,000 vs ₹2,000.
    /// <para><b>Mutations:</b> M11 binding <c>$from</c> to a fixed date in the NOP line writer → the raw-row assertion
    /// reddens; M12 replacing <c>ReadNatureOfPaymentRateLines(companyId)</c> in <c>ReadNaturesOfPayment</c> with an empty
    /// map → the reloaded book has no line (red); M13 the same for <c>ReadNatureOfGoodsRateLines</c> in
    /// <c>ReadNaturesOfGoods</c> → the reloaded 6CE has no line (red). M11 binds the FIRST <c>$from</c> (the NOP
    /// writer's) to 2025-04-02.</para>
    /// </summary>
    [Fact]
    [Trait("Category", "RoundTrip")]
    public void Dated_lines_are_read_back_off_a_fresh_store_and_drive_vouchers_either_side_of_the_date()
    {
        var path = TempDbFile.NewPath("apex-v72-artefact");
        try
        {
            var s = Seed("Artefact Dated Co");
            var j = s.Company.FindNatureOfPayment(s.JId)!;
            s.Company.Tds!.ReplaceNatureOfPayment(j.WithRateLine(new NatureOfPaymentRateLine(
                new DateOnly(2025, 10, 1), 200, 2000, j.SingleTransactionThreshold, j.CumulativeThreshold)));
            var scrap = s.Company.FindNatureOfGoodsByCode("6CE")!;
            s.Company.Tcs!.ReplaceNatureOfGoods(scrap.WithRateLine(new NatureOfGoodsRateLine(new DateOnly(2026, 4, 1), 200, 500)));
            using (var store = new SqliteCompanyStore(path)) store.Save(s.Company);

            Assert.Equal(new List<string> { $"{s.JId:D}|2025-10-01|200|2000" }, Rows(path,
                "SELECT nature_id || '|' || applicable_from || '|' || rate_with_pan_bp || '|' || rate_without_pan_bp "
                + "FROM nature_of_payment_rate_lines;"));
            Assert.Equal(new List<string> { $"{scrap.Id:D}|2026-04-01|200|500" }, Rows(path,
                "SELECT nature_id || '|' || applicable_from || '|' || rate_with_pan_bp || '|' || rate_without_pan_bp "
                + "FROM nature_of_goods_rate_lines;"));

            Company reloaded;
            using (var store = new SqliteCompanyStore(path)) reloaded = store.Load(s.Company.Id)!;
            var rj = reloaded.FindNatureOfPayment(s.JId)!;
            Assert.Equal(new DateOnly(2025, 10, 1), Assert.Single(rj.RateHistory).ApplicableFrom);
            Assert.Equal(j.CumulativeThreshold, rj.RateHistory[0].CumulativeThreshold);

            var sep = PostTds(reloaded, new DateOnly(2025, 9, 30)).Id;
            var oct = PostTds(reloaded, new DateOnly(2025, 10, 1)).Id;
            var mar = PostTcs(reloaded, new DateOnly(2026, 3, 31)).Id;
            var apr = PostTcs(reloaded, new DateOnly(2026, 4, 1)).Id;
            using (var store = new SqliteCompanyStore(path)) store.Save(reloaded);

            Company again;
            using (var store = new SqliteCompanyStore(path)) again = store.Load(s.Company.Id)!;
            TdsLineTax Tds(Guid id) => again.FindVoucher(id)!.Lines.Select(l => l.Tds).OfType<TdsLineTax>().Single();
            TcsLineTax Tcs(Guid id) => again.FindVoucher(id)!.Lines.Select(l => l.Tcs).OfType<TcsLineTax>().Single();
            Assert.Equal(Money.FromRupees(10_000m), Tds(sep).TdsAmount);
            Assert.Equal(Money.FromRupees(2_000m), Tds(oct).TdsAmount);
            Assert.Equal(Money.FromRupees(1_000m), Tcs(mar).TcsAmount);
            Assert.Equal(Money.FromRupees(2_000m), Tcs(apr).TcsAmount);
            Assert.Single(again.FindNatureOfGoodsByCode("6CE")!.RateHistory);
        }
        finally { TempDbFile.Delete(path); }
    }

    // ================================================================= helpers

    private static SqliteConnection Open(string path)
    {
        var conn = new SqliteConnection(
            new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadWrite }.ToString());
        conn.Open();
        return conn;
    }

    private static long ReadScalar(string path, string sql)
    {
        using var conn = Open(path);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        var value = Convert.ToInt64(cmd.ExecuteScalar());
        SqliteConnection.ClearPool(conn);
        return value;
    }

    private static long TableCount(string path, string table) =>
        ReadScalar(path, $"SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = '{table}';");

    private static List<string> Rows(string path, string sql)
    {
        using var conn = Open(path);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        var rows = new List<string>();
        using (var r = cmd.ExecuteReader()) while (r.Read()) rows.Add(r.IsDBNull(0) ? "<null>" : Convert.ToString(r.GetValue(0))!);
        SqliteConnection.ClearPool(conn);
        return rows;
    }

    private static List<string> TableInfo(string path, string table)
    {
        using var conn = Open(path);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"PRAGMA table_info(\"{table}\");";
        var rows = new List<string>();
        using (var r = cmd.ExecuteReader())
            while (r.Read())
                rows.Add(string.Join('|',
                    r.GetString(1), r.GetString(2), r.GetInt32(3),
                    r.IsDBNull(4) ? "<null>" : r.GetString(4), r.GetInt32(5)));
        SqliteConnection.ClearPool(conn);
        return rows;
    }

    private static int ForeignKeyViolationCount(string path)
    {
        using var conn = Open(path);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA foreign_key_check;";
        var n = 0;
        using (var r = cmd.ExecuteReader()) while (r.Read()) n++;
        SqliteConnection.ClearPool(conn);
        return n;
    }
}
