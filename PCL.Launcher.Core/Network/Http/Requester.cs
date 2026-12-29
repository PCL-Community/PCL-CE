using System.Buffers;
using System.Net.Http.Headers;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.Unicode;
using PCL.Core.IO.Net;
using PCL.Core.IO.Net.Http;
using PCL.Core.Utils;

namespace PCL.Network;

public static class Requester
{
    public static void EnsureSuccess(HttpResponseMessage? response)
    {
        if (!response?.IsSuccessStatusCode ?? true)
            throw new HttpResponseException(response);
    }

    public static Task<string> FetchStringAsync(string url, RequestParam param = default)
    {
        return FetchStringAsync(url, param, CancellationToken.None);
    }

    internal static Task<string> FetchStringAsync(
        string url,
        RequestParam param,
        CancellationToken cancellationToken)
    {
        return FetchAsync<string>(url, param, cancellationToken);
    }

    internal static Task<T> FetchAsync<T>(
        string url,
        RequestParam param,
        CancellationToken cancellationToken)
    {
        return FetchAsync<T>(
            url,
            new FetchParam
            {
                Method = "GET",
                Accept = param.Accept,
                FallbackUrl = param.FallbackUrl,
                UseBrowserUserAgent = param.UseBrowserUserAgent,
                Timeout = param.Timeout,
                Encoding = param.Encoding,
                MakeLog = true
            },
            Math.Max(1, param.Retries),
            cancellationToken);
    }

    public static string FetchString(string url, RequestParam param = default)
    {
        return FetchStringAsync(url, param).GetAwaiter().GetResult();
    }

    public static Task<JsonNode> FetchJsonAsync(string url, RequestParam param = default)
    {
        return FetchAsync<JsonNode>(url, param, CancellationToken.None);
    }

    public static async Task<T> FetchJsonAsync<T>(string url, RequestParam param = default)
        where T : JsonNode
    {
        return (T)await FetchJsonAsync(url, param).ConfigureAwait(false);
    }

    public static JsonNode FetchJson(string url, RequestParam param = default)
    {
        return FetchJsonAsync(url, param).GetAwaiter().GetResult();
    }

    public static T FetchJson<T>(string url, RequestParam param = default) where T : JsonNode
    {
        return FetchJsonAsync<T>(url, param).GetAwaiter().GetResult();
    }

    public static Task<string> FetchAsync(string url, FetchParam param)
    {
        return FetchAsync<string>(url, param, 3, CancellationToken.None);
    }

    public static string Fetch(string url, FetchParam param)
    {
        return FetchAsync(url, param).GetAwaiter().GetResult();
    }

    public static string Fetch(string url)
    {
        return Fetch(
            url,
            new FetchParam
            {
                Method = "GET",
                Timeout = 30000,
                MakeLog = true
            });
    }

    internal static async Task<T> FetchAsync<T>(
        string url,
        FetchParam param,
        int retries,
        CancellationToken cancellationToken)
    {
        Exception? lastException = null;
        for (var i = 0; i < 2; i++)
        {
            var currentUrl = i == 0 ? url : param.FallbackUrl;
            if (string.IsNullOrWhiteSpace(currentUrl)) continue;

            for (var attempt = 0; attempt < retries; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                (string? Text, JsonNode? Json) body;
                try
                {
                    body = await FetchOnceAsync(
                            currentUrl,
                            param,
                            typeof(T) != typeof(string),
                            cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    lastException = ex;
                    continue;
                }

                cancellationToken.ThrowIfCancellationRequested();
                return typeof(T) == typeof(string)
                    ? (T)(object)body.Text!
                    : (T)(object)(body.Text is null
                        ? body.Json!
                        : LauncherCommon.GetJson(body.Text));
            }
        }

        throw lastException ?? new HttpRequestException("请求失败");
    }

    private static async Task<(string? Text, JsonNode? Json)> FetchOnceAsync(
        string url,
        FetchParam param,
        bool parseJson,
        CancellationToken cancellationToken)
    {
        HttpResponseMessage? response = null;
        var request = new HttpRequestMessage(
            ParseMethod(param.Method),
            RequestSigning.SecretCdnSign(url));
        RequestSigning.SecretHeadersSign(url, ref request, param.UseBrowserUserAgent);
        try
        {
            if (!string.IsNullOrWhiteSpace(param.Accept))
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(param.Accept));
            if (param.Headers is not null)
                foreach (var header in param.Headers)
                    request.Headers.TryAddWithoutValidation(header.Key, header.Value);
            if (SupportBody(request.Method) && param.Content is not null)
            {
                if (param.Content is HttpContent httpContent)
                {
                    request.Content = httpContent;
                }
                else
                {
                    var content = param.Content is string text
                        ? text
                        : param.Content.ToString() ?? "";
                    request.Content = new StringContent(
                        content,
                        param.Encoding ?? Encoding.UTF8,
                        param.ContentType ?? "application/json");
                }
            }

            using var cts = cancellationToken.CanBeCanceled
                ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken)
                : new CancellationTokenSource();
            cts.CancelAfter(param.Timeout <= 0 ? 30000 : param.Timeout);
            response = await NetworkService
                .GetClient()
                .SendAsync(request, cts.Token)
                .ConfigureAwait(false);
            EnsureSuccess(response);
            if (parseJson && TryReadBufferedJson(response.Content, cts.Token, out var json))
                return (null, json);
            return (await response.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false),
                null);
        }
        finally
        {
            if (!param.RequireContent) response?.Dispose();
            request.Dispose();
        }
    }

    internal static bool TryReadBufferedJson(
        HttpContent content,
        CancellationToken token,
        out JsonNode? json)
    {
        json = null;
        var charset = content.Headers.ContentType?.CharSet;
        if (!string.IsNullOrEmpty(charset)
            && !charset.Trim('"').Equals("utf-8", StringComparison.OrdinalIgnoreCase))
            return false;
        token.ThrowIfCancellationRequested();
        if (content.ReadAsStream(token) is not MemoryStream stream || stream.Position != 0)
            return false;

        var length = checked((int)stream.Length);
        var buffer = ArrayPool<byte>.Shared.Rent(length);
        try
        {
            var data = buffer.AsSpan(0, length);
            stream.ReadExactly(data);
            if (!Utf8.IsValid(data))
                return false;
            if (data.StartsWith(Encoding.UTF8.Preamble))
                data = data[Encoding.UTF8.Preamble.Length..];
            json = JsonNode.Parse(data, JsonCompat.NodeOptions, JsonCompat.DocumentOptions);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
        finally
        {
            stream.Position = 0;
            buffer.AsSpan(0, length).Clear();
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    public static HttpMethod ParseMethod(string? method)
    {
        return (method ?? "GET").ToUpperInvariant() switch
        {
            "POST" => HttpMethod.Post,
            "PUT" => HttpMethod.Put,
            "DELETE" => HttpMethod.Delete,
            "PATCH" => HttpMethod.Patch,
            "HEAD" => HttpMethod.Head,
            _ => HttpMethod.Get
        };
    }

    public static bool SupportBody(HttpMethod method)
    {
        return method == HttpMethod.Post
            || method == HttpMethod.Put
            || method == HttpMethod.Patch
            || method == HttpMethod.Delete;
    }

    public static int Ping(string ip)
    {
        try
        {
            var result = new Ping().Send(ip);
            return result.Status == IPStatus.Success ? (int)result.RoundtripTime : -1;
        }
        catch
        {
            return -1;
        }
    }
}