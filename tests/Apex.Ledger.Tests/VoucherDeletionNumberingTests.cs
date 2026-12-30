using System;
using System.Collections.Generic;
using System.Linq;
using Apex.Ledger.Domain;
using Apex.Ledger.Reports;
using Apex.Ledger.Services;
using Xunit;
using DomainLedger = Apex.Ledger.Domain.Ledger;

namespace Apex.Ledger.Tests;

/// <summary>
/// Census rows 5.3 and 5.5, the deletion half of the vendor's <i>"Numbering behaviour on the
/// insertion/deletion"</i>: <see cref="VoucherDeletionNumbering"/>, as <see cref="LedgerService.Delete"/> and
/// <see cref="InventoryPostingService.Delete"/> apply it.
///
/// <para><b>Fidelity (R7, ruling 14).</b> <c>help.tallysolutions.com/use-voucher-numbering-methods/</c>, last
/// updated 2026-11-20, opened by content on 2026-12-26. <i>Renumber Vouchers</i>: <i>"Example: If the sequence
/// is 1, 2, 3 and voucher 2 is deleted, the remaining vouchers are renumbered as 1, 2."</i> <i>Retain Original
/// Voucher No.</i>: <i>"Deleting voucher 2 from the sequence 1, 2, 3 will result in a sequence of 1, 3."</i> The
/// first two tests are those two sentences. The setting is described under <i>Automatic</i> and <i>Multi-User
/// Auto</i> and under no other method.</para>
///
/// <para><b>What is read.</b> The Day Book (<see cref="DayBook.Build"/>) after the deletion: which document
/// carries which number. Each voucher is posted through the real engine with a narration, and the narration is
/// what identifies the document afterwards, so "the voucher that was number 3 is now number 2" is asserted and
/// not merely "some voucher is numbered 2".</para>
///
/// <para><b>Ours, where the page is silent</b> (<c>docs/invented-vs-cloned.md</c> IV-689 to IV-692): the movers
/// are chosen by number, a filed document among them refuses the deletion, and the internal replace verb
/// renumbers nothing. Each has a test below that says so in its own summary.</para>
/// </summary>
public sealed class VoucherDeletionNumberingTests
{
    private static readonly DateOnly FyStart = new(2024, 4, 1);
    private static readonly DateOnly FyEnd = new(2025, 3, 31);

    private static Company Seed() => CompanyFactory.CreateSeeded("Delete Numbering Co", FyStart, FyStart);

    private static DomainLedger Ledger(Company c, string name, string group, bool debit)
    {
        if (c.FindLedgerByName(name) is { } existing) return existing;
        var l = new DomainLedger(Guid.NewGuid(), name, c.FindGroupByName(group)!.Id, Money.Zero, debit);
        c.AddLedger(l);
        return l;
    }

    /// <summary>Posts a balanced voucher of <paramref name="type"/> through the real engine. The narration is
    /// the document's identity in every assertion.</summary>
    private static Voucher Post(Company c, VoucherType type, DateOnly on, string narration, int number = 0)
    {
        var party = Ledger(c, "Acme Traders", "Sundry Debtors", debit: true);
        var income = Ledger(c, "Sales", "Sales Accounts", debit: false);
        var v = new Voucher(Guid.NewGuid(), type.Id, on, new[]
        {
            new EntryLine(party.Id, Money.FromRupees(1000m), DrCr.Debit),
            new EntryLine(income.Id, Money.FromRupees(1000m), DrCr.Credit),
        }, number: number, narration: narration);
        new LedgerService(c).Post(v);
        return v;
    }

    private static VoucherType JournalWith(Company c, NumberingMethod method, bool retain = false)
    {
        var journal = c.FindVoucherTypeByName("Journal")!;
        journal.Numbering = method;
        journal.RetainOriginalVoucherNo = retain;
        return journal;
    }

    /// <summary>"narration=number" for every Day Book row of <paramref name="type"/>, in Day Book order.</summary>
    private static string[] DayBookOf(Company c, VoucherType type) =>
        DayBook.Build(c, FyStart, FyEnd, type.Id)
               .Select(r => $"{r.Narration}={r.Number}")
               .ToArray();

