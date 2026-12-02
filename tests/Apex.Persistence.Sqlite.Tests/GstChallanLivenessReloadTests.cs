using System.Text.Json;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Io;
using Apex.Ledger.Reports;
using Apex.Ledger.Services;
using Apex.Persistence.Sqlite;
using Xunit;
using Domain = Apex.Ledger.Domain;

namespace Apex.Persistence.Sqlite.Tests;

/// <summary>
/// 🔴 <b>Wave 14, track ja (IV-398) — A PMT-06 CHALLAN WHOSE DEPOSIT VOUCHER IS OPTIONAL OR CANCELLED HAS DEPOSITED
/// NOTHING.</b> On <c>origin/main</c> 40098c2, <c>Gstr9.ReadTable9</c> (GSTR-9 Table 9 paid-in-cash) and
/// <c>GstQrmp.TaxCashDeposited</c> (the QRMP already-deposited / fixed-sum basis) summed every
/// <see cref="Company.GstChallans"/> row with no voucher check, and <see cref="GstDepositService.AvailableCash"/> plus
/// the Electronic Cash Ledger cells skipped an Optional deposit but not a Cancelled one.
///
/// <para>Fixture: a QUARTERLY Regular filer makes three Tax-head PMT-06 deposits in April 2025 — CGST ₹1,234.57 (kept
/// Regular), CGST ₹2,000.01 (cancelled by Alt+X's engine verb) and SGST ₹3,000.03 (marked Optional). Every assertion
/// is read off a book saved and re-loaded through a <b>fresh</b> <see cref="SqliteCompanyStore"/>: the GSTR-9 JSON
/// bytes, the realised QRMP <see cref="GstPmt06Suggestion"/>, the Electronic Cash Ledger view and the deposit
/// engine's own cell balance.</para>
/// </summary>
public sealed class GstChallanLivenessReloadTests
{
    private static readonly DateOnly FyFrom = new(2025, 4, 1);
    private static readonly DateOnly FyTo = new(2026, 3, 31);
    private static readonly DateOnly DepositDate = new(2025, 4, 15);
    private const string GstinOwn = "27AAPFU0939F1ZV";

    private const long LivePaisa = 123_457;       // ₹1,234.57 CGST, Regular
    private const long CancelledPaisa = 200_001;  // ₹2,000.01 CGST, cancelled
    private const long OptionalPaisa = 300_003;   // ₹3,000.03 SGST, Optional

    [Fact]
    public void Gstr9_table_9_paid_in_cash_counts_only_the_regular_deposit_on_a_reloaded_book()
    {
        var (c, _) = ReloadedBook();

        using var g9 = JsonDocument.Parse(GstReturnJson.Gstr9(c, FyFrom, FyTo));
        // main: 623,461 (all three challans).
        Assert.Equal(LivePaisa, g9.RootElement.GetProperty("tbl9_paid_in_cash_paisa").GetInt64());
    }

    [Fact]
    public void Qrmp_already_deposited_counts_only_the_regular_deposit_on_a_reloaded_book()
    {
        var (c, _) = ReloadedBook();

        var qrmp = GstQrmp.Build(c, FyFrom, FyTo);
        Assert.True(qrmp.Applicable);
        // April is Q1 month 1. main: ₹6,234.61.
        Assert.Equal(1_234.57m, qrmp.Quarters[0].Month1Pmt06.AlreadyDeposited.Amount);
    }

