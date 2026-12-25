using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace BluetoothEditor.Helpers;

/// <summary>
/// Collapses an element only when every bound value is true. Used to hide the "use this adapter"
/// action on the radio that is already both preferred and healthy — a radio that is preferred but
/// faulted still needs the button, so a single-value converter would not do.
/// </summary>
public class AllTrueToCollapsedConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        var allTrue = values.Length > 0 && values.All(v => v is bool b && b);
        return allTrue ? Visibility.Collapsed : Visibility.Visible;
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