    private static void AttachGeneratedIrn(Company c, Guid voucherId) =>
        c.AddEInvoiceRecord(EInvoiceRecord.Rehydrate(
            Guid.NewGuid(), voucherId, "DOC", EInvoiceStatus.Generated,
            irn: new string('a', 64), ackNo: "112400000000001", ackDate: FyStart,
            signedQr: "qr", signedJson: null, cancelledOn: null, cancelReasonCode: null));

    // ============================================================ the vendor's two examples

    /// <summary>
    /// The vendor's <i>Renumber Vouchers</i> example: <i>"If the sequence is 1, 2, 3 and voucher 2 is deleted,
    /// the remaining vouchers are renumbered as 1, 2."</i> The document that was 3 is the one that becomes 2.
    /// </summary>
    [Fact]
    public void Renumber_Vouchers_one_two_three_less_two_becomes_one_two()
    {
        var c = Seed();
        var type = JournalWith(c, NumberingMethod.Automatic);
        var a = Post(c, type, FyStart.AddDays(1), "A");
        var b = Post(c, type, FyStart.AddDays(2), "B");
        var d = Post(c, type, FyStart.AddDays(3), "C");
        Assert.Equal(new[] { "A=1", "B=2", "C=3" }, DayBookOf(c, type));

        new LedgerService(c).Delete(b.Id);

        Assert.Equal(new[] { "A=1", "C=2" }, DayBookOf(c, type));
        Assert.Equal(1, a.Number);
        Assert.Equal(2, d.Number);
    }

    /// <summary>
    /// The vendor's <i>Retain Original Voucher No.</i> example: <i>"Deleting voucher 2 from the sequence 1, 2, 3
    /// will result in a sequence of 1, 3."</i>
    /// </summary>
    [Fact]
    public void Retain_Original_Voucher_No_one_two_three_less_two_stays_one_three()
    {
        var c = Seed();
        var type = JournalWith(c, NumberingMethod.Automatic, retain: true);
        Post(c, type, FyStart.AddDays(1), "A");
        var b = Post(c, type, FyStart.AddDays(2), "B");
        Post(c, type, FyStart.AddDays(3), "C");

        new LedgerService(c).Delete(b.Id);

        Assert.Equal(new[] { "A=1", "C=3" }, DayBookOf(c, type));
    }

    /// <summary>
    /// A longer series: deleting 2 of 1..6 leaves 1..5, every later document down by exactly one, no duplicate
    /// and no gap, and the documents below the deleted one untouched.
    /// </summary>
    [Fact]
    public void Renumber_Vouchers_moves_every_higher_number_down_by_one_and_nothing_else()
    {
        var c = Seed();
        var type = JournalWith(c, NumberingMethod.Automatic);
        var posted = Enumerable.Range(1, 6)
            .Select(i => Post(c, type, FyStart.AddDays(i), "D" + i))
            .ToList();

        var plan = VoucherDeletionNumbering.Plan(c, posted[1]);
        Assert.True(plan.IsAllowed);
        Assert.Equal(
            new[] { (3, 2), (4, 3), (5, 4), (6, 5) },
            plan.Renumbers.Select(r => (r.From, r.To)).ToArray());
        // Planning mutates nothing.
        Assert.Equal(new[] { "D1=1", "D2=2", "D3=3", "D4=4", "D5=5", "D6=6" }, DayBookOf(c, type));

        new LedgerService(c).Delete(posted[1].Id);

        Assert.Equal(new[] { "D1=1", "D3=2", "D4=3", "D5=4", "D6=5" }, DayBookOf(c, type));
        // The next post continues the closed series.
        Assert.Equal(6, Post(c, type, FyStart.AddDays(9), "D7").Number);
    }

