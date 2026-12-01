using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using PCL.Core.App;
using PCL.Core.Logging;
using PCL.Core.Utils.Exts;

namespace PCL.Core.IO.Net.Http;

public static class HttpSenderExtension
{
    private static readonly HashSet<string> _SensitiveQueryKeys =
    [
        with(StringComparer.OrdinalIgnoreCase),
        "cdk",
        "token",
        "access_token",
        "key",
        "signature",
        "sig",
        "password",
        "secret"
    ];

    extension(HttpRequestMessage requestMessage)
    {
        public async Task<HttpResponseMessage> SendAsync(
            HttpClient? httpClient = null,
            bool addMetadata = true,
            bool enableLogging = true,
            HttpCompletionOption httpCompletionOption = HttpCompletionOption.ResponseContentRead,
            int retryTimes = 3,
            CancellationToken cancellationToken = default)
        {
            using var request = requestMessage;
            httpClient ??= NetworkService.GetClient();

            if (addMetadata)
                request
                    .WithHeader(
                        "User-Agent",
                        $"PCL-Community/PCL2-CE/{Basics.VersionName} (pclc.cc)")
                    .WithHeader("Referer", $"https://{Basics.VersionCode}.ce.open.pcl2.server/");

            var requestId = Guid.NewGuid().ToString();
            if (enableLogging)
                LogWrapper.Info(
                    "Request",
                    $"Send request to {_RedactUri(request.RequestUri)} (method = {request.Method}, id = {requestId})");

            var resp = await NetworkService
                .GetRetryPolicy(retryTimes)
                .ExecuteAsync(
                    async token =>
                    {
                        if (enableLogging)
                            LogWrapper.Debug("Request", $"Try attempt (id = {requestId})");
                        try
                        {
                            using var requestCopy = await request
                                .CloneAsync()
                                .ConfigureAwait(false);
                            return await httpClient
                                .SendAsync(requestCopy, httpCompletionOption, token)
                                .ConfigureAwait(false);
                        }
                        catch (Exception ex)
                        {
                            LogWrapper.Debug(
                                "Request",
                                $"Try attempt failed ({ex.GetType().Name}, id = {requestId})");
                            throw;
                        }
                    },
                    cancellationToken
                )
                .ConfigureAwait(false);

            if (enableLogging)
                LogWrapper.Info(
                    "Request",
                    $"End request, got http status code {resp.StatusCode} (id = {requestId})");
            return resp;
        }
    }

    private static string _RedactUri(Uri? uri)
    {
        if (uri is null)
            return string.Empty;

        var query = uri.Query;
        if (string.IsNullOrEmpty(query))
            return uri.ToString();

        var parts = query.TrimStart('?').Split('&');
        for (var index = 0; index < parts.Length; index++)
        {
            var separator = parts[index].IndexOf('=');
            var key = separator < 0 ? parts[index] : parts[index][..separator];
            string decodedKey;
            try
            {
                decodedKey = Uri.UnescapeDataString(key);
            }
            catch
            {
                decodedKey = key;
            }

            if (!_SensitiveQueryKeys.Contains(decodedKey)) continue;
            parts[index] = $"{key}=***";
        }

        var builder = new UriBuilder(uri)
        {
            Query = string.Join("&", parts)
        };
        return builder.Uri.ToString();
    }
}