    [Fact]
    public void Electronic_cash_ledger_cells_and_available_cash_drop_the_cancelled_and_optional_deposits()
    {
        var (c, _) = ReloadedBook();

        var view = ElectronicLedgersView.Build(c, FyFrom, FyTo);
        // main: CGST/Tax 3,234.58 (the cancelled deposit counted); SGST/Tax surfaced at 0.00.
        var cell = Assert.Single(view.CashCells);
        Assert.Equal((GstTaxHead.Central, GstMinorHead.Tax), cell.Key);
        Assert.Equal(1_234.57m, cell.Value.Amount);
        // The cell agrees with the Electronic Cash Ledger's own book balance.
        Assert.Equal(1_234.57m, view.CashBalance.Amount);

        var deposit = new GstDepositService(c);
        Assert.Equal(1_234.57m, deposit.AvailableCash(GstTaxHead.Central, GstMinorHead.Tax).Amount); // main: 3,234.58
        Assert.Equal(0m, deposit.AvailableCash(GstTaxHead.State, GstMinorHead.Tax).Amount);
    }

    /// <summary>Ctrl+L's engine verb (<see cref="LedgerService.SetOptional"/> to Regular) on the RELOADED book brings
    /// the Optional deposit back into every reader — the exclusion is the voucher's state, not a lost challan.</summary>
    [Fact]
    public void Regularising_the_optional_deposit_on_the_reloaded_book_counts_it_everywhere()
    {
        var (c, optionalVoucherId) = ReloadedBook();
        new LedgerService(c).SetOptional(optionalVoucherId, false);
        c = Reload(c);

        using var g9 = JsonDocument.Parse(GstReturnJson.Gstr9(c, FyFrom, FyTo));
        Assert.Equal(LivePaisa + OptionalPaisa, g9.RootElement.GetProperty("tbl9_paid_in_cash_paisa").GetInt64());
        Assert.Equal(4_234.60m, GstQrmp.Build(c, FyFrom, FyTo).Quarters[0].Month1Pmt06.AlreadyDeposited.Amount);
        Assert.Equal(3_000.03m, new GstDepositService(c).AvailableCash(GstTaxHead.State, GstMinorHead.Tax).Amount);
        Assert.Equal(3_000.03m, ElectronicLedgersView.Build(c, FyFrom, FyTo).CashCells[(GstTaxHead.State, GstMinorHead.Tax)].Amount);
    }

    // ================================================================ fixture

    private static (Company Company, Guid OptionalVoucherId) ReloadedBook()
    {
        var c = CompanyFactory.CreateSeeded("Challan Liveness Co", FyFrom);
        new GstService(c).EnableGst(new GstConfig
        {
            HomeStateCode = "27", Gstin = GstinOwn, RegistrationType = GstRegistrationType.Regular,
            ApplicableFrom = FyFrom, Periodicity = GstReturnPeriodicity.Quarterly,
        });
        var bank = new Domain.Ledger(Guid.NewGuid(), "Challan Bank", c.FindGroupByName("Bank Accounts")!.Id,
            Money.FromRupees(50_000m), true);
        c.AddLedger(bank);

        var dep = new GstDepositService(c);
        dep.PostPmt06(GstTaxHead.Central, GstMinorHead.Tax, new Money(LivePaisa / 100m), bank, DepositDate,
            "25040000000001", "CIN0000000001");
        var (cancelled, _) = dep.PostPmt06(GstTaxHead.Central, GstMinorHead.Tax, new Money(CancelledPaisa / 100m), bank,
            DepositDate, "25040000000002", "CIN0000000002");
        var (optional, _) = dep.PostPmt06(GstTaxHead.State, GstMinorHead.Tax, new Money(OptionalPaisa / 100m), bank,
            DepositDate, "25040000000003", "CIN0000000003");

        var ledgers = new LedgerService(c);
        ledgers.Cancel(cancelled.Id);
        ledgers.SetOptional(optional.Id, true);

        var reloaded = Reload(c);
        // The shape survived the round trip: three challans, one cancelled and one Optional voucher.
        Assert.Equal(3, reloaded.GstChallans.Count);
        Assert.True(reloaded.FindVoucher(cancelled.Id)!.Cancelled);
        Assert.True(reloaded.FindVoucher(optional.Id)!.Optional);
        return (reloaded, optional.Id);
    }

    private static Company Reload(Company original)
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"apex-challan-liveness-{Guid.NewGuid():N}.db");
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