    /// <summary>The page offers the same pair under <i>Multi-User Auto</i>.</summary>
    [Theory]
    [InlineData(false, new[] { "A=1", "C=2" })]
    [InlineData(true, new[] { "A=1", "C=3" })]
    public void MultiUserAuto_honours_the_switch_exactly_as_Automatic_does(bool retain, string[] expected)
    {
        var c = Seed();
        var type = JournalWith(c, NumberingMethod.MultiUserAuto, retain);
        Post(c, type, FyStart.AddDays(1), "A");
        var b = Post(c, type, FyStart.AddDays(2), "B");
        Post(c, type, FyStart.AddDays(3), "C");

        new LedgerService(c).Delete(b.Id);

        Assert.Equal(expected, DayBookOf(c, type));
    }

    // ============================================================ the methods the page does not offer it under

    /// <summary>
    /// <i>Automatic (Manual Override)</i> and <i>Manual</i> carry numbers but the page's sections for them do not
    /// mention the insertion/deletion behaviour, so a deletion moves nothing under either, whatever the flag says.
    /// </summary>
    [Theory]
    [InlineData(NumberingMethod.AutomaticManualOverride, false)]
    [InlineData(NumberingMethod.AutomaticManualOverride, true)]
    [InlineData(NumberingMethod.Manual, false)]
    [InlineData(NumberingMethod.Manual, true)]
    public void The_other_numbered_methods_renumber_nothing_on_deletion(NumberingMethod method, bool retain)
    {
        var c = Seed();
        var type = JournalWith(c, method, retain);
        Post(c, type, FyStart.AddDays(1), "A", number: 1);
        var b = Post(c, type, FyStart.AddDays(2), "B", number: 2);
        Post(c, type, FyStart.AddDays(3), "C", number: 3);

        Assert.Empty(VoucherDeletionNumbering.Plan(c, b).Renumbers);
        new LedgerService(c).Delete(b.Id);

        Assert.Equal(new[] { "A=1", "C=3" }, DayBookOf(c, type));
    }

    /// <summary><i>None</i> assigns no numbers, so there is nothing to renumber.</summary>
    [Fact]
    public void None_has_no_numbers_to_move()
    {
        var c = Seed();
        var type = JournalWith(c, NumberingMethod.None);
        Post(c, type, FyStart.AddDays(1), "A");
        var b = Post(c, type, FyStart.AddDays(2), "B");
        Post(c, type, FyStart.AddDays(3), "C");

        new LedgerService(c).Delete(b.Id);

        Assert.Equal(new[] { "A=0", "C=0" }, DayBookOf(c, type));
    }

    // ============================================================ scope: the type, and only the type

    /// <summary>Deleting a Journal moves no Receipt, and deleting a Receipt moves no Journal.</summary>
    [Fact]
    public void Another_types_numbers_are_never_touched()
    {
        var c = Seed();
        var journal = JournalWith(c, NumberingMethod.Automatic);
        var receipt = c.FindVoucherTypeByName("Receipt")!;
        receipt.Numbering = NumberingMethod.Automatic;

        Post(c, journal, FyStart.AddDays(1), "J1");
        var j2 = Post(c, journal, FyStart.AddDays(2), "J2");
        Post(c, journal, FyStart.AddDays(3), "J3");
        var cash = c.FindLedgerByName("Cash")!;
        var party = Ledger(c, "Acme Traders", "Sundry Debtors", debit: true);
        for (var i = 1; i <= 3; i++)
            new LedgerService(c).Post(new Voucher(Guid.NewGuid(), receipt.Id, FyStart.AddDays(i), new[]
            {
                new EntryLine(cash.Id, Money.FromRupees(10m), DrCr.Debit),
                new EntryLine(party.Id, Money.FromRupees(10m), DrCr.Credit),
            }, narration: "R" + i));

        new LedgerService(c).Delete(j2.Id);

        Assert.Equal(new[] { "J1=1", "J3=2" }, DayBookOf(c, journal));
        Assert.Equal(new[] { "R1=1", "R2=2", "R3=3" }, DayBookOf(c, receipt));
    }

    // ============================================================ ours: the freeze (IV-690)

