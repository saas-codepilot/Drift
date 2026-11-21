using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MacAerialScreenSaver.Dynamic;

/// <summary>Palettes per picture. The service hands out the same byte array for as long as a track's artwork stays the same, so a picture is analysed once.</summary>
internal static class ArtworkThemes
{
    private sealed class Box
    {
        public ArtworkTheme? Theme;
    }

    private static readonly ConditionalWeakTable<byte[], Box> Cache = new();

    public static ArtworkTheme? For(byte[]? art)
    {
        if (art is null || art.Length == 0) return null;
        if (Cache.TryGetValue(art, out Box? known)) return known.Theme;
        ArtworkTheme? theme = null;
        try
        {
            theme = Compute(art);
        }
        catch (Exception ex) when (ex is NotSupportedException or FileFormatException or IOException or InvalidOperationException or ArgumentException or OverflowException)
        {
            // A picture that cannot be read simply has no theme; the saved gradient is used.
        }

        Cache.Add(art, new Box { Theme = theme });
        return theme;
    }

    internal static ArtworkTheme? Compute(byte[] art)
    {
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        bmp.DecodePixelWidth = ArtworkPalette.GridSize;
        bmp.StreamSource = new MemoryStream(art);
        bmp.EndInit();
        bmp.Freeze();
        var straight = new FormatConvertedBitmap(bmp, PixelFormats.Bgra32, null, 0); // Bgra32 = not premultiplied
        int w = straight.PixelWidth, h = straight.PixelHeight;
        var pixels = new byte[w * h * 4];
        straight.CopyPixels(pixels, w * 4, 0);
        return ArtworkPalette.Extract(pixels, w, h);
    }
}
