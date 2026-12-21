using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Io;
using Apex.Ledger.Reports;
using Apex.Ledger.Services;
using Apex.Desktop.Services;
using Apex.Desktop.ViewModels;
using Apex.Desktop.Views;
using Xunit;

namespace Apex.Desktop.Tests;

/// <summary>
/// T2-214 with T2-199 (wave 18, track nc; census 11.13, 5.1): a PURCHASE ACCOUNTING (service) INVOICE re-opens on its
/// Particulars grid. Its TDS and reverse-charge legs are taken apart on the way in and re-derived from the rows on accept.
/// <para>Vendor, opened by content 2026-12-20 (help.tallysolutions.com/manage-receivables-outstanding-tally/, Payables
/// section): <i>"Press Enter on the transaction details to view the voucher in alteration mode."</i></para>
/// </summary>
public sealed class PurchaseAccountingInvoiceAlterationTests
{
    // ================================================================ the round trip

    /// <summary>One posted invoice per shape the screen can post. A fee of 30,000.30 is below the 50,000 of 194J(b).</summary>
    private static Guid PostShape(NcBook k, string shape)
    {
        var c = k.Company;
        switch (shape)
        {
            case "withheld": return k.Post(k.ConsultantId, "B-1", 5, ("Professional Fees", "61234.57"), ("Office Rates", "987.65"));
            case "below threshold": return k.Post(k.ConsultantId, "B-1", 5, ("Professional Fees", "30000.30"));
            case "reverse charge": return k.Post(k.AdvocateId, "B-1", 5, ("Legal Fees", "4321.07"), ("Courier", "211.13"));
            case "no tax at all": return k.Post(k.AdvocateId, "B-1", 5, ("Office Rates", "987.65"));
            case "reverse charge and withheld":
                var legal = c.FindLedgerByName("Legal Fees")!;
                legal.TdsApplicable = true;
                legal.TdsNatureOfPaymentId = c.FindNatureOfPaymentByCode("194J(b)")!.Id;
                return k.Post(k.ConsultantId, "B-1", 5, ("Legal Fees", "61234.57"));
            case "withholding declined":
            {
                var screen = k.Screen(k.ConsultantId, "B-1", 5, ("Professional Fees", "61234.57"));
                screen.SelectedTdsNature = VoucherEntryViewModel.TdsNotApplicable;
                return k.K.Accept(screen);
            }
            case "reverse charge declined":
            {
                var screen = k.Screen(k.AdvocateId, "B-1", 5, ("Legal Fees", "4321.07"));
                screen.SelectedRcmSupplyKind = screen.RcmNotApplicable;
                return k.K.Accept(screen);
            }
            case "import of services":
            {
                var screen = k.Screen(k.AdvocateId, "B-1", 5, ("Legal Fees", "4321.07"));
                screen.SelectedRcmSupplyKind = screen.RcmSupplyKinds.Single(x => x.Kind == RcmService.SupplyKind.ImportOfServices);
                return k.K.Accept(screen);
            }
            case "composition":
                c.Gst!.RegistrationType = GstRegistrationType.Composition;
                return k.Post(k.AdvocateId, "B-1", 5, ("Legal Fees", "4321.07"));
            case "recipient a promoter":
            {
                k.RelinkLegalFees(1800, RcmParty.Promoter);
                var screen = k.Screen(k.AdvocateId, "B-1", 5, ("Legal Fees", "4321.07"));
                screen.RcmRecipientIsPromoter = true;
                return k.K.Accept(screen);
            }
            case "two bills on the net":
            {
                var screen = k.Screen(k.ConsultantId, "B-1", 5, ("Professional Fees", "61234.57"));
                var first = screen.InvoiceBillAllocations.Single();
                first.AmountText = "60000.01";
                var second = screen.AddInvoiceBillAllocation(BillRefType.NewRef);
                (second.Name, second.AmountText) = ("B-2", "6133.78");
                return k.K.Accept(screen);
            }
            default: throw new ArgumentOutOfRangeException(nameof(shape), shape, null);
        }
    }

