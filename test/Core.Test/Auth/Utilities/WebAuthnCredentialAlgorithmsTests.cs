using Bit.Core.Auth.Utilities;
using Fido2NetLib.Objects;
using Xunit;

namespace Bit.Core.Test.Auth.Utilities;

public class WebAuthnCredentialAlgorithmsTests
{
    /// <summary>
    /// EdDSA comes first, so every authenticator that supports it creates an EdDSA credential, as it did before the
    /// server set its own order.
    /// </summary>
    [Fact]
    public void PreferenceOrder_EdDsaIsFirst()
    {
        Assert.Equal(COSE.Algorithm.EdDSA, WebAuthnCredentialAlgorithms.PreferenceOrder[0].Alg);
    }

    /// <summary>
    /// The ECDSA algorithms come next, from the largest key to the smallest, so an authenticator without EdDSA uses the
    /// largest ECDSA key that it supports.
    /// </summary>
    [Fact]
    public void PreferenceOrder_EcdsaFromLargestToSmallestKeyAfterEdDsa()
    {
        var algorithms = WebAuthnCredentialAlgorithms.PreferenceOrder.Select(p => p.Alg).Take(4);

        Assert.Equal(
            [COSE.Algorithm.EdDSA, COSE.Algorithm.ES512, COSE.Algorithm.ES384, COSE.Algorithm.ES256],
            algorithms);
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