    /// <summary>
    /// OURS (the page says nothing about filed documents). A deletion that would renumber a voucher carrying a
    /// generated IRN is refused before anything is removed: the voucher is still in the Day Book, every number is
    /// where it was, and no Delete entry was written to the edit log. The pre-ask the shell runs before its Y/N
    /// question refuses with the same sentence.
    /// </summary>
    [Fact]
    public void A_deletion_that_would_renumber_a_filed_document_is_refused_and_removes_nothing()
    {
        var c = Seed();
        var type = JournalWith(c, NumberingMethod.Automatic);
        Post(c, type, FyStart.AddDays(1), "A");
        var b = Post(c, type, FyStart.AddDays(2), "B");
        var filed = Post(c, type, FyStart.AddDays(3), "C");
        AttachGeneratedIrn(c, filed.Id);
        var logBefore = c.VoucherEditLog.Count;

        var plan = VoucherDeletionNumbering.Plan(c, b);
        Assert.False(plan.IsAllowed);
        Assert.Equal(VoucherDeletionNumbering.FiledDocumentRefusal, plan.Refusal);
        Assert.Empty(plan.Renumbers);

        var preAsk = Assert.Throws<InvalidOperationException>(
            () => MasterDeletionRules.EnsureVoucherDeletable(c, b));
        Assert.Contains(VoucherDeletionNumbering.FiledDocumentRefusal, preAsk.Message);
        Assert.Contains("Alt+X", preAsk.Message);

        var act = Assert.Throws<InvalidOperationException>(() => new LedgerService(c).Delete(b.Id));
        Assert.Contains(VoucherDeletionNumbering.FiledDocumentRefusal, act.Message);

        Assert.Equal(new[] { "A=1", "B=2", "C=3" }, DayBookOf(c, type));
        Assert.Equal(logBefore, c.VoucherEditLog.Count);

        // A caller that ignores IsAllowed fails loudly and moves nothing.
        Assert.Throws<InvalidOperationException>(() => VoucherDeletionNumbering.Apply(c, plan));
        Assert.Equal(3, filed.Number);
    }

    /// <summary>
    /// The freeze is scoped to the vouchers that would MOVE. A filed document numbered below the deleted one is
    /// not renumbered, so the deletion proceeds and the filed number is unchanged.
    /// </summary>
    [Fact]
    public void A_filed_document_below_the_deleted_number_does_not_block_and_keeps_its_number()
    {
        var c = Seed();
        var type = JournalWith(c, NumberingMethod.Automatic);
        var filed = Post(c, type, FyStart.AddDays(1), "A");
        var b = Post(c, type, FyStart.AddDays(2), "B");
        Post(c, type, FyStart.AddDays(3), "C");
        AttachGeneratedIrn(c, filed.Id);

        MasterDeletionRules.EnsureVoucherDeletable(c, b);
        new LedgerService(c).Delete(b.Id);

        Assert.Equal(new[] { "A=1", "C=2" }, DayBookOf(c, type));
    }

    /// <summary>
    /// Under <i>Retain Original Voucher No.</i> nothing would move, so a filed document above the deleted one
    /// freezes nothing.
    /// </summary>
    [Fact]
    public void Retain_never_meets_the_freeze_because_nothing_moves()
    {
        var c = Seed();
        var type = JournalWith(c, NumberingMethod.Automatic, retain: true);
        Post(c, type, FyStart.AddDays(1), "A");
        var b = Post(c, type, FyStart.AddDays(2), "B");
        var filed = Post(c, type, FyStart.AddDays(3), "C");
        AttachGeneratedIrn(c, filed.Id);

        MasterDeletionRules.EnsureVoucherDeletable(c, b);
        new LedgerService(c).Delete(b.Id);

        Assert.Equal(new[] { "A=1", "C=3" }, DayBookOf(c, type));
    }

    // ============================================================ ours: selection by number (IV-689)

