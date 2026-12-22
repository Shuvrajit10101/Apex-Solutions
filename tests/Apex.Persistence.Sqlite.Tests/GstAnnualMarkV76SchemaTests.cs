using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Services;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Apex.Persistence.Sqlite.Tests;

/// <summary>
/// Schema v75 → v76 (T2-212 (5), wave 19 track pd): <c>vouchers.gst_annual_override</c>, the GST Annual Computation mark a
/// voucher carries when it is accepted as valid (1) or ignored with conflicts (2) by hand — the stored flag behind the
/// vendor's two Ctrl+J lists.
/// <para>What this file proves: a REAL v75 book climbs with every voucher row intact and the column 0 everywhere; the
/// migrated table equals the fresh one and the step declares its column exactly as <see cref="Schema.CreateV1"/> does; the
/// downgrade removes exactly the column, keeps every row, and the book climbs back; and both marks are read back off a
/// FRESH store handle from the raw rows.</para>
/// </summary>
public sealed class GstAnnualMarkV76SchemaTests
{
    private static readonly DateOnly FyStart = new(2025, 4, 1);

    private sealed record Seeded(Company Company, Guid AcceptedId, Guid IgnoredId, Guid PlainId);

    /// <summary>Three odd-paisa journals; with <paramref name="marked"/> the first is accepted as valid and the second
    /// ignored with conflicts.</summary>
    private static Seeded Seed(string name, bool marked)
    {
        var c = CompanyFactory.CreateSeeded(name, FyStart);
        Apex.Ledger.Domain.Ledger L(string n, string g, bool debit)
        {
            var l = new Apex.Ledger.Domain.Ledger(Guid.NewGuid(), n, c.FindGroupByName(g)!.Id, Money.Zero, debit);
            c.AddLedger(l);
            return l;
        }
        var rent = L("Rent", "Indirect Expenses", true);
        var owner = L("Owner Account", "Capital Account", false);
        var ledgers = new LedgerService(c);
        var type = c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Journal).Id;
        Voucher J(decimal amount, GstAnnualOverride mark)
        {
            var v = ledgers.Post(new Voucher(Guid.NewGuid(), type, new DateOnly(2025, 7, 7), new[]
            {
                new EntryLine(rent.Id, new Money(amount), DrCr.Debit), new EntryLine(owner.Id, new Money(amount), DrCr.Credit),
            }));
            if (marked) v.GstAnnualOverride = mark;
            return v;
        }
        var accepted = J(1_234.57m, GstAnnualOverride.AcceptedAsValid);
        var ignored = J(765.43m, GstAnnualOverride.Ignored);
        var plain = J(10.01m, GstAnnualOverride.None);
        return new Seeded(c, accepted.Id, ignored.Id, plain.Id);
    }

    private const string VoucherRows =
        "SELECT id || '|' || type_id || '|' || number || '|' || date || '|' || IFNULL(narration, 'n') || '|' || "
        + "import_of_goods FROM vouchers ORDER BY rowid;";

    /// <summary>🔴 <b>A REAL v75 BOOK CLIMBS.</b> Every voucher row survives unchanged and the new column is 0 everywhere:
    /// no voucher is accepted or excluded because of the migration.</summary>
    [Fact]
    [Trait("Category", "RoundTrip")]
    public void A_real_v75_book_climbs_to_v76_with_every_row_intact_and_nothing_marked()
    {
        var path = TempDbFile.NewPath("apex-v76-real");
        try
        {
            var s = Seed("Legacy Mark Co", marked: false);
            using (var store = new SqliteCompanyStore(path)) store.Save(s.Company);
            using (var conn = Open(path)) { SchemaDowngrade.V76ToV75(conn); SqliteConnection.ClearPool(conn); }
            Assert.Equal(75L, ReadScalar(path, "SELECT version FROM schema_version LIMIT 1;"));
            Assert.DoesNotContain("gst_annual_override", ColumnNames(path, "vouchers"));
            var vouchersBefore = Rows(path, VoucherRows);
            Assert.Equal(3, vouchersBefore.Count);

            Company reloaded;
            using (var store = new SqliteCompanyStore(path)) reloaded = store.Load(s.Company.Id)!;

            Assert.Equal(76L, ReadScalar(path, "SELECT version FROM schema_version LIMIT 1;"));
            Assert.Equal(vouchersBefore, Rows(path, VoucherRows));
            Assert.Equal(0L, ReadScalar(path, "SELECT COUNT(*) FROM vouchers WHERE gst_annual_override <> 0;"));
            Assert.All(new[] { s.AcceptedId, s.IgnoredId, s.PlainId },
                id => Assert.Equal(GstAnnualOverride.None, reloaded.FindVoucher(id)!.GstAnnualOverride));
            Assert.Equal(0, ForeignKeyViolationCount(path));
        }
        finally { TempDbFile.Delete(path); }
    }

    /// <summary>The migrated table equals the fresh one, and the migration step declares its column exactly as
    /// <see cref="Schema.CreateV1"/> does.</summary>
    [Fact]
    [Trait("Category", "RoundTrip")]
    public void Migration_v75_to_v76_matches_CreateV1()
    {
        var migratedPath = TempDbFile.NewPath("apex-v76-migrated");
        var freshPath = TempDbFile.NewPath("apex-v76-fresh");
        try
        {
            using (var store = new SqliteCompanyStore(freshPath)) store.Save(Seed("Fresh Mark Co", true).Company);
            using (var store = new SqliteCompanyStore(migratedPath)) store.Save(Seed("Migrated Mark Co", true).Company);
            using (var conn = Open(migratedPath)) { SchemaDowngrade.V76ToV75(conn); SqliteConnection.ClearPool(conn); }
            using (new SqliteCompanyStore(migratedPath)) { }

            Assert.Equal(TableInfo(freshPath, "vouchers"), TableInfo(migratedPath, "vouchers"));
            var create = Schema.CreateV1.Replace("\r\n", "\n");
            foreach (var (table, sql) in Schema.MigrateV75ToV76Steps)
            {
                Assert.Equal("vouchers", table);
                Assert.StartsWith($"ALTER TABLE {table} ADD COLUMN ", sql, StringComparison.Ordinal);
                var decl = sql[(sql.IndexOf("ADD COLUMN ", StringComparison.Ordinal) + "ADD COLUMN ".Length)..].TrimEnd(';');
                Assert.Contains(create.Split('\n'), l => l.Trim().TrimEnd(',') == decl);
            }
            Assert.Equal(new[] { "gst_annual_override" }, Schema.V76VoucherColumns);
            Assert.DoesNotContain("UPDATE", Schema.MigrateV75ToV76, StringComparison.Ordinal);
            Assert.Equal(76, Schema.CurrentVersion);
        }
        finally
        {
            TempDbFile.Delete(migratedPath);
            TempDbFile.Delete(freshPath);
        }
    }

    /// <summary>The downgrade removes exactly the column, keeps every row, and leaves no foreign-key violation; the book
    /// climbs back and saves again. What is lost is the mark.</summary>
    [Fact]
    [Trait("Category", "RoundTrip")]
    public void The_v76_downgrade_removes_the_column_and_the_book_climbs_back()
    {
        var path = TempDbFile.NewPath("apex-v76-down");
        try
        {
            var s = Seed("Down Mark Co", marked: true);
            using (var store = new SqliteCompanyStore(path)) store.Save(s.Company);
            var vouchersBefore = Rows(path, VoucherRows);
            var voucherColumns = ColumnNames(path, "vouchers");

            using (var conn = Open(path)) { SchemaDowngrade.V76ToV75(conn); SqliteConnection.ClearPool(conn); }
            Assert.Equal(75L, ReadScalar(path, "SELECT version FROM schema_version LIMIT 1;"));
            Assert.Equal(voucherColumns.Except(Schema.V76VoucherColumns), ColumnNames(path, "vouchers"));
            Assert.Equal(vouchersBefore, Rows(path, VoucherRows));
            Assert.Equal(0, ForeignKeyViolationCount(path));

            Company reloaded;
            using (var store = new SqliteCompanyStore(path)) reloaded = store.Load(s.Company.Id)!;
            using (var store = new SqliteCompanyStore(path)) store.Save(reloaded);
            Assert.Equal(0, ForeignKeyViolationCount(path));
            Assert.Equal(GstAnnualOverride.None, reloaded.FindVoucher(s.AcceptedId)!.GstAnnualOverride);   // what is lost
        }
        finally { TempDbFile.Delete(path); }
    }

    /// <summary>🔴 <b>THE ARTEFACT.</b> Both marks are on the raw rows and come back off a FRESH store handle; the unmarked
    /// voucher stays 0.</summary>
    [Fact]
    [Trait("Category", "RoundTrip")]
    public void Both_marks_are_read_back_off_a_fresh_store()
    {
        var path = TempDbFile.NewPath("apex-v76-artefact");
        try
        {
            var s = Seed("Artefact Mark Co", marked: true);
            using (var store = new SqliteCompanyStore(path)) store.Save(s.Company);
            Assert.Equal(new[] { "1234.57|1", "765.43|2", "10.01|0" }, Rows(path,
                "SELECT printf('%.2f', l.amount_paisa / 100.0) || '|' || v.gst_annual_override FROM vouchers v "
                + "JOIN entry_lines l ON l.voucher_id = v.id AND l.line_order = 0 ORDER BY v.rowid;"));

            Company reloaded;
            using (var store = new SqliteCompanyStore(path)) reloaded = store.Load(s.Company.Id)!;
            Assert.Equal(GstAnnualOverride.AcceptedAsValid, reloaded.FindVoucher(s.AcceptedId)!.GstAnnualOverride);
            Assert.Equal(GstAnnualOverride.Ignored, reloaded.FindVoucher(s.IgnoredId)!.GstAnnualOverride);
            Assert.Equal(GstAnnualOverride.None, reloaded.FindVoucher(s.PlainId)!.GstAnnualOverride);
        }
        finally { TempDbFile.Delete(path); }
    }

    /// <summary>An alteration through <see cref="LedgerService.Replace(Guid, Voucher, out IReadOnlyList{VoucherAlterationWarning})"/>
    /// keeps the mark (the vendor's "open these vouchers, fix the errors"), read back off a fresh store.</summary>
    [Fact]
    [Trait("Category", "RoundTrip")]
    public void An_alteration_keeps_the_mark_across_a_fresh_store()
    {
        var path = TempDbFile.NewPath("apex-v76-alter");
        try
        {
            var s = Seed("Alter Mark Co", marked: true);
            var old = s.Company.FindVoucher(s.IgnoredId)!;
            var rebuilt = new Voucher(old.Id, old.TypeId, old.Date, new[]
            {
                new EntryLine(old.Lines[0].LedgerId, new Money(765.44m), DrCr.Debit),
                new EntryLine(old.Lines[1].LedgerId, new Money(765.44m), DrCr.Credit),
            }, narration: "fixed");
            Assert.Equal(GstAnnualOverride.None, rebuilt.GstAnnualOverride);
            new LedgerService(s.Company).Replace(old.Id, rebuilt, out _);
            using (var store = new SqliteCompanyStore(path)) store.Save(s.Company);

            Company reloaded;
            using (var store = new SqliteCompanyStore(path)) reloaded = store.Load(s.Company.Id)!;
            var v = reloaded.FindVoucher(s.IgnoredId)!;
            Assert.Equal("fixed", v.Narration);
            Assert.Equal(GstAnnualOverride.Ignored, v.GstAnnualOverride);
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
