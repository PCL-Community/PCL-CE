using Avalonia;
using Avalonia.Controls;
using PCL.Install.Selection;

namespace PCL.UI.Controls.Minecraft;

public class MinecraftInstallWarningsView : UserControl
{
    private readonly StackPanel _panel = new();
    private MyHint? _fabricApi;
    private MyHint? _legacyFabricApi;
    private MyHint? _legacyOptiFabric;
    private MyHint? _modOptiFine;
    private MyHint? _optiFabric;
    private MyHint? _optiFabricOld;

    public MinecraftInstallWarningsView()
    {
        Content = _panel;
    }

    internal void SetWarnings(InstallLoaderWarningState flags)
    {
        var index = 0;
        var legacyMargin = new Thickness(0d, 10d, 0d, 0d);
        var margin = new Thickness(0d, 1d, 0d, 7d);
        Update(
            ref _legacyOptiFabric,
            flags.LegacyOptiFabric,
            "Download.Install.Warning.LegacyOptiFabric",
            MyHint.Themes.Yellow,
            legacyMargin);
        Update(
            ref _legacyFabricApi,
            flags.LegacyFabricApi,
            "Download.Install.Warning.LegacyFabricApi",
            MyHint.Themes.Red,
            legacyMargin);
        Update(
            ref _fabricApi,
            flags.FabricApi,
            "Download.Install.Warning.FabricApi",
            MyHint.Themes.Red,
            margin);
        Update(
            ref _optiFabric,
            flags.OptiFabric,
            "Download.Install.Warning.OptiFabric",
            MyHint.Themes.Red,
            margin);
        Update(
            ref _optiFabricOld,
            flags.OptiFabricOld,
            "Download.Install.Warning.OptiFabricOld",
            MyHint.Themes.Blue,
            margin);
        Update(
            ref _modOptiFine,
            flags.ModOptiFine,
            "Download.Install.Warning.ModOptiFine",
            MyHint.Themes.Blue,
            margin);
        return;

        void Update(
            ref MyHint? hint,
            bool visible,
            string key,
            MyHint.Themes theme,
            Thickness hintMargin)
        {
            if (hint is null)
            {
                if (!visible) return;
                hint = new MyHint
                {
                    Theme = theme,
                    Margin = hintMargin
                };
                hint.SetLocalizedValue(MyHint.TextProperty, key);
                _panel.Children.Insert(index, hint);
            }

            hint.IsVisible = visible;
            index++;
        }
    }
}