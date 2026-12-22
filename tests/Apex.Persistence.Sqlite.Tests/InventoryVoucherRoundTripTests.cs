using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Services;
using Apex.Persistence.Sqlite;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Apex.Persistence.Sqlite.Tests;

/// <summary>
/// Inventory &amp; order voucher persistence contract (phase3-inventory-requirements ER-1/ER-2/ER-3, RQ-8..RQ-15;
/// catalog §10): a company with a GRN, a Delivery, a Rejection In/Out, a Stock Journal (source + destination),
/// a Physical Stock count and a Purchase/Sales Order — plus the two effect flags on every voucher type —
/// SAVES and RELOADS at schema_version = 10 preserving every field exactly, and the derived on-hand survives
/// the round-trip. The v9→v10 migration is proven idempotent (repeated reopens) and an existing v9 database
/// upgrades to v10 cleanly with its inventory-master data intact.
/// </summary>
public sealed class InventoryVoucherRoundTripTests
{
    private static readonly DateOnly D1 = new(2024, 4, 10);
    private static readonly DateOnly D2 = new(2024, 4, 20);

    private static Guid TypeId(Company c, VoucherBaseType bt) => c.VoucherTypes.First(t => t.BaseType == bt).Id;

    // A company with the full spread of stock/order vouchers over one Nos item + two godowns.
    private static (Company Company, Guid ItemId, Guid MainId, Guid Wh2Id) SeedWithVouchers()
    {
        var c = CompanyFactory.CreateSeeded("Inv Voucher Co", new DateOnly(2024, 4, 1));
        var masters = new InventoryService(c);
        var grp = masters.CreateStockGroup("Goods");
        var nos = masters.CreateSimpleUnit("Nos", "Numbers");
        var item = masters.CreateStockItem("Widget", grp.Id, nos.Id);
        var wh2 = masters.CreateGodown("Warehouse 2");
        var main = c.MainLocation!.Id;
        masters.AddOpeningBalance(item.Id, main, 10m, Money.FromRupees(100m));

        var posting = new InventoryPostingService(c);
        posting.Post(new InventoryVoucher(Guid.NewGuid(), TypeId(c, VoucherBaseType.ReceiptNote), D1,
            new[] { new InventoryAllocation(item.Id, main, 5m, StockDirection.Inward, Money.FromRupees(120m), "LOT-1") },
            narration: "GRN"));
        posting.Post(new InventoryVoucher(Guid.NewGuid(), TypeId(c, VoucherBaseType.DeliveryNote), D1,
            new[] { new InventoryAllocation(item.Id, main, 4m, StockDirection.Outward) }));
        posting.Post(new InventoryVoucher(Guid.NewGuid(), TypeId(c, VoucherBaseType.RejectionIn), D1,
            new[] { new InventoryAllocation(item.Id, main, 2m, StockDirection.Inward) }));
        posting.Post(new InventoryVoucher(Guid.NewGuid(), TypeId(c, VoucherBaseType.RejectionOut), D1,
            new[] { new InventoryAllocation(item.Id, main, 1m, StockDirection.Outward) }));
        posting.Post(InventoryVoucher.StockJournal(Guid.NewGuid(), TypeId(c, VoucherBaseType.StockJournal), D2,
            source: new[] { new InventoryAllocation(item.Id, main, 3m, StockDirection.Outward) },
            destination: new[] { new InventoryAllocation(item.Id, wh2.Id, 3m, StockDirection.Inward) }));
        posting.Post(InventoryVoucher.PhysicalStock(Guid.NewGuid(), TypeId(c, VoucherBaseType.PhysicalStock), D2,
            new[] { new PhysicalStockLine(item.Id, main, 7m, null) }));
        posting.Post(InventoryVoucher.Order(Guid.NewGuid(), TypeId(c, VoucherBaseType.PurchaseOrder), D1,
            new[] { new OrderLine(item.Id, main, 100m, Money.FromRupees(90m)) }));
        posting.Post(InventoryVoucher.Order(Guid.NewGuid(), TypeId(c, VoucherBaseType.SalesOrder), D1,
            new[] { new OrderLine(item.Id, main, 50m, null) }));

        return (c, item.Id, main, wh2.Id);
    }

