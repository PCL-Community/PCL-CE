using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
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
        try
        {
            var address = LaunchLoginHelper.GetOfflineSkinAddress(profile.Uuid);
            try
            {
                if (profile.ProfileType != ProfileType.Offline)
                    address = await Task.Run(() => LaunchLoginHelper.GetOnlineSkinAddress(profile));
            }
            catch (Exception ex)
            {
                LauncherCommon.Log(ex, $"[Profile] 获取在线皮肤失败：{profile.UserName}");
            }
            var folder = Path.Combine(LauncherPaths.Temp, "Cache", "Skin", "Head");
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, LauncherCommon.GetHash(address) + ".png");
            var isAsset = address.StartsWith("avares://");
            if (!File.Exists(path) || (!isAsset && File.GetLastWriteTimeUtc(path) < File.GetLastWriteTimeUtc(address)))
            {
                using var stream = isAsset ? AssetLoader.Open(new Uri(address)) : File.OpenRead(address);
                using var skin = new Bitmap(stream);
                using var head = PageToolsTestViewModel.CreateHeadBitmap(skin, 64);
                head.Save(path, PngBitmapEncoderOptions.Default);
            }
            listItem.Logo = path;
            listItem.SvgIcon = string.Empty;
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(ex, $"[Profile] 加载头像失败：{profile.UserName}");
        }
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
        if (string.IsNullOrEmpty(item.Logo))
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
            button.SetLocalizedValue(ToolTip.TipProperty, toolTipKey);
            button.Click += (_, _) => action();
            buttons.Add(button);
        }
    }
}