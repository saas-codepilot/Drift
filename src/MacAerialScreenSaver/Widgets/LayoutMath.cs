namespace MacAerialScreenSaver.Widgets;

internal enum ResizeHandle { TopLeft, TopRight, BottomLeft, BottomRight }

/// <summary>Result of snapping: the adjusted rectangle and the guide lines (screen fractions) that were hit, for drawing.</summary>
internal readonly record struct SnapResult(RectF Rect, IReadOnlyList<double> VerticalGuides, IReadOnlyList<double> HorizontalGuides);

/// <summary>Pure geometry for the Widget Studio: presets, snapping, resizing. All values are fractions of the screen.</summary>
internal static class LayoutMath
{
    public const double MinW = 0.04;
    public const double MinH = 0.03;
    public const double EdgeMargin = 0.03;

    public static readonly WidgetAnchor[] Presets =
    {
        WidgetAnchor.TopLeft, WidgetAnchor.TopCenter, WidgetAnchor.TopRight, WidgetAnchor.Center,
        WidgetAnchor.BottomLeft, WidgetAnchor.BottomCenter, WidgetAnchor.BottomRight,
    };

    public static string AnchorName(WidgetAnchor a) => a switch
    {
        WidgetAnchor.TopLeft => "Top-left",
        WidgetAnchor.TopCenter => "Top-centre",
        WidgetAnchor.TopRight => "Top-right",
        WidgetAnchor.Center => "Centre",
        WidgetAnchor.BottomLeft => "Bottom-left",
        WidgetAnchor.BottomCenter => "Bottom-centre",
        WidgetAnchor.BottomRight => "Bottom-right",
        _ => "Custom position",
    };

    /// <summary>Places a w-by-h rectangle at a preset position, keeping a margin from the edges.</summary>
    public static RectF PlaceAt(WidgetAnchor anchor, double w, double h)
    {
        w = Math.Clamp(w, MinW, 1.0);
        h = Math.Clamp(h, MinH, 1.0);
        double left = EdgeMargin;
        double right = 1.0 - EdgeMargin - w;
        double centerX = (1.0 - w) / 2;
        double top = EdgeMargin;
        double bottom = 1.0 - EdgeMargin - h;
        double centerY = (1.0 - h) / 2;
        return anchor switch
        {
            WidgetAnchor.TopLeft => Clamp(new RectF(left, top, w, h)),
            WidgetAnchor.TopCenter => Clamp(new RectF(centerX, top, w, h)),
            WidgetAnchor.TopRight => Clamp(new RectF(right, top, w, h)),
            WidgetAnchor.Center => Clamp(new RectF(centerX, centerY, w, h)),
            WidgetAnchor.BottomLeft => Clamp(new RectF(left, bottom, w, h)),
            WidgetAnchor.BottomCenter => Clamp(new RectF(centerX, bottom, w, h)),
            WidgetAnchor.BottomRight => Clamp(new RectF(right, bottom, w, h)),
            _ => Clamp(new RectF(left, top, w, h)),
        };
    }

    /// <summary>Keeps the rectangle fully on screen and no smaller than the minimum size.</summary>
    public static RectF Clamp(RectF r)
    {
        double w = Math.Clamp(r.W, MinW, 1.0);
        double h = Math.Clamp(r.H, MinH, 1.0);
        double x = Math.Clamp(r.X, 0.0, 1.0 - w);
        double y = Math.Clamp(r.Y, 0.0, 1.0 - h);
        return new RectF(x, y, w, h);
    }

    /// <summary>Moves a rectangle by a delta and snaps its edges and centre to the screen edges, the screen centre and the other widgets.</summary>
    public static SnapResult SnapMove(RectF moving, IEnumerable<RectF> others, double threshold)
    {
        var xs = new List<double> { 0.0, 0.5, 1.0, EdgeMargin, 1.0 - EdgeMargin };
        var ys = new List<double> { 0.0, 0.5, 1.0, EdgeMargin, 1.0 - EdgeMargin };
        foreach (RectF o in others)
        {
            xs.AddRange(new[] { o.X, o.CenterX, o.Right });
            ys.AddRange(new[] { o.Y, o.CenterY, o.Bottom });
        }

        (double dx, double? gx) = Best(new[] { moving.X, moving.CenterX, moving.Right }, xs, threshold);
        (double dy, double? gy) = Best(new[] { moving.Y, moving.CenterY, moving.Bottom }, ys, threshold);
        RectF snapped = Clamp(new RectF(moving.X + dx, moving.Y + dy, moving.W, moving.H));
        return new SnapResult(
            snapped,
            gx is null ? Array.Empty<double>() : new[] { gx.Value },
            gy is null ? Array.Empty<double>() : new[] { gy.Value });
    }

    /// <summary>Resizes by dragging a corner. The opposite corner stays where it is. The result stays on screen and above the minimum size.</summary>
    public static RectF Resize(RectF start, ResizeHandle handle, double dx, double dy)
    {
        double left = start.X, top = start.Y, right = start.Right, bottom = start.Bottom;
        switch (handle)
        {
            case ResizeHandle.TopLeft: left += dx; top += dy; break;
            case ResizeHandle.TopRight: right += dx; top += dy; break;
            case ResizeHandle.BottomLeft: left += dx; bottom += dy; break;
            default: right += dx; bottom += dy; break;
        }

        left = Math.Clamp(left, 0.0, 1.0);
        right = Math.Clamp(right, 0.0, 1.0);
        top = Math.Clamp(top, 0.0, 1.0);
        bottom = Math.Clamp(bottom, 0.0, 1.0);

        bool movesLeft = handle is ResizeHandle.TopLeft or ResizeHandle.BottomLeft;
        bool movesTop = handle is ResizeHandle.TopLeft or ResizeHandle.TopRight;
        if (right - left < MinW)
        {
            if (movesLeft) left = right - MinW; else right = left + MinW;
        }

        if (bottom - top < MinH)
        {
            if (movesTop) top = bottom - MinH; else bottom = top + MinH;
        }

        return Clamp(new RectF(left, top, right - left, bottom - top));
    }

    /// <summary>Returns the topmost widget under a point (higher z-order wins), or null.</summary>
    public static WidgetConfig? HitTest(IEnumerable<WidgetConfig> widgets, double x, double y) =>
        widgets.Where(w => w.Rect.Contains(x, y)).OrderByDescending(w => w.ZIndex).FirstOrDefault();

    /// <summary>Which corner handle (if any) is under the point. <paramref name="radius"/> is in screen fractions.</summary>
    public static ResizeHandle? HandleAt(RectF r, double x, double y, double radiusX, double radiusY)
    {
        bool Near(double cx, double cy) => Math.Abs(x - cx) <= radiusX && Math.Abs(y - cy) <= radiusY;
        if (Near(r.X, r.Y)) return ResizeHandle.TopLeft;
        if (Near(r.Right, r.Y)) return ResizeHandle.TopRight;
        if (Near(r.X, r.Bottom)) return ResizeHandle.BottomLeft;
        if (Near(r.Right, r.Bottom)) return ResizeHandle.BottomRight;
        return null;
    }

    private static (double Delta, double? Guide) Best(double[] edges, List<double> targets, double threshold)
    {
        double bestDelta = 0;
        double? guide = null;
        double bestAbs = threshold + 1e-12;
        foreach (double e in edges)
        {
            foreach (double t in targets)
            {
                double d = t - e;
                if (Math.Abs(d) < bestAbs)
                {
                    bestAbs = Math.Abs(d);
                    bestDelta = d;
                    guide = t;
                }
            }
        }

        return (bestDelta, guide);
    }
}
