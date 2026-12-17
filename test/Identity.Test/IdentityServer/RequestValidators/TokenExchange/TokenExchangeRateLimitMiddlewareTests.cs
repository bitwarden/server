using System.Text.Json;
using AspNetCoreRateLimit;
using Bit.Core.Utilities;
using Bit.Identity.IdentityServer.Enums;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;

namespace Bit.Identity.Test.IdentityServer.RequestValidators.TokenExchange;

public class TokenExchangeRateLimitMiddlewareTests
{
    private static CustomIpRateLimitMiddleware BuildMiddleware(IpRateLimitOptions options, out IpRateLimitProcessor processor)
    {
        var policyStore = new MemoryCacheIpPolicyStore(new MemoryCache(new MemoryCacheOptions()),
            Options.Create(options), Options.Create(new IpRateLimitPolicies { IpRules = LoadPolicies().IpRules }));
        policyStore.SeedAsync().GetAwaiter().GetResult();
        processor = new IpRateLimitProcessor(options, policyStore, Substitute.For<IProcessingStrategy>());
        var configuration = new RateLimitConfiguration(Options.Create(options), Options.Create(new ClientRateLimitOptions()));
        return new CustomIpRateLimitMiddleware(_ => Task.CompletedTask, Substitute.For<IProcessingStrategy>(),
            configuration, Options.Create(options), policyStore, Substitute.For<ILogger<CustomIpRateLimitMiddleware>>());
    }