    [Theory]
    [InlineData("withheld")]
    [InlineData("below threshold")]
    [InlineData("reverse charge")]
    [InlineData("no tax at all")]
    [InlineData("reverse charge and withheld")]
    [InlineData("withholding declined")]
    [InlineData("reverse charge declined")]
    [InlineData("import of services")]
    [InlineData("composition")]
    [InlineData("recipient a promoter")]
    [InlineData("two bills on the net")]
    public void An_unchanged_accept_is_byte_identical_on_the_reloaded_book(string shape)
    {
        using var k = new NcBook("same" + shape.Replace(" ", ""));
        var id = PostShape(k, shape);
        k.K.Save();
        var before = k.Reload();
        var posted = before.FindVoucher(id)!;
        Assert.True(posted.IsAccountingInvoice);
        Assert.Equal(shape is "withheld" or "reverse charge and withheld" or "two bills on the net",
            posted.Lines.Any(l => l.Tds is { TdsAmount.Amount: > 0m }));
        Assert.Equal(shape is "reverse charge" or "reverse charge and withheld" or "import of services" or "composition"
            or "recipient a promoter", posted.Lines.Any(l => l.Gst is { IsReverseCharge: true }));

        var (open, _) = k.K.Alter(id);
        Assert.False(open.IsRefused, open.Refusal);
        Assert.True(open.Entry!.IsAccountingInvoice);
        Assert.True(open.Entry.AcceptAlteration(), open.Entry.Message);
        Assert.Equal(CanonicalXml.Export(before), CanonicalXml.Export(k.Reload()));
    }

    // ================================================================ changed, and read back off the returns

    /// <summary>🔴 Fees 61,234.57 become 70,000.03. GST 12,600.01; TDS 7,000 on the GST-exclusive value; the supplier is
    /// owed 75,600.04, on the bill too. Form 26Q has the one amended deduction.</summary>
    [Fact]
    public void A_changed_fee_restates_the_tds_the_input_tax_the_party_and_the_bill()
    {
        using var k = new NcBook("fee");
        var id = k.Post(k.ConsultantId, "ACM-1", 5, ("Professional Fees", "61234.57"));
        var (open, _) = k.K.Alter(id);
        Assert.Equal("6,123.00", open.Entry!.TdsAmountText);
        Assert.Equal("66,133.79", open.Entry.TdsNetPayableText);
        open.Entry.AccountingInvoiceLines[0].AmountText = "70000.03";
        Assert.True(open.Entry.AcceptAlteration(), open.Entry.Message);

        var c = k.Reload();
        var legs = NcBook.Legs(c, id);
        Assert.Contains("Acme Consultants Credit 75600.04", legs);
        Assert.Contains("Professional Fees Debit 70000.03", legs);
        Assert.Contains("TDS Payable Credit 7000", legs);
        Assert.Equal((70_000.03m, 7_000m),
            k.Q1(c).Deductees.Select(d => (d.AmountPaid.Amount, d.TdsAmount.Amount)).Single());
        Assert.Equal(12_600.01m, k.ThreeB(c).TotalItc.Amount);
        var bill = Outstandings.Build(c, k.Book.On(60)).Payables.Single();
        Assert.Equal(("ACM-1", 75_600.04m), (bill.Reference, bill.Pending.Amount));
    }

    /// <summary>🔴 Legal fees 4,321.07 become 5,000.03. The reverse-charge pair is 900.01 in GSTR-3B 3.1(d) and again in
    /// 4(A)(3); the advocate is owed the bare value.</summary>
    [Fact]
    public void A_changed_reverse_charge_fee_restates_both_sides_of_the_pair()
    {
        using var k = new NcBook("rcm");
        var id = k.Post(k.AdvocateId, "ADV-1", 5, ("Legal Fees", "4321.07"));
        Assert.Equal(777.79m, k.ThreeB(k.Reload()).TotalRcmOutward.Amount);
        var (open, _) = k.K.Alter(id);
        open.Entry!.AccountingInvoiceLines[0].AmountText = "5000.03";
        Assert.True(open.Entry.AcceptAlteration(), open.Entry.Message);

        var c = k.Reload();
        Assert.Contains("Advocate Rao Credit 5000.03", NcBook.Legs(c, id));
        Assert.Equal(900.01m, k.ThreeB(c).TotalRcmOutward.Amount);
        Assert.Equal(900.01m, k.ThreeB(c).TotalRcmItcOther.Amount);
        Assert.Equal(0m, k.ThreeB(c).TotalItc.Amount);
        Assert.Equal(5_000.03m, Outstandings.Build(c, k.Book.On(60)).Payables.Single().Pending.Amount);
    }

