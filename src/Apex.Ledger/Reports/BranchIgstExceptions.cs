using Apex.Ledger.Domain;

namespace Apex.Ledger.Reports;

/// <summary>One voucher an earlier build taxed by the FIRST registration's State although it is recorded under a branch.</summary>
/// <param name="VoucherId">The voucher, so the row drills to it.</param>
/// <param name="Registration">The branch registration it is recorded under: its name and GSTIN.</param>
/// <param name="RegistrationState">That registration's State code, which is also the party's.</param>
/// <param name="Igst">The IGST it posted.</param>
public sealed record BranchIgstExceptionRow(
    Guid VoucherId, DateOnly Date, string VoucherType, string Number, string Party, string PartyState,
    string Registration, string RegistrationState, Money Igst);

/// <summary>
/// 🔴 <b>T2-227 (wave 19, track pb; census 6.8, 6.23; IV-591) — THE BRANCH VOUCHERS THE OLDER RULE TAXED AS
/// INTER-STATE.</b> Before PR #241 (T2-209) every voucher was routed against the company's FIRST registration, so a
/// branch's sale to a buyer in the branch's own State posted IGST. Since then the rule compares the buyer with the
/// registration the voucher is recorded under (CGST Act s.25(4): each registration is a distinct person), and such a
/// voucher is kept as posted: GSTR-1 files it with no place of supply (IGST in the supplier's own State has none) and
/// altering it is refused. This list is how the operator finds them; the remedy is a credit note and a fresh invoice
/// under the branch.
///
/// <para><b>OURS (IV-591).</b> No vendor page speaks of a voucher a different build taxed; the list, its columns and its
/// place under Exception Reports are ours. A voucher is listed when ALL of these hold, every one read off the book as it
/// stands: it is recorded under a registration other than the first; it posted forward tax as IGST
/// (<see cref="GstReportSupport.PostedForwardRouting"/>); the rule today routes it intra-State under its own
/// registration; and the same rule under the first registration routes it inter-State — which is the IGST the older
/// build posted. A party typed SEZ is inter-State under either, so it is never listed (T2-226).</para>
/// </summary>
public static class BranchIgstExceptions
{
    /// <summary>Whether <paramref name="voucher"/> is one the older rule taxed as inter-State (see the class note).</summary>
    public static bool IsAffected(Company company, Voucher voucher)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(voucher);
        var registration = GstReportSupport.RegistrationOf(voucher);
        if (registration == GstRegistration.PrimaryId) return false;
        if (company.Gst?.FindRegistration(registration) is null) return false;
        if (GstReportSupport.PostedForwardRouting(voucher) != true) return false;
        var party = voucher.PartyId is Guid pid ? company.FindLedger(pid)?.PartyGst : null;
        return GstReportSupport.RoutingOf(company, party, registration) == false
            && GstReportSupport.RoutingOf(company, party, GstRegistration.PrimaryId) == true;
    }

    /// <summary>
    /// The refusal an alteration of such a voucher gives, naming the branch registration; <c>null</c> for any other
    /// voucher. Read by the voucher screen so the operator is told the cause rather than "a master moved".
    /// </summary>
    public static string? AlterationRefusal(Company company, Voucher voucher)
    {
        if (!IsAffected(company, voucher)) return null;
        var reg = company.Gst!.FindRegistration(GstReportSupport.RegistrationOf(voucher))!;
        return $"This voucher is recorded under the registration {Describe(reg)}, in the same State as the party, but an "
             + "earlier build taxed it with IGST by comparing the party with the company's first registration. Under "
             + $"{reg.Name} it is a local supply, so it cannot be re-saved with the IGST it carries, and GSTR-1 files it "
             + "with no place of supply. Raise a credit note against it and a fresh invoice under that registration. "
             + "Exception Reports > Branch Vouchers Taxed as Inter-State lists every such voucher.";
    }

    /// <summary>Every affected voucher dated in [<paramref name="from"/>, <paramref name="to"/>], optionally only those
    /// recorded under <paramref name="registrationId"/>, by date then number. Cancelled vouchers are left out: they file
    /// nothing.</summary>
    public static IReadOnlyList<BranchIgstExceptionRow> Build(
        Company company, DateOnly from, DateOnly to, Guid? registrationId = null)
    {
        ArgumentNullException.ThrowIfNull(company);
        var rows = new List<BranchIgstExceptionRow>();
        if (company.Gst is null) return rows;

        foreach (var v in company.Vouchers.OrderBy(v => v.Date).ThenBy(v => v.Number))
        {
            if (v.Cancelled || v.Date < from || v.Date > to) continue;
            if (registrationId is { } scope && GstReportSupport.RegistrationOf(v) != scope) continue;
            if (!IsAffected(company, v)) continue;

            var reg = company.Gst.FindRegistration(GstReportSupport.RegistrationOf(v))!;
            var party = v.PartyId is Guid pid ? company.FindLedger(pid) : null;
            var igst = v.Lines.Where(l => l.Gst is { IsReverseCharge: false, TaxHead: GstTaxHead.Integrated }).Sum(l => l.Amount.Amount);
            rows.Add(new BranchIgstExceptionRow(
                v.Id, v.Date, company.FindVoucherType(v.TypeId)?.Name ?? string.Empty, company.FormatVoucherNumber(v),
                party?.Name ?? string.Empty, party?.PartyGst?.StateCode ?? string.Empty,
                Describe(reg), reg.StateCode, new Money(igst)));
        }
        return rows;
    }

    private static string Describe(GstRegistration reg) =>
        string.IsNullOrWhiteSpace(reg.Gstin) ? reg.Name : $"{reg.Name} ({reg.Gstin})";
}
