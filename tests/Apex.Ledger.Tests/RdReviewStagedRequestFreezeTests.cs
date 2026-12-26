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
/// Wave 21 review of track rd, finding F1: <b>a renumbering must not reach a voucher that carries a STAGED
/// e-invoice or e-Way Bill request.</b>
///
/// <para><b>The defect these pin.</b> A staged record stores the document number it was staged under
/// (<c>EInvoiceRecord.DocumentNumberUpper</c>) and nothing rewrites it. Once Alt+D honoured the vendor's
/// <i>Renumber Vouchers</i> behaviour, deleting an earlier invoice moved a staged invoice down by one and left its
/// record naming the old number. <c>Company.HasEInvoiceDocumentNumber</c> counts every record at any status, so
/// <c>EInvoiceService.PrepareRecord</c> then refused the invoice that had inherited that number with <i>"Document
/// number '3' is already used by an e-invoice record and cannot be reused"</i>, and no screen could clear it: a
/// covered invoice that could never be e-invoiced. Measured on the reviewed head before the fix
/// (Sales 1, 2, 3 staged, 4; delete 2).</para>
///
/// <para><b>The rule.</b> Both renumbering planners refuse when a voucher that would MOVE carries such a record
/// (<see cref="MasterDeletionRules.HoldsStagedPortalRequest"/>), each with its own sentence. A filed document in
/// the range is still the diagnosis read first. Ours: the vendor's page
/// (<c>help.tallysolutions.com/use-voucher-numbering-methods/</c>, opened by content 2026-12-26) says nothing
/// about e-invoices or e-Way Bills under renumbering.</para>
///
/// <para><b>What is read.</b> The refusal sentence the operator is shown, the Day Book after the refused act, and
/// what the e-invoice engine then answers for the invoice that would have inherited the number.</para>
/// </summary>
public sealed class RdReviewStagedRequestFreezeTests
{
    private static readonly DateOnly Fy = new(2025, 4, 1);
    private static readonly DateOnly FyEnd = new(2026, 3, 31);
    private const string Gstin = "27AAPFU0939F1ZV";

    private sealed record Book(
        Company Company, VoucherType Sales, Voucher First, Voucher Second, Voucher Third, Voucher Fourth);

    private static DomainLedger Ledger(Company c, string name, string group, bool debit)
    {
        if (c.FindLedgerByName(name) is { } existing) return existing;
        var l = new DomainLedger(Guid.NewGuid(), name, c.FindGroupByName(group)!.Id, Money.Zero, debit);
        c.AddLedger(l);
        return l;
    }

    /// <summary>
    /// An e-invoicing company with four Sales invoices numbered 1 to 4 by the real engine: 1 and 2 to a consumer
    /// (not covered, so they carry no record and can be deleted), 3 and 4 to a registered buyer (covered).
    /// </summary>
    private static Book Seed(bool retain = false)
    {
        var c = CompanyFactory.CreateSeeded("Staged Freeze Co", Fy);
        var gst = new GstService(c);
        gst.EnableGst(new GstConfig
        {
            HomeStateCode = "27", Gstin = Gstin, RegistrationType = GstRegistrationType.Regular,
            ApplicableFrom = Fy, Periodicity = GstReturnPeriodicity.Monthly,
            EInvoicingEnabled = true, EInvoiceApplicableFrom = Fy,
        });

        var ledgers = new LedgerService(c);
        var inv = new InventoryService(c);
        var group = inv.CreateStockGroup("Goods");
        var nos = inv.CreateSimpleUnit("Nos", "Numbers", unitQuantityCode: "NOS");
        var main = c.MainLocation!.Id;
        var gear = inv.CreateStockItem("Gear", group.Id, nos.Id);
        gear.Gst = new StockItemGstDetails { HsnSac = "847130", Taxability = GstTaxability.Taxable, RateBasisPoints = 1800 };
        inv.AddOpeningBalance(gear.Id, main, 100m, Money.FromRupees(40000m));

        var sales = Ledger(c, "Sales", "Sales Accounts", debit: false);
        var buyer = Ledger(c, "Registered Buyer", "Sundry Debtors", debit: true);
        buyer.PartyGst = new PartyGstDetails { RegistrationType = GstRegistrationType.Regular, Gstin = Gstin, StateCode = "27" };
        var walkIn = Ledger(c, "Walk-in", "Sundry Debtors", debit: true);
        walkIn.PartyGst = new PartyGstDetails { RegistrationType = GstRegistrationType.Consumer, StateCode = "27" };

        var type = c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Sales);
        Assert.Equal(NumberingMethod.Automatic, type.Numbering);
        type.RetainOriginalVoucherNo = retain;