    /// <summary>🔴 The year's threshold is tested without this invoice and without what was posted after it. Two fees of
    /// 30,000.30: the first is below 50,000, the second crosses it. Re-accepting the first withholds nothing. Raising it to
    /// 55,000.55 crosses the threshold by itself: 5,500. Lowering the second to 10,000.10 leaves 40,000.40: nothing.</summary>
    [Fact]
    public void The_threshold_is_tested_as_it_stood_when_the_invoice_was_posted()
    {
        using var k = new NcBook("threshold");
        var first = k.Post(k.ConsultantId, "A-1", 5, ("Professional Fees", "30000.30"));
        var second = k.Post(k.ConsultantId, "A-2", 5, ("Professional Fees", "30000.30"));
        Assert.Equal(3_000m, k.Q1(k.Reload()).TotalTdsDeducted.Amount);
        var export = CanonicalXml.Export(k.Reload());

        var (open, _) = k.K.Alter(first);
        Assert.Equal("0.00", open.Entry!.TdsAmountText);
        Assert.True(open.Entry.AcceptAlteration(), open.Entry.Message);
        Assert.Equal(export, CanonicalXml.Export(k.Reload()));

        (open, _) = k.K.Alter(second);
        open.Entry!.AccountingInvoiceLines[0].AmountText = "10000.10";
        Assert.True(open.Entry.AcceptAlteration(), open.Entry.Message);
        Assert.Empty(k.Q1(k.Reload()).Deductees);

        (open, _) = k.K.Alter(first);
        open.Entry!.AccountingInvoiceLines[0].AmountText = "55000.55";
        Assert.True(open.Entry.AcceptAlteration(), open.Entry.Message);
        Assert.Equal((55_000.55m, 5_500m), k.Q1(k.Reload()).Deductees.Select(d => (d.AmountPaid.Amount, d.TdsAmount.Amount)).Single());
    }

    /// <summary>An invoice an earlier build stamped on both legs opens, and is put right by any accept.</summary>
    [Fact]
    public void An_invoice_stamped_on_both_legs_by_an_earlier_build_opens_and_keeps_one_stamp()
    {
        using var k = new NcBook("legacy");
        var id = k.Post(k.ConsultantId, "ACM-1", 5, ("Professional Fees", "61234.57"));
        var export = CanonicalXml.Export(k.Reload());
        AccountingInvoiceTdsCountedOnceTests.StampPartyLegToo(k, id);
        Assert.NotEqual(export, CanonicalXml.Export(k.Reload()));

        var (open, _) = k.K.Alter(id);
        Assert.False(open.IsRefused, open.Refusal);
        Assert.True(open.Entry!.AcceptAlteration(), open.Entry.Message);
        Assert.Equal(new[] { "TDS Payable: 194J(b) 61234.57 @ 1000 = 6123" }, NcBook.TdsStamps(k.Reload(), id));
    }

    // ================================================================ masters that moved

