using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Reports;
using Apex.Ledger.Services;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Apex.Persistence.Sqlite.Tests;

/// <summary>
/// Schema v72 → v73 (T2-188, wave 15 track kb): three 0/1 columns — <c>nature_of_payment.allow_transporter_category</c>
/// (the vendor's F12 <i>Allow transporter category</i>), <c>ledgers.is_transporter</c> (ours, IV-443) and
/// <c>tds_lines.exempt_in_lieu_of_pan</c> (the posted stamp Form 26Q reads).
///
/// <para><b>Fidelity (R7, ruling 14)</b>, help.tallysolutions.com/create-tds-masters/ (last updated 2026-11-18), opened by
/// content 2026-12-03: <i>"Set Allow transporter category to Yes, to capture the value of transaction recorded with
/// party having PAN, under Exempt in lieu of PAN available in Form 26Q."</i></para>
///
/// <para>🔴 <b>What this file proves:</b> (1) a REAL v72 book (seeded natures, a custom nature, parties and posted TDS
/// vouchers) climbs to v73 with every row and figure intact and every new column 0 — nothing back-filled; (2) the
/// migrated tables equal the fresh ones and each rung declaration is CreateV1's byte for byte; (3) the downgrade
/// removes exactly the three columns, keeps <c>tds_lines</c>' ids and AUTOINCREMENT, and the book climbs back;
/// (4) THE ARTEFACT: a §194C transporter voucher deducting 0, saved by the production store, is read back off a FRESH
/// store handle with its stamp, and Form 26Q built from that reloaded book reports it under Exempt in lieu of PAN.</para>
/// </summary>
public sealed class TransporterCategoryV73SchemaTests
{
    private static readonly DateOnly FyStart = new(2025, 4, 1);
    private const string Pan = "AAPFU0939F";

    private sealed record Seeded(Company Company, Guid NatureId, Guid TransporterId, Guid ExemptVoucherId, Guid OrdinaryVoucherId);

    private static Seeded Seed(string name, bool transporterOn)
    {
        var c = CompanyFactory.CreateSeeded(name, FyStart);
        new TdsTcsService(c).EnableTds(new TdsConfig { Tan = "MUMA12345B", DeductorType = DeductorType.Company });
        c.Tds!.AddNatureOfPayment(new NatureOfPayment(Guid.NewGuid(), "195Y", "Custom v73", 1000, 2000, "95Y", effectiveFrom: FyStart));
        var nop = c.FindNatureOfPaymentByCode("194C")!;
        if (transporterOn) c.Tds!.ReplaceNatureOfPayment(nop.WithAllowTransporterCategory(true));

        Apex.Ledger.Domain.Ledger Party(string n, bool transporter)
        {
            var l = new Apex.Ledger.Domain.Ledger(Guid.NewGuid(), n, c.FindGroupByName("Sundry Creditors")!.Id, Money.Zero, false)
            {
                TdsApplicable = true, TdsNatureOfPaymentId = nop.Id, DeducteeType = DeducteeType.Firm, PartyPan = Pan,
                IsTransporter = transporterOn && transporter,
            };
            c.AddLedger(l);
            return l;
        }
        var transporterParty = Party("V73 Road Carriers", transporter: true);
        var contractor = Party("V73 Civil Works", transporter: false);
        c.AddLedger(new Apex.Ledger.Domain.Ledger(Guid.NewGuid(), "V73 Freight",
            c.FindGroupByName("Indirect Expenses")!.Id, Money.Zero, true));
        var exempt = Post(c, transporterParty, new DateOnly(2025, 5, 10));
        var ordinary = Post(c, contractor, new DateOnly(2025, 5, 11));
        return new Seeded(c, nop.Id, transporterParty.Id, exempt.Id, ordinary.Id);
    }

