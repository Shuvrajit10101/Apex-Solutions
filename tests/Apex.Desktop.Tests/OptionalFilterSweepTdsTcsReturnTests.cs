using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Io;
using Apex.Ledger.Reports;
using Apex.Ledger.Services;
using Apex.Desktop.Services;
using Xunit;
using DomainLedger = Apex.Ledger.Domain.Ledger;

namespace Apex.Desktop.Tests;

/// <summary>
/// Census <b>5.7</b> / <b>6.35</b>, T2-174 sweep II (wave 14, track jb, IV-408..IV-411): the TDS/TCS quarterly
/// returns, challan liveness, the challan reconciliations and the cumulative-threshold engine skipped only a
/// <i>cancelled</i> voucher; they now also skip an <i>Optional</i> one. Vendor (TallyPrime),
/// help.tallysolutions.com/create-optional-voucher/, opened by content 2026-12-02 (last updated 2026-11-23): Optional
/// Vouchers "record tentative or future transactions without affecting your books of accounts"; making one regular
/// (Ctrl+L) is to "include its accounting impact in the books of accounts". The page says nothing about TDS, TCS,
/// returns, challans or thresholds, so every exclusion here is OURS, by extension of those words.
///
/// <para>Every fixture holds ONE Optional voucher. Every figure is read off a book reloaded through a fresh
/// <see cref="CompanyStorage"/>, first while Optional and then after the voucher is regularised on that reloaded
/// book (the engine verb Ctrl+L calls) and saved again, so neither half can pass vacuously.</para>
/// </summary>
public sealed class OptionalFilterSweepTdsTcsReturnTests : IDisposable
{
    private const string ValidTan = "MUMA12345B";
    private const string VendorPan = "AAPFU0939F";
    private const string BuyerPan = "AAQCS1234K";
    private const string GstinMaharashtra = "27AAPFU0939F1ZV";
    private static readonly DateOnly Fy2025 = new(2025, 4, 1);
    private static readonly DateOnly Q1From = new(2025, 4, 1);
    private static readonly DateOnly Q1To = new(2025, 6, 30);

    private readonly string _tempDir;
    private readonly CompanyStorage _storage;

