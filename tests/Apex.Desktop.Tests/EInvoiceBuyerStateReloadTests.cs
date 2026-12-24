using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Reports;
using Apex.Ledger.Services;
using Apex.Desktop.Services;
using Apex.Desktop.ViewModels;
using Apex.Desktop.Views;
using DomainLedger = Apex.Ledger.Domain.Ledger;
using Xunit;

namespace Apex.Desktop.Tests;

/// <summary>
/// <b>Wave 20 track qc — T2-236 (census 6.14): the INV-01 of a buyer with a GSTIN and no recorded State</b>, written by
/// Ctrl+A on Generate e-Invoice over a book reloaded through a fresh <see cref="CompanyStorage"/> and read back off the
/// file. Before, the file stated the SUPPLIER's State beside the buyer's GSTIN, which breaches NIC's "First two digits of
/// the Supplier / Recipient GSTIN should match with the state code passed in the Supplier / Recipient details"
/// (einv-apisandbox.nic.in/version1.03/generate-irn.html, read by content 2026-12-24).
/// </summary>
public sealed class EInvoiceBuyerStateReloadTests : IDisposable
{
    private const string Name = "Buyer State Co";
    private static readonly DateOnly Fy = new(2025, 4, 1);
    private static readonly string BuyerGstin = Gstr9AdvanceRcmBook.GstinFor("24", "AAACC1206D");
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ApexInvState_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private Company Reload(out CompanyStorage storage)
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        storage = new CompanyStorage(_dir);
        return storage.Load(storage.ListCompanies().Single(e => e.Name == Name));
    }

    /// <summary>Consulting 1,001.01 @ 18% to a Gujarat GSTIN, taxed by the application's own routing of the party as it is
    /// recorded when the invoice is posted; the State the party is saved with afterwards may differ.</summary>
    private void Create(string? stateWhenPosted, string? stateSaved)
    {
        var c = CompanyFactory.CreateSeeded(Name, Fy);
        var gst = new GstService(c);
        gst.EnableGst(new GstConfig
        {
            HomeStateCode = "27", Gstin = Gstr9AdvanceRcmBook.GstinFor("27", "AAPFU0939F"),
            RegistrationType = GstRegistrationType.Regular, ApplicableFrom = Fy, Periodicity = GstReturnPeriodicity.Monthly,
            EInvoicingEnabled = true, EInvoiceApplicableFrom = Fy,
        });
        var consulting = new DomainLedger(Guid.NewGuid(), "Consulting", c.FindGroupByName("Sales Accounts")!.Id, Money.Zero, false)
        {
            SalesPurchaseGst = new StockItemGstDetails
            { HsnSac = "998313", Taxability = GstTaxability.Taxable, RateBasisPoints = 1800, SupplyType = GstSupplyType.Services },
        };
        var buyer = new DomainLedger(Guid.NewGuid(), "Surat Buyer", c.FindGroupByName("Sundry Debtors")!.Id, Money.Zero, true)
        {
            PartyGst = new PartyGstDetails
            { RegistrationType = GstRegistrationType.Regular, Gstin = BuyerGstin, StateCode = stateWhenPosted },
        };
        c.AddLedger(consulting);
        c.AddLedger(buyer);

        var inter = GstReportSupport.RoutingOf(c, buyer.PartyGst, null)!.Value;
        var tax = gst.ComputeInvoiceTax([new GstService.TaxableLine(new Money(1_001.01m), 1800)], inter, GstTaxDirection.Output);
        new LedgerService(c).Post(new Voucher(Guid.NewGuid(), c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Sales).Id,
            new DateOnly(2025, 4, 10), new List<EntryLine>
            {
                new(buyer.Id, new Money(1_001.01m + tax.TotalTax.Amount), DrCr.Debit),
                new(consulting.Id, new Money(1_001.01m), DrCr.Credit),
            }.Concat(tax.TaxLines).ToList(), number: 1, partyId: buyer.Id));
        buyer.PartyGst.StateCode = stateSaved;
        new CompanyStorage(_dir).Save(c);
    }

    /// <summary>Opens the reloaded book on the real window, presses Ctrl+A on Generate e-Invoice, and returns the page's
    /// message and the files it wrote.</summary>
    private (string Message, string[] Files) GenerateByKeys()
    {
        var output = Path.Combine(_dir, "out");
        Directory.CreateDirectory(output);
        Reload(out var storage);
        var vm = new MainWindowViewModel(storage);
        vm.ShowCompanySelect();
        vm.Menu.Single(m => m.Label == Name).Activate();
        var w = new MainWindow { DataContext = vm, Width = 1440, Height = 900 };
        w.Show();
        try
        {
            vm.OpenGenerateEInvoice();
            var page = vm.GenerateEInvoice!;
            page.Folder = output;
            Assert.Equal(0, page.HighlightedIndex);
            KdKeys.Press(w, PhysicalKey.A, RawInputModifiers.Control);
            return (page.Message ?? string.Empty, Directory.GetFiles(output));
        }
        finally { w.Close(); }
    }

    [AvaloniaFact]
    public void The_written_inv01_states_the_buyers_own_state_and_not_the_suppliers()
    {
        Create(stateWhenPosted: "24", stateSaved: null);
        var (_, files) = GenerateByKeys();

        var bytes = File.ReadAllBytes(Assert.Single(files));
        using var j = JsonDocument.Parse(bytes);
        var buyer = j.RootElement.GetProperty("BuyerDtls");
        Assert.Equal($"{BuyerGstin} 24 24",
            $"{buyer.GetProperty("Gstin").GetString()} {buyer.GetProperty("Pos").GetString()} {buyer.GetProperty("Stcd").GetString()}");
        Assert.Equal(180.18m, j.RootElement.GetProperty("ValDtls").GetProperty("IgstVal").GetDecimal());

        // Byte for byte the file of the same invoice with the State on record.
        var c = Reload(out _);
        c.Ledgers.Single(l => l.Name == "Surat Buyer").PartyGst!.StateCode = "24";
        Assert.Equal(Ledger.Io.EInvoiceJson.BuildInv01(c, c.Vouchers.Single()), bytes);
    }

    /// <summary>The State was never recorded, so the invoice was charged CGST and SGST as a sale within the supplier's
    /// State; the GSTIN says Gujarat. The file is refused by name, and the reloaded book holds no e-invoice record, so the
    /// invoice can be generated once it is corrected.</summary>
    [AvaloniaFact]
    public void An_invoice_charged_CGST_and_SGST_to_a_Gujarat_gstin_is_refused_by_name_and_leaves_no_record()
    {
        Create(stateWhenPosted: null, stateSaved: null);
        var (message, files) = GenerateByKeys();

        Assert.Empty(files);
        Assert.Contains("CGST and SGST were charged on document 1, but 'Surat Buyer' is in Gujarat (24) and the supplier in Maharashtra (27)", message);
        Assert.Empty(Reload(out _).EInvoiceRecords);
    }
}
