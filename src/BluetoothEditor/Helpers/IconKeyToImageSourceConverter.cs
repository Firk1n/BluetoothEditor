using System.Globalization;
using System.Windows.Data;
using System.Windows.Media.Imaging;

namespace BluetoothEditor.Helpers;

public class IconKeyToImageSourceConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string key) return null;

        var path = DeviceIconHelper.ResolveCustomIconPath(key);
        if (path == null) return null;

        try
        {
            return LoadBitmap(path, decodeWidth: 40); // 2x the display size for crispness
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Loads and freezes a bitmap without keeping a file handle open on the source.</summary>
    public static BitmapImage LoadBitmap(string path, int decodeWidth)
    {
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.UriSource = new Uri(path, UriKind.Absolute);
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.DecodePixelWidth = decodeWidth;
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotImplementedException();
}
