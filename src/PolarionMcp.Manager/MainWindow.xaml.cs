using System.ComponentModel;
using System.Windows;
using PolarionMcp.Manager.Core.ViewModels;

namespace PolarionMcp.Manager;

/// <summary>The main window; closing it keeps the Manager in the tray (spec "Tray menu").</summary>
public partial class MainWindow : Window
{
    private bool _exiting;

    public MainWindow(MainViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
        // Live pages refresh when the window comes back; edit pages keep what the user typed.
        Activated += (_, _) =>
        {
            if (vm.Page is Page.Overview or Page.Clients or Page.Log)
            {
                vm.LoadPage(vm.Page);
            }
        };
    }

    internal void CloseForExit()
    {
        _exiting = true;
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_exiting)
        {
            e.Cancel = true;
            Hide();
        }

        base.OnClosing(e);
    }
}
