using MacAerialScreenSaver;
using Xunit;

namespace MacAerialScreenSaver.Tests;

public class ThemeTests
{
    [Theory]
    [InlineData(null, "Dark")]
    [InlineData("", "Dark")]
    [InlineData("junk", "Dark")]
    [InlineData("Dark", "Dark")]
    [InlineData("light", "Light")]
    [InlineData(" Light ", "Light")]
    public void Normalize_DefaultsToDark(string? input, string expected) => Assert.Equal(expected, ThemeManager.Normalize(input));

    [Fact]
    public void Settings_DefaultThemeIsDark_AndDamagedValueIsRepaired()
    {
        Assert.Equal("Dark", new SaverSettings().Theme);
        var s = new SaverSettings { Theme = "purple" };
        s.Normalize();
        Assert.Equal("Dark", s.Theme);
        s.Theme = "LIGHT";
        s.Normalize();
        Assert.Equal("Light", s.Theme);
    }

    [Theory]
    [InlineData(300, 272, 16, 1)]
    [InlineData(559, 272, 16, 1)]
    [InlineData(560, 272, 16, 2)]
    [InlineData(900, 272, 16, 3)]
    [InlineData(1400, 272, 16, 4)]
    [InlineData(double.PositiveInfinity, 272, 16, 1)]
    public void Panel_ColumnCount_FitsWidth(double width, double min, double gap, int expected)
        => Assert.Equal(expected, UniformWrapPanel.ColumnsFor(width, min, gap));
}
