using System;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using PCL.Core.IO.Net;

namespace PCL.Core.Minecraft.IdentityModel.OAuth;

/// <summary>RFC 8252 §7.3 回环重定向：在 http://localhost:{port}/ 等待浏览器带回授权结果。</summary>
public sealed class LoopbackAuthorizationCodeReceiver : IAuthorizationCodeReceiver
{
    private readonly HttpListener _listener = new();
    private readonly byte[] _page;

    /// <param name="completionMessage">回调后浏览器页面显示的提示文本。</param>
    public LoopbackAuthorizationCodeReceiver(string completionMessage)
    {
        _page = Encoding.UTF8.GetBytes(
            $"<!DOCTYPE html><meta charset=\"utf-8\"><title>PCL</title><p>{WebUtility.HtmlEncode(completionMessage)}</p>");
        RedirectUri = $"http://localhost:{NetworkHelper.NewTcpPort()}/";
        _listener.Prefixes.Add(RedirectUri);
        _listener.Start();
    }

    public string RedirectUri { get; }

    public async Task<AuthorizationCallback> ReceiveAsync(CancellationToken token)
    {
        await using var registration = token.Register(_listener.Stop);
        while (true)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync().ConfigureAwait(false);
            }
            catch (Exception) when (token.IsCancellationRequested)
            {
                throw new OperationCanceledException(token);
            }

            using var response = context.Response;
            var query = context.Request.QueryString;
            if (query["code"] is null && query["error"] is null)
            {
                response.StatusCode = (int)HttpStatusCode.NotFound; // 例如 /favicon.ico
                continue;
            }

            response.ContentType = "text/html; charset=utf-8";
            response.ContentLength64 = _page.Length;
            await response.OutputStream.WriteAsync(_page, token).ConfigureAwait(false);
            return new AuthorizationCallback(query["code"], query["state"], query["error"], query["error_description"]);
        }
    }

    public void Dispose() => _listener.Close();
}
