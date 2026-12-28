using Avalonia.Controls;

namespace PCL.UI.Controls.Minecraft;

public class MinecraftInstallLoaderCardsView : UserControl
{
    public MinecraftInstallLoaderCardsView()
    {
        Content = Host;
    }

    internal StackPanel Host { get; } = new();
}