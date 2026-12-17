using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Bit.Identity.IdentityServer.Oidc;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Bit.Identity.Test.IdentityServer.Oidc;

public class IssuerSigningKeyProviderTests
{
    private const string Issuer = "https://issuer.example.com";

    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request.RequestUri!);
            return Task.FromResult(respond(request));
        }
    }

    private sealed class FakeFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private static string Discovery(string issuer = Issuer, string? jwksUri = null) =>
        JsonSerializer.Serialize(new { issuer, jwks_uri = jwksUri ?? issuer + "/jwks" });

    private static string Jwks(params object[] keys) => JsonSerializer.Serialize(new { keys });

    private static object RsaKey(string kid)
    {
        using var rsa = RSA.Create(2048);
        var p = rsa.ExportParameters(false);
        return new
        {
            kty = "RSA",
            kid,
            use = "sig",
            alg = "RS256",
            n = Convert.ToBase64String(p.Modulus!).TrimEnd('=').Replace('+', '-').Replace('/', '_'),
            e = Convert.ToBase64String(p.Exponent!).TrimEnd('=').Replace('+', '-').Replace('/', '_'),
        };
    }

    private static object SymmetricKey(string kid) => new { kty = "oct", kid, k = "c2VjcmV0" };

    private static HttpResponseMessage Json(string body, HttpStatusCode code = HttpStatusCode.OK) =>
        new(code) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static Func<HttpRequestMessage, HttpResponseMessage> Happy(string? discovery = null, string? jwks = null) =>
        r => r.RequestUri!.AbsolutePath.EndsWith("openid-configuration")
            ? Json(discovery ?? Discovery())
            : Json(jwks ?? Jwks(RsaKey("k1")));

    private static (IssuerSigningKeyProvider Provider, FakeHandler Handler, FakeTimeProvider Time) Create(
        Func<HttpRequestMessage, HttpResponseMessage> respond, IssuerSigningKeyOptions? options = null)
    {
        var handler = new FakeHandler(respond);
        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var provider = new IssuerSigningKeyProvider(new FakeFactory(handler),
            Options.Create(options ?? new IssuerSigningKeyOptions()), time,
            NullLogger<IssuerSigningKeyProvider>.Instance);
        return (provider, handler, time);
    }

    [Fact]
    public async Task GetSigningKeys_ValidIssuer_ReturnsKeys()
    {
        var (provider, handler, _) = Create(Happy());

        var keys = await provider.GetSigningKeysAsync(Issuer, "k1");

        Assert.NotNull(keys);
        Assert.Single(keys);
        Assert.Equal(2, handler.Requests.Count);
    }

    [Theory]
    [InlineData("http://issuer.example.com")]
    [InlineData("https://issuer.example.com:8443")]
    [InlineData("https://127.0.0.1")]
    [InlineData("https://[::1]")]
    [InlineData("https://user:pw@issuer.example.com")]
    [InlineData("https://issuer.example.com?x=1")]
    [InlineData("not a url")]
    [InlineData("")]
    public async Task GetSigningKeys_InvalidIssuer_FailsWithZeroHttpCalls(string issuer)
    {
        var (provider, handler, _) = Create(Happy());

        Assert.Null(await provider.GetSigningKeysAsync(issuer));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task GetSigningKeys_Redirect_Fails()
    {
        var (provider, _, _) = Create(_ =>
        {
            var r = new HttpResponseMessage(HttpStatusCode.Found);
            r.Headers.Location = new Uri("https://evil.example.com/");
            return r;
        });

        Assert.Null(await provider.GetSigningKeysAsync(Issuer));
    }

    [Fact]
    public async Task GetSigningKeys_IssuerMismatch_Fails()
    {
        var (provider, _, _) = Create(Happy(discovery: Discovery("https://other.example.com")));

        Assert.Null(await provider.GetSigningKeysAsync(Issuer));
    }

    [Fact]
    public async Task GetSigningKeys_IssuerTrailingSlashDifference_Fails()
    {
        var (provider, _, _) = Create(Happy(discovery: Discovery(Issuer + "/")));

        Assert.Null(await provider.GetSigningKeysAsync(Issuer));
    }

    [Theory]
    [InlineData("https://other.example.com/jwks")]
    [InlineData("http://issuer.example.com/jwks")]
    [InlineData("https://issuer.example.com:8443/jwks")]
    [InlineData("https://10.0.0.1/jwks")]
    public async Task GetSigningKeys_BadJwksUri_FailsWithoutFetchingJwks(string jwksUri)
    {
        var (provider, handler, _) = Create(Happy(discovery: Discovery(jwksUri: jwksUri)));

        Assert.Null(await provider.GetSigningKeysAsync(Issuer));
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task GetSigningKeys_OversizeBody_Fails()
    {
        var (provider, _, _) = Create(Happy(jwks: new string('a', 70 * 1024)));

        Assert.Null(await provider.GetSigningKeysAsync(Issuer));
    }

    [Fact]
    public async Task GetSigningKeys_SlowResponse_Fails()
    {
        var options = new IssuerSigningKeyOptions { Timeout = TimeSpan.FromMilliseconds(100) };
        var handler = new SlowHandler();
        var provider = new IssuerSigningKeyProvider(new FakeFactory(handler), Options.Create(options),
            TimeProvider.System, NullLogger<IssuerSigningKeyProvider>.Instance);

        Assert.Null(await provider.GetSigningKeysAsync(Issuer));
    }

    private sealed class SlowHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            await Task.Delay(TimeSpan.FromSeconds(30), ct);
            return Json(Discovery());
        }
    }

    [Fact]
    public async Task GetSigningKeys_OnlySymmetricKeys_Fails()
    {
        var (provider, _, _) = Create(Happy(jwks: Jwks(SymmetricKey("s1"))));

        Assert.Null(await provider.GetSigningKeysAsync(Issuer));
    }

    [Fact]
    public async Task GetSigningKeys_MixedKeys_DropsSymmetric()
    {
        var (provider, _, _) = Create(Happy(jwks: Jwks(SymmetricKey("s1"), RsaKey("k1"))));

        var keys = await provider.GetSigningKeysAsync(Issuer);

        Assert.NotNull(keys);
        Assert.Equal("k1", Assert.Single(keys).KeyId);
    }

    [Fact]
    public async Task GetSigningKeys_ManyRandomKids_RefreshesAtMostOnce()
    {
        var (provider, handler, _) = Create(Happy());

        for (var i = 0; i < 100; i++)
        {
            await provider.GetSigningKeysAsync(Issuer, Guid.NewGuid().ToString());
        }

        // Initial fetch (discovery + jwks) plus a single refresh (discovery + jwks).
        Assert.True(handler.Requests.Count <= 4, $"Expected at most 4 requests, saw {handler.Requests.Count}");
    }

    [Fact]
    public async Task GetSigningKeys_KnownKid_DoesNotRefresh()
    {
        var (provider, handler, _) = Create(Happy());

        for (var i = 0; i < 10; i++)
        {
            Assert.NotNull(await provider.GetSigningKeysAsync(Issuer, "k1"));
        }

        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task GetSigningKeys_CachedKeysOlderThanMaxAge_FailsClosed()
    {
        var (provider, handler, time) = Create(Happy());
        Assert.NotNull(await provider.GetSigningKeysAsync(Issuer, "k1"));

        time.Advance(TimeSpan.FromHours(25));

        Assert.Null(await provider.GetSigningKeysAsync(Issuer, "k1"));
        Assert.True(handler.Requests.Count >= 2);
    }

    [Fact]
    public async Task GetSigningKeys_CachedKeysWithinMaxAge_StillServed()
    {
        var (provider, _, time) = Create(Happy());
        Assert.NotNull(await provider.GetSigningKeysAsync(Issuer, "k1"));

        time.Advance(TimeSpan.FromHours(23));

        Assert.NotNull(await provider.GetSigningKeysAsync(Issuer, "k1"));
    }

    [Fact]
    public async Task GetSigningKeys_MaxKeyAgeOption_ClampedTo24Hours()
    {
        var (provider, _, time) = Create(Happy(), new IssuerSigningKeyOptions { MaxKeyAge = TimeSpan.FromDays(30) });
        Assert.NotNull(await provider.GetSigningKeysAsync(Issuer, "k1"));

        time.Advance(TimeSpan.FromHours(25));

        Assert.Null(await provider.GetSigningKeysAsync(Issuer, "k1"));
    }

    [Fact]
    public void Options_AutomaticRefreshInterval_ClampedToOneHour()
    {
        var options = new IssuerSigningKeyOptions { AutomaticRefreshInterval = TimeSpan.FromDays(1) };

        Assert.Equal(TimeSpan.FromHours(1), options.EffectiveAutomaticRefreshInterval);
    }

    [Fact]
    public async Task GetSigningKeys_FetchFailure_ReturnsNullWithoutThrowing()
    {
        var (provider, _, _) = Create(_ => throw new HttpRequestException("connect to 10.0.0.1 blocked"));

        Assert.Null(await provider.GetSigningKeysAsync(Issuer));
    }

    [Theory]
    [InlineData("https://other.example.com")]
    [InlineData("https://issuer.example.com/")]
    public async Task GetSigningKeys_DiscoveryIssuerMismatch_StopsAfterOneRequest(string discoveryIssuer)
    {
        var (provider, handler, _) = Create(Happy(discovery: Discovery(discoveryIssuer)));

        Assert.Null(await provider.GetSigningKeysAsync(Issuer));
        Assert.Single(handler.Requests);
        Assert.EndsWith("openid-configuration", handler.Requests[0].AbsolutePath);
    }

    [Fact]
    public async Task GetSigningKeys_ThousandBogusIssuers_GoodIssuerStillResolves()
    {
        var (provider, _, _) = Create(r => r.RequestUri!.Host == "good.example.com"
            ? (r.RequestUri.AbsolutePath.EndsWith("openid-configuration")
                ? Json(Discovery("https://good.example.com"))
                : Json(Jwks(RsaKey("k1"))))
            : new HttpResponseMessage(HttpStatusCode.NotFound));

        for (var i = 0; i < 1000; i++)
        {
            Assert.Null(await provider.GetSigningKeysAsync($"https://bogus{i}.example.com"));
        }

        Assert.NotNull(await provider.GetSigningKeysAsync("https://good.example.com", "k1"));
    }

    [Fact]
    public async Task GetSigningKeys_FullCacheOfGoodIssuers_EvictsLeastRecentlyUsedInsteadOfRefusing()
    {
        var options = new IssuerSigningKeyOptions { MaxIssuers = 3 };
        var (provider, handler, time) = Create(r =>
            r.RequestUri!.AbsolutePath.EndsWith("openid-configuration")
                ? Json(Discovery("https://" + r.RequestUri.Host))
                : Json(Jwks(RsaKey("k1"))), options);

        foreach (var host in new[] { "a", "b", "c" })
        {
            Assert.NotNull(await provider.GetSigningKeysAsync($"https://{host}.example.com", "k1"));
            time.Advance(TimeSpan.FromSeconds(1));
        }
        Assert.NotNull(await provider.GetSigningKeysAsync("https://a.example.com", "k1")); // a is now most recent
        time.Advance(TimeSpan.FromSeconds(1));

        Assert.NotNull(await provider.GetSigningKeysAsync("https://d.example.com", "k1")); // evicts b
        var before = handler.Requests.Count;
        Assert.NotNull(await provider.GetSigningKeysAsync("https://a.example.com", "k1"));
        Assert.Equal(before, handler.Requests.Count); // a still cached
        Assert.NotNull(await provider.GetSigningKeysAsync("https://b.example.com", "k1"));
        Assert.True(handler.Requests.Count > before); // b was evicted and refetched
    }

    [Fact]
    public async Task GetSigningKeys_FailedIssuer_NegativeCacheStopsRetryStorm()
    {
        var (provider, handler, time) = Create(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));

        for (var i = 0; i < 50; i++)
        {
            Assert.Null(await provider.GetSigningKeysAsync(Issuer));
        }
        Assert.Single(handler.Requests);

        time.Advance(IssuerSigningKeyProvider.NegativeCacheTtl + TimeSpan.FromSeconds(1));
        Assert.Null(await provider.GetSigningKeysAsync(Issuer));
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task GetSigningKeys_NegativeCache_IsBounded()
    {
        var (provider, _, _) = Create(_ => new HttpResponseMessage(HttpStatusCode.NotFound));

        for (var i = 0; i < IssuerSigningKeyProvider.NegativeCacheMaxEntries * 3; i++)
        {
            Assert.Null(await provider.GetSigningKeysAsync($"https://bogus{i}.example.com"));
        }

        var field = typeof(IssuerSigningKeyProvider).GetField("_negative",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        var negative = (System.Collections.ICollection)field.GetValue(provider)!;
        Assert.True(negative.Count <= IssuerSigningKeyProvider.NegativeCacheMaxEntries);
    }
}
