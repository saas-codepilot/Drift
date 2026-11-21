using MacAerialScreenSaver.Dynamic;
using Xunit;

namespace MacAerialScreenSaver.Tests;

public sealed class PunjabiUrduFixTests
{
    [Theory]
    [InlineData("ਇਹ ਰਾਤ ਬਹੁਤ ਲੰਮੀ ਹੈ", "یہ رات بہت لمی ہے")]
    [InlineData("ਉਹ ਮੇਰੇ ਨਾਲ ਹੈ", "وہ میرے نال ہے")]
    public void PunjabiLines_AreWrittenInUrduLetters(string gurmukhi, string expected) =>
        Assert.Equal(expected, Transliterator.ConvertLine(gurmukhi, TextScript.Gurmukhi, LyricsScript.Urdu));

    [Fact]
    public void ANasalBeforeMa_IsNotWrittenTwice() =>
        Assert.DoesNotContain("نم", Transliterator.ConvertLine("ਲੰਮੀ", TextScript.Gurmukhi, LyricsScript.Urdu));
}

public sealed class ThemeStaysWithTheArtworkTests
{
    [Fact]
    public void TealAndOrange_GiveTealToOrange_NotAnInventedGreen()
    {
        var px = new byte[64 * 64 * 4];
        for (int y = 0; y < 64; y++)
        {
            for (int x = 0; x < 64; x++)
            {
                bool warm = x + y > 80;
                int i = (y * 64 + x) * 4;
                px[i] = (byte)(warm ? 0x3A : 0x7E);
                px[i + 1] = (byte)(warm ? 0x83 : 0x6E);
                px[i + 2] = (byte)(warm ? 0xE8 : 0x0E);
                px[i + 3] = 255;
            }
        }

        ArtworkTheme t = ArtworkPalette.Extract(px, 64, 64)!;
        double hs = ArtworkPalette.Hsl((t.Start.R, t.Start.G, t.Start.B)).H;
        double he = ArtworkPalette.Hsl((t.End.R, t.End.G, t.End.B)).H;
        Assert.InRange(hs, 170, 205); // teal
        Assert.True(he < 50 || he > 340, "end hue " + he); // orange family
    }
}
