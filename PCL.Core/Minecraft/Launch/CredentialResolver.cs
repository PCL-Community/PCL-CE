using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using PCL.Core.Minecraft.IdentityModel;
using PCL.Core.Minecraft.Instance;
using PCL.Core.Minecraft.Profile;
using PCL.Core.Minecraft.Profile.Authentication;
using PCL.Core.Minecraft.Profile.Models;

namespace PCL.Core.Minecraft.Launch;

public interface ICredentialResolver
{
    Task<LaunchCredential> ResolveAsync(
        MinecraftInstance instance,
        LaunchRequest request,
        CancellationToken cancellationToken = default);
}

/// <summary>把档案服务转换为启动凭据。</summary>
public sealed class CredentialResolver(ILaunchInteraction? interaction = null) : ICredentialResolver
{
    private readonly ILaunchInteraction _interaction = interaction ?? new NullLaunchInteraction();

    public async Task<LaunchCredential> ResolveAsync(
        MinecraftInstance instance,
        LaunchRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request.Account is not null)
            return request.Account;

        var profile = ProfileService.Current
            ?? throw new InvalidOperationException("尚未选择档案");
        var validation = ProfileValidator.Validate(instance, profile, request.Settings);
        if (validation is not null)
            throw new InvalidOperationException(validation.Message);

        McProfile stored;
        try
        {
            stored = profile.ProfileType switch
            {
                ProfileType.Microsoft
                    => await _AuthenticateMicrosoftAsync(profile, cancellationToken)
                        .ConfigureAwait(false),

                ProfileType.Authlib or ProfileType.YggdrasilConnect
                    => await _AuthenticateThirdPartyAsync(profile, cancellationToken)
                        .ConfigureAwait(false),

                _ => profile
            };
        }
        catch (IdentityModelAuthenticationException ex)
            when (_interaction.HandleMicrosoftAuthenticationError(ex))
        {
            throw new OperationCanceledException("Microsoft 登录未完成。", ex);
        }

        return stored.ProfileType switch
        {
            ProfileType.Offline
                => _CreateOffline(stored),

            ProfileType.Microsoft
                => new LaunchCredential(
                    stored.UserName,
                    stored.Uuid,
                    stored.AccessToken,
                    stored.ClientToken,
                    "Microsoft",
                    stored.Server,
                    stored.RawJson),

            ProfileType.Authlib or ProfileType.YggdrasilConnect
                => new LaunchCredential(
                    stored.UserName,
                    stored.Uuid,
                    stored.AccessToken,
                    stored.ClientToken,
                    "Auth",
                    stored.Server,
                    stored.RawJson),

            _ => throw new InvalidOperationException($"未知档案类型：{stored.ProfileType}")
        };
    }

    private Task<McProfile> _AuthenticateMicrosoftAsync(McProfile profile, CancellationToken token)
    {
        return ProfileService.AuthenticateAsync(
            ProfileType.Microsoft,
            _interaction.CreateMicrosoftLoginRequest() with
            {
                ExistingProfile = profile,
                ForceRefresh = false,
                RefreshFailureHandler = _interaction.ConfirmMicrosoftRefreshFailureAsync
            },
            profile,
            true,
            token);
    }

    private async Task<McProfile> _AuthenticateThirdPartyAsync(
        McProfile profile,
        CancellationToken token)
    {
        var request = new AuthenticationRequest
        {
            ExistingProfile = profile,
            Server = profile.Server,
            DiscoveryAddress = profile.DiscoveryAddress,
            Username = profile.LoginName,
            Password = profile.Password,
            ForceRefresh = false,
            ProfileSelector = _SelectProfileAsync
        };
        return await ProfileService
            .AuthenticateAsync(
                profile.ProfileType,
                request,
                profile,
                true,
                token)
            .ConfigureAwait(false);
    }

    private async Task<AuthenticationCandidate?> _SelectProfileAsync(
        IReadOnlyList<AuthenticationCandidate> candidates,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return candidates switch
        {
            [] => null,
            [var single] => single,
            _ => await _interaction
                    .SelectProfileAsync([.. candidates.Select(static c => c.Name)], token)
                    .ConfigureAwait(false) is { } index
                && (uint)index < (uint)candidates.Count
                    ? candidates[index]
                    : null
        };
    }

    private static LaunchCredential _CreateOffline(McProfile profile)
    {
        var uuid = string.IsNullOrWhiteSpace(profile.Uuid)
            ? CreateOfflineUuid(profile.UserName)
            : profile.Uuid;
        return new LaunchCredential(
            profile.UserName,
            uuid,
            uuid,
            uuid,
            "Legacy");
    }

    public static string CreateOfflineUuid(string userName)
    {
        var hash = MD5.HashData(Encoding.UTF8.GetBytes($"OfflinePlayer:{userName}"));
        hash[6] = (byte)((hash[6] & 0x0F) | 0x30);
        hash[8] = (byte)((hash[8] & 0x3F) | 0x80);
        var hex = Convert.ToHexString(hash).ToLowerInvariant();
        return $"{hex[..8]}-{hex[8..12]}-{hex[12..16]}-{hex[16..20]}-{hex[20..]}";
    }
}