    /// <summary>
    /// OURS (the page gives a three-voucher example and no rule for a series out of date order). The movers are
    /// every HIGHER NUMBER of the type, wherever they are dated. Here number 3 is dated before number 2; deleting
    /// number 1 moves both down, and the series is 1, 2 with no duplicate.
    /// </summary>
    [Fact]
    public void The_movers_are_chosen_by_number_not_by_date()
    {
        var c = Seed();
        var type = JournalWith(c, NumberingMethod.Automatic);
        var first = Post(c, type, FyStart.AddDays(1), "first");
        Post(c, type, FyStart.AddDays(9), "late");       // number 2, dated day 9
        Post(c, type, FyStart.AddDays(5), "backdated");  // number 3, dated day 5

        new LedgerService(c).Delete(first.Id);

        Assert.Equal(new[] { "backdated=2", "late=1" }, DayBookOf(c, type));
    }

    /// <summary>
    /// If another voucher of the type also holds the deleted number, removing one of the two leaves no gap, so
    /// nothing moves. Moving the higher numbers down would create a second duplicate.
    /// </summary>
    [Fact]
    public void A_number_another_voucher_also_holds_leaves_no_gap_to_close()
    {
        var c = Seed();
        var type = JournalWith(c, NumberingMethod.AutomaticManualOverride);
        Post(c, type, FyStart.AddDays(1), "A", number: 1);
        var b = Post(c, type, FyStart.AddDays(2), "B", number: 2);
        Post(c, type, FyStart.AddDays(3), "B-twin", number: 2);
        Post(c, type, FyStart.AddDays(4), "C", number: 3);
        type.Numbering = NumberingMethod.Automatic;

        Assert.Empty(VoucherDeletionNumbering.Plan(c, b).Renumbers);
        new LedgerService(c).Delete(b.Id);

        Assert.Equal(new[] { "A=1", "B-twin=2", "C=3" }, DayBookOf(c, type));
    }

    // ============================================================ the highest number

    /// <summary>
    /// Deleting the highest number moves nothing. Under <i>Renumber Vouchers</i> the series is 1..n-1 again and
    /// the next post takes n. The page does not state the next number; this is the consequence of a contiguous
    /// series numbered <c>max + 1</c> (IV-691).
    /// </summary>
    [Fact]
    public void Deleting_the_highest_number_moves_nothing_and_the_renumbered_series_continues_from_it()
    {
        var c = Seed();
        var type = JournalWith(c, NumberingMethod.Automatic);
        Post(c, type, FyStart.AddDays(1), "A");
        Post(c, type, FyStart.AddDays(2), "B");
        var top = Post(c, type, FyStart.AddDays(3), "C");

        Assert.Empty(VoucherDeletionNumbering.Plan(c, top).Renumbers);
        new LedgerService(c).Delete(top.Id);
        Assert.Equal(new[] { "A=1", "B=2" }, DayBookOf(c, type));

        Post(c, type, FyStart.AddDays(4), "D");
        Assert.Equal(new[] { "A=1", "B=2", "D=3" }, DayBookOf(c, type));
    }

    // ============================================================ the stock and order aggregate

    private static (Guid Item, Guid Godown) SeedStock(Company c)
    {
        var inv = new InventoryService(c);
        var unit = inv.CreateSimpleUnit("Nos", "Numbers");
        var group = c.FindStockGroupByName("Primary") ?? inv.CreateStockGroup("Primary");
        var item = inv.CreateStockItem("Widget", group.Id, unit.Id);
        return (item.Id, c.MainLocation!.Id);
    }

    private static InventoryVoucher Receive(Company c, VoucherType type, (Guid Item, Guid Godown) s, int day, string narration)
    {
        var v = new InventoryVoucher(
            Guid.NewGuid(), type.Id, FyStart.AddDays(day),
            new[] { new InventoryAllocation(s.Item, s.Godown, 10m, StockDirection.Inward, Money.FromRupees(50m)) },
            narration: narration);
        new InventoryPostingService(c).Post(v);
        return v;
    }

