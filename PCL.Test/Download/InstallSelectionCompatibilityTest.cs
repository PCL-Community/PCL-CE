using System.Text.Json.Nodes;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Install.Selection;

namespace PCL.Test.Download;

[TestClass]
public sealed class InstallSelectionCompatibilityTest
{
    private readonly ILoaderCompatibilityEvaluator _evaluator = new LoaderCompatibilityEvaluator();

    [TestMethod]
    public void GetMainLoaderConflict_DetectsMutuallyExclusiveMainLoaders()
    {
        var selection = new InstallLoaderSelection
        {
            FabricVersion = "0.16.10"
        };

        Assert.IsNull(_evaluator.GetMainLoaderConflict(InstallLoaderKind.Fabric, selection));
        Assert.AreEqual("Fabric", _evaluator.GetMainLoaderConflict(InstallLoaderKind.Forge, selection));
        Assert.AreEqual("Fabric", _evaluator.GetMainLoaderConflict(InstallLoaderKind.NeoForge, selection));
        Assert.IsNull(_evaluator.GetMainLoaderConflict(InstallLoaderKind.OptiFine, selection));
        Assert.IsNull(_evaluator.GetMainLoaderConflict(InstallLoaderKind.FabricApi, selection));
    }

    [TestMethod]
    public void IsOptiFineCompatibleWithForgeAndNeoForge_MatchesExactAndRevision()
    {
        var forge = new GameDownload.DlForgeVersionEntry("47.2.20", null, "1.20.1");
        var optiExact = new GameDownload.DlOptiFineListEntry(
            inherit: "1.20.1",
            requiredForgeVersion: "47.2.20");
        var optiAny = new GameDownload.DlOptiFineListEntry(
            inherit: "1.20.1",
            requiredForgeVersion: "");
        var optiIncompatible = new GameDownload.DlOptiFineListEntry(
            inherit: "1.20.1",
            requiredForgeVersion: null);

        Assert.IsTrue(_evaluator.IsOptiFineCompatibleWithForge(optiExact, forge));
        Assert.IsTrue(_evaluator.IsOptiFineCompatibleWithForge(optiAny, forge));
        Assert.IsFalse(_evaluator.IsOptiFineCompatibleWithForge(optiIncompatible, forge));

        var neoForge263 = new GameDownload.DlNeoForgeListEntry("26.3.0.119");
        var optiNeoMatch = new GameDownload.DlOptiFineListEntry(
            inherit: "26.3",
            requiredNeoForgeVersion: "119");
        var optiNeoMismatch = new GameDownload.DlOptiFineListEntry(
            inherit: "26.3",
            requiredNeoForgeVersion: "118");

        Assert.IsTrue(_evaluator.IsOptiFineCompatibleWithNeoForge(optiNeoMatch, neoForge263));
        Assert.IsFalse(_evaluator.IsOptiFineCompatibleWithNeoForge(optiNeoMismatch, neoForge263));
    }

    [TestMethod]
    public void EvaluateWarnings_FlagsMissingApisAndOptiFineModWarnings()
    {
        var fabricOpti = new InstallLoaderSelection
        {
            FabricVersion = "0.16.10",
            OptiFine = new GameDownload.DlOptiFineListEntry(displayName: "1.20.1 I6", inherit: "1.20.1")
        };
        var flagsModern = _evaluator.EvaluateWarnings("1.20.1", fabricOpti);
        Assert.IsTrue(flagsModern.FabricApi);
        Assert.IsTrue(flagsModern.OptiFabric);
        Assert.IsFalse(flagsModern.OptiFabricOld);
        Assert.IsTrue(flagsModern.ModOptiFine);

        var flagsOld = _evaluator.EvaluateWarnings("1.14.4", fabricOpti);
        Assert.IsTrue(flagsOld.OptiFabricOld);
        Assert.IsFalse(flagsOld.OptiFabric);
        Assert.IsFalse(flagsOld.ModOptiFine);

        var legacySelection = new InstallLoaderSelection
        {
            LegacyFabricVersion = "0.16.0",
            OptiFine = new GameDownload.DlOptiFineListEntry(displayName: "1.12.2 G5", inherit: "1.12.2")
        };
        var flagsLegacy = _evaluator.EvaluateWarnings("1.12.2", legacySelection);
        Assert.IsTrue(flagsLegacy.LegacyFabricApi);
        Assert.IsTrue(flagsLegacy.LegacyOptiFabric);
        Assert.IsFalse(flagsLegacy.ModOptiFine);
    }

    [TestMethod]
    public void SelectionClearMainOtherThan_ResetsDependentApisAndFlags()
    {
        var flags = new InstallLoaderAutoSelectFlags
        {
            FabricApiHandled = true,
            OptiFabricHandled = true,
            LegacyFabricApiHandled = true
        };
        var selection = new InstallLoaderSelection
        {
            FabricVersion = "0.16.10",
            FabricApi = CreateCompFile("fabric-api-1", "Fabric API"),
            OptiFabric = CreateCompFile("optifabric-1", "OptiFabric"),
            Forge = new GameDownload.DlForgeVersionEntry("47.2.20", null, "1.20.1"),
            OptiFine = new GameDownload.DlOptiFineListEntry(displayName: "1.20.1 I6", inherit: "1.20.1")
        };

        selection.ClearMainOtherThan(InstallLoaderKind.Forge, flags);

        Assert.IsNotNull(selection.Forge);
        Assert.IsNotNull(selection.OptiFine);
        Assert.IsNull(selection.FabricVersion);
        Assert.IsNull(selection.FabricApi);
        Assert.IsNull(selection.OptiFabric);
        Assert.IsFalse(flags.FabricApiHandled);
        Assert.IsFalse(flags.OptiFabricHandled);
    }

    private static Comp.CompFile CreateCompFile(string id, string displayName)
    {
        return new Comp.CompFile(
            new JsonObject
            {
                ["FromCurseForge"] = false,
                ["Id"] = id,
                ["DisplayName"] = displayName,
                ["Status"] = 1
            },
            Comp.CompType.Mod);
    }
}
