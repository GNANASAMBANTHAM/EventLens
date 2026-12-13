using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using EventLens.Core.Models;

namespace EventLens.App.Helpers;

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        bool flag = value is bool b && b;
        if (Invert)
        {
            flag = !flag;
        }
        return flag ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        bool visible = value is Visibility v && v == Visibility.Visible;
        return Invert ? !visible : visible;
    }
}

public sealed class NullOrEmptyToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        bool hasContent = value switch
        {
            string s => !string.IsNullOrWhiteSpace(s),
            int count => count > 0,
            _ => value is not null
        };

        if (Invert)
        {
            hasContent = !hasContent;
        }

        return hasContent ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class SeverityBrushConverter : IValueConverter
{
    public string Role { get; set; } = "Bar"; // Bar | Bg | Fg

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not EventSeverity severity)
        {
            severity = EventSeverity.Information;
        }

        string key = (severity, Role) switch
        {
            (EventSeverity.Critical, "Fg") => "SevCritFgBrush",
            (EventSeverity.Critical, "Bg") => "SevCritBgBrush",
            (EventSeverity.Critical, _) => "SevCritBarBrush",

            (EventSeverity.Error, "Fg") => "SevErrFgBrush",
            (EventSeverity.Error, "Bg") => "SevErrBgBrush",
            (EventSeverity.Error, _) => "SevErrBarBrush",

            (EventSeverity.Warning, "Fg") => "SevWarnFgBrush",
            (EventSeverity.Warning, "Bg") => "SevWarnBgBrush",
            (EventSeverity.Warning, _) => "SevWarnBarBrush",

            (EventSeverity.Verbose, "Fg") => "SevVerbFgBrush",
            (EventSeverity.Verbose, "Bg") => "SevVerbBgBrush",
            (EventSeverity.Verbose, _) => "SevVerbBarBrush",

            (EventSeverity.AuditSuccess, "Fg") => "SevAuditOkFgBrush",
            (EventSeverity.AuditSuccess, "Bg") => "SevAuditOkBgBrush",
            (EventSeverity.AuditSuccess, _) => "SevAuditOkBarBrush",

            (EventSeverity.AuditFailure, "Fg") => "SevAuditFailFgBrush",
            (EventSeverity.AuditFailure, "Bg") => "SevAuditFailBgBrush",
            (EventSeverity.AuditFailure, _) => "SevAuditFailBarBrush",

            (_, "Fg") => "SevInfoFgBrush",
            (_, "Bg") => "SevInfoBgBrush",
            _ => "SevInfoBarBrush"
        };

        return Application.Current?.TryFindResource(key) as Brush ?? Brushes.SteelBlue;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class ChannelIconConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value switch
        {
            ChannelNodeKind.Category => "▸",
            ChannelNodeKind.File => "📄",
            _ => "▤"
        };
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;
}
