using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Io;
using Apex.Ledger.Reports;
using Apex.Ledger.Services;
using Apex.Desktop.Services;
using Apex.Desktop.ViewModels;
using Xunit;
using DomainLedger = Apex.Ledger.Domain.Ledger;

namespace Apex.Desktop.Tests;

/// <summary>
/// <b>Wave 20, landing of track qc on top of track qa (T2-237 with T2-239).</b> Track qa files an advance for an export or
/// an SEZ supply in GSTR-3B 3.1(b) instead of 3.1(a). The set-off liability (<see cref="GstOutputLiability"/>) must still be
/// the tax of 3.1(a) + 3.1(b), so such an advance is as payable as before and Run Set-Off still clears the Output IGST
/// ledger. Every figure is read off a book RELOADED through a fresh <see cref="CompanyStorage"/>.
///
/// <para>The book (Maharashtra dealer, FY 2025-26, monthly, no input credit):</para>
/// <list type="bullet">
///   <item>Apr: SEZ unit advance 1,111.11 = IGST <b>200.00 in 3.1(b)</b>; local sale 1,001.01 = 90.09 / 90.09.</item>
///   <item>May: overseas advance 555.55 = IGST <b>100.00 in 3.1(b)</b>; Surat advance 777.77 = IGST 140.00 in 3.1(a).</item>
///   <item>Jun: the SEZ advance refunded = IGST <b>−200.00 in 3.1(b)</b>: nothing payable, 200.00 carried.</item>
///   <item>Jul: export on payment of IGST 5,555.55 = 1,000.00 in 3.1(b): 800.00 payable.</item>
/// </list>
/// </summary>
public sealed class ZeroRatedAdvanceSetOffLiabilityReloadTests : IDisposable
{
    private const string Name = "Zero Rated Advance Co";
    private static readonly DateOnly FyFrom = new(2025, 4, 1);
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ApexZrAdvSetOff_" + Guid.NewGuid().ToString("N"));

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

    private void Create()
    {
        var c = CompanyFactory.CreateSeeded(Name, FyFrom);
        var gst = new GstService(c);
        gst.EnableGst(new GstConfig
        {
            HomeStateCode = "27", Gstin = Gstr9AdvanceRcmBook.GstinFor("27", "AAPFU0939F"),
            RegistrationType = GstRegistrationType.Regular, ApplicableFrom = FyFrom, Periodicity = GstReturnPeriodicity.Monthly,
        });

        DomainLedger Add(string name, string group, bool dr, PartyGstDetails? party = null)
        {
            var l = new DomainLedger(Guid.NewGuid(), name, c.FindGroupByName(group)!.Id, Money.Zero, dr) { PartyGst = party };
            c.AddLedger(l);
            return l;
        }
        PartyGstDetails Regular(string state, string pan, GstPartyType type = GstPartyType.NotApplicable) => new()
        {
            RegistrationType = GstRegistrationType.Regular, Gstin = Gstr9AdvanceRcmBook.GstinFor(state, pan), StateCode = state,
            PartyType = type,
        };

        var consulting = Add("Consulting", "Sales Accounts", false);
        consulting.SalesPurchaseGst = new StockItemGstDetails
        { HsnSac = "998313", Taxability = GstTaxability.Taxable, RateBasisPoints = 1800, SupplyType = GstSupplyType.Services };
        var pune = Add("Pune Buyer", "Sundry Debtors", true, Regular("27", "AAACR5055K"));
        var surat = Add("Surat Buyer", "Sundry Debtors", true, Regular("24", "AAACC1206D"));
        var sez = Add("Chennai Sez Unit", "Sundry Debtors", true, Regular("33", "AABCS1429B", GstPartyType.Sez));
        var dubai = Add("Dubai Buyer", "Sundry Debtors", true,
            new PartyGstDetails { RegistrationType = GstRegistrationType.Unregistered, StateCode = "96" });
        var bank = Add("HDFC Bank", "Bank Accounts", true);

        var ledgers = new LedgerService(c);
        var advances = new AdvanceReceiptService(c);
        var number = 0;
        Voucher Post(VoucherBaseType type, DateOnly date, IEnumerable<EntryLine> lines, Guid party, Guid? id = null) =>
            ledgers.Post(new Voucher(id ?? Guid.NewGuid(), c.VoucherTypes.First(t => t.BaseType == type).Id, date,
                lines.ToList(), number: ++number, partyId: party));

        void Sale(DateOnly date, DomainLedger to, decimal value, bool inter)
        {
            var tax = gst.ComputeInvoiceTax([new GstService.TaxableLine(new Money(value), 1800)], inter, GstTaxDirection.Output);
            Post(VoucherBaseType.Sales, date, new List<EntryLine>
            {
                new(to.Id, new Money(value + tax.TotalTax.Amount), DrCr.Debit), new(consulting.Id, new Money(value), DrCr.Credit),
            }.Concat(tax.TaxLines), to.Id);
        }
        Guid Advance(DateOnly date, DomainLedger from, decimal net)
        {
            var id = Guid.NewGuid();
            var posting = advances.BuildAdvanceReceipt(id, true, new Money(net), 1800, true, from.PartyGst!.StateCode);
            var gross = new Money(net + posting.AdvanceTax.Amount);
            Post(VoucherBaseType.Receipt, date, new List<EntryLine>
            { new(bank.Id, gross, DrCr.Debit), new(from.Id, gross, DrCr.Credit) }.Concat(posting.TaxLines), from.Id, id);
            return posting.Receipt.Id;
        }

        var sezAdvance = Advance(new DateOnly(2025, 4, 10), sez, 1_111.11m);
        Sale(new DateOnly(2025, 4, 20), pune, 1_001.01m, false);
        Advance(new DateOnly(2025, 5, 5), dubai, 555.55m);
        Advance(new DateOnly(2025, 5, 12), surat, 777.77m);

        var refunded = c.FindAdvanceReceipt(sezAdvance)!;
        var refundId = Guid.NewGuid();
        var refundGross = new Money(refunded.AdvanceAmount.Amount + refunded.AdvanceTax.Amount);
        Post(VoucherBaseType.Payment, new DateOnly(2025, 6, 9), new List<EntryLine>
        { new(sez.Id, refundGross, DrCr.Debit), new(bank.Id, refundGross, DrCr.Credit) }.Concat(advances.Refund(refunded, refundId)),
            sez.Id, refundId);

        Sale(new DateOnly(2025, 7, 15), dubai, 5_555.55m, true);
        new CompanyStorage(_dir).Save(c);
    }

