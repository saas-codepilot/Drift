using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MacAerialScreenSaver.Dynamic;
using Xunit;

namespace MacAerialScreenSaver.Tests;

/// <summary>Renders pictures of the Island with an artwork theme and with lyrics shown in each script, so the look (and the right-to-left Urdu layout) can be reviewed in CI.</summary>
public sealed class LyricsPreviewTests
{
    // Invented sample lines (not from any song).
    private const string Hindi = "मेरा दिल तेरे पास है\nतू मेरे साथ रहना\nयह रात बहुत लम्बी है\nकहीं दूर चलते हैं";
    private const string Punjabi = "ਮੇਰਾ ਦਿਲ ਤੇਰੇ ਕੋਲ ਹੈ\nਤੂੰ ਮੇਰੇ ਨਾਲ ਰਹਿਣਾ\nਇਹ ਰਾਤ ਬਹੁਤ ਲੰਮੀ ਹੈ";

    private static byte[] FakeArtwork()
    {
        var bmp = new WriteableBitmap(96, 96, 96, 96, PixelFormats.Bgra32, null);
        var px = new byte[96 * 96 * 4];
        for (int y = 0; y < 96; y++)
        {
            for (int x = 0; x < 96; x++)
            {
                bool warm = x + y > 120;
                int i = (y * 96 + x) * 4;
                px[i] = (byte)(warm ? 0x3A : 0x7E); // B
                px[i + 1] = (byte)(warm ? 0x83 : 0x6E); // G
                px[i + 2] = (byte)(warm ? 0xE8 : 0x0E); // R
                px[i + 3] = 255;
            }
        }

        bmp.WritePixels(new Int32Rect(0, 0, 96, 96), px, 96 * 4, 0);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }

    private static void Render(string name, bool expanded, byte[]? art, LyricsScript script, string plain, string synced)
    {
        var s = new IslandSettings { ShowLyrics = true, AutoArtworkTheme = art is not null };
        s.ApplyPreset(IslandPresets.Find("classic"));
        var v = new IslandView(s, (_, _) => Task.CompletedTask, _ => { }) { Expanded = expanded };
        MediaSessionInfo t = DynamicFixtures.Session("Spotify.exe", "Midnight Drive") with { Art = art };
        v.Update(new[] { t }, t, DateTime.UtcNow, false);
        v.Restyle(); // apply the artwork colours at once (they normally fade in over 0.6 s)
        if (expanded && v.Lyrics is { } lyrics)
        {
            lyrics.Script = script;
            string key = LyricsService.KeyFor(t);
            var state = new LyricsState(LyricsStatus.Found, key, LrcParser.Parse(synced), plain, "", "LRCLIB", 98);
            lyrics.Show(state, key, TimeSpan.FromSeconds(31));
        }

        var wrapper = new System.Windows.Controls.Grid { Background = new SolidColorBrush(Color.FromRgb(0x1B, 0x1D, 0x24)) };
        wrapper.Children.Add(new System.Windows.Controls.Border { Padding = new Thickness(24), Child = v });
        wrapper.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        wrapper.Arrange(new Rect(new Point(0, 0), wrapper.DesiredSize));
        wrapper.UpdateLayout();
        int w = (int)Math.Ceiling(wrapper.ActualWidth), h = (int)Math.Ceiling(wrapper.ActualHeight);
        var bitmap = new RenderTargetBitmap(w * 2, h * 2, 192, 192, PixelFormats.Pbgra32);
        bitmap.Render(wrapper);
        var encoder = new PngEncoderHelper(bitmap);
        string dir = Path.Combine(AppContext.BaseDirectory, "island-previews");
        Directory.CreateDirectory(dir);
        string file = Path.Combine(dir, name + ".png");
        encoder.Save(file);
        Assert.True(new FileInfo(file).Length > 2000, file + " looks blank");
    }

    private sealed class PngEncoderHelper
    {
        private readonly BitmapSource _src;

        public PngEncoderHelper(BitmapSource src) => _src = src;

        public void Save(string file)
        {
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(_src));
            using FileStream fs = File.Create(file);
            enc.Save(fs);
        }
    }

    [Fact]
    public void RendersThemedAndScriptPreviews()
    {
        DynamicFixtures.Sta(() =>
        {
            byte[] art = FakeArtwork();
            string synced = "[00:20.00] मेरा दिल तेरे पास है\n[00:30.00] तू मेरे साथ रहना\n[00:40.00] यह रात बहुत लम्बी है";
            Render("z-themed-compact", false, art, LyricsScript.Original, "", "");
            Render("z-themed-original", true, art, LyricsScript.Original, Hindi, synced);
            Render("z-themed-urdu-synced", true, art, LyricsScript.Urdu, Hindi, synced);
            Render("z-urdu-plain", true, null, LyricsScript.Urdu, Hindi, "");
            Render("z-roman-plain", true, null, LyricsScript.Roman, Hindi, "");
            Render("z-punjabi-urdu", true, null, LyricsScript.Urdu, Punjabi, "");
        });
    }
}
