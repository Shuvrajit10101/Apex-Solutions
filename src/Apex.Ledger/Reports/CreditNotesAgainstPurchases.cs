using Apex.Ledger.Domain;

namespace Apex.Ledger.Reports;

/// <summary>
/// One legacy §34 <b>credit</b> note whose linked original invoice is a <b>purchase</b> (T2-179 / T2-166 purchase
/// limb, census 6.12, IV-439), with the effect it has on GSTR-3B, GSTR-1 and GSTR-9C as the books stand.
/// </summary>
/// <param name="NoteVoucherId">The credit note (drill target).</param>
/// <param name="Date">The note's date.</param>
/// <param name="NoteNumber">The note's formatted voucher number.</param>
/// <param name="Party">The note's party ledger name (the supplier of the purchase), or empty.</param>
/// <param name="OriginalVoucherId">The linked purchase.</param>
/// <param name="Original">"Purchase No. 1 dated 10-May-2024" — the linked original as the operator would find it.</param>
/// <param name="FiledAsOutwardNote">True when the note posted Output tax, so the returns read it as OUR outward
/// note: it reduces 3.1(a) and files a GSTR-1 cdnr row naming the supplier. False when it posted none, so the returns
/// read it as the supplier's document and skip it on the outward side (<see cref="GstReportSupport.IsInwardLinkedCreditDebitNote"/>).</param>
/// <param name="Outward31aTaxable">Signed taxable value this note moves GSTR-3B 3.1(a) by.</param>
/// <param name="Outward31aTax">Signed CGST + SGST + IGST this note moves GSTR-3B 3.1(a) by.</param>
/// <param name="Exempt31c">Signed exempt / nil / non-GST value this note moves GSTR-3B 3.1(c) by.</param>
/// <param name="BooksTurnover">Signed amount this note moves the books turnover (GSTR-9C Table 5A, the P&amp;L
/// income) by.</param>
/// <param name="Gstr9c5REffect">Signed amount this note contributes to GSTR-9C Table 5R (books − returns):
/// <see cref="BooksTurnover"/> − (<see cref="Outward31aTaxable"/> + <see cref="Exempt31c"/>).</param>
public sealed record CreditNoteAgainstPurchaseRow(
    Guid NoteVoucherId, DateOnly Date, string NoteNumber, string Party, Guid OriginalVoucherId, string Original,
    bool FiledAsOutwardNote, Money Outward31aTaxable, Money Outward31aTax, Money Exempt31c, Money BooksTurnover,
    Money Gstr9c5REffect);

