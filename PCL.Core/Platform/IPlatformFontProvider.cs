using System.Collections.Generic;
using PCL.Core.App.Localization;

namespace PCL.Core.Platform;

public interface IPlatformFontProvider
{
    string? BannerFontName => null;

    IReadOnlyList<string> MonospaceFamilies { get; }

    /// <summary>按优先级返回当前平台的系统字体候选，调用方负责过滤未安装的字体。</summary>
    IReadOnlyList<string> GetFallbackFamilies(LocalizationFontProfile profile);
}