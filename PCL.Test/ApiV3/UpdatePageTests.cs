using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.Platform;
using PCL.Core.Updates;

namespace PCL.Test.ApiV3;

[TestClass]
public sealed class UpdatePageTests
{
    [TestMethod]
    public void DescriptionRetainsLongParagraphsAndLineBreaks()
    {
        var text = $"第一段\n\n第二段\n第三行\n第四行\n第五行{new string('文', 255)}";
        Assert.AreEqual(text, UpdateReleaseInfo.GetDescription(text));
        Assert.AreEqual(
            text,
            UpdateReleaseInfo.GetDescription(
                $"<summary>{text}</summary>\n\n## 更新日志\n- 修复问题"));
    }

    [TestMethod]
    public void DescriptionExcludesDetailedChangelog()
    {
        const string text = "这次改进了启动速度。\n\n在低配置电脑上效果更明显。";
        Assert.AreEqual(
            string.Empty,
            UpdateReleaseInfo.GetDescription(
                $"### 更新内容\n\n{text}\n\n## 详情\n- 新功能"));
        Assert.AreEqual(string.Empty, UpdateReleaseInfo.GetDescription($"{text}\n\n1. 更新内容"));
        Assert.AreEqual(string.Empty, UpdateReleaseInfo.GetDescription("## Changes\n- One\n- Two"));
    }

    [TestMethod]
    public void NightlyDescriptionOmitsOnlyTheGeneratedCommitLine()
    {
        const string commit = "0123456789abcdef0123456789abcdef01234567";
        Assert.AreEqual(string.Empty, UpdateReleaseInfo.GetDescription($"Commit {commit}", commit));
        const string text = $"Commit {commit} changed how the launcher starts.";
        Assert.AreEqual(text, UpdateReleaseInfo.GetDescription(text, commit));
    }

    [TestMethod]
    public void ChangelogTargetsTheSelectedReleaseOrNightlyCommit()
    {
        const string repository = "https://github.com/PCL-Community/PCL-CE";
        const string commit = "0123456789abcdef0123456789abcdef01234567";
        Assert.AreEqual(
            $"{repository}/releases/tag/v2.15.1",
            PageSetupUpdateViewModel.GetChangelogUrl("2.15.1", null, true));
        Assert.AreEqual(
            $"{repository}/releases/tag/v2.15.1-beta.2",
            PageSetupUpdateViewModel.GetChangelogUrl("v2.15.1-beta.2", commit, true));
        Assert.AreEqual(
            $"{repository}/commits/{commit}",
            PageSetupUpdateViewModel.GetChangelogUrl("2.15.1-nightly.0123456789ab", commit, false));
        Assert.AreEqual(
            $"{repository}/commits/{commit}",
            PageSetupUpdateViewModel.GetChangelogUrl("2.15.1", commit, false));
        Assert.IsNull(PageSetupUpdateViewModel.GetChangelogUrl("2.15.1", null, false));
    }

    [TestMethod]
    public void TitleAndReleaseNotesStayOnTheTargetUntilUpdateCompletes()
    {
        var release = new UpdateReleaseInfo(
            "deployment",
            1,
            "release",
            "stable",
            "2.15.2",
            525,
            "app",
            "tar-gz",
            "",
            1,
            [],
            [],
            "Description",
            DateTimeOffset.UtcNow,
            "direct");
        foreach (
            var stage in new[]
            {
                UpdateStage.UpdateAvailable,
                UpdateStage.PackageManagerUpdateAvailable,
                UpdateStage.Downloading,
                UpdateStage.Verifying,
                UpdateStage.ReadyToInstall,
                UpdateStage.ManualInstall,
                UpdateStage.ReadOnlyLocation,
                UpdateStage.Failed,
                UpdateStage.InvalidStaging,
                UpdateStage.InstallFailed
            })
            Assert.AreSame(
                release,
                PageSetupUpdateViewModel.SelectRelease(
                    new UpdateSnapshot(stage, Release: release)));

        var target = new UpdateTarget("linux", "x64", "rpm", UpdateInstallMode.PackageManagerOnly);
        var missingPackage = new UpdateSnapshot(
            UpdateStage.Unsupported,
            target,
            UnavailableRelease: release);
        Assert.AreSame(release, PageSetupUpdateViewModel.SelectRelease(missingPackage));
        Assert.IsFalse(PageSetupUpdateViewModel.HasCommand(missingPackage));
        Assert.IsNull(
            PageSetupUpdateViewModel.SelectRelease(
                missingPackage with
                {
                    UnavailableRelease = null
                }));

        var current = new UpdateSnapshot(UpdateStage.UpToDate, Release: release);
        Assert.IsNull(PageSetupUpdateViewModel.SelectRelease(current));
        Assert.AreSame(
            release,
            PageSetupUpdateViewModel.SelectRelease(
                current with
                {
                    RepositoryStatus = new SystemRepositoryStatus(
                        RepositoryAction.Install,
                        MayDowngrade: true)
                }));
    }

    [TestMethod]
    public void RepositoryCommandsAreOnlyOfferedForFreshActionableResults()
    {
        var status = new SystemRepositoryStatus(RepositoryAction.Install, Command: "install");
        var update = new UpdateSnapshot(
            UpdateStage.PackageManagerUpdateAvailable,
            RepositoryStatus: status);
        Assert.IsTrue(PageSetupUpdateViewModel.HasCommand(update));
        Assert.IsFalse(
            PageSetupUpdateViewModel.HasCommand(
                update with
                {
                    IsStale = true
                }));
        var expiring = new UpdateReleaseInfo(
            "deployment",
            1,
            "release",
            "stable",
            "2.15.2",
            525,
            "app",
            "tar-gz",
            "",
            1,
            [],
            [],
            "",
            DateTimeOffset.UtcNow,
            "direct",
            ExpiresAt: DateTimeOffset.UtcNow.AddMinutes(1));
        Assert.IsTrue(
            PageSetupUpdateViewModel.HasCommand(
                update with
                {
                    Release = expiring
                }));
        Assert.IsFalse(
            PageSetupUpdateViewModel.HasCommand(
                update with
                {
                    Release = expiring with
                    {
                        ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-1)
                    }
                }));
        Assert.IsFalse(
            PageSetupUpdateViewModel.HasCommand(
                update with
                {
                    Stage = UpdateStage.Checking
                }));
        Assert.IsFalse(
            PageSetupUpdateViewModel.HasCommand(
                update with
                {
                    RepositoryStatus = status with
                    {
                        Action = RepositoryAction.ManagedExternally
                    }
                }));
    }
}