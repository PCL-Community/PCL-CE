using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using PCL.Core.Minecraft.Profile.Models;
using PCL.UI.Controls;

namespace PCL.Views.Pages.Launch;

/// <summary>
/// 登录档案列表：选择已有档案、删除或复制 UUID，并通过“新建档案”选择验证方式。 档案集合与业务命令由
/// <see cref="PageLoginProfileViewModel" /> 负责，页面只构建列表项。
/// </summary>
public partial class PageLoginProfile : LoginPageBase
{
    private readonly StackPanel _panProfiles;

    public PageLoginProfile()
    {
        InitializeComponent();
        DataContext = ViewModel;
        _panProfiles = this.FindControl<StackPanel>("PanProfiles")!;

        ViewModel.ProfilesUpdated += RebuildList;
        ViewModel.RefreshRequested += RequestRefresh;
        ViewModel.LoginTypeRequested += RequestLoginType;
    }

    public PageLoginProfileViewModel ViewModel { get; } = new();

    public override void Reload()
    {
        _ = ViewModel.ReloadAsync();
    }

    private void RebuildList()
    {
        _panProfiles.Children.Clear();
        foreach (var item in ViewModel.Profiles)
            _panProfiles.Children.Add(CreateProfileItem(item));
    }

    private async Task LoadAvatarAsync(MyListItem listItem, McProfile profile)
    {
        var fallbackAddress = LaunchLoginHelper.GetOfflineSkinAddress(profile.Uuid);
        if (string.IsNullOrEmpty(listItem.Logo))
        {
            try
            {
                // 先显示离线头像，避免在线皮肤请求较慢时列表一直停在默认图标。
                await ApplyAvatarAsync(listItem, fallbackAddress);
            }
            catch (Exception ex)
            {
                LauncherCommon.Log(ex, $"[Profile] 加载头像失败：{profile.UserName}");
            }
        }

        if (profile.ProfileType == ProfileType.Offline)
            return;

        try
        {
            var address = await LaunchLoginHelper.GetOnlineSkinAddressAsync(profile);
            await ApplyAvatarAsync(listItem, address);
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(ex, $"[Profile] 获取在线皮肤失败：{profile.UserName}");
        }
    }

    private static async Task ApplyAvatarAsync(MyListItem listItem, string address)
    {
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            var path = LaunchLoginHelper.GetSkinHeadCachePath(address);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var isAsset = address.StartsWith("avares://");
            if (!File.Exists(path) || (!isAsset && File.GetLastWriteTimeUtc(path) < File.GetLastWriteTimeUtc(address)))
            {
                LaunchLoginHelper.PublishFileAtomically(
                    path,
                    temp =>
                    {
                        using var stream = isAsset ? AssetLoader.Open(new Uri(address)) : File.OpenRead(address);
                        using var skin = new Bitmap(stream);
                        using var head = PageToolsTestViewModel.CreateHeadBitmap(skin, 64);
                        head.Save(temp, PngBitmapEncoderOptions.Default);
                    });
            }

            listItem.SvgIcon = string.Empty;
            listItem.Logo = path;
        });
    }

    private Control CreateProfileItem(ProfileItem item)
    {
        var profile = item.Profile;
        var listItem = new MyListItem
        {
            Title = item.Username,
            Type = MyListItem.CheckType.Clickable,
            Tag = profile,
            Margin = new Thickness(8, 2, 10, 2),
            Logo = item.Logo,
            SvgIcon = item.SvgIcon
        };
        LocalizedText.TryBind(listItem, "Info", () => item.Info);

        var buttons = new List<MyIconButton>();

        if (profile.ProfileType == ProfileType.Offline)
            AddButton(
                "lucide/pencil",
                "Launch.Account.Profile.ChangeUuid",
                () => ViewModel.EditUuidCommand.Execute(item));
        else
            AddButton(
                "lucide/copy",
                "Launch.Account.Profile.CopyUuid",
                () => ViewModel.CopyUuidCommand.Execute(item));

        AddButton(
            "lucide/trash-2",
            "Launch.Account.Profile.Delete",
            () => ViewModel.DeleteProfileCommand.Execute(item));

        listItem.Buttons = buttons;
        listItem.Click += (_, _) => ViewModel.SelectCommand.Execute(item);
        if (string.IsNullOrEmpty(item.Logo) || profile.ProfileType != ProfileType.Offline)
            _ = LoadAvatarAsync(listItem, profile);
        return listItem;

        void AddButton(string svgIcon, string toolTipKey, Action action)
        {
            var button = new MyIconButton
            {
                Height = 22,
                Width = 22,
                SvgIcon = svgIcon,
                Margin = new Thickness(4, 0, 0, 0)
            };
            ToolTip.SetPlacement(button, PlacementMode.Center);
            ToolTip.SetVerticalOffset(button, 30d);
            ToolTip.SetHorizontalOffset(button, 2d);
            button.SetLocalizedValue(ToolTip.TipProperty, toolTipKey);
            button.Click += (_, _) => action();
            buttons.Add(button);
        }
    }
}