    /// <summary>A master that would restate a posted deduction or tax is refused by name, and the book keeps its figures.</summary>
    [Theory]
    [InlineData("withheld", "deductee PAN", "now resolves to 20%")]
    [InlineData("withheld", "expense flag", "no longer finds one on it")]
    [InlineData("withheld", "GST rate", "not the shape it was posted with")]
    [InlineData("withheld", "GST rate by a hair", "is not the tax it was posted with")]
    [InlineData("reverse charge", "RCM rate", "no longer re-computes to the same shape")]
    [InlineData("reverse charge", "RCM rate by a hair", "is not the tax it was posted with")]
    [InlineData("reverse charge", "RCM flag", "no longer finds a reverse-charge shape")]
    public void A_moved_master_is_refused_by_name(string shape, string master, string named)
    {
        using var k = new NcBook("moved" + master.Replace(" ", ""));
        var id = PostShape(k, shape);
        var c = k.Company;
        var fees = c.FindLedgerByName("Professional Fees")!;
        var legal = c.FindLedgerByName("Legal Fees")!;
        switch (master)
        {
            case "deductee PAN": c.FindLedger(k.ConsultantId)!.PartyPan = null; break;
            case "expense flag": fees.TdsApplicable = false; break;
            case "GST rate": fees.SalesPurchaseGst!.RateBasisPoints = 1200; break;
            case "GST rate by a hair": fees.SalesPurchaseGst!.RateBasisPoints = 1801; break;
            case "RCM rate": k.RelinkLegalFees(1200, RcmParty.Any); break;
            case "RCM rate by a hair": k.RelinkLegalFees(1801, RcmParty.Any); break;
            case "RCM flag": legal.SalesPurchaseGst!.ReverseChargeApplicable = false; break;
        }
        k.K.Save();
        var export = CanonicalXml.Export(k.Reload());

        var (open, _) = k.K.Alter(id);
        Assert.False(open.IsRefused, open.Refusal);
        open.Entry!.Narration = "Second";
        Assert.False(open.Entry.AcceptAlteration());
        Assert.Contains(named, open.Entry.Message!, StringComparison.Ordinal);
        Assert.Equal(export, CanonicalXml.Export(k.Reload()));
    }

    /// <summary>🔴 An invoice posted without a family does not acquire it because a master was switched on since: the panel
    /// re-opens on Not Applicable and the accept changes the narration only. Choosing to apply TDS is refused by name;
    /// choosing to apply reverse charge is the operator's own edit and posts the pair.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_family_switched_on_after_posting_is_not_acquired(bool tds)
    {
        using var k = new NcBook("acquire" + tds);
        var courier = k.Company.FindLedgerByName("Courier")!;
        var id = k.Post(tds ? k.ConsultantId : k.AdvocateId, "B-1", 5, ("Courier", "61234.57"));
        var legs = NcBook.Legs(k.Reload(), id);
        if (tds)
        {
            courier.TdsApplicable = true;
            courier.TdsNatureOfPaymentId = k.Company.FindNatureOfPaymentByCode("194J(b)")!.Id;
        }
        else
        {
            courier.SalesPurchaseGst = k.Company.FindLedgerByName("Legal Fees")!.SalesPurchaseGst;
            courier.SalesPurchaseGst!.RateBasisPoints = 1200;
        }
        k.K.Save();

        var (open, _) = k.K.Alter(id);
        Assert.True(tds ? open.Entry!.ShowTdsPanel : open.Entry!.ShowRcmPanel);
        open.Entry.Narration = "Second";
        Assert.True(open.Entry.AcceptAlteration(), open.Entry.Message);
        Assert.Equal(legs, NcBook.Legs(k.Reload(), id));
        Assert.Equal("Second", k.Reload().FindVoucher(id)!.Narration);

        (open, var c) = k.K.Alter(id);
        var screen = open.Entry!;
        if (tds)
        {
            screen.SelectedTdsNature = c.FindNatureOfPaymentByCode("194J(b)");
            Assert.False(screen.AcceptAlteration());
            Assert.Contains("Alteration does not add a withholding", screen.Message!, StringComparison.Ordinal);
            return;
        }
        screen.SelectedRcmSupplyKind = screen.RcmSupplyKinds.Single(x => x.Kind == RcmService.SupplyKind.Domestic);
        Assert.True(screen.AcceptAlteration(), screen.Message);
        Assert.Contains("Advocate Rao Credit 61234.57", NcBook.Legs(k.Reload(), id));   // the bare value: no GST from him
        Assert.Equal(11_022.22m, k.ThreeB(k.Reload()).TotalRcmOutward.Amount);
        Assert.Equal(0m, k.ThreeB(k.Reload()).TotalItc.Amount);
    }

