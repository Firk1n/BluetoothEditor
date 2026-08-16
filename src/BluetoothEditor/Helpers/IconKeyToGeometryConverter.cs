using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace BluetoothEditor.Helpers;

public class IconKeyToGeometryConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is string key)
        {
            // Custom icons (file paths) have no geometry — return null so the Path collapses
            if (DeviceIconHelper.IsCustomIcon(key))
                return null;

            if (System.Windows.Application.Current.Resources[key] is Geometry geometry)
                return geometry;
        }
        return System.Windows.Application.Current.Resources["Icon.SpeakerHifi"] as Geometry;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotImplementedException();
}
