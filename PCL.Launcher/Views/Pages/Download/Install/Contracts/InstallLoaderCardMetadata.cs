using Avalonia;
using PCL.Install.Selection;

namespace PCL.Views.Pages.Download;

/// <summary>安装页加载器卡片的声明式视觉与布局元数据。</summary>
internal sealed record InstallLoaderCardMetadata(
    InstallLoaderKind Kind,
    int DisplayOrder,
    string TitleKey,
    string LogoRelativePath,
    double LogoHeight,
    Thickness LogoMargin,
    Thickness BodyMargin,
    bool AppendBottomSpacer);
