using System;
using System.IO;
using System.Net;
using System.Text.Json;
using PCL.Core.App;
using PCL.Core.App.Localization;
using PCL.Core.Platform;

namespace PCL.Core.Minecraft.IdentityModel.OAuth;

/// <summary>授权回调后在浏览器中展示的完成页，模板为入口程序集内嵌的 Resources/oauth-complete.html。</summary>
public static class OAuthCompletionPage
{
    private static readonly Lazy<string> _Template = new(() =>
    {
        using var stream = Basics.GetResourceStream("Resources/oauth-complete.html")
            ?? throw new FileNotFoundException("无法找到内置回调页面资源");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    });

    private static readonly Lazy<string> _Icon = new(() =>
    {
        using var stream = Basics.GetResourceStream("Images/icon.png");
        if (stream is null) return string.Empty;
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return "data:image/png;base64," + Convert.ToBase64String(buffer.ToArray());
    });

    /// <summary>生成完成页 HTML。</summary>
    /// <param name="message">直接展示的结果文本；为 <see langword="null" /> 时页面改为请求 <c>/status</c> 获取结果。</param>
    /// <param name="success">结果是否成功。</param>
    public static string Render(string? message = null, bool success = true)
    {
        var fonts = ApplicationRuntime.GetService<IPlatformFontProvider>();
        var language = LocalizationService.CurrentLanguage;
        var page = JsonSerializer.Serialize(
            new
            {
                FontFamilies = fonts?.GetFallbackFamilies(language.FontProfile) ?? [],
                MonospaceFamilies = fonts?.MonospaceFamilies ?? [],
                Status = message is null
                    ? null
                    : new
                    {
                        Success = success,
                        Message = message
                    },
                Texts = new
                {
                    Loading = Lang.Text("Application.Control.Loading.Default"),
                    Close = Lang.Text("Common.Action.Close"),
                    Copy = Lang.Text("Common.Action.Copy"),
                    Title = Lang.Text("Launch.Account.Auth.OAuth.Page.Title"),
                    Welcome = Lang.Template("Launch.Account.Auth.OAuth.Page.Welcome"),
                    Success = Lang.Text("Launch.Account.Auth.OAuth.Page.Success"),
                    ErrorTitle = Lang.Text("Launch.Account.Auth.OAuth.Page.ErrorTitle"),
                    Failed = Lang.Text("Launch.Account.Auth.OAuth.Page.Failed"),
                    StatusFetchFailed =
                        Lang.Template("Launch.Account.Auth.OAuth.Page.StatusFetchFailed")
                }
            });
        return _Template
            .Value
            .Replace(
                "__PCL_OAUTH_LANGUAGE__",
                WebUtility.HtmlEncode(language.Code),
                StringComparison.Ordinal)
            .Replace("__PCL_OAUTH_ICON__", _Icon.Value, StringComparison.Ordinal)
            .Replace("\"__PCL_OAUTH_PAGE__\"", page, StringComparison.Ordinal);
    }
}