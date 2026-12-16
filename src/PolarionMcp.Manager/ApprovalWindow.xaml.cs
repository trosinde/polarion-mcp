using System.ComponentModel;
using System.Windows;
using PolarionMcp.Manager.Core.ViewModels;

namespace PolarionMcp.Manager;

/// <summary>
/// One request at a time, in front of other windows, bottom right of the work area (spec approval-flow,
/// "Approval window"). Closing it only hides it: the request stays open in the tray menu.
/// </summary>
public partial class ApprovalWindow : Window
{
    public ApprovalWindow(ApprovalsViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
        Loaded += (_, _) => Place();
        SizeChanged += (_, _) => Place();
    }

    private void Place()
    {
        var area = SystemParameters.WorkArea;
        // Never taller than the work area; the content scrolls, the buttons stay visible.
        MaxHeight = Math.Max(160, area.Height - 32);
        Left = area.Right - ActualWidth - 16;
        Top = Math.Max(area.Top, area.Bottom - ActualHeight - 16);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (Application.Current.ShutdownMode == ShutdownMode.OnExplicitShutdown && IsVisible && !_closingForExit)
        {
            e.Cancel = true;
            Hide();
        }

        base.OnClosing(e);
    }

    private bool _closingForExit;

    internal void CloseForExit()
    {
        _closingForExit = true;
        Close();
    }
}
