using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MacAerialScreenSaver.Widgets;

// Music: what Windows says is playing (title, artist, album, artwork, status, progress). Nothing is shown that Windows did not report.
internal sealed partial class WidgetVisual
{
    private static ImageSource? DecodeArt(byte[]? bytes)
    {
        if (bytes is null || bytes.Length == 0) return null;
        try
        {
            var bmp = new BitmapImage();
            using var ms = new MemoryStream(bytes);
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 480;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch (Exception ex) when (ex is NotSupportedException or IOException or InvalidOperationException or ArgumentException)
        {
            return null; // not an image WPF can read: the plain tile stays
        }
    }

    private FrameworkElement BuildMusic()
    {
        bool compact = Variant("compact"), minimal = Variant("minimal");
        double artSize = Unit * (compact ? 1.9 : 3.6);
        double barWidth = compact ? Unit * 3.8 : minimal ? Unit * 4 : artSize;

        TextBlock title = Line(compact ? 0.42 : minimal ? 0.6 : 0.5);
        TextBlock artist = Line(compact ? 0.3 : minimal ? 0.42 : 0.36, alpha: 0.85);
        TextBlock album = Line(0.26, alpha: 0.65);
        TextBlock status = Line(0.24, alpha: 0.75);
        TextBlock times = Line(0.22, alpha: 0.7);
        foreach (TextBlock t in new[] { title, artist, album })
        {
            t.TextTrimming = TextTrimming.CharacterEllipsis;
            t.MaxWidth = Math.Max(Unit * 3, compact ? Unit * 5 : minimal ? Unit * 8 : artSize * 1.4);
        }

        var tileBrush = (Brush)Ink("#FFFFFF", 0.1);
        var glyph = Symbol("♪", compact ? 0.9 : 1.6, Ink("#FFFFFF", 0.55));
        glyph.HorizontalAlignment = HorizontalAlignment.Center;
        glyph.VerticalAlignment = VerticalAlignment.Center;
        var artBox = new Border { Width = artSize, Height = artSize, CornerRadius = new CornerRadius(Unit * (compact ? 0.2 : 0.35)), Background = tileBrush, Child = glyph, ClipToBounds = true };
        var progress = Bar(barWidth, Math.Max(3, Unit * 0.1));

        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        info.Children.Add(title);
        if (Show("artist")) info.Children.Add(artist);
        if (Show("album") && !compact) info.Children.Add(album);
        if (Show("progress") && !minimal)
        {
            progress.Root.Margin = new Thickness(0, Unit * 0.18, 0, Unit * 0.04);
            progress.Root.HorizontalAlignment = HorizontalAlignment.Left;
            info.Children.Add(progress.Root);
            info.Children.Add(times);
        }

        if (Show("status")) info.Children.Add(status);

        FrameworkElement root;
        if (minimal)
        {
            root = info;
        }
        else if (compact)
        {
            info.Margin = new Thickness(Unit * 0.3, 0, 0, 0);
            root = Row(Show("art") ? artBox : new Border(), info);
        }
        else
        {
            var column = new StackPanel();
            if (Show("art"))
            {
                artBox.HorizontalAlignment = HorizontalAlignment.Left;
                artBox.Margin = new Thickness(0, 0, 0, Unit * 0.25);
                column.Children.Add(artBox);
            }

            info.Width = Math.Max(artSize, Unit * 3);
            column.Children.Add(info);
            root = column;
        }

        byte[]? lastArt = null;
        _update = now =>
        {
            MediaSnapshot s = MediaService.Get(DateTime.UtcNow);
            if (!s.HasSession)
            {
                title.Text = "Nothing playing";
                artist.Text = "Play music in any app";
                album.Text = "";
                status.Text = "";
                times.Text = "";
                SetBar(progress, 0);
                if (lastArt is not null || artBox.Background != tileBrush)
                {
                    lastArt = null;
                    artBox.Background = tileBrush;
                    artBox.Child = glyph;
                }

                return;
            }

            if (!ReferenceEquals(s.Art, lastArt))
            {
                lastArt = s.Art;
                ImageSource? img = DecodeArt(s.Art);
                artBox.Background = img is null ? tileBrush : new ImageBrush(img) { Stretch = Stretch.UniformToFill };
                artBox.Child = img is null ? glyph : null;
            }

            title.Text = s.HasTitle ? s.Title : "Unknown title";
            artist.Text = s.Artist.Length > 0 ? s.Artist : s.App;
            album.Text = s.Album;
            album.Visibility = s.Album.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            status.Text = MediaProgress.StatusText(s.Status) + (s.App.Length > 0 ? "  ·  " + s.App : "");
            SetBar(progress, MediaProgress.Fraction(s, DateTime.UtcNow));
            times.Text = s.HasDuration ? MediaProgress.Format(MediaProgress.Position(s, DateTime.UtcNow)) + " / " + MediaProgress.Format(s.Duration) : "";
        };
        return root;
    }
}
