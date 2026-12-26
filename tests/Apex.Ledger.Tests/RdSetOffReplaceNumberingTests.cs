using System;
using System.Linq;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Services;
using Xunit;
using SetOff = Apex.Ledger.Services.GstSetOffService;

namespace Apex.Ledger.Tests;

/// <summary>
/// OURS (<c>docs/invented-vs-cloned.md</c> IV-692): re-running a GST set-off for a period withdraws that period's
/// journal and posts its successor. That is a replace, not an operator's Alt+D, so it does not renumber the
/// type's other journals, even though the type is at the vendor's default <i>Renumber Vouchers</i> and an
/// operator's deletion of the same journal would. This pins the call site: <c>GstSetOffService.PostSetOff</c>
/// goes through <c>LedgerService.DeleteForReplacement</c>.
/// </summary>
public sealed class RdSetOffReplaceNumberingTests
{
    private static readonly DateOnly FyStart = new(2024, 4, 1);

    [Fact]
    public void Re_running_a_periods_set_off_does_not_renumber_another_periods_journal()
    {
        var c = CompanyFactory.CreateSeeded("SetOff Replace Co", FyStart);
        new GstService(c).EnableGst(new GstConfig
        {
            HomeStateCode = "27",
            Gstin = "27AAPFU0939F1ZV",
            RegistrationType = GstRegistrationType.Regular,
            ApplicableFrom = FyStart,
            Periodicity = GstReturnPeriodicity.Monthly,
        });

        var alloc = SetOff.Allocate(new SetOff.SetOffDemand(90000, 90000, 0, 0, 0, 108000, 108000, 0, 0));
        var svc = new SetOff(c);
        var april = svc.PostSetOff("2024-04", alloc, new(2024, 4, 30))!;
        var may = svc.PostSetOff("2024-05", alloc, new(2024, 5, 31))!;
        Assert.Equal(april.TypeId, may.TypeId);
        Assert.Equal(new[] { 1, 2 }, new[] { april.Number, may.Number });
        var type = c.FindVoucherType(april.TypeId)!;
        Assert.True(type.SupportsInsertionBehaviour);
        Assert.False(type.RetainOriginalVoucherNo);

        var aprilAgain = svc.PostSetOff("2024-04", alloc, new(2024, 4, 30))!;

        Assert.Null(c.FindVoucher(april.Id));
        Assert.Equal(2, may.Number);            // untouched by the replace
        Assert.Equal(3, aprilAgain.Number);     // the successor is appended, as it always was

        // An operator's deletion of the same journal DOES renumber: the contrast that makes the line above a
        // statement about the replace verb and not about the type.
        new LedgerService(c).Delete(may.Id);
        Assert.Equal(2, aprilAgain.Number);
    }
}
