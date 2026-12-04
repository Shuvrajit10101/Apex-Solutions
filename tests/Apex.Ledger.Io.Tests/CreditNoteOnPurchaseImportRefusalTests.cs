using Apex.Ledger.Domain;
using Apex.Ledger.Services;

namespace Apex.Ledger.Io.Tests;

/// <summary>
/// 🔴 <b>T2-179 (census 6.12; wave 15, track ka, IV-438) — THE IMPORT REFUSES A CREDIT NOTE LINKED TO A PURCHASE,
/// ALL-OR-NOTHING AND BY NAME.</b> The voucher screen has offered a credit note SALES originals only since T2-164; the
/// canonical import used to register every <c>GstCreditDebitNoteLink</c> in the payload with no direction check, so a
/// file exported from a pre-wave-11 book (or hand-built) put the refused shape back. Read off the emitted JSON and XML
/// bytes of a real export, applied through <see cref="CompanyImportService"/> into a fresh company.
/// </summary>
public sealed class CreditNoteOnPurchaseImportRefusalTests
{
    private static readonly DateOnly FyStart = new(2024, 4, 1);

    /// <summary>A purchase (No. 1, 10-May-2024) and a Credit Note (No. 1, 10-Jun-2024) linked to it as its original,
    /// with the given link direction.</summary>
    private static Company Source(CdnType linkType)
    {
        var c = CompanyFactory.CreateSeeded("Legacy Note Source", FyStart);
        new GstService(c).EnableGst(new GstConfig
        {
            HomeStateCode = "27", Gstin = "27AAPFU0939F1ZV", RegistrationType = GstRegistrationType.Regular,
            ApplicableFrom = FyStart, Periodicity = GstReturnPeriodicity.Monthly,
        });
        var purchase = Add(c, "Purchase", "Purchase Accounts", true);
        var sales = Add(c, "Sales", "Sales Accounts", false);
        var supplier = Add(c, "Supplier", "Sundry Creditors", false);
        var ledgers = new LedgerService(c);
        Guid TypeOf(VoucherBaseType b) => c.VoucherTypes.First(t => t.BaseType == b).Id;
        var pDate = new DateOnly(2024, 5, 10);
        var p = ledgers.Post(new Voucher(Guid.NewGuid(), TypeOf(VoucherBaseType.Purchase), pDate,
            new List<EntryLine> { new(purchase.Id, new Money(864.15m), DrCr.Debit), new(supplier.Id, new Money(864.15m), DrCr.Credit) },
            number: 1, partyId: supplier.Id));
        var noteId = Guid.NewGuid();
        c.AddCreditDebitNoteLink(new GstCreditDebitNoteLink(Guid.NewGuid(), noteId, linkType, p.Id, "1", pDate, "01 Sales return"));
        ledgers.Post(new Voucher(noteId, TypeOf(VoucherBaseType.CreditNote), new DateOnly(2024, 6, 10),
            new List<EntryLine> { new(sales.Id, new Money(370.35m), DrCr.Debit), new(supplier.Id, new Money(370.35m), DrCr.Credit) },
            number: 1, partyId: supplier.Id));
        return c;
    }

    private static Domain.Ledger Add(Company c, string name, string group, bool dr)
    {
        var l = new Domain.Ledger(Guid.NewGuid(), name, c.FindGroupByName(group)!.Id, Money.Zero, dr);
        c.AddLedger(l);
        return l;
    }

    private const string ExpectedRefusal =
        "Credit Note No. 1 dated 10-Jun-2024 is linked to Purchase No. 1 dated 10-May-2024 as the original invoice it "
        + "adjusts. A credit note is our note to a customer, so its original must be one of our sales; a credit note "
        + "received from a supplier against a purchase is recorded on a Debit Note (purchase return). Nothing was "
        + "imported. In the source company, cancel this note, enter it as a Debit Note against the purchase, and export "
        + "again (Exception Reports > Credit Notes against Purchases lists every such note).";

