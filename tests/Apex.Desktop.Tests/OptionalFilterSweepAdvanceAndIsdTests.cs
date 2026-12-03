using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Services;
using Apex.Desktop.Services;
using Apex.Desktop.ViewModels;
using Xunit;
using DomainLedger = Apex.Ledger.Domain.Ledger;

namespace Apex.Desktop.Tests;

/// <summary>
/// Census <b>5.7</b>, T2-174 sweep II (wave 14, track jb, IV-412 / IV-413): the outstanding-advance picker and the
/// ISD duplicate-document guard. Vendor (TallyPrime), help.tallysolutions.com/create-optional-voucher/, opened by
/// content 2026-12-02: Optional Vouchers "record tentative or future transactions without affecting your books of
/// accounts"; Ctrl+L makes one regular to "include its accounting impact in the books of accounts". The page says
/// nothing about advances or ISD; both outcomes below are OURS.
/// </summary>
public sealed class OptionalFilterSweepAdvanceAndIsdTests : IDisposable
{
    private const string SellerGstin = "27AAPFU0939F1ZV";
    private const string PartyGstin = "27AAACC1206D1ZM";
    private static readonly DateOnly FyStart = new(2024, 4, 1);

    private readonly string _tempDir;
    private readonly CompanyStorage _storage;

