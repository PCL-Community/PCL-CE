using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace PCL.Core.Test;

/// <summary>需要真实外网的集成测试默认跳过，只有显式设置 PCL_TEST_NETWORK=1 时才执行。</summary>
internal static class IntegrationTestGate
{
    private const string NetworkEnvironmentVariable = "PCL_TEST_NETWORK";

    internal static bool NetworkEnabled
        => Environment.GetEnvironmentVariable(NetworkEnvironmentVariable) == "1";

    /// <exception cref="AssertInconclusiveException">未打开外网集成测试开关</exception>
    internal static void RequireNetwork(string reason)
    {
        if (!NetworkEnabled)
            Assert.Inconclusive($"{reason}；设置 {NetworkEnvironmentVariable}=1 运行该集成测试");
    }
}
