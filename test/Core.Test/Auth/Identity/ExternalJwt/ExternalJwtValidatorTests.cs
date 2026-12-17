using System.Security.Cryptography;
using Bit.Core.Auth.Identity.ExternalJwt;
using Bit.Core.Auth.Services;
using Microsoft.Extensions.Time.Testing;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using NSubstitute;
using Xunit;

namespace Bit.Core.Test.Auth.Identity.ExternalJwt;

public class ExternalJwtValidatorTests : IDisposable
{
    private const string Issuer = "https://issuer.example.com";
    private const string Audience = "https://vault.bitwarden.com";
    private const string Kid = "k1";

    private readonly RSA _rsa = RSA.Create(2048);
    private readonly FakeTimeProvider _time = new(DateTimeOffset.FromUnixTimeSeconds(1_800_000_000));
    private readonly RsaSecurityKey _key;
    private readonly ExternalJwtValidator _sut;

    public ExternalJwtValidatorTests()
    {
        _key = new RsaSecurityKey(_rsa) { KeyId = Kid };
        var provider = Substitute.For<IIssuerSigningKeyProvider>();
        provider.GetSigningKeysAsync(Issuer, Kid, Arg.Any<CancellationToken>())
            .Returns(new List<SecurityKey> { _key });
        _sut = new ExternalJwtValidator(provider, _time);
    }

    public void Dispose() => _rsa.Dispose();

    private long Now => _time.GetUtcNow().ToUnixTimeSeconds();

    private string Make(Dictionary<string, object?>? overrides = null, string alg = SecurityAlgorithms.RsaSha256,
        SecurityKey? key = null, string? kid = Kid, bool withKid = true)
    {
        var claims = new Dictionary<string, object>
        {
            ["iss"] = Issuer,
            ["aud"] = Audience,
            ["sub"] = "system:serviceaccount:ns:sa",
            ["iat"] = Now,
            ["exp"] = Now + 600,
        };
        foreach (var (k, v) in overrides ?? [])
        {
            if (v == null) { claims.Remove(k); } else { claims[k] = v; }
        }
        var signingKey = key ?? new RsaSecurityKey(_rsa);
        signingKey.KeyId = withKid ? kid : null;
        var descriptor = new SecurityTokenDescriptor
        {
            Claims = claims,
            SigningCredentials = new SigningCredentials(signingKey, alg),
        };
        return new JsonWebTokenHandler().CreateToken(descriptor);
    }

    private Task<ExternalJwtValidationResult> Validate(string token, string aud = Audience, string iss = Issuer) =>
        _sut.ValidateAsync(token, iss, aud);

    [Fact]
    public async Task Valid_ReturnsPayloadAndIssuer()
    {
        var r = await Validate(Make());
        Assert.True(r.IsValid);
        Assert.Equal(Issuer, r.Issuer);
        Assert.Equal("system:serviceaccount:ns:sa", r.Payload.GetProperty("sub").GetString());
    }

    [Theory]
    [InlineData(SecurityAlgorithms.RsaSha384)]
    [InlineData(SecurityAlgorithms.RsaSha512)]
    [InlineData(SecurityAlgorithms.RsaSsaPssSha256)]
    public async Task Valid_AllowedRsaAlgorithms(string alg)
    {
        Assert.True((await Validate(Make(alg: alg))).IsValid);
    }

    [Fact]
    public async Task Valid_EcdsaAccepted()
    {
        using var ec = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var ecKey = new ECDsaSecurityKey(ec) { KeyId = Kid };
        var provider = Substitute.For<IIssuerSigningKeyProvider>();
        provider.GetSigningKeysAsync(Issuer, Kid, Arg.Any<CancellationToken>())
            .Returns(new List<SecurityKey> { ecKey });
        var sut = new ExternalJwtValidator(provider, _time);
        var token = Make(alg: SecurityAlgorithms.EcdsaSha256, key: ecKey);
        Assert.True((await sut.ValidateAsync(token, Issuer, Audience)).IsValid);
    }