    /// <summary>T2-213 on a purchase: a reverse-charge row added to an ordinary invoice posts its pair, and removed again
    /// takes it off. Declining a posted reverse charge on its panel is refused by name.</summary>
    [Fact]
    public void A_reverse_charge_row_can_be_added_and_removed_but_not_declined()
    {
        using var k = new NcBook("rcmrow");
        var id = k.Post(k.AdvocateId, "ADV-1", 5, ("Courier", "211.13"));
        var (open, _) = k.K.Alter(id);
        var row = open.Entry!.AccountingInvoiceLines[1];
        row.SelectedLedger = open.Entry.AccountingInvoiceLedgers.Single(l => l.Name == "Legal Fees");
        row.AmountText = "4321.07";
        Assert.True(open.Entry.AcceptAlteration(), open.Entry.Message);
        Assert.Equal(777.79m, k.ThreeB(k.Reload()).TotalRcmOutward.Amount);
        Assert.Equal(25.34m, k.ThreeB(k.Reload()).TotalItc.Amount);

        (open, _) = k.K.Alter(id);
        open.Entry!.SelectedRcmSupplyKind = open.Entry.RcmNotApplicable;
        Assert.False(open.Entry.AcceptAlteration());
        Assert.Contains("it does not withdraw one", open.Entry.Message!, StringComparison.Ordinal);

        (open, _) = k.K.Alter(id);
        open.Entry!.RemoveAccountingInvoiceLine(open.Entry.AccountingInvoiceLines[1]);
        Assert.True(open.Entry.AcceptAlteration(), open.Entry.Message);
        Assert.Equal(0m, k.ThreeB(k.Reload()).TotalRcmOutward.Amount);
        Assert.Equal(211.13m + 25.34m, k.Reload().FindVoucher(id)!.Lines.Single(l => l.Side == DrCr.Credit).Amount.Amount);
    }

    /// <summary>What an alteration may not do to a posted withholding: move it to another party, change its section, or drop
    /// it. Each is refused by name.</summary>
    [Theory]
    [InlineData("party", "from a different party")]
    [InlineData("section", "never its section")]
    [InlineData("declined", "no longer finds one on it")]
    public void A_posted_withholding_keeps_its_party_and_section(string edit, string named)
    {
        using var k = new NcBook("tdskeep" + edit);
        var other = k.Book.Ledger("Beta Advisers", "Sundry Creditors", billWise: true);
        (other.DeducteeType, other.PartyPan) = (DeducteeType.Firm, "AAPFU0939F");
        k.K.Save();
        var id = k.Post(k.ConsultantId, "ACM-1", 5, ("Professional Fees", "61234.57"));
        var (open, c) = k.K.Alter(id);
        var screen = open.Entry!;
        if (edit == "party") screen.SelectedParty = screen.Parties.Single(p => p.Ledger?.Name == "Beta Advisers");
        if (edit == "section") screen.SelectedTdsNature = c.FindNatureOfPaymentByCode("194C");
        if (edit == "declined") screen.SelectedTdsNature = VoucherEntryViewModel.TdsNotApplicable;
        Assert.False(screen.AcceptAlteration());
        Assert.Contains(named, screen.Message!, StringComparison.Ordinal);
    }

    /// <summary>🔴 Two fees of 30,000.30: the second crosses 50,000 and withholds 3,000. The first is then deleted or
    /// cancelled, so today's year-to-date figure no longer crosses. A narration-only alteration of the second moves nothing
    /// the operator keyed, so the filed 3,000 may not silently become nil: it is refused by name and Form 26Q keeps it.
    /// The guard is keyed on the RESTORED GROSS (the supplier's posted credit 32,400.35 plus the 3,000 withheld, so 30,000.30
    /// with its 5,400.05 of GST); read back as the net, it never matches the gross on screen and the restatement goes
    /// through.</summary>
    [Theory]
    [InlineData("deleted")]
    [InlineData("cancelled")]
    public void A_sibling_moved_since_posting_does_not_restate_an_unchanged_withholding(string sibling)
    {
        using var k = new NcBook("sibling" + sibling);
        var first = k.Post(k.ConsultantId, "A-1", 5, ("Professional Fees", "30000.30"));
        var second = k.Post(k.ConsultantId, "A-2", 6, ("Professional Fees", "30000.30"));
        Assert.Equal(new[] { "TDS Payable: 194J(b) 30000.3 @ 1000 = 3000" }, NcBook.TdsStamps(k.Reload(), second));

        var (c, storage) = k.K.Reload();
        if (sibling == "deleted") new LedgerService(c).Delete(first);
        else new LedgerService(c).Cancel(first);
        storage.Save(c);
        var export = CanonicalXml.Export(k.Reload());

        var (open, _) = k.K.Alter(second);
        Assert.False(open.IsRefused, open.Refusal);
        open.Entry!.Narration = "Second";
        Assert.False(open.Entry.AcceptAlteration());
        Assert.Contains("Nothing on this grid has moved the party's gross of 35400.35", open.Entry.Message!,
            StringComparison.Ordinal);
        Assert.Equal(export, CanonicalXml.Export(k.Reload()));
        Assert.Equal((30_000.30m, 3_000m),
            k.Q1(k.Reload()).Deductees.Select(d => (d.AmountPaid.Amount, d.TdsAmount.Amount)).Single());
    }

