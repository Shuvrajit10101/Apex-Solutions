using System;
using System.IO;
using System.Linq;
using Avalonia.Headless.XUnit;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Reports;
using Apex.Ledger.Services;
using Apex.Desktop.Services;
using Apex.Desktop.ViewModels;
using Microsoft.Data.Sqlite;
using Xunit;
using static Apex.Desktop.Tests.GstAnnualSectionsBook;

namespace Apex.Desktop.Tests;

/// <summary>
/// Wave 19 pd REVIEWER coverage (T2-212 (4), T2-230 (4)). Two claims of the track had no test that reddened when their
/// code was reverted: the GSTR-9 PRINT / EXPORT snapshot (<see cref="Gstr9ReportViewModel"/>) drawing 4D, 4E, 4F in the
/// form's order with a Table 7B line, and the electronic credit ledger's <i>Reversed</i> movement carrying a Rule 39 ISD
/// credit note. Both are read off a book RELOADED through a fresh <see cref="CompanyStorage"/> (odd paisa).
/// </summary>
public sealed class PdReviewerCoverageTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ApexPdRev_" + Guid.NewGuid().ToString("N"));
    private const string Name = "Pd Reviewer Co";

    public PdReviewerCoverageTests()
    {
        var c = CompanyFactory.CreateSeeded(Name, FyFrom);
        Fill(c);
        new CompanyStorage(_dir).Save(c);
        SqliteConnection.ClearAllPools();
    }

    public void Dispose()
    {
        try { SqliteConnection.ClearAllPools(); if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private Company Reload()
    {
        SqliteConnection.ClearAllPools();
        var s = new CompanyStorage(_dir);
        return s.Load(s.ListCompanies().Single(e => e.Name == Name));
    }

    private void PostIsdCreditNote()
    {
        var c = Reload();
        new GstIsdCreditService(c).PostCreditNote("REV-CN-1", new DateOnly(2025, 11, 3),
            new GstIsdCreditService.IsdCreditAmount(507, 509, 0, 0),
            c.FindLedgerByName("Head Office Account")!.Id, new DateOnly(2025, 11, 4));
        new CompanyStorage(_dir).Save(c);
    }

    /// <summary>R1: removing the Rule 39 arm of <c>ElectronicLedgersView.IsReversal</c> turns this red — the note's heads
    /// must be in the credit ledger's Reversed column, not only in its closing balance.</summary>
    [Fact]
    public void An_isd_credit_note_is_in_the_credit_ledgers_reversed_movement_on_a_reloaded_book()
    {
        var before = ElectronicLedgersView.Build(Reload(), FyFrom, FyTo);
        PostIsdCreditNote();
        var after = ElectronicLedgersView.Build(Reload(), FyFrom, FyTo);
        Assert.Equal(before.CreditReversedCgst.Amount + 5.07m, after.CreditReversedCgst.Amount);
        Assert.Equal(before.CreditReversedSgst.Amount + 5.09m, after.CreditReversedSgst.Amount);
        Assert.Equal(before.CreditCgst.Amount - 5.07m, after.CreditCgst.Amount);
        Assert.Equal(before.CreditSgst.Amount - 5.09m, after.CreditSgst.Amount);
        Assert.True(BalanceSheet.Build(Reload(), FyTo).Balanced);
    }

    /// <summary>R2: restoring <c>Gstr9ReportViewModel.cs</c> to its pre-track text turns this red — the GSTR-9 print /
    /// export snapshot draws 4D before 4F, and a 7B line with the note's total directly after rule 37.</summary>
    [AvaloniaFact]
    public void The_gstr9_print_snapshot_draws_4d_before_4f_and_a_7b_line_after_rule_37()
    {
        var c = Reload();
        c.FindLedgerByName("Surat Buyer")!.PartyGst!.PartyType = GstPartyType.Sez;
        var bank = new Apex.Ledger.Domain.Ledger(Guid.NewGuid(), "Advance Bank", c.FindGroupByName("Bank Accounts")!.Id, Money.Zero, true);
        c.AddLedger(bank);
        var pune = c.FindLedgerByName("Pune Buyer")!;
        var receiptId = Guid.NewGuid();
        var posting = new AdvanceReceiptService(c).BuildAdvanceReceipt(receiptId, true, new Money(2_345.67m), 1800, false, Maharashtra);
        var gross = 2_345.67m + posting.AdvanceTax.Amount;
        new LedgerService(c).Post(new Voucher(receiptId, c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Receipt).Id,
            new DateOnly(2025, 10, 20),
            new EntryLine[] { new(bank.Id, new Money(gross), DrCr.Debit), new(pune.Id, new Money(gross), DrCr.Credit) }
                .Concat(posting.TaxLines).ToList(), partyId: pune.Id));
        new CompanyStorage(_dir).Save(c);
        PostIsdCreditNote();

        var labels = new Gstr9ReportViewModel(Reload()).ToMasterListSnapshot().Rows.Select(r => r[0]).ToList();
        var d = labels.FindIndex(l => l.StartsWith("4D ", StringComparison.Ordinal));
        var e = labels.FindIndex(l => l.StartsWith("4E ", StringComparison.Ordinal));
        var f = labels.FindIndex(l => l.StartsWith("4F ", StringComparison.Ordinal));
        Assert.True(d >= 0 && f >= 0, string.Join(" / ", labels));
        Assert.True(d < f, $"4D at {d} is drawn after 4F at {f}.");
        if (e >= 0) Assert.True(e < f, $"4E at {e} is drawn after 4F at {f}.");
        var rows = new Gstr9ReportViewModel(Reload()).ToMasterListSnapshot().Rows;
        var r37 = rows.ToList().FindIndex(r => r[0] == "7  ITC reversed — rule 37");
        Assert.True(r37 >= 0);
        Assert.Equal("7B  ITC reversed — rule 39 (ISD credit notes)", rows[r37 + 1][0]);
        Assert.Equal("10.16", rows[r37 + 1][1]);
    }
}
