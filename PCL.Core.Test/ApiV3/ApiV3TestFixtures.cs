using System;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using PCL.Core.ApiV3;

namespace PCL.Core.Test.ApiV3;

internal sealed record SignedManifestVector
{
    [JsonPropertyName("rawJson")] public required string RawJson { get; init; }

    [JsonPropertyName("sha256")] public required string Sha256 { get; init; }

    [JsonPropertyName("mlDsaSignatureBase64")]
    public required string MlDsaSignatureBase64 { get; init; }

    [JsonPropertyName("mlDsaWrongContextSignatureBase64")]
    public string? MlDsaWrongContextSignatureBase64 { get; init; }

    [JsonPropertyName("rsaSignatureBase64")]
    public required string RsaSignatureBase64 { get; init; }

    public byte[] RawBytes => Encoding.UTF8.GetBytes(RawJson);
    public byte[] MlDsaBytes => Convert.FromBase64String(MlDsaSignatureBase64);

    public byte[] MlDsaWrongContextBytes =>
        Convert.FromBase64String(MlDsaWrongContextSignatureBase64 ?? string.Empty);

    public byte[] RsaBytes => Convert.FromBase64String(RsaSignatureBase64);
}

internal sealed record ApiV3TestVectors
{
    [JsonPropertyName("trustStore")] public required JsonElement TrustStore { get; init; }

    [JsonPropertyName("releaseSeq10Pub1")]
    public required SignedManifestVector ReleaseSeq10Pub1 { get; init; }

    [JsonPropertyName("releaseSeq10Pub2Renewal")]
    public required SignedManifestVector ReleaseSeq10Pub2Renewal { get; init; }

    [JsonPropertyName("releaseSeq9Rollback")]
    public required SignedManifestVector ReleaseSeq9Rollback { get; init; }

    [JsonPropertyName("pauseSeq11Pub1")]
    public required SignedManifestVector PauseSeq11Pub1 { get; init; }

    [JsonPropertyName("linuxTarGzSeq12")]
    public required SignedManifestVector LinuxTarGzSeq12 { get; init; }

    [JsonPropertyName("macAppZipSeq13")]
    public required SignedManifestVector MacAppZipSeq13 { get; init; }

    [JsonPropertyName("revokedKeyManifest")]
    public required SignedManifestVector RevokedKeyManifest { get; init; }

    public ApiV3TrustStore CreateTrustStore()
    {
        return ApiV3TrustStore.FromJson(TrustStore.GetRawText());
    }
}

internal static class ApiV3TestFixtureLoader
{
    private static readonly Lazy<ApiV3TestVectors> LazyVectors = new(() =>
    {
        var assembly = typeof(ApiV3TestFixtureLoader).Assembly;
        using var stream = assembly.GetManifestResourceStream(
                "PCL.Core.Test.ApiV3.apiv3-test-vectors.json")
            ?? throw new InvalidOperationException(
                "Missing embedded resource apiv3-test-vectors.json");
        using var reader = new StreamReader(stream);
        return JsonSerializer.Deserialize<ApiV3TestVectors>(reader.ReadToEnd())
            ?? throw new InvalidOperationException("Failed to deserialize apiv3-test-vectors.json");
    });

    public static ApiV3TestVectors Vectors => LazyVectors.Value;
}

internal sealed class FakeTimeProvider(DateTimeOffset utcNow) : TimeProvider
{
    public DateTimeOffset CurrentUtc { get; set; } = utcNow;

    public override DateTimeOffset GetUtcNow()
    {
        return CurrentUtc;
    }
}

internal sealed class StubHttpMessageHandler(
    Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
    : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        return handler(request, cancellationToken);
    }
}