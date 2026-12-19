using System;
using System.IO;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Apex.Ledger;
using Apex.Ledger.Domain;
using Apex.Ledger.Services;
using Apex.Desktop.Services;
using Apex.Desktop.ViewModels;
using Apex.Desktop.Views;
using DomainLedger = Apex.Ledger.Domain.Ledger;
using Path = System.IO.Path;
using Xunit;

namespace Apex.Desktop.Tests;

/// <summary>
/// <b>T2-176 (wave 16, track ld, finish pass) — the two gaps IV-491 left open: (d) the value-only Amount box was
/// reached only by <c>Focus()</c> in the tests, never from the keyboard; and (a) the printed note was "read from
/// source, not run".</b> Vendor ground, opened by content 2026-12-09 (help.tallysolutions.com/increase-in-sale-value/):
/// "Do not specify Quantity and Rate." then "In Amount, enter the additional sale value."
///
/// <para>Here the operator's caret starts in the item row's Rate cell and only Tab is pressed (a bounded walk, at most
/// <see cref="MaxTabs"/> presses, failing by name) until the realised Amount box holds focus; the amount is typed as
/// text input and Ctrl+A accepts. The posted note is read off a book reloaded through a FRESH
/// <see cref="CompanyStorage"/>, and the printed document is projected from that reloaded book.</para>
/// </summary>
public sealed class ValueOnlyDebitNoteKeyboardAndPrintTests : IDisposable
{
    private const int MaxTabs = 16;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ApexValOnlyKb_" + Guid.NewGuid().ToString("N"));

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

    private static void Pump(MainWindow w)
    {
        w.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        w.UpdateLayout();
    }

    private sealed record Kit(MainWindowViewModel Vm, Guid WidgetId, Guid GodownId, Guid SalesId, Guid CustomerId);

    private static DomainLedger AddLedger(Company c, string name, string group, string? gstin = null)
    {
        var l = new DomainLedger(Guid.NewGuid(), name, c.FindGroupByName(group)!.Id, Money.Zero, openingIsDebit: false);
        if (gstin is not null)
            l.PartyGst = new PartyGstDetails { RegistrationType = GstRegistrationType.Regular, Gstin = gstin, StateCode = "27" };
        c.AddLedger(l);
        return l;
    }

    private Kit Seed(string name)
    {
        var storage = new CompanyStorage(_dir);
        var vm = new MainWindowViewModel(storage);
        vm.NewCompanyName = name;
        vm.CreateCompany();
        var c = vm.Company!;
        new GstService(c).EnableGst(new GstConfig
        {
            HomeStateCode = "27", Gstin = "27AAPFU0939F1ZV", RegistrationType = GstRegistrationType.Regular,
            ApplicableFrom = c.FinancialYearStart, Periodicity = GstReturnPeriodicity.Monthly,
        });
        var masters = new InventoryService(c);
        var nos = masters.CreateSimpleUnit("Nos", "Numbers");
        var widget = masters.CreateStockItem("Widget", masters.CreateStockGroup("Goods").Id, nos.Id);
        widget.Gst = new StockItemGstDetails { HsnSac = "847130", Taxability = GstTaxability.Taxable, RateBasisPoints = 1800 };
        masters.AddOpeningBalance(widget.Id, c.MainLocation!.Id, 100m, Money.FromRupees(20m));
        var sales = AddLedger(c, "Sales", "Sales Accounts");
        var customer = AddLedger(c, "Beta Buyers", "Sundry Debtors", "27AAACR5055K1Z5");
        storage.Save(c);
        return new Kit(vm, widget.Id, c.MainLocation!.Id, sales.Id, customer.Id);
    }

