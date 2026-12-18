using System.Threading;
using System.Threading.Tasks;

namespace PCL.Core.Platform;

/// <summary>
/// macOS 外部更新器（如 Sparkle 2）扩展契约。 预留用于后续在 better-apiv3 补齐 Sparkle Appcast + EdDSA 后桥接
/// Sparkle.framework。
/// </summary>
public interface IMacOsExternalUpdater
{
    /// <summary>当前运行环境是否已加载并启用了外部更新器（例如内嵌 Sparkle.framework 的 DMG 构建）。</summary>
    bool IsAvailable { get; }

    /// <summary>触发交互式检查更新。</summary>
    Task<bool> CheckForUpdatesAsync(CancellationToken cancellationToken = default);
}