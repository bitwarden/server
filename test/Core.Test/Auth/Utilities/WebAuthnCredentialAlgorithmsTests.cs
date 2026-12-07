using Bit.Core.Auth.Utilities;
using Fido2NetLib.Objects;
using Xunit;

namespace Bit.Core.Test.Auth.Utilities;

public class WebAuthnCredentialAlgorithmsTests
{
    /// <summary>
    /// ES384 comes first, so every authenticator that supports it creates an ES384 credential.
    /// </summary>
    [Fact]
    public void PreferenceOrder_ES384IsFirst()
    {
        Assert.Equal(COSE.Algorithm.ES384, WebAuthnCredentialAlgorithms.PreferenceOrder[0].Alg);
    }

    /// <summary>
    /// EdDSA stays ahead of ES256, so an authenticator that supports EdDSA but not ES384 continues to create EdDSA
    /// credentials.
    /// </summary>
    [Fact]
    public void PreferenceOrder_EdDsaBeforeES256()
    {
        var algorithms = WebAuthnCredentialAlgorithms.PreferenceOrder.Select(p => p.Alg).ToList();

        Assert.True(algorithms.IndexOf(COSE.Algorithm.EdDSA) < algorithms.IndexOf(COSE.Algorithm.ES256));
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
    public void PreferenceOrder_IncludesAlgorithm(COSE.Algorithm algorithm)
    {
        Assert.Contains(WebAuthnCredentialAlgorithms.PreferenceOrder, p => p.Alg == algorithm);
    }

    [Fact]
    public void PreferenceOrder_HasNoDuplicates()
    {
        var algorithms = WebAuthnCredentialAlgorithms.PreferenceOrder.Select(p => p.Alg).ToList();

        Assert.Equal(algorithms.Count, algorithms.Distinct().Count());
    }
}