    [Fact]
    public async Task RsaKeyAsHmac_Rejected()
    {
        // Classic key-confusion: HMAC token signed using the RSA public key bytes as the secret.
        var secret = new SymmetricSecurityKey(_rsa.ExportRSAPublicKey()) { KeyId = Kid };
        var token = Make(alg: SecurityAlgorithms.HmacSha256, key: secret);
        var r = await Validate(token);
        Assert.False(r.IsValid);
        Assert.Equal(ExternalJwtFailure.UnsupportedAlgorithm, r.Failure);
    }

    [Fact]
    public async Task AlgNone_Rejected()
    {
        var header = Base64UrlEncoder.Encode("{\"alg\":\"none\",\"kid\":\"k1\",\"typ\":\"JWT\"}");
        var payload = Base64UrlEncoder.Encode(
            $"{{\"iss\":\"{Issuer}\",\"aud\":\"{Audience}\",\"iat\":{Now},\"exp\":{Now + 600}}}");
        Assert.False((await Validate($"{header}.{payload}.")).IsValid);
    }

    [Fact]
    public async Task MissingKid_Rejected()
    {
        var token = Make(withKid: false);
        var r = await Validate(token);
        Assert.False(r.IsValid);
        Assert.Equal(ExternalJwtFailure.MissingKeyId, r.Failure);
    }

    [Fact]
    public async Task MultipleKeysWithSameKid_Rejected()
    {
        var provider = Substitute.For<IIssuerSigningKeyProvider>();
        provider.GetSigningKeysAsync(Issuer, Kid, Arg.Any<CancellationToken>())
            .Returns(new List<SecurityKey> { _key, new RsaSecurityKey(_rsa) { KeyId = Kid } });
        var sut = new ExternalJwtValidator(provider, _time);
        var r = await sut.ValidateAsync(Make(), Issuer, Audience);
        Assert.Equal(ExternalJwtFailure.UnknownKey, r.Failure);
    }

    [Fact]
    public async Task NullKeyList_Rejected()
    {
        var provider = Substitute.For<IIssuerSigningKeyProvider>();
        provider.GetSigningKeysAsync(Issuer, Kid, Arg.Any<CancellationToken>())
            .Returns((IReadOnlyList<SecurityKey>?)null);
        var sut = new ExternalJwtValidator(provider, _time);
        var r = await sut.ValidateAsync(Make(), Issuer, Audience);
        Assert.Equal(ExternalJwtFailure.UnknownKey, r.Failure);
    }

    [Fact]
    public async Task ProviderReturnsOnlyOtherKids_Rejected()
    {
        var provider = Substitute.For<IIssuerSigningKeyProvider>();
        provider.GetSigningKeysAsync(Issuer, Kid, Arg.Any<CancellationToken>())
            .Returns(new List<SecurityKey> { new RsaSecurityKey(_rsa) { KeyId = "other" } });
        var sut = new ExternalJwtValidator(provider, _time);
        var r = await sut.ValidateAsync(Make(), Issuer, Audience);
        Assert.Equal(ExternalJwtFailure.UnknownKey, r.Failure);
    }

    [Fact]
    public async Task UnknownKid_Rejected()
    {
        var r = await Validate(Make(kid: "other"));
        Assert.Equal(ExternalJwtFailure.UnknownKey, r.Failure);
    }

    [Fact]
    public async Task WrongSignature_Rejected()
    {
        using var other = RSA.Create(2048);
        var token = Make(key: new RsaSecurityKey(other) { KeyId = Kid });
        Assert.False((await Validate(token)).IsValid);
    }

    [Fact]
    public async Task TrailingSlashIssuer_Rejected()
    {
        Assert.False((await Validate(Make(new() { ["iss"] = Issuer + "/" }))).IsValid);
    }

    [Fact]
    public async Task IssuerCaseDifference_Rejected()
    {
        Assert.False((await Validate(Make(new() { ["iss"] = Issuer.ToUpperInvariant() }))).IsValid);
    }

