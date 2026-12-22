using System;
using System.Linq;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Io;
using Apex.Ledger.Reports;
using Apex.Ledger.Services;
using Xunit;

namespace Apex.Desktop.Tests;

/// <summary>
/// Wave 18 review of track nc (T2-214): three behaviours of the newly opened PURCHASE ACCOUNTING INVOICE that the track's own
/// suite did not pin. The code was already right; reviewer mutations showed nothing went red without these tests.
/// </summary>
public sealed class PurchaseAccountingInvoiceReviewPinsTests
{
    /// <summary>🔴 The withholding panel re-opens on the section that was POSTED, not on the expense ledger's default today.
    /// Either way round (the default moved after posting, or another section was chosen on the panel at entry), an unchanged
    /// accept leaves the reloaded book byte-identical. Without the seed the panel shows the default, and the accept is
    /// refused as a change of section nobody made.</summary>
    [Theory]
    [InlineData("default moved", "194J(b)")]
    [InlineData("panel chose another", "194C")]
    public void The_panel_reopens_on_the_posted_section(string how, string section)
    {
        using var k = new NcBook("rvsect" + how.Length);
        var c = k.Company;
        Guid id;
        if (how == "default moved")
        {
            id = k.Post(k.ConsultantId, "RV-7", 5, ("Professional Fees", "61234.57"));
            c.FindLedgerByName("Professional Fees")!.TdsNatureOfPaymentId = c.FindNatureOfPaymentByCode("194C")!.Id;
            k.K.Save();
        }
        else
        {
            var screen = k.Screen(k.ConsultantId, "RV-7", 5, ("Professional Fees", "61234.57"));
            screen.SelectedTdsNature = c.FindNatureOfPaymentByCode("194C");
            id = k.K.Accept(screen);
        }
        var export = CanonicalXml.Export(k.Reload());

        var (open, _) = k.K.Alter(id);
        Assert.False(open.IsRefused, open.Refusal);
        Assert.Equal(section, open.Entry!.SelectedTdsNature?.SectionCode);
        Assert.True(open.Entry.AcceptAlteration(), open.Entry.Message);
        Assert.Equal(export, CanonicalXml.Export(k.Reload()));
    }

    /// <summary>A self-invoice has been raised; removing the reverse-charge row would leave it describing a supply the
    /// voucher no longer records. Refused by the sentence that names that, and the book is unchanged.</summary>
    [Fact]
    public void Removing_the_reverse_charge_under_a_raised_self_invoice_is_refused_by_name()
    {
        using var k = new NcBook("rvself");
        var posting = k.Screen(k.AdvocateId, "RV-6", 5, ("Legal Fees", "4444.43"), ("Courier", "211.13"));
        posting.GenerateRcmSelfInvoice = true;
        var id = k.K.Accept(posting);
        var export = CanonicalXml.Export(k.Reload());

        var (open, _) = k.K.Alter(id);
        Assert.False(open.IsRefused, open.Refusal);
        open.Entry!.RemoveAccountingInvoiceLine(open.Entry.AccountingInvoiceLines[0]);
        Assert.False(open.Entry.AcceptAlteration());
        Assert.Contains("this alteration leaves no reverse charge on it", open.Entry.Message!, StringComparison.Ordinal);
        Assert.Equal(export, CanonicalXml.Export(k.Reload()));
    }

    /// <summary>🔴 Reverse charge AND TDS on one invoice, by real keys: Alt+G &gt; Overdue Payables, Enter on the bill, Enter on
    /// its transaction, the fee retyped from 75,311.19 to 88,888.89, Ctrl+A. Off a fresh store: 10% of 88,888.89 is 8,889 on
    /// Form 26Q, once; 18% is 16,000.00 in GSTR-3B 3.1(d) and 4(A)(3) and no forward input tax; the supplier's bill is the
    /// 79,999.89 net; and the Balance Sheet still balances.</summary>
    [AvaloniaFact]
    public void Enter_on_an_overdue_payables_detail_alters_an_invoice_with_reverse_charge_and_tds()
    {
        using var k = new NcBook("rvboth");
        var legal = k.Company.FindLedgerByName("Legal Fees")!;
        legal.TdsApplicable = true;
        legal.TdsNatureOfPaymentId = k.Company.FindNatureOfPaymentByCode("194J(b)")!.Id;
        k.K.Save();
        var id = k.Post(k.ConsultantId, "RV-1", 5, ("Legal Fees", "75311.19"));
        NcKeys.PushTheBookLater(k);
        var (w, vm) = NcKeys.OpenInAlteration(k, "Overdue Payables", "RV-1", id);
        try
        {
            Assert.True(vm.VoucherEntry!.ShowTdsPanel);
            Assert.True(vm.VoucherEntry.ShowRcmPanel);
            NcKeys.Retype(w, "75311.19", "88888.89");
            LcKeys.Press(w, PhysicalKey.A, RawInputModifiers.Control);
        }
        finally { w.Close(); }

        var c = k.Reload();
        Assert.Contains("Acme Consultants Credit 79999.89", NcBook.Legs(c, id));
        Assert.Equal(new[] { "TDS Payable: 194J(b) 88888.89 @ 1000 = 8889" }, NcBook.TdsStamps(c, id));
        Assert.Equal((88_888.89m, 8_889m), k.Q1(c).Deductees.Select(d => (d.AmountPaid.Amount, d.TdsAmount.Amount)).Single());
        var threeB = k.ThreeB(c);
        Assert.Equal((16_000m, 16_000m, 0m),
            (threeB.TotalRcmOutward.Amount, threeB.TotalRcmItcOther.Amount, threeB.TotalItc.Amount));
        Assert.Equal(("RV-1", 79_999.89m),
            Outstandings.Build(c, k.Book.On(90)).Payables.Select(b => (b.Reference, b.Pending.Amount)).Single());
        Assert.True(BalanceSheet.Build(c, k.Book.On(90)).Balanced);
    }
}
