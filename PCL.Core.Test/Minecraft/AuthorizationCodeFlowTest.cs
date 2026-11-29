using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.Minecraft.IdentityModel;
using PCL.Core.Minecraft.IdentityModel.OAuth;

namespace PCL.Core.Test.Minecraft;

[TestClass]
public sealed class AuthorizationCodeFlowTest
{
    [TestMethod]
    public void PkceChallengeMatchesRfc7636Vector()
    {
        var pair = PkceCodePair.FromVerifier("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk");
        Assert.AreEqual("E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM", pair.Challenge);
        Assert.AreEqual(43, PkceCodePair.Create().Verifier.Length);
    }

    [TestMethod]
    public void CallbackRejectsMismatchedStateAndSurfacesErrors()
    {
        Assert.AreEqual("c", new AuthorizationCallback("c", "s", null, null).GetCode("s"));
        Assert.AreEqual("invalid_state",
            Assert.ThrowsExactly<IdentityModelAuthenticationException>(() =>
                new AuthorizationCallback("c", "other", null, null).GetCode("s")).Error);
        Assert.AreEqual("access_denied",
            Assert.ThrowsExactly<IdentityModelAuthenticationException>(() =>
                new AuthorizationCallback(null, "s", "access_denied", "denied").GetCode("s")).Error);
    }

    [TestMethod]
    public async Task LoopbackReceiverReturnsCallbackAndIgnoresOtherRequests()
    {
        using var receiver = new LoopbackAuthorizationCodeReceiver("done");
        StringAssert.StartsWith(receiver.RedirectUri, "http://localhost:");
        var receiving = receiver.ReceiveAsync(CancellationToken.None);

        using var http = new HttpClient();
        using var favicon = await http.GetAsync(receiver.RedirectUri + "favicon.ico");
        Assert.AreEqual(System.Net.HttpStatusCode.NotFound, favicon.StatusCode);
        Assert.IsFalse(receiving.IsCompleted);

        var page = await http.GetStringAsync(receiver.RedirectUri + "?code=abc&state=xyz");
        var callback = await receiving;
        Assert.AreEqual("abc", callback.Code);
        Assert.AreEqual("xyz", callback.State);
        StringAssert.Contains(page, "done");
    }

    [TestMethod]
    public async Task LoopbackReceiverStopsOnCancellation()
    {
        using var receiver = new LoopbackAuthorizationCodeReceiver("done");
        using var cts = new CancellationTokenSource();
        var receiving = receiver.ReceiveAsync(cts.Token);
        await cts.CancelAsync();
        await Assert.ThrowsAsync<OperationCanceledException>(() => receiving);
    }

    [TestMethod]
    public async Task CommandExchangesCodeWithMatchingPkceVerifier()
    {
        var client = new FakeOAuthClient();
        var prompt = new FakePrompt();
        var receiver = new FakeReceiver(() => HttpUtility.ParseQueryString(prompt.Uri!.Query)["state"]);
        var command = new AuthorizationCodeCommand(client, () => receiver, prompt, ["scope"]);

        var result = await command.ExecuteAsync(CancellationToken.None);

        Assert.AreEqual("token", result.AccessToken);
        Assert.AreEqual("the-code", client.ExchangedCode);
        Assert.AreEqual(receiver.RedirectUri, client.ExchangeData!["redirect_uri"]);
        Assert.AreEqual(client.AuthorizeData!["code_challenge"],
            PkceCodePair.FromVerifier(client.ExchangeData["code_verifier"]).Challenge);
        Assert.AreEqual("S256", client.AuthorizeData["code_challenge_method"]);
        Assert.IsTrue(prompt.Token.IsCancellationRequested, "提示应在回调到达后关闭");
        Assert.IsTrue(receiver.Disposed);
    }

    [TestMethod]
    public async Task CommandThrowsWhenUserCancels()
    {
        var prompt = new FakePrompt { CompleteImmediately = true };
        var receiver = new FakeReceiver(() => null) { Pending = true };
        var command = new AuthorizationCodeCommand(new FakeOAuthClient(), () => receiver, prompt, ["scope"]);

        await Assert.ThrowsAsync<OperationCanceledException>(() => command.ExecuteAsync(CancellationToken.None));
        Assert.IsTrue(receiver.Token.IsCancellationRequested, "回调等待应随取消结束");
    }

    private sealed class FakePrompt : IAuthorizationPrompt
    {
        public Uri? Uri { get; private set; }
        public CancellationToken Token { get; private set; }
        public bool CompleteImmediately { get; init; }

        public Task ShowAsync(Uri authorizationUri, CancellationToken token)
        {
            (Uri, Token) = (authorizationUri, token);
            return CompleteImmediately ? Task.CompletedTask : Task.Delay(Timeout.Infinite, token).ContinueWith(_ => { });
        }
    }

    private sealed class FakeReceiver(Func<string?> state) : IAuthorizationCodeReceiver
    {
        public bool Pending { get; init; }
        public bool Disposed { get; private set; }
        public CancellationToken Token { get; private set; }
        public string RedirectUri => "http://localhost:1/";

        public async Task<AuthorizationCallback> ReceiveAsync(CancellationToken token)
        {
            Token = token;
            if (Pending) await Task.Delay(Timeout.Infinite, token);
            await Task.Yield();
            return new AuthorizationCallback("the-code", state(), null, null);
        }

        public void Dispose() => Disposed = true;
    }

    private sealed class FakeOAuthClient : IOAuthClient
    {
        public Dictionary<string, string>? AuthorizeData { get; private set; }
        public Dictionary<string, string>? ExchangeData { get; private set; }
        public string? ExchangedCode { get; private set; }

        public string GetAuthorizeUrl(string[] scopes, string state, Dictionary<string, string>? extData)
        {
            AuthorizeData = extData;
            return $"https://auth.test/authorize?state={state}";
        }

        public Task<AuthorizeResult?> AuthorizeWithCodeAsync(string code, CancellationToken token, Dictionary<string, string>? extData = null)
        {
            (ExchangedCode, ExchangeData) = (code, extData);
            return Task.FromResult<AuthorizeResult?>(new AuthorizeResult { AccessToken = "token", TokenType = "Bearer", ExpiresIn = 3600 });
        }

        public Task<DeviceCodeData?> GetCodePairAsync(string[] scopes, CancellationToken token, Dictionary<string, string>? extData = null) =>
            throw new NotSupportedException();

        public Task<AuthorizeResult?> AuthorizeWithDeviceAsync(DeviceCodeData data, CancellationToken token, Dictionary<string, string>? extData = null) =>
            throw new NotSupportedException();

        public Task<AuthorizeResult?> AuthorizeWithSilentAsync(AuthorizeResult data, CancellationToken token, Dictionary<string, string>? extData = null) =>
            throw new NotSupportedException();
    }
}
