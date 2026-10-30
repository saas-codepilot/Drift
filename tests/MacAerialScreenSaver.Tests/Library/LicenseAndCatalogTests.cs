using System.IO;
using MacAerialScreenSaver.Library;
using Xunit;

namespace MacAerialScreenSaver.Tests.Library;

public sealed class LicenseAndCatalogTests
{
    [Theory]
    [InlineData("Public domain", true)]
    [InlineData("CC0", true)]
    [InlineData("CC BY 4.0", true)]
    [InlineData("CC BY 3.0", true)]
    [InlineData("CC BY-SA 4.0", true)]
    [InlineData("CC BY-NC 4.0", false)]
    [InlineData("CC BY-NC-SA 3.0", false)]
    [InlineData("CC BY-ND 2.0", false)]
    [InlineData("Fair use", false)]
    [InlineData("All rights reserved", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData("Some unknown licence", false)]
    public void LicensePolicy_AllowsOnlyOpenLicences(string? name, bool expected)
    {
        Assert.Equal(expected, LicensePolicy.IsAllowed(name));
    }

    [Fact]
    public void Parse_DropsIncompleteAndDuplicateItems()
    {
        Catalog c = Catalog.Parse("""
            {"sources":[{"id":"a","kind":"commons"},{"id":""}],
             "items":[
              {"id":"x","title":"X","category":"Space","sourceId":"a","sourceKey":"k"},
              {"id":"X","title":"dup","category":"Space","sourceId":"a","sourceKey":"k2"},
              {"id":"","title":"no id","sourceId":"a","sourceKey":"k"},
              {"id":"y","title":"","sourceId":"a","sourceKey":"k"}]}
            """);
        Assert.Single(c.Sources);
        Assert.Single(c.Items);
        Assert.Equal("X", c.Items[0].Title);
    }

    [Fact]
    public void Merge_KeepsBuiltInEntriesOnIdClash()
    {
        Catalog a = Catalog.Parse("""{"sources":[{"id":"s","kind":"commons"}],"items":[{"id":"x","title":"Built-in","sourceId":"s","sourceKey":"k"}]}""");
        Catalog b = Catalog.Parse("""{"sources":[{"id":"s2","kind":"direct"}],"items":[{"id":"x","title":"User","sourceId":"s2","sourceKey":"k"},{"id":"z","title":"New","sourceId":"s2","sourceKey":"k"}]}""");
        Catalog m = a.Merge(b);
        Assert.Equal(2, m.Items.Count);
        Assert.Equal("Built-in", m.FindItem("x")!.Title);
        Assert.NotNull(m.FindSource("s2"));
    }

    [Fact]
    public void Parse_InvalidJson_Throws()
    {
        Assert.Throws<System.Text.Json.JsonException>(() => Catalog.Parse("{ not json"));
    }

    private static Catalog BuiltIn()
    {
        string dir = Environment.GetEnvironmentVariable("MAS_REPO_ROOT") ?? AppContext.BaseDirectory;
        // Walk up to the repository root so the test reads the real shipped file.
        while (dir is not null && !File.Exists(Path.Combine(dir, "MacAerialScreenSaver.sln")))
        {
            dir = Path.GetDirectoryName(dir)!;
        }

        return Catalog.Parse(File.ReadAllText(Path.Combine(dir!, "src", "MacAerialScreenSaver", "Library", "catalog.json")));
    }

    [Fact]
    public void CatalogLoader_FindsTheCatalogEmbeddedInTheProgram()
    {
        Catalog c = CatalogLoader.Load();
        Assert.True(c.Items.Count >= 10, "the embedded catalog.json is missing or empty");
        Assert.NotNull(c.FindSource("commons"));
    }

    [Fact]
    public void ShippedCatalog_IsConsistent()
    {
        Catalog c = BuiltIn();
        Assert.True(c.Items.Count >= 10);
        foreach (CatalogItem i in c.Items)
        {
            Assert.NotNull(c.FindSource(i.SourceId));
            Assert.Equal(i.Id, LibraryStore.SafeFileStem(i.Id));
        }

        Assert.Equal(c.Items.Count, c.Items.Select(i => i.Id.ToLowerInvariant()).Distinct().Count());
    }

    [Fact]
    public void ShippedCatalog_CoversTheRequestedCategories()
    {
        IReadOnlyList<string> cats = BuiltIn().Categories;
        foreach (string wanted in new[] { "Cityscapes", "Earth from Space", "Mountains", "Oceans & Coastlines", "Islands", "Forests & Nature", "Underwater", "Landscapes" })
        {
            Assert.Contains(wanted, cats);
        }
    }

    [Fact]
    public void ShippedCatalog_ContainsNoAppleHosts()
    {
        Catalog c = BuiltIn();
        foreach (SourceInfo s in c.Sources)
        {
            Assert.DoesNotContain("apple.com", s.Url.ToLowerInvariant());
        }

        foreach (CatalogItem i in c.Items)
        {
            Assert.DoesNotContain("apple.com", i.SourceKey.ToLowerInvariant());
        }
    }
}
