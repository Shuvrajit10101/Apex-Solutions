using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Services;
using Apex.Desktop.Services;
using Apex.Desktop.ViewModels;
using Xunit;
using DomainLedger = Apex.Ledger.Domain.Ledger;

namespace Apex.Desktop.Tests;

/// <summary>
/// T2-188 (wave 15, kb VERIFIER) — the <c>refusedBefore</c> half of the kb review's stamp clause in
/// <see cref="NatureOfPaymentRules.VouchersMovedBy"/>, which no test pinned (verifier mutation V-M5 survived the whole
/// suite). A voucher posted EXEMPT and BELOW threshold whose party has since lost its Transporter flag is already
/// refused by the re-carve's stamp guard (TDS 0 both ways, only the stamp moves). Turning F12 <i>Allow transporter
/// category</i> OFF afterwards does not newly refuse it, so the Nature of Payment save must not say that altering it
/// "is now refused". Driven through the master's Alter on a book reloaded through a fresh <see cref="CompanyStorage"/>,
/// and the voucher's refusal is observed through the entry screen's own Accept.
/// </summary>
public sealed class TransporterOptionMovedCountDriftTests : IDisposable
{
    private const string Name = "Drift Count Co";
    private static readonly DateOnly Fy = new(2025, 4, 1);
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ApexW15kbver_" + Guid.NewGuid().ToString("N"));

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

    /// <summary>
    /// <b>Mutation (kbver V-M5):</b> dropping <c>|| before.ExemptInLieuOfPan != t.ExemptInLieuOfPan</c> from
    /// <c>refusedBefore</c> in <c>NatureOfPaymentRules.VouchersMovedBy</c> → the save says "1 voucher ... is now
    /// refused" (red).
    /// </summary>
    [Fact]
    public void Turning_the_option_off_does_not_blame_the_save_for_a_voucher_drift_already_refused()
    {
        // A ₹10,000 freight bill to a declared transporter with PAN under 194C with the option ON: posted exempt, TDS 0.
        var c = CompanyFactory.CreateSeeded(Name, Fy);
        new TdsTcsService(c).EnableTds(new TdsConfig { Tan = "DELA12345B", DeductorType = DeductorType.Company });
        c.Tds!.ReplaceNatureOfPayment(c.FindNatureOfPaymentByCode("194C")!.WithAllowTransporterCategory(true));
        var nop = c.FindNatureOfPaymentByCode("194C")!;
        var party = new DomainLedger(Guid.NewGuid(), "Drift Haulage", c.FindGroupByName("Sundry Creditors")!.Id, Money.Zero, false)
        {
            TdsApplicable = true, TdsNatureOfPaymentId = nop.Id, DeducteeType = DeducteeType.Company,
            PartyPan = "AABCT1234K", IsTransporter = true,
        };
        c.AddLedger(party);
        var freight = new DomainLedger(Guid.NewGuid(), "Drift Cartage", c.FindGroupByName("Indirect Expenses")!.Id, Money.Zero, true)
        {
            TdsApplicable = true, TdsNatureOfPaymentId = nop.Id,
        };
        c.AddLedger(freight);
        var on = new DateOnly(2025, 7, 3);
        var gross = Money.FromRupees(10_000m);
        var carve = new TdsService(c).BuildCarveOut(gross, gross, nop, party, on);
        Assert.Null(carve.TdsPayableLine);
        var posted = new LedgerService(c).Post(new Voucher(Guid.NewGuid(),
            c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Journal).Id, on,
            new List<EntryLine> { new(freight.Id, gross, DrCr.Debit), carve.PartyLine }));
        new CompanyStorage(_dir).Save(c);

        // Drift: the party's Transporter flag is removed. The voucher is now refused by the stamp guard alone.
        var book = Reload();
        Assert.True(book.FindVoucher(posted.Id)!.Lines.Select(l => l.Tds).OfType<TdsLineTax>().Single().ExemptInLieuOfPan);
        book.FindLedgerByName("Drift Haulage")!.IsTransporter = false;
        new CompanyStorage(_dir).Save(book);
        var open = VoucherEntryViewModel.ForAlter(Reload(), posted.Id, new CompanyStorage(_dir), () => { }, () => { });
        Assert.Null(open.Refusal);
        open.Entry!.Narration = "refused before the option changes";
        Assert.False(open.Entry.AcceptAlteration());
        Assert.Contains("Exempt in lieu of PAN", open.Entry.Message);

        // The option is turned OFF on the master. The voucher was refused before this save and after it: not "now".
        var master = Reload();
        var alter = NatureOfPaymentMasterViewModel.ForAlter(
            master, new CompanyStorage(_dir), master.FindNatureOfPaymentByCode("194C")!.Id, () => { })!;
        Assert.True(alter.AllowTransporterCategory);
        alter.AllowTransporterCategory = false;
        Assert.True(alter.Alter(), alter.Message);
        Assert.Contains("altered", alter.Message);
        Assert.DoesNotContain("now refused", alter.Message);
        Assert.False(Reload().FindNatureOfPaymentByCode("194C")!.AllowTransporterCategory);
    }
}
