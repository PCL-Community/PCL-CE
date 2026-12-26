using Avalonia.Controls;
using PCL.UI.Controls;

namespace PCL.Views.Pages.Download;

/// <summary>加载器版本列表的展示策略接口。</summary>
internal interface ILoaderListPresenter
{
    void Populate(StackPanel contentHost, MyCard? flatVersionCard);
}