    public OptionalFilterSweepTdsTcsReturnTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "ApexOptionalSweepII_" + Guid.NewGuid().ToString("N"));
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

    // ------------------------------------------------------------------------------------------ scaffolding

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

    private static DomainLedger AddLedger(Company c, string name, string groupName, bool openingIsDebit)
    {
        var l = new DomainLedger(Guid.NewGuid(), name, c.FindGroupByName(groupName)!.Id, Money.Zero, openingIsDebit);
        c.AddLedger(l);
        return l;
    }

    /// <summary>The FVU flat file's records of one type (the emitted bytes, split on the LF record separator).</summary>
    private static string[] Records(byte[] fvu, string type) =>
        Encoding.UTF8.GetString(fvu).Split('\n').Where(r => r.StartsWith(type + "^", StringComparison.Ordinal)).ToArray();

    // =========================================================================================== TDS

    private static Company NewTdsCompany(string name, DateOnly fy)
    {
        var c = CompanyFactory.CreateSeeded(name, fy);
        new TdsTcsService(c).EnableTds(new TdsConfig
        {
            Tan = ValidTan, DeductorType = DeductorType.Company,
            ResponsiblePersonName = "A. Sharma", ResponsiblePersonPan = VendorPan,
            ResponsiblePersonDesignation = "Director", ResponsiblePersonAddress = "12 MG Road",
        });
        return c;
    }

    private static DomainLedger Deductee(Company c, string name, string section, DeducteeType type, string? pan)
    {
        var v = AddLedger(c, name, "Sundry Creditors", false);
        v.TdsApplicable = true;
        v.TdsNatureOfPaymentId = c.FindNatureOfPaymentByCode(section)!.Id;
        v.DeducteeType = type;
        v.PartyPan = pan;
        return v;
    }

    /// <summary>Books an expense journal carrying the engine's own TDS carve-out (the one the voucher screen calls).</summary>
    private static Guid BookDeduction(Company c, DateOnly on, DomainLedger vendor, decimal gross)
    {
        var fees = AddLedger(c, $"Expense {Guid.NewGuid():N}", "Indirect Expenses", true);
        var nop = c.FindNatureOfPayment(vendor.TdsNatureOfPaymentId!.Value)!;
        var g = Money.FromRupees(gross);
        var carve = new TdsService(c).BuildCarveOut(g, g, nop, vendor, on);
        var lines = new List<EntryLine> { new(fees.Id, g, DrCr.Debit), carve.PartyLine };
        if (carve.TdsPayableLine is not null) lines.Add(carve.TdsPayableLine);
        var journal = c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Journal).Id;
        return new LedgerService(c).Post(new Voucher(Guid.NewGuid(), journal, on, lines)).Id;
    }

    /// <summary>Posts a TDS Stat-Payment for <paramref name="amount"/> and records its ITNS-281 challan; returns the
    /// Stat-Payment voucher's id.</summary>
    private static Guid DepositTds(Company c, DomainLedger bank, DateOnly on, decimal amount, string challanNo, string section)
    {
        var dep = new TdsDepositService(c);
        var stat = new LedgerService(c).Post(dep.BuildStatPayment(Money.FromRupees(amount), bank, on, dep.EnsureStatPaymentType()));
        dep.RecordChallan(challanNo, "0510308", on, Money.FromRupees(amount), section, "200", stat);
        return stat.Id;
    }

    /// <summary>
    /// A §194J(b) book: a live deduction (₹1,00,000 → TDS ₹10,000) and an Optional one (₹1,23,456.78 → TDS ₹12,346).
    /// With <paramref name="optionalDeposit"/> false the OPTIONAL voucher is the second deduction and one Regular
    /// challan covers the first; with it true both deductions are Regular and the SECOND challan's Stat-Payment is
    /// the Optional voucher.
    /// </summary>
    private (string Name, Guid Optional) TdsBook(bool optionalDeposit)
    {
        var name = Unique(optionalDeposit ? "Opt TDS Deposit Co" : "Opt TDS Deduction Co");
        var c = NewTdsCompany(name, Fy2025);
        var consultant = Deductee(c, "Consultant", "194J(b)", DeducteeType.Firm, VendorPan);
        var bank = AddLedger(c, "HDFC Current", "Bank Accounts", true);

        BookDeduction(c, new DateOnly(2025, 5, 10), consultant, 1_00_000m);
        var second = BookDeduction(c, new DateOnly(2025, 5, 20), consultant, 1_23_456.78m);
        Assert.Equal(12_346m, c.FindVoucher(second)!.Lines.Single(l => l.Tds is { TdsAmount.Amount: > 0m }).Tds!.TdsAmount.Amount);
        DepositTds(c, bank, new DateOnly(2025, 6, 5), 10_000m, "00001", "194J(b)");
        Guid optional = second;
        if (optionalDeposit)
            optional = DepositTds(c, bank, new DateOnly(2025, 6, 6), 12_346m, "00002", "194J(b)");
        new LedgerService(c).SetOptional(optional, true);
        _storage.Save(c);
        return (name, optional);
    }

    /// <summary>Form 26Q (<c>Form26Q.CollectDeductions</c>): an Optional deduction is not a deductee row, in the
    /// projection or in the FVU file's DD records, until it is regularised.</summary>
    [Fact]
    public void Form_26q_has_no_deductee_row_for_an_optional_deduction_until_regularised()
    {
        var (name, opt) = TdsBook(optionalDeposit: false);

        var (book, _) = Reload(name);
        var q1 = Form26Q.Build(book, 2025, 1);
        Assert.Equal(10_000.00m, Assert.Single(q1.Deductees).TdsAmount.Amount);
        Assert.Equal(10_000.00m, q1.TotalTdsDeducted.Amount);
        var fvu = FvuWriter.Write(q1);
        Assert.Single(Records(fvu, "DD"));
        Assert.Single(Records(fvu, "CD"));

        RegulariseOnDisk(name, opt);

        var (live, _) = Reload(name);
        var q1Live = Form26Q.Build(live, 2025, 1);
        Assert.Equal(2, q1Live.Deductees.Count);
        Assert.Equal(22_346.00m, q1Live.TotalTdsDeducted.Amount);
    }

    /// <summary>Challan Reconciliation, deducted side (<c>ChallanReconciliation.Build</c>): an Optional deduction is
    /// not deducted, so the section ties to its one challan until the deduction is regularised.</summary>
    [Fact]
    public void Challan_reconciliation_does_not_count_an_optional_deduction_until_regularised()
    {
        var (name, opt) = TdsBook(optionalDeposit: false);

        var (book, _) = Reload(name);
        var rec = Assert.Single(ChallanReconciliation.Build(book, Q1From, Q1To).Sections);
        Assert.Equal(10_000.00m, rec.Deducted.Amount);
        Assert.Equal(0.00m, rec.Remaining.Amount);

        RegulariseOnDisk(name, opt);

        var (live, _) = Reload(name);
        var recLive = Assert.Single(ChallanReconciliation.Build(live, Q1From, Q1To).Sections);
        Assert.Equal(22_346.00m, recLive.Deducted.Amount);
        Assert.Equal(12_346.00m, recLive.Remaining.Amount);
    }

    /// <summary>Form 26Q challan block (<c>Form26Q.ChallanIsLive</c>): a challan whose Stat-Payment is Optional has
    /// deposited nothing, so it is not a CD record until the Stat-Payment is regularised.</summary>
    [Fact]
    public void Form_26q_has_no_challan_block_for_an_optional_stat_payment_until_regularised()
    {
        var (name, opt) = TdsBook(optionalDeposit: true);

        var (book, _) = Reload(name);
        var q1 = Form26Q.Build(book, 2025, 1);
        Assert.Equal("00001", Assert.Single(q1.Challans).ChallanNo);
        Assert.Equal(2, q1.Deductees.Count);
        var fvu = FvuWriter.Write(q1);
        Assert.Single(Records(fvu, "CD"));
        Assert.Single(Records(fvu, "DD"));

        RegulariseOnDisk(name, opt);

        var (live, _) = Reload(name);
        var q1Live = Form26Q.Build(live, 2025, 1);
        Assert.Equal(new[] { "00001", "00002" }, q1Live.Challans.Select(ch => ch.ChallanNo).ToArray());
        var fvuLive = FvuWriter.Write(q1Live);
        Assert.Equal(2, Records(fvuLive, "CD").Length);
        Assert.Equal(2, Records(fvuLive, "DD").Length);
    }

    /// <summary>TDS Outstanding (<c>TdsCoverage.ChallanIsLive</c>): an Optional Stat-Payment covers nothing, so the
    /// deduction it would have paid stays outstanding until the Stat-Payment is regularised.</summary>
    [Fact]
    public void Tds_outstanding_is_not_discharged_by_an_optional_stat_payment_until_regularised()
    {
        var (name, opt) = TdsBook(optionalDeposit: true);

        var (book, _) = Reload(name);
        var row = Assert.Single(Report.BuildTdsOutstanding(book, Q1To).Rows);
        Assert.Equal(22_346.00m, row.Deducted.Amount);
        Assert.Equal(10_000.00m, row.Deposited.Amount);
        Assert.Equal(12_346.00m, row.Outstanding.Amount);

        RegulariseOnDisk(name, opt);

        var (live, _) = Reload(name);
        Assert.Equal(0.00m, Report.BuildTdsOutstanding(live, Q1To).Rows.Sum(r => r.Outstanding.Amount));
    }

    /// <summary>Challan Reconciliation, deposited side (<c>ChallanReconciliation.ChallanHasLiveVoucher</c>).</summary>
    [Fact]
    public void Challan_reconciliation_does_not_count_an_optional_stat_payment_as_deposited_until_regularised()
    {
        var (name, opt) = TdsBook(optionalDeposit: true);

        var (book, _) = Reload(name);
        var rec = Assert.Single(ChallanReconciliation.Build(book, Q1From, Q1To).Sections);
        Assert.Equal(10_000.00m, rec.Deposited.Amount);
        Assert.Equal(12_346.00m, rec.Remaining.Amount);

        RegulariseOnDisk(name, opt);

        var (live, _) = Reload(name);
        var recLive = Assert.Single(ChallanReconciliation.Build(live, Q1From, Q1To).Sections);
        Assert.Equal(22_346.00m, recLive.Deposited.Amount);
        Assert.True(recLive.IsMatched);
    }

    /// <summary>
    /// The cumulative threshold (<c>TdsService.ProjectPriorBetween</c>, the engine the voucher screen's carve-out
    /// calls). §194C (seeded single ₹30,000 / aggregate ₹1,00,000): two Regular payments of ₹29,000 and an Optional
    /// ₹29,876.54. A later ₹12,345.67 payment does not cross the aggregate while that voucher is Optional
    /// (₹70,345.67), so it is posted with no TDS — read back off a reload. After Ctrl+L the Optional payment counts:
    /// a further ₹1,234.56 payment then crosses (₹1,01,456.77) and carries TDS.
    /// </summary>
    [Fact]
    public void An_optional_payment_does_not_count_toward_a_later_payments_tds_threshold_until_regularised()
    {
        var name = Unique("Opt TDS Threshold Co");
        var c = NewTdsCompany(name, Fy2025);
        var contractor = Deductee(c, "Contractor", "194C", DeducteeType.Individual, VendorPan);
        BookDeduction(c, new DateOnly(2025, 4, 10), contractor, 29_000m);
        BookDeduction(c, new DateOnly(2025, 4, 15), contractor, 29_000m);
        var opt = BookDeduction(c, new DateOnly(2025, 4, 20), contractor, 29_876.54m);
        new LedgerService(c).SetOptional(opt, true);
        _storage.Save(c);

        Guid next;
        {
            var (book, store) = Reload(name);
            next = BookDeduction(book, new DateOnly(2025, 5, 5), book.FindLedgerByName("Contractor")!, 12_345.67m);
            store.Save(book);
        }
        var (afterNext, _) = Reload(name);
        var nextTds = afterNext.FindVoucher(next)!.Lines.Select(l => l.Tds).OfType<TdsLineTax>().Single();
        Assert.Equal(0.00m, nextTds.TdsAmount.Amount);
        Assert.DoesNotContain(afterNext.FindVoucher(next)!.Lines, l => l.Tds is { TdsAmount.Amount: > 0m });

        RegulariseOnDisk(name, opt);

        Guid further;
        {
            var (book, store) = Reload(name);
            further = BookDeduction(book, new DateOnly(2025, 5, 6), book.FindLedgerByName("Contractor")!, 1_234.56m);
            store.Save(book);
        }
        var (live, _) = Reload(name);
        var furtherTds = live.FindVoucher(further)!.Lines.Select(l => l.Tds).OfType<TdsLineTax>()
            .Single(t => t.TdsAmount.Amount > 0m);
        Assert.Equal(12.00m, furtherTds.TdsAmount.Amount);     // 1% of ₹1,234.56, to the rupee
    }

    // =========================================================================================== TCS

    private static Company NewTcsCompany(string name, DateOnly fy)
    {
        var c = CompanyFactory.CreateSeeded(name, fy);
        new TdsTcsService(c).EnableTcs(new TcsConfig
        {
            Tan = ValidTan, CollectorType = DeductorType.Company,
            ResponsiblePersonName = "A. Sharma", ResponsiblePersonPan = VendorPan,
            ResponsiblePersonDesignation = "Director", ResponsiblePersonAddress = "12 MG Road",
        });
        new GstService(c).EnableGst(new GstConfig
        {
            HomeStateCode = "27", Gstin = GstinMaharashtra, RegistrationType = GstRegistrationType.Regular,
            ApplicableFrom = fy, Periodicity = GstReturnPeriodicity.Monthly,
        });
        return c;
    }

    private static (StockItem Item, DomainLedger Sales, DomainLedger Buyer, DomainLedger Bank) TcsMasters(Company c)
    {
        var inv = new InventoryService(c);
        var group = inv.CreateStockGroup("Waste");
        var kg = inv.CreateSimpleUnit("Kg", "Kilogram");
        var scrap = inv.CreateStockItem("Scrap Metal", group.Id, kg.Id);
        scrap.Gst = new StockItemGstDetails { Taxability = GstTaxability.Taxable, RateBasisPoints = 1800 };
        inv.AddOpeningBalance(scrap.Id, c.MainLocation!.Id, 10_000m, Money.FromRupees(10m));
        var sales = AddLedger(c, "Scrap Sales", "Sales Accounts", false);
        var buyer = AddLedger(c, "Scrap Buyer", "Sundry Debtors", true);
        buyer.PartyGst = new PartyGstDetails
        { RegistrationType = GstRegistrationType.Regular, Gstin = GstinMaharashtra, StateCode = "27" };
        buyer.TcsApplicable = true; buyer.CollecteeType = CollecteeType.Individual; buyer.PartyPan = BuyerPan;
        var bank = AddLedger(c, "HDFC Current", "Bank Accounts", true);
        return (scrap, sales, buyer, bank);
    }

    /// <summary>Posts a sale of <paramref name="value"/> (+18% GST) collecting whatever the engine says.</summary>
    private static Guid BookTcsSale(Company c, StockItem item, DomainLedger sales, DomainLedger buyer, string code,
        DateOnly on, decimal value)
    {
        var gst = new GstService(c);
        var v = Money.FromRupees(value);
        var tax = gst.ComputeInvoiceTax(new[] { new GstService.TaxableLine(v, 1800) }, false, GstTaxDirection.Output);
        var nature = c.FindNatureOfGoodsByCode(code)!;
        var col = new TcsService(c).BuildCollection(v, tax.TotalTax, nature, buyer, on);
        var buyerDebit = col.Applies
            ? new EntryLine(buyer.Id, v + tax.TotalTax + col.TcsAmount, DrCr.Debit)
            : new EntryLine(buyer.Id, v + tax.TotalTax, DrCr.Debit, tcs: col.Detail);
        var lines = new List<EntryLine> { buyerDebit, new(sales.Id, v, DrCr.Credit) };
        lines.AddRange(tax.TaxLines);
        if (col.TcsPayableLine is not null) lines.Add(col.TcsPayableLine);
        return new LedgerService(c).Post(new Voucher(Guid.NewGuid(),
            c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Sales).Id, on, lines,
            inventoryLines: new[] { new VoucherInventoryLine(item.Id, c.MainLocation!.Id, 1m, v) })).Id;
    }

    private static Guid DepositTcs(Company c, DomainLedger bank, DateOnly on, decimal amount, string challanNo, string code)
    {
        var dep = new TcsDepositService(c);
        var stat = new LedgerService(c).Post(dep.BuildStatPayment(Money.FromRupees(amount), bank, on, dep.EnsureStatPaymentType()));
        dep.RecordChallan(challanNo, "0510308", on, Money.FromRupees(amount), code, "200", stat);
        return stat.Id;
    }

    /// <summary>The TCS mirror of <see cref="TdsBook"/>: scrap (6CE, 1%) sales of ₹1,00,000 (TCS ₹1,180) and
    /// ₹54,321.37 (TCS ₹641); one Regular challan for ₹1,180, and with <paramref name="optionalDeposit"/> a second
    /// challan for ₹641 whose Stat-Payment is the Optional voucher.</summary>
    private (string Name, Guid Optional, string Code) TcsBook(bool optionalDeposit)
    {
        var name = Unique(optionalDeposit ? "Opt TCS Deposit Co" : "Opt TCS Collection Co");
        var c = NewTcsCompany(name, Fy2025);
        var (scrap, sales, buyer, bank) = TcsMasters(c);
        var first = BookTcsSale(c, scrap, sales, buyer, "6CE", new DateOnly(2025, 5, 10), 1_00_000m);
        var second = BookTcsSale(c, scrap, sales, buyer, "6CE", new DateOnly(2025, 5, 20), 54_321.37m);
        var code = c.FindVoucher(first)!.Lines.Select(l => l.Tcs).OfType<TcsLineTax>().Single().CollectionCode;
        Assert.Equal(641m, c.FindVoucher(second)!.Lines.Select(l => l.Tcs).OfType<TcsLineTax>().Single().TcsAmount.Amount);
        DepositTcs(c, bank, new DateOnly(2025, 6, 5), 1_180m, "10001", code);
        Guid optional = second;
        if (optionalDeposit)
            optional = DepositTcs(c, bank, new DateOnly(2025, 6, 6), 641m, "10002", code);
        new LedgerService(c).SetOptional(optional, true);
        _storage.Save(c);
        return (name, optional, code);
    }

    /// <summary>Form 27EQ (<c>Form27EQ.CollectCollections</c>): an Optional collection is not a collectee row, in the
    /// projection or in the FVU file, until it is regularised.</summary>
    [Fact]
    public void Form_27eq_has_no_collectee_row_for_an_optional_collection_until_regularised()
    {
        var (name, opt, _) = TcsBook(optionalDeposit: false);

        var (book, _) = Reload(name);
        var q1 = Form27EQ.Build(book, 2025, 1);
        Assert.Equal(1_180.00m, Assert.Single(q1.Collectees).TcsAmount.Amount);
        Assert.Single(Records(FvuWriter.Write(q1), "CL"));   // 27EQ collectee records are "CL"

        RegulariseOnDisk(name, opt);

        var (live, _) = Reload(name);
        var q1Live = Form27EQ.Build(live, 2025, 1);
        Assert.Equal(2, q1Live.Collectees.Count);
        Assert.Equal(1_821.00m, q1Live.TotalTcsCollected.Amount);
    }

    /// <summary>TCS Challan Reconciliation, collected side (<c>TcsChallanReconciliation.Build</c>).</summary>
    [Fact]
    public void Tcs_challan_reconciliation_does_not_count_an_optional_collection_until_regularised()
    {
        var (name, opt, _) = TcsBook(optionalDeposit: false);

        var (book, _) = Reload(name);
        var rec = Assert.Single(TcsChallanReconciliation.Build(book, Q1From, Q1To).Codes);
        Assert.Equal(1_180.00m, rec.Collected.Amount);
        Assert.Equal(0.00m, rec.Remaining.Amount);

        RegulariseOnDisk(name, opt);

        var (live, _) = Reload(name);
        var recLive = Assert.Single(TcsChallanReconciliation.Build(live, Q1From, Q1To).Codes);
        Assert.Equal(1_821.00m, recLive.Collected.Amount);
        Assert.Equal(641.00m, recLive.Remaining.Amount);
    }

    /// <summary>Form 27EQ challan block (<c>Form27EQ.ChallanIsLive</c>).</summary>
    [Fact]
    public void Form_27eq_has_no_challan_block_for_an_optional_stat_payment_until_regularised()
    {
        var (name, opt, _) = TcsBook(optionalDeposit: true);

        var (book, _) = Reload(name);
        var q1 = Form27EQ.Build(book, 2025, 1);
        Assert.Equal("10001", Assert.Single(q1.Challans).ChallanNo);
        Assert.Single(Records(FvuWriter.Write(q1), "CD"));

        RegulariseOnDisk(name, opt);

        var (live, _) = Reload(name);
        var q1Live = Form27EQ.Build(live, 2025, 1);
        Assert.Equal(new[] { "10001", "10002" }, q1Live.Challans.Select(ch => ch.ChallanNo).ToArray());
        Assert.Equal(2, Records(FvuWriter.Write(q1Live), "CD").Length);
    }

    /// <summary>TCS Outstanding (<c>TcsCoverage.ChallanIsLive</c>).</summary>
    [Fact]
    public void Tcs_outstanding_is_not_discharged_by_an_optional_stat_payment_until_regularised()
    {
        var (name, opt, _) = TcsBook(optionalDeposit: true);

        var (book, _) = Reload(name);
        var row = Assert.Single(Report.BuildTcsOutstanding(book, Q1To).Rows);
        Assert.Equal(1_821.00m, row.Collected.Amount);
        Assert.Equal(1_180.00m, row.Deposited.Amount);
        Assert.Equal(641.00m, row.Outstanding.Amount);

        RegulariseOnDisk(name, opt);

        var (live, _) = Reload(name);
        Assert.Equal(0.00m, Report.BuildTcsOutstanding(live, Q1To).Rows.Sum(r => r.Outstanding.Amount));
    }

    /// <summary>TCS Challan Reconciliation, deposited side (<c>TcsChallanReconciliation.ChallanHasLiveVoucher</c>).</summary>
    [Fact]
    public void Tcs_challan_reconciliation_does_not_count_an_optional_stat_payment_as_deposited_until_regularised()
    {
        var (name, opt, _) = TcsBook(optionalDeposit: true);

        var (book, _) = Reload(name);
        var rec = Assert.Single(TcsChallanReconciliation.Build(book, Q1From, Q1To).Codes);
        Assert.Equal(1_180.00m, rec.Deposited.Amount);
        Assert.Equal(641.00m, rec.Remaining.Amount);

        RegulariseOnDisk(name, opt);

        var (live, _) = Reload(name);
        var recLive = Assert.Single(TcsChallanReconciliation.Build(live, Q1From, Q1To).Codes);
        Assert.Equal(1_821.00m, recLive.Deposited.Amount);
        Assert.Equal(0.00m, recLive.Remaining.Amount);
    }

    /// <summary>
    /// The §206C(1H) cumulative threshold (<c>TcsService.ProjectPriorCumulative</c>), on an FY 2024-25 book (before
    /// the legacy nature's 1-Apr-2025 cut-off). A Regular ₹20,00,000 sale and an Optional ₹15,00,000 sale: a later
    /// ₹18,00,000.37 sale does not cross ₹50 lakh while the second is Optional, so it collects nothing (read back off
    /// a reload). After Ctrl+L the Optional sale counts, and a further ₹1,00,000 sale is wholly above the threshold.
    /// </summary>
    [Fact]
    public void An_optional_sale_does_not_count_toward_a_later_sales_206c_1h_threshold_until_regularised()
    {
        var fy2024 = new DateOnly(2024, 4, 1);
        var name = Unique("Opt TCS Threshold Co");
        var c = NewTcsCompany(name, fy2024);
        var (scrap, sales, buyer, _) = TcsMasters(c);
        BookTcsSale(c, scrap, sales, buyer, "6CR", new DateOnly(2024, 5, 10), 20_00_000m);
        var opt = BookTcsSale(c, scrap, sales, buyer, "6CR", new DateOnly(2024, 5, 20), 15_00_000m);
        new LedgerService(c).SetOptional(opt, true);
        _storage.Save(c);

        Guid next;
        {
            var (book, store) = Reload(name);
            next = BookTcsSale(book, book.StockItems.Single(i => i.Name == "Scrap Metal"), book.FindLedgerByName("Scrap Sales")!,
                book.FindLedgerByName("Scrap Buyer")!, "6CR", new DateOnly(2024, 6, 5), 18_00_000.37m);
            store.Save(book);
        }
        var (afterNext, _) = Reload(name);
        Assert.Equal(0.00m, afterNext.FindVoucher(next)!.Lines.Select(l => l.Tcs).OfType<TcsLineTax>().Single().TcsAmount.Amount);

        RegulariseOnDisk(name, opt);

        Guid further;
        {
            var (book, store) = Reload(name);
            further = BookTcsSale(book, book.StockItems.Single(i => i.Name == "Scrap Metal"), book.FindLedgerByName("Scrap Sales")!,
                book.FindLedgerByName("Scrap Buyer")!, "6CR", new DateOnly(2024, 6, 6), 1_00_000m);
            store.Save(book);
        }
        var (live, _) = Reload(name);
        var furtherTcs = live.FindVoucher(further)!.Lines.Select(l => l.Tcs).OfType<TcsLineTax>().Single();
        Assert.True(furtherTcs.TcsAmount.Amount > 0m, "after Ctrl+L the regularised sale must count toward the threshold");
        Assert.Equal(TdsService.NearestRupee(furtherTcs.AssessableValue.Amount * furtherTcs.RateBasisPoints / 10_000m).Amount,
            furtherTcs.TcsAmount.Amount);
    }
}
