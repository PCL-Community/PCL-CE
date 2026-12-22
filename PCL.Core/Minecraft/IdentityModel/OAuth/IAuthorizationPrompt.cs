using System;
using System.Threading;
using System.Threading.Tasks;

namespace PCL.Core.Minecraft.IdentityModel.OAuth;

/// <summary>引导用户在外部浏览器完成授权的界面端口，由界面层实现。</summary>
public interface IAuthorizationPrompt
{
    /// <summary>打开授权页并展示等待提示；用户取消时任务完成，<paramref name="token" /> 取消时提示自动关闭。</summary>
    Task ShowAsync(Uri authorizationUri, CancellationToken token);
}