    /// <summary>
    /// The stock and order aggregate honours the same switch through <see cref="InventoryPostingService.Delete"/>:
    /// Receipt Notes 1, 2, 3 less 2 become 1, 2 under <i>Renumber Vouchers</i> and stay 1, 3 under <i>Retain
    /// Original Voucher No.</i>, and an accounting type's numbers are untouched.
    /// </summary>
    [Theory]
    [InlineData(false, new[] { "A=1", "C=2" })]
    [InlineData(true, new[] { "A=1", "C=3" })]
    public void A_stock_voucher_deletion_honours_the_switch(bool retain, string[] expected)
    {
        var c = Seed();
        var journal = JournalWith(c, NumberingMethod.Automatic);
        Post(c, journal, FyStart.AddDays(1), "J1");
        Post(c, journal, FyStart.AddDays(2), "J2");
        Post(c, journal, FyStart.AddDays(3), "J3");

        var note = c.FindVoucherTypeByName("Receipt Note")!;
        note.Numbering = NumberingMethod.Automatic;
        note.RetainOriginalVoucherNo = retain;
        var stock = SeedStock(c);
        Receive(c, note, stock, 1, "A");
        var b = Receive(c, note, stock, 2, "B");
        Receive(c, note, stock, 3, "C");
        Assert.Equal(new[] { "A=1", "B=2", "C=3" }, DayBookOf(c, note));

        new InventoryPostingService(c).EnsureDeletable(b.Id);
        new InventoryPostingService(c).Delete(b.Id);

        Assert.Equal(expected, DayBookOf(c, note));
        Assert.Equal(new[] { "J1=1", "J2=2", "J3=3" }, DayBookOf(c, journal));
    }

    /// <summary>
    /// OURS, as on the accounting side: a stock voucher deletion that would renumber one carrying a generated
    /// e-Way Bill is refused by the pre-ask and by the act, and removes nothing.
    /// </summary>
    [Fact]
    public void A_stock_voucher_deletion_that_would_renumber_a_filed_document_is_refused()
    {
        var c = Seed();
        var note = c.FindVoucherTypeByName("Receipt Note")!;
        note.Numbering = NumberingMethod.Automatic;
        var stock = SeedStock(c);
        Receive(c, note, stock, 1, "A");
        var b = Receive(c, note, stock, 2, "B");
        var filed = Receive(c, note, stock, 3, "C");
        AttachGeneratedIrn(c, filed.Id);
        Assert.True(MasterDeletionRules.IsFiledStatutoryDocument(c, filed.Id));

        var preAsk = Assert.Throws<InvalidOperationException>(
            () => new InventoryPostingService(c).EnsureDeletable(b.Id));
        Assert.Contains(VoucherDeletionNumbering.FiledDocumentRefusal, preAsk.Message);
        var act = Assert.Throws<InvalidOperationException>(() => new InventoryPostingService(c).Delete(b.Id));
        Assert.Contains(VoucherDeletionNumbering.FiledDocumentRefusal, act.Message);

        Assert.Equal(new[] { "A=1", "B=2", "C=3" }, DayBookOf(c, note));
    }

    // ============================================================ ours: the internal replace verb (IV-692)

    /// <summary>
    /// OURS. <c>LedgerService.DeleteForReplacement</c> is what the GST set-off re-run uses to withdraw the journal
    /// it is about to post again. It is not an operator's deletion and renumbers nothing, so that path numbers
    /// exactly as it did before the deletion half of the switch was built.
    /// </summary>
    [Fact]
    public void The_internal_replace_verb_renumbers_nothing()
    {
        var c = Seed();
        var type = JournalWith(c, NumberingMethod.Automatic);
        Post(c, type, FyStart.AddDays(1), "A");
        var b = Post(c, type, FyStart.AddDays(2), "B");
        Post(c, type, FyStart.AddDays(3), "C");

        new LedgerService(c).DeleteForReplacement(b.Id);

        Assert.Equal(new[] { "A=1", "C=3" }, DayBookOf(c, type));
    }

    // ============================================================ ours: a note's original-invoice reference (IV-692)

