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
/// 🔴 <b>T2-188 (WAVE 15, kb REVIEW) — THE EXEMPT-IN-LIEU-OF-PAN STAMP IS A FACT ABOUT THE POSTED VOUCHER.</b>
/// A voucher posted below threshold and one posted as an exempt transporter payment both carry TDS 0, so the
/// re-carve's amount guard could not tell them apart: measured on a real v72 book climbed to v73, a narration-only
/// alteration after the party was marked a Transporter re-stamped a posted below-threshold voucher as exempt (it left
/// TDS Not Deducted and joined Form 26Q's Exempt in lieu of PAN list), and removing the flag re-stamped it back. And
/// Form 26Q said "ready to export to FVU" over a file that leaves the exempt payments out (IV-444).
/// Every assertion is read off a book reloaded through a FRESH <see cref="CompanyStorage"/>.
/// </summary>
public sealed class TransporterExemptAlterationGuardTests : IDisposable
{
    private const string Pan = "AAPFU0939F";
    private const string Name = "Exempt Guard Co";
    private static readonly DateOnly Fy = new(2025, 4, 1);
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ApexW15kbrev_" + Guid.NewGuid().ToString("N"));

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

    private void Save(Company c) => new CompanyStorage(_dir).Save(c);

    /// <summary>A book with 194C, a TDS-applicable freight ledger and one carrier with a PAN; the option and the
    /// carrier's flag as given; one posted freight bill of <paramref name="rupees"/>. Returns the voucher id.</summary>
    private Guid Seed(bool option, bool transporter, decimal rupees)
    {
        var c = CompanyFactory.CreateSeeded(Name, Fy);
        new TdsTcsService(c).EnableTds(new TdsConfig { Tan = "MUMA12345B", DeductorType = DeductorType.Company });
        var nop = c.FindNatureOfPaymentByCode("194C")!;
        c.Tds!.ReplaceNatureOfPayment(nop.WithAllowTransporterCategory(option));
        var party = new DomainLedger(Guid.NewGuid(), "Guard Carriers", c.FindGroupByName("Sundry Creditors")!.Id, Money.Zero, false)
        {
            TdsApplicable = true, TdsNatureOfPaymentId = nop.Id, DeducteeType = DeducteeType.Firm, PartyPan = Pan,
            IsTransporter = transporter,
        };
        c.AddLedger(party);
        var freight = new DomainLedger(Guid.NewGuid(), "Guard Freight", c.FindGroupByName("Indirect Expenses")!.Id, Money.Zero, true)
        {
            TdsApplicable = true, TdsNatureOfPaymentId = nop.Id,
        };
        c.AddLedger(freight);
        var on = new DateOnly(2025, 5, 12);
        var gross = Money.FromRupees(rupees);
        var carve = new TdsService(c).BuildCarveOut(gross, gross, c.FindNatureOfPaymentByCode("194C")!, party, on);
        var lines = new List<EntryLine> { new(freight.Id, gross, DrCr.Debit), carve.PartyLine };
        if (carve.TdsPayableLine is { } p) lines.Add(p);
        var v = new LedgerService(c).Post(new Voucher(Guid.NewGuid(),
            c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Journal).Id, on, lines));
        Save(c);
        return v.Id;
    }

    private void SetTransporter(bool on)
    {
        var c = Reload();
        c.FindLedgerByName("Guard Carriers")!.IsTransporter = on;
        Save(c);
    }

    private (bool Accepted, string? Message) AlterNarration(Guid id, string narration)
    {
        var c = Reload();
        var open = VoucherEntryViewModel.ForAlter(c, id, new CompanyStorage(_dir), () => { }, () => { });
        Assert.Null(open.Refusal);
        var entry = open.Entry!;
        entry.Narration = narration;
        return (entry.AcceptAlteration(), entry.Message);
    }

    private static TdsLineTax Stamp(Company c, Guid id) =>
        c.FindVoucher(id)!.Lines.Select(l => l.Tds).OfType<TdsLineTax>().Single();

    /// <summary>
    /// Posted BELOW threshold (₹10,000.11, TDS 0, not exempt); the party is then marked a Transporter with the F12
    /// option on. A narration-only alteration is REFUSED naming the transporter cause, and the reloaded voucher keeps
    /// its narration and its stamp: still in TDS Not Deducted, still absent from Form 26Q's exempt list.
    /// <para><b>Mutation (kbrev R1-a):</b> deleting the stamp guard in <c>VoucherEntryViewModel.ApplyReCarve</c> → the
    /// alteration is accepted and the reloaded stamp reads exempt (red).</para>
    /// </summary>
    [Fact]
    public void A_below_threshold_voucher_is_not_re_stamped_exempt_by_a_narration_alteration()
    {
        var id = Seed(option: true, transporter: false, rupees: 10_000.11m);
        Assert.False(Stamp(Reload(), id).ExemptInLieuOfPan);
        SetTransporter(true);

        var (accepted, message) = AlterNarration(id, "narration fix only");
        Assert.False(accepted);
        Assert.Contains("marked a Transporter", message);

        var book = Reload();
        Assert.False(Stamp(book, id).ExemptInLieuOfPan);
        Assert.NotEqual("narration fix only", book.FindVoucher(id)!.Narration);
        Assert.Empty(Form26Q.Build(book, 2025, 1).ExemptInLieuOfPan);
        Assert.Single(TdsNotDeductedReport.Build(book, new DateOnly(2026, 3, 31)).Rows);
    }

    /// <summary>
    /// Posted EXEMPT (₹2,00,000 to a declared transporter, TDS 0, stamped); the Transporter flag is then removed. A
    /// narration-only alteration is REFUSED, and the reloaded voucher keeps its stamp and its place in Form 26Q's
    /// Exempt in lieu of PAN list.
    /// <para><b>Mutation (kbrev R1-b):</b> passing <c>false</c> for the posted stamp in
    /// <c>VoucherAlterationDerivedLegs.InvertWithholding</c> → this voucher is refused on open-and-accept even with the
    /// flag unchanged (the control below goes red) — and deleting the guard lets this one through (red).</para>
    /// </summary>
    [Fact]
    public void An_exempt_voucher_is_not_re_stamped_by_a_narration_alteration_after_the_flag_is_removed()
    {
        var id = Seed(option: true, transporter: true, rupees: 2_00_000m);
        Assert.True(Stamp(Reload(), id).ExemptInLieuOfPan);
        SetTransporter(false);

        var (accepted, message) = AlterNarration(id, "second fix");
        Assert.False(accepted);
        Assert.Contains("Exempt in lieu of PAN", message);

        var book = Reload();
        Assert.True(Stamp(book, id).ExemptInLieuOfPan);
        Assert.Single(Form26Q.Build(book, 2025, 1).ExemptInLieuOfPan);
    }

    /// <summary>The control: with nothing changed underneath, an exempt voucher's narration alteration is ACCEPTED and
    /// the reloaded voucher is still stamped exempt with TDS 0 (the guard does not over-refuse).</summary>
    [Fact]
    public void An_exempt_voucher_with_nothing_changed_alters_and_keeps_its_stamp()
    {
        var id = Seed(option: true, transporter: true, rupees: 2_00_000m);
        var (accepted, message) = AlterNarration(id, "plain fix");
        Assert.True(accepted, message);
        var book = Reload();
        Assert.Equal("plain fix", book.FindVoucher(id)!.Narration);
        Assert.True(Stamp(book, id).ExemptInLieuOfPan);
        Assert.Equal(Money.Zero, Stamp(book, id).TdsAmount);
    }

    /// <summary>
    /// Form 26Q over a reloaded book whose quarter holds only an exempt transporter payment: the page no longer says
    /// the return is simply ready, and the export status says the FVU file leaves the transaction out — and the file
    /// indeed carries neither the carrier's name nor its PAN.
    /// <para><b>Mutation (kbrev R2):</b> returning <c>string.Empty</c> from <c>Form26QViewModel.FvuOmissionNote</c> →
    /// both sentences are missing (red).</para>
    /// </summary>
    [Fact]
    public void Form_26Q_says_the_fvu_file_leaves_out_the_exempt_transactions()
    {
        Seed(option: true, transporter: true, rupees: 2_00_000m);
        var q = new Form26QViewModel(Reload());
        q.SelectedYear = q.FinancialYears.First(y => y.StartYear == 2025);
        q.SelectedQuarter = q.Quarters.First(x => x.Quarter == 1);
        Assert.True(q.HasExemptInLieuOfPan);
        Assert.Contains("The FVU file does NOT include the 1 Exempt in lieu of PAN transaction", q.StatusText);

        byte[]? bytes = null;
        Assert.True(q.ExportFvu((_, b) => bytes = b));
        Assert.Contains("The FVU file does NOT include the 1 Exempt in lieu of PAN transaction", q.ExportStatus);
        var text = System.Text.Encoding.ASCII.GetString(bytes!);
        Assert.DoesNotContain(Pan, text);
        Assert.DoesNotContain("Guard Carriers", text, StringComparison.OrdinalIgnoreCase);
    }
}
