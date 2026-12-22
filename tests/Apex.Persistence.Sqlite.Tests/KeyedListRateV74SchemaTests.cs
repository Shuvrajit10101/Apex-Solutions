using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Services;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Apex.Persistence.Sqlite.Tests;

/// <summary>
/// Schema v73 → v74 (T2-11, wave 17 track ma): <c>voucher_inventory_lines.list_rate_paisa</c> and
/// <c>discount_percent_millis</c>, the terms the operator keyed behind a discounted rate.
/// <para>What this file proves: a REAL v73 book climbs with every row intact and both columns NULL (a list rate is never
/// invented); the migrated table equals the fresh one; the downgrade removes exactly the two columns, keeps row ids and
/// AUTOINCREMENT, and the book climbs back; and the pair is read back off a FRESH store handle.</para>
/// </summary>
public sealed class KeyedListRateV74SchemaTests
{
    private static readonly DateOnly FyStart = new(2025, 4, 1);

    private sealed record Seeded(Company Company, Guid VoucherId);

    /// <summary>One sale of three lines: 7.5% off 1,234.57 (1,141.98), an undiscounted 19.93, and 0.125% off 88.01.</summary>
    private static Seeded Seed(string name)
    {
        var c = CompanyFactory.CreateSeeded(name, FyStart);
        var masters = new InventoryService(c);
        var group = masters.CreateStockGroup("Goods");
        var nos = masters.CreateSimpleUnit("Nos", "Numbers", decimalPlaces: 3);
        var bolt = masters.CreateStockItem("Bolt", group.Id, nos.Id);
        var nut = masters.CreateStockItem("Nut", group.Id, nos.Id);
        Apex.Ledger.Domain.Ledger L(string n, string g, bool debit)
        {
            var l = new Apex.Ledger.Domain.Ledger(Guid.NewGuid(), n, c.FindGroupByName(g)!.Id, Money.Zero, debit);
            c.AddLedger(l);
            return l;
        }
        var customer = L("Orbit", "Sundry Debtors", true);
        var sales = L("Sales", "Sales Accounts", false);
        VoucherInventoryLine Line(Guid item, decimal qty, decimal rate, decimal? list, decimal? pct, string? track) =>
            // No direction given, so the voucher stamps it (WithDirection) and the pair has to survive the copy.
            new(item, c.MainLocation!.Id, qty, Money.FromRupees(rate), trackingNumber: track,
                listRate: list is { } l ? Money.FromRupees(l) : null, discountPercent: pct);
        var lines = new[]
        {
            Line(bolt.Id, 3m, 1_141.98m, 1_234.57m, 7.5m, "DN/1"),
            Line(nut.Id, 7m, 19.93m, null, null, null),
            Line(nut.Id, 2m, 87.90m, 88.01m, 0.125m, null),
        };
        var total = Money.FromRupees(lines.Sum(l => l.Value.Amount));
        var v = new LedgerService(c).Post(new Voucher(Guid.NewGuid(),
            c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Sales && !t.IsPosSales).Id, new DateOnly(2025, 5, 10),
            new[] { new EntryLine(customer.Id, total, DrCr.Debit), new EntryLine(sales.Id, total, DrCr.Credit) },
            inventoryLines: lines));
        return new Seeded(c, v.Id);
    }

    private const string LineRows =
        "SELECT id || '|' || voucher_id || '|' || line_order || '|' || stock_item_id || '|' || godown_id || '|' || "
        + "quantity_micro || '|' || direction || '|' || rate_paisa || '|' || IFNULL(batch_label, 'n') || '|' || "
        + "IFNULL(billed_qty_micro, 'n') || '|' || IFNULL(unit_id, 'n') || '|' || IFNULL(tracking_number, 'n') || '|' || "
        + "IFNULL(cost_tracking_number, 'n') FROM voucher_inventory_lines ORDER BY id;";

    private static string?[] Terms(Company c, Guid id) => c.FindVoucher(id)!.InventoryLines
        .Select(l => l.ListRate is { } r ? $"{r.Amount}/{l.DiscountPercent}" : null).ToArray();

    /// <summary>🔴 <b>A REAL v73 BOOK CLIMBS.</b> Every line keeps its id, quantity, rate and tracking number, and both
    /// new columns are NULL on every row: the discounted 1,141.98 is not given a list rate nobody recorded.</summary>
    [Fact]
    [Trait("Category", "RoundTrip")]
    public void A_real_v73_book_climbs_to_v74_with_every_line_intact_and_no_list_rate_invented()
    {
        var path = TempDbFile.NewPath("apex-v74-real");
        try
        {
            var s = Seed("Legacy Discount Co");
            using (var store = new SqliteCompanyStore(path)) store.Save(s.Company);
            var before = Rows(path, LineRows);
            Assert.Equal(3, before.Count);
            using (var conn = Open(path)) { SchemaDowngrade.V76ToV75(conn); SchemaDowngrade.V75ToV74(conn); SchemaDowngrade.V74ToV73(conn); SqliteConnection.ClearPool(conn); }
            Assert.Equal(73L, ReadScalar(path, "SELECT version FROM schema_version LIMIT 1;"));
            Assert.DoesNotContain("list_rate_paisa", ColumnNames(path, "voucher_inventory_lines"));
            Assert.DoesNotContain("discount_percent_millis", ColumnNames(path, "voucher_inventory_lines"));

            Company reloaded;
            using (var store = new SqliteCompanyStore(path)) reloaded = store.Load(s.Company.Id)!;

            Assert.Equal((long)Schema.CurrentVersion, ReadScalar(path, "SELECT version FROM schema_version LIMIT 1;"));
            Assert.Equal(before, Rows(path, LineRows));
            Assert.Equal(0L, ReadScalar(path, "SELECT COUNT(*) FROM voucher_inventory_lines "
                + "WHERE list_rate_paisa IS NOT NULL OR discount_percent_millis IS NOT NULL;"));
            Assert.Equal(new string?[] { null, null, null }, Terms(reloaded, s.VoucherId));
            Assert.Equal(new[] { 1_141.98m, 19.93m, 87.90m },
                reloaded.FindVoucher(s.VoucherId)!.InventoryLines.Select(l => l.Rate.Amount));
        }
        finally { TempDbFile.Delete(path); }
    }

    /// <summary>The migrated table and its indexes equal the fresh ones, each declaration is CreateV1's byte for byte,
    /// and the rung holds no UPDATE.</summary>
    [Fact]
    [Trait("Category", "RoundTrip")]
    public void Migration_v73_to_v74_matches_CreateV1()
    {
        var migratedPath = TempDbFile.NewPath("apex-v74-migrated");
        var freshPath = TempDbFile.NewPath("apex-v74-fresh");
        try
        {
            using (var store = new SqliteCompanyStore(freshPath)) store.Save(Seed("Fresh Discount Co").Company);
            using (var store = new SqliteCompanyStore(migratedPath)) store.Save(Seed("Migrated Discount Co").Company);
            using (var conn = Open(migratedPath)) { SchemaDowngrade.V76ToV75(conn); SchemaDowngrade.V75ToV74(conn); SchemaDowngrade.V74ToV73(conn); SqliteConnection.ClearPool(conn); }
            using (new SqliteCompanyStore(migratedPath)) { }

            Assert.Equal(TableInfo(freshPath, "voucher_inventory_lines"), TableInfo(migratedPath, "voucher_inventory_lines"));
            const string ix = "SELECT name || '|' || IFNULL(sql, '') FROM sqlite_master WHERE type = 'index' "
                            + "AND tbl_name = 'voucher_inventory_lines' ORDER BY name;";
            Assert.Equal(Rows(freshPath, ix), Rows(migratedPath, ix));

            var create = Schema.CreateV1.Replace("\r\n", "\n");
            foreach (var (table, sql) in Schema.MigrateV73ToV74Steps)
            {
                Assert.StartsWith($"ALTER TABLE {table} ADD COLUMN ", sql, StringComparison.Ordinal);
                var decl = sql[(sql.IndexOf("ADD COLUMN ", StringComparison.Ordinal) + "ADD COLUMN ".Length)..].TrimEnd(';');
                Assert.Contains(create.Split('\n'), l => l.Trim().TrimEnd(',') == decl);
            }
            Assert.Equal(new[] { "list_rate_paisa", "discount_percent_millis" }, Schema.V74VoucherInventoryLineColumns);
            Assert.DoesNotContain("UPDATE", Schema.MigrateV73ToV74, StringComparison.Ordinal);
            Assert.Equal(76, Schema.CurrentVersion);   // re-baselined 75 -> 76 (T2-212 (5), wave 19: the annual-computation mark)
        }
        finally
        {
            TempDbFile.Delete(migratedPath);
            TempDbFile.Delete(freshPath);
        }
    }

    /// <summary>The downgrade removes exactly the two columns, keeps row ids, AUTOINCREMENT and the three indexes, and
    /// leaves no foreign-key violation; the book climbs back and saves again.</summary>
    [Fact]
    [Trait("Category", "RoundTrip")]
    public void The_v74_downgrade_removes_the_two_columns_and_the_book_climbs_back()
    {
        var path = TempDbFile.NewPath("apex-v74-down");
        try
        {
            var s = Seed("Down Discount Co");
            using (var store = new SqliteCompanyStore(path)) store.Save(s.Company);
            var before = Rows(path, LineRows);
            var columns = ColumnNames(path, "voucher_inventory_lines");

            using (var conn = Open(path)) { SchemaDowngrade.V76ToV75(conn); SchemaDowngrade.V75ToV74(conn); SchemaDowngrade.V74ToV73(conn); SqliteConnection.ClearPool(conn); }
            Assert.Equal(columns.Except(Schema.V74VoucherInventoryLineColumns), ColumnNames(path, "voucher_inventory_lines"));
            Assert.Equal(before, Rows(path, LineRows));
            Assert.Contains("AUTOINCREMENT", Rows(path,
                "SELECT sql FROM sqlite_master WHERE type = 'table' AND name = 'voucher_inventory_lines';").Single(),
                StringComparison.Ordinal);
            Assert.Equal(new[] { "ix_voucher_inv_lines_voucher", "ix_voucher_inventory_lines_cost_track", "ix_voucher_inventory_lines_tracking" },
                Rows(path, "SELECT name FROM sqlite_master WHERE type = 'index' AND tbl_name = 'voucher_inventory_lines' ORDER BY name;"));
            Assert.Equal(0, ForeignKeyViolationCount(path));

            Company reloaded;
            using (var store = new SqliteCompanyStore(path)) reloaded = store.Load(s.Company.Id)!;
            using (var store = new SqliteCompanyStore(path)) store.Save(reloaded);
            Assert.Equal(0, ForeignKeyViolationCount(path));
        }
        finally { TempDbFile.Delete(path); }
    }

    /// <summary>🔴 <b>THE ARTEFACT.</b> The pair is on the raw row and comes back off a FRESH store handle, through the
    /// direction stamping, on the discounted lines only.</summary>
    [Fact]
    [Trait("Category", "RoundTrip")]
    public void The_list_rate_and_discount_are_read_back_off_a_fresh_store()
    {
        var path = TempDbFile.NewPath("apex-v74-artefact");
        try
        {
            var s = Seed("Artefact Discount Co");
            using (var store = new SqliteCompanyStore(path)) store.Save(s.Company);
            Assert.Equal(new[] { "114198|123457|7500", "1993|n|n", "8790|8801|125" }, Rows(path,
                "SELECT rate_paisa || '|' || IFNULL(list_rate_paisa, 'n') || '|' || IFNULL(discount_percent_millis, 'n') "
                + "FROM voucher_inventory_lines ORDER BY id;"));

            Company reloaded;
            using (var store = new SqliteCompanyStore(path)) reloaded = store.Load(s.Company.Id)!;
            Assert.Equal(new[] { "1234.57/7.5", null, "88.01/0.125" }, Terms(reloaded, s.VoucherId));
        }
        finally { TempDbFile.Delete(path); }
    }

    /// <summary>The pair is whole, storable, and produces the posted rate — or the line refuses it.</summary>
    [Theory]
    [InlineData(92.50, 100.00, null)]        // a list rate with no discount
    [InlineData(92.50, null, 7.5)]           // a discount with no list rate
    [InlineData(92.51, 100.00, 7.5)]         // terms that do not produce the rate
    [InlineData(100.00, 100.00, 0.0)]        // a zero discount is recorded as nothing at all
    [InlineData(99.9999, 100.00, 0.0001)]    // finer than the column can hold
    public void A_line_refuses_terms_that_do_not_explain_its_rate(double rate, double? list, double? percent)
    {
        Assert.ThrowsAny<Exception>(() => new VoucherInventoryLine(Guid.NewGuid(), Guid.NewGuid(), 1m,
            Money.FromRupees(Math.Round((decimal)rate, 2)),
            listRate: list is { } l ? Money.FromRupees((decimal)l) : null, discountPercent: (decimal?)percent));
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
