using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Reports;
using Apex.Ledger.Services;
using Apex.Desktop.Services;
using Apex.Desktop.ViewModels;
using Xunit;
using DomainLedger = Apex.Ledger.Domain.Ledger;

namespace Apex.Desktop.Tests;

/// <summary>
/// T2-188 (wave 15, kb VERIFIER) — the other half of the kb review's Exempt-in-lieu-of-PAN stamp guard in
/// <c>VoucherEntryViewModel.ApplyReCarve</c>: it holds only while the restored gross is UNCHANGED. Its own refusal
/// tells the operator to "Amend the gross if the payment itself changed", so an amended gross must re-carve under
/// today's masters. No test pinned that (verifier mutation V-M8 — dropping the gross condition — survived 731
/// Desktop TDS/alteration tests), so the guard could have refused every legitimate amendment unnoticed.
/// Read off a book reloaded through a fresh <see cref="CompanyStorage"/>.
/// </summary>
public sealed class TransporterExemptAmendedGrossTests : IDisposable
{
    private const string Name = "Amended Gross Co";
    private static readonly DateOnly Fy = new(2025, 4, 1);
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ApexW15kbverG_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
        }
        catch (IOException) { /* best effort */ }
        catch (UnauthorizedAccessException) { /* best effort */ }
    }

    private Company Reload()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var s = new CompanyStorage(_dir);
        return s.Load(s.ListCompanies().Single(e => e.Name == Name));
    }

    private static TdsLineTax Stamp(Company c, Guid id) =>
        c.FindVoucher(id)!.Lines.Select(l => l.Tds).OfType<TdsLineTax>().Single();

    /// <summary>
    /// Posted EXEMPT (₹75,000 to a declared transporter, a company, with PAN); the Transporter flag is then removed and
    /// the operator AMENDS the gross to ₹80,000. The alteration is accepted and the reloaded voucher is re-carved under
    /// today's masters: no longer exempt, §194C(1)(ii) 2% = ₹1,600 withheld on a TDS Payable leg, the party credited
    /// the net, and it leaves Form 26Q's Exempt in lieu of PAN list.
    /// <para><b>Mutation (kbver V-M8):</b> dropping <c>ctx.Gross == pin.RestoredGross &amp;&amp;</c> from the stamp guard
    /// in <c>ApplyReCarve</c> → the amendment is refused and the stamp stays exempt (red).</para>
    /// </summary>
    [Fact]
    public void An_exempt_voucher_whose_gross_is_amended_after_the_flag_is_removed_re_carves()
    {
        var c = CompanyFactory.CreateSeeded(Name, Fy);
        new TdsTcsService(c).EnableTds(new TdsConfig { Tan = "DELA12345B", DeductorType = DeductorType.Company });
        c.Tds!.ReplaceNatureOfPayment(c.FindNatureOfPaymentByCode("194C")!.WithAllowTransporterCategory(true));
        var nop = c.FindNatureOfPaymentByCode("194C")!;
        var party = new DomainLedger(Guid.NewGuid(), "Amend Haulage", c.FindGroupByName("Sundry Creditors")!.Id, Money.Zero, false)
        {
            TdsApplicable = true, TdsNatureOfPaymentId = nop.Id, DeducteeType = DeducteeType.Company,
            PartyPan = "AABCT1234K", IsTransporter = true,
        };
        c.AddLedger(party);
        var freight = new DomainLedger(Guid.NewGuid(), "Amend Cartage", c.FindGroupByName("Indirect Expenses")!.Id, Money.Zero, true)
        {
            TdsApplicable = true, TdsNatureOfPaymentId = nop.Id,
        };
        c.AddLedger(freight);
        var on = new DateOnly(2025, 7, 3);
        var gross = Money.FromRupees(75_000m);
        var carve = new TdsService(c).BuildCarveOut(gross, gross, nop, party, on);
        var posted = new LedgerService(c).Post(new Voucher(Guid.NewGuid(),
            c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Journal).Id, on,
            new List<EntryLine> { new(freight.Id, gross, DrCr.Debit), carve.PartyLine }));
        new CompanyStorage(_dir).Save(c);
        Assert.True(Stamp(Reload(), posted.Id).ExemptInLieuOfPan);

        var flagged = Reload();
        flagged.FindLedgerByName("Amend Haulage")!.IsTransporter = false;
        new CompanyStorage(_dir).Save(flagged);

        var open = VoucherEntryViewModel.ForAlter(Reload(), posted.Id, new CompanyStorage(_dir), () => { }, () => { });
        Assert.Null(open.Refusal);
        var entry = open.Entry!;
        foreach (var line in entry.Lines.Where(l => l.SelectedLedger is not null))
            line.AmountText = "80000.00";
        Assert.True(entry.AcceptAlteration(), entry.Message);

        var book = Reload();
        var t = Stamp(book, posted.Id);
        Assert.False(t.ExemptInLieuOfPan);
        Assert.Equal(new Money(1_600.00m), t.TdsAmount);
        var v = book.FindVoucher(posted.Id)!;
        var partyId = book.FindLedgerByName("Amend Haulage")!.Id;
        Assert.Equal(new Money(78_400.00m),
            v.Lines.Where(l => l.LedgerId == partyId).Aggregate(Money.Zero, (a, l) => a + l.Amount));
        Assert.Empty(Form26Q.Build(book, 2025, 2).ExemptInLieuOfPan);
    }
}