    // ================================================================ the self-invoice

    /// <summary>🔴 The self-invoice raised at posting is kept: one record, the same number, after a changed fee. Clearing its
    /// box or moving the invoice to another supplier is refused by name.</summary>
    [Fact]
    public void The_self_invoice_is_kept_once()
    {
        using var k = new NcBook("selfinv");
        var posting = k.Screen(k.AdvocateId, "ADV-1", 5, ("Legal Fees", "4321.07"));
        posting.GenerateRcmSelfInvoice = true;
        var id = k.K.Accept(posting);
        var other = k.Book.Ledger("Advocate Sen", "Sundry Creditors", billWise: true);
        other.PartyGst = new PartyGstDetails { RegistrationType = GstRegistrationType.Unregistered, StateCode = "27" };
        k.K.Save();
        var document = k.Reload().RcmDocuments.Single();

        var (open, _) = k.K.Alter(id);
        Assert.True(open.Entry!.GenerateRcmSelfInvoice);
        open.Entry.GenerateRcmSelfInvoice = false;
        Assert.False(open.Entry.AcceptAlteration());
        Assert.Contains("Self-invoice No. 1 has already been raised", open.Entry.Message!, StringComparison.Ordinal);

        (open, _) = k.K.Alter(id);
        open.Entry!.SelectedParty = open.Entry.Parties.Single(p => p.Ledger?.Name == "Advocate Sen");
        Assert.False(open.Entry.AcceptAlteration());
        Assert.Contains("in the name of 'Advocate Rao'", open.Entry.Message!, StringComparison.Ordinal);

        (open, _) = k.K.Alter(id);
        open.Entry!.AccountingInvoiceLines[0].AmountText = "5000.03";
        Assert.True(open.Entry.AcceptAlteration(), open.Entry.Message);
        var after = k.Reload().RcmDocuments.Single();
        Assert.Equal((document.Id, 1, document.DocDate, id), (after.Id, after.SeriesNumber, after.DocDate, after.SourceVoucherId));
    }

    /// <summary>A box left blank at posting can be ticked in alteration, and raises its document then.</summary>
    [Fact]
    public void A_self_invoice_can_be_raised_in_alteration()
    {
        using var k = new NcBook("selfinvlate");
        var id = k.Post(k.AdvocateId, "ADV-1", 5, ("Legal Fees", "4321.07"));
        var (open, _) = k.K.Alter(id);
        Assert.False(open.Entry!.GenerateRcmSelfInvoice);
        open.Entry.GenerateRcmSelfInvoice = true;
        Assert.True(open.Entry.AcceptAlteration(), open.Entry.Message);
        Assert.Contains("Self-invoice No. 1 generated", open.Entry.Message!, StringComparison.Ordinal);
        var document = k.Reload().RcmDocuments.Single();
        Assert.Equal((id, (Guid?)k.AdvocateId), (document.SourceVoucherId, document.SupplierLedgerId));
    }

