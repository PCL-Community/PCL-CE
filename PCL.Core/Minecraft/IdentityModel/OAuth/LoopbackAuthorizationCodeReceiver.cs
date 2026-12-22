using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web;

namespace PCL.Core.Minecraft.IdentityModel.OAuth;

/// <summary>
/// RFC 8252 §7.3 回环重定向：在 127.0.0.1 上由系统分配的端口等待浏览器带回授权结果。
/// 直接使用套接字而非 <see cref="HttpListener" />：端口在监听时原子分配，且不依赖 Windows HTTP.sys 的 URL 保留（无需管理员权限）。
/// </summary>
public sealed class LoopbackAuthorizationCodeReceiver : IAuthorizationCodeReceiver
{
    private static readonly TimeSpan _RequestTimeout = TimeSpan.FromSeconds(5);
    private static readonly byte[] _NotFound = _Response("404 Not Found", string.Empty);
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly byte[] _page;

    /// <param name="completionMessage">回调后浏览器页面显示的提示文本。</param>
    public LoopbackAuthorizationCodeReceiver(string completionMessage)
    {
        _page = _Response("200 OK", OAuthCompletionPage.Render(completionMessage));
        _listener.Start();
        RedirectUri = $"http://localhost:{((IPEndPoint)_listener.LocalEndpoint).Port}/";
    }

    public string RedirectUri { get; }

    public async Task<AuthorizationCallback> ReceiveAsync(CancellationToken token)
    {
        while (true)
        {
            using var client = await _listener.AcceptTcpClientAsync(token).ConfigureAwait(false);
            var stream = client.GetStream();
            string target;
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                timeout.CancelAfter(_RequestTimeout);
                try
                {
                    target = await _ReadRequestTargetAsync(stream, timeout.Token).ConfigureAwait(false);
                }
                catch (Exception ex) when (!token.IsCancellationRequested && ex is OperationCanceledException or IOException)
                {
                    continue; // 空闲或中断的连接，例如浏览器预连接
                }
            }

            var query = HttpUtility.ParseQueryString(target.Split('?', 2) is [_, var q] ? q : string.Empty);
            var isCallback = query["code"] is not null || query["error"] is not null;
            try
            {
                var response = query["error"] is { } error
                    ? _Response("200 OK", OAuthCompletionPage.Render(query["error_description"] ?? error, success: false))
                    : isCallback ? _page : _NotFound;
                await stream.WriteAsync(response, token).ConfigureAwait(false);
            }
            catch (IOException)
            {
                // 浏览器已断开，不影响回调结果
            }

            if (isCallback)
                return new AuthorizationCallback(query["code"], query["state"], query["error"], query["error_description"]);
        }
    }

    public void Dispose() => _listener.Stop();

    /// <summary>返回请求行中的请求目标，并读完请求头，避免关闭连接时因未读数据发送 RST。</summary>
    private static async Task<string> _ReadRequestTargetAsync(Stream stream, CancellationToken token)
    {
        using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
        var requestLine = await reader.ReadLineAsync(token).ConfigureAwait(false);
        while (!string.IsNullOrEmpty(await reader.ReadLineAsync(token).ConfigureAwait(false))) { }
        return requestLine?.Split(' ') is [_, var target, ..] ? target : "/";
    }

    private static byte[] _Response(string status, string html)
    {
        var body = Encoding.UTF8.GetBytes(html);
        var head = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {status}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n");
        return [.. head, .. body];
    }
}