    [Fact]
    [Trait("Category", "RoundTrip")]
    public void Inventory_vouchers_survive_save_reload_with_schema_version_10()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"apex-invv-{Guid.NewGuid():N}.db");
        try
        {
            var (original, itemId, mainId, wh2Id) = SeedWithVouchers();

            using (var write = new SqliteCompanyStore(dbPath))
            {
                // The current version has advanced past v10; a fresh DB is stamped straight to it and the
                // inventory-voucher round-trip is unaffected.
                write.Save(original);
                write.Save(original); // re-save (upsert) must not trip an inventory-voucher FK
                // Stamped to the current schema version (the single source of truth, so a future version bump
                // never re-breaks this test).
                Assert.Equal((long)Schema.CurrentVersion, ReadSchemaVersion(dbPath));
            }

            Assert.Equal((long)Schema.CurrentVersion, ReadSchemaVersion(dbPath));

            Company reloaded;
            using (var read = new SqliteCompanyStore(dbPath))
                reloaded = read.Load(original.Id)!;

            // Effect flags round-tripped on every voucher type.
            var grnType = reloaded.VoucherTypes.First(t => t.BaseType == VoucherBaseType.ReceiptNote);
            Assert.True(grnType.AffectsStock);
            Assert.False(grnType.AffectsAccounts);
            var poType = reloaded.VoucherTypes.First(t => t.BaseType == VoucherBaseType.PurchaseOrder);
            Assert.False(poType.AffectsStock);
            Assert.False(poType.AffectsAccounts);
            var saleType = reloaded.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Sales);
            Assert.True(saleType.AffectsAccounts);

            // All 8 inventory vouchers reloaded.
            Assert.Equal(8, reloaded.InventoryVouchers.Count);

            // GRN allocation fields (rate + batch + unit-null + direction) preserved.
            var grn = reloaded.InventoryVouchers.Single(v =>
                reloaded.FindVoucherType(v.TypeId)!.BaseType == VoucherBaseType.ReceiptNote);
            var gl = Assert.Single(grn.Allocations);
            Assert.Equal(5m, gl.Quantity);
            Assert.Equal(StockDirection.Inward, gl.Direction);
            Assert.Equal(Money.FromRupees(120m), gl.Rate);
            Assert.Equal("LOT-1", gl.BatchLabel);
            Assert.Equal("GRN", grn.Narration);

            // Stock Journal: source (outward) + destination (inward) preserved as distinct roles.
            var sj = reloaded.InventoryVouchers.Single(v =>
                reloaded.FindVoucherType(v.TypeId)!.BaseType == VoucherBaseType.StockJournal);
            Assert.Equal(StockDirection.Outward, Assert.Single(sj.Allocations).Direction);
            Assert.Equal(StockDirection.Inward, Assert.Single(sj.DestinationAllocations).Direction);
            Assert.Equal(mainId, sj.Allocations[0].GodownId);
            Assert.Equal(wh2Id, sj.DestinationAllocations[0].GodownId);

            // Physical Stock line preserved.
            var ps = reloaded.InventoryVouchers.Single(v =>
                reloaded.FindVoucherType(v.TypeId)!.BaseType == VoucherBaseType.PhysicalStock);
            Assert.Equal(7m, Assert.Single(ps.PhysicalLines).CountedQuantity);

            // Order lines preserved (rate + null-rate).
            var po = reloaded.InventoryVouchers.Single(v =>
                reloaded.FindVoucherType(v.TypeId)!.BaseType == VoucherBaseType.PurchaseOrder);
            Assert.Equal(Money.FromRupees(90m), Assert.Single(po.OrderLines).Rate);
            var so = reloaded.InventoryVouchers.Single(v =>
                reloaded.FindVoucherType(v.TypeId)!.BaseType == VoucherBaseType.SalesOrder);
            Assert.Null(Assert.Single(so.OrderLines).Rate);

            // Derived on-hand survives. The GRN landed in batch "LOT-1"; the unbatched bucket carries opening
            // + the unbatched movements and is reset to 7 by the D2 physical count (DP-3). So the unbatched
            // bucket = 7, the LOT-1 batch bucket = 5, and Main's total = 12. WH2 = 3 (stock-journal dest).
            var ledger = new InventoryLedger(reloaded);
            Assert.Equal(7m, ledger.OnHand(itemId, mainId, (string?)null, D2)); // unbatched bucket, count-reset
            Assert.Equal(5m, ledger.OnHand(itemId, mainId, "LOT-1", D2));       // batch bucket from the GRN
            Assert.Equal(12m, ledger.OnHand(itemId, mainId, D2));              // total across batches
            Assert.Equal(3m, ledger.OnHand(itemId, wh2Id, D2));
        }
        finally
        {
            TempDbFile.Delete(dbPath);
        }
    }

    [Fact]
    [Trait("Category", "RoundTrip")]
    public void Migration_to_v10_is_idempotent_across_reopens()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"apex-invv-idem-{Guid.NewGuid():N}.db");
        try
        {
            var (original, itemId, mainId, _) = SeedWithVouchers();
            using (var s1 = new SqliteCompanyStore(dbPath)) s1.Save(original);

            for (var i = 0; i < 3; i++)
            {
                using var s = new SqliteCompanyStore(dbPath);
                Assert.Equal((long)Schema.CurrentVersion, ReadSchemaVersion(dbPath));
                var reloaded = s.Load(original.Id)!;
                Assert.Equal(8, reloaded.InventoryVouchers.Count);
                Assert.Equal(12m, new InventoryLedger(reloaded).OnHand(itemId, mainId, D2));
            }
        }
        finally
        {
            TempDbFile.Delete(dbPath);
        }
    }

    [Fact]
    [Trait("Category", "RoundTrip")]
    public void Legacy_v9_database_opens_and_auto_migrates_to_v10_with_data_intact()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"apex-v9legacy-{Guid.NewGuid():N}.db");
        try
        {
            // Build a real v9 database by saving with a store, then hand-rolling the version marker back to 9
            // and dropping the v10 objects — simulating a store that predates this slice.
            var companyId = Guid.NewGuid();
            var (seed, itemId, _, _) = SeedWithVouchers();
            // Save at current version, then downgrade the on-disk artefact to a clean v9 shape.
            using (var s = new SqliteCompanyStore(dbPath)) s.Save(seed);
            DowngradeToV9(dbPath);

            Assert.Equal(9L, ReadSchemaVersion(dbPath));
            Assert.False(TableExists(dbPath, "inventory_vouchers"));

            using (var store = new SqliteCompanyStore(dbPath)) // opens v9 → migrates to v10
            {
                var loaded = store.Load(seed.Id);
                Assert.NotNull(loaded);
                // Master data intact after upgrade.
                Assert.NotNull(loaded!.FindStockItem(itemId));
                Assert.Single(loaded.Godowns, g => g.Name == "Warehouse 2");
                // A migrated v9 DB has no inventory-voucher rows until re-saved (the v10 tables start empty).
                Assert.Empty(loaded.InventoryVouchers);
                // Voucher types exist; their effect flags default to off until re-saved.
                Assert.Equal(23, loaded.VoucherTypes.Count);   // 23, not 24: the dead Attendance seed row was dropped
            }

            Assert.Equal((long)Schema.CurrentVersion, ReadSchemaVersion(dbPath));
            Assert.True(TableExists(dbPath, "inventory_vouchers"));
            Assert.True(TableExists(dbPath, "inventory_allocations"));
            Assert.True(TableExists(dbPath, "order_lines"));
            Assert.True(TableExists(dbPath, "physical_stock_lines"));
        }
        finally
        {
            TempDbFile.Delete(dbPath);
        }
    }

    [Fact]
    [Trait("Category", "RoundTrip")]
    public void Migrated_v9_database_then_accepts_and_round_trips_inventory_vouchers()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"apex-v9then10-{Guid.NewGuid():N}.db");
        try
        {
            var (seed, itemId, mainId, _) = SeedWithVouchers();
            using (var s = new SqliteCompanyStore(dbPath)) s.Save(seed);
            DowngradeToV9(dbPath);
            Assert.Equal(9L, ReadSchemaVersion(dbPath));

            using (var store = new SqliteCompanyStore(dbPath)) // v9 → v10
            {
                Assert.Equal((long)Schema.CurrentVersion, ReadSchemaVersion(dbPath));
                store.Save(seed); // now the effect flags + inventory vouchers persist under v10
            }

            using (var store = new SqliteCompanyStore(dbPath))
            {
                var reloaded = store.Load(seed.Id)!;
                Assert.Equal(8, reloaded.InventoryVouchers.Count);
                Assert.True(reloaded.VoucherTypes.First(t => t.BaseType == VoucherBaseType.DeliveryNote).AffectsStock);
                Assert.Equal(12m, new InventoryLedger(reloaded).OnHand(itemId, mainId, D2));
            }
        }
        finally
        {
            TempDbFile.Delete(dbPath);
        }
    }

    // ---- helpers ----

    /// <summary>
    /// Downgrades a freshly-saved database to a clean v9 shape: drop the v10 tables, drop the two
    /// voucher_types effect columns, and set schema_version back to 9. This models a store that predates the
    /// v10 slice, so the production migration path is exercised on the next open.
    /// </summary>
    private static void DowngradeToV9(string dbPath)
    {
        using var conn = Open(dbPath);
        // 🔴 v58 (census 9.6/9.7/9.8/9.9) is undone FIRST, through the SHIPPED downgrade rather than by hand.
        // This helper manufactures an old shape by stripping a CURRENT database, so every v58 object is present
        // when it starts: without this the reopen re-runs the v57->v58 ALTER on a godowns table that already has
        // job_cost_centre_id and fails with "duplicate column name". V58ToV57 also drops voucher_type_classes and
        // the tracking columns, so the shape below is genuinely pre-v58 rather than pre-v58-except-for-four-columns.
        // 🔴 It runs BEFORE the PRAGMA below, not after: V58ToV57 re-enables foreign keys at the end of its own
        // drop step, so calling it later would silently switch them back ON for the rest of this helper and the
        // hand-written DROPs would then fail with "FOREIGN KEY constraint failed".
        SchemaDowngrade.V76ToV75(conn); SchemaDowngrade.V75ToV74(conn); SchemaDowngrade.V74ToV73(conn); SchemaDowngrade.V73ToV72(conn); SchemaDowngrade.V72ToV71(conn); SchemaDowngrade.V71ToV70(conn); SchemaDowngrade.V70ToV69(conn); SchemaDowngrade.V69ToV68(conn); SchemaDowngrade.V68ToV67(conn); SchemaDowngrade.V67ToV66(conn); SchemaDowngrade.V66ToV65(conn); SchemaDowngrade.V65ToV64(conn); SchemaDowngrade.V64ToV63(conn); SchemaDowngrade.V63ToV62(conn); SchemaDowngrade.V62ToV61(conn); SchemaDowngrade.V61ToV60(conn); SchemaDowngrade.V60ToV59(conn); SchemaDowngrade.V59ToV58(conn); SchemaDowngrade.V58ToV57(conn);
        Exec(conn, "PRAGMA foreign_keys = OFF;");
        // Drop the v52 voucher-edit-log table + its index so the reopen's v51->v52 CREATE TABLE does not
        // collide with an already-present table.
        Exec(conn, "DROP INDEX IF EXISTS ix_voucher_edit_log_company;");
        Exec(conn, "DROP TABLE IF EXISTS voucher_edit_log;");
        // Drop the v57 banking-document tables + their indexes so the reopen's v56->v57 CREATE TABLE does not
        // collide with already-present tables. FK order: the status child before cheque_books, and both of the
        // ledgers children before the ledgers rebuild further down.
        Exec(conn, "DROP INDEX IF EXISTS ux_cheque_status_book_number;");
        Exec(conn, "DROP TABLE IF EXISTS cheque_status_overrides;");
        Exec(conn, "DROP INDEX IF EXISTS ix_cheque_books_ledger;");
        Exec(conn, "DROP TABLE IF EXISTS cheque_books;");
        Exec(conn, "DROP INDEX IF EXISTS ux_cheque_layouts_ledger;");
        Exec(conn, "DROP TABLE IF EXISTS cheque_layouts;");
        // Drop the v56 Security Control tables + their indexes so the reopen's v55->v56 CREATE TABLE does not
        // collide with already-present tables. FK order: the two children before security_levels.
        Exec(conn, "DROP INDEX IF EXISTS ix_company_users_company;");
        Exec(conn, "DROP TABLE IF EXISTS company_users;");
        Exec(conn, "DROP INDEX IF EXISTS ix_security_level_rules_company;");
        Exec(conn, "DROP TABLE IF EXISTS security_level_rules;");
        Exec(conn, "DROP INDEX IF EXISTS ix_security_levels_company;");
        Exec(conn, "DROP TABLE IF EXISTS security_levels;");
        // Drop the v47 numbering affix child tables so the reopen's v46→v47 CREATE TABLE does not collide (the
        // voucher_types rebuild below strips the v47 prevent_duplicate/number_width/prefill_with_zero columns too).
        Exec(conn, "DROP TABLE IF EXISTS voucher_type_prefix;");
        Exec(conn, "DROP TABLE IF EXISTS voucher_type_suffix;");
        // Drop the v26 TDS withholding-detail table (+ index) so the reopen's v25→v26 CREATE TABLE does not collide.
        Exec(conn, "DROP INDEX IF EXISTS ix_tds_lines_entry_line;");
        // Drop the v28 TCS collection-detail table (+ index) so the reopen's v27→v28 CREATE TABLE does not collide.
        Exec(conn, "DROP INDEX IF EXISTS ix_tcs_lines_entry_line;");
        Exec(conn, "DROP TABLE IF EXISTS tcs_lines;");
        // Drop the v29 TCS challan tables (+ index) so the reopen's v28→v29 CREATE TABLE does not collide.
        Exec(conn, "DROP INDEX IF EXISTS ix_tcs_challan_voucher_links_challan;");
        Exec(conn, "DROP TABLE IF EXISTS tcs_challan_voucher_links;");
        Exec(conn, "DROP INDEX IF EXISTS ix_tcs_challans_company;");
        Exec(conn, "DROP TABLE IF EXISTS tcs_challans;");
        Exec(conn, "DROP TABLE IF EXISTS challan_voucher_links;");
        Exec(conn, "DROP TABLE IF EXISTS tds_challans;");
        Exec(conn, "DROP TABLE IF EXISTS tds_lines;");
        Exec(conn, "DROP TABLE IF EXISTS inventory_allocations;");
        Exec(conn, "DROP TABLE IF EXISTS order_lines;");
        Exec(conn, "DROP TABLE IF EXISTS physical_stock_lines;");
        // Drop the v19 additional-cost table (+ its index) before inventory_vouchers so the reopen's v18→v19
        // CREATE TABLE does not collide with an already-present table.
        Exec(conn, "DROP INDEX IF EXISTS ix_additional_cost_lines_voucher;");
        Exec(conn, "DROP TABLE IF EXISTS additional_cost_lines;");
        Exec(conn, "DROP TABLE IF EXISTS inventory_vouchers;");
        // Drop the v12 item-invoice table too, so the reopen's v11→v12 CREATE TABLE does not collide with an
        // already-present table (this is a faithful v9 shape that predates every later slice).
        Exec(conn, "DROP TABLE IF EXISTS voucher_inventory_lines;");
        // Drop the v14 saved-views table + its unique index so the reopen's v13→v14 CREATE TABLE does not
        // collide with an already-present table.
        Exec(conn, "DROP INDEX IF EXISTS ux_saved_views_company_name;");
        Exec(conn, "DROP TABLE IF EXISTS saved_views;");
        // Drop the v15 smtp_profile table so the reopen's v14→v15 CREATE TABLE does not collide.
        Exec(conn, "DROP TABLE IF EXISTS smtp_profile;");
        // Drop the v21 price-level tables + their indexes so the reopen's v20→v21 CREATE TABLE does not collide
        // (the companies/ledgers rebuild below strips the v21 ALTER columns back to the v9 shape).
        Exec(conn, "DROP INDEX IF EXISTS ix_price_list_lines_list;");
        Exec(conn, "DROP INDEX IF EXISTS ix_price_lists_level_item;");
        Exec(conn, "DROP INDEX IF EXISTS ix_price_lists_company;");
        Exec(conn, "DROP INDEX IF EXISTS ux_price_levels_name;");
        Exec(conn, "DROP INDEX IF EXISTS ix_price_levels_company;");
        Exec(conn, "DROP TABLE IF EXISTS price_list_lines;");
        Exec(conn, "DROP TABLE IF EXISTS price_lists;");
        Exec(conn, "DROP TABLE IF EXISTS price_levels;");
        // Drop the v22 reorder-definitions table + its indexes so the reopen's v21→v22 CREATE TABLE does not collide.
        Exec(conn, "DROP INDEX IF EXISTS ux_reorder_definitions_scope;");
        Exec(conn, "DROP INDEX IF EXISTS ix_reorder_definitions_company;");
        Exec(conn, "DROP TABLE IF EXISTS reorder_definitions;");
        // Drop the v23 POS tables + their index so the reopen's v22→v23 CREATE TABLE does not collide (the
        // voucher_types rebuild below strips the use_for_pos column back to the pre-v23 shape).
        Exec(conn, "DROP INDEX IF EXISTS ix_pos_tender_allocations_voucher;");
        Exec(conn, "DROP TABLE IF EXISTS pos_tender_allocations;");
        Exec(conn, "DROP TABLE IF EXISTS pos_tender_ledger_defaults;");
        Exec(conn, "DROP TABLE IF EXISTS pos_voucher_type_config;");
        // Drop the v24 Job Work tables + their indexes so the reopen's v23→v24 CREATE TABLE does not collide (the
        // companies/voucher_types rebuilds below strip the v24 ALTER columns back to the v9 shape).
        Exec(conn, "DROP INDEX IF EXISTS ix_material_order_links_order;");
        Exec(conn, "DROP INDEX IF EXISTS ix_material_order_links_voucher;");
        Exec(conn, "DROP INDEX IF EXISTS ix_job_work_order_lines_order;");
        Exec(conn, "DROP INDEX IF EXISTS ix_job_work_orders_item;");
        Exec(conn, "DROP INDEX IF EXISTS ux_job_work_orders_voucher;");
        Exec(conn, "DROP INDEX IF EXISTS ix_job_work_orders_company;");
        Exec(conn, "DROP TABLE IF EXISTS material_order_links;");
        Exec(conn, "DROP TABLE IF EXISTS job_work_order_lines;");
        Exec(conn, "DROP TABLE IF EXISTS job_work_orders;");
        // v25 (TDS/TCS) master tables — drop so re-migrating v9→v25 does not hit "table already exists".
        Exec(conn, "DROP TABLE IF EXISTS nature_of_payment;");
        Exec(conn, "DROP TABLE IF EXISTS nature_of_goods;");
        // v35 PT slab-band table (+ its index) — drop so the reopen's v34→v35 CREATE TABLE does not collide (the
        // companies rebuild below strips the v35 pt_* columns back to the v9 shape).
        Exec(conn, "DROP INDEX IF EXISTS ix_pt_slab_bands_company;");
        Exec(conn, "DROP TABLE IF EXISTS pt_slab_bands;");
        // v36 §192 tax-declaration table (+ its index) — drop so the reopen's v35→v36 CREATE TABLE does not collide
        // (the companies rebuild below strips the v36 salary_tds_enabled column back to the v9 shape).
        Exec(conn, "DROP INDEX IF EXISTS ix_employee_tax_declarations_company;");
        Exec(conn, "DROP TABLE IF EXISTS employee_tax_declarations;");
        // v32 Attendance/Payroll-voucher tables — drop before the masters/entry_lines they FK so the reopen's
        // v31→v32 CREATE TABLE does not collide (payroll_lines FKs entry_lines; attendance_entries FKs employees).
        Exec(conn, "DROP TABLE IF EXISTS payroll_lines;");
        Exec(conn, "DROP TABLE IF EXISTS attendance_entries;");
        // v31 Pay-head / salary-structure tables — drop (child-first) so the reopen's v30→v31 CREATE TABLE does not collide.
        Exec(conn, "DROP TABLE IF EXISTS salary_structure_lines;");
        Exec(conn, "DROP TABLE IF EXISTS salary_structures;");
        Exec(conn, "DROP TABLE IF EXISTS pay_head_computation_slabs;");
        Exec(conn, "DROP TABLE IF EXISTS pay_head_computation;");
        Exec(conn, "DROP TABLE IF EXISTS pay_heads;");
        // v30 Payroll master tables (+ indexes) — drop so the reopen's v29→v30 CREATE TABLE does not collide (the
        // companies rebuild below strips the v30 payroll_enabled/payroll_statutory_enabled columns back to the v12 shape).
        Exec(conn, "DROP TABLE IF EXISTS employees;");
        Exec(conn, "DROP TABLE IF EXISTS attendance_types;");
        Exec(conn, "DROP TABLE IF EXISTS payroll_units;");
        Exec(conn, "DROP TABLE IF EXISTS employee_groups;");
        Exec(conn, "DROP TABLE IF EXISTS employee_categories;");
        // Drop the v17 Bill-of-Materials tables + their indexes so the reopen's v16→v17 CREATE TABLE does not collide.
        Exec(conn, "DROP INDEX IF EXISTS ix_bom_lines_bom;");
        Exec(conn, "DROP INDEX IF EXISTS ux_bom_item_name;");
        Exec(conn, "DROP INDEX IF EXISTS ix_bom_item;");
        Exec(conn, "DROP INDEX IF EXISTS ix_bom_company;");
        Exec(conn, "DROP TABLE IF EXISTS bom_lines;");
        Exec(conn, "DROP TABLE IF EXISTS bill_of_materials;");
        // Drop the v16 batch_masters table + its indexes so the reopen's v15→v16 CREATE TABLE does not collide.
        // (inventory_allocations / physical_stock_lines / voucher_inventory_lines are dropped above and recreated
        // fresh by the v10/v12 migrations WITHOUT batch_id, so the v16 ADD-COLUMN steps re-apply cleanly.)
        Exec(conn, "DROP INDEX IF EXISTS ux_batch_masters_item_no;");
        Exec(conn, "DROP INDEX IF EXISTS ix_batch_masters_item;");
        Exec(conn, "DROP INDEX IF EXISTS ix_batch_masters_company;");
        Exec(conn, "DROP TABLE IF EXISTS batch_masters;");
        // stock_opening_balances is a v9 table (kept, not dropped), so a fresh save at v16 gave it the v16
        // batch_id column via ALTER — strip it back to the v9 shape so the reopen's v15→v16 ADD COLUMN does not
        // collide with an already-present column.
        Exec(conn, """
            CREATE TABLE stock_opening_balances_v9 (
                id TEXT NOT NULL PRIMARY KEY, company_id TEXT NOT NULL, stock_item_id TEXT NOT NULL,
                godown_id TEXT NOT NULL, batch_label TEXT NULL, quantity_micro INTEGER NOT NULL,
                rate_paisa INTEGER NOT NULL, mfg_date TEXT NULL, expiry_date TEXT NULL);
            INSERT INTO stock_opening_balances_v9 SELECT id, company_id, stock_item_id, godown_id, batch_label,
                quantity_micro, rate_paisa, mfg_date, expiry_date FROM stock_opening_balances;
            DROP TABLE stock_opening_balances;
            ALTER TABLE stock_opening_balances_v9 RENAME TO stock_opening_balances;
            """);
        // Rebuild voucher_types WITHOUT the two v10 effect columns (SQLite pre-3.35 has no DROP COLUMN; use a
        // table rewrite that is robust across versions).
        Exec(conn, """
            CREATE TABLE voucher_types_v9 (
                id TEXT NOT NULL PRIMARY KEY, company_id TEXT NOT NULL, name TEXT NOT NULL,
                base_type INTEGER NOT NULL, default_shortcut TEXT NULL, numbering INTEGER NOT NULL,
                abbreviation TEXT NULL, is_active INTEGER NOT NULL, is_predefined INTEGER NOT NULL);
            """);
        Exec(conn, """
            INSERT INTO voucher_types_v9
                (id, company_id, name, base_type, default_shortcut, numbering, abbreviation, is_active, is_predefined)
            SELECT id, company_id, name, base_type, default_shortcut, numbering, abbreviation, is_active, is_predefined
            FROM voucher_types;
            """);
        Exec(conn, "DROP TABLE voucher_types;");
        Exec(conn, "ALTER TABLE voucher_types_v9 RENAME TO voucher_types;");
        // Rebuild vouchers WITHOUT the two v48 counterparty-reference columns (reference_no/reference_date), so this
        // is a faithful pre-v48 shape and the reopen's v47→v48 ALTER TABLE ADD COLUMN does not collide. applicable_upto
        // (v6) predates v9, so it is kept. The explicit DDL preserves the id PRIMARY KEY — a CREATE … AS SELECT would
        // drop it, and voucher_inventory_lines (which FK-references vouchers(id)) then fails on the re-save.
        Exec(conn, """
            CREATE TABLE vouchers_v9 (
                id          TEXT    NOT NULL PRIMARY KEY,
                company_id  TEXT    NOT NULL,
                type_id     TEXT    NOT NULL,
                number      INTEGER NOT NULL,
                date        TEXT    NOT NULL,
                narration   TEXT        NULL,
                party_id    TEXT        NULL,
                cancelled   INTEGER NOT NULL,
                optional    INTEGER NOT NULL,
                post_dated  INTEGER NOT NULL,
                applicable_upto TEXT    NULL);
            INSERT INTO vouchers_v9
                (id, company_id, type_id, number, date, narration, party_id, cancelled, optional, post_dated, applicable_upto)
            SELECT id, company_id, type_id, number, date, narration, party_id, cancelled, optional, post_dated, applicable_upto
            FROM vouchers;
            DROP TABLE vouchers;
            ALTER TABLE vouchers_v9 RENAME TO vouchers;
            """);
        // Rebuild stock_items WITHOUT the v11 standard_cost_paisa column, so this is a faithful v9 shape and
        // the reopen's v10→v11 ALTER TABLE ADD COLUMN does not collide with an already-present column.
        Exec(conn, """
            CREATE TABLE stock_items_v9 (
                id TEXT NOT NULL PRIMARY KEY, company_id TEXT NOT NULL, name TEXT NOT NULL,
                stock_group_id TEXT NOT NULL, category_id TEXT NULL, base_unit_id TEXT NOT NULL,
                alias TEXT NULL, valuation_method INTEGER NOT NULL DEFAULT 0, hsn_sac_code TEXT NULL,
                is_taxable INTEGER NOT NULL DEFAULT 0, reorder_level_micro INTEGER NULL,
                min_order_qty_micro INTEGER NULL);
            """);
        Exec(conn, """
            INSERT INTO stock_items_v9
                (id, company_id, name, stock_group_id, category_id, base_unit_id, alias, valuation_method,
                 hsn_sac_code, is_taxable, reorder_level_micro, min_order_qty_micro)
            SELECT id, company_id, name, stock_group_id, category_id, base_unit_id, alias, valuation_method,
                 hsn_sac_code, is_taxable, reorder_level_micro, min_order_qty_micro
            FROM stock_items;
            """);
        Exec(conn, "DROP TABLE stock_items;");
        Exec(conn, "ALTER TABLE stock_items_v9 RENAME TO stock_items;");

        // Strip the v13 core-GST artifacts (table + columns on companies/ledgers/entry_lines) so this is a
        // faithful pre-GST shape and the reopen's MigrateV12ToV13 does not collide with an existing table/column.
        // stock_items is already rebuilt (above) without GST columns, so only these three tables + the table remain.
        Exec(conn, "DROP TABLE IF EXISTS gst_rate_slabs;");
        // v38 GST 2.0 rate-history + Compensation-Cess tables (+ their indexes) — drop so the reopen's v37→v38 CREATE
        // TABLE does not collide (the stock_items/ledgers rebuilds above already stripped the v38 columns).
        Exec(conn, "DROP INDEX IF EXISTS ix_gst_rate_history_company;");
        Exec(conn, "DROP TABLE IF EXISTS gst_rate_history;");
        Exec(conn, "DROP INDEX IF EXISTS ix_gst_cess_rates_company;");
        Exec(conn, "DROP TABLE IF EXISTS gst_cess_rates;");
        // v39 RCM category + document + §34-CDN + advance tables (+ their indexes) — drop so the reopen's v38→v39 CREATE
        // TABLE does not collide (the stock_items/ledgers rebuilds strip the v39 columns; voucher_types/entry_lines too).
        Exec(conn, "DROP INDEX IF EXISTS ix_rcm_categories_company;");
        Exec(conn, "DROP TABLE IF EXISTS rcm_categories;");
        Exec(conn, "DROP INDEX IF EXISTS ix_rcm_documents_company;");
        Exec(conn, "DROP TABLE IF EXISTS rcm_documents;");
        Exec(conn, "DROP INDEX IF EXISTS ix_gst_cdn_links_company;");
        Exec(conn, "DROP TABLE IF EXISTS gst_cdn_links;");
        Exec(conn, "DROP INDEX IF EXISTS ix_gst_advance_receipts_company;");
        Exec(conn, "DROP TABLE IF EXISTS gst_advance_receipts;");
        // v41 e-invoice IRP-artefact table (+ its index) — drop so the reopen's v40→v41 CREATE TABLE does not collide
        // (the companies_v12 rebuild below strips the v41 e-invoice/B2C/mode/nic_*_enc columns too).
        Exec(conn, "DROP INDEX IF EXISTS ix_einvoice_records_company;");
        Exec(conn, "DROP TABLE IF EXISTS einvoice_records;");
        // v42 e-Way Bill tables (+ indexes) — drop so the reopen's v41→v42 CREATE TABLE does not collide (the
        // companies_v12 rebuild below strips the v42 eway_* config columns too).
        Exec(conn, "DROP INDEX IF EXISTS ix_eway_bills_company;");
        Exec(conn, "DROP TABLE IF EXISTS eway_bills;");
        Exec(conn, "DROP INDEX IF EXISTS ix_eway_state_thresholds_company;");
        Exec(conn, "DROP TABLE IF EXISTS eway_state_thresholds;");
        // v44 GST set-off / reversal / challan / DRC-03 tables (+ indexes) — drop (child-first: itc_reversals FKs
        // gst_drc03 + gstr2b_lines) so the reopen's v43→v44 CREATE TABLE does not collide (the entry_lines/voucher_types
        // rebuilds below strip the v44 gst_adjustment_kind / is_gst_stat_adjustment columns too).
        Exec(conn, "DROP INDEX IF EXISTS ix_itc_reversals_company;");
        Exec(conn, "DROP INDEX IF EXISTS ux_itc_reversals_key;");
        Exec(conn, "DROP TABLE IF EXISTS itc_reversals;");
        Exec(conn, "DROP INDEX IF EXISTS ix_gst_drc03_company;");
        Exec(conn, "DROP TABLE IF EXISTS gst_drc03;");
        Exec(conn, "DROP INDEX IF EXISTS ix_gst_challans_company;");
        Exec(conn, "DROP TABLE IF EXISTS gst_challans;");
        Exec(conn, "DROP INDEX IF EXISTS ix_gst_setoff_lines_voucher;");
        Exec(conn, "DROP INDEX IF EXISTS ix_gst_setoff_lines_company;");
        Exec(conn, "DROP TABLE IF EXISTS gst_setoff_lines;");
        // v43 GSTR-2B inbound tables (+ indexes) — drop (child-first) so the reopen's v42→v43 CREATE TABLE does not
        // collide (the stock_items/ledgers rebuild below strips the v43 §17(5) columns too).
        Exec(conn, "DROP INDEX IF EXISTS ix_gstr2b_recon_line;");
        Exec(conn, "DROP INDEX IF EXISTS ix_gstr2b_recon_company;");
        Exec(conn, "DROP TABLE IF EXISTS gstr2b_recon;");
        Exec(conn, "DROP INDEX IF EXISTS ix_ims_status_line;");
        Exec(conn, "DROP INDEX IF EXISTS ix_ims_status_company;");
        Exec(conn, "DROP TABLE IF EXISTS ims_status;");
        Exec(conn, "DROP INDEX IF EXISTS ix_gstr2b_lines_snapshot;");
        Exec(conn, "DROP INDEX IF EXISTS ix_gstr2b_lines_company;");
        Exec(conn, "DROP TABLE IF EXISTS gstr2b_lines;");
        Exec(conn, "DROP INDEX IF EXISTS ix_gstr2b_snapshots_company;");
        Exec(conn, "DROP TABLE IF EXISTS gstr2b_snapshots;");
        Exec(conn, """
            CREATE TABLE companies_v12 (
                id TEXT NOT NULL PRIMARY KEY, name TEXT NOT NULL, mailing_name TEXT NOT NULL,
                address TEXT NULL, country TEXT NOT NULL, state TEXT NULL, pin TEXT NULL,
                financial_year_start TEXT NOT NULL, books_begin_from TEXT NOT NULL,
                base_currency_symbol TEXT NOT NULL, base_currency_name TEXT NOT NULL,
                decimal_places INTEGER NOT NULL, decimal_unit_name TEXT NOT NULL,
                primary_cost_category TEXT NOT NULL, main_location TEXT NOT NULL,
                profit_and_loss_head_id TEXT NULL);
            INSERT INTO companies_v12 SELECT id, name, mailing_name, address, country, state, pin,
                financial_year_start, books_begin_from, base_currency_symbol, base_currency_name,
                decimal_places, decimal_unit_name, primary_cost_category, main_location, profit_and_loss_head_id
                FROM companies;
            DROP TABLE companies;
            ALTER TABLE companies_v12 RENAME TO companies;
            """);
        Exec(conn, """
            CREATE TABLE ledgers_v12 (
                id TEXT NOT NULL PRIMARY KEY, company_id TEXT NOT NULL, name TEXT NOT NULL, group_id TEXT NOT NULL,
                opening_balance_paisa INTEGER NOT NULL, opening_is_debit INTEGER NOT NULL, alias TEXT NULL,
                is_predefined INTEGER NOT NULL, maintain_bill_by_bill INTEGER NOT NULL DEFAULT 0,
                default_credit_period INTEGER NULL, cost_applicable INTEGER NULL,
                enable_cheque_printing INTEGER NOT NULL DEFAULT 0, cheque_bank_name TEXT NULL,
                interest_enabled INTEGER NULL, interest_rate_millis INTEGER NULL, interest_per INTEGER NULL,
                interest_on_balance INTEGER NULL, interest_applicability INTEGER NULL, interest_calc_from TEXT NULL,
                interest_style INTEGER NULL, interest_round_method INTEGER NULL, interest_round_decimals INTEGER NULL,
                currency_id TEXT NULL);
            INSERT INTO ledgers_v12 SELECT id, company_id, name, group_id, opening_balance_paisa, opening_is_debit,
                alias, is_predefined, maintain_bill_by_bill, default_credit_period, cost_applicable,
                enable_cheque_printing, cheque_bank_name, interest_enabled, interest_rate_millis, interest_per,
                interest_on_balance, interest_applicability, interest_calc_from, interest_style,
                interest_round_method, interest_round_decimals, currency_id FROM ledgers;
            DROP TABLE ledgers;
            ALTER TABLE ledgers_v12 RENAME TO ledgers;
            """);
        Exec(conn, """
            CREATE TABLE entry_lines_v12 (
                id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT, voucher_id TEXT NOT NULL, line_order INTEGER NOT NULL,
                ledger_id TEXT NOT NULL, amount_paisa INTEGER NOT NULL, side INTEGER NOT NULL,
                forex_currency_id TEXT NULL, forex_amount_micro INTEGER NULL, forex_rate_micro INTEGER NULL);
            INSERT INTO entry_lines_v12 SELECT id, voucher_id, line_order, ledger_id, amount_paisa, side,
                forex_currency_id, forex_amount_micro, forex_rate_micro FROM entry_lines;
            DROP TABLE entry_lines;
            ALTER TABLE entry_lines_v12 RENAME TO entry_lines;
            """);

        // Rebuild groups and stock_groups WITHOUT the four v51 GST-hierarchy columns each gained
        // (gst_hsn_sac / gst_taxability / gst_rate_bp / gst_supply_type), so this is a faithful pre-v51 shape and
        // the reopen's v50→v51 ALTER TABLE ADD COLUMN does not collide. Explicit DDL rather than a
        // CREATE … AS SELECT: ledgers.group_id references groups(id) and stock_items.stock_group_id references
        // stock_groups(id), so both PRIMARY KEYs have to survive or the re-save fails on an FK mismatch.
        // ⚠️ THE TWO CREATE INDEX STATEMENTS ARE NOT DECORATION (owed-review lens 3 finding 12). DROP TABLE takes
        // the table's indexes with it, and these two tables are the only ones rebuilt here that carry any
        // (ix_groups_company, ix_stock_groups_company — Schema.cs, search for `CREATE INDEX ix_groups_company`).
        // Without them this fixture would run the v9 → v51 legacy upgrade over a database missing two indexes a
        // real book of that age would have — the same defect SchemaDowngrade.DropColumns was fixed for.
        Exec(conn, """
            CREATE TABLE groups_v9 (
                id TEXT NOT NULL PRIMARY KEY, company_id TEXT NOT NULL, name TEXT NOT NULL,
                nature INTEGER NOT NULL, parent_id TEXT NULL, alias TEXT NULL,
                is_predefined INTEGER NOT NULL, is_pl_head INTEGER NOT NULL DEFAULT 0);
            INSERT INTO groups_v9 SELECT id, company_id, name, nature, parent_id, alias, is_predefined, is_pl_head
                FROM groups;
            DROP TABLE groups;
            ALTER TABLE groups_v9 RENAME TO groups;
            CREATE INDEX ix_groups_company ON groups(company_id);
            """);
        Exec(conn, """
            CREATE TABLE stock_groups_v9 (
                id TEXT NOT NULL PRIMARY KEY, company_id TEXT NOT NULL, name TEXT NOT NULL,
                parent_id TEXT NULL, alias TEXT NULL, add_quantities INTEGER NOT NULL DEFAULT 1);
            INSERT INTO stock_groups_v9 SELECT id, company_id, name, parent_id, alias, add_quantities
                FROM stock_groups;
            DROP TABLE stock_groups;
            ALTER TABLE stock_groups_v9 RENAME TO stock_groups;
            CREATE INDEX ix_stock_groups_company ON stock_groups(company_id);
            """);

        Exec(conn, "UPDATE schema_version SET version = 9;");
        SqliteConnection.ClearPool(conn);
    }

    private static long ReadSchemaVersion(string dbPath)
    {
        using var conn = Open(dbPath);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT version FROM schema_version LIMIT 1;";
        var v = Convert.ToInt64(cmd.ExecuteScalar());
        SqliteConnection.ClearPool(conn);
        return v;
    }

    private static bool TableExists(string dbPath, string table)
    {
        using var conn = Open(dbPath);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name=$t;";
        cmd.Parameters.AddWithValue("$t", table);
        var exists = Convert.ToInt64(cmd.ExecuteScalar()) > 0;
        SqliteConnection.ClearPool(conn);
        return exists;
    }

    private static SqliteConnection Open(string dbPath)
    {
        var conn = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = dbPath, Mode = SqliteOpenMode.ReadWrite,
        }.ToString());
        conn.Open();
        return conn;
    }

    private static void Exec(SqliteConnection conn, string sql)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }
}