    public OptionalFilterSweepAdvanceAndIsdTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "ApexOptionalSweepAdv_" + Guid.NewGuid().ToString("N"));
        _storage = new CompanyStorage(_tempDir);
    }

    public void Dispose()
    {
        try
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private (Company Book, CompanyStorage Store) Reload(string name)
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var fresh = new CompanyStorage(_tempDir);
        return (fresh.Load(fresh.ListCompanies().Single(e => e.Name == name)), fresh);
    }

    private void RegulariseOnDisk(string name, Guid voucherId)
    {
        var (book, store) = Reload(name);
        Assert.True(book.FindVoucher(voucherId)!.Optional, "the fixture's voucher must still be Optional on disk");
        new LedgerService(book).SetOptional(voucherId, false);
        store.Save(book);
    }

    private static string Unique(string stem) => stem + " " + Guid.NewGuid().ToString("N")[..6];

    private static DomainLedger Add(Company c, string name, string groupName, bool openingIsDebit)
    {
        var l = new DomainLedger(Guid.NewGuid(), name, c.FindGroupByName(groupName)!.Id, Money.Zero, openingIsDebit);
        c.AddLedger(l);
        return l;
    }

    private static Company GstBook(string name)
    {
        var c = CompanyFactory.CreateSeeded(name, FyStart);
        new GstService(c).EnableGst(new GstConfig
        {
            HomeStateCode = "27", Gstin = SellerGstin, RegistrationType = GstRegistrationType.Regular,
            ApplicableFrom = FyStart, Periodicity = GstReturnPeriodicity.Monthly,
        });
        return c;
    }

    private static VoucherEntryViewModel Entry(Company book, CompanyStorage store, VoucherBaseType type) =>
        new(book, book.VoucherTypes.First(t => t.BaseType == type), store, onSaved: () => { }, onCancelled: () => { });

    /// <summary>Books a Rule-50 service advance (net <paramref name="net"/> at 18% IGST) on a real Receipt voucher,
    /// the way the advance panel does, and returns (receipt voucher id, advance record id).</summary>
    private static (Guid Receipt, Guid Advance) BookAdvance(Company c, DomainLedger customer, DateOnly on, decimal net)
    {
        var receiptId = Guid.NewGuid();
        var posting = new AdvanceReceiptService(c).BuildAdvanceReceipt(
            receiptId, isService: true, Money.FromRupees(net), rateBasisPoints: 1800, interState: true);
        var gross = Money.FromRupees(net) + posting.AdvanceTax;
        var lines = new List<EntryLine>
        {
            new(c.FindLedgerByName("Cash")!.Id, gross, DrCr.Debit),
            new(customer.Id, gross, DrCr.Credit),
        };
        lines.AddRange(posting.TaxLines);
        new LedgerService(c).Post(new Voucher(receiptId,
            c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Receipt).Id, on, lines, partyId: customer.Id));
        return (receiptId, posting.Receipt.Id);
    }

    /// <summary>
    /// <c>VoucherEntryViewModel.BuildAdvancePickers</c>, outstanding-advance list: an advance whose booking Receipt is
    /// Optional is offered on neither route (Journal = adjust, Payment = refund) until the Receipt is regularised.
    /// </summary>
    [Fact]
    public void An_advance_on_an_optional_receipt_is_not_offered_for_adjustment_or_refund_until_regularised()
    {
        var name = Unique("Opt Advance Co");
        var c = GstBook(name);
        var customer = Add(c, "Acme Ltd", "Sundry Debtors", true);
        customer.PartyGst = new PartyGstDetails { RegistrationType = GstRegistrationType.Regular, Gstin = PartyGstin, StateCode = "27" };
        var (_, liveAdvance) = BookAdvance(c, customer, new DateOnly(2024, 5, 10), 10_000.37m);
        var (optReceipt, optAdvance) = BookAdvance(c, customer, new DateOnly(2024, 5, 12), 4_321.59m);
        new LedgerService(c).SetOptional(optReceipt, true);
        _storage.Save(c);

        var (book, store) = Reload(name);
        Assert.Equal(2, book.AdvanceReceipts.Count);   // the record survives on disk — the filter is on its receipt
        foreach (var type in new[] { VoucherBaseType.Journal, VoucherBaseType.Payment })
        {
            var entry = Entry(book, store, type);
            Assert.Equal(new[] { liveAdvance },
                entry.OutstandingAdvances.Where(o => o.Receipt is not null).Select(o => o.Receipt!.Id).ToArray());
        }

        RegulariseOnDisk(name, optReceipt);

        var (book2, store2) = Reload(name);
        foreach (var type in new[] { VoucherBaseType.Journal, VoucherBaseType.Payment })
        {
            var entry = Entry(book2, store2, type);
            Assert.Equal(new[] { liveAdvance, optAdvance }.OrderBy(g => g).ToArray(),
                entry.OutstandingAdvances.Where(o => o.Receipt is not null).Select(o => o.Receipt!.Id).OrderBy(g => g).ToArray());
        }
    }

    /// <summary>
    /// KEPT ON PURPOSE (IV-413), <c>GstIsdCreditService.FindExisting</c>: an Optional ISD receipt still blocks a
    /// re-entry of its document number on Record ISD Credit (Ctrl+A → <c>Record()</c>). It claims no credit while
    /// Optional, but Ctrl+L can regularise it at any time, and a second Regular receipt for the same ISD document
    /// would then claim the credit twice. A CANCELLED receipt still frees the number (unchanged).
    /// </summary>
    [Fact]
    public void An_optional_isd_receipt_still_blocks_a_second_receipt_for_the_same_document()
    {
        var name = Unique("Opt ISD Dup Co");
        var c = GstBook(name);
        var ho = Add(c, "Head Office A/c", "Sundry Creditors", false);
        var opt = new GstIsdCreditService(c).Post("ISD/2024/07", new DateOnly(2024, 4, 20),
            new GstIsdCreditService.IsdCreditAmount(6_789, 6_789, 0, 0), ho.Id, new DateOnly(2024, 4, 20));
        new LedgerService(c).SetOptional(opt.Id, true);
        _storage.Save(c);

        var (book, store) = Reload(name);
        var before = book.Vouchers.Count;
        var page = new RecordIsdCreditViewModel(book, store);
        page.DocumentNumberText = "ISD/2024/07";
        page.DocumentDateText = "20-Apr-2024";
        page.VoucherDateText = "21-Apr-2024";
        page.CgstText = "67.89";
        page.SgstText = "67.89";
        page.SelectedCounterpart = page.CounterpartOptions.Single(l => l.Name == "Head Office A/c");

        Assert.False(page.Record());
        Assert.False(page.LastActionSucceeded);
        Assert.Contains("has already been recorded", page.Message);

        var (after, _) = Reload(name);
        Assert.Equal(before, after.Vouchers.Count);
    }
}
