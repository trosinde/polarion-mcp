using System.Windows;
using PolarionMcp.Manager.Core.ViewModels;

namespace PolarionMcp.Manager;

/// <summary>First-start wizard (spec manager-app, "First start").</summary>
public partial class FirstStartWindow : Window
{
    public FirstStartWindow(FirstStartViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
        vm.Closed += (_, _) => Close();
    }
}
