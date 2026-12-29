using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using PCL.Core.Minecraft.Profile.Models;
using PCL.Core.App;
using PCL.Core.Minecraft.Launch;
using PCL.Core.Minecraft.Profile;
using PCL.Core.App.Configuration;
using PCL.Core.App.Localization;
using PCL.Core.IO;
using PCL.Core.UI.Hints;
using PCL.Core.Utils.Secret;
using PCL.Core.ViewModel;
using PCL.Views.Pages;
using PCL.Views.Pages.Homepage;

namespace PCL;

/// <summary>帮助详情页的视图模型：负责内容加载、参数替换、标题与错误状态。</summary>
public partial class PageHelpDetailViewModel : ViewModelBase
{
    [ObservableProperty] public partial PageHelpDetail.HelpContent? Content { get; set; }

    [ObservableProperty] public partial bool HasError { get; set; }

    [ObservableProperty] public partial string PlainText { get; set; } = string.Empty;

    public string Title => Content?.Title ?? string.Empty;

    partial void OnContentChanged(PageHelpDetail.HelpContent? value)
    {
        OnPropertyChanged(nameof(Title));
        HasError = false;
        PlainText = string.Empty;
    }

    public void ApplyContent(PageHelpDetail.HelpContent content)
    {
        Content = content;
    }

    /// <summary>重新加载当前内容对应的 JSON；未加载过内容时返回 <c>false</c>。</summary>
    public Task<bool> RefreshAsync()
    {
        return Content?.SourcePath is { } sourcePath
            ? LoadFromPathAsync(sourcePath)
            : Task.FromResult(false);
    }

    /// <summary>从 JSON 路径加载帮助内容；失败时写入错误与纯文本回退状态。</summary>
    public async Task<bool> LoadFromPathAsync(string sourcePath)
    {
        var summary = Lang.Text("Event.Error.ExecutionFailed", "OpenHelp", sourcePath);
        var content = await RunAsync(ct => Task.Run(
            () =>
            {
                try
                {
                    return LoadContent(sourcePath);
                }
                catch (Exception ex)
                {
                    LauncherCommon.Log(
                        ex,
                        "刷新帮助详情页失败",
                        LauncherLogLevel.Msgbox,
                        userSummary: summary);
                    throw;
                }
            },
            ct));
        if (content is null)
        {
            HasError = true;
            PlainText = Error ?? string.Empty;
            HintService.Show(Hints.Error(summary));
            return false;
        }

        Content = content;
        return true;
    }

    public static string ReadTitle(string jsonPath)
    {
        try
        {
            if (!File.Exists(jsonPath)) return "";
            var json = (JsonObject)LauncherCommon.GetJson(Files.ReadAllTextOrEmpty(jsonPath));
            return ReplaceArguments(json["Title"]?.ToString()?.Trim() ?? "");
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(ex, "读取帮助标题失败");
            return "";
        }
    }

    public static PageHelpDetail.HelpContent LoadContent(string jsonPath)
    {
        if (!File.Exists(jsonPath))
            throw new FileNotFoundException("未找到帮助 JSON 文件", jsonPath);

        var json = (JsonObject)LauncherCommon.GetJson(Files.ReadAllTextOrEmpty(jsonPath));
        var title = json["Title"]?.ToString();
        if (string.IsNullOrWhiteSpace(title))
            throw new ArgumentException("帮助 JSON 中未找到有效的 Title 项", nameof(jsonPath));
        title = ReplaceArguments(title);

        var xamlPath = Path.ChangeExtension(jsonPath, ".xaml");
        if (!File.Exists(xamlPath))
            throw new FileNotFoundException("未找到帮助 JSON 对应的 XAML 文件", xamlPath);
        var xaml = Files.ReadAllTextOrEmpty(xamlPath);
        return string.IsNullOrWhiteSpace(xaml)
            ? throw new InvalidDataException("帮助 XAML 文件为空")
            : new PageHelpDetail.HelpContent(jsonPath, title, xaml);
    }