    /// <summary>Alt+2: the copy is a new invoice. It withholds by today's masters and has no self-invoice of its own.</summary>
    [Fact]
    public void A_duplicate_is_a_new_invoice()
    {
        using var k = new NcBook("dup");
        var posting = k.Screen(k.AdvocateId, "ADV-1", 5, ("Legal Fees", "4321.07"));
        posting.GenerateRcmSelfInvoice = true;
        var id = k.K.Accept(posting);
        var (c, storage) = k.K.Reload();
        var copy = VoucherEntryViewModel.ForDuplicate(c, id, storage, () => { }, () => { });
        Assert.False(copy.IsRefused, copy.Refusal);
        Assert.False(copy.Entry!.GenerateRcmSelfInvoice);
        Assert.True(copy.Entry.Accept(), copy.Entry.Message);
        c = k.Reload();
        Assert.Equal(NcBook.Legs(c, id), NcBook.Legs(c, copy.Entry.SavedVoucherId));
        Assert.Equal(id, c.RcmDocuments.Single().SourceVoucherId);
    }

    // ================================================================ what stays refused

    /// <summary>A withheld invoice a TDS challan record points at stays refused by name: opening the purchase accounting
    /// invoice did not open that door.</summary>
    [Fact]
    public void A_withheld_invoice_linked_to_a_challan_is_still_refused()
    {
        using var k = new NcBook("challan");
        var id = k.Post(k.ConsultantId, "ACM-1", 5, ("Professional Fees", "61234.57"));
        Assert.Null(k.Book.ForAlter(id).Refusal);
        k.Company.LinkChallanToVoucher(Guid.NewGuid(), id);
        Assert.Contains("linked to a GST/TDS/TCS challan", k.Book.ForAlter(id).Refusal!, StringComparison.Ordinal);
    }

    [Fact]
    public void An_accounting_invoice_flag_on_a_journal_is_refused_by_name()
    {
        using var k = new NcBook("journal");
        var c = k.Company;
        var amount = Money.FromRupees(987.65m);
        var v = new LedgerService(c).Post(new Voucher(Guid.NewGuid(), k.Book.Type(VoucherBaseType.Journal).Id, k.Book.On(5),
            new[]
            {
                new EntryLine(c.FindLedgerByName("Office Rates")!.Id, amount, DrCr.Debit),
                new EntryLine(k.Book.Ledger("Cash X", "Sundry Creditors").Id, amount, DrCr.Credit),
            }, isAccountingInvoice: true));
        Assert.Contains("only a Sales or a Purchase is entered as one", k.Book.ForAlter(v.Id).Refusal!, StringComparison.Ordinal);
    }

    // ================================================================ the vendor's route, by real keys

    /// <summary>🔴 Alt+G &gt; Overdue Payables, Enter on the bill, Enter on its transaction: the purchase opens in alteration
    /// on its Particulars grid. The amount is retyped in its own cell and Ctrl+A saves. Off a fresh store: the legs, Form
    /// 26Q, GSTR-3B and the overdue bill.</summary>
    [AvaloniaFact]
    public void Enter_on_an_overdue_payables_detail_alters_the_purchase_invoice()
    {
        using var k = new NcBook("keys");
        var id = k.Post(k.ConsultantId, "ACM-1", 5, ("Professional Fees", "61234.57"));
        NcKeys.PushTheBookLater(k);
        var (w, vm) = NcKeys.OpenInAlteration(k, "Overdue Payables", "ACM-1", id);
        try
        {
            Assert.True(vm.VoucherEntry!.ShowTdsPanel);
            NcKeys.Retype(w, "61234.57", "70000.03");
            LcKeys.Press(w, PhysicalKey.A, RawInputModifiers.Control);
        }
        finally { w.Close(); }

        var c = k.Reload();
        Assert.Contains("Acme Consultants Credit 75600.04", NcBook.Legs(c, id));
        Assert.Equal((70_000.03m, 7_000m), k.Q1(c).Deductees.Select(d => (d.AmountPaid.Amount, d.TdsAmount.Amount)).Single());
        Assert.Equal(12_600.01m, k.ThreeB(c).TotalItc.Amount);
        Assert.Equal(75_600.04m, Outstandings.Build(c, k.Book.On(90)).Payables.Single().Pending.Amount);
    }