    [Fact]
    public async Task TwoAudiences_Rejected()
    {
        var token = Make(new() { ["aud"] = new[] { Audience, "https://other" } });
        Assert.False((await Validate(token)).IsValid);
    }

    [Fact]
    public async Task OtherRegionAudience_Rejected()
    {
        var token = Make(new() { ["aud"] = "https://vault.bitwarden.eu" });
        Assert.False((await Validate(token)).IsValid);
    }

    [Fact]
    public async Task TokenAudienceWithTrailingSlash_Accepted()
    {
        Assert.True((await Validate(Make(new() { ["aud"] = Audience + "/" }))).IsValid);
    }

    [Fact]
    public async Task ConfiguredAudienceWithTrailingSlash_Accepted()
    {
        Assert.True((await Validate(Make(), Audience + "/")).IsValid);
    }

    [Theory]
    [InlineData("https://vault.bitwarden.com//")]
    [InlineData("https://VAULT.bitwarden.com")]
    [InlineData("https://vault.bitwarden.com/path")]
    public async Task AudienceNotNormalisedBeyondOneSlash_Rejected(string aud)
    {
        Assert.False((await Validate(Make(new() { ["aud"] = aud }))).IsValid);
    }

    [Fact]
    public async Task SingleElementAudienceArray_Accepted()
    {
        Assert.True((await Validate(Make(new() { ["aud"] = new[] { Audience } }))).IsValid);
    }

    [Fact]
    public async Task OverCapLifetime_Rejected()
    {
        Assert.False((await Validate(Make(new() { ["exp"] = Now + 3661 }))).IsValid);
    }

    [Fact]
    public async Task MaxLifetime_Accepted()
    {
        Assert.True((await Validate(Make(new() { ["exp"] = Now + 3660 }))).IsValid);
    }

    [Fact]
    public async Task MissingExp_Rejected()
    {
        Assert.False((await Validate(Make(new() { ["exp"] = null }))).IsValid);
    }

    [Fact]
    public async Task MissingIat_Rejected()
    {
        Assert.False((await Validate(Make(new() { ["iat"] = null }))).IsValid);
    }

    [Fact]
    public async Task Expired_BeyondSkew_Rejected()
    {
        var token = Make(new() { ["iat"] = Now - 700, ["exp"] = Now - 61 });
        Assert.False((await Validate(token)).IsValid);
    }

    [Fact]
    public async Task Expired_WithinSkew_Accepted()
    {
        var token = Make(new() { ["iat"] = Now - 700, ["exp"] = Now - 30 });
        Assert.True((await Validate(token)).IsValid);
    }

    [Fact]
    public async Task IatInFuture_BeyondSkew_Rejected()
    {
        var token = Make(new() { ["iat"] = Now + 120, ["exp"] = Now + 600 });
        Assert.False((await Validate(token)).IsValid);
    }

    [Fact]
    public async Task OversizedToken_RejectedBeforeParsing()
    {
        var r = await Validate(new string('a', ExternalJwtValidator.MaxTokenBytes + 1));
        Assert.Equal(ExternalJwtFailure.TokenTooLarge, r.Failure);
    }

    [Fact]
    public async Task Malformed_Rejected()
    {
        Assert.Equal(ExternalJwtFailure.Malformed, (await Validate("not-a-jwt")).Failure);
    }

    [Fact]
    public void Parameters_AreStrict()
    {
        var p = _sut.BuildParameters(Issuer, Audience, _key);
        Assert.False(p.TryAllIssuerSigningKeys);
        Assert.True(p.RequireSignedTokens);
        Assert.True(p.RequireExpirationTime);
        Assert.Equal(TimeSpan.FromSeconds(60), p.ClockSkew);
        Assert.Equal(9, p.ValidAlgorithms.Count());
        Assert.DoesNotContain(p.ValidAlgorithms, a => a.StartsWith("HS", StringComparison.Ordinal) || a == "none");
    }
}