    private Company Reload(string name)
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var fresh = new CompanyStorage(_dir);
        return fresh.Load(fresh.ListCompanies().Single(e => e.Name == name));
    }

    /// <summary>Posts the original sale (6 Widgets at ₹41.67 = ₹250.02) by Ctrl+H / Ctrl+A.</summary>
    private static Voucher PostSale(MainWindow w, Kit k)
    {
        var c = k.Vm.Company!;
        var type = c.VoucherTypes.First(t => t.BaseType == VoucherBaseType.Sales && t.IsActive);
        k.Vm.OpenVoucher(type);
        Pump(w);
        var e = k.Vm.VoucherEntry!;
        w.KeyPressQwerty(PhysicalKey.H, RawInputModifiers.Control);
        Pump(w);
        Assert.True(e.IsItemInvoice);
        e.SelectedParty = e.Parties.Single(p => p.Ledger?.Id == k.CustomerId);
        e.SelectedStockLedger = e.StockLedgers.Single(l => l.Id == k.SalesId);
        var line = e.InventoryLines[0];
        line.SelectedItem = e.StockItems.Single(i => i.Id == k.WidgetId);
        line.SelectedGodown = e.Godowns.Single(g => g.Id == k.GodownId);
        line.QuantityText = "6";
        line.RateText = "41.67";
        Pump(w);
        var before = c.Vouchers.Count;
        w.KeyPressQwerty(PhysicalKey.A, RawInputModifiers.Control);
        Pump(w);
        Assert.True(c.Vouchers.Count == before + 1, "sale not accepted: " + e.Message);
        var posted = c.Vouchers.Last(v => v.TypeId == type.Id);
        if (k.Vm.VoucherEntry is not null) { k.Vm.Back(); Pump(w); }
        return posted;
    }

    /// <summary>
    /// 🔴 <b>KEYBOARD-REACHABLE, AND THE PRINTED NOTE ON THE RELOADED BOOK.</b> From the Rate cell, Tab alone lands
    /// on the Amount box; ₹125.01 typed there and Ctrl+A posts a value-only note (quantity 0, value ₹125.01, stock
    /// unchanged at 94). The printed §34 debit note, projected from the reloaded book, states taxable ₹125.01 and a
    /// grand total of ₹147.51 (CGST ₹11.25 + SGST ₹11.25) — the posted party leg — with no item row.
    /// </summary>
    [AvaloniaFact]
    public void Tab_from_the_rate_cell_reaches_the_amount_box_and_the_keyed_note_prints_from_the_reloaded_book()
    {
        const string name = "Value Only Kb Co";
        var k = Seed(name);
        var w = new MainWindow { DataContext = k.Vm, Width = 1440, Height = 900 };
        Guid noteId;
        try
        {
            w.Show();
            Pump(w);
            var sale = PostSale(w, k);

            w.KeyPressQwerty(PhysicalKey.F5, RawInputModifiers.Alt);
            Pump(w);
            var e = k.Vm.VoucherEntry!;
            Assert.Equal(VoucherBaseType.DebitNote, e.Type.BaseType);
            w.KeyPressQwerty(PhysicalKey.H, RawInputModifiers.Control);
            Pump(w);
            Assert.True(e.IsItemInvoice);
            e.SelectedParty = e.Parties.Single(p => p.Ledger?.Id == k.CustomerId);
            e.IsSection34Note = true;
            e.SelectedCdnOriginalInvoice = e.CdnOriginalInvoices.Single(o => o.Invoice?.Id == sale.Id);
            e.SelectedCdnReasonCode = "04 Correction in invoice";
            e.SelectedStockLedger = e.StockLedgers.Single(l => l.Id == k.SalesId);
            var line = e.InventoryLines[0];
            line.SelectedItem = e.StockItems.Single(i => i.Id == k.WidgetId);
            line.SelectedGodown = e.Godowns.Single(g => g.Id == k.GodownId);
            Pump(w);

            // The caret starts in the first row's Rate cell (the box bound to RateText — placeholder 0.00, unnamed).
            var rate = w.GetVisualDescendants().OfType<TextBox>()
                .First(t => ReferenceEquals(t.DataContext, line) && t.IsEffectivelyVisible
                            && t.Name != "ItemValueOnlyAmount" && t.PlaceholderText == "0.00");
            rate.Focus();
            Pump(w);
            Assert.Same(rate, w.FocusManager?.GetFocusedElement());

            var reached = false;
            for (var i = 0; i < MaxTabs && !reached; i++)
            {
                w.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
                w.KeyReleaseQwerty(PhysicalKey.Tab, RawInputModifiers.None);
                Pump(w);
                reached = w.FocusManager?.GetFocusedElement() is TextBox { Name: "ItemValueOnlyAmount" } box
                          && ReferenceEquals(box.DataContext, line);
            }
            Assert.True(reached,
                $"{MaxTabs} Tab presses from the Rate cell never reached the 'Amount (no Qty/Rate)' box; focus ended on "
                + (w.FocusManager?.GetFocusedElement()?.GetType().Name ?? "nothing"));

            w.KeyTextInput("125.01");
            Pump(w);
            Assert.Equal("125.01", line.ValueOnlyAmountText);
            Assert.True(line.IsValueOnlyEntry);

            var before = k.Vm.Company!.Vouchers.Count;
            w.KeyPressQwerty(PhysicalKey.A, RawInputModifiers.Control);
            Pump(w);
            Assert.True(k.Vm.Company!.Vouchers.Count == before + 1, "value-only note not accepted: " + e.Message);
            noteId = k.Vm.Company!.Vouchers.Last(v => v.TypeId == e.Type.Id).Id;
        }
        finally { w.Close(); }

        var c = Reload(name);
        var note = c.FindVoucher(noteId)!;
        var il = Assert.Single(note.InventoryLines);
        Assert.True(il.IsValueOnly);
        Assert.Equal(125.01m, il.Value.Amount);
        Assert.Equal(94m, new InventoryLedger(c).OnHand(k.WidgetId, c.FinancialYearStart.AddYears(1).AddDays(-1)));

        var print = VoucherPrintProjector.ProjectInvoice(c, note);
        Assert.True(print.StatesSection34Note);
        Assert.Empty(print.Items);
        Assert.Equal(125.01m, print.TotalTaxable.Amount);
        Assert.Equal(11.25m, print.TotalCgst.Amount);
        Assert.Equal(11.25m, print.TotalSgst.Amount);
        Assert.Equal(147.51m, print.GrandTotal.Amount);
    }
}
