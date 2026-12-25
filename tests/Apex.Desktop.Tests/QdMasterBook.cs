using System;
using System.IO;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Apex.Desktop.Services;
using Apex.Desktop.ViewModels;
using Apex.Desktop.Views;
using Apex.Ledger.Domain;

namespace Apex.Desktop.Tests;

/// <summary>
/// Wave 20 qd: a book built through a first shell, SAVED, and read back only through a fresh <see cref="CompanyStorage"/>.
/// The keyboard tests open it in a second shell over another fresh store.
/// </summary>
internal sealed class QdMasterBook : IDisposable
{
    public string Dir { get; } = Path.Combine(Path.GetTempPath(), "ApexQd_" + Guid.NewGuid().ToString("N"));
    public string Name { get; }

    public QdMasterBook(string name, Action<Company> seed)
    {
        var storage = new CompanyStorage(Dir);
        var vm = new MainWindowViewModel(storage) { NewCompanyName = name };
        vm.CreateCompany();
        Name = vm.Company!.Name;
        seed(vm.Company);
        storage.Save(vm.Company);
    }

    /// <summary>The book as SQLite holds it, through a fresh store handle.</summary>
    public Company Reload()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var fresh = new CompanyStorage(Dir);
        return fresh.Load(fresh.ListCompanies().Single(e => e.Name == Name));
    }

    /// <summary>The real window over the reloaded book, on the Gateway.</summary>
    public (MainWindow Window, MainWindowViewModel Vm) Open()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var vm = new MainWindowViewModel(new CompanyStorage(Dir));
        var window = new MainWindow { DataContext = vm, Width = 1366, Height = 768 };
        window.Show();
        vm.ShowCompanySelect();
        KdKeys.Pump(window);
        KdKeys.ArrowToAndEnter(window, vm, Name);
        Assert.Equal(Screen.Gateway, vm.CurrentScreen);
        return (window, vm);
    }

    /// <summary>Opens the Chart of Accounts by arrows and Enter from the Gateway.</summary>
    public static void OpenChart(MainWindow w, MainWindowViewModel vm)
    {
        KdKeys.ArrowToAndEnter(w, vm, "Chart of Accounts");
        Assert.Equal(Screen.ChartOfAccounts, vm.CurrentScreen);
    }

    /// <summary>F10, the arrows, Enter: the chart of another master.</summary>
    public static void OpenOtherMaster(MainWindow w, MainWindowViewModel vm, string master)
    {
        KdKeys.Press(w, PhysicalKey.F10);
        Assert.Equal(Screen.ChartOtherMasterMenu, vm.CurrentScreen);
        KdKeys.ArrowToAndEnter(w, vm, master);
        Assert.Equal(Screen.ChartOfAccounts, vm.CurrentScreen);
    }

    /// <summary>Ctrl+J, Down to "Show Unused", Enter.</summary>
    public static void ShowUnused(MainWindow w, MainWindowViewModel vm)
    {
        KdKeys.Press(w, PhysicalKey.J, RawInputModifiers.Control);
        Assert.Equal(Screen.ExceptionReports, vm.CurrentScreen);
        KdKeys.Press(w, PhysicalKey.ArrowDown);
        KdKeys.Press(w, PhysicalKey.Enter);
        Assert.Equal(Screen.ChartOfAccounts, vm.CurrentScreen);
    }

    /// <summary>Walks the chart highlight down to <paramref name="name"/> with the arrow key, bounded.</summary>
    public static void ArrowToRow(MainWindow w, MainWindowViewModel vm, string name)
    {
        for (var i = 0; i < vm.ChartOfAccounts!.Rows.Count + 2; i++)
        {
            if (vm.ChartOfAccounts.HighlightedRow?.Name == name) return;
            KdKeys.Press(w, PhysicalKey.ArrowDown);
        }
        Assert.Fail($"'{name}' was not reachable by arrow keys on the chart.");
    }

    /// <summary>Arrow to the row and press Spacebar.</summary>
    public static void Tick(MainWindow w, MainWindowViewModel vm, params string[] names)
    {
        foreach (var name in names)
        {
            ArrowToRow(w, vm, name);
            KdKeys.Press(w, PhysicalKey.Space);
        }
    }

    /// <summary>Puts the caret in a realised box and replaces its text by typing.</summary>
    public static void TypeInto(MainWindow w, TextBox box, string text)
    {
        Assert.True(box.Focus(), "the box refused focus");
        box.SelectAll();
        KdKeys.Type(w, text);
        Assert.Equal(text, box.Text);
    }

    public static T Named<T>(MainWindow w, string name) where T : Control =>
        w.GetVisualDescendants().OfType<T>().Single(c => c.Name == name && c.IsEffectivelyVisible);

    /// <summary>Every visible text on the window.</summary>
    public static string[] Texts(MainWindow w) =>
        w.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible)
            .Select(t => t.Text ?? string.Empty).ToArray();

    public void Dispose()
    {
        try
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(Dir)) Directory.Delete(Dir, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
