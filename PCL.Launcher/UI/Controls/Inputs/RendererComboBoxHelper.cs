using Avalonia.Controls;
using PCL.Core.Platform;

namespace PCL.UI.Controls;

/// <summary>按平台能力生成渲染器下拉项，并在显示值与配置值之间转换。</summary>
internal static class RendererComboBoxHelper
{
    public static void Populate(MyComboBox combo, bool includeFollowGlobal)
    {
        ArgumentNullException.ThrowIfNull(combo);

        var capabilities = ApplicationRuntime.Current.Platform.Capabilities;
        combo.Items.Clear();
        if (includeFollowGlobal)
            AddItem(combo, 0, "Instance.Setup.FollowGlobal");
        foreach (var renderer in capabilities.SupportedRenderers)
            AddItem(
                combo,
                includeFollowGlobal ? (int)renderer + 1 : (int)renderer,
                GetLabelKey(renderer));
    }

    public static int GetValue(MyComboBox combo)
    {
        return combo.SelectedItem is MyComboBoxItem { Tag: int value } ? value : 0;
    }

    public static void SelectValue(MyComboBox combo, int value, bool includeFollowGlobal)
    {
        var target = Normalize(value, includeFollowGlobal);
        foreach (var item in combo.Items.OfType<MyComboBoxItem>())
            if (item.Tag is int itemValue && itemValue == target)
            {
                combo.SelectedItem = item;
                return;
            }

        combo.SelectedIndex = combo.ItemCount > 0 ? 0 : -1;
    }

    private static int Normalize(int value, bool includeFollowGlobal)
    {
        return (value, includeFollowGlobal) switch
        {
            (0, true)
                => 0,
            (_, true)
                => (int)GameRendererLaunch.Normalize(
                    value - 1,
                    ApplicationRuntime.Current.Platform.Capabilities.SupportedRenderers)
                + 1,
            _
                => (int)GameRendererLaunch.Normalize(
                    value,
                    ApplicationRuntime.Current.Platform.Capabilities.SupportedRenderers)
        };
    }

    private static void AddItem(MyComboBox combo, int value, string labelKey)
    {
        var item = new MyComboBoxItem
        {
            Tag = value
        };
        item.SetLocalizedValue(ContentControl.ContentProperty, labelKey);
        combo.Items.Add(item);
    }

    private static string GetLabelKey(GameRenderer renderer)
    {
        return renderer switch
        {
            GameRenderer.Default => "Setup.Launch.Advanced.Renderer.GameDefault",
            GameRenderer.Llvmpipe => "Setup.Launch.Advanced.Renderer.Software",
            GameRenderer.D3D12 => "Setup.Launch.Advanced.Renderer.DirectX12",
            GameRenderer.Zink => "Setup.Launch.Advanced.Renderer.Vulkan",
            _ => throw new ArgumentOutOfRangeException(nameof(renderer), renderer, null)
        };
    }
}