/// <summary>
/// <b>Credit Notes against Purchases</b> — the one-time FINDER for the legacy residual of T2-164 (T2-179), which also
/// carries T2-166's purchase limb (census 6.12; IV-439). <b>OURS</b>: the vendor has no such report, because its
/// screen never lets the shape be keyed.
///
/// <para><b>Why a finder and not a re-routing.</b> Since wave 11 the voucher screen offers a credit note SALES
/// originals only (T2-164), and since wave 15 the canonical import refuses the pair by name (IV-438). What is left is
/// notes ALREADY in a book. Each is a document the operator posted, and two readings of it are both defensible — our
/// outward note (it posted to a sales ledger), or the supplier's document keyed on the wrong voucher (it names a
/// purchase). Choosing one in the return engine would silently re-file history. So the books are kept as posted
/// (IV-439) and this report puts every such note in front of the operator WITH ITS EFFECT, so the one figure the
/// returns cannot reconcile — GSTR-9C 5R, −37,035 paisa on the T2-166 fixture — is explained note by note, and the
/// remedy (cancel, re-enter as a Debit Note against the purchase) is a decision the operator takes per note.</para>
///
/// <para><b>The effect columns use the engines' own predicates, not a parallel copy.</b> The 3.1(a) half is
/// <c>Gstr3b.ReadCdn</c>'s rule (skip a note <see cref="GstReportSupport.IsInwardLinkedCreditDebitNote"/>, else
/// sign by Credit −1 and read the posted tax legs and <see cref="GstReportSupport.InvoiceTaxableValue"/>); the 3.1(c)
/// half is <c>Gstr3b.ExemptOutwardValue</c>'s link walk over <see cref="Gstr3b.ExemptValueOf"/>; the books half is the
/// P&amp;L income rule GSTR-9C 5A reads. A test ties Σ <see cref="CreditNoteAgainstPurchaseRow.Gstr9c5REffect"/> to the
/// filed 9C 5R on a reloaded book, so the finder cannot drift from the return it explains.</para>
/// </summary>
public static class CreditNotesAgainstPurchases
{
    /// <summary>
    /// Every credit note linked to a purchase original and dated in [<paramref name="from"/>, <paramref name="to"/>]
    /// that counts in the books (not Cancelled, not Optional, not post-dated past <paramref name="to"/>), oldest
    /// first. <paramref name="registrationId"/> narrows to one GSTIN exactly as the returns do.
    /// </summary>
    public static IReadOnlyList<CreditNoteAgainstPurchaseRow> Build(
        Company company, DateOnly from, DateOnly to, Guid? registrationId = null)
    {
        ArgumentNullException.ThrowIfNull(company);
        var rows = new List<CreditNoteAgainstPurchaseRow>();
        if (company.CreditDebitNoteLinks.Count == 0) return rows;

        foreach (var link in company.CreditDebitNoteLinks)
        {
            if (link.CdnType != CdnType.Credit || link.OriginalInvoiceVoucherId is not { } originalId) continue;
            if (company.FindVoucher(originalId) is not { } original
                || company.FindVoucherType(original.TypeId)?.BaseType != VoucherBaseType.Purchase) continue;
            if (company.FindVoucher(link.CdnVoucherId) is not { } note || note.Date < from) continue;
            var type = company.FindVoucherType(note.TypeId);
            if (type is null || !LedgerBalances.CountsAsOf(note, to, type.BaseType)) continue;
            if (registrationId is { } reg && GstReportSupport.RegistrationOf(note) != reg) continue;

            // ReadCdn's rule: a note with no Output-tax leg is the supplier's document and is skipped outward.
            var outward = !GstReportSupport.IsInwardLinkedCreditDebitNote(company, note);
            decimal taxable = 0m, tax = 0m, exempt = 0m;
            if (outward)
            {
                const decimal sign = -1m; // a credit note reduces the outward side
                foreach (var line in note.Lines)
                    if (line.Gst is { IsReverseCharge: false, TaxHead: GstTaxHead.Central or GstTaxHead.State or GstTaxHead.Integrated })
                        tax += sign * line.Amount.Amount;
                taxable = sign * GstReportSupport.InvoiceTaxableValue(note).Amount;
                // ExemptOutwardValue's link walk: an outward reverse-charge note is not netted in 3.1(c).
                if (!GstReportSupport.IsOutwardReverseChargeSupply(company, note))
                    exempt = sign * Gstr3b.ExemptValueOf(company, note);
            }

            var books = BooksIncomeEffect(company, note);
            var partyName = note.PartyId is { } pid ? company.FindLedger(pid)?.Name ?? string.Empty : string.Empty;
            var originalType = company.FindVoucherType(original.TypeId)?.Name ?? "Purchase";
            rows.Add(new CreditNoteAgainstPurchaseRow(
                note.Id, note.Date, company.FormatVoucherNumber(note), partyName, original.Id,
                $"{originalType} No. {company.FormatVoucherNumber(original)} dated "
                + original.Date.ToString("dd-MMM-yyyy", System.Globalization.CultureInfo.InvariantCulture),
                outward, new Money(taxable), new Money(tax), new Money(exempt), new Money(books),
                new Money(books - (taxable + exempt))));
        }

        return rows.OrderBy(r => r.Date).ThenBy(r => r.NoteNumber, StringComparer.Ordinal).ToList();
    }

    /// <summary>The note's signed movement of the P&amp;L INCOME total GSTR-9C 5A reads (<see cref="ProfitAndLoss"/>):
    /// a credit leg on an income-nature P&amp;L ledger raises it, a debit leg lowers it. Stock-in-Hand ledgers are
    /// valued by the trading account, not summed as income, and are skipped exactly as the P&amp;L skips them.</summary>
    private static decimal BooksIncomeEffect(Company company, Voucher note)
    {
        var effect = 0m;
        foreach (var line in note.Lines)
        {
            if (company.FindLedger(line.LedgerId) is not { } ledger) continue;
            if (ClassificationRules.IsStockInHandLedger(ledger, company)) continue;
            if (company.FindGroup(ledger.GroupId) is not { } group
                || !ClassificationRules.IsProfitAndLossGroup(group, company)
                || ClassificationRules.PrimaryAncestorOf(group, company).Nature != GroupNature.Income) continue;
            effect += line.Side == DrCr.Credit ? line.Amount.Amount : -line.Amount.Amount;
        }
        return effect;
    }
}
