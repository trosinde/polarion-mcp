using System.Globalization;
using System.Windows;
using System.Windows.Data;
using PolarionMcp.Core.Audit;
using PolarionMcp.Core.Connections;
using PolarionMcp.Manager.Core.Services;

namespace PolarionMcp.Manager;

/// <summary>true / non-null / non-empty / non-zero → Visible; ConverterParameter "invert" flips it.</summary>
public sealed class VisibleConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var visible = value switch
        {
            null => false,
            bool b => b,
            string s => s.Length > 0,
            int i => i > 0,
            System.Collections.ICollection c => c.Count > 0,
            _ => true,
        };
        if (parameter as string == "invert")
        {
            visible = !visible;
        }

        return visible ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>A state as the pill colour name: Green, Yellow, Red or Grey.</summary>
public sealed class PillColorConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        ExpiryLevel l => l.ToString(),
        AuditOutcome.Ok => "Green",
        AuditOutcome.Error => "Red",
        AuditOutcome.Denied or AuditOutcome.Blocked => "Yellow",
        McpClientState.Active => "Green",
        McpClientState.SetUp => "Green",
        bool b => b ? "Green" : "Red",
        string s when s == "yes" => "Green",
        string s when s == "no" => "Red",
        string s when s.StartsWith("Allowed", StringComparison.Ordinal) => "Green",
        string s when s.StartsWith("Ask", StringComparison.Ordinal) => "Yellow",
        string s when s.StartsWith("Blocked", StringComparison.Ordinal) => "Red",
        _ => "Grey",
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Fades inherited permission rows.</summary>
public sealed class InheritedOpacityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is true ? 0.55 : 1.0;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Compares an enum value with the parameter (navigation radio buttons, wizard steps).</summary>
public sealed class EqualsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var equal = string.Equals(value?.ToString(), parameter?.ToString(), StringComparison.Ordinal);
        return targetType == typeof(Visibility) ? (equal ? Visibility.Visible : Visibility.Collapsed) : equal;
    }

    // The parameter is usually an enum value ({x:Static}); a string names the value.
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => value is true && targetType.IsEnum
        ? parameter switch
        {
            Enum e when e.GetType() == targetType => e,
            string s => Enum.Parse(targetType, s),
            _ => Binding.DoNothing,
        }
        : Binding.DoNothing;
}

/// <summary>Lines as one text.</summary>
public sealed class LinesConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is IEnumerable<string> lines ? string.Join(Environment.NewLine, lines) : "";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