    private static JsonElement LoadAppSettings()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src", "Identity", "appsettings.json")))
        {
            dir = dir.Parent;
        }
        Assert.NotNull(dir);
        return JsonDocument.Parse(File.ReadAllText(Path.Combine(dir.FullName, "src", "Identity", "appsettings.json")),
            new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip }).RootElement.Clone();
    }

    private static IpRateLimitOptions LoadOptions() =>
        JsonSerializer.Deserialize<IpRateLimitOptions>(LoadAppSettings().GetProperty("IpRateLimitOptions").GetRawText())!;

    private static IpRateLimitPolicies LoadPolicies() =>
        JsonSerializer.Deserialize<IpRateLimitPolicies>(LoadAppSettings().GetProperty("IpRateLimitPolicies").GetRawText())!;

    private static DefaultHttpContext Post(string path, string body, string contentType = "application/x-www-form-urlencoded")
    {
        var context = new DefaultHttpContext();
        context.Request.Method = "POST";
        context.Request.Path = path;
        context.Request.ContentType = contentType;
        context.Request.Body = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(body));
        context.Connection.RemoteIpAddress = System.Net.IPAddress.Parse("203.0.113.7");
        return context;
    }

    private static string Exchange => Uri.EscapeDataString(CustomGrantTypes.TokenExchange);

    [Fact]
    public void GrantTypeConstant_MatchesIdentityGrantType()
    {
        Assert.Equal(CustomGrantTypes.TokenExchange, CustomIpRateLimitMiddleware.TokenExchangeGrantType);
    }

    [Fact]
    public async Task TokenExchange_IsRemappedToDistinctPath()
    {
        var sut = BuildMiddleware(LoadOptions(), out _);

        var identity = await sut.ResolveIdentityAsync(Post("/connect/token", $"grant_type={Exchange}&client_id=x"));

        Assert.Equal(CustomIpRateLimitMiddleware.TokenExchangePath, identity.Path);
    }

    [Theory]
    [InlineData("grant_type=client_credentials&client_id=x")]
    [InlineData("grant_type=password")]
    [InlineData("client_id=x")]
    public async Task OtherGrants_AreNotRemapped(string body)
    {
        var sut = BuildMiddleware(LoadOptions(), out _);

        var identity = await sut.ResolveIdentityAsync(Post("/connect/token", body));

        Assert.Equal("/connect/token", identity.Path);
    }

    [Fact]
    public async Task OtherPaths_AreNotRemapped()
    {
        var sut = BuildMiddleware(LoadOptions(), out _);

        var identity = await sut.ResolveIdentityAsync(Post("/accounts/prelogin", $"grant_type={Exchange}"));

        Assert.Equal("/accounts/prelogin", identity.Path);
    }

    [Fact]
    public async Task NonFormBody_IsNotRemapped()
    {
        var sut = BuildMiddleware(LoadOptions(), out _);

        var identity = await sut.ResolveIdentityAsync(
            Post("/connect/token", $"grant_type={Exchange}", "application/json"));

        Assert.Equal("/connect/token", identity.Path);
    }

    [Theory]
    [InlineData("grant_type=a&grant_type=urn%3Aietf%3Aparams%3Aoauth%3Agrant-type%3Atoken-exchange")]
    [InlineData("grant_type=urn%3Aietf%3Aparams%3Aoauth%3Agrant-type%3Atoken-exchange&grant_type=a")]
    [InlineData("grant_type=urn%3Aietf%3Aparams%3Aoauth%3Agrant-type%3Atoken-exchange&grant_type=urn%3Aietf%3Aparams%3Aoauth%3Agrant-type%3Atoken-exchange")]
    public async Task DuplicateGrantType_IsNotRemapped(string body)
    {
        var sut = BuildMiddleware(LoadOptions(), out _);

        var identity = await sut.ResolveIdentityAsync(Post("/connect/token", body));

        Assert.Equal("/connect/token", identity.Path);
    }

    [Fact]
    public async Task BlankGrantTypeDuplicate_IsDroppedLikeIdentityServer()
    {
        var sut = BuildMiddleware(LoadOptions(), out _);

        var identity = await sut.ResolveIdentityAsync(Post("/connect/token", $"grant_type=&grant_type={Exchange}&grant_type=%20"));

        Assert.Equal(CustomIpRateLimitMiddleware.TokenExchangePath, identity.Path);
    }

    [Fact]
    public void ReadGrantType_JoinsDuplicatesAndDropsBlanks()
    {
        Assert.Equal("a,b", CustomIpRateLimitMiddleware.ReadGrantType(["a", "", " ", "b"]));
        Assert.Null(CustomIpRateLimitMiddleware.ReadGrantType(["", " "]));
    }

    [Fact]
    public async Task RemappedPath_GetsOnlyTheExchangeRules_ForBothPeriods()
    {
        var options = LoadOptions();
        var sut = BuildMiddleware(options, out var processor);
        var identity = await sut.ResolveIdentityAsync(Post("/connect/token", $"grant_type={Exchange}"));
        identity.ClientIp = "203.0.113.7";

        var rules = (await processor.GetMatchingRulesAsync(identity)).ToList();

        Assert.Equal(2, rules.Count);
        Assert.All(rules, r => Assert.Equal(CustomIpRateLimitMiddleware.TokenExchangePath, r.Endpoint.Split(':')[1]));
        Assert.Equal(10, rules.Single(r => r.Period == "1s").Limit);
        Assert.Equal(300, rules.Single(r => r.Period == "1m").Limit);
    }

    [Fact]
    public async Task RemappedPath_GetsExchangeRules_ForIpv6()
    {
        var options = LoadOptions();
        var sut = BuildMiddleware(options, out var processor);
        var identity = await sut.ResolveIdentityAsync(Post("/connect/token", $"grant_type={Exchange}"));
        identity.ClientIp = "2001:db8::1";

        var rules = (await processor.GetMatchingRulesAsync(identity)).ToList();

        Assert.Equal(new double[] { 10, 300 }, rules.OrderBy(r => r.Limit).Select(r => r.Limit).ToArray());
    }

    [Fact]
    public async Task OtherTokenRequests_KeepGenericLimits()
    {
        var options = LoadOptions();
        var sut = BuildMiddleware(options, out var processor);
        var identity = await sut.ResolveIdentityAsync(Post("/connect/token", "grant_type=client_credentials"));
        identity.ClientIp = "203.0.113.7";

        var rules = (await processor.GetMatchingRulesAsync(identity)).ToList();

        Assert.Equal(5, rules.Single(r => r.Period == "1s").Limit);
        Assert.Equal(10, rules.Single(r => r.Period == "1m").Limit);
    }

    [Fact]
    public void ExchangeRules_CoverEveryGeneralRulePeriod()
    {
        var options = LoadOptions();
        var policies = LoadPolicies();
        var generalPeriods = options.GeneralRules.Select(r => r.Period).Distinct().ToList();

        foreach (var ip in new[] { "0.0.0.0/0", "::/0" })
        {
            var exchangePeriods = policies.IpRules.Single(r => r.Ip == ip).Rules
                .Where(r => r.Endpoint.EndsWith(CustomIpRateLimitMiddleware.TokenExchangePath, StringComparison.Ordinal))
                .Select(r => r.Period).ToList();
            Assert.All(generalPeriods, p => Assert.Contains(p, exchangePeriods));
        }
    }
}
