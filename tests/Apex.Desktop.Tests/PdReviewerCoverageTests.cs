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

    /// <summary>R5: removing the Rule 39 arm of <c>Gstr3b.Table4bBucketOf</c> turns this red. The ISD credit note is
    /// reversed in GSTR-3B 4(B)(2) (GST portal GSTR-2B advisory, Part B Section I: credit notes filed in "GSTR-1/IFF,
    /// GSTR-5 and 6" — "Such credit shall be reversed under Table 4(B)(2) of FORM GSTR-3B."), so 4(C) moves exactly as
    /// the electronic credit ledger does, and the filed 3B JSON carries it. November's return, reloaded book.</summary>
    [Fact]
    public void An_isd_credit_note_is_reversed_in_gstr3b_4b2_and_4c_moves_with_the_credit_ledger()
    {
        var nov = (From: new DateOnly(2025, 11, 1), To: new DateOnly(2025, 11, 30));
        var b0 = Gstr3b.Build(Reload(), nov.From, nov.To, GstRegistration.PrimaryId);
        var el0 = ElectronicLedgersView.Build(Reload(), FyFrom, FyTo);
        PostIsdCreditNote();
        var c = Reload();
        var b = Gstr3b.Build(c, nov.From, nov.To, GstRegistration.PrimaryId);
        var el = ElectronicLedgersView.Build(c, FyFrom, FyTo);
        Assert.Equal(b0.ItcReversed4B2Cgst.Amount + 5.07m, b.ItcReversed4B2Cgst.Amount);
        Assert.Equal(b0.ItcReversed4B2Sgst.Amount + 5.09m, b.ItcReversed4B2Sgst.Amount);
        Assert.Equal(b0.ItcReversed4B1Cgst.Amount, b.ItcReversed4B1Cgst.Amount);
        Assert.Equal(b0.Itc4A4IsdCgst.Amount, b.Itc4A4IsdCgst.Amount);
        Assert.Equal(el.CreditCgst.Amount - el0.CreditCgst.Amount, b.NetItcAvailableCgst.Amount - b0.NetItcAvailableCgst.Amount);
        Assert.Equal(el.CreditSgst.Amount - el0.CreditSgst.Amount, b.NetItcAvailableSgst.Amount - b0.NetItcAvailableSgst.Amount);
        var json = System.Text.Encoding.UTF8.GetString(GstReturnJsonOf(c, nov));
        Assert.Contains($"\"tbl4b2_camt_paisa\": {(long)(b.ItcReversed4B2Cgst.Amount * 100)}", json);
        Assert.Contains($"\"tbl4b2_samt_paisa\": {(long)(b.ItcReversed4B2Sgst.Amount * 100)}", json);
        Assert.Equal(507L, (long)((b.ItcReversed4B2Cgst.Amount - b0.ItcReversed4B2Cgst.Amount) * 100));
    }

    private static byte[] GstReturnJsonOf(Company c, (DateOnly From, DateOnly To) p) =>
        Apex.Ledger.Io.GstReturnJson.Gstr3b(c, p.From, p.To, GstRegistration.PrimaryId);

    /// <summary>R6: dropping the <c>IsItemInvoice</c> guard of the import-of-goods default turns this red. The vendor's
    /// "Import of goods" row needs "Type of Supply: Goods in ledger or journal voucher" as well as the SEZ / overseas party
    /// (<c>help.tallysolutions.com/tally-prime/india-gst/gst-annual-computation-tally/</c>, read by content 2026-12-23): an
    /// accounting (service) invoice from an SEZ unit is NOT defaulted; the item invoice from the same party is.</summary>
    [AvaloniaFact]
    public void The_import_box_defaults_on_an_sez_item_invoice_but_not_on_an_sez_service_invoice()
    {
        var seed = Reload();
        seed.AddLedger(new Apex.Ledger.Domain.Ledger(Guid.NewGuid(), "SEZ Unit Supplier",
            seed.FindGroupByName("Sundry Creditors")!.Id, Money.Zero, false)
        {
            PartyGst = new PartyGstDetails
            {
                RegistrationType = GstRegistrationType.Regular, StateCode = Maharashtra, PartyType = GstPartyType.Sez,
                Gstin = GstinFor(Maharashtra, "AAACS1234K"),
            },
        });
        new CompanyStorage(_dir).Save(seed);
        SqliteConnection.ClearAllPools();

        var vm = new MainWindowViewModel(new CompanyStorage(_dir));
        vm.ShowCompanySelect();
        for (var i = 0; i < vm.Menu.Count + 2 && vm.Company is null; i++)
        {
            if (vm.Menu[vm.SelectedIndex].Label == Name) vm.Menu[vm.SelectedIndex].Activate();
            else vm.MoveDown();
        }
        Assert.NotNull(vm.Company);

        vm.OpenVoucher(VoucherBaseType.Purchase);
        var entry = vm.VoucherEntry!;
        for (var i = 0; i < 4 && !entry.IsAccountingInvoice; i++) entry.ChangeMode();
        Assert.True(entry.IsAccountingInvoice);
        Assert.True(entry.ShowImportOfGoods);
        entry.SelectedParty = entry.Parties.Single(p => p.Ledger?.Name == "SEZ Unit Supplier");
        Assert.False(entry.IsImportOfGoods, "A service invoice from an SEZ unit was defaulted to an import of goods.");

        vm.OpenVoucher(VoucherBaseType.Purchase);
        entry = vm.VoucherEntry!;
        for (var i = 0; i < 4 && !entry.IsItemInvoice; i++) entry.ChangeMode();
        Assert.True(entry.IsItemInvoice);
        entry.SelectedParty = entry.Parties.Single(p => p.Ledger?.Name == "SEZ Unit Supplier");
        Assert.True(entry.IsImportOfGoods, "An item invoice from an SEZ unit did not default the import-of-goods box.");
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
