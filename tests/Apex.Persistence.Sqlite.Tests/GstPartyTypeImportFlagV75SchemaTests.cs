using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Services;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Apex.Persistence.Sqlite.Tests;

/// <summary>
/// Schema v74 → v75 (T2-212, wave 18 track nd): <c>ledgers.party_gst_party_type</c> (a party's SEZ / deemed-export type)
/// and <c>vouchers.import_of_goods</c> (a purchase recording an import of goods).
/// <para>What this file proves: a REAL v74 book climbs with every ledger and voucher row intact and both columns 0 (no
/// party is made an SEZ, no purchase an import); the migrated tables equal the fresh ones; the downgrade removes exactly
/// the two columns and the book climbs back; and both values are read back off a FRESH store handle.</para>
/// </summary>
public sealed class GstPartyTypeImportFlagV75SchemaTests
{
    private static readonly DateOnly FyStart = new(2025, 4, 1);

    private sealed record Seeded(Company Company, Guid SezId, Guid DeemedId, Guid PlainId, Guid ImportId, Guid OtherPurchaseId);

    /// <summary>Three GST parties (SEZ, deemed export, ordinary) and two purchases, one flagged as an import of goods.</summary>
    private static Seeded Seed(string name, bool typed)
    {
        var c = CompanyFactory.CreateSeeded(name, FyStart);
        new GstService(c).EnableGst(new GstConfig
        {
            HomeStateCode = "27", Gstin = GstinFor("27", "AAPFU0939F"), RegistrationType = GstRegistrationType.Regular,
            ApplicableFrom = FyStart, Periodicity = GstReturnPeriodicity.Monthly,
        });
        Apex.Ledger.Domain.Ledger L(string n, string g, bool debit, GstPartyType? type = null)
        {
            var l = new Apex.Ledger.Domain.Ledger(Guid.NewGuid(), n, c.FindGroupByName(g)!.Id, Money.Zero, debit);
            if (type is { } t)
                l.PartyGst = new PartyGstDetails
                {
                    RegistrationType = GstRegistrationType.Regular, Gstin = GstinFor("27", n.Length > 8 ? "AAACR5055K" : "AAACC1206D"),
                    StateCode = "27", PartyType = typed ? t : GstPartyType.NotApplicable,
                };
            c.AddLedger(l);
            return l;
        }
        var sez = L("Sez Unit One", "Sundry Debtors", true, GstPartyType.Sez);
        var deemed = L("Deemed Co", "Sundry Debtors", true, GstPartyType.DeemedExport);
        var plain = L("Plain Buyer Ltd", "Sundry Debtors", true, GstPartyType.NotApplicable);
        var supplier = L("Overseas Supplier", "Sundry Creditors", false);
        var purchases = L("Purchases", "Purchase Accounts", true);
        var ledgers = new LedgerService(c);
        var type = c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Purchase).Id;
        Voucher P(decimal amount, bool import)
        {
            var v = new Voucher(Guid.NewGuid(), type, new DateOnly(2025, 6, 6), new[]
            {
                new EntryLine(purchases.Id, new Money(amount), DrCr.Debit), new EntryLine(supplier.Id, new Money(amount), DrCr.Credit),
            }, partyId: supplier.Id);
            v.IsImportOfGoods = typed && import;
            return ledgers.Post(v);
        }
        var imported = P(1_234.57m, true);
        var other = P(765.43m, false);
        return new Seeded(c, sez.Id, deemed.Id, plain.Id, imported.Id, other.Id);
    }

    private static string GstinFor(string stateCode, string pan)
    {
        var body = stateCode + pan + "1Z";
        return body + Gstin.ComputeCheckDigit(body + "0");
    }

    private const string LedgerRows =
        "SELECT id || '|' || name || '|' || group_id || '|' || IFNULL(party_gst_reg_type, 'n') || '|' || "
        + "IFNULL(party_gstin, 'n') || '|' || IFNULL(party_gst_state, 'n') FROM ledgers ORDER BY rowid;";

    private const string VoucherRows =
        "SELECT id || '|' || type_id || '|' || number || '|' || date || '|' || IFNULL(party_id, 'n') || '|' || "
        + "is_accounting_invoice FROM vouchers ORDER BY rowid;";

    /// <summary>🔴 <b>A REAL v74 BOOK CLIMBS.</b> Every ledger and voucher row survives the climb unchanged, and both new
    /// columns are 0 everywhere: no party becomes an SEZ and no purchase an import because of the migration.</summary>
    [Fact]
    [Trait("Category", "RoundTrip")]
    public void A_real_v74_book_climbs_to_v75_with_every_row_intact_and_nothing_typed()
    {
        var path = TempDbFile.NewPath("apex-v75-real");
        try
        {
            var s = Seed("Legacy Party Type Co", typed: false);
            using (var store = new SqliteCompanyStore(path)) store.Save(s.Company);
            using (var conn = Open(path)) { SchemaDowngrade.V76ToV75(conn); SchemaDowngrade.V75ToV74(conn); SqliteConnection.ClearPool(conn); }
            Assert.Equal(74L, ReadScalar(path, "SELECT version FROM schema_version LIMIT 1;"));
            Assert.DoesNotContain("party_gst_party_type", ColumnNames(path, "ledgers"));
            Assert.DoesNotContain("import_of_goods", ColumnNames(path, "vouchers"));
            var ledgersBefore = Rows(path, LedgerRows);
            var vouchersBefore = Rows(path, VoucherRows);
            Assert.True(ledgersBefore.Count > 5);
            Assert.Equal(2, vouchersBefore.Count);

            Company reloaded;
            using (var store = new SqliteCompanyStore(path)) reloaded = store.Load(s.Company.Id)!;

            Assert.Equal((long)Schema.CurrentVersion, ReadScalar(path, "SELECT version FROM schema_version LIMIT 1;"));
            Assert.Equal(ledgersBefore, Rows(path, LedgerRows));
            Assert.Equal(vouchersBefore, Rows(path, VoucherRows));
            Assert.Equal(0L, ReadScalar(path, "SELECT COUNT(*) FROM ledgers WHERE party_gst_party_type <> 0;"));
            Assert.Equal(0L, ReadScalar(path, "SELECT COUNT(*) FROM vouchers WHERE import_of_goods <> 0;"));
            Assert.Equal(GstPartyType.NotApplicable, reloaded.FindLedger(s.SezId)!.PartyGst!.PartyType);
            Assert.False(reloaded.FindVoucher(s.ImportId)!.IsImportOfGoods);
            Assert.Equal(0, ForeignKeyViolationCount(path));
        }
        finally { TempDbFile.Delete(path); }
    }

    /// <summary>The migrated tables equal the fresh ones, and each migration step declares its column exactly as
    /// <see cref="Schema.CreateV1"/> does.</summary>
    [Fact]
    [Trait("Category", "RoundTrip")]
    public void Migration_v74_to_v75_matches_CreateV1()
    {
        var migratedPath = TempDbFile.NewPath("apex-v75-migrated");
        var freshPath = TempDbFile.NewPath("apex-v75-fresh");
        try
        {
            using (var store = new SqliteCompanyStore(freshPath)) store.Save(Seed("Fresh Party Type Co", true).Company);
            using (var store = new SqliteCompanyStore(migratedPath)) store.Save(Seed("Migrated Party Type Co", true).Company);
            using (var conn = Open(migratedPath)) { SchemaDowngrade.V76ToV75(conn); SchemaDowngrade.V75ToV74(conn); SqliteConnection.ClearPool(conn); }
            using (new SqliteCompanyStore(migratedPath)) { }

            foreach (var table in new[] { "ledgers", "vouchers" })
            {
                Assert.Equal(TableInfo(freshPath, table), TableInfo(migratedPath, table));
                var ix = "SELECT name || '|' || IFNULL(sql, '') FROM sqlite_master WHERE type = 'index' "
                         + $"AND tbl_name = '{table}' ORDER BY name;";
                Assert.Equal(Rows(freshPath, ix), Rows(migratedPath, ix));
            }

            var create = Schema.CreateV1.Replace("\r\n", "\n");
            foreach (var (table, sql) in Schema.MigrateV74ToV75Steps)
            {
                Assert.StartsWith($"ALTER TABLE {table} ADD COLUMN ", sql, StringComparison.Ordinal);
                var decl = sql[(sql.IndexOf("ADD COLUMN ", StringComparison.Ordinal) + "ADD COLUMN ".Length)..].TrimEnd(';');
                Assert.Contains(create.Split('\n'), l => l.Trim().TrimEnd(',') == decl);
            }
            Assert.Equal(new[] { "party_gst_party_type" }, Schema.V75LedgerColumns);
            Assert.Equal(new[] { "import_of_goods" }, Schema.V75VoucherColumns);
            Assert.DoesNotContain("UPDATE", Schema.MigrateV74ToV75, StringComparison.Ordinal);
            Assert.Equal(76, Schema.CurrentVersion);   // re-baselined 75 -> 76 (T2-212 (5), wave 19: the annual-computation mark)
        }
        finally
        {
            TempDbFile.Delete(migratedPath);
            TempDbFile.Delete(freshPath);
        }
    }

    /// <summary>The downgrade removes exactly the two columns, keeps every row, and leaves no foreign-key violation; the
    /// book climbs back and saves again.</summary>
    [Fact]
    [Trait("Category", "RoundTrip")]
    public void The_v75_downgrade_removes_the_two_columns_and_the_book_climbs_back()
    {
        var path = TempDbFile.NewPath("apex-v75-down");
        try
        {
            var s = Seed("Down Party Type Co", typed: true);
            using (var store = new SqliteCompanyStore(path)) store.Save(s.Company);
            var ledgersBefore = Rows(path, LedgerRows);
            var vouchersBefore = Rows(path, VoucherRows);
            var ledgerColumns = ColumnNames(path, "ledgers");
            var voucherColumns = ColumnNames(path, "vouchers");

            using (var conn = Open(path)) { SchemaDowngrade.V76ToV75(conn); SchemaDowngrade.V75ToV74(conn); SqliteConnection.ClearPool(conn); }
            Assert.Equal(ledgerColumns.Except(Schema.V75LedgerColumns), ColumnNames(path, "ledgers"));
            // v76 (T2-212 (5)) climbs down first, so its column goes too.
            Assert.Equal(voucherColumns.Except(Schema.V76VoucherColumns).Except(Schema.V75VoucherColumns), ColumnNames(path, "vouchers"));
            Assert.Equal(ledgersBefore, Rows(path, LedgerRows));
            Assert.Equal(vouchersBefore, Rows(path, VoucherRows));
            Assert.Equal(0, ForeignKeyViolationCount(path));

            Company reloaded;
            using (var store = new SqliteCompanyStore(path)) reloaded = store.Load(s.Company.Id)!;
            using (var store = new SqliteCompanyStore(path)) store.Save(reloaded);
            Assert.Equal(0, ForeignKeyViolationCount(path));
            Assert.Equal(GstPartyType.NotApplicable, reloaded.FindLedger(s.SezId)!.PartyGst!.PartyType);   // what is lost
        }
        finally { TempDbFile.Delete(path); }
    }

    /// <summary>🔴 <b>THE ARTEFACT.</b> The party type and the import flag are on the raw rows and come back off a FRESH
    /// store handle; the ordinary party and the other purchase stay untyped.</summary>
    [Fact]
    [Trait("Category", "RoundTrip")]
    public void The_party_type_and_import_flag_are_read_back_off_a_fresh_store()
    {
        var path = TempDbFile.NewPath("apex-v75-artefact");
        try
        {
            var s = Seed("Artefact Party Type Co", typed: true);
            using (var store = new SqliteCompanyStore(path)) store.Save(s.Company);
            Assert.Equal(new[] { "Deemed Co|2", "Plain Buyer Ltd|0", "Sez Unit One|1" }, Rows(path,
                "SELECT name || '|' || party_gst_party_type FROM ledgers WHERE party_gstin IS NOT NULL ORDER BY name;"));
            Assert.Equal(1L, ReadScalar(path, "SELECT COUNT(*) FROM vouchers WHERE import_of_goods = 1;"));

            Company reloaded;
            using (var store = new SqliteCompanyStore(path)) reloaded = store.Load(s.Company.Id)!;
            Assert.Equal(GstPartyType.Sez, reloaded.FindLedger(s.SezId)!.PartyGst!.PartyType);
            Assert.Equal(GstPartyType.DeemedExport, reloaded.FindLedger(s.DeemedId)!.PartyGst!.PartyType);
            Assert.Equal(GstPartyType.NotApplicable, reloaded.FindLedger(s.PlainId)!.PartyGst!.PartyType);
            Assert.True(reloaded.FindVoucher(s.ImportId)!.IsImportOfGoods);
            Assert.False(reloaded.FindVoucher(s.OtherPurchaseId)!.IsImportOfGoods);
        }
        finally { TempDbFile.Delete(path); }
    }

    /// <summary>A party whose only GST fact is its type keeps its GST block across a fresh store (the block's presence
    /// rule reads the type too).</summary>
    [Fact]
    [Trait("Category", "RoundTrip")]
    public void A_party_typed_SEZ_with_no_other_GST_detail_keeps_its_type()
    {
        var path = TempDbFile.NewPath("apex-v75-bare");
        try
        {
            var c = CompanyFactory.CreateSeeded("Bare Sez Co", FyStart);
            var l = new Apex.Ledger.Domain.Ledger(Guid.NewGuid(), "Bare Sez", c.FindGroupByName("Sundry Debtors")!.Id, Money.Zero, true)
            {
                PartyGst = new PartyGstDetails { PartyType = GstPartyType.Sez },
            };
            c.AddLedger(l);
            using (var store = new SqliteCompanyStore(path)) store.Save(c);
            Company reloaded;
            using (var store = new SqliteCompanyStore(path)) reloaded = store.Load(c.Id)!;
            Assert.Equal(GstPartyType.Sez, reloaded.FindLedger(l.Id)!.PartyGst?.PartyType);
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

    private static List<string> ColumnNames(string path, string table) =>
        TableInfo(path, table).Select(r => r.Split('|')[0]).ToList();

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
