using System;
using System.Linq;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Services;
using Apex.Desktop.ViewModels;
using Xunit;

namespace Apex.Desktop.Tests;

/// <summary>
/// Wave 19 pc — <c>T2-231</c> (1): the purchase half of <c>T2-213</c> (IV-561), which had no test of its own (the wave-18
/// reviewer's mutation R10 reddened only the four SALES cases of
/// <see cref="SalesItemInvoiceAlterationTests.An_edit_that_changes_which_gst_legs_the_sale_has_is_posted"/>, though the
/// purchase item invoice takes the same path, <c>AcceptItemInvoiceAlteration</c>).
/// <para>A PURCHASE item invoice is keyed through the real entry screen, posted, re-opened on a book loaded by a fresh
/// store, edited so its GST legs change shape, and accepted; the reloaded voucher carries the new legs, the supplier's
/// credit is the stock value plus the tax, and its bill carries that figure.</para>
/// <para>Mutation T2 (re-derive the drift on the EDITED rows, party and date — a <c>Voucher</c> built from the screen's
/// rows handed to <c>ReDerivedTaxOnPostedRows</c> in <c>AcceptItemInvoiceAlteration</c>, the pre-T2-213 check) reddens all
/// four rows at the accept. Mutation T1 (<c>ReDerivedTaxOnPostedRows</c> on <c>this</c> rather than <c>asPosted</c>: the
/// edited party and date, the posted rows) reddens the State and date rows only.</para>
/// </summary>
public sealed class PurchaseItemInvoiceLegShapeAlterationTests
{
    private static string GstinFor(string state, string pan)
    {
        var body = state + pan + "1Z";
        return body + Gstin.ComputeCheckDigit(body + "0");
    }

    /// <summary>3 Bolts at 411.17 (18%: 222.0318 → 222.03) and 2 Nuts at 19.93 (12%: 4.7832 → 4.78), bought from the
    /// in-State supplier; the expected legs are the same figures the sale mirror reads, on the input side.</summary>
    [Theory]
    [InlineData("another rate added", "Central 900 1233.51 111.02|State 900 1233.51 111.01|Central 600 39.86 2.39|State 600 39.86 2.39")]
    [InlineData("last line at a rate removed", "Central 900 1233.51 111.02|State 900 1233.51 111.01")]
    [InlineData("supplier in another state", "Integrated 1800 1233.51 222.03|Integrated 1200 39.86 4.78")]
    [InlineData("date under another rate", "Central 250 1273.37 31.84|State 250 1273.37 31.83")]
    public void An_edit_that_changes_which_gst_legs_the_purchase_has_is_posted(string edit, string legs)
    {
        using var k = new MaBook("purchshape" + edit.Replace(" ", ""));
        var c = k.Book.Company;
        k.Book.Ledger("Delhi Mills", "Sundry Creditors", billWise: true).PartyGst =
            new PartyGstDetails { RegistrationType = GstRegistrationType.Regular, Gstin = GstinFor("07", "AAACD1206D"), StateCode = "07" };
        c.Gst!.AddRateHistory(new GstRateHistoryEntry(Guid.NewGuid(), "731815", 500, GstRateClass.Merit,
            k.Book.On(20), null, GstValuationBasis.TransactionValue, "5% from day 20"));
        k.Save();
        var entry = k.NewInvoice(VoucherBaseType.Purchase);
        MaBook.Key(entry, 0, k.BoltId, "3", "411.17");
        if (edit != "another rate added") MaBook.Key(entry, 1, k.NutId, "2", "19.93");
        var id = k.Accept(entry);

        var (open, _) = k.Alter(id);
        Assert.False(open.IsRefused, open.Refusal);
        var screen = open.Entry!;
        Assert.True(screen.IsPurchaseInvoice);
        if (edit == "another rate added") MaBook.Key(screen, 1, k.NutId, "2", "19.93");
        if (edit == "last line at a rate removed") screen.RemoveInventoryLine(screen.InventoryLines[1]);
        if (edit == "supplier in another state") screen.SelectedParty = screen.Parties.Single(p => p.Ledger?.Name == "Delhi Mills");
        if (edit == "date under another rate") screen.Date = k.Book.On(25);
        Assert.True(screen.AcceptAlteration(), screen.Message);                       // T1 reddens here

        var after = k.Reload().Company;
        var v = after.FindVoucher(id)!;
        Assert.Equal(VoucherBaseType.Purchase, after.FindVoucherType(v.TypeId)!.BaseType);
        Assert.Equal(legs.Split('|').OrderBy(x => x), v.Lines.Where(l => l.HasGst)
            .Select(l => $"{l.Gst!.TaxHead} {l.Gst.RateBasisPoints} {l.Gst.TaxableValue.Amount} {l.Amount.Amount}").OrderBy(x => x));
        Assert.All(v.Lines.Where(l => l.HasGst), l => Assert.Equal(DrCr.Debit, l.Side));   // input tax
        var tax = v.Lines.Where(l => l.HasGst).Sum(l => l.Amount.Amount);
        var supplier = v.Lines.Single(l => l.Side == DrCr.Credit);
        Assert.Equal(v.PartyId, supplier.LedgerId);
        Assert.Equal(v.InventoryLines.Sum(l => l.Value.Amount) + tax, supplier.Amount.Amount);
        Assert.Equal(supplier.Amount, supplier.BillAllocations.Single().Amount);
    }
}