    /// <summary>A note voucher of another type, linked to <paramref name="original"/> by id and by its number as text.</summary>
    private static GstCreditDebitNoteLink LinkNoteTo(Company c, Voucher original, string storedNumber)
    {
        var receipt = c.FindVoucherTypeByName("Receipt")!;
        var cash = c.FindLedgerByName("Cash")!;
        var party = Ledger(c, "Acme Traders", "Sundry Debtors", debit: true);
        var note = new Voucher(Guid.NewGuid(), receipt.Id, original.Date.AddDays(20), new[]
        {
            new EntryLine(cash.Id, Money.FromRupees(10m), DrCr.Debit),
            new EntryLine(party.Id, Money.FromRupees(10m), DrCr.Credit),
        }, narration: "note");
        new LedgerService(c).Post(note);
        var link = new GstCreditDebitNoteLink(
            Guid.NewGuid(), note.Id, CdnType.Credit, original.Id, storedNumber, original.Date, "01");
        c.AddCreditDebitNoteLink(link);
        return link;
    }

    /// <summary>
    /// OURS. A credit note stores the number of its original invoice as text, and GSTR-1 Table 9B reports that
    /// text (<c>Gstr1</c> copies <c>GstCreditDebitNoteLink.OriginalInvoiceNumber</c> onto the row). When a
    /// deletion renumbers the original from 3 to 2, the stored text becomes 2: the note still names its own
    /// original. A text the operator typed
    /// that is not the invoice's number is left exactly as typed.
    /// </summary>
    [Fact]
    public void A_deletion_that_renumbers_an_invoice_carries_the_notes_that_name_it()
    {
        var c = Seed();
        var type = JournalWith(c, NumberingMethod.Automatic);
        Post(c, type, FyStart.AddDays(1), "A");
        var b = Post(c, type, FyStart.AddDays(2), "B");
        var original = Post(c, type, FyStart.AddDays(3), "C");
        var byNumber = LinkNoteTo(c, original, c.FormatVoucherNumber(original));
        var typed = LinkNoteTo(c, original, "EXT-9");
        Assert.Equal("3", byNumber.OriginalInvoiceNumber);
        var order = c.CreditDebitNoteLinks.Select(l => l.Id).ToArray();

        new LedgerService(c).Delete(b.Id);

        Assert.Equal(2, original.Number);
        var carried = c.CreditDebitNoteLinks.Single(l => l.Id == byNumber.Id);
        Assert.Equal("2", carried.OriginalInvoiceNumber);
        Assert.Equal(c.FormatVoucherNumber(original), carried.OriginalInvoiceNumber);
        Assert.Equal(original.Id, carried.OriginalInvoiceVoucherId);
        Assert.Equal(byNumber.CdnVoucherId, carried.CdnVoucherId);
        Assert.Equal(byNumber.OriginalInvoiceDate, carried.OriginalInvoiceDate);
        Assert.Equal("EXT-9", c.CreditDebitNoteLinks.Single(l => l.Id == typed.Id).OriginalInvoiceNumber);
        Assert.Equal(order, c.CreditDebitNoteLinks.Select(l => l.Id).ToArray());
    }

    /// <summary>
    /// The same carry on the INSERT path, which shares the writer. Before wave 21 an insertion above an invoice
    /// moved it from 3 to 4 and left its credit note naming 3, the number the invoice below it had just taken.
    /// </summary>
    [Fact]
    public void An_insertion_that_renumbers_an_invoice_carries_the_notes_that_name_it()
    {
        var c = Seed();
        var type = JournalWith(c, NumberingMethod.Automatic);
        Post(c, type, FyStart.AddDays(1), "A");
        var b = Post(c, type, FyStart.AddDays(2), "B");
        var original = Post(c, type, FyStart.AddDays(3), "C");
        var link = LinkNoteTo(c, original, c.FormatVoucherNumber(original));

        var plan = VoucherInsertion.Plan(c, type, anchor: b);
        Assert.True(plan.IsAllowed);
        VoucherInsertion.Apply(c, plan);

        Assert.Equal(4, original.Number);
        Assert.Equal("4", c.CreditDebitNoteLinks.Single(l => l.Id == link.Id).OriginalInvoiceNumber);
    }
}
