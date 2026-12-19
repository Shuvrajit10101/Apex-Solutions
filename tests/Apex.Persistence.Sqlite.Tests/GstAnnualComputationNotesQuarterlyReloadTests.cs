using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Reports;
using Apex.Ledger.Services;
using Apex.Persistence.Sqlite;
using Xunit;
using Domain = Apex.Ledger.Domain;

namespace Apex.Persistence.Sqlite.Tests;

/// <summary>
/// Wave 16 track la, finish pass (census 6.12 O1 / O4, IV-463). The GST Annual Computation's footing on the two shapes
/// the first build's book never held: <b>credit notes</b> (one §34-linked to a sale, one unlinked return note) and a
/// <b>quarterly (QRMP) filer</b>, whose GSTR-9 is the sum of FOUR quarterly returns while the annual computation's
/// monthly summary shows twelve months. IV-458 claims the monthly summary still foots for a quarterly filer; this is the
/// test that claim did not have.
///
/// <para>The book (odd paisa, services under SAC 998313, Maharashtra, intra-state, QUARTERLY): sale @ 18% 2,222.22
/// (April, CGST 200.00), sale @ 12% 1,111.11 (May, CGST 66.67), a credit note LINKED to the April sale @ 18% 555.55
/// (June, CGST 50.00), an UNLINKED credit note @ 12% 111.11 (July, CGST 6.67). Every figure is read off the book saved
/// and re-loaded through a fresh <see cref="SqliteCompanyStore"/>.</para>
/// </summary>
public sealed class GstAnnualComputationNotesQuarterlyReloadTests
{
    private static readonly DateOnly FyFrom = new(2024, 4, 1);
    private static readonly DateOnly FyTo = new(2025, 3, 31);
    private const string GstinOwn = "27AAPFU0939F1ZV";
    private const string GstinBuyer = "27AAACR5055K1Z5";
    private const string Sac = "998313";

    /// <summary>Every section: the twelve months sum to the QUARTERLY-built GSTR-9 figure, every month's voucher
    /// register sums to that month with nothing unattributed, and the two notes stand in the register NEGATIVE.</summary>
    [Fact]
    public void Quarterly_filer_months_and_registers_foot_to_gstr9_with_both_credit_notes_netted()
    {
        var (c, linkedNote, unlinkedNote) = Reload(Book());
        Assert.Equal(GstReturnPeriodicity.Quarterly, c.Gst!.Periodicity);

        var ret = Gstr9.Build(c, FyFrom, FyTo);
        Assert.Equal(2_666.67m, ret.Table4TaxableValue.Amount);   // 2,222.22 + 1,111.11 − 555.55 − 111.11
        Assert.Equal(210.00m, ret.Table4Cgst.Amount);             // 200.00 + 66.67 − 50.00 − 6.67

        foreach (var section in Enum.GetValues<GstAnnualSection>())
        {
            var annual = GstAnnualComputation.AnnualFigures(ret, section);
            var months = GstAnnualComputation.MonthlySummary(c, FyFrom, null, section);
            Assert.Equal(12, months.Count);
            Assert.Equal(annual, months.Aggregate(GstAnnualFigures.Zero, (s, m) => s.Plus(m.Figures)));
            var registers = GstAnnualFigures.Zero;
            foreach (var m in months)
            {
                var register = GstAnnualComputation.Register(c, m.From, m.To, null, section);
                Assert.True(register.Unattributed.IsZero, $"{section} {m.From}: unattributed {register.Unattributed}");
                registers = register.Rows.Aggregate(registers, (s, r) => s.Plus(r.Figures));
            }
            Assert.Equal(annual, registers);
        }

        var june = GstAnnualComputation.Register(c, new DateOnly(2024, 6, 1), new DateOnly(2024, 6, 30), null,
            GstAnnualSection.OutwardTaxable);
        var linked = Assert.Single(june.Rows);
        Assert.Equal(linkedNote, linked.VoucherId);
        Assert.Equal(-555.55m, linked.Figures.Taxable.Amount);
        Assert.Equal(-50.00m, linked.Figures.Cgst.Amount);

        var july = GstAnnualComputation.Register(c, new DateOnly(2024, 7, 1), new DateOnly(2024, 7, 31), null,
            GstAnnualSection.OutwardTaxable);
        var unlinked = Assert.Single(july.Rows);
        Assert.Equal(unlinkedNote, unlinked.VoucherId);
        Assert.Equal(-111.11m, unlinked.Figures.Taxable.Amount);
        Assert.Equal(-6.67m, unlinked.Figures.Cgst.Amount);
    }

