using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Services;
using Xunit;
using Domain = Apex.Ledger.Domain;

namespace Apex.Ledger.Tests;

/// <summary>
/// T2-188 (wave 15, kb review) — the Nature of Payment save's "altering that voucher is now refused" count
/// (<see cref="NatureOfPaymentRules.VouchersMovedBy"/>) must match what the re-carve refuses. Since the review fix the
/// re-carve also refuses a change of the Exempt-in-lieu-of-PAN stamp, so turning F12 <i>Allow transporter category</i>
/// on moves a below-threshold voucher of a declared transporter (TDS 0 before and after) into the refused set; the
/// count must include it, and must not include a non-transporter's below-threshold voucher.
/// </summary>
public class TransporterOptionMovedCountTests
{
    private static readonly DateOnly Fy = new(2025, 4, 1);

    private static (Company C, NatureOfPayment Nop) Book()
    {
        var c = CompanyFactory.CreateSeeded("Moved Count Co", Fy);
        new TdsTcsService(c).EnableTds(new TdsConfig { Tan = "MUMA12345B", DeductorType = DeductorType.Company });
        return (c, c.FindNatureOfPaymentByCode("194C")!);
    }

    private static void Post(Company c, NatureOfPayment nop, bool transporter, string name, decimal rupees)
    {
        var party = new Domain.Ledger(Guid.NewGuid(), name, c.FindGroupByName("Sundry Creditors")!.Id, Money.Zero, false)
        {
            TdsApplicable = true, TdsNatureOfPaymentId = nop.Id, DeducteeType = DeducteeType.Firm,
            PartyPan = "AAPFU0939F", IsTransporter = transporter,
        };
        c.AddLedger(party);
        var freight = c.FindLedgerByName("Count Freight") ?? AddFreight(c);
        var gross = Money.FromRupees(rupees);
        var carve = new TdsService(c).BuildCarveOut(gross, gross, nop, party, new DateOnly(2025, 6, 2));
        var lines = new List<EntryLine> { new(freight.Id, gross, DrCr.Debit), carve.PartyLine };
        if (carve.TdsPayableLine is { } p) lines.Add(p);
        new LedgerService(c).Post(new Voucher(Guid.NewGuid(),
            c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Journal).Id, new DateOnly(2025, 6, 2), lines));
    }

    private static Domain.Ledger AddFreight(Company c)
    {
        var l = new Domain.Ledger(Guid.NewGuid(), "Count Freight", c.FindGroupByName("Indirect Expenses")!.Id, Money.Zero, true);
        c.AddLedger(l);
        return l;
    }

    /// <summary><b>Mutation (kbrev M8):</b> dropping <c>|| after.ExemptInLieuOfPan != t.ExemptInLieuOfPan</c> from
    /// <c>refusedAfter</c> → the transporter's below-threshold voucher is not counted (red).</summary>
    [Fact]
    public void Turning_the_option_on_counts_a_declared_transporters_below_threshold_voucher_only()
    {
        var (c, nop) = Book();
        Post(c, nop, transporter: true, "Count Carrier", 10_000m);      // below threshold, posted with the option OFF
        Post(c, nop, transporter: false, "Count Contractor", 10_000m);  // below threshold, never exempt
        var moved = NatureOfPaymentRules.VouchersMovedBy(c, nop, nop.WithAllowTransporterCategory(true));
        var v = Assert.Single(moved);
        Assert.Contains(v.Lines, l => l.LedgerId == c.FindLedgerByName("Count Carrier")!.Id);
        Assert.Empty(NatureOfPaymentRules.VouchersMovedBy(c, nop, nop));   // no change, nothing counted
    }
}
