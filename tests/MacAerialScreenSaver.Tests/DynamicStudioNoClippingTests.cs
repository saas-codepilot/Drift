using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MacAerialScreenSaver.Dynamic;
using Xunit;

namespace MacAerialScreenSaver.Tests;

/// <summary>Nothing in Dynamic Studio may run past the right edge of its panel (text, buttons and boxes must wrap or shrink, never be cut off).</summary>
[Collection("IslandStore")]
public class DynamicStudioNoClippingTests
{
    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        int n = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < n; i++)
        {
            DependencyObject c = VisualTreeHelper.GetChild(root, i);
            yield return c;
            foreach (DependencyObject d in Descendants(c)) yield return d;
        }
    }

    [Theory]
    [InlineData(1100)]
    [InlineData(1366)]
    [InlineData(1600)]
    [InlineData(1920)]
    public void NoControlRunsPastTheRightEdgeOfItsPanel(int width)
    {
        string dir = Path.Combine(Path.GetTempPath(), "mas-layout-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        IslandStore.FolderOverride = dir;
        try
        {
            DynamicFixtures.Sta(() =>
            {
                var studio = new DynamicStudioView();
                studio.Measure(new Size(width, 900));
                studio.Arrange(new Rect(0, 0, width, 900));
                studio.UpdateLayout();
                var offenders = new List<string>();
                foreach (ContentControl panel in studio.Children.OfType<ContentControl>())
                {
                    if (panel.ActualWidth <= 0) continue;
                    foreach (FrameworkElement e in Descendants(panel).OfType<FrameworkElement>())
                    {
                        if (e.ActualWidth <= 0 || e.Visibility != Visibility.Visible) continue;
                        Rect r = e.TransformToAncestor(panel).TransformBounds(new Rect(0, 0, e.ActualWidth, e.ActualHeight));
                        if (r.Right > panel.ActualWidth + 0.5) offenders.Add($"{e.GetType().Name} right={r.Right:0} panel={panel.ActualWidth:0} {(e as TextBlock)?.Text ?? (e as ContentControl)?.Content?.ToString()}");
                    }
                }

                Assert.True(offenders.Count == 0, "Cut off at " + width + " px:\n" + string.Join("\n", offenders.Take(15)));
            });
        }
        finally
        {
            IslandStore.FolderOverride = null;
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }
}