        Voucher ToConsumer(int day, string tag) => ledgers.Post(new Voucher(
            Guid.NewGuid(), type.Id, Fy.AddDays(day), new List<EntryLine>
            {
                new(walkIn.Id, Money.FromRupees(1000m), DrCr.Debit),
                new(sales.Id, Money.FromRupees(1000m), DrCr.Credit),
            }, partyId: walkIn.Id, narration: tag));

        Voucher ToRegistered(int day, string tag)
        {
            var tax = gst.ComputeInvoiceTax(
                new[] { new GstService.TaxableLine(Money.FromRupees(50000m), 1800) },
                interState: false, GstTaxDirection.Output);
            var lines = new List<EntryLine>
            {
                new(buyer.Id, Money.FromRupees(59000m), DrCr.Debit),
                new(sales.Id, Money.FromRupees(50000m), DrCr.Credit),
            };
            lines.AddRange(tax.TaxLines);
            return ledgers.Post(new Voucher(
                Guid.NewGuid(), type.Id, Fy.AddDays(day), lines, partyId: buyer.Id, narration: tag,
                inventoryLines: new[] { new VoucherInventoryLine(gear.Id, main, 1m, Money.FromRupees(50000m)) }));
        }

        var first = ToConsumer(1, "A");
        var second = ToConsumer(2, "B");
        var third = ToRegistered(3, "C");
        var fourth = ToRegistered(4, "D");
        Assert.Equal(new[] { 1, 2, 3, 4 }, new[] { first.Number, second.Number, third.Number, fourth.Number });
        return new Book(c, type, first, second, third, fourth);
    }

    private static string[] DayBookOf(Book b) =>
        DayBook.Build(b.Company, Fy, FyEnd, b.Sales.Id).Select(r => $"{r.Narration}={r.Number}").ToArray();

    private static void StageEInvoice(Company c, Voucher v, EInvoiceStatus status) =>
        c.AddEInvoiceRecord(EInvoiceRecord.Rehydrate(
            Guid.NewGuid(), v.Id, c.FormatVoucherNumber(v), status,
            irn: status is EInvoiceStatus.Generated or EInvoiceStatus.Cancelled ? new string('b', 64) : null,
            ackNo: status is EInvoiceStatus.Generated or EInvoiceStatus.Cancelled ? "112500000000009" : null,
            ackDate: status is EInvoiceStatus.Generated or EInvoiceStatus.Cancelled ? Fy : null,
            signedQr: status is EInvoiceStatus.Generated or EInvoiceStatus.Cancelled ? "qr" : null,
            signedJson: null,
            cancelledOn: status == EInvoiceStatus.Cancelled ? Fy : null,
            cancelReasonCode: status == EInvoiceStatus.Cancelled ? "1" : null,
            errorCode: status == EInvoiceStatus.Failed ? "2150" : null,
            errorMessage: status == EInvoiceStatus.Failed ? "Duplicate IRN" : null));

    private static void StageEWay(Company c, Voucher v, EWayStatus status) =>
        c.AddEWayBillRecord(EWayBillRecord.Rehydrate(
            Guid.NewGuid(), v.Id, c.FormatVoucherNumber(v), status, "Outward", "Supply", "INV", 5900000L,
            transporterId: null, mode: null, vehicleNumber: null, distanceKm: 0, transportDocNo: null,
            shipFromStateCode: "27", shipToStateCode: "27", isOverDimensionalCargo: false, shipToGstin: null,
            closureRequested: false, closedOn: null,
            ewbNumber: status is EWayStatus.Generated or EWayStatus.Cancelled ? "123456789012" : null,
            generatedAt: null,
            validUpto: status == EWayStatus.Generated ? DateTimeOffset.UnixEpoch.AddDays(1) : null,
            cancelledOn: status == EWayStatus.Cancelled ? Fy : null,
            cancelReasonCode: status == EWayStatus.Cancelled ? "1" : null));

    // ============================================================ the measured harm, end to end

    /// <summary>
    /// The scenario measured on the reviewed head, through the real e-invoice engine. Invoice 3 is staged with
    /// <c>PrepareRecord</c>. Deleting invoice 2 would move 3 to 2 and 4 to 3 while the staged record went on
    /// saying 3, and invoice 4 (then numbered 3) would be refused an e-invoice for ever. The deletion is refused
    /// by the shell's pre-ask and by the act, nothing moves, and invoice 4 can still be staged.
    /// </summary>
    [Fact]
    public void A_deletion_that_would_renumber_a_staged_einvoice_is_refused_and_the_next_invoice_can_still_be_staged()
    {
        var b = Seed();
        var einvoice = new EInvoiceService(b.Company);
        var staged = einvoice.PrepareRecord(b.Third);
        Assert.Equal(EInvoiceStatus.Pending, staged.Status);
        Assert.Equal("3", staged.DocumentNumberUpper);
        Assert.False(MasterDeletionRules.IsFiledStatutoryDocument(b.Company, b.Third.Id));
        Assert.True(MasterDeletionRules.HoldsStagedPortalRequest(b.Company, b.Third.Id));

        var preAsk = Assert.Throws<InvalidOperationException>(
            () => MasterDeletionRules.EnsureVoucherDeletable(b.Company, b.Second));
        Assert.Contains(VoucherDeletionNumbering.StagedDocumentRefusal, preAsk.Message);
        var logBefore = b.Company.VoucherEditLog.Count;
        var act = Assert.Throws<InvalidOperationException>(() => new LedgerService(b.Company).Delete(b.Second.Id));
        Assert.Contains(VoucherDeletionNumbering.StagedDocumentRefusal, act.Message);

        // Nothing was removed, nothing moved, no Delete entry was logged.
        Assert.Equal(new[] { "A=1", "B=2", "C=3", "D=4" }, DayBookOf(b));
        Assert.Equal(logBefore, b.Company.VoucherEditLog.Count);
        Assert.Equal(
            b.Company.FormatVoucherNumber(b.Third),
            b.Company.FindEInvoiceRecordForVoucher(b.Third.Id)!.DocumentNumberUpper);

        // The harm the freeze prevents: invoice 4 is stageable, under its own number.
        var next = einvoice.PrepareRecord(b.Fourth);
        Assert.Equal("4", next.DocumentNumberUpper);
    }

    // ============================================================ which records freeze, and with which sentence

    /// <summary>
    /// Every e-invoice status on a voucher that would move refuses the deletion. The two that reached the portal
    /// keep the filed sentence; the three that did not get the staged one. <c>NotApplicable</c> is one of the
    /// three (wave 21 verification): the engine never leaves a record there, but a store or an import can carry
    /// one, and <c>Company.HasEInvoiceDocumentNumber</c> counts it like any other, so a predicate narrowed to
    /// Pending and Failed would reopen the defect for it.
    /// </summary>
    [Theory]
    [InlineData(EInvoiceStatus.NotApplicable, false)]
    [InlineData(EInvoiceStatus.Pending, false)]
    [InlineData(EInvoiceStatus.Failed, false)]
    [InlineData(EInvoiceStatus.Generated, true)]
    [InlineData(EInvoiceStatus.Cancelled, true)]
    public void An_einvoice_record_on_a_voucher_that_would_move_refuses_the_deletion(EInvoiceStatus status, bool filed)
    {
        var b = Seed();
        StageEInvoice(b.Company, b.Fourth, status);

        var plan = VoucherDeletionNumbering.Plan(b.Company, b.Second);

        Assert.False(plan.IsAllowed);
        Assert.Empty(plan.Renumbers);
        Assert.Equal(
            filed ? VoucherDeletionNumbering.FiledDocumentRefusal : VoucherDeletionNumbering.StagedDocumentRefusal,
            plan.Refusal);
        Assert.Throws<InvalidOperationException>(() => new LedgerService(b.Company).Delete(b.Second.Id));
        Assert.Equal(new[] { "A=1", "B=2", "C=3", "D=4" }, DayBookOf(b));
    }

    /// <summary>
    /// The same for an e-Way Bill record, whose every stored status but two is a request with no number
    /// (<c>Expired</c> is derived from a Generated bill and is never stored).
    /// </summary>
    [Theory]
    [InlineData(EWayStatus.NotApplicable, false)]
    [InlineData(EWayStatus.Pending, false)]
    [InlineData(EWayStatus.Failed, false)]
    [InlineData(EWayStatus.Generated, true)]
    [InlineData(EWayStatus.Cancelled, true)]
    public void An_eway_record_on_a_voucher_that_would_move_refuses_the_deletion(EWayStatus status, bool filed)
    {
        var b = Seed();
        StageEWay(b.Company, b.Third, status);

        var plan = VoucherDeletionNumbering.Plan(b.Company, b.Second);

        Assert.False(plan.IsAllowed);
        Assert.Equal(
            filed ? VoucherDeletionNumbering.FiledDocumentRefusal : VoucherDeletionNumbering.StagedDocumentRefusal,
            plan.Refusal);
        Assert.Equal(new[] { "A=1", "B=2", "C=3", "D=4" }, DayBookOf(b));
    }

    /// <summary>
    /// A filed document anywhere in the range is the sentence the operator reads, even when a staged request sits
    /// on a lower number of the same range.
    /// </summary>
    [Fact]
    public void A_filed_document_in_the_range_is_named_before_a_staged_one()
    {
        var b = Seed();
        StageEInvoice(b.Company, b.Third, EInvoiceStatus.Pending);
        StageEInvoice(b.Company, b.Fourth, EInvoiceStatus.Generated);

        Assert.Equal(
            VoucherDeletionNumbering.FiledDocumentRefusal,
            VoucherDeletionNumbering.Plan(b.Company, b.Second).Refusal);
    }

    // ============================================================ where the freeze does NOT apply

    /// <summary>
    /// A staged request BELOW the deleted number does not move, so it blocks nothing: deleting 2 with a staged
    /// request on 1 renumbers 3 and 4 as before, and the staged record still names its own voucher's number.
    /// </summary>
    [Fact]
    public void A_staged_request_below_the_deleted_number_blocks_nothing()
    {
        var b = Seed();
        StageEWay(b.Company, b.First, EWayStatus.Pending);

        new LedgerService(b.Company).Delete(b.Second.Id);

        Assert.Equal(new[] { "A=1", "C=2", "D=3" }, DayBookOf(b));
        Assert.Equal("1", b.Company.EWayBillRecords.Single().DocumentNumberUpper);
    }

    /// <summary>
    /// Under <i>Retain Original Voucher No.</i> nothing moves, so a staged request above the deleted number is
    /// never met: the vendor's 1, 3 with the record untouched.
    /// </summary>
    [Fact]
    public void Retain_never_meets_the_staged_freeze_because_nothing_moves()
    {
        var b = Seed(retain: true);
        new EInvoiceService(b.Company).PrepareRecord(b.Third);

        new LedgerService(b.Company).Delete(b.Second.Id);

        Assert.Equal(new[] { "A=1", "C=3", "D=4" }, DayBookOf(b));
        Assert.Equal("3", b.Company.FindEInvoiceRecordForVoucher(b.Third.Id)!.DocumentNumberUpper);
    }

    /// <summary>The predicate itself: no record is not staged, and a filed record is filed, not staged.</summary>
    [Fact]
    public void Only_an_unfiled_record_counts_as_a_staged_request()
    {
        var b = Seed();
        Assert.False(MasterDeletionRules.HoldsStagedPortalRequest(b.Company, b.First.Id));

        StageEInvoice(b.Company, b.Third, EInvoiceStatus.Generated);
        Assert.True(MasterDeletionRules.IsFiledStatutoryDocument(b.Company, b.Third.Id));
        Assert.False(MasterDeletionRules.HoldsStagedPortalRequest(b.Company, b.Third.Id));

        StageEWay(b.Company, b.Fourth, EWayStatus.Failed);
        Assert.False(MasterDeletionRules.IsFiledStatutoryDocument(b.Company, b.Fourth.Id));
        Assert.True(MasterDeletionRules.HoldsStagedPortalRequest(b.Company, b.Fourth.Id));
    }

    // ============================================================ the insert path shares the rule

    /// <summary>
    /// Insert Voucher above invoice 2 would move 2, 3 and 4 up by one. With a staged request on 3 it is refused
    /// with the insertion's own sentence and no number changes. This path had the same stale-record result
    /// before the deletion half was built.
    /// </summary>
    [Fact]
    public void An_insertion_that_would_renumber_a_staged_einvoice_is_refused()
    {
        var b = Seed();
        new EInvoiceService(b.Company).PrepareRecord(b.Third);

        var plan = VoucherInsertion.Plan(b.Company, b.Sales, anchor: b.Second);

        Assert.False(plan.IsAllowed);
        Assert.Equal(VoucherInsertion.StagedDocumentRefusal, plan.Refusal);
        Assert.Empty(plan.Renumbers);
        Assert.Equal(new[] { "A=1", "B=2", "C=3", "D=4" }, DayBookOf(b));
    }

    /// <summary>An insertion whose shift range starts AFTER the staged invoice is allowed and leaves it alone.</summary>
    [Fact]
    public void An_insertion_after_the_staged_invoice_is_allowed()
    {
        var b = Seed();
        new EInvoiceService(b.Company).PrepareRecord(b.Third);

        var plan = VoucherInsertion.Plan(b.Company, b.Sales, anchor: b.Fourth);

        Assert.True(plan.IsAllowed);
        Assert.Equal(4, plan.InsertedNumber);
        Assert.Equal(new[] { (4, 5) }, plan.Renumbers.Select(r => (r.From, r.To)).ToArray());
    }
}
