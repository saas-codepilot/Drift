using System.Reflection;
using MacAerialScreenSaver.Library;
using Xunit;

namespace MacAerialScreenSaver.Tests.Library;

/// <summary>
/// The built-in catalogue is data that decides what people download, so it is checked like code: every entry has real,
/// verified metadata, an allowed licence, a real thumbnail and a trustworthy source. Values come from the snapshot CI
/// writes from the live Wikimedia API (never typed by hand).
/// </summary>
public class CatalogValidationTests
{
    private static readonly string[] AllowedCategories =
    {
        "Cityscapes", "Earth from Space", "Mountains", "Oceans & Coastlines", "Islands", "Deserts",
        "Forests & Nature", "Underwater", "Landscapes", "Other Aerial Views",
    };

    private static Catalog Cat() => CatalogLoader.Load();

    private static ResolvedSnapshot Snap() => ResolvedSnapshot.LoadEmbedded()!;

    [Fact]
    public void EveryEntry_HasIdTitleCategoryDescriptionAndSource()
    {
        Catalog c = Cat();
        Assert.True(c.Items.Count >= 30, "the curated catalogue should have at least 30 reviewed videos");
        Assert.Equal(c.Items.Count, c.Items.Select(i => i.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(c.Items.Count, c.Items.Select(i => i.SourceKey.ToLowerInvariant()).Distinct().Count());
        foreach (CatalogItem i in c.Items)
        {
            Assert.False(string.IsNullOrWhiteSpace(i.Title), i.Id);
            Assert.Contains(i.Category, AllowedCategories);
            Assert.False(string.IsNullOrWhiteSpace(i.Description), i.Id + " has no description");
            Assert.StartsWith("File:", i.SourceKey);
            Assert.NotNull(c.FindSource(i.SourceId));
            Assert.InRange(i.StartTrimSeconds, 0, 30);
            Assert.InRange(i.EndTrimSeconds, 0, 30);
        }
    }

    [Fact]
    public void EveryEntry_IsCoveredByTheSnapshot_WithRealVerifiedValues()
    {
        ResolvedSnapshot snap = Snap();
        foreach (CatalogItem i in Cat().Items.Where(x => x.SourceId == "commons"))
        {
            Assert.True(snap.Items.TryGetValue(i.Id, out ResolvedVideo? v), "no snapshot entry for " + i.Id);
            Assert.StartsWith("https://upload.wikimedia.org/", v!.DownloadUrl);
            Assert.StartsWith("https://commons.wikimedia.org/wiki/File:", v.PageUrl);
            Assert.True(v.SizeBytes > 1_000_000, i.Id + " size");
            Assert.True(v.DurationSeconds >= 15, i.Id + " duration");
            Assert.Equal(40, v.Sha1.Length);
            Assert.True(v.LicenseAllowed, $"{i.Id}: licence '{v.LicenseName}' is not on the allowed list");
            Assert.False(string.IsNullOrWhiteSpace(v.Author), i.Id + " has no author for attribution");
            Assert.True(Math.Max(v.Width, v.Height) >= 1900, $"{i.Id} is only {v.Width}x{v.Height}");
            Assert.True(v.Width > v.Height, i.Id + " is not landscape");
            Assert.Contains(v.QualityLabel, new[] { "1080p", "4K" });
            Assert.True(v.DurationSeconds - i.EndTrimSeconds - i.StartTrimSeconds >= 12, i.Id + ": too little footage is left after trimming");
        }
    }

    [Fact]
    public void PreviewStreams_WhenListed_AreSmallRealTranscodesOnTheVideoServer()
    {
        int withPreview = 0;
        foreach (CatalogItem i in Cat().Items)
        {
            ResolvedVideo v = Snap().Items[i.Id];
            if (v.HasPreview)
            {
                withPreview++;
                Assert.StartsWith("https://upload.wikimedia.org/", v.PreviewUrl);
                Assert.True(v.PreviewHeight is >= 240 and <= 720, i.Id + " preview size");
                Assert.True(v.PreviewSizeBytes > 10_000 && v.PreviewSizeBytes < v.SizeBytes, i.Id + " preview must be smaller than the original");
            }
        }

        Assert.True(withPreview >= Cat().Items.Count / 2, "most videos should have a streamable preview");
    }

    [Fact]
    public void EveryEntry_HasARealEmbeddedThumbnail_OfTheRightShape()
    {
        Assembly asm = typeof(Catalog).Assembly;
        foreach (CatalogItem i in Cat().Items)
        {
            ResolvedVideo v = Snap().Items[i.Id];
            Assert.True(v.ThumbSeconds > 0, i.Id + ": CI did not record a thumbnail frame");
            using Stream? s = asm.GetManifestResourceStream($"thumbs/{i.Id}.jpg");
            Assert.NotNull(s);
            byte[] data = new byte[s!.Length];
            s.ReadExactly(data);
            Assert.True(data.Length > 4000, i.Id + " thumbnail is empty");
            Assert.Equal(0xFF, data[0]);
            Assert.Equal(0xD8, data[1]);
            (int w, int h) = JpegSize(data);
            Assert.True(w >= 480, $"{i.Id} thumbnail is only {w}px wide");
            double ratio = (double)w / h;
            Assert.InRange(ratio, 1.3, 2.6);
        }
    }

    [Fact]
    public void NoThumbnailBelongsToAVideoThatIsNotInTheCatalogue()
    {
        var ids = Cat().Items.Select(i => i.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (string name in typeof(Catalog).Assembly.GetManifestResourceNames().Where(n => n.StartsWith("thumbs/")))
        {
            Assert.Contains(Path.GetFileNameWithoutExtension(name), ids);
        }
    }

    /// <summary>Reads width and height from the first start-of-frame marker of a JPEG.</summary>
    internal static (int Width, int Height) JpegSize(byte[] d)
    {
        int p = 2;
        while (p + 9 < d.Length)
        {
            if (d[p] != 0xFF)
            {
                p++;
                continue;
            }

            byte m = d[p + 1];
            if (m is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC)
            {
                return ((d[p + 7] << 8) | d[p + 8], (d[p + 5] << 8) | d[p + 6]);
            }

            p += 2 + ((d[p + 2] << 8) | d[p + 3]);
        }

        return (0, 1);
    }
}
