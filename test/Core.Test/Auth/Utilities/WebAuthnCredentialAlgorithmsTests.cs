using Bit.Core.Auth.Utilities;
using Bit.Core.Exceptions;
using Bit.Core.Settings;
using Fido2NetLib;
using Fido2NetLib.Objects;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Bit.Core.Test.Auth.Utilities;

public class WebAuthnCredentialAlgorithmsTests
{
    /// <summary>
    /// An authenticator uses the first algorithm in the list that it supports, so the list decides the key type for
    /// every authenticator that supports more than one. The order is:
    /// <list type="number">
    /// <item>ES512 and ES384, the elliptic-curve algorithms with a security level above 128 bits.</item>
    /// <item>RSA, with PS (RSA-PSS padding) ahead of RS (PKCS#1 v1.5 padding), because PSS is the more robust
    /// padding scheme.</item>
    /// <item>Ed25519 and ES256 last, the elliptic-curve algorithms with a 128-bit security level.</item>
    /// </list>
    /// Inside each group, a larger size comes first.
    /// </summary>
    [Fact]
    public void PreferenceOrder_IsExpectedOrder()
    {
        COSE.Algorithm[] expected =
        [
            COSE.Algorithm.ES512,
            COSE.Algorithm.ES384,
            COSE.Algorithm.PS512,
            COSE.Algorithm.PS384,
            COSE.Algorithm.PS256,
            COSE.Algorithm.RS512,
            COSE.Algorithm.RS384,
            COSE.Algorithm.RS256,
            COSE.Algorithm.EdDSA,
            COSE.Algorithm.ES256,
        ];

        Assert.Equal(expected, WebAuthnCredentialAlgorithms.PreferenceOrder.Select(p => p.Alg));
    }

    /// <summary>
    /// The list keeps every algorithm the server accepted before, so no authenticator that could register before is
    /// now rejected. ES256 is the only algorithm that many authenticators support.
    /// </summary>
    [Theory]
    [InlineData(COSE.Algorithm.EdDSA)]
    [InlineData(COSE.Algorithm.ES256)]
    [InlineData(COSE.Algorithm.RS256)]
    [InlineData(COSE.Algorithm.PS256)]
    [InlineData(COSE.Algorithm.ES384)]
    [InlineData(COSE.Algorithm.RS384)]
    [InlineData(COSE.Algorithm.PS384)]
    [InlineData(COSE.Algorithm.ES512)]
    [InlineData(COSE.Algorithm.RS512)]
    [InlineData(COSE.Algorithm.PS512)]
    public void PreferenceOrder_IncludesPreviouslyAcceptedAlgorithm(COSE.Algorithm algorithm)
    {
        Assert.Contains(WebAuthnCredentialAlgorithms.PreferenceOrder, p => p.Alg == algorithm);
    }

    [Fact]
    public void GetRegistrationAlgorithms_NoExcludedAlgorithms_ReturnsPreferenceOrder()
    {
        var algorithms = WebAuthnCredentialAlgorithms.GetRegistrationAlgorithms(new GlobalSettings.WebAuthnSettings());

        Assert.Equal(WebAuthnCredentialAlgorithms.PreferenceOrder, algorithms);
    }

    [Fact]
    public void GetRegistrationAlgorithms_ExcludedAlgorithms_ReturnsOtherAlgorithmsInPreferenceOrder()
    {
        var settings = new GlobalSettings.WebAuthnSettings
        {
            ExcludedRegistrationAlgorithms = [COSE.Algorithm.ES256, COSE.Algorithm.EdDSA, COSE.Algorithm.ES512],
        };

        var algorithms = WebAuthnCredentialAlgorithms.GetRegistrationAlgorithms(settings);

        COSE.Algorithm[] expected =
        [
            COSE.Algorithm.ES384,
            COSE.Algorithm.PS512,
            COSE.Algorithm.PS384,
            COSE.Algorithm.PS256,
            COSE.Algorithm.RS512,
            COSE.Algorithm.RS384,
            COSE.Algorithm.RS256,
        ];
        Assert.Equal(expected, algorithms.Select(p => p.Alg));
    }

    /// <summary>
    /// An algorithm that the server does not accept changes nothing when it is excluded.
    /// </summary>
    [Fact]
    public void GetRegistrationAlgorithms_ExcludedAlgorithmNotAccepted_ReturnsPreferenceOrder()
    {
        var settings = new GlobalSettings.WebAuthnSettings { ExcludedRegistrationAlgorithms = [COSE.Algorithm.RS1] };

        var algorithms = WebAuthnCredentialAlgorithms.GetRegistrationAlgorithms(settings);

        Assert.Equal(WebAuthnCredentialAlgorithms.PreferenceOrder, algorithms);
    }

    /// <summary>
    /// WebAuthn treats an empty algorithm list as a request for its default algorithms, so the server refuses to
    /// start a registration when every accepted algorithm is excluded.
    /// </summary>
    [Fact]
    public void GetRegistrationAlgorithms_EveryAlgorithmExcluded_ThrowsBadRequestException()
    {
        var settings = new GlobalSettings.WebAuthnSettings
        {
            ExcludedRegistrationAlgorithms = [.. WebAuthnCredentialAlgorithms.PreferenceOrder.Select(p => p.Alg)],
        };

        Assert.Throws<BadRequestException>(() => WebAuthnCredentialAlgorithms.GetRegistrationAlgorithms(settings));
    }

    [Fact]
    public void RemoveExcluded_ExcludedAlgorithms_KeepsOrderOfGivenList()
    {
        var settings = new GlobalSettings.WebAuthnSettings { ExcludedRegistrationAlgorithms = [COSE.Algorithm.ES384] };
        PubKeyCredParam[] offered = [PubKeyCredParam.ES256, PubKeyCredParam.ES384, PubKeyCredParam.RS256];

        var algorithms = WebAuthnCredentialAlgorithms.RemoveExcluded(offered, settings);

        Assert.Equal([PubKeyCredParam.ES256, PubKeyCredParam.RS256], algorithms);
    }

    [Fact]
    public void RemoveExcluded_EveryOfferedAlgorithmExcluded_ReturnsEmptyList()
    {
        var settings = new GlobalSettings.WebAuthnSettings { ExcludedRegistrationAlgorithms = [COSE.Algorithm.ES256] };

        var algorithms = WebAuthnCredentialAlgorithms.RemoveExcluded([PubKeyCredParam.ES256], settings);

        Assert.Empty(algorithms);
    }

    /// <summary>
    /// Configuration can name an excluded algorithm by its COSE name or by its COSE number.
    /// </summary>
    [Fact]
    public void ExcludedRegistrationAlgorithms_ConfiguredByNameOrNumber_Binds()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["webAuthn:excludedRegistrationAlgorithms:0"] = "ES256",
                ["webAuthn:excludedRegistrationAlgorithms:1"] = "-8",
            })
            .Build();

        var settings = configuration.GetSection("webAuthn").Get<GlobalSettings.WebAuthnSettings>();

        Assert.NotNull(settings);
        Assert.Equal([COSE.Algorithm.ES256, COSE.Algorithm.EdDSA], settings.ExcludedRegistrationAlgorithms);
    }
}
