using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.App;
using PCL.Core.Minecraft.IdentityModel.OAuth;
using PCL.Core.Minecraft.Java;
using PCL.Core.Minecraft.Java.Parser;
using PCL.Core.Minecraft.Launch;
using PCL.Core.Platform;
using PCL.Core.UI;
using PCL.Core.UI.Profile;
using PCL.Core.Utils;
using PCL.Platform;

namespace PCL.Core.Test.Minecraft.Launch;

[TestClass]
[DoNotParallelize]
public sealed class LaunchPreferenceTest
{
    [TestInitialize]
    public void Initialize()
    {
        var services = new ServiceCollection();
        services.AddPlatformServices(PlatformKind.Linux);
        services.AddSingleton<IAuthorizationPrompt, BrowserAuthorizationPromptService>();
        ApplicationRuntime.Initialize(
            new ApplicationServices
            {
                Platform = PlatformModuleFactory.Create(PlatformKind.Linux),
                Ui = UiModuleFactory.Create(PlatformKind.Linux),
                Services = services.BuildServiceProvider()
            });
    }

    [TestCleanup]
    public void Cleanup()
    {
        ApplicationRuntime.Shutdown();
        ApplicationRuntime.ResetForTests();
    }

    [TestMethod]
    public void DeviceCodeLoginDoesNotCompeteWithBrowserPrompt()
    {
        var device = ProfileUi.CreateMicrosoftLoginRequest(MicrosoftLoginMethod.DeviceCode);
        Assert.IsNotNull(device.DeviceCodeHandler);
        Assert.IsNull(device.AuthorizationPrompt);

        var browser = ProfileUi.CreateMicrosoftLoginRequest(MicrosoftLoginMethod.AuthorizationCode);
        Assert.IsNotNull(browser.AuthorizationPrompt);
        Assert.IsNull(browser.DeviceCodeHandler);
    }

    [TestMethod]
    [DataRow(false, 21)]
    [DataRow(true, 17)]
    public async Task GlobalJavaPreferenceRespectsRangeEnforcement(bool enforce, int expectedMajor)
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            string CreateJava(string version)
            {
                var folder = root.CreateSubdirectory(version);
                var path = Path.Combine(folder.FullName, "java");
                File.WriteAllBytes(path, [1]);
                return path;
            }

            var manager = new JavaManager(new TestParser());
            Assert.IsNotNull(manager.AddOrGet(CreateJava("17")));
            var settings = new DefaultLaunchSettings
            {
                SelectedJava = CreateJava("21")
            };
            var requirement = new JavaRequirement(
                new Version(17, 0),
                new Version(17, 99));
            var selected = await new JavaSelector(manager).SelectAsync(
                null,
                requirement,
                settings,
                enforce,
                TestContext.CancellationToken);
            Assert.AreEqual(expectedMajor, selected?.Installation.MajorVersion);
        }
        finally
        {
            root.Delete(true);
        }
    }

    [TestMethod]
    public void AppliesGpuPreferenceEvenWhenDisabled()
    {
        foreach (
            var enabled in new[]
            {
                true,
                false
            })
        {
            var service = new FakeGpuPreferenceService();
            GameLauncher.ApplyGpuPreference("java.exe", enabled, service);
            Assert.AreEqual("java.exe", service.LastPath);
            Assert.AreEqual(enabled, service.LastPreference);
        }
    }

    private sealed class FakeGpuPreferenceService : IGpuPreferenceService
    {
        public bool IsSupported => true;
        public string? LastPath { get; private set; }
        public bool? LastPreference { get; private set; }

        public void Set(string javaExecutablePath, bool preferHighPerformance)
        {
            LastPath = javaExecutablePath;
            LastPreference = preferHighPerformance;
        }
    }

    private sealed class TestParser : IJavaParser
    {
        public Result<JavaInstallation, Exception> Parse(string javaExePath)
        {
            var folder = Path.GetDirectoryName(javaExePath)!;
            return Result<JavaInstallation, Exception>.Ok(
                new JavaInstallation(
                    folder,
                    new Version(int.Parse(Path.GetFileName(folder)), 0),
                    JavaBrandType.Unknown,
                    MachineType.AMD64,
                    Environment.Is64BitOperatingSystem,
                    false));
        }
    }

    public TestContext TestContext { get; set; }
}