    private (CompanyStorage Storage, Company Company) Reload()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var fresh = new CompanyStorage(_dir);
        return (fresh, fresh.Load(fresh.ListCompanies().Single(e => e.Name == Name)));
    }

    private static string A(decimal rupees) => rupees.ToString("#,##0.00", CultureInfo.InvariantCulture);

    /// <summary>
    /// Month by month on a freshly reloaded book: the liability the engine and the Run Set-Off page state is the tax the
    /// emitted GSTR-3B JSON files in 3.1(a) + 3.1(b), with the export and SEZ advances standing in 3.1(b); and once the
    /// set-off is run and the cash paid, the Output IGST ledger holds only what is carried forward.
    /// </summary>
    [Fact]
    public void The_set_off_liability_is_the_filed_3_1a_plus_3_1b_tax_when_an_export_or_SEZ_advance_is_in_3_1b()
    {
        Create();
        void Month(int month, string rowA, string rowB, string payable, string igstBalanceAfter)
        {
            var at = new DateOnly(2025, month, 1);
            var to = at.AddMonths(1).AddDays(-1);
            var (storage, c) = Reload();

            // The filed return, off its emitted bytes: "cgst sgst igst" of row (a), and the IGST of row (b).
            using var j = JsonDocument.Parse(GstReturnJson.Gstr3b(c, at, to));
            decimal R(string key) => j.RootElement.TryGetProperty(key, out var p) ? p.GetInt64() / 100m : 0m;
            Assert.Equal(rowA, $"{A(R("tbl3_1a_camt_paisa"))} {A(R("tbl3_1a_samt_paisa"))} {A(R("tbl3_1a_iamt_paisa"))}");
            Assert.Equal(rowB, A(R("tbl3_1b_iamt_paisa")));

            // The liability is exactly that tax, per head.
            var liability = GstOutputLiability.Build(c, at, to);
            Assert.Equal(R("tbl3_1a_camt_paisa"), liability.Filed.Cgst);
            Assert.Equal(R("tbl3_1a_samt_paisa"), liability.Filed.Sgst);
            Assert.Equal(R("tbl3_1a_iamt_paisa") + R("tbl3_1b_iamt_paisa"), liability.Filed.Igst);
            var filed = Gstr3b.Build(c, at, to);
            Assert.Equal(filed.Filed31aIgst.Amount + filed.Filed31bIgst.Amount, liability.Filed.Igst);
            Assert.Equal(payable, $"{A(liability.Payable.Cgst)} {A(liability.Payable.Sgst)} {A(liability.Payable.Igst)}");

            // And the page states it, discharges it, and leaves the Output IGST ledger where the return says.
            var page = new RunSetOffViewModel(c, storage);
            page.SelectedPeriod = page.Periods.Single(p => p.MonthStart == at);
            Assert.Equal(payable, $"{page.LiabCgstText} {page.LiabSgstText} {page.LiabIgstText}");
            if (payable == "0.00 0.00 0.00")
            {
                Assert.False(page.PostSetOff());
            }
            else
            {
                foreach (var (head, paisa) in new[]
                {
                    (GstTaxHead.Central, page.Allocation.CashCgst), (GstTaxHead.State, page.Allocation.CashSgst),
                    (GstTaxHead.Integrated, page.Allocation.CashIgst),
                })
                {
                    if (paisa <= 0) continue;
                    page.ChallanHead = head;
                    page.ChallanAmountText = (paisa / 100m).ToString("0.00", CultureInfo.InvariantCulture);
                    page.Cpin = "25CPIN00000000001";
                    page.Cin = "CIN" + head + month;
                    Assert.True(page.DepositChallan(), page.Message);
                }
                // The book holds no input credit, so there is no journal to post: the whole liability is paid in cash.
                Assert.Empty(page.Allocation.Lines);
                Assert.True(page.PayResidualCash(), page.Message);
            }

            var after = Reload().Company;
            var output = new GstService(after).FindTaxLedger(GstTaxHead.Integrated, GstTaxDirection.Output)!;
            Assert.Equal(igstBalanceAfter, A(LedgerBalances.SignedClosing(after, output, to)));
        }

        Month(4, "90.09 90.09 0.00", "200.00", "90.09 90.09 200.00", "0.00");
        Month(5, "0.00 0.00 140.00", "100.00", "0.00 0.00 240.00", "0.00");
        Month(6, "0.00 0.00 0.00", "-200.00", "0.00 0.00 0.00", "200.00");
        Month(7, "0.00 0.00 0.00", "1,000.00", "0.00 0.00 800.00", "0.00");
    }
}
