using System.Windows;
using System.Windows.Controls;
using PolarionMcp.Manager.Core.ViewModels;

namespace PolarionMcp.Manager.Views;

/// <summary>The token goes from the PasswordBox to the view model only; it is never read back.</summary>
public partial class ConnectionsView : UserControl
{
    private ConnectionsViewModel? _vm;

    public ConnectionsView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (_vm is not null)
            {
                _vm.TokenCleared -= Clear;
            }

            _vm = DataContext as ConnectionsViewModel;
            if (_vm is not null)
            {
                _vm.TokenCleared += Clear;
            }
        };
    }

    private void Clear(object? sender, EventArgs e) => TokenBox.Clear();

    private void TokenChanged(object sender, RoutedEventArgs e)
    {
        if (_vm is not null && _vm.Token != TokenBox.Password)
        {
            _vm.Token = TokenBox.Password;
        }
    }
}