    private static Voucher Post(Company c, Apex.Ledger.Domain.Ledger party, DateOnly on)
    {
        var freight = c.FindLedgerByName("V73 Freight")!;
        var nature = c.FindNatureOfPayment(party.TdsNatureOfPaymentId!.Value)!;
        var gross = Money.FromRupees(2_00_000m);
        var carve = new TdsService(c).BuildCarveOut(gross, gross, nature, party, on);
        var lines = new List<EntryLine> { new(freight.Id, gross, DrCr.Debit), carve.PartyLine };
        if (carve.TdsPayableLine is { } p) lines.Add(p);
        return new LedgerService(c).Post(new Voucher(Guid.NewGuid(),
            c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Journal).Id, on, lines));
    }

    private const string NatureRows =
        "SELECT id || '|' || section_code || '|' || rate_with_pan_bp || '|' || rate_without_pan_bp || '|' || "
        + "IFNULL(cumulative_threshold_micro, 'n') || '|' || IFNULL(nature_of_remittance, 'n') FROM nature_of_payment ORDER BY rowid;";
    private const string LedgerRows =
        "SELECT id || '|' || name || '|' || IFNULL(party_pan, 'n') || '|' || IFNULL(tds_nature_id, 'n') FROM ledgers ORDER BY rowid;";
    private const string TdsRows =
        "SELECT id || '|' || entry_line_id || '|' || nature_id || '|' || rate_bp || '|' || tds_amount_micro || '|' || pan_applied "
        + "FROM tds_lines ORDER BY id;";

    /// <summary>
    /// 🔴 <b>THE MIGRATION TEST ON A REAL v72 BOOK.</b> Walked down to v72 (proved: marker 72, the three columns
    /// absent), then re-opened by the production store: it climbs to v73 with every nature, ledger and TDS-line row
    /// intact and every new column 0 (nothing back-filled), and the reloaded book deducts as it did.
    /// <para><b>Mutation K11:</b> deleting the <c>if (version == 72)</c> rung in <c>SqliteCompanyStore</c> → the store
    /// throws "schema version 72 is not supported" (red).</para>
    /// </summary>
    [Fact]
    [Trait("Category", "RoundTrip")]
    public void A_real_v72_book_climbs_to_v73_with_every_row_intact_and_nothing_back_filled()
    {
        var path = TempDbFile.NewPath("apex-v73-real");
        try
        {
            var s = Seed("Legacy Transport Co", transporterOn: false);
            using (var store = new SqliteCompanyStore(path)) store.Save(s.Company);
            var nopBefore = Rows(path, NatureRows);
            var ledBefore = Rows(path, LedgerRows);
            var tdsBefore = Rows(path, TdsRows);
            Assert.Equal(2, tdsBefore.Count);

            using (var conn = Open(path)) { SchemaDowngrade.V76ToV75(conn); SchemaDowngrade.V75ToV74(conn); SchemaDowngrade.V74ToV73(conn); SchemaDowngrade.V73ToV72(conn); SqliteConnection.ClearPool(conn); }
            Assert.Equal(72L, ReadScalar(path, "SELECT version FROM schema_version LIMIT 1;"));
            Assert.DoesNotContain("allow_transporter_category", ColumnNames(path, "nature_of_payment"));
            Assert.DoesNotContain("is_transporter", ColumnNames(path, "ledgers"));
            Assert.DoesNotContain("exempt_in_lieu_of_pan", ColumnNames(path, "tds_lines"));

            Company reloaded;
            using (var store = new SqliteCompanyStore(path)) reloaded = store.Load(s.Company.Id)!;

            Assert.Equal((long)Schema.CurrentVersion, ReadScalar(path, "SELECT version FROM schema_version LIMIT 1;"));
            Assert.Equal(nopBefore, Rows(path, NatureRows));
            Assert.Equal(ledBefore, Rows(path, LedgerRows));
            Assert.Equal(tdsBefore, Rows(path, TdsRows));
            Assert.Equal(0L, ReadScalar(path, "SELECT COUNT(*) FROM nature_of_payment WHERE allow_transporter_category <> 0;"));
            Assert.Equal(0L, ReadScalar(path, "SELECT COUNT(*) FROM ledgers WHERE is_transporter <> 0;"));
            Assert.Equal(0L, ReadScalar(path, "SELECT COUNT(*) FROM tds_lines WHERE exempt_in_lieu_of_pan <> 0;"));

            Assert.All(reloaded.NaturesOfPayment, n => Assert.False(n.AllowTransporterCategory));
            Assert.All(reloaded.Ledgers, l => Assert.False(l.IsTransporter));
            var line = reloaded.FindVoucher(s.ExemptVoucherId)!.Lines.Select(l => l.Tds).OfType<TdsLineTax>().Single();
            Assert.Equal(Money.FromRupees(4_000m), line.TdsAmount);   // a v72 book had no exemption: 2% of ₹2,00,000
            Assert.False(line.ExemptInLieuOfPan);
        }
        finally { TempDbFile.Delete(path); }
    }

    /// <summary>The migrated tables equal the fresh ones column for column, and each column the rung adds is declared,
    /// byte for byte, as CreateV1 declares it; the rung back-fills nothing.
    /// <para><b>Mutation K12:</b> changing the ledgers step's DEFAULT to 1 → table_info differs and the declaration is
    /// not in CreateV1 (red).</para></summary>
    [Fact]
    [Trait("Category", "RoundTrip")]
    public void Migration_v72_to_v73_matches_CreateV1()
    {
        var migratedPath = TempDbFile.NewPath("apex-v73-migrated");
        var freshPath = TempDbFile.NewPath("apex-v73-fresh");
        try
        {
            using (var store = new SqliteCompanyStore(freshPath)) store.Save(Seed("Fresh Transport Co", true).Company);
            using (var store = new SqliteCompanyStore(migratedPath)) store.Save(Seed("Migrated Transport Co", true).Company);
            using (var conn = Open(migratedPath)) { SchemaDowngrade.V76ToV75(conn); SchemaDowngrade.V75ToV74(conn); SchemaDowngrade.V74ToV73(conn); SchemaDowngrade.V73ToV72(conn); SqliteConnection.ClearPool(conn); }
            using (new SqliteCompanyStore(migratedPath)) { }

            foreach (var t in new[] { "nature_of_payment", "ledgers", "tds_lines" })
                Assert.Equal(TableInfo(freshPath, t), TableInfo(migratedPath, t));
            const string ix = "SELECT name || '|' || IFNULL(sql, '') FROM sqlite_master WHERE type = 'index' "
                            + "AND tbl_name IN ('nature_of_payment','ledgers','tds_lines') ORDER BY name;";
            Assert.Equal(Rows(freshPath, ix), Rows(migratedPath, ix));

            var create = Schema.CreateV1.Replace("\r\n", "\n");
            foreach (var (table, sql) in Schema.MigrateV72ToV73Steps)
            {
                var decl = sql[(sql.IndexOf("ADD COLUMN ", StringComparison.Ordinal) + "ADD COLUMN ".Length)..].TrimEnd(';');
                // a whole CreateV1 line, byte for byte but for the separating comma it gained when v75 (T2-212) added a
                // column after it
                Assert.Contains(create.Split('\n'), l => l.Trim().TrimEnd(',') == decl);
                Assert.StartsWith($"ALTER TABLE {table} ADD COLUMN ", sql, StringComparison.Ordinal);
            }
            Assert.Equal(new[] { "allow_transporter_category" }, Schema.V73NatureOfPaymentColumns);
            Assert.Equal(new[] { "is_transporter" }, Schema.V73LedgerColumns);
            Assert.Equal(new[] { "exempt_in_lieu_of_pan" }, Schema.V73TdsLineColumns);
            Assert.DoesNotContain("UPDATE", Schema.MigrateV72ToV73, StringComparison.Ordinal);
            Assert.Equal(76, Schema.CurrentVersion);   // re-baselined 75 -> 76 (T2-212 (5), wave 19: the annual-computation mark)
        }
        finally
        {
            TempDbFile.Delete(migratedPath);
            TempDbFile.Delete(freshPath);
        }
    }

    /// <summary>
    /// The downgrade removes exactly the three columns, stamps 72, keeps <c>tds_lines</c>' ids and its AUTOINCREMENT
    /// primary key, leaves no foreign-key violation, and the file climbs back and saves again. What is lost is the
    /// option, the party flag and the stamp — no figure.
    /// <para><b>Mutation K13:</b> deleting the <c>tds_lines</c> rebuild in <c>SchemaDowngrade.V73ToV72</c> → the column
    /// survives the downgrade (red).</para>
    /// </summary>
    [Fact]
    [Trait("Category", "RoundTrip")]
    public void The_v73_downgrade_removes_the_three_columns_and_the_book_climbs_back()
    {
        var path = TempDbFile.NewPath("apex-v73-down");
        try
        {
            var s = Seed("Down Transport Co", transporterOn: true);
            using (var store = new SqliteCompanyStore(path)) store.Save(s.Company);
            var tdsBefore = Rows(path, TdsRows);
            var ledgers = ReadScalar(path, "SELECT COUNT(*) FROM ledgers;");
            var natures = ReadScalar(path, "SELECT COUNT(*) FROM nature_of_payment;");

            using (var conn = Open(path)) { SchemaDowngrade.V76ToV75(conn); SchemaDowngrade.V75ToV74(conn); SchemaDowngrade.V74ToV73(conn); SchemaDowngrade.V73ToV72(conn); SqliteConnection.ClearPool(conn); }
            Assert.Equal(72L, ReadScalar(path, "SELECT version FROM schema_version LIMIT 1;"));
            Assert.DoesNotContain("allow_transporter_category", ColumnNames(path, "nature_of_payment"));
            Assert.DoesNotContain("is_transporter", ColumnNames(path, "ledgers"));
            Assert.DoesNotContain("exempt_in_lieu_of_pan", ColumnNames(path, "tds_lines"));
            Assert.Equal(tdsBefore, Rows(path, TdsRows));   // ids and figures kept
            Assert.Contains("AUTOINCREMENT", Rows(path,
                "SELECT sql FROM sqlite_master WHERE type = 'table' AND name = 'tds_lines';").Single(), StringComparison.Ordinal);
            Assert.Single(Rows(path, "SELECT name FROM sqlite_master WHERE type = 'index' AND name = 'ix_tds_lines_entry_line';"));
            Assert.Equal(ledgers, ReadScalar(path, "SELECT COUNT(*) FROM ledgers;"));
            Assert.Equal(natures, ReadScalar(path, "SELECT COUNT(*) FROM nature_of_payment;"));
            Assert.Equal(0, ForeignKeyViolationCount(path));

            Company reloaded;
            using (var store = new SqliteCompanyStore(path)) reloaded = store.Load(s.Company.Id)!;
            Assert.False(reloaded.FindNatureOfPayment(s.NatureId)!.AllowTransporterCategory);
            Assert.False(reloaded.FindLedger(s.TransporterId)!.IsTransporter);
            var line = reloaded.FindVoucher(s.ExemptVoucherId)!.Lines.Select(l => l.Tds).OfType<TdsLineTax>().Single();
            Assert.Equal(Money.Zero, line.TdsAmount);   // the figure survives; only the stamp is lost
            Assert.False(line.ExemptInLieuOfPan);
            using (var store = new SqliteCompanyStore(path)) store.Save(reloaded);
            Assert.Equal(0, ForeignKeyViolationCount(path));
        }
        finally { TempDbFile.Delete(path); }
    }

    /// <summary>
    /// 🔴 <b>THE ARTEFACT.</b> The option, the party flag and the stamp are written as 1 by the production store; a FRESH
    /// store handle reads all three back; the reloaded §194C transporter voucher deducted ₹0 while the ordinary
    /// contractor's deducted ₹4,000; and Form 26Q built from that reloaded book lists the transporter under Exempt in
    /// lieu of PAN (₹2,00,000, TDS 0) and only the contractor as a deductee. A voucher posted on the reloaded book is
    /// exempt too (the flags drive the engine after a reload, not only before it).
    /// <para><b>Mutations:</b> K14 binding <c>$atc</c> to 0 in the nature writer → the raw row and the reload read 0
    /// (red); K15 reading <c>is_transporter</c> as false in the ledger reader → the reloaded party is not a transporter
    /// and the post-reload voucher deducts (red); K16 binding <c>$eilp</c> to 0 in the TDS-line writer → the stamp is
    /// lost and Form 26Q's exempt list is empty (red).</para>
    /// </summary>
    [Fact]
    [Trait("Category", "RoundTrip")]
    public void The_option_flag_and_stamp_are_read_back_off_a_fresh_store_and_form_26q_reports_the_exemption()
    {
        var path = TempDbFile.NewPath("apex-v73-artefact");
        try
        {
            var s = Seed("Artefact Transport Co", transporterOn: true);
            using (var store = new SqliteCompanyStore(path)) store.Save(s.Company);

            Assert.Equal(1L, ReadScalar(path, $"SELECT allow_transporter_category FROM nature_of_payment WHERE id = '{s.NatureId:D}';"));
            Assert.Equal(1L, ReadScalar(path, $"SELECT is_transporter FROM ledgers WHERE id = '{s.TransporterId:D}';"));
            Assert.Equal(1L, ReadScalar(path, "SELECT COUNT(*) FROM tds_lines WHERE exempt_in_lieu_of_pan = 1 AND tds_amount_micro = 0;"));
            Assert.Equal(1L, ReadScalar(path, "SELECT COUNT(*) FROM tds_lines WHERE exempt_in_lieu_of_pan = 0;"));

            Company reloaded;
            using (var store = new SqliteCompanyStore(path)) reloaded = store.Load(s.Company.Id)!;
            Assert.True(reloaded.FindNatureOfPayment(s.NatureId)!.AllowTransporterCategory);
            Assert.True(reloaded.FindLedger(s.TransporterId)!.IsTransporter);
            TdsLineTax Tds(Company c, Guid id) => c.FindVoucher(id)!.Lines.Select(l => l.Tds).OfType<TdsLineTax>().Single();
            Assert.True(Tds(reloaded, s.ExemptVoucherId).ExemptInLieuOfPan);
            Assert.Equal(Money.Zero, Tds(reloaded, s.ExemptVoucherId).TdsAmount);
            Assert.Equal(Money.FromRupees(4_000m), Tds(reloaded, s.OrdinaryVoucherId).TdsAmount);

            var q = Form26Q.Build(reloaded, 2025, 1);
            var exempt = Assert.Single(q.ExemptInLieuOfPan);
            Assert.Equal("V73 Road Carriers", exempt.DeducteeName);
            Assert.Equal(Money.FromRupees(2_00_000m), exempt.AmountPaid);
            Assert.Equal(Money.Zero, exempt.TdsAmount);
            Assert.Equal("V73 Civil Works", Assert.Single(q.Deductees).DeducteeName);

            var after = Post(reloaded, reloaded.FindLedger(s.TransporterId)!, new DateOnly(2025, 6, 2)).Id;
            using (var store = new SqliteCompanyStore(path)) store.Save(reloaded);
            Company again;
            using (var store = new SqliteCompanyStore(path)) again = store.Load(s.Company.Id)!;
            Assert.True(Tds(again, after).ExemptInLieuOfPan);
            Assert.Equal(Money.Zero, Tds(again, after).TdsAmount);
            Assert.Equal(2, Form26Q.Build(again, 2025, 1).ExemptInLieuOfPan.Count);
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
