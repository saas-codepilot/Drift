namespace MacAerialScreenSaver.Trial;

/// <summary>
/// How big the video is drawn compared with its own pixel size. This is the single most useful number for
/// "why is it blurry": a video drawn larger than its native size has to be stretched, which softens it.
/// </summary>
internal readonly record struct ScaleInfo(double Scale, int ShownWidth, int ShownHeight)
{
    public bool IsValid => Scale > 0;

    /// <summary>The video scaled to fit the area while keeping its shape (what the screen saver does).</summary>
    public static ScaleInfo Fit(int videoWidth, int videoHeight, double areaWidthPx, double areaHeightPx)
    {
        if (videoWidth <= 0 || videoHeight <= 0 || areaWidthPx <= 0 || areaHeightPx <= 0)
        {
            return default;
        }

        double scale = Math.Min(areaWidthPx / videoWidth, areaHeightPx / videoHeight);
        return new ScaleInfo(scale, (int)Math.Round(videoWidth * scale), (int)Math.Round(videoHeight * scale));
    }

    /// <summary>One video pixel per screen pixel: no scaling at all.</summary>
    public static ScaleInfo OneToOne(int videoWidth, int videoHeight)
    {
        if (videoWidth <= 0 || videoHeight <= 0)
        {
            return default;
        }

        return new ScaleInfo(1.0, videoWidth, videoHeight);
    }

    public string Describe()
    {
        if (!IsValid)
        {
            return "unknown (video size not known yet)";
        }

        string size = FormattableString.Invariant($"{ShownWidth}x{ShownHeight} px");

        if (Scale >= 1.02)
        {
            return FormattableString.Invariant($"{size}, {Scale:0.00}x UPSCALED (the picture is stretched, expect softness)");
        }

        if (Scale <= 0.98)
        {
            return FormattableString.Invariant($"{size}, {Scale:0.00}x downscaled (fine: the screen has fewer pixels than the video)");
        }

        return $"{size}, pixel-exact (1 video pixel per screen pixel)";
    }
}
