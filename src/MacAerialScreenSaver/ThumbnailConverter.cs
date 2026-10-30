using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows.Data;
using System.Windows.Media.Imaging;

namespace MacAerialScreenSaver;

/// <summary>
/// Turns a catalogue id into its thumbnail. The pictures are real frames cut by the CI snapshot job from the real video file
/// (see tools/snapshot) and embedded in the program as thumbs/&lt;id&gt;.jpg. If there is no picture for an id the result is null and the card
/// says "Thumbnail not available"; no stand-in picture is ever shown.
/// </summary>
public sealed class ThumbnailConverter : IValueConverter
{
    private static readonly ConcurrentDictionary<string, BitmapImage?> Cache = new(StringComparer.OrdinalIgnoreCase);

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string id && id.Length > 0 ? Load(id) : null;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();

    public static BitmapImage? Load(string id) => Cache.GetOrAdd(id, Read);

    private static BitmapImage? Read(string id)
    {
        try
        {
            using Stream? s = Assembly.GetExecutingAssembly().GetManifestResourceStream("thumbs/" + id + ".jpg");
            if (s is null)
            {
                return null;
            }

            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad; // Reads everything now, so the stream can be closed.
            bmp.DecodePixelWidth = 560;
            bmp.StreamSource = s;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or InvalidOperationException)
        {
            AppLog.Error("Could not read the thumbnail of " + id, ex);
            return null;
        }
    }
}