    [Theory]
    [InlineData("json")]
    [InlineData("xml")]
    public void A_credit_note_linked_to_a_purchase_refuses_the_whole_batch_by_name(string format)
    {
        var source = Source(CdnType.Credit);
        var bytes = format == "json" ? CanonicalJson.Export(source) : CanonicalXml.Export(source);
        var (model, parseErrors) = format == "json" ? CanonicalJson.Parse(bytes) : CanonicalXml.Parse(bytes);
        Assert.Empty(parseErrors);

        var fresh = CompanyFactory.CreateSeeded("Fresh Target", FyStart);
        var ledgersBefore = fresh.Ledgers.Count;
        var result = new CompanyImportService(fresh).Apply(model!);

        Assert.False(result.Applied);
        Assert.Equal(ExpectedRefusal, Assert.Single(result.Errors));
        // All-or-nothing: pre-flight, so the target is untouched — no voucher, no link, no ledger.
        Assert.Empty(fresh.Vouchers);
        Assert.Empty(fresh.CreditDebitNoteLinks);
        Assert.Equal(ledgersBefore, fresh.Ledgers.Count);
        Assert.DoesNotContain("Tally", result.Errors[0], StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The control the screen also allows: a DEBIT note linked to the purchase (the vendor's purchase-return
    /// shape) imports, with its link.</summary>
    [Fact]
    public void A_debit_note_linked_to_the_same_purchase_still_imports()
    {
        var (model, parseErrors) = CanonicalJson.Parse(CanonicalJson.Export(Source(CdnType.Debit)));
        Assert.Empty(parseErrors);
        var fresh = CompanyFactory.CreateSeeded("Fresh Target", FyStart);
        var result = new CompanyImportService(fresh).Apply(model!);
        Assert.True(result.Applied, string.Join("; ", result.Errors));
        Assert.Equal(CdnType.Debit, Assert.Single(fresh.CreditDebitNoteLinks).CdnType);
    }

    /// <summary>The original may already be in the TARGET rather than the batch (an incremental import): the direction
    /// check resolves it there too, and names it by the target's own numbering.</summary>
    [Fact]
    public void A_purchase_original_already_in_the_target_is_resolved_and_refused()
    {
        var source = Source(CdnType.Credit);
        var (model, _) = CanonicalJson.Parse(CanonicalJson.Export(source));
        var purchaseDto = model!.Payload.Vouchers.Single(v => v.Number == 1
            && model.Payload.VoucherTypes.Single(t => t.Id == v.TypeId).BaseType == nameof(VoucherBaseType.Purchase));
        // Import the purchase alone first, then the note alone pointing at it.
        var target = CompanyFactory.CreateSeeded("Fresh Target", FyStart);
        var first = new CompanyImportService(target).Apply(model with
        {
            Payload = model.Payload with { Vouchers = new[] { purchaseDto }, CreditDebitNoteLinks = [] },
        });
        Assert.True(first.Applied, string.Join("; ", first.Errors));
        var importedPurchase = Assert.Single(target.Vouchers);
        var link = Assert.Single(model.Payload.CreditDebitNoteLinks) with { OriginalInvoiceVoucherId = importedPurchase.Id };
        var second = new CompanyImportService(target).Apply(model with
        {
            Payload = model.Payload with
            {
                Vouchers = model.Payload.Vouchers.Where(v => v.Id != purchaseDto.Id).ToArray(),
                CreditDebitNoteLinks = new[] { link },
            },
        });
        Assert.False(second.Applied);
        Assert.Contains(second.Errors, e => e.StartsWith(
            "Credit Note No. 1 dated 10-Jun-2024 is linked to Purchase No. 1 dated 10-May-2024", StringComparison.Ordinal));
        Assert.Single(target.Vouchers); // the second batch applied nothing
    }
}
