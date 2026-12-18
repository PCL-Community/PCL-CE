using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using PCL.Core.Minecraft.Instance;
using PCL.Core.Minecraft.Profile;
using PCL.Core.Minecraft.Profile.Models;
using PCL.Core.Utils.Exts;

namespace PCL.Core.Minecraft.Launch;

public enum LaunchIssueCode
{
    InvalidPathCharacters,
    NonAsciiPath,
    InstanceLoadFailed,
    NoProfile,
    ProfileInvalid,
    LabyModRequiresMicrosoft,
    AuthServerMismatch,
    NoJava,
    Unknown
}

public sealed record LaunchIssue(
    LaunchIssueCode Code,
    string Message,
    Exception? Exception = null);

public sealed record LaunchPreflightResult(IReadOnlyList<LaunchIssue> Issues)
{
    public bool CanLaunch => Issues.Count == 0;
}

/// <summary>启动前的通用校验。</summary>
public sealed class LaunchPreflight(ILaunchInteraction? interaction = null)
{
    private readonly ILaunchInteraction _interaction = interaction ?? new NullLaunchInteraction();

    public async Task<LaunchPreflightResult> CheckAsync(
        LaunchRequest request,
        CancellationToken cancellationToken = default)
    {
        var issues = new List<LaunchIssue>();
        var instance = new MinecraftInstance(
            request.InstanceDirectory,
            request.GameDirectory,
            request.Isolation);

        if (request.InstanceDirectory.AsSpan().ContainsAny('!', ';')
            || request.GameDirectory.AsSpan().ContainsAny('!', ';'))
            issues.Add(
                new LaunchIssue(
                    LaunchIssueCode.InvalidPathCharacters,
                    "实例或游戏路径包含 ! 或 ;，无法启动 Minecraft"));

        if (Encoding.Default.CodePage is not 65001
            && !request.Settings.SuppressNonAsciiPathWarning
            && !request.InstanceDirectory.IsASCII())
            switch (
                await _interaction
                    .ConfirmNonAsciiPathAsync(request.InstanceName, cancellationToken)
                    .ConfigureAwait(false))
            {
                case NonAsciiPathDecision.Abort:
                    issues.Add(new LaunchIssue(LaunchIssueCode.NonAsciiPath, "用户取消了非 ASCII 路径启动"));
                    break;

                case NonAsciiPathDecision.ContinueAndRemember:
                    request.Settings.RememberNonAsciiPathWarning();
                    break;
            }

        try
        {
            instance.Load();

            if (instance.Info.VanillaName is not { Length: > 0 } vanilla
                || vanilla == MinecraftInstanceInfo.UnknownVanillaName)
                issues.Add(
                    new LaunchIssue(
                        LaunchIssueCode.InstanceLoadFailed,
                        "无法识别该实例的 Minecraft 版本"));
        }
        catch (Exception ex)
        {
            issues.Add(new LaunchIssue(LaunchIssueCode.InstanceLoadFailed, ex.Message, ex));
            return new LaunchPreflightResult(issues);
        }

        if (request.Account is null
            && ProfileValidator.Validate(instance, ProfileService.Current, request.Settings)
                is { } error)
            issues.Add(error);

        return new LaunchPreflightResult(issues);
    }
}

/// <summary>校验当前档案是否满足实例的登录要求。</summary>
public static class ProfileValidator
{
    public static LaunchIssue? Validate(
        MinecraftInstance instance,
        McProfile? profile,
        ILaunchSettings settings)
    {
        return (profile, instance.Info, settings.LoginRequirement) switch
        {
            (null, _, _)
                => new LaunchIssue(LaunchIssueCode.NoProfile, "尚未选择档案"),
            ({ ProfileType: not ProfileType.Microsoft }, { HasLabyMod: true }, _)
                => new LaunchIssue(LaunchIssueCode.LabyModRequiresMicrosoft, "LabyMod 实例需要微软档案"),
            ({ ProfileType: not ProfileType.Microsoft }, _, 1)
                => new LaunchIssue(LaunchIssueCode.ProfileInvalid, "该实例要求使用微软档案"),
            ({ ProfileType: not (ProfileType.Authlib or ProfileType.YggdrasilConnect) }, _, 2)
                => new LaunchIssue(LaunchIssueCode.ProfileInvalid, "该实例要求使用第三方档案"),
            ({ } p, _, 2) when
                !_ServerMatches(p, settings)
                => new LaunchIssue(LaunchIssueCode.AuthServerMismatch, "认证服务器地址不匹配"),
            ({ ProfileType: ProfileType.Offline }, _, 3)
                => new LaunchIssue(LaunchIssueCode.ProfileInvalid, "该实例要求微软或第三方档案"),
            ({ ProfileType: ProfileType.Authlib or ProfileType.YggdrasilConnect } p, _, 3) when
                !_ServerMatches(p, settings)
                => new LaunchIssue(LaunchIssueCode.AuthServerMismatch, "认证服务器地址不匹配"),
            ({ } p, _, _)
                => _ValidateOffline(instance, p)
        };
    }

    private static LaunchIssue? _ValidateOffline(MinecraftInstance instance, McProfile profile)
    {
        return (profile, instance.Info) switch
        {
            ({ ProfileType: not ProfileType.Offline }, _)
                => null,
            ({ UserName: var name }, _) when
                string.IsNullOrWhiteSpace(name)
                => new LaunchIssue(LaunchIssueCode.ProfileInvalid, "离线用户名不能为空"),
            ({ UserName: var name }, _) when
                name.Contains('"')
                => new LaunchIssue(LaunchIssueCode.ProfileInvalid, "离线用户名不能包含引号"),
            ({ UserName: var name }, { Drop: >= 203 }) when
                name.AsSpan().Trim().Length > 16
                => new LaunchIssue(LaunchIssueCode.ProfileInvalid, "离线用户名超过 16 个字符"),
            _ => null
        };
    }

    private static bool _ServerMatches(McProfile profile, ILaunchSettings settings)
    {
        return string.Equals(
            settings.AuthServerAddress?.TrimEnd('/'),
            profile.Server?.Replace("/authserver", string.Empty).TrimEnd('/'),
            StringComparison.OrdinalIgnoreCase);
    }
}