    /// <summary>O4 with notes: one row per rate, each netted by its own note; the rate rows sum to the quarterly-built
    /// Table 17 row; each rate row's vouchers (the note among them, negative) sum to it.</summary>
    [Fact]
    public void Quarterly_filer_rate_rows_net_their_notes_and_foot_to_table_17()
    {
        var (c, linkedNote, unlinkedNote) = Reload(Book());
        var ret = Gstr9.Build(c, FyFrom, FyTo);
        var t17 = Assert.Single(ret.Table17Hsn);
        Assert.Equal(Sac, t17.HsnSac);

        var rows = GstAnnualComputation.HsnSummary(c, FyFrom, FyTo, null, inward: false);
        Assert.Equal(
            new[] { $"{Sac}@1200=1000.00/60.00", $"{Sac}@1800=1666.67/150.00" },
            rows.Select(r => $"{r.HsnSac}@{r.RateBasisPoints}={r.Figures.Taxable.Amount:0.00}/{r.Figures.Cgst.Amount:0.00}")
                .ToArray());
        Assert.Equal(new GstAnnualFigures(t17.TaxableValue, t17.Igst, t17.Cgst, t17.Sgst, t17.Cess),
            rows.Aggregate(GstAnnualFigures.Zero, (s, r) => s.Plus(r.Figures)));

        var at18 = GstAnnualComputation.HsnTransactions(c, FyFrom, FyTo, null, false, Sac, 1800);
        Assert.Equal(rows.Single(r => r.RateBasisPoints == 1800).Figures,
            at18.Aggregate(GstAnnualFigures.Zero, (s, t) => s.Plus(t.Figures)));
        Assert.Equal(-555.55m, at18.Single(t => t.VoucherId == linkedNote).Figures.Taxable.Amount);

        var at12 = GstAnnualComputation.HsnTransactions(c, FyFrom, FyTo, null, false, Sac, 1200);
        Assert.Equal(rows.Single(r => r.RateBasisPoints == 1200).Figures,
            at12.Aggregate(GstAnnualFigures.Zero, (s, t) => s.Plus(t.Figures)));
        Assert.Equal(-111.11m, at12.Single(t => t.VoucherId == unlinkedNote).Figures.Taxable.Amount);

        // The Registration Period View's months tile the same year.
        Assert.Equal(rows.Aggregate(GstAnnualFigures.Zero, (s, r) => s.Plus(r.Figures)),
            GstAnnualComputation.HsnPeriods(c, FyFrom, null, inward: false)
                .Aggregate(GstAnnualFigures.Zero, (s, m) => s.Plus(m.Figures)));
    }

    // ================================================================ fixture

    private static (Company Book, Guid LinkedNote, Guid UnlinkedNote) Book()
    {
        var c = CompanyFactory.CreateSeeded("Annual Computation Notes Co", FyFrom);
        var gst = new GstService(c);
        gst.EnableGst(new GstConfig
        {
            HomeStateCode = "27", Gstin = GstinOwn, RegistrationType = GstRegistrationType.Regular,
            ApplicableFrom = FyFrom, Periodicity = GstReturnPeriodicity.Quarterly,
        });

        var s18 = Add(c, "Consulting 18", "Sales Accounts", false);
        s18.SalesPurchaseGst = new StockItemGstDetails
        { HsnSac = Sac, Taxability = GstTaxability.Taxable, RateBasisPoints = 1800, SupplyType = GstSupplyType.Services };
        var s12 = Add(c, "Consulting 12", "Sales Accounts", false);
        s12.SalesPurchaseGst = new StockItemGstDetails
        { HsnSac = Sac, Taxability = GstTaxability.Taxable, RateBasisPoints = 1200, SupplyType = GstSupplyType.Services };
        var debtor = Add(c, "Buyer", "Sundry Debtors", true);
        debtor.PartyGst = new PartyGstDetails
        { RegistrationType = GstRegistrationType.Regular, Gstin = GstinBuyer, StateCode = "27" };

        var ledgers = new LedgerService(c);
        Guid TypeOf(VoucherBaseType b) => c.VoucherTypes.First(t => t.BaseType == b).Id;
        var number = 0;

        Voucher Post(VoucherBaseType type, Domain.Ledger income, decimal value, int rate, DateOnly date, Guid? id = null)
        {
            var note = type == VoucherBaseType.CreditNote;
            var tax = gst.ComputeInvoiceTax(new[] { new GstService.TaxableLine(new Money(value), rate) }, false,
                GstTaxDirection.Output, reverseSides: note);
            var lines = new List<EntryLine>
            {
                new(debtor.Id, new Money(value + tax.TotalTax.Amount), note ? DrCr.Credit : DrCr.Debit),
                new(income.Id, new Money(value), note ? DrCr.Debit : DrCr.Credit),
            };
            lines.AddRange(tax.TaxLines);
            return ledgers.Post(new Voucher(id ?? Guid.NewGuid(), TypeOf(type), date, lines, number: ++number,
                partyId: debtor.Id));
        }

        var aprilSale = Post(VoucherBaseType.Sales, s18, 2_222.22m, 1800, new DateOnly(2024, 4, 10));
        Post(VoucherBaseType.Sales, s12, 1_111.11m, 1200, new DateOnly(2024, 5, 10));

        var linkedNote = Guid.NewGuid();
        c.AddCreditDebitNoteLink(new GstCreditDebitNoteLink(
            Guid.NewGuid(), linkedNote, CdnType.Credit, aprilSale.Id, "1", aprilSale.Date, "01 Sales return"));
        Post(VoucherBaseType.CreditNote, s18, 555.55m, 1800, new DateOnly(2024, 6, 10), linkedNote);
        var unlinked = Post(VoucherBaseType.CreditNote, s12, 111.11m, 1200, new DateOnly(2024, 7, 10));
        return (c, linkedNote, unlinked.Id);
    }

    private static (Company, Guid, Guid) Reload((Company Book, Guid Linked, Guid Unlinked) original)
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"apex-gac-notes-{Guid.NewGuid():N}.db");
        try
        {
            using (var write = new SqliteCompanyStore(dbPath))
                write.Save(original.Book);
            using var read = new SqliteCompanyStore(dbPath);
            return (read.Load(original.Book.Id)!, original.Linked, original.Unlinked);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { File.Delete(dbPath); } catch (IOException) { }
        }
    }

    private static Domain.Ledger Add(Company c, string name, string groupName, bool openingIsDebit)
    {
        var l = new Domain.Ledger(Guid.NewGuid(), name, c.FindGroupByName(groupName)!.Id, Money.Zero, openingIsDebit);
        c.AddLedger(l);
        return l;
    }
}
