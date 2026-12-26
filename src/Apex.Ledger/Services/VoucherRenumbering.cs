using System;
using System.Collections.Generic;
using System.Linq;
using Apex.Ledger.Domain;

namespace Apex.Ledger.Services;

/// <summary>
/// The one writer of a planned renumbering, shared by <see cref="VoucherInsertion.Apply"/> and
/// <see cref="VoucherDeletionNumbering.Apply"/> so that inserting and deleting cannot renumber differently.
///
/// <para><b>What it carries besides the number.</b> A GST credit or debit note stores the number of its original
/// invoice as text (<see cref="GstCreditDebitNoteLink.OriginalInvoiceNumber"/>), and GSTR-1 Table 9B reports
/// that text. When the linked invoice is renumbered and the stored text is the number the invoice carried, the
/// text moves with it; otherwise the note would go on naming a number that now belongs to another invoice. A
/// stored text that is NOT the invoice's rendered number (a reference the operator typed) is left alone.
/// Ours: the vendor's pages say nothing about a note's reference under renumbering
/// (<c>docs/invented-vs-cloned.md</c> IV-692).</para>
///
/// <para><b>What it does not carry, and why it never has to.</b> An e-invoice or e-Way Bill record stores the
/// document number it was staged under and this writer does not rewrite it. Both planners refuse before they
/// reach here: a record that received a portal number freezes its voucher
/// (<see cref="MasterDeletionRules.IsFiledStatutoryDocument"/>), and so does one that was only staged or was
/// rejected (<see cref="MasterDeletionRules.HoldsStagedPortalRequest"/>, wave 21 review). Without the second
/// freeze the stale record made <c>EInvoiceService.PrepareRecord</c> refuse the voucher that inherited the
/// number.</para>
/// </summary>
internal static class VoucherRenumbering
{
    /// <summary>
    /// Writes every <see cref="VoucherRenumber.To"/> onto its voucher, in either aggregate. Each target and value
    /// comes from <paramref name="renumbers"/>, never from a number read back mid-write.
    /// </summary>
    public static void Write(Company company, IReadOnlyList<VoucherRenumber> renumbers)
    {
        // The rendered number each accounting voucher carried, and the one it carries now.
        var moved = new Dictionary<Guid, (string Before, string After)>();

        foreach (var r in renumbers)
        {
            if (company.FindVoucher(r.VoucherId) is { } v)
            {
                var before = company.FormatVoucherNumber(v);
                v.Number = r.To;
                var after = company.FormatVoucherNumber(v);
                if (!string.Equals(before, after, StringComparison.Ordinal))
                    moved[v.Id] = (before, after);
            }
            else if (company.FindInventoryVoucher(r.VoucherId) is { } s)
            {
                s.Number = r.To;
            }
        }

        if (moved.Count == 0) return;

        bool Carries(GstCreditDebitNoteLink l) =>
            l.OriginalInvoiceVoucherId is { } id
            && moved.TryGetValue(id, out var m)
            && string.Equals(l.OriginalInvoiceNumber, m.Before, StringComparison.Ordinal);

        var links = company.CreditDebitNoteLinks.ToList();
        if (!links.Any(Carries)) return;

        // The link is immutable, so a carried one is rebuilt under its own id. Every link is re-added in its
        // original order, because the list order is the order the store writes and reads them in.
        foreach (var l in links) company.RemoveCreditDebitNoteLink(l);
        foreach (var l in links)
        {
            company.AddCreditDebitNoteLink(Carries(l)
                ? new GstCreditDebitNoteLink(
                    l.Id, l.CdnVoucherId, l.CdnType, l.OriginalInvoiceVoucherId,
                    moved[l.OriginalInvoiceVoucherId!.Value].After,
                    l.OriginalInvoiceDate, l.ReasonCode, l.Is9BTarget)
                : l);
        }
    }
}
