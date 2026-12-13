using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace FilmCreator.App.Views;

/// <summary>값이 있으면 보이고 null이면 숨긴다. Invert=true면 반대(null일 때만 보임 — 빈 자리 안내문구용).</summary>
public sealed class NullToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        bool hasValue = value is not null;
        return hasValue ^ Invert ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
