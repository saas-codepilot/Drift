using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace MacAerialScreenSaver.Tests;

/// <summary>
/// Regression for a real crash: the Playback tab used {DynamicResource Hairline} (a Style) as a BorderBrush, which throws only when a row is drawn.
/// These checks read the XAML and code and make sure a resource used as a colour is a brush, not a style, and that it exists.
/// </summary>
public sealed class ResourceUsageTests
{
    private static string AppFolder()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "src", "MacAerialScreenSaver", "Themes"))) dir = Path.GetDirectoryName(dir);
        Assert.NotNull(dir);
        return Path.Combine(dir!, "src", "MacAerialScreenSaver");
    }

    private static readonly Regex Key = new("x:Key=\"(\\w+)\"", RegexOptions.Compiled);
    private static readonly Regex StyleKey = new("<Style\\s+x:Key=\"(\\w+)\"", RegexOptions.Compiled);
    private static readonly Regex BrushKey = new("<(?:SolidColorBrush|LinearGradientBrush|RadialGradientBrush|ImageBrush|DrawingBrush)\\s+x:Key=\"(\\w+)\"", RegexOptions.Compiled);
    private static readonly Regex XamlColourUse = new("\\b(Foreground|Background|BorderBrush|Fill|Stroke|Color)=\"\\{(?:DynamicResource|StaticResource)\\s+(\\w+)\\}\"", RegexOptions.Compiled);
    private static readonly Regex CodeColourUse = new("SetResourceReference\\(\\s*[\\w.]+\\.(\\w*(?:Brush|Foreground|Background|Fill|Stroke)\\w*)Property\\s*,\\s*(?:[^\"]*\\?\\s*)?\"(\\w+)\"(?:\\s*:\\s*(?:[^\"]*\\?\\s*)?\"(\\w+)\")?", RegexOptions.Compiled);

    private static IEnumerable<string> Files(string pattern) => Directory.EnumerateFiles(AppFolder(), pattern, SearchOption.AllDirectories)
        .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar));

    [Fact]
    public void TheCheckFindsTheResourcesItNeeds()
    {
        string themes = File.ReadAllText(Path.Combine(AppFolder(), "Themes", "Dark.xaml"));
        Assert.Contains("Line", BrushKey.Matches(themes).Select(m => m.Groups[1].Value));
        string styles = File.ReadAllText(Path.Combine(AppFolder(), "Themes", "Styles.xaml"));
        Assert.Contains("Hairline", StyleKey.Matches(styles).Select(m => m.Groups[1].Value));
    }

    [Fact]
    public void NoXamlUsesAStyleWhereABrushIsNeeded_AndEveryNamedBrushExists()
    {
        var styles = new HashSet<string>(Files("*.xaml").SelectMany(f => StyleKey.Matches(File.ReadAllText(f)).Select(m => m.Groups[1].Value)));
        var known = new HashSet<string>(Files("*.xaml").SelectMany(f => Key.Matches(File.ReadAllText(f)).Select(m => m.Groups[1].Value)));
        var problems = new List<string>();
        foreach (string file in Files("*.xaml"))
        {
            foreach (Match m in XamlColourUse.Matches(File.ReadAllText(file)))
            {
                string key = m.Groups[2].Value;
                if (styles.Contains(key)) problems.Add($"{Path.GetFileName(file)}: {m.Groups[1].Value} uses the style '{key}' as a colour");
                else if (!known.Contains(key)) problems.Add($"{Path.GetFileName(file)}: {m.Groups[1].Value} uses '{key}', which does not exist");
            }
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void NoCodeUsesAStyleOrAMissingResourceAsABrush()
    {
        var styles = new HashSet<string>(Files("*.xaml").SelectMany(f => StyleKey.Matches(File.ReadAllText(f)).Select(m => m.Groups[1].Value)));
        var brushes = new HashSet<string>(Files("*.xaml").SelectMany(f => BrushKey.Matches(File.ReadAllText(f)).Select(m => m.Groups[1].Value)));
        var problems = new List<string>();
        foreach (string file in Files("*.cs"))
        {
            foreach (Match m in CodeColourUse.Matches(File.ReadAllText(file)))
            {
                foreach (string key in new[] { m.Groups[2].Value, m.Groups[3].Value }.Where(k => k.Length > 0))
                {
                    if (styles.Contains(key)) problems.Add($"{Path.GetFileName(file)}: {m.Groups[1].Value} uses the style '{key}'");
                    else if (!brushes.Contains(key)) problems.Add($"{Path.GetFileName(file)}: {m.Groups[1].Value} uses '{key}', which is not a brush resource");
                }
            }
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void EveryResourceKeyUsedInXaml_Exists()
    {
        var known = new HashSet<string>(Files("*.xaml").SelectMany(f => Key.Matches(File.ReadAllText(f)).Select(m => m.Groups[1].Value)));
        var use = new Regex("\\{(?:StaticResource|DynamicResource)\\s+(\\w+)\\}", RegexOptions.Compiled);
        var problems = new List<string>();
        foreach (string file in Files("*.xaml"))
        {
            foreach (Match m in use.Matches(File.ReadAllText(file)))
            {
                if (!known.Contains(m.Groups[1].Value)) problems.Add($"{Path.GetFileName(file)} uses the resource '{m.Groups[1].Value}', which does not exist");
            }
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void TheStudioAndPlaybackStyles_Exist()
    {
        string styles = File.ReadAllText(Path.Combine(AppFolder(), "Themes", "Styles.xaml"));
        foreach (string key in new[] { "ChipRadio", "ChipCheck", "ValuePill", "CardTitle", "GlassPanel", "PrimaryButton" })
            Assert.Contains($"x:Key=\"{key}\"", styles);
    }
}
