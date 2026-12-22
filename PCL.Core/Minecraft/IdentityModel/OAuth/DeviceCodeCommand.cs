using System;
using System.Threading;
using System.Threading.Tasks;

namespace PCL.Core.Minecraft.IdentityModel.OAuth;

/// <summary>设备授权许可（RFC 8628）：申请设备代码后交由界面展示并轮询，用户可在任意设备上完成授权。</summary>
/// <param name="client">设备授权与令牌端点客户端。</param>
/// <param name="handler">展示设备代码并轮询授权结果的界面。</param>
/// <param name="scopes">申请的权限范围。</param>
public sealed class DeviceCodeCommand(
    IOAuthClient client,
    Func<DeviceCodeAuthenticationContext, CancellationToken, Task<AuthorizeResult?>> handler,
    string[] scopes) : IOAuthTokenCommand
{
    public async Task<AuthorizeResult> ExecuteAsync(CancellationToken token)
    {
        var device = await client.GetCodePairAsync(scopes, token).ConfigureAwait(false)
                     ?? throw new IdentityModelAuthenticationException("invalid_response", "设备授权响应为空。");
        if (device.IsError) throw new IdentityModelAuthenticationException(device.Error, device.ErrorDescription);
        var context = new DeviceCodeAuthenticationContext(device, pollToken => client.AuthorizeWithDeviceAsync(device, pollToken));
        return (await handler(context, token).ConfigureAwait(false)).EnsureSuccess();
    }
}

/// <summary>交给界面的设备授权上下文：设备代码与一次轮询操作。</summary>
public sealed record DeviceCodeAuthenticationContext(DeviceCodeData Data,
    Func<CancellationToken, Task<AuthorizeResult?>> PollAsync);
