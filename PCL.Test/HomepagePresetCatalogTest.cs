using System.IO;
using System.Text;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.App;
using PCL.Views.Pages.Homepage;

namespace PCL.Test;

[TestClass]
public class HomepagePresetCatalogTest
{
    private const string News = /* language=JSON */
        """{"id":"news","nameKey":"News","kind":"newsFeed"}""";

    private const string Tips = /* language=JSON */
        """{"id":"tips","nameKey":"Tips","kind":"trivia"}""";

    private static HomepagePresetCatalog Load(params string[] presets)
    {
        var json = /* language=JSON */
            $$"""
              {"defaultId":"tips","presets":[{{string.Join(",", presets)}}]}
              """;
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        return HomepagePresetCatalog.Load(stream);
    }

    [TestMethod]
    public void SelectionSurvivesReorderingButDoesNotRedirectWhenRemoved()
    {
        var first = Load(News, Tips);
        var reordered = Load(Tips, News);
        Assert.AreEqual("news", first.Presets[0].Id);
        Assert.AreEqual("tips", reordered.Presets[0].Id);
        Assert.AreEqual(HomepagePresetKind.NewsFeed, reordered.Find("news")?.Kind);
        Assert.AreEqual(first.Find("news"), reordered.Find("news"));
        Assert.AreEqual("tips", first.Find("")?.Id);
        Assert.IsNull(Load(Tips).Find("news"));
    }

    [TestMethod]
    public void CatalogRejectsAmbiguousOrMissingDefault()
    {
        Assert.ThrowsExactly<InvalidDataException>(() => Load(Tips, Tips));
        Assert.ThrowsExactly<InvalidDataException>(() => Load(News));
    }

    [TestMethod]
    public void UnknownKindCannotFallThroughToRemote()
    {
        Assert.ThrowsExactly<JsonException>(() => Load(
            Tips,
            /* language=JSON */
            """{"id":"new","nameKey":"New","kind":"other","url":"https://example.org"}"""));
    }

    [TestMethod]
    [DataRow("""{"id":"new","nameKey":"New","kind":"newsFeed","kind":"trivia"}""")]
    [DataRow("""{"id":"new","nameKey":"New","kind":"newsFeed","extra":false}""")]
    [DataRow("""{"id":"new","nameKey":"New","kind":2}""")]
    [DataRow("""{"id":"new","nameKey":null,"kind":"newsFeed"}""")]
    [DataRow("""{"id":"new","kind":"trivia","url":null}""")]
    public void CatalogRejectsMalformedPreset(string preset)
    {
        Assert.ThrowsExactly<JsonException>(() => Load(Tips, preset));
    }

    [TestMethod]
    [DataRow("file:///tmp/page.axaml")]
    [DataRow("https://user@example.org/page")]
    [DataRow(null)]
    public void RemoteRequiresHttpsAddressWithoutCredentials(string? url)
    {
        var remote = JsonSerializer.Serialize(
            new
            {
                id = "new",
                nameKey = "New",
                kind = "remote",
                url
            });
        Assert.ThrowsExactly<InvalidDataException>(() => Load(Tips, remote));
    }

    [TestMethod]
    [DataRow(0, "trivia")]
    [DataRow(1, "echo-cave")]
    [DataRow(2, "minecraft-news")]
    [DataRow(14, "pcl-announcement")]
    [DataRow(15, "minecraft-official-feed")]
    public void LegacySelectionsKeepTheirOriginalMeaning(int index, string id)
    {
        Assert.AreEqual(id, HomepagePresetMigration.FromLegacy(index));
        Assert.AreEqual(index, HomepagePresetMigration.ToLegacy(id));
    }

    [TestMethod]
    [DataRow(-1, "unknown:-1")]
    [DataRow(99, "unknown:99")]
    public void UnknownLegacySelectionsPreserveOriginalIndex(int index, string expectedId)
    {
        var id = HomepagePresetMigration.FromLegacy(index);
        Assert.AreEqual(expectedId, id);
        Assert.IsNull(HomepagePresetMigration.ToLegacy(id));
    }

    [TestMethod]
    public void NewPresetsHaveNoLegacyIndex()
    {
        Assert.IsNull(HomepagePresetMigration.ToLegacy("future-preset"));
    }
}