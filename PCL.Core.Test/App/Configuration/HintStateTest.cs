using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.App;

namespace PCL.Core.Test.App.Configuration;

/// <summary>“重置提示状态”整组重置 <c>States.Hint</c>，因此所有可关闭提示都必须登记在该组内。</summary>
[TestClass]
public partial class HintStateTest
{
    [TestMethod]
    public void EveryHintSetupKeyShouldBeResettable()
    {
        var resettable = typeof(States)
            .GetNestedType("HintStatesGroup", BindingFlags.Public | BindingFlags.NonPublic)!
            .GetProperties()
            .SelectMany(property => CustomAttributeData.GetCustomAttributes(property))
            .Where(attribute => attribute.AttributeType.Name == "ConfigItemAttribute`1")
            .Select(attribute => (string)attribute.ConstructorArguments[0].Value!)
            .ToHashSet();

        var missing = Directory
            .EnumerateFiles(GetRoot(), "*.axaml", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .SelectMany(file => RelativeSetupRegex().Matches(File.ReadAllText(file))
                .Select(match => match.Groups[1].Value))
            .Distinct()
            .Where(key => !resettable.Contains(key))
            .ToList();

        Assert.IsEmpty(missing, $"以下提示不在 Hint 组中，无法被重置：{string.Join(", ", missing)}");
    }

    private static string GetRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !Directory.Exists(Path.Combine(directory.FullName, "PCL.Core")))
            directory = directory.Parent;
        Assert.IsNotNull(directory, "无法定位仓库根目录");
        return directory!.FullName;
    }

    [GeneratedRegex("RelativeSetup=\"([^\"]+)\"")]
    private static partial Regex RelativeSetupRegex();
}
