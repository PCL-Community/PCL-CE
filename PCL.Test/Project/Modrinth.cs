using System.Text.Json.Nodes;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace PCL.Test.Project;

[TestClass]
public class Modrinth
{
    [TestMethod]
    [DataRow("id")]
    [DataRow("project_id")]
    public void ProjectDetailsAndSearchResultsResolveTheSameProject(string idField)
    {
        var response = JsonNode.Parse(
            """
            {
                "project_type": "mod",
                "slug": "example-mod",
                "title": "Example",
                "loaders": ["fabric"],
                "categories": ["fabric", "forge"]
            }
            """)!.AsObject();
        response[idField] = "test1234";

        var project = new Comp.CompProject(response);

        Assert.IsFalse(project.FromCurseForge);
        Assert.AreEqual("test1234", project.Id);
        Assert.AreEqual("example-mod", project.Slug);
        Assert.AreEqual("https://modrinth.com/mod/example-mod", project.Website);
        Assert.AreSequenceEqual(
            [
                Comp.CompLoaderType.Fabric,
                Comp.CompLoaderType.Forge
            ],
            project.ModLoaders,
            SequenceOrder.InAnyOrder);
    }
}