    /// <summary>替换帮助文本中的启动器参数标记，与 WPF 的 ArgumentReplace 保持一致。</summary>
    public static string ReplaceArguments(string text)
    {
        text = text
            .Replace("{pcl_version}", LauncherCommon.VersionBaseName)
            .Replace(
                "{pcl_version_code}",
                LauncherCommon.VersionCode.ToString(CultureInfo.InvariantCulture))
            .Replace("{pcl_version_branch}", LauncherCommon.VersionBranchName)
            .Replace("{pcl_branch}", LauncherCommon.VersionBranchName)
            .Replace("{identify}", Identify.LauncherId)
            .Replace("{path}", Basics.ExecutableDirectory)
            .Replace("{path_with_name}", Basics.ExecutableName)
            .Replace("{path_temp}", Paths.Temp)
            .Replace("{date}", Lang.Date(DateTime.Now, "d"))
            .Replace("{time}", Lang.Date(DateTime.Now, "T"))
            .Replace("{java}", GameLaunchService.Resolve().Current?.Java?.Installation.JavaFolder ?? "")
            .Replace("{minecraft}", GameFolders.mcFolderSelected ?? "");

        var instance = InstanceList.McMinecraftInstanceSelected;
        if (instance is null)
        {
            text = text
                .Replace("{version_path}", "")
                .Replace("{verpath}", "")
                .Replace("{version_indie}", "")
                .Replace("{verindie}", "")
                .Replace("{name}", "")
                .Replace("{version}", "");
        }
        else
        {
            text = text
                .Replace("{version_path}", instance.Directory)
                .Replace("{verpath}", instance.Directory)
                .Replace("{version_indie}", instance.WorkingDirectory ?? "")
                .Replace("{verindie}", instance.WorkingDirectory ?? "")
                .Replace("{name}", instance.Name);
            var vanillaName = instance.Info.VanillaName;
            var versionName = vanillaName is "unknown" or "old" or "pending"
                ? instance.Name
                : vanillaName;
            text = text.Replace("{version}", versionName);
        }

        var profile = ProfileService.Current;
        if (profile is not null)
        {
            text = text
                .Replace("{user}", profile.UserName ?? "")
                .Replace("{uuid}", profile.Uuid?.ToLowerInvariant() ?? "");
            text = profile.ProfileType switch
            {
                ProfileType.Offline => text.Replace(
                    "{login}",
                    Lang.Text("Launch.Account.Type.Offline")),
                ProfileType.Microsoft => text.Replace(
                    "{login}",
                    Lang.Text("Launch.Account.Type.Microsoft")),
                ProfileType.Authlib or ProfileType.YggdrasilConnect => text.Replace(
                    "{login}",
                    "Authlib-Injector"),
                _ => text.Replace("{login}", "")
            };
        }
        else
        {
            text = text
                .Replace("{user}", "")
                .Replace("{uuid}", "")
                .Replace("{login}", "");
        }

        text = Regex.Replace(
            text,
            @"\{setup:([a-zA-Z0-9]+)\}",
            match =>
            {
                if (!ConfigService.TryGetConfigItemNoType(match.Groups[1].Value, out var item)
                    || item.Source == ConfigSource.SharedEncrypt)
                    return "";
                var home = Config.Preference.Homepage;
                if (item == home.LegacyPresetConfig || item == home.SelectedPresetIdConfig)
                {
                    var id = home.SelectedPresetId;
                    if (string.IsNullOrEmpty(id)) id = HomepagePresetCatalog.Current.DefaultId;
                    return item == home.LegacyPresetConfig
                        ? HomepagePresetMigration
                            .ToLegacy(id)
                            ?.ToString(CultureInfo.InvariantCulture)
                        ?? ""
                        : id;
                }

                var argument = item.Source == ConfigSource.GameInstance
                    ? instance?.Directory
                    : null;
                return item.GetValueNoType(argument)?.ToString() ?? "";
            });
        text = Regex.Replace(
            text,
            @"\{(?:varible|variable):([^:\}]+)(?::([^\}]+))?\}",
            match => CustomEvent.GetCustomVariable(
                match.Groups[1].Value,
                match.Groups[2].Success ? match.Groups[2].Value : ""));
        text = text
            .Replace("{hint}", Lang.Text("Tools.Test.CeNotice"))
            .Replace("{cave}", Lang.Text("Tools.Test.CeNotice"));
        return text;
    }
}