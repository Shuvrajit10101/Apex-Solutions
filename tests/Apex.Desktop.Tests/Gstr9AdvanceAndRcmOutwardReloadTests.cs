using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Io;
using Apex.Ledger.Reports;
using Apex.Ledger.Services;
using Apex.Desktop.Services;
using Apex.Desktop.ViewModels;
using Apex.Desktop.Views;
using Xunit;
using static Apex.Desktop.Tests.Gstr9AdvanceRcmBook;

namespace Apex.Desktop.Tests;

/// <summary>
/// Wave 18 track nd — census 6.12, <c>T2-211</c>: GSTR-9 carried neither advances nor outward reverse-charge supplies.
/// Every assertion reads a figure off <see cref="Gstr9AdvanceRcmBook"/> RELOADED through a fresh
/// <see cref="CompanyStorage"/>: the record, the emitted JSON bytes, GSTR-9C, and the GST Annual Computation reached by
/// real keys.
///
/// <para><b>Grounding.</b> Official form (CBIC, CGST Rules 2017 Part B forms, 01-06-2021): Table 4F <i>"Advances on
/// which tax has been paid but invoice has not been issued (not covered under (A) to (E) above)"</i> — <i>"Table 11A of
/// FORM GSTR-1 may be used for filling up these details"</i>; Table 5C <i>"Supplies on which tax is to be paid by the
/// recipient on reverse charge basis"</i> — <i>"Table 4B of FORM GSTR-1 may be used"</i>; 5N <i>"Total Turnover (including
/// advances) (4N + 5M - 4G above)"</i>; GSTR-9C 5C / 5I <i>"Unadjusted advances at the end / beginning of the Financial
/// Year"</i>. Vendor (<c>help.tallysolutions.com/tally-prime/india-gst/gst-annual-computation-tally/</c>, last updated
/// 2026-04-15, opened by content 2026-12-21): the rows <i>"Advances on which tax has been paid but invoice has not been
/// issued"</i> and <i>"Outward supplies subject to reverse charge"</i>, the latter <i>"Displays the net values"</i>.</para>
/// </summary>
public sealed class Gstr9AdvanceAndRcmOutwardReloadTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ApexG9Adv_" + Guid.NewGuid().ToString("N"));
    private const string Name = "Advance Rcm Co";
    private const string BranchName = "Advance Rcm Branch Co";
    private const string PlainName = "Plain Annual Co";
    private readonly Guid _branch;

    public Gstr9AdvanceAndRcmOutwardReloadTests()
    {
        var storage = new CompanyStorage(_dir);
        var c = CompanyFactory.CreateSeeded(Name, FyFrom);
        Fill(c, withBranch: false);
        storage.Save(c);
        var b = CompanyFactory.CreateSeeded(BranchName, FyFrom);
        _branch = Fill(b, withBranch: true)!.Value;
        storage.Save(b);
        var p = CompanyFactory.CreateSeeded(PlainName, FyFrom);
        Fill(p, withBranch: false, withAdvances: false, withReverseCharge: false);
        storage.Save(p);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
    }

    public void Dispose()
    {
        try
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private Company Reload(string name = Name)
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var fresh = new CompanyStorage(_dir);
        return fresh.Load(fresh.ListCompanies().Single(e => e.Name == name));
    }

    private static string F(GstAnnualFigures f) => string.Join("|", new[] { f.Taxable, f.Igst, f.Cgst, f.Sgst, f.Cess }
        .Select(m => m.Amount.ToString("0.00", CultureInfo.InvariantCulture)));

    private static (DateOnly From, DateOnly To)[] Months() =>
        Enumerable.Range(0, 12).Select(i => (FyFrom.AddMonths(i), FyFrom.AddMonths(i + 1).AddDays(-1))).ToArray();

    // ======================================================================== GSTR-9 record, foots to GSTR-1

    /// <summary>4F is the year's GSTR-1 11A less 11B, head by head: the adjusted (A) and refunded (C) advances net to
    /// nothing, the de-taxed goods advance never appears, and the unadjusted 5,555.55 @ 18% inter-State remains.</summary>
    [Fact]
    public void Table_4F_is_the_years_GSTR1_11A_less_11B_head_by_head()
    {
        var c = Reload();
        var g9 = Gstr9.Build(c, FyFrom, FyTo);

        Assert.Equal(5_555.55m, g9.Table4FAdvanceValue.Amount);
        Assert.Equal(1_000.00m, g9.Table4FIgst.Amount);
        Assert.Equal(0m, g9.Table4FCgst.Amount);
        Assert.Equal(0m, g9.Table4FSgst.Amount);

        decimal value = 0m, igst = 0m, cgst = 0m, sgst = 0m;
        foreach (var (from, to) in Months())
        {
            var g1 = Gstr1.Build(c, from, to);
            value += g1.Table11A.Sum(r => r.AdvanceReceived.Amount) - g1.Table11B.Sum(r => r.AdvanceAdjusted.Amount);
            igst += g1.Table11A.Sum(r => r.Igst.Amount) - g1.Table11B.Sum(r => r.Igst.Amount);
            cgst += g1.Table11A.Sum(r => r.Cgst.Amount) - g1.Table11B.Sum(r => r.Cgst.Amount);
            sgst += g1.Table11A.Sum(r => r.Sgst.Amount) - g1.Table11B.Sum(r => r.Sgst.Amount);
        }
        Assert.Equal(value, g9.Table4FAdvanceValue.Amount);
        Assert.Equal(igst, g9.Table4FIgst.Amount);
        Assert.Equal(cgst, g9.Table4FCgst.Amount);
        Assert.Equal(sgst, g9.Table4FSgst.Amount);

        // 4N is "Supplies and advances on which tax is to be paid": the 4F tax is in the Table 4 total and in Table 9.
        Assert.Equal(2_222.22m + 1_000.00m, g9.Table4TotalTax.Amount);
        Assert.Equal(g9.Table4TotalTax, g9.Table9Payable);
    }

    /// <summary>5C is GSTR-1 Table 4B's supplies and 5H its credit notes; 5C − 5H + 5I foots to the year's 4B.</summary>
    [Fact]
    public void Table_5C_and_5H_are_GSTR1_4B_supplies_and_notes_and_foot_to_it()
    {
        var c = Reload();
        var g9 = Gstr9.Build(c, FyFrom, FyTo);

        Assert.Equal(8_888.89m, g9.Table5CRcmOutwardValue.Amount);
        Assert.Equal(1_234.56m, g9.Table5HCreditNotes.Amount);
        Assert.Equal(0m, g9.Table5IDebitNotes.Amount);
        Assert.Equal(7_654.33m, g9.Table5CNetOfNotes.Amount);
        Assert.Equal(Months().Sum(m => Gstr1.Build(c, m.From, m.To).Rcm4BOutwardValue.Amount), g9.Table5CNetOfNotes.Amount);

        // Neither the reverse-charge supply nor the advance leaks into the forward or exempt figures.
        Assert.Equal(12_345.67m, g9.Table4TaxableValue.Amount);
        Assert.Equal(0m, g9.Table5ExemptNilNonGst.Amount);
    }

    /// <summary>5N = 4N + 5M − 4G: taxable outward 12,345.67 + advances 5,555.55 + reverse charge net 7,654.33.</summary>
    [Fact]
    public void Table_5N_includes_the_advances_and_the_reverse_charge_supplies()
    {
        var g9 = Gstr9.Build(Reload(), FyFrom, FyTo);
        Assert.Equal(25_555.55m, g9.Table5NTurnover.Amount);
    }

    /// <summary>GSTR-9C: books turnover 20,000.00 + unadjusted advances at the year end 5,555.55 − at the start 0 = 5P,
    /// which equals 5Q (= 5N), so 5R is 0. Before this wave 5R read 7,654.33 (the reverse-charge supplies the return
    /// omitted). Table 11 is 0 because the books anchor now nets the release of an adjusted or refunded advance's tax.</summary>
    [Fact]
    public void Gstr9c_reconciles_turnover_and_tax_with_advances_and_reverse_charge()
    {
        var s = Gstr9c.Build(Reload(), FyFrom, FyTo);

        Assert.Equal(20_000.00m, s.Table5ABooksTurnover.Amount);
        Assert.Equal(5_555.55m, s.Table5CUnadjustedAdvancesEnd.Amount);
        Assert.Equal(0m, s.Table5IUnadjustedAdvancesBeginning.Amount);
        Assert.Equal(25_555.55m, s.Table5PAdjustedTurnover.Amount);
        Assert.Equal(25_555.55m, s.Table5QReturnTurnover.Amount);
        Assert.Equal(0m, s.Table5RUnreconciledTurnover.Amount);

        Assert.Equal(3_222.22m, s.Table9TaxPerReturn.Amount);
        Assert.Equal(3_222.22m, s.Table9TaxPerBooks.Amount);
        Assert.Equal(0m, s.Table11UnreconciledTax.Amount);
    }

    /// <summary>The emitted bytes: GSTR-9 carries 4F and 5C / 5H in paisa, and 9C its advance rows and a zero 5R.</summary>
    [Fact]
    public void The_emitted_GSTR9_and_9C_JSON_carry_the_new_rows()
    {
        var c = Reload();
        var g9 = Encoding.UTF8.GetString(GstReturnJson.Gstr9(c, FyFrom, FyTo));
        Assert.Contains("\"tbl4f_adv_value_paisa\": 555555", g9);
        Assert.Contains("\"tbl4f_adv_igst_paisa\": 100000", g9);
        Assert.DoesNotContain("tbl4f_adv_cgst_paisa", g9);   // a zero head is not written
        Assert.Contains("\"tbl4_total_tax_paisa\": 322222", g9);
        Assert.Contains("\"tbl5c_rcm_outward_paisa\": 888889", g9);
        Assert.Contains("\"tbl5h_credit_notes_paisa\": 123456", g9);
        Assert.Contains("\"tbl5n_turnover_paisa\": 2555555", g9);

        var g9c = Encoding.UTF8.GetString(GstReturnJson.Gstr9c(c, FyFrom, FyTo));
        Assert.Contains("\"tbl5c_unadjusted_advances_end_paisa\": 555555", g9c);
        Assert.Contains("\"tbl5r_unreconciled_turnover_paisa\": 0,", g9c);
        Assert.Contains("\"tbl11_unreconciled_tax_paisa\": 0,", g9c);
    }

    /// <summary>A book with neither an advance nor an outward reverse-charge supply writes none of the new keys, so its
    /// GSTR-9 and 9C bytes are the bytes it wrote before them.</summary>
    [Fact]
    public void A_book_without_either_writes_none_of_the_new_keys()
    {
        var c = Reload(PlainName);
        foreach (var json in new[]
                 {
                     Encoding.UTF8.GetString(GstReturnJson.Gstr9(c, FyFrom, FyTo)),
                     Encoding.UTF8.GetString(GstReturnJson.Gstr9c(c, FyFrom, FyTo)),
                 })
        {
            Assert.DoesNotContain("tbl4f_", json);
            Assert.DoesNotContain("tbl5c_", json);
            Assert.DoesNotContain("tbl5h_", json);
            Assert.DoesNotContain("tbl5i_", json);
            foreach (var key in new[] { "tbl4d_", "tbl4e_", "tbl5b_", "tbl6e_" }) Assert.DoesNotContain(key, json);   // T2-212
        }
    }

    /// <summary>A branch's advance is the branch's: its 4F and its 9C 5C carry it, and the primary's do not.</summary>
    [Fact]
    public void A_branch_advance_is_in_the_branch_4F_only()
    {
        var c = Reload(BranchName);
        var primary = Gstr9.Build(c, FyFrom, FyTo, GstRegistration.PrimaryId);
        var branch = Gstr9.Build(c, FyFrom, FyTo, _branch);

        Assert.Equal(5_555.55m, primary.Table4FAdvanceValue.Amount);
        Assert.Equal(4_444.44m, branch.Table4FAdvanceValue.Amount);
        Assert.Equal(400.00m, branch.Table4FCgst.Amount);
        Assert.Equal(400.00m, branch.Table4FSgst.Amount);
        Assert.Equal(4_444.44m, Gstr9c.Build(c, FyFrom, FyTo, _branch).Table5CUnadjustedAdvancesEnd.Amount);
        Assert.Equal(5_555.55m, Gstr9c.Build(c, FyFrom, FyTo, GstRegistration.PrimaryId).Table5CUnadjustedAdvancesEnd.Amount);
    }

    /// <summary>An advance received in the previous year and adjusted in this one: GSTR-1 11B of this year reverses it,
    /// so 4F is negative, 9C 5I carries it as an unadjusted advance at the start of the year, and both 5R and Table 11
    /// still reconcile to 0 on the reloaded book.</summary>
    [Fact]
    public void A_prior_year_advance_adjusted_this_year_is_9C_5I_and_still_reconciles()
    {
        const string name = "Prior Year Advance Co";
        var c = CompanyFactory.CreateSeeded(name, new DateOnly(2024, 4, 1));
        var gst = new GstService(c);
        gst.EnableGst(new GstConfig
        {
            HomeStateCode = Maharashtra, Gstin = GstinFor(Maharashtra, "AAPFU0939F"),
            RegistrationType = GstRegistrationType.Regular, ApplicableFrom = new DateOnly(2024, 4, 1),
            Periodicity = GstReturnPeriodicity.Monthly,
        });
        Apex.Ledger.Domain.Ledger Add(string n, string group, bool dr)
        {
            var l = new Apex.Ledger.Domain.Ledger(Guid.NewGuid(), n, c.FindGroupByName(group)!.Id, Money.Zero, dr);
            c.AddLedger(l);
            return l;
        }
        var consulting = Add("Consulting", "Sales Accounts", false);
        consulting.SalesPurchaseGst = new StockItemGstDetails
        { HsnSac = "998313", Taxability = GstTaxability.Taxable, RateBasisPoints = 1800, SupplyType = GstSupplyType.Services };
        var pune = Add("Pune Buyer", "Sundry Debtors", true);
        pune.PartyGst = new PartyGstDetails
        { RegistrationType = GstRegistrationType.Regular, Gstin = GstinFor(Maharashtra, "AAACR5055K"), StateCode = Maharashtra };
        var bank = Add("Bank", "Bank Accounts", true);
        var ledgers = new LedgerService(c);
        var advances = new AdvanceReceiptService(c);
        Guid TypeOf(VoucherBaseType b) => c.VoucherTypes.First(t => t.BaseType == b).Id;

        var receiptId = Guid.NewGuid();
        var posting = advances.BuildAdvanceReceipt(receiptId, true, new Money(2_345.67m), 1800, false, Maharashtra);
        var gross = 2_345.67m + posting.AdvanceTax.Amount;
        ledgers.Post(new Voucher(receiptId, TypeOf(VoucherBaseType.Receipt), new DateOnly(2025, 3, 20),
            new EntryLine[] { new(bank.Id, new Money(gross), DrCr.Debit), new(pune.Id, new Money(gross), DrCr.Credit) }
                .Concat(posting.TaxLines).ToList(), number: 1, partyId: pune.Id));
        var tax = gst.ComputeInvoiceTax([new GstService.TaxableLine(new Money(3_000.03m), 1800)], false, GstTaxDirection.Output);
        var invoice = ledgers.Post(new Voucher(Guid.NewGuid(), TypeOf(VoucherBaseType.Sales), new DateOnly(2025, 5, 14),
            new EntryLine[]
            {
                new(pune.Id, new Money(3_000.03m + tax.TotalTax.Amount), DrCr.Debit), new(consulting.Id, new Money(3_000.03m), DrCr.Credit),
            }.Concat(tax.TaxLines).ToList(), number: 2, partyId: pune.Id));
        ledgers.Post(new Voucher(Guid.NewGuid(), TypeOf(VoucherBaseType.Journal), new DateOnly(2025, 5, 14),
            advances.AdjustAgainstInvoice(c.FindAdvanceReceipt(posting.Receipt.Id)!, invoice.Id).ToList(), number: 3));
        new CompanyStorage(_dir).Save(c);

        var book = Reload(name);
        var g9 = Gstr9.Build(book, FyFrom, FyTo);
        Assert.Equal(-2_345.67m, g9.Table4FAdvanceValue.Amount);
        Assert.Equal(-211.11m, g9.Table4FCgst.Amount);
        Assert.Equal(-211.11m, g9.Table4FSgst.Amount);
        Assert.Equal(654.36m, g9.Table5NTurnover.Amount);

        var s = Gstr9c.Build(book, FyFrom, FyTo);
        Assert.Equal(3_000.03m, s.Table5ABooksTurnover.Amount);
        Assert.Equal(0m, s.Table5CUnadjustedAdvancesEnd.Amount);
        Assert.Equal(2_345.67m, s.Table5IUnadjustedAdvancesBeginning.Amount);
        Assert.Equal(0m, s.Table5RUnreconciledTurnover.Amount);
        Assert.Equal(117.79m, s.Table9TaxPerReturn.Amount);
        Assert.Equal(0m, s.Table11UnreconciledTax.Amount);

        // The previous year: the advance is received and unadjusted at its end, so its own 4F and 9C 5C carry it.
        var prior = Gstr9c.Build(book, new DateOnly(2024, 4, 1), new DateOnly(2025, 3, 31));
        Assert.Equal(2_345.67m, prior.Table5CUnadjustedAdvancesEnd.Amount);
        Assert.Equal(0m, prior.Table5RUnreconciledTurnover.Amount);
        Assert.Equal(0m, prior.Table11UnreconciledTax.Amount);
    }

    // ======================================================================== annual computation engine

    /// <summary>Both new sections: year = Σ months (each month's GSTR-1) = Σ month registers = Σ contributions = Σ
    /// breakup rows, and the annual figure is GSTR-9's.</summary>
    [Fact]
    public void The_4F_and_5C_sections_foot_at_every_level()
    {
        var c = Reload();
        var ret = Gstr9.Build(c, FyFrom, FyTo);
        foreach (var section in new[] { GstAnnualSection.Advances, GstAnnualSection.OutwardReverseCharge })
        {
            var annual = GstAnnualComputation.AnnualFigures(ret, section);
            Assert.False(annual.IsZero);
            var months = GstAnnualComputation.MonthlySummary(c, FyFrom, null, section);
            Assert.Equal(F(annual), F(months.Aggregate(GstAnnualFigures.Zero, (s, m) => s.Plus(m.Figures))));
            var registers = months.Select(m => GstAnnualComputation.Register(c, m.From, m.To, null, section)).ToList();
            Assert.All(registers, r => Assert.True(r.Unattributed.IsZero));
            var contributions = GstAnnualComputation.Contributions(c, FyFrom, FyTo, null, section);
            Assert.Equal(F(annual), F(GstAnnualComputation.Sum(contributions)));
            Assert.Equal(F(annual), F(GstAnnualComputation.Breakup(section, contributions)
                .Aggregate(GstAnnualFigures.Zero, (s, b) => s.Plus(b.Figures))));
        }

        Assert.Equal("5555.55|1000.00|0.00|0.00|0.00", F(GstAnnualComputation.AnnualFigures(ret, GstAnnualSection.Advances)));
        Assert.Equal("7654.33|0.00|0.00|0.00|0.00",
            F(GstAnnualComputation.AnnualFigures(ret, GstAnnualSection.OutwardReverseCharge)));
        var byPlace = GstAnnualComputation.Breakup(GstAnnualSection.Advances,
            GstAnnualComputation.Contributions(c, FyFrom, FyTo, null, GstAnnualSection.Advances)).ToDictionary(b => b.Key);
        Assert.Equal("5555.55|1000.00|0.00|0.00|0.00", F(byPlace[Gujarat].Figures));
        Assert.Equal("0.00|0.00|0.00|0.00|0.00", F(byPlace[Maharashtra].Figures));   // A and C both net out
    }

    /// <summary>Total Vouchers: the advance receipts, the refund and the reverse-charge supply and note are Included;
    /// the release journal and the goods advance are not relevant; nothing is left Uncertain. Before this wave the
    /// receipts, the refund, the journal and both reverse-charge documents were all Uncertain.</summary>
    [Fact]
    public void No_advance_or_reverse_charge_document_is_left_uncertain()
    {
        var c = Reload();
        var entries = GstAnnualComputation.Vouchers(c, FyFrom, FyTo, null);
        Assert.Empty(GstAnnualComputation.VouchersOf(entries, GstAnnualVoucherLine.Uncertain));
        var receiptType = c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Receipt).Id;
        var receipts = entries.Where(e => e.VoucherTypeId == receiptType).ToList();
        Assert.Equal(4, receipts.Count);
        Assert.Equal(3, receipts.Count(e => e.Status == GstAnnualVoucherStatus.Included));
        Assert.Equal("No GST in this voucher", receipts.Single(e => e.Status != GstAnnualVoucherStatus.Included).Reason);
        var journal = entries.Single(e => e.VoucherType == c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Journal).Name);
        Assert.Equal(GstAnnualVoucherStatus.NotRelevant, journal.Status);
        Assert.StartsWith("Releases the tax on an advance", journal.Reason);
    }

    // ======================================================================== real keys, fresh store

    private (MainWindowViewModel Vm, MainWindow W) OpenReport(string name = Name)
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var vm = new MainWindowViewModel(new CompanyStorage(_dir));
        vm.ShowCompanySelect();
        var bound = vm.Menu.Count + 2;
        for (var i = 0; i < bound && vm.Company is null; i++)
        {
            if (vm.Menu[vm.SelectedIndex].Label == name) vm.Menu[vm.SelectedIndex].Activate();
            else vm.MoveDown();
        }
        Assert.NotNull(vm.Company);
        var w = new MainWindow { DataContext = vm, Width = 1440, Height = 900 };
        w.Show();
        vm.ShowGateway();
        KdKeys.Pump(w);
        KdKeys.ArrowToAndEnter(w, vm, "Statutory Reports");
        KdKeys.ArrowToAndEnter(w, vm, "Annual Returns");
        KdKeys.ArrowToAndEnter(w, vm, "GST Annual Computation");
        Assert.Equal(ReportKind.GstAnnualComputation, vm.Reports!.Kind);
        return (vm, w);
    }

    /// <summary>Walks the real Down / Up keys to the drillable row labelled <paramref name="label"/> (bounded by the row
    /// count), presses Enter, returns the new level.</summary>
    private static ReportsViewModel Open(MainWindow w, MainWindowViewModel vm, string label)
    {
        var r = vm.Reports!;
        for (var i = 0; i <= r.Rows.Count; i++)
        {
            if (r.SelectedRow is { } sel && sel.Col1.Trim() == label)
            {
                KdKeys.Press(w, PhysicalKey.Enter);
                return vm.Reports!;
            }
            var target = r.Rows.ToList().FindIndex(x => x.Col1.Trim() == label && x.CanDrill);
            var at = r.SelectedRow is { } current ? r.Rows.IndexOf(current) : -1;
            KdKeys.Press(w, target < at ? PhysicalKey.ArrowUp : PhysicalKey.ArrowDown);
        }
        Assert.Fail($"'{label}' was not reachable with the Down key. Rows: {string.Join(" / ", r.Rows.Select(x => x.Col1))}");
        return r;
    }

    private static string Cells(ReportRow r) => $"{r.Col2}|{r.Col3}|{r.Col4}|{r.Col5}|{r.Col7}";

    private static ReportRow[] Vouchers(ReportsViewModel r) => r.Rows.Where(x => x.DrillVoucherId != Guid.Empty).ToArray();

    /// <summary>By keys: the summary shows 4F and 5C as rows of their own with GSTR-9's figures, and 5C its credit-note
    /// row; 4F → months → July's register → the receipt voucher; 5C → its credit notes → the note.</summary>
    [AvaloniaFact]
    public void The_4F_and_5C_rows_are_reached_and_drilled_by_keys()
    {
        var (vm, w) = OpenReport();
        try
        {
            var summary = vm.Reports!;
            var labels = summary.Rows.Select(r => r.Col1.Trim()).ToList();
            var adv = labels.IndexOf("4F  Advances on which tax has been paid but invoice has not been issued");
            var rcm = labels.IndexOf("5C  Outward supplies subject to reverse charge");
            Assert.True(adv > labels.IndexOf("4  Outward supplies on which tax is payable"));
            Assert.True(adv < labels.IndexOf("4G  Inward supplies on which tax is payable on reverse charge"));
            Assert.True(rcm > labels.IndexOf("5  Outward supplies on which tax is not payable"));
            Assert.Equal("5,555.55|1,000.00|||1,000.00", NormaliseZero(Cells(summary.Rows[adv])));
            Assert.Equal("7,654.33||||", NormaliseZero(Cells(summary.Rows[rcm])));
            Assert.Equal("-1,234.56||||", NormaliseZero(Cells(summary.Rows.Single(r =>
                r.Col1.Trim() == "Credit notes issued for outward supplies subject to reverse charge"))));

            var months = Open(w, vm, "4F  Advances on which tax has been paid but invoice has not been issued");
            Assert.Equal(GstAnnualComputationLevel.SectionMonths, months.GstAnnualComputationLevel);
            Assert.Equal("5,555.55|1,000.00|||1,000.00", NormaliseZero(Cells(months.Rows.Single(r => r.Col1 == "July 2025"))));
            Assert.Equal("-10,000.01||-900.00|-900.00|-1,800.00",
                NormaliseZero(Cells(months.Rows.Single(r => r.Col1 == "June 2025"))));
            var july = Open(w, vm, "July 2025");
            var receipt = Assert.Single(Vouchers(july));
            Assert.Equal("Total (as on GSTR-1 for the month)", july.Rows.Single(r => r.IsTotal).Col1.Trim());
            Open(w, vm, receipt.Col1);
            Assert.Equal(Screen.VoucherDetail, vm.CurrentScreen);
            Assert.Equal(receipt.DrillVoucherId, vm.VoucherDetail!.VoucherId);
            for (var i = 0; i < 3; i++) KdKeys.Press(w, PhysicalKey.Escape);
            Assert.Same(summary, vm.Reports);

            var notes = Open(w, vm, "Credit notes issued for outward supplies subject to reverse charge");
            var november = Open(w, vm, "November 2025");
            var note = Assert.Single(Vouchers(november));
            Assert.Equal("-1,234.56||||", NormaliseZero(Cells(note)));
            Assert.NotNull(notes);
        }
        finally { w.Close(); }
    }

    /// <summary>By keys: Annual Returns → GSTR-9 draws the 4F, 5C and 5H lines with the record's figures, and GSTR-9C its
    /// advance adjustments and a zero unreconciled turnover; the ordinary lines are where they were.</summary>
    [AvaloniaFact]
    public void The_GSTR9_and_9C_forms_show_the_new_lines_by_keys()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var vm = new MainWindowViewModel(new CompanyStorage(_dir));
        vm.ShowCompanySelect();
        var bound = vm.Menu.Count + 2;
        for (var i = 0; i < bound && vm.Company is null; i++)
        {
            if (vm.Menu[vm.SelectedIndex].Label == Name) vm.Menu[vm.SelectedIndex].Activate();
            else vm.MoveDown();
        }
        var w = new MainWindow { DataContext = vm, Width = 1440, Height = 900 };
        w.Show();
        try
        {
            vm.ShowGateway();
            KdKeys.Pump(w);
            KdKeys.ArrowToAndEnter(w, vm, "Statutory Reports");
            KdKeys.ArrowToAndEnter(w, vm, "Annual Returns");
            KdKeys.ArrowToAndEnter(w, vm, "GSTR-9");
            Assert.Equal(ReportKind.Gstr9AnnualReturn, vm.Reports!.Kind);
            var lines = vm.Reports!.PayrollRows.Select(r => $"{r.Cells[0].Text}={r.Cells[1].Text}").ToList();
            Assert.Contains("4F  Advances, invoice not issued — taxable value=5,555.55", lines);
            Assert.Contains("4F  Advances, invoice not issued — IGST=1,000.00", lines);
            Assert.Contains("4  Total tax payable=3,222.22", lines);
            Assert.Contains("5C  Supplies on which the recipient pays reverse charge=8,888.89", lines);
            Assert.Contains("5H  Credit notes on those supplies (−)=1,234.56", lines);
            Assert.Contains("5  Total turnover=25,555.55", lines);
            Assert.True(lines.FindIndex(l => l.StartsWith("4F  ", StringComparison.Ordinal))
                        < lines.FindIndex(l => l.StartsWith("4  Total tax payable", StringComparison.Ordinal)));

            KdKeys.Press(w, PhysicalKey.Escape);
            KdKeys.ArrowToAndEnter(w, vm, "GSTR-9C");
            Assert.Equal(ReportKind.Gstr9cReconciliation, vm.Reports!.Kind);
            var nine = vm.Reports!.PayrollRows.Select(r => $"{r.Cells[0].Text}={r.Cells[1].Text}").ToList();
            Assert.Contains("5  Turnover as per books=20,000.00", nine);
            Assert.Contains("5C  Unadjusted advances at the end of the year (+)=5,555.55", nine);
            Assert.Contains("5P  Turnover after adjustments=25,555.55", nine);
            Assert.Contains("5  Turnover as per returns=25,555.55", nine);
            Assert.Contains("5  Unreconciled turnover=0.00", nine);
            Assert.Contains("9-11  Unreconciled tax=0.00", nine);
        }
        finally { w.Close(); }
    }

    /// <summary>Blanks every zero cell however the grid draws it, so a figure string reads the same on screen and here.</summary>
    private static string NormaliseZero(string cells) =>
        string.Join("|", cells.Split('|').Select(c => c is "0.00" or "-" or "" ? "" : c));
}
