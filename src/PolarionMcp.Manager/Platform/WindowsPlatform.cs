using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using PolarionMcp.Manager.Core.Mvvm;
using PolarionMcp.Manager.Core.Services;

namespace PolarionMcp.Manager.Platform;

/// <summary>"Start with Windows": one value under HKCU\…\Run, nowhere else (spec "Start with Windows").</summary>
public sealed class RegistryAutostart(string exePath, string valueName = RegistryAutostart.DefaultValueName) : IAutostart
{
    public const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string DefaultValueName = "PolarionMcpManager";

    public string ValueName { get; } = valueName;

    public bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(ValueName) is string v && v.Contains(exePath, StringComparison.OrdinalIgnoreCase);
        }
    }

    public void SetEnabled(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled)
        {
            key.SetValue(ValueName, $"\"{exePath}\" --tray");
        }
        else
        {
            key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }
}

/// <summary>Clipboard, Explorer and dialogs.</summary>
public sealed class WindowsShell : IShell
{
    public void CopyText(string text) => Clipboard.SetText(text);

    public void OpenFolder(string path)
    {
        Directory.CreateDirectory(path);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
    }

    public string? AskSaveCsvPath(string suggestedName)
    {
        var dialog = new SaveFileDialog
        {
            FileName = suggestedName,
            Filter = "CSV (*.csv)|*.csv",
            DefaultExt = ".csv",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        return dialog.ShowDialog(Application.Current.MainWindow) == true ? dialog.FileName : null;
    }

    public bool Confirm(string question) =>
        MessageBox.Show(Application.Current.MainWindow, question, "Polarion MCP Manager", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

    public void ShowInfo(string title, string message) =>
        MessageBox.Show(Application.Current.MainWindow, message, title, MessageBoxButton.OK, MessageBoxImage.Information);

    public void ShowError(string title, string message) =>
        MessageBox.Show(Application.Current.MainWindow, message, title, MessageBoxButton.OK, MessageBoxImage.Warning);

    public string? PickFolder(string title)
    {
        var dialog = new OpenFolderDialog { Title = title };
        return dialog.ShowDialog(Application.Current.MainWindow) == true ? dialog.FolderName : null;
    }
}

/// <summary>Posts pipe-host events to the WPF UI thread.</summary>
public sealed class WpfDispatcher(Dispatcher dispatcher) : IUiDispatcher
{
    public void Post(Action action)
    {
        if (dispatcher.CheckAccess())
        {
            action();
        }
        else
        {
            dispatcher.BeginInvoke(action);
        }
    }
}

/// <summary>Light or dark, as Windows' app mode says (HKCU …\Themes\Personalize\AppsUseLightTheme).</summary>
public static class Theme
{
    public static bool IsDark()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("AppsUseLightTheme") is int v && v == 0;
    }

    /// <summary>Swaps the colour dictionary (the first merged dictionary of the app).</summary>
    public static void Apply(Application app, bool dark)
    {
        var dictionaries = app.Resources.MergedDictionaries;
        dictionaries[0] = new ResourceDictionary { Source = new Uri($"pack://application:,,,/PolarionMcp.Manager;component/Themes/{(dark ? "Dark" : "Light")}.xaml") };
    }
}