    /// <summary>🔴 The same route for a reverse-charge purchase: the legal fee is retyped from 4,321.07 to 5,000.03 and
    /// Ctrl+A saves. Off a fresh store: GSTR-3B 3.1(d) and 4(A)(3) both carry the 900.01 pair, no forward input tax
    /// appears, and the advocate's overdue bill is the bare value.</summary>
    [AvaloniaFact]
    public void Enter_on_an_overdue_payables_detail_alters_a_reverse_charge_invoice()
    {
        using var k = new NcBook("keysrcm");
        var id = k.Post(k.AdvocateId, "ADV-1", 5, ("Legal Fees", "4321.07"));
        NcKeys.PushTheBookLater(k);
        var (w, vm) = NcKeys.OpenInAlteration(k, "Overdue Payables", "ADV-1", id);
        try
        {
            Assert.True(vm.VoucherEntry!.ShowRcmPanel);
            NcKeys.Retype(w, "4321.07", "5000.03");
            LcKeys.Press(w, PhysicalKey.A, RawInputModifiers.Control);
        }
        finally { w.Close(); }

        var c = k.Reload();
        Assert.Contains("Advocate Rao Credit 5000.03", NcBook.Legs(c, id));
        Assert.Equal(900.01m, k.ThreeB(c).TotalRcmOutward.Amount);
        Assert.Equal(900.01m, k.ThreeB(c).TotalRcmItcOther.Amount);
        Assert.Equal(0m, k.ThreeB(c).TotalItc.Amount);
        Assert.Equal(("ADV-1", 5_000.03m),
            Outstandings.Build(c, k.Book.On(90)).Payables.Select(b => (b.Reference, b.Pending.Amount)).Single());
    }
}

/// <summary>The vendor's route by real keys on a freshly loaded book.</summary>
internal static class NcKeys
{
    /// <summary>A journal on day 90, so day 20's bills are overdue on the report's date.</summary>
    public static void PushTheBookLater(NcBook k)
    {
        k.Book.PostPlainPair(VoucherBaseType.Journal, 10.01m);
        k.Book.Post(VoucherBaseType.Journal, k.Book.On(90), new[]
        {
            (k.Company.FindLedgerByName("Dr Leg Journal")!, DrCr.Debit, "10.01"),
            (k.Company.FindLedgerByName("Cr Leg Journal")!, DrCr.Credit, "10.01"),
        });
    }

    public static (MainWindow Window, MainWindowViewModel Vm) OpenInAlteration(NcBook k, string report, string bill, Guid id)
    {
        var (c, storage) = k.K.Reload();
        var vm = new MainWindowViewModel(storage);
        var w = new MainWindow { DataContext = vm, Width = 1920, Height = 1080 };
        w.Show();
        vm.ShowCompanySelect();
        LcKeys.Pump(w);
        for (var i = 0; i < vm.Menu.Count + 2 && vm.Menu[vm.SelectedIndex].Label != c.Name; i++)
            LcKeys.Press(w, PhysicalKey.ArrowDown);
        LcKeys.Press(w, PhysicalKey.Enter);
        LcKeys.GoTo(w, vm, report);
        LcKeys.DownToRow(w, vm, x => x.IsBillLine && x.BillReference == bill, bill);
        LcKeys.Press(w, PhysicalKey.Enter);
        LcKeys.DownToRow(w, vm, x => x.IsBillTransaction && x.DrillVoucherId == id, "the voucher under " + bill);
        LcKeys.Press(w, PhysicalKey.Enter);
        Assert.Equal(Screen.VoucherEntry, vm.CurrentScreen);
        Assert.True(vm.VoucherEntry!.IsAltering, vm.Notice);
        Assert.Equal(id, vm.VoucherEntry.AlteringVoucherId);
        return (w, vm);
    }

    /// <summary>Focuses the visible cell showing <paramref name="from"/>, selects it and types <paramref name="to"/>.</summary>
    public static void Retype(MainWindow w, string from, string to)
    {
        var box = w.GetVisualDescendants().OfType<TextBox>().First(b => b.Text == from && b.IsEffectivelyVisible);
        box.Focus();
        LcKeys.Pump(w);
        box.SelectAll();
        LcKeys.Type(w, to);
        Assert.Equal(to, box.Text);
    }
}
