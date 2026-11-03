using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace MacAerialScreenSaver;

/// <summary>
/// Lays items out in rows of equal-width cells that fill the available width. Items in a row are all given the height of
/// the tallest one, so cards in a row always have equal height and their bottom edges line up.
/// </summary>
internal sealed class UniformWrapPanel : Panel
{
    public static readonly DependencyProperty MinItemWidthProperty =
        DependencyProperty.Register(nameof(MinItemWidth), typeof(double), typeof(UniformWrapPanel),
            new FrameworkPropertyMetadata(270.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty GapProperty =
        DependencyProperty.Register(nameof(Gap), typeof(double), typeof(UniformWrapPanel),
            new FrameworkPropertyMetadata(16.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    /// <summary>The width every cell currently has. Cards bind their thumbnail height to this, so no second layout pass is needed.</summary>
    public static readonly DependencyProperty ItemWidthProperty =
        DependencyProperty.Register(nameof(ItemWidth), typeof(double), typeof(UniformWrapPanel), new FrameworkPropertyMetadata(270.0));

    public double ItemWidth { get => (double)GetValue(ItemWidthProperty); private set => SetValue(ItemWidthProperty, value); }

    public double MinItemWidth { get => (double)GetValue(MinItemWidthProperty); set => SetValue(MinItemWidthProperty, value); }

    public double Gap { get => (double)GetValue(GapProperty); set => SetValue(GapProperty, value); }

    internal static int ColumnsFor(double available, double minItemWidth, double gap)
    {
        if (double.IsInfinity(available) || double.IsNaN(available) || available <= 0)
        {
            return 1;
        }

        return Math.Max(1, (int)Math.Floor((available + gap) / (Math.Max(1, minItemWidth) + gap)));
    }

    private double _itemWidth = 270;
    private int _columns = 1;

    protected override Size MeasureOverride(Size availableSize)
    {
        double width = double.IsInfinity(availableSize.Width) ? MinItemWidth : availableSize.Width;
        _columns = ColumnsFor(width, MinItemWidth, Gap);
        _itemWidth = Math.Max(1, Math.Floor((width - Gap * (_columns - 1)) / _columns));
        ItemWidth = _itemWidth;

        double total = 0;
        double rowHeight = 0;
        int index = 0;
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(new Size(_itemWidth, double.PositiveInfinity));
            rowHeight = Math.Max(rowHeight, child.DesiredSize.Height);
            index++;
            if (index % _columns == 0)
            {
                total += rowHeight + Gap;
                rowHeight = 0;
            }
        }

        if (index % _columns != 0)
        {
            total += rowHeight + Gap;
        }

        return new Size(width, Math.Max(0, total - (index > 0 ? Gap : 0)));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double y = 0;
        var row = new List<UIElement>();
        foreach (UIElement child in InternalChildren)
        {
            row.Add(child);
            if (row.Count == _columns)
            {
                y += ArrangeRow(row, y) + Gap;
                row.Clear();
            }
        }

        if (row.Count > 0)
        {
            ArrangeRow(row, y);
        }

        return finalSize;
    }

    private double ArrangeRow(List<UIElement> row, double y)
    {
        double height = row.Max(c => c.DesiredSize.Height);
        for (int i = 0; i < row.Count; i++)
        {
            row[i].Arrange(new Rect(i * (_itemWidth + Gap), y, _itemWidth, height));
        }

        return height;
    }
}

/// <summary>Multiplies a number by the converter parameter (used to keep thumbnails 16:9 at any card width).</summary>
internal sealed class RatioConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        double ratio = double.TryParse(parameter as string, NumberStyles.Float, CultureInfo.InvariantCulture, out double r) ? r : 1;
        return value is double d && !double.IsNaN(d) ? Math.Max(0, d * ratio) : 0.0;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
